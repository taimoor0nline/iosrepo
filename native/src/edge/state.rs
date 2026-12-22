//! Durable local state for one gateway process; OS-specific local protection.
use std::{fs::{self, File}, io::Write, path::{Path, PathBuf}};
use jiff::Timestamp;
use super::platform_store as platform;
use fs2::FileExt;
use serde::{Deserialize, Serialize};
use super::{client::{EdgeClient, Failure, valid_secret}, verify, DeploymentAcknowledgement, DeviceIdentity, Heartbeat, SignedConfiguration,
    observations::{Channel, ChannelLease, Queue, Sample, AcceptFailure, UPLOAD_BATCH, validate_channels}};
const MAX_STATE_BYTES:usize=2*1024*1024;
// Four bounded uploads per authorized cycle; enough to drain the 16 native mappings
// without changing the server batch or request limit.
const MAX_UPLOADS_PER_CYCLE:usize=4;
use p256::ecdsa::VerifyingKey;

#[derive(Serialize,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct State {
    pub identity: DeviceIdentity,
    pub origin: String,
    pub(crate) token: Option<String>,
    pub(crate) sequence: u64,
    pub(crate) configuration: Option<SignedConfiguration>,
    pub(crate) last_issued: Option<Timestamp>,
    #[serde(default)]
    last_release: Option<(u32,uuid::Uuid)>,
    #[serde(default)]
    acknowledged_hash: Option<String>,
    pub(crate) revoked: bool,
    #[serde(default)]
    pub(crate) desktop_trust: Option<DesktopTrust>,
    // Defaults keep existing R06 state files upgrade-compatible.
    #[serde(default)]
    channel_lease: Option<ChannelLease>,
    #[serde(default)]
    queue: Queue,
    #[serde(default)]
    queue_blocked: bool,
}
#[derive(Serialize,Deserialize)]
#[serde(rename_all="camelCase")]
pub(crate) struct DesktopTrust {
    pub key_pem:String,
    pub ca_pem:Option<String>,
}
impl State {
    pub fn enrolled(origin:String, identity:DeviceIdentity,token:String)->Self{
        Self{identity,origin,token:Some(token),sequence:0,configuration:None,last_issued:None,last_release:None,acknowledged_hash:None,revoked:false,desktop_trust:None,channel_lease:None,queue:Queue::default(),queue_blocked:false}
    }
    #[cfg(all(test,unix))]
    pub(crate) fn set_test_authorization(&mut self,configuration:SignedConfiguration,lease:ChannelLease){
        self.configuration=Some(configuration);self.channel_lease=Some(lease);
    }
    pub fn revoked(&self)->bool { self.revoked }
    pub fn pending_count(&self)->usize { self.queue.pending.len() }
    pub fn set_queue_limit(&mut self,store:&Store,limit:usize)->Result<(),&'static str>{
        if self.queue.limit()==limit {return Ok(())}
        self.queue.set_limit(limit)?;store.save(self)
    }
    pub fn queue_status(&self)->serde_json::Value {
        serde_json::json!({"pending":self.queue.pending.len(),"capacity":self.queue.limit(),"blocked":self.queue_blocked,"revoked":self.revoked,
            "remainingCapacity":self.queue.limit()-self.queue.pending.len(),
            "oldestObservedAt":self.queue.pending.iter().map(|o|o.observed_at).min(),
            "maximumSamplesPerCycle":UPLOAD_BATCH*MAX_UPLOADS_PER_CYCLE,
            "reviewable":self.queue.pending.iter().take(UPLOAD_BATCH).map(|o|serde_json::json!({"sequence":o.sequence,"channelId":o.channel_id,"approvedRevision":o.approved_revision,"observedAt":o.observed_at,"quality":o.quality})).collect::<Vec<_>>()})
    }
    pub fn quarantine(&mut self,store:&Store,sequence:u64,reference:&str)->Result<(),&'static str>{
        if !self.queue_blocked && !self.revoked {return Err("Queue is not blocked or revoked")}
        let reference=reference.trim();
        if reference.is_empty()||reference.len()>160||reference.chars().any(char::is_control){return Err("A bounded operator review reference is required")}
        let index=self.queue.pending.iter().take(UPLOAD_BATCH).position(|o|o.sequence==sequence).ok_or("Sequence is not in the reviewable queue head")?;
        let evidence=serde_json::json!({"schemaVersion":1,"kind":"quarantined-observation","identity":&self.identity,"reasonReference":reference,"observation":&self.queue.pending[index]});
        store.archive(sequence,&evidence)?;
        // Archive is durable before removal; a failed save leaves pending evidence intact on disk.
        self.queue.pending.remove(index);
        // The next cycle retries remaining samples; only a full receipt clears a blocked queue.
        if self.queue.pending.is_empty(){self.queue_blocked=false;}
        store.save(self)
    }
    pub fn collection_channels(&self,pin:&VerifyingKey)->Result<Vec<Channel>,&'static str>{
        self.collection_authorization(pin).map(|(channels,_)|channels)
    }
    pub(crate) fn collection_authorization(&self,pin:&VerifyingKey)->Result<(Vec<Channel>,Timestamp),&'static str>{
        let now=Timestamp::now();
        if self.revoked{return Err("Gateway enrollment has been revoked")}
        let config=verify(self.configuration.as_ref().ok_or("Verified configuration unavailable")?,pin,&self.identity,now)?;
        let lease=self.channel_lease.as_ref().filter(|l|l.expires_at>now).ok_or("Approved channel lease unavailable")?;
        Ok((lease.channels.clone(),lease.expires_at.min(config.expires_at)))
    }
    #[cfg(unix)]
    pub(crate) fn collection_has_capacity(&self)->bool {self.queue.pending.len()<self.queue.limit()}
    pub fn collection_due(&self,channel:&Channel)->bool { self.queue.due(channel,Timestamp::now()) }
    pub fn enqueue(&mut self, store:&Store, pin:&VerifyingKey, sample:Sample)->Result<(),&'static str>{
        self.enqueue_classified(store,pin,sample).map_err(AcceptFailure::message)
    }
    pub(crate) fn enqueue_classified(&mut self, store:&Store, pin:&VerifyingKey, sample:Sample)->Result<(),AcceptFailure>{
        let now=Timestamp::now();
        if self.revoked { return Err(AcceptFailure::Authorization("Gateway enrollment has been revoked")); }
        let config=self.configuration.as_ref().ok_or(AcceptFailure::Authorization("Verified configuration unavailable"))?;
        verify(config,pin,&self.identity,now).map_err(AcceptFailure::Authorization)?;
        let lease=self.channel_lease.as_ref().ok_or(AcceptFailure::Authorization("Approved channel lease unavailable"))?;
        self.queue.accept_classified(sample,lease,now)?;
        store.save(self).map_err(AcceptFailure::Global)
    }
}

pub struct Store {
    root:PathBuf,
    _lock:File,
}
impl Store {
    pub fn open(root:&Path)->Result<Self,&'static str>{
        platform::private_directory(root)?;
        let lockpath=root.join("agent.lock");
        if lockpath.exists() { platform::private_file(&lockpath)?; }
        let lock=platform::private_options().read(true).write(true).create(true).truncate(false)
            .open(lockpath).map_err(|_|"Cannot open state lock")?;
        FileExt::try_lock_exclusive(&lock).map_err(|_|"Another gateway process owns this state")?;
        Ok(Self{root:root.to_owned(),_lock:lock})
    }
    pub fn read(&self)->Result<Option<State>,&'static str>{
        let p=self.root.join(platform::STATE_FILE);
        if !p.exists() { return Ok(None); }
        let bytes=platform::read_state(&p,MAX_STATE_BYTES)?;
        let state:State=serde_json::from_slice(&bytes).map_err(|_|"Invalid state format")?;
        if !state.queue.valid() || state.channel_lease.as_ref().is_some_and(|l|!validate_channels(&l.channels)) {
            return Err("Invalid observation queue");
        }
        if state.revoked {if state.token.is_some() || state.configuration.is_some() || state.channel_lease.is_some(){return Err("Invalid revoked state")}}
        else if !state.token.as_deref().is_some_and(|x|valid_secret(x,"ad_")) {return Err("Invalid credential state")}
        Ok(Some(state))
    }
    fn archive(&self,sequence:u64,evidence:&serde_json::Value)->Result<(),&'static str>{
        let directory=self.root.join("quarantine");
        platform::private_directory(&directory)?;
        // New enrollment generations have independent sequences. The archive filename includes the gateway identity hash-free UUID fields from the evidence, with no user-controlled paths.
        let identity=evidence.get("identity").ok_or("Missing archive identity")?;
        let generation=identity.get("generation").and_then(serde_json::Value::as_u64).ok_or("Missing archive generation")?;
        let device=identity.get("deviceId").and_then(serde_json::Value::as_str).and_then(|s|uuid::Uuid::parse_str(s).ok()).ok_or("Missing archive gateway")?;
        let path=directory.join(format!("{device}-{generation}-{sequence}.{}",platform::ARCHIVE_EXTENSION));
        let bytes=serde_json::to_vec(evidence).map_err(|_|"Cannot serialize quarantine evidence")?;
        if path.exists(){let previous=platform::read_state(&path,MAX_STATE_BYTES)?;if previous!=bytes{return Err("Conflicting archive; preserve queue for review")}}
        else {
            let tmp=directory.join(format!(".{}-{}.tmp",std::process::id(),Timestamp::now().as_nanosecond()));
            let result:Result<(),&'static str>=(||{let mut file=platform::private_options().write(true).create_new(true).open(&tmp).map_err(|_|"Cannot create quarantine archive")?;
                file.write_all(&platform::seal(&bytes)?).and_then(|_|file.sync_all()).map_err(|_|"Cannot persist quarantine archive")?;
                platform::replace(&tmp,&path)?;Ok(())})();
            if result.is_err(){let _=fs::remove_file(tmp);}result?;
        }
        platform::sync_directory(&directory)?;
        platform::sync_directory(&self.root)
    }
    pub fn save(&self,state:&State)->Result<(),&'static str>{
        let bytes=serde_json::to_vec(state).map_err(|_|"Cannot serialize state")?;
        if bytes.len()>MAX_STATE_BYTES {return Err("State exceeds size limit")}
        let tmp=self.root.join(format!("state.{}.{}.tmp",std::process::id(),Timestamp::now().as_nanosecond()));
        let result=(||{
            let mut file=platform::private_options().write(true).create_new(true).open(&tmp).map_err(|_|"Cannot create private temporary state")?;
            file.write_all(&platform::seal(&bytes)?).map_err(|_|"Cannot write state")?;
            file.sync_all().map_err(|_|"Cannot persist state")?;
            platform::replace(&tmp,&self.root.join(platform::STATE_FILE))?;
            platform::sync_directory(&self.root)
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
            let valid=state.configuration.as_ref().is_some_and(|c|verify(c,pin,&state.identity,Timestamp::now()).is_ok());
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
    let config=match verify(&envelope,pin,&state.identity,Timestamp::now()) {
        Ok(c) if !state.last_issued.is_some_and(|last| c.issued_at < last)&&
            !state.last_release.is_some_and(|(old_seq,old_id)|
                match (c.release_sequence,c.release_id){
                    (Some(seq),Some(id))=>seq<old_seq||(seq==old_seq&&id!=old_id),
                    _=>true
                })=>c,
        _=>return failed(store,state,pin,Failure::Rejected),
    };
    let acknowledgement=match (config.release_id,config.release_sequence){
        (Some(id),Some(sequence))=>{
            state.last_release=Some((sequence,id));
            let hash=envelope.payload_sha256()?;
            if state.acknowledged_hash.as_ref()==Some(&hash){None}
            else{Some(DeploymentAcknowledgement{release_id:id,release_sequence:sequence,payload_sha256:hash})}
        },
        _=>None,
    };
    state.last_issued=Some(config.issued_at);
    state.configuration=Some(envelope);
    store.save(state)?;
    // Only acknowledge a verified configuration already durably cached for this enrollment.
    if let Some(ack)=acknowledgement{
        if let Err(error)=client.acknowledge_configuration(&token,&ack){return failed(store,state,pin,error)}
        state.acknowledged_hash=Some(ack.payload_sha256);
        store.save(state)?;
    }
    let channels=match client.channels(&token) { Ok(value)=>value, Err(error)=>return failed(store,state,pin,error) };
    state.channel_lease=Some(ChannelLease { expires_at:config.expires_at, channels });
    state.sequence=state.sequence.checked_add(1).filter(|s|*s<=i64::MAX as u64).ok_or("Heartbeat sequence exhausted; issue new enrollment")?;
    store.save(state)?; // Persist sequence before network transmission; lost responses cannot cause a replay.
    let heartbeat=Heartbeat{sequence:state.sequence,sampled_at:Timestamp::now(),
        quality:if state.queue_blocked{"uncertain"}else{"good"},status:if state.queue_blocked{"degraded"}else{"ready"}};
    if let Err(error)=client.heartbeat(&token,&heartbeat){ return failed(store,state,pin,error); }
    for _ in 0..MAX_UPLOADS_PER_CYCLE {
        if state.queue.pending.is_empty(){break}
        // Do not continue sending using an expired authorization lease between batches.
        if !state.channel_lease.as_ref().is_some_and(|l|l.expires_at>Timestamp::now()) {
            return Ok(Outcome::ConfigurationUnavailable);
        }
        let count=state.queue.pending.len().min(UPLOAD_BATCH);
        match client.upload(&token,&state.queue.pending[..count]) {
            Ok(())=>{
                state.queue.pending.drain(..count);
                state.queue_blocked=false;
                // Each complete receipt advances the persisted queue independently.
                store.save(state)?;
            },
            Err(Failure::Rejected)=>{
                state.queue_blocked=true;
                store.save(state)?;
                return Ok(Outcome::QueueBlocked);
            },
            Err(error)=>return failed(store,state,pin,error),
        }
    }
    Ok(Outcome::Online)
}
