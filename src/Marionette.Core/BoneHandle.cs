using System.Numerics;

namespace Marionette;

/// <summary>
/// Low-level (layer 1) control surface for a single bone. Every method returns
/// the handle for fluent chaining. Writes go through the rig's smoothing layer
/// so motion stays organic; use rig.Tick to advance the simulation.
///
/// Frames of reference:
///  - "local" axes live in the bone's rest-aligned frame carried by its parent
///    (the same frame the rig's semantic bend/twist axes use at rest).
///  - "world" axes are the global scene axes (Y up, front +Z).
/// </summary>
public readonly struct BoneHandle
{
    private readonly RigController _rig;
    private readonly Bone _bone;

    internal BoneHandle(RigController rig, Bone bone)
    {
        _rig = rig;
        _bone = bone;
    }

    public BoneId Id => _bone.Id;
    public string Name => _bone.Name;
    public Bone Raw => _bone;

    // ---- read state -------------------------------------------------------

    public Vector3 WorldPosition => _bone.WorldPosition;
    public Quaternion WorldRotation => _bone.WorldRotation;
    public Vector3 RestWorldPosition => _bone.RestWorldPosition;
    /// <summary>Current smoothed local delta rotation (what the bone is doing now).</summary>
    public Quaternion LocalDelta => _bone.DeltaRotation;
    public Vector3 LocalDeltaPosition => _bone.DeltaPosition;
    /// <summary>The sticky target the smoother is chasing.</summary>
    public Quaternion TargetDelta => _rig.GetRotationTarget(_bone.Id);

    /// <summary>Unit direction the bone points at rest (rest-local frame).</summary>
    public Vector3 BoneDir => _bone.BoneDirLocal;
    public Vector3? BendAxis => _bone.BendAxisLocal;
    public Vector3 TwistAxis => _bone.TwistAxisLocal;
    public Vector3? LookDir => _bone.LookDirLocal;

    // ---- writes (all become smoothing targets, applied on next Tick) ------

    /// <summary>Sets the absolute local delta rotation (relative to the T-pose rest).</summary>
    public BoneHandle SetLocalDelta(Quaternion delta)
    {
        _rig.SetRotationTarget(_bone.Id, delta);
        return this;
    }

    /// <summary>Accumulates a rotation around a rest-local axis (e.g. the bone's own
    /// bend/twist axis). Composes with existing targets.</summary>
    public BoneHandle RotateLocal(Vector3 axisLocal, float radians)
    {
        axisLocal = Vector3.Normalize(axisLocal);
        var q = Quaternion.CreateFromAxisAngle(axisLocal, radians);
        _rig.SetRotationTarget(_bone.Id, q * _rig.GetRotationTarget(_bone.Id));
        return this;
    }

    /// <summary>Rotates the bone around a world-space axis (through the bone's pivot).</summary>
    public BoneHandle RotateWorld(Vector3 axisWorld, float radians)
    {
        axisWorld = Vector3.Normalize(axisWorld);
        var parent = _bone.Parent;
        var parentRot = parent?.WorldRotation ?? Quaternion.Identity;
        var qWorld = Quaternion.CreateFromAxisAngle(axisWorld, radians);
        var qLocal = Quaternion.Inverse(parentRot) * qWorld * parentRot;
        _rig.SetRotationTarget(_bone.Id, qLocal * _rig.GetRotationTarget(_bone.Id));
        return this;
    }

    /// <summary>Makes the bone's semantic direction (look direction for head/eyes,
    /// otherwise the bone direction) point toward a world-space direction.</summary>
    public BoneHandle AimAt(Vector3 worldDir, Vector3? up = null)
    {
        var parent = _bone.Parent;
        var parentRot = parent?.WorldRotation ?? Quaternion.Identity;
        Vector3 aimFrom = _bone.LookDirLocal ?? _bone.BoneDirLocal;
        up ??= Vector3.Transform(Vector3.UnitY, parentRot);
        Quaternion goal = MathX.LookRotation(Vector3.Normalize(worldDir), up.Value)
                          * MathX.FromToRotation(aimFrom, Vector3.UnitZ);
        _rig.SetRotationTarget(_bone.Id, Quaternion.Inverse(parentRot) * goal);
        return this;
    }

    /// <summary>Accumulates flexion around the bone's semantic bend axis
    /// (fingers curl, elbows/knees flex). No-op for bones without a bend axis.</summary>
    public BoneHandle Bend(float radians)
        => _bone.BendAxisLocal is { } axis ? RotateLocal(axis, radians) : this;

    /// <summary>Accumulates twist around the bone's own direction axis.</summary>
    public BoneHandle Twist(float radians) => RotateLocal(_bone.TwistAxisLocal, radians);

    /// <summary>Sets the local delta position (root motion - only meaningful on Hips).</summary>
    public BoneHandle SetDeltaPosition(Vector3 localDelta)
    {
        _rig.SetPositionTarget(_bone.Id, localDelta);
        return this;
    }

    /// <summary>Accumulates local delta position.</summary>
    public BoneHandle MoveDelta(Vector3 localDelta)
    {
        _rig.SetPositionTarget(_bone.Id, _rig.GetPositionTarget(_bone.Id) + localDelta);
        return this;
    }

    /// <summary>Routes a world-space position goal to the bone's IK chain
    /// (hands/feet) or the head look-at. Throws for bones without a chain.</summary>
    public BoneHandle MoveTo(Vector3 worldPos, float weight = 1f)
    {
        switch (_bone.Id)
        {
            case BoneId.LeftHand: _rig.IK.SetTarget("LeftHand", worldPos, weight: weight); break;
            case BoneId.RightHand: _rig.IK.SetTarget("RightHand", worldPos, weight: weight); break;
            case BoneId.LeftFoot: _rig.IK.SetTarget("LeftFoot", worldPos, weight: weight); break;
            case BoneId.RightFoot: _rig.IK.SetTarget("RightFoot", worldPos, weight: weight); break;
            case BoneId.Head:
                _rig.IK.LookTarget = worldPos;
                _rig.IK.LookAtEnabled = true;
                break;
            default:
                throw new NotSupportedException(
                    $"Bone '{_bone.Name}' has no IK chain. Chains: {string.Join(", ", _rig.IK.ChainNames)}.");
        }
        return this;
    }

    /// <summary>Releases this bone back to its rest pose.</summary>
    public BoneHandle Release()
    {
        _rig.SetRotationTarget(_bone.Id, Quaternion.Identity);
        _rig.SetPositionTarget(_bone.Id, Vector3.Zero);
        return this;
    }

    public override string ToString() => _bone.Name;
}
