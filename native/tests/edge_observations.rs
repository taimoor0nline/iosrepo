use jiff::{Timestamp, SignedDuration};
use robotics_engine::edge::observations::{Channel, ChannelLease, Queue, Sample, MAX_PENDING};
use uuid::Uuid;

#[test]
fn bounded_queue_preserves_all_pending_records_and_sequence_at_capacity() {
    let now="2026-12-20T12:00:00Z".parse::<Timestamp>().unwrap();
    let id=Uuid::from_u128(1);
    let revision=Uuid::from_u128(2);
    let lease=ChannelLease { expires_at:now+SignedDuration::from_hours(1), channels:vec![Channel {
        id, approved_revision:revision, source_kind:"fixture".into(),min_interval_seconds:5,protocol:"mqtt".into(),source_ref:"fixture.temperature".into(),unit:"Cel".into()
    }] };
    let sample=|i:usize|Sample { channel_id:id,approved_revision:revision,observed_at:now-SignedDuration::from_hours(1)+SignedDuration::from_secs(i as i64*5),value:i as f64,quality:"good".into() };
    let mut queue=Queue::default();
    for i in 0..MAX_PENDING { queue.accept(sample(i),&lease,now).unwrap(); }
    assert_eq!(queue.pending.len(),64);
    assert!(queue.accept(sample(64),&lease,now).is_err());
    assert_eq!(queue.pending[0].sequence,1);
    assert_eq!(queue.pending[63].sequence,64);
    assert_eq!(queue.pending[63].value,63.0);
    let bytes=serde_json::to_vec(&queue).unwrap();
    let mut resumed:Queue=serde_json::from_slice(&bytes).unwrap();
    assert!(resumed.valid());
    resumed.pending.drain(..10);
    resumed.accept(sample(64),&lease,now).unwrap();
    assert_eq!(resumed.pending.last().unwrap().sequence,65);
    assert_eq!(resumed.pending.first().unwrap().sequence,11);
}

#[test]
fn persisted_capacity_is_bounded_and_cannot_discard_pending_data() {
    let mut queue=Queue::default();
    assert!(queue.set_limit(63).is_err());
    assert!(queue.set_limit(4097).is_err());
    queue.set_limit(1024).unwrap();
    let restored:Queue=serde_json::from_slice(&serde_json::to_vec(&queue).unwrap()).unwrap();
    assert_eq!(restored.limit(),1024);
    assert!(restored.valid());
}

#[test]
fn legacy_persisted_utc_values_and_microsecond_precision_are_preserved() {
    use robotics_engine::edge::observations::Observation;
    for (input, expected) in [
        ("2026-12-20T12:00:00Z", "2026-12-20T12:00:00Z"),
        ("2026-12-20T12:00:00.100Z", "2026-12-20T12:00:00.100Z"),
        ("2026-12-20T12:00:00.123400Z", "2026-12-20T12:00:00.123400Z"),
        ("2026-12-20T16:00:00.1234+04:00", "2026-12-20T12:00:00.123400Z"),
    ] {
        let record = serde_json::json!({"channelId":Uuid::from_u128(1),"approvedRevision":Uuid::from_u128(2),"sequence":1,
            "observedAt":input,"value":1.5,"quality":"uncertain"});
        let parsed: Observation = serde_json::from_value(record).unwrap();
        assert_eq!(serde_json::to_value(parsed).unwrap()["observedAt"], expected);
    }
}
