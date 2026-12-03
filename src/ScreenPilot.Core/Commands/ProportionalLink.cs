namespace ScreenPilot.Core.Commands;

/// <summary>
/// Slider « tous les écrans » en mode proportionnel. Les proportions sont mémorisées au premier geste et gardées
/// tant qu'aucun écran n'est réglé à part : repartir à chaque geste des valeurs courantes, arrondies ou bloquées
/// à 0 ou 100 %, réduirait les écarts un peu plus à chaque fois jusqu'à les effacer.
/// </summary>
public sealed class ProportionalLink<TKey> where TKey : notnull
{
    private Dictionary<TKey, double>? _start;
    private double _reference;

    /// <summary>Proportions mémorisées : le slider commun garde alors sa propre position.</summary>
    public bool IsActive => _start is not null;

    /// <summary>Un écran a été réglé à part (ou la liste a changé) : proportions reprises au prochain geste.</summary>
    public void Reset() => _start = null;

    /// <summary>Cibles en pourcentage pour la position <paramref name="percent"/> du slider commun.</summary>
    /// <param name="current">Pourcentages actuels, utilisés seulement pour mémoriser les proportions.</param>
    public IReadOnlyDictionary<TKey, double> Targets(IReadOnlyDictionary<TKey, double> current, double percent)
    {
        if (current.Count == 0) return new Dictionary<TKey, double>();
        if (_start is null || _start.Count != current.Count || current.Keys.Any(k => !_start.ContainsKey(k)))
        {
            _start = new Dictionary<TKey, double>(current);
            _reference = _start.Values.Average();
        }

        var targets = new Dictionary<TKey, double>(_start.Count);
        foreach (var (key, start) in _start)
        {
            var target = _reference <= 0 ? percent : start * percent / _reference;
            targets[key] = Math.Clamp(target, 0, 100);
        }
        return targets;
    }
}
