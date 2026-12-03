using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows;
using ScreenPilot.App.Infrastructure;
using ScreenPilot.Core.Commands;
using ScreenPilot.Core.Config;
using ScreenPilot.Core.Ddc;
using ScreenPilot.Core.Monitors;
using ScreenPilot.Core;
using Serilog;

namespace ScreenPilot.App.Settings;

/// <summary>Page « Écrans » : une carte dépliable par écran connecté.</summary>
public sealed class MonitorsSettingsViewModel : ObservableObject
{
    private readonly MonitorRegistry _registry;
    private readonly StateStore _state;
    private readonly ConfigStore _config;
    private readonly ILogger _log;

    public MonitorsSettingsViewModel(MonitorRegistry registry, StateStore state, ConfigStore config, ILogger log)
    {
        _registry = registry;
        _state = state;
        _config = config;
        _log = log;
    }

    public ObservableCollection<MonitorSettingsViewModel> Monitors { get; } = new();

    public bool IsEmpty => Monitors.Count == 0;

    public bool IsReadOnly => _config.IsReadOnly;

    /// <summary>Reconstruit la liste à l'ouverture de la fenêtre et après chaque ré-énumération.</summary>
    public void Reload()
    {
        var expanded = Monitors.FirstOrDefault(m => m.IsExpanded)?.Key;
        foreach (var m in Monitors) m.FlushPendingSave();
        Monitors.Clear();
        foreach (var entry in _registry.Monitors)
            Monitors.Add(new MonitorSettingsViewModel(entry, _registry, _state, _config, _log));

        var toExpand = Monitors.FirstOrDefault(m => m.Key == expanded) ?? Monitors.FirstOrDefault();
        if (toExpand is not null) toExpand.IsExpanded = true;
        Raise(nameof(IsEmpty));
    }

    public void FlushPendingSaves()
    {
        foreach (var m in Monitors) m.FlushPendingSave();
    }
}

public sealed class MonitorSettingsViewModel : ObservableObject
{
    private readonly MonitorEntry _entry;
    private readonly MonitorRegistry _registry;
    private readonly ConfigStore _config;
    private readonly ILogger _log;
    private readonly DispatcherTimer _saveName;
    private string _name;
    private string _newManualCode = "";
    private string? _manualError;
    private string _capabilities;
    private bool _isReadingCaps;
    private bool _isExpanded;

    public MonitorSettingsViewModel(MonitorEntry entry, MonitorRegistry registry, StateStore state, ConfigStore config, ILogger log)
    {
        _entry = entry;
        _registry = registry;
        _config = config;
        _log = log;
        _name = config.Current.Find(entry.Key.ToString())?.Name ?? "";
        _capabilities = entry.Capabilities?.Raw ?? "";
        Status = state.Get(entry.Key).Status;

        _saveName = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _saveName.Tick += (_, _) => FlushPendingSave();

        AddManualCommand = new RelayCommand(AddManual);
        ReadCapabilitiesCommand = new RelayCommand(() => _ = ReadCapabilitiesAsync());
        CopyCapabilitiesCommand = new RelayCommand(() =>
        {
            if (Capabilities.Length > 0) Clipboard.SetText(Capabilities);
        });
        RebuildInputs();
    }

    public string Key => _entry.Key.ToString();

    /// <summary>Nom EDID, affiché en indication tant que l'utilisateur n'a rien saisi.</summary>
    public string EdidName => _entry.Name;

    public string Title => string.IsNullOrWhiteSpace(_name) ? _entry.Name : _name.Trim();

    public string Subtitle => _entry.Capabilities?.Model is { Length: > 0 } model && model != _entry.Name
        ? $"{model} · {Key}"
        : Key;

    public MonitorStatus Status { get; }

    public bool IsDdc => Status is MonitorStatus.Ok or MonitorStatus.Unknown;

    public string? StatusText => Status switch
    {
        MonitorStatus.NoDdc => L.T("Cet écran ne répond pas en DDC/CI. Activez DDC/CI dans son menu, ou branchez-le sans adaptateur ni dock. Le renommage reste possible."),
        MonitorStatus.NoResponse => L.T("Cet écran n'a pas répondu à la dernière commande."),
        _ => null,
    };

    public bool HasStatusText => StatusText is not null;

    public bool IsExpanded
    {
        get => _isExpanded;
        set => Set(ref _isExpanded, value);
    }

    /// <summary>Enregistré 400 ms après la dernière frappe.</summary>
    public string Name
    {
        get => _name;
        set
        {
            if (!Set(ref _name, value)) return;
            Raise(nameof(Title));
            _saveName.Stop();
            _saveName.Start();
        }
    }

    public ObservableCollection<InputSettingsViewModel> Inputs { get; } = new();

    /// <summary>Retour automatique après un changement de source non confirmé.</summary>
    public bool AutoRevertEnabled
    {
        get => _config.Current.Find(Key)?.AutoRevertSeconds is > 0;
        set
        {
            Update(m => m.AutoRevertSeconds = value ? (m.AutoRevertSeconds is > 0 ? m.AutoRevertSeconds : 15) : null);
            Raise(nameof(AutoRevertEnabled));
            Raise(nameof(AutoRevertSeconds));
        }
    }

    public int AutoRevertSeconds
    {
        get => _config.Current.Find(Key)?.AutoRevertSeconds is int s and > 0 ? s : 15;
        set
        {
            var v = Math.Clamp(value, 5, 60);
            Update(m => m.AutoRevertSeconds = v);
            Raise(nameof(AutoRevertEnabled));
            Raise(nameof(AutoRevertSeconds));
        }
    }

    /// <summary>Plancher au clavier et à la molette, en % du maximum de l'écran.</summary>
    public int BrightnessMin
    {
        get => _config.Current.Find(Key)?.BrightnessMin ?? 5;
        set
        {
            var v = Math.Clamp(value, 0, 100);
            Update(m =>
            {
                m.BrightnessMin = v;
                if (m.BrightnessMax < v) m.BrightnessMax = v;
            });
            Raise(nameof(BrightnessMin));
            Raise(nameof(BrightnessMax));
        }
    }

    /// <summary>Plafond au clavier et à la molette, en % du maximum de l'écran.</summary>
    public int BrightnessMax
    {
        get => _config.Current.Find(Key)?.BrightnessMax ?? 100;
        set
        {
            var v = Math.Clamp(value, 0, 100);
            Update(m =>
            {
                m.BrightnessMax = v;
                if (m.BrightnessMin > v) m.BrightnessMin = v;
            });
            Raise(nameof(BrightnessMin));
            Raise(nameof(BrightnessMax));
        }
    }

    public string NewManualCode
    {
        get => _newManualCode;
        set
        {
            if (Set(ref _newManualCode, value)) ManualError = null;
        }
    }

    public string? ManualError
    {
        get => _manualError;
        private set
        {
            if (Set(ref _manualError, value)) Raise(nameof(HasManualError));
        }
    }

    public bool HasManualError => ManualError is not null;

    public ICommand AddManualCommand { get; }

    public string Capabilities
    {
        get => _capabilities;
        private set
        {
            if (Set(ref _capabilities, value)) Raise(nameof(HasCapabilities));
        }
    }

    public bool HasCapabilities => Capabilities.Length > 0;

    public bool IsReadingCaps
    {
        get => _isReadingCaps;
        private set => Set(ref _isReadingCaps, value);
    }

    public ICommand ReadCapabilitiesCommand { get; }

    public ICommand CopyCapabilitiesCommand { get; }

    public void FlushPendingSave()
    {
        if (!_saveName.IsEnabled) return;
        _saveName.Stop();
        var name = string.IsNullOrWhiteSpace(_name) ? null : _name.Trim();
        Update(m => m.Name = name);
    }

    internal void Update(Action<MonitorConfig> change) =>
        _config.Update(c => change(c.GetOrAdd(Key)));

    internal void RemoveManual(byte code)
    {
        Update(m => m.Inputs.Remove(InputSources.Hex(code)));
        RebuildInputs();
    }

    private void AddManual()
    {
        var text = NewManualCode.Trim();
        if (!InputSources.TryParse(text, out var code) || code == 0)
        {
            ManualError = L.T("Code invalide : un octet hexa, par exemple 1B ou 0x90.");
            return;
        }
        if (Inputs.Any(i => i.Code == code))
        {
            ManualError = L.F("La source {0} est déjà dans la liste.", InputSources.Hex(code));
            return;
        }

        Update(m =>
        {
            var hex = InputSources.Hex(code);
            var input = m.Inputs.TryGetValue(hex, out var existing) ? existing : new InputConfig();
            input.Manual = true;
            input.Hidden = false;
            m.Inputs[hex] = input;
        });
        NewManualCode = "";
        RebuildInputs();
    }

    private async Task ReadCapabilitiesAsync()
    {
        if (IsReadingCaps) return;
        IsReadingCaps = true;
        try
        {
            var caps = await _registry.ReadCapabilitiesAsync(_entry, refresh: true);
            Capabilities = caps.Raw;
            RebuildInputs();
            Raise(nameof(Subtitle));
        }
        catch (Exception ex) when (ex is DdcException or ObjectDisposedException)
        {
            _log.Information("Lecture des capabilities de {Monitor} impossible : {Error}", Title, ex.Message);
            Capabilities = L.F("Pas de réponse de l'écran ({0}).", ex.Message);
        }
        finally
        {
            IsReadingCaps = false;
        }
    }

    private void RebuildInputs()
    {
        Inputs.Clear();
        foreach (var view in DisplayNames.Inputs(_config.Current, _entry, includeHidden: true))
            Inputs.Add(new InputSettingsViewModel(this, view));
    }
}

/// <summary>Une ligne du tableau des sources : visible, code, nom.</summary>
public sealed class InputSettingsViewModel : ObservableObject
{
    private readonly MonitorSettingsViewModel _owner;
    private readonly DispatcherTimer _saveName;
    private string _name;
    private bool _visible;

    public InputSettingsViewModel(MonitorSettingsViewModel owner, InputView view)
    {
        _owner = owner;
        Code = view.Code;
        Manual = view.Manual && !view.Announced;
        _name = view.CustomName ?? "";
        _visible = !view.Hidden;
        _saveName = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _saveName.Tick += (_, _) =>
        {
            _saveName.Stop();
            var name = string.IsNullOrWhiteSpace(_name) ? null : _name.Trim();
            Save(i => i.Name = name);
        };
        RemoveCommand = new RelayCommand(() => _owner.RemoveManual(Code));
    }

    public byte Code { get; }

    public string CodeText => InputSources.Hex(Code);

    /// <summary>Nom MCCS ou « 0x1B », en indication dans le champ vide.</summary>
    public string DefaultName => InputSources.DefaultName(Code);

    public bool Manual { get; }

    public ICommand RemoveCommand { get; }

    public string Name
    {
        get => _name;
        set
        {
            if (!Set(ref _name, value)) return;
            _saveName.Stop();
            _saveName.Start();
        }
    }

    public bool Visible
    {
        get => _visible;
        set
        {
            if (Set(ref _visible, value)) Save(i => i.Hidden = !value);
        }
    }

    private void Save(Action<InputConfig> change) =>
        _owner.Update(m =>
        {
            var hex = InputSources.Hex(Code);
            var input = m.Inputs.TryGetValue(hex, out var existing) ? existing : new InputConfig();
            change(input);
            m.Inputs[hex] = input;
        });
}
