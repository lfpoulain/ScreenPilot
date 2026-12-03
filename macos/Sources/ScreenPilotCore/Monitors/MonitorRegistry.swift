import Foundation

public enum MonitorStatus: String, Sendable {
    case unknown
    case ok
    /// L'écran ne répond pas en DDC/CI (désactivé dans son menu, adaptateur, dock).
    case noDdc
    /// Disparu juste après un changement de source lancé d'ici : il affiche une autre machine.
    case onOtherSource
}

/// Dernier état connu d'un écran.
public struct MonitorState: Equatable, Sendable {
    public var status: MonitorStatus = .unknown
    /// Source courante (octet bas) ; `inputRaw` garde la valeur brute.
    public var input: UInt8?
    public var inputRaw: UInt32?
    public var brightness: Int?
    public var brightnessMax: Int?

    public init() {}
}

/// Un écran énuméré, avec sa file de commandes.
public final class MonitorEntry: @unchecked Sendable {
    public let key: MonitorKey
    /// Nom de l'EDID (« PA27A »).
    public let edidName: String
    public let physical: PhysicalMonitor
    public let queue: MonitorQueue

    private let lock = NSLock()
    private var _index: Int
    private var _capabilities: MonitorCapabilities?
    private var _state = MonitorState()
    private var _isDetached = false
    private var _returnInput: UInt8?
    private var _returnFailed = false

    init(index: Int, key: MonitorKey, physical: PhysicalMonitor, queue: MonitorQueue) {
        _index = index
        self.key = key
        edidName = physical.name
        self.physical = physical
        self.queue = queue
    }

    /// Rang affiché (0, 1…) ; les écrans détachés viennent après les écrans branchés.
    public internal(set) var index: Int {
        get { lock.sync { _index } }
        set { lock.sync { _index = newValue } }
    }

    /// Écran parti sur une autre source et disparu de macOS : gardé pour pouvoir le ramener.
    public internal(set) var isDetached: Bool {
        get { lock.sync { _isDetached } }
        set { lock.sync { _isDetached = newValue } }
    }

    /// Source de ce Mac, à renvoyer pour ramener un écran détaché.
    public internal(set) var returnInput: UInt8? {
        get { lock.sync { _returnInput } }
        set { lock.sync { _returnInput = newValue } }
    }

    /// Dernier essai de retour sans réponse : l'écran n'écoute plus sur l'entrée qu'il a quittée.
    public internal(set) var returnFailed: Bool {
        get { lock.sync { _returnFailed } }
        set { lock.sync { _returnFailed = newValue } }
    }

    public var capabilities: MonitorCapabilities? {
        get { lock.sync { _capabilities } }
        set { lock.sync { _capabilities = newValue } }
    }

    public var state: MonitorState {
        lock.sync { _state }
    }

    @discardableResult
    func update(_ change: (inout MonitorState) -> Void) -> MonitorState {
        lock.sync {
            change(&_state)
            return _state
        }
    }
}

/// Écrans connectés, détection DDC à la demande, lectures et écritures passant par leurs files.
public final class MonitorRegistry: @unchecked Sendable {
    private let backend: DdcBackend
    private let cache: CapabilitiesCache?
    private let timing: DdcTiming
    private let log: Log
    private let lock = NSLock()
    private var entries: [MonitorEntry] = []
    private var recentSwitches: [MonitorKey: (at: Date, previous: UInt8?)] = [:]

    /// Un écran qui disparaît moins de ce délai après un changement de source est gardé détaché.
    public var detachWindow: TimeInterval = 90

    public init(backend: DdcBackend, cache: CapabilitiesCache?, timing: DdcTiming = .default, log: Log = .shared) {
        self.backend = backend
        self.cache = cache
        self.timing = timing
        self.log = log
    }

    public var monitors: [MonitorEntry] { lock.sync { entries } }

    /// Ré-énumère les écrans. Un écran qui disparaît juste après un changement de source lancé d'ici est gardé
    /// « détaché » avec sa file, pour pouvoir le ramener ; les files des autres écrans précédents sont arrêtées.
    public func refresh() {
        let previous = monitors
        let keep = previous.filter { $0.isDetached || recentSwitch($0.key) != nil }

        let physicals = backend.enumerate()
        var seen = Set<MonitorKey>()
        var result = physicals.map { physical -> MonitorEntry in
            var key = MonitorKey.from(edid: physical.edid, index: physical.index)
            // Deux écrans identiques sans série distincte : le rang les sépare.
            if !seen.insert(key).inserted {
                key = MonitorKey(manufacturer: key.manufacturer, productCode: key.productCode, serial: "\(key.serial)_\(physical.index)")
                seen.insert(key)
            }
            let queue = MonitorQueue(backend: backend, physical: physical, label: physical.name, timing: timing, log: log)
            return MonitorEntry(index: physical.index, key: key, physical: physical, queue: queue)
        }

        var stillUsed = Set<ObjectIdentifier>()
        for old in keep where !seen.contains(old.key) {
            if !old.isDetached {
                old.isDetached = true
                old.returnInput = recentSwitch(old.key)?.previous
                old.returnFailed = false
                log.info("\(old.edidName) a disparu après un changement de source : gardé détaché")
            }
            old.index = result.count
            old.update { $0.status = .onOtherSource }
            result.append(old)
            stillUsed.insert(ObjectIdentifier(old))
        }

        lock.sync { entries = result }
        for entry in previous where !stillUsed.contains(ObjectIdentifier(entry)) { entry.queue.stop() }
        log.debug("Écrans : \(result.map { "\($0.edidName) [\($0.key)]\($0.isDetached ? " détaché" : "")" }.joined(separator: ", "))")
    }

    /// À appeler après chaque changement de source réussi (voir `detachWindow`).
    /// Plusieurs bascules successives : la source d'origine (celle de ce Mac) est gardée.
    public func noteInputSwitch(_ entry: MonitorEntry, previous: UInt8?) {
        lock.sync {
            let origin: UInt8?
            if let existing = recentSwitches[entry.key], Date().timeIntervalSince(existing.at) < detachWindow {
                origin = existing.previous ?? previous
            } else {
                origin = previous
            }
            recentSwitches[entry.key] = (Date(), origin)
        }
    }

    /// Résultat d'un essai de retour d'un écran détaché.
    public func noteReturnResult(_ entry: MonitorEntry, succeeded: Bool) {
        guard entry.isDetached else { return }
        entry.returnFailed = !succeeded
    }

    private func recentSwitch(_ key: MonitorKey) -> (at: Date, previous: UInt8?)? {
        lock.sync { () -> (at: Date, previous: UInt8?)? in
            guard let s = recentSwitches[key], Date().timeIntervalSince(s.at) < detachWindow else { return nil }
            return s
        }
    }

    public func entry(for key: MonitorKey) -> MonitorEntry? {
        monitors.first { $0.key == key }
    }

    /// Détection DDC, une fois par énumération : capabilities en cache = pilotable sans échange ;
    /// sinon lecture des capabilities puis d'une luminosité.
    @discardableResult
    public func ensureDetected(_ entry: MonitorEntry) async -> MonitorStatus {
        if entry.isDetached { return .onOtherSource }
        if entry.state.status != .unknown { return entry.state.status }

        if let cached = cache?.load(entry.key) {
            entry.capabilities = CapabilitiesParser.parse(cached)
            return entry.update { $0.status = .ok }.status
        }

        if let raw = try? await entry.queue.capabilities() {
            entry.capabilities = CapabilitiesParser.parse(raw)
            cache?.save(entry.key, raw)
            return entry.update { $0.status = .ok }.status
        }

        do {
            let value = try await entry.queue.getVcp(VcpCodes.brightness)
            return entry.update {
                $0.status = .ok
                $0.brightness = Int(value.current)
                $0.brightnessMax = Int(value.maximum)
            }.status
        } catch {
            return entry.update { $0.status = .noDdc }.status
        }
    }

    public func readCapabilities(_ entry: MonitorEntry, refresh: Bool) async throws -> MonitorCapabilities {
        if !refresh, let caps = entry.capabilities { return caps }
        if !refresh, let cached = cache?.load(entry.key) {
            let caps = CapabilitiesParser.parse(cached)
            entry.capabilities = caps
            return caps
        }
        let raw = try await entry.queue.capabilities()
        cache?.save(entry.key, raw)
        let caps = CapabilitiesParser.parse(raw)
        entry.capabilities = caps
        entry.update { $0.status = .ok }
        return caps
    }

    /// Relit luminosité et source. Une lecture qui échoue garde l'ancienne valeur ; les deux en échec lèvent l'erreur.
    @discardableResult
    public func readState(_ entry: MonitorEntry) async throws -> MonitorState {
        var firstError: Error?
        var brightness: VcpValue?
        var input: VcpValue?
        do { brightness = try await entry.queue.getVcp(VcpCodes.brightness) } catch { firstError = error }
        do { input = try await entry.queue.getVcp(VcpCodes.inputSource) } catch { firstError = firstError ?? error }
        if brightness == nil && input == nil, let firstError { throw firstError }

        return entry.update { state in
            state.status = .ok
            if let brightness {
                state.brightness = Int(brightness.current)
                state.brightnessMax = Int(brightness.maximum)
            }
            if let input {
                state.inputRaw = input.current
                state.input = UInt8(input.current & 0xFF)
            }
        }
    }

    /// Source relue sur l'écran (il a pu en changer seul, ou par son propre menu).
    public func readInput(_ entry: MonitorEntry) async throws -> UInt8 {
        let value = try await entry.queue.getVcp(VcpCodes.inputSource)
        return entry.update {
            $0.status = .ok
            $0.inputRaw = value.current
            $0.input = UInt8(value.current & 0xFF)
        }.input!
    }

    /// Luminosité absolue (0-100 % du maximum annoncé) ou relative (+N / -N points de pourcentage).
    @discardableResult
    public func setBrightness(_ entry: MonitorEntry, percent: Int, relative: Bool) async throws -> MonitorState {
        var state = entry.state
        if state.brightnessMax == nil || (relative && state.brightness == nil) {
            state = try await readState(entry)
        }
        let maximum = max(1, state.brightnessMax ?? 100)
        let currentPercent = Double(state.brightness ?? 0) * 100 / Double(maximum)
        let targetPercent = min(100, max(0, relative ? currentPercent + Double(percent) : Double(percent)))
        let raw = UInt32((targetPercent * Double(maximum) / 100).rounded())
        try await entry.queue.setVcp(VcpCodes.brightness, value: raw)
        return entry.update {
            $0.status = .ok
            $0.brightness = Int(raw)
            $0.brightnessMax = maximum
        }
    }

    /// Slider : l'état prend la valeur tout de suite, l'écriture part fusionnée (10/s au plus).
    @discardableResult
    public func setBrightnessLive(_ entry: MonitorEntry, percent: Double) -> MonitorState {
        let maximum = max(1, entry.state.brightnessMax ?? 100)
        let raw = UInt32((min(100, max(0, percent)) * Double(maximum) / 100).rounded())
        let state = entry.update {
            $0.brightness = Int(raw)
            $0.brightnessMax = maximum
        }
        entry.queue.setCoalesced(VcpCodes.brightness, value: raw) { [log] result in
            if case .failure(let error) = result { log.info("Luminosité de \(entry.edidName) non écrite : \(error)") }
        }
        return state
    }

    /// Change la source. L'écran peut ne plus répondre ensuite (il affiche une autre machine) : pas de relecture.
    @discardableResult
    public func setInput(_ entry: MonitorEntry, code: UInt8) async throws -> MonitorState {
        if let caps = entry.capabilities, !caps.inputSources.isEmpty, !caps.inputSources.contains(code) {
            log.debug("Source 0x\(InputSources.hex(code)) absente des capabilities de \(entry.edidName) : envoyée quand même")
        }
        try await entry.queue.setVcp(VcpCodes.inputSource, value: UInt32(code))
        return entry.update {
            if $0.status != .onOtherSource { $0.status = .ok }
            $0.input = code
            $0.inputRaw = UInt32(code)
        }
    }

    public func readVcp(_ entry: MonitorEntry, code: UInt8) async throws -> VcpValue {
        try await entry.queue.getVcp(code)
    }

    public func writeVcp(_ entry: MonitorEntry, code: UInt8, value: UInt32) async throws {
        try await entry.queue.setVcp(code, value: value)
    }

    public enum ResolveError: Error, Equatable {
        case notFound
        case ambiguous([String])
    }

    /// Index, clé, nom choisi, nom EDID ou modèle des capabilities, sans casse. Un nom porté par deux écrans est ambigu.
    public func resolve(_ query: String, config: AppConfig) -> Result<MonitorEntry, ResolveError> {
        let q = query.trimmingCharacters(in: .whitespaces)
        let all = monitors
        if let index = Int(q), let entry = all.first(where: { $0.index == index }) { return .success(entry) }
        if let entry = all.first(where: { $0.key.description.caseInsensitiveCompare(q) == .orderedSame }) { return .success(entry) }

        let matches = all.filter { entry in
            [DisplayNames.monitorName(config, key: entry.key, edidName: entry.edidName), entry.edidName, entry.capabilities?.model ?? ""]
                .contains { !$0.isEmpty && $0.caseInsensitiveCompare(q) == .orderedSame }
        }
        if matches.count == 1 { return .success(matches[0]) }
        if matches.count > 1 { return .failure(.ambiguous(matches.map { $0.key.description })) }
        return .failure(.notFound)
    }
}

/// Capabilities mises en cache par clé d'écran : leur lecture prend 1 à 3 s.
public final class CapabilitiesCache: @unchecked Sendable {
    private let directory: URL

    public init(directory: URL = AppPaths.caches.appendingPathComponent("capabilities", isDirectory: true)) {
        self.directory = directory
    }

    public func load(_ key: MonitorKey) -> String? {
        guard let text = try? String(contentsOf: file(key), encoding: .utf8), !text.isEmpty else { return nil }
        return text
    }

    public func save(_ key: MonitorKey, _ raw: String) {
        try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        try? raw.write(to: file(key), atomically: true, encoding: .utf8)
    }

    private func file(_ key: MonitorKey) -> URL {
        directory.appendingPathComponent("\(key).txt")
    }
}
