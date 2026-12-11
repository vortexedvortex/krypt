using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Krypt.Services;

public sealed class LocalConnectProxy : IDisposable
{
    private static readonly Lazy<LocalConnectProxy> LazyInstance = new(() => new LocalConnectProxy());

    public static LocalConnectProxy Instance => LazyInstance.Value;

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private readonly SemaphoreSlim _tunnels = new(64, 64);
    private long _connectRequests;
    private long _established;

    public int Port { get; private set; }

    public long ConnectRequests => Interlocked.Read(ref _connectRequests);

    public long Established => Interlocked.Read(ref _established);

    public int EnsureStarted()
    {
        if (_listener != null)
        {
            return Port;
        }

        _cts = new CancellationTokenSource();
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptLoopAsync(_cts.Token);
        return Port;
    }

    public void Stop()
    {
        try
        {
            _cts?.Cancel();
        }
        catch
        {
        }

        try
        {
            _listener?.Stop();
        }
        catch
        {
        }

        _listener = null;
        _cts?.Dispose();
        _cts = null;
        Port = 0;
    }

    public void Dispose() => Stop();

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener!.AcceptTcpClientAsync(ct);
            }
            catch
            {
                break;
            }

            _ = Task.Run(() => HandleAsync(client, ct));
        }
    }

    private async Task HandleAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            bool acquired;
            try
            {
                acquired = await _tunnels.WaitAsync(0);
            }
            catch
            {
                return;
            }

            if (!acquired)
            {
                return;
            }

            try
            {
                client.NoDelay = true;
                NetworkStream stream = client.GetStream();
                (string Header, byte[] Leftover)? parsed = await ReadHeadersAsync(stream, ct);
                if (parsed == null)
                {
                    return;
                }

                string header = parsed.Value.Header;
                byte[] leftover = parsed.Value.Leftover;
                string firstLine = header.Split("\r\n")[0];
                string[] parts = firstLine.Split(' ');
                if (parts.Length < 2)
                {
                    return;
                }

                if (string.Equals(parts[0], "CONNECT", StringComparison.OrdinalIgnoreCase))
                {
                    Interlocked.Increment(ref _connectRequests);
                    string authority = parts[1];
                    int colon = authority.LastIndexOf(':');
                    string host = colon > 0 ? authority[..colon] : authority;
                    int port = colon > 0 && int.TryParse(authority.AsSpan(colon + 1), out int parsedPort)
                        ? parsedPort
                        : 443;

                    using TcpClient? upstream = await DialWithRetriesAsync(host, port, ct);
                    if (upstream == null)
                    {
                        await WriteAsciiAsync(stream, "HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\n\r\n", ct);
                        return;
                    }

                    await WriteAsciiAsync(stream, "HTTP/1.1 200 Connection Established\r\n\r\n", ct);
                    Interlocked.Increment(ref _established);
                    if (leftover.Length > 0)
                    {
                        await upstream.GetStream().WriteAsync(leftover, ct);
                    }

                    await SpliceAsync(client, upstream, ct);
                    return;
                }

                if (!Uri.TryCreate(parts[1], UriKind.Absolute, out Uri? uri))
                {
                    return;
                }

                int plainPort = uri.IsDefaultPort
                    ? uri.Scheme == Uri.UriSchemeHttps ? 443 : 80
                    : uri.Port;

                using TcpClient? plainUpstream = await DialWithRetriesAsync(uri.Host, plainPort, ct);
                if (plainUpstream == null)
                {
                    await WriteAsciiAsync(stream, "HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\n\r\n", ct);
                    return;
                }

                int lineEnd = header.IndexOf("\r\n", StringComparison.Ordinal);
                string rewritten = $"{parts[0]} {uri.PathAndQuery} HTTP/1.1" + header[lineEnd..];
                await WriteAsciiAsync(plainUpstream.GetStream(), rewritten, ct);
                Interlocked.Increment(ref _established);
                if (leftover.Length > 0)
                {
                    await plainUpstream.GetStream().WriteAsync(leftover, ct);
                }

                await SpliceAsync(client, plainUpstream, ct);
            }
            catch
            {
            }
            finally
            {
                _tunnels.Release();
            }
        }
    }

    private static async Task<TcpClient?> DialWithRetriesAsync(string host, int port, CancellationToken ct)
    {
        IPAddress[] addresses;
        try
        {
            addresses = await Dns.GetHostAddressesAsync(host, ct);
        }
        catch
        {
            return null;
        }

        IPAddress[] v4 = addresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).ToArray();
        if (v4.Length == 0)
        {
            v4 = addresses;
        }

        if (v4.Length == 0)
        {
            return null;
        }

        bool localOnly = string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
                         v4.All(IsPrivateOrLoopback);

        if (!localOnly)
        {
            using var quick = CancellationTokenSource.CreateLinkedTokenSource(ct);
            quick.CancelAfter(TimeSpan.FromMilliseconds(1500));
            TcpClient? first = await TryConnectAsync(v4[0], port, quick.Token).ConfigureAwait(false);
            if (first != null)
            {
                first.NoDelay = true;
                return first;
            }
        }

        int rounds = localOnly ? 1 : 8;
        int parallel = localOnly ? 1 : 6;

        for (int round = 0; round < rounds; round++)
        {
            if (ct.IsCancellationRequested)
            {
                return null;
            }

            using var roundCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            roundCts.CancelAfter(TimeSpan.FromSeconds(3));

            var pending = new List<Task<TcpClient?>>();
            for (int i = 0; i < parallel; i++)
            {
                IPAddress ip = v4[(round * parallel + i) % v4.Length];
                pending.Add(TryConnectAsync(ip, port, roundCts.Token));
            }

            while (pending.Count > 0)
            {
                Task<TcpClient?> done = await Task.WhenAny(pending).ConfigureAwait(false);
                pending.Remove(done);
                TcpClient? candidate = await done.ConfigureAwait(false);
                if (candidate != null)
                {
                    roundCts.Cancel();
                    foreach (Task<TcpClient?> loser in pending)
                    {
                        _ = loser.ContinueWith(t => t.Result?.Dispose(), TaskScheduler.Default);
                    }

                    candidate.NoDelay = true;
                    return candidate;
                }
            }

            try
            {
                await Task.Delay(150, ct).ConfigureAwait(false);
            }
            catch
            {
                return null;
            }
        }

        return null;
    }

    private static async Task<TcpClient?> TryConnectAsync(IPAddress ip, int port, CancellationToken ct)
    {
        var candidate = new TcpClient();
        try
        {
            await candidate.ConnectAsync(ip, port, ct).ConfigureAwait(false);
            return candidate;
        }
        catch
        {
            candidate.Dispose();
            return null;
        }
    }

    private static bool IsPrivateOrLoopback(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip))
        {
            return true;
        }

        byte[] b = ip.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 ||
                                (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
                                (b[0] == 192 && b[1] == 168));
    }

    private static async Task SpliceAsync(TcpClient a, TcpClient b, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task first = CopyAsync(a, b, linked.Token);
        Task second = CopyAsync(b, a, linked.Token);
        await Task.WhenAny(first, second).ConfigureAwait(false);
        linked.Cancel();
        try
        {
            a.Dispose();
        }
        catch
        {
        }

        try
        {
            b.Dispose();
        }
        catch
        {
        }

        try
        {
            await Task.WhenAll(first, second).ConfigureAwait(false);
        }
        catch
        {
        }
    }

    private static async Task CopyAsync(TcpClient from, TcpClient to, CancellationToken ct)
    {
        byte[] buffer = new byte[64 * 1024];
        try
        {
            NetworkStream source = from.GetStream();
            NetworkStream dest = to.GetStream();
            int read;
            while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await dest.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            }
        }
        catch
        {
        }
    }

    private static async Task<(string Header, byte[] Leftover)?> ReadHeadersAsync(NetworkStream stream, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));

        var ms = new MemoryStream();
        byte[] buffer = new byte[4096];
        while (ms.Length <= 65536)
        {
            int read;
            try
            {
                read = await stream.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
            }
            catch
            {
                return null;
            }

            if (read == 0)
            {
                return null;
            }

            ms.Write(buffer, 0, read);
            byte[] all = ms.ToArray();
            int idx = IndexOfHeaderEnd(all);
            if (idx >= 0)
            {
                int headerLen = idx + 4;
                string header = Encoding.ASCII.GetString(all, 0, headerLen);
                byte[] leftover = all.Length > headerLen ? all[headerLen..] : Array.Empty<byte>();
                return (header, leftover);
            }
        }

        return null;
    }

    private static int IndexOfHeaderEnd(byte[] data)
    {
        for (int i = 0; i + 3 < data.Length; i++)
        {
            if (data[i] == 13 && data[i + 1] == 10 && data[i + 2] == 13 && data[i + 3] == 10)
            {
                return i;
            }
        }

        return -1;
    }

    private static async Task WriteAsciiAsync(Stream stream, string text, CancellationToken ct)
    {
        await stream.WriteAsync(Encoding.ASCII.GetBytes(text), ct).ConfigureAwait(false);
    }
}
