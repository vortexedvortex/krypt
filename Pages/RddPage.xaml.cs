using System.Globalization;
using System.Text.RegularExpressions;
using Krypt.Core;
using Krypt.Services;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Krypt.Pages;

public sealed partial class RddPage : Page, IAnchorHost
{
    private bool _loading = true;
    private bool _busy;
    private bool _installing;
    private bool _clearing;
    private string? _pendingAnchor;
    private CancellationTokenSource? _installCts;
    private VersionCatalogData? _data;
    private bool _studio;

    public RddPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            ApplyPending();
            _ = LoadAsync();
        };
        Loaded += (_, _) => AppState.Current.CancelDownloadRequested += OnExternalCancel;
        Unloaded += (_, _) =>
        {
            AppState.Current.CancelDownloadRequested -= OnExternalCancel;
            _installCts?.Cancel();
        };
    }

    private async Task LoadAsync()
    {
        RowFolder.Description = VersionsRoot();
        SpeedSlider.Value = AppState.Current.Settings.RddParallelism;
        SpeedValue.Text = AppState.Current.Settings.RddParallelism.ToString();
        CacheToggle.IsOn = AppState.Current.Settings.RddUseCache;
        VerifyToggle.IsOn = AppState.Current.Settings.RddVerify;
        ProxyToggle.IsOn = AppState.Current.Settings.ProxyEnabled;
        RefreshRegionFixUi();
        _ = UpdateCacheSizeAsync();

        _data = VersionCatalog.Current;
        if (_data != null)
        {
            BindList();
        }

        _loading = false;

        if (_data == null || VersionCatalog.IsStale(_data))
        {
            await RefreshListAsync();
        }
        else
        {
            _downloadSizeWave = 12;
            _ = FillDownloadSizesAsync(0, 12);
        }
    }

    private async void BuildType_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        bool studio = BuildTypeCombo.SelectedIndex == 1;
        if (studio == _studio)
        {
            return;
        }

        _studio = studio;
        RowVersions.Description = _studio
            ? "Roblox Studio builds. Pick one to install for studio work."
            : "If you're using Real, the default selection is recommended as its the latest supported version.";

        _data = _studio ? VersionCatalog.StudioCurrent : VersionCatalog.Current;
        if (_data != null)
        {
            BindList();
        }
        else
        {
            VersionList.ItemsSource = null;
            EmptyText.Visibility = Visibility.Visible;
            UpdateSelectionDetails(null);
        }

        _downloadSizeWave = 12;
        if (_data == null || VersionCatalog.IsStale(_data))
        {
            await RefreshListAsync();
        }
        else
        {
            _ = FillDownloadSizesAsync(0, 12);
        }
    }

    private string VersionsRoot()
    {
        string? custom = AppState.Current.Settings.RddRoot;
        if (!string.IsNullOrWhiteSpace(custom))
        {
            return custom;
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Roblox", "Versions");
    }

    private void ApplyInstalled()
    {
        if (_data == null)
        {
            return;
        }

        var installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (RobloxInstall install in AppState.Current.Installs)
        {
            installed.Add("version-" + install.Version.Trim());
        }

        string root = VersionsRoot();

        foreach (RbxVersionEntry entry in _data.Versions)
        {
            entry.IsInstalled = _studio
                ? File.Exists(Path.Combine(root, entry.Hash, "RobloxStudioBeta.exe"))
                : installed.Contains(entry.Hash);
        }

        _ = FillSizesAsync();
    }

    private bool _fillingSizes;

    private async Task FillSizesAsync()
    {
        if (_fillingSizes || _data == null)
        {
            return;
        }

        var pending = _data.Versions
            .Where(e => e.IsInstalled && string.IsNullOrEmpty(e.SizeText))
            .ToList();
        if (pending.Count == 0)
        {
            return;
        }

        _fillingSizes = true;
        try
        {
            foreach (RbxVersionEntry entry in pending)
            {
                string? directory;
                if (_studio)
                {
                    directory = Path.Combine(VersionsRoot(), entry.Hash);
                    if (!Directory.Exists(directory))
                    {
                        continue;
                    }
                }
                else
                {
                    string bare = entry.Hash.Replace("version-", "", StringComparison.OrdinalIgnoreCase);
                    RobloxInstall? install = AppState.Current.Installs.FirstOrDefault(i =>
                        string.Equals(i.Version, bare, StringComparison.OrdinalIgnoreCase));
                    if (install == null)
                    {
                        continue;
                    }

                    directory = install.Directory;
                }

                long bytes = await Task.Run(() => RobloxFinder.GetSizeBytes(directory));
                entry.SizeText = RobloxFinder.FormatMb(bytes);
            }
        }
        finally
        {
            _fillingSizes = false;
        }
    }

    private List<RbxVersionEntry> VisibleVersions()
    {
        if (_data == null)
        {
            return new List<RbxVersionEntry>();
        }

        return _data.Versions.Take(50).ToList();
    }

    private void BindList()
    {
        ApplyInstalled();

        string filter = FilterBox.Text.Trim();
        List<RbxVersionEntry> items = _data == null
            ? new List<RbxVersionEntry>()
            : VisibleVersions().Where(e =>
                filter.Length == 0 ||
                e.Title.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                e.Hash.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                e.DateText.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();

        RbxVersionEntry? selected = VersionList.SelectedItem as RbxVersionEntry;
        VersionList.ItemsSource = items;
        EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        RbxVersionEntry? pick = selected != null && items.Contains(selected)
            ? selected
            : items.FirstOrDefault(e => _data != null &&
                                         string.Equals(e.Hash, _data.SupportedHash, StringComparison.OrdinalIgnoreCase))
              ?? items.FirstOrDefault();

        if (pick != null)
        {
            VersionList.SelectedItem = pick;
        }
        else
        {
            UpdateSelectionDetails(null);
        }
    }

    private void Filter_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        BindList();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        await RefreshListAsync();
    }

    private int _refreshGen;

    private async Task RefreshListAsync()
    {
        int gen = ++_refreshGen;
        bool studio = _studio;
        SetBusy(true, studio ? "Loading Studio builds…" : "Checking WEAO…");
        try
        {
            VersionCatalogData data = studio
                ? await VersionCatalog.RefreshStudioAsync()
                : await VersionCatalog.RefreshAsync();

            if (gen != _refreshGen)
            {
                return;
            }

            _data = data;
            BindList();
            _downloadSizeWave = 0;
            _ = FillDownloadSizesAsync(0, 12);
            _downloadSizeWave = 12;
            int shown = Math.Min(50, _data.Versions.Count);
            AppState.Current.Report(shown == 0
                ? "No versions loaded. Check your connection."
                : $"Loaded {shown} versions.");
        }
        catch (Exception ex)
        {
            if (gen != _refreshGen)
            {
                return;
            }

            AppState.Current.Report("Could not refresh versions: " + ex.Message, true);
            BindList();
        }
        finally
        {
            if (gen == _refreshGen)
            {
                SetBusy(false);
            }
        }
    }

    private void Version_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateSelectionDetails(VersionList.SelectedItem as RbxVersionEntry);
    }

    private void UpdateSelectionDetails(RbxVersionEntry? entry)
    {
        if (entry == null)
        {
            RowInstall.Title = "Selected build";
            RowInstall.Description = "Nothing picked yet.";
            DeleteBtn.Visibility = Visibility.Collapsed;
            InstallBtn.IsEnabled = false;
            InstallBtn.Content = "Install";
            return;
        }

        RowInstall.Title = entry.Title;

        string support = _studio
            ? "Roblox Studio build."
            : entry.IsSupportedByReal
                ? "Supported by Real."
                : "Unsupported by Real.";
        string sizePart = entry.IsInstalled && !string.IsNullOrEmpty(entry.SizeText)
            ? entry.SizeText
            : entry.DownloadSizeText;
        string channelPart = _studio || string.IsNullOrEmpty(entry.ChannelText) ? "" : $", {entry.ChannelText}";
        RowInstall.Description = $"{entry.Hash}, {support}{channelPart}" +
            (string.IsNullOrEmpty(sizePart) ? "" : $", {sizePart}");

        if (!entry.IsInstalled && string.IsNullOrEmpty(entry.DownloadSizeText))
        {
            _ = FillOneDownloadSizeAsync(entry);
        }

        DeleteBtn.Visibility = entry.IsInstalled ? Visibility.Visible : Visibility.Collapsed;

        if (_studio)
        {
            InstallBtn.Content = entry.IsInstalled ? "Installed" : "Install";
            InstallBtn.IsEnabled = !_busy && !entry.IsInstalled;
        }
        else
        {
            InstallBtn.IsEnabled = !_busy;
            InstallBtn.Content = entry.IsInstalled ? "Select in Launch" : "Install";
        }
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (VersionList.SelectedItem is not RbxVersionEntry entry)
        {
            return;
        }

        if (entry.IsInstalled)
        {
            if (_studio)
            {
                return;
            }

            SelectInLaunch(entry);
            return;
        }

        await RunInstallAsync(entry);
    }

    private void SelectInLaunch(RbxVersionEntry entry)
    {
        AppState state = AppState.Current;
        state.Rescan();
        string bare = entry.Hash.Replace("version-", "", StringComparison.OrdinalIgnoreCase);
        int index = state.Installs.FindIndex(i =>
            string.Equals(i.Version, bare, StringComparison.OrdinalIgnoreCase));

        if (index < 0)
        {
            state.Report("That build is not in the scanned installations.", true);
            return;
        }

        state.Selected = index;
        state.Save();
        state.Report($"Selected {entry.Title} in Launch.");
    }

    private async Task RunInstallAsync(RbxVersionEntry entry)
    {
        bool studio = _studio;
        _installCts?.Cancel();
        _installCts = new CancellationTokenSource();
        _installing = true;

        AppState.Current.SetDownload(new RddProgress
        {
            Phase = "download",
            Package = entry.Title,
            Message = "Downloading " + entry.Title,
            PackagesTotal = 1,
        });
        SetBusy(true);
        InstallBtn.Content = "Installing…";
        CancelBtn.Visibility = Visibility.Visible;

        var progress = new Progress<RddProgress>(p => AppState.Current.SetDownload(p));

        try
        {
            var installer = CreateInstaller(studio);
            RddResult result = await installer.InstallAsync(
                entry.Hash, VersionsRoot(), progress, _installCts.Token);

            AppState state = AppState.Current;

            if (!studio)
            {
                state.Rescan();

                string bare = result.Hash.Replace("version-", "", StringComparison.OrdinalIgnoreCase);
                int index = state.Installs.FindIndex(i =>
                    string.Equals(i.Version, bare, StringComparison.OrdinalIgnoreCase));
                if (index >= 0)
                {
                    state.Selected = index;
                    state.Save();
                }
            }

            entry.IsInstalled = true;
            BindList();
            VersionList.SelectedItem = entry;
            UpdateSelectionDetails(entry);

            string title = studio ? "Studio " + entry.Title : entry.Title;
            state.Report(
                $"Installed {title} in {result.Elapsed.TotalSeconds:0.#}s. " +
                $"{FormatMb(result.BytesDownloaded)} MB downloaded, {result.Packages} packages" +
                (result.CacheHits > 0 ? $", {result.CacheHits} from cache" : "") +
                (studio ? "." : ". Selected in Launch."));
            _ = UpdateCacheSizeAsync();
        }
        catch (OperationCanceledException)
        {
            AppState.Current.Report("Install cancelled. Packages already downloaded stay in the cache.");
        }
        catch (Exception ex)
        {
            AppState.Current.Report("Install failed: " + ex.Message, true);
        }
        finally
        {
            AppState.Current.SetDownload(null);
            _installing = false;
            CancelBtn.Visibility = Visibility.Collapsed;
            SetBusy(false);
            UpdateSelectionDetails(VersionList.SelectedItem as RbxVersionEntry);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        _installCts?.Cancel();
    }

    private async void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FolderPicker();
        picker.FileTypeFilter.Add("*");

        if (App.Host != null)
        {
            WinRT.Interop.InitializeWithWindow.Initialize(
                picker, WinRT.Interop.WindowNative.GetWindowHandle(App.Host));
        }

        Windows.Storage.StorageFolder? folder = await picker.PickSingleFolderAsync();
        if (folder == null)
        {
            return;
        }

        AppState.Current.Settings.RddRoot = folder.Path;
        AppState.Current.Save();
        RowFolder.Description = folder.Path;
        AppState.Current.Report("RDD installs go to " + folder.Path + " now.");
    }

    private void ManualUse_Click(object sender, RoutedEventArgs e)
    {
        string raw = ManualHashBox.Text.Trim();
        if (!Regex.IsMatch(raw, @"^(version-)?[0-9a-fA-F]{8,64}$"))
        {
            AppState.Current.Report("That does not look like a version hash.", true);
            return;
        }

        string hash = RddInstaller.NormalizeHash(raw);
        _data ??= new VersionCatalogData { CheckedAt = DateTimeOffset.UtcNow };

        RbxVersionEntry? entry = _data.Versions.FirstOrDefault(v =>
            string.Equals(v.Hash, hash, StringComparison.OrdinalIgnoreCase));
        if (entry == null)
        {
            entry = new RbxVersionEntry
            {
                Hash = hash,
                ChannelText = _studio ? "Studio" : "Production",
            };
            _data.Versions.Insert(0, entry);
        }

        FilterBox.Text = "";
        BindList();
        VersionList.SelectedItem = entry;
        VersionList.ScrollIntoView(entry);
        UpdateSelectionDetails(entry);
        ManualHashBox.Text = "";
    }

    private bool _fillingDownloadSizes;

    private int _downloadSizeWave;

    private void Version_ContainerChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (_data == null || args.Item is not RbxVersionEntry realized)
        {
            return;
        }

        int index = _data.Versions.IndexOf(realized);
        if (index < _downloadSizeWave - 3 || _downloadSizeWave >= _data.Versions.Count)
        {
            return;
        }

        int from = _downloadSizeWave;
        _downloadSizeWave += 24;
        _ = FillDownloadSizesAsync(from, 24);
    }

    private async Task FillDownloadSizesAsync(int fromIndex, int count)
    {
        if (_fillingDownloadSizes || _data == null)
        {
            return;
        }

        _fillingDownloadSizes = true;
        try
        {
            var pending = VisibleVersions()
                .Skip(fromIndex)
                .Where(e => !e.IsInstalled && string.IsNullOrEmpty(e.DownloadSizeText))
                .Take(count)
                .ToList();

            using var gate = new SemaphoreSlim(6);
            var tasks = pending.Select(async entry =>
            {
                await gate.WaitAsync();
                try
                {
                    long bytes = await CreateInstaller().GetDownloadSizeAsync(entry.Hash, CancellationToken.None);
                    if (bytes > 0)
                    {
                        entry.DownloadSizeText = FormatMb(bytes) + " MB";
                    }
                }
                catch
                {
                }
                finally
                {
                    gate.Release();
                }
            });
            await Task.WhenAll(tasks);
            if (_studio)
            {
                VersionCatalog.SaveStudioCurrent();
            }
            else
            {
                VersionCatalog.SaveCurrent();
            }
        }
        finally
        {
            _fillingDownloadSizes = false;
        }
    }

    private async Task FillOneDownloadSizeAsync(RbxVersionEntry entry)
    {
        if (entry.IsInstalled || !string.IsNullOrEmpty(entry.DownloadSizeText))
        {
            return;
        }

        try
        {
            long bytes = await CreateInstaller().GetDownloadSizeAsync(entry.Hash, CancellationToken.None);
            if (bytes > 0)
            {
                entry.DownloadSizeText = FormatMb(bytes) + " MB";
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (VersionList.SelectedItem == entry)
                    {
                        UpdateSelectionDetails(entry);
                    }
                });
            }
        }
        catch
        {
        }
    }

    private void SetBusy(bool busy, string? note = null)
    {
        _busy = busy;
        RefreshBtn.IsEnabled = !busy;
        RefreshBtn.Content = busy ? (note ?? "Working…") : "Refresh";
        if (!busy)
        {
            bool installedStudio = _studio && VersionList.SelectedItem is RbxVersionEntry { IsInstalled: true };
            InstallBtn.IsEnabled = VersionList.SelectedItem is RbxVersionEntry && !installedStudio;
        }
    }

    private static string FormatMb(double bytes) =>
        (bytes / (1024.0 * 1024.0)).ToString("0.#", CultureInfo.InvariantCulture);

    private void Speed_Changed(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs args)
    {
        if (_loading)
        {
            return;
        }

        int value = (int)Math.Clamp(Math.Round(args.NewValue), 1, 32);
        SpeedValue.Text = value.ToString();
        AppState.Current.Settings.RddParallelism = value;
        AppState.Current.Settings.Save();
    }

    private async Task UpdateCacheSizeAsync()
    {
        string cacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "KryptLauncher", "rdd-cache");
        long bytes = await Task.Run(() => RobloxFinder.GetSizeBytes(cacheDir));
        RowClearCache.Description = bytes > 0
            ? $"{RobloxFinder.FormatMb(bytes)} cached from previous downloads."
            : "No cached downloads yet.";
    }

    private void OnExternalCancel() => _installCts?.Cancel();

    private async void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        if (_clearing)
        {
            return;
        }

        if (_installing)
        {
            AppState.Current.Report("Wait for the download to finish first, then clear the cache.", true);
            return;
        }

        _clearing = true;
        ClearCacheBtn.IsEnabled = false;
        string cacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "KryptLauncher", "rdd-cache");
        long bytes = await Task.Run(() => RobloxFinder.GetSizeBytes(cacheDir));
        if (bytes <= 0)
        {
            AppState.Current.Report("Download cache is already empty.");
            await UpdateCacheSizeAsync();
            _clearing = false;
            ClearCacheBtn.IsEnabled = true;
            return;
        }

        var dialog = new ContentDialog
        {
            Title = "Clear download cache?",
            Content = $"This deletes {RobloxFinder.FormatMb(bytes)} of cached packages. Installed versions stay installed.",
            PrimaryButtonText = "Clear",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            _clearing = false;
            ClearCacheBtn.IsEnabled = true;
            return;
        }

        _clearing = true;
        ClearCacheBtn.IsEnabled = false;
        RowClearCache.Description = "Clearing…";
        try
        {
            await Task.Run(() =>
            {
                for (int attempt = 1; ; attempt++)
                {
                    try
                    {
                        if (Directory.Exists(cacheDir))
                        {
                            Directory.Delete(cacheDir, recursive: true);
                        }

                        break;
                    }
                    catch (Exception ex) when (attempt < 3 && (ex is IOException || ex is UnauthorizedAccessException))
                    {
                        Thread.Sleep(500);
                    }
                }
            });
        }
        catch (Exception ex)
        {
            RowClearCache.Description = "Could not clear everything. Some files may be in use.";
            AppState.Current.Report("Could not clear the cache: " + ex.Message, true);
            return;
        }
        finally
        {
            _clearing = false;
            ClearCacheBtn.IsEnabled = true;
        }
        RowClearCache.Description = "Cache cleared.";
        AppState.Current.Report($"Cleared {RobloxFinder.FormatMb(bytes)} of cache.");
    }

    private RddInstaller CreateInstaller(bool? studio = null)
    {
        var options = AppState.Current.Settings;
        string? proxy = options.ProxyEnabled
            ? $"http://127.0.0.1:{LocalConnectProxy.Instance.EnsureStarted()}"
            : null;
        return new RddInstaller(
            options.RddParallelism,
            options.RddUseCache,
            options.RddVerify,
            proxy,
            (studio ?? _studio) ? RddBinaryType.Studio : RddBinaryType.Player);
    }

    private void Proxy_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        AppState.Current.Settings.ProxyEnabled = ProxyToggle.IsOn;
        AppState.Current.Settings.Save();
    }

    private void RefreshRegionFixUi()
    {
        bool active = RegionFix.IsActive();
        RegionFixBtn.Content = active ? "Remove fix" : "Fix my connection";
        RowRegionFix.Description = active
            ? "On. Hosts entries point the clean way."
            : "Adds clean Roblox addresses to your hosts file, so downloads and game servers connect direct with low ping. No VPN.";
    }

    private async void RegionFix_Click(object sender, RoutedEventArgs e)
    {
        RegionFixBtn.IsEnabled = false;
        RowRegionFix.Description = "Working…";

        try
        {
            if (RegionFix.IsActive())
            {
                await RegionFix.RemoveAsync();
                AppState.Current.Report("Region fix removed. Restart Roblox clients to pick up normal addresses.");
            }
            else
            {
                int count = await RegionFix.ApplyAsync();
                AppState.Current.Report($"Region fix on. {count} Roblox addresses updated. Restart Roblox clients to use them.");
            }
        }
        catch (OperationCanceledException)
        {
            AppState.Current.Report("Cancelled. Your hosts file was not changed.", true);
        }
        catch (Exception ex)
        {
            AppState.Current.Report("Region fix failed: " + ex.Message, true);
        }

        RefreshRegionFixUi();
        RegionFixBtn.IsEnabled = true;
    }

    private void Cache_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        AppState.Current.Settings.RddUseCache = CacheToggle.IsOn;
        AppState.Current.Settings.Save();
    }

    private void Verify_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        AppState.Current.Settings.RddVerify = VerifyToggle.IsOn;
        AppState.Current.Settings.Save();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (VersionList.SelectedItem is not RbxVersionEntry entry || !entry.IsInstalled)
        {
            return;
        }

        AppState state = AppState.Current;

        if (_studio)
        {
            string dir = Path.Combine(VersionsRoot(), entry.Hash);
            long studioBytes = Directory.Exists(dir)
                ? await Task.Run(() => RobloxFinder.GetSizeBytes(dir))
                : 0;

            if (Directory.Exists(dir))
            {
                bool ok = await ConfirmDelete.AskAsync(entry.Title, RobloxFinder.FormatMb(studioBytes), false);
                if (!ok)
                {
                    return;
                }

                try
                {
                    await Task.Run(() => Directory.Delete(dir, true));
                }
                catch (Exception ex)
                {
                    state.Report("Could not delete Studio: " + ex.Message, true);
                    return;
                }
            }

            entry.IsInstalled = false;
            entry.SizeText = "";
            state.Report($"Deleted Studio {entry.Title}.");
            BindList();
            UpdateSelectionDetails(entry);
            return;
        }

        string bare = entry.Hash.Replace("version-", "", StringComparison.OrdinalIgnoreCase);
        RobloxInstall? install = state.Installs.FirstOrDefault(i =>
            string.Equals(i.Version, bare, StringComparison.OrdinalIgnoreCase));
        if (install == null)
        {
            entry.IsInstalled = false;
            BindList();
            return;
        }

        long bytes = await Task.Run(() => RobloxFinder.GetSizeBytes(install.Directory));
        bool confirmed = await ConfirmDelete.AskAsync(
            entry.Title, RobloxFinder.FormatMb(bytes), state.Installs.Count == 1);
        if (!confirmed)
        {
            return;
        }

        string? error = state.DeleteInstall(install);
        if (error != null)
        {
            state.Report(error, true);
            return;
        }

        entry.IsInstalled = false;
        entry.SizeText = "";
        state.Report($"Deleted {entry.Title}.");
        BindList();
        UpdateSelectionDetails(entry);
    }

    public void Reveal(string anchor)
    {
        _pendingAnchor = anchor;
        if (!IsLoaded)
        {
            return;
        }

        ApplyPending();
    }

    private void ApplyPending()
    {
        if (_pendingAnchor == null)
        {
            return;
        }

        if (FindName(_pendingAnchor) is FrameworkElement element)
        {
            element.StartBringIntoView(new BringIntoViewOptions
            {
                AnimationDesired = true,
                VerticalAlignmentRatio = 0.25,
            });
        }

        _pendingAnchor = null;
    }
}

public sealed class DotBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        return value?.ToString() switch
        {
            "ok" => new SolidColorBrush(Color.FromArgb(255, 38, 176, 92)),
            "prev" => new SolidColorBrush(Color.FromArgb(255, 232, 163, 61)),
            _ => new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)),
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class BoolVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
