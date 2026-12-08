using System.Numerics;

namespace Marionette.Demo;

/// <summary>ANSI 256-color palette slots used by the renderer.</summary>
public static class Palette
{
    public const byte Default = 0;
    public const byte Core = 1;      // spine/hips: yellow
    public const byte Head = 2;      // head/face: white
    public const byte LeftArm = 3;   // cyan
    public const byte RightArm = 4;  // magenta
    public const byte LeftLeg = 5;   // green
    public const byte RightLeg = 6;  // orange
    public const byte Grid = 7;      // dark gray
    public const byte Target = 8;    // bright red
    public const byte Hud = 9;       // light gray
    public const byte Accent = 10;   // bright cyan
    public const byte Joint = 11;    // soft gray

    /// <summary>ANSI 256-color code per slot.</summary>
    public static readonly int[] Codes =
    {
        250, // Default
        220, // Core
        231, // Head
        51,  // LeftArm
        213, // RightArm
        84,  // LeftLeg
        209, // RightLeg
        238, // Grid
        196, // Target
        250, // Hud
        87,  // Accent
        245, // Joint
    };
}

/// <summary>
/// Character framebuffer with a depth buffer. Renders one whole frame into a
/// string with batched ANSI color runs, then a single Console.Write paints it.
/// </summary>
public sealed class TerminalSurface
{
    private readonly char[] _chars;
    private readonly float[] _depth;
    private readonly byte[] _colors;

    public int Width { get; }
    public int Height { get; }

    public TerminalSurface(int width, int height)
    {
        Width = width;
        Height = height;
        _chars = new char[width * height];
        _depth = new float[width * height];
        _colors = new byte[width * height];
        Clear();
    }

    public void Clear()
    {
        Array.Fill(_chars, ' ');
        Array.Fill(_depth, float.MaxValue);
        Array.Fill(_colors, (byte)0);
    }

    /// <summary>Depth-tested plot (smaller depth = closer = wins).</summary>
    public void Plot(float x, float y, char c, float depth, byte color)
    {
        int xi = (int)MathF.Round(x);
        int yi = (int)MathF.Round(y);
        if (xi < 0 || yi < 0 || xi >= Width || yi >= Height) return;
        int idx = yi * Width + xi;
        if (depth <= _depth[idx])
        {
            _depth[idx] = depth;
            _chars[idx] = c;
            _colors[idx] = color;
        }
    }

    /// <summary>Unconditional text write (HUD, ignores depth).</summary>
    public void WriteText(int x, int y, string text, byte color)
    {
        foreach (var ch in text)
        {
            int xi = x, yi = y;
            if (xi >= 0 && yi >= 0 && xi < Width && yi < Height)
            {
                int idx = yi * Width + xi;
                _chars[idx] = ch;
                _colors[idx] = color;
            }
            x++;
        }
    }

    /// <summary>Rasterizes a world-space segment with interpolated depth.</summary>
    public void DrawSegment(Vector3 a, Vector3 b, Camera camera, byte color, Func<float, char>? charForDepth = null)
    {
        if (!camera.Project(a, Width, Height, out var ax, out var ay, out var az)) return;
        if (!camera.Project(b, Width, Height, out var bx, out var by, out var bz)) return;

        int steps = (int)Math.Ceiling(Math.Max(Math.Abs(bx - ax), Math.Abs(by - ay))) + 1;
        steps = Math.Clamp(steps, 1, 400);
        for (int i = 0; i <= steps; i++)
        {
            float t = (float)i / steps;
            float x = ax + (bx - ax) * t;
            float y = ay + (by - ay) * t;
            float z = az + (bz - az) * t;
            char c = charForDepth?.Invoke(z) ?? '@';
            Plot(x, y, c, z, color);
        }
    }

    /// <summary>Builds the printable frame. ansi=false yields plain text (piping friendly).</summary>
    public string Flush(bool ansi)
    {
        var sb = new System.Text.StringBuilder(Width * Height * 2 + 256);
        if (ansi)
        {
            sb.Append("\x1b[H");       // cursor home
            sb.Append("\x1b[?25l");    // hide cursor
        }
        for (int y = 0; y < Height; y++)
        {
            byte runColor = byte.MaxValue;
            for (int x = 0; x < Width; x++)
            {
                byte c = _colors[y * Width + x];
                if (ansi && c != runColor)
                {
                    sb.Append("\x1b[38;5;").Append(Palette.Codes[c]).Append('m');
                    runColor = c;
                }
                sb.Append(_chars[y * Width + x]);
            }
            if (ansi) sb.Append("\x1b[0m");
            sb.Append('\n');
        }
        if (ansi) sb.Append("\x1b[?25h"); // show cursor again (end of frame, harmless)
        return sb.ToString();
    }
}
