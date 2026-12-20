//! Durable local state for one Linux/Unix gateway process. Directory and files are private to the service account.
use std::{fs::{self, DirBuilder, File, OpenOptions}, io::{Read, Write}, os::unix::fs::{DirBuilderExt, OpenOptionsExt, PermissionsExt}, path::{Path, PathBuf}};
use chrono::{DateTime, Utc};
use fs2::FileExt;
use serde::{Deserialize, Serialize};
use super::{client::{EdgeClient, Failure, valid_secret}, verify, DeviceIdentity, Heartbeat, SignedConfiguration};
use p256::ecdsa::VerifyingKey;

#[derive(Serialize,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct State {
    pub identity: DeviceIdentity,
    pub origin: String,
    pub(crate) token: Option<String>,
    pub(crate) sequence: u64,
    pub(crate) configuration: Option<SignedConfiguration>,
    pub(crate) last_issued: Option<DateTime<Utc>>,
    pub(crate) revoked: bool,
}
impl State {
    pub fn enrolled(origin:String, identity:DeviceIdentity,token:String)->Self{
        Self{identity,origin,token:Some(token),sequence:0,configuration:None,last_issued:None,revoked:false}
    }
    pub fn revoked(&self)->bool { self.revoked }
}

pub struct Store {
    root:PathBuf,
    _lock:File,
}
impl Store {
    pub fn open(root:&Path)->Result<Self,&'static str>{
        if !root.exists() {
            DirBuilder::new().mode(0o700).create(root).map_err(|_| "Cannot create private state directory")?;
        }
        let metadata=fs::symlink_metadata(root).map_err(|_|"Cannot inspect state directory")?;
        if !metadata.is_dir() || metadata.permissions().mode()&0o077!=0 {return Err("State directory must be private and not a symlink")}
        let lockpath=root.join("agent.lock");
        if lockpath.exists() { Self::private_file(&lockpath)?; }
        let lock=OpenOptions::new().read(true).write(true).create(true).truncate(false).mode(0o600)
            .open(lockpath).map_err(|_|"Cannot open state lock")?;
        FileExt::try_lock_exclusive(&lock).map_err(|_|"Another gateway process owns this state")?;
        Ok(Self{root:root.to_owned(),_lock:lock})
    }
    fn private_file(path:&Path)->Result<(),&'static str>{
        let m=fs::symlink_metadata(path).map_err(|_|"Cannot inspect state file")?;
        if !m.is_file() || m.permissions().mode()&0o077!=0 {return Err("State file must be private and not a symlink")}
        Ok(())
    }
    pub fn read(&self)->Result<Option<State>,&'static str>{
        let p=self.root.join("state.json");
        if !p.exists() { return Ok(None); }
        Self::private_file(&p)?;
        let mut bytes=Vec::new();
        File::open(p).map_err(|_|"Cannot open state")?.take(65537).read_to_end(&mut bytes).map_err(|_|"Cannot read state")?;
        if bytes.len()>65536 {return Err("Invalid state size")}
        let state:State=serde_json::from_slice(&bytes).map_err(|_|"Invalid state format")?;
        if state.revoked {if state.token.is_some() || state.configuration.is_some(){return Err("Invalid revoked state")}}
        else if !state.token.as_deref().is_some_and(|x|valid_secret(x,"ad_")) {return Err("Invalid credential state")}
        Ok(Some(state))
    }
    pub fn save(&self,state:&State)->Result<(),&'static str>{
        let bytes=serde_json::to_vec(state).map_err(|_|"Cannot serialize state")?;
        if bytes.len()>65536 {return Err("State exceeds size limit")}
        let tmp=self.root.join(format!("state.{}.{}.tmp",std::process::id(),Utc::now().timestamp_nanos_opt().unwrap_or(0)));
        let result=(||{
            let mut file=OpenOptions::new().write(true).create_new(true).mode(0o600).open(&tmp).map_err(|_|"Cannot create private temporary state")?;
            file.write_all(&bytes).map_err(|_|"Cannot write state")?;
            file.sync_all().map_err(|_|"Cannot persist state")?;
            fs::rename(&tmp,self.root.join("state.json")).map_err(|_|"Cannot replace state")?;
            File::open(&self.root).and_then(|d|d.sync_all()).map_err(|_|"Cannot persist state directory")
        })();
        if result.is_err(){let _=fs::remove_file(tmp);}
        result
    }
}
#[derive(Copy,Clone,PartialEq,Eq)]
pub enum Outcome { Online, Offline, Revoked, ConfigurationUnavailable }
impl Outcome {
    pub fn label(self)->&'static str{
        match self{Self::Online=>"online",Self::Offline=>"offline",Self::Revoked=>"revoked",Self::ConfigurationUnavailable=>"configuration-unavailable"}
    }
}
fn failed(store:&Store,state:&mut State,pin:&VerifyingKey,error:Failure)->Result<Outcome,&'static str>{
    match error {
        Failure::Revoked=>{
            state.revoked=true; state.token=None; state.configuration=None;
            store.save(state)?;Ok(Outcome::Revoked)
        }
        Failure::Offline=>{
            let valid=state.configuration.as_ref().is_some_and(|c|verify(c,pin,&state.identity,Utc::now()).is_ok());
            Ok(if valid{Outcome::Offline}else{Outcome::ConfigurationUnavailable})
        }
        Failure::Rejected=>{
            state.configuration=None;store.save(state)?;Ok(Outcome::ConfigurationUnavailable)
        }
    }
}

/// A cycle refreshes the signed configuration first and reports only gateway readiness.
/// No machine observation is generated until a verified connector is added in R07.
pub fn cycle(store:&Store,state:&mut State,client:&EdgeClient,pin:&VerifyingKey)->Result<Outcome,&'static str>{
    if state.revoked{return Ok(Outcome::Revoked)}
    let token=state.token.clone().ok_or("Device is not enrolled")?;
    let envelope=match client.configuration(&token){Ok(x)=>x,Err(e)=>return failed(store,state,pin,e)};
    let config=match verify(&envelope,pin,&state.identity,Utc::now()) {
        Ok(c) if !state.last_issued.is_some_and(|last| c.issued_at < last)=>c,
        _=>return failed(store,state,pin,Failure::Rejected),
    };
    state.last_issued=Some(config.issued_at);
    state.configuration=Some(envelope);
    state.sequence=state.sequence.checked_add(1).filter(|s|*s<=i64::MAX as u64).ok_or("Heartbeat sequence exhausted; issue new enrollment")?;
    store.save(state)?; // Persist sequence before network transmission; lost responses cannot cause a replay.
    let heartbeat=Heartbeat{sequence:state.sequence,sampled_at:Utc::now(),quality:"good",status:"ready"};
    match client.heartbeat(&token,&heartbeat){Ok(())=>Ok(Outcome::Online),Err(e)=>failed(store,state,pin,e)}
}
