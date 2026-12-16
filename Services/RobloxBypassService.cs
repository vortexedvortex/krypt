using System.ComponentModel;
using System.Diagnostics;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Krypt.Services;

/// <summary>
/// Bypass for restricted countries. Creates a free Cloudflare WARP WireGuard
/// tunnel (or takes a config the user pastes in Settings), forces it into a
/// Roblox-only WireSock profile (split tunnel by app, so the rest of the PC
/// stays on the normal connection), and connects it through the WireSock CLI.
/// Windows has no built-in per-app VPN, so WireSock is the engine; when it is
/// missing Krypt downloads the free installer from wiresock.net and sets it up
/// itself.
/// </summary>
public static class RobloxBypassService
{
    public const string ProfileName = "krypt-bypass";
    public const string ConfigSiteUrl = "https://www.vpnbook.com/freevpn/wireguard-vpn";
    public const string InstallerPageUrl = "https://wiresock.net/wiresock-secure-connect/download";

    private const string DownloadApi = "https://wiresock.net/_api/download-release.php";
    private const string FallbackVersion = "3.8.2.1";
    private const string WarpApi = "https://api.cloudflareclient.com/v0a5641/reg";

    private static readonly HttpClient WarpHttp = new() { Timeout = TimeSpan.FromSeconds(25) };
    private static readonly BigInteger CurveP = BigInteger.Pow(2, 255) - 19;

    private static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "KryptLauncher");

    private static string ProfileFile => Path.Combine(Folder, "krypt-bypass.conf");

    private static string InstallerFile => Path.Combine(Folder, "wiresock-setup-x64.exe");

    private static string RobloxFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Roblox");

    public static string? FindCli()
    {
        foreach (string root in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                 })
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            string candidate = Path.Combine(
                root, "WireSock Secure Connect", "command-line", "wiresock-connect-cli.exe");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// Makes the bypass work on a fresh install: if the WireSock CLI is missing,
    /// fetch the official free x64 installer from wiresock.net, run it silently
    /// behind one UAC prompt, and wait for the command line to appear.
    /// </summary>
    public static async Task<(bool Ok, string Message)> EnsureEngineAsync(
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (FindCli() != null)
        {
            return (true, "Tunnel is already installed.");
        }

        try
        {
            Directory.CreateDirectory(Folder);

            progress?.Report("Getting the tunnel ready...");
            string version = await ResolveInstallerVersionAsync(ct);
            string url = $"{DownloadApi}?product=wiresock-secure-connect&platform=windows_x64&version={version}";

            progress?.Report($"Downloading the tunnel ({version})...");
            await DownloadInstallerAsync(url, ct);

            progress?.Report("Installing the tunnel. Accept the Windows prompt to continue.");
            (bool installed, string message) = await RunInstallerAsync(ct);
            if (!installed)
            {
                return (false, message);
            }

            progress?.Report("Waiting for the tunnel service...");
            for (int attempt = 0; attempt < 30 && FindCli() == null; attempt++)
            {
                await Task.Delay(1000, ct);
            }

            return FindCli() != null
                ? (true, "Tunnel installed.")
                : (false, "The tunnel installed, but its command line did not appear. Restart Krypt, then turn the bypass on again.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (false, "Krypt could not set up the tunnel: " + ex.Message);
        }
    }

    private static async Task<string> ResolveInstallerVersionAsync(CancellationToken ct)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Krypt");
            string page = await http.GetStringAsync(InstallerPageUrl, ct);
            Match match = Regex.Match(page, @"platform=windows_x64&amp;version=([0-9]+(?:\.[0-9]+){1,3})");
            if (match.Success)
            {
                return match.Groups[1].Value;
            }
        }
        catch
        {
            // Offline, or the page markup changed. The pinned version still works.
        }

        return FallbackVersion;
    }

    private static async Task DownloadInstallerAsync(string url, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Krypt");
        using HttpResponseMessage response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        string temp = InstallerFile + ".part";
        await using (Stream source = await response.Content.ReadAsStreamAsync(ct))
        await using (FileStream target = File.Create(temp))
        {
            await source.CopyToAsync(target, ct);
        }

        if (new FileInfo(temp).Length < 5_000_000 || !LooksLikeExe(temp))
        {
            File.Delete(temp);
            throw new InvalidOperationException("the download did not look like the Windows installer");
        }

        File.Move(temp, InstallerFile, overwrite: true);
    }

    private static bool LooksLikeExe(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return stream.ReadByte() == 'M' && stream.ReadByte() == 'Z';
    }

    private static async Task<(bool Ok, string Message)> RunInstallerAsync(CancellationToken ct)
    {
        var psi = new ProcessStartInfo(InstallerFile)
        {
            UseShellExecute = true,
            Verb = "runas",
            Arguments = "/quiet /norestart",
        };

        Process process;
        try
        {
            process = Process.Start(psi)
                ?? throw new InvalidOperationException("the installer would not start");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return (false, "Windows permission was declined, so the tunnel was not installed.");
        }

        using (process)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(15));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return (false, "The tunnel installer took too long. Try again, or install WireSock Secure Connect from wiresock.net.");
            }

            return process.ExitCode == 0 || FindCli() != null
                ? (true, "Installed.")
                : (false, $"The tunnel installer stopped with code {process.ExitCode}. Try again, or install WireSock Secure Connect from wiresock.net.");
        }
    }

    public static bool LooksValid(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        try
        {
            NormalizeConfig(raw);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Validates the pasted config and rewrites it for bypass use: MTU 1380
    /// (smaller values drop game packets on these tunnels), full-tunnel
    /// AllowedIPs when the config left them out, and the Roblox-only
    /// AllowedApps split-tunnel rule appended to the peer.
    /// </summary>
    /// <summary>
    /// Registers a free Cloudflare WARP device and returns a WireGuard config for it.
    /// WARP is a full WireGuard endpoint without the UDP port filtering that free
    /// VPNBook servers have, so Roblox game traffic (high UDP ports) gets through.
    /// </summary>
    public static async Task<string> CreateWarpConfigAsync(CancellationToken ct = default)
    {
        (string privateKey, string publicKey) = NewWireGuardKey();

        var request = new HttpRequestMessage(HttpMethod.Post, WarpApi);
        request.Headers.TryAddWithoutValidation("User-Agent", "1.1.1.1/6.38.9-5641 (Android 16.0.0)");
        request.Headers.TryAddWithoutValidation("CF-Client-Version", "a-6.38.9-5641");

        string body = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["key"] = publicKey,
            ["locale"] = "en_US",
            ["model"] = "PC",
            ["tos"] = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"),
            ["serial_number"] = "",
            ["os_version"] = "16.0.0",
            ["key_type"] = "curve25519",
            ["tunnel_type"] = "wireguard",
            ["fcm_token"] = "",
            ["install_id"] = "",
        });
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await WarpHttp.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"The tunnel service answered {(int)response.StatusCode}. Try again in a minute.");
        }

        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        JsonElement config = doc.RootElement.GetProperty("config");
        JsonElement addresses = config.GetProperty("interface").GetProperty("addresses");
        JsonElement peer = config.GetProperty("peers")[0];

        string? v4 = addresses.TryGetProperty("v4", out JsonElement v4El) ? v4El.GetString() : null;
        string? v6 = addresses.TryGetProperty("v6", out JsonElement v6El) ? v6El.GetString() : null;
        string peerKey = peer.GetProperty("public_key").GetString() ?? "";
        string endpoint = "engage.cloudflareclient.com:2408";
        if (peer.TryGetProperty("endpoint", out JsonElement endpointEl) &&
            endpointEl.TryGetProperty("host", out JsonElement hostEl) &&
            !string.IsNullOrWhiteSpace(hostEl.GetString()))
        {
            endpoint = hostEl.GetString()!;
        }

        string address = string.Join(", ", new[] { v4, v6 }
            .Where(a => !string.IsNullOrWhiteSpace(a))
            .Select(a => a!.Contains(':') ? a + "/128" : a + "/32"));
        if (string.IsNullOrWhiteSpace(address) || string.IsNullOrWhiteSpace(peerKey))
        {
            throw new InvalidOperationException("The tunnel service sent an incomplete config.");
        }

        return "[Interface]\n" +
               $"PrivateKey = {privateKey}\n" +
               $"Address = {address}\n" +
               "DNS = 1.1.1.1, 1.0.0.1\n" +
               "MTU = 1280\n" +
               "\n" +
               "[Peer]\n" +
               $"PublicKey = {peerKey}\n" +
               "AllowedIPs = 0.0.0.0/0, ::/0\n" +
               $"Endpoint = {endpoint}\n";
    }

    private static (string PrivateKey, string PublicKey) NewWireGuardKey()
    {
        byte[] priv = RandomNumberGenerator.GetBytes(32);
        priv[0] &= 248;
        priv[31] = (byte)((priv[31] & 127) | 64);

        byte[] pub = Curve25519(priv);
        return (Convert.ToBase64String(priv), Convert.ToBase64String(pub));
    }

    private static byte[] Curve25519(byte[] scalar)
    {
        BigInteger x1 = 9;
        BigInteger x2 = 1;
        BigInteger z2 = 0;
        BigInteger x3 = 9;
        BigInteger z3 = 1;
        int swap = 0;

        for (int t = 254; t >= 0; t--)
        {
            int bit = (scalar[t >> 3] >> (t & 7)) & 1;
            swap ^= bit;
            if (swap != 0)
            {
                (x2, x3) = (x3, x2);
                (z2, z3) = (z3, z2);
            }

            swap = bit;

            BigInteger a = FAdd(x2, z2);
            BigInteger aa = FMul(a, a);
            BigInteger b = FSub(x2, z2);
            BigInteger bb = FMul(b, b);
            BigInteger e = FSub(aa, bb);
            BigInteger c = FAdd(x3, z3);
            BigInteger d = FSub(x3, z3);
            BigInteger da = FMul(d, a);
            BigInteger cb = FMul(c, b);

            BigInteger sum = FAdd(da, cb);
            BigInteger diff = FSub(da, cb);
            x3 = FMul(sum, sum);
            z3 = FMul(x1, FMul(diff, diff));
            x2 = FMul(aa, bb);
            z2 = FMul(e, FAdd(aa, FMul(121665, e)));
        }

        if (swap != 0)
        {
            (x2, x3) = (x3, x2);
            (z2, z3) = (z3, z2);
        }

        BigInteger result = FMul(x2, BigInteger.ModPow(z2, CurveP - 2, CurveP));
        byte[] bytes = result.ToByteArray(isUnsigned: true, isBigEndian: false);
        byte[] output = new byte[32];
        Array.Copy(bytes, output, Math.Min(bytes.Length, 32));
        return output;
    }

    private static BigInteger FAdd(BigInteger a, BigInteger b) => (a + b) % CurveP;

    private static BigInteger FSub(BigInteger a, BigInteger b) => (a - b + CurveP) % CurveP;

    private static BigInteger FMul(BigInteger a, BigInteger b) => (a * b) % CurveP;

    public static string NormalizeConfig(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new ArgumentException("Paste a WireGuard config first.");
        }

        string text = raw.Trim().Replace("\r\n", "\n").Replace('\r', '\n');
        if (!Regex.IsMatch(text, @"(?im)^\s*\[\s*Interface\s*\]\s*$") ||
            !Regex.IsMatch(text, @"(?im)^\s*\[\s*Peer\s*\]\s*$"))
        {
            throw new ArgumentException("That does not look like a WireGuard config. It needs [Interface] and [Peer] sections.");
        }

        foreach (string key in new[] { "PrivateKey", "PublicKey", "Endpoint" })
        {
            if (!Regex.IsMatch(text, $@"(?im)^\s*{key}\s*=\s*\S+"))
            {
                throw new ArgumentException($"The config is missing {key}. Paste the whole downloaded config.");
            }
        }

        Match endpoint = Regex.Match(text, @"(?im)^\s*Endpoint\s*=\s*(\S+)");
        string endpointValue = endpoint.Groups[1].Value.Trim();
        int colon = endpointValue.LastIndexOf(':');
        if (colon <= 0 ||
            !int.TryParse(endpointValue.AsSpan(colon + 1), out int port) ||
            port < 1 || port > 65535)
        {
            throw new ArgumentException("The config Endpoint does not look like host:port.");
        }

        var lines = text.Split('\n')
            .Where(line => !Regex.IsMatch(line, @"^\s*#?\s*@?ws\s*:\s*AllowedApps\s*=", RegexOptions.IgnoreCase))
            .Where(line => !Regex.IsMatch(line, @"^\s*AllowedApps\s*=", RegexOptions.IgnoreCase))
            .ToList();

        bool inInterface = false;
        bool sawMtu = false;
        bool sawAllowedIps = false;
        int mtuInsertAt = -1;

        for (int i = 0; i < lines.Count; i++)
        {
            string line = lines[i];
            string trimmed = line.Trim();

            if (Regex.IsMatch(trimmed, @"^\[\s*Interface\s*\]$", RegexOptions.IgnoreCase))
            {
                inInterface = true;
                continue;
            }

            if (Regex.IsMatch(trimmed, @"^\[\s*Peer\s*\]$", RegexOptions.IgnoreCase))
            {
                inInterface = false;
                continue;
            }

            if (inInterface)
            {
                if (Regex.IsMatch(line, @"^\s*MTU\s*=", RegexOptions.IgnoreCase))
                {
                    sawMtu = true;
                    Match mtu = Regex.Match(line, @"^\s*MTU\s*=\s*(\d+)", RegexOptions.IgnoreCase);
                    if (!mtu.Success || !int.TryParse(mtu.Groups[1].Value, out int value) || value > 1380)
                    {
                        lines[i] = "MTU = 1380";
                    }
                }
                else if (mtuInsertAt < 0 && Regex.IsMatch(line, @"^\s*Address\s*=", RegexOptions.IgnoreCase))
                {
                    mtuInsertAt = i + 1;
                }
            }
            else if (Regex.IsMatch(line, @"^\s*AllowedIPs\s*=", RegexOptions.IgnoreCase))
            {
                sawAllowedIps = true;
            }
        }

        if (!sawMtu)
        {
            lines.Insert(mtuInsertAt >= 0 ? mtuInsertAt : 1, "MTU = 1380");
        }

        if (!sawAllowedIps)
        {
            lines.Add("AllowedIPs = 0.0.0.0/0, ::/0");
        }

        // Trim trailing blanks, then pin the split-tunnel rule to the peer.
        while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[^1]))
        {
            lines.RemoveAt(lines.Count - 1);
        }

        lines.Add($"#@ws:AllowedApps = Roblox, {RobloxFolder}");
        return string.Join("\r\n", lines) + "\r\n";
    }

    public static async Task<(bool Ok, string Message)> ApplyAsync(string rawConfig, CancellationToken ct = default)
    {
        string normalized;
        try
        {
            normalized = NormalizeConfig(rawConfig);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }

        string? cli = FindCli();
        if (cli == null)
        {
            return (false, "The tunnel is not installed yet. Turn the bypass off and on again so Krypt can set it up.");
        }

        try
        {
            Directory.CreateDirectory(Folder);
            await File.WriteAllTextAsync(ProfileFile, normalized, ct);

            await RunCliAsync(cli, "disconnect", TimeSpan.FromSeconds(15), ct);
            await RunCliAsync(cli, $"delete {ProfileName}", TimeSpan.FromSeconds(15), ct);

            (int importCode, string importOut) = await RunCliAsync(cli, $"import \"{ProfileFile}\"", TimeSpan.FromSeconds(20), ct);
            if (importCode != 0 || !importOut.Contains("imported", StringComparison.OrdinalIgnoreCase))
            {
                return (false, "WireSock would not import the config. Check the pasted config and try again.");
            }

            (int connectCode, string connectOut) = await RunCliAsync(
                cli, $"connect {ProfileName} -log-level warning -exit", TimeSpan.FromSeconds(30), ct);
            if (connectCode != 0 && !connectOut.Contains("Connection established", StringComparison.OrdinalIgnoreCase))
            {
                return (false, "WireSock could not connect with that config. Try another server on the config site and paste a fresh config.");
            }

            bool connected = false;
            for (int attempt = 0; attempt < 20 && !connected; attempt++)
            {
                await Task.Delay(500, ct);
                ( _, string status) = await RunCliAsync(cli, "status", TimeSpan.FromSeconds(15), ct);
                connected = status.Contains($"Connected to server using profile {ProfileName}", StringComparison.OrdinalIgnoreCase);
            }

            return connected
                ? (true, "Bypass connected. Only Roblox uses the tunnel.")
                : (false, "WireSock did not stay connected. Try turning the bypass off and on again.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (false, "Bypass failed: " + ex.Message);
        }
    }

    public static async Task<(bool Ok, string Message)> DisableAsync(CancellationToken ct = default)
    {
        string? cli = FindCli();
        if (cli == null)
        {
            return (true, "Bypass off. WireSock was not found, so there was nothing to disconnect.");
        }

        try
        {
            await RunCliAsync(cli, "disconnect", TimeSpan.FromSeconds(15), ct);
            await RunCliAsync(cli, $"delete {ProfileName}", TimeSpan.FromSeconds(15), ct);
            return (true, "Bypass off. Roblox is back on your normal connection.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (false, "Bypass is off in Krypt, but WireSock could not be told to disconnect: " + ex.Message);
        }
    }

    private static async Task<(int Code, string Output)> RunCliAsync(
        string cli, string arguments, TimeSpan timeout, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(cli, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        using Process process = Process.Start(psi)
            ?? throw new InvalidOperationException("Could not start the WireSock CLI.");

        Task<string> stdout = process.StandardOutput.ReadToEndAsync(ct);
        Task<string> stderr = process.StandardError.ReadToEndAsync(ct);

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(linked.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
            }

            throw new InvalidOperationException("WireSock took too long to answer.");
        }

        string combined = (await stdout).Trim();
        string err = (await stderr).Trim();
        if (!string.IsNullOrWhiteSpace(err))
        {
            combined = string.IsNullOrWhiteSpace(combined) ? err : combined + Environment.NewLine + err;
        }

        return (process.ExitCode, combined);
    }
}
