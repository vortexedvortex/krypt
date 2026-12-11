using Krypt.Controls;
using Krypt.Core;
using Krypt.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Krypt.Pages;

public sealed partial class PerformancePage : Page, IAnchorHost
{
    private readonly DispatcherTimer _tick = new();
    private readonly Dictionary<int, Handles> _rows = new();
    private readonly List<int> _shape = new();

    private string? _pendingAnchor;
    private bool _sampling;
    private bool _loading = true;

    private sealed class Handles
    {
        public SettingsRow Row = null!;
        public TextBlock Body = null!;
    }

    public PerformancePage()
    {
        InitializeComponent();

        MemoryGuardCheckBox.IsChecked = AppState.Current.Settings.MemoryGuardEnabled;
        MemoryGuardBox.Value = AppState.Current.Settings.MemoryGuardMb;
        _loading = false;
        RefreshMemoryGuardUi();

        _tick.Interval = TimeSpan.FromSeconds(1);
        _tick.Tick += async (_, _) => await Sample();

        Loaded += async (_, _) =>
        {
            await Sample();
            _tick.Start();
            ApplyPending();
        };

        Unloaded += (_, _) => _tick.Stop();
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

            Apply(stats);
            SampleTime.Text = DateTime.Now.ToString("t");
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

    private void Apply(MachineStats stats)
    {
        Empty.Visibility = stats.Clients.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        bool rebuild = stats.Clients.Count != _shape.Count;

        if (!rebuild)
        {
            for (int i = 0; i < stats.Clients.Count; i++)
            {
                if (stats.Clients[i].Pid != _shape[i])
                {
                    rebuild = true;
                    break;
                }
            }
        }

        if (rebuild)
        {
            _rows.Clear();
            Rows.Children.Clear();
            _shape.Clear();

            for (int i = 0; i < stats.Clients.Count; i++)
            {
                ClientStat client = stats.Clients[i];
                _shape.Add(client.Pid);

                if (i > 0)
                {
                    Rows.Children.Add(new Rectangle
                    {
                        Style = (Style)Application.Current.Resources["RowDivider"],
                    });
                }

                Handles handles = Build(client);
                handles.Body.Text = Signature(client, stats.GpuAvailable);
                _rows[client.Pid] = handles;
                Rows.Children.Add(handles.Row);
            }
        }
        else
        {
            foreach (ClientStat client in stats.Clients)
            {
                if (_rows.TryGetValue(client.Pid, out Handles? handles))
                {
                    handles.Body.Text = Signature(client, stats.GpuAvailable);
                }
            }
        }

        CpuValue.Text = $"{stats.Cpu:0}%";
        GpuValue.Text = !stats.GpuAvailable ? "Off" : $"{Math.Clamp(stats.Clients.Sum(c => c.Gpu), 0, 100):0}%";
        ClientValue.Text = stats.Clients.Count.ToString();

        ClientMemory.Text = Size(stats.ClientMemory);
        SystemMemory.Text = stats.SystemTotal <= 0
            ? "Unavailable"
            : $"{stats.SystemUsed / (double)(1L << 30):0.0} GB of {stats.SystemTotal / (double)(1L << 30):0.0} GB";
        KryptMemory.Text = Size(stats.KryptMemory);
    }

    private static Handles Build(ClientStat client)
    {
        var body = new TextBlock
        {
            Text = "(reading)",
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
        };

        var row = new SettingsRow
        {
            Icon = "\uE71D",
            Title = "Roblox Player",
            Description = $"PID {client.Pid}",
            Body = body,
        };

        return new Handles { Row = row, Body = body };
    }

    private static string Signature(ClientStat client, bool gpu)
    {
        string gpuText = gpu ? $"{client.Gpu:0}% GPU" : "GPU off";
        return $"{client.Cpu:0.0}% CPU, {gpuText}, {Size(client.Memory)}";
    }

    private static string Size(long bytes) => bytes >= 1L << 30
        ? $"{bytes / (double)(1L << 30):0.00} GB"
        : $"{bytes / (double)(1L << 20):N0} MB";

    private void MemoryGuardEnabled_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        bool enabled = MemoryGuardCheckBox.IsChecked == true;
        var settings = AppState.Current.Settings;
        settings.MemoryGuardEnabled = enabled;
        settings.MemoryGuardMb = enabled ? Math.Max(settings.MemoryGuardMb, 512) : 0;

        _loading = true;
        MemoryGuardBox.Value = settings.MemoryGuardMb;
        _loading = false;

        AppState.Current.Save();
        AppState.Current.RefreshMemoryGuard();
        RefreshMemoryGuardUi();
    }

    private void RefreshMemoryGuardUi()
    {
        bool enabled = MemoryGuardCheckBox.IsChecked == true;
        MemoryGuardBox.IsEnabled = enabled;
        bool on = enabled && AppState.Current.Settings.MemoryGuardMb >= 512;
        RowMemoryGuard.IconForeground = new SolidColorBrush(on
            ? Windows.UI.Color.FromArgb(255, 72, 199, 120)
            : Windows.UI.Color.FromArgb(255, 229, 72, 77));
    }

    private void MemoryGuard_Changed(object sender, NumberBoxValueChangedEventArgs e)
    {
        if (_loading || double.IsNaN(e.NewValue) || !AppState.Current.Settings.MemoryGuardEnabled)
        {
            return;
        }

        int value = (int)Math.Clamp(Math.Round(e.NewValue), 512, 32768);
        if (value != (int)Math.Round(e.NewValue))
        {
            _loading = true;
            MemoryGuardBox.Value = value;
            _loading = false;
        }

        AppState.Current.Settings.MemoryGuardMb = value;
        AppState.Current.Save();
        AppState.Current.RefreshMemoryGuard();
        RefreshMemoryGuardUi();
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
