using System.Diagnostics;
using System.Reflection;
using System.Windows.Input;
using ScreenPilot.App.Infrastructure;
using ScreenPilot.Core.Config;
using Serilog;

namespace ScreenPilot.App.Settings;

public sealed class GeneralSettingsViewModel : ObservableObject
{
    private readonly ILogger _log;
    private bool _startWithWindows;
    private string? _startupError;

    public GeneralSettingsViewModel(ConfigStore config, ILogger log)
    {
        _log = log;
        ConfigPath = config.Path;
        IsConfigReadOnly = config.IsReadOnly;
        OpenConfigFolderCommand = new RelayCommand(() => OpenFolder(Path.GetDirectoryName(ConfigPath)!));
        OpenLogsCommand = new RelayCommand(() => OpenFolder(AppLogging.LogDirectory));
        Reload();
    }

    public string ConfigPath { get; }

    public bool IsConfigReadOnly { get; }

    public string Version =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "?";

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set
        {
            if (!Set(ref _startWithWindows, value)) return;
            try
            {
                StartupRegistration.Set(value);
                StartupError = null;
                _log.Information("Lancement avec Windows : {Enabled} ({Command})", value, StartupRegistration.Command);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                _log.Warning(ex, "Modification de la clé Run impossible");
                StartupError = "Impossible de modifier le démarrage automatique : " + ex.Message;
                Set(ref _startWithWindows, StartupRegistration.IsEnabled());
            }
            Raise(nameof(StartupPointsElsewhere));
        }
    }

    /// <summary>L'entrée de démarrage vise un autre exe (app déplacée) : la réactiver la corrige.</summary>
    public bool StartupPointsElsewhere => StartupRegistration.PointsElsewhere();

    public string? StartupError
    {
        get => _startupError;
        private set
        {
            if (Set(ref _startupError, value)) Raise(nameof(HasStartupError));
        }
    }

    public bool HasStartupError => StartupError is not null;

    public ICommand OpenConfigFolderCommand { get; }

    public ICommand OpenLogsCommand { get; }

    public void Reload()
    {
        Set(ref _startWithWindows, StartupRegistration.IsEnabled(), nameof(StartWithWindows));
        Raise(nameof(StartupPointsElsewhere));
    }

    private static void OpenFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
    }
}
