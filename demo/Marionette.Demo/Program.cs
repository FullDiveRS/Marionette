using System.Diagnostics;
using System.Numerics;
using System.Text.Json;

namespace Marionette.Demo;

public static class Program
{
    private const float TargetFps = 30f;

    public static int Main(string[] args)
    {
        try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { /* not a tty */ }

        bool ansi = !Console.IsOutputRedirected
                    && Environment.GetEnvironmentVariable("NO_COLOR") is null
                    && !args.Contains("--no-color");

        bool bridge = args.Contains("--bridge") || args.Contains("--bridge-headless");
        int port = 9420;
        int portIdx = Array.IndexOf(args, "--port");
        if (portIdx >= 0 && portIdx + 1 < args.Length && int.TryParse(args[portIdx + 1], out var p))
        {
            port = p;
        }
        else
        {
            var portArg = args.FirstOrDefault(a => a.StartsWith("--port="));
            if (portArg is not null && int.TryParse(portArg.Split('=')[^1], out var p2)) port = p2;
        }

        if (args.Contains("--help") || args.Contains("-h"))
        {
            Console.WriteLine(HelpText);
            return 0;
        }

        // ---------- mode: dump a single frame as text ----------
        var dumpArg = args.FirstOrDefault(a => a.StartsWith("--dump"));
        if (dumpArg is not null) return RunDump(ParseKv(dumpArg), ansi);

        // ---------- mode: export skeleton snapshots for plotting ----------
        var skelArg = args.FirstOrDefault(a => a.StartsWith("--skeleton-out"));
        if (skelArg is not null) return RunSkeletonExport(skelArg.Split('=')[^1]);

        // ---------- mode: headless tick loop (CI / smoke tests) ----------
        var headlessArg = args.FirstOrDefault(a => a.StartsWith("--headless"));
        if (headlessArg is not null) return RunHeadless(ParseKv(headlessArg), bridge, port);

        // ---------- mode: bridge-only smoke test ----------
        var bridgeArg = args.FirstOrDefault(a => a.StartsWith("--bridge-headless"));
        if (bridgeArg is not null) return RunHeadless(new Dictionary<string, string> { ["seconds"] = bridgeArg.Split('=')[^1] }, true, port);

        // ---------- default: interactive ----------
        float? showcaseSeconds = null;
        bool showcase = args.Contains("--showcase");
        var showArg = args.FirstOrDefault(a => a.StartsWith("--showcase="));
        if (showArg is not null) showcaseSeconds = float.Parse(showArg.Split('=')[^1]);
        return RunInteractive(showcase, showcaseSeconds, bridge, port, ansi);
    }

    private static string HelpText => """
        MARIONETTE - AI-driven humanoid bone control (console wireframe demo)

        Usage:
          dotnet run --project demo/Marionette.Demo                  interactive demo
          ... --showcase[=seconds]     scripted gesture showcase
          ... --bridge                 also start the TCP/JSON network bridge
          ... --port=N                 bridge port (default 9420)
          ... --headless=ticks=600     run simulation without rendering (CI)
          ... --bridge-headless=seconds  headless + bridge (smoke tests)
          ... --dump=yaw=0.5,pitch=0.1,dist=2.8,intent=wave,t=1.3,out=frame.txt
                                       render ONE plain-text frame
          ... --skeleton-out=file.json export world-space bone snapshots (tpose/wave/sit)

        Interactive keys:
          1..9,0  wave point grab thumbs nod shake shrug clap dance jump
          V point at the viewer   S sit   W stand   P cycle pose
          H / J   cycle left / right hand shape
          R record (saves marionette_take.json)   T play it back (loop)
          B toggle network bridge   X reset   SPACE skip (showcase)
          arrows orbit   -/+ zoom   ESC quit
        """;

    private static Dictionary<string, string> ParseKv(string arg)
    {
        var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var i = arg.IndexOf('=');
        if (i < 0) return kv;
        foreach (var pair in arg[(i + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var j = pair.IndexOf('=');
            if (j > 0) kv[pair[..j].Trim()] = pair[(j + 1)..].Trim();
        }
        return kv;
    }

    private static RigController MakeRig(float scale = 1f) => new(scale);

    private static Camera MakeCamera(float yaw, float pitch, float dist) => new()
    {
        Yaw = yaw,
        Pitch = pitch,
        Distance = dist,
        Target = new Vector3(0f, 0.95f, 0f),
    };

    // ---------------------------------------------------------------- dump
    private static int RunDump(Dictionary<string, string> kv, bool ansi)
    {
        float yaw = kv.TryGetValue("yaw", out var y) ? float.Parse(y) : 0f;
        float pitch = kv.TryGetValue("pitch", out var pi) ? float.Parse(pi) : 0.12f;
        float dist = kv.TryGetValue("dist", out var d) ? float.Parse(d) : 2.8f;
        string intent = kv.TryGetValue("intent", out var it) ? it : "";
        float t = kv.TryGetValue("t", out var tt) ? float.Parse(tt) : 0f;
        int width = kv.TryGetValue("w", out var w) ? int.Parse(w) : 100;
        int height = kv.TryGetValue("h", out var h) ? int.Parse(h) : 40;

        var rig = MakeRig();
        if (intent.Length > 0)
        {
            var opts = intent == "point"
                ? new IntentOptions { Target = new Vector3(0.9f, 1.55f, 0.9f) }
                : new IntentOptions();
            rig.Intents.Run(intent, opts);
        }
        const float dt = 1f / 30f;
        int ticks = (int)Math.Round(t / dt);
        for (int i = 0; i < ticks; i++) rig.Tick(dt);

        var camera = MakeCamera(yaw, pitch, dist);
        var surface = new TerminalSurface(width, height);
        WireframeRenderer.Render(rig, camera, surface, new DemoState { Hint = $"dump intent={intent} t={t}" });
        string frame = surface.Flush(ansi);

        if (kv.TryGetValue("out", out var outFile))
        {
            File.WriteAllText(outFile, frame);
            Console.WriteLine($"frame written to {outFile}");
        }
        else
        {
            Console.Write(frame);
        }
        return 0;
    }

    // ------------------------------------------------------- skeleton export
    private static int RunSkeletonExport(string path)
    {
        const float dt = 1f / 30f;
        var scenarios = new List<object>();

        void Capture(string name, RigController rig)
        {
            var bones = new List<object>();
            foreach (var b in rig.Skeleton.Bones)
            {
                bones.Add(new Dictionary<string, object?>
                {
                    ["name"] = b.Name,
                    ["parent"] = b.Parent?.Name,
                    ["p"] = new[] { b.WorldPosition.X, b.WorldPosition.Y, b.WorldPosition.Z },
                });
            }
            scenarios.Add(new Dictionary<string, object?> { ["name"] = name, ["bones"] = bones });
        }

        var tpose = MakeRig();
        Capture("tpose", tpose);

        var wave = MakeRig();
        wave.Intents.Run("wave");
        for (int i = 0; i < (int)(1.35f / dt); i++) wave.Tick(dt);
        Capture("wave", wave);

        var sit = MakeRig();
        sit.Intents.Run("sit");
        for (int i = 0; i < (int)(1.6f / dt); i++) sit.Tick(dt);
        Capture("sit", sit);

        var point = MakeRig();
        point.Intents.Run("point", new IntentOptions { Target = new Vector3(0.9f, 1.55f, 0.9f) });
        for (int i = 0; i < (int)(1.6f / dt); i++) point.Tick(dt);
        Capture("point", point);

        var doc = new Dictionary<string, object?> { ["scenarios"] = scenarios };
        string json = JsonSerializer.Serialize(doc, RigJson.Create(indented: true));
        File.WriteAllText(path, json);
        Console.WriteLine($"skeleton snapshots written to {path}");
        return 0;
    }

    // -------------------------------------------------------------- headless
    private static int RunHeadless(Dictionary<string, string> kv, bool bridge, int port)
    {
        int ticks = kv.TryGetValue("ticks", out var tks) ? int.Parse(tks) : 300;
        float seconds = kv.TryGetValue("seconds", out var secs) ? float.Parse(secs) : 0f;
        if (seconds > 0f) ticks = (int)(seconds * TargetFps);

        var rig = MakeRig();
        RigServer? server = null;
        if (bridge)
        {
            server = new RigServer(rig, port);
            if (!server.Start())
            {
                Console.WriteLine($"bridge failed to start: {server.LastError}");
                return 2;
            }
            Console.WriteLine($"bridge listening on tcp://*:{port}");
        }

        const float dt = 1f / TargetFps;
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < ticks; i++) rig.Tick(dt);
        sw.Stop();

        Console.WriteLine($"headless: {ticks} ticks in {sw.ElapsedMilliseconds} ms ({ticks / Math.Max(sw.ElapsedMilliseconds / 1000f, 1e-3f):0} ticks/s)");
        var head = rig[BoneId.Head];
        var rhand = rig[BoneId.RightHand];
        var lindex = rig[BoneId.LeftIndex3];
        Console.WriteLine($"head y={head.WorldPosition.Y:0.000}  rightHand={rhand.WorldPosition}  leftIndexTip={lindex.WorldPosition}");
        if (server is not null && seconds > 0f)
        {
            // separate stopwatch: the warmup stopwatch was stopped above
            var serveSw = Stopwatch.StartNew();
            while (serveSw.Elapsed.TotalSeconds < seconds)
            {
                rig.Tick(dt);
                Thread.Sleep((int)(1000f / TargetFps));
            }
            Console.WriteLine($"bridge session ended, clients served: {server.ClientCount}");
        }
        server?.Dispose();
        return 0;
    }

    // ------------------------------------------------------------ interactive
    private static int RunInteractive(bool showcase, float? showcaseSeconds, bool bridge, int port, bool ansi)
    {
        var rig = MakeRig();
        var showcaseCtl = showcase ? new Showcase() : null;
        RigServer? server = null;
        var state = new DemoState { Showcase = showcase };

        if (bridge)
        {
            server = new RigServer(rig, port);
            state.BridgeOn = server.Start();
            state.BridgePort = port;
            if (!state.BridgeOn) state.Hint = $"bridge error: {server.LastError}";
        }

        int width = 100, height = 34;
        try
        {
            if (!Console.IsOutputRedirected && Console.WindowHeight > 24)
            {
                width = Console.WindowWidth - 1;
                height = Console.WindowHeight - 2;
            }
        }
        catch { /* non-tty */ }
        width = Math.Clamp(width, 60, 220);
        height = Math.Clamp(height, 24, 70);

        var camera = MakeCamera(0f, 0.14f, 2.8f);
        var surface = new TerminalSurface(width, height);
        var poseNames = rig.Poses.Names.OrderBy(n => n).ToList();
        int poseIdx = -1;
        int leftShapeIdx = 0, rightShapeIdx = 0;
        var leftShapes = HandShapes.Names.OrderBy(n => n).ToList();
        var rightShapes = HandShapes.Names.OrderBy(n => n).ToList();

        if (ansi) { try { Console.Clear(); } catch { /* non-tty */ } }

        var clock = Stopwatch.StartNew();
        float lastFrame = 0f;
        float fpsTimer = 0f;
        int fpsFrames = 0;
        float showcaseElapsed = 0f;
        bool running = true;

        try { Console.CursorVisible = false; } catch { /* non-tty */ }

        try
        {
            while (running)
            {
                float now = (float)clock.Elapsed.TotalSeconds;
                float dt = now - lastFrame;
                lastFrame = now;
                dt = Math.Clamp(dt, 0.001f, 0.1f);

                PollKeys(rig, camera, surface, state, ref poseIdx, poseNames,
                    ref leftShapeIdx, leftShapes, ref rightShapeIdx, rightShapes,
                    ref server, showcaseCtl, () => running = false);
                if (!running) break;

                showcaseCtl?.Update(rig, dt);
                rig.Tick(dt);
                state.BridgeClients = server?.ClientCount ?? 0;

                WireframeRenderer.Render(rig, camera, surface, state);
                Console.Write(surface.Flush(ansi));

                fpsFrames++;
                fpsTimer += dt;
                if (fpsTimer >= 0.5f)
                {
                    state.Fps = fpsFrames / fpsTimer;
                    fpsTimer = 0f;
                    fpsFrames = 0;
                }

                if (showcaseSeconds is not null)
                {
                    showcaseElapsed += dt;
                    if (showcaseElapsed >= showcaseSeconds) break;
                }

                float ahead = 1f / TargetFps - ((float)clock.Elapsed.TotalSeconds - lastFrame);
                if (ahead > 0f) Thread.Sleep((int)(ahead * 1000f));
            }
        }
        finally
        {
            server?.Dispose();
            if (ansi)
            {
                Console.Write("\x1b[2J\x1b[H");
            }
            try { Console.CursorVisible = true; } catch { /* non-tty */ }
            Console.WriteLine("marionette demo closed.");
        }
        return 0;
    }

    private static void PollKeys(
        RigController rig, Camera camera, TerminalSurface surface, DemoState state,
        ref int poseIdx, List<string> poseNames,
        ref int leftShapeIdx, List<string> leftShapes,
        ref int rightShapeIdx, List<string> rightShapes,
        ref RigServer? server, Showcase? showcase, Action quit)
    {
        if (Console.IsInputRedirected) return;
        while (Console.KeyAvailable)
        {
            var key = Console.ReadKey(true).Key;
            switch (key)
            {
                case ConsoleKey.D1: rig.RunIntent("wave"); break;
                case ConsoleKey.D2: rig.RunIntent("point", new IntentOptions { Target = new Vector3(0.9f, 1.55f, 0.9f) }); break;
                case ConsoleKey.D3: rig.RunIntent("grab"); break;
                case ConsoleKey.D4: rig.RunIntent("thumbsup"); break;
                case ConsoleKey.D5: rig.RunIntent("nod"); break;
                case ConsoleKey.D6: rig.RunIntent("shake"); break;
                case ConsoleKey.D7: rig.RunIntent("shrug"); break;
                case ConsoleKey.D8: rig.RunIntent("clap"); break;
                case ConsoleKey.D9:
                    if (rig.Intents.ActiveNames.Contains("dance", StringComparer.OrdinalIgnoreCase)) rig.Intents.Stop("dance");
                    else rig.RunIntent("dance");
                    break;
                case ConsoleKey.D0: rig.RunIntent("jump"); break;

                case ConsoleKey.V:
                    rig.RunIntent("point", new IntentOptions { Target = camera.Position });
                    break;
                case ConsoleKey.S: rig.RunIntent("sit"); break;
                case ConsoleKey.W: rig.RunIntent("stand"); break;
                case ConsoleKey.P:
                    poseIdx = (poseIdx + 1) % poseNames.Count;
                    rig.PlayPose(poseNames[poseIdx]);
                    break;
                case ConsoleKey.H:
                    leftShapeIdx = (leftShapeIdx + 1) % leftShapes.Count;
                    rig.SetHandShape(HandSide.Left, leftShapes[leftShapeIdx]);
                    break;
                case ConsoleKey.J:
                    rightShapeIdx = (rightShapeIdx + 1) % rightShapes.Count;
                    rig.SetHandShape(HandSide.Right, rightShapes[rightShapeIdx]);
                    break;
                case ConsoleKey.R:
                    if (rig.Recorder.IsRecording)
                    {
                        var clip = rig.Recorder.Stop();
                        clip.Save("marionette_take.json");
                        state.Hint = $"recorded {clip.Frames.Count} frames -> marionette_take.json";
                    }
                    else
                    {
                        rig.Recorder.Start();
                        state.Hint = "recording...";
                    }
                    break;
                case ConsoleKey.T:
                    if (rig.Player.IsPlaying) rig.Player.Stop();
                    else if (!rig.Player.PlayFile("marionette_take.json", loop: true))
                        state.Hint = "no marionette_take.json (press R to record one)";
                    break;
                case ConsoleKey.B:
                    if (server is null)
                    {
                        server = new RigServer(rig, state.BridgePort == 0 ? 9420 : state.BridgePort);
                        state.BridgeOn = server.Start();
                        state.BridgePort = server.Port;
                        if (!state.BridgeOn) state.Hint = $"bridge error: {server.LastError}";
                    }
                    else
                    {
                        server.Dispose();
                        server = null;
                        state.BridgeOn = false;
                    }
                    break;
                case ConsoleKey.X: rig.Reset(); break;
                case ConsoleKey.Spacebar: showcase?.Update(rig, 999f); break;

                case ConsoleKey.LeftArrow: camera.Yaw -= 0.15f; break;
                case ConsoleKey.RightArrow: camera.Yaw += 0.15f; break;
                case ConsoleKey.UpArrow: camera.Pitch = Math.Clamp(camera.Pitch + 0.08f, -0.4f, 1.2f); break;
                case ConsoleKey.DownArrow: camera.Pitch = Math.Clamp(camera.Pitch - 0.08f, -0.4f, 1.2f); break;
                case ConsoleKey.OemPlus or ConsoleKey.Add: camera.Distance = Math.Clamp(camera.Distance * 0.9f, 1.0f, 7f); break;
                case ConsoleKey.OemMinus or ConsoleKey.Subtract: camera.Distance = Math.Clamp(camera.Distance * 1.1f, 1.0f, 7f); break;
                case ConsoleKey.Escape: quit(); break;
            }
        }
    }
}
