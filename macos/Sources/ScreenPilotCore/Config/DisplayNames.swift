import Foundation

public struct InputView: Equatable, Sendable {
    public let code: UInt8
    public let label: String
    public let customName: String?
    public let hidden: Bool
    public let manual: Bool
    /// Source présente dans les capabilities de l'écran.
    public let announced: Bool
}

/// Noms affichés : ceux choisis par l'utilisateur, sinon ceux de l'EDID et du MCCS.
public enum DisplayNames {
    public static func monitorName(_ config: AppConfig, key: MonitorKey, edidName: String) -> String {
        if let name = config.monitor(key)?.name?.trimmingCharacters(in: .whitespaces), !name.isEmpty { return name }
        return edidName
    }

    public static func inputLabel(_ config: AppConfig, key: MonitorKey, code: UInt8) -> String {
        if let name = config.monitor(key)?.input(code)?.name?.trimmingCharacters(in: .whitespaces), !name.isEmpty { return name }
        return InputSources.display(code)
    }

    /// Sources annoncées par l'écran puis sources ajoutées à la main, dans cet ordre.
    public static func inputs(_ config: AppConfig, key: MonitorKey, announced: [UInt8], includeHidden: Bool) -> [InputView] {
        let monitorConfig = config.monitor(key)
        let manual = (monitorConfig?.inputs ?? [:])
            .filter { $0.value.manual }
            .compactMap { UInt8($0.key, radix: 16) }
            .filter { !announced.contains($0) }
            .sorted()

        var seen = Set<UInt8>()
        var result: [InputView] = []
        for code in announced + manual where seen.insert(code).inserted {
            let custom = monitorConfig?.input(code)
            let customName = custom?.name?.trimmingCharacters(in: .whitespaces)
            let view = InputView(
                code: code,
                label: (customName?.isEmpty == false ? customName! : InputSources.display(code)),
                customName: custom?.name,
                hidden: custom?.hidden ?? false,
                manual: custom?.manual ?? false,
                announced: announced.contains(code))
            if includeHidden || !view.hidden { result.append(view) }
        }
        return result
    }

    /// Nom choisi par l'utilisateur, nom MCCS (« HDMI1 ») ou code hexa (« 0x11 », « 11 »).
    public static func resolveInput(_ config: AppConfig, key: MonitorKey, text: String) -> UInt8? {
        let wanted = text.trimmingCharacters(in: .whitespaces)
        if let inputs = config.monitor(key)?.inputs {
            for (hex, input) in inputs.sorted(by: { $0.key < $1.key }) {
                if let name = input.name, name.caseInsensitiveCompare(wanted) == .orderedSame, let code = UInt8(hex, radix: 16) {
                    return code
                }
            }
        }
        return InputSources.parse(wanted)
    }
}
