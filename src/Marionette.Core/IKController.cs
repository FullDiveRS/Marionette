using System.Numerics;

namespace Marionette;

/// <summary>An IK target for a two-bone chain (hands/feet) with pole vector control.</summary>
public sealed class IKChain
{
    public required string Name { get; init; }
    public required BoneId Root { get; init; }
    public required BoneId Mid { get; init; }
    public required BoneId End { get; init; }
    public Vector3 Target { get; set; }
    /// <summary>Optional world rotation goal for the end bone (wrist/ankle orientation).</summary>
    public Quaternion? TargetRotation { get; set; }
    /// <summary>0..1 blend from the current end position to the target.</summary>
    public float PositionWeight { get; set; } = 1f;
    /// <summary>Direction the mid joint (elbow/knee) displaces toward.</summary>
    public Vector3 Pole { get; set; }
    /// <summary>+1 arms (align bend axes with hinge), -1 legs (avoid 180-degree twist).</summary>
    public float AlignSign { get; set; } = 1f;
    public bool Enabled { get; set; }
}

/// <summary>
/// Owns the rig's IK chains (built-in: LeftHand, RightHand, LeftFoot, RightFoot)
/// and the head/eye look-at. Solves in one pass during RigController.Tick.
/// </summary>
public sealed class IKController
{
    private readonly Skeleton _sk;
    private readonly Dictionary<string, IKChain> _chains = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(Bone bone, float maxAngle)> _lookBones = new();

    public bool LookAtEnabled { get; set; } = true;
    public Vector3 LookTarget { get; set; } = new(0f, 1.6f, 10f);
    public float HeadMaxAngle { get; set; } = 65f * MathF.PI / 180f;
    public float EyeMaxAngle { get; set; } = 30f * MathF.PI / 180f;
    public float HeadWeight { get; set; } = 1f;
    public float EyeWeight { get; set; } = 1f;

    internal IKController(Skeleton sk)
    {
        _sk = sk;
        AddBuiltins();
        _lookBones.Add((_sk[BoneId.Head], HeadMaxAngle));
        _lookBones.Add((_sk[BoneId.LeftEye], EyeMaxAngle));
        _lookBones.Add((_sk[BoneId.RightEye], EyeMaxAngle));
    }

    private void AddBuiltins()
    {
        _chains["LeftHand"] = new IKChain
        {
            Name = "LeftHand", Root = BoneId.LeftUpperArm, Mid = BoneId.LeftLowerArm, End = BoneId.LeftHand,
            Pole = Vector3.Normalize(new Vector3(0f, -0.8f, -0.45f)), AlignSign = 1f,
            Target = _sk[BoneId.LeftHand].RestWorldPosition,
        };
        _chains["RightHand"] = new IKChain
        {
            Name = "RightHand", Root = BoneId.RightUpperArm, Mid = BoneId.RightLowerArm, End = BoneId.RightHand,
            Pole = Vector3.Normalize(new Vector3(0f, -0.8f, -0.45f)), AlignSign = 1f,
            Target = _sk[BoneId.RightHand].RestWorldPosition,
        };
        _chains["LeftFoot"] = new IKChain
        {
            Name = "LeftFoot", Root = BoneId.LeftUpperLeg, Mid = BoneId.LeftLowerLeg, End = BoneId.LeftFoot,
            Pole = new Vector3(0f, 0f, 1f), AlignSign = -1f,
            Target = _sk[BoneId.LeftFoot].RestWorldPosition,
        };
        _chains["RightFoot"] = new IKChain
        {
            Name = "RightFoot", Root = BoneId.RightUpperLeg, Mid = BoneId.RightLowerLeg, End = BoneId.RightFoot,
            Pole = new Vector3(0f, 0f, 1f), AlignSign = -1f,
            Target = _sk[BoneId.RightFoot].RestWorldPosition,
        };
    }

    public IKChain? Find(string name) => _chains.TryGetValue(name, out var c) ? c : null;

    public IReadOnlyCollection<string> ChainNames => _chains.Keys;

    /// <summary>Sets a chain's world-space target. Weight 1 = fully at target.</summary>
    public bool SetTarget(string chainName, Vector3 pos, Quaternion? rotation = null, float weight = 1f)
    {
        if (!_chains.TryGetValue(chainName, out var c)) return false;
        c.Target = pos;
        c.TargetRotation = rotation;
        c.PositionWeight = Math.Clamp(weight, 0f, 1f);
        c.Enabled = true;
        return true;
    }

    public bool Clear(string chainName)
    {
        if (!_chains.TryGetValue(chainName, out var c)) return false;
        c.Enabled = false;
        c.TargetRotation = null;
        return true;
    }

    public void ClearAll()
    {
        foreach (var c in _chains.Values) { c.Enabled = false; c.TargetRotation = null; }
    }

    /// <summary>Solves all enabled chains, then head/eye look-at. Requires one FK pass
    /// beforehand; call skeleton.Update() afterwards.</summary>
    public void Solve(Action<BoneId, Quaternion> writeDirect)
    {
        foreach (var chain in _chains.Values)
        {
            if (!chain.Enabled) continue;
            var root = _sk[chain.Root];
            var mid = _sk[chain.Mid];
            var end = _sk[chain.End];

            Vector3 blended = Vector3.Lerp(end.WorldPosition, chain.Target, chain.PositionWeight);
            var sol = TwoBoneIK.Solve(
                root.WorldPosition, mid.WorldPosition, end.WorldPosition, blended,
                root.BoneDirLocal, mid.BoneDirLocal,
                root.BendAxisLocal ?? Vector3.UnitY, mid.BendAxisLocal ?? Vector3.UnitY,
                chain.Pole, chain.AlignSign);

            var rootParent = root.Parent;
            if (rootParent is not null)
            {
                root.DeltaRotation = Quaternion.Inverse(rootParent.WorldRotation) * sol.RootWorldRotation;
                mid.DeltaRotation = Quaternion.Inverse(sol.RootWorldRotation) * sol.MidWorldRotation;

                if (chain.TargetRotation is { } tr)
                    end.DeltaRotation = Quaternion.Inverse(sol.MidWorldRotation) * tr;

                // keep smoothing in sync so IK results are not fought by the smoother
                writeDirect(root.Id, root.DeltaRotation);
                writeDirect(mid.Id, mid.DeltaRotation);
                if (chain.TargetRotation is not null) writeDirect(end.Id, end.DeltaRotation);
            }
        }

        SolveLookAt(writeDirect);
    }

    private void SolveLookAt(Action<BoneId, Quaternion> writeDirect)
    {
        if (!LookAtEnabled) return;
        foreach (var (bone, maxAngle) in _lookBones)
        {
            if (bone.LookDirLocal is not { } lookDir) continue;
            var parent = bone.Parent;
            if (parent is null) continue;

            Vector3 restLookWorld = Vector3.Transform(lookDir, parent.WorldRotation);
            Vector3 desired = LookTarget - bone.WorldPosition;
            if (desired.LengthSquared() < MathX.Epsilon) continue;
            desired = Vector3.Normalize(desired);
            desired = MathX.ClampToCone(restLookWorld, desired, maxAngle);

            Vector3 upHint = Vector3.Transform(Vector3.UnitY, parent.WorldRotation);
            Quaternion goal = MathX.LookRotation(desired, upHint) * MathX.FromToRotation(lookDir, Vector3.UnitZ);
            float weight = bone.Id == BoneId.Head ? HeadWeight : EyeWeight;
            if (weight <= 0f) continue;
            Quaternion blended = Quaternion.Slerp(bone.WorldRotation, goal, Math.Clamp(weight, 0f, 1f));
            bone.DeltaRotation = Quaternion.Inverse(parent.WorldRotation) * blended;
            writeDirect(bone.Id, bone.DeltaRotation);
        }
    }
}
