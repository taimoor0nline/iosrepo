//! Offline verification only. No installation, rollback, execution or device writes.
use std::io::Read;
use base64::{engine::general_purpose::STANDARD,Engine};
use chrono::{DateTime,Utc};
use p256::ecdsa::{signature::Verifier,Signature,VerifyingKey};
use serde::{Deserialize,Serialize};
use sha2::{Digest,Sha256};

#[derive(Deserialize)]
#[serde(rename_all="camelCase",deny_unknown_fields)]
pub struct SignedArtifact {pub payload:String,pub signature:String}
#[derive(Debug,Serialize,Deserialize)]
#[serde(rename_all="camelCase",deny_unknown_fields)]
pub struct ArtifactManifest {
    pub schema_version:u32,
    pub target:String,
    pub version:String,
    pub release_sequence:u64,
    pub size_bytes:u64,
    pub sha256:String,
    pub expires_at:DateTime<Utc>,
}
pub fn verify_artifact(
    envelope:SignedArtifact,pin:&VerifyingKey,expected_target:&str,minimum_sequence:u64,
    now:DateTime<Utc>,mut artifact:impl Read,
)->Result<ArtifactManifest,&'static str>{
    if envelope.payload.len()>4096||envelope.signature.len()>128 {return Err("Manifest exceeds size limit")}
    let payload=STANDARD.decode(envelope.payload).map_err(|_|"Invalid manifest encoding")?;
    let signature=STANDARD.decode(envelope.signature).map_err(|_|"Invalid signature encoding")?;
    let signature=Signature::from_slice(&signature).map_err(|_|"Invalid signature format")?;
    pin.verify(&payload,&signature).map_err(|_|"Untrusted artifact manifest")?;
    let manifest:ArtifactManifest=serde_json::from_slice(&payload).map_err(|_|"Invalid manifest schema")?;
    let safe=|s:&str|!s.is_empty()&&s.len()<=64&&s.bytes().all(|b|b.is_ascii_alphanumeric()||matches!(b,b'-'|b'_'|b'.'));
    if manifest.schema_version!=1||!safe(&manifest.target)||!safe(&manifest.version)||manifest.target!=expected_target||
        manifest.release_sequence<minimum_sequence||minimum_sequence==0||manifest.expires_at<=now||
        manifest.size_bytes==0||manifest.size_bytes>512*1024*1024||
        manifest.sha256.len()!=64||!manifest.sha256.bytes().all(|b|b.is_ascii_digit()||matches!(b,b'a'..=b'f')){
        return Err("Manifest target, sequence, expiry, digest or size rejected")
    }
    let mut digest=Sha256::new();let mut total=0u64;let mut buffer=[0u8;65536];
    loop{
        let n=artifact.read(&mut buffer).map_err(|_|"Cannot read artifact")?;
        if n==0{break}
        total+=n as u64;
        if total>manifest.size_bytes{return Err("Artifact size mismatch")}
        digest.update(&buffer[..n]);
    }
    if total!=manifest.size_bytes||format!("{:x}",digest.finalize())!=manifest.sha256{return Err("Artifact digest or size mismatch")}
    Ok(manifest)
}
#[cfg(test)]
mod tests{
    use super::*;
    use p256::ecdsa::{signature::Signer,SigningKey};
    #[test]
    fn validates_exact_target_sequence_and_bytes(){
        let key=SigningKey::from_slice(&[7;32]).unwrap();
        let now=Utc::now();let bytes=b"fixture artifact";
        let manifest=ArtifactManifest{schema_version:1,target:"fixture-board".into(),version:"1.2.3".into(),
          release_sequence:3,size_bytes:bytes.len() as u64,sha256:format!("{:x}",Sha256::digest(bytes)),expires_at:now+chrono::Duration::hours(1)};
        let payload=serde_json::to_vec(&manifest).unwrap();let sig:Signature=key.sign(&payload);
        let envelope=||SignedArtifact{payload:STANDARD.encode(&payload),signature:STANDARD.encode(sig.to_bytes())};
        assert!(verify_artifact(envelope(),key.verifying_key(),"fixture-board",3,now,&bytes[..]).is_ok());
        assert!(verify_artifact(envelope(),key.verifying_key(),"other-board",3,now,&bytes[..]).is_err());
        assert!(verify_artifact(envelope(),key.verifying_key(),"fixture-board",4,now,&bytes[..]).is_err());
        assert!(verify_artifact(envelope(),key.verifying_key(),"fixture-board",3,now,&b"tampered bytes"[..]).is_err());
    }
}
