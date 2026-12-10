using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Krypt.Services;

public sealed class HudHost : IDisposable
{
    private const int SwHide = 0;
    private const int SwShowNoActivate = 4;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;

    private static readonly IntPtr HwndTopmost = new(-1);

    private const int Margin = 24;
    private const uint SpiGetWorkArea = 0x0073;

    private readonly PerfSampler _sampler;
    private readonly DispatcherQueue _queue = DispatcherQueue.GetForCurrentThread();

    private HudWindow? _window;
    private DispatcherTimer? _timer;
    private MachineStats? _last;
    private Rect _placed;
    private bool _sampling;
    private bool _running;
    private bool _visible;
    private bool _advanced;
    private int _corner;

    public HudHost(PerfSampler sampler) => _sampler = sampler;

    public bool Advanced
    {
        get => _advanced;
        set
        {
            _advanced = value;
            Post(Update);
        }
    }

    public int Corner
    {
        get => _corner;
        set
        {
            _corner = value;
            Post(Update);
        }
    }

    public bool Visible => _visible;

    public void Refresh() => Post(Update);

    public void Show()
    {
        _visible = true;
        Post(Update);
    }

    public void Hide()
    {
        _visible = false;
        Post(Update);
    }

    public void Dispose()
    {
        Post(() =>
        {
            StopTimer();

            _window?.Dispose();
            _window = null;
        });
    }

    private void Post(Action action)
    {
        if (_queue == null)
        {
            return;
        }

        if (_queue.HasThreadAccess)
        {
            action();
        }
        else
        {
            _queue.TryEnqueue(() => action());
        }
    }

    private void Update()
    {
        if (!_visible)
        {
            StopTimer();

            if (_window != null)
            {
                ShowWindow(_window.Handle, SwHide);
            }

            return;
        }

        try
        {
            HudWindow window = EnsureWindow();

            _last ??= _sampler.Sample();

            Apply(window);
            StartTimer();
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            Debug.WriteLine(ex);
        }
    }

    private void Apply(HudWindow window)
    {
        if (_last == null)
        {
            return;
        }

        Place(window);
        double scale = GetDpiForWindow(window.Handle) / 96.0;
        window.Render(_last, _advanced, scale);

        ShowWindow(window.Handle, SwShowNoActivate);
        SetWindowPos(window.Handle, HwndTopmost, 0, 0, 0, 0, SwpNoActivate | SwpNoSize | SwpNoMove);
    }

    private HudWindow EnsureWindow() => _window ??= new HudWindow();

    private void Place(HudWindow window)
    {
        IntPtr hwnd = window.Handle;
        double scale = GetDpiForWindow(hwnd) / 96.0;

        int margin = (int)Math.Round(Margin * scale);
        int width = (int)Math.Ceiling(HudWindow.WidthDip * scale);
        int height = (int)Math.Ceiling(
            window.MeasureHeightDip(_advanced, _last?.Clients.Count ?? 0) * scale);

        Rect work = WorkArea();
        int x = _corner is 1 or 3 ? work.Right - width - margin : work.Left + margin;
        int y = _corner is 2 or 3 ? work.Bottom - height - margin : work.Top + margin;

        var target = new Rect(x, y, x + width, y + height);
        if (target == _placed)
        {
            return;
        }

        _placed = target;
        SetWindowPos(hwnd, HwndTopmost, x, y, width, height, SwpNoActivate);
    }

    private static Rect WorkArea()
    {
        var rect = new Rect();
        if (SystemParametersInfo(SpiGetWorkArea, 0, ref rect, 0))
        {
            return rect;
        }

        return new Rect(0, 0, 1920, 1080);
    }

    private void StartTimer()
    {
        if (_timer == null)
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _timer.Tick += Tick;
        }

        if (!_running)
        {
            _running = true;
            _timer.Start();
        }
    }

    private void StopTimer()
    {
        if (!_running)
        {
            return;
        }

        _running = false;
        _timer?.Stop();
    }

    private async void Tick(object? sender, object e)
    {
        if (!_visible || _sampling)
        {
            return;
        }

        _sampling = true;

        try
        {
            MachineStats stats = await Task.Run(_sampler.Sample);

            _last = stats;

            if (_visible && _window != null)
            {
                Apply(_window);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
        finally
        {
            _sampling = false;
        }
    }

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, ref Rect rect, uint winIni);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect : IEquatable<Rect>
    {
        public Rect(int left, int top, int right, int bottom)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
        }

        public static bool operator ==(Rect left, Rect right) => left.Equals(right);

        public static bool operator !=(Rect left, Rect right) => !left.Equals(right);

        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public bool Equals(Rect other) =>
            Left == other.Left && Top == other.Top && Right == other.Right && Bottom == other.Bottom;

        public override bool Equals(object? obj) => obj is Rect other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Left, Top, Right, Bottom);
    }
}
