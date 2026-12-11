using System.Diagnostics;
using Krypt.Controls;
using Krypt.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;

namespace Krypt.Pages;

public sealed partial class InstancesPage : Page, IAnchorHost
{
    private readonly DispatcherTimer _tick = new();
    private string? _pendingAnchor;

    public InstancesPage()
    {
        InitializeComponent();

        _tick.Interval = TimeSpan.FromSeconds(1);
        _tick.Tick += (_, _) => Refresh();

        Loaded += (_, _) =>
        {
            Refresh();
            _tick.Start();
            ApplyPending();
        };

        Unloaded += (_, _) => _tick.Stop();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => Refresh();

    private void Refresh()
    {
        Process[] clients = Process.GetProcessesByName("RobloxPlayerBeta");

        Rows.Children.Clear();
        Empty.Visibility = clients.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        Array.Sort(clients, (a, b) => a.Id.CompareTo(b.Id));

        for (int i = 0; i < clients.Length; i++)
        {
            Process client = clients[i];
            int pid = client.Id;

            if (i > 0)
            {
                Rows.Children.Add(new Rectangle
                {
                    Style = (Style)Application.Current.Resources["RowDivider"],
                });
            }

            Rows.Children.Add(BuildRow(client, pid));
        }

        foreach (Process client in clients)
        {
            client.Dispose();
        }
    }

    private SettingsRow BuildRow(Process client, int pid)
    {
        string started = "Unknown";
        try
        {
            started = client.StartTime.ToString("t");
        }
        catch
        {
        }

        string detail = $"PID {pid}. Started {started}.";
        if (AppState.Current.StartedHere.Contains(pid))
        {
            detail = $"PID {pid}. Started {started}. Launched from here.";
        }

        var close = new Button { Content = "Close", VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(close, "closes this one");
        close.Click += (_, _) => Close(pid);

        var row = new SettingsRow
        {
            Icon = "\uE71D",
            Title = "Roblox Player",
            Description = detail,
            Body = close,
        };

        ToolTipService.SetToolTip(row, "one of the clients it can see");
        return row;
    }

    private void Close(int pid)
    {
        try
        {
            using Process client = Process.GetProcessById(pid);
            client.Kill();
            AppState.Current.Report($"Closed {pid}.");
        }
        catch (Exception ex)
        {
            AppState.Current.Report(ex.Message, true);
        }

        Refresh();
    }

    private void CloseAll_Click(object sender, RoutedEventArgs e)
    {
        Process[] clients = Process.GetProcessesByName("RobloxPlayerBeta");
        int closed = 0;

        foreach (Process client in clients)
        {
            try
            {
                client.Kill();
                closed++;
            }
            catch
            {
            }
            finally
            {
                client.Dispose();
            }
        }

        AppState.Current.Report(closed switch
        {
            0 => "Nothing to close.",
            1 => "Closed 1 client.",
            _ => $"Closed {closed} clients.",
        });

        Refresh();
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
