using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace KryptLauncherApp;

public sealed partial class MainWindow : Window
{
    private const string DefaultSlug = "vortexedvortex/krypt";

    private const string Html = """
        <!DOCTYPE html>
        <html>
        <head>
        <meta charset="utf-8">
        <style>
          * { box-sizing: border-box; }
          body { margin: 0; font-family: 'Segoe UI', sans-serif; background: #ffffff; color: #111111; display: flex; height: 100vh; }
          .left { flex: 1; padding: 22px 24px; display: flex; flex-direction: column; }
          h1 { font-size: 22px; margin: 0 0 4px 0; font-weight: 600; }
          .meta { font-size: 12px; color: #666666; line-height: 1.5; }
          .status { font-size: 13px; margin-top: auto; }
          .speed { font-size: 13px; color: #444444; margin-top: 4px; min-height: 17px; }
          .bar { height: 4px; background: #e6e6e6; margin-top: 14px; }
          .barfill { height: 100%; background: #111111; width: 0%; }
          .right { width: 238px; background: #f4f4f5; padding: 18px; display: flex; flex-direction: column; gap: 12px; }
          .matrix { display: grid; grid-template-columns: repeat(14, 1fr); gap: 3px; flex: 1; }
          .cell { background: #d9d9de; }
          .cell.on { background: #111111; }
          .pct { color: #111111; font-size: 18px; font-weight: 600; text-align: center; }
        </style>
        </head>
        <body>
          <div class="left">
            <h1>Krypt</h1>
            <div class="meta" id="cur">Current version -</div>
            <div class="meta" id="lat"></div>
            <div class="status" id="status">Checking for updates...</div>
            <div class="speed" id="speed"></div>
            <div class="bar"><div class="barfill" id="barfill"></div></div>
          </div>
          <div class="right">
            <div class="matrix" id="matrix"></div>
            <div class="pct" id="pct">0%</div>
          </div>
          <script>
            const cells = [];
            const matrix = document.getElementById('matrix');
            for (let i = 0; i < 168; i++) {
              const d = document.createElement('div');
              d.className = 'cell';
              matrix.appendChild(d);
              cells.push(d);
            }
            window.setProgress = (f) => {
              const n = Math.round(f * cells.length);
              for (let i = 0; i < cells.length; i++) {
                cells[i].className = i < n ? 'cell on' : 'cell';
              }
              document.getElementById('barfill').style.width = (f * 100) + '%';
              document.getElementById('pct').textContent = Math.round(f * 100) + '%';
            };
            window.setStatus = (t) => { document.getElementById('status').textContent = t; };
            window.setSpeed = (t) => { document.getElementById('speed').textContent = t; };
            window.setVersions = (c, l) => {
              document.getElementById('cur').textContent = 'Current version ' + c;
              document.getElementById('lat').textContent = l || '';
            };
          </script>
        </body>
        </html>
        """;

    private readonly bool _skipUpdate;
    private bool _ran;

    public MainWindow(bool skipUpdate)
    {
        _skipUpdate = skipUpdate;
        InitializeComponent();
        Title = "Krypt";
        PlaceWindow();
        Activated += async (_, _) =>
        {
            if (_ran)
            {
                return;
            }

            _ran = true;
            await Browser.EnsureCoreWebView2Async();
            Browser.CoreWebView2.Settings.IsWebMessageEnabled = false;
            Browser.NavigateToString(Html);
            await Task.Delay(350);
            await RunAsync();
        };
    }

    private void PlaceWindow()
    {
        IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        WindowId id = Win32Interop.GetWindowIdFromWindow(hwnd);
        AppWindow window = AppWindow.GetFromWindowId(id);

        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (File.Exists(iconPath))
        {
            window.SetIcon(iconPath);
        }

        window.Resize(new SizeInt32(640, 360));

        DisplayArea area = DisplayArea.GetFromWindowId(id, DisplayAreaFallback.Primary);
        RectInt32 work = area.WorkArea;
        window.Move(new PointInt32(
            work.X + (work.Width - 640) / 2,
            work.Y + (work.Height - 360) / 2));

        if (window.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }
    }

    private async Task RunAsync()
    {
        string appDir = AppContext.BaseDirectory;
        string appExe = Path.Combine(appDir, "Krypt.exe");

        try
        {
            Version current = GetAppVersion(appExe);
            await JsVersions(GetDisplayVersion(appExe, current), "");

            if (!_skipUpdate)
            {
                string? slug = ReadSlug();
                if (slug != null)
                {
                    await JsStatus("Checking for updates...");
                    UpdateInfo? update = await CheckAsync(slug, current);
                    if (update != null)
                    {
                        await JsVersions(current.ToString(3), $"New version {update.Latest} found");
                        await DownloadAndInstallAsync(update, appDir);
                        await JsStatus($"Updated to {update.Latest}. Opening Krypt...");
                        await JsVersions(update.Latest.ToString(3), "");
                        await JsProgress(1);
                    }
                    else
                    {
                        await JsStatus("You are up to date. Opening Krypt...");
                    }
                }
            }
        }
        catch
        {
            await JsStatus("Update check failed. Opening Krypt anyway...");
        }

        int holdMs = Environment.GetEnvironmentVariable("KRYPT_LAUNCHER_HOLD") == "1" ? 30000 : 600;
        await Task.Delay(holdMs);
        Launch(appExe);
        Close();
    }

    private Task JsStatus(string text) => Js("setStatus", text);
    private Task JsSpeed(string text) => Js("setSpeed", text);
    private Task JsProgress(double fraction) => Js("setProgress", fraction);
    private Task JsVersions(string current, string latest) => Js("setVersions", current, latest);

    private async Task Js(string function, params object[] args)
    {
        if (Browser.CoreWebView2 == null)
        {
            return;
        }

        string joined = string.Join(",", args.Select(a =>
            a is string s ? JsonSerializer.Serialize(s) : Convert.ToString(a, System.Globalization.CultureInfo.InvariantCulture)));
        await Browser.CoreWebView2.ExecuteScriptAsync($"window.{function}({joined})");
    }

    private static string GetDisplayVersion(string appExe, Version fallback)
    {
        string dllPath = Path.Combine(Path.GetDirectoryName(appExe) ?? "", "Krypt.dll");
        foreach (string path in new[] { dllPath, appExe })
        {
            if (!File.Exists(path))
            {
                continue;
            }

            string product = FileVersionInfo.GetVersionInfo(path).ProductVersion ?? "";
            string clean = product.Split('+')[0].Trim();
            if (clean.Length > 0)
            {
                return clean;
            }
        }

        return fallback.ToString(3);
    }

    private static Version GetAppVersion(string appExe)
    {
        string dllPath = Path.Combine(Path.GetDirectoryName(appExe) ?? "", "Krypt.dll");
        foreach (string path in new[] { dllPath, appExe })
        {
            if (!File.Exists(path))
            {
                continue;
            }

            FileVersionInfo info = FileVersionInfo.GetVersionInfo(path);
            foreach (string raw in new[] { info.FileVersion ?? "", info.ProductVersion ?? "" })
            {
                string cleaned = raw.Split('+', '-')[0].Trim();
                if (Version.TryParse(cleaned, out Version? parsed))
                {
                    return parsed;
                }
            }
        }

        return new Version(0, 0, 0);
    }

    private static string? ReadSlug()
    {
        try
        {
            string settingsPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "KryptLauncher", "settings.json");
            if (File.Exists(settingsPath))
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(settingsPath));
                JsonElement root = doc.RootElement;

                if (root.TryGetProperty("CheckUpdates", out JsonElement check) &&
                    check.ValueKind == JsonValueKind.False)
                {
                    return null;
                }

                if (root.TryGetProperty("UpdateRepo", out JsonElement repo))
                {
                    string? slug = repo.GetString();
                    if (!string.IsNullOrWhiteSpace(slug) &&
                        slug.Contains('/') &&
                        !slug.Contains("your-username", StringComparison.OrdinalIgnoreCase))
                    {
                        return slug.Trim();
                    }
                }
            }
        }
        catch
        {
        }

        return DefaultSlug;
    }

    private sealed record UpdateInfo(Version Latest, string Tag, string ZipUrl);

    private static Version? ParseTagVersion(string tag)
    {
        string trimmed = tag.Trim().TrimStart('v', 'V');
        int end = 0;
        while (end < trimmed.Length && (char.IsDigit(trimmed[end]) || trimmed[end] == '.'))
        {
            end++;
        }

        return Version.TryParse(trimmed[..end], out Version? parsed) ? parsed : null;
    }

    private static async Task<UpdateInfo?> CheckAsync(string slug, Version current)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Krypt-Launcher");

            using var response = await http.GetAsync($"https://github.com/{slug}/releases/latest");
            string finalUrl = response.RequestMessage?.RequestUri?.ToString() ?? "";
            string tag = finalUrl.Split('/').LastOrDefault() ?? "";
            Version? latest = ParseTagVersion(tag);
            if (latest != null && latest > current)
            {
                return new UpdateInfo(latest, tag, $"https://github.com/{slug}/releases/download/{tag}/Krypt-{tag}.zip");
            }

            if (latest != null)
            {
                return null;
            }
        }
        catch
        {
        }

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Krypt-Launcher");
            http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/vnd.github+json");

            string json = await http.GetStringAsync($"https://api.github.com/repos/{slug}/releases/latest");
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out JsonElement tagEl) ? tagEl.GetString() ?? "" : "";
            Version? latest = ParseTagVersion(tag);
            if (latest == null || latest <= current)
            {
                return null;
            }

            if (root.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement asset in assets.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? "" : "";
                    if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        string? url = asset.TryGetProperty("browser_download_url", out JsonElement u)
                            ? u.GetString()
                            : null;
                        if (!string.IsNullOrEmpty(url))
                        {
                            return new UpdateInfo(latest, tag, url);
                        }
                    }
                }
            }
        }
        catch
        {
        }

        return null;
    }

    private async Task DownloadAndInstallAsync(UpdateInfo update, string appDir)
    {
        await JsStatus($"Downloading Krypt {update.Latest}...");

        string zipPath = Path.Combine(Path.GetTempPath(), $"Krypt-update-{Guid.NewGuid():N}.zip");
        string stage = Path.Combine(Path.GetTempPath(), $"Krypt-stage-{Guid.NewGuid():N}");

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Krypt-Launcher");

            using var response = await http.GetAsync(update.ZipUrl, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            long total = response.Content.Headers.ContentLength ?? 0;
            long done = 0;
            long started = Stopwatch.GetTimestamp();
            long lastReport = 0;

            await using Stream source = await response.Content.ReadAsStreamAsync();
            await using var dest = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, useAsync: true);

            byte[] buffer = new byte[128 * 1024];
            int read;
            while ((read = await source.ReadAsync(buffer)) > 0)
            {
                await dest.WriteAsync(buffer.AsMemory(0, read));
                done += read;

                long now = Stopwatch.GetTimestamp();
                if (total > 0 && now - lastReport >= Stopwatch.Frequency / 10)
                {
                    lastReport = now;
                    double fraction = (double)done / total;
                    await JsProgress(fraction);
                    double seconds = Stopwatch.GetElapsedTime(started).TotalSeconds;
                    double speed = seconds > 0.25 ? done / seconds : 0;
                    await JsStatus($"Downloading Krypt {update.Latest}");
                    await JsSpeed(FormatSpeed(speed));
                }
            }

            await JsStatus("Installing update...");
            Directory.CreateDirectory(stage);
            ZipFile.ExtractToDirectory(zipPath, stage);

            foreach (string file in Directory.EnumerateFiles(stage, "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(stage, file);
                if (string.Equals(relative, "KryptLauncher.exe", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string target = Path.Combine(appDir, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, overwrite: true);
            }
        }
        finally
        {
            TryDeleteFile(zipPath);
            TryDeleteDir(stage);
        }
    }

    private static string FormatSpeed(double bytesPerSecond) =>
        bytesPerSecond >= 1024 * 1024
            ? $"{bytesPerSecond / 1048576.0:0.#} MB/s"
            : $"{bytesPerSecond / 1024.0:0} KB/s";

    private static void Launch(string appExe)
    {
        EnsureDesktopShortcut();
        if (!File.Exists(appExe))
        {
            return;
        }

        Process.Start(new ProcessStartInfo(appExe)
        {
            WorkingDirectory = Path.GetDirectoryName(appExe)!,
            UseShellExecute = true,
        });
    }

    private static void EnsureDesktopShortcut()
    {
        try
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string linkPath = Path.Combine(desktop, "Krypt.lnk");
            if (File.Exists(linkPath))
            {
                return;
            }

            Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
            {
                return;
            }

            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic shortcut = shell.CreateShortcut(linkPath);
            shortcut.TargetPath = Path.Combine(AppContext.BaseDirectory, "KryptLauncher.exe");
            shortcut.WorkingDirectory = AppContext.BaseDirectory;
            shortcut.Description = "Krypt";
            shortcut.Save();
        }
        catch
        {
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }

    private static void TryDeleteDir(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
        }
    }
}
