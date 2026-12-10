using System.Runtime.CompilerServices;

namespace Krypt.Core;

internal static class BundleStartup
{
    private const string AppSdkMarker = "Microsoft.UI.Xaml.dll";

    [ModuleInitializer]
    internal static void PointRuntimeAtBundle()
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY")))
        {
            return;
        }

        string? dir = FindRuntimeDirectory();
        if (dir is not null)
        {
            Environment.SetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY", dir);
        }
    }

    private static string? FindRuntimeDirectory()
    {
        if (AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") is string searchDirs)
        {
            foreach (string raw in searchDirs.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string candidate = raw.Trim().TrimEnd('"');
                if (candidate.Length == 0)
                {
                    continue;
                }

                try
                {
                    if (File.Exists(Path.Combine(candidate, AppSdkMarker)))
                    {
                        return candidate;
                    }
                }
                catch (ArgumentException)
                {
                }
            }
        }

        string baseDir = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        if (File.Exists(Path.Combine(baseDir, AppSdkMarker)))
        {
            return baseDir;
        }

        return ScanExtractionRoot(AppDomain.CurrentDomain.FriendlyName);
    }

    private static string? ScanExtractionRoot(string appName)
    {
        string root = Path.Combine(Path.GetTempPath(), ".net", Path.GetFileNameWithoutExtension(appName));
        string? newest = null;
        DateTime newestWrite = DateTime.MinValue;

        try
        {
            if (!Directory.Exists(root))
            {
                return null;
            }

            foreach (string dir in Directory.EnumerateDirectories(root))
            {
                string marker = Path.Combine(dir, AppSdkMarker);
                if (!File.Exists(marker))
                {
                    continue;
                }

                DateTime write = File.GetLastWriteTimeUtc(marker);
                if (write > newestWrite)
                {
                    newestWrite = write;
                    newest = dir;
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return newest;
    }
}
