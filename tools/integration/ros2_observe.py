"""Optional ROS 2 read-only Float64 subscription, emitting local JSON lines.
Run within an authorized ROS environment; never publishes to ROS or starts a robot.
"""
import argparse
import datetime as dt
import re
import sys

from observation import envelope


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--topic", required=True, help="Exact approved absolute ROS topic")
    parser.add_argument("--unit", required=True, help="Unit from the approved mapping")
    args = parser.parse_args()
    if len(args.topic) > 256 or not re.fullmatch(r"/[A-Za-z_][A-Za-z0-9_]*(/[A-Za-z_][A-Za-z0-9_]*)*", args.topic):
        parser.error("Use an exact absolute topic name")
    # Validate configuration before starting the subscriber.
    envelope(0.0, args.unit, "uncertain", dt.datetime.now(dt.timezone.utc))
    import rclpy
    from rclpy.node import Node
    from rclpy.qos import QoSProfile, ReliabilityPolicy, DurabilityPolicy
    from std_msgs.msg import Float64

    rclpy.init(args=[])
    node = Node("axonforge_scalar_observer", enable_rosout=False,
                start_parameter_services=False)

    def observed(message):
        try:
            # Float64 has no source timestamp or quality; receipt time and
            # uncertain are explicit, never upgraded to a verified good sample.
            print(envelope(message.data, args.unit, "uncertain",
                           dt.datetime.now(dt.timezone.utc)), flush=True)
        except ValueError:
            print("Rejected non-finite observation", file=sys.stderr)

    try:
        node.create_subscription(Float64, args.topic, observed, QoSProfile(
            depth=1, reliability=ReliabilityPolicy.BEST_EFFORT,
            durability=DurabilityPolicy.VOLATILE))
        rclpy.spin(node)
    except KeyboardInterrupt:
        pass
    finally:
        node.destroy_node()
        if rclpy.ok():
            rclpy.shutdown()


if __name__ == "__main__":
    main()
