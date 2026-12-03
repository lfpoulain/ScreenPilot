import Foundation

/// Emplacements des fichiers de ScreenPilot sur macOS.
public enum AppPaths {
    /// `~/Library/Application Support/ScreenPilot/config.json`, ou `SCREENPILOT_CONFIG`.
    public static var configURL: URL {
        if let custom = ProcessInfo.processInfo.environment["SCREENPILOT_CONFIG"], !custom.isEmpty {
            return URL(fileURLWithPath: (custom as NSString).expandingTildeInPath)
        }
        return applicationSupport.appendingPathComponent("config.json")
    }

    public static var applicationSupport: URL {
        FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("ScreenPilot", isDirectory: true)
    }

    public static var caches: URL {
        FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("ScreenPilot", isDirectory: true)
    }
}

/// Lecture de la configuration. Fichier absent : réglages par défaut ; fichier illisible : réglages par défaut
/// et message, sans écraser le fichier (l'écriture arrive avec l'app).
public final class ConfigStore: @unchecked Sendable {
    public let url: URL
    public private(set) var current: AppConfig
    /// Problème rencontré au chargement, à signaler à l'utilisateur.
    public private(set) var loadError: String?

    public init(url: URL = AppPaths.configURL) {
        self.url = url
        current = AppConfig()
        reload()
    }

    public func reload() {
        loadError = nil
        guard let data = try? Data(contentsOf: url) else {
            current = AppConfig()
            return
        }
        do {
            current = try Self.decode(data)
        } catch {
            loadError = "Configuration illisible (\(url.path)) : \(error.localizedDescription)"
            current = AppConfig()
        }
    }

    /// Modifie la config et l'enregistre (fichier temporaire puis remplacement, jamais de fichier à moitié écrit).
    /// Rend l'erreur d'écriture, la config en mémoire étant modifiée dans tous les cas.
    @discardableResult
    public func update(_ change: (inout AppConfig) -> Void) -> Error? {
        var config = current
        change(&config)
        guard config != current else { return nil }
        current = config
        do {
            try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            try Self.encode(config).write(to: url, options: .atomic)
            return nil
        } catch {
            return error
        }
    }

    public static func decode(_ data: Data) throws -> AppConfig {
        try JSONDecoder().decode(AppConfig.self, from: data)
    }

    public static func encode(_ config: AppConfig) throws -> Data {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]
        return try encoder.encode(config)
    }
}
