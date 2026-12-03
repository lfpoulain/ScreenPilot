import Foundation

public struct MonitorCapabilities: Equatable, Sendable {
    /// Chaîne brute telle que renvoyée par l'écran.
    public let raw: String
    public let model: String?
    public let type: String?
    public let mccsVersion: String?
    /// Codes VCP annoncés ; la liste contient les valeurs autorisées (vide si non précisé).
    public let vcp: [UInt8: [UInt8]]

    public func supports(_ code: UInt8) -> Bool { vcp[code] != nil }

    /// Sources annoncées dans `60(...)`, vide si l'écran ne les liste pas.
    public var inputSources: [UInt8] { vcp[VcpCodes.inputSource] ?? [] }
}

/// Parseur tolérant de la chaîne capabilities MCCS :
/// `(prot(monitor)type(lcd)model(PA27A)vcp(02 10 12 60(0F 10 11) ...)mccs_ver(2.2))`.
/// Accepte les codes collés (`60(0F1011)`), les chaînes tronquées et les parenthèses imbriquées.
public enum CapabilitiesParser {
    public static func parse(_ raw: String) -> MonitorCapabilities {
        let text = raw.trimmingCharacters(in: CharacterSet(charactersIn: "\0 \t\r\n"))
        let top = parseTopLevel(Array(text))
        let vcp = top["vcp"].map { parseVcp(Array($0)) } ?? [:]
        return MonitorCapabilities(
            raw: text,
            model: top["model"]?.trimmingCharacters(in: .whitespaces),
            type: top["type"]?.trimmingCharacters(in: .whitespaces),
            mccsVersion: top["mccs_ver"]?.trimmingCharacters(in: .whitespaces),
            vcp: vcp)
    }

    private static func parseTopLevel(_ text: [Character]) -> [String: String] {
        var body = text[...]
        if body.first == "(" {
            let end = findMatching(text, 0)
            body = end > 0 ? text[1..<end] : text[1...]
        }
        let chars = Array(body)

        var result: [String: String] = [:]
        var i = 0
        while i < chars.count {
            let nameStart = i
            while i < chars.count && chars[i] != "(" { i += 1 }
            if i >= chars.count { break }

            let name = String(chars[nameStart..<i]).trimmingCharacters(in: .whitespaces).lowercased()
            let close = findMatching(chars, i)
            let value = close < 0 ? String(chars[(i + 1)...]) : String(chars[(i + 1)..<close])

            // Certains écrans répètent une clé (vcp en deux morceaux) : on concatène.
            if let previous = result[name] { result[name] = previous + " " + value } else { result[name] = value }

            if close < 0 { break }
            i = close + 1
        }
        return result
    }

    private static func parseVcp(_ body: [Character]) -> [UInt8: [UInt8]] {
        var result: [UInt8: [UInt8]] = [:]
        var i = 0
        while i < body.count {
            if i + 1 < body.count, body[i].isHexDigit, body[i + 1].isHexDigit {
                let code = hexByte(body, i)
                i += 2

                var j = i
                while j < body.count && body[j].isWhitespace { j += 1 }

                var values: [UInt8] = []
                if j < body.count && body[j] == "(" {
                    let close = findMatching(body, j)
                    let inner = close < 0 ? Array(body[(j + 1)...]) : Array(body[(j + 1)..<close])
                    values = parseHexList(inner)
                    i = close < 0 ? body.count : close + 1
                }

                if let existing = result[code], !existing.isEmpty, values.isEmpty { continue }
                result[code] = values
            } else if body[i] == "(" {
                // Groupe orphelin : on le saute en entier.
                let close = findMatching(body, i)
                i = close < 0 ? body.count : close + 1
            } else {
                i += 1
            }
        }
        return result
    }

    /// Paires hexa au premier niveau ; les groupes imbriqués sont ignorés.
    private static func parseHexList(_ inner: [Character]) -> [UInt8] {
        var result: [UInt8] = []
        var depth = 0
        var i = 0
        while i < inner.count {
            let c = inner[i]
            if c == "(" { depth += 1; i += 1; continue }
            if c == ")" { depth = max(0, depth - 1); i += 1; continue }
            if depth == 0, i + 1 < inner.count, c.isHexDigit, inner[i + 1].isHexDigit {
                result.append(hexByte(inner, i))
                i += 2
                continue
            }
            i += 1
        }
        return result
    }

    private static func findMatching(_ s: [Character], _ openIndex: Int) -> Int {
        var depth = 0
        var i = openIndex
        while i < s.count {
            if s[i] == "(" { depth += 1 } else if s[i] == ")" {
                depth -= 1
                if depth == 0 { return i }
            }
            i += 1
        }
        return -1
    }

    private static func hexByte(_ s: [Character], _ index: Int) -> UInt8 {
        UInt8(String(s[index...index + 1]), radix: 16) ?? 0
    }
}
