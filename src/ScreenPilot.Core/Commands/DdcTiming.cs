namespace ScreenPilot.Core.Commands;

/// <summary>Contraintes de timing DDC (règles dures de la spec). Modifiables uniquement pour les tests.</summary>
public sealed record DdcTiming
{
    /// <summary>Délai minimal entre deux commandes sur le même écran.</summary>
    public TimeSpan MinGap { get; init; } = TimeSpan.FromMilliseconds(50);

    /// <summary>Délai minimal après un SetVCPFeature.</summary>
    public TimeSpan AfterSet { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <summary>Intervalle minimal entre deux écritures fusionnées d'un même code (10 écritures/s).</summary>
    public TimeSpan CoalesceInterval { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <summary>Attentes avant chaque nouvel essai après un échec.</summary>
    public IReadOnlyList<TimeSpan> RetryBackoff { get; init; } = new[]
    {
        TimeSpan.FromMilliseconds(100),
        TimeSpan.FromMilliseconds(200),
        TimeSpan.FromMilliseconds(400),
    };

    public static DdcTiming Default { get; } = new();
}
