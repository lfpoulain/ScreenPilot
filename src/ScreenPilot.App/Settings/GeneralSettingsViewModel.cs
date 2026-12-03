using System.Diagnostics;
using System.Reflection;
using System.Windows.Input;
using ScreenPilot.App.Infrastructure;
using ScreenPilot.Core.Config;
using ScreenPilot.Core;
using Serilog;

namespace ScreenPilot.App.Settings;

public sealed class GeneralSettingsViewModel : ObservableObject
{
    private readonly ILogger _log;
    private bool _startWithWindows;
    private string? _startupError;

    private readonly ConfigStore _config;

    private readonly Updates.UpdateService _updates;
    private bool _commandLine;

    internal GeneralSettingsViewModel(ConfigStore config, Updates.UpdateService updates, ILogger log)
    {
        _log = log;
        _config = config;
        _updates = updates;
        updates.StateChanged += () =>
        {
            Raise(nameof(UpdateStatus));
            Raise(nameof(UpdateSummary));
            Raise(nameof(CanApplyUpdate));
            Raise(nameof(CanCheckUpdates));
        };
        CheckUpdatesCommand = new RelayCommand(() => _ = updates.CheckAsync(userInitiated: true));
        ApplyUpdateCommand = new RelayCommand(updates.RestartToApply);
        _commandLine = CommandLineRegistration.IsEnabled();
        RestartCommand = new RelayCommand(() =>
        {
            Program.RestartRequested = true;
            System.Windows.Application.Current.Shutdown();
        });
        ConfigPath = config.Path;
        IsConfigReadOnly = config.IsReadOnly;
        OpenConfigFolderCommand = new RelayCommand(() => OpenFolder(Path.GetDirectoryName(ConfigPath)!));
        OpenLogsCommand = new RelayCommand(() => OpenFolder(AppLogging.LogDirectory));
        Reload();
    }

    public string ConfigPath { get; }

    public bool IsConfigReadOnly { get; }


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
                StartupError = L.T("Impossible de modifier le démarrage automatique : ") + ex.Message;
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

    public IReadOnlyList<Choice> LanguageChoices { get; } = new[] { new Choice("fr", "Français"), new Choice("en", "English") };

    /// <summary>Appliquée au prochain démarrage (le XAML est traduit à son chargement).</summary>
    public Choice? Language
    {
        get => LanguageChoices.FirstOrDefault(c => c.Value == (_config.Current.Language == "en" ? "en" : "fr"));
        set
        {
            if (value is null || value.Value == _config.Current.Language) return;
            _config.Update(c => c.Language = value.Value);
            Raise(nameof(Language));
            Raise(nameof(LanguagePending));
        }
    }

    /// <summary>La langue choisie n'est pas celle de l'interface affichée : redémarrage nécessaire.</summary>
    public bool LanguagePending => (_config.Current.Language == "en" ? "en" : "fr") != L.Language;

    public ICommand RestartCommand { get; }

    public string Version => _updates.CurrentVersion;

    public string UpdateStatus => _updates.StatusText;

    /// <summary>« Version 1.2.0 · ScreenPilot est à jour. »</summary>
    public string UpdateSummary => L.F("Version {0}", Version) + " · " + _updates.StatusText;

    public bool CanCheckUpdates => _updates.State is Updates.UpdateState.Idle or Updates.UpdateState.UpToDate or Updates.UpdateState.Failed;

    public bool CanApplyUpdate => _updates.State == Updates.UpdateState.Ready;

    public ICommand CheckUpdatesCommand { get; }

    public ICommand ApplyUpdateCommand { get; }

    /// <summary>« screenpilot » disponible dans les nouveaux terminaux.</summary>
    public bool CommandLine
    {
        get => _commandLine;
        set
        {
            if (!Set(ref _commandLine, value)) return;
            try
            {
                CommandLineRegistration.Set(value);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                _log.Warning(ex, "Modification du PATH impossible");
                Set(ref _commandLine, CommandLineRegistration.IsEnabled());
            }
        }
    }

    public string CommandLineFolder => CommandLineRegistration.Folder;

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
