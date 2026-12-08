using System.Numerics;

namespace Marionette.Demo;

/// <summary>Orbit camera with a perspective projection tuned for character cells
/// (terminal characters are roughly twice as tall as they are wide).</summary>
public sealed class Camera
{
    public Vector3 Target { get; set; } = new(0f, 0.95f, 0f);
    public float Yaw { get; set; } = 0f;          // radians; 0 = camera on +Z (front view)
    public float Pitch { get; set; } = 0.14f;     // radians above horizon
    public float Distance { get; set; } = 2.8f;
    public float FovDegrees { get; set; } = 48f;

    /// <summary>Terminal characters are roughly twice as tall as wide, so the horizontal
    /// axis must be EXPANDED by the cell height/width ratio to keep world proportions.</summary>
    private const float CharAspect = 2.0f;        // char height / char width

    public Vector3 Position
    {
        get
        {
            float cy = MathF.Cos(Pitch);
            return Target + Distance * new Vector3(MathF.Sin(Yaw) * cy, MathF.Sin(Pitch), MathF.Cos(Yaw) * cy);
        }
    }

    public (Vector3 Right, Vector3 Up, Vector3 Forward) Basis()
    {
        var forward = Vector3.Normalize(Target - Position);
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        var up = Vector3.Cross(right, forward);
        return (right, up, forward);
    }

    /// <summary>Projects a world point to character coordinates. z = view depth (positive = in front).</summary>
    public bool Project(Vector3 p, int width, int height, out float sx, out float sy, out float depth)
    {
        var (right, up, forward) = Basis();
        var d = p - Position;
        depth = Vector3.Dot(d, forward);
        sx = sy = 0f;
        if (depth < 0.05f) return false;

        float x = Vector3.Dot(d, right);
        float y = Vector3.Dot(d, up);
        float focal = height / 2f / MathF.Tan(FovDegrees * MathF.PI / 180f / 2f);
        sx = width / 2f + x / depth * focal * CharAspect;
        sy = height / 2f - y / depth * focal;
        return depth > 0.05f;
    }
}
