using System.Diagnostics;
using System.IO;
using Krypt.Core;
using Krypt.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;

namespace Krypt.Pages;

public sealed partial class LaunchPage : Page, IAnchorHost
{

    private bool _loading = true;
    private bool _launching;
    private string? _pendingAnchor;

    public LaunchPage()
    {
        InitializeComponent();
        Load();
        Loaded += (_, _) => ApplyPending();
    }

    private void Load()
    {
        AppState state = AppState.Current;

        CountBox.Value = state.Settings.Count;
        MultiToggle.IsOn = state.Guard.Enabled;
        StartupToggle.IsOn = state.Settings.StartWithWindows;

        RefreshInstalls();
        UpdateLabel();
        _loading = false;
    }

    private void RefreshInstalls()
    {
        AppState state = AppState.Current;

        InstallCombo.ItemsSource = null;
        InstallCombo.ItemsSource = state.Installs;
        RefreshBuilds();

        bool any = state.Installs.Count > 0;
        InstallCombo.SelectedIndex = any ? Math.Clamp(state.Selected, 0, state.Installs.Count - 1) : -1;
        InstallCombo.IsEnabled = any;

        if (!_launching)
        {
            LaunchBtn.IsEnabled = any;
            UpdateLabel();
        }
    }

    private void RefreshBuilds()
    {
        BuildRows.Children.Clear();
        AppState state = AppState.Current;
        BuildsEmpty.Visibility = state.Installs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        for (int i = 0; i < state.Installs.Count; i++)
        {
            RobloxInstall install = state.Installs[i];
            bool selected = i == state.Selected;

            var title = new TextBlock
            {
                Text = install.Version,
                FontSize = 13,
                FontWeight = selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorPrimaryBrush"],
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var detail = new TextBlock
            {
                Text = install.Directory + ", " + install.Modified.ToLocalTime().ToString("MMM d, yyyy"),
                FontSize = 12,
                Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 2, 0, 0),
            };

            var pick = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = selected
                    ? (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["ControlFillColorSecondaryBrush"]
                    : new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(16, 10, 16, 10),
                Tag = i,
                Content = new StackPanel { Children = { title, detail } },
            };
            pick.Click += BuildRow_Click;

            var delete = new Button
            {
                VerticalAlignment = VerticalAlignment.Center,
                MinWidth = 40,
                MinHeight = 36,
                Margin = new Thickness(0, 0, 8, 0),
                Padding = new Thickness(10, 8, 10, 8),
                Tag = i,
                Content = new FontIcon { Glyph = "\uE74D" },
            };
            ToolTipService.SetToolTip(delete, "delete this version");
            delete.Click += DeleteBuild_Click;

            var row = new Grid
            {
                ColumnSpacing = 8,
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(pick, 0);
            Grid.SetColumn(delete, 1);
            row.Children.Add(pick);
            row.Children.Add(delete);
            BuildRows.Children.Add(row);

            _ = FillSizeAsync(install, detail);

            if (i < state.Installs.Count - 1)
            {
                BuildRows.Children.Add(new Rectangle
                {
                    Style = (Style)Application.Current.Resources["RowDivider"],
                });
            }
        }
    }

    private async Task FillSizeAsync(RobloxInstall install, TextBlock target)
    {
        long bytes = await Task.Run(() => RobloxFinder.GetSizeBytes(install.Directory));
        DispatcherQueue.TryEnqueue(() =>
        {
            target.Text = install.Directory + ", " +
                          install.Modified.ToLocalTime().ToString("MMM d, yyyy") + ", " +
                          RobloxFinder.FormatMb(bytes);
        });
    }

    private void BuildRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int index })
        {
            AppState.Current.Selected = index;
            AppState.Current.Save();
            RefreshInstalls();
        }
    }

    private async void DeleteBuild_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int index } || index < 0 || index >= AppState.Current.Installs.Count)
        {
            return;
        }

        AppState state = AppState.Current;
        RobloxInstall install = state.Installs[index];
        long bytes = await Task.Run(() => RobloxFinder.GetSizeBytes(install.Directory));

        bool confirmed = await ConfirmDelete.AskAsync(
            install.Version, RobloxFinder.FormatMb(bytes), state.Installs.Count == 1);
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

        state.Report($"Deleted {install.Version}.");
        RefreshInstalls();
    }

    private void UpdateLabel()
    {
        if (_launching)
        {
            return;
        }

        int count = (int)Math.Clamp(Math.Round(CountBox.Value), 1, 10);
        LaunchBtn.Content = count == 1 ? "Launch 1 client" : $"Launch {count} clients";
    }

    private void Count_Changed(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_loading)
        {
            return;
        }

        if (double.IsNaN(args.NewValue))
        {
            CountBox.Value = AppState.Current.Settings.Count;
            return;
        }

        int count = (int)Math.Clamp(Math.Round(args.NewValue), 1, 10);
        if (Math.Abs(count - args.NewValue) > 0.001)
        {
            CountBox.Value = count;
            return;
        }

        AppState.Current.Settings.Count = count;
        AppState.Current.Save();
        UpdateLabel();
    }

    private void Install_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || InstallCombo.SelectedIndex < 0)
        {
            return;
        }

        AppState.Current.Selected = InstallCombo.SelectedIndex;
        AppState.Current.Save();
    }

    private void Multi_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        AppState.Current.Guard.Enabled = MultiToggle.IsOn;
        AppState.Current.Settings.Multi = MultiToggle.IsOn;
        AppState.Current.Save();
    }

    private void Startup_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        AppState.Current.Settings.StartWithWindows = StartupToggle.IsOn;
        AppState.Current.Save();
        AppState.SetStartup(StartupToggle.IsOn);
    }

    private void Rescan_Click(object sender, RoutedEventArgs e)
    {
        AppState.Current.Rescan();
        RefreshInstalls();

        AppState.Current.Report(AppState.Current.Installs.Count switch
        {
            0 => "No installation found.",
            1 => "Found 1 installation.",
            _ => $"Found {AppState.Current.Installs.Count} installations.",
        });
    }

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker();
        picker.FileTypeFilter.Add(".exe");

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

        AppState.Current.AddInstall(file.Path);
        RefreshInstalls();
    }

    private async void Launch_Click(object sender, RoutedEventArgs e)
    {
        AppState state = AppState.Current;
        RobloxInstall? install = state.SelectedInstall;

        if (install == null)
        {
            state.Report("No installation found.", true);
            state.SetState(RunState.Failed);
            return;
        }

        if (!File.Exists(install.ExePath))
        {
            state.Report("Client file is missing.", true);
            state.SetState(RunState.Failed);
            RefreshInstalls();
            return;
        }

        int want = (int)Math.Clamp(Math.Round(CountBox.Value), 1, 32);

        _launching = true;
        LaunchBtn.IsEnabled = false;
        LaunchBtn.Content = "Launching…";
        state.SetState(RunState.Starting, want == 1 ? "1 client" : $"{want} clients");

        PruneOwned(state);

        bool foreign = AnyForeignClient(state);

        int started = 0;

        for (int i = 0; i < want; i++)
        {
            Process? client = null;

            for (int attempt = 1; attempt <= 3 && client == null; attempt++)
            {
                if (state.Guard.Enabled)
                {
                    state.Guard.Sweep(state.StartedHere.ToArray());
                }

                Process? candidate;

                try
                {
                    var psi = new ProcessStartInfo(install.ExePath)
                    {
                        WorkingDirectory = install.Directory,
                        UseShellExecute = false,
                    };

                    if (state.Settings.ProxyEnabled)
                    {
                        string proxy = $"http://127.0.0.1:{LocalConnectProxy.Instance.EnsureStarted()}";
                        psi.EnvironmentVariables["https_proxy"] = proxy;
                        psi.EnvironmentVariables["HTTPS_PROXY"] = proxy;
                        psi.EnvironmentVariables["http_proxy"] = proxy;
                        psi.EnvironmentVariables["HTTP_PROXY"] = proxy;
                        psi.EnvironmentVariables["all_proxy"] = proxy;
                        psi.EnvironmentVariables["ALL_PROXY"] = proxy;
                        psi.EnvironmentVariables["no_proxy"] = "127.0.0.1,localhost";
                        psi.EnvironmentVariables["NO_PROXY"] = "127.0.0.1,localhost";
                    }

                    candidate = Process.Start(psi);
                }
                catch (Exception ex)
                {
                    state.Report(ex.Message, true);
                    candidate = null;
                }

                if (candidate == null)
                {
                    break;
                }

                if (await PollReady(candidate))
                {
                    client = candidate;
                }
                else
                {
                    candidate.Dispose();
                }
            }

            if (client == null)
            {
                state.Report(state.Guard.Enabled && foreign
                    ? "Roblox handed this start to a window opened outside Krypt."
                    : "Nothing started.", true);
                break;
            }

            started++;
            state.StartedHere.Add(client.Id);
            SettingsRetryWatcher.Watch(client.Id);

            if (i < want - 1)
            {
                state.SetState(RunState.Waiting);
                int[] mine = state.StartedHere.ToArray();
                await Task.Run(() => state.Guard.Clear(mine, 1400));
                state.SetState(RunState.Starting, want == 1 ? "1 client" : $"{want} clients");
            }
        }

        _launching = false;
        LaunchBtn.IsEnabled = true;
        UpdateLabel();

        if (started > 0)
        {
            state.Report(started switch
            {
                1 => "Started 1 client.",
                _ => $"Started {started} clients.",
            });
        }

        state.SetState(started == 0 ? RunState.Failed : RunState.Ready,
            started switch { 0 => "", 1 => "1 client", _ => started + " clients" });
    }

    private static bool AnyForeignClient(AppState state)
    {
        try
        {
            foreach (Process process in Process.GetProcessesByName("RobloxPlayerBeta"))
            {
                using (process)
                {
                    if (!state.StartedHere.Contains(process.Id))
                    {
                        return true;
                    }
                }
            }
        }
        catch
        {
        }

        return false;
    }

    private static void PruneOwned(AppState state)
    {
        if (state.StartedHere.Count == 0)
        {
            return;
        }

        state.StartedHere.RemoveWhere(pid =>
        {
            try
            {
                using Process process = Process.GetProcessById(pid);
                return process.HasExited || process.ProcessName != "RobloxPlayerBeta";
            }
            catch
            {
                return true;
            }
        });
    }

    private static async Task<bool> PollReady(Process process)
    {
        long started = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(started).TotalMilliseconds < 4000)
        {
            if (process.HasExited)
            {
                return false;
            }

            try
            {
                if (process.MainWindowHandle != IntPtr.Zero &&
                    process.Responding &&
                    Stopwatch.GetElapsedTime(started).TotalMilliseconds >= 500)
                {
                    return true;
                }
            }
            catch
            {
                return !process.HasExited;
            }

            await Task.Delay(250);
        }

        return !process.HasExited;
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
