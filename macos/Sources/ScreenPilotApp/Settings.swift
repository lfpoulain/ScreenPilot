import AppKit
import Carbon.HIToolbox
import ScreenPilotCore
import ServiceManagement
import SwiftUI

/// Fenêtre de réglages (AppKit + SwiftUI). Ouverte, l'app passe au premier plan avec une icône dans le Dock.
@MainActor
final class SettingsWindowController: NSObject, NSWindowDelegate {
    private var window: NSWindow?
    private let model: AppModel
    private let updater: UpdaterController?

    init(model: AppModel, updater: UpdaterController?) {
        self.model = model
        self.updater = updater
    }

    func show(page: SettingsPage = .monitors) {
        if window == nil {
            let root = SettingsView(initialPage: page, updater: updater).environmentObject(model)
            let window = NSWindow(contentViewController: NSHostingController(rootView: root))
            window.title = "Réglages – ScreenPilot"
            window.styleMask = [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView]
            window.setContentSize(NSSize(width: 820, height: 600))
            window.minSize = NSSize(width: 680, height: 440)
            window.isReleasedWhenClosed = false
            window.delegate = self
            window.center()
            self.window = window
        }
        NSApp.setActivationPolicy(.regular)
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
    }

    func windowWillClose(_ notification: Notification) {
        NSApp.setActivationPolicy(.accessory)
        window = nil
    }
}

enum SettingsPage: String, CaseIterable, Identifiable {
    case monitors, brightness, profiles, shortcuts, advanced, general
    var id: String { rawValue }

    var title: String {
        switch self {
        case .monitors: return "Écrans"
        case .brightness: return "Luminosité"
        case .profiles: return "Profils"
        case .shortcuts: return "Raccourcis"
        case .advanced: return "Avancé"
        case .general: return "Général"
        }
    }

    var symbol: String {
        switch self {
        case .monitors: return "display.2"
        case .brightness: return "sun.max"
        case .profiles: return "square.stack.3d.up"
        case .shortcuts: return "keyboard"
        case .advanced: return "wrench.and.screwdriver"
        case .general: return "gearshape"
        }
    }
}

struct SettingsView: View {
    @EnvironmentObject private var model: AppModel
    @State private var page: SettingsPage?
    let updater: UpdaterController?

    init(initialPage: SettingsPage, updater: UpdaterController?) {
        _page = State(initialValue: initialPage)
        self.updater = updater
    }

    var body: some View {
        NavigationSplitView {
            List(SettingsPage.allCases, selection: $page) { page in
                Label(page.title, systemImage: page.symbol).tag(page)
            }
            .navigationSplitViewColumnWidth(min: 170, ideal: 190, max: 240)
        } detail: {
            Group {
                switch page ?? .monitors {
                case .monitors: MonitorsSettings()
                case .brightness: BrightnessSettings()
                case .profiles: ProfilesSettings()
                case .shortcuts: ShortcutsSettings()
                case .advanced: AdvancedSettings()
                case .general: GeneralSettings(updater: updater)
                }
            }
            .navigationTitle((page ?? .monitors).title)
        }
    }
}

/// Texte d'aide sous une rubrique.
private struct Hint: View {
    let text: String
    init(_ text: String) { self.text = text }
    var body: some View {
        Text(text).font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
    }
}

// MARK: - Écrans

struct MonitorsSettings: View {
    @EnvironmentObject private var model: AppModel
    @State private var selected: MonitorKey?

    private var entries: [MonitorEntry] { model.registry.monitors }

    var body: some View {
        Form {
            if entries.isEmpty {
                Section {
                    Text("Aucun écran externe trouvé.").foregroundStyle(.secondary)
                    Hint("Les noms se règlent écran par écran quand ils sont branchés.")
                }
            } else {
                Section {
                    Picker("Écran", selection: Binding(get: { selected ?? entries.first?.key }, set: { selected = $0 })) {
                        ForEach(entries, id: \.key) { entry in
                            Text(DisplayNames.monitorName(model.config.current, key: entry.key, edidName: entry.edidName)).tag(Optional(entry.key))
                        }
                    }
                } footer: {
                    Hint("Ces noms servent dans le panneau, les profils et la ligne de commande. Tout est enregistré au fil de l'eau.")
                }
                if let entry = entries.first(where: { $0.key == (selected ?? entries.first?.key) }) {
                    MonitorSettingsDetail(entry: entry).id(entry.key)
                }
            }
        }
        .formStyle(.grouped)
    }
}

struct MonitorSettingsDetail: View {
    @EnvironmentObject private var model: AppModel
    let entry: MonitorEntry
    @State private var newSource = ""
    @State private var capsText: String?
    @State private var readingCaps = false

    private var key: String { entry.key.description }
    private var monitorConfig: MonitorConfig { model.config.current.monitor(entry.key) ?? MonitorConfig() }

    private func update(_ change: @escaping (inout MonitorConfig) -> Void) {
        let key = key
        model.updateConfig { config in
            // Clé existante gardée telle quelle (casse comprise), sinon créée.
            let existing = config.monitors.keys.first { $0.caseInsensitiveCompare(key) == .orderedSame } ?? key
            var monitor = config.monitors[existing] ?? MonitorConfig()
            change(&monitor)
            config.monitors[existing] = monitor
        }
    }

    var body: some View {
        Section("Identité") {
            TextField("Nom", text: Binding(
                get: { monitorConfig.name ?? "" },
                set: { value in update { $0.name = value.trimmingCharacters(in: .whitespaces).isEmpty ? nil : value } }),
                prompt: Text(entry.edidName))
            LabeledContent("Nom EDID", value: entry.edidName)
            LabeledContent("Clé") { Text(entry.key.description).textSelection(.enabled).font(.callout.monospaced()) }
            LabeledContent("État", value: statusText)
        }

        Section {
            let inputs = DisplayNames.inputs(model.config.current, key: entry.key, announced: entry.capabilities?.inputSources ?? [], includeHidden: true)
            if inputs.isEmpty {
                Hint("L'écran n'annonce pas ses sources. Ajoutez-les à la main par leur code (0F = DP1, 11 = HDMI1, 12 = HDMI2…).")
            }
            ForEach(inputs, id: \.code) { input in
                HStack(spacing: 10) {
                    Toggle("", isOn: Binding(
                        get: { !input.hidden },
                        set: { visible in update { m in
                            var config = m.input(input.code) ?? InputConfig()
                            config.hidden = !visible
                            m.inputs[InputSources.hex(input.code)] = config
                        } }))
                        .labelsHidden()
                        .help("Afficher dans le panneau")
                    Text(InputSources.display(input.code))
                        .font(.callout.monospaced())
                        .frame(width: 110, alignment: .leading)
                        .foregroundStyle(input.hidden ? .secondary : .primary)
                    TextField("Nom", text: Binding(
                        get: { input.customName ?? "" },
                        set: { value in update { m in
                            var config = m.input(input.code) ?? InputConfig()
                            config.name = value.trimmingCharacters(in: .whitespaces).isEmpty ? nil : value
                            m.inputs[InputSources.hex(input.code)] = config
                        } }),
                        prompt: Text(InputSources.defaultName(input.code)))
                    if input.manual {
                        Button(role: .destructive) {
                            update { $0.inputs.removeValue(forKey: InputSources.hex(input.code)) }
                        } label: { Image(systemName: "trash") }
                        .buttonStyle(.borderless)
                        .help("Retirer cette source ajoutée à la main")
                    }
                }
            }
            HStack {
                TextField("Code (13, 0x1B…)", text: $newSource).frame(maxWidth: 180)
                Button("Ajouter une source") {
                    guard let code = InputSources.parse(newSource) else { return }
                    update { m in
                        var config = m.input(code) ?? InputConfig()
                        config.manual = true
                        m.inputs[InputSources.hex(code)] = config
                    }
                    newSource = ""
                }
                .disabled(InputSources.parse(newSource) == nil)
            }
        } header: {
            Text("Sources d'entrée")
        } footer: {
            Hint("Décochez une source pour la masquer du panneau. Un nom vide garde le nom standard et son code.")
        }

        Section {
            Toggle("Demander confirmation après un changement de source", isOn: Binding(
                get: { monitorConfig.autoRevertSeconds != nil },
                set: { on in update { $0.autoRevertSeconds = on ? 10 : nil } }))
            if let seconds = monitorConfig.autoRevertSeconds {
                Stepper("Délai : \(seconds) s", value: Binding(
                    get: { seconds },
                    set: { value in update { $0.autoRevertSeconds = value } }), in: 3...60)
            }
        } header: {
            Text("Retour automatique")
        } footer: {
            Hint("Sans réponse, l'écran revient sur la source précédente, comme le changement de résolution. Utile si l'écran choisi n'affiche rien.")
        }

        Section {
            Slider(value: Binding(
                get: { Double(monitorConfig.brightnessMin) },
                set: { value in update { $0.brightnessMin = min(Int(value), $0.brightnessMax) } }), in: 0...100, step: 1) {
                Text("Plancher : \(monitorConfig.brightnessMin) %")
            }
            Slider(value: Binding(
                get: { Double(monitorConfig.brightnessMax) },
                set: { value in update { $0.brightnessMax = max(Int(value), $0.brightnessMin) } }), in: 0...100, step: 1) {
                Text("Plafond : \(monitorConfig.brightnessMax) %")
            }
        } header: {
            Text("Luminosité au clavier et à la molette")
        } footer: {
            Hint("En % du maximum de l'écran. Le plancher évite de tomber au noir ; le slider du panneau n'est pas borné.")
        }

        Section("Capabilities") {
            ScrollView(.horizontal) {
                Text(capsText ?? entry.capabilities?.raw ?? "Pas encore lues.")
                    .font(.caption.monospaced())
                    .textSelection(.enabled)
                    .fixedSize()
            }
            Button(readingCaps ? "Lecture…" : "Relire sur l'écran") {
                readingCaps = true
                Task {
                    do {
                        capsText = try await model.registry.readCapabilities(entry, refresh: true).raw
                    } catch {
                        capsText = "Lecture impossible : \(error)"
                    }
                    readingCaps = false
                    model.reloadCards()
                }
            }
            .disabled(readingCaps || entry.isDetached)
        }
    }

    private var statusText: String {
        switch entry.state.status {
        case .ok: return "Pilotable en DDC/CI"
        case .noDdc: return "Ne répond pas en DDC/CI (menu de l'écran, dock, adaptateur ?)"
        case .onOtherSource: return "Sur une autre source"
        case .unknown: return "Détection en cours"
        }
    }
}

// MARK: - Luminosité

struct BrightnessSettings: View {
    @EnvironmentObject private var model: AppModel
    @State private var trusted = WheelMonitor.isTrusted

    private var brightness: BrightnessConfig { model.config.current.brightness }

    var body: some View {
        Form {
            Section {
                Picker("Écran visé", selection: Binding(
                    get: { brightness.target },
                    set: { value in model.updateConfig { $0.brightness.target = value } })) {
                    Text("Écran sous le curseur").tag("underCursor")
                    Text("Écran de la fenêtre active").tag("focused")
                    Text("Tous les écrans").tag("all")
                    ForEach(model.registry.monitors.filter { !$0.isDetached }, id: \.key) { entry in
                        Text(DisplayNames.monitorName(model.config.current, key: entry.key, edidName: entry.edidName)).tag(entry.key.description)
                    }
                }
                Stepper("Pas : \(brightness.step)", value: Binding(
                    get: { brightness.step },
                    set: { value in model.updateConfig { $0.brightness.step = value } }), in: 1...25)
                Stepper("Pas fin (avec ⇧) : \(brightness.fineStep)", value: Binding(
                    get: { brightness.fineStep },
                    set: { value in model.updateConfig { $0.brightness.fineStep = value } }), in: 1...10)
                Toggle("Accélération", isOn: Binding(
                    get: { brightness.acceleration },
                    set: { value in model.updateConfig { $0.brightness.acceleration = value } }))
            } header: {
                Text("Clavier")
            } footer: {
                Hint("Les raccourcis se choisissent dans la page Raccourcis ; le plancher et le plafond de chaque écran dans la page Écrans. Accélération : plus de 3 crans en 300 ms, pas doublé. Curseur sur l'écran du Mac : tous les écrans externes.")
            }

            Section {
                Toggle("Modificateur + molette, n'importe où", isOn: Binding(
                    get: { brightness.wheel.enabled },
                    set: { value in
                        if value && !WheelMonitor.isTrusted { WheelMonitor.requestTrust() }
                        model.updateConfig { $0.brightness.wheel.enabled = value }
                    }))
                Picker("Modificateur", selection: Binding(
                    get: { brightness.wheel.modifiers },
                    set: { value in model.updateConfig { $0.brightness.wheel.modifiers = value } })) {
                    ForEach(["Ctrl+Alt", "Ctrl+Cmd", "Alt+Cmd", "Ctrl+Alt+Cmd"], id: \.self) { value in
                        Text(HotkeyCombo.parse(value + "+F1")?.symbols.replacingOccurrences(of: "F1", with: "") ?? value).tag(value)
                    }
                }
                .disabled(!brightness.wheel.enabled)
                if brightness.wheel.enabled {
                    if model.wheelActive {
                        Label("Active", systemImage: "checkmark.circle.fill").foregroundStyle(.green)
                    } else {
                        VStack(alignment: .leading, spacing: 6) {
                            Label("En attente de l'autorisation « Accessibilité »", systemImage: "exclamationmark.triangle.fill")
                                .foregroundStyle(.orange)
                            HStack {
                                Button("Autoriser…") { WheelMonitor.requestTrust() }
                                Button("Ouvrir Réglages Système") {
                                    NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility")!)
                                }
                            }
                        }
                    }
                }
            } header: {
                Text("Molette")
            } footer: {
                Hint("La molette ne fait alors pas défiler la fenêtre dessous ; sans le modificateur, elle se comporte normalement. macOS demande d'autoriser ScreenPilot dans Confidentialité et sécurité > Accessibilité.")
            }
        }
        .formStyle(.grouped)
        .task {
            // L'autorisation se donne dans Réglages Système : l'état est relu tant que la page est ouverte.
            while !Task.isCancelled {
                trusted = WheelMonitor.isTrusted
                model.refreshWheelStatus()
                try? await Task.sleep(nanoseconds: 2_000_000_000)
            }
        }
    }
}

// MARK: - Profils

struct ProfilesSettings: View {
    @EnvironmentObject private var model: AppModel
    @State private var newName = ""

    var body: some View {
        Form {
            Section {
                HStack {
                    TextField("Nom du profil", text: $newName)
                    Button("Créer depuis l'état actuel") {
                        let name = newName.trimmingCharacters(in: .whitespaces)
                        let captured = model.profiles.captureCurrent()
                        model.updateConfig { $0.profiles[name] = captured }
                        newName = ""
                    }
                    .disabled(newName.trimmingCharacters(in: .whitespaces).isEmpty)
                }
            } header: {
                Text("Nouveau profil")
            } footer: {
                Hint("Enregistre la source et la luminosité actuelles de chaque écran ; ajustez ensuite. Un profil s'applique depuis le panneau, un raccourci, le sélecteur de profils ou « screenpilot profile <nom> ».")
            }

            if model.profileNames.isEmpty {
                Section { Text("Aucun profil.").foregroundStyle(.secondary) }
            }
            ForEach(model.profileNames, id: \.self) { name in
                ProfileEditor(name: name)
            }
        }
        .formStyle(.grouped)
    }
}

struct ProfileEditor: View {
    @EnvironmentObject private var model: AppModel
    let name: String
    @State private var renaming = false
    @State private var newName = ""

    private var targets: [String: ProfileTarget] { model.config.current.profiles[name] ?? [:] }

    var body: some View {
        Section {
            ForEach(model.registry.monitors.filter { !$0.isDetached }, id: \.key) { entry in
                ProfileMonitorRow(profile: name, entry: entry, target: target(for: entry))
            }
            HStack {
                Button("Appliquer") { Task { await model.switcher.applyProfile(name) } }
                Spacer()
                if renaming {
                    TextField("Nouveau nom", text: $newName).frame(maxWidth: 200)
                    Button("OK") {
                        let value = newName.trimmingCharacters(in: .whitespaces)
                        guard !value.isEmpty else { return }
                        model.updateConfig { config in
                            let profile = config.profiles.removeValue(forKey: name)
                            config.profiles[value] = profile ?? [:]
                            // Les raccourcis qui visaient l'ancien nom suivent.
                            for (combo, command) in config.hotkeys where HotkeyAction.parse(command) == .profile(name) {
                                config.hotkeys[combo] = HotkeyAction.profile(value).format()
                            }
                        }
                        renaming = false
                    }
                } else {
                    Button("Renommer") {
                        newName = name
                        renaming = true
                    }
                }
                Button("Supprimer", role: .destructive) {
                    model.updateConfig { $0.profiles.removeValue(forKey: name) }
                }
            }
        } header: {
            Text(name)
        } footer: {
            Hint(model.profiles.summary(name))
        }
    }

    private func target(for entry: MonitorEntry) -> ProfileTarget? {
        targets.first { $0.key.caseInsensitiveCompare(entry.key.description) == .orderedSame }?.value
    }
}

struct ProfileMonitorRow: View {
    @EnvironmentObject private var model: AppModel
    let profile: String
    let entry: MonitorEntry
    let target: ProfileTarget?

    private func update(_ change: @escaping (inout ProfileTarget?) -> Void) {
        let key = entry.key.description
        model.updateConfig { config in
            var targets = config.profiles[profile] ?? [:]
            let existing = targets.keys.first { $0.caseInsensitiveCompare(key) == .orderedSame } ?? key
            var value = targets[existing]
            change(&value)
            if let value, value.input != nil || value.brightness != nil { targets[existing] = value } else { targets.removeValue(forKey: existing) }
            config.profiles[profile] = targets
        }
    }

    var body: some View {
        let config = model.config.current
        let inputs = DisplayNames.inputs(config, key: entry.key, announced: entry.capabilities?.inputSources ?? [], includeHidden: false)
        HStack(spacing: 12) {
            Text(DisplayNames.monitorName(config, key: entry.key, edidName: entry.edidName))
                .frame(width: 140, alignment: .leading)
                .lineLimit(1)
            Picker("Source", selection: Binding(
                get: { target?.input.flatMap { DisplayNames.resolveInput(config, key: entry.key, text: $0) } },
                set: { code in update { t in
                    var value = t ?? ProfileTarget()
                    value.input = code.map(InputSources.hex)
                    t = value
                } })) {
                Text("Inchangée").tag(UInt8?.none)
                ForEach(inputs, id: \.code) { input in Text(input.label).tag(Optional(input.code)) }
            }
            .labelsHidden()
            .frame(width: 150)
            Toggle("", isOn: Binding(
                get: { target?.brightness != nil },
                set: { on in update { t in
                    var value = t ?? ProfileTarget()
                    value.brightness = on ? (value.brightness ?? 70) : nil
                    t = value
                } }))
                .labelsHidden()
                .help("Régler la luminosité")
            Slider(value: Binding(
                get: { Double(target?.brightness ?? 70) },
                set: { value in update { t in
                    var v = t ?? ProfileTarget()
                    v.brightness = Int(value)
                    t = v
                } }), in: 0...100, step: 1)
                .disabled(target?.brightness == nil)
            Text(target?.brightness.map { "\($0) %" } ?? "—")
                .font(.callout.monospacedDigit())
                .frame(width: 44, alignment: .trailing)
                .foregroundStyle(.secondary)
        }
    }
}

// MARK: - Raccourcis

struct ShortcutsSettings: View {
    @EnvironmentObject private var model: AppModel

    private var rows: [(combo: String, command: String)] {
        model.config.current.hotkeys
            .map { (combo: $0.key, command: $0.value) }
            .sorted { $0.combo < $1.combo }
    }

    var body: some View {
        Form {
            Section {
                ForEach(rows, id: \.combo) { row in
                    ShortcutRow(combo: row.combo, command: row.command)
                }
                HStack {
                    Button("Ajouter un raccourci") { add() }
                    Spacer()
                    Button("Rétablir les raccourcis par défaut") {
                        model.updateConfig { $0.hotkeys = AppConfig.defaultHotkeys }
                    }
                }
            } footer: {
                Hint("Raccourcis globaux, actifs dans toutes les applications. Cliquez sur une combinaison puis appuyez sur les touches voulues (Échap pour annuler). Une touche de fonction seule (F1 à F20, utile pour un clavier macro ou un Stream Deck) est acceptée. Sur Mac, Alt = ⌥ Option. Les lettres suivent leur position sur un clavier QWERTY.")
            }
        }
        .formStyle(.grouped)
    }

    private func add() {
        // Combinaison libre provisoire, à remplacer en cliquant dessus.
        let candidates = (13...20).map { "F\($0)" }
        let used = Set(model.config.current.hotkeys.keys.map { $0.lowercased() })
        guard let combo = candidates.first(where: { !used.contains($0.lowercased()) }) else { return }
        model.updateConfig { $0.hotkeys[combo] = "brightness +step" }
    }
}

struct ShortcutRow: View {
    @EnvironmentObject private var model: AppModel
    let combo: String
    let command: String

    private enum Kind: String, CaseIterable {
        case up, down, fineUp, fineDown, picker, input, profile

        var label: String {
            switch self {
            case .up: return "Luminosité +"
            case .down: return "Luminosité −"
            case .fineUp: return "Luminosité + fin"
            case .fineDown: return "Luminosité − fin"
            case .picker: return "Sélecteur de profils"
            case .input: return "Source"
            case .profile: return "Profil"
            }
        }
    }

    private var action: HotkeyAction? { HotkeyAction.parse(command) }

    private var kind: Kind {
        switch action {
        case let .brightness(_, sign, step):
            if case .fine = step { return sign < 0 ? .fineDown : .fineUp }
            return sign < 0 ? .down : .up
        case .input: return .input
        case .profile: return .profile
        case .profilePicker, .none: return .picker
        }
    }

    private func setCommand(_ value: HotkeyAction) {
        model.updateConfig { $0.hotkeys[combo] = value.format() }
    }

    var body: some View {
        let config = model.config.current
        let monitors = model.registry.monitors.filter { !$0.isDetached }
        HStack(spacing: 10) {
            ComboRecorder(combo: combo) { newCombo in
                guard newCombo != combo else { return }
                model.updateConfig { config in
                    let value = config.hotkeys.removeValue(forKey: combo)
                    config.hotkeys[newCombo] = value ?? command
                }
            }
            .frame(width: 150)

            Picker("Action", selection: Binding(get: { kind }, set: { newKind in
                switch newKind {
                case .up: setCommand(.brightness(monitor: nil, sign: 1, step: .normal))
                case .down: setCommand(.brightness(monitor: nil, sign: -1, step: .normal))
                case .fineUp: setCommand(.brightness(monitor: nil, sign: 1, step: .fine))
                case .fineDown: setCommand(.brightness(monitor: nil, sign: -1, step: .fine))
                case .picker: setCommand(.profilePicker)
                case .input:
                    let first = monitors.first
                    let name = first.map { DisplayNames.monitorName(config, key: $0.key, edidName: $0.edidName) } ?? "0"
                    let source = first?.capabilities?.inputSources.first.map(InputSources.defaultName) ?? "HDMI1"
                    setCommand(.input(monitor: name, input: source))
                case .profile:
                    setCommand(.profile(model.profileNames.first ?? "Profil"))
                }
            })) {
                ForEach(Kind.allCases, id: \.self) { Text($0.label).tag($0) }
            }
            .labelsHidden()
            .frame(width: 170)

            parameters(config: config, monitors: monitors)

            Spacer(minLength: 0)
            if let status = model.hotkeyStatuses[combo], status != .active {
                Image(systemName: "exclamationmark.triangle.fill")
                    .foregroundStyle(.red)
                    .help(status.text)
            }
            Button(role: .destructive) {
                model.updateConfig { $0.hotkeys.removeValue(forKey: combo) }
            } label: { Image(systemName: "trash") }
            .buttonStyle(.borderless)
            .help("Supprimer ce raccourci")
        }
    }

    @ViewBuilder
    private func parameters(config: AppConfig, monitors: [MonitorEntry]) -> some View {
        switch action {
        case let .input(monitor, input):
            let entry = { () -> MonitorEntry? in
                if case .success(let e) = model.registry.resolve(monitor, config: config) { return e }
                return nil
            }()
            Picker("Écran", selection: Binding(get: { monitor }, set: { setCommand(.input(monitor: $0, input: input)) })) {
                ForEach(monitors, id: \.key) { e in
                    let name = DisplayNames.monitorName(config, key: e.key, edidName: e.edidName)
                    Text(name).tag(name)
                }
                if entry == nil { Text(monitor).tag(monitor) }
            }
            .labelsHidden()
            .frame(width: 130)
            let inputs = entry.map { DisplayNames.inputs(config, key: $0.key, announced: $0.capabilities?.inputSources ?? [], includeHidden: false) } ?? []
            Picker("Source", selection: Binding(get: { input }, set: { setCommand(.input(monitor: monitor, input: $0)) })) {
                ForEach(inputs, id: \.code) { i in
                    let value = i.customName ?? InputSources.defaultName(i.code)
                    Text(i.label).tag(value)
                }
                if !inputs.contains(where: { ($0.customName ?? InputSources.defaultName($0.code)) == input }) { Text(input).tag(input) }
            }
            .labelsHidden()
            .frame(width: 120)
        case .profile(let name):
            Picker("Profil", selection: Binding(get: { name }, set: { setCommand(.profile($0)) })) {
                ForEach(model.profileNames, id: \.self) { Text($0).tag($0) }
                if !model.profileNames.contains(name) { Text(name).tag(name) }
            }
            .labelsHidden()
            .frame(width: 160)
        default:
            EmptyView()
        }
    }
}

/// Champ de saisie d'une combinaison : un clic, puis les touches.
struct ComboRecorder: View {
    @EnvironmentObject private var model: AppModel
    let combo: String
    let onChange: (String) -> Void
    @State private var recording = false
    @State private var monitor: Any?

    var body: some View {
        Button {
            recording ? stop() : start()
        } label: {
            Text(recording ? "Appuyez…" : (HotkeyCombo.parse(combo)?.symbols ?? combo))
                .font(.system(size: 13, weight: .medium, design: .rounded))
                .frame(maxWidth: .infinity)
        }
        .buttonStyle(.bordered)
        .tint(recording ? .accentColor : nil)
        .help(HotkeyCombo.parse(combo)?.description ?? combo)
        .onDisappear { stop() }
    }

    private func start() {
        recording = true
        // Les raccourcis existants sont coupés pendant la saisie, sinon ils captureraient la combinaison.
        model.hotkeys.apply([:])
        monitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { event in
            if Int(event.keyCode) == kVK_Escape {
                stop()
                return nil
            }
            guard let key = HotkeyCombo.keyName(forKeyCode: UInt32(event.keyCode)) else { return nil }
            var modifiers: HotkeyCombo.Modifiers = []
            let flags = event.modifierFlags
            if flags.contains(.control) { modifiers.insert(.control) }
            if flags.contains(.option) { modifiers.insert(.option) }
            if flags.contains(.shift) { modifiers.insert(.shift) }
            if flags.contains(.command) { modifiers.insert(.command) }
            let candidate = HotkeyCombo(modifiers: modifiers, key: key)
            guard let valid = HotkeyCombo.parse(candidate.description) else { return nil }
            stop()
            onChange(valid.description)
            return nil
        }
    }

    private func stop() {
        guard recording else { return }
        recording = false
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
        model.updateConfig { _ in }
    }
}

// MARK: - Avancé

struct AdvancedSettings: View {
    @EnvironmentObject private var model: AppModel
    @State private var selected: MonitorKey?
    @State private var code = "10"
    @State private var value = ""
    @State private var result: String?
    @State private var isError = false
    @State private var busy = false

    private var entries: [MonitorEntry] { model.registry.monitors.filter { !$0.isDetached } }
    private var entry: MonitorEntry? { entries.first { $0.key == (selected ?? entries.first?.key) } }

    var body: some View {
        Form {
            Section {
                Label("Écrire un code mal connu peut changer des réglages de l'écran (couleurs, mode, réinitialisation d'usine avec 0x04). Préférez la lecture, et notez la valeur d'origine avant d'écrire.",
                      systemImage: "exclamationmark.triangle.fill")
                    .foregroundStyle(.orange)
                    .fixedSize(horizontal: false, vertical: true)
            }
            Section {
                Picker("Écran", selection: Binding(get: { selected ?? entries.first?.key }, set: { selected = $0 })) {
                    ForEach(entries, id: \.key) { e in
                        Text(DisplayNames.monitorName(model.config.current, key: e.key, edidName: e.edidName)).tag(Optional(e.key))
                    }
                }
                if let caps = entry?.capabilities {
                    LabeledContent("Codes annoncés") {
                        Text(caps.vcp.keys.sorted().map(InputSources.hex).joined(separator: " "))
                            .font(.caption.monospaced())
                            .textSelection(.enabled)
                    }
                }
                HStack {
                    TextField("Code (hexa)", text: $code).font(.body.monospaced()).frame(width: 120)
                    Button("Lire") { run(write: false) }.disabled(busy || entry == nil)
                }
                HStack {
                    TextField("Valeur (50 ou 0x11)", text: $value).font(.body.monospaced()).frame(width: 120)
                    Button("Écrire") { run(write: true) }.disabled(busy || entry == nil)
                }
                if let result {
                    Text(result)
                        .font(.callout.monospaced())
                        .foregroundStyle(isError ? .red : .primary)
                        .textSelection(.enabled)
                }
            } footer: {
                Hint("Lire ou écrire un code VCP quelconque (MCCS), pour diagnostiquer un écran. Équivalent en ligne de commande : screenpilot vcp <écran> get|set <code> [valeur].")
            }
        }
        .formStyle(.grouped)
    }

    private func run(write: Bool) {
        guard let entry else { return }
        var text = code.trimmingCharacters(in: .whitespaces)
        if text.lowercased().hasPrefix("0x") { text = String(text.dropFirst(2)) }
        guard (1...2).contains(text.count), let vcp = UInt8(text, radix: 16) else {
            result = "Code VCP invalide : attendu un octet hexa (10, 0x60…)."
            isError = true
            return
        }
        var raw: UInt32 = 0
        if write {
            let v = value.trimmingCharacters(in: .whitespaces)
            guard let parsed = v.lowercased().hasPrefix("0x") ? UInt32(v.dropFirst(2), radix: 16) : UInt32(v) else {
                result = "Valeur invalide : attendu un entier (70) ou de l'hexa (0x11)."
                isError = true
                return
            }
            raw = parsed
        }
        busy = true
        Task {
            do {
                if write {
                    if vcp == VcpCodes.inputSource && raw <= 0xFF {
                        await model.switcher.switchInput(entry, to: UInt8(raw))
                    } else {
                        try await model.registry.writeVcp(entry, code: vcp, value: raw)
                    }
                }
                let read = try await model.registry.readVcp(entry, code: vcp)
                result = String(format: "VCP 0x%02X = %u (0x%X), max %u, %@", vcp, read.current, read.current, read.maximum,
                                read.codeType == 0 ? "momentané" : "paramètre")
                isError = false
            } catch {
                result = "\(error)"
                isError = true
            }
            busy = false
            model.reloadCards()
        }
    }
}

// MARK: - Général

struct GeneralSettings: View {
    @EnvironmentObject private var model: AppModel
    let updater: UpdaterController?
    @State private var launchAtLogin = SMAppService.mainApp.status == .enabled
    @State private var loginError: String?

    private var bundled: Bool { Bundle.main.bundleURL.pathExtension == "app" }
    private var cliPath: String { Bundle.main.bundleURL.appendingPathComponent("Contents/Helpers/screenpilot").path }
    private var linkCommand: String { "sudo ln -sf \"\(cliPath)\" /usr/local/bin/screenpilot" }

    var body: some View {
        Form {
            Section("Préférences") {
                Toggle("Lancer à l'ouverture de session", isOn: Binding(
                    get: { launchAtLogin },
                    set: { value in
                        do {
                            if value { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
                            loginError = nil
                        } catch {
                            loginError = "\(error.localizedDescription)"
                        }
                        launchAtLogin = SMAppService.mainApp.status == .enabled
                    }))
                    .disabled(!bundled)
                if let loginError { Text(loginError).font(.caption).foregroundStyle(.red) }
                if !bundled { Hint("Disponible depuis ScreenPilot.app.") }
            }

            Section {
                if bundled {
                    LabeledContent("Commande") { Text(cliPath).font(.caption.monospaced()).textSelection(.enabled) }
                    HStack {
                        Text(linkCommand).font(.caption.monospaced()).textSelection(.enabled).lineLimit(2)
                        Spacer()
                        Button("Copier") {
                            NSPasteboard.general.clearContents()
                            NSPasteboard.general.setString(linkCommand, forType: .string)
                        }
                    }
                } else {
                    Hint("Disponible depuis ScreenPilot.app.")
                }
            } header: {
                Text("Commande screenpilot dans le Terminal")
            } footer: {
                Hint("Collez cette commande dans le Terminal (mot de passe administrateur demandé) pour taper « screenpilot » de n'importe où. Quand l'app tourne, la commande passe par elle.")
            }

            Section("Mises à jour") {
                LabeledContent("Version", value: Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "développement")
                if let updater, updater.isAvailable {
                    Toggle("Rechercher automatiquement", isOn: Binding(
                        get: { updater.automaticallyChecks },
                        set: { updater.automaticallyChecks = $0 }))
                    Button("Rechercher maintenant") { updater.checkForUpdates() }
                } else {
                    Hint("Mises à jour automatiques dans la version publiée (releases GitHub).")
                }
            }

            Section("Diagnostic") {
                LabeledContent("Configuration") {
                    HStack {
                        Text(model.config.url.path).font(.caption.monospaced()).lineLimit(1).truncationMode(.middle)
                        Button("Afficher") { model.openConfigFolder() }
                    }
                }
                HStack {
                    Button("Relire la configuration") { model.reloadConfigFromDisk() }
                    Button("Afficher les journaux") { model.openLogsFolder() }
                }
                Hint("Chaque commande DDC est tracée dans les journaux ; utile pour signaler un écran récalcitrant. La configuration a le même format que sous Windows.")
            }
        }
        .formStyle(.grouped)
    }
}
