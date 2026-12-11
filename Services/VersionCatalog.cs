using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Krypt.Services;

public sealed class RbxVersionEntry : INotifyPropertyChanged
{
    private string _friendly = "";
    private string _dateText = "";
    private string _sizeText = "";
    private string _downloadSizeText = "";
    private string _channelText = "";
    private bool _isInstalled;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Hash { get; set; } = "";

    public string Friendly
    {
        get => _friendly;
        set => Set(ref _friendly, value, nameof(Title));
    }

    public string DateText
    {
        get => _dateText;
        set => Set(ref _dateText, value, nameof(Subtitle));
    }

    public bool IsSupportedByReal { get; set; }

    public bool IsPreviouslySupported { get; set; }

    public bool IsInstalled
    {
        get => _isInstalled;
        set => Set(ref _isInstalled, value, nameof(Subtitle), nameof(State));
    }

    [JsonIgnore]
    public string SizeText
    {
        get => _sizeText;
        set => Set(ref _sizeText, value, nameof(Subtitle));
    }

    public string DownloadSizeText
    {
        get => _downloadSizeText;
        set => Set(ref _downloadSizeText, value, nameof(Subtitle));
    }

    public string ChannelText
    {
        get => _channelText;
        set => Set(ref _channelText, value, nameof(Subtitle));
    }

    private bool Set<T>(ref T field, T value, params string[] affected)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        foreach (string name in affected)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        return true;
    }

    public string Title => string.IsNullOrEmpty(Friendly) ? Hash : Friendly;

    public string Subtitle
    {
        get
        {
            string text = Hash;
            if (!string.IsNullOrEmpty(DateText))
            {
                text += ", " + DateText;
            }

            if (!string.IsNullOrEmpty(ChannelText))
            {
                text += ", " + ChannelText;
            }

            string size = IsInstalled && !string.IsNullOrEmpty(SizeText) ? SizeText : DownloadSizeText;
            if (!string.IsNullOrEmpty(size))
            {
                text += ", " + size;
            }

            return text;
        }
    }

    public string State => IsSupportedByReal ? "ok" : IsPreviouslySupported ? "prev" : "none";

    public override string ToString() => Title;
}

public sealed class VersionCatalogData
{
    public List<RbxVersionEntry> Versions { get; set; } = new();
    public string? SupportedHash { get; set; }
    public string? CurrentHash { get; set; }
    public string? RealVersion { get; set; }
    public string? Source { get; set; }
    public DateTimeOffset CheckedAt { get; set; }
    public bool? RealUpdateAvailable { get; set; }
    public string? LocalRealText { get; set; }
}

public static class VersionCatalog
{
    private const string WeaoBase = "https://weao.xyz/api";
    private const string InvertedHistoryUrl =
        "https://setup-rbxcdn.github.io/version-history-inverted/Windows/WindowsPlayer.json";
    private const string RealStatusUrl = "https://realexecutor.com/status.html";

    private static readonly TimeSpan CacheAge = TimeSpan.FromMinutes(30);

    private static readonly HttpClient Http = CreateClient();

    private static VersionCatalogData? _current;
    private static VersionCatalogData? _studio;

    private const string StudioHistoryUrl =
        "https://raw.githubusercontent.com/MaximumADHD/Roblox-Client-Tracker/roblox/version-history.json";
    private const string StudioVersionUrl =
        "https://raw.githubusercontent.com/Roblox/creator-docs/refs/heads/main/content/en-us/reference/engine/STUDIO_VERSION";

    private static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KryptLauncher");

    private static string CachePath => Path.Combine(Folder, "version-cache.json");

    private static string StudioCachePath => Path.Combine(Folder, "studio-cache.json");

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            MaxConnectionsPerServer = 4,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "WEAO-3PService");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
        return client;
    }

    public static VersionCatalogData? StudioCurrent => _studio ?? LoadStudioCache();

    public static void SaveStudioCurrent()
    {
        if (_studio != null)
        {
            SaveCache(StudioCachePath, _studio);
        }
    }

    public static VersionCatalogData? LoadStudioCache()
    {
        if (_studio != null)
        {
            return _studio;
        }

        try
        {
            if (File.Exists(StudioCachePath))
            {
                string text = File.ReadAllText(StudioCachePath);
                _studio = JsonSerializer.Deserialize<VersionCatalogData>(text);
                return _studio;
            }
        }
        catch
        {
        }

        return _studio;
    }

    public static async Task<VersionCatalogData> RefreshStudioAsync(CancellationToken ct = default)
    {
        var data = new VersionCatalogData
        {
            CheckedAt = DateTimeOffset.UtcNow,
            Source = "Roblox-Client-Tracker",
        };

        var byHash = new Dictionary<string, RbxVersionEntry>(StringComparer.OrdinalIgnoreCase);

        void Add(string? friendly, string? hash)
        {
            if (string.IsNullOrWhiteSpace(hash))
            {
                return;
            }

            hash = hash.Trim();
            if (!hash.StartsWith("version-", StringComparison.OrdinalIgnoreCase) || hash.Length < 10)
            {
                return;
            }

            if (!byHash.TryGetValue(hash, out RbxVersionEntry? entry))
            {
                entry = new RbxVersionEntry { Hash = hash, ChannelText = "Studio" };
                byHash[hash] = entry;
            }

            if (!string.IsNullOrWhiteSpace(friendly) && string.IsNullOrEmpty(entry.Friendly))
            {
                entry.Friendly = friendly.Trim();
            }
        }

        string? historyText = null;
        string? versionText = null;

        try
        {
            Task<string> historyTask = Http.GetStringAsync(StudioHistoryUrl, ct);
            Task<string> versionTask = Http.GetStringAsync(StudioVersionUrl, ct);

            try
            {
                historyText = await historyTask;
            }
            catch
            {
            }

            try
            {
                versionText = await versionTask;
            }
            catch
            {
            }
        }
        catch
        {
        }

        try
        {
            if (!string.IsNullOrEmpty(historyText))
            {
                using JsonDocument doc = JsonDocument.Parse(historyText);
                foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
                {
                    Add(prop.Name, prop.Value.GetString());
                }
            }
        }
        catch
        {
        }

        try
        {
            if (!string.IsNullOrEmpty(versionText))
            {
                string[] lines = versionText.Split('\n',
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (lines.Length >= 2)
                {
                    Add(lines[0], lines[1]);
                }
            }
        }
        catch
        {
        }

        if (byHash.Count == 0)
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(
                    await Http.GetStringAsync("https://clientsettingscdn.roblox.com/v2/client-version/WindowsStudio64", ct));
                JsonElement root = doc.RootElement;
                string? hash = root.TryGetProperty("clientVersionUpload", out JsonElement h) ? h.GetString() : null;
                string? friendly = root.TryGetProperty("version", out JsonElement v) ? v.GetString() : null;
                Add(friendly ?? hash, hash);
            }
            catch
            {
            }
        }

        data.Versions = byHash.Values
            .OrderByDescending(e => FriendlyKey(e.Friendly))
            .ThenByDescending(e => e.Hash)
            .ToList();

        if (data.Versions.Count > 0)
        {
            data.CurrentHash = data.Versions[0].Hash;
        }

        _studio = data;
        SaveCache(StudioCachePath, data);
        return data;
    }

    public static VersionCatalogData? Current => _current ?? LoadCache();

    public static void SaveCurrent()
    {
        if (_current != null)
        {
            SaveCache(_current);
        }
    }

    public static bool IsStale(VersionCatalogData data) =>
        DateTimeOffset.UtcNow - data.CheckedAt > CacheAge;

    public static VersionCatalogData? LoadCache()
    {
        if (_current != null)
        {
            return _current;
        }

        try
        {
            if (File.Exists(CachePath))
            {
                string text = File.ReadAllText(CachePath);
                _current = JsonSerializer.Deserialize<VersionCatalogData>(text);
                return _current;
            }
        }
        catch
        {
        }

        return _current;
    }

    public static async Task<VersionCatalogData> RefreshAsync(CancellationToken ct = default)
    {
        var data = new VersionCatalogData
        {
            CheckedAt = DateTimeOffset.UtcNow,
            LocalRealText = ReadLocalReal(),
        };

        var byHash = new Dictionary<string, RbxVersionEntry>(StringComparer.OrdinalIgnoreCase);

        void Add(string hash, string? friendly = null, string? dateText = null)
        {
            hash = hash.Trim();
            if (!hash.StartsWith("version-", StringComparison.OrdinalIgnoreCase) || hash.Length < 10)
            {
                return;
            }

            if (!byHash.TryGetValue(hash, out RbxVersionEntry? entry))
            {
                entry = new RbxVersionEntry { Hash = hash };
                byHash[hash] = entry;
            }

            if (!string.IsNullOrWhiteSpace(friendly) && string.IsNullOrEmpty(entry.Friendly))
            {
                entry.Friendly = friendly.Trim();
            }

            if (!string.IsNullOrWhiteSpace(dateText) && string.IsNullOrEmpty(entry.DateText))
            {
                entry.DateText = dateText.Trim();
            }
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(await Http.GetStringAsync(InvertedHistoryUrl, ct));
            foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.String)
                {
                    Add(prop.Name, prop.Value.GetString());
                }
            }
        }
        catch
        {
        }

        await HashMetadataDatesAsync(Add, ct);
        await DeployHistoryDatesAsync(Add, ct);

        string? currentHash = await WeaoVersionAsync("versions/current", Add, ct);
        data.CurrentHash = currentHash;
        string? pastHash = await WeaoVersionAsync("versions/past", Add, ct);

        foreach (string? productionHash in new[] { currentHash, pastHash })
        {
            if (!string.IsNullOrEmpty(productionHash) &&
                byHash.TryGetValue(productionHash, out RbxVersionEntry? production))
            {
                production.ChannelText = "Production";
            }
        }

        bool weaoOk = await WeaoRealSupportAsync(data, ct);
        if (!weaoOk)
        {
            await RealStatusFallbackAsync(data, Add, ct);
        }

        if (!string.IsNullOrEmpty(data.SupportedHash))
        {
            Add(data.SupportedHash);
            if (byHash.TryGetValue(data.SupportedHash, out RbxVersionEntry? supported))
            {
                supported.IsSupportedByReal = true;
            }
        }

        foreach (RbxVersionEntry entry in byHash.Values)
        {
            if (string.IsNullOrEmpty(entry.ChannelText))
            {
                entry.ChannelText = "Production";
            }

            if (string.IsNullOrEmpty(entry.DateText) &&
                !string.IsNullOrEmpty(entry.Friendly) &&
                FriendlyDates.TryGetValue(entry.Friendly, out string? friendlyDate))
            {
                entry.DateText = friendlyDate;
            }
        }

        data.Versions = byHash.Values
            .OrderByDescending(e => string.Equals(e.Hash, currentHash, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(e => FriendlyKey(e.Friendly))
            .ThenByDescending(e => e.DateText)
            .ToList();

        _current = data;
        SaveCache(data);
        return data;
    }

    private static string FriendlyKey(string friendly)
    {
        var parts = friendly.Split('.', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(".", parts.Select(p =>
            long.TryParse(p, out long n) ? n.ToString("0000000000", CultureInfo.InvariantCulture) : p));
    }

    private static async Task DeployHistoryDatesAsync(
        Action<string, string?, string?> add, CancellationToken ct)
    {
        try
        {
            string text = "";
            foreach (string url in new[]
            {
                "https://setup.rbxcdn.com/DeployHistory.txt",
                "https://setup-ak.rbxcdn.com/DeployHistory.txt",
                "https://setup-cfly.rbxcdn.com/DeployHistory.txt",
                "https://s3.amazonaws.com/setup.roblox.com/DeployHistory.txt",
            })
            {
                try
                {
                    text = await Http.GetStringAsync(url, ct);
                    break;
                }
                catch
                {
                }
            }

            if (text.Length == 0)
            {
                return;
            }
            var byHash = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var byFriendly = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (string line in text.Split('\n'))
            {
                Match m = Regex.Match(line, @"^New (?:WindowsPlayer|Client) (version-[0-9a-fA-F]+|version-hidden) at ([^,]+?)(?:,|\s\.\.\.)");
                if (!m.Success)
                {
                    continue;
                }

                if (!DateTime.TryParse(m.Groups[2].Value.Trim(), CultureInfo.InvariantCulture, out DateTime when))
                {
                    continue;
                }

                string dateText = when.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
                string token = m.Groups[1].Value;

                if (token.StartsWith("version-", StringComparison.OrdinalIgnoreCase))
                {
                    byHash[token] = dateText;
                }
                else
                {
                    Match git = Regex.Match(line, @"git hash: ([0-9]+\.[0-9]+\.[0-9]+\.[0-9]+)");
                    if (git.Success && git.Groups[1].Value != "0.0.0.0")
                    {
                        byFriendly[git.Groups[1].Value] = dateText;
                    }
                }
            }

            foreach (KeyValuePair<string, string> pair in byHash)
            {
                add(pair.Key, null, pair.Value);
            }

            foreach (KeyValuePair<string, string> pair in byFriendly)
            {
                FriendlyDates[pair.Key] = pair.Value;
            }
        }
        catch
        {
        }
    }

    private static readonly Dictionary<string, string> FriendlyDates = new(StringComparer.OrdinalIgnoreCase);

    private static async Task HashMetadataDatesAsync(
        Action<string, string?, string?> add, CancellationToken ct)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(await Http.GetStringAsync(
                "https://setup-rbxcdn.github.io/hash-metadata.json", ct));

            if (!doc.RootElement.TryGetProperty("Windows", out JsonElement windows) ||
                !windows.TryGetProperty("WindowsPlayer", out JsonElement player))
            {
                return;
            }

            foreach (JsonProperty prop in player.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.String &&
                    DateTimeOffset.TryParse(prop.Value.GetString(), CultureInfo.InvariantCulture, out DateTimeOffset when))
                {
                    add(prop.Name, null, when.ToString("MMM d, yyyy", CultureInfo.InvariantCulture));
                }
            }
        }
        catch
        {
            
        }
    }

    private static async Task<string?> WeaoVersionAsync(
        string route, Action<string, string?, string?> add, CancellationToken ct)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(await Http.GetStringAsync($"{WeaoBase}/{route}", ct));
            JsonElement root = doc.RootElement;
            string? hash = root.TryGetProperty("Windows", out JsonElement w) ? w.GetString() : null;
            string? date = root.TryGetProperty("WindowsDate", out JsonElement d) ? d.GetString() : null;
            string? friendly = null;

            if (root.TryGetProperty("WindowsResponse", out JsonElement resp) &&
                resp.TryGetProperty("version", out JsonElement v))
            {
                friendly = v.GetString();
            }

            if (!string.IsNullOrEmpty(hash))
            {
                add(hash, friendly, FormatWeaoDate(date));
            }

            return hash;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<bool> WeaoRealSupportAsync(VersionCatalogData data, CancellationToken ct)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(
                await Http.GetStringAsync($"{WeaoBase}/status/exploits/real", ct));
            JsonElement root = doc.RootElement;

            string? hash = root.TryGetProperty("rbxversion", out JsonElement h) ? h.GetString() : null;
            if (string.IsNullOrEmpty(hash))
            {
                return false;
            }

            data.SupportedHash = hash;
            data.RealVersion = root.TryGetProperty("version", out JsonElement v) ? v.GetString() : null;
            data.RealUpdateAvailable = root.TryGetProperty("updateStatus", out JsonElement u)
                ? u.ValueKind != JsonValueKind.True
                : null;
            data.Source = "WEAO";
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task RealStatusFallbackAsync(
        VersionCatalogData data, Action<string, string?, string?> add, CancellationToken ct)
    {
        try
        {
            string html = await Http.GetStringAsync(RealStatusUrl, ct);

            int at = html.IndexOf("Supported Roblox Version", StringComparison.OrdinalIgnoreCase);
            if (at >= 0)
            {
                Match m = Regex.Match(html[at..], @"version-[0-9a-fA-F]{16}");
                if (m.Success)
                {
                    data.SupportedHash = m.Value;
                    data.Source = "realexecutor.com";
                    add(m.Value, null, null);
                }
            }

            int currentAt = html.IndexOf("Current Version", StringComparison.OrdinalIgnoreCase);
            if (currentAt >= 0)
            {
                Match m = Regex.Match(html[currentAt..], @"v\d+\.\d+\.\d+");
                if (m.Success)
                {
                    data.RealVersion = m.Value.TrimStart('v');
                }
            }

            foreach (Match row in Regex.Matches(html, @"(v\d+\.\d+\.\d+).{0,160}?(version-[0-9a-fA-F]{16})",
                         RegexOptions.Singleline))
            {
                add(row.Groups[2].Value, null, null);
            }
        }
        catch
        {
        }
    }

    private static string? FormatWeaoDate(string? date)
    {
        if (string.IsNullOrWhiteSpace(date))
        {
            return null;
        }

        string cleaned = date.Replace(" UTC", "", StringComparison.OrdinalIgnoreCase).Trim();
        if (DateTime.TryParse(cleaned, CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces, out DateTime parsed))
        {
            return parsed.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
        }

        return date;
    }

    public static string? ReadLocalReal()
    {
        try
        {
            string folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Real", "data", "meta");
            string? version = ReadTrimmed(Path.Combine(folder, "current-version.txt"));
            string? build = ReadTrimmed(Path.Combine(folder, "current-build.txt"));

            if (string.IsNullOrEmpty(version))
            {
                return null;
            }

            return string.IsNullOrEmpty(build)
                ? "Installed Real " + version
                : $"Installed Real {version} (build {build})";
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadTrimmed(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            string text = File.ReadAllText(path).Trim();
            return text.Length == 0 ? null : text;
        }
        catch
        {
            return null;
        }
    }

    private static void SaveCache(VersionCatalogData data) => SaveCache(CachePath, data);

    private static void SaveCache(string path, VersionCatalogData data)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            string text = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, text);
        }
        catch
        {
        }
    }
}
