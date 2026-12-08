using System.Numerics;

namespace Marionette;

/// <summary>Optional parameters for running an intent.</summary>
public sealed class IntentOptions
{
    /// <summary>World-space target (point at, look at, reach to...). Interpretation depends on the intent.</summary>
    public Vector3? Target { get; init; }
    public float? Duration { get; init; }
    public HandSide Side { get; init; } = HandSide.Right;
    public bool Loop { get; init; }
}

/// <summary>
/// A high-level gesture (layer 3): procedural animation driven over time.
/// <see cref="Update"/> receives phase = elapsed/duration clamped to 0..1
/// (or raw elapsed seconds for looping intents).
/// </summary>
public sealed class IntentDef
{
    public required string Name { get; init; }

    /// <summary>Conflict group: running a new intent in the same group cancels the old one
    /// (e.g. "right_arm", "head", "body"). Empty = no conflicts.</summary>
    public string Group { get; init; } = "";

    /// <summary>Side-aware conflict group (evaluated per run, overrides <see cref="Group"/>).</summary>
    public Func<IntentOptions, string>? GroupOf { get; init; }

    public float DefaultDuration { get; init; } = 1.5f;
    public bool Loops { get; init; }

    public Action<IntentContext>? Start { get; init; }
    public required Action<IntentContext, float> Update { get; init; }
    public Action<IntentContext>? End { get; init; }
}

/// <summary>Runtime context handed to intent callbacks.</summary>
public sealed class IntentContext
{
    public required RigController Rig { get; init; }
    public required IntentOptions Opts { get; init; }

    /// <summary>Scratch memory shared between Start/Update/End of one run.</summary>
    public Dictionary<string, object> Mem { get; } = new();

    public BoneHandle B(BoneId id) => Rig[id];
    public BoneHandle B(string name) => Rig[name];

    public HandController Hand(HandSide? side = null)
        => (side ?? Opts.Side) == HandSide.Left ? Rig.LeftHand : Rig.RightHand;

    public string HandChain(HandSide? side = null)
        => (side ?? Opts.Side) == HandSide.Left ? "LeftHand" : "RightHand";

    public BoneId HandBone(HandSide? side = null)
        => (side ?? Opts.Side) == HandSide.Left ? BoneId.LeftHand : BoneId.RightHand;

    public BoneId ArmBone(HandSide? side = null)
        => (side ?? Opts.Side) == HandSide.Left ? BoneId.LeftUpperArm : BoneId.RightUpperArm;

    /// <summary>The intent's target, with a sensible default.</summary>
    public Vector3 Target => Opts.Target ?? new Vector3(0f, 1.5f, 4f);

    public float Sign(HandSide? side = null) => (side ?? Opts.Side) == HandSide.Left ? 1f : -1f;

    public static Vector3 Lerp(Vector3 a, Vector3 b, float t) => Vector3.Lerp(a, b, t);
}

internal sealed class ActiveIntent
{
    public IntentDef Def { get; }
    public IntentContext Ctx { get; }
    public float Duration { get; }
    public float Elapsed { get; set; }
    public bool Loops { get; }

    public ActiveIntent(IntentDef def, IntentContext ctx, float duration, bool loops)
    {
        Def = def; Ctx = ctx; Duration = MathF.Max(duration, 0.05f); Loops = loops;
    }

    public void Tick(float dt)
    {
        Elapsed += dt;
        float phase = Loops ? Elapsed : Math.Clamp(Elapsed / Duration, 0f, 1f);
        Def.Update(Ctx, phase);
    }
}

/// <summary>
/// Runs intents (layer 3). New intents cancel older intents of the same conflict
/// group; End callbacks clean up (release IK targets, restore hand shapes).
/// </summary>
public sealed class Sequencer
{
    private readonly RigController _rig;
    private readonly Dictionary<string, IntentDef> _defs = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ActiveIntent> _active = new();

    internal Sequencer(RigController rig)
    {
        _rig = rig;
        IntentLibrary.RegisterAll(this);
    }

    /// <summary>Registers (or replaces) an intent definition.</summary>
    public void Register(IntentDef def) => _defs[def.Name] = def;

    public IReadOnlyCollection<string> Names => _defs.Keys;
    public IReadOnlyList<string> ActiveNames => _active.Select(a => a.Def.Name).ToList();

    /// <summary>Starts an intent. Returns false for unknown names.</summary>
    public bool Run(string name, IntentOptions? options = null)
    {
        if (!_defs.TryGetValue(name, out var def)) return false;
        var opts = options ?? new IntentOptions();
        string group = def.GroupOf?.Invoke(opts) ?? def.Group;

        for (int i = _active.Count - 1; i >= 0; i--)
        {
            string g = _active[i].Def.GroupOf?.Invoke(_active[i].Ctx.Opts) ?? _active[i].Def.Group;
            if (g.Length > 0 && g == group)
            {
                _active[i].Def.End?.Invoke(_active[i].Ctx);
                _active.RemoveAt(i);
            }
        }

        var ctx = new IntentContext { Rig = _rig, Opts = opts };
        var active = new ActiveIntent(def, ctx, opts.Duration ?? def.DefaultDuration, def.Loops || opts.Loop);
        _active.Add(active);
        def.Start?.Invoke(ctx);
        def.Update(ctx, 0f);
        return true;
    }

    /// <summary>Stops one intent (or all when name is null) and runs its End cleanup.</summary>
    public void Stop(string? name = null)
    {
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            if (name is null || _active[i].Def.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                _active[i].Def.End?.Invoke(_active[i].Ctx);
                _active.RemoveAt(i);
            }
        }
    }

    public void StopAll() => Stop(null);

    public void Update(float dt)
    {
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            var a = _active[i];
            a.Tick(dt);
            if (!a.Loops && a.Elapsed >= a.Duration)
            {
                a.Def.End?.Invoke(a.Ctx);
                _active.RemoveAt(i);
            }
        }
    }
}
