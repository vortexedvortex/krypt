using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Krypt.Services;

public enum FlagKind
{
    Toggle,
    Number,
    Choice,
}

public sealed class FlagDef
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required string Group { get; init; }
    public FlagKind Kind { get; init; }
    public int Min { get; init; }
    public int Max { get; init; } = int.MaxValue;
    public int[]? Allowed { get; init; }
    public string[]? Labels { get; init; }
}

/// <summary>
/// Writes Roblox client fast flags (ClientAppSettings.json) using only the keys
/// on Roblox's September 29 2025 allowlist. Unlisted keys are ignored by the
/// client, so the editor only exposes allowlisted ones. Values are written as
/// JSON strings, UTF-8 without BOM, to the shared ClientSettings folder and to
/// every installed version's ClientSettings folder. Keys the editor does not
/// manage are left untouched.
/// </summary>
public static class RobloxFlags
{
    public const string DocsAllowlistDate = "September 29, 2025";

    public static readonly IReadOnlyList<FlagDef> Catalog = new FlagDef[]
    {
        new()
        {
            Key = "DFIntDebugFRMQualityLevelOverride",
            Name = "Graphics quality level",
            Description = "Forces the in-game graphics quality level, 0 (lowest) to 21 (highest).",
            Group = "Rendering",
            Kind = FlagKind.Number,
            Min = 0,
            Max = 21,
        },
        new()
        {
            Key = "DFFlagTextureQualityOverrideEnabled",
            Name = "Override texture quality",
            Description = "Lets the texture quality value below take effect.",
            Group = "Rendering",
            Kind = FlagKind.Toggle,
        },
        new()
        {
            Key = "DFIntTextureQualityOverride",
            Name = "Texture quality",
            Description = "Forces the texture quality level. Level 3 can crash GPUs with 4 GB VRAM or less.",
            Group = "Rendering",
            Kind = FlagKind.Choice,
            Allowed = new[] { 0, 1, 2, 3 },
            Labels = new[] { "0 - Automatic", "1 - Low", "2 - Medium", "3 - High (4 GB VRAM risk)" },
        },
        new()
        {
            Key = "FIntDebugForceMSAASamples",
            Name = "Anti-aliasing samples",
            Description = "Forces MSAA. Higher values look smoother and cost FPS.",
            Group = "Rendering",
            Kind = FlagKind.Choice,
            Allowed = new[] { 1, 2, 4, 8 },
            Labels = new[] { "1 sample", "2 samples", "4 samples", "8 samples" },
        },
        new()
        {
            Key = "FFlagHandleAltEnterFullscreenManually",
            Name = "Manual Alt+Enter fullscreen",
            Description = "Toggles fullscreen with Alt+Enter instead of automatic fullscreen detection.",
            Group = "Display",
            Kind = FlagKind.Toggle,
        },
        new()
        {
            Key = "DFFlagDisableDPIScale",
            Name = "Disable DPI scaling",
            Description = "Ignores Windows display scaling; the Roblox UI renders at native size.",
            Group = "Display",
            Kind = FlagKind.Toggle,
        },
        new()
        {
            Key = "FFlagDebugGraphicsPreferD3D11",
            Name = "Prefer Direct3D 11",
            Description = "Render with Direct3D 11. Use only one render API at a time.",
            Group = "Render API",
            Kind = FlagKind.Toggle,
        },
        new()
        {
            Key = "FFlagDebugGraphicsPreferVulkan",
            Name = "Prefer Vulkan",
            Description = "Render with Vulkan. Use only one render API at a time.",
            Group = "Render API",
            Kind = FlagKind.Toggle,
        },
        new()
        {
            Key = "FFlagDebugGraphicsPreferOpenGL",
            Name = "Prefer OpenGL",
            Description = "Render with OpenGL. Use only one render API at a time.",
            Group = "Render API",
            Kind = FlagKind.Toggle,
        },
        new()
        {
            Key = "FFlagDebugSkyGray",
            Name = "Gray sky",
            Description = "Replaces the sky with plain gray. Recommended if the usual sky costs FPS for you.",
            Group = "Effects",
            Kind = FlagKind.Toggle,
        },
        new()
        {
            Key = "DFFlagDebugPauseVoxelizer",
            Name = "Pause voxelizer",
            Description = "Stops voxel building for the scene. Experimental; may help on weak CPUs.",
            Group = "Effects",
            Kind = FlagKind.Toggle,
        },
        new()
        {
            Key = "FIntFRMMinGrassDistance",
            Name = "Grass start distance",
            Description = "Distance where grass starts rendering, 0 to 1000.",
            Group = "Grass",
            Kind = FlagKind.Number,
            Min = 0,
            Max = 1000,
        },
        new()
        {
            Key = "FIntFRMMaxGrassDistance",
            Name = "Grass end distance",
            Description = "Distance where grass stops rendering, 0 to 1000. Cannot be lower than the start distance.",
            Group = "Grass",
            Kind = FlagKind.Number,
            Min = 0,
            Max = 1000,
        },
        new()
        {
            Key = "FIntGrassMovementReducedMotionFactor",
            Name = "Grass movement",
            Description = "100 keeps full grass movement, 0 turns it off.",
            Group = "Grass",
            Kind = FlagKind.Number,
            Min = 0,
            Max = 100,
        },
        new()
        {
            Key = "DFIntCSGLevelOfDetailSwitchingDistance",
            Name = "CSG detail distance",
            Description = "Default distance where CSG (union/negate) parts switch to a simpler mesh. Higher keeps detail longer.",
            Group = "CSG detail",
            Kind = FlagKind.Number,
            Min = 0,
            Max = 10000,
        },
        new()
        {
            Key = "DFIntCSGLevelOfDetailSwitchingDistanceL12",
            Name = "CSG detail distance L1 to L2",
            Description = "Switching distance between CSG detail level 1 and 2, 0 to 10000.",
            Group = "CSG detail",
            Kind = FlagKind.Number,
            Min = 0,
            Max = 10000,
        },
        new()
        {
            Key = "DFIntCSGLevelOfDetailSwitchingDistanceL23",
            Name = "CSG detail distance L2 to L3",
            Description = "Switching distance between CSG detail level 2 and 3, 0 to 10000.",
            Group = "CSG detail",
            Kind = FlagKind.Number,
            Min = 0,
            Max = 10000,
        },
        new()
        {
            Key = "DFIntCSGLevelOfDetailSwitchingDistanceL34",
            Name = "CSG detail distance L3 to L4",
            Description = "Switching distance between CSG detail level 3 and 4, 0 to 10000.",
            Group = "CSG detail",
            Kind = FlagKind.Number,
            Min = 0,
            Max = 10000,
        },
    };

    private static readonly string[] RenderApiKeys =
    {
        "FFlagDebugGraphicsPreferD3D11",
        "FFlagDebugGraphicsPreferVulkan",
        "FFlagDebugGraphicsPreferOpenGL",
    };

    private static string LocalRoblox =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox");

    public static string GlobalPath => Path.Combine(LocalRoblox, "ClientSettings", "ClientAppSettings.json");

    public static IReadOnlyList<string> TargetPaths()
    {
        var paths = new List<string> { GlobalPath };

        foreach (RobloxInstall install in RobloxFinder.Find())
        {
            string path = Path.Combine(install.Directory, "ClientSettings", "ClientAppSettings.json");
            if (!paths.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                paths.Add(path);
            }
        }

        return paths;
    }

    public static Dictionary<string, string> Load()
    {
        List<string> paths = TargetPaths().ToList();

        foreach (string path in paths)
        {
            Dictionary<string, string>? values = ReadFile(path);
            if (values != null)
            {
                return values;
            }
        }

        return new Dictionary<string, string>(StringComparer.Ordinal);
    }

    public static Dictionary<string, string> Preset()
    {
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["DFIntDebugFRMQualityLevelOverride"] = "4",
            ["FIntFRMMinGrassDistance"] = "100",
            ["FIntFRMMaxGrassDistance"] = "200",
            ["FIntGrassMovementReducedMotionFactor"] = "0",
        };
    }

    public static string? Validate(IReadOnlyDictionary<string, string> selected)
    {
        foreach (FlagDef def in Catalog)
        {
            if (!selected.TryGetValue(def.Key, out string? raw) || raw == null)
            {
                continue;
            }

            if (def.Kind == FlagKind.Toggle)
            {
                if (raw != "true" && raw != "false")
                {
                    return $"{def.Name}: expected true or false.";
                }

                continue;
            }

            if (!int.TryParse(raw, out int value))
            {
                return $"{def.Name}: enter a whole number.";
            }

            if (value < def.Min || value > def.Max)
            {
                return $"{def.Name}: must be between {def.Min} and {def.Max}.";
            }

            if (def.Allowed != null && !def.Allowed.Contains(value))
            {
                return $"{def.Name}: choose one of {string.Join(", ", def.Allowed)}.";
            }
        }

        int renderApis = RenderApiKeys.Count(k => selected.TryGetValue(k, out string? v) && v == "true");
        if (renderApis > 1)
        {
            return "Render API: pick only one of Direct3D 11, Vulkan or OpenGL.";
        }

        if (selected.TryGetValue("FIntFRMMinGrassDistance", out string? minRaw) &&
            selected.TryGetValue("FIntFRMMaxGrassDistance", out string? maxRaw) &&
            int.TryParse(minRaw, out int min) && int.TryParse(maxRaw, out int max) &&
            min > max)
        {
            return "Grass: the start distance cannot be greater than the end distance.";
        }

        return null;
    }

    public static string BuildPreview(IReadOnlyDictionary<string, string> selected)
    {
        var ordered = new JsonObject();
        foreach (FlagDef def in Catalog)
        {
            if (selected.TryGetValue(def.Key, out string? value) && value != null)
            {
                ordered[def.Key] = value;
            }
        }

        return Serialize(ordered);
    }

    public static (bool Ok, string Message) Save(IReadOnlyDictionary<string, string> selected)
    {
        string? error = Validate(selected);
        if (error != null)
        {
            return (false, error);
        }

        IReadOnlyList<string> paths = TargetPaths();
        int written = 0;
        var failed = new List<string>();

        foreach (string path in paths)
        {
            try
            {
                JsonObject root = ReadObject(path) ?? new JsonObject();

                foreach (FlagDef def in Catalog)
                {
                    root.Remove(def.Key);
                    if (selected.TryGetValue(def.Key, out string? value) && value != null)
                    {
                        root[def.Key] = value;
                    }
                }

                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, Serialize(root), new UTF8Encoding(false));
                written++;
            }
            catch (Exception ex)
            {
                failed.Add($"{Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(path)))}: {ex.Message}");
            }
        }

        if (failed.Count > 0)
        {
            return (false, $"Saved to {written} of {paths.Count} files. Failed: {string.Join("; ", failed)}");
        }

        int count = Catalog.Count(def => selected.ContainsKey(def.Key));
        return (true, count == 0
            ? $"Cleared Krypt-managed flags in {written} files. Relaunch Roblox to apply."
            : $"Saved {count} flags to {written} files. Relaunch Roblox to apply.");
    }

    private static string Serialize(JsonObject root)
    {
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";
    }

    private static JsonObject? ReadObject(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            string text = File.ReadAllText(path);
            return JsonNode.Parse(text) as JsonObject;
        }
        catch (JsonException)
        {
            string backup = path + ".bak";
            try
            {
                File.Copy(path, backup, overwrite: true);
            }
            catch
            {
            }

            return null;
        }
    }

    private static Dictionary<string, string>? ReadFile(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
            {
                string? value = prop.Value.ValueKind switch
                {
                    JsonValueKind.String => prop.Value.GetString(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    JsonValueKind.Number => prop.Value.GetRawText(),
                    _ => null,
                };

                if (value != null)
                {
                    values[prop.Name] = value;
                }
            }

            return values;
        }
        catch
        {
            return null;
        }
    }
}
