using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Krypt.Services;






public static class SettingsRetryWatcher
{
    private const uint BM_CLICK = 0x00F5;

    public static void Watch(int pid)
    {
        _ = Task.Run(() => Run(pid));
    }

    private static void Run(int pid)
    {
        DateTime deadline = DateTime.UtcNow.AddMinutes(30);
        int settingsClicks = 0;
        int otherClicks = 0;

        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using Process probe = Process.GetProcessById(pid);
                if (probe.HasExited)
                {
                    return;
                }
            }
            catch
            {
                return;
            }

            (IntPtr retry, bool isSettings) = FindRetryButton(pid);
            if (retry != IntPtr.Zero && PostMessage(retry, BM_CLICK, IntPtr.Zero, IntPtr.Zero))
            {
                if (isSettings)
                {
                    settingsClicks++;
                }
                else
                {
                    otherClicks++;
                }

                if (settingsClicks >= 12 && otherClicks >= 60)
                {
                    return;
                }
            }

            Thread.Sleep(1500);
        }
    }

    private static (IntPtr Retry, bool IsSettings) FindRetryButton(int pid)
    {
        (IntPtr, bool) found = (IntPtr.Zero, false);

        EnumWindowsProc onWindow = (hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out uint owner);
            if (owner != pid)
            {
                return true;
            }

            bool settingsDialog = false;
            bool joinDialog = false;
            IntPtr retry = IntPtr.Zero;

            string heading = WindowText(hwnd);
            if (heading.Contains("Join Error", StringComparison.OrdinalIgnoreCase))
            {
                joinDialog = true;
            }

            EnumWindowsProc onChild = (child, _) =>
            {
                string text = WindowText(child);
                string cls = ClassName(child);

                if (cls == "Static")
                {
                    if (text.Contains("critical settings", StringComparison.OrdinalIgnoreCase))
                    {
                        settingsDialog = true;
                    }
                    else if (text.Contains("problem reaching our servers", StringComparison.OrdinalIgnoreCase) ||
                             text.Contains("Http error has occurred", StringComparison.OrdinalIgnoreCase) ||
                             text.Contains("Join Error", StringComparison.OrdinalIgnoreCase))
                    {
                        joinDialog = true;
                    }
                }
                else if (cls == "Button" &&
                         string.Equals(text.Replace("&", "").Trim(), "Retry", StringComparison.OrdinalIgnoreCase))
                {
                    retry = child;
                }

                return true;
            };

            EnumChildWindows(hwnd, onChild, IntPtr.Zero);

            if (settingsDialog && retry != IntPtr.Zero)
            {
                found = (retry, true);
                return false;
            }

            if (joinDialog && retry != IntPtr.Zero)
            {
                found = (retry, false);
                return false;
            }

            return true;
        };

        EnumWindows(onWindow, IntPtr.Zero);
        return found;
    }

    private static string WindowText(IntPtr hwnd)
    {
        var builder = new StringBuilder(512);
        _ = GetWindowText(hwnd, builder, builder.Capacity);
        return builder.ToString();
    }

    private static string ClassName(IntPtr hwnd)
    {
        var builder = new StringBuilder(128);
        _ = GetClassName(hwnd, builder, builder.Capacity);
        return builder.ToString();
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
