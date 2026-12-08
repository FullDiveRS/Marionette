using System.Numerics;

namespace Marionette.Demo;

/// <summary>Mutable display state for the HUD.</summary>
public sealed class DemoState
{
    public float Fps;
    public bool BridgeOn;
    public int BridgePort;
    public int BridgeClients;
    public bool Showcase;
    public string Hint = "";
}

/// <summary>
/// Paints the rig as an ANSI wireframe: ground grid, bones (depth-tested,
/// depth-shaded characters), joints, head circle, IK target markers and a HUD.
/// </summary>
public static class WireframeRenderer
{
    public static void Render(RigController rig, Camera camera, TerminalSurface surface, DemoState state)
    {
        surface.Clear();
        DrawGrid(camera, surface);
        DrawSkeleton(rig, camera, surface);
        DrawHead(rig, camera, surface);
        DrawTargets(rig, camera, surface);
        DrawHud(rig, surface, state);
    }

    private static byte PartColor(BoneId id) => BoneTable.Part(id) switch
    {
        BodyPart.Core => Palette.Core,
        BodyPart.Head => Palette.Head,
        BodyPart.LeftArm => Palette.LeftArm,
        BodyPart.RightArm => Palette.RightArm,
        BodyPart.LeftLeg => Palette.LeftLeg,
        BodyPart.RightLeg => Palette.RightLeg,
        _ => Palette.Default,
    };

    private static char DepthChar(Camera camera, float z)
    {
        float rel = z / camera.Distance;
        return rel switch
        {
            < 0.70f => '@',
            < 0.90f => '#',
            < 1.10f => '+',
            < 1.35f => '=',
            < 1.70f => '-',
            _ => '.',
        };
    }

    private static void DrawGrid(Camera camera, TerminalSurface surface)
    {
        const float extent = 1.6f;
        const float step = 0.4f;
        for (float x = -extent; x <= extent + 0.001f; x += step)
            DrawDottedLine(camera, surface, new Vector3(x, 0, -extent), new Vector3(x, 0, extent));
        for (float z = -extent; z <= extent + 0.001f; z += step)
            DrawDottedLine(camera, surface, new Vector3(-extent, 0, z), new Vector3(extent, 0, z));
    }

    private static void DrawDottedLine(Camera camera, TerminalSurface surface, Vector3 a, Vector3 b)
    {
        const float dotSpacing = 0.07f;
        const float depthBias = 0.75f; // keep the ground plane behind the figure's lower body
        Vector3 dir = b - a;
        float len = dir.Length();
        int n = (int)(len / dotSpacing);
        for (int i = 0; i <= n; i++)
        {
            var p = a + dir * (i / (float)Math.Max(n, 1));
            if (camera.Project(p, surface.Width, surface.Height, out var sx, out var sy, out var z))
                surface.Plot(sx, sy, '.', z + depthBias, Palette.Grid);
        }
    }

    private static void DrawSkeleton(RigController rig, Camera camera, TerminalSurface surface)
    {
        foreach (var bone in rig.Skeleton.Bones)
        {
            if (bone.Parent is null) continue;
            byte color = PartColor(bone.Id);
            surface.DrawSegment(bone.Parent.WorldPosition, bone.WorldPosition, camera, color,
                z => DepthChar(camera, z));
        }

        // joints on top of the bones
        foreach (var id in new[]
        {
            BoneId.Hips, BoneId.LeftShoulder, BoneId.RightShoulder,
            BoneId.LeftUpperArm, BoneId.RightUpperArm, BoneId.LeftLowerArm, BoneId.RightLowerArm,
            BoneId.LeftHand, BoneId.RightHand,
            BoneId.LeftUpperLeg, BoneId.RightUpperLeg, BoneId.LeftLowerLeg, BoneId.RightLowerLeg,
            BoneId.LeftFoot, BoneId.RightFoot,
        })
        {
            var b = rig.Skeleton[id];
            if (camera.Project(b.WorldPosition, surface.Width, surface.Height, out var sx, out var sy, out var z))
                surface.Plot(sx, sy, 'o', z - 0.02f, Palette.Joint);
        }
    }

    private static void DrawHead(RigController rig, Camera camera, TerminalSurface surface)
    {
        var head = rig.Skeleton[BoneId.Head];
        var (right, up, _) = camera.Basis();
        var center = head.WorldPosition + new Vector3(0f, 0.075f, 0f);
        const float radius = 0.10f;
        const int segments = 16;
        Vector3 prev = center + right * radius;
        for (int i = 1; i <= segments; i++)
        {
            float a = i / (float)segments * MathF.PI * 2f;
            var p = center + right * radius * MathF.Cos(a) + up * radius * MathF.Sin(a);
            surface.DrawSegment(prev, p, camera, Palette.Head, z => 'o');
            prev = p;
        }

        foreach (var eyeId in new[] { BoneId.LeftEye, BoneId.RightEye })
        {
            var eye = rig.Skeleton[eyeId];
            if (camera.Project(eye.WorldPosition, surface.Width, surface.Height, out var sx, out var sy, out var z))
                surface.Plot(sx, sy, '+', z - 0.02f, Palette.Head);
        }
    }

    private static void DrawTargets(RigController rig, Camera camera, TerminalSurface surface)
    {
        foreach (var name in rig.IK.ChainNames)
        {
            var chain = rig.IK.Find(name)!;
            if (!chain.Enabled) continue;
            if (camera.Project(chain.Target, surface.Width, surface.Height, out var sx, out var sy, out var z))
            {
                surface.Plot(sx, sy, 'X', z, Palette.Target);
                surface.Plot(sx - 1, sy, '*', z + 0.02f, Palette.Target);
                surface.Plot(sx + 1, sy, '*', z + 0.02f, Palette.Target);
            }
        }

        if (rig.IK.LookAtEnabled &&
            camera.Project(rig.IK.LookTarget, surface.Width, surface.Height, out var lx, out var ly, out var lz))
            surface.Plot(lx, ly, '+', lz, Palette.Accent);
    }

    private static void DrawHud(RigController rig, TerminalSurface surface, DemoState state)
    {
        string intents = rig.Intents.ActiveNames.Count > 0 ? string.Join("+", rig.Intents.ActiveNames) : "-";
        string pose = rig.CurrentPose ?? "-";
        string hands = $"L={rig.LeftHand.Shape} R={rig.RightHand.Shape}";
        string rec = rig.Recorder.IsRecording ? "REC" : (rig.Player.ClipName is { } clip ? $"PLAY {clip}" : "");
        string bridge = state.BridgeOn ? $"bridge tcp://*:{state.BridgePort} ({state.BridgeClients})" : "bridge off";
        string showcase = state.Showcase ? " [showcase]" : "";

        surface.WriteText(1, 0, $"MARIONETTE{showcase} - AI-driven humanoid ({rig.BoneCount} bones)", Palette.Accent);
        surface.WriteText(1, 1, $"fps {state.Fps,4:0}  intent: {intents}  pose: {pose}  hands: {hands}", Palette.Hud);
        surface.WriteText(1, 2, $"{rec}  {bridge}  {state.Hint}", rig.Recorder.IsRecording ? Palette.Target : Palette.Hud);

        int helpY = surface.Height - 2;
        surface.WriteText(1, helpY,
            "1 wave  2 point  3 grab  4 thumbs  5 nod  6 shake  7 shrug  8 clap  9 dance  0 jump", Palette.Hud);
        surface.WriteText(1, helpY + 1,
            "V point@you  S sit  W stand  P pose  H/J hands  R rec  T play  B bridge  X reset  arrows orbit  -/+ zoom  ESC quit", Palette.Hud);
    }
}
