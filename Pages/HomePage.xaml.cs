using Krypt.Controls;
using Krypt.Core;
using Krypt.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace Krypt.Pages;

public sealed partial class HomePage : Page
{
    private readonly DispatcherTimer _tick = new();
    private bool _sampling;
    private MediaPlayer? _heroPlayer;

    private static string CacheDir => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "KryptLauncher", "home-bg");

    public HomePage()
    {
        InitializeComponent();



        _ = ApplyHeroBackgroundAsync();

        _tick.Interval = TimeSpan.FromSeconds(1);
        _tick.Tick += async (_, _) => await Sample();

        Loaded += async (_, _) =>
        {
            await Sample();
            _tick.Start();
        };

        Unloaded += (_, _) =>
        {
            _tick.Stop();
            StopHeroVideo();
        };
    }

    private async Task Sample()
    {
        if (_sampling)
        {
            return;
        }

        _sampling = true;

        try
        {
            MachineStats stats = await Task.Run(() => AppState.Current.Perf.Sample());

            string clientsText = stats.Clients.Count == 1 ? "1 client" : $"{stats.Clients.Count} clients";
            HeroSub.Text = stats.Clients.Count == 0
                ? "No clients running"
                : $"{clientsText} running, {Size(stats.ClientMemory)} total";

            PerfValue.Text = $"{stats.Cpu:0}% CPU";
            string gpu = stats.GpuAvailable
                ? $"{Math.Clamp(stats.Clients.Sum(c => c.Gpu), 0, 100):0}% GPU"
                : "GPU off";
            PerfSub.Text = stats.Clients.Count == 0
                ? "No clients running"
                : $"{clientsText}, {Size(stats.ClientMemory)}, {gpu}";

            StatClientsValue.Text = stats.Clients.Count.ToString();
            StatRamValue.Text = Size(stats.ClientMemory);
            StatSystemValue.Text = stats.SystemTotal <= 0
                ? "Unavailable"
                : $"{stats.SystemUsed / (double)(1L << 30):0.0} of {stats.SystemTotal / (double)(1L << 30):0.0} GB";

            RebuildBottomRows(stats);
            UpdateRealWidget();
        }
        catch (Exception ex)
        {
            AppState.Current.Report(ex.Message, true);
        }
        finally
        {
            _sampling = false;
        }
    }

    private void RebuildBottomRows(MachineStats stats)
    {
        BottomEmpty.Visibility = stats.Clients.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        BottomRows.Children.Clear();

        for (int i = 0; i < stats.Clients.Count; i++)
        {
            ClientStat client = stats.Clients[i];

            if (i > 0)
            {
                BottomRows.Children.Add(new Rectangle
                {
                    Style = (Style)Application.Current.Resources["RowDivider"],
                });
            }

            string gpuText = stats.GpuAvailable ? $"{client.Gpu:0}% GPU" : "GPU off";
            var body = new TextBlock
            {
                Text = $"{client.Cpu:0.0}% CPU, {gpuText}, {Size(client.Memory)}",
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            };

            BottomRows.Children.Add(new SettingsRow
            {
                Icon = "\uE71D",
                Title = "Roblox Player",
                Description = $"PID {client.Pid}",
                Body = body,
            });
        }
    }

    private static string Size(long bytes) => bytes >= 1L << 30
        ? $"{bytes / (double)(1L << 30):0.00} GB"
        : $"{bytes / (double)(1L << 20):N0} MB";

    private void UpdateRealWidget()
    {
        VersionCatalogData? catalog = VersionCatalog.Current;
        RbxVersionEntry? entry = catalog?.Versions.FirstOrDefault(e =>
                string.Equals(e.Hash, catalog.SupportedHash, StringComparison.OrdinalIgnoreCase))
            ?? catalog?.Versions.FirstOrDefault(e =>
                string.Equals(e.Hash, catalog.RealVersion, StringComparison.OrdinalIgnoreCase));

        if (entry == null)
        {
            RealTabValue.Text = string.IsNullOrEmpty(catalog?.SupportedHash) ? "Not loaded yet" : catalog.SupportedHash;
            RealTabBody.Text = "Open RDD to load versions.";
            return;
        }

        RealTabValue.Text = entry.Title;
        string bare = entry.Hash.Replace("version-", "", StringComparison.OrdinalIgnoreCase);
        bool installed = AppState.Current.Installs.Any(i =>
            string.Equals(i.Version.Trim(), bare, StringComparison.OrdinalIgnoreCase));

        var parts = new List<string>();
        if (!string.IsNullOrEmpty(entry.DateText))
        {
            parts.Add(entry.DateText.Replace(",", ""));
        }

        parts.Add(installed ? "Installed" : "Not installed");
        RealTabBody.Text = string.Join(", ", parts);
    }

    private void GoLaunch_Click(object sender, RoutedEventArgs e) => Go("launch");

    private void RealTab_Click(object sender, RoutedEventArgs e) => Go("rdd");

    private void PerfTab_Click(object sender, RoutedEventArgs e) => Go("performance");

    private static void Go(string tag)
    {
        if (App.Host is MainWindow window)
        {
            window.Navigate(tag, null);
        }
    }

    private async void ChooseFile_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker
        {
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.PicturesLibrary,
        };
        foreach (string ext in new[] { ".mp4", ".webm", ".mov", ".mkv", ".avi", ".wmv", ".m4v", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp" })
        {
            picker.FileTypeFilter.Add(ext);
        }

        if (App.Host != null)
        {
            WinRT.Interop.InitializeWithWindow.Initialize(
                picker, WinRT.Interop.WindowNative.GetWindowHandle(App.Host));
        }

        Windows.Storage.StorageFile? file = await picker.PickSingleFileAsync();
        if (file == null)
        {
            return;
        }

        Directory.CreateDirectory(CacheDir);
        foreach (string old in Directory.GetFiles(CacheDir, "custom.*"))
        {
            try
            {
                File.Delete(old);
            }
            catch
            {
            }
        }

        string destName = "custom" + file.FileType.ToLowerInvariant();
        string dest = System.IO.Path.Combine(CacheDir, destName);
        using (Stream input = await file.OpenStreamForReadAsync())
        using (var output = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, useAsync: true))
        {
            await input.CopyToAsync(output);
        }

        var settings = AppState.Current.Settings;
        settings.HomeBackgroundKind = "file";
        settings.HomeBackgroundFile = destName;
        AppState.Current.Save();

        await ApplyHeroBackgroundAsync();
    }

    private async void ResetBg_Click(object sender, RoutedEventArgs e)
    {
        var settings = AppState.Current.Settings;
        settings.HomeBackgroundKind = "";
        settings.HomeBackgroundFile = "";
        AppState.Current.Save();

        await ApplyHeroBackgroundAsync();
    }

    private async Task ApplyHeroBackgroundAsync()
    {
        var settings = AppState.Current.Settings;
        string fileName = settings.HomeBackgroundFile;
        string customPath = string.IsNullOrEmpty(fileName)
            ? ""
            : System.IO.Path.Combine(CacheDir, fileName);

        if (string.Equals(settings.HomeBackgroundKind, "file", StringComparison.OrdinalIgnoreCase) &&
            File.Exists(customPath))
        {
            if (IsVideoFile(customPath))
            {
                await PlayVideoAsync(customPath);
            }
            else
            {
                ShowImage(customPath);
            }

            BgStatus.Text = System.IO.Path.GetFileName(customPath);
            return;
        }

        string builtin = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "hero-bg.mp4");
        if (File.Exists(builtin))
        {
            await PlayVideoAsync(builtin);
            BgStatus.Text = "Built-in video";
        }
        else
        {
            ShowGradient();
            BgStatus.Text = "Built-in video missing";
        }
    }

    private async Task PlayVideoAsync(string path)
    {
        StopHeroVideo();

        try
        {
            Windows.Storage.StorageFile file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            _heroPlayer = new MediaPlayer
            {
                Source = MediaSource.CreateFromStorageFile(file),
                IsLoopingEnabled = true,
                IsMuted = true,
                AutoPlay = true,
            };
            HeroVideo.SetMediaPlayer(_heroPlayer);
            HeroVideo.Visibility = Visibility.Visible;
            HeroSolid.Visibility = Visibility.Collapsed;
        }
        catch
        {
            ShowGradient();
        }
    }

    private void ShowImage(string path)
    {
        StopHeroVideo();
        HeroSolid.Background = new ImageBrush
        {
            ImageSource = new BitmapImage(new Uri(path)),
            Stretch = Stretch.UniformToFill,
        };
        HeroSolid.Visibility = Visibility.Visible;
        HeroVideo.Visibility = Visibility.Collapsed;
    }

    private void ShowGradient()
    {
        StopHeroVideo();
        HeroSolid.Background = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(1, 1),
            GradientStops =
            {
                new GradientStop { Offset = 0, Color = Windows.UI.Color.FromArgb(255, 11, 16, 38) },
                new GradientStop { Offset = 0.55, Color = Windows.UI.Color.FromArgb(255, 29, 43, 83) },
                new GradientStop { Offset = 1, Color = Windows.UI.Color.FromArgb(255, 14, 14, 20) },
            },
        };
        HeroSolid.Visibility = Visibility.Visible;
        HeroVideo.Visibility = Visibility.Collapsed;
    }

    private void StopHeroVideo()
    {
        if (_heroPlayer == null)
        {
            return;
        }

        try
        {
            _heroPlayer.Pause();
        }
        catch
        {
        }

        try
        {
            HeroVideo.SetMediaPlayer(null);
        }
        catch
        {
        }

        _heroPlayer.Dispose();
        _heroPlayer = null;
    }

    private static bool IsVideoFile(string path)
    {
        string ext = System.IO.Path.GetExtension(path);
        return ext.Equals(".mp4", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".webm", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".mov", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".mkv", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".avi", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".wmv", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".m4v", StringComparison.OrdinalIgnoreCase);
    }
}
