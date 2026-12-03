using System.Globalization;
using ScreenPilot.Core.Config;
using ScreenPilot.Core.Ddc;
using ScreenPilot.Core.Monitors;
using Serilog;

namespace ScreenPilot.Core.Commands;

/// <summary>Ce qui s'est passé pour un écran du profil.</summary>
public sealed record ProfileStepResult(string MonitorKey, string MonitorName, bool Applied, string Detail);

public sealed record ProfileResult(string Profile, bool Found, IReadOnlyList<ProfileStepResult> Steps)
{
    public bool AllApplied => Found && Steps.All(s => s.Applied);

    public int AppliedCount => Steps.Count(s => s.Applied);
}

/// <summary>
/// Profils : un ensemble (écran → source, luminosité). La luminosité est appliquée avant la source,
/// car un changement de source peut faire disparaître l'écran. Les écrans absents sont ignorés.
/// </summary>
public sealed class ProfileService
{
    /// <summary>Détail d'une étape sans réponse DDC (repéré par la CLI pour son code de sortie).</summary>
    public static string NoDdcResponse => L.T("pas de réponse DDC");

    private readonly CommandService _commands;
    private readonly Func<AppConfig> _config;
    private readonly ILogger _log;

    public ProfileService(CommandService commands, Func<AppConfig> config, ILogger log)
    {
        _commands = commands;
        _config = config;
        _log = log.ForContext<ProfileService>();
    }

    /// <summary>Nom exact du profil, insensible à la casse ; null si absent.</summary>
    public string? FindName(string query) =>
        _config().Profiles.Keys.FirstOrDefault(k => string.Equals(k, query.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <param name="switchInput">
    /// Changement de source à utiliser : l'app y ajoute le retour automatique et l'OSD ;
    /// par défaut, <see cref="CommandService.SetInputAsync"/> directement.
    /// </param>
    public async Task<ProfileResult> ApplyAsync(string name, Func<MonitorEntry, byte, Task>? switchInput = null, CancellationToken ct = default)
    {
        var config = _config();
        var exact = FindName(name);
        if (exact is null || !config.Profiles.TryGetValue(exact, out var targets))
            return new ProfileResult(name, false, Array.Empty<ProfileStepResult>());

        switchInput ??= (m, input) => _commands.SetInputAsync(m, input, ct);
        var steps = await Task.WhenAll(targets.Select(t => ApplyOneAsync(config, t.Key, t.Value, switchInput, ct))).ConfigureAwait(false);
        _log.Information("Profil « {Profile} » : {Applied}/{Total} écran(s)", exact, steps.Count(s => s.Applied), steps.Length);
        return new ProfileResult(exact, true, steps);
    }

    /// <summary>Profil à partir de l'état actuel des écrans pilotables (source et luminosité connues).</summary>
    public Dictionary<string, ProfileTarget> CaptureCurrent()
    {
        var result = new Dictionary<string, ProfileTarget>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in _commands.Registry.Monitors.Where(m => !m.IsDetached))
        {
            var state = _commands.State.Get(m.Key);
            if (state.Status != MonitorStatus.Ok || (state.Input is null && state.Brightness is null)) continue;
            result[m.Key.ToString()] = new ProfileTarget
            {
                Input = state.Input is { } input ? InputSources.Hex(input) : null,
                Brightness = state.Brightness,
            };
        }
        return result;
    }

    private async Task<ProfileStepResult> ApplyOneAsync(AppConfig config, string key, ProfileTarget target, Func<MonitorEntry, byte, Task> switchInput, CancellationToken ct)
    {
        var monitor = _commands.Registry.Resolve(key, m => config.Find(m.Key.ToString())?.Name);
        if (monitor is null || monitor.IsDetached)
            return new ProfileStepResult(key, key, false, L.T("écran non connecté"));

        var name = DisplayNames.MonitorName(config, monitor);
        var details = new List<string>();
        try
        {
            if (await _commands.Registry.EnsureDetectedAsync(monitor, ct).ConfigureAwait(false) == MonitorStatus.NoDdc)
                return new ProfileStepResult(key, name, false, L.T("non pilotable en DDC/CI"));

            if (target.Brightness is { } b)
            {
                var state = await _commands.SetBrightnessAsync(monitor, b, relative: false, ct).ConfigureAwait(false);
                details.Add(L.F("luminosité {0}", state.Brightness));
            }

            if (target.Input is { Length: > 0 } inputText)
            {
                if (!DisplayNames.TryResolveInput(config, monitor.Key, inputText, out var input))
                    return new ProfileStepResult(key, name, false, L.F("source « {0} » inconnue", inputText));
                // Source déjà la bonne d'après l'état : on vérifie sur l'écran, qui a pu changer seul de source.
                var current = _commands.State.Get(monitor.Key).Input;
                if (current == input) current = await _commands.ReadInputAsync(monitor, ct).ConfigureAwait(false);
                if (current != input) await switchInput(monitor, input).ConfigureAwait(false);
                details.Add(DisplayNames.InputLabel(config, monitor.Key, input));
            }

            return new ProfileStepResult(key, name, true, details.Count == 0 ? L.T("rien à changer") : string.Join(", ", details));
        }
        catch (Exception ex) when (ex is DdcException or ObjectDisposedException)
        {
            return new ProfileStepResult(key, name, false, NoDdcResponse);
        }
    }
}
