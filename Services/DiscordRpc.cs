using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace Krypt.Services;

public sealed class RpcActivity
{
    public string Details { get; init; } = "";
    public string State { get; init; } = "";
    public string LargeImage { get; init; } = "";
    public string LargeText { get; init; } = "";
    public string? ButtonLabel { get; init; }
    public string? ButtonUrl { get; init; }
}

public sealed class DiscordRpc : IDisposable
{
    private readonly object _gate = new();
    private CancellationTokenSource? _loop;
    private NamedPipeClientStream? _pipe;
    private bool _ready;
    private RpcActivity? _pending;
    private DateTimeOffset _lastSent = DateTimeOffset.MinValue;
    private readonly long _sessionStart = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    private static readonly bool Debug =
        Environment.GetEnvironmentVariable("KRYPT_RPC_DEBUG") == "1";

    private static void Log(string line)
    {
        if (!Debug)
        {
            return;
        }

        try
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "krypt-rpc.log"),
                DateTime.Now.ToString("o") + " " + line + Environment.NewLine);
        }
        catch
        {
        }
    }

    public string? AppId { get; set; }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(AppId) &&
        AppId.All(char.IsDigit) &&
        AppId.Length is >= 17 and <= 20;

    public void Start()
    {
        if (!IsConfigured)
        {
            return;
        }

        lock (_gate)
        {
            if (_loop != null)
            {
                return;
            }

            _loop = new CancellationTokenSource();
            _ = RunAsync(_loop.Token);
        }
    }

    public void Stop()
    {
        CancellationTokenSource? loop;
        NamedPipeClientStream? pipe;
        lock (_gate)
        {
            loop = _loop;
            _loop = null;
            pipe = _pipe;
            _pipe = null;
            _ready = false;
            _pending = null;
        }

        loop?.Cancel();
        try
        {
            pipe?.Dispose();
        }
        catch
        {
        }
    }

    public void Update(RpcActivity activity)
    {
        if (!IsConfigured)
        {
            return;
        }

        lock (_gate)
        {
            if (_loop == null)
            {
                return;
            }

            if (_ready && DateTimeOffset.UtcNow - _lastSent < TimeSpan.FromSeconds(5))
            {
                _pending = activity;
                return;
            }

            _pending = activity;
            FlushLocked();
        }
    }

    private void FlushLocked()
    {
        if (!_ready || _pipe == null || _pending == null || AppId == null)
        {
            return;
        }

        try
        {
            string payload = BuildSetActivity(_pending);
            WriteFrame(_pipe, 1, payload);
            Log("SET_ACTIVITY sent: " + (payload.Length > 300 ? payload[..300] : payload));
            _lastSent = DateTimeOffset.UtcNow;
            _pending = null;
        }
        catch
        {
            _ready = false;
        }
    }

    private string BuildSetActivity(RpcActivity activity)
    {
        var assets = new Dictionary<string, object>();
        if (!string.IsNullOrEmpty(activity.LargeImage))
        {
            assets["large_image"] = activity.LargeImage;
        }
        if (!string.IsNullOrEmpty(activity.LargeText))
        {
            assets["large_text"] = activity.LargeText;
        }

        var act = new Dictionary<string, object>
        {
            ["timestamps"] = new Dictionary<string, object> { ["start"] = _sessionStart },
            ["instance"] = false,
        };

        if (!string.IsNullOrEmpty(activity.Details))
        {
            act["details"] = activity.Details;
        }

        if (!string.IsNullOrEmpty(activity.State))
        {
            act["state"] = activity.State;
        }

        if (assets.Count > 0)
        {
            act["assets"] = assets;
        }

        if (!string.IsNullOrEmpty(activity.ButtonLabel) && !string.IsNullOrEmpty(activity.ButtonUrl))
        {
            act["buttons"] = new[]
            {
                new Dictionary<string, object>
                {
                    ["label"] = activity.ButtonLabel,
                    ["url"] = activity.ButtonUrl,
                },
            };
        }

        var frame = new Dictionary<string, object>
        {
            ["cmd"] = "SET_ACTIVITY",
            ["args"] = new Dictionary<string, object>
            {
                ["pid"] = Environment.ProcessId,
                ["activity"] = act,
            },
            ["nonce"] = Guid.NewGuid().ToString("N"),
        };

        return JsonSerializer.Serialize(frame);
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeClientStream? pipe = null;
            try
            {
                pipe = new NamedPipeClientStream(".", "discord-ipc-0", PipeDirection.InOut, PipeOptions.Asynchronous);
                await pipe.ConnectAsync(ct).WaitAsync(TimeSpan.FromSeconds(3), ct);

                lock (_gate)
                {
                    _pipe = pipe;
                    _ready = false;
                }

                string handshake = JsonSerializer.Serialize(new Dictionary<string, object>
                {
                    ["v"] = 1,
                    ["client_id"] = AppId!,
                });
                WriteFrame(pipe, 0, handshake);

                await ReadLoopAsync(pipe, ct);
            }
            catch (Exception ex)
            {
                Log("pipe loop ended: " + ex.GetType().Name + " " + ex.Message);
            }
            finally
            {
                lock (_gate)
                {
                    if (ReferenceEquals(_pipe, pipe))
                    {
                        _pipe = null;
                        _ready = false;
                    }
                }

                try
                {
                    pipe?.Dispose();
                }
                catch
                {
                }
            }

            try
            {
                await Task.Delay(5000, ct);
            }
            catch
            {
                return;
            }
        }
    }

    private async Task ReadLoopAsync(NamedPipeClientStream pipe, CancellationToken ct)
    {
        byte[] header = new byte[8];
        while (!ct.IsCancellationRequested)
        {
            int read = await ReadExactAsync(pipe, header, ct);
            if (read < header.Length)
            {
                return;
            }

            uint length = BitConverter.ToUInt32(header, 4);
            if (length > 1_000_000)
            {
                return;
            }

            byte[] payload = new byte[length];
            if (length > 0 && await ReadExactAsync(pipe, payload, ct) < (int)length)
            {
                return;
            }

            string text = Encoding.UTF8.GetString(payload);
            if (text.Contains("\"READY\"", StringComparison.Ordinal))
            {
                Log("READY received");
                lock (_gate)
                {
                    _ready = true;
                    FlushLocked();
                }
            }
        }
    }

    private static async Task<int> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(total), ct);
            if (n == 0)
            {
                break;
            }

            total += n;
        }

        return total;
    }

    private static void WriteFrame(Stream stream, uint opcode, string payload)
    {
        byte[] body = Encoding.UTF8.GetBytes(payload);
        byte[] header = new byte[8];
        BitConverter.TryWriteBytes(header.AsSpan(0, 4), opcode);
        BitConverter.TryWriteBytes(header.AsSpan(4, 4), (uint)body.Length);
        stream.Write(header);
        stream.Write(body);
        stream.Flush();
    }

    public void Dispose() => Stop();
}
