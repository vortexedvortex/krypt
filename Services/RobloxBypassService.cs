using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Krypt.Services;

/// <summary>
/// Experimental bypass for restricted countries. Takes the WireGuard config the
/// user pastes in Settings, forces it into a Roblox-only WireSock profile
/// (split tunnel by app, so the rest of the PC stays on the normal connection),
/// and connects it through the WireSock CLI. Windows has no built-in per-app
/// VPN, so WireSock is the engine; when it is missing Krypt downloads the free
/// installer from wiresock.net and sets it up itself.
/// </summary>
public static class RobloxBypassService
{
    public const string ProfileName = "krypt-bypass";
    public const string ConfigSiteUrl = "https://www.vpnbook.com/freevpn/wireguard-vpn";
    public const string InstallerPageUrl = "https://wiresock.net/wiresock-secure-connect/download";

    private const string DownloadApi = "https://wiresock.net/_api/download-release.php";
    private const string FallbackVersion = "3.8.2.1";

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
                    lines[i] = "MTU = 1380";
                    sawMtu = true;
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

            await Task.Delay(750, ct);
            ( _, string status) = await RunCliAsync(cli, "status", TimeSpan.FromSeconds(15), ct);
            bool connected = status.Contains($"Connected to server using profile {ProfileName}", StringComparison.OrdinalIgnoreCase);
            return connected
                ? (true, "Bypass connected. Only Roblox uses the tunnel.")
                : (false, "WireSock did not stay connected. Try another server on the config site and paste a fresh config.");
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
