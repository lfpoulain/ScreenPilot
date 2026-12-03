import Foundation
import ScreenPilotCore

// Point d'entrée du CLI. Si l'app tourne, la commande lui est transmise (ses files DDC, son retour automatique,
// son OSD) ; sinon le CLI pilote les écrans lui-même. Aide et écrans simulés restent toujours locaux.
let arguments = Array(CommandLine.arguments.dropFirst())
let local = arguments.isEmpty || arguments.contains { ["--fake-monitors", "-h", "--help", "help", "--version"].contains($0) }

if !local, let response = CliRelay.send(arguments) {
    FileHandle.standardOutput.write(Data(response.stdout.utf8))
    FileHandle.standardError.write(Data(response.stderr.utf8))
    exit(response.exitCode)
}

let code = await CliRunner.run(arguments) { fake -> DdcBackend in
    if fake { return FakeDdcBackend.makeDefault() }
    #if canImport(IOKit)
    return AVServiceBackend()
    #else
    return FakeDdcBackend(monitors: [])
    #endif
}
exit(code)
