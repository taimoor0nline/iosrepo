//! Read-only MQTT ingestion of normalized source envelopes. A site-owned gateway
//! may bridge its approved OPC UA or RTU measurement into this exact contract.
use std::{fs::{self,File},io::Read,net::SocketAddr,os::unix::fs::{MetadataExt,PermissionsExt},path::{Path,PathBuf},time::Duration,sync::{Arc,atomic::{AtomicI64,AtomicU64,Ordering},mpsc::{self,Receiver,SyncSender,TrySendError}}};
use jiff::Timestamp;
use rumqttc::{AsyncClient,Event,EventLoop,Incoming,MqttOptions,QoS,SubscribeReasonCode,Transport,TlsConfiguration,tokio_native_tls::native_tls::{Certificate,Protocol,TlsConnector}};
use serde::Deserialize;

#[derive(Clone,Deserialize)]
#[serde(rename_all="camelCase",deny_unknown_fields)]
pub struct Broker {
    topic:String,
    client_id:String,
    #[serde(default)]
    ca_file:Option<PathBuf>,
    #[serde(default)]
    credentials_file:Option<PathBuf>,
    #[serde(default)]
    gateway_reference:Option<String>,
}
#[derive(Deserialize)]
#[serde(rename_all="camelCase",deny_unknown_fields)]
struct Credentials {username:String,password:String}
#[derive(Deserialize)]
#[serde(rename_all="camelCase",deny_unknown_fields)]
pub struct BrokerObservation {pub observed_at:Timestamp,pub value:f64,pub quality:String,pub unit:String}
fn private_bytes(path:&Path,max:usize)->Result<Vec<u8>,&'static str>{
    if !path.is_absolute(){return Err("Broker credential/CA files require absolute paths")}
    let meta=fs::symlink_metadata(path).map_err(|_|"Cannot inspect broker configuration")?;
    if !meta.is_file()||meta.permissions().mode()&0o077!=0{return Err("Broker credential/CA files must be private regular files")}
    let file=File::open(path).map_err(|_|"Cannot open broker configuration")?;
    let opened=file.metadata().map_err(|_|"Cannot inspect opened broker configuration")?;
    // Recheck the actual descriptor before reading any contents; do not use
    // metadata belonging to a path that was replaced after inspection.
    if !opened.is_file()||opened.permissions().mode()&0o077!=0||opened.dev()!=meta.dev()||opened.ino()!=meta.ino(){
        return Err("Broker configuration changed during open")
    }
    let mut bytes=Vec::new();file.take((max+1) as u64).read_to_end(&mut bytes).map_err(|_|"Cannot read broker configuration")?;
    if bytes.is_empty()||bytes.len()>max{return Err("Invalid broker configuration size")};Ok(bytes)
}
// Parse only explicit PEM certificates. No platform/system roots are consulted
// and neither certificate nor endpoint verification may be disabled.
fn broker_tls(pem:&[u8])->Result<Transport,&'static str>{
    let text=std::str::from_utf8(pem).map_err(|_|"Invalid broker CA PEM")?;
    let mut builder=TlsConnector::builder();
    builder.disable_built_in_roots(true).min_protocol_version(Some(Protocol::Tlsv12))
        .danger_accept_invalid_certs(false).danger_accept_invalid_hostnames(false);
    let mut current:Option<String>=None;
    let mut count=0;
    for line in text.lines().map(str::trim).filter(|line|!line.is_empty()){
        match line{
            "-----BEGIN CERTIFICATE-----" if current.is_none()=>{
                current=Some(line.to_owned()+"\n");
            }
            "-----END CERTIFICATE-----"=>{
                let mut cert=current.take().ok_or("Malformed broker CA PEM")?;
                cert.push_str(line);cert.push('\n');
                count+=1;
                if count>32{return Err("Too many broker CA certificates")}
                builder.add_root_certificate(Certificate::from_pem(cert.as_bytes()).map_err(|_|"Invalid broker CA certificate")?);
            }
            "-----BEGIN CERTIFICATE-----"=>return Err("Malformed broker CA PEM"),
            _=>{
                let cert=current.as_mut().ok_or("Unexpected broker CA PEM data")?;
                if !line.bytes().all(|b|b.is_ascii_alphanumeric()||matches!(b,b'+'|b'/'|b'=')){
                    return Err("Invalid broker CA PEM encoding")
                }
                cert.push_str(line);cert.push('\n');
            }
        }
    }
    if current.is_some()||count==0{return Err("Incomplete or empty broker CA PEM")}
    let tls=builder.build().map_err(|_|"Cannot configure broker TLS")?;
    Ok(Transport::tls_with_config(TlsConfiguration::NativeConnector(tls)))
}
impl Broker {
    pub fn valid(&self,protocol:&str,source_kind:&str)->bool {
        let bounded=|s:&str,n:usize|!s.is_empty()&&s.len()<=n&&!s.chars().any(char::is_control);
        bounded(&self.topic,256)&&!self.topic.starts_with('$')&&!self.topic.contains('#')&&!self.topic.contains('+')&&
        bounded(&self.client_id,64)&& self.client_id.bytes().all(|b|b.is_ascii_alphanumeric()||matches!(b,b'-'|b'_'))&&
        (self.credentials_file.is_none()||self.ca_file.is_some())&&
        (source_kind=="fixture" || (self.ca_file.is_some()&&self.credentials_file.is_some()))&&
        (protocol=="mqtt" || self.gateway_reference.as_ref().is_some_and(|r|bounded(r,120)))
    }
    pub fn client_id(&self)->&str {&self.client_id}
    async fn connect(&self,endpoint:SocketAddr)->Result<(AsyncClient,EventLoop),&'static str>{
        let mut options=MqttOptions::new(self.client_id.clone(),endpoint.ip().to_string(),endpoint.port());
        options.set_clean_session(true).set_keep_alive(Duration::from_secs(60)).set_max_packet_size(4096,4096);
        if let Some(ca)=&self.ca_file {options.set_transport(broker_tls(&private_bytes(ca,65536)?)?);}
        if let Some(path)=&self.credentials_file {
            if self.ca_file.is_none(){return Err("Broker credentials require TLS")}
            let c:Credentials=serde_json::from_slice(&private_bytes(path,4096)?).map_err(|_|"Invalid broker credential file")?;
            if c.username.is_empty()||c.username.len()>256||c.password.is_empty()||c.password.len()>1024{return Err("Invalid broker credentials")}
            options.set_credentials(c.username,c.password);
        }
        let (client,events)=AsyncClient::new(options,4);
        client.subscribe(self.topic.clone(),QoS::AtLeastOnce).await.map_err(|_|"Broker subscription unavailable")?;
        Ok((client,events))
    }
    fn observation(&self,event:Event,unit:&str)->Result<Option<BrokerObservation>,&'static str>{
        let Event::Incoming(Incoming::Publish(message))=event else{return Ok(None)};
        if message.topic!=self.topic||message.retain{return Ok(None)}
        if message.payload.len()>1024 {return Err("Broker observation exceeds size limit")}
        let observation:BrokerObservation=serde_json::from_slice(&message.payload).map_err(|_|"Invalid broker observation")?;
        if observation.unit!=unit||!observation.value.is_finite()||!matches!(observation.quality.as_str(),"good"|"uncertain"|"bad"){return Err("Broker observation unit/value/quality mismatch")}
        Ok(Some(observation))
    }
    fn subscribed_observation(&self,event:Event,unit:&str,subscribed:&mut bool)->Result<Option<BrokerObservation>,&'static str>{
        if let Event::Incoming(Incoming::SubAck(ack))=&event{
            if !matches!(ack.return_codes.as_slice(),[SubscribeReasonCode::Success(_)]){
                *subscribed=false;
                return Err("Broker subscription rejected")
            }
            *subscribed=true;
            return Ok(None)
        }
        if *subscribed {self.observation(event,unit)} else {Ok(None)}
    }
    pub async fn read(&self,endpoint:SocketAddr,unit:&str)->Result<BrokerObservation,&'static str>{
        let (_client,mut events)=self.connect(endpoint).await?;
        let mut subscribed=false;
        loop{
            let event=events.poll().await.map_err(|_|"Broker read unavailable")?;
            if let Some(sample)=self.subscribed_observation(event,unit,&mut subscribed)? {return Ok(sample)}
        }
    }
    pub fn start(&self,runtime:&tokio::runtime::Runtime,endpoint:SocketAddr,unit:String,expires:Timestamp)->Subscription{
        let (sender,receiver)=mpsc::sync_channel(4);
        let deadline=Arc::new(AtomicI64::new(expires.as_second()));
        let dropped=Arc::new(AtomicU64::new(0));
        let broker=self.clone();
        let task=runtime.spawn(broker.subscribe(endpoint,unit,Arc::clone(&deadline),sender,Arc::clone(&dropped)));
        Subscription{deadline,task,receiver,dropped}
    }
    async fn subscribe(self,endpoint:SocketAddr,unit:String,deadline:Arc<AtomicI64>,sender:SyncSender<BrokerEvent>,dropped:Arc<AtomicU64>){
        let authorized=||Timestamp::now().as_second()<deadline.load(Ordering::Relaxed);
        while authorized(){
            let result=async {
                let (_client,mut events)=self.connect(endpoint).await?;
                let mut subscribed=false;
                while authorized(){
                    let event=events.poll().await.map_err(|_|"Broker read unavailable")?;
                    if !authorized(){return Ok(())}
                    match self.subscribed_observation(event,&unit,&mut subscribed){
                        Ok(None)=>{},
                        Ok(Some(sample))=>offer(&sender,&dropped,Ok(sample)),
                        Err(error) if !subscribed=>return Err(error),
                        Err(error)=>offer(&sender,&dropped,Err(error)),
                    }
                }
                Ok(())
            }.await;
            if let Err(error)=result{offer(&sender,&dropped,Err(error));}
            // Rebuild a clean session and re-read private TLS files on reconnect.
            // No broker-held persistent subscription or wildcard is requested.
            tokio::time::sleep(Duration::from_secs(2)).await;
        }
    }
}

pub type BrokerEvent=Result<BrokerObservation,&'static str>;
fn offer(sender:&SyncSender<BrokerEvent>,dropped:&AtomicU64,event:BrokerEvent){
    match sender.try_send(event){
        Ok(())|Err(TrySendError::Disconnected(_))=>{},
        Err(TrySendError::Full(_))=>{dropped.fetch_add(1,Ordering::Relaxed);},
    }
}
pub struct Subscription{
    deadline:Arc<AtomicI64>,
    task:tokio::task::JoinHandle<()>,
    pub receiver:Receiver<BrokerEvent>,
    dropped:Arc<AtomicU64>,
}
impl Subscription{
    pub fn refresh(&self,expires:Timestamp){self.deadline.store(expires.as_second(),Ordering::Relaxed);}
    pub fn dropped(&self)->u64 {self.dropped.swap(0,Ordering::Relaxed)}
    pub fn expired(&self)->bool {Timestamp::now().as_second()>=self.deadline.load(Ordering::Relaxed)}
    pub fn finished(&self)->bool {self.task.is_finished()}
}
impl Drop for Subscription{
    fn drop(&mut self){self.task.abort();}
}

#[cfg(test)]
mod tests {
    use super::*;
    fn broker(topic:&str)->Broker {
        Broker{topic:topic.into(),client_id:"fixture-01".into(),ca_file:None,credentials_file:None,gateway_reference:None}
    }
    #[test]
    fn invalid_broker_ca_pem_is_rejected(){
        for invalid in [b"".as_slice(),b"-----BEGIN CERTIFICATE-----\nAAAA\n".as_slice(),
            b"-----END CERTIFICATE-----\n".as_slice(),b"-----BEGIN CERTIFICATE-----\nAAAA\n-----END CERTIFICATE-----\n".as_slice()] {
            assert!(broker_tls(invalid).is_err());
        }
    }
    #[test]
    fn exact_fixture_topic_and_bridge_reference_required(){
        assert!(broker("site/temperature").valid("mqtt","fixture"));
        assert!(!broker("site/#").valid("mqtt","fixture"));
        assert!(!broker("site/+").valid("mqtt","fixture"));
        assert!(!broker("site/temperature").valid("mqtt","measured"));
        let mut b=broker("site/temperature");
        assert!(!b.valid("opc-ua","fixture"));
        b.gateway_reference=Some("site-approved-gateway".into());
        assert!(b.valid("opc-ua","fixture"));
        b.credentials_file=Some("/private/credentials.json".into());
        assert!(!b.valid("mqtt","fixture"));
        b.ca_file=Some("/private/ca.pem".into());
        assert!(b.valid("mqtt","fixture"));
        assert!(b.valid("mqtt","measured"));
    }
}
