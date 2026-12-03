using ScreenPilot.Core.Ddc;
using ScreenPilot.Core.Monitors;
using Serilog;

namespace ScreenPilot.Core.Commands;

/// <summary>
/// Point d'entrée unique des actions (CLI aujourd'hui ; UI, raccourcis et molette ensuite).
/// Poste dans la file de l'écran et tient le <see cref="StateStore"/> à jour.
/// Profils : <see cref="ProfileService"/> ; retour automatique et OSD : côté app.
/// </summary>
public sealed class CommandService
{
    private readonly MonitorRegistry _registry;
    private readonly StateStore _state;
    private readonly ILogger _log;

    public CommandService(MonitorRegistry registry, StateStore state, ILogger log)
    {
        _registry = registry;
        _state = state;
        _log = log.ForContext<CommandService>();
    }

    public MonitorRegistry Registry => _registry;

    public StateStore State => _state;

    /// <summary>Relit source et luminosité. En cas d'échec l'état passe à NoResponse et l'exception remonte.</summary>
    public async Task<MonitorState> ReadStateAsync(MonitorEntry monitor, CancellationToken ct = default)
    {
        var caps = monitor.Capabilities;
        try
        {
            byte? input = null;
            uint? inputRaw = null;
            int? brightness = null;
            int? brightnessMax = null;

            if (caps is null || caps.Supports(VcpCodes.InputSource))
            {
                var v = await monitor.Queue.GetVcpAsync(VcpCodes.InputSource, ct).ConfigureAwait(false);
                inputRaw = v.Current;
                input = (byte)(v.Current & 0xFF);
                if (v.Current > 0xFF)
                    _log.Warning("{Monitor} : source brute 0x{Raw:X} a des bits de poids fort, octet bas 0x{Low:X2} retenu",
                        monitor.Name, v.Current, input);
            }

            if (caps is null || caps.Supports(VcpCodes.Brightness))
            {
                var v = await monitor.Queue.GetVcpAsync(VcpCodes.Brightness, ct).ConfigureAwait(false);
                brightness = (int)v.Current;
                brightnessMax = (int)v.Maximum;
            }

            return _state.Update(monitor.Key, s => s with
            {
                Status = MonitorStatus.Ok,
                Input = input,
                InputRaw = inputRaw,
                Brightness = brightness,
                BrightnessMax = brightnessMax,
            });
        }
        catch (DdcException)
        {
            _state.Update(monitor.Key, s => s with { Status = MonitorStatus.NoResponse });
            throw;
        }
    }

    /// <summary>Relit la source seule et met l'état à jour.</summary>
    public async Task<byte> ReadInputAsync(MonitorEntry monitor, CancellationToken ct = default)
    {
        try
        {
            var v = await monitor.Queue.GetVcpAsync(VcpCodes.InputSource, ct).ConfigureAwait(false);
            var input = (byte)(v.Current & 0xFF);
            _state.Update(monitor.Key, s => s with { Status = MonitorStatus.Ok, Input = input, InputRaw = v.Current });
            return input;
        }
        catch (DdcException)
        {
            _state.Update(monitor.Key, s => s with { Status = MonitorStatus.NoResponse });
            throw;
        }
    }

    /// <summary>
    /// Change la source. Une valeur absente de la liste annoncée est envoyée quand même (codes LG, Dell…).
    /// Pas de relecture : l'écran peut disparaître juste après.
    /// </summary>
    public async Task<MonitorState> SetInputAsync(MonitorEntry monitor, byte input, CancellationToken ct = default)
    {
        var announced = monitor.Capabilities?.InputSources ?? Array.Empty<byte>();
        if (announced.Count > 0 && !announced.Contains(input))
            _log.Information("{Monitor} : source 0x{Input:X2} non annoncée dans les capabilities, envoi quand même", monitor.Name, input);

        var previous = _state.Get(monitor.Key).Input;
        if (previous is null && !monitor.IsDetached)
        {
            // Source de départ inconnue (CLI, raccourci) : on la lit, c'est elle qui servira au retour.
            try
            {
                previous = (byte)((await monitor.Queue.GetVcpAsync(VcpCodes.InputSource, ct).ConfigureAwait(false)).Current & 0xFF);
            }
            catch (DdcException)
            {
            }
        }
        try
        {
            await monitor.Queue.SetVcpAsync(VcpCodes.InputSource, input, ct).ConfigureAwait(false);
        }
        catch (DdcException)
        {
            if (monitor.IsDetached) _registry.NoteReturnResult(monitor, succeeded: false);
            else _state.Update(monitor.Key, s => s with { Status = MonitorStatus.NoResponse });
            throw;
        }

        _log.Information("{Monitor} : source 0x{Previous:X2} -> 0x{Input:X2}", monitor.Name, previous, input);
        if (monitor.IsDetached)
        {
            // Retour demandé : l'écran réapparaîtra à la prochaine énumération (WM_DISPLAYCHANGE).
            _registry.NoteReturnResult(monitor, succeeded: true);
            return _state.Update(monitor.Key, s => s with { Input = input, InputRaw = input });
        }

        _registry.NoteInputSwitch(monitor, previous);
        return _state.Update(monitor.Key, s => s with { Status = MonitorStatus.Ok, Input = input, InputRaw = input });
    }

    /// <summary>
    /// Luminosité en continu (slider, molette) : l'état est mis à jour tout de suite (UI optimiste),
    /// l'écriture DDC est fusionnée par la file (dernière valeur seulement, 10 écritures/s max).
    /// </summary>
    public Task SetBrightnessLiveAsync(MonitorEntry monitor, int value)
    {
        var max = _state.Get(monitor.Key).BrightnessMax ?? 100;
        var target = Math.Clamp(value, 0, max);
        _state.Update(monitor.Key, s => s with { Brightness = target });
        return WriteAsync();

        async Task WriteAsync()
        {
            try
            {
                await monitor.Queue.SetCoalesced(VcpCodes.Brightness, (uint)target).ConfigureAwait(false);
            }
            catch (DdcException)
            {
                _state.Update(monitor.Key, s => s with { Status = MonitorStatus.NoResponse });
                throw;
            }
        }
    }

    /// <summary>Mode avancé : lecture d'un code VCP quelconque.</summary>
    public Task<VcpValue> ReadVcpAsync(MonitorEntry monitor, byte code, CancellationToken ct = default) =>
        monitor.Queue.GetVcpAsync(code, ct);

    /// <summary>
    /// Mode avancé : écriture d'un code VCP quelconque. Source et luminosité passent par leurs chemins habituels
    /// (état, retour possible) ; pour les autres codes, l'écran fait foi.
    /// </summary>
    public async Task WriteVcpAsync(MonitorEntry monitor, byte code, uint value, CancellationToken ct = default)
    {
        switch (code)
        {
            case VcpCodes.InputSource when value <= 0xFF:
                await SetInputAsync(monitor, (byte)value, ct).ConfigureAwait(false);
                return;
            case VcpCodes.Brightness:
                await SetBrightnessAsync(monitor, (int)Math.Min(value, int.MaxValue), relative: false, ct).ConfigureAwait(false);
                return;
            default:
                _log.Information("{Monitor} : écriture avancée 0x{Code:X2} = {Value}", monitor.Name, code, value);
                await monitor.Queue.SetVcpAsync(code, value, ct).ConfigureAwait(false);
                return;
        }
    }

    /// <summary>Luminosité absolue ou relative (« +10 »), bornée à [0, max annoncé].</summary>
    public async Task<MonitorState> SetBrightnessAsync(MonitorEntry monitor, int value, bool relative, CancellationToken ct = default)
    {
        try
        {
            var current = await monitor.Queue.GetVcpAsync(VcpCodes.Brightness, ct).ConfigureAwait(false);
            var max = current.Maximum == 0 ? 100 : (int)current.Maximum;
            var target = Math.Clamp(relative ? (int)current.Current + value : value, 0, max);

            if (target != (int)current.Current)
                await monitor.Queue.SetVcpAsync(VcpCodes.Brightness, (uint)target, ct).ConfigureAwait(false);

            _log.Information("{Monitor} : luminosité {From} -> {To}", monitor.Name, current.Current, target);
            return _state.Update(monitor.Key, s => s with
            {
                Status = MonitorStatus.Ok,
                Brightness = target,
                BrightnessMax = max,
            });
        }
        catch (DdcException)
        {
            _state.Update(monitor.Key, s => s with { Status = MonitorStatus.NoResponse });
            throw;
        }
    }
}
