using System.Numerics;

namespace Marionette;

/// <summary>
/// Built-in layer-3 gestures. All are procedural (no keyframes) and compose the
/// mid-level layers: IK chain targets, hand shapes, look-at and bone deltas.
/// Every gesture cleans up after itself (End releases IK targets and shapes).
/// </summary>
public static class IntentLibrary
{
    private static readonly Vector3 DefaultLook = new(0f, 1.6f, 10f);
    private const float ArmReach = 0.50f; // shoulder-to-fingertip at scale 1

    public static void RegisterAll(Sequencer seq)
    {
        seq.Register(Wave());
        seq.Register(Point());
        seq.Register(Grab());
        seq.Register(Reach());
        seq.Register(ThumbsUp());
        seq.Register(Nod());
        seq.Register(Shake());
        seq.Register(Shrug());
        seq.Register(Clap());
        seq.Register(Jump());
        seq.Register(Dance());
        seq.Register(Sit());
        seq.Register(Stand());
        seq.Register(Look());
        seq.Register(ResetIntent());
    }

    private static Vector3 FrontLook => new(0f, 1.6f, 10f);

    // ------------------------------------------------------------------ wave
    private static IntentDef Wave() => new()
    {
        Name = "wave",
        GroupOf = o => ((int)o.Side == 0 ? "left" : "right") + "_arm",
        DefaultDuration = 2.6f,
        Start = ctx =>
        {
            var rig = ctx.Rig;
            ctx.Mem["rest"] = ctx.B(ctx.HandBone()).RestWorldPosition;
            rig.SetHandShape(ctx.Opts.Side, "Open", 0.3f);
            rig.LookAt(FrontLook);
            rig.IK.SetTarget(ctx.HandChain(), (Vector3)ctx.Mem["rest"]);
        },
        Update = (ctx, p) =>
        {
            var rig = ctx.Rig;
            var rest = (Vector3)ctx.Mem["rest"];
            float sx = ctx.Sign();
            var raised = new Vector3(sx * 0.50f, 1.95f, 0.10f);
            float raise = MathX.EaseOut(Math.Clamp(p / 0.20f, 0f, 1f)) * MathX.Envelope(p, 0.03f, 0.18f);
            float swing = MathF.Sin(p * MathF.PI * 2f * 3.0f) * 0.14f;
            var target = Vector3.Lerp(rest, raised, raise) + new Vector3(0f, 0f, swing * raise);
            rig.IK.SetTarget(ctx.HandChain(), target);
        },
        End = ctx =>
        {
            ctx.Rig.IK.Clear(ctx.HandChain());
            ctx.Rig.SetHandShape(ctx.Opts.Side, "Relaxed");
            ctx.Rig.LookAt(DefaultLook);
        },
    };

    // ----------------------------------------------------------------- point
    private static IntentDef Point() => new()
    {
        Name = "point",
        GroupOf = o => ((int)o.Side == 0 ? "left" : "right") + "_arm",
        DefaultDuration = 2.2f,
        Start = ctx =>
        {
            ctx.Rig.SetHandShape(ctx.Opts.Side, "Point", 0.2f);
            ctx.Rig.LookAt(ctx.Target);
        },
        Update = (ctx, p) =>
        {
            var rig = ctx.Rig;
            var shoulder = ctx.B(ctx.ArmBone()).WorldPosition;
            var dir = ctx.Target - shoulder;
            float dist = dir.Length();
            float reach = ArmReach * 0.95f;
            var handTarget = dist > reach ? shoulder + dir / dist * reach : ctx.Target;
            float w = MathX.Envelope(p, 0.15f, 0.15f);
            rig.IK.SetTarget(ctx.HandChain(), handTarget, weight: w);
        },
        End = ctx =>
        {
            ctx.Rig.IK.Clear(ctx.HandChain());
            ctx.Rig.SetHandShape(ctx.Opts.Side, "Relaxed");
            ctx.Rig.LookAt(DefaultLook);
        },
    };

    // ------------------------------------------------------------------ grab
    private static IntentDef Grab() => new()
    {
        Name = "grab",
        GroupOf = o => ((int)o.Side == 0 ? "left" : "right") + "_arm",
        DefaultDuration = 1.7f,
        Start = ctx =>
        {
            ctx.Rig.SetHandShape(ctx.Opts.Side, "Open", 0.25f);
            ctx.Mem["grabbed"] = 0f;
        },
        Update = (ctx, p) =>
        {
            var rig = ctx.Rig;
            float sx = ctx.Sign();
            var front = new Vector3(sx * 0.30f, 1.32f, 0.50f);
            var back = new Vector3(sx * 0.24f, 1.28f, 0.28f);
            float pull = MathX.EaseInOut(Math.Clamp((p - 0.55f) / 0.45f, 0f, 1f));
            var target = Vector3.Lerp(front, back, pull);
            float w = MathX.Envelope(p, 0.15f, 0.20f);
            rig.IK.SetTarget(ctx.HandChain(), target, weight: w);
            if (p > 0.45f && (float)ctx.Mem["grabbed"] == 0f)
            {
                ctx.Mem["grabbed"] = 1f;
                rig.SetHandShape(ctx.Opts.Side, "Grab", 0.25f);
            }
        },
        End = ctx =>
        {
            ctx.Rig.IK.Clear(ctx.HandChain());
            ctx.Rig.SetHandShape(ctx.Opts.Side, "Relaxed");
        },
    };

    // ----------------------------------------------------------------- reach
    private static IntentDef Reach() => new()
    {
        Name = "reach",
        Group = "both_arms",
        DefaultDuration = 2.0f,
        Start = ctx => ctx.Rig.SetHandShape(ctx.Opts.Side, "Open", 0.25f),
        Update = (ctx, p) =>
        {
            var rig = ctx.Rig;
            var target = ctx.Target;
            float w = MathX.Envelope(p, 0.15f, 0.20f);
            foreach (var (chain, arm) in new[] { ("LeftHand", BoneId.LeftUpperArm), ("RightHand", BoneId.RightUpperArm) })
            {
                var shoulder = rig[arm].WorldPosition;
                var dir = target - shoulder;
                float dist = dir.Length();
                var handTarget = dist > ArmReach * 0.95f ? shoulder + dir / dist * ArmReach * 0.95f : target;
                rig.IK.SetTarget(chain, handTarget, weight: w);
            }
        },
        End = ctx =>
        {
            ctx.Rig.IK.Clear("LeftHand");
            ctx.Rig.IK.Clear("RightHand");
        },
    };

    // -------------------------------------------------------------- thumbsUp
    private static IntentDef ThumbsUp() => new()
    {
        Name = "thumbsup",
        GroupOf = o => ((int)o.Side == 0 ? "left" : "right") + "_arm",
        DefaultDuration = 2.0f,
        Start = ctx => ctx.Rig.SetHandShape(ctx.Opts.Side, "ThumbsUp", 0.3f),
        Update = (ctx, p) =>
        {
            float sx = ctx.Sign();
            var up = new Vector3(sx * 0.36f, 1.66f, 0.26f);
            var rest = ctx.B(ctx.HandBone()).RestWorldPosition;
            float raise = MathX.EaseOut(Math.Clamp(p / 0.25f, 0f, 1f)) * MathX.Envelope(p, 0.05f, 0.20f);
            ctx.Rig.IK.SetTarget(ctx.HandChain(), Vector3.Lerp(rest, up, raise));
        },
        End = ctx =>
        {
            ctx.Rig.IK.Clear(ctx.HandChain());
            ctx.Rig.SetHandShape(ctx.Opts.Side, "Relaxed");
        },
    };

    // ------------------------------------------------------------------- nod
    private static IntentDef Nod() => new()
    {
        Name = "nod",
        Group = "head",
        DefaultDuration = 1.8f,
        Start = ctx => ctx.Rig.IK.LookAtEnabled = false,
        Update = (ctx, p) =>
        {
            float a = MathF.Sin(p * MathF.PI * 2f * 2f) * 0.30f * MathX.Envelope(p, 0.2f, 0.2f);
            ctx.B(BoneId.Head).SetLocalDelta(Quaternion.CreateFromAxisAngle(Vector3.UnitX, a));
        },
        End = ctx =>
        {
            ctx.B(BoneId.Head).Release();
            ctx.Rig.IK.LookAtEnabled = true;
            ctx.Rig.LookAt(DefaultLook);
        },
    };

    // ----------------------------------------------------------------- shake
    private static IntentDef Shake() => new()
    {
        Name = "shake",
        Group = "head",
        DefaultDuration = 1.8f,
        Start = ctx => ctx.Rig.IK.LookAtEnabled = false,
        Update = (ctx, p) =>
        {
            float a = MathF.Sin(p * MathF.PI * 2f * 2.2f) * 0.38f * MathX.Envelope(p, 0.2f, 0.2f);
            ctx.B(BoneId.Head).SetLocalDelta(Quaternion.CreateFromAxisAngle(Vector3.UnitY, a));
        },
        End = ctx =>
        {
            ctx.B(BoneId.Head).Release();
            ctx.Rig.IK.LookAtEnabled = true;
            ctx.Rig.LookAt(DefaultLook);
        },
    };

    // ----------------------------------------------------------------- shrug
    private static IntentDef Shrug() => new()
    {
        Name = "shrug",
        Group = "both_arms",
        DefaultDuration = 1.6f,
        Update = (ctx, p) =>
        {
            var rig = ctx.Rig;
            float k = MathX.Envelope(p, 0.25f, 0.25f);
            rig[BoneId.LeftShoulder].SetLocalDelta(PoseBuilder.Axis(0, 0, 1, 0.16f * k));
            rig[BoneId.RightShoulder].SetLocalDelta(PoseBuilder.Axis(0, 0, 1, -0.16f * k));
            rig[BoneId.LeftUpperArm].SetLocalDelta(PoseBuilder.Axis(0, 0, 1, 0.10f * k));
            rig[BoneId.RightUpperArm].SetLocalDelta(PoseBuilder.Axis(0, 0, 1, -0.10f * k));
            rig[BoneId.LeftLowerArm].SetLocalDelta(PoseBuilder.Bend(rig.Skeleton[BoneId.LeftLowerArm], 0.55f * k));
            rig[BoneId.RightLowerArm].SetLocalDelta(PoseBuilder.Bend(rig.Skeleton[BoneId.RightLowerArm], 0.55f * k));
            rig[BoneId.UpperChest].SetLocalDelta(PoseBuilder.Bend(rig.Skeleton[BoneId.UpperChest], -0.06f * k));
        },
        End = ctx =>
        {
            foreach (var id in new[] { BoneId.LeftShoulder, BoneId.RightShoulder, BoneId.LeftUpperArm,
                     BoneId.RightUpperArm, BoneId.LeftLowerArm, BoneId.RightLowerArm, BoneId.UpperChest })
                ctx.B(id).Release();
        },
    };

    // ------------------------------------------------------------------ clap
    private static IntentDef Clap() => new()
    {
        Name = "clap",
        Group = "both_arms",
        DefaultDuration = 2.2f,
        Update = (ctx, p) =>
        {
            var rig = ctx.Rig;
            float w = MathX.Envelope(p, 0.18f, 0.15f);
            var center = new Vector3(0f, 1.36f, 0.42f);
            float spread = 0.04f + 0.13f * MathF.Abs(MathF.Sin(p * MathF.PI * 3f));
            rig.IK.SetTarget("LeftHand", center + new Vector3(-spread, 0.02f, 0f), weight: w);
            rig.IK.SetTarget("RightHand", center + new Vector3(spread, 0.02f, 0f), weight: w);
            if (p > 0.2f)
            {
                rig.SetHandShape(HandSide.Left, "Open", 0.15f);
                rig.SetHandShape(HandSide.Right, "Open", 0.15f);
            }
        },
        End = ctx =>
        {
            ctx.Rig.IK.Clear("LeftHand");
            ctx.Rig.IK.Clear("RightHand");
            ctx.Rig.SetHandShape(HandSide.Left, "Relaxed");
            ctx.Rig.SetHandShape(HandSide.Right, "Relaxed");
        },
    };

    // ------------------------------------------------------------------ jump
    private static IntentDef Jump() => new()
    {
        Name = "jump",
        Group = "body",
        DefaultDuration = 1.1f,
        Update = (ctx, p) =>
        {
            var rig = ctx.Rig;
            float h = 4f * p * (1f - p);              // parabola, peak at mid-air
            rig[BoneId.Hips].SetDeltaPosition(new Vector3(0f, 0.32f * h, 0f));
            float tuck = MathF.Sin(MathF.PI * Math.Clamp(p, 0f, 1f));
            foreach (var leg in new[] { BoneId.LeftUpperLeg, BoneId.RightUpperLeg })
            {
                rig[leg].SetLocalDelta(PoseBuilder.Bend(rig.Skeleton[leg], -0.85f * tuck));
                rig[leg + 1].SetLocalDelta(PoseBuilder.Bend(rig.Skeleton[leg + 1], 0.85f * tuck));
                rig[leg + 2].SetLocalDelta(PoseBuilder.Bend(rig.Skeleton[leg + 2], 0.5f * tuck));
            }
            foreach (var (arm, sign) in new[] { (BoneId.LeftUpperArm, 1f), (BoneId.RightUpperArm, -1f) })
            {
                var rest = new Vector3(sign, 0f, 0f);
                var up = Vector3.Normalize(new Vector3(0.25f * sign, 0.95f, 0.15f));
                rig[arm].SetLocalDelta(MathX.FromToRotation(rest, Vector3.Normalize(Vector3.Lerp(rest, up, h))));
            }
        },
        End = ctx =>
        {
            ctx.B(BoneId.Hips).Release();
            foreach (var leg in new[] { BoneId.LeftUpperLeg, BoneId.RightUpperLeg })
                foreach (var off in new[] { 0, 1, 2 }) ctx.B(leg + off).Release();
            foreach (var arm in new[] { BoneId.LeftUpperArm, BoneId.RightUpperArm }) ctx.B(arm).Release();
        },
    };

    // ----------------------------------------------------------------- dance
    private static IntentDef Dance() => new()
    {
        Name = "dance",
        Group = "body",
        Loops = true,
        Start = ctx => ctx.Rig.IK.LookAtEnabled = false,
        Update = (ctx, t) =>
        {
            var rig = ctx.Rig;
            float w = MathF.PI * 2f * 0.9f;
            rig[BoneId.Hips].SetDeltaPosition(new Vector3(
                MathF.Sin(t * w) * 0.07f,
                MathF.Max(0f, MathF.Sin(t * w * 2f)) * 0.035f,
                0f));
            rig[BoneId.Hips].SetLocalDelta(Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Sin(t * w) * 0.16f));
            rig[BoneId.Head].SetLocalDelta(Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.Sin(t * w * 2f) * 0.10f));

            var l = new Vector3(-0.52f, 1.50f + MathF.Sin(t * w) * 0.20f, 0.12f + MathF.Cos(t * w) * 0.14f);
            var r = new Vector3(0.52f, 1.50f + MathF.Sin(t * w + MathF.PI) * 0.20f, 0.12f + MathF.Cos(t * w + MathF.PI) * 0.14f);
            rig.IK.SetTarget("LeftHand", l);
            rig.IK.SetTarget("RightHand", r);
            rig.SetHandShape(HandSide.Left, "Open", 0.4f);
            rig.SetHandShape(HandSide.Right, "Open", 0.4f);
        },
        End = ctx =>
        {
            var rig = ctx.Rig;
            rig[BoneId.Hips].Release();
            rig[BoneId.Head].Release();
            rig.IK.Clear("LeftHand");
            rig.IK.Clear("RightHand");
            rig.SetHandShape(HandSide.Left, "Relaxed");
            rig.SetHandShape(HandSide.Right, "Relaxed");
            rig.IK.LookAtEnabled = true;
            rig.LookAt(DefaultLook);
        },
    };

    // ------------------------------------------------------------------- sit
    private static IntentDef Sit() => new()
    {
        Name = "sit",
        Group = "body",
        DefaultDuration = 1.6f,
        Start = ctx => ctx.Rig.PlayPose("Sit", 0.9f),
        Update = (ctx, p) => { /* pose blender drives the transition */ },
    };

    // ----------------------------------------------------------------- stand
    private static IntentDef Stand() => new()
    {
        Name = "stand",
        Group = "body",
        DefaultDuration = 1.4f,
        Start = ctx => ctx.Rig.PlayPose("Idle", 0.8f),
        Update = (ctx, p) => { },
    };

    // ------------------------------------------------------------------ look
    private static IntentDef Look() => new()
    {
        Name = "look",
        Group = "head",
        DefaultDuration = 2.0f,
        Start = ctx => ctx.Rig.LookAt(ctx.Target),
        Update = (ctx, p) => { },
        End = ctx => ctx.Rig.LookAt(DefaultLook),
    };

    // ----------------------------------------------------------------- reset
    private static IntentDef ResetIntent() => new()
    {
        Name = "reset",
        Group = "body",
        DefaultDuration = 0.8f,
        Start = ctx => ctx.Rig.Reset(),
        Update = (ctx, p) => { },
    };
}
