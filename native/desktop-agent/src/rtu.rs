//! Bounded Modbus RTU read-request framing and response verification for site-approved serial bridges.
//! No write function codes or device handles are exposed by this module.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum ReadTable { CoilsDisabled, InputRegisters, HoldingRegisters }

fn crc16(bytes: &[u8]) -> u16 {
    let mut crc = 0xffffu16;
    for byte in bytes {
        crc ^= u16::from(*byte);
        for _ in 0..8 {
            crc = if crc & 1 == 1 { (crc >> 1) ^ 0xa001 } else { crc >> 1 };
        }
    }
    crc
}

fn append_crc(mut bytes: Vec<u8>) -> Vec<u8> {
    let crc = crc16(&bytes);
    bytes.extend_from_slice(&crc.to_le_bytes());
    bytes
}

pub fn read_request(unit: u8, table: ReadTable, start: u16, count: u16) -> Result<Vec<u8>, &'static str> {
    if !(1..=247).contains(&unit) || count == 0 || count > 125 ||
        start.checked_add(count - 1).is_none() { return Err("Invalid RTU read window") }
    let function = match table {
        ReadTable::InputRegisters => 4u8,
        ReadTable::HoldingRegisters => 3u8,
        ReadTable::CoilsDisabled => return Err("Only register reads are supported"),
    };
    let mut frame = vec![unit, function];
    frame.extend_from_slice(&start.to_be_bytes());
    frame.extend_from_slice(&count.to_be_bytes());
    Ok(append_crc(frame))
}

pub fn decode_response(unit: u8, table: ReadTable, count: u16, bytes: &[u8]) -> Result<Vec<u16>, &'static str> {
    if !(1..=247).contains(&unit) || count == 0 || count > 125 ||
        bytes.len() != 5 + usize::from(count) * 2 { return Err("Unexpected RTU frame length") }
    let function = match table {
        ReadTable::InputRegisters => 4,
        ReadTable::HoldingRegisters => 3,
        ReadTable::CoilsDisabled => return Err("Only register reads are supported"),
    };
    if bytes[0] != unit || bytes[1] != function || usize::from(bytes[2]) != usize::from(count) * 2 {
        return Err("RTU unit, function or byte count mismatch");
    }
    let expected = crc16(&bytes[..bytes.len()-2]);
    if bytes[bytes.len()-2..] != expected.to_le_bytes() { return Err("RTU CRC mismatch") }
    Ok(bytes[3..bytes.len()-2].chunks_exact(2).map(|b| u16::from_be_bytes([b[0],b[1]])).collect())
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn read_only_request_uses_standard_modbus_crc() {
        assert_eq!(read_request(1,ReadTable::HoldingRegisters,0,2).unwrap(),vec![1,3,0,0,0,2,0xc4,0x0b]);
        assert!(read_request(0,ReadTable::HoldingRegisters,0,1).is_err());
        assert!(read_request(1,ReadTable::HoldingRegisters,65535,2).is_err());
        assert!(read_request(1,ReadTable::InputRegisters,0,126).is_err());
        assert!(read_request(1,ReadTable::CoilsDisabled,0,1).is_err());
    }
    #[test]
    fn corrupt_cross_unit_and_exception_responses_are_rejected() {
        let packet=append_crc(vec![1,4,4,0,42,0,43]);
        assert_eq!(decode_response(1,ReadTable::InputRegisters,2,&packet).unwrap(),vec![42,43]);
        assert!(decode_response(2,ReadTable::InputRegisters,2,&packet).is_err());
        assert!(decode_response(1,ReadTable::HoldingRegisters,2,&packet).is_err());
        let mut corrupted=packet.clone();corrupted[3]^=1;
        assert!(decode_response(1,ReadTable::InputRegisters,2,&corrupted).is_err());
        assert!(decode_response(1,ReadTable::InputRegisters,1,&packet).is_err());
        assert!(decode_response(1,ReadTable::InputRegisters,1,&append_crc(vec![1,0x84,2,0,0])).is_err());
    }
}
