import Foundation

/// Trames DDC/CI échangées avec l'écran (adresse I2C 0x37, hôte 0x51), sans dépendance au matériel.
/// L'adresse 0x51 est passée à part à `IOAVServiceWriteI2C` : les trames commencent à l'octet de longueur.
public enum DdcPacket {
    public static let chipAddress: UInt32 = 0x37
    public static let hostAddress: UInt32 = 0x51

    /// Taille d'une réponse à Get VCP Feature : 0x6E, longueur, 02, résultat, code, type, max (2), valeur (2), somme.
    public static let vcpReplyLength = 11

    /// Taille maximale d'un fragment de capabilities : en-tête (5), 32 octets de données, somme.
    public static let capabilitiesReplyLength = 38

    /// Get VCP Feature. Somme sur 0x6E seul, comme MonitorControl sur Apple Silicon.
    public static func getVcpRequest(_ code: UInt8) -> [UInt8] {
        var packet: [UInt8] = [0x82, 0x01, code]
        packet.append(checksum(0x6E, packet))
        return packet
    }

    /// Set VCP Feature, valeur sur 16 bits.
    public static func setVcpRequest(_ code: UInt8, value: UInt16) -> [UInt8] {
        var packet: [UInt8] = [0x84, 0x03, code, UInt8(value >> 8), UInt8(value & 0xFF)]
        packet.append(checksum(0x6E ^ 0x51, packet))
        return packet
    }

    /// Capabilities Request à partir de `offset`.
    public static func capabilitiesRequest(offset: UInt16) -> [UInt8] {
        var packet: [UInt8] = [0x83, 0xF3, UInt8(offset >> 8), UInt8(offset & 0xFF)]
        packet.append(checksum(0x6E ^ 0x51, packet))
        return packet
    }

    /// Décode une réponse à Get VCP Feature ; une trame invalide lève `invalidReply` (à relire).
    public static func parseVcpReply(_ reply: [UInt8], code: UInt8) throws -> VcpValue {
        guard reply.count >= vcpReplyLength else { throw DdcError.invalidReply("réponse trop courte (\(reply.count) octets)") }
        let r = Array(reply.prefix(vcpReplyLength))
        guard checksum(0x50, Array(r[0..<10])) == r[10] else { throw DdcError.invalidReply("somme de contrôle invalide") }
        guard r[2] == 0x02 else { throw DdcError.invalidReply(String(format: "opcode 0x%02X inattendu", r[2])) }
        guard r[4] == code else { throw DdcError.invalidReply(String(format: "réponse pour le code 0x%02X", r[4])) }
        guard r[3] == 0x00 else { throw DdcError.unsupported(code) }
        let maximum = UInt32(r[6]) << 8 | UInt32(r[7])
        let current = UInt32(r[8]) << 8 | UInt32(r[9])
        return VcpValue(current: current, maximum: maximum, codeType: UInt32(r[5]))
    }

    /// Décode un fragment de capabilities : ses données, vides à la fin de la chaîne.
    public static func parseCapabilitiesReply(_ reply: [UInt8], offset: UInt16) throws -> [UInt8] {
        guard reply.count >= 6 else { throw DdcError.invalidReply("fragment trop court") }
        let length = Int(reply[1] & 0x7F)
        guard length >= 3, reply[1] & 0x80 != 0, 2 + length + 1 <= reply.count else {
            throw DdcError.invalidReply("longueur de fragment invalide (\(length))")
        }
        guard reply[2] == 0xE3 else { throw DdcError.invalidReply(String(format: "opcode 0x%02X inattendu", reply[2])) }
        let frame = Array(reply[0..<(2 + length)])
        guard checksum(0x50, frame) == reply[2 + length] else { throw DdcError.invalidReply("somme de contrôle invalide") }
        let replyOffset = UInt16(reply[3]) << 8 | UInt16(reply[4])
        guard replyOffset == offset else { throw DdcError.invalidReply("fragment \(replyOffset) au lieu de \(offset)") }
        return Array(reply[5..<(2 + length)])
    }

    static func checksum(_ seed: UInt8, _ bytes: [UInt8]) -> UInt8 {
        bytes.reduce(seed, ^)
    }
}
