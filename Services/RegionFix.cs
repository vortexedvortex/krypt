using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;

namespace Krypt.Services;

public static class RegionFix
{
    private static readonly string[] Domains =
    {
        "www.roblox.com",
        "gamejoin.roblox.com",
        "assetdelivery.roblox.com",
        "chat.roblox.com",
        "presence.roblox.com",
        "api.roblox.com",
        "clientsettings.roblox.com",
        "clientsettingscdn.roblox.com",
        "setup.rbxcdn.com",
        "setup-ak.rbxcdn.com",
        "economy.roblox.com",
        "thumbnails.roblox.com",
        "apis.roblox.com",
        "users.roblox.com",
        "locale.roblox.com",
        "catalog.roblox.com",
        "friends.roblox.com",
        "groups.roblox.com",
        "inventory.roblox.com",
        "notifications.roblox.com",
        "auth.roblox.com",
        "clientsettingsws.roblox.com",
    };

    private const string Marker = "# krypt-region-fix";

    private static string HostsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        "System32", "drivers", "etc", "hosts");

    private static string AppFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "KryptLauncher");

    public static bool IsActive()
    {
        try
        {
            return File.Exists(HostsPath) &&
                   File.ReadAllText(HostsPath).Contains(Marker, StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    public static async Task<int> ResolveCountAsync(CancellationToken ct = default)
    {
        Dictionary<string, string> resolved = await ResolveAllAsync(ct);
        return resolved.Count;
    }

    public static async Task<int> ApplyAsync(CancellationToken ct = default)
    {
        Dictionary<string, string> resolved = await ResolveAllAsync(ct);
        if (resolved.Count == 0)
        {
            throw new InvalidOperationException("Could not resolve any Roblox addresses. Check your internet connection and try again.");
        }

        Directory.CreateDirectory(AppFolder);
        string linesPath = Path.Combine(AppFolder, "region-fix-lines.txt");
        var lines = resolved.Select(pair => $"{pair.Value} {pair.Key} {Marker}");
        await File.WriteAllLinesAsync(linesPath, lines, ct);

        await RunElevatedScriptAsync(remove: false, linesPath, ct);
        return resolved.Count;
    }

    public static async Task RemoveAsync(CancellationToken ct = default)
    {
        string linesPath = Path.Combine(AppFolder, "region-fix-lines.txt");
        await RunElevatedScriptAsync(remove: true, linesPath, ct);
        try
        {
            if (File.Exists(linesPath))
            {
                File.Delete(linesPath);
            }
        }
        catch
        {
        }
    }

    private static async Task RunElevatedScriptAsync(bool remove, string linesPath, CancellationToken ct)
    {
        Directory.CreateDirectory(AppFolder);
        string scriptPath = Path.Combine(AppFolder, "region-fix.ps1");
        string script = remove
            ? """
              $hosts = Join-Path $env:WINDIR 'System32\drivers\etc\hosts'
              Copy-Item -LiteralPath $hosts -Destination "$hosts.krypt.bak" -Force
              $kept = Get-Content -LiteralPath $hosts | Where-Object { $_ -notmatch '# krypt-region-fix' }
              Set-Content -LiteralPath $hosts -Value $kept -Encoding ASCII
              ipconfig /flushdns | Out-Null
              """
            : """
              param([string]$LinesPath)
              $hosts = Join-Path $env:WINDIR 'System32\drivers\etc\hosts'
              Copy-Item -LiteralPath $hosts -Destination "$hosts.krypt.bak" -Force
              $kept = Get-Content -LiteralPath $hosts | Where-Object { $_ -notmatch '# krypt-region-fix' }
              $added = Get-Content -LiteralPath $LinesPath
              Set-Content -LiteralPath $hosts -Value ($kept + $added) -Encoding ASCII
              ipconfig /flushdns | Out-Null
              """;
        await File.WriteAllTextAsync(scriptPath, script, ct);

        var psi = new ProcessStartInfo("powershell.exe",
            $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"" +
            (remove ? "" : $" -LinesPath \"{linesPath}\""))
        {
            UseShellExecute = true,
            Verb = "runas",
        };

        using Process process = Process.Start(psi)
            ?? throw new InvalidOperationException("Could not start the administrator helper.");
        await process.WaitForExitAsync(ct);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException("The administrator helper did not finish. Nothing was changed.");
        }
    }

    private static async Task<Dictionary<string, string>> ResolveAllAsync(CancellationToken ct)
    {
        var resolved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (string domain in Domains)
        {
            string? ip = await ResolveOneAsync(domain, ct);
            if (!string.IsNullOrEmpty(ip))
            {
                resolved[domain] = ip;
            }
        }

        return resolved;
    }

    private static async Task<string?> ResolveOneAsync(string hostname, CancellationToken ct)
    {
        foreach (string url in new[]
        {
            $"https://dns.google/resolve?name={hostname}&type=A",
            $"https://cloudflare-dns.com/dns/query?name={hostname}&type=A",
            $"https://dns.quad9.net/dns-query?name={hostname}&type=A",
            $"https://dns.adguard-dns.com/resolve?name={hostname}&type=A",
        })
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/dns-json");
                string json = await http.GetStringAsync(url, ct);
                using JsonDocument doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("Answer", out JsonElement answers) &&
                    answers.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement answer in answers.EnumerateArray())
                    {
                        if (answer.TryGetProperty("type", out JsonElement type) && type.GetInt32() != 1)
                        {
                            continue;
                        }

                        string? data = answer.TryGetProperty("data", out JsonElement d) ? d.GetString() : null;
                        if (!string.IsNullOrEmpty(data) && data.Count(c => c == '.') == 3)
                        {
                            return data;
                        }
                    }
                }
            }
            catch
            {
            }
        }

        try
        {
            foreach (IPAddress address in await Dns.GetHostAddressesAsync(hostname, ct))
            {
                if (address.AddressFamily == AddressFamily.InterNetwork)
                {
                    return address.ToString();
                }
            }
        }
        catch
        {
        }

        return null;
    }
}
