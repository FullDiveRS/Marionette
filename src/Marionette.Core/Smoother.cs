using System.Numerics;

namespace Marionette;

/// <summary>Exponentially smoothed quaternion (critically stable, no overshoot).</summary>
public sealed class QuaternionSmoother
{
    public Quaternion Current { get; set; } = Quaternion.Identity;
    public Quaternion Target { get; set; } = Quaternion.Identity;
    public float Rate { get; set; } = 14f;

    public Quaternion Step(float dt) => Step(dt, Target);

    public Quaternion Step(float dt, Quaternion target)
    {
        Target = target;
        float k = MathX.SmoothFactor(dt, Rate);
        Current = dt <= 0f ? Target : Quaternion.Slerp(Current, Target, k);
        return Current;
    }

    /// <summary>Force current to target (used when IK writes directly).</summary>
    public void Snap()
    {
        Current = Target;
    }
}

/// <summary>Exponentially smoothed vector (used for root motion / hips).</summary>
public sealed class VectorSmoother
{
    public Vector3 Current { get; set; } = Vector3.Zero;
    public Vector3 Target { get; set; } = Vector3.Zero;
    public float Rate { get; set; } = 14f;

    public Vector3 Step(float dt) => Step(dt, Target);

    public Vector3 Step(float dt, Vector3 target)
    {
        Target = target;
        float k = MathX.SmoothFactor(dt, Rate);
        Current = dt <= 0f ? Target : Vector3.Lerp(Current, Target, k);
        return Current;
    }

    public void Snap() => Current = Target;
}

/// <summary>Exponentially smoothed float (hand curl/spread channels).</summary>
public sealed class FloatSmoother
{
    public float Current { get; set; }
    public float Target { get; set; }
    public float Rate { get; set; } = 12f;

    public float Step(float dt)
    {
        float k = MathX.SmoothFactor(dt, Rate);
        Current = dt <= 0f ? Target : Current + (Target - Current) * k;
        return Current;
    }

    public void Snap() => Current = Target;
}
