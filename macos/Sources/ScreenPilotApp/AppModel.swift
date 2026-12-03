import AppKit
import ScreenPilotCore
import SwiftUI

/// État du panneau : cartes des écrans, slider « tous les écrans », détection et relecture.
@MainActor
final class AppModel: ObservableObject {
    @Published private(set) var cards: [MonitorCardModel] = []
    @Published private(set) var isBusy = false
    /// Position du slider commun, en pourcentage.
    @Published private(set) var allBrightness: Double = 50
    @Published var proportional: Bool {
        didSet {
            guard proportional != oldValue else { return }
            resetLink()
            if let error = config.update({ $0.flyout.proportional = proportional }) {
                log.info("Config non enregistrée : \(error)")
            }
        }
    }

    let registry: MonitorRegistry
    let config: ConfigStore
    let log: Log
    let isFake: Bool

    private let link = ProportionalLink<MonitorKey>()
    /// Dernières cibles du slider commun : un écart ensuite vient d'ailleurs (molette, raccourci, autre app).
    private var allTargets: [MonitorKey: Double] = [:]
    private var lastAllChange = Date.distantPast
    private var refreshing = false
    private var refreshAgain = false
    private var watcher: DisplayWatcher?

    init(registry: MonitorRegistry, config: ConfigStore, log: Log, isFake: Bool) {
        self.registry = registry
        self.config = config
        self.log = log
        self.isFake = isFake
        proportional = config.current.flyout.proportional
    }

    /// Écrans réels, ou simulés avec `--fake-monitors`.
    static func make() -> AppModel {
        let isFake = CommandLine.arguments.contains("--fake-monitors")
        let log = Log.shared
        log.attachFile()
        let backend: DdcBackend = isFake ? FakeDdcBackend.makeDefault() : AVServiceBackend(log: log)
        let registry = MonitorRegistry(backend: backend, cache: isFake ? nil : CapabilitiesCache(), log: log)
        let config = ConfigStore()
        if let problem = config.loadError { log.info(problem) }

        let model = AppModel(registry: registry, config: config, log: log, isFake: isFake)
        model.watcher = DisplayWatcher { [weak model] in
            Task { await model?.refresh() }
        }
        Task { await model.refresh() }
        return model
    }

    var showAllSlider: Bool { cards.filter(\.isControllable).count > 1 }

    // MARK: - Écrans

    /// Ré-énumère, reconstruit les cartes, détecte le DDC et lit l'état de chaque écran.
    func refresh() async {
        if refreshing {
            refreshAgain = true
            return
        }
        refreshing = true
        isBusy = true
        defer {
            refreshing = false
            isBusy = false
        }
        repeat {
            refreshAgain = false
            config.reload()
            registry.refresh()
            cards = registry.monitors.map { MonitorCardModel(entry: $0, model: self) }
            resetLink()
            await detectAndRead(cards)
        } while refreshAgain
    }

    /// Ouverture du panneau : relecture rapide, sans ré-énumérer.
    func panelOpened() async {
        guard !refreshing else { return }
        config.reload()
        await detectAndRead(cards)
    }

    private func detectAndRead(_ targets: [MonitorCardModel]) async {
        let registry = registry
        await withTaskGroup(of: Void.self) { group in
            for card in targets {
                let entry = card.entry
                group.addTask {
                    if await registry.ensureDetected(entry) == .ok {
                        _ = try? await registry.readState(entry)
                    }
                }
            }
        }
        for card in targets { card.reload() }
        noteExternalChanges()
        updateAllFromCards()
    }

    func openConfigFolder() {
        let url = config.url
        let fm = FileManager.default
        if fm.fileExists(atPath: url.path) {
            NSWorkspace.shared.activateFileViewerSelecting([url])
        } else {
            try? fm.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            NSWorkspace.shared.open(url.deletingLastPathComponent())
        }
    }

    // MARK: - Tous les écrans

    func setAllBrightness(_ percent: Double) {
        allBrightness = percent.rounded()
        lastAllChange = Date()
        let controllable = cards.filter(\.isControllable)
        guard !controllable.isEmpty else { return }

        let targets: [MonitorKey: Double]
        if proportional {
            targets = link.targets(current: Dictionary(uniqueKeysWithValues: controllable.map { ($0.id, $0.brightness) }), percent: allBrightness)
        } else {
            targets = Dictionary(uniqueKeysWithValues: controllable.map { ($0.id, allBrightness) })
        }
        for card in controllable {
            guard let target = targets[card.id] else { continue }
            card.applyBrightness(target)
            allTargets[card.id] = card.brightness
        }
    }

    /// Un écran réglé par sa propre carte : nouvelles proportions au prochain geste.
    func cardChangedByUser() {
        resetLink()
        updateAllFromCards()
    }

    private func resetLink() {
        link.reset()
        allTargets.removeAll()
    }

    /// Luminosité changée hors du slider commun depuis le dernier geste : proportions reprises.
    private func noteExternalChanges() {
        guard link.isActive, Date().timeIntervalSince(lastAllChange) > 2 else { return }
        for card in cards where card.isControllable {
            if let target = allTargets[card.id], abs(card.brightness - target) <= 1.5 { continue }
            resetLink()
            return
        }
    }

    /// Le slider commun affiche la moyenne des écrans, sauf pendant le geste et tant que des proportions sont
    /// mémorisées (près de 0 ou 100 %, la moyenne ne correspond plus à sa position).
    private func updateAllFromCards() {
        if Date().timeIntervalSince(lastAllChange) < 1 { return }
        if proportional && link.isActive { return }
        let controllable = cards.filter(\.isControllable)
        guard !controllable.isEmpty else { return }
        allBrightness = (controllable.map(\.brightness).reduce(0, +) / Double(controllable.count)).rounded()
    }
}

/// Une carte d'écran : nom, luminosité, sources.
@MainActor
final class MonitorCardModel: ObservableObject, Identifiable {
    let entry: MonitorEntry
    private weak var model: AppModel?

    @Published private(set) var name = ""
    /// Nom EDID quand l'écran a été renommé.
    @Published private(set) var subtitle: String?
    @Published private(set) var status: MonitorStatus = .unknown
    /// Pourcentage du maximum annoncé.
    @Published private(set) var brightness: Double = 0
    @Published private(set) var inputs: [InputView] = []
    @Published private(set) var activeInput: UInt8?
    @Published private(set) var switchingTo: UInt8?
    @Published private(set) var error: String?

    nonisolated var id: MonitorKey { entry.key }

    init(entry: MonitorEntry, model: AppModel) {
        self.entry = entry
        self.model = model
        reload()
    }

    var isControllable: Bool { status == .ok }

    /// Reprend l'état connu de l'écran et les noms de la config.
    func reload() {
        guard let model else { return }
        let config = model.config.current
        let state = entry.state
        name = DisplayNames.monitorName(config, key: entry.key, edidName: entry.edidName)
        subtitle = name == entry.edidName ? nil : entry.edidName
        status = state.status
        if let value = state.brightness {
            brightness = Double(value) * 100 / Double(max(1, state.brightnessMax ?? 100))
        }
        inputs = DisplayNames.inputs(config, key: entry.key, announced: entry.capabilities?.inputSources ?? [], includeHidden: false)
        activeInput = state.input
    }

    /// Slider de la carte.
    func userSetBrightness(_ percent: Double) {
        applyBrightness(percent)
        model?.cardChangedByUser()
    }

    /// Valeur affichée tout de suite, écriture fusionnée par la file de l'écran.
    func applyBrightness(_ percent: Double) {
        guard let model, isControllable else { return }
        let state = model.registry.setBrightnessLive(entry, percent: percent)
        brightness = Double(state.brightness ?? 0) * 100 / Double(max(1, state.brightnessMax ?? 100))
        error = nil
    }

    func select(_ code: UInt8) async {
        guard let model, isControllable, switchingTo == nil, code != activeInput else { return }
        switchingTo = code
        error = nil
        defer { switchingTo = nil }
        do {
            try await model.registry.setInput(entry, code: code)
            activeInput = code
        } catch {
            self.error = "Source non changée : \(error)"
            model.log.info("Source de \(entry.edidName) non changée : \(error)")
        }
    }
}

/// Écrans branchés, débranchés ou réorganisés : un rappel 1,5 s après le dernier changement.
final class DisplayWatcher {
    private let onChange: () -> Void
    private var pending: DispatchWorkItem?

    init(onChange: @escaping () -> Void) {
        self.onChange = onChange
        CGDisplayRegisterReconfigurationCallback(Self.callback, Unmanaged.passUnretained(self).toOpaque())
    }

    deinit {
        CGDisplayRemoveReconfigurationCallback(Self.callback, Unmanaged.passUnretained(self).toOpaque())
    }

    private func schedule() {
        pending?.cancel()
        let work = DispatchWorkItem { [weak self] in self?.onChange() }
        pending = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.5, execute: work)
    }

    private static let callback: CGDisplayReconfigurationCallBack = { _, flags, userInfo in
        guard let userInfo, !flags.contains(.beginConfigurationFlag) else { return }
        let watcher = Unmanaged<DisplayWatcher>.fromOpaque(userInfo).takeUnretainedValue()
        DispatchQueue.main.async { watcher.schedule() }
    }
}
