using System.IO;
using System.Text.Json;

namespace Krypt.Services;

public sealed class Settings
{
    public int Count { get; set; } = 2;
    public string? ExePath { get; set; }

    public string? RddRoot { get; set; }

    public int RddParallelism { get; set; } = 12;

    public bool RddUseCache { get; set; } = true;

    public bool RddVerify { get; set; } = true;

    public string? SpoofGpu { get; set; }
    public string? SpoofCpu { get; set; }
    public string? SpoofRam { get; set; }

    public string UpdateRepo { get; set; } = "your-username/krypt";
    public bool CheckUpdates { get; set; } = true;

    public string DiscordAppId { get; set; } = "";
    public bool RpcEnabled { get; set; } = true;
    public bool Multi { get; set; } = true;
    public bool StartWithWindows { get; set; }

    public bool AntiAfk { get; set; } = true;

    public int SettleMs { get; set; } = 5000;

    public bool Hud { get; set; }
    public bool HudAdvanced { get; set; }

    public int HudCorner { get; set; }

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
                    loaded.Count = Math.Clamp(loaded.Count, 1, 10);
                    loaded.RddParallelism = Math.Clamp(loaded.RddParallelism, 1, 32);
                    loaded.SettleMs = Math.Clamp(loaded.SettleMs, 1000, 20000);
                    loaded.HudCorner = Math.Clamp(loaded.HudCorner, 0, 3);

                    Migrate(text, loaded);

                    return loaded;
                }
            }
        }
        catch
        {
        }

        return new Settings();
    }

    private static void Migrate(string text, Settings loaded)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        JsonElement root = document.RootElement;

        if (!root.TryGetProperty(nameof(Hud), out _) &&
            root.TryGetProperty("Overlay", out JsonElement show))
        {
            loaded.Hud = show.ValueKind == JsonValueKind.True;
        }

        if (!root.TryGetProperty(nameof(HudAdvanced), out _) &&
            root.TryGetProperty("OverlayAdvanced", out JsonElement advanced))
        {
            loaded.HudAdvanced = advanced.ValueKind == JsonValueKind.True;
        }

        if (!root.TryGetProperty(nameof(HudCorner), out _) &&
            root.TryGetProperty("OverlayCorner", out JsonElement corner) &&
            corner.TryGetInt32(out int value))
        {
            loaded.HudCorner = Math.Clamp(value, 0, 3);
        }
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
