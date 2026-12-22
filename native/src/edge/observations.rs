//! Bounded read-only observation queue. The caller is a trusted local adapter;
//! cloud and browser clients cannot submit to the local queue.
use jiff::{Timestamp, SignedDuration};
use serde::{Deserialize, Serialize};
use uuid::Uuid;

pub const MAX_PENDING: usize = 64;
pub const MAX_QUEUE_LIMIT: usize = 4096;
fn default_limit()->usize { MAX_PENDING }
pub const MAX_CHANNELS: usize = 200;
pub const UPLOAD_BATCH: usize = 10;

#[derive(Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Channel {
    pub id: Uuid,
    pub approved_revision: Uuid,
    pub source_kind: String,
    pub min_interval_seconds: u32,
    #[serde(default)]
    pub protocol: String,
    #[serde(default)]
    pub source_ref: String,
    #[serde(default)]
    pub unit: String,
}

pub fn validate_channels(channels: &[Channel]) -> bool {
    if channels.len() > MAX_CHANNELS { return false; }
    let mut seen = std::collections::HashSet::new();
    channels.iter().all(|c| !c.id.is_nil() && !c.approved_revision.is_nil() &&
        (1..=3600).contains(&c.min_interval_seconds) &&
        matches!(c.source_kind.as_str(),"fixture"|"measured") && seen.insert(c.id))
}

#[derive(Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct ChannelLease {
    pub expires_at: Timestamp,
    pub channels: Vec<Channel>,
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
pub struct Sample {
    pub channel_id: Uuid,
    pub approved_revision: Uuid,
    pub observed_at: Timestamp,
    pub value: f64,
    pub quality: String,
}

#[derive(Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Observation {
    pub channel_id: Uuid,
    pub approved_revision: Uuid,
    pub sequence: u64,
    #[serde(with = "legacy_utc")]
    pub observed_at: Timestamp,
    pub value: f64,
    pub quality: String,
}

#[derive(Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Cursor {
    channel_id: Uuid,
    revision: Uuid,
    observed_at: Timestamp,
}

#[derive(Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Queue {
    pub pending: Vec<Observation>,
    sequence: u64,
    cursors: Vec<Cursor>,
    #[serde(default = "default_limit")]
    limit: usize,
}
impl Default for Queue {
    fn default()->Self { Self {pending:Vec::new(),sequence:0,cursors:Vec::new(),limit:MAX_PENDING} }
}

pub(crate) enum AcceptFailure {
    Source(&'static str),
    Global(&'static str),
    Authorization(&'static str),
}
impl AcceptFailure {
    pub(crate) fn message(self)->&'static str {match self {Self::Source(message)|Self::Global(message)|Self::Authorization(message)=>message}}
}

impl Queue {
    pub fn limit(&self)->usize { self.limit }
    pub fn set_limit(&mut self,limit:usize)->Result<(),&'static str>{
        if !(MAX_PENDING..=MAX_QUEUE_LIMIT).contains(&limit)||limit<self.pending.len(){return Err("Queue limit must be 64–4096 and not below pending count")}
        self.limit=limit;Ok(())
    }
    pub fn due(&self, channel:&Channel, now:Timestamp) -> bool {
        self.pending.len() < self.limit && !self.cursors.iter().any(|c|
            c.channel_id == channel.id && c.revision == channel.approved_revision &&
            now < c.observed_at + SignedDuration::from_secs(channel.min_interval_seconds as i64))
    }

    pub fn accept(&mut self, sample: Sample, lease: &ChannelLease, now: Timestamp) -> Result<(), &'static str> {
        self.accept_classified(sample,lease,now).map_err(AcceptFailure::message)
    }

    pub(crate) fn accept_classified(&mut self, sample: Sample, lease: &ChannelLease, now: Timestamp) -> Result<(), AcceptFailure> {
        if lease.expires_at <= now || !validate_channels(&lease.channels) {
            return Err(AcceptFailure::Authorization("Approved channel lease unavailable"));
        }
        let channel = lease.channels.iter().find(|c| c.id == sample.channel_id &&
            c.approved_revision == sample.approved_revision).ok_or(AcceptFailure::Authorization("Channel revision is not approved for this gateway"))?;
        if self.pending.len() >= self.limit { return Err(AcceptFailure::Global("Observation queue full; retry after upload")); }
        if !sample.value.is_finite() || !matches!(sample.quality.as_str(), "good"|"uncertain"|"bad") ||
            sample.observed_at < now - SignedDuration::from_hours(7 * 24) || sample.observed_at > now + SignedDuration::from_mins(5) {
            return Err(AcceptFailure::Source("Invalid observation envelope"));
        }
        // Use the database's microsecond resolution for the local interval check.
        let observed_at = Timestamp::from_nanosecond(sample.observed_at.as_nanosecond().div_euclid(1000) * 1000).map_err(|_| AcceptFailure::Source("Invalid timestamp"))?;
        if self.cursors.iter().any(|c| c.channel_id == sample.channel_id && c.revision == sample.approved_revision &&
            observed_at < c.observed_at + SignedDuration::from_secs(channel.min_interval_seconds as i64)) {
            return Err(AcceptFailure::Source("Observation is too close to or older than the previous sample"));
        }
        let sequence = self.sequence.checked_add(1).filter(|s| *s <= i64::MAX as u64).ok_or(AcceptFailure::Global("Observation sequence exhausted"))?;
        self.cursors.retain(|c| c.channel_id != sample.channel_id &&
            lease.channels.iter().any(|ch| ch.id == c.channel_id && ch.approved_revision == c.revision));
        self.cursors.push(Cursor { channel_id: sample.channel_id, revision: sample.approved_revision, observed_at });
        self.pending.push(Observation { channel_id: sample.channel_id, approved_revision: sample.approved_revision,
            sequence, observed_at, value: sample.value, quality: sample.quality });
        self.sequence = sequence;
        Ok(())
    }

    pub fn valid(&self) -> bool {
        (MAX_PENDING..=MAX_QUEUE_LIMIT).contains(&self.limit) && self.pending.len() <= self.limit && self.cursors.len() <= MAX_CHANNELS && self.sequence <= i64::MAX as u64 &&
            self.pending.iter().all(|o| o.sequence > 0 && o.sequence <= self.sequence &&
                !o.channel_id.is_nil() && !o.approved_revision.is_nil() && o.value.is_finite() &&
                matches!(o.quality.as_str(),"good"|"uncertain"|"bad")) &&
            self.pending.windows(2).all(|pair| pair[0].sequence < pair[1].sequence)
    }
}

#[derive(Serialize)]
pub struct Batch<'a> {
    pub samples: &'a [Observation],
}

#[derive(Deserialize)]
pub struct Receipt {
    pub accepted: usize,
    pub duplicates: usize,
}

// Keep the previous UTC wire representation (0/3/6/9 fractional digits):
// quarantine retry compares the exact archived bytes, including timestamps.
mod legacy_utc {
    use jiff::Timestamp;
    use serde::{Deserialize, Deserializer, Serializer};

    pub fn serialize<S: Serializer>(time: &Timestamp, serializer: S) -> Result<S::Ok, S::Error> {
        let nanos = time.as_nanosecond().rem_euclid(1_000_000_000);
        let prefix = time.strftime("%Y-%m-%dT%H:%M:%S");
        let value = if nanos == 0 {
            format!("{prefix}Z")
        } else if nanos % 1_000_000 == 0 {
            format!("{prefix}.{:03}Z", nanos / 1_000_000)
        } else if nanos % 1_000 == 0 {
            format!("{prefix}.{:06}Z", nanos / 1_000)
        } else {
            format!("{prefix}.{nanos:09}Z")
        };
        serializer.serialize_str(&value)
    }

    pub fn deserialize<'de, D: Deserializer<'de>>(deserializer: D) -> Result<Timestamp, D::Error> {
        Timestamp::deserialize(deserializer)
    }
}
