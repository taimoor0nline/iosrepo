//! Single bounded read-only acquisition using an operator-approved local RTU mapping.
use crate::rtu::{decode_response, read_request, ReadTable};
use robotics_engine::edge::desktop::DesktopRuntime;
use serde::Deserialize;
use serialport::{DataBits, FlowControl, Parity, SerialPort, StopBits};
use std::{io::{Read, Write}, time::{Duration, Instant}};
use uuid::Uuid;

#[derive(Clone, Copy, Deserialize)]
#[serde(rename_all = "kebab-case")]
enum Table { Input, Holding }

#[derive(Clone, Copy, Deserialize)]
enum Format { #[serde(rename = "u16")] U16, #[serde(rename = "i16")] I16 }

#[derive(Clone, Copy, Deserialize)]
#[serde(rename_all = "lowercase")]
enum SerialParity { Even, Odd, None }

#[derive(Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
pub struct Mapping {
    channel_id: Uuid,
    approved_revision: Uuid,
    source_ref: String,
    source_kind: String,
    unit: String,
    port: String,
    baud_rate: u32,
    parity: SerialParity,
    stop_bits: u8,
    unit_id: u8,
    table: Table,
    register: u16,
    format: Format,
    scale: f64,
}

impl Mapping {
    fn table(&self) -> ReadTable {
        match self.table { Table::Input => ReadTable::InputRegisters, Table::Holding => ReadTable::HoldingRegisters }
    }

    fn validate(&self) -> Result<(), &'static str> {
        if self.channel_id.is_nil() || self.approved_revision.is_nil()
            || !matches!(self.source_kind.as_str(), "fixture" | "measured")
            || self.source_ref.is_empty() || self.source_ref.len() > 120
            || !self.source_ref.bytes().all(|b| b.is_ascii_alphanumeric() || matches!(b, b'_' | b'-' | b'.'))
            || self.unit.trim().is_empty() || self.unit.len() > 128 || self.unit.chars().any(char::is_control)
            || self.port.is_empty() || self.port.len() > 256 || self.port.chars().any(char::is_control)
            || !matches!(self.baud_rate, 9600 | 19200 | 38400 | 57600 | 115200)
            || !matches!((self.parity, self.stop_bits), (SerialParity::None, 2) | (SerialParity::Even | SerialParity::Odd, 1))
            || !self.scale.is_finite() || self.scale == 0.0 || self.scale.abs() > 1e9
        { return Err("Invalid local RTU mapping"); }
        read_request(self.unit_id, self.table(), self.register, 1)?;
        // Virtual serial fixtures must never be labeled as physical measurements.
        #[cfg(unix)]
        {
            let pty = self.port.strip_prefix("/dev/pts/").is_some_and(|s| !s.is_empty() && s.bytes().all(|b| b.is_ascii_digit()));
            if pty != (self.source_kind == "fixture") { return Err("Use a PTY only for fixture provenance"); }
        }
        #[cfg(windows)]
        if self.source_kind == "fixture" { return Err("Serial fixture collection requires a Unix PTY"); }
        Ok(())
    }

    pub fn collect(&self, runtime: &DesktopRuntime) -> Result<(), &'static str> {
        self.validate()?;
        runtime.collect_rtu(self.channel_id, self.approved_revision, &self.source_ref, &self.source_kind, &self.unit, || self.read())
    }

    fn read(&self) -> Result<f64, &'static str> {
        if self.source_kind == "measured" && !serialport::available_ports().map_err(|_| "Serial inventory unavailable")?
            .iter().any(|p| p.port_name == self.port) {
            return Err("Selected measured serial port is not in local OS inventory");
        }
        let parity = match self.parity { SerialParity::Even => Parity::Even, SerialParity::Odd => Parity::Odd, SerialParity::None => Parity::None };
        let stop = if self.stop_bits == 1 { StopBits::One } else { StopBits::Two };
        let mut port = serialport::new(&self.port, self.baud_rate)
            .data_bits(DataBits::Eight).parity(parity).stop_bits(stop)
            .flow_control(FlowControl::None).timeout(Duration::from_millis(250))
            .open().map_err(|_| "Serial port unavailable")?;
        port.clear(serialport::ClearBuffer::Input).map_err(|_| "Cannot clear stale serial input")?;
        // At least 3.5 character times at the supported rates before transmission.
        std::thread::sleep(Duration::from_millis(5));
        let frame = read_request(self.unit_id, self.table(), self.register, 1)?;
        port.write_all(&frame).map_err(|_| "RTU request could not be sent")?;
        let deadline = Instant::now() + Duration::from_secs(2);
        let mut response = [0u8; 7];
        read_until(port.as_mut(), &mut response[..3], deadline)?;
        // Reject exceptions and unexpected length before waiting for further data.
        if response[0] != self.unit_id || response[1] != frame[1] || response[2] != 2 {
            return Err("Unexpected RTU response header");
        }
        read_until(port.as_mut(), &mut response[3..], deadline)?;
        // Reject unexpected bytes within a full inter-frame quiet interval.
        std::thread::sleep(Duration::from_millis(5));
        if port.bytes_to_read().map_err(|_| "Cannot inspect serial response")? != 0 {
            return Err("Unexpected trailing RTU bytes");
        }
        let words = decode_response(self.unit_id, self.table(), 1, &response)?;
        let value = match self.format { Format::U16 => f64::from(words[0]), Format::I16 => f64::from(words[0] as i16) } * self.scale;
        if !value.is_finite() { return Err("Invalid scaled RTU reading"); }
        Ok(value)
    }
}

fn read_until(port: &mut dyn SerialPort, mut output: &mut [u8], deadline: Instant) -> Result<(), &'static str> {
    while !output.is_empty() {
        let left = deadline.checked_duration_since(Instant::now()).ok_or("RTU response timed out")?;
        if left.is_zero() { return Err("RTU response timed out"); }
        port.set_timeout(left.min(Duration::from_millis(250))).map_err(|_| "Serial timeout unavailable")?;
        match port.read(output) {
            Ok(0) => return Err("RTU port disconnected"),
            Ok(n) => { let (_, rest) = output.split_at_mut(n); output = rest; }
            Err(e) if matches!(e.kind(), std::io::ErrorKind::TimedOut | std::io::ErrorKind::Interrupted) => continue,
            Err(_) => return Err("RTU response unavailable"),
        }
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    fn mapping() -> Mapping {
        Mapping {
            channel_id: Uuid::from_u128(1), approved_revision: Uuid::from_u128(2),
            source_ref: "approved.serial".into(), source_kind: "measured".into(), unit: "Cel".into(),
            port: "COM3".into(), baud_rate: 9600, parity: SerialParity::Even, stop_bits: 1,
            unit_id: 1, table: Table::Input, register: 2, format: Format::U16, scale: 0.1,
        }
    }
    #[test]
    fn rejects_invalid_config_before_port_access() {
        assert!(mapping().validate().is_ok());
        let mut m = mapping();
        m.unit_id = 0;
        assert!(m.validate().is_err());
        m = mapping();
        m.scale = f64::NAN;
        assert!(m.validate().is_err());
        m = mapping();
        m.stop_bits = 2;
        assert!(m.validate().is_err());
        m = mapping();
        m.port = "/dev/pts/12".into();
        #[cfg(unix)]
        {
            assert!(m.validate().is_err());
            m.source_kind = "fixture".into();
            assert!(m.validate().is_ok());
        }
        #[cfg(windows)]
        {
            m.source_kind = "fixture".into();
            assert!(m.validate().is_err());
        }
    }
}
