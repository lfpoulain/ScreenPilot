using ScreenPilot.Core;
using System.Windows.Threading;
using ScreenPilot.App.Infrastructure;
using ScreenPilot.App.Osd;
using ScreenPilot.Core.Commands;
using ScreenPilot.Core.Config;
using ScreenPilot.Core.Ddc;
using ScreenPilot.Core.Monitors;
using Serilog;
using Wpf.Ui.Controls;

namespace ScreenPilot.App.Actions;

/// <summary>
/// Changement de source et profils vus de l'app : OSD de confirmation et retour automatique
/// (option par écran, <see cref="MonitorConfig.AutoRevertSeconds"/>). Toutes les méthodes s'appellent sur le thread UI.
/// </summary>
internal sealed class InputSwitcher
{
    private readonly CommandService _commands;
    private readonly ProfileService _profiles;
    private readonly ConfigStore _config;
    private readonly OsdService _osd;
    private readonly ILogger _log;
    private readonly List<PendingRevert> _pending = new();
    private readonly DispatcherTimer _tick;
    private RevertPromptWindow? _prompt;
    private DateTime _deadline;
    private TimeSpan _window = TimeSpan.FromSeconds(1);
    private ProfilePickerWindow? _picker;
    private string? _lastProfile;

    public InputSwitcher(CommandService commands, ProfileService profiles, ConfigStore config, OsdService osd, ILogger log)
    {
        _commands = commands;
        _profiles = profiles;
        _config = config;
        _osd = osd;
        _log = log.ForContext<InputSwitcher>();
        _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _tick.Tick += (_, _) => OnTick();
    }

    private sealed record PendingRevert(MonitorKey Key, string Name, byte Previous, string PreviousLabel, string NewLabel, IntPtr HMonitor);

    /// <returns>Vrai si l'écran a accepté la commande.</returns>
    public async Task<bool> SwitchAsync(MonitorEntry monitor, byte input, bool showOsd = true)
    {
        var config = _config.Current;
        var name = DisplayNames.MonitorName(config, monitor);
        var label = DisplayNames.InputLabel(config, monitor.Key, input);

        byte? previous = _commands.State.Get(monitor.Key).Input;
        if (previous is null && !monitor.IsDetached)
        {
            try
            {
                previous = (await _commands.ReadStateAsync(monitor)).Input;
            }
            catch (Exception ex) when (ex is DdcException or ObjectDisposedException)
            {
            }
        }

        try
        {
            await _commands.SetInputAsync(monitor, input);
        }
        catch (Exception ex) when (ex is DdcException or ObjectDisposedException)
        {
            _log.Information("Source {Input} non appliquée sur {Monitor} : {Error}", label, name, ex.Message);
            if (showOsd)
            {
                _osd.ShowMessage(SymbolRegular.Warning24, name,
                    monitor.IsDetached ? L.T("Retour impossible depuis ce PC : l'écran n'écoute plus sur l'entrée qu'il a quittée.") : L.T("Pas de réponse de l'écran."));
            }
            return false;
        }

        if (showOsd) _osd.ShowMessage(SymbolRegular.Desktop24, name, L.F("Source : {0}", label));

        var seconds = config.Find(monitor.Key.ToString())?.AutoRevertSeconds;
        if (seconds is > 0 && previous is { } p && p != input && !monitor.IsDetached)
        {
            var revert = new PendingRevert(monitor.Key, name, p, DisplayNames.InputLabel(config, monitor.Key, p), label, monitor.Physical.HMonitor);
            AddRevert(revert, seconds.Value);
        }
        return true;
    }

    public async Task<ProfileResult> ApplyProfileAsync(string name)
    {
        var result = await _profiles.ApplyAsync(name, (m, input) => SwitchAsync(m, input, showOsd: false));
        if (result.Found) _lastProfile = result.Profile;
        if (!result.Found)
            _osd.ShowMessage(SymbolRegular.Warning24, L.F("Profil « {0} » introuvable", name));
        else if (result.AllApplied)
            _osd.ShowMessage(SymbolRegular.Layer24, L.F("Profil « {0} »", result.Profile), L.T("Appliqué"));
        else
            _osd.ShowMessage(SymbolRegular.Layer24, L.F("Profil « {0} »", result.Profile),
                L.F("{0}/{1} écran(s) : ", result.AppliedCount, result.Steps.Count) + string.Join(" · ", result.Steps.Where(s => !s.Applied).Select(s => $"{s.MonitorName} {s.Detail}")));
        return result;
    }

    /// <summary>
    /// Raccourci du sélecteur : ouvre la liste des profils (le suivant du dernier appliqué est présélectionné) ;
    /// déjà ouverte, passe au profil suivant.
    /// </summary>
    public void ShowProfilePicker()
    {
        if (_picker is { IsOpen: true })
        {
            _picker.SelectNext();
            return;
        }

        var config = _config.Current;
        var names = config.Profiles.Keys.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (names.Count == 0)
        {
            _osd.ShowMessage(SymbolRegular.Layer24, L.T("Aucun profil"), L.T("Créez-en dans Réglages > Profils."));
            return;
        }

        var items = names.Select((n, i) => new ProfilePickerItem(i + 1, n, Summarize(config, n))).ToList();
        var last = _lastProfile is null ? -1 : names.FindIndex(n => string.Equals(n, _lastProfile, StringComparison.OrdinalIgnoreCase));
        _picker = new ProfilePickerWindow(items, (last + 1) % names.Count, name => _ = ApplyProfileAsync(name));
        _picker.Closed += (_, _) => _picker = null;
        _picker.ShowOnCursorMonitor();
    }

    /// <summary>« Asus Droite : Mac, 60 % · Principal Centre : 100 % ».</summary>
    private string Summarize(AppConfig config, string profile)
    {
        var parts = new List<string>();
        foreach (var (key, target) in config.Profiles[profile])
        {
            var monitor = _commands.Registry.Resolve(key, m => config.Find(m.Key.ToString())?.Name);
            var name = monitor is null ? config.Find(key)?.Name ?? key : DisplayNames.MonitorName(config, monitor);
            var details = new List<string>();
            if (target.Input is { Length: > 0 } input)
                details.Add(monitor is not null && DisplayNames.TryResolveInput(config, monitor.Key, input, out var code)
                    ? DisplayNames.InputLabel(config, monitor.Key, code)
                    : input);
            if (target.Brightness is { } b) details.Add($"{b} %");
            if (details.Count > 0) parts.Add($"{name} : {string.Join(", ", details)}");
        }
        return parts.Count == 0 ? L.T("Ne change rien") : string.Join(" · ", parts);
    }

    private void AddRevert(PendingRevert revert, int seconds)
    {
        // Une bascule de plus sur un écran déjà en attente : on garde sa source d'origine.
        var existing = _pending.FindIndex(p => p.Key == revert.Key);
        if (existing >= 0) revert = revert with { Previous = _pending[existing].Previous, PreviousLabel = _pending[existing].PreviousLabel };
        if (existing >= 0) _pending[existing] = revert;
        else _pending.Add(revert);

        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        if (deadline > _deadline)
        {
            _deadline = deadline;
            _window = TimeSpan.FromSeconds(seconds);
        }

        if (_prompt is null)
        {
            _prompt = new RevertPromptWindow(keep: Keep, revert: () => _ = RevertAsync());
            _prompt.Closed += (_, _) =>
            {
                // Fermée par la croix : on considère que l'utilisateur garde la source.
                if (_prompt is not null) Keep();
            };
            UpdatePrompt();
            _prompt.ShowOn(PickVisibleMonitor());
        }
        UpdatePrompt();
        _tick.Start();
        _log.Information("Retour automatique de {Monitor} vers {Input} dans {Seconds} s sans confirmation", revert.Name, revert.PreviousLabel, seconds);
    }

    private void OnTick()
    {
        if (DateTime.UtcNow >= _deadline) _ = RevertAsync();
        else UpdatePrompt();
    }

    private void UpdatePrompt()
    {
        var left = _deadline - DateTime.UtcNow;
        _prompt?.Update(
            _pending.Select(p => L.F("{0} : {1} (était {2})", p.Name, p.NewLabel, p.PreviousLabel)),
            (int)Math.Ceiling(Math.Max(0, left.TotalSeconds)),
            left.TotalMilliseconds / Math.Max(1, _window.TotalMilliseconds));
    }

    private void Keep()
    {
        _log.Information("Source gardée pour {Monitors}", string.Join(", ", _pending.Select(p => p.Name)));
        ClosePrompt();
    }

    private async Task RevertAsync()
    {
        var pending = _pending.ToList();
        ClosePrompt();
        foreach (var p in pending)
        {
            var entry = _commands.Registry.FindByKey(p.Key);
            if (entry is null)
            {
                _osd.ShowMessage(SymbolRegular.Warning24, p.Name, L.T("Retour impossible : écran introuvable."));
                continue;
            }

            _log.Information("Retour automatique de {Monitor} vers {Input}", p.Name, p.PreviousLabel);
            try
            {
                await _commands.SetInputAsync(entry, p.Previous);
                _osd.ShowMessage(SymbolRegular.ArrowUndo24, p.Name, L.F("Retour sur {0}", p.PreviousLabel));
            }
            catch (Exception ex) when (ex is DdcException or ObjectDisposedException)
            {
                _log.Warning("Retour de {Monitor} impossible : {Error}", p.Name, ex.Message);
                _osd.ShowMessage(SymbolRegular.Warning24, p.Name, L.T("Retour impossible depuis ce PC : l'écran n'écoute plus sur l'entrée qu'il a quittée."));
            }
        }
    }

    private void ClosePrompt()
    {
        _tick.Stop();
        _pending.Clear();
        _deadline = DateTime.MinValue;
        var prompt = _prompt;
        _prompt = null;
        prompt?.Close();
    }

    /// <summary>Écran resté visible pour la confirmation : le principal s'il n'a pas basculé, sinon un autre écran, sinon le principal.</summary>
    private IntPtr PickVisibleMonitor()
    {
        var switched = _pending.Select(p => p.HMonitor).ToHashSet();
        var primary = User32.MonitorFromPoint(new User32.POINT { X = 0, Y = 0 }, User32.MONITOR_DEFAULTTONEAREST);
        if (!switched.Contains(primary)) return primary;
        var other = _commands.Registry.Monitors.Select(m => m.Physical.HMonitor).FirstOrDefault(h => !switched.Contains(h) && h != IntPtr.Zero);
        return other != IntPtr.Zero ? other : primary;
    }
}
