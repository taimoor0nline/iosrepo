use std::{io::Read, time::Duration};
use reqwest::{blocking::{Client, Response}, redirect::Policy, Certificate, StatusCode, Url};
use serde::{de::DeserializeOwned, Deserialize};
use super::{DeploymentAcknowledgement, DeviceIdentity, Heartbeat, SignedConfiguration, observations::{Batch, Channel, Observation, Receipt, validate_channels}};

pub struct EdgeClient {
    client: Client,
    origin: Url,
}

#[derive(Deserialize)]
#[serde(rename_all="camelCase")]
pub struct Enrollment {
    #[serde(flatten)]
    pub identity: DeviceIdentity,
    pub device_token: String,
}

#[derive(Debug, PartialEq, Eq)]
pub enum Failure { Offline, Revoked, Rejected }

impl EdgeClient {
    pub fn new(origin: &str, ca_pem: Option<&[u8]>) -> Result<Self,&'static str> {
        let url=Url::parse(origin).map_err(|_| "Invalid server origin")?;
        if url.scheme()!="https" || url.host_str().is_none() || !url.username().is_empty() ||
            url.password().is_some() || url.path()!="/" || url.query().is_some() || url.fragment().is_some()
        {
            return Err("Edge server must be a configured HTTPS origin");
        }
        let mut builder=Client::builder().https_only(true).redirect(Policy::none()).no_proxy()
            .connect_timeout(Duration::from_secs(3)).timeout(Duration::from_secs(5));
        if let Some(pem)=ca_pem {
            builder=builder.add_root_certificate(Certificate::from_pem(pem).map_err(|_| "Invalid CA certificate")?);
        }
        let client=builder.build().map_err(|_| "Cannot create HTTPS client")?;
        Ok(Self { client, origin:url })
    }
    fn endpoint(&self, route:&str) -> Url {
        // All call sites are fixed route literals. Never accept an endpoint from device configuration.
        self.origin.join(route).expect("static edge route")
    }
    fn check(response:Response) -> Result<Response,Failure> {
        match response.status() {
            StatusCode::UNAUTHORIZED | StatusCode::FORBIDDEN => Err(Failure::Revoked),
            status if status.is_server_error() || status==StatusCode::TOO_MANY_REQUESTS => Err(Failure::Offline),
            status if status.is_success()=> Ok(response),
            _=>Err(Failure::Rejected),
        }
    }
    fn decode<T:DeserializeOwned>(response:Response)->Result<T,Failure>{
        Self::decode_bounded(response, 65536)
    }
    fn decode_bounded<T:DeserializeOwned>(response:Response, limit: usize)->Result<T,Failure>{
        let mut bytes=Vec::new();
        response.take((limit+1) as u64).read_to_end(&mut bytes).map_err(|_|Failure::Offline)?;
        if bytes.len()>limit {return Err(Failure::Rejected)}
        serde_json::from_slice(&bytes).map_err(|_|Failure::Rejected)
    }
    pub fn enroll(&self,code:&str)->Result<Enrollment,Failure>{
        if !valid_secret(code,"ae_") {return Err(Failure::Rejected)}
        let response=self.client.post(self.endpoint("api/v1/edge/enroll"))
            .header("Authorization",format!("EdgeEnrollment {code}"))
            .send().map_err(|_|Failure::Offline)?;
        let enrolled:Enrollment=Self::decode(Self::check(response)?)?;
        if !valid_secret(&enrolled.device_token,"ad_") || enrolled.identity.generation==0 ||
            enrolled.identity.device_id.is_nil() || enrolled.identity.organization_id.is_nil() ||
            enrolled.identity.workspace_id.is_nil() || enrolled.identity.site_id.is_nil() {
            return Err(Failure::Rejected);
        }
        Ok(enrolled)
    }
    pub fn configuration(&self,token:&str)->Result<SignedConfiguration,Failure>{
        if !valid_secret(token,"ad_") {return Err(Failure::Rejected)}
        let response=self.client.get(self.endpoint("api/v1/edge/configuration"))
            .header("Authorization",format!("Edge {token}")).send().map_err(|_|Failure::Offline)?;
        Self::decode(Self::check(response)?)
    }
    pub fn acknowledge_configuration(&self,token:&str,ack:&DeploymentAcknowledgement)->Result<(),Failure>{
        if !valid_secret(token,"ad_"){return Err(Failure::Rejected)}
        let response=self.client.post(self.endpoint("api/v1/edge/configuration/acknowledgement"))
            .header("Authorization",format!("Edge {token}")).json(ack)
            .send().map_err(|_|Failure::Offline)?;
        if Self::check(response)?.status()!=StatusCode::NO_CONTENT{return Err(Failure::Rejected)}
        Ok(())
    }
    pub fn channels(&self, token:&str) -> Result<Vec<Channel>,Failure> {
        if !valid_secret(token,"ad_") { return Err(Failure::Rejected); }
        let response=self.client.get(self.endpoint("api/v1/edge/channels"))
            .header("Authorization",format!("Edge {token}")).send().map_err(|_|Failure::Offline)?;
        let channels: Vec<Channel> = Self::decode_bounded(Self::check(response)?, 262144)?;
        if !validate_channels(&channels) || channels.iter().any(|c|
            !matches!(c.protocol.as_str(),"modbus-tcp"|"modbus-rtu"|"opc-ua"|"mqtt") ||
            c.source_ref.is_empty() || c.source_ref.len()>120 ||
            !c.source_ref.bytes().all(|b|b.is_ascii_alphanumeric()||matches!(b,b'.'|b'_'|b'-')) ||
            c.unit.is_empty() || c.unit.len()>128) { return Err(Failure::Rejected); }
        Ok(channels)
    }
    pub fn upload(&self, token:&str, samples:&[Observation]) -> Result<(),Failure> {
        if !valid_secret(token,"ad_") || samples.is_empty() || samples.len()>10 { return Err(Failure::Rejected); }
        let response=self.client.post(self.endpoint("api/v1/edge/observations"))
            .header("Authorization",format!("Edge {token}")).json(&Batch { samples })
            .send().map_err(|_|Failure::Offline)?;
        let receipt: Receipt=Self::decode(Self::check(response)?)?;
        if receipt.accepted.checked_add(receipt.duplicates) != Some(samples.len()) {
            // Ambiguous receipt: do not remove data; re-attempt exact same sequence.
            return Err(Failure::Offline);
        }
        Ok(())
    }
    pub fn heartbeat(&self,token:&str,heartbeat:&Heartbeat)->Result<(),Failure>{
        if !valid_secret(token,"ad_") {return Err(Failure::Rejected)}
        let response=self.client.post(self.endpoint("api/v1/edge/heartbeat"))
            .header("Authorization",format!("Edge {token}")).json(heartbeat)
            .send().map_err(|_|Failure::Offline)?;
        let checked=Self::check(response)?;
        if checked.status()!=StatusCode::NO_CONTENT {return Err(Failure::Rejected)}
        Ok(())
    }
}

pub(super) fn valid_secret(secret:&str,prefix:&str)->bool{
    secret.len()==67 && secret.starts_with(prefix) &&
        secret.as_bytes()[3..].iter().all(|c| c.is_ascii_digit() || (b'a'..=b'f').contains(c))
}
