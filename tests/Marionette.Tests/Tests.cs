using System.Numerics;
using System.Text.Json;

namespace Marionette.Tests;

public static class MathTests
{
    [Test]
    public static void LookRotationIdentity()
    {
        var q = MathX.LookRotation(Vector3.UnitZ, Vector3.UnitY);
        Assert.True(MathX.Nearly(q, Quaternion.Identity), "LookRotation(+Z,+Y) should be identity");
    }

    [Test]
    public static void LookRotationMapsZAndY()
    {
        var forward = Vector3.Normalize(new Vector3(1f, 0f, 1f));
        var q = MathX.LookRotation(forward, Vector3.UnitY);
        var z = Vector3.Transform(Vector3.UnitZ, q);
        Assert.NearVec(z, forward, 1e-4f, "+Z must map to forward");
        var up = Vector3.Transform(Vector3.UnitY, q);
        Assert.True(Vector3.Dot(up, Vector3.UnitY) > 0.99f, "up should stay up");
    }

    [Test]
    public static void FromToRotationAntiParallel()
    {
        var q = MathX.FromToRotation(Vector3.UnitZ, -Vector3.UnitZ);
        var z = Vector3.Transform(Vector3.UnitZ, q);
        Assert.NearVec(z, -Vector3.UnitZ, 1e-5f, "antiparallel case must rotate 180 deg");
    }

    [Test]
    public static void TwistSwingDecompose()
    {
        var swing = MathX.FromToRotation(Vector3.UnitY, Vector3.Normalize(new Vector3(0.4f, 1f, 0.2f)));
        var twist = Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(0.4f, 1f, 0.2f)), 0.6f);
        var q = swing * twist;
        var t = MathX.Twist(q, Vector3.Normalize(new Vector3(0.4f, 1f, 0.2f)));
        Assert.True(MathF.Abs(MathF.Abs(Quaternion.Dot(t, twist)) - 1f) < 1e-3f, "twist extraction mismatch");
    }

    [Test]
    public static void ClampToConeWorks()
    {
        var clamped = MathX.ClampToCone(Vector3.UnitZ, new Vector3(0f, 1f, 0.2f), 0.6f);
        float a = MathX.Angle(Vector3.UnitZ, clamped);
        Assert.Near(a, 0.6f, 1e-3f, "clamped angle mismatch");
    }
}

public static class SkeletonTests
{
    [Test]
    public static void BoneCountAndTopology()
    {
        var rig = new RigController();
        Assert.True(rig.BoneCount == BoneTable.BoneCount, $"expected {BoneTable.BoneCount} bones, got {rig.BoneCount}");
        var seen = new HashSet<BoneId>();
        foreach (var b in rig.Skeleton.Bones)
        {
            if (b.Parent is not null) Assert.True(seen.Contains(b.Parent.Id), "parents must come before children");
            seen.Add(b.Id);
        }
        Assert.True(seen.Count == BoneTable.BoneCount, "every BoneId should exist exactly once");
    }

    [Test]
    public static void TPoseGeometry()
    {
        var rig = new RigController();
        rig.Tick(0.016f);
        Assert.Near(rig[BoneId.Head].WorldPosition.Y, 1.61f, 0.02f, "head height");
        Assert.Near(rig[BoneId.HeadTop].WorldPosition.Y, 1.81f, 0.02f, "total height");
        Assert.Near(rig[BoneId.RightHand].WorldPosition.X, -0.71f, 0.02f, "right hand x");
        Assert.Near(rig[BoneId.LeftHand].WorldPosition.X, 0.71f, 0.02f, "left hand x");
        Assert.Near(rig[BoneId.LeftToe].WorldPosition.Y, 0.02f, 0.03f, "toe near ground");
        Assert.Near(rig[BoneId.LeftIndex3].WorldPosition.X, 0.87f, 0.03f, "fingertip span");
        Assert.Near(rig[BoneId.LeftUpperArm].WorldPosition.Y, rig[BoneId.RightUpperArm].WorldPosition.Y, 1e-4f, "arms level in T-pose");
    }

    [Test]
    public static void RestWorldMatchesInitialWorld()
    {
        var rig = new RigController { AmbientLife = false };  // breathing would offset the chest
        rig.Tick(0.016f);
        foreach (var b in rig.Skeleton.Bones)
            Assert.NearVec(b.WorldPosition, b.RestWorldPosition, 0.02f, $"bone {b.Name} should sit at rest after tick");
    }
}

public static class ControlTests
{
    private const float Dt = 1f / 30f;

    [Test]
    public static void FingerCurlMovesTowardPalm()
    {
        var rig = new RigController();
        for (int i = 0; i < 3; i++) rig.Tick(Dt);
        var tip = rig[BoneId.RightIndex3];
        float yBefore = tip.WorldPosition.Y;
        rig.RightHand.SetCurl(FingerKind.Index, 1f);   // fingers are owned by the hand layer
        for (int i = 0; i < 60; i++) rig.Tick(Dt);
        Assert.True(tip.WorldPosition.Y < yBefore - 0.03f, "curled fingertip must move down toward the palm");
    }

    [Test]
    public static void SmoothingConverges()
    {
        var rig = new RigController { SmoothRate = 30f };
        rig[BoneId.LeftLowerArm].Bend(1.0f);
        for (int i = 0; i < 120; i++) rig.Tick(Dt);
        var target = rig.GetRotationTargetPublic(BoneId.LeftLowerArm);
        var current = rig[BoneId.LeftLowerArm].LocalDelta;
        Assert.True(MathF.Abs(MathF.Abs(Quaternion.Dot(target, current)) - 1f) < 1e-3f, "smoother must converge to target");
    }

    [Test]
    public static void HandFistPullsFingertipsIn()
    {
        var rig = new RigController();
        for (int i = 0; i < 5; i++) rig.Tick(Dt);
        var hand = rig[BoneId.RightHand].WorldPosition;
        float openDist = (rig[BoneId.RightIndex3].WorldPosition - hand).Length();
        rig.SetHandShape(HandSide.Right, "Fist");
        for (int i = 0; i < 60; i++) rig.Tick(Dt);
        float fistDist = (rig[BoneId.RightIndex3].WorldPosition - hand).Length();
        Assert.True(fistDist < openDist * 0.93f, $"fist should pull fingertips in ({openDist:0.00} -> {fistDist:0.00})");
    }

    [Test]
    public static void PoseIdleDropsArms()
    {
        var rig = new RigController();
        for (int i = 0; i < 3; i++) rig.Tick(Dt);
        float yRest = rig[BoneId.RightLowerArm].WorldPosition.Y;
        rig.PlayPose("Idle");
        for (int i = 0; i < 60; i++) rig.Tick(Dt);
        float yIdle = rig[BoneId.RightLowerArm].WorldPosition.Y;
        Assert.True(yIdle < yRest - 0.2f, $"Idle must lower the arms ({yRest:0.00} -> {yIdle:0.00})");
    }

    [Test]
    public static void PoseSitLowersHipsAndBendsKnees()
    {
        var rig = new RigController();
        rig.RunIntent("sit");
        for (int i = 0; i < 90; i++) rig.Tick(Dt);
        Assert.Near(rig[BoneId.Hips].WorldPosition.Y, 0.53f, 0.08f, "hips lowered while sitting");
        var knee = rig[BoneId.LeftLowerLeg].WorldPosition;
        var ankle = rig[BoneId.LeftFoot].WorldPosition;
        Assert.True(ankle.Y < knee.Y - 0.2f, "shin should hang down from the knee when sitting");
    }

    [Test]
    public static void TickDeterministic()
    {
        var a = new RigController();
        var b = new RigController();
        for (int i = 0; i < 20; i++)
        {
            a.Tick(Dt);
            b.Tick(Dt);
        }
        a.RunIntent("wave");
        b.RunIntent("wave");
        for (int i = 0; i < 60; i++)
        {
            a.Tick(Dt);
            b.Tick(Dt);
        }
        var ha = a[BoneId.RightHand].WorldPosition;
        var hb = b[BoneId.RightHand].WorldPosition;
        Assert.NearVec(ha, hb, 1e-3f, "two identical rigs must stay in lockstep");
    }
}

public static class IKTests
{
    private const float Dt = 1f / 30f;

    [Test]
    public static void TwoBoneIKReachesReachableTarget()
    {
        var rig = new RigController();
        for (int i = 0; i < 3; i++) rig.Tick(Dt);
        var shoulder = rig[BoneId.LeftUpperArm].WorldPosition;
        var target = shoulder + new Vector3(0.1f, -0.1f, 0.35f);
        rig.IK.SetTarget("LeftHand", target);
        for (int i = 0; i < 90; i++) rig.Tick(Dt);
        var hand = rig[BoneId.LeftHand].WorldPosition;
        Assert.NearVec(hand, target, 0.012f, "hand must reach the IK target");
    }

    [Test]
    public static void TwoBoneIKClampsUnreachable()
    {
        var rig = new RigController();
        for (int i = 0; i < 3; i++) rig.Tick(Dt);
        var shoulder = rig[BoneId.LeftUpperArm].WorldPosition;
        var target = shoulder + new Vector3(0f, 0f, 2.5f); // far beyond reach
        rig.IK.SetTarget("LeftHand", target);
        for (int i = 0; i < 60; i++) rig.Tick(Dt);
        var hand = rig[BoneId.LeftHand].WorldPosition;
        float dist = (hand - shoulder).Length();
        Assert.True(dist <= 0.52f * 0.99f + 0.02f, $"arm must clamp to max reach, got {dist:0.00}");
    }

    [Test]
    public static void ElbowPoleKeepsElbowBelow()
    {
        var rig = new RigController();
        for (int i = 0; i < 3; i++) rig.Tick(Dt);
        var shoulder = rig[BoneId.LeftUpperArm].WorldPosition;
        var target = shoulder + new Vector3(0f, 0.05f, 0.42f);
        rig.IK.SetTarget("LeftHand", target);
        for (int i = 0; i < 60; i++) rig.Tick(Dt);
        var elbow = rig[BoneId.LeftLowerArm].WorldPosition;
        Assert.True(elbow.Y < shoulder.Y - 0.02f, $"elbow must stay below the shoulder line (pole down), got y={elbow.Y:0.00} vs shoulder y={shoulder.Y:0.00}");
        Assert.True(elbow.Z < target.Z - 0.02f, "elbow must stay behind the wrist (pole back)");
    }

    [Test]
    public static void KneePointsForwardWithoutTwist()
    {
        var rig = new RigController();
        for (int i = 0; i < 3; i++) rig.Tick(Dt);
        var footRest = rig[BoneId.LeftFoot].RestWorldPosition;
        rig.IK.SetTarget("LeftFoot", footRest + new Vector3(0f, 0.05f, 0.10f));
        for (int i = 0; i < 60; i++) rig.Tick(Dt);
        var hip = rig[BoneId.LeftUpperLeg].WorldPosition;
        var knee = rig[BoneId.LeftLowerLeg].WorldPosition;
        Assert.True(knee.Z > hip.Z + 0.01f, $"knee must point forward (z={knee.Z:0.00} vs hip z={hip.Z:0.00})");
        // no 180-degree shin flip: shin direction should still point roughly downward
        var shin = rig[BoneId.LeftLowerLeg];
        var worldShinDir = Vector3.Transform(shin.BoneDir, shin.WorldRotation);
        Assert.True(worldShinDir.Y < -0.5f, $"shin must keep pointing down, got {worldShinDir}");
    }

    [Test]
    public static void LookAtClampsHeadAngle()
    {
        var rig = new RigController();
        for (int i = 0; i < 3; i++) rig.Tick(Dt);
        rig.LookAt(new Vector3(0f, 1.5f, -3f)); // behind the character
        for (int i = 0; i < 90; i++) rig.Tick(Dt);
        var head = rig[BoneId.Head];
        var lookWorld = Vector3.Transform(head.LookDir!.Value, head.WorldRotation);
        var restLook = Vector3.Transform(head.LookDir!.Value, rig.Skeleton[BoneId.Neck].WorldRotation);
        float a = MathX.Angle(restLook, lookWorld);
        Assert.True(a <= 65f * MathF.PI / 180f + 0.05f, $"head look angle must clamp to ~65 deg, got {a * 180f / MathF.PI:0.0}");
    }

    [Test]
    public static void MoveToRoutesToChain()
    {
        var rig = new RigController();
        var target = new Vector3(0.3f, 1.6f, 0.4f);
        rig[BoneId.LeftHand].MoveTo(target);
        for (int i = 0; i < 60; i++) rig.Tick(Dt);
        Assert.NearVec(rig[BoneId.LeftHand].WorldPosition, target, 0.015f, "MoveTo should drive the hand chain");
    }
}

public static class MotionTests
{
    private const float Dt = 1f / 30f;

    [Test]
    public static void RecordPlaybackRoundTrip()
    {
        var a = new RigController();
        a.Recorder.Start("test");
        a.RunIntent("wave");
        for (int i = 0; i < 60; i++) a.Tick(Dt);
        var clip = a.Recorder.Stop();
        Assert.True(clip.Frames.Count >= 45, $"expected ~60 frames, got {clip.Frames.Count}");
        Assert.True(clip.Duration > 1.5f, "clip duration should cover the recording");

        // save + reload
        string path = Path.Combine(Path.GetTempPath(), "marionette_test_clip.json");
        clip.Save(path);
        var loaded = MotionClip.Load(path);
        Assert.True(loaded.Frames.Count == clip.Frames.Count, "round trip frame count mismatch");
        Assert.Near(loaded.Duration, clip.Duration, 0.02f, "round trip duration mismatch");

        // replay into a fresh rig and compare (both settle into the same waving pose)
        var b = new RigController();
        b.Player.Play(loaded);
        for (int i = 0; i < 60 + 40; i++) b.Tick(Dt);
        var ha = a[BoneId.RightHand].WorldPosition;
        var hb = b[BoneId.RightHand].WorldPosition;
        Assert.True((ha - hb).Length() < 0.06f, $"replayed hand pose diverged: {ha} vs {hb}");
        File.Delete(path);
    }

    [Test]
    public static void PlaybackLoops()
    {
        var clip = new MotionClip { Name = "loop", SampleHz = 30 };
        for (int i = 0; i < 30; i++)
            clip.Frames.Add(new MotionFrame
            {
                Time = i / 30f,
                Rotations = Repeat(Quaternion.CreateFromAxisAngle(Vector3.UnitX, i / 30f)),
            });

        var rig = new RigController();
        rig.Player.Play(clip, loop: true);
        for (int i = 0; i < 200; i++) rig.Tick(Dt);
        Assert.True(rig.Player.IsPlaying, "looping clip must keep playing");
    }

    private static float[] Repeat(Quaternion q)
    {
        var arr = new float[BoneTable.BoneCount * 4];
        for (int i = 0; i < BoneTable.BoneCount; i++)
        {
            arr[i * 4] = q.X; arr[i * 4 + 1] = q.Y; arr[i * 4 + 2] = q.Z; arr[i * 4 + 3] = q.W;
        }
        return arr;
    }
}

public static class IntentTests
{
    private const float Dt = 1f / 30f;

    [Test]
    public static void UnknownIntentReturnsFalse()
    {
        var rig = new RigController();
        Assert.True(!rig.RunIntent("does_not_exist"), "unknown intents must return false");
    }

    [Test]
    public static void WaveRaisesHand()
    {
        var rig = new RigController();
        for (int i = 0; i < 3; i++) rig.Tick(Dt);
        float yRest = rig[BoneId.RightHand].WorldPosition.Y;
        rig.RunIntent("wave");
        for (int i = 0; i < 50; i++) rig.Tick(Dt);
        float yWave = rig[BoneId.RightHand].WorldPosition.Y;
        Assert.True(yWave > yRest + 0.25f, $"waving must raise the hand ({yRest:0.00} -> {yWave:0.00})");
        rig.Tick(Dt); rig.Tick(Dt);
    }

    [Test]
    public static void ConflictGroupCancelsPrevious()
    {
        var rig = new RigController();
        rig.RunIntent("wave");
        for (int i = 0; i < 20; i++) rig.Tick(Dt);
        rig.RunIntent("point", new IntentOptions { Target = new Vector3(0.9f, 1.5f, 0.9f) });
        Assert.True(!rig.Intents.ActiveNames.Contains("wave"), "point must cancel wave (same arm group)");
        Assert.True(rig.Intents.ActiveNames.Contains("point"), "point should be active");
        for (int i = 0; i < 50; i++) rig.Tick(Dt);
    }

    [Test]
    public static void IntentEndCleansUpChain()
    {
        var rig = new RigController();
        rig.RunIntent("thumbsup");
        for (int i = 0; i < 80; i++) rig.Tick(Dt); // 2.6s intent finishes
        Assert.True(!rig.Intents.ActiveNames.Contains("thumbsup"), "intent must end");
        var chain = rig.IK.Find("RightHand")!;
        Assert.True(!chain.Enabled, "End must release the IK chain");
    }

    [Test]
    public static void JumpLiftsHips()
    {
        var rig = new RigController();
        float yRest = rig[BoneId.Hips].WorldPosition.Y;
        rig.RunIntent("jump");
        for (int i = 0; i < 10; i++) rig.Tick(Dt); // mid-air at t=0.33
        float yAir = rig[BoneId.Hips].WorldPosition.Y;
        Assert.True(yAir > yRest + 0.05f, $"hips must lift during jump ({yRest:0.00} -> {yAir:0.00})");
        for (int i = 0; i < 40; i++) rig.Tick(Dt);
        float yLand = rig[BoneId.Hips].WorldPosition.Y;
        Assert.Near(yLand, yRest, 0.05f, "hips must return after landing");
    }
}

public static class ProtocolTests
{
    private const float Dt = 1f / 30f;

    private static JsonElement Body(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static Dictionary<string, object?> Exec(RigController rig, string json)
        => Protocol.Execute(rig, Body(json));

    [Test]
    public static void InfoAndState()
    {
        var rig = new RigController();
        var info = Exec(rig, """{"op":"rig.info"}""");
        Assert.True((bool)info["ok"]!, "rig.info must succeed");
        var data = (Dictionary<string, object?>)info["data"]!;
        Assert.True((int)data["bones"]! == BoneTable.BoneCount, "info must report 58 bones");

        var state = Exec(rig, """{"op":"rig.state","compact":true}""");
        Assert.True((bool)state["ok"]!, "rig.state must succeed");
    }

    [Test]
    public static void BoneSetGetRotate()
    {
        var rig = new RigController();
        var r = Exec(rig, """{"op":"bone.rotate","bone":"left_forearm","axis":[0,-1,0],"angle":1.0,"space":"local"}""");
        Assert.True((bool)r["ok"]!, $"bone.rotate failed: {r.GetValueOrDefault("error")}");
        for (int i = 0; i < 30; i++) rig.Tick(Dt);
        var get = Exec(rig, """{"op":"bone.get","bone":"LeftLowerArm"}""");
        Assert.True((bool)get["ok"]!, "bone.get must succeed");
        var data = (Dictionary<string, object?>)get["data"]!;
        var delta = (float[])data["local_delta"]!;
        Assert.True(MathF.Abs(delta[0]) + MathF.Abs(delta[1]) + MathF.Abs(delta[2]) > 0.1f, "rotation must be applied");
    }

    [Test]
    public static void HandShapeIntentPose()
    {
        var rig = new RigController();
        Assert.True((bool)Exec(rig, """{"op":"hand.set","hand":"left","shape":"fist"}""")["ok"]!, "hand.set");
        Assert.True((bool)Exec(rig, """{"op":"intent.run","name":"wave","side":"left"}""")["ok"]!, "intent.run");
        Assert.True((bool)Exec(rig, """{"op":"pose.play","name":"Sit","blend":0.3}""")["ok"]!, "pose.play");
        Assert.True(!(bool)Exec(rig, """{"op":"pose.play","name":"nope"}""")["ok"]!, "unknown pose must fail");
        Assert.True(!(bool)Exec(rig, """{"op":"wat"}""")["ok"]!, "unknown op must fail");
        for (int i = 0; i < 10; i++) rig.Tick(Dt);
    }

    [Test]
    public static void IkSetAndLookAt()
    {
        var rig = new RigController();
        // reachable for the RIGHT arm (right shoulder sits at x=-0.19)
        var target = new Vector3(-0.05f, 1.6f, 0.45f);
        Assert.True((bool)Exec(rig, """{"op":"ik.set","chain":"RightHand","pos":[-0.05,1.6,0.45],"weight":1}""")["ok"]!, "ik.set");
        Assert.True((bool)Exec(rig, """{"op":"look.at","pos":[1.0,1.8,1.0]}""")["ok"]!, "look.at");
        for (int i = 0; i < 45; i++) rig.Tick(Dt);
        var hand = rig[BoneId.RightHand].WorldPosition;
        Assert.NearVec(hand, target, 0.015f, "hand must reach network IK target");
    }

    [Test]
    public static void RecordSaveAndPlaybackOverProtocol()
    {
        var rig = new RigController();
        string path = Path.Combine(Path.GetTempPath(), "marionette_proto_take.json");
        Exec(rig, """{"op":"intent.run","name":"nod"}""");
        Assert.True((bool)Exec(rig, """{"op":"record.start","name":"take"}""")["ok"]!, "record.start");
        for (int i = 0; i < 40; i++) rig.Tick(Dt);
        var stop = Exec(rig, $$"""{"op":"record.stop","path":"{{path}}"}""");
        Assert.True((bool)stop["ok"]!, "record.stop");
        var data = (Dictionary<string, object?>)stop["data"]!;
        Assert.True(File.Exists(path), "clip must be saved");
        var play = Exec(rig, $$"""{"op":"play.file","path":"{{path}}","loop":false}""");
        Assert.True((bool)play["ok"]!, "play.file");
        for (int i = 0; i < 50; i++) rig.Tick(Dt);
        File.Delete(path);
    }
}

public static class ServerTests
{
    [Test]
    public static void TcpRoundTrip()
    {
        var rig = new RigController();
        using var server = new RigServer(rig, 9467);
        Assert.True(server.Start(), $"server failed: {server.LastError}");

        using var client = new System.Net.Sockets.TcpClient();
        client.Connect(System.Net.IPAddress.Loopback, 9467);
        var stream = client.GetStream();
        var writer = new StreamWriter(stream) { AutoFlush = true, NewLine = "\n" };

        writer.WriteLine("""{"op":"rig.info","id":1}""");
        writer.WriteLine("""{"op":"hand.set","hand":"right","shape":"fist","id":2}""");
        writer.WriteLine("""{"op":"bone.get","bone":"Head","id":3}""");

        // read the 3 replies on a background task (ReadLine blocks on the buffered stream)
        var readTask = System.Threading.Tasks.Task.Run(() =>
        {
            using var r = new StreamReader(stream, leaveOpen: true);
            var lines = new List<string>();
            for (int i = 0; i < 3; i++)
            {
                var line = r.ReadLine();
                if (line is null) break;
                lines.Add(line);
            }
            return lines;
        });

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!readTask.IsCompleted && DateTime.UtcNow < deadline)
            rig.Tick(1f / 30f);              // server drains its queue inside Tick

        var lines = readTask.Result;
        Assert.True(lines.Count == 3, $"expected 3 replies, got {lines.Count}");
        var ids = new List<int>();
        foreach (var line in lines)
        {
            using var doc = JsonDocument.Parse(line);
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean(), $"server replied error: {line}");
            ids.Add(doc.RootElement.GetProperty("id").GetInt32());
        }
        Assert.True(ids.SequenceEqual(new[] { 1, 2, 3 }), "ids must echo in order");
    }
}
