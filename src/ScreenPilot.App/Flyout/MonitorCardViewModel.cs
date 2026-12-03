using System.Collections.ObjectModel;
using System.Windows.Input;
using ScreenPilot.App.Infrastructure;
using ScreenPilot.Core.Commands;
using ScreenPilot.Core.Config;
using ScreenPilot.Core.Ddc;
using ScreenPilot.Core.Monitors;
using Serilog;

namespace ScreenPilot.App.Flyout;

public sealed class InputChipViewModel : ObservableObject
{
    private bool _isActive;

    public InputChipViewModel(byte code, string label, Action<byte> select)
    {
        Code = code;
        Label = label;
        SelectCommand = new RelayCommand(() => select(code));
    }

    public byte Code { get; }

    /// <summary>Nom choisi dans les réglages, sinon nom MCCS + code hexa.</summary>
    public string Label { get; }

    public ICommand SelectCommand { get; }

    public bool IsActive
    {
        get => _isActive;
        set => Set(ref _isActive, value);
    }
}

/// <summary>Carte d'un écran dans le flyout. Toutes les actions passent par <see cref="CommandService"/>.</summary>
public sealed class MonitorCardViewModel : ObservableObject
{
    /// <summary>Pendant ce délai après un geste de l'utilisateur, les relectures n'écrasent pas son slider.</summary>
    private static readonly TimeSpan UserGrace = TimeSpan.FromSeconds(1);

    private readonly MonitorEntry _entry;
    private readonly CommandService _commands;
    private readonly Func<AppConfig> _config;
    private readonly BrightnessController _controller;
    private readonly ILogger _log;
    private MonitorStatus _status;
    private int _brightness;
    private int _brightnessMax = 100;
    private bool _hasBrightness;
    private bool _applyingState;
    private DateTime _lastUserChange = DateTime.MinValue;
    private byte? _activeInput;

    public MonitorCardViewModel(MonitorEntry entry, CommandService commands, BrightnessController brightness, MonitorState state, Func<AppConfig> config, ILogger log)
    {
        _controller = brightness;
        _entry = entry;
        _commands = commands;
        _config = config;
        _log = log;
        ApplyState(state);
    }

    public MonitorKey Key => _entry.Key;

    public string Name => DisplayNames.MonitorName(_config(), _entry);

    public string KeyText => _entry.Key.ToString();

    public ObservableCollection<InputChipViewModel> Inputs { get; } = new();

    public bool HasInputs => Inputs.Count > 0;

    public bool IsControllable => _status is MonitorStatus.Ok;

    public bool IsDetecting => _status is MonitorStatus.Unknown;

    public bool IsUnavailable => _status is MonitorStatus.NoDdc or MonitorStatus.NoResponse;

    public bool HasStatusText => StatusText is not null;

    public string? StatusText => _status switch
    {
        MonitorStatus.Unknown => "Détection…",
        MonitorStatus.NoDdc => "Non pilotable : DDC/CI désactivé dans le menu de l'écran, ou bloqué par un adaptateur, un dock ou un hub.",
        MonitorStatus.NoResponse => "Sans réponse. Rafraîchir les écrans depuis le menu pour réessayer.",
        _ => null,
    };

    public bool HasBrightness
    {
        get => _hasBrightness;
        private set => Set(ref _hasBrightness, value);
    }

    public int BrightnessMax
    {
        get => _brightnessMax;
        private set => Set(ref _brightnessMax, value);
    }

    /// <summary>Lié au slider : chaque changement part en écriture fusionnée.</summary>
    public int Brightness
    {
        get => _brightness;
        set
        {
            var clamped = Math.Clamp(value, 0, BrightnessMax);
            if (!Set(ref _brightness, clamped)) return;
            Raise(nameof(BrightnessPercent));
            if (_applyingState) return;

            _lastUserChange = DateTime.UtcNow;
            _ = PushBrightnessAsync(clamped);
            UserChangedBrightness?.Invoke(this);
        }
    }

    public double BrightnessPercent => BrightnessMax == 0 ? 0 : 100.0 * Brightness / BrightnessMax;

    /// <summary>Prévient le slider « tous les écrans » qu'il doit se recalculer.</summary>
    public event Action<MonitorCardViewModel>? UserChangedBrightness;

    public bool IsUserAdjusting => DateTime.UtcNow - _lastUserChange < UserGrace;

    /// <summary>
    /// Molette au-dessus de la carte : même logique que la molette globale (pas, accélération, bornes),
    /// sans OSD puisque la carte affiche déjà la valeur.
    /// </summary>
    public void Nudge(int sign)
    {
        if (IsControllable) _ = _controller.AdjustAsync(new[] { _entry }, sign, StepKind.Normal, showOsd: false);
    }

    /// <summary>Applique un pourcentage (slider « tous les écrans »).</summary>
    public void SetPercent(double percent)
    {
        if (IsControllable && HasBrightness) Brightness = (int)Math.Round(percent * BrightnessMax / 100.0);
    }

    public async Task ReadAsync()
    {
        if (!IsControllable) return;
        try
        {
            await _commands.ReadStateAsync(_entry);
        }
        catch (Exception ex) when (ex is DdcException or ObjectDisposedException)
        {
            _log.Debug("Relecture de {Monitor} impossible : {Error}", Name, ex.Message);
        }
    }

    public void ApplyState(MonitorState state)
    {
        _applyingState = true;
        try
        {
            if (state.Status != _status)
            {
                _status = state.Status;
                Raise(nameof(IsControllable));
                Raise(nameof(IsDetecting));
                Raise(nameof(IsUnavailable));
                Raise(nameof(StatusText));
                Raise(nameof(HasStatusText));
            }

            RebuildInputs();

            if (state.BrightnessMax is { } max && max > 0) BrightnessMax = max;
            if (state.Brightness is { } b && !IsUserAdjusting)
            {
                Brightness = b;
                HasBrightness = true;
            }

            if (state.Input is { } input)
            {
                _activeInput = input;
                MarkActive(input);
            }
        }
        finally
        {
            _applyingState = false;
        }
    }

    private async Task PushBrightnessAsync(int value)
    {
        try
        {
            await _commands.SetBrightnessLiveAsync(_entry, value);
        }
        catch (Exception ex) when (ex is DdcException or ObjectDisposedException)
        {
            _log.Information("Luminosité {Value} non appliquée sur {Monitor} : {Error}", value, Name, ex.Message);
        }
    }

    private async Task SelectInputAsync(byte code)
    {
        var previous = Inputs.FirstOrDefault(i => i.IsActive)?.Code;
        if (previous == code || !IsControllable) return;

        _activeInput = code;
        MarkActive(code); // optimiste ; corrigé si l'écran ne répond pas
        try
        {
            await _commands.SetInputAsync(_entry, code);
        }
        catch (Exception ex) when (ex is DdcException or ObjectDisposedException)
        {
            _log.Information("Source 0x{Code:X2} non appliquée sur {Monitor} : {Error}", code, Name, ex.Message);
            if (previous is { } p)
            {
                _activeInput = p;
                MarkActive(p);
            }
        }
    }

    /// <summary>Noms ou sources modifiés dans les réglages.</summary>
    public void OnConfigChanged()
    {
        Raise(nameof(Name));
        RebuildInputs();
    }

    /// <summary>
    /// Sources visibles (annoncées puis manuelles, moins les masquées). Appelé aussi quand les capabilities
    /// arrivent après la création de la carte (détection à la demande). Ne reconstruit que si la liste change.
    /// </summary>
    private void RebuildInputs()
    {
        var wanted = DisplayNames.Inputs(_config(), _entry, includeHidden: false)
            .Select(v => (v.Code, v.Label))
            .ToList();
        var current = Inputs.Select(i => (i.Code, i.Label)).ToList();
        var extraActive = _activeInput is { } a && wanted.All(w => w.Code != a);
        if (!extraActive && wanted.SequenceEqual(current)) return;
        if (extraActive && wanted.SequenceEqual(current.Take(wanted.Count)) && current.Count == wanted.Count + 1) return;

        Inputs.Clear();
        foreach (var (code, label) in wanted) Inputs.Add(new InputChipViewModel(code, label, c => _ = SelectInputAsync(c)));
        if (_activeInput is { } active) MarkActive(active);
        Raise(nameof(HasInputs));
    }

    /// <summary>Une source active masquée ou absente des capabilities (codes constructeur) obtient sa propre chip.</summary>
    private void MarkActive(byte code)
    {
        if (Inputs.All(i => i.Code != code))
        {
            Inputs.Add(new InputChipViewModel(code, DisplayNames.InputLabel(_config(), _entry.Key, code), c => _ = SelectInputAsync(c)));
            Raise(nameof(HasInputs));
        }
        foreach (var chip in Inputs) chip.IsActive = chip.Code == code;
    }
}
