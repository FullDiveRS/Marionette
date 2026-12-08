using System.Numerics;

namespace Marionette;

public enum HandSide { Left, Right }

public enum FingerKind { Thumb = 0, Index = 1, Middle = 2, Ring = 3, Little = 4 }

/// <summary>A named hand shape: per-finger curl (0 = straight, 1 = fully curled),
/// per-finger spread, and an optional wrist rotation delta.</summary>
public sealed record HandShapeDef(string Name, float[] Curl, float[] Spread, Quaternion? WristDelta = null);

/// <summary>Built-in hand shapes, generated per hand from the rig geometry.</summary>
public static class HandShapes
{
    private static readonly Dictionary<string, HandShapeDef> ByName = new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyCollection<string> Names => ByName.Keys;

    static HandShapes()
    {
        float[] C(float t, float i, float m, float r, float l) => new[] { t, i, m, r, l };
        float[] S(float t, float i, float m, float r, float l) => new[] { t, i, m, r, l };

        void Add(HandShapeDef d) => ByName[d.Name] = d;

        Add(new HandShapeDef("Open",     C(0, 0, 0, 0, 0),        S(0, 1, 1, 1, 1)));
        Add(new HandShapeDef("Relaxed",  C(0.22f, .25f, .28f, .30f, .32f), S(0, 0.3f, 0.3f, 0.3f, 0.3f)));
        Add(new HandShapeDef("Fist",     C(1, 1, 1, 1, 1),        S(0, 0, 0, 0, 0)));
        Add(new HandShapeDef("Point",    C(0.65f, 0, 1, 1, 1),    S(0, 0, 0, 0, 0)));
        Add(new HandShapeDef("Peace",    C(0.85f, 0, 0, 1, 1),    S(0, 0.4f, 0.2f, 0, 0)));
        Add(new HandShapeDef("Pinch",    C(0.55f, 0.5f, 1, 1, 1), S(0, 0, 0, 0, 0)));
        Add(new HandShapeDef("Three",    C(0.7f, 0, 0, 0, 1),     S(0, 0.6f, 0.5f, 0.4f, 0)));
        Add(new HandShapeDef("Four",     C(1, 0, 0, 0, 0),        S(0, 1, 1, 1, 1)));
        Add(new HandShapeDef("Spread",   C(0.05f, .05f, .05f, .05f, .05f), S(0, 1.6f, 1.6f, 1.6f, 1.6f)));
        Add(new HandShapeDef("Claw",     C(0.62f, .6f, .62f, .64f, .66f), S(0, 1.0f, 1.0f, 1.0f, 1.0f)));
        Add(new HandShapeDef("Rock",     C(0.8f, 0, 1, 1, 0),     S(0, 0.5f, 0, 0, 0.5f)));
        Add(new HandShapeDef("Gun",      C(0, 0, 1, 1, 1),        S(0, 0, 0, 0, 0), GunWrist()));
        Add(new HandShapeDef("ThumbsUp", C(0, 1, 1, 1, 1),        S(0, 0, 0, 0, 0), ThumbsUpWrist()));
        Add(new HandShapeDef("OK",       C(0.5f, 0.55f, 0.5f, 1, 1), S(0, 0, 0, 0, 0)));
        Add(new HandShapeDef("Grab",     C(0.75f, .72f, .74f, .76f, .78f), S(0, 0, 0, 0, 0)));

        // Count(n): exactly n fingers extended (thumb first)
        for (int n = 0; n <= 5; n++)
        {
            var curl = new float[5];
            for (int f = 0; f < 5; f++) curl[f] = f < n ? 0f : 1f;
            Add(new HandShapeDef($"Count{n}", curl, S(0, 0.8f, 0.7f, 0.7f, 0.6f)));
        }
    }

    /// <summary>Rotates the wrist so the thumb points straight up (per side).</summary>
    private static Quaternion ThumbsUpWrist()
    {
        // thumb rest direction for the LEFT hand; right hand mirrors X (computed in HandController)
        return MathX.FromToRotation(Vector3.Normalize(new Vector3(0.64f, -0.14f, 0.64f)), Vector3.UnitY);
    }

    /// <summary>Rotates the wrist so the index finger points forward (+Z), palm down.</summary>
    private static Quaternion GunWrist()
        => MathX.FromToRotation(Vector3.UnitX, new Vector3(0, 0, 1));

    public static HandShapeDef? Find(string name)
        => ByName.TryGetValue(name, out var d) ? d : null;
}

/// <summary>
/// Drives the 15 finger bones + wrist of one hand. The AI talks in shapes and
/// 0..1 curl/spread channels; this class converts them into per-joint rotations
/// around the rig's semantic bend axes, with smoothing for organic motion.
/// </summary>
public sealed class HandController
{
    private static readonly float[] JointWeights = { 0.52f, 0.34f, 0.26f };
    private const float MaxCurlFinger = 95f * MathF.PI / 180f;
    private const float MaxCurlThumb = 72f * MathF.PI / 180f;
    private static readonly float[] SpreadSign = { 0f, 1f, 0.45f, -0.45f, -1f };
    private const float MaxSpread = 13f * MathF.PI / 180f;
    private static readonly Vector3 PalmNormal = new(0, -1, 0); // palms face down in T-pose

    private readonly Skeleton _sk;
    private readonly Action<BoneId, Quaternion> _setTarget;
    private readonly bool _mirror;
    private readonly Vector3 _thumbDirLocal;
    private readonly Vector3 _indexDirLocal;

    private readonly FloatSmoother[] _curl = new FloatSmoother[5];
    private readonly FloatSmoother[] _spread = new FloatSmoother[5];
    private readonly QuaternionSmoother _wrist = new() { Rate = 10f };
    private Quaternion? _wristTarget;

    public HandSide Side { get; }
    public string Shape { get; private set; } = "Relaxed";

    internal HandController(HandSide side, Skeleton sk, Action<BoneId, Quaternion> setTarget)
    {
        Side = side;
        _sk = sk;
        _setTarget = setTarget;
        _mirror = side == HandSide.Right;
        for (int i = 0; i < 5; i++)
        {
            _curl[i] = new FloatSmoother { Current = 0.22f, Target = 0.22f };
            _spread[i] = new FloatSmoother { Current = 0.3f, Target = 0.3f };
        }
        var thumb = _sk[FingerBone(FingerKind.Thumb, 2)];
        var index = _sk[FingerBone(FingerKind.Index, 2)];
        _thumbDirLocal = Mirror(thumb.BoneDirLocal);
        _indexDirLocal = Mirror(index.BoneDirLocal);
        ApplyShapeInstant("Relaxed");
    }

    private Vector3 Mirror(Vector3 v) => _mirror ? new Vector3(-v.X, v.Y, v.Z) : v;

    /// <summary>Bone id of a finger joint. finger: 0=thumb..4=little, joint: 0..2 (proximal..distal).</summary>
    public BoneId FingerBone(FingerKind finger, int joint)
    {
        int handBase = (int)(Side == HandSide.Left ? BoneId.LeftHand : BoneId.RightHand);
        return (BoneId)(handBase + 1 + (int)finger * 3 + joint);
    }

    /// <summary>Switches to a named shape (see HandShapes.Names) blending over blendTime seconds.</summary>
    public bool SetShape(string name, float blendTime = 0.25f)
    {
        var def = HandShapes.Find(name);
        if (def is null) return false;
        SetTargets(def);
        float rate = 3f / MathF.Max(blendTime, 0.05f);
        foreach (var c in _curl) c.Rate = rate;
        foreach (var s in _spread) s.Rate = rate;
        _wrist.Rate = rate;
        _wristTarget = def.WristDelta is { } wd ? MirrorWristDelta(wd) : null;
        if (_wristTarget is { } wt) _wrist.Target = wt;
        Shape = def.Name;
        return true;
    }

    private Quaternion MirrorWristDelta(Quaternion wd)
    {
        if (!_mirror) return wd;
        // mirror the rotation across the YZ plane: M' = S * M * S, S = diag(-1, 1, 1)
        var m = Matrix4x4.CreateFromQuaternion(wd);
        var mirrored = new Matrix4x4(
            m.M11, -m.M12, -m.M13, 0,
            -m.M21, m.M22, -m.M23, 0,
            -m.M31, m.M32, m.M33, 0,
            0, 0, 0, 1);
        return Quaternion.CreateFromRotationMatrix(mirrored);
    }

    private void SetTargets(HandShapeDef def)
    {
        for (int f = 0; f < 5; f++)
        {
            _curl[f].Target = def.Curl[f];
            _spread[f].Target = def.Spread[f];
        }
    }

    internal void ApplyShapeInstant(string name)
    {
        if (HandShapes.Find(name) is not { } def) return;
        SetTargets(def);
        for (int i = 0; i < 5; i++) { _curl[i].Snap(); _spread[i].Snap(); }
        _wristTarget = def.WristDelta;
        _wrist.Current = _wrist.Target = _wristTarget ?? Quaternion.Identity;
        Shape = def.Name;
    }

    /// <summary>Direct channel control (0..1). Overrides shape values for that finger.</summary>
    public void SetCurl(FingerKind finger, float value01)
    {
        int f = (int)finger;
        _curl[f].Target = Math.Clamp(value01, 0f, 1f);
    }

    public void SetSpread(FingerKind finger, float value01)
    {
        int f = (int)finger;
        _spread[f].Target = Math.Clamp(value01, -1f, 1f);
    }

    /// <summary>Steps smoothing and writes finger/wrist rotation targets into the rig.</summary>
    public void Apply(float dt)
    {
        for (int f = 0; f < 5; f++)
        {
            float curl = _curl[f].Step(dt);
            float spread = _spread[f].Step(dt);
            bool isThumb = f == 0;
            float maxCurl = isThumb ? MaxCurlThumb : MaxCurlFinger;

            for (int j = 0; j < 3; j++)
            {
                BoneId id = FingerBone((FingerKind)f, j);
                var bone = _sk[id];
                Quaternion q = Quaternion.Identity;
                if (bone.BendAxisLocal is { } bendAxis && curl > 0f)
                    q = Quaternion.CreateFromAxisAngle(bendAxis, curl * maxCurl * JointWeights[j]);
                if (j == 0 && spread != 0f && SpreadSign[f] != 0f)
                    q *= Quaternion.CreateFromAxisAngle(PalmNormal, spread * SpreadSign[f] * MaxSpread);
                _setTarget(id, q);
            }
        }

        var wristQ = _wrist.Step(dt);
        _setTarget(Side == HandSide.Left ? BoneId.LeftHand : BoneId.RightHand, wristQ);
    }
}
