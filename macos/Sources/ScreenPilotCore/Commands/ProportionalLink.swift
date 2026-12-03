import Foundation

/// Slider « tous les écrans » en mode proportionnel. Les proportions sont mémorisées au premier geste et gardées
/// tant qu'aucun écran n'est réglé à part : repartir à chaque geste des valeurs courantes, arrondies ou bloquées
/// à 0 ou 100 %, réduirait les écarts un peu plus à chaque fois jusqu'à les effacer (corrigé en 1.0.2 sous Windows).
public final class ProportionalLink<Key: Hashable> {
    private var start: [Key: Double]?
    private var reference = 0.0

    public init() {}

    /// Proportions mémorisées : le slider commun garde alors sa propre position.
    public var isActive: Bool { start != nil }

    /// Un écran a été réglé à part (ou la liste a changé) : proportions reprises au prochain geste.
    public func reset() { start = nil }

    /// Cibles en pourcentage pour la position `percent` du slider commun.
    /// - Parameter current: pourcentages actuels, utilisés seulement pour mémoriser les proportions.
    public func targets(current: [Key: Double], percent: Double) -> [Key: Double] {
        guard !current.isEmpty else { return [:] }
        if start == nil || start!.count != current.count || current.keys.contains(where: { start![$0] == nil }) {
            start = current
            reference = current.values.reduce(0, +) / Double(current.count)
        }
        var result: [Key: Double] = [:]
        for (key, value) in start! {
            let target = reference <= 0 ? percent : value * percent / reference
            result[key] = min(100, max(0, target))
        }
        return result
    }
}
