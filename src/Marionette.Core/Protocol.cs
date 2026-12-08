using System.Numerics;
using System.Text.Json;

namespace Marionette;

/// <summary>
/// Executes one JSON command against a rig. Used by the TCP network bridge but
/// usable directly (in-process "virtual" bridge for tests).
///
/// Command shape: {"op": "...", ...args, "id": optional echo}
/// Reply shape:   {"ok": true, "op": "...", "data": {...}} or {"ok": false, "op": "...", "error": "..."}
/// </summary>
public static class Protocol
{
    public const int Version = 1;

    public static Dictionary<string, object?> Execute(RigController rig, JsonElement body)
    {
        string op = body.TryGetProperty("op", out var opEl) ? opEl.GetString() ?? "" : "";
        object? data;
        string? error = null;
        try
        {
            data = op switch
            {
                "ping" => new Dictionary<string, object?> { ["pong"] = true, ["time"] = rig.Time },
                "rig.info" => RigInfo(rig),
                "rig.state" => RigState(rig, body),
                "rig.reset" => Do(() => rig.Reset()),
                "rig.set" => RigSet(rig, body),
                "bone.get" => BoneGet(rig, body),
                "bone.set" => BoneSet(rig, body),
                "bone.rotate" => BoneRotate(rig, body),
                "bone.bend" => Do(() => { rig[Bone(body)].Bend(Num(body, "radians")); }),
                "bone.twist" => Do(() => { rig[Bone(body)].Twist(Num(body, "radians")); }),
                "bone.aim" => Do(() =>
                {
                    var up = TryGetArray(body, "up", out var upEl) ? (Vector3?)JsonToVec3(upEl) : null;
                    rig[Bone(body)].AimAt(Vec3(body, "dir"), up);
                }),
                "bone.release" => Do(() => { rig[Bone(body)].Release(); }),
                "hand.set" => Do(() => ThrowIfFalse(rig.SetHandShape(
                    Hand(body), Str(body, "shape"),
                    body.TryGetProperty("blend", out var b) ? b.GetSingle() : 0.25f))),
                "hand.curl" => Do(() => HandCtl(rig, body).SetCurl(Finger(body), Num(body, "value"))),
                "hand.spread" => Do(() => HandCtl(rig, body).SetSpread(Finger(body), Num(body, "value"))),
                "pose.play" => Do(() => ThrowIfFalse(rig.PlayPose(Str(body, "name"),
                    body.TryGetProperty("blend", out var bl) ? bl.GetSingle() : 0.35f))),
                "pose.save" => Do(() => rig.Poses.CaptureCurrent(rig.Skeleton, Str(body, "name")).Name),
                "pose.list" => rig.Poses.Names.ToList(),
                "ik.set" => Do(() =>
                {
                    Quaternion? rot = TryGetArray(body, "rot", out var rEl) ? JsonToQuat(rEl) : null;
                    float weight = body.TryGetProperty("weight", out var w) ? w.GetSingle() : 1f;
                    ThrowIfFalse(rig.IK.SetTarget(Str(body, "chain"), Vec3(body, "pos"), rot, weight));
                }),
                "ik.clear" => Do(() =>
                {
                    if (Str(body, "chain") == "all") rig.IK.ClearAll();
                    else ThrowIfFalse(rig.IK.Clear(Str(body, "chain")));
                }),
                "look.at" => Do(() => { rig.LookAt(Vec3(body, "pos")); }),
                "look.off" => Do(() => rig.IK.LookAtEnabled = false),
                "intent.run" => Do(() => ThrowIfFalse(rig.Intents.Run(Str(body, "name"), IntentFrom(body)))),
                "intent.stop" => Do(() => rig.Intents.Stop(body.TryGetProperty("name", out var n) ? n.GetString() : null)),
                "intent.list" => rig.Intents.Names.ToList(),
                "record.start" => Do(() => rig.Recorder.Start(body.TryGetProperty("name", out var rn) ? rn.GetString() : null)),
                "record.stop" => RecordStop(rig, body),
                "play.file" => Do(() => ThrowIfFalse(rig.Player.PlayFile(Str(body, "path"),
                    body.TryGetProperty("speed", out var sp) ? sp.GetSingle() : 1f,
                    body.TryGetProperty("loop", out var lp) && lp.GetBoolean()))),
                "play.stop" => Do(() => rig.Player.Stop()),
                _ => throw new ArgumentException($"Unknown op '{op}'."),
            };
        }
        catch (Exception ex)
        {
            data = null;
            error = ex.Message;
        }

        var reply = new Dictionary<string, object?> { ["ok"] = error is null, ["op"] = op };
        if (body.TryGetProperty("id", out var idEl)) reply["id"] = idEl.Clone();
        if (data is not null) reply["data"] = data;
        if (error is not null) reply["error"] = error;
        return reply;
    }

    // ---- helpers -----------------------------------------------------------

    /// <summary>Wraps a void action into a successful reply body.</summary>
    private static object Do(Action f)
    {
        f();
        return new Dictionary<string, object?> { ["done"] = true };
    }

    /// <summary>Wraps a value-returning action; JSON-safe values become reply data,
    /// anything else (fluent handles, rig objects) collapses to a done-marker.</summary>
    private static object Do(Func<object?> f)
    {
        var result = f();
        return result switch
        {
            null => new Dictionary<string, object?> { ["done"] = true },
            string or bool or int or long or float or double => result,
            Dictionary<string, object?> => result,
            IEnumerable<string> names => names.ToList(),
            _ => new Dictionary<string, object?> { ["done"] = true },
        };
    }

    private static Vector3 Vec3(JsonElement e, string prop) => JsonToVec3(e.GetProperty(prop));

    private static bool TryGetArray(JsonElement e, string prop, out JsonElement arr)
    {
        arr = default;
        if (!e.TryGetProperty(prop, out var el) || el.ValueKind != JsonValueKind.Array) return false;
        arr = el;
        return true;
    }

    private static void ThrowIfFalse(bool ok)
    {
        if (!ok) throw new ArgumentException("Operation failed (unknown name?).");
    }

    private static string Str(JsonElement e, string prop)
        => e.GetProperty(prop).GetString() ?? throw new ArgumentException($"'{prop}' must be a string.");

    private static float Num(JsonElement e, string prop) => e.GetProperty(prop).GetSingle();

    private static BoneId Bone(JsonElement e) => BoneTable.Parse(Str(e, "bone"));

    private static HandSide Hand(JsonElement e)
        => Str(e, "hand").Equals("left", StringComparison.OrdinalIgnoreCase) ? HandSide.Left : HandSide.Right;

    private static HandController HandCtl(RigController rig, JsonElement e)
        => Hand(e) == HandSide.Left ? rig.LeftHand : rig.RightHand;

    private static FingerKind Finger(JsonElement e) => Str(e, "finger").ToLowerInvariant() switch
    {
        "thumb" => FingerKind.Thumb,
        "index" => FingerKind.Index,
        "middle" => FingerKind.Middle,
        "ring" => FingerKind.Ring,
        "little" or "pinky" => FingerKind.Little,
        _ => throw new ArgumentException($"Unknown finger '{Str(e, "finger")}'."),
    };

    private static IntentOptions IntentFrom(JsonElement e)
    {
        Vector3? target = TryGetArray(e, "target", out var tEl) ? JsonToVec3(tEl) : null;
        float? duration = e.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetSingle() : null;
        var side = e.TryGetProperty("side", out var s) && s.ValueKind == JsonValueKind.String
            ? (s.GetString()!.Equals("left", StringComparison.OrdinalIgnoreCase) ? HandSide.Left : HandSide.Right)
            : HandSide.Right;
        bool loop = e.TryGetProperty("loop", out var l) && l.ValueKind == JsonValueKind.True;
        return new IntentOptions { Target = target, Duration = duration, Side = side, Loop = loop };
    }

    internal static Vector3 JsonToVec3(JsonElement arr)
    {
        var it = arr.EnumerateArray().GetEnumerator();
        float[] v = new float[3];
        for (int i = 0; i < 3; i++) { it.MoveNext(); v[i] = it.Current.GetSingle(); }
        return new Vector3(v[0], v[1], v[2]);
    }

    internal static Quaternion JsonToQuat(JsonElement arr)
    {
        var it = arr.EnumerateArray().GetEnumerator();
        float[] v = new float[4];
        for (int i = 0; i < 4; i++) { it.MoveNext(); v[i] = it.Current.GetSingle(); }
        return new Quaternion(v[0], v[1], v[2], v[3]);
    }

    // ---- op implementations -------------------------------------------------

    private static object RigInfo(RigController rig) => new Dictionary<string, object?>
    {
        ["protocol"] = Version,
        ["bones"] = rig.BoneCount,
        ["bone_names"] = rig.BoneNames().ToList(),
        ["poses"] = rig.Poses.Names.ToList(),
        ["intents"] = rig.Intents.Names.ToList(),
        ["hand_shapes"] = HandShapes.Names.ToList(),
        ["ik_chains"] = rig.IK.ChainNames.ToList(),
        ["conventions"] = new Dictionary<string, object?>
        {
            ["units"] = "meters",
            ["up"] = "+Y",
            ["front"] = "+Z",
            ["rest_pose"] = "T-pose, palms down",
            ["quaternion"] = "[x,y,z,w]",
        },
    };

    private static object RigState(RigController rig, JsonElement body)
    {
        bool compact = body.TryGetProperty("compact", out var c) && c.GetBoolean();
        int round = compact ? 3 : 5;
        var bones = new List<object>(rig.BoneCount);
        foreach (var b in rig.SnapshotWorld())
        {
            bones.Add(new Dictionary<string, object?>
            {
                ["id"] = (int)b.Id,
                ["name"] = b.Id.ToString(),
                ["p"] = new[] { MathF.Round(b.WorldPosition.X, round), MathF.Round(b.WorldPosition.Y, round), MathF.Round(b.WorldPosition.Z, round) },
                ["q"] = new[] { MathF.Round(b.WorldRotation.X, round), MathF.Round(b.WorldRotation.Y, round), MathF.Round(b.WorldRotation.Z, round), MathF.Round(b.WorldRotation.W, round) },
            });
        }
        var chains = new List<object>();
        foreach (var name in rig.IK.ChainNames)
        {
            var ch = rig.IK.Find(name)!;
            chains.Add(new Dictionary<string, object?>
            {
                ["name"] = ch.Name,
                ["enabled"] = ch.Enabled,
                ["target"] = new[] { ch.Target.X, ch.Target.Y, ch.Target.Z },
            });
        }
        return new Dictionary<string, object?>
        {
            ["time"] = MathF.Round(rig.Time, 3),
            ["height"] = MathF.Round(rig.Height, 3),
            ["pose"] = rig.CurrentPose,
            ["intents"] = rig.Intents.ActiveNames,
            ["hands"] = new Dictionary<string, object?>
            {
                ["left"] = new Dictionary<string, object?> { ["shape"] = rig.LeftHand.Shape },
                ["right"] = new Dictionary<string, object?> { ["shape"] = rig.RightHand.Shape },
            },
            ["recording"] = rig.Recorder.IsRecording,
            ["playing"] = rig.Player.ClipName,
            ["ik_chains"] = chains,
            ["bones"] = bones,
        };
    }

    private static object RigSet(RigController rig, JsonElement body)
    {
        if (body.TryGetProperty("smooth_rate", out var sr)) rig.SmoothRate = sr.GetSingle();
        if (body.TryGetProperty("ambient", out var am)) rig.AmbientLife = am.GetBoolean();
        return new Dictionary<string, object?> { ["smooth_rate"] = rig.SmoothRate, ["ambient"] = rig.AmbientLife };
    }

    private static object BoneGet(RigController rig, JsonElement body)
    {
        var h = rig[Bone(body)];
        return new Dictionary<string, object?>
        {
            ["bone"] = h.Name,
            ["world_pos"] = new[] { h.WorldPosition.X, h.WorldPosition.Y, h.WorldPosition.Z },
            ["world_rot"] = new[] { h.WorldRotation.X, h.WorldRotation.Y, h.WorldRotation.Z, h.WorldRotation.W },
            ["local_delta"] = new[] { h.LocalDelta.X, h.LocalDelta.Y, h.LocalDelta.Z, h.LocalDelta.W },
            ["rest_pos"] = new[] { h.RestWorldPosition.X, h.RestWorldPosition.Y, h.RestWorldPosition.Z },
        };
    }

    private static object BoneSet(RigController rig, JsonElement body)
    {
        var h = rig[Bone(body)];
        if (!TryGetArray(body, "rot", out var rotEl))
            throw new ArgumentException("'rot' must be a [x,y,z,w] array.");
        var rot = JsonToQuat(rotEl);
        string space = body.TryGetProperty("space", out var s) ? s.GetString() ?? "local_delta" : "local_delta";
        if (space == "world")
        {
            var parentRot = h.Raw.Parent?.WorldRotation ?? Quaternion.Identity;
            h.SetLocalDelta(Quaternion.Inverse(parentRot) * rot);
        }
        else
        {
            h.SetLocalDelta(rot);
        }
        return new Dictionary<string, object?> { ["bone"] = h.Name };
    }

    private static object BoneRotate(RigController rig, JsonElement body)
    {
        var h = rig[Bone(body)];
        var axis = Vec3(body, "axis");
        float angle = Num(body, "angle");
        string space = body.TryGetProperty("space", out var s) ? s.GetString() ?? "local" : "local";
        if (space == "world") h.RotateWorld(axis, angle);
        else h.RotateLocal(axis, angle);
        return new Dictionary<string, object?> { ["bone"] = h.Name };
    }
    private static object RecordStop(RigController rig, JsonElement body)
    {
        var clip = rig.Recorder.Stop();
        string? path = body.TryGetProperty("path", out var p) ? p.GetString() : null;
        if (path is not null) clip.Save(path);
        return new Dictionary<string, object?>
        {
            ["name"] = clip.Name,
            ["frames"] = clip.Frames.Count,
            ["duration"] = clip.Duration,
            ["saved_to"] = path,
        };
    }
}
