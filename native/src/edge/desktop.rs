//! Desktop companion uses the same enrollment, signed configuration, durable
//! queue and upload cycle as the gateway. Fixture inputs and the explicit local
//! read-only RTU collector must match the current approved channel.
use std::{fs::{self, File}, io::Read, path::{Path, PathBuf}};
use chrono::Utc;
use p256::{ecdsa::VerifyingKey, pkcs8::DecodePublicKey};
use serde::Serialize;
use uuid::Uuid;
use super::{client::EdgeClient, observations::{Channel, Sample}, state::{cycle, DesktopTrust, Outcome, State, Store}, DeviceIdentity};

#[derive(Serialize)]
#[serde(rename_all="camelCase")]
pub struct DesktopSnapshot {
    pub identity: Option<DeviceIdentity>,
    pub origin: Option<String>,
    pub revoked: bool,
    pub queue: Option<serde_json::Value>,
    pub fixture_channels: Vec<Channel>,
}
pub struct DesktopRuntime { store: Store }

pub fn default_state_dir() -> Result<PathBuf, &'static str> {
    #[cfg(windows)]
    let base = PathBuf::from(std::env::var_os("LOCALAPPDATA").ok_or("LOCALAPPDATA unavailable")?).join("AxonForge");
    #[cfg(unix)]
    let base = PathBuf::from(std::env::var_os("HOME").ok_or("Home directory unavailable")?).join(".axonforge-desktop");
    if !base.is_absolute() {return Err("User data directory must be absolute");}
    super::platform_store::private_directory(&base)?;
    Ok(base.join("desktop-state"))
}
fn read_public_pem(path: &Path, max: u64) -> Result<String, &'static str> {
    let m=fs::symlink_metadata(path).map_err(|_|"Cannot inspect public trust file")?;
    if !path.is_absolute() || !m.is_file() || m.len()==0 || m.len()>max {return Err("Public trust file must be a bounded absolute regular file");}
    let mut bytes=Vec::new();
    File::open(path).map_err(|_|"Cannot open public trust file")?.take(max+1).read_to_end(&mut bytes).map_err(|_|"Cannot read public trust file")?;
    if bytes.len() as u64>max {return Err("Public trust file exceeds size limit");}
    String::from_utf8(bytes).map_err(|_|"Invalid public trust PEM encoding")
}
fn trust(state: &State) -> Result<(&DesktopTrust,VerifyingKey), &'static str> {
    let settings=state.desktop_trust.as_ref().ok_or("State was not enrolled by the desktop companion")?;
    let pin=VerifyingKey::from_public_key_pem(&settings.key_pem).map_err(|_|"Invalid pinned P-256 public key")?;
    Ok((settings,pin))
}
fn compatible_fixture(channels:&[Channel],id:Uuid,revision:Uuid)->Result<&Channel,&'static str>{
    channels.iter().find(|x|x.id==id&&x.approved_revision==revision&&x.source_kind=="fixture")
        .ok_or("Only an approved fixture channel and current revision can receive simulator samples")
}
impl DesktopRuntime {
    pub fn open(root:&Path)->Result<Self,&'static str>{
        let store=Store::open(root)?;
        if let Some(state)=store.read()? {trust(&state)?;}
        Ok(Self{store})
    }
    pub fn snapshot(&self)->Result<DesktopSnapshot,&'static str>{
        let Some(state)=self.store.read()? else {return Ok(DesktopSnapshot {identity:None,origin:None,revoked:false,queue:None,fixture_channels:vec![]});};
        let (_,pin)=trust(&state)?;
        let channels=state.collection_channels(&pin).unwrap_or_default().into_iter().filter(|c|c.source_kind=="fixture").collect();
        Ok(DesktopSnapshot {identity:Some(state.identity.clone()),origin:Some(state.origin.clone()),revoked:state.revoked(),queue:Some(state.queue_status()),fixture_channels:channels})
    }
    pub fn enroll(&self,origin:&str,key_path:&Path,ca_path:Option<&Path>,code:&str)->Result<(),&'static str>{
        if let Some(state)=self.store.read()? {
            if !state.revoked(){return Err("A live enrollment already exists; revoke it on the server first");}
            if state.pending_count()>0{return Err("Retained observations must be archived for local review before re-enrollment");}
        }
        let key_pem=read_public_pem(key_path,4096)?;
        VerifyingKey::from_public_key_pem(&key_pem).map_err(|_|"Invalid pinned P-256 public key")?;
        let ca_pem=ca_path.map(|p|read_public_pem(p,32768)).transpose()?;
        let client=EdgeClient::new(origin,ca_pem.as_deref().map(str::as_bytes))?;
        let enrolled=client.enroll(code.trim()).map_err(|_|"Enrollment was not accepted")?;
        let mut state=State::enrolled(origin.to_owned(),enrolled.identity,enrolled.device_token);
        state.desktop_trust=Some(DesktopTrust{key_pem,ca_pem});
        self.store.save(&state)
    }
    pub fn synchronize(&self)->Result<Outcome,&'static str>{
        let mut state=self.store.read()?.ok_or("Enroll the desktop agent first")?;
        if state.revoked(){return Ok(Outcome::Revoked);}
        let (settings,pin)=trust(&state)?;
        let client=EdgeClient::new(&state.origin,settings.ca_pem.as_deref().map(str::as_bytes))?;
        cycle(&self.store,&mut state,&client,&pin)
    }
    pub fn queue_fixture(&self,channel_id:Uuid,revision:Uuid,value:f64)->Result<(),&'static str>{
        if !value.is_finite(){return Err("Enter a finite simulated value");}
        let mut state=self.store.read()?.ok_or("Enroll the desktop agent first")?;
        let (_,pin)=trust(&state)?;
        let channels=state.collection_channels(&pin)?;
        let channel=compatible_fixture(&channels,channel_id,revision)?;
        if !state.collection_due(channel){return Err("Channel interval or queue capacity does not permit another sample yet");}
        state.enqueue(&self.store,&pin,Sample{channel_id,approved_revision:revision,observed_at:Utc::now(),value,quality:"good".to_owned()})
    }
    /// The trusted local connector is invoked only after matching the exact
    /// approved channel/revision and checking queue capacity and collection interval.
    /// Its callback performs one bounded read; it must not send equipment commands.
    pub fn collect_rtu<F>(&self, channel_id:Uuid, revision:Uuid, source_ref:&str, source_kind:&str, unit:&str, read:F)->Result<(),&'static str>
    where F:FnOnce()->Result<f64,&'static str>{
        let mut state=self.store.read()?.ok_or("Enroll the desktop agent first")?;
        let (_,pin)=trust(&state)?;
        let channels=state.collection_channels(&pin)?;
        let channel=channels.iter().find(|c|c.id==channel_id&&c.approved_revision==revision&&c.protocol=="modbus-rtu"&&
            c.source_ref==source_ref&&c.source_kind==source_kind&&c.unit==unit)
            .ok_or("RTU mapping does not match an approved channel revision")?;
        if channels.iter().filter(|c|c.source_ref==source_ref&&c.protocol=="modbus-rtu").count()!=1 {
            return Err("Ambiguous RTU mapping");
        }
        if !state.collection_due(channel){return Err("Channel interval or queue capacity does not permit another sample yet");}
        let value=read()?;
        if !value.is_finite(){return Err("Invalid RTU observation");}
        // RTU registers do not provide source time or quality; use receipt UTC
        // and uncertain, not a verified good measurement.
        state.enqueue(&self.store,&pin,Sample{channel_id,approved_revision:revision,observed_at:Utc::now(),value,quality:"uncertain".to_owned()})
    }
    pub fn quarantine(&self,sequence:u64,reference:&str)->Result<(),&'static str>{
        let mut state=self.store.read()?.ok_or("Enroll the desktop agent first")?;
        state.quarantine(&self.store,sequence,reference)
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    fn channel(source:&str)->Channel{
        Channel{id:Uuid::from_u128(1),approved_revision:Uuid::from_u128(2),source_kind:source.into(),min_interval_seconds:5,protocol:"mqtt".into(),source_ref:"fixture.sample".into(),unit:"Cel".into()}
    }
    #[test]
    fn desktop_never_accepts_measured_or_wrong_revision_channel(){
        let fixture=[channel("fixture")];
        assert!(compatible_fixture(&fixture,Uuid::from_u128(1),Uuid::from_u128(2)).is_ok());
        assert!(compatible_fixture(&fixture,Uuid::from_u128(1),Uuid::from_u128(3)).is_err());
        assert!(compatible_fixture(&[channel("measured")],Uuid::from_u128(1),Uuid::from_u128(2)).is_err());
    }
    #[test]
    fn state_credentials_stay_in_os_protected_store_and_are_not_in_snapshot(){
        use p256::{ecdsa::SigningKey,pkcs8::{EncodePublicKey,LineEnding}};
        let root=std::env::temp_dir().join(format!("axonforge-secret-{}-{}",std::process::id(),Utc::now().timestamp_nanos_opt().unwrap()));
        let store=Store::open(&root).unwrap();
        let secret=format!("ad_{}","a".repeat(64));
        let identity=DeviceIdentity{device_id:Uuid::from_u128(1),organization_id:Uuid::from_u128(2),workspace_id:Uuid::from_u128(3),site_id:Uuid::from_u128(4),generation:1};
        let signer=SigningKey::from_slice(&[7u8;32]).unwrap();
        let key_pem=signer.verifying_key().to_public_key_pem(LineEnding::LF).unwrap();
        let mut state=State::enrolled("https://localhost".into(),identity,secret.clone());
        state.desktop_trust=Some(DesktopTrust{key_pem,ca_pem:None});
        store.save(&state).unwrap();
        assert_eq!(store.read().unwrap().unwrap().token.as_deref(),Some(secret.as_str()));
        #[cfg(windows)]
        assert!(!fs::read(root.join("state.dpapi")).unwrap().windows(secret.len()).any(|x|x==secret.as_bytes()));
        drop(store);
        let desktop=DesktopRuntime::open(&root).unwrap();
        assert!(!serde_json::to_string(&desktop.snapshot().unwrap()).unwrap().contains(&secret));
        drop(desktop);
        fs::remove_dir_all(root).unwrap();
    }
    #[test]
    fn durable_state_is_exclusive_and_recovers_after_restart(){
        let root=std::env::temp_dir().join(format!("axonforge-desktop-{}-{}",std::process::id(),Utc::now().timestamp_nanos_opt().unwrap()));
        let runtime=DesktopRuntime::open(&root).unwrap();
        assert!(runtime.snapshot().unwrap().identity.is_none());
        assert!(DesktopRuntime::open(&root).is_err());
        drop(runtime);
        let reopened=DesktopRuntime::open(&root).unwrap();
        assert!(reopened.snapshot().unwrap().identity.is_none());
        drop(reopened);
        fs::remove_dir_all(root).unwrap();
    }
}
