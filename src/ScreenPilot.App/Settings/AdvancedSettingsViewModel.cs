using System.Globalization;
using System.Windows.Input;
using ScreenPilot.App.Infrastructure;
using ScreenPilot.Core.Commands;
using ScreenPilot.Core.Config;
using ScreenPilot.Core.Ddc;
using ScreenPilot.Core.Monitors;
using ScreenPilot.Core;

namespace ScreenPilot.App.Settings;

/// <summary>Page « Avancé » : lire ou écrire un code VCP quelconque, pour le débogage.</summary>
public sealed class AdvancedSettingsViewModel : ObservableObject
{
    private readonly CommandService _commands;
    private readonly ConfigStore _config;
    private readonly Func<MonitorEntry, byte, Task<bool>> _switchInput;
    private Choice? _monitor;
    private string _code = "10";
    private string _value = "";
    private string? _result;
    private bool _isError;
    private bool _isBusy;

    internal AdvancedSettingsViewModel(CommandService commands, ConfigStore config, Func<MonitorEntry, byte, Task<bool>> switchInput)
    {
        _commands = commands;
        _config = config;
        _switchInput = switchInput;
        ReadCommand = new RelayCommand(() => _ = RunAsync(write: false));
        WriteCommand = new RelayCommand(() => _ = RunAsync(write: true));
        Reload();
    }

    public IReadOnlyList<Choice> MonitorChoices { get; private set; } = Array.Empty<Choice>();

    public Choice? Monitor
    {
        get => _monitor;
        set
        {
            if (Set(ref _monitor, value)) Raise(nameof(AnnouncedCodes));
        }
    }

    /// <summary>Codes annoncés dans les capabilities de l'écran choisi.</summary>
    public string AnnouncedCodes
    {
        get
        {
            var caps = Entry?.Capabilities;
            if (caps is null || caps.Vcp.Count == 0) return L.T("Capabilities inconnues.");
            return L.T("Codes annoncés : ") + string.Join(" ", caps.Vcp.Keys.OrderBy(k => k).Select(k => k.ToString("X2", CultureInfo.InvariantCulture)));
        }
    }

    public string Code
    {
        get => _code;
        set => Set(ref _code, value);
    }

    public string Value
    {
        get => _value;
        set => Set(ref _value, value);
    }

    public string? Result
    {
        get => _result;
        private set
        {
            if (Set(ref _result, value)) Raise(nameof(HasResult));
        }
    }

    public bool HasResult => Result is not null;

    public bool IsError
    {
        get => _isError;
        private set => Set(ref _isError, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => Set(ref _isBusy, value);
    }

    public ICommand ReadCommand { get; }

    public ICommand WriteCommand { get; }

    private MonitorEntry? Entry => _commands.Registry.Monitors.FirstOrDefault(m => m.Key.ToString() == _monitor?.Value);

    public void Reload()
    {
        var config = _config.Current;
        var previous = _monitor?.Value;
        MonitorChoices = _commands.Registry.Monitors
            .Where(m => !m.IsDetached && _commands.State.Get(m.Key).Status != MonitorStatus.NoDdc)
            .Select(m => new Choice(m.Key.ToString(), DisplayNames.MonitorName(config, m)))
            .ToList();
        Raise(nameof(MonitorChoices));
        Monitor = MonitorChoices.FirstOrDefault(c => c.Value == previous) ?? MonitorChoices.FirstOrDefault();
    }

    private async Task RunAsync(bool write)
    {
        if (IsBusy) return;
        var entry = Entry;
        if (entry is null)
        {
            Show(L.T("Choisissez un écran pilotable."), error: true);
            return;
        }

        var codeText = Code.Trim();
        if (codeText.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) codeText = codeText[2..];
        if (!byte.TryParse(codeText, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
        {
            Show(L.T("Code invalide : un octet hexa, par exemple 10 ou 0x60."), error: true);
            return;
        }

        uint value = 0;
        if (write)
        {
            var v = Value.Trim();
            var ok = v.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? uint.TryParse(v[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value)
                : uint.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out value);
            if (!ok)
            {
                Show(L.T("Valeur invalide : un entier (70) ou de l'hexa (0x11)."), error: true);
                return;
            }
        }

        IsBusy = true;
        try
        {
            if (write)
            {
                if (code == VcpCodes.InputSource && value <= 0xFF)
                {
                    if (!await _switchInput(entry, (byte)value)) throw new DdcException(L.T("l'écran n'a pas accepté la source"));
                }
                else
                {
                    await _commands.WriteVcpAsync(entry, code, value);
                }
            }
            var read = await _commands.ReadVcpAsync(entry, code);
            Show(L.F("{0} : 0x{1:X2} = {2} (0x{2:X}), maximum {3}, {4}.", write ? L.T("Écrit puis relu") : L.T("Lu"), code, read.Current, read.Maximum, read.CodeType == 0 ? L.T("momentané") : L.T("paramètre")), error: false);
        }
        catch (Exception ex) when (ex is DdcException or ObjectDisposedException)
        {
            Show(L.T("Pas de réponse : ") + ex.Message, error: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Show(string text, bool error)
    {
        IsError = error;
        Result = text;
    }
}
