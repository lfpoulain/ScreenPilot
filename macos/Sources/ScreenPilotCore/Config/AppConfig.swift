import Foundation

/// Configuration utilisateur, même format JSON que sous Windows (`schemaVersion` 3, champs en camelCase).
/// Chaque champ absent prend sa valeur par défaut ; les champs inconnus sont ignorés.
public struct AppConfig: Codable, Equatable, Sendable {
    public static let currentSchemaVersion = 3

    public static let defaultHotkeys: [String: String] = [
        "Ctrl+Alt+Up": "brightness +step",
        "Ctrl+Alt+Down": "brightness -step",
        "Ctrl+Alt+Shift+Up": "brightness +fineStep",
        "Ctrl+Alt+Shift+Down": "brightness -fineStep",
        "Ctrl+Alt+P": "profiles",
    ]

    public var schemaVersion = currentSchemaVersion
    /// Par clé d'écran (`AUS-2760-…`).
    public var monitors: [String: MonitorConfig] = [:]
    /// Nom du profil → clé d'écran → cible.
    public var profiles: [String: [String: ProfileTarget]] = [:]
    public var brightness = BrightnessConfig()
    public var hotkeys = AppConfig.defaultHotkeys
    public var flyout = FlyoutConfig()
    public var language = "fr"

    public init() {}

    /// Réglages d'un écran, clé comparée sans casse comme sous Windows.
    public func monitor(_ key: MonitorKey) -> MonitorConfig? {
        let text = key.description
        return monitors[text] ?? monitors.first { $0.key.caseInsensitiveCompare(text) == .orderedSame }?.value
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        schemaVersion = try c.decodeIfPresent(Int.self, forKey: .schemaVersion) ?? Self.currentSchemaVersion
        monitors = try c.decodeIfPresent([String: MonitorConfig].self, forKey: .monitors) ?? [:]
        profiles = try c.decodeIfPresent([String: [String: ProfileTarget]].self, forKey: .profiles) ?? [:]
        brightness = try c.decodeIfPresent(BrightnessConfig.self, forKey: .brightness) ?? BrightnessConfig()
        hotkeys = try c.decodeIfPresent([String: String].self, forKey: .hotkeys) ?? Self.defaultHotkeys
        flyout = try c.decodeIfPresent(FlyoutConfig.self, forKey: .flyout) ?? FlyoutConfig()
        language = try c.decodeIfPresent(String.self, forKey: .language) ?? "fr"
    }
}

public struct MonitorConfig: Codable, Equatable, Sendable {
    /// Nom choisi par l'utilisateur ; nil = nom EDID.
    public var name: String?
    /// Par code de source en hexa (« 0F »).
    public var inputs: [String: InputConfig] = [:]
    /// Retour automatique après un changement de source ; nil = désactivé.
    public var autoRevertSeconds: Int?
    public var brightnessMin = 5
    public var brightnessMax = 100

    public init() {}

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        name = try c.decodeIfPresent(String.self, forKey: .name)
        inputs = try c.decodeIfPresent([String: InputConfig].self, forKey: .inputs) ?? [:]
        autoRevertSeconds = try c.decodeIfPresent(Int.self, forKey: .autoRevertSeconds)
        brightnessMin = try c.decodeIfPresent(Int.self, forKey: .brightnessMin) ?? 5
        brightnessMax = try c.decodeIfPresent(Int.self, forKey: .brightnessMax) ?? 100
    }

    /// Source renommée, masquée ou ajoutée à la main ; recherche du code sans casse (« 0f » = « 0F »).
    public func input(_ code: UInt8) -> InputConfig? {
        let hex = InputSources.hex(code)
        return inputs[hex] ?? inputs.first { $0.key.caseInsensitiveCompare(hex) == .orderedSame }?.value
    }
}

/// Source d'entrée : un simple nom (`"0F": "PC"`) ou un objet (`{"name": "PC", "hidden": true}`).
public struct InputConfig: Codable, Equatable, Sendable {
    public var name: String?
    public var hidden = false
    /// Source absente des capabilities, ajoutée à la main.
    public var manual = false

    public init(name: String? = nil, hidden: Bool = false, manual: Bool = false) {
        self.name = name
        self.hidden = hidden
        self.manual = manual
    }

    private enum CodingKeys: String, CodingKey { case name, hidden, manual }

    public init(from decoder: Decoder) throws {
        if let single = try? decoder.singleValueContainer() {
            if single.decodeNil() {
                self.init()
                return
            }
            if let name = try? single.decode(String.self) {
                self.init(name: name)
                return
            }
        }
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.init(
            name: try c.decodeIfPresent(String.self, forKey: .name),
            hidden: try c.decodeIfPresent(Bool.self, forKey: .hidden) ?? false,
            manual: try c.decodeIfPresent(Bool.self, forKey: .manual) ?? false)
    }

    public func encode(to encoder: Encoder) throws {
        if !hidden && !manual {
            var single = encoder.singleValueContainer()
            try single.encode(name)
            return
        }
        var c = encoder.container(keyedBy: CodingKeys.self)
        if let name, !name.trimmingCharacters(in: .whitespaces).isEmpty { try c.encode(name, forKey: .name) }
        if hidden { try c.encode(true, forKey: .hidden) }
        if manual { try c.encode(true, forKey: .manual) }
    }
}

public struct ProfileTarget: Codable, Equatable, Sendable {
    /// Code de source en hexa ; nil = source inchangée.
    public var input: String?
    /// Luminosité 0-100 ; nil = inchangée.
    public var brightness: Int?

    public init(input: String? = nil, brightness: Int? = nil) {
        self.input = input
        self.brightness = brightness
    }
}

public struct BrightnessConfig: Codable, Equatable, Sendable {
    public var step = 5
    public var fineStep = 1
    public var acceleration = true
    /// underCursor, focused, all, ou une clé d'écran.
    public var target = "underCursor"
    public var wheel = WheelConfig()

    public init() {}

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        step = try c.decodeIfPresent(Int.self, forKey: .step) ?? 5
        fineStep = try c.decodeIfPresent(Int.self, forKey: .fineStep) ?? 1
        acceleration = try c.decodeIfPresent(Bool.self, forKey: .acceleration) ?? true
        target = try c.decodeIfPresent(String.self, forKey: .target) ?? "underCursor"
        wheel = try c.decodeIfPresent(WheelConfig.self, forKey: .wheel) ?? WheelConfig()
    }
}

public struct WheelConfig: Codable, Equatable, Sendable {
    public var enabled = true
    public var modifiers = "Ctrl+Alt"
    public var trayIcon = true

    public init() {}

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        enabled = try c.decodeIfPresent(Bool.self, forKey: .enabled) ?? true
        modifiers = try c.decodeIfPresent(String.self, forKey: .modifiers) ?? "Ctrl+Alt"
        trayIcon = try c.decodeIfPresent(Bool.self, forKey: .trayIcon) ?? true
    }
}

public struct FlyoutConfig: Codable, Equatable, Sendable {
    public var proportional = false

    public init() {}

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        proportional = try c.decodeIfPresent(Bool.self, forKey: .proportional) ?? false
    }
}
