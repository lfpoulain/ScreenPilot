using System.Windows;
using Serilog;
using Wpf.Ui.Appearance;

namespace ScreenPilot.App;

public partial class App : Application
{
    private readonly AppOptions _options;
    private readonly SingleInstance? _instance;
    private AppHost? _host;

    internal App(AppOptions options, SingleInstance? instance)
    {
        _options = options;
        _instance = instance;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error(args.Exception, "Exception non gérée sur le thread UI");
            args.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error(args.Exception, "Tâche en échec non observée");
            args.SetObserved();
        };

        ApplicationThemeManager.ApplySystemTheme();

        _host = new AppHost(_options, Log.Logger);
        if (_instance is not null)
            _instance.ShowRequested += () => Dispatcher.BeginInvoke(() => _host?.ShowFlyout());
        _host.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _host?.Dispose();
        base.OnExit(e);
    }
}
