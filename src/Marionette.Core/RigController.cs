using System.Numerics;

namespace Marionette;

/// <summary>One bone's world state, for renderers, network state dumps and AI observation.</summary>
public readonly record struct BoneSnapshot(BoneId Id, Vector3 WorldPosition, Quaternion WorldRotation);

/// <summary>
/// The top-level API of the library. Owns the skeleton and every control layer,
/// and advances the whole simulation one step per <see cref="Tick(float)"/>:
///
///   intents (layer 3) -> playback -> hands -> smoothing -> FK -> IK (layer 2 output)
///
/// An AI can drive it in-process (rig["LeftForearm"].Bend(...) etc.) or from any
/// language through the TCP/JSON network bridge (RigServer).
/// </summary>
public sealed class RigController
{
    private sealed class BoneState
    {
        public readonly QuaternionSmoother Rotation = new();
        public readonly VectorSmoother Position = new();
    }

    private readonly BoneState[] _states = new BoneState[BoneTable.BoneCount];
    private float _blendUntil = -1f;
    private float _blendRate = 16f;

    public Skeleton Skeleton { get; }
    public PoseLibrary Poses { get; }
    public IKController IK { get; }
    public HandController LeftHand { get; }
    public HandController RightHand { get; }
    public Sequencer Intents { get; }
    public ClipRecorder Recorder { get; }
    public ClipPlayer Player { get; }

    /// <summary>Smoothing rate (higher = snappier). Tune 8 (dreamy) to 30 (responsive).</summary>
    public float SmoothRate { get; set; } = 16f;

    /// <summary>Subtle breathing/hip-bob so the figure never looks frozen.</summary>
    public bool AmbientLife { get; set; } = true;

    /// <summary>Seconds of simulated time (accumulated by Tick).</summary>
    public float Time { get; private set; }

    /// <summary>Name of the last pose played (null after reset/manual-only driving).</summary>
    public string? CurrentPose { get; private set; }

    /// <summary>Hook invoked at the very start of every Tick (used by the network bridge
    /// to drain queued remote commands on the rig thread).</summary>
    public Action? EarlyTick { get; set; }

    public RigController(float scale = Humanoid.DefaultScale)
    {
        Skeleton = Humanoid.Build(scale);
        Poses = new PoseLibrary(Skeleton);
        IK = new IKController(Skeleton);
        LeftHand = new HandController(HandSide.Left, Skeleton, SetRotationTarget);
        RightHand = new HandController(HandSide.Right, Skeleton, SetRotationTarget);
        Intents = new Sequencer(this);
        Recorder = new ClipRecorder(this);
        Player = new ClipPlayer(this);
        for (int i = 0; i < _states.Length; i++) _states[i] = new BoneState();
        Reset();
    }

    // ---- access -----------------------------------------------------------

    /// <summary>Layer-1 access: rig["Head"].AimAt(...), rig[BoneId.LeftIndex1].Bend(...).</summary>
    public BoneHandle this[BoneId id] => new(this, Skeleton[id]);

    public BoneHandle this[string boneName] => this[BoneTable.Parse(boneName)];

    /// <summary>All valid bone names (enum names, e.g. "LeftLowerArm").</summary>
    public IEnumerable<string> BoneNames() => Skeleton.Bones.Select(b => b.Name);

    public int BoneCount => Skeleton.Count;

    // ---- internal target plumbing -----------------------------------------

    internal Quaternion GetRotationTarget(BoneId id) => _states[(int)id].Rotation.Target;
    internal Vector3 GetPositionTarget(BoneId id) => _states[(int)id].Position.Target;

    /// <summary>Reads the sticky rotation target of a bone (for AI introspection/tests).</summary>
    public Quaternion GetRotationTargetPublic(BoneId id) => GetRotationTarget(id);

    internal void SetRotationTarget(BoneId id, Quaternion q) => _states[(int)id].Rotation.Target = q;

    internal void SetPositionTarget(BoneId id, Vector3 v) => _states[(int)id].Position.Target = v;

    /// <summary>Direct write used by IK: sets current AND target (smoother cannot fight it).</summary>
    private void SetDirect(BoneId id, Quaternion q)
    {
        var st = _states[(int)id];
        st.Rotation.Current = st.Rotation.Target = q;
        Skeleton[id].DeltaRotation = q;
    }

    // ---- pose layer --------------------------------------------------------

    /// <summary>Plays a named pose (see Poses.Names). blendTime controls how fast the
    /// smoother reaches it. Poses are absolute: bones not in the pose return to rest.</summary>
    public bool PlayPose(string name, float blendTime = 0.35f)
    {
        var pose = Poses.Find(name);
        if (pose is null) return false;

        for (int i = 0; i < BoneTable.BoneCount; i++)
        {
            var id = (BoneId)i;
            SetRotationTarget(id, pose.GetRotation(id));
            SetPositionTarget(id, pose.GetPosition(id));
        }
        _blendUntil = Time + MathF.Max(blendTime, 0.02f);
        _blendRate = 3f / MathF.Max(blendTime, 0.05f);
        CurrentPose = pose.Name;
        return true;
    }

    // ---- mid-level convenience ---------------------------------------------

    /// <summary>Aims head (and eyes) at a world position (layer 2 look-at).</summary>
    public RigController LookAt(Vector3 worldPos)
    {
        IK.LookTarget = worldPos;
        IK.LookAtEnabled = true;
        return this;
    }

    /// <summary>Sets a hand shape (layer 2). Hand: "Left"/"Right".</summary>
    public bool SetHandShape(HandSide side, string shape, float blendTime = 0.25f)
        => side == HandSide.Left ? LeftHand.SetShape(shape, blendTime) : RightHand.SetShape(shape, blendTime);

    /// <summary>Runs a named intent (layer 3), e.g. rig.RunIntent("wave").</summary>
    public bool RunIntent(string name, IntentOptions? options = null) => Intents.Run(name, options);

    // ---- simulation ---------------------------------------------------------

    /// <summary>Advances the whole rig by dt seconds. Call once per frame.</summary>
    public void Tick(float dt)
    {
        dt = Math.Clamp(dt, 0f, 0.1f);
        Time += dt;

        // 0) drain queued remote commands (network bridge)
        EarlyTick?.Invoke();

        // 1) high-level intents write targets / IK / hand requests
        Intents.Update(dt);

        // 2) motion clip playback (overrides intent writes on its bones)
        Player.Update(dt);

        // 3) hands own the finger bones
        LeftHand.Apply(dt);
        RightHand.Apply(dt);

        // 4) smoothing pass + ambient life
        float rate = Time < _blendUntil ? _blendRate : SmoothRate;
        float amb = AmbientLife ? 1f : 0f;
        var breathChest = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.Sin(Time * 2f * MathF.PI * 0.27f) * 0.012f * amb);
        var breathUpper = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.Sin(Time * 2f * MathF.PI * 0.27f + 0.7f) * 0.010f * amb);
        float hipsBob = MathF.Sin(Time * 2f * MathF.PI * 0.27f) * 0.006f * amb;

        foreach (var bone in Skeleton.Bones)
        {
            var st = _states[(int)bone.Id];
            st.Rotation.Rate = rate;
            st.Position.Rate = rate;

            // chase the sticky target (never mutated by ambient life)
            st.Rotation.Step(dt);
            Quaternion local = st.Rotation.Current;
            if (bone.Id == BoneId.Chest) local = breathChest * local;
            else if (bone.Id == BoneId.UpperChest) local = breathUpper * local;
            bone.DeltaRotation = local;

            st.Position.Step(dt);
            Vector3 pos = st.Position.Current;
            if (bone.Id == BoneId.Hips) pos += new Vector3(0f, hipsBob, 0f);
            bone.DeltaPosition = pos;
        }

        // 5) FK, IK (chains + look-at), FK again with IK results
        Skeleton.Update();
        IK.Solve(SetDirect);
        Skeleton.Update();

        // 6) recording samples the final state
        Recorder.Sample(Time);
    }

    /// <summary>Returns every bone's world position/rotation (for renderers and AI observation).</summary>
    public BoneSnapshot[] SnapshotWorld()
    {
        var snap = new BoneSnapshot[Skeleton.Count];
        for (int i = 0; i < Skeleton.Count; i++)
        {
            var b = Skeleton.Bones[i];
            snap[i] = new BoneSnapshot(b.Id, b.WorldPosition, b.WorldRotation);
        }
        return snap;
    }

    /// <summary>Full reset: T-pose, clears IK/intents/playback/hands.</summary>
    public void Reset()
    {
        Intents.StopAll();
        Player.Stop();
        for (int i = 0; i < BoneTable.BoneCount; i++)
        {
            var id = (BoneId)i;
            SetRotationTarget(id, Quaternion.Identity);
            SetPositionTarget(id, Vector3.Zero);
        }
        foreach (var st in _states)
        {
            st.Rotation.Current = st.Rotation.Target = Quaternion.Identity;
            st.Position.Current = st.Position.Target = Vector3.Zero;
        }
        IK.ClearAll();
        IK.LookTarget = new Vector3(0f, 1.6f, 10f);
        IK.LookAtEnabled = true;
        LeftHand.ApplyShapeInstant("Relaxed");
        RightHand.ApplyShapeInstant("Relaxed");
        CurrentPose = null;
        _blendUntil = -1f;
        Skeleton.ResetPose();
    }

    /// <summary>World-space bounding info about the rig (height etc.), handy for AI planning.</summary>
    public float Height => Skeleton[BoneId.HeadTop].WorldPosition.Y;
}
