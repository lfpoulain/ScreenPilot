import Foundation

public enum StepKind: Equatable, Sendable {
    /// Pas de la config (5 par défaut), doublé par l'accélération.
    case normal
    /// Pas fin de la config (1 par défaut).
    case fine
    /// Valeur fixe donnée dans la commande (`brightness +10`).
    case fixed(Int)
}

/// Action d'un raccourci, au format texte de la config Windows (`brightness +step`, `input ProArt HDMI1`,
/// `profile Soir`, `profiles`).
public enum HotkeyAction: Equatable, Sendable {
    /// `monitor` nil = cible de la config (écran sous le curseur par défaut).
    case brightness(monitor: String?, sign: Int, step: StepKind)
    case input(monitor: String, input: String)
    case profile(String)
    /// Sélecteur de profils.
    case profilePicker

    public static let profilePickerCommand = "profiles"

    public func format() -> String {
        switch self {
        case let .brightness(monitor, sign, step):
            let s = sign < 0 ? "-" : "+"
            let delta: String
            switch step {
            case .normal: delta = s + "step"
            case .fine: delta = s + "fineStep"
            case .fixed(let amount): delta = s + String(amount)
            }
            return monitor.map { "brightness \($0) \(delta)" } ?? "brightness \(delta)"
        case let .input(monitor, input):
            return "input \(monitor) \(input)"
        case .profile(let name):
            return "profile \(name)"
        case .profilePicker:
            return Self.profilePickerCommand
        }
    }

    /// Nil si la commande est invalide.
    public static func parse(_ text: String?) -> HotkeyAction? {
        let tokens = (text ?? "").split(separator: " ", omittingEmptySubsequences: true).map(String.init)
        guard let verb = tokens.first?.lowercased() else { return nil }
        switch verb {
        case "brightness" where tokens.count >= 2:
            guard let (sign, step) = parseDelta(tokens[tokens.count - 1]) else { return nil }
            let monitor = tokens.count > 2 ? tokens[1..<(tokens.count - 1)].joined(separator: " ") : nil
            return .brightness(monitor: monitor, sign: sign, step: step)
        case "input" where tokens.count >= 3:
            return .input(monitor: tokens[1..<(tokens.count - 1)].joined(separator: " "), input: tokens[tokens.count - 1])
        case "profile" where tokens.count >= 2:
            return .profile(tokens[1...].joined(separator: " "))
        case profilePickerCommand where tokens.count == 1:
            return .profilePicker
        default:
            return nil
        }
    }

    private static func parseDelta(_ delta: String) -> (Int, StepKind)? {
        guard delta.count >= 2, let first = delta.first, first == "+" || first == "-" else { return nil }
        let sign = first == "-" ? -1 : 1
        let rest = String(delta.dropFirst())
        if rest.caseInsensitiveCompare("step") == .orderedSame { return (sign, .normal) }
        if rest.caseInsensitiveCompare("fineStep") == .orderedSame { return (sign, .fine) }
        guard rest.allSatisfy(\.isNumber), let amount = Int(rest), (1...100).contains(amount) else { return nil }
        return (sign, .fixed(amount))
    }
}

/// Combinaison de touches au format de la config : `Ctrl+Alt+Up`, `Cmd+Shift+F5`, `F13`.
/// Sur Mac, Alt = Option et Cmd = Commande (`Win` d'une config Windows est lu comme Cmd).
public struct HotkeyCombo: Hashable, Sendable, CustomStringConvertible {
    public struct Modifiers: OptionSet, Hashable, Sendable {
        public let rawValue: Int
        public init(rawValue: Int) { self.rawValue = rawValue }
        public static let control = Modifiers(rawValue: 1)
        public static let option = Modifiers(rawValue: 2)
        public static let shift = Modifiers(rawValue: 4)
        public static let command = Modifiers(rawValue: 8)
    }

    public let modifiers: Modifiers
    /// Nom de la touche (« Up », « P », « F5 », « 1 »).
    public let key: String

    public init(modifiers: Modifiers, key: String) {
        self.modifiers = modifiers
        self.key = key
    }

    /// Code de touche Carbon (`kVK_*`) ; position de la touche sur un clavier US.
    public var keyCode: UInt32 { Self.keyCodes[key]! }

    public var description: String {
        var parts: [String] = []
        if modifiers.contains(.control) { parts.append("Ctrl") }
        if modifiers.contains(.option) { parts.append("Alt") }
        if modifiers.contains(.shift) { parts.append("Shift") }
        if modifiers.contains(.command) { parts.append("Cmd") }
        parts.append(key)
        return parts.joined(separator: "+")
    }

    /// Libellé façon Mac : `⌃⌥↑`.
    public var symbols: String {
        var text = ""
        if modifiers.contains(.control) { text += "⌃" }
        if modifiers.contains(.option) { text += "⌥" }
        if modifiers.contains(.shift) { text += "⇧" }
        if modifiers.contains(.command) { text += "⌘" }
        let arrows = ["Up": "↑", "Down": "↓", "Left": "←", "Right": "→", "Space": "Espace", "Return": "↩", "Tab": "⇥"]
        return text + (arrows[key] ?? key)
    }

    public var isFunctionKey: Bool { key.hasPrefix("F") && key.count > 1 && Int(key.dropFirst()) != nil }

    /// Combinaison valide : une touche connue, avec au moins un modificateur sauf pour F1-F20.
    public static func parse(_ text: String?) -> HotkeyCombo? {
        let parts = (text ?? "").split(separator: "+").map { $0.trimmingCharacters(in: .whitespaces) }
        guard let last = parts.last, !last.isEmpty else { return nil }
        var modifiers: Modifiers = []
        for part in parts.dropLast() {
            switch part.lowercased() {
            case "ctrl", "control", "⌃": modifiers.insert(.control)
            case "alt", "option", "opt", "⌥": modifiers.insert(.option)
            case "shift", "maj", "⇧": modifiers.insert(.shift)
            case "cmd", "command", "win", "⌘": modifiers.insert(.command)
            default: return nil
            }
        }
        guard let key = canonicalKey(last) else { return nil }
        let combo = HotkeyCombo(modifiers: modifiers, key: key)
        guard !modifiers.isEmpty || combo.isFunctionKey else { return nil }
        return combo
    }

    /// Nom de touche normalisé depuis un code Carbon (saisie dans les réglages).
    public static func keyName(forKeyCode code: UInt32) -> String? {
        keyCodes.first { $0.value == code }?.key
    }

    private static func canonicalKey(_ text: String) -> String? {
        if let exact = keyCodes.keys.first(where: { $0.caseInsensitiveCompare(text) == .orderedSame }) { return exact }
        let aliases = ["Haut": "Up", "Bas": "Down", "Gauche": "Left", "Droite": "Right", "Espace": "Space",
                       "Enter": "Return", "Entrée": "Return", "PgUp": "PageUp", "PgDn": "PageDown", "PageDn": "PageDown"]
        return aliases.first { $0.key.caseInsensitiveCompare(text) == .orderedSame }?.value
    }

    /// Codes Carbon (Events.h, `kVK_*`).
    static let keyCodes: [String: UInt32] = {
        var codes: [String: UInt32] = [
            "A": 0x00, "S": 0x01, "D": 0x02, "F": 0x03, "H": 0x04, "G": 0x05, "Z": 0x06, "X": 0x07,
            "C": 0x08, "V": 0x09, "B": 0x0B, "Q": 0x0C, "W": 0x0D, "E": 0x0E, "R": 0x0F, "Y": 0x10,
            "T": 0x11, "1": 0x12, "2": 0x13, "3": 0x14, "4": 0x15, "6": 0x16, "5": 0x17, "9": 0x19,
            "7": 0x1A, "8": 0x1C, "0": 0x1D, "O": 0x1F, "U": 0x20, "I": 0x22, "P": 0x23, "L": 0x25,
            "J": 0x26, "K": 0x28, "N": 0x2D, "M": 0x2E,
            "Return": 0x24, "Tab": 0x30, "Space": 0x31, "Escape": 0x35,
            "Home": 0x73, "PageUp": 0x74, "End": 0x77, "PageDown": 0x79,
            "Left": 0x7B, "Right": 0x7C, "Down": 0x7D, "Up": 0x7E,
        ]
        let functionKeys: [UInt32] = [0x7A, 0x78, 0x63, 0x76, 0x60, 0x61, 0x62, 0x64, 0x65, 0x6D,
                                      0x67, 0x6F, 0x69, 0x6B, 0x71, 0x6A, 0x40, 0x4F, 0x50, 0x5A]
        for (i, code) in functionKeys.enumerated() { codes["F\(i + 1)"] = code }
        return codes
    }()
}
