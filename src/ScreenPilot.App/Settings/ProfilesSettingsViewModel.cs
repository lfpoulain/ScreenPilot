using ScreenPilot.Core;
using System.Collections.ObjectModel;
using System.Windows.Input;
using ScreenPilot.App.Infrastructure;
using ScreenPilot.Core.Commands;
using ScreenPilot.Core.Config;
using ScreenPilot.Core.Ddc;
using ScreenPilot.Core.Monitors;

namespace ScreenPilot.App.Settings;

/// <summary>Page « Profils » : un profil = (écran → source, luminosité). Enregistré à chaque modification.</summary>
public sealed class ProfilesSettingsViewModel : ObservableObject
{
    private readonly ConfigStore _config;
    private readonly CommandService _commands;
    private readonly ProfileService _profiles;
    private readonly Action<string> _apply;
    private string _newName = "";
    private string? _error;

    internal ProfilesSettingsViewModel(ConfigStore config, CommandService commands, ProfileService profiles, Action<string> apply)
    {
        _config = config;
        _commands = commands;
        _profiles = profiles;
        _apply = apply;
        CreateCommand = new RelayCommand(() => _ = CreateAsync());
        Reload();
    }

    public ObservableCollection<ProfileEditViewModel> Profiles { get; } = new();

    public bool IsEmpty => Profiles.Count == 0;

    public string NewName
    {
        get => _newName;
        set
        {
            if (Set(ref _newName, value)) Error = null;
        }
    }

    public string? Error
    {
        get => _error;
        private set
        {
            if (Set(ref _error, value)) Raise(nameof(HasError));
        }
    }

    public bool HasError => Error is not null;

    public ICommand CreateCommand { get; }

    internal AppConfig Config => _config.Current;

    internal MonitorRegistry Registry => _commands.Registry;

    public void Reload()
    {
        var expanded = Profiles.FirstOrDefault(p => p.IsExpanded)?.Name;
        Profiles.Clear();
        foreach (var (name, targets) in _config.Current.Profiles.OrderBy(p => p.Key, StringComparer.CurrentCultureIgnoreCase))
            Profiles.Add(new ProfileEditViewModel(this, name, targets) { IsExpanded = name == expanded });
        Raise(nameof(IsEmpty));
    }

    internal string? ValidateName(string name, string? current)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0) return L.T("Donnez un nom au profil.");
        var clash = _config.Current.Profiles.Keys.Any(k => string.Equals(k, trimmed, StringComparison.OrdinalIgnoreCase)
                                                           && !string.Equals(k, current, StringComparison.OrdinalIgnoreCase));
        return clash ? L.F("Un profil « {0} » existe déjà.", trimmed) : null;
    }

    internal void Save(string name, Dictionary<string, ProfileTarget> targets) =>
        _config.Update(c => c.Profiles[name] = targets);

    /// <summary>Renomme le profil et les raccourcis « profile Ancien » qui le visent.</summary>
    internal void Rename(string oldName, string newName)
    {
        _config.Update(c =>
        {
            if (!c.Profiles.Remove(oldName, out var targets)) return;
            c.Profiles[newName] = targets;
            foreach (var (combo, command) in c.Hotkeys.ToList())
            {
                if (HotkeyCommandParser.Parse(command) is ProfileAction p && string.Equals(p.Profile, oldName, StringComparison.OrdinalIgnoreCase))
                    c.Hotkeys[combo] = new ProfileAction(newName).Format();
            }
        });
    }

    internal void Delete(ProfileEditViewModel profile)
    {
        _config.Update(c => c.Profiles.Remove(profile.Name));
        Profiles.Remove(profile);
        Raise(nameof(IsEmpty));
    }

    internal void Apply(string name) => _apply(name);

    private async Task CreateAsync()
    {
        if (ValidateName(NewName, null) is { } error)
        {
            Error = error;
            return;
        }

        // État frais avant la capture : la source et la luminosité réelles de chaque écran.
        foreach (var m in Registry.Monitors.Where(m => !m.IsDetached && _commands.State.Get(m.Key).Status == MonitorStatus.Ok))
        {
            try
            {
                await _commands.ReadStateAsync(m);
            }
            catch (Exception ex) when (ex is DdcException or ObjectDisposedException)
            {
            }
        }

        var name = NewName.Trim();
        Save(name, _profiles.CaptureCurrent());
        NewName = "";
        Reload();
        var created = Profiles.FirstOrDefault(p => p.Name == name);
        if (created is not null) created.IsExpanded = true;
    }
}

public sealed class ProfileEditViewModel : ObservableObject
{
    private readonly ProfilesSettingsViewModel _owner;
    private string _name;
    private string _editName;
    private string? _nameError;
    private bool _isExpanded;

    internal ProfileEditViewModel(ProfilesSettingsViewModel owner, string name, Dictionary<string, ProfileTarget> targets)
    {
        _owner = owner;
        _name = name;
        _editName = name;
        ApplyCommand = new RelayCommand(() => owner.Apply(_name));
        DeleteCommand = new RelayCommand(() => owner.Delete(this));

        var config = owner.Config;
        var keys = owner.Registry.Monitors.Where(m => !m.IsDetached).Select(m => m.Key.ToString())
            .Concat(targets.Keys)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var key in keys)
        {
            targets.TryGetValue(key, out var target);
            var monitor = owner.Registry.Monitors.FirstOrDefault(m => string.Equals(m.Key.ToString(), key, StringComparison.OrdinalIgnoreCase));
            Rows.Add(new ProfileRowViewModel(this, key, monitor, config, target));
        }
    }

    public string Name => _name;

    /// <summary>Champ de renommage, appliqué à la perte du focus.</summary>
    public string EditName
    {
        get => _editName;
        set
        {
            if (!Set(ref _editName, value)) return;
            NameError = _owner.ValidateName(value, _name);
            if (NameError is null && !string.Equals(value.Trim(), _name, StringComparison.Ordinal))
            {
                var newName = value.Trim();
                _owner.Rename(_name, newName);
                _name = newName;
                Raise(nameof(Name));
            }
        }
    }

    public string? NameError
    {
        get => _nameError;
        private set
        {
            if (Set(ref _nameError, value)) Raise(nameof(HasNameError));
        }
    }

    public bool HasNameError => NameError is not null;

    public bool IsExpanded
    {
        get => _isExpanded;
        set => Set(ref _isExpanded, value);
    }

    public string Summary => Rows.Count(r => r.IsIncluded) switch
    {
        0 => L.T("Ne change rien"),
        1 => L.T("1 écran"),
        var n => L.F("{0} écrans", n),
    };

    public ObservableCollection<ProfileRowViewModel> Rows { get; } = new();

    public ICommand ApplyCommand { get; }

    public ICommand DeleteCommand { get; }

    internal void Save()
    {
        var targets = new Dictionary<string, ProfileTarget>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Rows.Where(r => r.IsIncluded))
            targets[row.Key] = new ProfileTarget { Input = row.Input?.Value is { Length: > 0 } i ? i : null, Brightness = row.SetBrightness ? row.Brightness : null };
        _owner.Save(_name, targets);
        Raise(nameof(Summary));
    }
}

public sealed class ProfileRowViewModel : ObservableObject
{
    private static readonly Choice Unchanged = new("", L.T("Ne pas changer"));

    private readonly ProfileEditViewModel _owner;
    private Choice? _input;
    private bool _setBrightness;
    private int _brightness;

    internal ProfileRowViewModel(ProfileEditViewModel owner, string key, MonitorEntry? monitor, AppConfig config, ProfileTarget? target)
    {
        _owner = owner;
        Key = key;
        MonitorName = monitor is null ? L.F("{0} (non connecté)", config.Find(key)?.Name ?? key) : DisplayNames.MonitorName(config, monitor);

        var choices = new List<Choice> { Unchanged };
        if (monitor is not null)
            choices.AddRange(DisplayNames.Inputs(config, monitor, includeHidden: true).Select(v => new Choice(InputSources.Hex(v.Code), v.Label)));

        if (target?.Input is { Length: > 0 } wanted)
        {
            var code = monitor is not null && DisplayNames.TryResolveInput(config, monitor.Key, wanted, out var c) ? InputSources.Hex(c) : wanted;
            if (choices.All(x => !x.Value.Equals(code, StringComparison.OrdinalIgnoreCase)))
            {
                var label = monitor is not null && InputSources.TryParse(code, out var parsed)
                    ? DisplayNames.InputLabel(config, monitor.Key, parsed)
                    : code;
                choices.Add(new Choice(code, label));
            }
            _input = choices.First(x => x.Value.Equals(code, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            _input = Unchanged;
        }

        InputChoices = choices;
        _setBrightness = target?.Brightness is not null;
        _brightness = target?.Brightness ?? 50;
    }

    public string Key { get; }

    public string MonitorName { get; }

    public IReadOnlyList<Choice> InputChoices { get; }

    public bool IsIncluded => !string.IsNullOrEmpty(_input?.Value) || _setBrightness;

    public Choice? Input
    {
        get => _input;
        set
        {
            if (Set(ref _input, value)) _owner.Save();
        }
    }

    public bool SetBrightness
    {
        get => _setBrightness;
        set
        {
            if (Set(ref _setBrightness, value)) _owner.Save();
        }
    }

    public int Brightness
    {
        get => _brightness;
        set
        {
            if (Set(ref _brightness, Math.Clamp(value, 0, 100)) && _setBrightness) _owner.Save();
        }
    }
}
