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
            await RunAsync();
        };
    }

    private void PlaceWindow()
    {
        IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        WindowId id = Win32Interop.GetWindowIdFromWindow(hwnd);
        AppWindow window = AppWindow.GetFromWindowId(id);

        window.Resize(new SizeInt32(440, 196));

        DisplayArea area = DisplayArea.GetFromWindowId(id, DisplayAreaFallback.Primary);
        RectInt32 work = area.WorkArea;
        window.Move(new PointInt32(
            work.X + (work.Width - 440) / 2,
            work.Y + (work.Height - 196) / 2));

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
            VersionText.Text = $"Current version {current}";

            if (!_skipUpdate)
            {
                string? slug = ReadSlug();
                if (slug != null)
                {
                    StatusText.Text = "Checking for updates...";
                    UpdateInfo? update = await CheckAsync(slug, current);
                    if (update != null)
                    {
                        await DownloadAndInstallAsync(update, appDir);
                        StatusText.Text = $"Updated to {update.Latest}. Opening Krypt...";
                        VersionText.Text = $"Current version {update.Latest}";
                    }
                    else
                    {
                        StatusText.Text = "You are up to date. Opening Krypt...";
                    }
                }
            }
        }
        catch
        {
            StatusText.Text = "Update check failed. Opening Krypt anyway...";
        }

        await Task.Delay(600);
        Launch(appExe);
        Close();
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

    private static string? ReadSlug(double dummy = 0)
    {
        _ = dummy;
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

    private sealed record UpdateInfo(Version Latest, string ZipUrl);

    private static async Task<UpdateInfo?> CheckAsync(string slug, Version current)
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
                        return new UpdateInfo(latest, url);
                    }
                }
            }
        }

        return null;
    }

    private async Task DownloadAndInstallAsync(UpdateInfo update, string appDir)
    {
        StatusText.Text = $"Downloading Krypt {update.Latest}...";
        VersionText.Text = $"New version {update.Latest} found";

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
                    Progress.Value = Math.Clamp(done * 100 / total, 0, 100);
                    double seconds = Stopwatch.GetElapsedTime(started).TotalSeconds;
                    double speed = seconds > 0.25 ? done / seconds : 0;
                    StatusText.Text = $"Downloading Krypt {update.Latest}, {FormatSpeed(speed)}";
                }
            }

            StatusText.Text = "Installing update...";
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

        try
        {
            Process.Start(new ProcessStartInfo(appExe)
            {
                WorkingDirectory = Path.GetDirectoryName(appExe)!,
                UseShellExecute = true,
            });
        }
        catch
        {
        }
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
