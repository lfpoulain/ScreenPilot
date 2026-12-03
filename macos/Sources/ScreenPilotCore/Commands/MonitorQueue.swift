import Foundation

/// Contraintes de timing DDC (règles de la spec), modifiables pour les tests.
public struct DdcTiming: Sendable {
    /// Délai minimal entre deux commandes sur le même écran.
    public var minGap: TimeInterval = 0.050
    /// Délai minimal après une écriture.
    public var afterSet: TimeInterval = 0.100
    /// Intervalle minimal entre deux écritures fusionnées d'un même code (10 écritures/s).
    public var coalesceInterval: TimeInterval = 0.100
    /// Attentes avant chaque nouvel essai après un échec (1 tentative + 3 nouveaux essais).
    public var retryBackoff: [TimeInterval] = [0.100, 0.200, 0.400]

    public init() {}

    public static let `default` = DdcTiming()
}

/// File de commandes DDC d'un écran : un thread dédié, ordre FIFO, délais minimaux entre commandes,
/// nouvel essai avec backoff, fusion des écritures répétées (seule la dernière valeur part).
/// C'est le seul chemin vers le backend ; l'appelant attend avec `await` sans bloquer de thread.
public final class MonitorQueue: @unchecked Sendable {
    public let physical: PhysicalMonitor
    public let label: String

    private let backend: DdcBackend
    private let timing: DdcTiming
    private let log: Log
    private let condition = NSCondition()
    private var items: [WorkItem] = []
    private var pendingCoalesced: [UInt8: WorkItem] = [:]
    private var lastCoalescedWrite: [UInt8: TimeInterval] = [:]
    private var readyAt: TimeInterval = 0
    private var stopping = false

    public init(backend: DdcBackend, physical: PhysicalMonitor, label: String, timing: DdcTiming = .default, log: Log = .shared) {
        self.backend = backend
        self.physical = physical
        self.label = label
        self.timing = timing
        self.log = log
        let thread = Thread { [weak self] in self?.run() }
        thread.name = "DDC \(label)"
        thread.start()
    }

    deinit { stop() }

    public func getVcp(_ code: UInt8) async throws -> VcpValue {
        try await enqueue(String(format: "get 0x%02X", code), isSet: false) { [backend, physical] in
            try backend.getVcp(physical, code: code)
        }
    }

    public func setVcp(_ code: UInt8, value: UInt32) async throws {
        let _: Bool = try await enqueue(String(format: "set 0x%02X=%u", code, value), isSet: true) { [backend, physical] in
            try backend.setVcp(physical, code: code, value: value)
            return true
        }
    }

    public func capabilities() async throws -> String {
        try await enqueue("caps", isSet: false) { [backend, physical] in try backend.capabilities(physical) }
    }

    /// Écriture fusionnée (slider, molette) : si une écriture du même code attend encore, sa valeur est remplacée.
    /// Au plus une écriture par `coalesceInterval` et par code. Rend la main quand cette valeur (ou une plus récente) est écrite.
    public func setCoalesced(_ code: UInt8, value: UInt32) async throws {
        let _: Any = try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Any, Error>) in
            setCoalesced(code, value: value) { continuation.resume(with: $0.map { $0 as Any }) }
        }
    }

    /// Variante sans attente (slider) : la valeur est mise en file tout de suite, `completion` est appelé à l'écriture.
    public func setCoalesced(_ code: UInt8, value: UInt32, completion: @escaping (Result<UInt32, Error>) -> Void) {
        condition.lock()
        defer { condition.unlock() }
        if stopping {
            completion(.failure(DdcError.cancelled))
            return
        }
        let callback: (Result<Any, Error>) -> Void = { result in completion(result.map { $0 as? UInt32 ?? 0 }) }
        if let existing = pendingCoalesced[code] {
            existing.value = value
            existing.completions.append(callback)
            return
        }
        let item = WorkItem(isSet: true, coalescedCode: code) { [backend, physical] item in
            try backend.setVcp(physical, code: code, value: item.frozenValue)
            return item.frozenValue
        }
        item.value = value
        item.completions.append(callback)
        pendingCoalesced[code] = item
        items.append(item)
        condition.signal()
    }

    /// Arrête le thread après la commande en cours ; les commandes en attente échouent.
    public func stop() {
        condition.lock()
        if stopping {
            condition.unlock()
            return
        }
        stopping = true
        let abandoned = items
        items.removeAll()
        pendingCoalesced.removeAll()
        condition.broadcast()
        condition.unlock()
        for item in abandoned { item.complete(.failure(DdcError.cancelled)) }
    }

    // MARK: - Thread

    private func enqueue<T>(_ description: String, isSet: Bool, _ action: @escaping () throws -> T) async throws -> T {
        let result: Any = try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Any, Error>) in
            let item = WorkItem(isSet: isSet, coalescedCode: nil, description: description) { _ in try action() }
            item.completions.append { continuation.resume(with: $0) }
            condition.lock()
            defer { condition.unlock() }
            if stopping {
                continuation.resume(throwing: DdcError.cancelled)
                return
            }
            items.append(item)
            condition.signal()
        }
        return result as! T
    }

    private func run() {
        while true {
            condition.lock()
            while items.isEmpty && !stopping { condition.wait() }
            if stopping {
                condition.unlock()
                return
            }
            let item = items.removeFirst()
            condition.unlock()

            if let code = item.coalescedCode {
                if let last = lastCoalescedWrite[code] { wait(until: last + timing.coalesceInterval) }
                wait(until: readyAt)
                condition.lock()
                // À partir d'ici la valeur est figée : un nouvel appel crée une nouvelle écriture.
                pendingCoalesced[code] = nil
                item.frozenValue = item.value
                condition.unlock()
                lastCoalescedWrite[code] = Self.now
            } else {
                wait(until: readyAt)
            }
            execute(item)
        }
    }

    private func execute(_ item: WorkItem) {
        let start = Self.now
        var lastError: Error = DdcError.cancelled
        var attempts = 0

        for attempt in 0...timing.retryBackoff.count {
            if attempt > 0 {
                Thread.sleep(forTimeInterval: timing.retryBackoff[attempt - 1])
                if isStopping { break }
            }
            attempts += 1
            do {
                let result = try item.execute(item)
                readyAt = Self.now + (item.isSet ? timing.afterSet : timing.minGap)
                log.debug("DDC \(label) \(item.describe()) -> \(result) en \(Self.ms(since: start)) ms (\(attempts) essai(s))")
                item.complete(.success(result))
                return
            } catch let error as DdcError {
                lastError = error
                readyAt = Self.now + (item.isSet ? timing.afterSet : timing.minGap)
                // Code refusé par l'écran : un nouvel essai donnerait la même réponse.
                if case .unsupported = error { break }
            } catch {
                lastError = error
                break
            }
        }

        log.debug("DDC \(label) \(item.describe()) ÉCHEC en \(Self.ms(since: start)) ms (\(attempts) essai(s)) : \(lastError)")
        item.complete(.failure(lastError))
    }

    private var isStopping: Bool {
        condition.lock()
        defer { condition.unlock() }
        return stopping
    }

    private func wait(until deadline: TimeInterval) {
        let delay = deadline - Self.now
        if delay > 0 { Thread.sleep(forTimeInterval: delay) }
    }

    private static var now: TimeInterval { ProcessInfo.processInfo.systemUptime }

    private static func ms(since start: TimeInterval) -> Int { Int((now - start) * 1000) }

    private final class WorkItem {
        let isSet: Bool
        let coalescedCode: UInt8?
        let description: String?
        let execute: (WorkItem) throws -> Any
        /// Valeur d'une écriture fusionnée, modifiable sous le verrou tant qu'elle n'est pas partie.
        var value: UInt32 = 0
        var frozenValue: UInt32 = 0
        var completions: [(Result<Any, Error>) -> Void] = []

        init(isSet: Bool, coalescedCode: UInt8?, description: String? = nil, execute: @escaping (WorkItem) throws -> Any) {
            self.isSet = isSet
            self.coalescedCode = coalescedCode
            self.description = description
            self.execute = execute
        }

        func describe() -> String {
            if let description { return description }
            return String(format: "set 0x%02X=%u (fusionné)", coalescedCode ?? 0, frozenValue)
        }

        func complete(_ result: Result<Any, Error>) {
            for completion in completions { completion(result) }
        }
    }
}
