import Foundation

/// Retour d'un réglage de luminosité, pour l'OSD.
public struct BrightnessFeedback: Sendable {
    public let key: MonitorKey
    public let name: String
    public let value: Int
    public let maximum: Int
    /// Faux si l'écran ne répond pas en DDC/CI.
    public let available: Bool
}

/// Luminosité au clavier et à la molette : pas normal ou fin, accélération, plancher et plafond par écran.
/// Plusieurs crans rapides s'enchaînent depuis la dernière cible, pas depuis une valeur relue entre-temps.
public final class BrightnessController: @unchecked Sendable {
    /// Plus de `accelerationThreshold` gestes dans cette fenêtre : pas doublé.
    public static let accelerationWindow: TimeInterval = 0.3
    public static let accelerationThreshold = 3
    /// Durée pendant laquelle la dernière cible sert de base au cran suivant.
    public static let targetLifetime: TimeInterval = 2

    private let registry: MonitorRegistry
    private let config: () -> AppConfig
    private let now: () -> Date
    private let log: Log
    private let lock = NSLock()
    private var targets: [MonitorKey: (value: Int, at: Date)] = [:]
    private var recentGestures: [Date] = []
    private var gates: [MonitorKey: AsyncGate] = [:]

    public init(registry: MonitorRegistry, config: @escaping () -> AppConfig, log: Log = .shared, now: @escaping () -> Date = Date.init) {
        self.registry = registry
        self.config = config
        self.log = log
        self.now = now
    }

    /// Ajuste les écrans donnés d'un cran ; rend un retour par écran (pour l'OSD).
    @discardableResult
    public func adjust(_ entries: [MonitorEntry], sign: Int, step kind: StepKind) async -> [BrightnessFeedback] {
        let config = config()
        var step: Int
        switch kind {
        case .normal: step = config.brightness.step
        case .fine: step = config.brightness.fineStep
        case .fixed(let amount): step = amount
        }
        let fast = registerGesture()
        if kind == .normal && config.brightness.acceleration && fast { step *= 2 }
        let delta = (sign < 0 ? -1 : 1) * max(1, step)

        return await withTaskGroup(of: BrightnessFeedback?.self) { group in
            for entry in entries {
                group.addTask { await self.adjustOne(entry, delta: delta, config: config) }
            }
            var result: [BrightnessFeedback] = []
            for await feedback in group { if let feedback { result.append(feedback) } }
            return result.sorted { a, b in
                (entries.firstIndex { $0.key == a.key } ?? 0) < (entries.firstIndex { $0.key == b.key } ?? 0)
            }
        }
    }

    /// Nouvelle valeur bornée : on ne franchit pas le plancher ni le plafond, sans y ramener une valeur déjà au-delà.
    public static func applyDelta(_ current: Int, _ delta: Int, low: Int, high: Int) -> Int {
        let lo = min(low, high), hi = max(low, high)
        return delta < 0 ? max(current + delta, min(lo, current)) : min(current + delta, max(hi, current))
    }

    /// Plancher et plafond en valeurs brutes, depuis les pourcentages de la config.
    public static func bounds(_ monitor: MonitorConfig?, maximum: Int) -> (low: Int, high: Int) {
        let minPct = min(100, max(0, monitor?.brightnessMin ?? 5))
        let maxPct = min(100, max(0, monitor?.brightnessMax ?? 100))
        return (Int((Double(minPct * maximum) / 100).rounded()), Int((Double(maxPct * maximum) / 100).rounded()))
    }

    private func registerGesture() -> Bool {
        lock.sync {
            let t = now()
            recentGestures.append(t)
            recentGestures.removeAll { t.timeIntervalSince($0) > Self.accelerationWindow }
            return recentGestures.count > Self.accelerationThreshold
        }
    }

    private func gate(for key: MonitorKey) -> AsyncGate {
        lock.sync {
            if let gate = gates[key] { return gate }
            let gate = AsyncGate()
            gates[key] = gate
            return gate
        }
    }

    private func adjustOne(_ entry: MonitorEntry, delta: Int, config: AppConfig) async -> BrightnessFeedback? {
        let name = DisplayNames.monitorName(config, key: entry.key, edidName: entry.edidName)
        let gate = gate(for: entry.key)
        // Une seule évaluation à la fois par écran : deux crans rapides ne partent pas de la même base.
        await gate.enter()
        let start: Int
        let target: Int
        let maximum: Int
        do {
            defer { gate.leave() }
            guard await registry.ensureDetected(entry) == .ok else {
                return BrightnessFeedback(key: entry.key, name: name, value: 0, maximum: 100, available: false)
            }
            var current: Int? = lock.sync {
                guard let t = targets[entry.key], now().timeIntervalSince(t.at) < Self.targetLifetime else { return nil }
                return t.value
            }
            var state = entry.state
            if current == nil && (state.brightness == nil || state.brightnessMax == nil) {
                do {
                    state = try await registry.readState(entry)
                } catch {
                    log.info("Luminosité de \(name) non lue : \(error)")
                    return BrightnessFeedback(key: entry.key, name: name, value: 0, maximum: 100, available: false)
                }
            }
            current = current ?? state.brightness ?? 0
            maximum = (state.brightnessMax ?? 0) > 0 ? state.brightnessMax! : 100
            let (low, high) = Self.bounds(config.monitor(entry.key), maximum: maximum)
            start = current!
            target = Self.applyDelta(start, delta, low: low, high: high)
            lock.sync { targets[entry.key] = (target, now()) }
        }

        if target != start {
            registry.setBrightnessLive(entry, percent: Double(target) * 100 / Double(maximum))
        }
        return BrightnessFeedback(key: entry.key, name: name, value: target, maximum: maximum, available: true)
    }
}

/// Verrou asynchrone à une place (équivalent d'un SemaphoreSlim(1, 1)).
final class AsyncGate: @unchecked Sendable {
    private let lock = NSLock()
    private var busy = false
    private var waiters: [CheckedContinuation<Void, Never>] = []

    func enter() async {
        await withCheckedContinuation { (continuation: CheckedContinuation<Void, Never>) in
            let ready: Bool = lock.sync {
                if busy {
                    waiters.append(continuation)
                    return false
                }
                busy = true
                return true
            }
            if ready { continuation.resume() }
        }
    }

    func leave() {
        let next: CheckedContinuation<Void, Never>? = lock.sync {
            if waiters.isEmpty {
                busy = false
                return nil
            }
            return waiters.removeFirst()
        }
        next?.resume()
    }
}
