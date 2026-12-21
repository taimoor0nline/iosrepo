"""Optional ROS 2 read-only Float64 subscription, emitting local JSON lines.
Run within an authorized ROS environment; never publishes to ROS or starts a robot.
"""
import argparse
import datetime as dt
import re
import sys
import time

from observation import envelope


def watch(process, unit, source_kind, timeout, clock=time.monotonic):
    last = clock()

    def observed(message):
        nonlocal last
        try:
            # Float64 does not carry source timestamps or quality.
            sample = envelope(message.data, unit, "uncertain",
                              dt.datetime.now(dt.timezone.utc), source_kind)
        except ValueError:
            print("Rejected invalid observation", file=sys.stderr)
            return
        last = clock()
        print(sample, flush=True)

    while True:
        remaining = last + timeout - clock()
        if remaining <= 0:
            raise TimeoutError("No valid ROS scalar within the approved interval")
        process(observed, remaining)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--topic", required=True, help="Exact approved absolute ROS topic")
    parser.add_argument("--unit", required=True, help="Unit from the approved mapping")
    parser.add_argument("--source-kind", choices=("fixture", "measured"), default="fixture",
                        help="Use measured only on an approved physical source")
    parser.add_argument("--timeout", type=int, default=30,
                        help="Stop after this many seconds without valid data (1-3600)")
    args = parser.parse_args()
    if not 1 <= args.timeout <= 3600:
        parser.error("Use a bounded observation timeout")
    if len(args.topic) > 256 or not re.fullmatch(r"/[A-Za-z_][A-Za-z0-9_]*(/[A-Za-z_][A-Za-z0-9_]*)*", args.topic):
        parser.error("Use an exact absolute topic name")
    # Validate configuration before starting the subscriber.
    envelope(0.0, args.unit, "uncertain", dt.datetime.now(dt.timezone.utc))
    import rclpy
    from rclpy.executors import ExternalShutdownException
    from rclpy.node import Node
    from rclpy.qos import QoSProfile, ReliabilityPolicy, DurabilityPolicy
    from std_msgs.msg import Float64

    rclpy.init(args=[])
    node = Node("axonforge_scalar_observer", enable_rosout=False,
                start_parameter_services=False)

    subscription = None

    def process(receive, remaining):
        nonlocal subscription
        if subscription is None:
            subscription = node.create_subscription(Float64, args.topic, receive, QoSProfile(
                depth=1, reliability=ReliabilityPolicy.BEST_EFFORT,
                durability=DurabilityPolicy.VOLATILE))
        try:
            rclpy.spin_once(node, timeout_sec=remaining)
        except RuntimeError:
            # SIGTERM can invalidate the context as the executor builds its
            # wait set. Preserve real callback errors while ROS is running.
            if rclpy.ok():
                raise
            raise ExternalShutdownException() from None
        if not rclpy.ok():
            raise ExternalShutdownException()

    try:
        watch(process, args.unit, args.source_kind, args.timeout)
    except TimeoutError as error:
        print(str(error), file=sys.stderr)
        return 1
    except (KeyboardInterrupt, ExternalShutdownException):
        pass
    finally:
        node.destroy_node()
        rclpy.try_shutdown()


if __name__ == "__main__":
    sys.exit(main())
