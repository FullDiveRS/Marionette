## this project was made by GLM 5.4, you can study, fork and modify it but it must retain the MIT license

# MARIONETTE

**A C# library that lets an AI control every bone of a full humanoid figure in 3D space** — fingers, hands, arms, elbows, shoulders, spine, head, eyes, jaw and legs — the way VR avatars are driven. Ships with a built-in IK engine, a procedural gesture library, hand presets, motion recording, and a JSON-over-TCP bridge so an AI in **any language** (Python, Node, an LLM's tool calls, ...) can puppeteer the rig like a marionette.

```
              layer 3  Intents         rig.RunIntent("wave")
                       ┌──────────────────────────────┐
              layer 2  Pose / IK / Hands / LookAt
                       ┌──────────────────────────────┐
              layer 1  Bones          rig["LeftForearm"].Bend(1.2)
                       ┌──────────────────────────────┐
                       │  smoothing → FK → IK → FK    │   30-60 Hz tick
                       └──────────────────────────────┘
                       ▲                              │
                       └── TCP / JSON network bridge ──┘   any AI, any language
```

- **56-bone VR-grade humanoid** — 7-bone spine chain, neck/head, jaw, eyes, clavicles, 3-segment arms with **15 finger bones per hand** (3 joints x 5 fingers), 4-segment legs with toes. Rest pose is a T-pose (palms down), meters, Y-up, right-handed, front = +Z.
- **Built-in IK** — analytic two-bone solver with pole vectors (natural elbows/knees, no 180° shin flips), cone-clamped head/eye look-at, and a generic FABRIK solver for arbitrary chains.
- **Three control layers** — raw bones, mid-level poses/IK/hand shapes, and 15 ready-made high-level intents (`wave`, `point`, `grab`, `clap`, `sit`, `jump`, `dance`, ...) that compose the lower layers and clean up after themselves.
- **Smoothing everywhere** — exponential quaternion smoothing with pose-blend rates, so hand-written targets read as organic motion. Optional ambient life (breathing) so the figure never looks frozen.
- **Record / playback** — sample any performance into a JSON motion clip, save/load, replay with speed and loop control.
- **Console wireframe renderer** — a dependency-free ANSI renderer with a z-buffer, orbit camera, depth-shaded bones, IK target markers and a HUD (the demo app).
- **Zero NuGet dependencies** — pure `System.Numerics` + `System.Text.Json`. Builds offline. net8.0.

---

## Quickstart

```bash
# build everything (library + demo + tests)
dotnet build Marionette.sln

# run the interactive wireframe demo
dotnet run --project demo/Marionette.Demo

# scripted gesture showcase (great first look)
dotnet run --project demo/Marionette.Demo -- --showcase

# run the tests (33 checks: FK, IK reach, poles, poses, hands, protocol, TCP round trip)
dotnet run --project tests/Marionette.Tests
```

Demo keys: `1..9,0` gestures - `V` point at the viewer - `S/W` sit/stand - `P` cycle pose -
`H`/`J` left/right hand shapes - `R` record (saves `marionette_take.json`) - `T` play it back -
`B` toggle network bridge - `X` reset - arrow keys orbit, `-`/`+` zoom - `ESC` quit.

Headless modes (CI / servers): `--headless=ticks=600`, `--bridge-headless=seconds=30`,
`--dump=yaw=0.4,pitch=0.1,intent=wave,t=1.5,out=frame.txt`, `--skeleton-out=poses.json`.

---

## Using the library in-process

```csharp
using Marionette;
using System.Numerics;

var rig = new RigController();          // 56-bone humanoid, T-pose
rig.Tick(1f / 30f);                     // one simulation step per frame
```

### Layer 1 - raw bones (every bone, every frame, world or local)

```csharp
rig["Head"].AimAt(new Vector3(1.2f, 1.6f, 2f));          // look toward a point
rig["LeftForearm"].Bend(1.2f);                            // semantic elbow flex
rig[BoneId.RightIndex1].RotateLocal(Vector3.UnitZ, 0.4f); // exact local axis
rig["LeftHand"].RotateWorld(Vector3.UnitY, MathF.PI/4);   // world-axis rotation
rig["Hips"].SetDeltaPosition(new Vector3(0, -0.4f, 0));   // root motion

var pos = rig["RightHand"].WorldPosition;                 // read the world back
var rot = rig[BoneId.Head].WorldRotation;
```

Friendly names (`left_forearm`, `RightIndex2`, `left_knee`, ...) resolve via
`BoneTable.Parse`. Every write is a *sticky target*: the smoothing layer glides to it
and holds it until you write again.

### Layer 2 - poses, IK chains, hand shapes, look-at

```csharp
rig.PlayPose("Sit", blendTime: 0.7f);          // T-Pose Idle Relaxed Guard Superman Sit
rig.Poses.CaptureCurrent(rig.Skeleton, "Thinker");   // save any performance as a pose

rig.IK.SetTarget("LeftHand", new Vector3(0.5f, 1.8f, 0.3f),
                 rotation: MathX.LookRotation(Vector3.UnitY, Vector3.UnitZ));
rig.IK.SetTarget("RightFoot", new Vector3(-0.1f, 0.1f, 0.3f));  // legs are chains too
rig.LookAt(someWorldPoint);                    // head + eyes, cone-clamped

rig.SetHandShape(HandSide.Left, "Fist");       // Open Relaxed Fist Point Peace Pinch
rig.RightHand.SetCurl(FingerKind.Index, 0.8f); // or drive fingers per-channel
```

Built-in IK chains: `LeftHand`, `RightHand`, `LeftFoot`, `RightFoot` — each with a pole
vector (elbows down/back, knees forward). Add your own chains by constructing
`IKChain` objects through `IKController`.

### Layer 3 - intents (high-level gestures)

```csharp
rig.RunIntent("wave");                                            // wave at the camera
rig.RunIntent("point", new IntentOptions { Target = target });    // point somewhere
rig.RunIntent("grab", new IntentOptions { Side = HandSide.Left });
rig.Intents.Stop("dance");                                        // looping intents
```

| Intent | Group | Description |
| --- | --- | --- |
| `wave` | side arm | raise hand, oscillate, return |
| `point` | side arm | IK to a world target, index extended, head looks |
| `grab` | side arm | reach, close hand, pull back |
| `reach` | both arms | converge both hands on a target |
| `thumbsup` | side arm | thumbs up beside the shoulder |
| `nod` / `shake` | head | procedural nodding / head shake |
| `shrug` | both arms | shoulders up, arms out |
| `clap` | both arms | three claps at chest height |
| `jump` | body | ballistic hop with leg tuck |
| `dance` | body | looping sway + alternating arm swings |
| `sit` / `stand` | body | full-body pose transitions |
| `look` | head | hold gaze on a point |
| `reset` | body | back to T-pose |

Intents declare **conflict groups** (`left_arm`, `head`, `body`, ...) — starting one
cancels the conflicting one and runs its cleanup, so a burst of AI commands can never
tangle the rig. Register your own in seconds:

```csharp
rig.Intents.Register(new IntentDef
{
    Name = "cheer",
    Group = "both_arms",
    DefaultDuration = 2.5f,
    Update = (ctx, p) =>
    {
        float up = MathX.EaseOut(Math.Clamp(p / 0.25f, 0, 1)) * MathX.Envelope(p, 0.05f, 0.2f);
        ctx.Rig.IK.SetTarget("LeftHand",  new Vector3(-0.45f, 1.4f + 0.5f * up, 0.1f));
        ctx.Rig.IK.SetTarget("RightHand", new Vector3( 0.45f, 1.4f + 0.5f * up, 0.1f));
    },
    End = ctx => { ctx.Rig.IK.Clear("LeftHand"); ctx.Rig.IK.Clear("RightHand"); },
});
```

### Record & playback

```csharp
rig.Recorder.Start("take1");
rig.RunIntent("wave");
// ... let it run ...
var clip = rig.Recorder.Stop();      // MotionClip
clip.Save("take1.json");             // human-readable JSON
rig.Player.Play(MotionClip.Load("take1.json"), speed: 0.5f, loop: true);
```

---

## Driving it from another process (the AI bridge)

Start the rig with the bridge, then connect from anything that can open a socket:

```bash
dotnet run --project demo/Marionette.Demo -- --bridge            # interactive + bridge :9420
dotnet run --project demo/Marionette.Demo -- --bridge-headless=30 # server-only for 30 s
```

Newline-delimited JSON. One command per line, one reply per command:

```jsonc
{"op":"intent.run","name":"point","target":[0.9,1.6,0.9],"id":1}
{"ok":true,"op":"intent.run","id":1,"data":{"done":true}}
```

### Protocol (v1)

| Op | Arguments | Effect |
| --- | --- | --- |
| `rig.info` | — | bone list, intents, poses, shapes, conventions |
| `rig.state` | `compact` | **full world snapshot** (56 bones, IK chains, hands) - the AI's eyes |
| `rig.reset` / `rig.set` | `smooth_rate`, `ambient` | reset / tune |
| `bone.get` | `bone` | world pos/rot + local delta |
| `bone.set` | `bone`, `rot` [x,y,z,w], `space` | absolute delta (local) or world rotation |
| `bone.rotate` / `bone.bend` / `bone.twist` / `bone.aim` / `bone.release` | ... | accumulate or aim |
| `hand.set` / `hand.curl` / `hand.spread` | `hand`, `shape`/`finger`, `value` | hand layer |
| `pose.play` / `pose.save` / `pose.list` | `name`, `blend` | pose layer |
| `ik.set` / `ik.clear` | `chain`, `pos`, `rot?`, `weight` | IK layer |
| `look.at` / `look.off` | `pos` | head + eyes |
| `intent.run` / `intent.stop` / `intent.list` | `name`, `target?`, `duration?`, `side?`, `loop?` | intent layer |
| `record.start` / `record.stop` / `play.file` / `play.stop` | `path?`, `speed?`, `loop?` | motion clips |
| `ping` / `exit` | — | liveness / disconnect |

Quaternions are `[x,y,z,w]`, positions `[x,y,z]`, units meters, unknown ops reply
`{"ok":false,"error":"..."}` — never crash the rig.

### Python (examples/marionette_client.py)

```python
from marionette_client import MarionetteClient
import time

with MarionetteClient() as rig:                    # 127.0.0.1:9420
    rig.intent("wave")
    # closed loop: watch the world, decide, act
    while rig.bone_world_pos("RightHand")[1] < 1.75:
        time.sleep(0.1)
    rig.hand("left", "fist")
    rig.ik("RightHand", [0.2, 1.7, 0.4])
    rig.pose("Sit")
```

Run it live: `python3 examples/marionette_client.py --demo`

### LLM tool calling

`examples/llm_tool_schema.json` is a ready-made OpenAI-style **tools** array that
maps every protocol op to a function an LLM can call — point it at the bridge and the
model can gesture, pose, look, walk through poses, and read `rig.state` for feedback.

---

## Project layout

```
Marionette.sln
src/Marionette.Core/        the library (no dependencies)
  MathX.cs                  quaternion helpers (LookRotation, twist/swing, cones)
  BoneId.cs, Bone.cs        56-bone table + hierarchy with semantic axes
  Skeleton.cs               hierarchy + forward kinematics
  Humanoid.cs               the T-pose rig builder (proportions, bend/twist axes)
  Smoother.cs               exponential quaternion/vector/float smoothing
  Pose.cs                   pose data + builder + built-in pose library
  Hands.cs                  20+ hand shapes + per-hand finger controller
  IK.cs                     TwoBoneIK (analytic + pole) and FABRIK solvers
  IKController.cs           chains (hands/feet), poles, head/eye look-at
  Intent.cs, IntentLibrary.cs   sequencer + 15 procedural gestures
  Motion.cs                 recorder, player, JSON clips
  BoneHandle.cs             layer-1 per-bone fluent API
  RigController.cs          the facade: Tick pipeline (intents → playback → hands
                            → smoothing → FK → IK → FK → record)
  Protocol.cs, RigServer.cs JSON protocol + TCP bridge
demo/Marionette.Demo/       console wireframe app (renderer, camera, showcase)
tests/Marionette.Tests/     33-test zero-dependency test suite
examples/                   marionette_client.py, llm_tool_schema.json
docs/                       preview.png, sample frames, skeleton snapshots
```

The Tick pipeline, in order: **intents → clip playback → hand shapes → smoothing →
FK → IK chains + look-at → FK → recording**. IK writes rotations directly (bypassing
smoothing) and syncs the smoother, so targets and IK never fight.

## Conventions

- meters, right-handed, **Y up**, character faces **+Z**, T-pose rest, palms down
- quaternions `[x,y,z,w]`, `System.Numerics` semantics (right-most rotation applies first)
- bone "local" frames are rest-aligned and parent-carried, so bend/twist axes are
  constant per bone — fingers curl toward the palm, elbows flex forward, knees back
- default IK poles: elbows down-back, knees forward; override per chain

## Testing

`dotnet run --project tests/Marionette.Tests` — 33 tests covering quaternion math,
FK geometry, IK reachability/clamping/pole behavior/knee anti-twist, look-at clamping,
poses, hand shapes, smoothing convergence, determinism, intent conflicts, record/play
round trips, the full JSON protocol, and a live TCP round trip. Zero test frameworks —
the runner is 100 lines.

## Notes & limits

- The rig is a *control* rig: no collision, physics, skinning or meshes — feed the
  world-space snapshot (`rig.state` / `SnapshotWorld()`) into whatever renders.
- Built-in proportions are ~1.81 m; scale via `new RigController(scale)`.
- The bridge executes queued commands on the rig thread inside `Tick` (64 per tick).
- Windows Terminal / most Linux terminals render the ANSI demo; plain pipes get
  colorless text automatically.

MIT licensed. Have fun puppeteering.
