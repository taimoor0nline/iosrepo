//! Versioned management-plane contract. No industrial device commands or protocol clients.
use base64::{engine::general_purpose::STANDARD, Engine as _};
use jiff::{Timestamp, SignedDuration};
use p256::ecdsa::{signature::Verifier, Signature, VerifyingKey};
use serde::{Deserialize, Serialize};
use uuid::Uuid;

pub mod client;
pub mod observations;
#[cfg(unix)]
pub mod connectors;
#[cfg(unix)]
mod broker;
#[cfg(any(unix,windows))]
mod platform_store;
#[cfg(any(unix,windows))]
pub mod state;
#[cfg(any(unix,windows))]
pub mod desktop;
#[cfg(unix)]
pub mod artifacts;

#[derive(Clone, Debug, Serialize, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub struct DeviceIdentity {
    pub device_id: Uuid,
    pub organization_id: Uuid,
    pub workspace_id: Uuid,
    pub site_id: Uuid,
    pub generation: u32,
}

#[derive(Clone, Debug, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Configuration {
    pub schema_version: u32,
    #[serde(flatten)]
    pub identity: DeviceIdentity,
    pub mode: String,
    pub issued_at: Timestamp,
    pub expires_at: Timestamp,
    pub poll_seconds: u32,
}

#[derive(Clone, Debug, Serialize, Deserialize)]
pub struct SignedConfiguration {
    pub payload: String,
    pub signature: String,
}

/// The bytes, rather than a re-serialized JSON object, are signed by the server.
pub fn verify(
    envelope: &SignedConfiguration,
    pin: &VerifyingKey,
    identity: &DeviceIdentity,
    now: Timestamp,
) -> Result<Configuration, &'static str> {
    if envelope.payload.len() > 16384 || envelope.signature.len() > 128 {
        return Err("Configuration envelope too large");
    }
    let bytes = STANDARD.decode(&envelope.payload).map_err(|_| "Invalid payload encoding")?;
    let raw = STANDARD.decode(&envelope.signature).map_err(|_| "Invalid signature encoding")?;
    let signature = Signature::from_slice(&raw).map_err(|_| "Invalid signature")?;
    pin.verify(&bytes,&signature).map_err(|_| "Configuration signature verification failed")?;
    let config: Configuration = serde_json::from_slice(&bytes).map_err(|_| "Invalid configuration")?;
    if config.schema_version != 1 || config.identity != *identity || identity.generation == 0 ||
        identity.device_id.is_nil() || identity.organization_id.is_nil() ||
        identity.workspace_id.is_nil() || identity.site_id.is_nil() ||
        config.mode != "read-only" || config.poll_seconds != 30 ||
        config.issued_at > now + SignedDuration::from_mins(5) || config.expires_at <= now ||
        config.expires_at <= config.issued_at || config.expires_at-config.issued_at > SignedDuration::from_hours(24)
    {
        return Err("Configuration violates identity, mode or validity constraints");
    }
    Ok(config)
}

#[derive(Serialize)]
#[serde(rename_all="camelCase")]
pub struct Heartbeat {
    pub sequence: u64,
    pub sampled_at: Timestamp,
    pub quality: &'static str,
    pub status: &'static str,
}
