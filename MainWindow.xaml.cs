using System.IO;
using Krypt.Core;
using Krypt.Pages;
using Krypt.Services;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using Windows.Graphics;

namespace Krypt;

public sealed partial class MainWindow : Window
{
    private readonly List<SearchEntry> _index = new();
    private readonly DispatcherTimer _statusTimer = new();
    private readonly DispatcherTimer _telemetry = new();
    private bool _navigating;

    public MainWindow()
    {
        InitializeComponent();

        Title = "Krypt";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);

        ApplyAppearance();
        LoadBranding();
        PlaceWindow();

        _statusTimer.Interval = TimeSpan.FromSeconds(6);
        _statusTimer.Tick += (_, _) =>
        {
            _statusTimer.Stop();
            Status.IsOpen = false;
        };

        AppState.Current.Note += OnNote;
        AppState.Current.DownloadChanged += OnDownloadChanged;
        Closed += (_, _) =>
        {
            _statusTimer.Stop();
            _telemetry.Stop();
            AppState.Current.Shutdown();
        };

        BuildIndex();
        Nav.SelectedItem = Nav.MenuItems[0];
    }







    private void LoadBranding()
    {
        string version = UpdateChecker.CurrentVersionText;
        TitleVersion.Text = version;

        string logo = Path.Combine(AppContext.BaseDirectory, "Assets", "app.png");
        if (File.Exists(logo))
        {
            TitleLogo.Source = new BitmapImage(new Uri(logo));
        }

        _telemetry.Interval = TimeSpan.FromSeconds(1);
        _telemetry.Tick += (_, _) => RefreshTelemetry();
        _telemetry.Start();
        RefreshTelemetry();
    }

    private async void RefreshTelemetry()
    {
        MachineStats stats = await Task.Run(() => AppState.Current.Perf.Sample());
        AppState.Current.SetClientCount(stats.Clients.Count);
        AppState.Current.RefreshRpc();
    }









    public void ApplyAppearance()
    {
        if (Content is Grid root)
        {
            root.RequestedTheme = ElementTheme.Default;
            root.Background = new SolidColorBrush(Colors.Transparent);
        }

        SystemBackdrop = MicaController.IsSupported()
            ? new MicaBackdrop { Kind = MicaKind.BaseAlt }
            : DesktopAcrylicController.IsSupported()
                ? new DesktopAcrylicBackdrop()
                : null;
    }

    private void PlaceWindow()
    {
        IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        WindowId id = Win32Interop.GetWindowIdFromWindow(hwnd);
        Microsoft.UI.Windowing.AppWindow window = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(id);

        try
        {
            window.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        }
        catch
        {
        }

        string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (File.Exists(icon))
        {
            window.SetIcon(icon);
        }

        window.Resize(new SizeInt32(1180, 820));

        DisplayArea area = DisplayArea.GetFromWindowId(id, DisplayAreaFallback.Primary);
        RectInt32 work = area.WorkArea;
        window.Move(new PointInt32(
            work.X + (work.Width - 1180) / 2,
            work.Y + (work.Height - 820) / 2));
    }

    private DateTime _lastToastRender = DateTime.MinValue;

    private void OnDownloadChanged()
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(OnDownloadChanged);
            return;
        }

        RddProgress? download = AppState.Current.Download;
        if (download == null)
        {
            DownloadToast.Visibility = Visibility.Collapsed;
            _lastToastRender = DateTime.MinValue;
            return;
        }

        if (DateTime.UtcNow - _lastToastRender < TimeSpan.FromMilliseconds(200))
        {
            return;
        }

        _lastToastRender = DateTime.UtcNow;
        DownloadToast.Visibility = Visibility.Visible;

        ToastTitle.Text = string.IsNullOrEmpty(download.Package)
            ? download.Message.TrimEnd('.', '…')
            : download.Package;

        double pct = download.BytesTotal > 0
            ? Math.Clamp(download.BytesDone * 100.0 / download.BytesTotal, 0, 100)
            : 0;
        ToastBar.Value = pct;

        string size = download.BytesTotal > 0
            ? $"{download.BytesDone / 1048576.0:0} / {download.BytesTotal / 1048576.0:0} MB"
            : "";
        string pctText = download.BytesTotal > 0 ? $"{pct:0}%" : "";
        string speed = download.BytesPerSecond >= 1024 * 1024
            ? $"{download.BytesPerSecond / 1048576.0:0.#} MB/s"
            : download.BytesPerSecond > 0
                ? $"{download.BytesPerSecond / 1024.0:0} KB/s"
                : "";
        ToastSub.Text = string.Join(", ", new[] { size, pctText, speed }.Where(x => x.Length > 0));

        long remaining = download.BytesTotal - download.BytesDone;
        string remainingText = remaining > 0 ? $"{remaining / 1048576.0:0} MB left" : "";
        string etaText = "";
        if (download.BytesPerSecond > 0 && remaining > 0)
        {
            TimeSpan eta = TimeSpan.FromSeconds(remaining / download.BytesPerSecond);
            etaText = eta.TotalHours >= 1
                ? $"about {eta.TotalHours:0.#} hours left"
                : eta.TotalMinutes >= 1.5
                    ? $"about {eta.TotalMinutes:0} min left"
                    : $"about {Math.Max(1, (int)Math.Round(eta.TotalSeconds))} sec left";
        }

        string packagesText = download.PackagesTotal > 1
            ? $"Package {download.PackagesDone} of {download.PackagesTotal}"
            : "";
        ToastDetail.Text = string.Join(", ", new[] { packagesText, remainingText, etaText }.Where(x => x.Length > 0));
    }

    private void ToastCancel_Click(object sender, RoutedEventArgs e)
    {
        AppState.Current.RequestCancelDownload();
    }

    private void OnNote(string message, bool error)
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => OnNote(message, error));
            return;
        }

        Status.Severity = error ? InfoBarSeverity.Error : InfoBarSeverity.Informational;
        Status.Message = message;

        bool dark = (Content as FrameworkElement)?.ActualTheme == ElementTheme.Dark;
        (Status.Background, Status.Foreground) = (error, dark) switch
        {
            (true, true) => (new SolidColorBrush(ColorHelper.FromArgb(255, 87, 38, 38)), new SolidColorBrush(ColorHelper.FromArgb(255, 255, 201, 201))),
            (true, false) => (new SolidColorBrush(ColorHelper.FromArgb(255, 253, 236, 234)), new SolidColorBrush(ColorHelper.FromArgb(255, 139, 30, 30))),
            (false, true) => (new SolidColorBrush(ColorHelper.FromArgb(255, 30, 58, 95)), new SolidColorBrush(ColorHelper.FromArgb(255, 191, 219, 254))),
            _ => (new SolidColorBrush(ColorHelper.FromArgb(255, 232, 240, 254)), new SolidColorBrush(ColorHelper.FromArgb(255, 27, 58, 107))),
        };

        Status.IsOpen = true;

        _statusTimer.Stop();
        _statusTimer.Start();
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_navigating || args.SelectedItem is not NavigationViewItem item || item.Tag is not string tag)
        {
            return;
        }

        Navigate(tag, null);
    }

    public void Navigate(string tag, string? anchor)
    {
        foreach (object menuItem in Nav.MenuItems)
        {
            if (menuItem is NavigationViewItem item && item.Tag is string itemTag &&
                string.Equals(itemTag, tag, StringComparison.Ordinal))
            {
                _navigating = true;
                Nav.SelectedItem = item;
                _navigating = false;
                break;
            }
        }

        Type page = tag switch
        {
            "home" => typeof(HomePage),
            "rdd" => typeof(RddPage),
            "instances" => typeof(InstancesPage),
            "performance" => typeof(PerformancePage),
            "flags" => typeof(FlagsPage),
            "changes" => typeof(ChangesPage),
            "settings" => typeof(SettingsPage),
            _ => typeof(LaunchPage),
        };

        if (ContentFrame.CurrentSourcePageType != page)
        {
            ContentFrame.Navigate(page, null, new EntranceNavigationTransitionInfo());
        }

        if (anchor != null && ContentFrame.Content is IAnchorHost host)
        {
            host.Reveal(anchor);
        }
    }

    private void BuildIndex()
    {
        _index.AddRange(new[]
        {
            new SearchEntry("Launch", "launch clients roblox start open", "launch", "RowCount"),
            new SearchEntry("Clients", "launch count how many amount", "launch", "RowCount"),
            new SearchEntry("Installation", "roblox version path folder browse rescan client", "launch", "RowInstall"),
            new SearchEntry("Multi instance", "unlock parallel multiple windows", "launch", "RowMulti"),
            new SearchEntry("Start with Windows", "startup login boot background automatic", "launch", "RowStartup"),
            new SearchEntry("Roblox builds", "rdd download install version downgrade build hash", "rdd", "RowVersions"),
            new SearchEntry("Real supported", "green dot real executor supported version", "rdd", "RowVersions"),
            new SearchEntry("Install folder", "rdd path versions folder where installs go", "rdd", "RowFolder"),
            new SearchEntry("Paste a hash", "manual version hash rdd custom build", "rdd", "RowManual"),
            new SearchEntry("Running clients", "instances processes pids open close", "instances", "RowList"),
            new SearchEntry("Close all", "instances stop kill end", "instances", "RowActions"),
            new SearchEntry("Performance", "cpu memory usage monitor speed load", "performance", "RowStats"),
            new SearchEntry("Memory", "ram usage system clients totals", "performance", "RowStats"),
            new SearchEntry("GPU", "graphics load engine usage", "performance", "RowStats"),
            new SearchEntry("FFlags editor", "fast flags client settings json editor autofill allowlist", "flags", "editor"),
            new SearchEntry("FFlags graphics presets", "fast flags graphics fps potato glorious quality grass msaa texture vulkan opengl", "flags", "graphics"),
            new SearchEntry("FFlags docs", "fast flags allowlist documentation list search keys", "flags", "docs"),
            new SearchEntry("Multi instance", "lock mutex client parallel multiple windows", "settings", "RowMulti"),
            new SearchEntry("Version", "about build number beta", "settings", "RowVersion"),
            new SearchEntry("Changes", "changelog release notes history what is new", "changes", "List"),
        });
    }

    private static bool Matches(SearchEntry entry, string query)
    {
        if (entry.Title.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (string word in entry.Keywords.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (word.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private void Search_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
        {
            return;
        }

        string query = sender.Text.Trim();
        if (query.Length == 0)
        {
            sender.ItemsSource = null;
            return;
        }

        sender.ItemsSource = _index.Where(x => Matches(x, query)).Take(6).ToList();
    }

    private void Search_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is SearchEntry entry)
        {
            sender.Text = entry.Title;
        }
    }

    private void Search_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        SearchEntry? entry = args.ChosenSuggestion as SearchEntry;

        if (entry == null)
        {
            string query = args.QueryText.Trim();
            entry = _index.FirstOrDefault(x => Matches(x, query));
        }

        if (entry == null)
        {
            return;
        }

        SelectNav(entry.Page);
        Navigate(entry.Page, entry.Anchor);
        SearchBox.Text = entry.Title;
        SearchBox.ItemsSource = null;
        SearchBox.Focus(FocusState.Programmatic);
    }

    private void SelectNav(string tag)
    {
        foreach (object item in Nav.MenuItems)
        {
            if (item is NavigationViewItem nav && (string?)nav.Tag == tag)
            {
                _navigating = true;
                Nav.SelectedItem = nav;
                _navigating = false;
                return;
            }
        }
    }

    private sealed class SearchEntry
    {
        public SearchEntry(string title, string keywords, string page, string anchor)
        {
            Title = title;
            Keywords = keywords;
            Page = page;
            Anchor = anchor;
        }

        public string Title { get; }
        public string Keywords { get; }
        public string Page { get; }
        public string Anchor { get; }

        public override string ToString() => Title;
    }
}
