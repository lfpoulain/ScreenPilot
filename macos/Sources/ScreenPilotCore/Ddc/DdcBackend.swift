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

    public init(manufacturer: String, productCode: String, serial: String, productName: String) {
        self.manufacturer = manufacturer
        self.productCode = productCode
        self.serial = serial
        self.productName = productName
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
