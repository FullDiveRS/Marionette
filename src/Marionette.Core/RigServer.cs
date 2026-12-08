using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Marionette;

/// <summary>
/// TCP/JSON network bridge so an AI running in ANY language can drive the rig.
///
/// - Newline-delimited JSON commands: {"op":"intent.run","name":"wave"}\n
/// - Replies as single-line JSON: {"ok":true,"op":"intent.run","data":{...}}\n
/// - Commands are queued and executed on the rig thread during Tick (thread safe).
///
/// Try it: `nc localhost 9420` then paste {"op":"rig.info"}.
/// </summary>
public sealed class RigServer : IDisposable
{
    private sealed class PendingCommand
    {
        public required JsonElement Body;
        public required Action<Dictionary<string, object?>> Reply;
    }

    private sealed class Client
    {
        public required TcpClient Tcp;
        public required StreamWriter Writer;
        public readonly object WriteLock = new();
        public required string Name;
    }

    private readonly RigController _rig;
    private readonly ConcurrentQueue<PendingCommand> _queue = new();
    private readonly List<Client> _clients = new();
    private readonly object _clientsLock = new();
    private TcpListener? _listener;
    private Thread? _acceptThread;
    private int _clientCounter;

    public int Port { get; }
    /// <summary>The actual bound port (useful when starting on port 0). Valid once started.</summary>
    public int ActualPort => _listener?.LocalEndpoint is IPEndPoint ep ? ep.Port : Port;
    public bool IsRunning { get; private set; }
    public string LastError { get; private set; } = "";
    public int ClientCount { get { lock (_clientsLock) return _clients.Count; } }

    public RigServer(RigController rig, int port = 9420)
    {
        _rig = rig;
        Port = port;
        // drain queued commands on the rig thread every Tick
        _rig.EarlyTick += ProcessQueue;
    }

    public bool Start()
    {
        if (IsRunning) return true;
        try
        {
            _listener = new TcpListener(IPAddress.Any, Port);
            _listener.Start();
            _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "marionette-bridge" };
            _acceptThread.Start();
            IsRunning = true;
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return false;
        }
    }

    public void Stop()
    {
        if (!IsRunning) return;
        IsRunning = false;
        _rig.EarlyTick -= ProcessQueue;
        try { _listener?.Stop(); } catch { /* ignore */ }
        lock (_clientsLock)
        {
            foreach (var c in _clients)
            {
                try { c.Tcp.Close(); } catch { /* ignore */ }
            }
            _clients.Clear();
        }
    }

    private void AcceptLoop()
    {
        var listener = _listener!;
        try
        {
            while (IsRunning)
            {
                if (!listener.Pending())
                {
                    Thread.Sleep(50);
                    continue;
                }
                var tcp = listener.AcceptTcpClient();
                int id = Interlocked.Increment(ref _clientCounter);
                var client = new Client
                {
                    Tcp = tcp,
                    Writer = new StreamWriter(tcp.GetStream(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" },
                    Name = $"client-{id}",
                };
                lock (_clientsLock) _clients.Add(client);
                var readerThread = new Thread(() => ReadLoop(client)) { IsBackground = true, Name = client.Name };
                readerThread.Start();
            }
        }
        catch (Exception) when (!IsRunning) { /* normal shutdown */ }
        catch (Exception ex) { LastError = ex.Message; }
    }

    private void ReadLoop(Client client)
    {
        try
        {
            using var reader = new StreamReader(client.Tcp.GetStream(), Encoding.UTF8);
            string? line;
            while (IsRunning && (line = reader.ReadLine()) is not null)
            {
                line = line.Trim();
                if (line.Length == 0) continue;
                JsonElement body;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    body = doc.RootElement.Clone();
                }
                catch (JsonException ex)
                {
                    Reply(client, new Dictionary<string, object?> { ["ok"] = false, ["error"] = $"Bad JSON: {ex.Message}" });
                    continue;
                }

                if (body.TryGetProperty("op", out var opEl) && opEl.GetString() == "exit")
                {
                    Reply(client, new Dictionary<string, object?> { ["ok"] = true, ["op"] = "exit", ["data"] = new { bye = true } });
                    break;
                }

                _queue.Enqueue(new PendingCommand
                {
                    Body = body,
                    Reply = reply => Reply(client, reply),
                });
            }
        }
        catch { /* client dropped */ }
        finally
        {
            lock (_clientsLock) _clients.Remove(client);
            try { client.Tcp.Close(); } catch { /* ignore */ }
        }
    }

    private void Reply(Client client, Dictionary<string, object?> reply)
    {
        try
        {
            string json = JsonSerializer.Serialize(reply, RigJson.Options);
            lock (client.WriteLock)
            {
                client.Writer.WriteLine(json);
            }
        }
        catch { /* client dropped */ }
    }

    /// <summary>Executes queued remote commands. Runs on the rig thread (inside Tick).</summary>
    private void ProcessQueue()
    {
        int budget = 64;
        while (budget-- > 0 && _queue.TryDequeue(out var cmd))
        {
            var reply = Protocol.Execute(_rig, cmd.Body);
            cmd.Reply(reply);
        }
    }

    public void Dispose() => Stop();
}
