#!/usr/bin/env python3
"""
Marionette AI client - drive the humanoid rig over the TCP/JSON bridge.

Works with any Python 3.8+. Example:

    from marionette_client import MarionetteClient

    rig = MarionetteClient()               # connects to 127.0.0.1:9420
    print(rig.info()["data"]["bones"])     # 56 bones
    rig.intent("wave")                     # layer 3: high-level gesture
    rig.hand("left", "fist")               # layer 2: hand shape
    rig.ik("RightHand", [0.2, 1.7, 0.4])   # layer 2: IK target
    rig.bone_rotate("Head", [0, 1, 0], 0.3)  # layer 1: raw bone
    state = rig.state()                    # read the world back (AI feedback loop)
    rig.close()

Run against the demo:   dotnet run --project demo/Marionette.Demo -- --bridge
Run headless:           dotnet run --project demo/Marionette.Demo -- --bridge-headless=15
Then:                   python3 examples/marionette_client.py --demo
"""
import json
import socket
import sys
import time


class MarionetteClient:
    def __init__(self, host="127.0.0.1", port=9420, timeout=5.0):
        self._sock = socket.create_connection((host, port), timeout=timeout)
        self._file = self._sock.makefile("r", encoding="utf-8", newline="\n")
        self._id = 0

    def call(self, op, **kwargs) -> dict:
        """Sends one command and returns the full reply dict {ok, op, data|error, id}."""
        self._id += 1
        msg = {"op": op, "id": self._id}
        msg.update(kwargs)
        self._sock.sendall((json.dumps(msg) + "\n").encode("utf-8"))
        line = self._file.readline()
        if not line:
            raise ConnectionError("bridge closed the connection")
        return json.loads(line)

    # ---- convenience wrappers -------------------------------------------------
    def info(self):                       return self.call("rig.info")
    def state(self, compact=True):        return self.call("rig.state", compact=compact)
    def reset(self):                      return self.call("rig.reset")
    def set(self, **props):               return self.call("rig.set", **props)

    def bone_get(self, bone):             return self.call("bone.get", bone=bone)
    def bone_set(self, bone, rot, space="local_delta"): return self.call("bone.set", bone=bone, rot=rot, space=space)
    def bone_rotate(self, bone, axis, angle, space="local"):
        return self.call("bone.rotate", bone=bone, axis=axis, angle=angle, space=space)
    def bone_bend(self, bone, radians):   return self.call("bone.bend", bone=bone, radians=radians)
    def bone_release(self, bone):         return self.call("bone.release", bone=bone)

    def hand(self, hand, shape, blend=0.25): return self.call("hand.set", hand=hand, shape=shape, blend=blend)
    def curl(self, hand, finger, value):  return self.call("hand.curl", hand=hand, finger=finger, value=value)

    def pose(self, name, blend=0.35):     return self.call("pose.play", name=name, blend=blend)
    def pose_save(self, name):            return self.call("pose.save", name=name)

    def ik(self, chain, pos, rot=None, weight=1.0):
        return self.call("ik.set", chain=chain, pos=pos, rot=rot, weight=weight)
    def ik_clear(self, chain="all"):      return self.call("ik.clear", chain=chain)
    def look(self, pos):                  return self.call("look.at", pos=pos)

    def intent(self, name, target=None, duration=None, side=None):
        kw = {"name": name}
        if target is not None: kw["target"] = list(target)
        if duration is not None: kw["duration"] = duration
        if side is not None: kw["side"] = side
        return self.call("intent.run", **kw)

    def bone_world_pos(self, bone) -> tuple:
        data = self.bone_get(bone)["data"]
        p = data["world_pos"]
        return (p[0], p[1], p[2])

    def close(self):
        try: self._file.close()
        except Exception: pass
        try: self._sock.close()
        except Exception: pass

    # context manager support
    def __enter__(self): return self
    def __exit__(self, *exc): self.close()


def demo(host="127.0.0.1", port=9420):
    """A tiny closed-loop AI: observes the rig, then drives all three layers."""
    with MarionetteClient(host, port) as rig:
        info = rig.info()
        assert info["ok"], info
        data = info["data"]
        print(f"connected: {data['bones']} bones, {len(data['intents'])} intents, protocol v{data['protocol']}")

        print("hand:", rig.hand("left", "fist")["ok"], "|",
              rig.hand("right", "point")["ok"])
        print("pose:", rig.pose("Idle")["ok"])
        time.sleep(0.8)

        print("intent wave:", rig.intent("wave")["ok"])
        # closed loop: wait until the waving hand is raised above the shoulder line
        t0 = time.time()
        raised = False
        while time.time() - t0 < 4.0:
            y = rig.bone_world_pos("RightHand")[1]
            if y > 1.75:
                raised = True
                break
            time.sleep(0.1)
        print(f"feedback loop: hand raised above 1.75 m -> {raised}")

        print("ik:", rig.ik("LeftHand", [0.55, 1.75, 0.35])["ok"])
        time.sleep(1.2)
        print("look:", rig.look([1.5, 1.4, 1.0])["ok"])
        print("curl:", rig.curl("right", "index", 0.0)["ok"])
        time.sleep(0.8)

        state = rig.state()
        print(f"state: {len(state['data']['bones'])} bones, hands "
              f"L={state['data']['hands']['left']['shape']} R={state['data']['hands']['right']['shape']}")

        print("sit:", rig.intent("sit")["ok"])
        time.sleep(2.0)
        print("stand:", rig.intent("stand")["ok"])
        time.sleep(1.2)

        print("record round trip:", end=" ")
        print(rig.call("record.start")["ok"], end="->")
        rig.intent("thumbsup")
        time.sleep(1.5)
        stop = rig.call("record.stop")
        print(f"{stop['data']['frames']} frames", end="->")
        print("reset:", rig.reset()["ok"])
        time.sleep(0.5)

        print("demo complete")


if __name__ == "__main__":
    host = "127.0.0.1"
    port = 9420
    args = sys.argv[1:]
    if "--port" in args:
        port = int(args[args.index("--port") + 1])
    for a in args:
        if a.startswith("--port="):
            port = int(a.split("=")[1])
    if "--host" in args:
        host = args[args.index("--host") + 1]
    try:
        demo(host, port)
    except ConnectionRefusedError:
        print(f"error: nothing listening on {host}:{port} — start the demo with --bridge first", file=sys.stderr)
        sys.exit(2)
