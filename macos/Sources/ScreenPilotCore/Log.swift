import Foundation

/// Journal minimal : debug sur la sortie d'erreur quand `SCREENPILOT_DEBUG=1`, et fichier pour l'app.
public final class Log: @unchecked Sendable {
    public static let shared = Log(enabled: ProcessInfo.processInfo.environment["SCREENPILOT_DEBUG"] == "1")

    private let enabled: Bool
    private let lock = NSLock()
    private let start = Date()
    private var file: FileHandle?

    public init(enabled: Bool) {
        self.enabled = enabled
    }

    /// `~/Library/Logs/ScreenPilot/screenpilot.log`.
    public static var defaultFileURL: URL {
        FileManager.default.urls(for: .libraryDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("Logs/ScreenPilot/screenpilot.log")
    }

    /// Écrit aussi dans un fichier, repris à zéro au-delà de 2 Mo.
    public func attachFile(_ url: URL = Log.defaultFileURL) {
        let fm = FileManager.default
        try? fm.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        if let size = (try? fm.attributesOfItem(atPath: url.path))?[.size] as? Int, size > 2_000_000 {
            try? fm.removeItem(at: url)
        }
        if !fm.fileExists(atPath: url.path) { fm.createFile(atPath: url.path, contents: nil) }
        guard let handle = try? FileHandle(forWritingTo: url) else { return }
        handle.seekToEndOfFile()
        lock.sync { file = handle }
        info("Démarrage")
    }

    /// Toujours écrit dans le fichier ; sur la sortie d'erreur seulement en debug.
    public func info(_ message: @autoclosure () -> String) {
        write(message(), toStderr: enabled)
    }

    public func debug(_ message: @autoclosure () -> String) {
        guard enabled || lock.sync({ file != nil }) else { return }
        write(message(), toStderr: enabled)
    }

    private func write(_ message: String, toStderr: Bool) {
        let stamp = String(format: "[%7.3f] ", Date().timeIntervalSince(start))
        let line = Data((stamp + message + "\n").utf8)
        lock.sync {
            if toStderr { FileHandle.standardError.write(line) }
            file?.write(line)
        }
    }
}
