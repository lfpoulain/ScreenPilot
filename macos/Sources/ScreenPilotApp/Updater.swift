import Foundation
#if canImport(Sparkle)
import Sparkle
#endif

/// Mises à jour automatiques (Sparkle) depuis les releases GitHub. Inactives hors de l'app publiée :
/// sans clé publique dans l'Info.plist (build de développement), rien n'est vérifié.
@MainActor
final class UpdaterController {
    #if canImport(Sparkle)
    private let controller: SPUStandardUpdaterController?
    #endif

    init() {
        #if canImport(Sparkle)
        let key = Bundle.main.object(forInfoDictionaryKey: "SUPublicEDKey") as? String ?? ""
        controller = key.isEmpty ? nil : SPUStandardUpdaterController(startingUpdater: true, updaterDelegate: nil, userDriverDelegate: nil)
        #endif
    }

    var isAvailable: Bool {
        #if canImport(Sparkle)
        return controller != nil
        #else
        return false
        #endif
    }

    var automaticallyChecks: Bool {
        get {
            #if canImport(Sparkle)
            return controller?.updater.automaticallyChecksForUpdates ?? false
            #else
            return false
            #endif
        }
        set {
            #if canImport(Sparkle)
            controller?.updater.automaticallyChecksForUpdates = newValue
            #endif
        }
    }

    func checkForUpdates() {
        #if canImport(Sparkle)
        controller?.checkForUpdates(nil)
        #endif
    }
}
