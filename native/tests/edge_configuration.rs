use base64::{engine::general_purpose::STANDARD, Engine as _};
use jiff::{Timestamp, SignedDuration};
use p256::ecdsa::{signature::Signer, Signature, SigningKey};
use robotics_engine::edge::{verify, Configuration, DeviceIdentity, SignedConfiguration};
use uuid::Uuid;

fn identity() -> DeviceIdentity {
    DeviceIdentity {
        device_id: Uuid::from_u128(1), organization_id: Uuid::from_u128(2),
        workspace_id: Uuid::from_u128(3), site_id: Uuid::from_u128(4), generation: 1,
    }
}

#[test]
fn signed_configuration_requires_matching_identity_integrity_and_current_validity() {
    let key = SigningKey::from_slice(&[7;32]).unwrap();
    let now = "2026-12-20T12:00:00Z".parse::<Timestamp>().unwrap();
    let config = Configuration {
        schema_version: 1, identity: identity(), mode: "read-only".into(),
        issued_at: now, expires_at: now + SignedDuration::from_hours(24), poll_seconds: 30, release_id: None, release_sequence: None,
    };
    let payload = serde_json::to_vec(&config).unwrap();
    let sig: Signature = key.sign(&payload);
    let envelope = SignedConfiguration { payload: STANDARD.encode(&payload), signature: STANDARD.encode(sig.to_bytes()) };
    assert_eq!(verify(&envelope, key.verifying_key(), &identity(), now).unwrap().poll_seconds,30);
    let mut wrong = identity(); wrong.site_id = Uuid::from_u128(999);
    assert!(verify(&envelope,key.verifying_key(),&wrong,now).is_err());
    assert!(verify(&envelope,key.verifying_key(),&identity(),now+SignedDuration::from_hours(24)).is_err());
    let mut altered = envelope.clone();
    altered.payload = STANDARD.encode(b"{\"mode\":\"command\"}");
    assert!(verify(&altered,key.verifying_key(),&identity(),now).is_err());
    let other = SigningKey::from_slice(&[8;32]).unwrap();
    assert!(verify(&envelope,other.verifying_key(),&identity(),now).is_err());
}

#[test]
fn even_correct_signatures_cannot_enable_commands_or_extended_validity() {
    let key = SigningKey::from_slice(&[7;32]).unwrap();
    let now = "2026-12-20T12:00:00Z".parse::<Timestamp>().unwrap();
    for (mode, duration, schema) in [("command",24,1),("read-only",25,1),("read-only",24,2)] {
        let cfg = Configuration { schema_version: schema, identity: identity(), mode: mode.into(),
            issued_at: now, expires_at: now+SignedDuration::from_hours(duration), poll_seconds: 30, release_id: None, release_sequence: None };
        let bytes = serde_json::to_vec(&cfg).unwrap();
        let sig: Signature = key.sign(&bytes);
        let envelope = SignedConfiguration { payload: STANDARD.encode(bytes), signature: STANDARD.encode(sig.to_bytes()) };
        assert!(verify(&envelope,key.verifying_key(),&identity(),now).is_err());
    }
}

#[test]
fn managed_metadata_requires_paired_identity_sequence_and_approved_lease() {
    let key = SigningKey::from_slice(&[7;32]).unwrap();
    let now = "2026-12-20T12:00:00Z".parse::<Timestamp>().unwrap();
    for (id,sequence,hours,expected) in [
        (Some(Uuid::from_u128(20)),Some(1),1,true),
        (Some(Uuid::from_u128(20)),Some(2),6,true),
        (Some(Uuid::from_u128(20)),Some(3),24,true),
        (Some(Uuid::from_u128(20)),None,1,false),
        (None,Some(1),1,false),
        (Some(Uuid::nil()),Some(1),1,false),
        (Some(Uuid::from_u128(20)),Some(0),1,false),
        (Some(Uuid::from_u128(20)),Some(1),2,false),
    ] {
        let cfg = Configuration { schema_version:1,identity:identity(),mode:"read-only".into(),
            issued_at:now,expires_at:now+SignedDuration::from_hours(hours),poll_seconds:30,
            release_id:id,release_sequence:sequence };
        let bytes = serde_json::to_vec(&cfg).unwrap();
        let sig:Signature=key.sign(&bytes);
        let envelope=SignedConfiguration{payload:STANDARD.encode(&bytes),signature:STANDARD.encode(sig.to_bytes())};
        assert_eq!(verify(&envelope,key.verifying_key(),&identity(),now).is_ok(),expected);
        use sha2::{Digest,Sha256};
        assert_eq!(envelope.payload_sha256().unwrap(),format!("{:x}",Sha256::digest(&bytes)));
    }
}
