using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;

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
    public required string Sample { get; init; }

    public override string ToString() => Name;
}

public sealed class FlagAnalysis
{
    public bool Ok { get; set; }
    public string? Error { get; set; }
    public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);
    public List<string> UnknownKeys { get; } = new();
    public List<string> Invalid { get; } = new();
    public JsonObject Extras { get; } = new();
}

public sealed class FlagCheck
{
    public bool Valid { get; init; }
    public string? Error { get; init; }
    public string? Warning { get; init; }
    public required FlagAnalysis Analysis { get; init; }
}

public static class RobloxFlags
{
    public const string AllowlistUpdated = "December 2026";

    public static readonly IReadOnlyList<FlagDef> Catalog = new FlagDef[]
    {
        new()
        {
            Key = "DFIntDebugFRMQualityLevelOverride",
            Name = "Graphics quality level",
            Description = "Locks graphics quality to a fixed level. 0 turns the override off and lets the in-game Graphics Quality slider work. 1 is the lowest, 21 is the highest.",
            Group = "Quality",
            Kind = FlagKind.Number,
            Min = 0,
            Max = 21,
            Sample = "4",
        },
        new()
        {
            Key = "FIntDebugForceMSAASamples",
            Name = "Anti-aliasing (MSAA)",
            Description = "Forces MSAA anti-aliasing samples. Higher values smooth edges more and cost more FPS. 0 or 1 turns it off. 8 can break viewport frames that show 3D models inside GUIs, so 4 is the safe max.",
            Group = "Quality",
            Kind = FlagKind.Choice,
            Allowed = new[] { 0, 1, 2, 4, 8 },
            Labels = new[] { "0 (off)", "1x (off)", "2x", "4x", "8x (can break viewports)" },
            Sample = "4",
        },
        new()
        {
            Key = "DFFlagTextureQualityOverrideEnabled",
            Name = "Override texture quality",
            Description = "Turns on the texture quality setting below. Off keeps the game's own texture setting.",
            Group = "Textures",
            Kind = FlagKind.Toggle,
            Sample = "True",
        },
        new()
        {
            Key = "DFIntTextureQualityOverride",
            Name = "Texture quality",
            Description = "Sets texture quality when the override above is on. 0 is the lowest. 3 is the max, uses the most graphics memory, and can crash cards with 4 GB or less.",
            Group = "Textures",
            Kind = FlagKind.Choice,
            Allowed = new[] { 0, 1, 2, 3 },
            Labels = new[] { "0 - Lowest", "1 - Low", "2 - Medium", "3 - Max" },
            Sample = "1",
        },
        new()
        {
            Key = "DFIntCSGLevelOfDetailSwitchingDistance",
            Name = "Mesh detail distance",
            Description = "How far detailed union and mesh models stay detailed. Lower values swap to simpler shapes sooner for more FPS.",
            Group = "Mesh detail",
            Kind = FlagKind.Number,
            Min = 0,
            Max = 10000,
            Sample = "100",
        },
        new()
        {
            Key = "DFIntCSGLevelOfDetailSwitchingDistanceL12",
            Name = "Mesh detail distance L12",
            Description = "Detail switch distance for the first mesh detail step. Lower values mean simpler models sooner.",
            Group = "Mesh detail",
            Kind = FlagKind.Number,
            Min = 0,
            Max = 10000,
            Sample = "100",
        },
        new()
        {
            Key = "DFIntCSGLevelOfDetailSwitchingDistanceL23",
            Name = "Mesh detail distance L23",
            Description = "Detail switch distance for the second mesh detail step. Lower values mean simpler models sooner.",
            Group = "Mesh detail",
            Kind = FlagKind.Number,
            Min = 0,
            Max = 10000,
            Sample = "100",
        },
        new()
        {
            Key = "DFIntCSGLevelOfDetailSwitchingDistanceL34",
            Name = "Mesh detail distance L34",
            Description = "Detail switch distance for the third mesh detail step. Lower values mean simpler models sooner.",
            Group = "Mesh detail",
            Kind = FlagKind.Number,
            Min = 0,
            Max = 10000,
            Sample = "100",
        },
        new()
        {
            Key = "FIntFRMMinGrassDistance",
            Name = "Grass start distance",
            Description = "Distance in studs where terrain grass starts to show.",
            Group = "Grass",
            Kind = FlagKind.Number,
            Min = 0,
            Max = 1000,
            Sample = "0",
        },
        new()
        {
            Key = "FIntFRMMaxGrassDistance",
            Name = "Grass end distance",
            Description = "Distance in studs where terrain grass stops. 0 turns grass off. Cannot be lower than the grass start distance.",
            Group = "Grass",
            Kind = FlagKind.Number,
            Min = 0,
            Max = 1000,
            Sample = "200",
        },
        new()
        {
            Key = "FIntGrassMovementReducedMotionFactor",
            Name = "Grass movement",
            Description = "How much terrain grass sways. 0 stops grass movement, 100 keeps the full movement.",
            Group = "Grass",
            Kind = FlagKind.Number,
            Min = 0,
            Max = 100,
            Sample = "0",
        },
        new()
        {
            Key = "FFlagDebugSkyGray",
            Name = "Gray sky",
            Description = "Replaces the sky with flat gray and removes stars. Saves GPU time on sky effects.",
            Group = "Sky and lighting",
            Kind = FlagKind.Toggle,
            Sample = "True",
        },
        new()
        {
            Key = "DFFlagDebugPauseVoxelizer",
            Name = "Pause voxelizer",
            Description = "Stops voxel lighting updates. Can save CPU time on weak PCs, and can break shadows in older lighting modes.",
            Group = "Sky and lighting",
            Kind = FlagKind.Toggle,
            Sample = "True",
        },
        new()
        {
            Key = "FFlagHandleAltEnterFullscreenManually",
            Name = "Manual Alt+Enter fullscreen",
            Description = "Lets Roblox handle Alt+Enter fullscreen instead of Windows. Leave it alone if Alt+Enter already works for you.",
            Group = "Display",
            Kind = FlagKind.Toggle,
            Sample = "True",
        },
        new()
        {
            Key = "DFFlagDisableDPIScale",
            Name = "Disable DPI scaling",
            Description = "Ignores Windows display scaling so Roblox draws at native pixels. Can make the UI smaller on scaled displays.",
            Group = "Display",
            Kind = FlagKind.Toggle,
            Sample = "True",
        },
        new()
        {
            Key = "FFlagDebugGraphicsPreferD3D11",
            Name = "Prefer Direct3D 11",
            Description = "Tries to use Direct3D 11, the Windows default. Pick at most one render API flag.",
            Group = "Render API",
            Kind = FlagKind.Toggle,
            Sample = "True",
        },
        new()
        {
            Key = "FFlagDebugGraphicsPreferVulkan",
            Name = "Prefer Vulkan",
            Description = "Tries to use Vulkan. Pick at most one render API flag. Can cause a black screen on some drivers.",
            Group = "Render API",
            Kind = FlagKind.Toggle,
            Sample = "True",
        },
        new()
        {
            Key = "FFlagDebugGraphicsPreferOpenGL",
            Name = "Prefer OpenGL",
            Description = "Tries to use OpenGL. Pick at most one render API flag. Can cause a black screen on some drivers.",
            Group = "Render API",
            Kind = FlagKind.Toggle,
            Sample = "True",
        },
    };

    private static readonly string[] RenderApiKeys =
    {
        "FFlagDebugGraphicsPreferD3D11",
        "FFlagDebugGraphicsPreferVulkan",
        "FFlagDebugGraphicsPreferOpenGL",
    };

    private static readonly Dictionary<string, FlagDef> ByKey =
        Catalog.ToDictionary(def => def.Key, StringComparer.Ordinal);

    private static readonly UTF8Encoding Utf8NoBom = new(false);

    private static readonly string GlobalSettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Roblox",
        "GlobalBasicSettings_13.xml");

    private static readonly string GlobalSettingsBackupPath = GlobalSettingsPath + ".krypt-backup";

    private static readonly JsonSerializerOptions PrettyOptions = new()
    {
        WriteIndented = true,
    };

    public static readonly IReadOnlyDictionary<string, string> PotatoPreset =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["DFIntDebugFRMQualityLevelOverride"] = "1",
            ["FIntDebugForceMSAASamples"] = "1",
            ["DFFlagTextureQualityOverrideEnabled"] = "True",
            ["DFIntTextureQualityOverride"] = "0",
            ["DFIntCSGLevelOfDetailSwitchingDistance"] = "0",
            ["DFIntCSGLevelOfDetailSwitchingDistanceL12"] = "0",
            ["DFIntCSGLevelOfDetailSwitchingDistanceL23"] = "0",
            ["DFIntCSGLevelOfDetailSwitchingDistanceL34"] = "0",
            ["FIntFRMMinGrassDistance"] = "0",
            ["FIntFRMMaxGrassDistance"] = "0",
            ["FIntGrassMovementReducedMotionFactor"] = "0",
            ["FFlagDebugSkyGray"] = "True",
            ["DFFlagDebugPauseVoxelizer"] = "True",
            ["DFFlagDisableDPIScale"] = "True",
            ["FFlagDebugGraphicsPreferD3D11"] = "True",
        };

    public static readonly IReadOnlyDictionary<string, string> BalancedPreset =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["DFIntDebugFRMQualityLevelOverride"] = "10",
            ["FIntDebugForceMSAASamples"] = "2",
            ["DFFlagTextureQualityOverrideEnabled"] = "True",
            ["DFIntTextureQualityOverride"] = "2",
            ["DFIntCSGLevelOfDetailSwitchingDistance"] = "2000",
            ["DFIntCSGLevelOfDetailSwitchingDistanceL12"] = "2000",
            ["DFIntCSGLevelOfDetailSwitchingDistanceL23"] = "2000",
            ["DFIntCSGLevelOfDetailSwitchingDistanceL34"] = "2000",
            ["FIntFRMMinGrassDistance"] = "0",
            ["FIntFRMMaxGrassDistance"] = "500",
            ["FIntGrassMovementReducedMotionFactor"] = "50",
            ["FFlagHandleAltEnterFullscreenManually"] = "True",
        };

    public static readonly IReadOnlyDictionary<string, string> GloriousPreset =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["DFIntDebugFRMQualityLevelOverride"] = "21",
            ["FIntDebugForceMSAASamples"] = "4",
            ["DFFlagTextureQualityOverrideEnabled"] = "True",
            ["DFIntTextureQualityOverride"] = "3",
            ["DFIntCSGLevelOfDetailSwitchingDistance"] = "10000",
            ["DFIntCSGLevelOfDetailSwitchingDistanceL12"] = "10000",
            ["DFIntCSGLevelOfDetailSwitchingDistanceL23"] = "10000",
            ["DFIntCSGLevelOfDetailSwitchingDistanceL34"] = "10000",
            ["FIntFRMMinGrassDistance"] = "0",
            ["FIntFRMMaxGrassDistance"] = "1000",
            ["FIntGrassMovementReducedMotionFactor"] = "100",
            ["FFlagDebugSkyGray"] = "False",
            ["FFlagHandleAltEnterFullscreenManually"] = "True",
            ["DFFlagDisableDPIScale"] = "True",
        };

    public static string PresetSummary(string key)
    {
        var parts = new List<string>();

        if (PotatoPreset.TryGetValue(key, out string? potato))
        {
            parts.Add($"Potato {potato}");
        }

        if (BalancedPreset.TryGetValue(key, out string? balanced))
        {
            parts.Add($"Balanced {balanced}");
        }

        if (GloriousPreset.TryGetValue(key, out string? glorious))
        {
            parts.Add($"Glorious {glorious}");
        }

        return parts.Count == 0 ? "Not in a preset." : "Presets: " + string.Join(", ", parts) + ".";
    }

public static IReadOnlyList<string> TargetPaths()
    {
        var paths = new List<string>();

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

    public static string LoadInitial(string? saved)
    {
        if (!string.IsNullOrWhiteSpace(saved))
        {
            FlagAnalysis savedAnalysis = Analyze(saved);
            if (savedAnalysis.Ok)
            {
                return Pretty(saved) ?? "{}\n";
            }
        }

        foreach (string path in TargetPaths())
        {
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                string text = File.ReadAllText(path);
                if (Analyze(text).Ok)
                {
                    return Pretty(text) ?? "{}\n";
                }
            }
            catch
            {
            }
        }

        return "{}\n";
    }

    public static FlagAnalysis Analyze(string? text)
    {
        var analysis = new FlagAnalysis();

        if (string.IsNullOrWhiteSpace(text))
        {
            analysis.Error = "The editor is empty. Use { } for no flags.";
            return analysis;
        }

        JsonNode? parsed;

        try
        {
            parsed = JsonNode.Parse(
                text,
                nodeOptions: null,
                documentOptions: new JsonDocumentOptions
                {
                    AllowTrailingCommas = false,
                    CommentHandling = JsonCommentHandling.Disallow,
                });
        }
        catch (JsonException ex)
        {
            long line = (ex.LineNumber ?? 0) + 1;
            long column = (ex.BytePositionInLine ?? 0) + 1;
            analysis.Error = $"Invalid JSON at line {line}, column {column}. Check for a missing comma, quote or bracket.";
            return analysis;
        }
        catch (ArgumentException)
        {
            analysis.Error = "Invalid JSON. A key is used more than once.";
            return analysis;
        }

        if (parsed is not JsonObject obj)
        {
            analysis.Error = "The whole file must be one JSON object, for example { }.";
            return analysis;
        }

        foreach (KeyValuePair<string, JsonNode?> pair in obj)
        {
            if (!ByKey.TryGetValue(pair.Key, out FlagDef? def))
            {
                analysis.UnknownKeys.Add(pair.Key);
                analysis.Extras[pair.Key] = pair.Value?.DeepClone();
                continue;
            }

            string? value = NormalizeValue(def, pair.Value, out string? error);
            if (error != null)
            {
                analysis.Invalid.Add(error);
                continue;
            }

            analysis.Values[def.Key] = value!;
        }

        int renderOn = RenderApiKeys.Count(key =>
            analysis.Values.TryGetValue(key, out string? value) && value == "True");

        if (renderOn > 1)
        {
            analysis.Invalid.Add("Pick at most one render API flag: Direct3D 11, Vulkan or OpenGL.");
        }

        if (analysis.Values.TryGetValue("FIntFRMMinGrassDistance", out string? minRaw) &&
            analysis.Values.TryGetValue("FIntFRMMaxGrassDistance", out string? maxRaw) &&
            int.Parse(minRaw, CultureInfo.InvariantCulture) > int.Parse(maxRaw, CultureInfo.InvariantCulture))
        {
            analysis.Invalid.Add("Grass start distance cannot be greater than the grass end distance.");
        }

        analysis.Ok = true;
        return analysis;
    }

    public static FlagCheck Check(string? text)
    {
        FlagAnalysis analysis = Analyze(text);

        if (!analysis.Ok)
        {
            return new FlagCheck
            {
                Valid = false,
                Error = analysis.Error,
                Analysis = analysis,
            };
        }

        if (analysis.Invalid.Count > 0)
        {
            return new FlagCheck
            {
                Valid = false,
                Error = string.Join(" ", analysis.Invalid),
                Analysis = analysis,
            };
        }

        string? warning = null;

        if (analysis.UnknownKeys.Count > 0)
        {
            string names = string.Join(", ", analysis.UnknownKeys.Take(3));
            string tail = analysis.UnknownKeys.Count > 3 ? $" and {analysis.UnknownKeys.Count - 3} more" : "";
            string verb = analysis.UnknownKeys.Count == 1 ? "is" : "are";
            warning = $"{names}{tail} {verb} not on Roblox's allowlist and will be ignored.";
        }

        return new FlagCheck
        {
            Valid = true,
            Warning = warning,
            Analysis = analysis,
        };
    }

    public static string BuildJson(IReadOnlyDictionary<string, string> values, JsonObject? extras = null)
    {
        var root = new JsonObject();

        foreach (FlagDef def in Catalog)
        {
            if (values.TryGetValue(def.Key, out string? value) && value != null)
            {
                root[def.Key] = value;
            }
        }

        if (extras != null)
        {
            foreach (KeyValuePair<string, JsonNode?> pair in extras)
            {
                if (!root.ContainsKey(pair.Key))
                {
                    root[pair.Key] = pair.Value?.DeepClone();
                }
            }
        }

        return root.ToJsonString(PrettyOptions) + "\n";
    }

    public static string? Pretty(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            JsonNode? node = JsonNode.Parse(text);

            if (node is not JsonObject obj)
            {
                return null;
            }

            return obj.ToJsonString(PrettyOptions) + "\n";
        }
        catch
        {
            return null;
        }
    }

    public static string? AddFlag(string text, string key, string value)
    {
        FlagAnalysis analysis = Analyze(text);
        if (!analysis.Ok)
        {
            return null;
        }

        try
        {
            JsonNode? node = JsonNode.Parse(text);

            if (node is not JsonObject obj)
            {
                return null;
            }

            obj[key] = value;
            return obj.ToJsonString(PrettyOptions) + "\n";
        }
        catch
        {
            return null;
        }
    }

    public static string? RemoveKeys(string text, IEnumerable<string> keys)
    {
        FlagAnalysis analysis = Analyze(text);
        if (!analysis.Ok)
        {
            return null;
        }

        try
        {
            JsonNode? node = JsonNode.Parse(text);

            if (node is not JsonObject obj)
            {
                return null;
            }

            foreach (string key in keys)
            {
                obj.Remove(key);
            }

            return obj.ToJsonString(PrettyOptions) + "\n";
        }
        catch
        {
            return null;
        }
    }

    public static string ValuesText(FlagDef def) => def.Kind switch
    {
        FlagKind.Toggle => "True or False",
        FlagKind.Choice => string.Join(", ", def.Allowed!),
        _ => $"{def.Min} to {def.Max}",
    };

    public static string BuildSchemaJson()
    {
        var properties = new JsonObject();

        var stringTest = new JsonObject { ["type"] = "string" };

        foreach (FlagDef def in Catalog)
        {
            var property = new JsonObject();
            property["if"] = stringTest.DeepClone();

            if (def.Kind == FlagKind.Toggle)
            {
                var strings = new JsonArray();
                strings.Add("True");
                strings.Add("False");
                strings.Add("true");
                strings.Add("false");
                property["then"] = new JsonObject { ["enum"] = strings };
                property["else"] = new JsonObject { ["type"] = "boolean" };
            }
            else if (def.Kind == FlagKind.Choice)
            {
                var numbers = new JsonArray();
                var strings = new JsonArray();

                foreach (int allowed in def.Allowed!)
                {
                    numbers.Add(allowed);
                    strings.Add(allowed.ToString(CultureInfo.InvariantCulture));
                }

                property["then"] = new JsonObject { ["enum"] = strings };
                property["else"] = new JsonObject { ["enum"] = numbers };
            }
            else
            {
                property["then"] = new JsonObject { ["pattern"] = RangePattern(def.Min, def.Max) };
                property["else"] = new JsonObject
                {
                    ["type"] = "integer",
                    ["minimum"] = def.Min,
                    ["maximum"] = def.Max,
                };
            }

            string tail = $"Accepted: {ValuesText(def)}.";

            property["default"] = def.Sample;
            property["description"] = $"{def.Name}: {def.Description} {tail}";
            property["markdownDescription"] = $"**{def.Name}**\n\n{def.Description}\n\n{tail}";
            properties[def.Key] = property;
        }

        var schema = new JsonObject
        {
            ["$schema"] = "http://json-schema.org/draft-07/schema#",
            ["title"] = "ClientAppSettings",
            ["description"] = "Roblox Player only applies the 18 flags on its allowlist. Other keys are ignored.",
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["properties"] = properties,
        };

        return schema.ToJsonString();
    }

    private static string RangePattern(int min, int max)
    {
        if (min < 0 || max < min)
        {
            return "^$";
        }

        var parts = new List<string>();

        for (int digits = 1; digits <= 10; digits++)
        {
            int span = (int)Math.Min(max, Math.Pow(10, digits) - 1);
            int low = Math.Max(min, digits == 1 ? 0 : (int)Math.Pow(10, digits - 1));

            if (low <= span)
            {
                parts.Add(FixedRange(low, span, digits));
            }

            if (span >= max)
            {
                break;
            }
        }

        return "^(?:" + string.Join("|", parts) + ")$";
    }

    private static string FixedRange(int lo, int hi, int digits)
    {
        string a = lo.ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0');
        string b = hi.ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0');
        return FixedRangeText(a, b);
    }

    private static string FixedRangeText(string lo, string hi)
    {
        if (lo == hi)
        {
            return lo;
        }

        int shared = 0;
        while (shared < lo.Length && lo[shared] == hi[shared])
        {
            shared++;
        }

        if (shared > 0)
        {
            return lo[..shared] + FixedRangeText(lo[shared..], hi[shared..]);
        }

        int length = lo.Length;

        if (length == 1)
        {
            return "[" + lo[0] + "-" + hi[0] + "]";
        }

        var parts = new List<string>
        {
            lo[0] + FixedRangeText(lo[1..], new string('9', length - 1)),
        };

        int first = lo[0] - '0' + 1;
        int last = hi[0] - '0' - 1;

        if (first <= last)
        {
            string head = first == last
                ? first.ToString(CultureInfo.InvariantCulture)
                : "[" + first.ToString(CultureInfo.InvariantCulture) + "-" + last.ToString(CultureInfo.InvariantCulture) + "]";
            parts.Add(head + "[0-9]{" + (length - 1).ToString(CultureInfo.InvariantCulture) + "}");
        }

        parts.Add(hi[0] + FixedRangeText(new string('0', length - 1), hi[1..]));
        return string.Join("|", parts);
    }

    public static (bool Ok, int Written, string? Error) WriteToInstalls(string jsonText)
    {
        string? pretty = Pretty(jsonText);

        if (pretty == null)
        {
            return (false, 0, "Invalid JSON.");
        }

        IReadOnlyList<string> paths = TargetPaths();
        int written = 0;
        var failed = new List<string>();

        foreach (string path in paths)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, pretty, Utf8NoBom);
                written++;
            }
            catch (Exception ex)
            {
                string version = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(path))) ?? "Roblox";
                failed.Add($"{version}: {ex.Message}");
            }
        }

        if (failed.Count > 0)
        {
            return (false, written, string.Join("; ", failed));
        }

        return (true, written, null);
    }

    public static (bool Ok, int Removed, string? Error) ResetInstalls()
    {
        IReadOnlyList<string> paths = TargetPaths();
        int removed = 0;
        var failed = new List<string>();

        foreach (string path in paths)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                    removed++;
                }
            }
            catch (Exception ex)
            {
                string version = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(path))) ?? "Roblox";
                failed.Add($"{version}: {ex.Message}");
            }
        }

        if (failed.Count > 0)
        {
            return (false, removed, string.Join("; ", failed));
        }

        return (true, removed, null);
    }

    public static string? ApplyForLaunch(RobloxInstall install, string? savedJson)
    {
        if (string.IsNullOrWhiteSpace(savedJson))
        {
            return null;
        }

        FlagCheck check = Check(savedJson);

        if (!check.Valid)
        {
            return "Fast flags were skipped because the saved JSON is not valid.";
        }

        string? pretty = Pretty(savedJson);

        if (pretty == null)
        {
            return "Fast flags were skipped because the saved JSON is not valid.";
        }

        string path = Path.Combine(install.Directory, "ClientSettings", "ClientAppSettings.json");

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, pretty, Utf8NoBom);
        }
        catch (Exception ex)
        {
            return "Fast flags were not applied: " + ex.Message;
        }

        if (File.Exists(GlobalSettingsBackupPath))
        {
            try
            {
                WritePotatoGlobalSettings();
            }
            catch (Exception ex)
            {
                return "Fast flags applied, but the small window setting failed: " + ex.Message;
            }
        }

        return null;
    }

    public static string? ApplyPotatoLaunchSettings()
    {
        try
        {
            if (!File.Exists(GlobalSettingsPath))
            {
                return null;
            }

            if (!File.Exists(GlobalSettingsBackupPath))
            {
                File.Copy(GlobalSettingsPath, GlobalSettingsBackupPath);
            }

            WritePotatoGlobalSettings();
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    public static string? RestoreLaunchSettings()
    {
        if (!File.Exists(GlobalSettingsBackupPath))
        {
            return null;
        }

        try
        {
            File.Copy(GlobalSettingsBackupPath, GlobalSettingsPath, overwrite: true);
            File.Delete(GlobalSettingsBackupPath);
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    private static void WritePotatoGlobalSettings()
    {
        string text = File.ReadAllText(GlobalSettingsPath);
        XDocument doc = XDocument.Parse(text, LoadOptions.PreserveWhitespace);
        XElement? props = doc.Root?.Element("Item")?.Element("Properties");

        if (props == null)
        {
            throw new InvalidDataException("Unexpected GlobalBasicSettings layout.");
        }

        SetXmlValue(props, "int", "FramerateCap", "240");
        SetXmlValue(props, "bool", "Fullscreen", "false");
        SetXmlValue(props, "int", "GraphicsQualityLevel", "1");
        SetXmlValue(props, "token", "SavedQualityLevel", "1");
        SetXmlValue(props, "bool", "MaxQualityEnabled", "false");
        SetXmlValue(props, "bool", "StartMaximized", "false");
        SetXmlVector(props, "StartScreenPosition", "320", "180");
        SetXmlVector(props, "StartScreenSize", "1280", "720");

        File.WriteAllText(GlobalSettingsPath, doc.ToString(SaveOptions.DisableFormatting), Utf8NoBom);
    }

    private static void SetXmlValue(XElement props, string type, string name, string value)
    {
        XElement? el = props.Elements(type).FirstOrDefault(e => (string?)e.Attribute("name") == name);

        if (el == null)
        {
            props.Add(new XElement(type, new XAttribute("name", name), value));
        }
        else
        {
            el.Value = value;
        }
    }

    private static void SetXmlVector(XElement props, string name, string x, string y)
    {
        XElement? el = props.Elements("Vector2").FirstOrDefault(e => (string?)e.Attribute("name") == name);

        if (el == null)
        {
            el = new XElement("Vector2", new XAttribute("name", name));
            props.Add(el);
        }

        XElement? xe = el.Element("X");
        XElement? ye = el.Element("Y");

        if (xe == null)
        {
            el.Add(new XElement("X", x));
        }
        else
        {
            xe.Value = x;
        }

        if (ye == null)
        {
            el.Add(new XElement("Y", y));
        }
        else
        {
            ye.Value = y;
        }
    }

    private static string? NormalizeValue(FlagDef def, JsonNode? node, out string? error)
    {
        error = null;

        if (node is not JsonValue value)
        {
            error = $"{def.Key}: value must be a simple value.";
            return null;
        }

        if (def.Kind == FlagKind.Toggle)
        {
            if (value.TryGetValue(out bool flag))
            {
                return flag ? "True" : "False";
            }

            if (value.TryGetValue(out string? text) && bool.TryParse(text.Trim(), out bool parsed))
            {
                return parsed ? "True" : "False";
            }

            error = $"{def.Key}: expected True or False.";
            return null;
        }

        int number;

        if (value.TryGetValue(out int whole))
        {
            number = whole;
        }
        else if (value.TryGetValue(out double real) && real == Math.Floor(real) && real >= int.MinValue && real <= int.MaxValue)
        {
            number = (int)real;
        }
        else if (value.TryGetValue(out string? text) &&
                 int.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int parsed))
        {
            number = parsed;
        }
        else
        {
            error = $"{def.Key}: expected a whole number.";
            return null;
        }

        if (number < def.Min || number > def.Max)
        {
            error = $"{def.Key}: must be between {def.Min} and {def.Max}.";
            return null;
        }

        if (def.Allowed != null && !def.Allowed.Contains(number))
        {
            error = $"{def.Key}: choose one of {string.Join(", ", def.Allowed)}.";
            return null;
        }

        return number.ToString(CultureInfo.InvariantCulture);
    }
}
