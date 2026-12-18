using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.UI;

namespace KryptLauncherApp;

public sealed partial class MainWindow : Window
{
    private const string DefaultSlug = "vortexedvortex/krypt";

    
    private const int BaseWidth = 440;
    private const int BaseHeight = 184;

    private readonly bool _skipUpdate;
    private AppWindow? _appWindow;
    private bool _ran;

    public MainWindow(bool skipUpdate)
    {
        _skipUpdate = skipUpdate;
        InitializeComponent();

        Title = "Krypt";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);

        ApplyBackdrop();
        PlaceWindow();
        LoadLogo();

        Root.ActualThemeChanged += (_, _) => ApplyTitleBarColors();
        Root.Loaded += (_, _) => ApplyTitleBarColors();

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

    private void ApplyBackdrop()
    {
        if (MicaController.IsSupported())
        {
            SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt };
            Root.Background = new SolidColorBrush(Colors.Transparent);
        }
    }

    private void LoadLogo()
    {
        string logo = Path.Combine(AppContext.BaseDirectory, "Assets", "app.png");
        if (File.Exists(logo))
        {
            TitleLogo.Source = new BitmapImage(new Uri(logo));
        }
    }

    private void ApplyTitleBarColors()
    {
        if (_appWindow == null || !AppWindowTitleBar.IsCustomizationSupported())
        {
            return;
        }

        AppWindowTitleBar bar = _appWindow.TitleBar;
        bool light = Root.ActualTheme == ElementTheme.Light;
        Color foreground = light
            ? Color.FromArgb(255, 26, 26, 26)
            : Color.FromArgb(255, 255, 255, 255);
        Color dim = light
            ? Color.FromArgb(255, 110, 110, 110)
            : Color.FromArgb(255, 160, 160, 160);

        bar.ButtonBackgroundColor = Colors.Transparent;
        bar.ButtonInactiveBackgroundColor = Colors.Transparent;
        bar.ButtonHoverBackgroundColor = light
            ? Color.FromArgb(20, 0, 0, 0)
            : Color.FromArgb(32, 255, 255, 255);
        bar.ButtonPressedBackgroundColor = light
            ? Color.FromArgb(32, 0, 0, 0)
            : Color.FromArgb(48, 255, 255, 255);
        bar.ButtonForegroundColor = foreground;
        bar.ButtonHoverForegroundColor = foreground;
        bar.ButtonPressedForegroundColor = foreground;
        bar.ButtonInactiveForegroundColor = dim;
        bar.BackgroundColor = Colors.Transparent;
        bar.InactiveBackgroundColor = Colors.Transparent;
        bar.ForegroundColor = foreground;
        bar.InactiveForegroundColor = dim;
    }

    private void PlaceWindow()
    {
        IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        WindowId id = Win32Interop.GetWindowIdFromWindow(hwnd);
        AppWindow window = AppWindow.GetFromWindowId(id);
        _appWindow = window;

        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (File.Exists(iconPath))
        {
            window.SetIcon(iconPath);
        }

        double scale = GetDpiForWindow(hwnd) / 96.0;
        if (scale <= 0)
        {
            scale = 1;
        }

        int width = (int)Math.Round(BaseWidth * scale);
        int height = (int)Math.Round(BaseHeight * scale);
        window.Resize(new SizeInt32(width, height));

        DisplayArea area = DisplayArea.GetFromWindowId(id, DisplayAreaFallback.Primary);
        RectInt32 work = area.WorkArea;
        window.Move(new PointInt32(
            work.X + (work.Width - width) / 2,
            work.Y + (work.Height - height) / 2));

        if (window.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private void ShowState(string headline, string meta, double? fraction = null, bool indeterminate = false, bool showBar = true)
    {
        Headline.Text = headline;
        Meta.Text = meta;
        Bar.Visibility = showBar ? Visibility.Visible : Visibility.Collapsed;

        if (indeterminate)
        {
            Bar.IsIndeterminate = true;
        }
        else
        {
            Bar.IsIndeterminate = false;
            Bar.Value = Math.Clamp(fraction ?? 0, 0, 1) * 100;
        }
    }

    private void ShowDownloadProgress(string label, long done, long total, double bytesPerSecond)
    {
        Headline.Text = $"Downloading Krypt {label}";

        var parts = new List<string>();
        if (total > 0)
        {
            parts.Add($"{done / 1048576.0:0.0} / {total / 1048576.0:0.0} MB");
        }

        if (bytesPerSecond > 0)
        {
            parts.Add(FormatSpeed(bytesPerSecond));
        }

        long remaining = total - done;
        if (bytesPerSecond > 0 && remaining > 0)
        {
            parts.Add(FormatEta(remaining / bytesPerSecond));
        }

        Meta.Text = string.Join(" · ", parts);
    }

    private async Task RunAsync()
    {
        string appDir = AppContext.BaseDirectory;
        string appExe = Path.Combine(appDir, "Krypt.exe");

        TryDeleteFile(Path.Combine(appDir, "KryptLauncher.exe.old"));
        ApplyPendingSelf(appDir);

        Version current = new(0, 0, 0);
        string display = "0.0.0";
        bool installing = false;
        bool failed = false;
        bool handingOff = false;

        try
        {
            current = GetAppVersion(appExe);
            display = GetDisplayVersion(appExe, current);
            TitleVersion.Text = display;

            string? slug = _skipUpdate ? null : ReadSlug();
            if (slug != null)
            {
                ShowState("Checking for updates…", "", indeterminate: true);
                UpdateInfo? update = await CheckAsync(slug, current);
                if (update != null)
                {
                    installing = true;
                    await DownloadAndInstallAsync(update, appDir);
                    string installed = UpdateLabel(update);
                    ShowState($"Updated to {installed}", "", 1);
                    TitleVersion.Text = installed;
                    handingOff = true;
                }
                else
                {
                    ShowState("Up to date", "", 1);
                }
            }
            else
            {
                ShowState("Starting Krypt…", "", showBar: false);
            }
        }
        catch (Exception ex)
        {
            failed = installing;
            ShowState(
                installing ? "Update failed. Starting current Krypt…" : "Couldn't check for updates. Starting Krypt…",
                ex.Message.Trim(),
                showBar: false);
            TitleVersion.Text = display;
        }

        int holdMs = Environment.GetEnvironmentVariable("KRYPT_LAUNCHER_HOLD") == "1" ? 30000 : failed ? 3500 : handingOff ? 900 : 600;
        await Task.Delay(holdMs);

        if (!handingOff)
        {
            Launch(appExe);
        }

        Close();
    }

    private static string UpdateLabel(UpdateInfo update)
    {
        string label = update.Tag.TrimStart('v', 'V');
        return label.Length > 0 ? label : update.Latest.ToString(3);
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
        string label = UpdateLabel(update);
        ShowState($"Downloading Krypt {label}", "", indeterminate: true);

        string zipPath = Path.Combine(Path.GetTempPath(), $"Krypt-update-{Guid.NewGuid():N}.zip");
        string stage = Path.Combine(Path.GetTempPath(), $"Krypt-stage-{Guid.NewGuid():N}");

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Krypt-Launcher");

            using var response = await http.GetAsync(update.ZipUrl, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            long total = response.Content.Headers.ContentLength ?? 0;
            if (total > 0)
            {
                ShowState($"Downloading Krypt {label}", "0.0 / " + $"{total / 1048576.0:0.0} MB", 0);
            }

            long done = 0;
            long started = Stopwatch.GetTimestamp();
            long lastReport = 0;

            {
                await using Stream source = await response.Content.ReadAsStreamAsync();
                await using var dest = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, useAsync: true);

                byte[] buffer = new byte[128 * 1024];
                int read;
                while ((read = await source.ReadAsync(buffer)) > 0)
                {
                    await dest.WriteAsync(buffer.AsMemory(0, read));
                    done += read;

                    if (total <= 0)
                    {
                        continue;
                    }

                    long now = Stopwatch.GetTimestamp();
                    if (now - lastReport >= Stopwatch.Frequency / 10)
                    {
                        lastReport = now;
                        double seconds = Stopwatch.GetElapsedTime(started).TotalSeconds;
                        double speed = seconds > 0.25 ? done / seconds : 0;
                        Bar.IsIndeterminate = false;
                        Bar.Value = Math.Clamp((double)done / total, 0, 1) * 100;
                        ShowDownloadProgress(label, done, total, speed);
                    }
                }

                await dest.FlushAsync();
            }

            ShowState("Installing update…", "Unpacking files", indeterminate: true);
            Directory.CreateDirectory(stage);
            ZipFile.ExtractToDirectory(zipPath, stage);

            string baseFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "KryptLauncher");
            Directory.CreateDirectory(baseFolder);
            string scriptPath = Path.Combine(baseFolder, "apply-update.ps1");
            string target = Path.TrimEndingDirectorySeparator(appDir);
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
        finally
        {
            TryDeleteFile(zipPath);
        }
    }

    private static void ApplyPendingSelf(string appDir)
    {
        try
        {
            string pending = Path.Combine(appDir, "KryptLauncher.exe.new");
            if (!File.Exists(pending))
            {
                return;
            }

            string current = Path.Combine(appDir, "KryptLauncher.exe");
            string old = current + ".old";
            TryDeleteFile(old);
            if (File.Exists(current))
            {
                File.Move(current, old);
            }

            File.Move(pending, current);
        }
        catch
        {
        }
    }

    private static string FormatSpeed(double bytesPerSecond) =>
        bytesPerSecond >= 1024 * 1024
            ? $"{bytesPerSecond / 1048576.0:0.#} MB/s"
            : $"{bytesPerSecond / 1024.0:0} KB/s";

    private static string FormatEta(double seconds)
    {
        TimeSpan eta = TimeSpan.FromSeconds(Math.Max(1, seconds));
        if (eta.TotalHours >= 1)
        {
            return $"~{eta.TotalHours:0.#} hr left";
        }

        return eta.TotalSeconds >= 90
            ? $"~{Math.Round(eta.TotalMinutes)} min left"
            : $"~{Math.Max(1, (int)Math.Round(eta.TotalSeconds))}s left";
    }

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


}
