using ScreenPilot.Core.Config;
using ScreenPilot.Core.Ddc;
using ScreenPilot.Core.Monitors;
using Serilog;

namespace ScreenPilot.Core.Commands;

/// <summary>Ce que l'OSD doit afficher, émis avant l'envoi DDC.</summary>
/// <param name="Available">Faux si l'écran visé n'est pas pilotable (l'OSD l'indique).</param>
/// <param name="ShowOsd">Faux quand le geste vient du flyout, qui affiche déjà la valeur.</param>
public sealed record BrightnessFeedback(MonitorEntry Monitor, string Name, int Value, int Max, bool Available, bool ShowOsd = true);

/// <summary>
/// Luminosité au clavier et à la molette. La valeur cible s'accumule localement (pas besoin d'attendre l'écran),
/// avec accélération (plus de 3 gestes en 300 ms = pas doublé) et bornes min/max par écran en % du maximum.
/// L'envoi passe par <see cref="CommandService.SetBrightnessLiveAsync"/> : dernière valeur seulement, 10 écritures/s max.
/// </summary>
public sealed class BrightnessController
{
    public static readonly TimeSpan AccelerationWindow = TimeSpan.FromMilliseconds(300);
    public const int AccelerationThreshold = 3;

    /// <summary>Au-delà, la cible locale est oubliée et on repart de l'état connu de l'écran.</summary>
    public static readonly TimeSpan TargetLifetime = TimeSpan.FromSeconds(2);

    private readonly CommandService _commands;
    private readonly Func<AppConfig> _config;
    private readonly Func<DateTime> _now;
    private readonly ILogger _log;
    private readonly object _lock = new();
    private readonly Dictionary<MonitorKey, (int Value, DateTime At)> _targets = new();
    private readonly Dictionary<MonitorKey, SemaphoreSlim> _gates = new();
    private readonly Queue<DateTime> _recentGestures = new();

    public BrightnessController(CommandService commands, Func<AppConfig> config, ILogger log, Func<DateTime>? now = null)
    {
        _commands = commands;
        _config = config;
        _log = log.ForContext<BrightnessController>();
        _now = now ?? (() => DateTime.UtcNow);
    }

    public event Action<BrightnessFeedback>? Feedback;

    /// <summary>Un geste (touche, répétition de touche, cran de molette) appliqué à chaque écran visé.</summary>
    public Task AdjustAsync(IReadOnlyList<MonitorEntry> monitors, int sign, StepKind kind, int amount = 0, bool showOsd = true)
    {
        var config = _config();
        var step = kind switch
        {
            StepKind.Normal => config.Brightness.Step,
            StepKind.Fine => config.Brightness.FineStep,
            _ => amount,
        };
        var fast = RegisterGesture();
        if (kind == StepKind.Normal && config.Brightness.Acceleration && fast) step *= 2;

        var delta = Math.Sign(sign) * Math.Max(1, step);
        return Task.WhenAll(monitors.Select(m => AdjustOneAsync(m, delta, config, showOsd)));
    }

    /// <summary>
    /// Cible bornée : on ne descend pas sous le plancher et on ne monte pas au-dessus du plafond,
    /// mais un écran déjà hors bornes n'est jamais déplacé dans le sens inverse du geste.
    /// </summary>
    public static int ApplyDelta(int current, int delta, int low, int high)
    {
        if (low > high) (low, high) = (high, low);
        return delta < 0
            ? Math.Max(current + delta, Math.Min(low, current))
            : Math.Min(current + delta, Math.Max(high, current));
    }

    public static (int Low, int High) Bounds(MonitorConfig? monitor, int max)
    {
        var minPct = Math.Clamp(monitor?.BrightnessMin ?? 5, 0, 100);
        var maxPct = Math.Clamp(monitor?.BrightnessMax ?? 100, 0, 100);
        return ((int)Math.Round(minPct * max / 100.0), (int)Math.Round(maxPct * max / 100.0));
    }

    private bool RegisterGesture()
    {
        lock (_lock)
        {
            var now = _now();
            _recentGestures.Enqueue(now);
            while (_recentGestures.Count > 0 && now - _recentGestures.Peek() > AccelerationWindow) _recentGestures.Dequeue();
            return _recentGestures.Count > AccelerationThreshold;
        }
    }

    private async Task AdjustOneAsync(MonitorEntry monitor, int delta, AppConfig config, bool showOsd)
    {
        var name = DisplayNames.MonitorName(config, monitor);
        SemaphoreSlim gate;
        lock (_lock)
        {
            if (!_gates.TryGetValue(monitor.Key, out gate!))
            {
                gate = new SemaphoreSlim(1, 1);
                _gates[monitor.Key] = gate;
            }
        }

        // Une seule évaluation à la fois par écran : deux crans rapides ne doivent pas partir de la même base.
        await gate.WaitAsync().ConfigureAwait(false);
        int target;
        int max;
        int start;
        try
        {
            var status = await _commands.Registry.EnsureDetectedAsync(monitor).ConfigureAwait(false);
            if (status == MonitorStatus.NoDdc)
            {
                Feedback?.Invoke(new BrightnessFeedback(monitor, name, 0, 100, Available: false, showOsd));
                return;
            }

            int? current = null;
            lock (_lock)
            {
                if (_targets.TryGetValue(monitor.Key, out var t) && _now() - t.At < TargetLifetime) current = t.Value;
            }

            var state = _commands.State.Get(monitor.Key);
            if (current is null && (state.Brightness is null || state.BrightnessMax is null))
            {
                state = await _commands.ReadStateAsync(monitor).ConfigureAwait(false);
            }
            current ??= state.Brightness ?? 0;
            max = state.BrightnessMax is > 0 ? state.BrightnessMax.Value : 100;

            var (low, high) = Bounds(config.Find(monitor.Key.ToString()), max);
            start = current.Value;
            target = ApplyDelta(start, delta, low, high);
            lock (_lock) _targets[monitor.Key] = (target, _now());
        }
        catch (Exception ex) when (ex is DdcException or ObjectDisposedException)
        {
            _log.Information("Luminosité de {Monitor} non lue : {Error}", name, ex.Message);
            Feedback?.Invoke(new BrightnessFeedback(monitor, name, 0, 100, Available: false, showOsd));
            return;
        }
        finally
        {
            gate.Release();
        }

        Feedback?.Invoke(new BrightnessFeedback(monitor, name, target, max, Available: true, showOsd));
        if (target == start) return; // en butée : l'OSD le montre, rien à écrire
        try
        {
            await _commands.SetBrightnessLiveAsync(monitor, target).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is DdcException or ObjectDisposedException)
        {
            _log.Information("Luminosité {Value} non appliquée sur {Monitor} : {Error}", target, name, ex.Message);
        }
    }
}
