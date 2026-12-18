using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;

namespace Krypt.Services;

public sealed class UpdateInfo
{
    public required Version Latest { get; init; }
    public string Label { get; init; } = "";
    public required string ZipUrl { get; init; }
    public string ReleaseUrl { get; init; } = "";
}

public static class UpdateChecker
{
    public static string CurrentVersionText
    {
        get
        {
            try
            {
                string dll = Path.Combine(AppContext.BaseDirectory, "Krypt.dll");
                if (File.Exists(dll))
                {
                    string product = FileVersionInfo.GetVersionInfo(dll).ProductVersion ?? "";
                    string clean = product.Split('+')[0].Trim();
                    if (clean.Length > 0)
                    {
                        return clean;
                    }
                }
            }
            catch
            {
            }

            return typeof(UpdateChecker).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        }
    }

    public static Version? ParseTagVersion(string tag)
    {
        string trimmed = tag.Trim().TrimStart('v', 'V');
        int end = 0;
        while (end < trimmed.Length && (char.IsDigit(trimmed[end]) || trimmed[end] == '.'))
        {
            end++;
        }

        if (!Version.TryParse(trimmed[..end], out Version? parsed))
        {
            return null;
        }

        
        if (end < trimmed.Length && char.IsLetter(trimmed[end]) && parsed.Revision < 0)
        {
            int revision = char.ToLowerInvariant(trimmed[end]) - 'a' + 1;
            int build = parsed.Build < 0 ? 0 : parsed.Build;
            return new Version(parsed.Major, parsed.Minor, build, revision);
        }

        return parsed;
    }

    private static string TagLabel(string tag)
    {
        string label = tag.Trim().TrimStart('v', 'V');
        return label.Length > 0 ? label : "";
    }

    public static bool SlugConfigured(string? slug) =>
        !string.IsNullOrWhiteSpace(slug) &&
        slug.Contains('/') &&
        !slug.Contains("your-username", StringComparison.OrdinalIgnoreCase) &&
        !slug.Any(char.IsWhiteSpace);

    public static async Task<UpdateInfo?> CheckAsync(string slug, CancellationToken ct = default)
    {
        if (!SlugConfigured(slug))
        {
            return null;
        }

        Version currentVersion = typeof(UpdateChecker).Assembly.GetName().Version ?? new Version(0, 0, 0);

        try
        {
            using var redirectHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            redirectHttp.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Krypt-Updater");
            using var redirectResponse = await redirectHttp.GetAsync(
                $"https://github.com/{slug.Trim()}/releases/latest", ct);
            string finalUrl = redirectResponse.RequestMessage?.RequestUri?.ToString() ?? "";
            string redirectTag = finalUrl.Split('/').LastOrDefault() ?? "";
            Version? redirected = ParseTagVersion(redirectTag);
            if (redirected != null)
            {
                if (redirected <= currentVersion)
                {
                    return null;
                }

                string redirectLabel = TagLabel(redirectTag);
                return new UpdateInfo
                {
                    Latest = redirected,
                    Label = redirectLabel.Length > 0 ? redirectLabel : redirected.ToString(3),
                    ZipUrl = $"https://github.com/{slug.Trim()}/releases/download/{redirectTag}/Krypt-{redirectTag}.zip",
                    ReleaseUrl = finalUrl,
                };
            }
        }
        catch
        {
        }

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Krypt-Updater");
        http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/vnd.github+json");

        string json = await http.GetStringAsync($"https://api.github.com/repos/{slug.Trim()}/releases/latest", ct);
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        string tag = root.TryGetProperty("tag_name", out JsonElement tagEl) ? tagEl.GetString() ?? "" : "";
        Version? latest = ParseTagVersion(tag);
        if (latest == null)
        {
            return null;
        }

        Version current = typeof(UpdateChecker).Assembly.GetName().Version ?? new Version(0, 0, 0);
        if (latest <= current)
        {
            return null;
        }

        string? zipUrl = null;
        if (root.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement asset in assets.EnumerateArray())
            {
                string name = asset.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? "" : "";
                if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    zipUrl = asset.TryGetProperty("browser_download_url", out JsonElement u)
                        ? u.GetString()
                        : null;
                    break;
                }
            }
        }

        if (string.IsNullOrEmpty(zipUrl))
        {
            return null;
        }

        string label = TagLabel(tag);
        return new UpdateInfo
        {
            Latest = latest,
            Label = label.Length > 0 ? label : latest.ToString(3),
            ZipUrl = zipUrl,
            ReleaseUrl = root.TryGetProperty("html_url", out JsonElement h) ? h.GetString() ?? "" : "",
        };
    }

    public static async Task<string> DownloadZipAsync(
        UpdateInfo update, IProgress<RddProgress>? progress, CancellationToken ct)
    {
        string folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "KryptLauncher", "updates");
        Directory.CreateDirectory(folder);
        string zipPath = Path.Combine(folder, "Krypt-update.zip");
        if (File.Exists(zipPath))
        {
            File.Delete(zipPath);
        }

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Krypt-Updater");

        using var response = await http.GetAsync(update.ZipUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        long total = response.Content.Headers.ContentLength ?? 0;
        long done = 0;
        long started = Stopwatch.GetTimestamp();
        long lastReport = 0;

        await using Stream source = await response.Content.ReadAsStreamAsync(ct);
        await using var dest = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, useAsync: true);

        byte[] buffer = new byte[128 * 1024];
        int read;
        while ((read = await source.ReadAsync(buffer, ct)) > 0)
        {
            await dest.WriteAsync(buffer.AsMemory(0, read), ct);
            done += read;

            long now = Stopwatch.GetTimestamp();
            if (now - lastReport >= Stopwatch.Frequency / 10)
            {
                lastReport = now;
                double seconds = Stopwatch.GetElapsedTime(started).TotalSeconds;
                progress?.Report(new RddProgress
                {
                    Phase = "download",
                    Package = "Krypt update",
                    BytesDone = done,
                    BytesTotal = total,
                    PackagesDone = 0,
                    PackagesTotal = 1,
                    BytesPerSecond = seconds > 0.25 ? done / seconds : 0,
                    Message = "Downloading Krypt update",
                });
            }
        }

        return zipPath;
    }

    public static void ApplyAndRestart(string zipPath)
    {
        string baseFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "KryptLauncher");
        string stage = Path.Combine(baseFolder, "update-stage");
        if (Directory.Exists(stage))
        {
            Directory.Delete(stage, recursive: true);
        }

        Directory.CreateDirectory(stage);
        ZipFile.ExtractToDirectory(zipPath, stage);
        try
        {
            File.Delete(zipPath);
        }
        catch
        {
        }

        string scriptPath = Path.Combine(baseFolder, "apply-update.ps1");
        string target = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        File.WriteAllText(scriptPath, """
            param([string]$Src, [string]$Dst, [int]$WaitPid)
            $log = Join-Path (Split-Path -Parent $PSCommandPath) 'apply-update.log'
            Remove-Item -LiteralPath $log -Force -ErrorAction SilentlyContinue
            try {
                $deadline = (Get-Date).AddSeconds(90)
                while ((Get-Date) -lt $deadline -and (Get-Process -Id $WaitPid -ErrorAction SilentlyContinue)) {
                    Start-Sleep -Milliseconds 250
                }
                while ((Get-Date) -lt $deadline -and (Get-Process -Name 'Krypt' -ErrorAction SilentlyContinue)) {
                    Start-Sleep -Milliseconds 250
                }
                Start-Sleep -Milliseconds 800
                $err = ''
                for ($try = 0; $try -lt 12; $try++) {
                    try {
                        Copy-Item -Path (Join-Path $Src '*') -Destination $Dst -Recurse -Force -ErrorAction Stop
                        $err = ''
                        break
                    } catch {
                        $err = $_.Exception.Message
                        Start-Sleep -Milliseconds 500
                    }
                }
                if ($err) { throw $err }
                Remove-Item -LiteralPath $Src -Recurse -Force -ErrorAction SilentlyContinue
                $exe = Join-Path $Dst 'KryptLauncher.exe'
                if (-not (Test-Path -LiteralPath $exe)) { $exe = Join-Path $Dst 'Krypt.exe' }
                Start-Process -FilePath $exe -WorkingDirectory $Dst
            } catch {
                "Update apply failed: " + $_.Exception.Message | Set-Content -LiteralPath $log
            }
            Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue
            """);

        Process.Start(new ProcessStartInfo("powershell.exe",
            $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\" -Src \"{stage}\" -Dst \"{target}\" -WaitPid {Environment.ProcessId}")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        });
    }
}
