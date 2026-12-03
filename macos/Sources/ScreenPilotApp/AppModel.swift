import AppKit
import ScreenPilotCore
import SwiftUI

/// État de l'app : écrans, panneau, raccourcis, molette, profils, relais du CLI.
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
            updateConfig { $0.flyout.proportional = proportional }
        }
    }
    @Published private(set) var profileNames: [String] = []
    @Published private(set) var hotkeyStatuses: [String: HotkeyStatus] = [:]
    @Published private(set) var wheelActive = false
    /// Version de la config, pour rafraîchir les vues qui la lisent.
    @Published private(set) var configRevision = 0

    let registry: MonitorRegistry
    let config: ConfigStore
    let log: Log
    let isFake: Bool
    let brightness: BrightnessController
    let profiles: ProfileService
    let osd = OsdController()
    let switcher: InputSwitcher
    let hotkeys: HotkeyManager
    let wheel: WheelMonitor
    let updater = UpdaterController()
    private lazy var settingsWindow = SettingsWindowController(model: self, updater: updater)

    private let link = ProportionalLink<MonitorKey>()
    /// Dernières cibles du slider commun : un écart ensuite vient d'ailleurs (molette, raccourci, autre app).
    private var allTargets: [MonitorKey: Double] = [:]
    private var lastAllChange = Date.distantPast
    private var refreshing = false
    private var refreshAgain = false
    private var watcher: DisplayWatcher?
    private var relay: CliRelayServer?

    init(registry: MonitorRegistry, config: ConfigStore, log: Log, isFake: Bool) {
        self.registry = registry
        self.config = config
        self.log = log
        self.isFake = isFake
        proportional = config.current.flyout.proportional
        brightness = BrightnessController(registry: registry, config: { config.current }, log: log)
        profiles = ProfileService(registry: registry, config: { config.current }, log: log)
        switcher = InputSwitcher(registry: registry, config: config, profiles: profiles, osd: osd, log: log)
        hotkeys = HotkeyManager(log: log)
        wheel = WheelMonitor(log: log)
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
        model.start()
        return model
    }

    private func start() {
        watcher = DisplayWatcher { [weak self] in
            Task { await self?.refresh() }
        }
        switcher.onChange = { [weak self] in self?.reloadCards() }
        hotkeys.onAction = { [weak self] action in self?.handle(action) }
        wheel.onNotch = { [weak self] sign in self?.wheelNotch(sign) }
        applySettings()
        startRelay()
        NotificationCenter.default.addObserver(forName: NSApplication.willTerminateNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.stopRelay() }
        }
        Task { await refresh() }
    }

    var showAllSlider: Bool { cards.filter(\.isControllable).count > 1 }

    // MARK: - Config

    /// Modifie la config, l'enregistre, et applique ce qui en dépend (raccourcis, molette, noms).
    func updateConfig(_ change: (inout AppConfig) -> Void) {
        if let error = config.update(change) { log.info("Config non enregistrée : \(error)") }
        applySettings()
        reloadCards()
    }

    /// Relit la config sur le disque (modifiée à la main ou par une autre version).
    func reloadConfigFromDisk() {
        config.reload()
        applySettings()
        reloadCards()
    }

    private func applySettings() {
        let current = config.current
        hotkeys.apply(current.hotkeys)
        hotkeyStatuses = hotkeys.statuses
        wheel.configure(enabled: current.brightness.wheel.enabled, modifiers: current.brightness.wheel.modifiers)
        wheelActive = wheel.isRunning
        profileNames = current.profiles.keys.sorted { $0.localizedCaseInsensitiveCompare($1) == .orderedAscending }
        if proportional != current.flyout.proportional { proportional = current.flyout.proportional }
        configRevision += 1
    }

    /// État de la molette relu (l'autorisation d'accessibilité a pu être donnée entre-temps).
    func refreshWheelStatus() {
        let current = config.current.brightness.wheel
        if current.enabled && !wheel.isRunning { wheel.configure(enabled: true, modifiers: current.modifiers) }
        wheelActive = wheel.isRunning
    }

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
            registry.refresh()
            cards = registry.monitors.map { MonitorCardModel(entry: $0, model: self) }
            resetLink()
            await detectAndRead(cards)
        } while refreshAgain
    }

    /// Ouverture du panneau : relecture rapide, sans ré-énumérer.
    func panelOpened() async {
        guard !refreshing else { return }
        await detectAndRead(cards)
    }

    func reloadCards() {
        for card in cards { card.reload() }
        updateAllFromCards()
    }

    private func detectAndRead(_ targets: [MonitorCardModel]) async {
        let registry = registry
        await withTaskGroup(of: Void.self) { group in
            for card in targets where !card.entry.isDetached {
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

    func openSettings(_ page: SettingsPage = .monitors) {
        settingsWindow.show(page: page)
    }

    func openConfigFolder() {
        reveal(config.url)
    }

    func openLogsFolder() {
        reveal(Log.defaultFileURL)
    }

    private func reveal(_ url: URL) {
        let fm = FileManager.default
        if fm.fileExists(atPath: url.path) {
            NSWorkspace.shared.activateFileViewerSelecting([url])
        } else {
            try? fm.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            NSWorkspace.shared.open(url.deletingLastPathComponent())
        }
    }

    // MARK: - Raccourcis et molette

    func handle(_ action: HotkeyAction) {
        Task {
            switch action {
            case let .brightness(monitor, sign, step):
                await adjustBrightness(targets: brightnessTargets(monitor), sign: sign, step: step)
            case let .input(monitor, inputText):
                guard case .success(let entry) = registry.resolve(monitor, config: config.current) else {
                    osd.showMessage(symbol: "exclamationmark.triangle", title: "Écran « \(monitor) » introuvable")
                    return
                }
                guard let code = DisplayNames.resolveInput(config.current, key: entry.key, text: inputText) else {
                    osd.showMessage(symbol: "exclamationmark.triangle", title: "Source « \(inputText) » inconnue")
                    return
                }
                await switcher.switchInput(entry, to: code)
            case .profile(let name):
                await switcher.applyProfile(name)
            case .profilePicker:
                switcher.showProfilePicker()
            }
        }
    }

    private func wheelNotch(_ sign: Int) {
        let fine = NSEvent.modifierFlags.contains(.shift)
        Task { await adjustBrightness(targets: brightnessTargets(nil), sign: sign, step: fine ? .fine : .normal) }
    }

    private func adjustBrightness(targets: [MonitorEntry], sign: Int, step: StepKind) async {
        guard !targets.isEmpty else {
            osd.showMessage(symbol: "display", title: "Aucun écran pilotable", detail: "Branchez un écran externe compatible DDC/CI.")
            return
        }
        let feedback = await brightness.adjust(targets, sign: sign, step: step)
        guard let first = feedback.first else { return }
        let screen = targets.count == 1 ? ScreenLocator.screen(for: targets[0]) : nil
        osd.showBrightness(first, count: feedback.count, on: screen)
        reloadCards()
    }

    /// Écrans visés : celui de la commande, sinon la cible des réglages (sous le curseur, fenêtre active, tous, un écran).
    /// Curseur ou fenêtre sur un écran sans DDC (écran intégré) : tous les écrans pilotables.
    func brightnessTargets(_ monitor: String?) -> [MonitorEntry] {
        let config = config.current
        let connected = registry.monitors.filter { !$0.isDetached && $0.state.status != .noDdc }
        if let monitor {
            if case .success(let entry) = registry.resolve(monitor, config: config) { return [entry] }
            return []
        }
        switch config.brightness.target {
        case "all":
            return connected
        case "focused":
            return ScreenLocator.entry(on: NSScreen.main, among: connected).map { [$0] } ?? connected
        case "underCursor", "":
            return ScreenLocator.entry(on: ScreenLocator.screenUnderCursor, among: connected).map { [$0] } ?? connected
        default:
            if case .success(let entry) = registry.resolve(config.brightness.target, config: config) { return [entry] }
            return ScreenLocator.entry(on: ScreenLocator.screenUnderCursor, among: connected).map { [$0] } ?? connected
        }
    }

    // MARK: - Relais du CLI

    private func startRelay() {
        guard !isFake else { return }
        let server = CliRelayServer(log: log) { [weak self] args in
            guard let self else { return CliRelay.Response(stdout: "", stderr: "ScreenPilot se ferme.\n", exitCode: 2) }
            return await self.runCli(args)
        }
        do {
            try server.start()
            relay = server
        } catch {
            log.info("Relais CLI indisponible : \(error)")
        }
    }

    func stopRelay() {
        relay?.stop()
        relay = nil
    }

    private final class Capture: @unchecked Sendable {
        var out = ""
        var err = ""
    }

    private func runCli(_ args: [String]) async -> CliRelay.Response {
        let capture = Capture()
        let output = CliOutput(out: { capture.out += $0 }, err: { capture.err += $0 })
        let environment = CliEnvironment(
            registry: registry,
            config: config.current,
            switchInput: { [weak self] entry, code in
                guard let self else { return }
                if !(await self.switcher.switchInput(entry, to: code)) { throw DdcError.noResponse("source") }
            },
            applyProfile: { [weak self] name in
                guard let self else { return ProfileResult(profile: name, found: false, steps: []) }
                return await self.switcher.applyProfile(name)
            })
        let code = await CliRunner.run(args, output: output) { _ in environment }
        reloadCards()
        return CliRelay.Response(stdout: capture.out, stderr: capture.err, exitCode: code)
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

/// Une carte d'écran : nom, luminosité, sources, retour d'un écran détaché.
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
    @Published private(set) var returnLabel: String?
    @Published private(set) var returnFailed = false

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
        returnLabel = entry.returnInput.map { DisplayNames.inputLabel(config, key: entry.key, code: $0) }
        returnFailed = entry.returnFailed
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
    }

    func select(_ code: UInt8) async {
        guard let model, isControllable, switchingTo == nil, code != activeInput else { return }
        switchingTo = code
        defer { switchingTo = nil }
        await model.switcher.switchInput(entry, to: code)
        reload()
    }

    /// Ramène un écran détaché sur la source de ce Mac.
    func bringBack() async {
        guard let model, let input = entry.returnInput, switchingTo == nil else { return }
        switchingTo = input
        defer { switchingTo = nil }
        await model.switcher.switchInput(entry, to: input)
        reload()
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
