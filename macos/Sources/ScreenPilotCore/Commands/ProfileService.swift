import Foundation

public struct ProfileStepResult: Equatable, Sendable {
    public let monitorKey: String
    public let monitorName: String
    public let applied: Bool
    public let detail: String

    public init(monitorKey: String, monitorName: String, applied: Bool, detail: String) {
        self.monitorKey = monitorKey
        self.monitorName = monitorName
        self.applied = applied
        self.detail = detail
    }
}

public struct ProfileResult: Equatable, Sendable {
    public let profile: String
    public let found: Bool
    public let steps: [ProfileStepResult]

    public init(profile: String, found: Bool, steps: [ProfileStepResult]) {
        self.profile = profile
        self.found = found
        self.steps = steps
    }

    public var allApplied: Bool { found && steps.allSatisfy(\.applied) }
    public var appliedCount: Int { steps.filter(\.applied).count }
}

/// Profils : source et luminosité de plusieurs écrans d'un coup (mêmes règles que sous Windows).
public final class ProfileService: @unchecked Sendable {
    public static let noDdcResponse = "pas de réponse DDC"

    private let registry: MonitorRegistry
    private let config: () -> AppConfig
    private let log: Log

    public init(registry: MonitorRegistry, config: @escaping () -> AppConfig, log: Log = .shared) {
        self.registry = registry
        self.config = config
        self.log = log
    }

    /// Nom exact d'un profil, sans tenir compte de la casse.
    public func findName(_ query: String) -> String? {
        let q = query.trimmingCharacters(in: .whitespaces)
        return config().profiles.keys.first { $0.caseInsensitiveCompare(q) == .orderedSame }
    }

    /// Applique un profil. `switchInput` permet à l'app de passer par son retour automatique et son OSD.
    public func apply(_ name: String, switchInput: ((MonitorEntry, UInt8) async throws -> Void)? = nil) async -> ProfileResult {
        let config = config()
        guard let exact = findName(name), let targets = config.profiles[exact] else {
            return ProfileResult(profile: name, found: false, steps: [])
        }
        let registry = registry
        let switcher = switchInput ?? { entry, input in _ = try await registry.setInput(entry, code: input) }

        var steps: [ProfileStepResult] = []
        await withTaskGroup(of: ProfileStepResult.self) { group in
            for (key, target) in targets {
                group.addTask { await self.applyOne(config, key: key, target: target, switchInput: switcher) }
            }
            for await step in group { steps.append(step) }
        }
        steps.sort { $0.monitorName.localizedCaseInsensitiveCompare($1.monitorName) == .orderedAscending }
        log.info("Profil « \(exact) » : \(steps.filter(\.applied).count)/\(steps.count) écran(s)")
        return ProfileResult(profile: exact, found: true, steps: steps)
    }

    /// Source et luminosité actuelles des écrans pilotables, pour créer un profil.
    public func captureCurrent() -> [String: ProfileTarget] {
        var result: [String: ProfileTarget] = [:]
        for entry in registry.monitors where !entry.isDetached {
            let state = entry.state
            guard state.status == .ok, state.input != nil || state.brightness != nil else { continue }
            var percent: Int?
            if let b = state.brightness { percent = Int((Double(b) * 100 / Double(max(1, state.brightnessMax ?? 100))).rounded()) }
            result[entry.key.description] = ProfileTarget(input: state.input.map(InputSources.hex), brightness: percent)
        }
        return result
    }

    /// « ProArt : Mac, 60 % · LG : 100 % ».
    public func summary(_ profile: String) -> String {
        let config = config()
        guard let targets = config.profiles[profile] else { return "" }
        var parts: [String] = []
        for (key, target) in targets.sorted(by: { $0.key < $1.key }) {
            let entry = registry.entry(for: MonitorKey.parse(key) ?? MonitorKey(manufacturer: "", productCode: "", serial: ""))
            let monitorKey = entry?.key ?? MonitorKey.parse(key)
            let name = entry.map { DisplayNames.monitorName(config, key: $0.key, edidName: $0.edidName) }
                ?? monitorKey.flatMap { config.monitor($0)?.name } ?? key
            var details: [String] = []
            if let input = target.input, !input.isEmpty {
                if let monitorKey, let code = DisplayNames.resolveInput(config, key: monitorKey, text: input) {
                    details.append(DisplayNames.inputLabel(config, key: monitorKey, code: code))
                } else {
                    details.append(input)
                }
            }
            if let b = target.brightness { details.append("\(b) %") }
            if !details.isEmpty { parts.append("\(name) : \(details.joined(separator: ", "))") }
        }
        return parts.isEmpty ? "Ne change rien" : parts.joined(separator: " · ")
    }

    private func applyOne(_ config: AppConfig, key: String, target: ProfileTarget, switchInput: (MonitorEntry, UInt8) async throws -> Void) async -> ProfileStepResult {
        guard case .success(let entry) = registry.resolve(key, config: config), !entry.isDetached else {
            return ProfileStepResult(monitorKey: key, monitorName: key, applied: false, detail: "écran non connecté")
        }
        let name = DisplayNames.monitorName(config, key: entry.key, edidName: entry.edidName)
        var details: [String] = []
        do {
            guard await registry.ensureDetected(entry) == .ok else {
                return ProfileStepResult(monitorKey: key, monitorName: name, applied: false, detail: "non pilotable en DDC/CI")
            }
            if let brightness = target.brightness {
                let state = try await registry.setBrightness(entry, percent: brightness, relative: false)
                details.append("luminosité \(state.brightness ?? brightness)")
            }
            if let inputText = target.input, !inputText.isEmpty {
                guard let input = DisplayNames.resolveInput(config, key: entry.key, text: inputText) else {
                    return ProfileStepResult(monitorKey: key, monitorName: name, applied: false, detail: "source « \(inputText) » inconnue")
                }
                // Source déjà la bonne d'après l'état : on vérifie sur l'écran, qui a pu changer seul de source.
                var current = entry.state.input
                if current == input { current = try? await registry.readInput(entry) }
                if current != input { try await switchInput(entry, input) }
                details.append(DisplayNames.inputLabel(config, key: entry.key, code: input))
            }
            return ProfileStepResult(monitorKey: key, monitorName: name, applied: true,
                                     detail: details.isEmpty ? "rien à changer" : details.joined(separator: ", "))
        } catch {
            return ProfileStepResult(monitorKey: key, monitorName: name, applied: false, detail: Self.noDdcResponse)
        }
    }
}
