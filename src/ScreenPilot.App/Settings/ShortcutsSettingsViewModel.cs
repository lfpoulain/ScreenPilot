using System.Collections.ObjectModel;
using System.Windows.Input;
using ScreenPilot.App.Infrastructure;
using ScreenPilot.App.Input;
using ScreenPilot.Core.Commands;
using ScreenPilot.Core.Config;
using ScreenPilot.Core.Ddc;
using ScreenPilot.Core.Monitors;
using ScreenPilot.Core;

namespace ScreenPilot.App.Settings;

/// <summary>
/// Page « Raccourcis » : luminosité, changement de source, profil. Une commande que la page ne sait pas représenter
/// (pas fixe « +10 » écrit à la main) est conservée telle quelle et affichée en lecture seule.
/// </summary>
public sealed class ShortcutsSettingsViewModel : ObservableObject
{
    public const string InputKind = "input";
    public const string ProfileKind = "profile";
    public const string PickerKind = "profiles";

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
        new Choice("+step", L.T("Luminosité +")),
        new Choice("-step", L.T("Luminosité −")),
        new Choice("+fineStep", L.T("Luminosité + fin")),
        new Choice("-fineStep", L.T("Luminosité − fin")),
        new Choice(InputKind, L.T("Source")),
        new Choice(PickerKind, L.T("Sélecteur de profils")),
        new Choice(ProfileKind, L.T("Profil précis")),
    };

    /// <summary>Écrans connectés, plus « Cible par défaut » (valeur vide) pour la luminosité.</summary>
    public IReadOnlyList<Choice> MonitorChoices { get; private set; } = Array.Empty<Choice>();

    public IReadOnlyList<Choice> ProfileChoices { get; private set; } = Array.Empty<Choice>();

    public ICommand AddCommand { get; }

    public ICommand RestoreDefaultsCommand { get; }

    internal AppConfig Config => _config.Current;

    internal MonitorRegistry Registry => _registry;

    public void Reload()
    {
        var config = _config.Current;
        var monitors = new List<Choice> { new("", L.T("Cible par défaut")) };
        monitors.AddRange(_registry.Monitors.Where(m => !m.IsDetached).Select(m => new Choice(m.Key.ToString(), DisplayNames.MonitorName(config, m))));
        MonitorChoices = monitors;
        ProfileChoices = config.Profiles.Keys.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).Select(n => new Choice(n, n)).ToList();
        Raise(nameof(MonitorChoices));
        Raise(nameof(ProfileChoices));

        Rows.Clear();
        foreach (var (combo, command) in config.Hotkeys)
            Rows.Add(new ShortcutRowViewModel(this, combo, command));
        RefreshStatuses();
    }

    /// <summary>
    /// Profils créés, renommés ou supprimés ailleurs : on recharge, sinon le prochain enregistrement de cette page
    /// réécrirait les anciennes commandes « profile … ».
    /// </summary>
    public void OnConfigChanged(AppConfig config)
    {
        var known = ProfileChoices.Where(c => !c.Label.EndsWith(L.T("(profil inexistant)"))).Select(c => c.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!known.SetEquals(config.Profiles.Keys)) Reload();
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

    internal Choice EnsureMonitorChoice(string text)
    {
        var config = _config.Current;
        var monitor = _registry.Resolve(text, m => config.Find(m.Key.ToString())?.Name);
        var key = monitor?.Key.ToString() ?? text;
        var existing = MonitorChoices.FirstOrDefault(c => c.Value.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return existing;
        var added = new Choice(key, L.F("{0} (non connecté)", key));
        MonitorChoices = MonitorChoices.Append(added).ToList();
        Raise(nameof(MonitorChoices));
        return added;
    }

    internal Choice EnsureProfileChoice(string name)
    {
        var existing = ProfileChoices.FirstOrDefault(c => c.Value.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return existing;
        var added = new Choice(name, $"{name} {L.T("(profil inexistant)")}");
        ProfileChoices = ProfileChoices.Append(added).ToList();
        Raise(nameof(ProfileChoices));
        return added;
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
    private Choice? _input;
    private Choice? _profile;
    private IReadOnlyList<Choice> _inputChoices = Array.Empty<Choice>();
    private HotkeyStatus? _status;

    internal ShortcutRowViewModel(ShortcutsSettingsViewModel owner, string combo, string? command)
    {
        _owner = owner;
        _combo = HotkeyCombo.Normalize(combo) ?? combo;
        RemoveCommand = new RelayCommand(() => _owner.Remove(this));

        switch (command is null ? new BrightnessAction(null, 1, StepKind.Normal) : HotkeyCommandParser.Parse(command))
        {
            case BrightnessAction { Step: not StepKind.Fixed } b:
                _action = owner.ActionChoices.First(c => c.Value == (b.Sign < 0 ? "-" : "+") + (b.Step == StepKind.Fine ? "fineStep" : "step"));
                _monitor = b.Monitor is null ? owner.MonitorChoices[0] : owner.EnsureMonitorChoice(b.Monitor);
                break;
            case InputAction i:
                _action = owner.ActionChoices.First(c => c.Value == ShortcutsSettingsViewModel.InputKind);
                _monitor = owner.EnsureMonitorChoice(i.Monitor);
                RebuildInputChoices();
                _input = FindOrAddInput(i.Input);
                break;
            case ProfileAction p:
                _action = owner.ActionChoices.First(c => c.Value == ShortcutsSettingsViewModel.ProfileKind);
                _profile = owner.EnsureProfileChoice(p.Profile);
                break;
            case ProfilePickerAction:
                _action = owner.ActionChoices.First(c => c.Value == ShortcutsSettingsViewModel.PickerKind);
                break;
            default:
                _otherCommand = command;
                break;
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

    public bool IsEditable => _otherCommand is null;

    /// <summary>Commande écrite à la main que la page ne sait pas éditer : affichée telle quelle.</summary>
    public string? OtherCommand => _otherCommand;

    private string? Kind => _action?.Value switch
    {
        ShortcutsSettingsViewModel.InputKind => ShortcutsSettingsViewModel.InputKind,
        ShortcutsSettingsViewModel.ProfileKind => ShortcutsSettingsViewModel.ProfileKind,
        ShortcutsSettingsViewModel.PickerKind => ShortcutsSettingsViewModel.PickerKind,
        null => null,
        _ => "brightness",
    };

    public bool ShowMonitor => IsEditable && Kind is "brightness" or ShortcutsSettingsViewModel.InputKind;

    public bool ShowInput => IsEditable && Kind == ShortcutsSettingsViewModel.InputKind;

    public bool ShowProfile => IsEditable && Kind == ShortcutsSettingsViewModel.ProfileKind;

    public Choice? Action
    {
        get => _action;
        set
        {
            var previousKind = Kind;
            if (!Set(ref _action, value)) return;
            if (Kind != previousKind)
            {
                // Changer de source vise toujours un écran précis.
                if (Kind == ShortcutsSettingsViewModel.InputKind && string.IsNullOrEmpty(_monitor?.Value))
                    _monitor = _owner.MonitorChoices.Skip(1).FirstOrDefault();
                if (Kind == "brightness" && _monitor is null) _monitor = _owner.MonitorChoices[0];
                RebuildInputChoices();
                Raise(nameof(Monitor));
                Raise(nameof(ShowMonitor));
                Raise(nameof(ShowInput));
                Raise(nameof(ShowProfile));
            }
            _owner.Save();
            Raise(nameof(StatusText));
        }
    }

    public Choice? Monitor
    {
        get => _monitor;
        set
        {
            if (!Set(ref _monitor, value)) return;
            RebuildInputChoices();
            _owner.Save();
            Raise(nameof(StatusText));
        }
    }

    public IReadOnlyList<Choice> InputChoices
    {
        get => _inputChoices;
        private set => Set(ref _inputChoices, value);
    }

    public Choice? Input
    {
        get => _input;
        set
        {
            if (!Set(ref _input, value)) return;
            _owner.Save();
            Raise(nameof(StatusText));
        }
    }

    public Choice? Profile
    {
        get => _profile;
        set
        {
            if (!Set(ref _profile, value)) return;
            _owner.Save();
            Raise(nameof(StatusText));
        }
    }

    /// <summary>Commande pour la config, ou null si incomplète (pas enregistrée).</summary>
    internal string? Command
    {
        get
        {
            if (_otherCommand is not null) return _otherCommand;
            switch (Kind)
            {
                case ShortcutsSettingsViewModel.InputKind:
                    return string.IsNullOrEmpty(_monitor?.Value) || _input is null ? null : new InputAction(_monitor.Value, _input.Value).Format();
                case ShortcutsSettingsViewModel.ProfileKind:
                    return _profile is null ? null : new ProfileAction(_profile.Value).Format();
                case ShortcutsSettingsViewModel.PickerKind:
                    return new ProfilePickerAction().Format();
                case "brightness":
                    var monitor = string.IsNullOrEmpty(_monitor?.Value) ? null : _monitor!.Value;
                    return HotkeyCommandParser.Parse($"brightness {_action!.Value}") is BrightnessAction b ? (b with { Monitor = monitor }).Format() : null;
                default:
                    return null;
            }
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

    public string StatusText
    {
        get
        {
            if (!HasCombo) return L.T("Cliquez dans le champ puis appuyez sur la combinaison");
            if (Command is null)
            {
                return Kind switch
                {
                    ShortcutsSettingsViewModel.InputKind => L.T("Choisissez l'écran et la source"),
                    ShortcutsSettingsViewModel.ProfileKind => L.T("Choisissez un profil (créez-en dans la page Profils)"),
                    _ => L.T("Action incomplète"),
                };
            }
            var bare = HotkeyCombo.TryParse(_combo, out var parsed) && parsed.IsBareFunctionKey;
            return _status switch
            {
                HotkeyStatus.Active when bare => L.T("Actif · touche réservée à ScreenPilot dans toutes les applications"),
                HotkeyStatus.Active => L.T("Actif"),
                HotkeyStatus.AlreadyUsed => L.T("Déjà utilisé par une autre application"),
                HotkeyStatus.Duplicate => L.T("En double"),
                HotkeyStatus.InvalidCommand => L.T("Commande invalide"),
                HotkeyStatus.InvalidCombo => L.T("Combinaison refusée par Windows"),
                HotkeyStatus.Suspended => L.T("En pause pendant la saisie"),
                _ => "",
            };
        }
    }

    public bool IsProblem => HasCombo && (Command is null || _status is HotkeyStatus.AlreadyUsed or HotkeyStatus.Duplicate or HotkeyStatus.InvalidCommand or HotkeyStatus.InvalidCombo);

    public ICommand RemoveCommand { get; }

    private void RebuildInputChoices()
    {
        if (Kind != ShortcutsSettingsViewModel.InputKind || string.IsNullOrEmpty(_monitor?.Value))
        {
            InputChoices = Array.Empty<Choice>();
            return;
        }

        var config = _owner.Config;
        var entry = _owner.Registry.Monitors.FirstOrDefault(m => m.Key.ToString().Equals(_monitor.Value, StringComparison.OrdinalIgnoreCase));
        InputChoices = entry is null
            ? Array.Empty<Choice>()
            : DisplayNames.Inputs(config, entry, includeHidden: true).Select(v => new Choice(InputSources.Hex(v.Code), v.Label)).ToList();
        if (_input is not null && InputChoices.All(c => c.Value != _input.Value)) _input = null;
        Raise(nameof(Input));
    }

    private Choice FindOrAddInput(string text)
    {
        var config = _owner.Config;
        var entry = _owner.Registry.Monitors.FirstOrDefault(m => m.Key.ToString().Equals(_monitor?.Value, StringComparison.OrdinalIgnoreCase));
        var hex = entry is not null && DisplayNames.TryResolveInput(config, entry.Key, text, out var code) ? InputSources.Hex(code) : text;
        var existing = InputChoices.FirstOrDefault(c => c.Value.Equals(hex, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return existing;
        var added = new Choice(hex, hex);
        InputChoices = InputChoices.Append(added).ToList();
        return added;
    }
}
