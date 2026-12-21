//! Operator-owned read-only device mappings. Never resolve an equipment network
//! endpoint, register or transport credential from SaaS or browser input.
use std::{fs::{self, File}, io::Read, net::SocketAddr, os::unix::fs::PermissionsExt, path::Path, time::Duration};
use jiff::Timestamp;
use p256::ecdsa::VerifyingKey;
use serde::Deserialize;
use tokio_modbus::{client::{tcp,Reader},prelude::{ReadCode,ReadDeviceIdentificationResponse},Slave};
use uuid::Uuid;
use super::{broker::Broker,observations::Sample,state::{State,Store}};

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
        if mappings.len()>16 || !mappings.iter().all(|m|
            matches!(m.protocol.as_str(),"modbus-tcp"|"mqtt"|"opc-ua"|"modbus-rtu") && matches!(m.source_kind.as_str(),"fixture"|"measured") &&
            !m.source_ref.is_empty() && m.source_ref.len()<=120 &&
            m.source_ref.bytes().all(|b|b.is_ascii_alphanumeric()||matches!(b,b'_'|b'-'|b'.')) &&
            refs.insert(m.source_ref.as_str()) &&
            m.endpoint.port()!=0 && !m.endpoint.ip().is_unspecified() && !m.endpoint.ip().is_multicast() &&
            (m.source_kind!="fixture" || m.endpoint.ip().is_loopback()) &&
            (if m.protocol=="modbus-tcp" {m.broker.is_none()&&m.unit_id.is_some_and(|id|(1..=247).contains(&id))&&m.register.is_some_and(|r|m.register_format.unwrap_or_default().fits(r))&&m.scale.is_some_and(|s|s.is_finite()&&s!=0.0&&s.abs()<=1e9)} else {m.unit_id.is_none()&&m.register.is_none()&&m.register_table.is_none()&&m.register_format.is_none()&&m.scale.is_none()&&m.broker.as_ref().is_some_and(|b|b.valid(&m.protocol,&m.source_kind))}) &&
            !m.unit.is_empty() && m.unit.len()<=128 &&
            m.oem.as_ref().is_none_or(|o|m.protocol=="modbus-tcp" && o.valid())) {
            return Err("Invalid or duplicate read-only local connector mapping");
        }
        Ok(Self(mappings))
    }

    pub fn collect(&self,store:&Store,state:&mut State,pin:&VerifyingKey)->Result<usize,&'static str>{
        state.collection_channels(pin)?;
        let runtime=tokio::runtime::Builder::new_current_thread().enable_all().build().map_err(|_|"Cannot start read-only connector runtime")?;
        let mut collected=0;
        for mapping in &self.0 {
            // Recheck capacity, approval and interval before every read, including
            // after earlier mappings queued a sample.
            let channels=state.collection_channels(pin)?;
            let Some(channel)=channels.iter().find(|c|c.source_ref==mapping.source_ref && c.protocol==mapping.protocol) else {continue};
            if channels.iter().filter(|c|c.source_ref==mapping.source_ref && c.protocol==mapping.protocol).count()!=1 ||
                channel.source_kind!=mapping.source_kind || channel.unit!=mapping.unit ||
                mapping.oem.as_ref().is_some_and(|o|!o.matches_channel(channel)) {
                return Err("Local connector provenance/unit or channel mapping mismatch");
            }
            if !state.collection_due(channel) {continue}
            let (observed_at,value,quality)=if let Some(broker)=&mapping.broker {
                let sample=runtime.block_on(async {tokio::time::timeout(Duration::from_secs(3),broker.read(mapping.endpoint,&mapping.unit)).await.map_err(|_|"Broker read timed out")?})?;
                (sample.observed_at,sample.value,sample.quality)
            } else {
            let value=runtime.block_on(async {
                tokio::time::timeout(Duration::from_secs(2),async {
                    let mut client=tcp::connect_slave(mapping.endpoint,Slave(mapping.unit_id.ok_or("Missing Modbus unit")?)).await.map_err(|_|"Modbus read unavailable")?;
                    if let Some(oem)=&mapping.oem {
                        oem.identify(&mut client).await?;
                    }
                    let register=mapping.register.ok_or("Missing Modbus register")?;
                    let format=mapping.register_format.unwrap_or_default();
                    let response=match mapping.register_table.unwrap_or_default() {
                        RegisterTable::Input=>client.read_input_registers(register,format.count()).await,
                        RegisterTable::Holding=>client.read_holding_registers(register,format.count()).await,
                    };
                    let words=response.map_err(|_|"Modbus read unavailable")?.map_err(|_|"Modbus device rejected read")?;
                    let value=format.decode(&words)?*mapping.scale.ok_or("Missing Modbus scale")?;
                    if !value.is_finite(){return Err("Invalid scaled observation")}
                    Ok(value)
                }).await.map_err(|_|"Modbus read timed out")?
            })?;
            (Timestamp::now(),value,if mapping.oem.is_some() {"uncertain".into()} else {"good".into()})
            };
            state.enqueue(store,pin,Sample{channel_id:channel.id,approved_revision:channel.approved_revision,
                observed_at,value,quality})?;
            collected+=1;
        }
        Ok(collected)
    }
}

#[cfg(test)]
mod tests {
    use super::*;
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
