import Foundation

extension NSLock {
    /// Exécute `body` sous le verrou (NSLock.withLock n'existe qu'à partir de macOS 14).
    @discardableResult
    func sync<T>(_ body: () throws -> T) rethrows -> T {
        lock()
        defer { unlock() }
        return try body()
    }
}
