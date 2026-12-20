#![no_std]
//! CPU-target compilation fixture for software-only diagnostics.
//! No device drivers, registers, GPIO, transport, startup code, or flashing.
pub const MAX_FIXTURE_SAMPLES: usize = 64;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct FixtureSummary {
    pub count: u8,
    pub valid: u8,
    pub missing: u8,
    pub minimum: Option<i16>,
    pub maximum: Option<i16>,
    pub sum: i32,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum FixtureError {
    InvalidLength,
}

/// Summarize bounded synthetic inputs without inferring missing data.
pub fn summarize_fixture(samples: &[Option<i16>]) -> Result<FixtureSummary, FixtureError> {
    if samples.is_empty() || samples.len() > MAX_FIXTURE_SAMPLES {
        return Err(FixtureError::InvalidLength);
    }
    let mut output = FixtureSummary {
        count: samples.len() as u8,
        valid: 0,
        missing: 0,
        minimum: None,
        maximum: None,
        sum: 0,
    };
    for sample in samples.iter().copied() {
        if let Some(value) = sample {
            output.valid += 1;
            output.minimum = Some(output.minimum.map_or(value, |x| x.min(value)));
            output.maximum = Some(output.maximum.map_or(value, |x| x.max(value)));
            // 64 i16 values fit in i32, including both extrema.
            output.sum += i32::from(value);
        } else {
            output.missing += 1;
        }
    }
    Ok(output)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn mixed_signed_values_and_missing_are_distinct() {
        assert_eq!(
            summarize_fixture(&[Some(-3), None, Some(7), Some(0)]),
            Ok(FixtureSummary {
                count: 4, valid: 3, missing: 1, minimum: Some(-3), maximum: Some(7), sum: 4
            })
        );
    }

    #[test]
    fn all_missing_does_not_invent_values() {
        let report = summarize_fixture(&[None; MAX_FIXTURE_SAMPLES]).unwrap();
        assert_eq!(report.valid, 0);
        assert_eq!(report.missing, 64);
        assert_eq!(report.minimum, None);
        assert_eq!(report.maximum, None);
    }

    #[test]
    fn bounds_and_integer_extrema() {
        assert_eq!(summarize_fixture(&[]), Err(FixtureError::InvalidLength));
        assert_eq!(summarize_fixture(&[Some(1); 65]), Err(FixtureError::InvalidLength));
        assert_eq!(summarize_fixture(&[Some(i16::MIN); 64]).unwrap().sum, -2097152);
        assert_eq!(summarize_fixture(&[Some(i16::MAX); 64]).unwrap().sum, 2097088);
    }
}
