using System.Numerics;

namespace Marionette;

/// <summary>
/// Quaternion / vector math helpers on top of System.Numerics.
/// Conventions: right-handed, Y up, character front = +Z, units in meters.
/// All rotations follow System.Numerics semantics:
///   Vector3.Transform(v, qA * qB) == Vector3.Transform(Vector3.Transform(v, qB), qA)
/// i.e. the RIGHT-most quaternion is applied to the vector first.
/// </summary>
public static class MathX
{
    public const float Epsilon = 1e-6f;

    /// <summary>Builds a rotation that maps local +Z to <paramref name="forward"/> and local +Y
    /// as close as possible to <paramref name="up"/>. Classic "LookRotation".
    /// NOTE: System.Numerics uses the row-vector convention, so the basis vectors
    /// (images of the local axes) go into the matrix ROWS.</summary>
    public static Quaternion LookRotation(Vector3 forward, Vector3 up)
    {
        forward = Vector3.Normalize(forward);
        if (forward.LengthSquared() < Epsilon) return Quaternion.Identity;
        Vector3 right = Vector3.Cross(up, forward);
        if (right.LengthSquared() < Epsilon) right = AnyPerpendicular(forward); // up parallel to forward
        right = Vector3.Normalize(right);
        Vector3 trueUp = Vector3.Normalize(Vector3.Cross(forward, right));
        // rows = images: row1 -> image of +X (right), row2 -> +Y (up), row3 -> +Z (forward)
        var m = new Matrix4x4(
            right.X, right.Y, right.Z, 0f,
            trueUp.X, trueUp.Y, trueUp.Z, 0f,
            forward.X, forward.Y, forward.Z, 0f,
            0f, 0f, 0f, 1f);
        return Quaternion.CreateFromRotationMatrix(m);
    }

    /// <summary>Shortest-arc rotation from unit vector <paramref name="from"/> to
    /// unit vector <paramref name="to"/>. Handles the 180-degree case.</summary>
    public static Quaternion FromToRotation(Vector3 from, Vector3 to)
    {
        from = Vector3.Normalize(from);
        to = Vector3.Normalize(to);
        float d = Vector3.Dot(from, to);
        Vector3 axis = Vector3.Cross(from, to);
        if (axis.LengthSquared() < Epsilon)
        {
            if (d > 0f) return Quaternion.Identity;
            // 180 degrees around any perpendicular axis
            Vector3 p = AnyPerpendicular(from);
            return Quaternion.CreateFromAxisAngle(p, MathF.PI);
        }
        axis = Vector3.Normalize(axis);
        return Quaternion.CreateFromAxisAngle(axis, MathF.Acos(Math.Clamp(d, -1f, 1f)));
    }

    /// <summary>Extracts the twist component of <paramref name="q"/> around <paramref name="axis"/>.</summary>
    public static Quaternion Twist(Quaternion q, Vector3 axis)
    {
        axis = Vector3.Normalize(axis);
        float proj = Vector3.Dot(new Vector3(q.X, q.Y, q.Z), axis);
        Vector3 twistVec = axis * proj;
        var t = new Quaternion(twistVec.X, twistVec.Y, twistVec.Z, q.W);
        float len = t.X * t.X + t.Y * t.Y + t.Z * t.Z + t.W * t.W;
        if (len < Epsilon) return Quaternion.Identity; // pure swing, no twist
        t = Quaternion.Normalize(t);
        return t.W >= 0f ? t : new Quaternion(-t.X, -t.Y, -t.Z, -t.W); // shortest representation
    }

    /// <summary>Removes the twist around <paramref name="axis"/> from <paramref name="q"/>
    /// (returns the swing-only part).</summary>
    public static Quaternion Swing(Quaternion q, Vector3 axis)
        => q * Quaternion.Inverse(Twist(q, axis));

    /// <summary>Signed angle (radians) from <paramref name="from"/> to <paramref name="to"/>
    /// measured around <paramref name="axis"/>, in (-PI, PI].</summary>
    public static float SignedAngle(Vector3 from, Vector3 to, Vector3 axis)
    {
        from = Vector3.Normalize(from);
        to = Vector3.Normalize(to);
        axis = Vector3.Normalize(axis);
        float unsign = Angle(from, to);
        float sign = MathF.Sign(Vector3.Dot(axis, Vector3.Cross(from, to)));
        return unsign * (sign == 0f ? 1f : sign);
    }

    /// <summary>Unsigned angle (radians) between two vectors.</summary>
    public static float Angle(Vector3 a, Vector3 b)
        => MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1f, 1f));

    /// <summary>Any unit vector perpendicular to <paramref name="v"/> (v must be non-zero).</summary>
    public static Vector3 AnyPerpendicular(Vector3 v)
    {
        v = Vector3.Normalize(v);
        Vector3 seed = MathF.Abs(v.Y) < 0.9f ? new Vector3(0, 1, 0) : new Vector3(1, 0, 0);
        return Vector3.Normalize(Vector3.Cross(seed, v));
    }

    /// <summary>Component of <paramref name="v"/> perpendicular to the (normalized) axis n.</summary>
    public static Vector3 PerpendicularComponent(Vector3 v, Vector3 n)
        => v - n * Vector3.Dot(v, n);

    /// <summary>Clamps <paramref name="dir"/> so it stays within <paramref name="maxAngle"/>
    /// radians of <paramref name="center"/> (both non-zero).</summary>
    public static Vector3 ClampToCone(Vector3 center, Vector3 dir, float maxAngle)
    {
        center = Vector3.Normalize(center);
        dir = Vector3.Normalize(dir);
        float a = Angle(center, dir);
        if (a <= maxAngle || a < Epsilon) return dir;
        Vector3 perp = Vector3.Normalize(PerpendicularComponent(dir, center));
        if (perp.LengthSquared() < Epsilon) perp = AnyPerpendicular(center);
        return Vector3.Normalize(center * MathF.Cos(maxAngle) + perp * MathF.Sin(maxAngle));
    }

    /// <summary>Exponential smoothing factor for a frame time <paramref name="dt"/> and rate
    /// <paramref name="rate"/> (higher = snappier). 1 at dt=0 edge cases.</summary>
    public static float SmoothFactor(float dt, float rate)
    {
        if (dt <= 0f) return 1f;
        return 1f - MathF.Exp(-dt * rate);
    }

    // ---- easing -----------------------------------------------------------

    public static float EaseInOut(float t) => t * t * (3f - 2f * t);
    public static float EaseOut(float t) => 1f - (1f - t) * (1f - t);
    public static float EaseIn(float t) => t * t;

    /// <summary>Smooth 0..1 envelope: fade-in over <paramref name="fadeIn"/> of the total,
    /// fade-out over <paramref name="fadeOut"/> of the total.</summary>
    public static float Envelope(float t, float fadeIn, float fadeOut)
    {
        t = Math.Clamp(t, 0f, 1f);
        if (fadeIn > 0f && t < fadeIn) return EaseOut(t / fadeIn);
        if (fadeOut > 0f && t > 1f - fadeOut) return EaseOut((1f - t) / fadeOut);
        return 1f;
    }

    public static bool Nearly(Vector3 a, Vector3 b, float tol = 1e-4f) => (a - b).Length() <= tol;
    public static bool Nearly(Quaternion a, Quaternion b, float tol = 1e-4f)
        => MathF.Abs(MathF.Abs(Quaternion.Dot(a, b)) - 1f) <= tol;
}
