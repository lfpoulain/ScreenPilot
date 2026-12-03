#if canImport(IOKit)
import CIOAVService
import Foundation
import IOKit

/// DDC/CI des Mac Apple Silicon : un `IOAVService` par écran externe, trouvé dans le registre IOKit.
public final class AVServiceBackend: DdcBackend, @unchecked Sendable {
    /// Attente entre une demande et la lecture de la réponse.
    private let replyDelay: useconds_t = 50_000

    private let log: Log

    public init(log: Log = .shared) {
        self.log = log
    }

    private final class Service {
        let ref: IOAVService
        init(_ ref: IOAVService) { self.ref = ref }
    }

    public func enumerate() -> [PhysicalMonitor] {
        var monitors: [PhysicalMonitor] = []
        var iterator = io_iterator_t()
        let root = IORegistryGetRootEntry(kIOMainPortDefault)
        defer { IOObjectRelease(root) }
        guard IORegistryEntryCreateIterator(root, kIOServicePlane, IOOptionBits(kIORegistryIterateRecursively), &iterator) == KERN_SUCCESS else {
            log.debug("Registre IOKit illisible")
            return []
        }
        defer { IOObjectRelease(iterator) }

        // Le DCPAVServiceProxy d'un écran suit son framebuffer dans le parcours du registre.
        var framebufferEdid: EdidInfo?
        while true {
            let entry = IOIteratorNext(iterator)
            if entry == 0 { break }
            defer { IOObjectRelease(entry) }

            let name = Self.name(of: entry)
            if name.contains("AppleCLCD2") || name.contains("IOMobileFramebufferShim") {
                framebufferEdid = Self.edid(of: entry)
            } else if name == "DCPAVServiceProxy" {
                guard Self.property(entry, "Location") as? String == "External" else { continue }
                guard let service = IOAVServiceCreateWithService(kCFAllocatorDefault, entry) else {
                    log.debug("IOAVService indisponible pour \(framebufferEdid?.productName ?? "un écran")")
                    continue
                }
                monitors.append(PhysicalMonitor(index: monitors.count, edid: framebufferEdid, handle: Service(service)))
                framebufferEdid = nil
            }
        }
        return monitors
    }

    public func getVcp(_ monitor: PhysicalMonitor, code: UInt8) throws -> VcpValue {
        let service = try serviceOf(monitor)
        try write(service, DdcPacket.getVcpRequest(code))
        usleep(replyDelay)
        let reply = try read(service, count: DdcPacket.vcpReplyLength)
        return try DdcPacket.parseVcpReply(reply, code: code)
    }

    public func setVcp(_ monitor: PhysicalMonitor, code: UInt8, value: UInt32) throws {
        let service = try serviceOf(monitor)
        try write(service, DdcPacket.setVcpRequest(code, value: UInt16(clamping: value)))
    }

    public func capabilities(_ monitor: PhysicalMonitor) throws -> String {
        let service = try serviceOf(monitor)
        var data: [UInt8] = []
        var offset: UInt16 = 0
        // Garde-fou : une chaîne capabilities fait quelques centaines d'octets.
        while data.count < 8192 {
            var fragment: [UInt8] = []
            var lastError: Error = DdcError.noResponse("capabilities")
            var ok = false
            // Un fragment illisible est redemandé (au même offset) avant d'abandonner toute la lecture.
            for attempt in 0..<3 {
                if attempt > 0 { usleep(100_000) }
                do {
                    try write(service, DdcPacket.capabilitiesRequest(offset: offset))
                    usleep(replyDelay)
                    let reply = try read(service, count: DdcPacket.capabilitiesReplyLength)
                    fragment = try DdcPacket.parseCapabilitiesReply(reply, offset: offset)
                    ok = true
                    break
                } catch {
                    lastError = error
                }
            }
            if !ok { throw lastError }
            if fragment.isEmpty { break }
            data.append(contentsOf: fragment)
            offset &+= UInt16(fragment.count)
        }
        let text = String(decoding: data.filter { $0 != 0 }, as: UTF8.self)
        guard !text.isEmpty else { throw DdcError.noResponse("capabilities vides") }
        return text
    }

    // MARK: - I2C

    private func serviceOf(_ monitor: PhysicalMonitor) throws -> IOAVService {
        guard let service = monitor.handle as? Service else { throw DdcError.noResponse("écran d'un autre backend") }
        return service.ref
    }

    private func write(_ service: IOAVService, _ packet: [UInt8]) throws {
        var bytes = packet
        let result = bytes.withUnsafeMutableBytes { buffer in
            IOAVServiceWriteI2C(service, DdcPacket.chipAddress, DdcPacket.hostAddress, buffer.baseAddress!, UInt32(buffer.count))
        }
        guard result == kIOReturnSuccess else { throw DdcError.noResponse(String(format: "écriture I2C 0x%08X", result)) }
    }

    private func read(_ service: IOAVService, count: Int) throws -> [UInt8] {
        var bytes = [UInt8](repeating: 0, count: count)
        let result = bytes.withUnsafeMutableBytes { buffer in
            IOAVServiceReadI2C(service, DdcPacket.chipAddress, 0, buffer.baseAddress!, UInt32(buffer.count))
        }
        guard result == kIOReturnSuccess else { throw DdcError.noResponse(String(format: "lecture I2C 0x%08X", result)) }
        guard bytes.contains(where: { $0 != 0 }) else { throw DdcError.noResponse("réponse vide") }
        return bytes
    }

    // MARK: - Registre

    private static func name(of entry: io_registry_entry_t) -> String {
        var buffer = [CChar](repeating: 0, count: 128)
        guard IORegistryEntryGetName(entry, &buffer) == KERN_SUCCESS else { return "" }
        return String(cString: buffer)
    }

    private static func property(_ entry: io_registry_entry_t, _ key: String) -> Any? {
        IORegistryEntryCreateCFProperty(entry, key as CFString, kCFAllocatorDefault, 0)?.takeRetainedValue()
    }

    /// `DisplayAttributes > ProductAttributes` : fabricant, produit, série, nom.
    private static func edid(of entry: io_registry_entry_t) -> EdidInfo? {
        guard let attributes = property(entry, "DisplayAttributes") as? [String: Any],
              let product = attributes["ProductAttributes"] as? [String: Any] else { return nil }

        let manufacturer = product["ManufacturerID"] as? String ?? ""
        let productId = (product["ProductID"] as? NSNumber)?.intValue ?? 0
        let numeric = (product["SerialNumber"] as? NSNumber)?.uint32Value ?? 0
        var serial = (product["AlphanumericSerialNumber"] as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        if serial.isEmpty, numeric != 0 {
            serial = String(numeric)
        }
        let productName = (product["ProductName"] as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        return EdidInfo(
            manufacturer: manufacturer,
            productCode: String(format: "%04X", productId & 0xFFFF),
            serial: serial,
            productName: productName,
            numericSerial: numeric)
    }
}
#endif
