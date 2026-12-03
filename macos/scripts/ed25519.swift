// Signatures EdDSA (Ed25519) des mises à jour Sparkle, avec CryptoKit.
//   swift ed25519.swift pubkey            clé publique (base64) de la clé privée lue dans SPARKLE_PRIVATE_KEY
//   swift ed25519.swift sign <fichier>    signature (base64) du fichier
// La clé privée est la graine de 32 octets en base64 (`openssl rand -base64 32`), gardée en secret GitHub.
import CryptoKit
import Foundation

func fail(_ message: String) -> Never {
    FileHandle.standardError.write(Data((message + "\n").utf8))
    exit(1)
}

guard let encoded = ProcessInfo.processInfo.environment["SPARKLE_PRIVATE_KEY"]?.trimmingCharacters(in: .whitespacesAndNewlines),
      let seed = Data(base64Encoded: encoded), seed.count == 32 else {
    fail("SPARKLE_PRIVATE_KEY absente ou invalide (32 octets en base64 attendus)")
}
let key: Curve25519.Signing.PrivateKey
do {
    key = try Curve25519.Signing.PrivateKey(rawRepresentation: seed)
} catch {
    fail("Clé privée illisible : \(error)")
}

let args = CommandLine.arguments.dropFirst()
switch args.first {
case "pubkey":
    print(key.publicKey.rawRepresentation.base64EncodedString())
case "sign":
    guard args.count == 2, let data = FileManager.default.contents(atPath: args[args.startIndex + 1]) else {
        fail("Utilisation : swift ed25519.swift sign <fichier>")
    }
    do {
        print(try key.signature(for: data).base64EncodedString())
    } catch {
        fail("Signature impossible : \(error)")
    }
default:
    fail("Utilisation : swift ed25519.swift pubkey | sign <fichier>")
}
