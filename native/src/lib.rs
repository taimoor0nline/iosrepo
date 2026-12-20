use serde::{Deserialize, Serialize};

#[derive(Debug, Deserialize)]
pub struct Arm {
    pub link1: f64,
    pub link2: f64,
    pub shoulder: f64,
    pub elbow: f64,
}

#[derive(Debug, Serialize)]
pub struct Position {
    pub x: f64,
    pub y: f64,
}

pub fn forward(arm: &Arm) -> Result<Position, &'static str> {
    if ![arm.link1, arm.link2, arm.shoulder, arm.elbow].iter().all(|v| v.is_finite())
        || arm.link1 <= 0.0 || arm.link2 <= 0.0 {
        return Err("Lengths must be positive and all inputs finite");
    }
    let angle = arm.shoulder + arm.elbow;
    let x = arm.link1 * arm.shoulder.cos() + arm.link2 * angle.cos();
    let y = arm.link1 * arm.shoulder.sin() + arm.link2 * angle.sin();
    if !x.is_finite() || !y.is_finite() {
        return Err("Position exceeds numeric range");
    }
    Ok(Position { x, y })
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn straight_arm() {
        let p = forward(&Arm { link1: 0.12, link2: 0.1, shoulder: 0.0, elbow: 0.0 }).unwrap();
        assert!((p.x - 0.22).abs() < 1e-12);
        assert!(p.y.abs() < 1e-12);
    }
    #[test]
    fn right_angle() {
        let p = forward(&Arm { link1: 1.0, link2: 1.0, shoulder: 0.0, elbow: std::f64::consts::FRAC_PI_2 }).unwrap();
        assert!((p.x - 1.0).abs() < 1e-12 && (p.y - 1.0).abs() < 1e-12);
    }
    #[test]
    fn rejects_invalid_lengths() {
        assert!(forward(&Arm { link1: -1.0, link2: 1.0, shoulder: 0.0, elbow: 0.0 }).is_err());
    }
}

pub mod edge;
