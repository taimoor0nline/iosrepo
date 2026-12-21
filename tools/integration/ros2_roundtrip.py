"""Disposable ROS 2 software-loopback integration test; no hardware."""
import json
import os
from pathlib import Path
import selectors
import subprocess
import sys
import time

os.environ["ROS_LOCALHOST_ONLY"] = "1"
os.environ["ROS_DOMAIN_ID"] = "91"

import rclpy
from rclpy.node import Node
from std_msgs.msg import Float64

topic = "/axonforge_fixture/scalar"
observer = subprocess.Popen(
    [sys.executable, str(Path(__file__).with_name("ros2_observe.py")),
     "--topic", topic, "--unit", "m/s"],
    stdout=subprocess.PIPE, text=True,
)
rclpy.init(args=[])
node = Node("axonforge_fixture_publisher", enable_rosout=False,
            start_parameter_services=False)
publisher = node.create_publisher(Float64, topic, 1)
try:
    with selectors.DefaultSelector() as selector:
        selector.register(observer.stdout, selectors.EVENT_READ)
        deadline = time.monotonic() + 30
        while time.monotonic() < deadline:
            if observer.poll() is not None:
                raise RuntimeError("Observer exited before receiving a sample")
            publisher.publish(Float64(data=12.5))
            rclpy.spin_once(node, timeout_sec=0.1)
            if selector.select(timeout=0.2):
                report = json.loads(observer.stdout.readline())
                assert report["value"] == 12.5 and report["unit"] == "m/s"
                assert report["quality"] == "uncertain" and report["observedAt"].endswith("Z")
                assert report["sourceKind"] == "fixture"
                break
        else:
            raise RuntimeError("Timed out waiting for ROS 2 observation")
finally:
    observer.terminate()
    try:
        observer.wait(timeout=5)
    except subprocess.TimeoutExpired:
        observer.kill()
        observer.wait()
    node.destroy_node()
    rclpy.shutdown()
assert observer.returncode == 0, f"ROS 2 observer failed during shutdown ({observer.returncode})"
print("ROS 2 local scalar round trip and observer shutdown passed")
