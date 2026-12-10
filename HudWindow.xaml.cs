using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Krypt.Services;

namespace Krypt;

public sealed class HudWindow : IDisposable
{
    public const double WidthDip = 400;

    private const double HeroHeight = 68;
    private const double SpecRowHeight = 23;
    private const double ClientRowHeight = 21;
    private const double TopPad = 24;
    private const double BottomPad = 8;
    private const int GraphSamples = 120;

    private const uint WsExLayered = 0x00080000;
    private const uint WsExTransparent = 0x00000020;
    private const uint WsExToolWindow = 0x00000080;
    private const uint WsExNoActivate = 0x08000000;
    private const uint WsExTopmost = 0x00000008;
    private const uint WsPopup = 0x80000000;
    private const uint UlwAlpha = 0x00000002;
    private const byte AcSrcAlpha = 1;

    private static readonly Font BigFont = new("Segoe UI", 34, FontStyle.Bold, GraphicsUnit.Point);
    private static readonly Font UnitFont = new("Segoe UI", 15, FontStyle.Bold, GraphicsUnit.Point);
    private static readonly Font RowFont = new("Segoe UI", 13, FontStyle.Bold, GraphicsUnit.Point);
    private static readonly Font SpecFont = new("Segoe UI", 12, FontStyle.Regular, GraphicsUnit.Point);
    private static readonly Font SmallFont = new("Segoe UI", 10, FontStyle.Regular, GraphicsUnit.Point);

    private static readonly Brush White = new SolidBrush(Color.FromArgb(255, 255, 255, 255));
    private static readonly Brush Muted = new SolidBrush(Color.FromArgb(255, 204, 212, 224));
    private static readonly Brush Cyan = new SolidBrush(Color.FromArgb(255, 0, 255, 255));
    private static readonly Brush Green = new SolidBrush(Color.FromArgb(255, 0, 255, 0));
    private static readonly Brush Yellow = new SolidBrush(Color.FromArgb(255, 255, 255, 0));
    private static readonly Brush Red = new SolidBrush(Color.FromArgb(255, 255, 0, 0));
    private static readonly Brush AmdRed = new SolidBrush(Color.FromArgb(255, 237, 28, 36));
    private static readonly Brush NvidiaGreen = new SolidBrush(Color.FromArgb(255, 118, 185, 0));
    private static readonly Brush IntelBlue = new SolidBrush(Color.FromArgb(255, 0, 150, 255));
    private static readonly Brush Shadow = new SolidBrush(Color.FromArgb(240, 0, 0, 0));
    private static readonly Brush GraphFillBrush = new SolidBrush(Color.FromArgb(70, 0, 255, 255));
    private static readonly Pen GraphPen = new(Color.FromArgb(255, 0, 255, 255), 1.5f);
    private static readonly Pen DividerPen = new(Color.FromArgb(70, 255, 255, 255), 1f);

    private static readonly WndProcDelegate WndProcInstance = WindowProc;

    private readonly IntPtr _hwnd;
    private readonly Queue<double> _history = new();
    private bool _disposed;

    public HudWindow()
    {
        RegisterClass();
        _hwnd = CreateWindowEx(
            WsExLayered | WsExTransparent | WsExToolWindow | WsExNoActivate | WsExTopmost,
            "KryptHudOverlay", "Krypt HUD", WsPopup,
            0, 0, 10, 10, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);

        if (_hwnd == IntPtr.Zero)
        {
            throw new InvalidOperationException("HUD window creation failed: " + Marshal.GetLastWin32Error());
        }
    }

    public IntPtr Handle => _hwnd;

    public double MeasureHeightDip(bool advanced, int clientCount)
    {
        double height = TopPad + HeroHeight + SpecRowHeight * 3 + BottomPad;
        if (advanced && clientCount > 0)
        {
            height += 12 + ClientRowHeight * clientCount;
        }

        return height;
    }

    public void Render(MachineStats stats, bool advanced, double scale)
    {
        if (_disposed || _hwnd == IntPtr.Zero)
        {
            return;
        }

        GetClientRect(_hwnd, out Rectangle client);
        int width = client.Width;
        int height = client.Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        using var bitmap = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.FromArgb(205, 0, 0, 0));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform((float)scale, (float)scale);

            DrawHero(g, stats);
            DrawSpecRows(g, stats);

            if (advanced && stats.Clients.Count > 0)
            {
                DrawClients(g, stats);
            }
        }

        Present(bitmap);
    }

    private void DrawHero(Graphics g, MachineStats stats)
    {
        double y = TopPad;

        Brush bigBrush = stats.Cpu > 90 ? Red : stats.Cpu >= 55 ? Yellow : White;
        string big = $"{Math.Round(stats.Cpu):0}";
        Draw(g, big, BigFont, bigBrush, 8, y);
        float bigWidth = g.MeasureString(big, BigFont).Width;

        Draw(g, "%", UnitFont, Muted, 8 + bigWidth + 2, y + 22);
        Draw(g, "CPU all clients", SmallFont, Muted, 10, y + 52);

        string ram = $"{stats.ClientMemory / (1024.0 * 1024 * 1024):0.0} GB";
        float ramWidth = g.MeasureString(ram, UnitFont).Width;
        const double ramRight = 248;
        Draw(g, ram, UnitFont, White, ramRight - ramWidth, y + 18);
        DrawRight(g, "CLIENT RAM", SmallFont, Muted, ramRight, y + 44);

        PushGraph(g, stats.Cpu);
    }

    private void PushGraph(Graphics g, double value)
    {
        _history.Enqueue(Math.Clamp(value, 0, 100));
        while (_history.Count > GraphSamples)
        {
            _history.Dequeue();
        }

        const double x0 = 258;
        const double w = WidthDip - x0 - 8;
        const double y0 = TopPad + 6;
        const double h = 38;

        double[] samples = _history.ToArray();
        if (samples.Length == 0)
        {
            return;
        }

        var points = new PointF[samples.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            double x = samples.Length == 1 ? x0 : x0 + i * (w - 1) / (samples.Length - 1);
            double yy = y0 + h - samples[i] / 100.0 * (h - 2);
            points[i] = new PointF((float)x, (float)yy);
        }

        if (samples.Length > 1)
        {
            var fill = new PointF[samples.Length + 2];
            Array.Copy(points, fill, points.Length);
            fill[^2] = new PointF((float)(x0 + w - 1), (float)(y0 + h));
            fill[^1] = new PointF((float)x0, (float)(y0 + h));
            g.FillPolygon(GraphFillBrush, fill);
            g.DrawLines(GraphPen, points);
        }
    }

    private void DrawSpecRows(Graphics g, MachineStats stats)
    {
        double y = TopPad + HeroHeight + 4;

        string[][] rows =
        {
            new[] { "CPU", HardwareInfo.CpuName, Percent(stats.Cpu), stats.Cpu > 90 ? "red" : "green" },
            new[] { "GPU", HardwareInfo.GpuName, stats.GpuAvailable ? Percent(stats.Gpu) : "Off", stats.GpuAvailable && stats.Gpu > 90 ? "red" : "cyan" },
            new[] { "RAM", HardwareInfo.RamConfig, SystemRamPercent(stats), "white" },
        };

        for (int i = 0; i < rows.Length; i++)
        {
            string[] row = rows[i];
            Brush labelBrush = i == 2 ? White : BrandBrush(row[1]);
            Brush valueBrush = row[3] == "red" ? Red : White;

            Draw(g, row[0], RowFont, labelBrush, 8, y + 2);

            string spec = Truncate(g, row[1], SpecFont, 280);
            Draw(g, spec, SpecFont, Muted, 52, y + 4);

            DrawRight(g, row[2], RowFont, valueBrush, WidthDip - 8, y + 2);
            y += SpecRowHeight;
        }
    }

    private static Brush BrandBrush(string hardwareName)
    {
        string upper = hardwareName.ToUpperInvariant();
        if (upper.Contains("AMD") || upper.Contains("RADEON") || upper.Contains("RYZEN") ||
            upper.Contains("EPYC") || upper.Contains("THREADRIPPER") || upper.Contains("VEGA") ||
            upper.Contains("INSTINCT") || upper.Contains("FIREPRO"))
        {
            return AmdRed;
        }

        if (upper.Contains("NVIDIA") || upper.Contains("GEFORCE") || upper.Contains("TESLA") ||
            upper.Contains("QUADRO") || upper.Contains("TITAN"))
        {
            return NvidiaGreen;
        }

        if (upper.Contains("INTEL") || upper.Contains("ARC") || upper.Contains("UHD") ||
            upper.Contains("IRIS") || upper.Contains("XEON") || upper.Contains("PENTIUM") ||
            upper.Contains("CELERON") || upper.Contains("ATOM"))
        {
            return IntelBlue;
        }

        return White;
    }

    private void DrawClients(Graphics g, MachineStats stats)
    {
        double y = TopPad + HeroHeight + 4 + SpecRowHeight * 3 + 6;
        g.DrawLine(DividerPen, 8, (float)y, (float)(WidthDip - 8), (float)y);
        y += 6;

        foreach (ClientStat client in stats.Clients)
        {
            Draw(g, $"PID {client.Pid}", SpecFont, Muted, 8, y + 2);
            Brush valueBrush = client.Cpu > 90 ? Red : White;
            Draw(g, Percent(client.Cpu), RowFont, valueBrush, WidthDip - 190, y + 1);
            DrawRight(g, Size(client.Memory), RowFont, White, WidthDip - 8, y + 1);
            y += ClientRowHeight;
        }
    }

    private static void Draw(Graphics g, string text, Font font, Brush brush, double x, double y)
    {
        g.DrawString(text, font, brush, (float)x, (float)y);
    }

    private static void DrawRight(Graphics g, string text, Font font, Brush brush, double right, double y)
    {
        float width = g.MeasureString(text, font).Width;
        Draw(g, text, font, brush, right - width, y);
    }

    private static string Truncate(Graphics g, string text, Font font, double maxWidth)
    {
        if (g.MeasureString(text, font).Width <= maxWidth)
        {
            return text;
        }

        while (text.Length > 3 && g.MeasureString(text + "…", font).Width > maxWidth)
        {
            text = text[..^1];
        }

        return text + "…";
    }

    private void Present(Bitmap bitmap)
    {
        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memDc = CreateCompatibleDC(screenDc);
        IntPtr oldBitmap = SelectObject(memDc, bitmap.GetHbitmap());

        try
        {
            GetWindowRect(_hwnd, out Rectangle windowRect);
            var dst = new Point(windowRect.Left, windowRect.Top);
            var src = new Point(0, 0);
            var size = new Size(bitmap.Width, bitmap.Height);
            var blend = new BlendFunction
            {
                BlendOp = 0,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = AcSrcAlpha,
            };

            UpdateLayeredWindow(_hwnd, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, UlwAlpha);
        }
        finally
        {
            SelectObject(memDc, oldBitmap);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_hwnd != IntPtr.Zero)
        {
            DestroyWindow(_hwnd);
        }
    }

    private static string Percent(double value) => $"{Math.Round(value):0}%";

    private static string Size(long bytes) => bytes >= 1L << 30
        ? $"{bytes / (double)(1L << 30):0.0} GB"
        : $"{bytes / (double)(1L << 20):0} MB";

    private static string SystemRamPercent(MachineStats stats) =>
        stats.SystemTotal > 0 ? $"{Math.Round(stats.SystemUsed * 100.0 / stats.SystemTotal):0}%" : "";

    private static IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam) =>
        DefWindowProc(hwnd, msg, wParam, lParam);

    private static void RegisterClass()
    {
        var wc = new WndClassEx
        {
            Size = Marshal.SizeOf<WndClassEx>(),
            Style = 0,
            WindowProc = WndProcInstance,
            Instance = GetModuleHandle(null),
            ClassName = "KryptHudOverlay",
        };

        if (RegisterClassEx(ref wc) == 0)
        {
        }
    }

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public int Size;
        public uint Style;
        public WndProcDelegate? WindowProc;
        public int ClassStyle;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        public string? MenuName;
        public string ClassName;
        public IntPtr SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlendFunction
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WndClassEx windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hwnd, out Rectangle rect);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rectangle rect);

    [DllImport("user32.dll")]
    private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr destDc, ref Point destPos, ref Size frameSize,
        IntPtr sourceDc, ref Point sourcePos, int colorKey, ref BlendFunction blend, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
}
