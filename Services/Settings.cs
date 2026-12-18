using System.IO;
using System.Text.Json;

namespace Krypt.Services;

public sealed class Settings
{
    public int Count { get; set; } = 2;

    public int MemoryGuardMb { get; set; }

    public bool MemoryGuardEnabled { get; set; }

    public bool ProxyEnabled { get; set; }

    public bool BypassEnabled { get; set; }

    public string BypassConfig { get; set; } = "";

    public string HomeBackgroundKind { get; set; } = "";

    public string HomeBackgroundFile { get; set; } = "";

    public int EffectiveMemoryGuardMb => MemoryGuardEnabled ? Math.Clamp(MemoryGuardMb, 512, 32768) : 0;
    public string? ExePath { get; set; }

    public string? RddRoot { get; set; }

    public int RddParallelism { get; set; } = 16;

    public bool RddUseCache { get; set; } = true;

    public bool RddVerify { get; set; } = true;

    public string UpdateRepo { get; set; } = "vortexedvortex/krypt";
    public bool CheckUpdates { get; set; } = true;

    public string DiscordAppId { get; set; } = "1580630708156899471";
    public bool RpcEnabled { get; set; } = true;

    public bool Multi { get; set; } = true;
    public bool StartWithWindows { get; set; }

    public bool AntiAfk { get; set; } = true;

    public string FlagsJson { get; set; } = "";

    private static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KryptLauncher");

    private static string FilePath => Path.Combine(Folder, "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                string text = File.ReadAllText(FilePath);
                Settings? loaded = JsonSerializer.Deserialize<Settings>(text);

                if (loaded != null)
                {
                    loaded.Count = Math.Clamp(loaded.Count, 1, 32);
                    loaded.MemoryGuardMb = Math.Clamp(loaded.MemoryGuardMb, 0, 32768);
                    if (loaded.MemoryGuardEnabled && loaded.MemoryGuardMb < 512)
                    {
                        loaded.MemoryGuardMb = 512;
                    }
                    loaded.RddParallelism = Math.Clamp(loaded.RddParallelism, 1, 32);

                    return loaded;
                }
            }
        }
        catch
        {
        }

        return new Settings();
    }



    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
        }
    }
}
