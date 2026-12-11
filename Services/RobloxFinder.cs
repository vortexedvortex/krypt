using System.IO;

namespace Krypt.Services;

public sealed class RobloxInstall
{
    public string ExePath { get; init; } = "";
    public string Directory { get; init; } = "";
    public string Version { get; init; } = "";
    public DateTime Modified { get; init; }

    public override string ToString() => Version;
}

public static class RobloxFinder
{
    public static List<RobloxInstall> Find()
    {
        var roots = new List<string>
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "Versions"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Roblox", "Versions"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Roblox", "Versions"),
        };

        var found = new Dictionary<string, RobloxInstall>(StringComparer.OrdinalIgnoreCase);

        foreach (string root in roots)
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            foreach (string dir in Directory.GetDirectories(root))
            {
                string exe = Path.Combine(dir, "RobloxPlayerBeta.exe");
                if (!File.Exists(exe))
                {
                    continue;
                }

                string version = Path.GetFileName(dir).Replace("version-", "", StringComparison.OrdinalIgnoreCase);
                DateTime stamp;
                try
                {
                    stamp = File.GetLastWriteTimeUtc(exe);
                }
                catch
                {
                    stamp = DateTime.MinValue;
                }

                found[exe] = new RobloxInstall
                {
                    ExePath = exe,
                    Directory = dir,
                    Version = version,
                    Modified = stamp,
                };
            }
        }

        return found.Values.OrderByDescending(x => x.Modified).ToList();
    }

    public static long GetSizeBytes(string dir)
    {
        try
        {
            long total = 0;
            foreach (string file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch
                {
                }
            }

            return total;
        }
        catch
        {
            return -1;
        }
    }

    public static string FormatMb(long bytes) =>
        bytes < 0 ? "unknown size" : $"{bytes / (1024.0 * 1024.0):0} MB";
}
