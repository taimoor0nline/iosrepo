//! Durable local state for one Linux/Unix gateway process. Directory and files are private to the service account.
use std::{fs::{self, DirBuilder, File, OpenOptions}, io::{Read, Write}, os::unix::fs::{DirBuilderExt, OpenOptionsExt, PermissionsExt}, path::{Path, PathBuf}};
use chrono::{DateTime, Utc};
use fs2::FileExt;
use serde::{Deserialize, Serialize};
use super::{client::{EdgeClient, Failure, valid_secret}, verify, DeviceIdentity, Heartbeat, SignedConfiguration,
    observations::{Channel, ChannelLease, Queue, Sample, UPLOAD_BATCH, validate_channels}};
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
    // Defaults keep existing R06 state files upgrade-compatible.
    #[serde(default)]
    channel_lease: Option<ChannelLease>,
    #[serde(default)]
    queue: Queue,
    #[serde(default)]
    queue_blocked: bool,
}
impl State {
    pub fn enrolled(origin:String, identity:DeviceIdentity,token:String)->Self{
        Self{identity,origin,token:Some(token),sequence:0,configuration:None,last_issued:None,revoked:false,channel_lease:None,queue:Queue::default(),queue_blocked:false}
    }
    pub fn revoked(&self)->bool { self.revoked }
    pub fn pending_count(&self)->usize { self.queue.pending.len() }
    pub fn collection_channels(&self,pin:&VerifyingKey)->Result<Vec<Channel>,&'static str>{
        let now=Utc::now();
        if self.revoked{return Err("Gateway enrollment has been revoked")}
        verify(self.configuration.as_ref().ok_or("Verified configuration unavailable")?,pin,&self.identity,now)?;
        let lease=self.channel_lease.as_ref().filter(|l|l.expires_at>now).ok_or("Approved channel lease unavailable")?;
        Ok(lease.channels.clone())
    }
    pub fn collection_due(&self,channel:&Channel)->bool { self.queue.due(channel,Utc::now()) }
    pub fn enqueue(&mut self, store:&Store, pin:&VerifyingKey, sample:Sample)->Result<(),&'static str>{
        let now=Utc::now();
        if self.revoked { return Err("Gateway enrollment has been revoked"); }
        let config=self.configuration.as_ref().ok_or("Verified configuration unavailable")?;
        verify(config,pin,&self.identity,now)?;
        let lease=self.channel_lease.as_ref().ok_or("Approved channel lease unavailable")?;
        self.queue.accept(sample,lease,now)?;
        store.save(self)
    }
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
        File::open(p).map_err(|_|"Cannot open state")?.take(131073).read_to_end(&mut bytes).map_err(|_|"Cannot read state")?;
        if bytes.len()>131072 {return Err("Invalid state size")}
        let state:State=serde_json::from_slice(&bytes).map_err(|_|"Invalid state format")?;
        if !state.queue.valid() || state.channel_lease.as_ref().is_some_and(|l|!validate_channels(&l.channels)) {
            return Err("Invalid observation queue");
        }
        if state.revoked {if state.token.is_some() || state.configuration.is_some() || state.channel_lease.is_some(){return Err("Invalid revoked state")}}
        else if !state.token.as_deref().is_some_and(|x|valid_secret(x,"ad_")) {return Err("Invalid credential state")}
        Ok(Some(state))
    }
    pub fn save(&self,state:&State)->Result<(),&'static str>{
        let bytes=serde_json::to_vec(state).map_err(|_|"Cannot serialize state")?;
        if bytes.len()>131072 {return Err("State exceeds size limit")}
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
pub enum Outcome { Online, Offline, Revoked, ConfigurationUnavailable, QueueBlocked }
impl Outcome {
    pub fn label(self)->&'static str{
        match self{Self::Online=>"online",Self::Offline=>"offline",Self::Revoked=>"revoked",Self::ConfigurationUnavailable=>"configuration-unavailable",Self::QueueBlocked=>"queue-blocked"}
    }
}
fn failed(store:&Store,state:&mut State,pin:&VerifyingKey,error:Failure)->Result<Outcome,&'static str>{
    match error {
        Failure::Revoked=>{
            state.revoked=true; state.token=None; state.configuration=None; state.channel_lease=None;
            store.save(state)?;Ok(Outcome::Revoked)
        }
        Failure::Offline=>{
            let valid=state.configuration.as_ref().is_some_and(|c|verify(c,pin,&state.identity,Utc::now()).is_ok());
            Ok(if valid{Outcome::Offline}else{Outcome::ConfigurationUnavailable})
        }
        Failure::Rejected=>{
            state.configuration=None;state.channel_lease=None;store.save(state)?;Ok(Outcome::ConfigurationUnavailable)
        }
    }
}

/// A cycle refreshes authorization, sends gateway readiness and drains at most
/// one bounded observation batch. The agent never generates a measured sample.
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
    store.save(state)?;
    let channels=match client.channels(&token) { Ok(value)=>value, Err(error)=>return failed(store,state,pin,error) };
    state.channel_lease=Some(ChannelLease { expires_at:config.expires_at, channels });
    state.sequence=state.sequence.checked_add(1).filter(|s|*s<=i64::MAX as u64).ok_or("Heartbeat sequence exhausted; issue new enrollment")?;
    store.save(state)?; // Persist sequence before network transmission; lost responses cannot cause a replay.
    let heartbeat=Heartbeat{sequence:state.sequence,sampled_at:Utc::now(),
        quality:if state.queue_blocked{"uncertain"}else{"good"},status:if state.queue_blocked{"degraded"}else{"ready"}};
    if let Err(error)=client.heartbeat(&token,&heartbeat){ return failed(store,state,pin,error); }
    if state.queue.pending.is_empty(){ return Ok(Outcome::Online); }
    let count=state.queue.pending.len().min(UPLOAD_BATCH);
    match client.upload(&token,&state.queue.pending[..count]) {
        Ok(())=>{
            state.queue.pending.drain(..count);
            state.queue_blocked=false;
            store.save(state)?;
            Ok(Outcome::Online)
        },
        Err(Failure::Rejected)=>{
            // A retired revision, time-window violation or other nonretryable response
            // cannot silently discard samples or be reported as successful.
            state.queue_blocked=true;
            store.save(state)?;
            Ok(Outcome::QueueBlocked)
        },
        Err(error)=>failed(store,state,pin,error),
    }
}
