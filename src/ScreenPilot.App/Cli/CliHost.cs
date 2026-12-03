using ScreenPilot.Core.Commands;
using ScreenPilot.Core.Config;
using ScreenPilot.Core.Ddc;
using ScreenPilot.Core.Monitors;
using Serilog;

namespace ScreenPilot.App.Cli;

/// <summary>
/// Ce sur quoi s'exécute une commande CLI : soit un accès DDC propre au processus (app non lancée),
/// soit l'app lancée, via le named pipe, pour respecter ses files DDC.
/// </summary>
internal interface ICliHost : IAsyncDisposable
{
    MonitorRegistry Registry { get; }
    StateStore State { get; }
    CommandService Commands { get; }
    AppConfig Config { get; }

    /// <summary>Vrai si les écrans doivent être énumérés avant la commande (hôte local).</summary>
    bool NeedsRefresh { get; }

    /// <summary>Lève <see cref="DdcException"/> si l'écran ne répond pas.</summary>
    Task<MonitorState> SwitchInputAsync(MonitorEntry monitor, byte input, CancellationToken ct);

    Task<ProfileResult> ApplyProfileAsync(string name, CancellationToken ct);
}

/// <summary>App non lancée : le CLI pilote le DDC lui-même, sans retour automatique ni OSD.</summary>
internal sealed class LocalCliHost : ICliHost
{
    private readonly IDdcBackend _backend;
    private readonly ProfileService _profiles;

    public LocalCliHost(bool fake, ILogger log)
    {
        _backend = fake
            ? FakeDdcBackend.CreateDefault()
            : new InternalPanelBackend(new Dxva2Backend(log), new WmiInternalBrightness(), log);
        State = new StateStore();
        var cache = fake ? CapabilitiesCache.Disabled : new CapabilitiesCache(CapabilitiesCache.DefaultDirectory);
        Registry = new MonitorRegistry(_backend, cache, State, log);
        Commands = new CommandService(Registry, State, log);
        Config = new ConfigStore(AppPaths.ConfigPath, log).Load();
        _profiles = new ProfileService(Commands, () => Config, log);
    }

    public MonitorRegistry Registry { get; }
    public StateStore State { get; }
    public CommandService Commands { get; }
    public AppConfig Config { get; }
    public bool NeedsRefresh => true;

    public Task<MonitorState> SwitchInputAsync(MonitorEntry monitor, byte input, CancellationToken ct) =>
        Commands.SetInputAsync(monitor, input, ct);

    public Task<ProfileResult> ApplyProfileAsync(string name, CancellationToken ct) =>
        _profiles.ApplyAsync(name, ct: ct);

    public ValueTask DisposeAsync()
    {
        Registry.Dispose();
        _backend.Dispose();
        return ValueTask.CompletedTask;
    }
}
