//! Operator-owned read-only device mappings. Never resolve an equipment network
//! endpoint, register or transport credential from SaaS or browser input.
use std::{fs::{self, File}, io::Read, net::SocketAddr, os::unix::fs::PermissionsExt, path::Path, time::Duration};
use chrono::Utc;
use p256::ecdsa::VerifyingKey;
use serde::Deserialize;
use tokio_modbus::{client::{tcp,Reader},Slave};
use super::{observations::Sample,state::{State,Store}};

#[derive(Deserialize)]
#[serde(rename_all="camelCase",deny_unknown_fields)]
struct Mapping {
    source_ref:String,
    protocol:String,
    source_kind:String,
    endpoint:SocketAddr,
    unit_id:u8,
    register:u16,
    scale:f64,
    unit:String,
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
            m.protocol=="modbus-tcp" && matches!(m.source_kind.as_str(),"fixture"|"measured") &&
            !m.source_ref.is_empty() && m.source_ref.len()<=120 &&
            m.source_ref.bytes().all(|b|b.is_ascii_alphanumeric()||matches!(b,b'_'|b'-'|b'.')) &&
            refs.insert(m.source_ref.as_str()) && (1..=247).contains(&m.unit_id) &&
            m.endpoint.port()!=0 && !m.endpoint.ip().is_unspecified() && !m.endpoint.ip().is_multicast() &&
            (m.source_kind!="fixture" || m.endpoint.ip().is_loopback()) &&
            m.scale.is_finite() && m.scale!=0.0 && m.scale.abs()<=1e9 &&
            !m.unit.is_empty() && m.unit.len()<=128) {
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
                channel.source_kind!=mapping.source_kind || channel.unit!=mapping.unit {
                return Err("Local connector provenance/unit or channel mapping mismatch");
            }
            if !state.collection_due(channel) {continue}
            let value=runtime.block_on(async {
                tokio::time::timeout(Duration::from_secs(2),async {
                    let mut client=tcp::connect_slave(mapping.endpoint,Slave(mapping.unit_id)).await.map_err(|_|"Modbus read unavailable")?;
                    let words=client.read_input_registers(mapping.register,1).await
                        .map_err(|_|"Modbus read unavailable")?.map_err(|_|"Modbus device rejected read")?;
                    if words.len()!=1{return Err("Unexpected Modbus response")}
                    let value=f64::from(words[0])*mapping.scale;
                    if !value.is_finite(){return Err("Invalid scaled observation")}
                    Ok(value)
                }).await.map_err(|_|"Modbus read timed out")?
            })?;
            state.enqueue(store,pin,Sample{channel_id:channel.id,approved_revision:channel.approved_revision,
                observed_at:Utc::now(),value,quality:"good".into()})?;
            collected+=1;
        }
        Ok(collected)
    }
}
