using System.Numerics;
using System.Text.Json;

namespace Marionette;

/// <summary>A single sampled frame of a motion clip: all bone deltas + hips offset.</summary>
public sealed class MotionFrame
{
    public float Time { get; set; }
    /// <summary>Quaternion xyzw for every bone, in BoneId enum order (4 * BoneCount floats).</summary>
    public float[] Rotations { get; set; } = Array.Empty<float>();
    /// <summary>Local delta position for every bone, in BoneId enum order (3 * BoneCount floats).</summary>
    public float[] Positions { get; set; } = Array.Empty<float>();
}

/// <summary>A recorded motion clip. Save/load as JSON through <see cref="Save"/>/<see cref="Load"/>.</summary>
public sealed class MotionClip
{
    public string Name { get; set; } = "clip";
    public float SampleHz { get; set; } = 30f;
    public List<MotionFrame> Frames { get; set; } = new();

    public float Duration => Frames.Count > 0 ? Frames[^1].Time : 0f;

    public void Save(string path)
    {
        var json = JsonSerializer.Serialize(this, RigJson.Options);
        File.WriteAllText(path, json);
    }

    public static MotionClip Load(string path)
    {
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<MotionClip>(json, RigJson.Options)
               ?? throw new InvalidDataException($"Could not parse motion clip '{path}'.");
    }
}

/// <summary>Samples the rig every Tick while recording.</summary>
public sealed class ClipRecorder
{
    private readonly RigController _rig;
    private MotionClip? _clip;
    private float _lastSampleTime;

    /// <summary>Samples per second (30 is plenty; playback interpolates).</summary>
    public float SampleHz { get; set; } = 30f;
    public bool IsRecording { get; private set; }
    public MotionClip? Current => _clip;

    internal ClipRecorder(RigController rig) => _rig = rig;

    public void Start(string? name = null)
    {
        _clip = new MotionClip { Name = name ?? $"take_{DateTime.Now:yyyyMMdd_HHmmss}", SampleHz = SampleHz };
        _lastSampleTime = float.MinValue;
        IsRecording = true;
    }

    public MotionClip Stop()
    {
        IsRecording = false;
        var c = _clip ?? throw new InvalidOperationException("Not recording.");
        _clip = null;
        return c;
    }

    internal void Sample(float time)
    {
        if (!IsRecording || _clip is null) return;
        // tolerate float drift in tick timing (small epsilon below the nominal period)
        if (_clip.Frames.Count > 0 && time - _clip.Frames[^1].Time < 1f / SampleHz * 0.9f) return;

        var frame = new MotionFrame
        {
            Time = _clip.Frames.Count == 0 ? 0f : time - _clip.Frames[0].Time,
            Rotations = new float[BoneTable.BoneCount * 4],
            Positions = new float[BoneTable.BoneCount * 3],
        };
        int i = 0;
        foreach (var bone in _rig.Skeleton.Bones)
        {
            frame.Rotations[i * 4 + 0] = bone.DeltaRotation.X;
            frame.Rotations[i * 4 + 1] = bone.DeltaRotation.Y;
            frame.Rotations[i * 4 + 2] = bone.DeltaRotation.Z;
            frame.Rotations[i * 4 + 3] = bone.DeltaRotation.W;
            frame.Positions[i * 3 + 0] = bone.DeltaPosition.X;
            frame.Positions[i * 3 + 1] = bone.DeltaPosition.Y;
            frame.Positions[i * 3 + 2] = bone.DeltaPosition.Z;
            i++;
        }
        _clip.Frames.Add(frame);
    }
}

/// <summary>Plays a MotionClip back through the rig's smoothing layer.</summary>
public sealed class ClipPlayer
{
    private readonly RigController _rig;
    private MotionClip? _clip;
    private float _time;
    private int _frameIndex;

    public float Speed { get; set; } = 1f;
    public bool Loop { get; set; }
    public bool IsPlaying => _clip is not null;
    public string? ClipName => _clip?.Name;

    internal ClipPlayer(RigController rig) => _rig = rig;

    public void Play(MotionClip clip, float speed = 1f, bool loop = false)
    {
        _clip = clip;
        _time = 0f;
        _frameIndex = 0;
        Speed = speed;
        Loop = loop;
    }

    public bool PlayFile(string path, float speed = 1f, bool loop = false)
    {
        try
        {
            Play(MotionClip.Load(path), speed, loop);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void Stop() => _clip = null;

    internal void Update(float dt)
    {
        if (_clip is not { } clip || clip.Frames.Count == 0) return;

        _time += dt * Speed;
        float duration = clip.Duration;
        if (_time > duration)
        {
            if (Loop && duration > 0f)
            {
                _time %= duration;
                _frameIndex = 0;
            }
            else
            {
                ApplyFrame(clip.Frames[^1], clip.Frames[^1], 0f);
                _clip = null;
                return;
            }
        }

        // advance frame pointer
        while (_frameIndex < clip.Frames.Count - 1 && clip.Frames[_frameIndex + 1].Time <= _time)
            _frameIndex++;
        int next = Math.Min(_frameIndex + 1, clip.Frames.Count - 1);

        var a = clip.Frames[_frameIndex];
        var b = clip.Frames[next];
        float span = b.Time - a.Time;
        float t = span > 1e-5f ? Math.Clamp((_time - a.Time) / span, 0f, 1f) : 0f;
        ApplyFrame(a, b, t);
    }

    private void ApplyFrame(MotionFrame a, MotionFrame b, float t)
    {
        for (int i = 0; i < BoneTable.BoneCount; i++)
        {
            var id = (BoneId)i;
            _rig.SetRotationTarget(id, Quaternion.Slerp(ReadRot(a, i), ReadRot(b, i), t));
            _rig.SetPositionTarget(id, Vector3.Lerp(ReadPos(a, i), ReadPos(b, i), t));
        }
    }

    private static Quaternion ReadRot(MotionFrame f, int i)
        => f.Rotations.Length >= (i + 1) * 4
            ? new Quaternion(f.Rotations[i * 4], f.Rotations[i * 4 + 1], f.Rotations[i * 4 + 2], f.Rotations[i * 4 + 3])
            : Quaternion.Identity;

    private static Vector3 ReadPos(MotionFrame f, int i)
        => f.Positions.Length >= (i + 1) * 3
            ? new Vector3(f.Positions[i * 3], f.Positions[i * 3 + 1], f.Positions[i * 3 + 2])
            : Vector3.Zero;
}
