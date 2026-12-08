using System.Numerics;

namespace Marionette;

/// <summary>
/// A named snapshot of bone delta rotations (relative to the T-pose rest), plus
/// optional delta positions (root motion, e.g. sitting lowers the hips).
/// Poses are the mid-level control layer: rig.Poses.Play("Sit", 0.4f).
/// </summary>
public sealed class Pose
{
    public string Name { get; }
    public Dictionary<BoneId, Quaternion> Rotations { get; } = new();
    public Dictionary<BoneId, Vector3> Positions { get; } = new();

    public Pose(string name) => Name = name;

    public Quaternion GetRotation(BoneId id) => Rotations.TryGetValue(id, out var q) ? q : Quaternion.Identity;
    public Vector3 GetPosition(BoneId id) => Positions.TryGetValue(id, out var v) ? v : Vector3.Zero;

    public IEnumerable<BoneId> AffectedBones => Rotations.Keys.Union(Positions.Keys);

    /// <summary>The identity pose: everything at rest (T-pose).</summary>
    public static Pose TPose() => new("T-Pose");

    /// <summary>Captures the current deltas of a whole skeleton into a new pose.</summary>
    public static Pose Capture(Skeleton skeleton, string name)
    {
        var p = new Pose(name);
        foreach (var b in skeleton.Bones)
        {
            if (b.DeltaRotation != Quaternion.Identity) p.Rotations[b.Id] = b.DeltaRotation;
            if (b.DeltaPosition != Vector3.Zero) p.Positions[b.Id] = b.DeltaPosition;
        }
        return p;
    }
}

/// <summary>Helpers for authoring pose delta quaternions from a skeleton's semantic axes.</summary>
public static class PoseBuilder
{
    /// <summary>Delta that bends the bone around its semantic bend axis (e.g. elbow flex).</summary>
    public static Quaternion Bend(Bone bone, float radians)
        => bone.BendAxisLocal is { } axis ? Quaternion.CreateFromAxisAngle(axis, radians) : Quaternion.Identity;

    /// <summary>Delta that twists the bone around its own direction axis.</summary>
    public static Quaternion Twist(Bone bone, float radians)
        => Quaternion.CreateFromAxisAngle(bone.TwistAxisLocal, radians);

    /// <summary>Delta around an arbitrary rest-local axis.</summary>
    public static Quaternion Axis(float x, float y, float z, float radians)
        => Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(x, y, z)), radians);

    /// <summary>Delta that swings the bone direction from rest toward a rest-local direction.</summary>
    public static Quaternion Aim(Bone bone, Vector3 localDir)
        => MathX.FromToRotation(bone.BoneDirLocal, Vector3.Normalize(localDir));
}

/// <summary>
/// Built-in pose library + user pose storage. All built-ins are generated
/// procedurally from the rig's semantic axes, so they follow any rig scale.
/// </summary>
public sealed class PoseLibrary
{
    private readonly Dictionary<string, Pose> _poses = new(StringComparer.OrdinalIgnoreCase);

    public PoseLibrary(Skeleton skeleton)
    {
        Build(skeleton);
    }

    private void Build(Skeleton sk)
    {
        Bone B(BoneId id) => sk[id];
        const float D = MathF.PI / 180f;

        // ---- T-Pose ----
        Add(Pose.TPose());

        // ---- Idle: subtle natural stance ----
        var idle = new Pose("Idle");
        idle.Rotations[BoneId.Spine] = PoseBuilder.Axis(1, 0, 0.3f, 2.5f * D);
        idle.Rotations[BoneId.Chest] = PoseBuilder.Axis(1, 0, 0, 2f * D);
        idle.Rotations[BoneId.UpperChest] = PoseBuilder.Axis(1, 0, 0, 1.5f * D);
        idle.Rotations[BoneId.Neck] = PoseBuilder.Bend(B(BoneId.Neck), -3f * D);
        foreach (var (side, sign) in new[] { (BoneId.LeftUpperArm, 1f), (BoneId.RightUpperArm, -1f) })
        {
            idle.Rotations[side] = PoseBuilder.Axis(0, 0, -sign, 62f * D);
            idle.Rotations[side + 1] = PoseBuilder.Bend(B(side + 1), 12f * D);   // elbow (LowerArm = +1)
            idle.Rotations[side + 2] = PoseBuilder.Twist(B(side + 2), -sign * 6f * D);
        }
        foreach (var (leg, sign) in new[] { (BoneId.LeftUpperLeg, 1f), (BoneId.RightUpperLeg, -1f) })
        {
            idle.Rotations[leg] = PoseBuilder.Bend(B(leg), -2f * D);
            idle.Rotations[leg + 1] = PoseBuilder.Bend(B(leg + 1), 3f * D);
        }
        Add(idle);

        // ---- Relaxed: arms hang low, slight slouch ----
        var relaxed = new Pose("Relaxed");
        relaxed.Rotations[BoneId.Spine] = PoseBuilder.Bend(B(BoneId.Spine), 4f * D);
        relaxed.Rotations[BoneId.Chest] = PoseBuilder.Bend(B(BoneId.Chest), 3f * D);
        relaxed.Rotations[BoneId.Neck] = PoseBuilder.Bend(B(BoneId.Neck), -6f * D);
        foreach (var (side, sign) in new[] { (BoneId.LeftUpperArm, 1f), (BoneId.RightUpperArm, -1f) })
        {
            relaxed.Rotations[side] = PoseBuilder.Axis(0, 0, -sign, 74f * D);
            relaxed.Rotations[side + 1] = PoseBuilder.Bend(B(side + 1), 16f * D);
        }
        Add(relaxed);

        // ---- Guard: fists up, boxing stance ----
        var guard = new Pose("Guard");
        foreach (var (side, sign) in new[] { (BoneId.LeftUpperArm, 1f), (BoneId.RightUpperArm, -1f) })
        {
            Vector3 diag = Vector3.Normalize(new Vector3(0.55f * sign, -0.30f, 0.72f));
            guard.Rotations[side] = PoseBuilder.Aim(B(side), diag);
            guard.Rotations[side + 1] = PoseBuilder.Bend(B(side + 1), 105f * D);
            guard.Rotations[side + 2] = PoseBuilder.Twist(B(side + 2), -sign * 20f * D);
        }
        guard.Rotations[BoneId.Spine] = PoseBuilder.Bend(B(BoneId.Spine), 5f * D);
        guard.Positions[BoneId.Hips] = new Vector3(0, -0.03f, 0);
        Add(guard);

        // ---- Superman: arms straight up ----
        var superman = new Pose("Superman");
        foreach (var (side, sign) in new[] { (BoneId.LeftUpperArm, 1f), (BoneId.RightUpperArm, -1f) })
        {
            superman.Rotations[side] = PoseBuilder.Aim(B(side), new Vector3(0.12f * sign, 0.99f, 0));
            superman.Rotations[side + 1] = PoseBuilder.Bend(B(side + 1), 4f * D);
        }
        superman.Rotations[BoneId.Chest] = PoseBuilder.Bend(B(BoneId.Chest), -5f * D);
        superman.Rotations[BoneId.UpperChest] = PoseBuilder.Bend(B(BoneId.UpperChest), -5f * D);
        superman.Rotations[BoneId.Head] = PoseBuilder.Bend(B(BoneId.Head), -8f * D);
        Add(superman);

        // ---- Sit: hips lowered, thighs forward, shins down ----
        var sit = new Pose("Sit");
        sit.Positions[BoneId.Hips] = new Vector3(0, -0.42f, -0.02f);
        foreach (var leg in new[] { BoneId.LeftUpperLeg, BoneId.RightUpperLeg })
        {
            sit.Rotations[leg] = PoseBuilder.Bend(B(leg), -84f * D);       // thigh forward (negative knee-axis)
            sit.Rotations[leg + 1] = PoseBuilder.Bend(B(leg + 1), 84f * D); // shin vertical again
            sit.Rotations[leg + 2] = PoseBuilder.Bend(B(leg + 2), -18f * D); // foot flat
        }
        foreach (var (side, sign) in new[] { (BoneId.LeftUpperArm, 1f), (BoneId.RightUpperArm, -1f) })
        {
            sit.Rotations[side] = PoseBuilder.Axis(0, 0, -sign, 15f * D);
            sit.Rotations[side + 1] = PoseBuilder.Bend(B(side + 1), 45f * D);
        }
        sit.Rotations[BoneId.Spine] = PoseBuilder.Bend(B(BoneId.Spine), 4f * D);
        Add(sit);
    }

    private void Add(Pose pose) => _poses[pose.Name] = pose;

    /// <summary>All registered pose names (built-ins + user-saved).</summary>
    public IReadOnlyCollection<string> Names => _poses.Keys;

    public Pose? Find(string name) => _poses.TryGetValue(name, out var p) ? p : null;

    /// <summary>Registers (or replaces) a named pose.</summary>
    public void Register(Pose pose) => _poses[pose.Name] = pose;

    /// <summary>Saves the skeleton's current deltas as a named pose.</summary>
    public Pose CaptureCurrent(Skeleton skeleton, string name)
    {
        var p = Pose.Capture(skeleton, name);
        Register(p);
        return p;
    }
}
