import Foundation
import ScreenPilotCore

// Point d'entrée du CLI : écrans réels (IOAVService) ou simulés (--fake-monitors).
let arguments = Array(CommandLine.arguments.dropFirst())
let code = await CliRunner.run(arguments) { fake -> DdcBackend in
    if fake { return FakeDdcBackend.makeDefault() }
    #if canImport(IOKit)
    return AVServiceBackend()
    #else
    return FakeDdcBackend(monitors: [])
    #endif
}
exit(code)
