using Krypt.Core;
using Krypt.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace Krypt.Pages;

public sealed partial class SettingsPage : Page, IAnchorHost
{
    private readonly DispatcherTimer _tick = new();
    private bool _loading = true;
    private bool _bypassBusy;
    private string? _pendingAnchor;

    public SettingsPage()
    {
        InitializeComponent();

        VersionText.Text = UpdateChecker.CurrentVersionText;

        Settings settings = AppState.Current.Settings;
        CheckUpdatesToggle.IsOn = settings.CheckUpdates;
        RpcEnabledToggle.IsOn = settings.RpcEnabled;
        BypassToggle.IsOn = settings.BypassEnabled;
        _loading = false;
        RefreshBypassUi();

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

    private async void Bypass_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading || _bypassBusy)
        {
            return;
        }

        if (!BypassToggle.IsOn)
        {
            _bypassBusy = true;
            BypassToggle.IsEnabled = false;
            try
            {
                AppState.Current.Settings.BypassEnabled = false;
                AppState.Current.Settings.Save();
                (bool ok, string message) = await RobloxBypassService.DisableAsync();
                AppState.Current.Report(message, !ok);
            }
            catch (Exception ex)
            {
                AppState.Current.Report("Bypass off, but disconnecting failed: " + ex.Message, true);
            }
            finally
            {
                _bypassBusy = false;
                BypassToggle.IsEnabled = true;
                RefreshBypassUi();
            }

            return;
        }

        _bypassBusy = true;
        BypassToggle.IsEnabled = false;
        try
        {
            await EnableBypassAsync();
        }
        catch (Exception ex)
        {
            AppState.Current.Report("Bypass failed: " + ex.Message, true);
        }
        finally
        {
            _bypassBusy = false;
            BypassToggle.IsEnabled = true;
            RefreshBypassUi();
        }
    }

    private async Task EnableBypassAsync()
    {
        Settings settings = AppState.Current.Settings;
        bool hasSaved = RobloxBypassService.LooksValid(settings.BypassConfig);

        ContentDialogResult intro = await ShowBypassIntroAsync(hasSaved);
        if (intro == ContentDialogResult.None)
        {
            settings.BypassEnabled = false;
            settings.Save();
            return;
        }

        var progress = new Progress<string>(line => AppState.Current.Report(line));
        (bool engineReady, string engineMessage) = await RobloxBypassService.EnsureEngineAsync(progress);
        if (!engineReady)
        {
            AppState.Current.Report("Bypass needs the tunnel: " + engineMessage, true);
            settings.BypassEnabled = false;
            settings.Save();
            return;
        }

        string? config = intro == ContentDialogResult.Primary
            ? (hasSaved ? settings.BypassConfig : await PromptForConfigAsync())
            : await PromptForConfigAsync(settings.BypassConfig);

        if (string.IsNullOrWhiteSpace(config))
        {
            settings.BypassEnabled = false;
            settings.Save();
            return;
        }

        (bool ok, string message) = await RobloxBypassService.ApplyAsync(config);
        if (!ok)
        {
            AppState.Current.Report("Bypass failed: " + message, true);
            settings.BypassEnabled = false;
            settings.Save();
            return;
        }

        settings.BypassConfig = config;
        settings.BypassEnabled = true;
        settings.Save();
        AppState.Current.Report("Bypass on (experimental). Only Roblox uses the tunnel. Restart any Roblox clients that were already open.");
    }

    private async Task<ContentDialogResult> ShowBypassIntroAsync(bool hasSaved)
    {
        var openSite = new HyperlinkButton
        {
            Content = RobloxBypassService.ConfigSiteUrl,
            Margin = new Thickness(0, 8, 0, 0),
        };
        openSite.Click += async (_, _) =>
        {
            try
            {
                await Launcher.LaunchUriAsync(new Uri(RobloxBypassService.ConfigSiteUrl));
            }
            catch
            {
            }
        };

        var panel = new StackPanel();
        panel.Children.Add(new TextBlock
        {
            Text = "This feature is experimental. It sends only Roblox through the tunnel, so your other apps keep using your normal connection.\n\n" +
                   "Windows has no built-in per-app VPN, so the first time you turn this on Krypt installs WireSock Secure Connect (free, from wiresock.net) and you get one Windows permission prompt. Then Krypt opens a free config page: generate a WireGuard config there, paste it back here, and Krypt connects it.\n\n" +
                   "Some free servers cannot carry game traffic. If a join still fails, pick another server on the config page and paste a fresh config.",
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(openSite);

        var dialog = new ContentDialog
        {
            Title = "Experimental feature",
            Content = panel,
            PrimaryButtonText = hasSaved ? "Enable with saved config" : "Continue",
            CloseButtonText = "Cancel",
            DefaultButton = hasSaved ? ContentDialogButton.Primary : ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };

        if (hasSaved)
        {
            dialog.SecondaryButtonText = "Paste a new config";
        }

        return await dialog.ShowAsync();
    }

    private async Task<string?> PromptForConfigAsync(string initial = "")
    {
        try
        {
            await Launcher.LaunchUriAsync(new Uri(RobloxBypassService.ConfigSiteUrl));
        }
        catch
        {
        }

        string text = initial;
        while (true)
        {
            var box = new TextBox
            {
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Height = 176,
                PlaceholderText = "[Interface]\nPrivateKey = ...\n...",
                Text = text,
                Margin = new Thickness(0, 12, 0, 0),
            };

            var panel = new StackPanel();
            panel.Children.Add(new TextBlock
            {
                Text = "On the VPNBook page that just opened, pick a server outside your country, keep port 443, and generate the config. Then copy the whole [Interface] to [Peer] config, paste it below, and submit. Krypt waits here until you submit.\n\n" +
                       "Config site: " + RobloxBypassService.ConfigSiteUrl,
                TextWrapping = TextWrapping.Wrap,
            });
            panel.Children.Add(box);

            var dialog = new ContentDialog
            {
                Title = "Paste your WireGuard config",
                Content = panel,
                PrimaryButtonText = "Submit config",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = XamlRoot,
            };

            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return null;
            }

            text = box.Text.Trim();
            try
            {
                return RobloxBypassService.NormalizeConfig(text);
            }
            catch (Exception ex)
            {
                AppState.Current.Report("That config did not work: " + ex.Message, true);
            }
        }
    }

    private void RefreshBypassUi()
    {
        bool enabled = AppState.Current.Settings.BypassEnabled;
        bool hasConfig = RobloxBypassService.LooksValid(AppState.Current.Settings.BypassConfig);

        _loading = true;
        BypassToggle.IsOn = enabled;
        _loading = false;

        RowBypass.Description = enabled
            ? "On (experimental). Only Roblox uses your WireGuard tunnel; everything else stays direct."
            : hasConfig
                ? "Experimental. A config is saved. Turn on to route only Roblox through it."
                : "Experimental. Needs a WireGuard config. Krypt opens a free config site, then you paste the config here.";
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
