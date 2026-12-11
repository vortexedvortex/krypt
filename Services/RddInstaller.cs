using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace Krypt.Services;

public sealed class RddProgress
{
    public string Phase { get; init; } = "";
    public string Package { get; init; } = "";
    public long BytesDone { get; init; }
    public long BytesTotal { get; init; }
    public int PackagesDone { get; init; }
    public int PackagesTotal { get; init; }
    public double BytesPerSecond { get; init; }
    public string Message { get; init; } = "";
}

public sealed class RddResult
{
    public string Hash { get; init; } = "";
    public string Directory { get; init; } = "";
    public string ExePath { get; init; } = "";
    public long BytesDownloaded { get; init; }
    public TimeSpan Elapsed { get; init; }
    public int Packages { get; init; }
    public int CacheHits { get; init; }
}

public sealed class RddInstaller
{
    private static readonly string[] Hosts =
    {
        "https://setup.rbxcdn.com",
        "https://setup-ak.rbxcdn.com",
        "https://setup-cfly.rbxcdn.com",
        "https://s3.amazonaws.com/setup.roblox.com",
    };
    private const int Parallelism = 12;

    private static readonly Dictionary<string, string> ExtractRoots = new(StringComparer.OrdinalIgnoreCase)
    {
        ["RobloxApp.zip"] = "",
        ["redist.zip"] = "",
        ["shaders.zip"] = "shaders/",
        ["ssl.zip"] = "ssl/",
        ["WebView2.zip"] = "",
        ["WebView2RuntimeInstaller.zip"] = "WebView2RuntimeInstaller/",
        ["content-avatar.zip"] = "content/avatar/",
        ["content-configs.zip"] = "content/configs/",
        ["content-fonts.zip"] = "content/fonts/",
        ["content-sky.zip"] = "content/sky/",
        ["content-sounds.zip"] = "content/sounds/",
        ["content-textures2.zip"] = "content/textures/",
        ["content-models.zip"] = "content/models/",
        ["content-platform-fonts.zip"] = "PlatformContent/pc/fonts/",
        ["content-platform-dictionaries.zip"] = "PlatformContent/pc/shared_compression_dictionaries/",
        ["content-terrain.zip"] = "PlatformContent/pc/terrain/",
        ["content-textures3.zip"] = "PlatformContent/pc/textures/",
        ["extracontent-luapackages.zip"] = "ExtraContent/LuaPackages/",
        ["extracontent-translations.zip"] = "ExtraContent/translations/",
        ["extracontent-models.zip"] = "ExtraContent/models/",
        ["extracontent-textures.zip"] = "ExtraContent/textures/",
        ["extracontent-places.zip"] = "ExtraContent/places/",
    };

    private sealed class Package
    {
        public required string Name;
        public string Md5 = "";
        public long Compressed;
        public long Uncompressed;
    }

    private readonly HttpClient _http;
    private readonly ConcurrentDictionary<string, long> _inFlight = new(StringComparer.OrdinalIgnoreCase);
    private long _completedBytes;
    private int _completedPackages;
    private int _cacheHits;
    private long _startedAt;
    private long _lastReportAt;
    private readonly ConcurrentQueue<(long At, long Bytes)> _speedSamples = new();
    private List<Package> _packages = new();
    private IProgress<RddProgress>? _progress;

    private readonly int _parallelism;
    private readonly bool _useCache;
    private readonly bool _verify;

    public RddInstaller(int parallelism = Parallelism, bool useCache = true, bool verify = true)
    {
        _parallelism = Math.Clamp(parallelism, 1, 32);
        _useCache = useCache;
        _verify = verify;

        var handler = new SocketsHttpHandler
        {
            MaxConnectionsPerServer = _parallelism + 4,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        };
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(30) };
    }

    public async Task<long> GetDownloadSizeAsync(string hash, CancellationToken ct)
    {
        string manifest = await FetchManifestAsync(NormalizeHash(hash), ct);
        return ParseManifest(manifest).Sum(p => p.Compressed);
    }

    public static string NormalizeHash(string hash)
    {
        string h = hash.Trim().ToLowerInvariant();
        return h.StartsWith("version-", StringComparison.Ordinal) ? h : "version-" + h;
    }

    private static string CacheRoot =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "KryptLauncher", "rdd-cache");

    public async Task<RddResult> InstallAsync(
        string hash,
        string versionsRoot,
        IProgress<RddProgress>? progress,
        CancellationToken ct)
    {
        hash = NormalizeHash(hash);
        _progress = progress;
        _inFlight.Clear();
        _completedBytes = 0;
        _completedPackages = 0;
        _cacheHits = 0;
        long started = Stopwatch.GetTimestamp();
        _startedAt = started;
        _lastReportAt = 0;
        _speedSamples.Clear();

        string outDir = Path.Combine(versionsRoot, hash);
        string exePath = Path.Combine(outDir, "RobloxPlayerBeta.exe");
        Directory.CreateDirectory(outDir);
        string cacheDir = Path.Combine(CacheRoot, hash);
        Directory.CreateDirectory(cacheDir);

        Report("manifest", "", "Reading package manifest…", force: true);

        string manifest = await FetchManifestAsync(hash, ct);
        _packages = ParseManifest(manifest);
        if (_packages.Count == 0)
        {
            throw new InvalidDataException("Manifest listed no packages.");
        }

        if (!_packages.Any(p => string.Equals(p.Name, "RobloxApp.zip", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException("That build is not a WindowsPlayer build (no RobloxApp.zip in its manifest).");
        }

        long total = _packages.Sum(p => p.Compressed);
        Report("download", "", $"Downloading {_packages.Count} packages…", force: true);

        using var gate = new SemaphoreSlim(_parallelism);
        var tasks = _packages.Select(async pkg =>
        {
            await gate.WaitAsync(ct);
            try
            {
                await DownloadAndExtractAsync(pkg, hash, cacheDir, outDir, ct);
            }
            finally
            {
                gate.Release();
            }
        });
        await Task.WhenAll(tasks);

        await File.WriteAllTextAsync(
            Path.Combine(outDir, "AppSettings.xml"),
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<Settings>\n\t<ContentFolder>content</ContentFolder>\n\t<BaseUrl>http://www.roblox.com</BaseUrl>\n</Settings>\n",
            ct);

        if (!File.Exists(exePath))
        {
            throw new InvalidDataException("Install finished but RobloxPlayerBeta.exe is missing.");
        }

        TimeSpan elapsed = Stopwatch.GetElapsedTime(started);
        var result = new RddResult
        {
            Hash = hash,
            Directory = outDir,
            ExePath = exePath,
            BytesDownloaded = Interlocked.Read(ref _completedBytes),
            Elapsed = elapsed,
            Packages = _packages.Count,
            CacheHits = _cacheHits,
        };

        Report("done", "", $"Installed in {elapsed.TotalSeconds:0.#}s", force: true);
        return result;
    }

    private async Task<string> FetchManifestAsync(string hash, CancellationToken ct)
    {
        Exception? last = null;

        foreach (string host in Hosts)
        {
            foreach (string prefix in new[] { host, host + "/channel/common" })
            {
                try
                {
                    return await _http.GetStringAsync($"{prefix}/{hash}-rbxPkgManifest.txt", ct);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    last = ex;
                }
            }
        }

        throw new HttpRequestException($"Could not read the manifest for {hash} from any Roblox mirror.", last);
    }

    private static List<Package> ParseManifest(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).ToList();
        var packages = new List<Package>();

        if (lines.Count > 0 && lines[0] == "v0")
        {
            for (int i = 1; i + 3 < lines.Count; i += 4)
            {
                string name = lines[i];
                if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                long.TryParse(lines[i + 2], out long compressed);
                long.TryParse(lines[i + 3], out long uncompressed);
                packages.Add(new Package
                {
                    Name = name,
                    Md5 = lines[i + 1],
                    Compressed = compressed,
                    Uncompressed = uncompressed,
                });
            }
        }

        if (packages.Count == 0)
        {
            foreach (string line in lines.Where(l => l.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
            {
                packages.Add(new Package { Name = line });
            }
        }

        return packages;
    }

    private async Task DownloadAndExtractAsync(
        Package pkg, string hash, string cacheDir, string outDir, CancellationToken ct)
    {
        string zipPath = Path.Combine(cacheDir, pkg.Name);

        bool cached = _useCache && File.Exists(zipPath) &&
                      (pkg.Compressed <= 0 || new FileInfo(zipPath).Length == pkg.Compressed) &&
                      (!_verify || Md5Matches(zipPath, pkg.Md5));

        if (!cached)
        {
            await DownloadPackageAsync(pkg, hash, zipPath, ct);
            if (_verify && !Md5Matches(zipPath, pkg.Md5))
            {
                File.Delete(zipPath);
                await DownloadPackageAsync(pkg, hash, zipPath, ct);
                if (!Md5Matches(zipPath, pkg.Md5))
                {
                    throw new InvalidDataException($"{pkg.Name} failed its MD5 check from the manifest.");
                }
            }
        }
        else
        {
            Interlocked.Increment(ref _cacheHits);
        }

        string root = ExtractRoots.TryGetValue(pkg.Name, out string? mapped) ? mapped : "";
        if (mapped == null)
        {
            string dest = Path.Combine(outDir, pkg.Name);
            File.Copy(zipPath, dest, overwrite: true);
        }
        else
        {
            Extract(zipPath, Path.Combine(outDir, root), outDir, ct);
        }

        Interlocked.Add(ref _completedBytes, pkg.Compressed);
        int done = Interlocked.Increment(ref _completedPackages);
        _inFlight.TryRemove(pkg.Name, out _);
        Report("download", pkg.Name, $"{pkg.Name} done ({done}/{_packages.Count})", force: true);
    }

    private async Task DownloadPackageAsync(Package pkg, string hash, string zipPath, CancellationToken ct)
    {
        string partPath = zipPath + ".part";
        _inFlight[pkg.Name] = 0;

        if (pkg.Compressed >= 32L * 1024 * 1024 &&
            await TrySegmentedDownloadAsync(pkg, hash, partPath, ct))
        {
            File.Move(partPath, zipPath, overwrite: true);
            return;
        }

        _inFlight[pkg.Name] = 0;

        foreach (string host in Hosts)
        {
            foreach (string channelPath in new[] { host, host + "/channel/common" })
            {
                string url = $"{channelPath}/{hash}-{pkg.Name}";
                try
                {
                    using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                    if (!response.IsSuccessStatusCode)
                    {
                        continue;
                    }

                    await CopyWithProgressAsync(response, partPath, pkg, ct);
                    File.Move(partPath, zipPath, overwrite: true);
                    return;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                }
            }
        }

        throw new HttpRequestException($"Could not download {pkg.Name} from any Roblox mirror.");
    }

    private async Task<bool> TrySegmentedDownloadAsync(Package pkg, string hash, string partPath, CancellationToken ct)
    {
        long total = pkg.Compressed;
        if (total <= 0)
        {
            return false;
        }

        const int segments = 4;
        long segLen = (total + segments - 1) / segments;
        string[] parts = Enumerable.Range(0, segments).Select(i => $"{partPath}.{i}").ToArray();

        try
        {
            foreach (string host in Hosts)
            {
                try
                {
                    var tasks = Enumerable.Range(0, segments).Select(async i =>
                    {
                        long start = i * segLen;
                        long end = Math.Min(start + segLen - 1, total - 1);
                        string url = $"{host}/{hash}-{pkg.Name}";

                        using var request = new HttpRequestMessage(HttpMethod.Get, url);
                        request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(start, end);

                        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
                        if (response.StatusCode != System.Net.HttpStatusCode.PartialContent)
                        {
                            throw new InvalidOperationException("range not supported");
                        }

                        await using Stream source = await response.Content.ReadAsStreamAsync(ct);
                        await using var dest = new FileStream(parts[i], FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, useAsync: true);

                        byte[] buffer = new byte[128 * 1024];
                        int read;
                        while ((read = await source.ReadAsync(buffer, ct)) > 0)
                        {
                            await dest.WriteAsync(buffer.AsMemory(0, read), ct);
                            _inFlight.AddOrUpdate(pkg.Name, read, (_, prev) => prev + read);
                            Report("download", pkg.Name, $"Downloading {pkg.Name}…", bytesDoneOverride: CompletedPlusInFlight());
                        }
                    });

                    await Task.WhenAll(tasks);

                    await using (var output = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, useAsync: true))
                    {
                        foreach (string part in parts)
                        {
                            using var input = File.OpenRead(part);
                            await input.CopyToAsync(output, 128 * 1024, ct);
                        }
                    }

                    if (new FileInfo(partPath).Length == total)
                    {
                        return true;
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                }
            }

            return false;
        }
        finally
        {
            foreach (string part in parts)
            {
                try
                {
                    if (File.Exists(part))
                    {
                        File.Delete(part);
                    }
                }
                catch
                {
                }
            }
        }
    }

    private async Task CopyWithProgressAsync(
        HttpResponseMessage response, string partPath, Package pkg, CancellationToken ct)
    {
        await using Stream source = await response.Content.ReadAsStreamAsync(ct);
        await using var dest = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, useAsync: true);

        byte[] buffer = new byte[128 * 1024];
        long read;
        while ((read = await source.ReadAsync(buffer, ct)) > 0)
        {
            await dest.WriteAsync(buffer.AsMemory(0, (int)read), ct);
            _inFlight.AddOrUpdate(pkg.Name, read, (_, prev) => prev + read);
            Report("download", pkg.Name, $"Downloading {pkg.Name}…", bytesDoneOverride: CompletedPlusInFlight());
        }
    }

    private long CompletedPlusInFlight()
    {
        long sum = Interlocked.Read(ref _completedBytes);
        foreach (long v in _inFlight.Values)
        {
            sum += v;
        }

        return sum;
    }

    private static void Extract(string zipPath, string destRoot, string outDir, CancellationToken ct)
    {
        Directory.CreateDirectory(destRoot);
        string rootFull = Path.GetFullPath(destRoot);
        string outFull = Path.GetFullPath(outDir);

        using var archive = ZipFile.OpenRead(zipPath);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            string relative = entry.FullName.Replace('\\', '/');
            string target = Path.GetFullPath(Path.Combine(rootFull, relative));

            if (!target.StartsWith(outFull, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (relative.EndsWith("/", StringComparison.Ordinal) || string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(target);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using Stream input = entry.Open();
            using var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024);
            byte[] buffer = new byte[1024 * 1024];
            int read;
            while ((read = input.Read(buffer)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                output.Write(buffer, 0, read);
            }
        }
    }

    private static bool Md5Matches(string path, string expectedMd5)
    {
        if (string.IsNullOrWhiteSpace(expectedMd5))
        {
            return File.Exists(path);
        }

        try
        {
            using var stream = File.OpenRead(path);
            byte[] hash = MD5.HashData(stream);
            string actual = Convert.ToHexString(hash).ToLowerInvariant();
            return string.Equals(actual, expectedMd5.Trim(), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private void Report(string phase, string package, string message, bool force = false, long? bytesDoneOverride = null)
    {
        long now = Stopwatch.GetTimestamp();
        if (!force && now - _lastReportAt < Stopwatch.Frequency / 10)
        {
            return;
        }

        _lastReportAt = now;
        long total = _packages.Sum(p => p.Compressed);
        long done = bytesDoneOverride ?? CompletedPlusInFlight();

        _speedSamples.Enqueue((now, done));
        long cutoff = now - Stopwatch.Frequency * 10;
        while (_speedSamples.TryPeek(out var oldest) && oldest.At < cutoff)
        {
            _speedSamples.TryDequeue(out _);
        }

        double speed = 0;
        if (_speedSamples.TryPeek(out var first) && _speedSamples.TryPeek(out _) && now > first.At)
        {
            double windowSeconds = (now - first.At) / (double)Stopwatch.Frequency;
            long windowBytes = done - first.Bytes;
            if (windowSeconds >= 0.5 && windowBytes > 0)
            {
                speed = windowBytes / windowSeconds;
            }
        }

        if (speed == 0 && _startedAt != 0)
        {
            double seconds = Stopwatch.GetElapsedTime(_startedAt).TotalSeconds;
            speed = seconds > 0.25 ? done / seconds : 0;
        }

        _progress?.Report(new RddProgress
        {
            Phase = phase,
            Package = package,
            BytesDone = done,
            BytesTotal = total,
            PackagesDone = _completedPackages,
            PackagesTotal = _packages.Count,
            BytesPerSecond = speed,
            Message = message,
        });
    }
}
