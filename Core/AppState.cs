using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Krypt.Services;

namespace Krypt.Core;

public enum RunState
{
    Idle,
    Starting,
    Waiting,
    Ready,
    Failed,
}

public sealed class AppState
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "Krypt";

    public static AppState Current { get; } = new();

    public Settings Settings { get; private set; } = new();
    public SingletonGuard Guard { get; } = new();
    public AfkGuard Afk { get; } = new();
    public PerfSampler Perf { get; } = new();
    public DiscordRpc Rpc { get; } = new();
    public List<RobloxInstall> Installs { get; private set; } = new();
    public HashSet<int> StartedHere { get; } = new();

    private readonly Dictionary<int, long> _wsCapped = new();
    private readonly Dictionary<int, DateTime> _lastTrim = new();
    private Timer? _memoryTimer;

    public event Action<string, bool>? Note;

    public event Action? StatusChanged;

    public RddProgress? Download { get; private set; }

    public event Action? DownloadChanged;

    public event Action? CancelDownloadRequested;

    public void RequestCancelDownload() => CancelDownloadRequested?.Invoke();

    public void SetDownload(RddProgress? progress)
    {
        Download = progress;
        DownloadChanged?.Invoke();
    }

    public RunState State { get; private set; } = RunState.Idle;

    public string StateDetail { get; private set; } = "";

    public void SetState(RunState state, string detail = "")
    {
        State = state;
        StateDetail = detail;
        StatusChanged?.Invoke();
    }

    public int Selected { get; set; }

    public RobloxInstall? SelectedInstall =>
        Selected >= 0 && Selected < Installs.Count ? Installs[Selected] : null;

    public void Initialize()
    {
        Settings = Settings.Load();
        RefreshRpc();

        StatusChanged += () => Rpc.Update(BuildRpcActivity());
        DownloadChanged += () => Rpc.Update(BuildRpcActivity());

        Guard.Enabled = Settings.Multi;
        Guard.Note += line => Report(line, false);

        if (Settings.AntiAfk)
        {
            Afk.Start();
        }

        if (Settings.BypassEnabled && !string.IsNullOrWhiteSpace(Settings.BypassConfig))
        {
            _ = RestoreBypassAsync();
        }

        Installs = RobloxFinder.Find();
        Selected = PickStartupInstall();

        if (Settings.StartWithWindows)
        {
            SetStartup(true);
        }

        _memoryTimer = new Timer(_ => TrimGuardClients(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10));
    }




    public void RefreshMemoryGuard()
    {
        if (Settings.EffectiveMemoryGuardMb > 0)
        {
            return;
        }

        foreach (int pid in _wsCapped.Keys.ToList())
        {
            ClearWorkingSetCap(pid);
        }

        _wsCapped.Clear();
    }

    private void TrimGuardClients()
    {
        try
        {
            foreach (int pid in StartedHere.ToArray())
            {
                bool alive;
                try
                {
                    using Process probe = Process.GetProcessById(pid);
                    alive = !probe.HasExited;
                }
                catch
                {
                    alive = false;
                }

                if (!alive)
                {
                    StartedHere.Remove(pid);
                    _wsCapped.Remove(pid);
                    _lastTrim.Remove(pid);
                }
            }

            int limitMb = Settings.EffectiveMemoryGuardMb;
            if (limitMb <= 0)
            {
                return;
            }

            long target = (long)limitMb * 1024 * 1024;

            foreach (int pid in StartedHere.ToArray())
            {
                try
                {
                    using Process client = Process.GetProcessById(pid);
                    if (client.HasExited)
                    {
                        continue;
                    }

                    if (!_wsCapped.TryGetValue(pid, out long applied) || applied != target)
                    {
                        IntPtr handle = OpenProcess(ProcessSetQuota | ProcessQueryInformation, false, pid);
                        if (handle != IntPtr.Zero)
                        {
                            try
                            {
                                if (SetProcessWorkingSetSizeEx(handle, (IntPtr)(target / 4), (IntPtr)target, QuotaHardWsMaxEnable))
                                {
                                    _wsCapped[pid] = target;
                                }
                            }
                            finally
                            {
                                CloseHandle(handle);
                            }
                        }
                    }

                    bool cooledDown = !_lastTrim.TryGetValue(pid, out DateTime last) ||
                                       DateTime.UtcNow - last > TimeSpan.FromSeconds(30);
                    if (client.WorkingSet64 > target * 5 / 4 && cooledDown)
                    {
                        IntPtr handle = OpenProcess(ProcessSetQuota | ProcessQueryInformation, false, pid);
                        if (handle != IntPtr.Zero)
                        {
                            try
                            {
                                EmptyWorkingSet(handle);
                                _lastTrim[pid] = DateTime.UtcNow;
                            }
                            finally
                            {
                                CloseHandle(handle);
                            }
                        }
                    }
                }
                catch
                {
                }
            }
        }
        catch
        {
        }
    }

    private static void ClearWorkingSetCap(int pid)
    {
        IntPtr handle = OpenProcess(ProcessSetQuota | ProcessQueryInformation, false, pid);
        if (handle == IntPtr.Zero)
        {
            return;
        }

        try
        {
            SetProcessWorkingSetSizeEx(handle, (IntPtr)(-1), (IntPtr)(-1), QuotaHardWsMaxDisable);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private const uint ProcessSetQuota = 0x0100;
    private const uint ProcessQueryInformation = 0x0400;
    private const uint QuotaHardWsMaxEnable = 0x00000008;
    private const uint QuotaHardWsMaxDisable = 0x00000002;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSizeEx(IntPtr process, IntPtr minimumWorkingSetSize, IntPtr maximumWorkingSetSize, uint flags);

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool EmptyWorkingSet(IntPtr process);

    private async Task RestoreBypassAsync()
    {
        try
        {
            (bool ok, string message) = await RobloxBypassService.ApplyAsync(Settings.BypassConfig);
            if (!ok)
            {
                Report("Bypass did not reconnect: " + message, true);
            }
        }
        catch (Exception ex)
        {
            Report("Bypass did not reconnect: " + ex.Message, true);
        }
    }

    public void Rescan()
    {
        string? current = SelectedInstall?.ExePath;
        Installs = RobloxFinder.Find();

        Selected = 0;
        if (current != null)
        {
            int index = Installs.FindIndex(x => string.Equals(x.ExePath, current, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                Selected = index;
            }
        }

        Settings.ExePath = SelectedInstall?.ExePath;
        Settings.Save();
    }

    public string? DeleteInstall(RobloxInstall install)
    {
        foreach (Process client in Process.GetProcessesByName("RobloxPlayerBeta"))
        {
            using (client)
            {
                try
                {
                    if (string.Equals(client.MainModule?.FileName, install.ExePath, StringComparison.OrdinalIgnoreCase))
                    {
                        return "A client is using this version. Close it first.";
                    }
                }
                catch
                {
                }
            }
        }

        int index = Installs.FindIndex(x => string.Equals(x.ExePath, install.ExePath, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return "That version is not in the install list anymore.";
        }

        try
        {
            if (Directory.Exists(install.Directory))
            {
                Directory.Delete(install.Directory, recursive: true);
            }
        }
        catch (Exception ex)
        {
            return ex.Message;
        }

        Installs.RemoveAt(index);
        if (Selected > index)
        {
            Selected--;
        }

        if (Selected >= Installs.Count)
        {
            Selected = Math.Max(0, Installs.Count - 1);
        }

        Save();
        return null;
    }

    public void AddInstall(string exePath)
    {
        string full = Path.GetFullPath(exePath);
        int index = Installs.FindIndex(x => string.Equals(x.ExePath, full, StringComparison.OrdinalIgnoreCase));

        if (index < 0)
        {
            string dir = Path.GetDirectoryName(full) ?? "";
            DateTime stamp;
            try
            {
                stamp = File.GetLastWriteTimeUtc(full);
            }
            catch
            {
                stamp = DateTime.MinValue;
            }

            Installs.Insert(0, new RobloxInstall
            {
                ExePath = full,
                Directory = dir,
                Version = Path.GetFileName(dir).Replace("version-", "", StringComparison.OrdinalIgnoreCase),
                Modified = stamp,
            });

            index = 0;
        }

        Selected = index;
        Save();
    }

    private int PickStartupInstall()
    {
        if (!string.IsNullOrEmpty(Settings.ExePath))
        {
            int index = Installs.FindIndex(x => string.Equals(x.ExePath, Settings.ExePath, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                return index;
            }
        }

        return 0;
    }

    public void Save()
    {
        Settings.ExePath = SelectedInstall?.ExePath;
        Settings.Save();
    }

    public void ApplyAppearance()
    {
        if (App.Host is MainWindow window)
        {
            window.ApplyAppearance();
        }
    }

    public void RefreshRpc()
    {
        Rpc.AppId = Settings.DiscordAppId;
        if (Settings.RpcEnabled && Rpc.IsConfigured)
        {
            Rpc.Start();
            Rpc.Update(BuildRpcActivity());
        }
        else
        {
            Rpc.Stop();
        }
    }

    private RpcActivity BuildRpcActivity()
    {
        return new RpcActivity
        {
            Details = ClientsLine(),
            State = "",
            LargeImage = "kryptlogo",
            LargeText = "",
        };
    }

    private int _clientCount;

    public void SetClientCount(int count) => _clientCount = count;

    private string ClientsLine()
    {
        return _clientCount switch
        {
            0 => "No clients running",
            1 => "1 client running",
            _ => $"{_clientCount} clients running",
        };
    }



    public void Report(string message, bool error = false) => Note?.Invoke(message, error);

    public static void SetStartup(bool on)
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (on)
            {
                string? exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe))
                {
                    key.SetValue(RunValue, "\"" + exe + "\"");
                }
            }
            else
            {
                key.DeleteValue(RunValue, false);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }

    public void Shutdown()
    {
        Settings.Multi = Guard.Enabled;
        Save();

        _memoryTimer?.Dispose();
        Afk.Dispose();
        Rpc.Dispose();
        Perf.Dispose();
        Guard.Dispose();
    }
}
