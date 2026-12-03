import Foundation

/// Sorties du CLI, remplaçables dans les tests.
public final class CliOutput: @unchecked Sendable {
    private let writeOut: (String) -> Void
    private let writeErr: (String) -> Void

    public init(out: @escaping (String) -> Void, err: @escaping (String) -> Void) {
        writeOut = out
        writeErr = err
    }

    public static let standard = CliOutput(
        out: { FileHandle.standardOutput.write(Data($0.utf8)) },
        err: { FileHandle.standardError.write(Data($0.utf8)) })

    public func line(_ text: String = "") { writeOut(text + "\n") }
    public func error(_ text: String) { writeErr(text + "\n") }
}

/// CLI `screenpilot list | input | brightness | caps | vcp | profile`, mêmes commandes et codes de sortie que sous Windows.
/// Le relais vers l'app (quand elle tourne) arrive à l'étape 5 : ici le CLI pilote le DDC lui-même.
public enum CliRunner {
    public static let exitOk: Int32 = 0
    public static let exitMonitorNotFound: Int32 = 1
    public static let exitNoDdcResponse: Int32 = 2
    public static let exitInvalidArgument: Int32 = 3

    public static let version = "0.1.0"

    public static let usage = """
    ScreenPilot : source d'entrée et luminosité des écrans en DDC/CI

    Utilisation :
      screenpilot list                         Écrans, clé, source, luminosité, sources disponibles
      screenpilot input <écran> <source>       Change la source (nom choisi, HDMI1, DP1… ou code hexa 0x11)
      screenpilot brightness <écran> [valeur]  Lit, ou règle : 0-100, +10, -10
      screenpilot caps <écran> [--refresh]     Chaîne capabilities brute (cache, ou relue avec --refresh)
      screenpilot vcp <écran> get <code>       Mode avancé : lit un code VCP (0x10, 60…)
      screenpilot vcp <écran> set <code> <v>   Mode avancé : écrit un code VCP (décimal ou 0x…)
      screenpilot profile <nom>                Applique un profil

    <écran> : index (0, 1…), clé (AUS-2760-…), nom choisi, nom EDID ou modèle.

    Options :
      --json            Sortie JSON
      --fake-monitors   Écrans simulés, sans matériel
      -h, --help        Cette aide
      --version         Version

    Codes de sortie : 0 succès, 1 écran introuvable, 2 pas de réponse DDC, 3 argument invalide.
    """

    /// CLI autonome : il énumère et pilote les écrans lui-même.
    /// - Parameter makeBackend: backend réel ou simulé selon `--fake-monitors`.
    public static func run(
        _ arguments: [String],
        output: CliOutput = .standard,
        config: AppConfig? = nil,
        cache: CapabilitiesCache? = CapabilitiesCache(),
        timing: DdcTiming = .default,
        makeBackend: @escaping (Bool) -> DdcBackend
    ) async -> Int32 {
        await run(arguments, output: output) { fake in
            let store = config == nil ? ConfigStore() : nil
            if let problem = store?.loadError { output.error(problem) }
            let registry = MonitorRegistry(backend: makeBackend(fake), cache: fake ? nil : cache, timing: timing)
            registry.refresh()
            return CliEnvironment(registry: registry, config: config ?? store?.current ?? AppConfig())
        }
    }

    /// Exécution sur un environnement donné : local, ou celui de l'app quand le CLI lui transmet la commande.
    public static func run(
        _ arguments: [String],
        output: CliOutput,
        environment: (Bool) -> CliEnvironment
    ) async -> Int32 {
        var json = false
        var fake = false
        var refresh = false
        var positional: [String] = []
        for argument in arguments {
            switch argument {
            case "--json": json = true
            case "--fake-monitors": fake = true
            case "--refresh": refresh = true
            case "-h", "--help", "help":
                output.line(usage)
                return exitOk
            case "--version":
                output.line("screenpilot \(version)")
                return exitOk
            default:
                if argument.hasPrefix("--") {
                    output.error("Option inconnue : \(argument)\nVoir : screenpilot --help")
                    return exitInvalidArgument
                }
                positional.append(argument)
            }
        }

        guard let command = positional.first else {
            output.line(usage)
            return exitInvalidArgument
        }
        let args = Array(positional.dropFirst())

        let context = Context(json: json, output: output, environment: environment(fake))

        switch command {
        case "list":
            guard args.isEmpty else { return context.invalid("list ne prend pas d'argument.") }
            return await context.list()
        case "input":
            guard args.count == 2 else { return context.invalid("Attendu : screenpilot input <écran> <source>") }
            return await context.input(args[0], args[1])
        case "brightness":
            guard (1...2).contains(args.count) else { return context.invalid("Attendu : screenpilot brightness <écran> [valeur]") }
            return await context.brightness(args[0], args.count == 2 ? args[1] : nil)
        case "caps":
            guard args.count == 1 else { return context.invalid("Attendu : screenpilot caps <écran> [--refresh]") }
            return await context.caps(args[0], refresh: refresh)
        case "vcp":
            guard (3...4).contains(args.count) else { return context.invalid("Attendu : screenpilot vcp <écran> get|set <code> [valeur]") }
            return await context.vcp(args[0], args[1], args[2], args.count == 4 ? args[3] : nil)
        case "profile":
            guard !args.isEmpty else { return context.invalid("Attendu : screenpilot profile <nom>") }
            return await context.profile(args.joined(separator: " "))
        default:
            return context.invalid("Commande inconnue : \(command)")
        }
    }

    // MARK: - Contexte

    private struct Context {
        let json: Bool
        let output: CliOutput
        let environment: CliEnvironment
        var config: AppConfig { environment.config }
        var registry: MonitorRegistry { environment.registry }

        init(json: Bool, output: CliOutput, environment: CliEnvironment) {
            self.json = json
            self.output = output
            self.environment = environment
        }

        func invalid(_ message: String) -> Int32 {
            output.error(message + "\nVoir : screenpilot --help")
            return CliRunner.exitInvalidArgument
        }

        func nameOf(_ entry: MonitorEntry) -> String {
            DisplayNames.monitorName(config, key: entry.key, edidName: entry.edidName)
        }

        func resolve(_ query: String) -> MonitorEntry? {
            switch registry.resolve(query, config: config) {
            case .success(let entry):
                return entry
            case .failure(let error):
                let reason = error == .notFound ? "introuvable" : "ambigu (passez la clé)"
                var message = "Écran \(reason) : « \(query) ». Écrans disponibles :"
                for m in registry.monitors { message += "\n  \(m.index)  \(nameOf(m))  (\(m.key))" }
                if registry.monitors.isEmpty { message += "\n  aucun écran externe trouvé" }
                output.error(message)
                return nil
            }
        }

        func requireDdc(_ entry: MonitorEntry) async -> Int32? {
            // Un écran détaché se ramène par sa file conservée.
            if entry.isDetached { return nil }
            guard await registry.ensureDetected(entry) == .noDdc else { return nil }
            output.error("\(nameOf(entry)) ne répond pas en DDC/CI (désactivé dans le menu de l'écran ? adaptateur, dock ?).")
            return CliRunner.exitNoDdcResponse
        }

        func ddcFailure(_ entry: MonitorEntry, _ error: Error) -> Int32 {
            output.error(entry.isDetached
                ? "\(nameOf(entry)) : retour impossible depuis ce Mac, l'écran n'écoute plus sur l'entrée qu'il a quittée (\(error))."
                : "\(nameOf(entry)) : pas de réponse DDC (\(error)).")
            return CliRunner.exitNoDdcResponse
        }

        func writeJson(_ value: Any) {
            let options: JSONSerialization.WritingOptions = [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]
            guard let data = try? JSONSerialization.data(withJSONObject: value, options: options) else { return }
            output.line(String(decoding: data, as: UTF8.self))
        }

        // MARK: - Commandes

        func list() async -> Int32 {
            let entries = registry.monitors
            // Une file par écran : détection puis lecture en parallèle d'un écran à l'autre.
            await withTaskGroup(of: Void.self) { group in
                for entry in entries {
                    group.addTask {
                        if await registry.ensureDetected(entry) == .ok { _ = try? await registry.readState(entry) }
                    }
                }
            }
            let reports = entries.map { Report.monitor($0, config: config) }

            if json {
                writeJson(reports)
                return CliRunner.exitOk
            }
            if entries.isEmpty {
                output.line("Aucun écran externe trouvé.")
                return CliRunner.exitOk
            }

            let rows = entries.map { entry -> [String] in
                let state = entry.state
                let inputs = DisplayNames.inputs(config, key: entry.key, announced: entry.capabilities?.inputSources ?? [], includeHidden: false)
                let source: String
                if state.status == .noDdc {
                    source = "non pilotable (DDC/CI désactivé dans le menu de l'écran ? adaptateur, dock ?)"
                } else if state.status == .onOtherSource {
                    source = "sur une autre source"
                } else if let input = state.input {
                    source = DisplayNames.inputLabel(config, key: entry.key, code: input)
                } else {
                    source = "?"
                }
                return [
                    String(entry.index),
                    nameOf(entry),
                    entry.key.description,
                    source,
                    state.brightness.map { "\($0)/\(state.brightnessMax ?? 100)" } ?? "-",
                    inputs.isEmpty ? "-" : inputs.map(\.label).joined(separator: ", "),
                ]
            }
            writeTable(["#", "Nom", "Clé", "Source", "Luminosité", "Sources dispo"], rows)
            return CliRunner.exitOk
        }

        func input(_ query: String, _ sourceText: String) async -> Int32 {
            guard let entry = resolve(query) else { return CliRunner.exitMonitorNotFound }
            guard let code = DisplayNames.resolveInput(config, key: entry.key, text: sourceText) else {
                output.error("Source invalide : « \(sourceText) ». Attendu un nom choisi dans les réglages, un nom MCCS (HDMI1, DP1…) ou un code hexa (0x11).")
                return CliRunner.exitInvalidArgument
            }
            if let refused = await requireDdc(entry) { return refused }
            do {
                try await environment.switchInput(entry, code)
                if json { writeJson(Report.monitor(entry, config: config)) }
                else { output.line("\(nameOf(entry)) -> \(DisplayNames.inputLabel(config, key: entry.key, code: code))") }
                return CliRunner.exitOk
            } catch {
                return ddcFailure(entry, error)
            }
        }

        func brightness(_ query: String, _ valueText: String?) async -> Int32 {
            var value = 0
            var relative = false
            if let valueText {
                let t = valueText.trimmingCharacters(in: .whitespaces)
                relative = t.hasPrefix("+") || t.hasPrefix("-")
                guard let parsed = Int(t), relative || (0...100).contains(parsed) else {
                    output.error("Valeur invalide : « \(valueText) ». Attendu 0-100, +N ou -N.")
                    return CliRunner.exitInvalidArgument
                }
                value = parsed
            }
            guard let entry = resolve(query) else { return CliRunner.exitMonitorNotFound }
            if let refused = await requireDdc(entry) { return refused }
            do {
                let state = valueText == nil
                    ? try await registry.readState(entry)
                    : try await registry.setBrightness(entry, percent: value, relative: relative)
                if json { writeJson(Report.monitor(entry, config: config)) }
                else { output.line("\(nameOf(entry)) : luminosité \(state.brightness.map(String.init) ?? "?")/\(state.brightnessMax ?? 100)") }
                return CliRunner.exitOk
            } catch {
                return ddcFailure(entry, error)
            }
        }

        func caps(_ query: String, refresh: Bool) async -> Int32 {
            guard let entry = resolve(query) else { return CliRunner.exitMonitorNotFound }
            do {
                let caps = try await registry.readCapabilities(entry, refresh: refresh)
                if json {
                    var vcp: [String: [String]] = [:]
                    for (code, values) in caps.vcp { vcp[InputSources.hex(code)] = values.map(InputSources.hex) }
                    writeJson([
                        "monitor": nameOf(entry),
                        "key": entry.key.description,
                        "model": caps.model as Any? ?? NSNull(),
                        "mccsVersion": caps.mccsVersion as Any? ?? NSNull(),
                        "vcp": vcp,
                        "raw": caps.raw,
                    ])
                } else {
                    output.line(caps.raw)
                }
                return CliRunner.exitOk
            } catch {
                return ddcFailure(entry, error)
            }
        }

        func vcp(_ query: String, _ operation: String, _ codeText: String, _ valueText: String?) async -> Int32 {
            let set = operation.lowercased() == "set"
            guard set || operation.lowercased() == "get" else {
                output.error("Opération invalide : « \(operation) ». Attendu get ou set.")
                return CliRunner.exitInvalidArgument
            }
            guard Report.isHexCode(codeText), let code = InputSources.parse(codeText) else {
                output.error("Code VCP invalide : « \(codeText) ». Attendu un octet hexa (0x10, 60…).")
                return CliRunner.exitInvalidArgument
            }
            var value: UInt32 = 0
            if set {
                guard let parsed = Report.parseValue(valueText) else {
                    output.error("Valeur invalide : « \(valueText ?? "") ». Attendu un entier (70) ou de l'hexa (0x11).")
                    return CliRunner.exitInvalidArgument
                }
                value = parsed
            } else if valueText != nil {
                return invalid("get ne prend pas de valeur.")
            }

            guard let entry = resolve(query) else { return CliRunner.exitMonitorNotFound }
            if let refused = await requireDdc(entry) { return refused }
            do {
                if set {
                    if code == VcpCodes.inputSource && value <= 0xFF { try await environment.switchInput(entry, UInt8(value)) }
                    else { try await registry.writeVcp(entry, code: code, value: value) }
                }
                let read = try await registry.readVcp(entry, code: code)
                if json {
                    writeJson([
                        "monitor": nameOf(entry),
                        "key": entry.key.description,
                        "code": String(format: "0x%02X", code),
                        "current": read.current,
                        "maximum": read.maximum,
                        "type": read.codeType == 0 ? "momentary" : "parameter",
                    ])
                } else {
                    output.line(String(format: "%@ : VCP 0x%02X = %u (0x%X), max %u", nameOf(entry), code, read.current, read.current, read.maximum))
                }
                return CliRunner.exitOk
            } catch {
                return ddcFailure(entry, error)
            }
        }

        func profile(_ name: String) async -> Int32 {
            let result = await environment.applyProfile(name)
            guard result.found else {
                let names = config.profiles.keys.sorted().joined(separator: ", ")
                output.error("Profil introuvable : « \(name) ». Profils : \(names.isEmpty ? "aucun" : names)")
                return CliRunner.exitInvalidArgument
            }
            if json {
                writeJson([
                    "profile": result.profile,
                    "applied": result.allApplied,
                    "steps": result.steps.map { ["monitor": $0.monitorName, "key": $0.monitorKey, "applied": $0.applied, "detail": $0.detail] as [String: Any] },
                ])
            } else {
                output.line("Profil « \(result.profile) » :")
                for step in result.steps { output.line("  \(step.applied ? "ok" : "--")  \(step.monitorName) : \(step.detail)") }
            }
            return result.steps.contains { $0.detail == ProfileService.noDdcResponse } ? CliRunner.exitNoDdcResponse : CliRunner.exitOk
        }

        private func writeTable(_ headers: [String], _ rows: [[String]]) {
            let widths = headers.indices.map { i in max(headers[i].count, rows.map { $0[i].count }.max() ?? 0) }
            func format(_ cells: [String]) -> String {
                cells.enumerated()
                    .map { $0.element.padding(toLength: widths[$0.offset], withPad: " ", startingAt: 0) }
                    .joined(separator: "  ")
                    .replacingOccurrences(of: "\\s+$", with: "", options: .regularExpression)
            }
            output.line(format(headers))
            for row in rows { output.line(format(row)) }
        }
    }
}

/// Rapports JSON, mêmes champs que sous Windows.
enum Report {
    static func monitor(_ entry: MonitorEntry, config: AppConfig) -> [String: Any] {
        let state = entry.state
        let views = DisplayNames.inputs(config, key: entry.key, announced: entry.capabilities?.inputSources ?? [], includeHidden: true)
        let inputs = views.map { input($0) }
        var active: Any = NSNull()
        if let code = state.input {
            active = views.first { $0.code == code }.map { input($0) } ?? [
                "code": InputSources.hex(code),
                "name": InputSources.defaultName(code),
                "customName": NSNull(),
                "label": DisplayNames.inputLabel(config, key: entry.key, code: code),
                "hidden": false,
                "manual": false,
            ] as [String: Any]
        }
        return [
            "index": entry.index,
            "name": DisplayNames.monitorName(config, key: entry.key, edidName: entry.edidName),
            "edidName": entry.edidName,
            "key": entry.key.description,
            "model": entry.capabilities?.model as Any? ?? NSNull(),
            "status": state.status.rawValue,
            "input": active,
            "inputRaw": state.inputRaw.map { String(format: "0x%02X", $0) } as Any? ?? NSNull(),
            "brightness": state.brightness as Any? ?? NSNull(),
            "brightnessMax": state.brightnessMax as Any? ?? NSNull(),
            "inputs": inputs,
        ]
    }

    private static func input(_ view: InputView) -> [String: Any] {
        [
            "code": InputSources.hex(view.code),
            "name": InputSources.defaultName(view.code),
            "customName": view.customName as Any? ?? NSNull(),
            "label": view.label,
            "hidden": view.hidden,
            "manual": view.manual,
        ]
    }

    static func isHexCode(_ text: String) -> Bool {
        var t = text.trimmingCharacters(in: .whitespaces)
        if t.lowercased().hasPrefix("0x") { t = String(t.dropFirst(2)) }
        return (1...2).contains(t.count) && t.allSatisfy(\.isHexDigit)
    }

    static func parseValue(_ text: String?) -> UInt32? {
        guard let t = text?.trimmingCharacters(in: .whitespaces), !t.isEmpty else { return nil }
        if t.lowercased().hasPrefix("0x") { return UInt32(t.dropFirst(2), radix: 16) }
        return t.allSatisfy(\.isNumber) ? UInt32(t) : nil
    }
}

/// Ce sur quoi les commandes agissent : les écrans, la config, et les actions que l'app enrichit
/// (retour automatique et OSD pour une source, profils).
public struct CliEnvironment {
    public let registry: MonitorRegistry
    public let config: AppConfig
    public var switchInput: (MonitorEntry, UInt8) async throws -> Void
    public var applyProfile: (String) async -> ProfileResult

    public init(registry: MonitorRegistry, config: AppConfig,
                switchInput: ((MonitorEntry, UInt8) async throws -> Void)? = nil,
                applyProfile: ((String) async -> ProfileResult)? = nil) {
        self.registry = registry
        self.config = config
        self.switchInput = switchInput ?? { entry, code in _ = try await registry.setInput(entry, code: code) }
        let profiles = ProfileService(registry: registry, config: { config })
        self.applyProfile = applyProfile ?? { name in await profiles.apply(name) }
    }
}
