//! Read-only MQTT ingestion of normalized source envelopes. A site-owned gateway
//! may bridge its approved OPC UA or RTU measurement into this exact contract.
use std::{fs::{self,File},io::Read,net::SocketAddr,os::unix::fs::{MetadataExt,PermissionsExt},path::{Path,PathBuf},time::Duration};
use chrono::{DateTime,Utc};
use rumqttc::{AsyncClient,Event,Incoming,MqttOptions,QoS,Transport};
use serde::Deserialize;

#[derive(Deserialize)]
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
pub struct BrokerObservation {pub observed_at:DateTime<Utc>,pub value:f64,pub quality:String,pub unit:String}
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
impl Broker {
    pub fn valid(&self,protocol:&str,source_kind:&str)->bool {
        let bounded=|s:&str,n:usize|!s.is_empty()&&s.len()<=n&&!s.chars().any(char::is_control);
        bounded(&self.topic,256)&&!self.topic.starts_with('$')&&!self.topic.contains('#')&&!self.topic.contains('+')&&
        bounded(&self.client_id,64)&& self.client_id.bytes().all(|b|b.is_ascii_alphanumeric()||matches!(b,b'-'|b'_'))&&
        (self.credentials_file.is_none()||self.ca_file.is_some())&&
        (source_kind=="fixture" || (self.ca_file.is_some()&&self.credentials_file.is_some()))&&
        (protocol=="mqtt" || self.gateway_reference.as_ref().is_some_and(|r|bounded(r,120)))
    }
    pub async fn read(&self,endpoint:SocketAddr,unit:&str)->Result<BrokerObservation,&'static str>{
        let mut options=MqttOptions::new(self.client_id.clone(),endpoint.ip().to_string(),endpoint.port());
        options.set_clean_session(true).set_keep_alive(Duration::from_secs(5)).set_max_packet_size(4096,4096);
        if let Some(ca)=&self.ca_file {options.set_transport(Transport::tls(private_bytes(ca,65536)?,None,None));}
        if let Some(path)=&self.credentials_file {
            if self.ca_file.is_none(){return Err("Broker credentials require TLS")}
            let c:Credentials=serde_json::from_slice(&private_bytes(path,4096)?).map_err(|_|"Invalid broker credential file")?;
            if c.username.is_empty()||c.username.len()>256||c.password.is_empty()||c.password.len()>1024{return Err("Invalid broker credentials")}
            options.set_credentials(c.username,c.password);
        }
        let (client,mut events)=AsyncClient::new(options,4);
        client.subscribe(self.topic.clone(),QoS::AtLeastOnce).await.map_err(|_|"Broker subscription unavailable")?;
        loop {
            if let Event::Incoming(Incoming::Publish(message))=events.poll().await.map_err(|_|"Broker read unavailable")? {
                if message.topic!=self.topic||message.retain{continue}
                if message.payload.len()>1024 {return Err("Broker observation exceeds size limit")}
                let observation:BrokerObservation=serde_json::from_slice(&message.payload).map_err(|_|"Invalid broker observation")?;
                if observation.unit!=unit||!observation.value.is_finite()||!matches!(observation.quality.as_str(),"good"|"uncertain"|"bad"){return Err("Broker observation unit/value/quality mismatch")}
                return Ok(observation)
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    fn broker(topic:&str)->Broker {
        Broker{topic:topic.into(),client_id:"fixture-01".into(),ca_file:None,credentials_file:None,gateway_reference:None}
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
