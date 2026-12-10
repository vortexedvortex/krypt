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

        VersionText.Text = typeof(SettingsPage).Assembly.GetName().Version?.ToString(3) ?? "1.0.7";

        Settings settings = AppState.Current.Settings;
        HudToggle.IsOn = settings.Hud;
        DensityCombo.SelectedIndex = settings.HudAdvanced ? 1 : 0;
        CornerCombo.SelectedIndex = Math.Clamp(settings.HudCorner, 0, 3);
        InitSpoofCombo(SpoofGpuCombo, SpoofLists.Gpus, settings.SpoofGpu);
        InitSpoofCombo(SpoofCpuCombo, SpoofLists.Cpus, settings.SpoofCpu);
        InitSpoofCombo(SpoofRamCombo, SpoofLists.Rams, settings.SpoofRam);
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

    private void Hud_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        AppState.Current.Settings.Hud = HudToggle.IsOn;
        AppState.Current.Save();
        AppState.Current.ApplyHud();
    }

    private void Density_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        AppState.Current.Settings.HudAdvanced = DensityCombo.SelectedIndex == 1;
        AppState.Current.Save();
        AppState.Current.ApplyHud();
    }

    private static void InitSpoofCombo(ComboBox combo, string[] options, string? current)
    {
        combo.ItemsSource = new List<string> { "(real)" }.Concat(options).ToList();
        combo.SelectedItem = !string.IsNullOrEmpty(current) && options.Contains(current)
            ? current
            : "(real)";
        if (!string.IsNullOrEmpty(current) && !options.Contains(current))
        {
            combo.Text = current;
        }
    }

    private static string? ComboValue(ComboBox combo)
    {
        if (combo.SelectedItem is string selected && selected != "(real)")
        {
            return selected;
        }

        string typed = combo.Text.Trim();
        return typed.Length == 0 || typed == "(real)" ? null : typed;
    }

    private void ApplySpoof()
    {
        AppState state = AppState.Current;
        state.Settings.SpoofGpu = ComboValue(SpoofGpuCombo);
        state.Settings.SpoofCpu = ComboValue(SpoofCpuCombo);
        state.Settings.SpoofRam = ComboValue(SpoofRamCombo);
        state.Save();
        state.RefreshSpoof();
    }

    private void Spoof_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        ApplySpoof();
    }

    private void SpoofRandom_Click(object sender, RoutedEventArgs e)
    {
        SpoofGpuCombo.SelectedItem = SpoofLists.Gpus[Random.Shared.Next(SpoofLists.Gpus.Length)];
        SpoofCpuCombo.SelectedItem = SpoofLists.Cpus[Random.Shared.Next(SpoofLists.Cpus.Length)];
        SpoofRamCombo.SelectedItem = SpoofLists.Rams[Random.Shared.Next(SpoofLists.Rams.Length)];
        ApplySpoof();
    }

    private void SpoofReset_Click(object sender, RoutedEventArgs e)
    {
        SpoofGpuCombo.SelectedItem = "(real)";
        SpoofCpuCombo.SelectedItem = "(real)";
        SpoofRamCombo.SelectedItem = "(real)";
        ApplySpoof();
    }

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

    private void Corner_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        AppState.Current.Settings.HudCorner = Math.Clamp(CornerCombo.SelectedIndex, 0, 3);
        AppState.Current.Save();
        AppState.Current.ApplyHud();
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
