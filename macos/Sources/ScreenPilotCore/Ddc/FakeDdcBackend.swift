import Foundation

/// Écrans simulés (`--fake-monitors`, tests) : mêmes réponses et délais qu'un vrai écran, sans matériel.
public final class FakeDdcBackend: DdcBackend, @unchecked Sendable {
    public final class FakeMonitor {
        public let edid: EdidInfo
        public let capabilities: String?
        public var values: [UInt8: UInt32]
        public var maximums: [UInt8: UInt32]
        /// Échecs à simuler avant que la commande suivante réussisse.
        public var failuresBeforeSuccess = 0
        public var responds: Bool
        /// Faux : l'écran n'apparaît plus dans l'énumération (parti sur une autre source).
        public var connected = true
        /// Source de ce Mac : passer sur une autre source « débranche » l'écran, comme un vrai.
        public var homeInput: UInt8?
        public private(set) var writes: [(code: UInt8, value: UInt32)] = []

        public init(edid: EdidInfo, capabilities: String?, values: [UInt8: UInt32], maximums: [UInt8: UInt32] = [:], responds: Bool = true) {
            self.edid = edid
            self.capabilities = capabilities
            self.values = values
            self.maximums = maximums
            self.responds = responds
        }

        func recordWrite(_ code: UInt8, _ value: UInt32) { writes.append((code, value)) }
    }

    public let monitors: [FakeMonitor]
    private let delay: TimeInterval
    private let lock = NSLock()

    public init(monitors: [FakeMonitor], delay: TimeInterval = 0) {
        self.monitors = monitors
        self.delay = delay
    }

    /// Trois écrans de démonstration : deux pilotables, un sans DDC/CI.
    public static func makeDefault() -> FakeDdcBackend {
        FakeDdcBackend(monitors: [
            FakeMonitor(
                edid: EdidInfo(manufacturer: "AUS", productCode: "27A1", serial: "FAKE000001", productName: "PA27A"),
                capabilities: "(prot(monitor)type(lcd)model(PA27A)vcp(02 04 10 12 60(0F 11 12) 62 D6(01 04))mccs_ver(2.2))",
                values: [0x10: 50, 0x12: 50, 0x60: 0x0F, 0x62: 30]),
            FakeMonitor(
                edid: EdidInfo(manufacturer: "GSM", productCode: "5B7F", serial: "FAKE000002", productName: "LG HDR 4K"),
                capabilities: "(prot(monitor)type(lcd)model(LG HDR 4K)vcp(10 12 60(0F 10 11 12) 62)mccs_ver(2.1))",
                values: [0x10: 80, 0x12: 70, 0x60: 0x11, 0x62: 20]),
            FakeMonitor(
                edid: EdidInfo(manufacturer: "DEL", productCode: "A0C4", serial: "FAKE000003", productName: "DELL P2419H"),
                capabilities: nil, values: [:], responds: false),
        ], delay: 0.02)
    }

    public func enumerate() -> [PhysicalMonitor] {
        locked {
            monitors.filter(\.connected).enumerated().map { PhysicalMonitor(index: $0.offset, edid: $0.element.edid, handle: $0.element) }
        }
    }

    public func getVcp(_ monitor: PhysicalMonitor, code: UInt8) throws -> VcpValue {
        let fake = try respond(monitor)
        return try locked {
            guard let value = fake.values[code] else { throw DdcError.unsupported(code) }
            return VcpValue(current: value, maximum: fake.maximums[code] ?? (code == VcpCodes.inputSource ? 0x12 : 100), codeType: 1)
        }
    }

    public func setVcp(_ monitor: PhysicalMonitor, code: UInt8, value: UInt32) throws {
        let fake = try respond(monitor)
        locked {
            fake.values[code] = value
            fake.recordWrite(code, value)
            if code == VcpCodes.inputSource, let home = fake.homeInput { fake.connected = UInt8(value & 0xFF) == home }
        }
    }

    public func capabilities(_ monitor: PhysicalMonitor) throws -> String {
        let fake = try respond(monitor)
        guard let caps = fake.capabilities else { throw DdcError.noResponse("capabilities") }
        return caps
    }

    private func respond(_ monitor: PhysicalMonitor) throws -> FakeMonitor {
        guard let fake = monitor.handle as? FakeMonitor else { throw DdcError.noResponse("écran d'un autre backend") }
        if delay > 0 { Thread.sleep(forTimeInterval: delay) }
        return try locked {
            guard fake.responds else { throw DdcError.noResponse("écran simulé muet") }
            if fake.failuresBeforeSuccess > 0 {
                fake.failuresBeforeSuccess -= 1
                throw DdcError.noResponse("échec simulé")
            }
            return fake
        }
    }

    private func locked<T>(_ body: () throws -> T) rethrows -> T {
        lock.lock()
        defer { lock.unlock() }
        return try body()
    }
}
