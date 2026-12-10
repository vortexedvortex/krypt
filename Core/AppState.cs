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
    public HudHost Hud { get; private set; } = null!;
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
        RefreshSpoof();
        RefreshRpc();

        StatusChanged += () => Rpc.Update(BuildRpcActivity());
        DownloadChanged += () => Rpc.Update(BuildRpcActivity());

        Guard.Enabled = Settings.Multi;
        Guard.Note += line => Report(line, false);

        if (Settings.AntiAfk)
        {
            Afk.Start();
        }

        Hud = new HudHost(Perf);
        ApplyHud();

        Installs = RobloxFinder.Find();
        Selected = PickStartupInstall();

        if (Settings.StartWithWindows)
        {
            SetStartup(true);
        }
    }

    public void ApplyHud()
    {
        Hud.Advanced = Settings.HudAdvanced;
        Hud.Corner = Settings.HudCorner;

        if (Settings.Hud)
        {
            Hud.Show();
        }
        else
        {
            Hud.Hide();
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
        string details = State switch
        {
            RunState.Starting => "Launching clients",
            RunState.Waiting => "Waiting for a client",
            RunState.Ready => ClientsLine(),
            RunState.Failed => "Nothing started",
            _ => Download != null ? "Downloading a Roblox version" : "In the launcher",
        };

        string stateLine = Download != null
            ? Download.Package + (Download.BytesPerSecond > 0
                ? $", {Download.BytesPerSecond / 1048576.0:0.#} MB/s"
                : "")
            : SelectedInstall != null
                ? $"Build {SelectedInstall.Version}"
                : "No build selected";

        return new RpcActivity
        {
            Details = details,
            State = stateLine,
            LargeText = $"Krypt {UpdateChecker.CurrentVersionText}",
            ButtonLabel = UpdateChecker.SlugConfigured(Settings.UpdateRepo) ? "Krypt on GitHub" : null,
            ButtonUrl = UpdateChecker.SlugConfigured(Settings.UpdateRepo)
                ? $"https://github.com/{Settings.UpdateRepo}"
                : null,
        };
    }

    private string ClientsLine()
    {
        int count = Perf.Sample().Clients.Count;
        return count switch
        {
            0 => "Clients running",
            1 => "1 client running",
            _ => $"{count} clients running",
        };
    }

    public void RefreshSpoof()
    {
        HardwareInfo.CpuOverride = string.IsNullOrWhiteSpace(Settings.SpoofCpu) ? null : Settings.SpoofCpu;
        HardwareInfo.GpuOverride = string.IsNullOrWhiteSpace(Settings.SpoofGpu) ? null : Settings.SpoofGpu;
        HardwareInfo.RamOverride = string.IsNullOrWhiteSpace(Settings.SpoofRam) ? null : Settings.SpoofRam;
        Hud?.Refresh();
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
        Hud.Dispose();
        Perf.Dispose();
        Guard.Dispose();
    }
}
