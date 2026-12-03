import Foundation

/// Accès matériel DDC/CI. Appels synchrones et lents (jusqu'à plusieurs secondes) :
/// uniquement depuis le thread d'une `MonitorQueue`. Les erreurs DDC lèvent `DdcError`.
public protocol DdcBackend: AnyObject, Sendable {
    /// Énumère les écrans externes. Les écrans de l'énumération précédente ne sont plus valides.
    func enumerate() -> [PhysicalMonitor]

    func getVcp(_ monitor: PhysicalMonitor, code: UInt8) throws -> VcpValue

    func setVcp(_ monitor: PhysicalMonitor, code: UInt8, value: UInt32) throws

    /// Chaîne capabilities MCCS brute (1 à 3 s sur un vrai écran).
    func capabilities(_ monitor: PhysicalMonitor) throws -> String
}

/// Identité EDID d'un écran, telle que macOS la publie dans le registre IOKit.
public struct EdidInfo: Equatable, Sendable {
    public var manufacturer: String
    /// Code produit en hexa sur 4 chiffres (« 2760 »), comme sous Windows.
    public var productCode: String
    /// Série alphanumérique de l'EDID, à défaut la série numérique ; vide si l'écran n'en a pas.
    public var serial: String
    public var productName: String
    /// Série numérique de l'EDID (0 si absente), pour retrouver l'écran côté CoreGraphics.
    public var numericSerial: UInt32

    public init(manufacturer: String, productCode: String, serial: String, productName: String, numericSerial: UInt32 = 0) {
        self.manufacturer = manufacturer
        self.productCode = productCode
        self.serial = serial
        self.productName = productName
        self.numericSerial = numericSerial
    }

    /// Code produit numérique (celui de `CGDisplayModelNumber`).
    public var productId: UInt32 { UInt32(productCode, radix: 16) ?? 0 }

    /// Fabricant au format de `CGDisplayVendorNumber` : trois lettres PNP sur 5 bits chacune (« AUS » = 0x06B3).
    public var vendorNumber: UInt32 {
        let letters = Array(manufacturer.uppercased().unicodeScalars)
        guard letters.count == 3, letters.allSatisfy({ $0.value >= 65 && $0.value <= 90 }) else { return 0 }
        return letters.reduce(0) { ($0 << 5) | ($1.value - 64) }
    }

    /// Même écran que celui que CoreGraphics décrit par ces numéros ? La série n'est comparée que si les deux en ont une.
    public func matches(vendor: UInt32, model: UInt32, serial: UInt32) -> Bool {
        guard vendor == vendorNumber, model == productId else { return false }
        return numericSerial == 0 || serial == 0 || serial == numericSerial
    }
}

public final class PhysicalMonitor: @unchecked Sendable {
    /// Rang dans l'énumération (ordre du registre IOKit).
    public let index: Int
    public let edid: EdidInfo?
    /// Poignée propre au backend (service IOAV, écran simulé).
    public let handle: AnyObject

    public init(index: Int, edid: EdidInfo?, handle: AnyObject) {
        self.index = index
        self.edid = edid
        self.handle = handle
    }

    public var name: String {
        if let n = edid?.productName, !n.isEmpty { return n }
        return "Écran \(index + 1)"
    }
}

public struct VcpValue: Equatable, Sendable {
    /// Valeur courante brute (non masquée).
    public var current: UInt32
    public var maximum: UInt32
    /// 0 = momentané, 1 = paramètre.
    public var codeType: UInt32

    public init(current: UInt32, maximum: UInt32, codeType: UInt32) {
        self.current = current
        self.maximum = maximum
        self.codeType = codeType
    }
}

public enum DdcError: Error, Equatable, CustomStringConvertible {
    /// L'écran ne répond pas (aucun octet, erreur I2C).
    case noResponse(String)
    /// Réponse illisible : mauvaise somme de contrôle, mauvais code, fragment décalé.
    case invalidReply(String)
    /// L'écran répond que le code VCP n'est pas pris en charge.
    case unsupported(UInt8)
    /// File arrêtée avant l'exécution de la commande.
    case cancelled

    public var description: String {
        switch self {
        case .noResponse(let detail): return "pas de réponse DDC (\(detail))"
        case .invalidReply(let detail): return "réponse DDC invalide (\(detail))"
        case .unsupported(let code): return String(format: "code VCP 0x%02X non pris en charge", code)
        case .cancelled: return "commande abandonnée"
        }
    }
}
