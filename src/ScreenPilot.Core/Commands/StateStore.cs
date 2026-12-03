using System.Collections.Concurrent;
using ScreenPilot.Core.Monitors;

namespace ScreenPilot.Core.Commands;

public enum MonitorStatus
{
    Unknown,
    Ok,

    /// <summary>L'écran ne parle pas DDC/CI (DDC désactivé dans l'OSD, DisplayLink, dock, TV…).</summary>
    NoDdc,

    /// <summary>L'écran parlait DDC mais n'a pas répondu après tous les essais.</summary>
    NoResponse,

    /// <summary>Écran détaché : basculé sur une autre source et disparu de Windows (voir MonitorEntry.IsDetached).</summary>
    OnOtherSource,
}

/// <summary>Dernier état connu d'un écran. <see cref="Input"/> est l'octet bas de <see cref="InputRaw"/>.</summary>
public sealed record MonitorState(MonitorKey Key)
{
    public MonitorStatus Status { get; init; } = MonitorStatus.Unknown;
    public byte? Input { get; init; }
    public uint? InputRaw { get; init; }
    public int? Brightness { get; init; }
    public int? BrightnessMax { get; init; }
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.Now;
}

/// <summary>État de tous les écrans ; publie chaque changement (UI et OSD s'y abonnent à partir de l'étape 2).</summary>
public sealed class StateStore
{
    private readonly ConcurrentDictionary<MonitorKey, MonitorState> _states = new();

    public event Action<MonitorState>? Changed;

    public MonitorState Get(MonitorKey key) => _states.GetOrAdd(key, k => new MonitorState(k));

    public MonitorState Update(MonitorKey key, Func<MonitorState, MonitorState> update)
    {
        var state = _states.AddOrUpdate(
            key,
            k => update(new MonitorState(k)) with { UpdatedAt = DateTimeOffset.Now },
            (_, old) => update(old) with { UpdatedAt = DateTimeOffset.Now });
        Changed?.Invoke(state);
        return state;
    }
}
