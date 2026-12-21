//! Local-only HID input report inspection for an explicitly selected controller.
use crate::devices::{controller_kind, hid_transport};
use hidapi::HidApi;
use serde::{Deserialize, Serialize};

#[derive(Clone, Copy, Deserialize)]
#[serde(rename_all = "lowercase")]
enum Transport { Usb, Bluetooth }
impl Transport {
    fn label(self) -> &'static str {
        match self { Self::Usb => "USB", Self::Bluetooth => "Bluetooth" }
    }
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
pub struct ControllerSelector {
    vendor_id: u16,
    product_id: u16,
    usage: u16,
    transport: Transport,
    timeout_ms: u16,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Report {
    transport: &'static str,
    kind: &'static str,
    report_bytes: usize,
    report_hex: String,
}

impl ControllerSelector {
    fn validate(&self) -> Result<(), &'static str> {
        if self.vendor_id == 0 || self.product_id == 0 || controller_kind(1, self.usage).is_none()
            || !(50..=5000).contains(&self.timeout_ms) {
            return Err("Use one exact supported controller collection and a 50–5000 ms timeout");
        }
        Ok(())
    }
    fn matches(&self, vid:u16, pid:u16, page:u16, usage:u16, transport:&str) -> bool {
        vid == self.vendor_id && pid == self.product_id && page == 1 && usage == self.usage
            && transport == self.transport.label()
    }
    pub fn observe(&self) -> Result<Report, &'static str> {
        self.validate()?;
        let api = HidApi::new().map_err(|_| "Local HID inventory unavailable")?;
        let mut matches = api.device_list().filter(|d|
            self.matches(d.vendor_id(), d.product_id(), d.usage_page(), d.usage(), hid_transport(d.bus_type())));
        let device = matches.next().ok_or("Selected controller collection unavailable")?;
        if matches.next().is_some() { return Err("Multiple matching controller collections; disconnect duplicates before inspection"); }
        let handle = device.open_device(&api).map_err(|_| "Cannot open selected controller; verify OS pairing and permissions")?;
        let mut buffer = [0u8; 1025];
        let length = handle.read_timeout(&mut buffer, i32::from(self.timeout_ms)).map_err(|_| "Controller unreadable or disconnected")?;
        self.report(buffer.get(..length).ok_or("Unexpected controller report length")?)
    }
    fn report(&self, bytes:&[u8]) -> Result<Report, &'static str> {
        if bytes.is_empty() { return Err("No controller input report before timeout"); }
        if bytes.len()>1024 { return Err("Controller report exceeds diagnostic limit"); }
        let mut report_hex=String::with_capacity(bytes.len()*2);
        use std::fmt::Write;
        for b in bytes { write!(&mut report_hex,"{b:02x}").map_err(|_| "Cannot encode report")?; }
        Ok(Report { transport:self.transport.label(), kind:controller_kind(1,self.usage).ok_or("Unsupported collection")?,
            report_bytes:bytes.len(), report_hex })
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    fn selector() -> ControllerSelector {
        ControllerSelector { vendor_id:0x1234, product_id:0x4321, usage:5, transport:Transport::Bluetooth, timeout_ms:250 }
    }
    #[test]
    fn exact_controller_transport_and_usage_are_required() {
        let mut s=selector();
        assert!(s.validate().is_ok());
        assert!(s.matches(0x1234,0x4321,1,5,"Bluetooth"));
        assert!(!s.matches(0x1234,0x4321,1,5,"USB"));
        assert!(!s.matches(0x1234,0x4321,1,6,"Bluetooth"));
        assert!(!s.matches(0x1234,0x4321,2,5,"Bluetooth"));
        assert!(!s.matches(0x1235,0x4321,1,5,"Bluetooth"));
        s.usage=6; assert!(s.validate().is_err());
        s.usage=5; s.timeout_ms=5001; assert!(s.validate().is_err());
    }
    #[test]
    fn report_is_bounded_and_not_interpreted_as_a_command() {
        let s=selector();
        let report=s.report(&[1,0xff,0x02]).unwrap();
        assert_eq!(report.report_hex,"01ff02");
        assert_eq!(report.report_bytes,3);
        assert_eq!(report.kind,"gamepad");
        assert!(s.report(&[]).is_err());
        assert!(s.report(&[0;1025]).is_err());
    }
}
