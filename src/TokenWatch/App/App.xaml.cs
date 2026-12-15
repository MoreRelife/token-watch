using System.Windows;

namespace TokenWatch;

public partial class App : Application
{
    static App() => System.Windows.Forms.Application.SetHighDpiMode(System.Windows.Forms.HighDpiMode.PerMonitorV2);
    WatchCoordinator? coordinator;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length > 0)
        {
            Shutdown(PreviewExporter.Run(e.Args));
            return;
        }
        coordinator = new WatchCoordinator();
        coordinator.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        coordinator?.Dispose();
        base.OnExit(e);
    }
}
