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

        ApplyBackdrop();
        LoadBranding();
        PlaceWindow();

        _statusTimer.Interval = TimeSpan.FromSeconds(6);
        _statusTimer.Tick += (_, _) =>
        {
            _statusTimer.Stop();
            Status.IsOpen = false;
        };

        AppState.Current.Note += OnNote;
        AppState.Current.StatusChanged += OnStatusChanged;
        AppState.Current.DownloadChanged += OnDownloadChanged;
        RenderStatus();
        Closed += (_, _) =>
        {
            _statusTimer.Stop();
            _telemetry.Stop();
            AppState.Current.Shutdown();
        };

        BuildIndex();
        Nav.SelectedItem = Nav.MenuItems[0];
        UpdatePillLayout();
    }

    private void Nav_PaneStateChanged(NavigationView sender, object args)
    {
        UpdatePillLayout();
        RenderStatus();
    }

    private void Nav_DisplayModeChanged(NavigationView sender, NavigationViewDisplayModeChangedEventArgs args)
    {
        UpdatePillLayout();
        RenderStatus();
    }

    private void UpdatePillLayout()
    {
        bool rail = Nav.DisplayMode != NavigationViewDisplayMode.Expanded || !Nav.IsPaneOpen;
        bool downloading = AppState.Current.Download is { BytesTotal: > 0 };

        StatusText.Visibility = rail ? Visibility.Collapsed : Visibility.Visible;

        if (rail && downloading)
        {
            StatusPill.Width = 78;
            StatusPill.Height = 32;
            StatusPill.Padding = new Thickness(6, 0, 6, 0);
            StatusPill.HorizontalContentAlignment = HorizontalAlignment.Center;
        }
        else if (rail)
        {
            StatusPill.Width = 32;
            StatusPill.Height = 32;
            StatusPill.Padding = new Thickness(0);
            StatusPill.HorizontalContentAlignment = HorizontalAlignment.Center;
        }
        else
        {
            StatusPill.Width = double.NaN;
            StatusPill.Height = double.NaN;
            StatusPill.Padding = new Thickness(10, 6, 14, 6);
            StatusPill.HorizontalContentAlignment = HorizontalAlignment.Left;
        }
    }

    private void LoadBranding()
    {
        string version = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "1.0.8";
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

    private void RefreshTelemetry()
    {
        MachineStats stats = AppState.Current.Perf.Sample();

        string clients = stats.Clients.Count switch
        {
            0 => "No clients",
            1 => "1 client",
            _ => stats.Clients.Count + " clients",
        };
        string memory = stats.ClientMemory >= 1L << 30
            ? (stats.ClientMemory / (double)(1L << 30)).ToString("0.0") + "G"
            : (stats.ClientMemory / (double)(1L << 20)).ToString("0") + "M";
        FlyClients.Text = $"{clients}, CPU {Math.Round(stats.Cpu)}%, MEM {memory}";

        RenderStatus();
    }

    private void RenderStatus()
    {
        AppState state = AppState.Current;

        string label = state.State switch
        {
            RunState.Starting => "Starting clients",
            RunState.Waiting => "Waiting for a client",
            RunState.Ready => "Clients running",
            RunState.Failed => "Nothing started",
            _ => "Idle",
        };

        bool busy = state.State is RunState.Starting or RunState.Waiting;

        StatusRing.IsActive = busy;
        StatusRing.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        StatusDot.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        StatusText.Text = label;

        FlyState.Text = state.StateDetail.Length == 0 ? label : $"{label}, {state.StateDetail}";
        FlyMulti.Text = state.Guard.Enabled ? "Multi-instance on" : "Multi-instance off";

        RenderDownloadVisuals();
    }

    private void RenderDownloadVisuals()
    {
        RddProgress? download = AppState.Current.Download;
        bool active = download != null && download.BytesTotal > 0;

        if (!active)
        {
            StatusBar.Visibility = Visibility.Collapsed;
            StatusPct.Visibility = Visibility.Collapsed;
            StatusDot.Clip = null;
            StatusDot.Fill = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];
            return;
        }

        bool rail = Nav.DisplayMode != NavigationViewDisplayMode.Expanded || !Nav.IsPaneOpen;
        double pct = Math.Clamp(download!.BytesDone * 100.0 / download.BytesTotal, 0, 100);
        string activity = download.Message.TrimEnd('.', '…');
        string speed = download.BytesPerSecond >= 1024 * 1024
            ? $", {download.BytesPerSecond / 1048576.0:0.#} MB/s"
            : download.BytesPerSecond > 0
                ? $", {download.BytesPerSecond / 1024.0:0} KB/s"
                : "";
        string line = activity + speed;

        StatusRing.IsActive = false;
        StatusRing.Visibility = Visibility.Collapsed;
        StatusDot.Visibility = Visibility.Visible;
        StatusDot.Fill = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        StatusDot.Clip = new RectangleGeometry
        {
            Rect = new Windows.Foundation.Rect(0, 8 * (1 - pct / 100), 8, 8),
        };

        StatusPct.Text = $"{pct:0}%";
        StatusPct.Visibility = Visibility.Visible;

        if (rail)
        {
            StatusBar.Visibility = Visibility.Collapsed;
        }
        else
        {
            StatusBar.Visibility = Visibility.Visible;
            StatusBar.Value = pct;
            StatusText.Text = line;
        }

        FlyState.Text = $"{line}, {pct:0}%";
    }

    private void OnStatusChanged()
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(OnStatusChanged);
            return;
        }

        RenderStatus();
    }

    private void OnDownloadChanged()
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(OnDownloadChanged);
            return;
        }

        UpdatePillLayout();
        RenderStatus();
    }

    private void ApplyBackdrop()
    {
        if (MicaController.IsSupported())
        {
            SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt };
            return;
        }

        if (DesktopAcrylicController.IsSupported())
        {
            SystemBackdrop = new DesktopAcrylicBackdrop();
        }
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

    private void OnNote(string message, bool error)
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => OnNote(message, error));
            return;
        }

        Status.Severity = error ? InfoBarSeverity.Error : InfoBarSeverity.Informational;
        Status.Message = message;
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

    private void Navigate(string tag, string? anchor)
    {
        Type page = tag switch
        {
            "rdd" => typeof(RddPage),
            "instances" => typeof(InstancesPage),
            "performance" => typeof(PerformancePage),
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
            new SearchEntry("HUD", "readout on screen stats osd overlay", "settings", "RowHud"),
            new SearchEntry("HUD detail", "simple advanced per client breakdown", "settings", "RowHudDetail"),
            new SearchEntry("HUD position", "corner place screen location", "settings", "RowHudPosition"),
            new SearchEntry("Multi instance", "lock mutex client parallel multiple windows", "settings", "RowMulti"),
            new SearchEntry("Spoof", "fake gpu cpu ram hud hardware fun pretend", "settings", "RowSpoofGpu"),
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
