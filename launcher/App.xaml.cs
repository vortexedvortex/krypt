using Microsoft.UI.Xaml;

namespace KryptLauncherApp;

public partial class App : Application
{
    private Window? _window;
    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        bool skipUpdate = (args.Arguments ?? "").Contains("--no-update", StringComparison.OrdinalIgnoreCase);
        _window = new MainWindow(skipUpdate);
        _window.Activate();
    }
}
