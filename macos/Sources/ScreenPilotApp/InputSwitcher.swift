import AppKit
import ScreenPilotCore

/// Changements de source et profils vus de l'app : OSD, retour automatique (option par écran),
/// retour d'un écran détaché, sélecteur de profils.
@MainActor
final class InputSwitcher {
    private let registry: MonitorRegistry
    private let config: ConfigStore
    private let profiles: ProfileService
    private let osd: OsdController
    private let log: Log
    /// Appelé quand l'état des écrans a changé (cartes du panneau à relire).
    var onChange: (() -> Void)?

    private struct PendingRevert {
        let key: MonitorKey
        let name: String
        var previous: UInt8
        var previousLabel: String
        let newLabel: String
        let screen: NSScreen?
    }

    private var pending: [PendingRevert] = []
    private let prompt = RevertPrompt()
    private var deadline = Date.distantPast
    private var window: TimeInterval = 1
    private var timer: Timer?
    private let picker = ProfilePicker()
    private var lastProfile: String?

    init(registry: MonitorRegistry, config: ConfigStore, profiles: ProfileService, osd: OsdController, log: Log) {
        self.registry = registry
        self.config = config
        self.profiles = profiles
        self.osd = osd
        self.log = log
    }

    /// - Returns: vrai si l'écran a accepté la commande.
    @discardableResult
    func switchInput(_ entry: MonitorEntry, to input: UInt8, showOsd: Bool = true) async -> Bool {
        let config = config.current
        let name = DisplayNames.monitorName(config, key: entry.key, edidName: entry.edidName)
        let label = DisplayNames.inputLabel(config, key: entry.key, code: input)
        let screen = ScreenLocator.screen(for: entry)
        let wasDetached = entry.isDetached

        var previous = entry.state.input
        if previous == nil && !wasDetached { previous = try? await registry.readInput(entry) }

        do {
            try await registry.setInput(entry, code: input)
        } catch {
            log.info("Source \(label) non appliquée sur \(name) : \(error)")
            if wasDetached { registry.noteReturnResult(entry, succeeded: false) }
            if showOsd {
                osd.showMessage(symbol: "exclamationmark.triangle", title: name,
                                detail: wasDetached ? "Retour impossible depuis ce Mac : l'écran n'écoute plus sur l'entrée qu'il a quittée."
                                                    : "Pas de réponse de l'écran.")
            }
            onChange?()
            return false
        }

        if wasDetached {
            registry.noteReturnResult(entry, succeeded: true)
        } else {
            registry.noteInputSwitch(entry, previous: previous)
        }
        // L'écran qui change de source va disparaître : le message s'affiche ailleurs.
        if showOsd { osd.showMessage(symbol: "display", title: name, detail: "Source : \(label)", on: otherScreen(than: screen)) }

        if let seconds = config.monitor(entry.key)?.autoRevertSeconds, seconds > 0, let previous, previous != input, !wasDetached {
            addRevert(PendingRevert(key: entry.key, name: name, previous: previous,
                                    previousLabel: DisplayNames.inputLabel(config, key: entry.key, code: previous),
                                    newLabel: label, screen: screen), seconds: seconds)
        }
        onChange?()
        return true
    }

    @discardableResult
    func applyProfile(_ name: String) async -> ProfileResult {
        let result = await profiles.apply(name) { [weak self] entry, input in
            guard let self else { return }
            let ok = await self.switchInput(entry, to: input, showOsd: false)
            if !ok { throw DdcError.noResponse("source") }
        }
        if result.found { lastProfile = result.profile }
        if !result.found {
            osd.showMessage(symbol: "exclamationmark.triangle", title: "Profil « \(name) » introuvable")
        } else if result.allApplied {
            osd.showMessage(symbol: "square.stack.3d.up", title: "Profil « \(result.profile) »", detail: "Appliqué")
        } else {
            let failed = result.steps.filter { !$0.applied }.map { "\($0.monitorName) \($0.detail)" }.joined(separator: " · ")
            osd.showMessage(symbol: "square.stack.3d.up", title: "Profil « \(result.profile) »",
                            detail: "\(result.appliedCount)/\(result.steps.count) écran(s) : \(failed)")
        }
        onChange?()
        return result
    }

    /// Raccourci du sélecteur : ouvre la liste (le profil suivant du dernier appliqué est présélectionné) ;
    /// déjà ouverte, passe au profil suivant.
    func showProfilePicker() {
        if picker.isOpen {
            picker.selectNext()
            return
        }
        let names = config.current.profiles.keys.sorted { $0.localizedCaseInsensitiveCompare($1) == .orderedAscending }
        guard !names.isEmpty else {
            osd.showMessage(symbol: "square.stack.3d.up", title: "Aucun profil", detail: "Créez-en dans Réglages > Profils.")
            return
        }
        let items = names.enumerated().map { ProfilePickerItem(number: $0.offset + 1, name: $0.element, summary: profiles.summary($0.element)) }
        let last = lastProfile.flatMap { last in names.firstIndex { $0.caseInsensitiveCompare(last) == .orderedSame } } ?? -1
        picker.show(items: items, selected: (last + 1) % names.count) { [weak self] name in
            Task { await self?.applyProfile(name) }
        }
    }

    // MARK: - Retour automatique

    private func addRevert(_ revert: PendingRevert, seconds: Int) {
        var revert = revert
        // Une bascule de plus sur un écran déjà en attente : on garde sa source d'origine.
        if let index = pending.firstIndex(where: { $0.key == revert.key }) {
            revert.previous = pending[index].previous
            revert.previousLabel = pending[index].previousLabel
            pending[index] = revert
        } else {
            pending.append(revert)
        }
        let newDeadline = Date().addingTimeInterval(TimeInterval(seconds))
        if newDeadline > deadline {
            deadline = newDeadline
            window = TimeInterval(seconds)
        }
        prompt.show(on: otherScreen(than: revert.screen), keep: { [weak self] in self?.keep() },
                    revert: { [weak self] in Task { await self?.revertNow() } })
        updatePrompt()
        if timer == nil {
            timer = Timer.scheduledTimer(withTimeInterval: 0.1, repeats: true) { [weak self] _ in
                MainActor.assumeIsolated { self?.tick() }
            }
        }
        log.info("Retour automatique de \(revert.name) vers \(revert.previousLabel) dans \(seconds) s sans confirmation")
    }

    private func tick() {
        if Date() >= deadline { Task { await revertNow() } } else { updatePrompt() }
    }

    private func updatePrompt() {
        let left = deadline.timeIntervalSinceNow
        prompt.model.lines = pending.map { "\($0.name) : \($0.newLabel) (était \($0.previousLabel))" }
        prompt.model.secondsLeft = Int(max(0, left).rounded(.up))
        prompt.model.remaining = left / max(1, window)
    }

    private func keep() {
        log.info("Source gardée pour \(pending.map(\.name).joined(separator: ", "))")
        closePrompt()
    }

    private func revertNow() async {
        let reverts = pending
        closePrompt()
        for revert in reverts {
            guard let entry = registry.entry(for: revert.key) else {
                osd.showMessage(symbol: "exclamationmark.triangle", title: revert.name, detail: "Retour impossible : écran introuvable.")
                continue
            }
            log.info("Retour automatique de \(revert.name) vers \(revert.previousLabel)")
            do {
                try await registry.setInput(entry, code: revert.previous)
                osd.showMessage(symbol: "arrow.uturn.backward", title: revert.name, detail: "Retour sur \(revert.previousLabel)")
            } catch {
                osd.showMessage(symbol: "exclamationmark.triangle", title: revert.name,
                                detail: "Retour impossible depuis ce Mac : l'écran n'écoute plus sur l'entrée qu'il a quittée.")
            }
        }
        onChange?()
    }

    private func closePrompt() {
        timer?.invalidate()
        timer = nil
        pending.removeAll()
        deadline = .distantPast
        prompt.close()
    }

    /// Écran resté visible : le principal s'il n'est pas celui qui bascule, sinon un autre.
    private func otherScreen(than switched: NSScreen?) -> NSScreen? {
        guard let switched else { return NSScreen.main }
        return NSScreen.screens.first { $0 != switched } ?? NSScreen.main
    }
}
