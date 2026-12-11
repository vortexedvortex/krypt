using System.Diagnostics;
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

    public event Action<string, bool>? Note;

    public event Action? StatusChanged;

    public RddProgress? Download { get; private set; }

    public event Action? DownloadChanged;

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

        Installs = RobloxFinder.Find();
        Selected = PickStartupInstall();

        if (Settings.StartWithWindows)
        {
            SetStartup(true);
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

        Afk.Dispose();
        Rpc.Dispose();
        Perf.Dispose();
        Guard.Dispose();
    }
}
