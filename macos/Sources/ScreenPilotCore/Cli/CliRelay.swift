import Foundation

/// Relais du CLI vers l'app par une socket Unix réservée à l'utilisateur
/// (`~/Library/Application Support/ScreenPilot/cli.sock`, droits 600).
/// Trames : longueur sur 4 octets (big-endian) puis JSON. Requête `{"args": […]}`,
/// réponse `{"stdout": "…", "stderr": "…", "exitCode": n}`.
public enum CliRelay {
    public static var socketPath: String {
        AppPaths.applicationSupport.appendingPathComponent("cli.sock").path
    }

    public struct Response: Codable, Equatable, Sendable {
        public var stdout: String
        public var stderr: String
        public var exitCode: Int32

        public init(stdout: String, stderr: String, exitCode: Int32) {
            self.stdout = stdout
            self.stderr = stderr
            self.exitCode = exitCode
        }
    }

    struct Request: Codable {
        var args: [String]
    }

    /// Envoie la commande à l'app ; nil si elle ne tourne pas (pas de socket, connexion refusée).
    public static func send(_ args: [String], path: String = socketPath, timeout: TimeInterval = 120) -> Response? {
        guard FileManager.default.fileExists(atPath: path) else { return nil }
        let fd = socket(AF_UNIX, SOCK_STREAM, 0)
        guard fd >= 0 else { return nil }
        defer { close(fd) }
        var tv = timeval(tv_sec: Int(timeout), tv_usec: 0)
        setsockopt(fd, SOL_SOCKET, SO_RCVTIMEO, &tv, socklen_t(MemoryLayout<timeval>.size))
        var noSigPipe: Int32 = 1
        setsockopt(fd, SOL_SOCKET, SO_NOSIGPIPE, &noSigPipe, socklen_t(MemoryLayout<Int32>.size))

        guard (try? withAddress(path, { connect(fd, $0, $1) })) == 0 else { return nil }
        guard let body = try? JSONEncoder().encode(Request(args: args)), writeFrame(fd, body),
              let reply = readFrame(fd) else { return nil }
        return try? JSONDecoder().decode(Response.self, from: reply)
    }

    // MARK: - Trames

    static func writeFrame(_ fd: Int32, _ data: Data) -> Bool {
        var length = UInt32(data.count).bigEndian
        let header = Data(bytes: &length, count: 4)
        return writeAll(fd, header + data)
    }

    static func readFrame(_ fd: Int32, limit: Int = 16 << 20) -> Data? {
        guard let header = readExactly(fd, 4) else { return nil }
        let length = header.withUnsafeBytes { Int(UInt32(bigEndian: $0.loadUnaligned(as: UInt32.self))) }
        guard length <= limit else { return nil }
        return length == 0 ? Data() : readExactly(fd, length)
    }

    private static func writeAll(_ fd: Int32, _ data: Data) -> Bool {
        data.withUnsafeBytes { raw -> Bool in
            var offset = 0
            while offset < raw.count {
                let n = write(fd, raw.baseAddress! + offset, raw.count - offset)
                if n <= 0 { return false }
                offset += n
            }
            return true
        }
    }

    private static func readExactly(_ fd: Int32, _ count: Int) -> Data? {
        var buffer = [UInt8](repeating: 0, count: count)
        var offset = 0
        while offset < count {
            let n = buffer.withUnsafeMutableBytes { read(fd, $0.baseAddress! + offset, count - offset) }
            if n <= 0 { return nil }
            offset += n
        }
        return Data(buffer)
    }

    struct PathTooLong: Error {}

    /// Appelle `body` avec l'adresse `sockaddr_un` du chemin.
    static func withAddress<T>(_ path: String, _ body: (UnsafePointer<sockaddr>, socklen_t) -> T) throws -> T {
        var address = sockaddr_un()
        address.sun_family = sa_family_t(AF_UNIX)
        let bytes = Array(path.utf8) + [0]
        let capacity = MemoryLayout.size(ofValue: address.sun_path)
        guard bytes.count <= capacity else { throw PathTooLong() }
        withUnsafeMutableBytes(of: &address.sun_path) { raw in
            raw.copyBytes(from: bytes)
        }
        return withUnsafePointer(to: &address) { pointer in
            pointer.withMemoryRebound(to: sockaddr.self, capacity: 1) { body($0, socklen_t(MemoryLayout<sockaddr_un>.size)) }
        }
    }
}

/// Côté app : écoute la socket et exécute chaque commande reçue.
public final class CliRelayServer: @unchecked Sendable {
    public typealias Handler = @Sendable ([String]) async -> CliRelay.Response

    private let path: String
    private let handler: Handler
    private let log: Log
    private var fd: Int32 = -1

    public init(path: String = CliRelay.socketPath, log: Log = .shared, handler: @escaping Handler) {
        self.path = path
        self.handler = handler
        self.log = log
    }

    public func start() throws {
        try FileManager.default.createDirectory(atPath: (path as NSString).deletingLastPathComponent, withIntermediateDirectories: true)
        unlink(path)
        fd = socket(AF_UNIX, SOCK_STREAM, 0)
        guard fd >= 0 else { throw POSIXError(.EIO) }
        let bound = try CliRelay.withAddress(path) { bind(fd, $0, $1) }
        guard bound == 0 else { throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO) }
        chmod(path, 0o600)
        guard listen(fd, 8) == 0 else { throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO) }

        let listener = fd
        let thread = Thread { [weak self] in
            while true {
                let client = accept(listener, nil, nil)
                if client < 0 { return }
                self?.serve(client)
            }
        }
        thread.name = "Relais CLI"
        thread.start()
        log.info("Relais CLI : \(path)")
    }

    public func stop() {
        if fd >= 0 {
            close(fd)
            fd = -1
        }
        unlink(path)
    }

    private func serve(_ client: Int32) {
        var noSigPipe: Int32 = 1
        setsockopt(client, SOL_SOCKET, SO_NOSIGPIPE, &noSigPipe, socklen_t(MemoryLayout<Int32>.size))
        guard let frame = CliRelay.readFrame(client, limit: 1 << 20),
              let request = try? JSONDecoder().decode(CliRelay.Request.self, from: frame) else {
            close(client)
            return
        }
        let handler = handler
        Task.detached {
            let response = await handler(request.args)
            if let data = try? JSONEncoder().encode(response) { _ = CliRelay.writeFrame(client, data) }
            close(client)
        }
    }
}
