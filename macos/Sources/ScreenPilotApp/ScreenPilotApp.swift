import AppKit
import ScreenPilotCore
import SwiftUI

/// App de barre des menus : une icône, un panneau façon Centre de contrôle.
@main
struct ScreenPilotApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var delegate
    @StateObject private var model = AppModel.make()

    var body: some Scene {
        MenuBarExtra {
            PanelView()
                .environmentObject(model)
        } label: {
            Image(systemName: "sun.max")
                .accessibilityLabel("ScreenPilot")
        }
        .menuBarExtraStyle(.window)
    }
}

final class AppDelegate: NSObject, NSApplicationDelegate {
    func applicationWillFinishLaunching(_ notification: Notification) {
        // Lancé hors paquet (swift run) : pas d'icône dans le Dock, comme avec LSUIElement.
        NSApp.setActivationPolicy(.accessory)
    }
}
