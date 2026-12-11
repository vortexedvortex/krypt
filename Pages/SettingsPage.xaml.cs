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
        CheckUpdatesToggle.IsOn = settings.CheckUpdates;
        RpcEnabledToggle.IsOn = settings.RpcEnabled;
        ThemeCombo.SelectedIndex = settings.UiTheme switch { "Light" => 1, "Dark" => 2, "Midnight" => 3, "Paper" => 4, _ => 0 };
        MemoryGuardBox.Value = settings.MemoryGuardMb;
        BackdropCombo.SelectedIndex = settings.UiBackdrop switch { "Acrylic" => 1, "Solid" => 2, _ => 0 };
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

    private void MemoryGuard_Changed(object sender, NumberBoxValueChangedEventArgs e)
    {
        if (_loading || double.IsNaN(e.NewValue))
        {
            return;
        }

        int value = (int)Math.Clamp(Math.Round(e.NewValue), 0, 32768);
        if (value is > 0 and < 512)
        {
            value = 512;
            _loading = true;
            MemoryGuardBox.Value = value;
            _loading = false;
        }

        AppState.Current.Settings.MemoryGuardMb = value;
        AppState.Current.Save();
        AppState.Current.RefreshMemoryGuard();
    }

    private void Appearance_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        AppState.Current.Settings.UiTheme = ThemeCombo.SelectedIndex switch { 1 => "Light", 2 => "Dark", 3 => "Midnight", 4 => "Paper", _ => "System" };
        AppState.Current.Settings.UiBackdrop = BackdropCombo.SelectedIndex switch { 1 => "Acrylic", 2 => "Solid", _ => "Mica" };
        AppState.Current.Save();
        AppState.Current.ApplyAppearance();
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
