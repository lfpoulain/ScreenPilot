import Foundation

/// Identifiant stable d'un écran : fabricant + code produit + numéro de série (EDID).
/// Forme texte `AUS-2760-M1LMQS123456`, la même que sous Windows : une config se lit des deux côtés.
public struct MonitorKey: Hashable, Sendable, CustomStringConvertible {
    public let manufacturer: String
    public let productCode: String
    public let serial: String

    public init(manufacturer: String, productCode: String, serial: String) {
        self.manufacturer = manufacturer
        self.productCode = productCode
        self.serial = serial
    }

    public var description: String { "\(manufacturer)-\(productCode)-\(serial)" }

    /// Clé tirée de l'EDID. Sans numéro de série (vide ou « 0 »), on prend le rang de l'écran : `PORT<n>`.
    public static func from(edid: EdidInfo?, index: Int) -> MonitorKey {
        var serial = clean(edid?.serial ?? "")
        if serial.isEmpty || serial.allSatisfy({ $0 == "0" }) { serial = "PORT\(index)" }
        let manufacturer = clean(edid?.manufacturer ?? "").uppercased()
        let product = clean(edid?.productCode ?? "").uppercased()
        return MonitorKey(
            manufacturer: manufacturer.isEmpty ? "UNK" : manufacturer,
            productCode: product.isEmpty ? "0000" : product,
            serial: serial)
    }

    public static func parse(_ text: String?) -> MonitorKey? {
        guard let t = text?.trimmingCharacters(in: .whitespaces), !t.isEmpty else { return nil }
        let parts = t.split(separator: "-", maxSplits: 2, omittingEmptySubsequences: false).map(String.init)
        guard parts.count == 3, parts.allSatisfy({ !$0.isEmpty }) else { return nil }
        return MonitorKey(manufacturer: parts[0], productCode: parts[1], serial: parts[2])
    }

    /// Garde lettres, chiffres, « _ » et « . » ; le reste devient « _ » (le « - » est le séparateur).
    static func clean(_ s: String) -> String {
        String(s.trimmingCharacters(in: .whitespacesAndNewlines).map { c -> Character in
            (c.isASCII && (c.isLetter || c.isNumber)) || c == "_" || c == "." ? c : "_"
        })
    }
}
