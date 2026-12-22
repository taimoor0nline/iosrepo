//! Operator-owned read-only device mappings. Never resolve an equipment network
//! endpoint, register or transport credential from SaaS or browser input.
use std::{fs::{self, File}, io::Read, net::SocketAddr, os::unix::fs::PermissionsExt, path::Path, time::{Duration,Instant}};
use jiff::Timestamp;
use p256::ecdsa::VerifyingKey;
use serde::Deserialize;
use tokio_modbus::{client::{tcp,Reader},prelude::{ReadCode,ReadDeviceIdentificationResponse},Slave};
use uuid::Uuid;
use super::{broker::{Broker,Subscription,BrokerObservation},observations::{Sample,Channel,AcceptFailure},state::{State,Store}};

#[derive(Clone, Copy, Default, Deserialize)]
#[serde(rename_all="kebab-case")]
enum RegisterTable { #[default] Input, Holding }

#[derive(Clone, Copy, Default, Deserialize)]
enum RegisterFormat {
    #[default] #[serde(rename="u16")] U16,
    #[serde(rename="i16")] I16,
    #[serde(rename="u32-be")] U32Be,
    #[serde(rename="i32-be")] I32Be,
    #[serde(rename="f32-be")] F32Be,
    #[serde(rename="u32-word-swap")] U32Swap,
    #[serde(rename="i32-word-swap")] I32Swap,
    #[serde(rename="f32-word-swap")] F32Swap,
}
impl RegisterFormat {
    fn count(self)->u16 {match self{Self::U16|Self::I16=>1,_=>2}}
    fn fits(self,register:u16)->bool {register.checked_add(self.count()-1).is_some()}
    fn decode(self,words:&[u16])->Result<f64,&'static str>{
        if words.len()!=self.count() as usize{return Err("Unexpected Modbus response")}
        let value=match self{
            Self::U16=>f64::from(words[0]),
            Self::I16=>f64::from(words[0] as i16),
            _=>{
                let bits=if matches!(self,Self::U32Swap|Self::I32Swap|Self::F32Swap){
                    (u32::from(words[1])<<16)|u32::from(words[0])
                }else{(u32::from(words[0])<<16)|u32::from(words[1])};
                match self {
                    Self::U32Be|Self::U32Swap=>f64::from(bits),
                    Self::I32Be|Self::I32Swap=>f64::from(bits as i32),
                    Self::F32Be|Self::F32Swap=>f64::from(f32::from_bits(bits)),
                    _=>unreachable!(),
                }
            }
        };
        if !value.is_finite(){return Err("Non-finite Modbus observation")}
        Ok(value)
    }
}
/// Site-owner approval binds a device identity to one exact approved channel revision.
#[derive(Deserialize)]
#[serde(rename_all="camelCase",deny_unknown_fields)]
struct OemBinding {
    channel_id:Uuid,
    approved_revision:Uuid,
    vendor:String,
    product_code:String,
    firmware_revision:String,
    manual_reference:String,
}
impl OemBinding {
    fn valid(&self)->bool {
        !self.channel_id.is_nil() && !self.approved_revision.is_nil() &&
        [&self.vendor,&self.product_code,&self.firmware_revision,&self.manual_reference].iter()
            .all(|s| !s.is_empty() && s.len()<=64 && s.trim()==s.as_str() && s.bytes().all(|b| (32..=126).contains(&b)))
    }
    fn matches_channel(&self, channel:&super::observations::Channel)->bool {
        self.channel_id==channel.id && self.approved_revision==channel.approved_revision
    }
    async fn identify(&self,client:&mut tokio_modbus::client::Context)->Result<(),&'static str>{
        let response=client.read_device_identification(ReadCode::Basic,0).await
            .map_err(|_|"OEM device identification unavailable")?
            .map_err(|_|"OEM device identification rejected")?;
        self.verify(&response)
    }
    // Modbus 43/14 basic identification only. Require a complete response
    // with exactly the three approved basic objects.
    fn verify(&self,response:&ReadDeviceIdentificationResponse)->Result<(),&'static str>{
        let invalid="Unsupported or mismatched OEM device identification";
        if response.read_code!=ReadCode::Basic || response.more_follows ||
            response.next_object_id!=0 || response.device_id_objects.len()!=3 {return Err(invalid)}
        for (id,(object,expected)) in response.device_id_objects.iter()
            .zip([&self.vendor,&self.product_code,&self.firmware_revision]).enumerate() {
            if object.id!=id as u8 || object.value.as_ref()!=expected.as_bytes(){return Err(invalid)}
        }
        Ok(())
    }
}

#[derive(Deserialize)]
#[serde(rename_all="camelCase",deny_unknown_fields)]
struct Mapping {
    source_ref:String,
    protocol:String,
    source_kind:String,
    endpoint:SocketAddr,
    #[serde(default)] unit_id:Option<u8>,
    #[serde(default)] register:Option<u16>,
    #[serde(default)] register_table:Option<RegisterTable>,
    #[serde(default)] register_format:Option<RegisterFormat>,
    #[serde(default)] scale:Option<f64>,
    #[serde(default)] broker:Option<Broker>,
    unit:String,
    #[serde(default)] oem:Option<OemBinding>,
}

pub struct Connectors(Vec<Mapping>);

impl Connectors {
    pub fn load(path:&Path)->Result<Self,&'static str>{
        let metadata=fs::symlink_metadata(path).map_err(|_|"Cannot inspect local connector configuration")?;
        if !metadata.is_file() || metadata.permissions().mode()&0o077!=0 {
            return Err("Local connector configuration must be a private regular file");
        }
        let mut bytes=Vec::new();
        File::open(path).map_err(|_|"Cannot open local connector configuration")?.take(65537)
            .read_to_end(&mut bytes).map_err(|_|"Cannot read local connector configuration")?;
        if bytes.len()>65536{return Err("Local connector configuration exceeds size limit")}
        let mappings:Vec<Mapping>=serde_json::from_slice(&bytes).map_err(|_|"Invalid local connector configuration")?;
        let mut refs=std::collections::HashSet::new();
        let mut clients=std::collections::HashSet::new();
        if mappings.len()>16 || !mappings.iter().all(|m|
            matches!(m.protocol.as_str(),"modbus-tcp"|"mqtt"|"opc-ua"|"modbus-rtu") && matches!(m.source_kind.as_str(),"fixture"|"measured") &&
            !m.source_ref.is_empty() && m.source_ref.len()<=120 &&
            m.source_ref.bytes().all(|b|b.is_ascii_alphanumeric()||matches!(b,b'_'|b'-'|b'.')) &&
            refs.insert((m.protocol.as_str(),m.source_ref.as_str())) &&
            m.broker.as_ref().is_none_or(|b|clients.insert((m.endpoint,b.client_id()))) &&
            m.endpoint.port()!=0 && !m.endpoint.ip().is_unspecified() && !m.endpoint.ip().is_multicast() &&
            (m.source_kind!="fixture" || m.endpoint.ip().is_loopback()) &&
            (if m.protocol=="modbus-tcp" {m.broker.is_none()&&m.unit_id.is_some_and(|id|(1..=247).contains(&id))&&m.register.is_some_and(|r|m.register_format.unwrap_or_default().fits(r))&&m.scale.is_some_and(|s|s.is_finite()&&s!=0.0&&s.abs()<=1e9)} else {m.unit_id.is_none()&&m.register.is_none()&&m.register_table.is_none()&&m.register_format.is_none()&&m.scale.is_none()&&m.broker.as_ref().is_some_and(|b|b.valid(&m.protocol,&m.source_kind))}) &&
            !m.unit.is_empty() && m.unit.len()<=128 &&
            m.oem.as_ref().is_none_or(|o|m.protocol=="modbus-tcp" && o.valid())) {
            return Err("Invalid or duplicate read-only local connector mapping");
        }
        Ok(Self(mappings))
    }

    pub fn collect(&self,store:&Store,state:&mut State,pin:&VerifyingKey)->Result<CollectionReport,&'static str>{
        state.collection_channels(pin)?;
        let runtime=runtime()?;
        let mut report=CollectionReport::default();
        for mapping in &self.0 {
            let channels=state.collection_channels(pin)?;
            let channel=match mapping.approved_channel(&channels) {
                Ok(Some(channel))=>channel,
                Ok(None)=>continue,
                Err(error)=>{report.failure(mapping,error);continue}
            };
            if !state.collection_due(channel) {continue}
            let sample=match runtime.block_on(mapping.read()) {
                Ok(sample)=>sample,
                Err(error)=>{report.failure(mapping,error);continue}
            };
            report.enqueue(mapping,channel,sample,store,state,pin).map_err(WindowFailure::message)?;
        }
        Ok(report)
    }
    pub fn persistent(&self)->Result<PersistentCollectors<'_>,&'static str>{
        Ok(PersistentCollectors{config:self,subscriptions:(0..self.0.len()).map(|_|None).collect(),runtime:runtime()?})
    }
}

fn runtime()->Result<tokio::runtime::Runtime,&'static str>{
    tokio::runtime::Builder::new_current_thread().enable_all().build().map_err(|_|"Cannot start read-only connector runtime")
}

impl Mapping{
    fn approved_channel<'a>(&self,channels:&'a[Channel])->Result<Option<&'a Channel>,&'static str>{
        let mut matching=channels.iter().filter(|c|c.source_ref==self.source_ref && c.protocol==self.protocol);
        let Some(channel)=matching.next() else{return Ok(None)};
        if matching.next().is_some() || channel.source_kind!=self.source_kind || channel.unit!=self.unit ||
            self.oem.as_ref().is_some_and(|o|!o.matches_channel(channel)) {
            return Err("Local connector provenance/unit or channel mapping mismatch");
        }
        Ok(Some(channel))
    }
    async fn read(&self)->Result<BrokerObservation,&'static str>{
        if let Some(broker)=&self.broker{
            return tokio::time::timeout(Duration::from_secs(3),broker.read(self.endpoint,&self.unit)).await.map_err(|_|"Broker read timed out")?;
        }
        let value=tokio::time::timeout(Duration::from_secs(2),async {
            let mut client=tcp::connect_slave(self.endpoint,Slave(self.unit_id.ok_or("Missing Modbus unit")?)).await.map_err(|_|"Modbus read unavailable")?;
            if let Some(oem)=&self.oem {oem.identify(&mut client).await?;}
            let register=self.register.ok_or("Missing Modbus register")?;
            let format=self.register_format.unwrap_or_default();
            let response=match self.register_table.unwrap_or_default() {
                RegisterTable::Input=>client.read_input_registers(register,format.count()).await,
                RegisterTable::Holding=>client.read_holding_registers(register,format.count()).await,
            };
            let words=response.map_err(|_|"Modbus read unavailable")?.map_err(|_|"Modbus device rejected read")?;
            let value=format.decode(&words)?*self.scale.ok_or("Missing Modbus scale")?;
            if !value.is_finite(){return Err("Invalid scaled observation")}
            Ok(value)
        }).await.map_err(|_|"Modbus read timed out")??;
        Ok(BrokerObservation{observed_at:Timestamp::now(),value,quality:if self.oem.is_some() {"uncertain".into()} else {"good".into()},unit:self.unit.clone()})
    }
}

// Report bounded static error categories and validated mapping identifiers only.
#[derive(Default)]
pub struct CollectionReport{
    pub collected:usize,
    pub failures:Vec<SourceFailure>,
}
pub struct SourceFailure{
    pub protocol:String,
    pub source_ref:String,
    pub reason:&'static str,
}
#[derive(Debug)]
pub enum WindowFailure{
    Authorization(&'static str),
    Global(&'static str),
}
impl WindowFailure{
    fn message(self)->&'static str {match self{Self::Authorization(message)|Self::Global(message)=>message}}
}
impl CollectionReport{
    fn failure(&mut self,mapping:&Mapping,reason:&'static str){
        if !self.failures.iter().any(|f|f.protocol==mapping.protocol && f.source_ref==mapping.source_ref && f.reason==reason){
            self.failures.push(SourceFailure{protocol:mapping.protocol.clone(),source_ref:mapping.source_ref.clone(),reason});
        }
    }
    fn enqueue(&mut self,mapping:&Mapping,channel:&Channel,sample:BrokerObservation,store:&Store,state:&mut State,pin:&VerifyingKey)->Result<(),WindowFailure>{
        match state.enqueue_classified(store,pin,Sample{channel_id:channel.id,approved_revision:channel.approved_revision,observed_at:sample.observed_at,value:sample.value,quality:sample.quality}){
            Ok(())=>self.collected+=1,
            Err(AcceptFailure::Source(error))=>self.failure(mapping,error),
            Err(AcceptFailure::Global(error))=>return Err(WindowFailure::Global(error)),
            Err(AcceptFailure::Authorization(error))=>return Err(WindowFailure::Authorization(error)),
        }
        Ok(())
    }
}

// One task and four transient envelopes per authorized broker mapping. The
// current-thread runtime is deliberately paused during management-plane calls:
// no worker may receive or enqueue under an obsolete revision after refresh.
pub struct PersistentCollectors<'a>{
    config:&'a Connectors,
    subscriptions:Vec<Option<(Channel,Subscription)>>,
    runtime:tokio::runtime::Runtime,
}
impl PersistentCollectors<'_>{
    pub fn stop(&mut self){
        for slot in &mut self.subscriptions{*slot=None;}
        // Drive aborts so the sockets are actually closed before sleeping.
        self.runtime.block_on(async{tokio::task::yield_now().await});
    }
    pub fn window(&mut self,store:&Store,state:&mut State,pin:&VerifyingKey,duration:Duration)->Result<CollectionReport,WindowFailure>{
        let result=self.collect_window(store,state,pin,duration);
        if result.is_err(){self.stop();}
        result
    }
    fn collect_window(&mut self,store:&Store,state:&mut State,pin:&VerifyingKey,duration:Duration)->Result<CollectionReport,WindowFailure>{
        let until=Instant::now()+duration;
        let mut report=CollectionReport::default();
        // Before the runtime is resumed, reconcile all session identities with
        // freshly verified authorization. A revision change destroys old buffers.
        self.reconcile(state,pin,&mut report)?;
        // Preserve the previous read-once-per-management-cycle Modbus cadence.
        for mapping in self.config.0.iter().filter(|m|m.broker.is_none()){
            let channels=state.collection_channels(pin).map_err(WindowFailure::Authorization)?;
            let channel=match mapping.approved_channel(&channels){
                Ok(Some(channel))=>channel,
                Ok(None)=>continue,
                Err(error)=>{report.failure(mapping,error);continue;}
            };
            if !state.collection_due(channel){continue;}
            let sample=match self.runtime.block_on(mapping.read()){
                Ok(sample)=>sample,
                Err(error)=>{report.failure(mapping,error);continue;}
            };
            report.enqueue(mapping,channel,sample,store,state,pin)?;
        }
        loop{
            self.reconcile(state,pin,&mut report)?;
            for (mapping,slot) in self.config.0.iter().zip(&self.subscriptions){
                let Some((channel,subscription))=slot else{continue};
                if subscription.dropped()>0{report.failure(mapping,"Broker transient buffer full; observations discarded");}
                // Bound drain work even when the publishing source is busy.
                for _ in 0..4{
                    let Ok(event)=subscription.receiver.try_recv() else{break};
                    match event{
                        Ok(sample) if state.collection_due(channel)=>report.enqueue(mapping,channel,sample,store,state,pin)?,
                        Ok(_) if !state.collection_has_capacity()=>report.failure(mapping,"Observation queue full; retry after upload"),
                        Ok(_)=>{}, // sampling interval
                        Err(error)=>report.failure(mapping,error),
                    }
                }
            }
            if !state.collection_has_capacity(){self.stop();}
            let remaining=until.saturating_duration_since(Instant::now());
            if remaining.is_zero(){break}
            self.runtime.block_on(async{tokio::time::sleep(remaining.min(Duration::from_millis(100))).await;});
        }
        Ok(report)
    }
    fn reconcile(&mut self,state:&State,pin:&VerifyingKey,report:&mut CollectionReport)->Result<(),WindowFailure>{
        let (channels,expires)=state.collection_authorization(pin).map_err(WindowFailure::Authorization)?;
        let capacity=state.collection_has_capacity();
        for (mapping,slot) in self.config.0.iter().zip(&mut self.subscriptions){
            let Some(broker)=&mapping.broker else{continue};
            let channel=match mapping.approved_channel(&channels){
                Ok(Some(channel)) if capacity=>channel,
                Ok(_)=>{*slot=None;continue}
                Err(error)=>{*slot=None;report.failure(mapping,error);continue;}
            };
            if let Some((existing,subscription))=slot{
                if existing==channel && !subscription.finished() && !subscription.expired(){
                    subscription.refresh(expires);
                    continue;
                }
            }
            *slot=Some((channel.clone(),broker.start(&self.runtime,mapping.endpoint,mapping.unit.clone(),expires)));
        }
        Ok(())
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::{io::{Read,Write},net::TcpListener,os::unix::fs::OpenOptionsExt,path::PathBuf,sync::mpsc};
    use crate::edge::{Configuration,DeviceIdentity,SignedConfiguration,observations::ChannelLease};
    use base64::{engine::general_purpose::STANDARD,Engine};
    use p256::ecdsa::{signature::Signer,Signature,SigningKey};
    use jiff::SignedDuration;

    struct TestDirectory(PathBuf);
    impl TestDirectory{
        fn new()->Self{
            let path=std::env::temp_dir().join(format!("axonforge-connectors-{}-{}",std::process::id(),Timestamp::now().as_nanosecond()));
            fs::create_dir(&path).unwrap();
            fs::set_permissions(&path,fs::Permissions::from_mode(0o700)).unwrap();
            Self(path)
        }
        fn mappings(&self,value:serde_json::Value)->PathBuf{
            let path=self.0.join("connectors.json");
            let mut file=fs::OpenOptions::new().mode(0o600).create(true).truncate(true).write(true).open(&path).unwrap();
            serde_json::to_writer(&mut file,&value).unwrap();path
        }
    }
    impl Drop for TestDirectory{fn drop(&mut self){let _=fs::remove_dir_all(&self.0);}}
    fn channel(id:u128,protocol:&str,source:&str)->Channel{
        Channel{id:Uuid::from_u128(id),approved_revision:Uuid::from_u128(100+id),source_kind:"fixture".into(),
            min_interval_seconds:1,protocol:protocol.into(),source_ref:source.into(),unit:"count".into()}
    }
    fn authorization(state:&mut State,key:&SigningKey,channels:Vec<Channel>){
        let now=Timestamp::now();
        let expires_at=now+SignedDuration::from_mins(5);
        let config=Configuration{schema_version:1,identity:state.identity.clone(),mode:"read-only".into(),
            issued_at:now,expires_at,poll_seconds:30,release_id:None,release_sequence:None};
        let payload=serde_json::to_vec(&config).unwrap();
        let sig:Signature=key.sign(&payload);
        state.set_test_authorization(SignedConfiguration{payload:STANDARD.encode(payload),signature:STANDARD.encode(sig.to_bytes())},
            ChannelLease{expires_at,channels});
    }
    fn state(channels:Vec<Channel>)->(State,SigningKey){
        let key=SigningKey::from_slice(&[7;32]).unwrap();
        let identity=DeviceIdentity{device_id:Uuid::from_u128(1),organization_id:Uuid::from_u128(2),
            workspace_id:Uuid::from_u128(3),site_id:Uuid::from_u128(4),generation:1};
        let mut state=State::enrolled("https://localhost/".into(),identity,format!("ad_{}","a".repeat(43)));
        authorization(&mut state,&key,channels);
        (state,key)
    }
    fn mapping(source:&str,endpoint:SocketAddr)->serde_json::Value{
        serde_json::json!({"sourceRef":source,"protocol":"modbus-tcp","sourceKind":"fixture","endpoint":endpoint,
            "unitId":1,"register":10,"scale":1,"unit":"count"})
    }
    fn broker_mapping(source:&str,endpoint:SocketAddr)->serde_json::Value{
        serde_json::json!({"sourceRef":source,"protocol":"mqtt","sourceKind":"fixture","endpoint":endpoint,
            "unit":"count","broker":{"topic":"fixture/count","clientId":"fixture-test"}})
    }
    #[test]
    fn local_mapping_key_is_protocol_and_source_reference(){
        let dir=TestDirectory::new();
        let ep="127.0.0.1:12345".parse().unwrap();
        let m=mapping("same",ep);
        let b=broker_mapping("same",ep);
        assert!(Connectors::load(&dir.mappings(serde_json::json!([m,b]))).is_ok());
        assert!(Connectors::load(&dir.mappings(serde_json::json!([m,m]))).is_err());
        let mut duplicate_client=b.clone();
        duplicate_client["sourceRef"]="other".into();
        assert!(Connectors::load(&dir.mappings(serde_json::json!([b,duplicate_client]))).is_err());
    }
    #[test]
    fn source_failure_does_not_prevent_later_authorized_read_and_persistence(){
        let dir=TestDirectory::new();
        let store=Store::open(&dir.0).unwrap();
        let listener=TcpListener::bind("127.0.0.1:0").unwrap();
        let ep=listener.local_addr().unwrap();
        let unavailable=TcpListener::bind("127.0.0.1:0").unwrap().local_addr().unwrap();
        let worker=std::thread::spawn(move||{
            let (mut socket,_)=listener.accept().unwrap();
            socket.set_read_timeout(Some(Duration::from_secs(2))).unwrap();
            let mut request=[0u8;12];socket.read_exact(&mut request).unwrap();
            assert_eq!(request[6..],[1,4,0,10,0,1]);
            socket.write_all(&[request[0],request[1],0,0,0,5,1,4,2,0,42]).unwrap();
        });
        let mut mismatch=mapping("mismatch",ep);mismatch["unit"]="incorrect".into();
        let connectors=Connectors::load(&dir.mappings(serde_json::json!([mismatch,mapping("unavailable",unavailable),mapping("good",ep)]))).unwrap();
        let (mut state,key)=state(vec![channel(1,"modbus-tcp","mismatch"),channel(2,"modbus-tcp","unavailable"),channel(3,"modbus-tcp","good")]);
        let report=connectors.collect(&store,&mut state,key.verifying_key()).unwrap();
        assert_eq!(report.failures.len(),2);
        assert_eq!(report.failures[0].source_ref,"mismatch");
        assert_eq!(report.failures[1].source_ref,"unavailable");
        assert_eq!(report.collected,1);
        let saved:serde_json::Value=serde_json::from_slice(&fs::read(dir.0.join("state.json")).unwrap()).unwrap();
        assert_eq!(saved["queue"]["pending"][0]["value"],42.0);
        assert_eq!(saved["queue"]["pending"][0]["channelId"],Uuid::from_u128(3).to_string());
        worker.join().unwrap();
    }

    // Independent wire fixture: read CONNECT/SUBSCRIBE and send known MQTT
    // packets. No MQTT publisher or equipment command is added to production.
    fn packet(socket:&mut std::net::TcpStream)->(u8,Vec<u8>){
        let mut header=[0u8;2];socket.read_exact(&mut header).unwrap();
        let mut length=usize::from(header[1]&127);
        let mut more=header[1]&128!=0;let mut shift=7;
        while more{
            let mut byte=[0];socket.read_exact(&mut byte).unwrap();
            length|=usize::from(byte[0]&127)<<shift;shift+=7;more=byte[0]&128!=0;
            assert!(shift<=28);
        }
        let mut body=vec![0;length];socket.read_exact(&mut body).unwrap();
        (header[0],body)
    }
    fn handshake(listener:&TcpListener)->std::net::TcpStream{
        let (mut socket,_)=listener.accept().unwrap();
        socket.set_read_timeout(Some(Duration::from_secs(5))).unwrap();
        assert_eq!(packet(&mut socket).0,0x10);
        socket.write_all(&[0x20,2,0,0]).unwrap();
        let (kind,sub)=packet(&mut socket);
        assert_eq!(kind,0x82);
        assert_eq!(&sub[2..],b"\x00\x0dfixture/count\x01");
        socket.write_all(&[0x90,3,sub[0],sub[1],1]).unwrap();
        socket
    }
    fn publish(socket:&mut std::net::TcpStream,topic:&str,payload:&[u8],retained:bool){
        let mut body=vec![0,topic.len() as u8];body.extend_from_slice(topic.as_bytes());body.extend_from_slice(payload);
        assert!(body.len()<16384);
        let mut header=vec![if retained{0x31}else{0x30}];
        if body.len()<128{header.push(body.len() as u8);}else{header.extend_from_slice(&[((body.len()&127)|128) as u8,(body.len()>>7) as u8]);}
        socket.write_all(&header).unwrap();socket.write_all(&body).unwrap();
    }
    #[test]
    fn persistent_broker_uses_one_subscription_across_windows_and_reconnects(){
        let dir=TestDirectory::new();
        let store=Store::open(&dir.0).unwrap();
        let listener=TcpListener::bind("127.0.0.1:0").unwrap();
        let config=Connectors::load(&dir.mappings(serde_json::json!([broker_mapping("count",listener.local_addr().unwrap())]))).unwrap();
        let (mut state,key)=state(vec![channel(10,"mqtt","count")]);
        let (send,receive)=mpsc::channel();
        let start=Timestamp::now()-SignedDuration::from_secs(10);
        let payload=move|value:i64|serde_json::to_vec(&serde_json::json!({"observedAt":start+SignedDuration::from_secs(value),"value":value,"quality":"uncertain","unit":"count"})).unwrap();
        let worker=std::thread::spawn(move||{
            let mut socket=handshake(&listener);
            publish(&mut socket,"fixture/count",&payload(1),true);
            publish(&mut socket,"fixture/other",&payload(1),false);
            publish(&mut socket,"fixture/count",b"invalid",false);
            publish(&mut socket,"fixture/count",&payload(1),false);
            receive.recv_timeout(Duration::from_secs(5)).unwrap();
            publish(&mut socket,"fixture/count",&payload(1),false); // replay, rejected
            publish(&mut socket,"fixture/count",&payload(2),false);
            receive.recv_timeout(Duration::from_secs(5)).unwrap();
            drop(socket); // must reconnect and explicitly resubscribe
            let mut socket=handshake(&listener);
            publish(&mut socket,"fixture/count",&payload(3),false);
            receive.recv_timeout(Duration::from_secs(10)).unwrap();
            assert_eq!(socket.read(&mut [0u8;1]).unwrap(),0,"session was not closed when authorization disappeared");
        });
        let mut persistent=config.persistent().unwrap();
        let first=persistent.window(&store,&mut state,key.verifying_key(),Duration::from_millis(500)).unwrap();
        assert_eq!(first.collected,1);
        assert_eq!(first.failures.len(),1);
        send.send(()).unwrap();
        let second=persistent.window(&store,&mut state,key.verifying_key(),Duration::from_millis(500)).unwrap();
        assert_eq!(second.collected,1);
        assert_eq!(second.failures.len(),1);
        send.send(()).unwrap();
        let third=persistent.window(&store,&mut state,key.verifying_key(),Duration::from_secs(3)).unwrap();
        assert_eq!(third.collected,1);
        assert_eq!(state.pending_count(),3);
        authorization(&mut state,&key,vec![]);
        persistent.window(&store,&mut state,key.verifying_key(),Duration::from_millis(100)).unwrap();
        send.send(()).unwrap();
        worker.join().unwrap();
        assert_eq!(state.pending_count(),3);
    }
    #[test]
    fn persistent_revision_change_discards_old_session_and_full_queue_stops_acquisition(){
        use crate::edge::observations::MAX_PENDING;
        let dir=TestDirectory::new();
        let store=Store::open(&dir.0).unwrap();
        let listener=TcpListener::bind("127.0.0.1:0").unwrap();
        let config=Connectors::load(&dir.mappings(serde_json::json!([broker_mapping("count",listener.local_addr().unwrap())]))).unwrap();
        let original=channel(10,"mqtt","count");
        let (mut state,key)=state(vec![original.clone()]);
        let (send,receive)=mpsc::channel();
        let (sent,ready)=mpsc::channel();
        let start=Timestamp::now()-SignedDuration::from_secs(10);
        let payload=move|value:i64|serde_json::to_vec(&serde_json::json!({"observedAt":start+SignedDuration::from_secs(value),"value":value,"quality":"uncertain","unit":"count"})).unwrap();
        let worker=std::thread::spawn(move||{
            let mut old=handshake(&listener);
            publish(&mut old,"fixture/count",&payload(1),false);
            receive.recv_timeout(Duration::from_secs(5)).unwrap();
            // Arrives on the old socket while the runtime is paused at an
            // authorization refresh. It must not be interpreted as revision 2.
            publish(&mut old,"fixture/count",&payload(99),false);
            sent.send(()).unwrap();
            // Closing a socket with unread bytes can be EOF or reset.
            match old.read(&mut [0u8;1]){
                Ok(0)=>{},
                Err(error) if error.kind()==std::io::ErrorKind::ConnectionReset=>{},
                other=>panic!("Old subscription not closed: {other:?}"),
            }
            let mut new=handshake(&listener);
            publish(&mut new,"fixture/count",&payload(2),false);
            receive.recv_timeout(Duration::from_secs(10)).unwrap();
            match new.read(&mut [0u8;1]){
                Ok(0)=>{},
                Err(error) if error.kind()==std::io::ErrorKind::ConnectionReset=>{},
                other=>panic!("Full queue subscription not closed: {other:?}"),
            }
            listener.set_nonblocking(true).unwrap();
            assert!(matches!(listener.accept(),Err(e) if e.kind()==std::io::ErrorKind::WouldBlock));
        });
        let mut persistent=config.persistent().unwrap();
        let first=persistent.window(&store,&mut state,key.verifying_key(),Duration::from_secs(1)).unwrap();
        assert_eq!(first.collected,1);
        send.send(()).unwrap();
        ready.recv_timeout(Duration::from_secs(5)).unwrap();
        let mut next=original.clone();
        next.approved_revision=Uuid::from_u128(500);
        authorization(&mut state,&key,vec![next.clone()]);
        let second=persistent.window(&store,&mut state,key.verifying_key(),Duration::from_secs(1)).unwrap();
        assert_eq!(second.collected,1);
        let persisted:serde_json::Value=serde_json::from_slice(&fs::read(dir.0.join("state.json")).unwrap()).unwrap();
        let records=persisted["queue"]["pending"].as_array().unwrap();
        assert_eq!(records[0]["approvedRevision"],original.approved_revision.to_string());
        assert_eq!(records[1]["approvedRevision"],next.approved_revision.to_string());
        assert_eq!(records[1]["value"].as_f64(),Some(2.0));
        for i in 2..MAX_PENDING{
            state.enqueue(&store,key.verifying_key(),Sample{channel_id:next.id,approved_revision:next.approved_revision,
                observed_at:start+SignedDuration::from_secs(i as i64+1),value:i as f64,quality:"uncertain".into()}).unwrap();
        }
        let full=persistent.window(&store,&mut state,key.verifying_key(),Duration::from_millis(300)).unwrap();
        assert_eq!(full.collected,0);
        assert_eq!(state.pending_count(),MAX_PENDING);
        assert!(persistent.subscriptions.iter().all(Option::is_none));
        send.send(()).unwrap();
        worker.join().unwrap();
    }
    #[test]
    fn exact_oem_identity_is_required_and_revision_bound(){
        let o=OemBinding{channel_id:Uuid::from_u128(1),approved_revision:Uuid::from_u128(2),vendor:"OEM".into(),
            product_code:"M1".into(),firmware_revision:"1.2".into(),manual_reference:"manual-4".into()};
        assert!(o.valid());
        use tokio_modbus::prelude::{ConformityLevel,DeviceIdObject};
        let mut response=ReadDeviceIdentificationResponse{read_code:ReadCode::Basic,
            conformity_level:ConformityLevel::try_from_value(0x81).unwrap(),
            more_follows:false,next_object_id:0,device_id_objects:vec![
                DeviceIdObject{id:0,value:b"OEM".as_slice().into()},
                DeviceIdObject{id:1,value:b"M1".as_slice().into()},
                DeviceIdObject{id:2,value:b"1.2".as_slice().into()}]};
        assert!(o.verify(&response).is_ok());
        response.device_id_objects[2].value=b"1.3".as_slice().into();
        assert!(o.verify(&response).is_err());
        response.device_id_objects[2].value=b"1.2".as_slice().into();
        response.more_follows=true; assert!(o.verify(&response).is_err());
        response.more_follows=false;
        response.device_id_objects.pop(); assert!(o.verify(&response).is_err());
        let mut c=super::super::observations::Channel{id:o.channel_id,approved_revision:o.approved_revision,
            source_kind:"measured".into(),min_interval_seconds:1,protocol:"modbus-tcp".into(),source_ref:"approved".into(),unit:"count".into()};
        assert!(o.matches_channel(&c));
        c.approved_revision=Uuid::from_u128(3); assert!(!o.matches_channel(&c));
    }
    #[tokio::test]
    async fn oem_identity_probe_uses_only_modbus_read_device_identification(){
        use std::io::{Read,Write};
        let listener=std::net::TcpListener::bind("127.0.0.1:0").unwrap();
        let endpoint=listener.local_addr().unwrap();
        let server=std::thread::spawn(move||{
            let (mut socket,_)=listener.accept().unwrap();
            socket.set_read_timeout(Some(Duration::from_secs(2))).unwrap();
            let mut request=[0u8;11];
            socket.read_exact(&mut request).unwrap();
            assert_eq!(&request[2..],[0,0,0,5,7,0x2b,0x0e,1,0]);
            let payload=[0x2b,0x0e,1,0x81,0,0,3,0,3,b'O',b'E',b'M',1,2,b'M',b'1',2,3,b'1',b'.',b'2'];
            let mut response=vec![request[0],request[1],0,0,0,(payload.len()+1) as u8,7];
            response.extend(payload);
            socket.write_all(&response).unwrap();
        });
        let o=OemBinding{channel_id:Uuid::from_u128(1),approved_revision:Uuid::from_u128(2),
            vendor:"OEM".into(),product_code:"M1".into(),firmware_revision:"1.2".into(),manual_reference:"manual-4".into()};
        let mut client=tcp::connect_slave(endpoint,Slave(7)).await.unwrap();
        tokio::time::timeout(Duration::from_secs(3),o.identify(&mut client)).await.unwrap().unwrap();
        server.join().unwrap();
    }
    #[test]
    fn register_decoding_is_explicit_bounded_and_finite(){
        assert_eq!(RegisterFormat::U16.decode(&[65535]).unwrap(),65535.0);
        assert_eq!(RegisterFormat::I16.decode(&[65535]).unwrap(),-1.0);
        assert_eq!(RegisterFormat::I32Be.decode(&[0xffff,0xfffe]).unwrap(),-2.0);
        assert_eq!(RegisterFormat::I32Swap.decode(&[0xfffe,0xffff]).unwrap(),-2.0);
        assert_eq!(RegisterFormat::U32Be.decode(&[0x0001,0x0002]).unwrap(),65538.0);
        assert_eq!(RegisterFormat::U32Swap.decode(&[0x0002,0x0001]).unwrap(),65538.0);
        assert_eq!(RegisterFormat::F32Be.decode(&[0x3fc0,0]).unwrap(),1.5);
        assert_eq!(RegisterFormat::F32Swap.decode(&[0,0x3fc0]).unwrap(),1.5);
        assert!(RegisterFormat::F32Be.decode(&[0x7f80,0]).is_err());
        assert!(RegisterFormat::F32Be.decode(&[0x7fc0,0]).is_err());
        assert!(RegisterFormat::I32Be.decode(&[0]).is_err());
        assert!(RegisterFormat::I16.fits(u16::MAX));
        assert!(!RegisterFormat::U32Be.fits(u16::MAX));
    }
}
