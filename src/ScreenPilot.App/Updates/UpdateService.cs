using System.Reflection;
using System.Windows.Threading;
using ScreenPilot.App.Infrastructure;
using ScreenPilot.Core;
using Serilog;
using Velopack;
using Velopack.Sources;

namespace ScreenPilot.App.Updates;

public enum UpdateState
{
    /// <summary>Pas installé par Velopack (build de dev, version portable) ou source non configurée.</summary>
    Unavailable,
    Idle,
    Checking,
    Downloading,
    UpToDate,

    /// <summary>Téléchargée : installée à la fermeture de l'app, ou tout de suite par « Redémarrer ».</summary>
    Ready,
    Failed,
}

/// <summary>
/// Mises à jour automatiques depuis les releases GitHub (Velopack, deltas) : vérification 1 min après le démarrage
/// puis toutes les 6 h, téléchargement en arrière-plan, installation à la fermeture ou sur demande.
/// </summary>
internal sealed class UpdateService : IDisposable
{
    private static readonly TimeSpan FirstCheck = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    private readonly ILogger _log;
    private readonly Dispatcher _dispatcher;
    private readonly UpdateManager? _manager;
    private readonly DispatcherTimer _timer;
    private VelopackAsset? _ready;
    private bool _busy;

    public UpdateService(ILogger log, Dispatcher dispatcher)
    {
        _log = log.ForContext<UpdateService>();
        _dispatcher = dispatcher;
        _timer = new DispatcherTimer { Interval = FirstCheck };
        _timer.Tick += (_, _) =>
        {
            _timer.Interval = Interval;
            _ = CheckAsync(userInitiated: false);
        };

        var repo = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "UpdateRepository")?.Value;
        if (string.IsNullOrWhiteSpace(repo)) return;
        try
        {
            var manager = new UpdateManager(new GithubSource(repo, null, false));
            if (manager.IsInstalled) _manager = manager;
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Mises à jour indisponibles");
        }
    }

    public event Action? StateChanged;

    public event Action<string>? UpdateReady;

    public UpdateState State { get; private set; } = UpdateState.Unavailable;

    public string CurrentVersion =>
        _manager?.CurrentVersion?.ToString()
        ?? Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "?";

    public string? ReadyVersion => _ready?.Version?.ToString();

    public string? Error { get; private set; }

    public void Start()
    {
        if (_manager is null) return;
        SetState(UpdateState.Idle);
        _timer.Start();
    }

    public async Task CheckAsync(bool userInitiated)
    {
        if (_manager is null || _busy || _ready is not null) return;
        _busy = true;
        try
        {
            SetState(UpdateState.Checking);
            var info = await _manager.CheckForUpdatesAsync();
            if (info is null)
            {
                SetState(UpdateState.UpToDate);
                return;
            }

            SetState(UpdateState.Downloading);
            await _manager.DownloadUpdatesAsync(info);
            _ready = info.TargetFullRelease;
            // Installée automatiquement quand l'app se ferme (fin de session comprise), sans la relancer.
            _manager.WaitExitThenApplyUpdates(_ready, silent: true, restart: false);
            _log.Information("Mise à jour {Version} téléchargée", ReadyVersion);
            SetState(UpdateState.Ready);
            UpdateReady?.Invoke(ReadyVersion ?? "");
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            _log.Warning(ex, "Vérification des mises à jour en échec");
            SetState(userInitiated ? UpdateState.Failed : UpdateState.Idle);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Installe la mise à jour téléchargée et relance ScreenPilot.</summary>
    public void RestartToApply()
    {
        if (_manager is null || _ready is null) return;
        _log.Information("Installation de la mise à jour {Version} et redémarrage", ReadyVersion);
        _manager.ApplyUpdatesAndRestart(_ready);
    }

    public string StatusText => State switch
    {
        UpdateState.Unavailable => L.T("Mises à jour automatiques disponibles dans la version installée."),
        UpdateState.Checking => L.T("Recherche de mises à jour…"),
        UpdateState.Downloading => L.T("Téléchargement de la mise à jour…"),
        UpdateState.UpToDate => L.T("ScreenPilot est à jour."),
        UpdateState.Ready => L.F("Version {0} prête : installée à la fermeture, ou tout de suite en redémarrant.", ReadyVersion),
        UpdateState.Failed => L.F("Vérification impossible : {0}", Error),
        _ => L.T("Vérification automatique toutes les 6 heures."),
    };

    public void Dispose() => _timer.Stop();

    private void SetState(UpdateState state)
    {
        State = state;
        if (_dispatcher.CheckAccess()) StateChanged?.Invoke();
        else _dispatcher.BeginInvoke(() => StateChanged?.Invoke());
    }
}
