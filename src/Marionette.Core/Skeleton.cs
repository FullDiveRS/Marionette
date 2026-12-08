using System.Numerics;

namespace Marionette;

/// <summary>
/// One bone of the skeleton. The rest pose (T-pose) is fixed; animation is stored
/// as a delta rotation relative to that rest orientation, expressed in the bone's
/// rest-aligned local frame (parent-carried). This makes semantic axes (bend / twist
/// / look) constant per bone, which is what AI controllers and IK need.
/// </summary>
public sealed class Bone
{
    public BoneId Id { get; }
    public string Name { get; }
    public Bone? Parent { get; internal set; }
    public List<Bone> Children { get; } = new();

    /// <summary>Rest offset from parent, in the parent's rest-local frame. Fixed.</summary>
    public Vector3 RestLocalPosition { get; }

    /// <summary>Rest orientation relative to the parent (identity for the built-in rig).</summary>
    public Quaternion RestLocalRotation { get; } = Quaternion.Identity;

    /// <summary>Animated delta rotation relative to rest (local space). Written by the rig.</summary>
    public Quaternion DeltaRotation { get; set; } = Quaternion.Identity;

    /// <summary>Animated delta position (local space) - used for root motion on Hips.</summary>
    public Vector3 DeltaPosition { get; set; } = Vector3.Zero;

    // ---- world state (recomputed by Skeleton.Update) ----------------------
    public Vector3 WorldPosition { get; internal set; }
    public Quaternion WorldRotation { get; internal set; } = Quaternion.Identity;

    /// <summary>World position of this bone in the rest T-pose (fixed after build).</summary>
    public Vector3 RestWorldPosition { get; internal set; }

    // ---- semantic metadata (constant, in rest-local frame) ----------------

    /// <summary>Unit direction of the bone toward its child at rest (rest-local frame).</summary>
    public Vector3 BoneDirLocal { get; internal set; } = Vector3.UnitY;

    /// <summary>Axis around which the bone flexes (fingers curl, elbow/knee flex). Null if none.</summary>
    public Vector3? BendAxisLocal { get; internal set; }

    /// <summary>Axis around which the bone twists (usually the bone direction).</summary>
    public Vector3 TwistAxisLocal { get; internal set; } = Vector3.UnitY;

    /// <summary>Direction the bone "looks" when used as an aim bone (head/eyes: +Z). Null if not an aim bone.</summary>
    public Vector3? LookDirLocal { get; internal set; }

    internal Bone(BoneId id, Vector3 restLocalPosition)
    {
        Id = id;
        Name = id.ToString();
        RestLocalPosition = restLocalPosition;
    }

    internal void Reset()
    {
        DeltaRotation = Quaternion.Identity;
        DeltaPosition = Vector3.Zero;
    }

    public override string ToString() => Name;
}

/// <summary>
/// The bone hierarchy plus forward kinematics. Topologically sorted so a single
/// pass updates every world transform.
/// </summary>
public sealed class Skeleton
{
    private readonly List<Bone> _topoOrder = new();
    private readonly Dictionary<BoneId, Bone> _byId = new();

    public Bone Root { get; }
    public IReadOnlyList<Bone> Bones => _topoOrder;
    public int Count => _topoOrder.Count;

    internal Skeleton(Bone root, IEnumerable<Bone> topoOrder)
    {
        Root = root;
        _topoOrder.AddRange(topoOrder);
        foreach (var b in _topoOrder) _byId[b.Id] = b;
        ComputeRestWorld();
        Update();
    }

    public Bone this[BoneId id] => _byId[id];

    public Bone? Find(BoneId id) => _byId.TryGetValue(id, out var b) ? b : null;

    /// <summary>Resets every bone's delta rotation/position to rest (T-pose).</summary>
    public void ResetPose()
    {
        foreach (var b in _topoOrder) b.Reset();
        Update();
    }

    /// <summary>Forward kinematics: recomputes every world position/rotation from deltas.</summary>
    public void Update()
    {
        foreach (var b in _topoOrder)
        {
            if (b.Parent is null)
            {
                b.WorldRotation = b.RestLocalRotation * b.DeltaRotation;
                b.WorldPosition = Vector3.Transform(b.RestLocalPosition, b.WorldRotation) + b.DeltaPosition;
            }
            else
            {
                b.WorldRotation = b.Parent.WorldRotation * b.RestLocalRotation * b.DeltaRotation;
                b.WorldPosition = b.Parent.WorldPosition
                                + Vector3.Transform(b.RestLocalPosition, b.Parent.WorldRotation)
                                + Vector3.Transform(b.DeltaPosition, b.Parent.WorldRotation);
            }
        }
    }

    private void ComputeRestWorld()
    {
        foreach (var b in _topoOrder)
        {
            if (b.Parent is null)
            {
                b.RestWorldPosition = b.RestLocalPosition;
            }
            else
            {
                b.RestWorldPosition = b.Parent.RestWorldPosition
                                    + Vector3.Transform(b.RestLocalPosition, b.Parent.RestLocalRotation);
            }
        }
    }
}
