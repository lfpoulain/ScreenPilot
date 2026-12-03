import Foundation

public enum VcpCodes {
    public static let brightness: UInt8 = 0x10
    public static let contrast: UInt8 = 0x12
    public static let inputSource: UInt8 = 0x60
    public static let volume: UInt8 = 0x62
    public static let powerMode: UInt8 = 0xD6
}

/// Noms par défaut des sources d'entrée (MCCS, VCP 0x60).
public enum InputSources {
    private static let names: [(UInt8, String)] = [
        (0x01, "VGA1"), (0x02, "VGA2"), (0x03, "DVI1"), (0x04, "DVI2"),
        (0x05, "Composite1"), (0x06, "Composite2"), (0x07, "S-Video1"), (0x08, "S-Video2"),
        (0x09, "Tuner1"), (0x0A, "Tuner2"), (0x0B, "Tuner3"),
        (0x0C, "Component1"), (0x0D, "Component2"), (0x0E, "Component3"),
        (0x0F, "DP1"), (0x10, "DP2"), (0x11, "HDMI1"), (0x12, "HDMI2"),
    ]

    private static func name(_ code: UInt8) -> String? { names.first { $0.0 == code }?.1 }

    /// Nom MCCS, ou le code hexa (« 0x13 ») pour les codes constructeur.
    public static func defaultName(_ code: UInt8) -> String { name(code) ?? "0x\(hex(code))" }

    /// Libellé affiché tant que l'utilisateur n'a pas renommé la source : « HDMI1 (11) ».
    public static func display(_ code: UInt8) -> String {
        if let n = name(code) { return "\(n) (\(hex(code)))" }
        return "0x\(hex(code))"
    }

    public static func hex(_ code: UInt8) -> String { String(format: "%02X", code) }

    /// Nom MCCS (« HDMI1 », sans casse) ou code hexa (« 0x11 », « 11 », « 0F ») ; un code nu est lu en hexa.
    public static func parse(_ text: String?) -> UInt8? {
        guard var t = text?.trimmingCharacters(in: .whitespaces), !t.isEmpty else { return nil }
        if let match = names.first(where: { $0.1.caseInsensitiveCompare(t) == .orderedSame }) { return match.0 }
        if t.lowercased().hasPrefix("0x") { t = String(t.dropFirst(2)) }
        guard (1...2).contains(t.count) else { return nil }
        return UInt8(t, radix: 16)
    }
}
