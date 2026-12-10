using Krypt.Core;
using Krypt.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Krypt.Pages;

public sealed partial class SettingsPage : Page, IAnchorHost
{
    private readonly DispatcherTimer _tick = new();
    private bool _loading = true;
    private string? _pendingAnchor;

    public SettingsPage()
    {
        InitializeComponent();

        VersionText.Text = UpdateChecker.CurrentVersionText;

        Settings settings = AppState.Current.Settings;
        UpdateRepoBox.Text = settings.UpdateRepo;
        CheckUpdatesToggle.IsOn = settings.CheckUpdates;
        RpcAppIdBox.Text = settings.DiscordAppId;
        RpcEnabledToggle.IsOn = settings.RpcEnabled;
        _loading = false;

        _tick.Interval = TimeSpan.FromSeconds(1);
        _tick.Tick += (_, _) => ShowLock();

        Loaded += (_, _) =>
        {
            ShowLock();
            _tick.Start();
            ApplyPending();
        };

        Unloaded += (_, _) => _tick.Stop();
    }

    private void ShowLock() => LockText.Text = AppState.Current.Guard.Status;

















    private UpdateInfo? _pendingUpdate;

    private void UpdateRepo_Changed(object sender, TextChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        AppState.Current.Settings.UpdateRepo = UpdateRepoBox.Text.Trim();
        AppState.Current.Settings.Save();
    }

    private void CheckUpdates_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        AppState.Current.Settings.CheckUpdates = CheckUpdatesToggle.IsOn;
        AppState.Current.Settings.Save();
    }

    private async void CheckNow_Click(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        AppState state = AppState.Current;

        if (_pendingUpdate != null)
        {
            await InstallPendingUpdateAsync(_pendingUpdate);
            return;
        }

        CheckNowBtn.IsEnabled = false;
        RowCheckNow.Description = "Checking GitHub…";

        try
        {
            _pendingUpdate = await UpdateChecker.CheckAsync(state.Settings.UpdateRepo);
            if (_pendingUpdate == null)
            {
                RowCheckNow.Description = UpdateChecker.SlugConfigured(state.Settings.UpdateRepo)
                    ? $"You are up to date ({UpdateChecker.CurrentVersionText})."
                    : "Set your GitHub repo above first, like owner/krypt.";
            }
            else
            {
                RowCheckNow.Description = $"Krypt {_pendingUpdate.Latest} is available.";
                CheckNowBtn.Content = "Install";
            }
        }
        catch (Exception ex)
        {
            RowCheckNow.Description = "Check failed: " + ex.Message;
        }

        CheckNowBtn.IsEnabled = true;
    }

    private async Task InstallPendingUpdateAsync(UpdateInfo update)
    {
        CheckNowBtn.IsEnabled = false;
        RowCheckNow.Description = "Downloading update…";

        try
        {
            var progress = new Progress<RddProgress>(p =>
            {
                AppState.Current.SetDownload(p);
                RowCheckNow.Description = p.BytesPerSecond > 0
                    ? $"Downloading, {p.BytesPerSecond / 1048576.0:0.#} MB/s"
                    : "Downloading…";
            });

            string zip = await UpdateChecker.DownloadZipAsync(update, progress, CancellationToken.None);
            UpdateChecker.ApplyAndRestart(zip);
            Microsoft.UI.Xaml.Application.Current.Exit();
        }
        catch (Exception ex)
        {
            RowCheckNow.Description = "Install failed: " + ex.Message;
            CheckNowBtn.IsEnabled = true;
        }
        finally
        {
            AppState.Current.SetDownload(null);
        }
    }

    private void Rpc_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        AppState.Current.Settings.RpcEnabled = RpcEnabledToggle.IsOn;
        AppState.Current.Settings.Save();
        AppState.Current.RefreshRpc();
    }

    private void RpcAppId_Changed(object sender, TextChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        AppState.Current.Settings.DiscordAppId = RpcAppIdBox.Text.Trim();
        AppState.Current.Settings.Save();
        AppState.Current.RefreshRpc();
    }



    public void Reveal(string anchor)
    {
        _pendingAnchor = anchor;

        if (IsLoaded)
        {
            ApplyPending();
        }
    }

    private void ApplyPending()
    {
        if (_pendingAnchor != null && FindName(_pendingAnchor) is FrameworkElement element)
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
