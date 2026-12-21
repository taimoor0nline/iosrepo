//! Local discovery only. No HID reports, pairing, port opens or output.
use hidapi::{BusType, HidApi};
use serde::Serialize;
use serialport::SerialPortType;

const LIMIT: usize = 128;

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Device {
    pub name: String,
    pub transport: &'static str,
    pub kind: &'static str,
    pub product_code: Option<String>,
    pub interface_key: String,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Inventory {
    pub hid_available: bool,
    pub serial_available: bool,
    pub truncated: bool,
    pub devices: Vec<Device>,
}

fn label(name: Option<&str>, fallback: &str) -> String {
    let value: String = name.unwrap_or_default().chars()
        .filter(|c| !c.is_control()).take(120).collect();
    if value.trim().is_empty() { fallback.to_owned() } else { value }
}

fn interface_key(prefix: &str, components: &[u16]) -> String {
    let mut value = prefix.to_owned();
    for component in components { value.push_str(&format!("-{component:04x}")); }
    value
}

pub(crate) fn controller_kind(page: u16, usage: u16) -> Option<&'static str> {
    match (page, usage) {
        (1, 4) => Some("joystick"),
        (1, 5) => Some("gamepad"),
        (1, 8) => Some("multi-axis controller"),
        _ => None,
    }
}

pub(crate) fn hid_transport(bus: BusType) -> &'static str {
    match bus {
        BusType::Usb => "USB",
        BusType::Bluetooth => "Bluetooth",
        _ => "Unknown",
    }
}

pub fn discover() -> Inventory {
    let mut result = Inventory { hid_available: false, serial_available: false, truncated: false, devices: Vec::new() };
    if let Ok(api) = HidApi::new() {
        result.hid_available = true;
        for device in api.device_list() {
            // Avoid keyboard/mouse and other non-controller collections.
            let Some(kind) = controller_kind(device.usage_page(), device.usage()) else { continue };
            if result.devices.len() >= LIMIT { result.truncated = true; break; }
            result.devices.push(Device {
                name: label(device.product_string(), "HID controller"),
                transport: hid_transport(device.bus_type()),
                kind,
                product_code: Some(format!("{:04x}:{:04x}", device.vendor_id(), device.product_id())),
                interface_key: interface_key("hid", &[device.vendor_id(), device.product_id(), device.usage_page(), device.usage()]),
            });
        }
    }
    if let Ok(ports) = serialport::available_ports() {
        result.serial_available = true;
        for port in ports {
            if result.devices.len() >= LIMIT { result.truncated = true; break; }
            let (transport, product_code) = match port.port_type {
                SerialPortType::UsbPort(info) => ("USB", Some(format!("{:04x}:{:04x}", info.vid, info.pid))),
                SerialPortType::BluetoothPort => ("Bluetooth", None),
                SerialPortType::PciPort => ("PCI", None),
                SerialPortType::Unknown => ("Unknown", None),
            };
            result.devices.push(Device { name: label(Some(&port.port_name), "Serial port"), transport, kind: "serial port", product_code,
                interface_key: format!("serial:{}", label(Some(&port.port_name), "unknown")) });
        }
    }
    result.devices.sort_by(|a,b| (a.kind, a.transport, &a.name).cmp(&(b.kind, b.transport, &b.name)));
    result
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn only_supported_controller_collections_are_classified() {
        assert_eq!(controller_kind(1, 4), Some("joystick"));
        assert_eq!(controller_kind(1, 5), Some("gamepad"));
        assert_eq!(controller_kind(1, 8), Some("multi-axis controller"));
        assert_eq!(controller_kind(1, 6), None);
        assert_eq!(controller_kind(1, 2), None);
        assert_eq!(controller_kind(0, 0), None);
        assert_eq!(hid_transport(BusType::Bluetooth), "Bluetooth");
        assert_eq!(hid_transport(BusType::Usb), "USB");
        assert_eq!(hid_transport(BusType::Unknown), "Unknown");
    }
    #[test]
    fn stable_class_key_does_not_expose_hid_paths() {
        assert_eq!(interface_key("hid", &[0x1234, 0xabcd, 1, 5]), "hid-1234-abcd-0001-0005");
    }
    #[test]
    fn display_labels_are_bounded_and_remove_control_characters() {
        assert_eq!(label(Some("a\nb\u{001b}"), "fallback"), "ab");
        assert_eq!(label(Some("   "), "fallback"), "fallback");
        assert_eq!(label(Some(&"é".repeat(200)), "fallback").chars().count(), 120);
    }
}
