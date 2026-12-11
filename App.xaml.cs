using Microsoft.UI.Xaml;
using Krypt.Core;
using Krypt.Services;

namespace Krypt;

public partial class App : Application
{
    public static Window? Host { get; private set; }

    public App()
    {
        InitializeComponent();

        UnhandledException += (_, e) =>
        {
            Log(e.Exception, e.Message);
            try
            {
                AppState.Current.Report("Krypt hit a problem but kept running. The details are saved in crash.log.");
            }
            catch
            {
            }

            e.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log(e.ExceptionObject as Exception, "appdomain");

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log(e.Exception, "task");
            e.SetObserved();
        };
    }

    private static void Log(Exception? ex, string source)
    {
        try
        {
            string folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KryptLauncher");
            Directory.CreateDirectory(folder);

            string line = $"{DateTime.Now:O} {source}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}";
            File.AppendAllText(Path.Combine(folder, "crash.log"), line);
        }
        catch
        {
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        AppState.Current.Initialize();

        Host = new MainWindow();
        Host.Activate();

        _ = CheckForUpdatesAsync();
    }

    private static async Task CheckForUpdatesAsync()
    {
        try
        {
            await Task.Delay(4000);

            AppState state = AppState.Current;
            if (!state.Settings.CheckUpdates ||
                !UpdateChecker.SlugConfigured(state.Settings.UpdateRepo))
            {
                return;
            }

            UpdateInfo? update = await UpdateChecker.CheckAsync(state.Settings.UpdateRepo);
            if (update != null)
            {
                state.Report($"Krypt {update.Latest} is out. Open Settings and look under Updates to install it.");
            }
        }
        catch
        {
        }
    }
}
