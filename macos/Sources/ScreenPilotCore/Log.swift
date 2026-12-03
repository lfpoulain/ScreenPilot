import Foundation

/// Journal minimal : messages de debug sur la sortie d'erreur quand `SCREENPILOT_DEBUG=1`.
/// L'app ajoutera un fichier de journal à l'étape 2.
public final class Log: @unchecked Sendable {
    public static let shared = Log(enabled: ProcessInfo.processInfo.environment["SCREENPILOT_DEBUG"] == "1")

    private let enabled: Bool
    private let lock = NSLock()
    private let start = Date()

    public init(enabled: Bool) {
        self.enabled = enabled
    }

    public func debug(_ message: @autoclosure () -> String) {
        guard enabled else { return }
        let line = String(format: "[%7.3f] ", Date().timeIntervalSince(start)) + message() + "\n"
        lock.lock()
        FileHandle.standardError.write(Data(line.utf8))
        lock.unlock()
    }
}
