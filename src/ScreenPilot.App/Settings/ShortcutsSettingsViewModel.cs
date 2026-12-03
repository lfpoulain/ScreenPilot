using System.Collections.ObjectModel;
using System.Windows.Input;
using ScreenPilot.App.Infrastructure;
using ScreenPilot.App.Input;
using ScreenPilot.Core.Commands;
using ScreenPilot.Core.Config;
using ScreenPilot.Core.Monitors;

namespace ScreenPilot.App.Settings;

/// <summary>
/// Page « Raccourcis ». Les actions de luminosité s'éditent ici ; les autres commandes (sources, profils,
/// étape 5) sont conservées telles quelles et affichées en lecture seule.
/// </summary>
public sealed class ShortcutsSettingsViewModel : ObservableObject
{
    private readonly ConfigStore _config;
    private readonly MonitorRegistry _registry;
    private readonly HotkeyManager _hotkeys;

    internal ShortcutsSettingsViewModel(ConfigStore config, MonitorRegistry registry, HotkeyManager hotkeys)
    {
        _config = config;
        _registry = registry;
        _hotkeys = hotkeys;
        AddCommand = new RelayCommand(() => Rows.Add(new ShortcutRowViewModel(this, "", null)));
        RestoreDefaultsCommand = new RelayCommand(RestoreDefaults);
        hotkeys.StatusesChanged += RefreshStatuses;
        Reload();
    }

    public ObservableCollection<ShortcutRowViewModel> Rows { get; } = new();

    public IReadOnlyList<Choice> ActionChoices { get; } = new[]
    {
        new Choice("+step", "Luminosité + (pas)"),
        new Choice("-step", "Luminosité − (pas)"),
        new Choice("+fineStep", "Luminosité + (pas fin)"),
        new Choice("-fineStep", "Luminosité − (pas fin)"),
    };

    public IReadOnlyList<Choice> MonitorChoices { get; private set; } = Array.Empty<Choice>();

    public ICommand AddCommand { get; }

    public ICommand RestoreDefaultsCommand { get; }

    public void Reload()
    {
        var config = _config.Current;
        var monitors = new List<Choice> { new("", "Cible par défaut") };
        monitors.AddRange(_registry.Monitors.Select(m => new Choice(m.Key.ToString(), DisplayNames.MonitorName(config, m))));
        MonitorChoices = monitors;
        Raise(nameof(MonitorChoices));

        Rows.Clear();
        foreach (var (combo, command) in config.Hotkeys)
            Rows.Add(new ShortcutRowViewModel(this, combo, command));
        RefreshStatuses();
    }

    /// <summary>Saisie d'une combinaison : les raccourcis sont suspendus, sinon Windows les intercepterait.</summary>
    public void BeginCapture() => _hotkeys.Suspend();

    public void EndCapture() => _hotkeys.Resume();

    internal void Remove(ShortcutRowViewModel row)
    {
        Rows.Remove(row);
        Save();
    }

    internal void Save()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Rows)
        {
            if (row.CanonicalCombo is { } combo && row.Command is { } command) map.TryAdd(combo, command);
        }
        _config.Update(c => c.Hotkeys = map);
    }

    internal void EnsureMonitorChoice(string key)
    {
        if (MonitorChoices.Any(c => c.Value.Equals(key, StringComparison.OrdinalIgnoreCase))) return;
        MonitorChoices = MonitorChoices.Append(new Choice(key, $"{key} (non connecté)")).ToList();
        Raise(nameof(MonitorChoices));
    }

    private void RestoreDefaults()
    {
        _config.Update(c =>
        {
            foreach (var (combo, command) in AppConfig.DefaultHotkeys) c.Hotkeys[combo] = command;
        });
        Reload();
    }

    private void RefreshStatuses()
    {
        var statuses = _hotkeys.Statuses;
        foreach (var row in Rows)
        {
            HotkeyStatus? status = null;
            foreach (var (combo, value) in statuses)
            {
                if (row.CanonicalCombo is not null && HotkeyCombo.Normalize(combo) == row.CanonicalCombo)
                {
                    status = value;
                    break;
                }
            }
            row.Status = status;
        }
    }
}

public sealed class ShortcutRowViewModel : ObservableObject
{
    private readonly ShortcutsSettingsViewModel _owner;
    private readonly string? _otherCommand;
    private string _combo;
    private Choice? _action;
    private Choice? _monitor;
    private HotkeyStatus? _status;

    internal ShortcutRowViewModel(ShortcutsSettingsViewModel owner, string combo, string? command)
    {
        _owner = owner;
        _combo = HotkeyCombo.Normalize(combo) ?? combo;
        RemoveCommand = new RelayCommand(() => _owner.Remove(this));

        var parsed = command is null ? new BrightnessAction(null, 1, StepKind.Normal) : HotkeyCommandParser.Parse(command);
        if (parsed is BrightnessAction { Step: not StepKind.Fixed } b)
        {
            var value = (b.Sign < 0 ? "-" : "+") + (b.Step == StepKind.Fine ? "fineStep" : "step");
            _action = owner.ActionChoices.First(c => c.Value == value);
            if (b.Monitor is not null) owner.EnsureMonitorChoice(b.Monitor);
            _monitor = owner.MonitorChoices.FirstOrDefault(c => c.Value.Equals(b.Monitor ?? "", StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            _otherCommand = command;
        }
    }

    public string Combo
    {
        get => _combo;
        set
        {
            if (!Set(ref _combo, value)) return;
            Raise(nameof(HasCombo));
            _owner.Save();
        }
    }

    public bool HasCombo => CanonicalCombo is not null;

    internal string? CanonicalCombo => HotkeyCombo.Normalize(_combo);

    public bool IsBrightness => _otherCommand is null;

    /// <summary>Commande non éditable ici (source, profil) : affichée telle quelle.</summary>
    public string? OtherCommand => _otherCommand;

    public Choice? Action
    {
        get => _action;
        set
        {
            if (Set(ref _action, value)) _owner.Save();
        }
    }

    public Choice? Monitor
    {
        get => _monitor;
        set
        {
            if (Set(ref _monitor, value)) _owner.Save();
        }
    }

    internal string? Command
    {
        get
        {
            if (_otherCommand is not null) return _otherCommand;
            if (_action is null) return null;
            var monitor = string.IsNullOrEmpty(_monitor?.Value) ? null : _monitor!.Value;
            return HotkeyCommandParser.Parse($"brightness {_action.Value}") is BrightnessAction b ? (b with { Monitor = monitor }).Format() : null;
        }
    }

    public HotkeyStatus? Status
    {
        get => _status;
        set
        {
            if (!Set(ref _status, value)) return;
            Raise(nameof(StatusText));
            Raise(nameof(IsProblem));
        }
    }

    public string StatusText => !HasCombo
        ? "Cliquez dans le champ puis appuyez sur la combinaison"
        : _status switch
        {
            HotkeyStatus.Active => "Actif",
            HotkeyStatus.AlreadyUsed => "Déjà utilisé par une autre application",
            HotkeyStatus.Duplicate => "En double",
            HotkeyStatus.InvalidCommand => "Commande invalide",
            HotkeyStatus.InvalidCombo => "Combinaison refusée par Windows",
            HotkeyStatus.Suspended => "En pause pendant la saisie",
            _ => "",
        };

    public bool IsProblem => HasCombo && _status is HotkeyStatus.AlreadyUsed or HotkeyStatus.Duplicate or HotkeyStatus.InvalidCommand or HotkeyStatus.InvalidCombo;

    public ICommand RemoveCommand { get; }
}
