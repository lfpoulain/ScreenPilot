import AppKit
import Carbon.HIToolbox
import ScreenPilotCore
import SwiftUI

// MARK: - OSD

@MainActor
final class OsdModel: ObservableObject {
    enum Content {
        case brightness(name: String, value: Int, maximum: Int, available: Bool)
        case message(symbol: String, title: String, detail: String)
    }

    @Published var content: Content = .message(symbol: "display", title: "", detail: "")
}

/// Affichage façon macOS en haut à droite de l'écran concerné : luminosité, ou message (source, profil).
/// Ne prend jamais le focus et laisse passer les clics.
@MainActor
final class OsdController {
    private let model = OsdModel()
    private var panel: NSPanel?
    private var hideWork: DispatchWorkItem?

    func showBrightness(_ feedback: BrightnessFeedback, count: Int, on screen: NSScreen?) {
        let name = count > 1 ? "\(count) écrans" : feedback.name
        model.content = .brightness(name: name, value: feedback.value, maximum: feedback.maximum, available: feedback.available)
        present(on: screen, for: 1.5)
    }

    func showMessage(symbol: String, title: String, detail: String = "", on screen: NSScreen? = nil) {
        model.content = .message(symbol: symbol, title: title, detail: detail)
        present(on: screen, for: 2.5)
    }

    private func present(on screen: NSScreen?, for duration: TimeInterval) {
        let panel = panel ?? makePanel()
        self.panel = panel
        let target = screen ?? ScreenLocator.screenUnderCursor ?? NSScreen.main
        if let visible = target?.visibleFrame {
            let size = panel.frame.size
            panel.setFrameOrigin(NSPoint(x: visible.maxX - size.width - 12, y: visible.maxY - size.height - 12))
        }
        panel.alphaValue = 1
        panel.orderFrontRegardless()

        hideWork?.cancel()
        let work = DispatchWorkItem { [weak panel] in
            NSAnimationContext.runAnimationGroup({ context in
                context.duration = 0.25
                panel?.animator().alphaValue = 0
            }, completionHandler: { panel?.orderOut(nil) })
        }
        hideWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + duration, execute: work)
    }

    private func makePanel() -> NSPanel {
        let size = NSSize(width: 300, height: 74)
        let panel = NSPanel(contentRect: NSRect(origin: .zero, size: size), styleMask: [.borderless, .nonactivatingPanel],
                            backing: .buffered, defer: false)
        panel.level = .statusBar
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.ignoresMouseEvents = true
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        panel.contentView = BlurView.make(size: size, cornerRadius: 16, content: OsdView(model: model))
        return panel
    }
}

struct OsdView: View {
    @ObservedObject var model: OsdModel

    var body: some View {
        Group {
            switch model.content {
            case let .brightness(name, value, maximum, available):
                VStack(alignment: .leading, spacing: 8) {
                    Text(name).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                    HStack(spacing: 10) {
                        Image(systemName: "sun.max.fill").opacity(available ? 1 : 0.4)
                        if available {
                            ProgressView(value: Double(value), total: Double(max(1, maximum)))
                                .progressViewStyle(.linear)
                                .tint(.primary)
                            Text("\(Int((Double(value) * 100 / Double(max(1, maximum))).rounded()))")
                                .font(.callout.monospacedDigit().weight(.semibold))
                                .frame(width: 32, alignment: .trailing)
                        } else {
                            Text("Cet écran ne répond pas en DDC/CI.").font(.callout).foregroundStyle(.secondary)
                            Spacer()
                        }
                    }
                }
            case let .message(symbol, title, detail):
                HStack(spacing: 12) {
                    Image(systemName: symbol).font(.system(size: 22))
                    VStack(alignment: .leading, spacing: 2) {
                        Text(title).font(.system(size: 13, weight: .semibold)).lineLimit(1)
                        if !detail.isEmpty {
                            Text(detail).font(.caption).foregroundStyle(.secondary).lineLimit(2)
                        }
                    }
                    Spacer(minLength: 0)
                }
            }
        }
        .padding(.horizontal, 16)
        .frame(width: 300, height: 74)
    }
}

/// Fond flouté du bureau (comme les fenêtres système) autour d'un contenu SwiftUI.
enum BlurView {
    static func make<Content: View>(size: NSSize, cornerRadius: CGFloat, material: NSVisualEffectView.Material = .hudWindow,
                                    content: Content) -> NSView {
        let effect = NSVisualEffectView(frame: NSRect(origin: .zero, size: size))
        effect.material = material
        effect.blendingMode = .behindWindow
        effect.state = .active
        effect.wantsLayer = true
        effect.layer?.cornerRadius = cornerRadius
        effect.layer?.masksToBounds = true
        let hosting = NSHostingView(rootView: content)
        hosting.frame = effect.bounds
        hosting.autoresizingMask = [.width, .height]
        effect.addSubview(hosting)
        return effect
    }
}

// MARK: - Fenêtres flottantes qui prennent le clavier

/// Panneau sans bordure qui peut recevoir le clavier (les NSPanel sans titre le refusent par défaut).
final class KeyPanel: NSPanel {
    var onKey: ((NSEvent) -> Bool)?
    var onResignKey: (() -> Void)?

    override var canBecomeKey: Bool { true }

    override func keyDown(with event: NSEvent) {
        if onKey?(event) != true { super.keyDown(with: event) }
    }

    override func resignKey() {
        super.resignKey()
        onResignKey?()
    }
}

// MARK: - Sélecteur de profils

struct ProfilePickerItem: Identifiable, Equatable {
    let number: Int
    let name: String
    let summary: String
    var id: String { name }
}

@MainActor
final class ProfilePickerModel: ObservableObject {
    @Published var items: [ProfilePickerItem] = []
    @Published var selected = 0
}

/// Sélecteur façon Cmd+Tab : flèches ou nouvel appui sur le raccourci pour choisir, Entrée, clic ou 1-9 pour
/// appliquer, Échap ou clic ailleurs pour annuler.
@MainActor
final class ProfilePicker {
    private let model = ProfilePickerModel()
    private var panel: KeyPanel?
    private var apply: ((String) -> Void)?

    var isOpen: Bool { panel?.isVisible == true }

    func show(items: [ProfilePickerItem], selected: Int, apply: @escaping (String) -> Void) {
        self.apply = apply
        model.items = items
        model.selected = min(max(0, selected), items.count - 1)

        let height = CGFloat(56 + items.count * 52 + 34)
        let size = NSSize(width: 420, height: min(height, 600))
        let panel = KeyPanel(contentRect: NSRect(origin: .zero, size: size), styleMask: [.borderless, .nonactivatingPanel],
                             backing: .buffered, defer: false)
        panel.level = .modalPanel
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        panel.contentView = BlurView.make(size: size, cornerRadius: 18, material: .popover,
                                          content: ProfilePickerView(model: model) { [weak self] index in self?.choose(index) })
        panel.onKey = { [weak self] event in self?.key(event) ?? false }
        panel.onResignKey = { [weak self] in self?.close() }

        if let screen = ScreenLocator.screenUnderCursor ?? NSScreen.main {
            let frame = screen.visibleFrame
            panel.setFrameOrigin(NSPoint(x: frame.midX - size.width / 2, y: frame.midY - size.height / 2))
        }
        self.panel = panel
        NSApp.activate(ignoringOtherApps: true)
        panel.makeKeyAndOrderFront(nil)
    }

    func selectNext() {
        guard !model.items.isEmpty else { return }
        model.selected = (model.selected + 1) % model.items.count
    }

    func close() {
        let panel = panel
        self.panel = nil
        panel?.orderOut(nil)
    }

    private func choose(_ index: Int) {
        guard model.items.indices.contains(index) else { return }
        let name = model.items[index].name
        close()
        apply?(name)
    }

    private func key(_ event: NSEvent) -> Bool {
        switch Int(event.keyCode) {
        case kVK_Escape: close()
        case kVK_Return, kVK_ANSI_KeypadEnter, kVK_Space: choose(model.selected)
        case kVK_DownArrow, kVK_Tab: selectNext()
        case kVK_UpArrow:
            guard !model.items.isEmpty else { return true }
            model.selected = (model.selected - 1 + model.items.count) % model.items.count
        default:
            if let digit = event.charactersIgnoringModifiers.flatMap(Int.init), (1...9).contains(digit) {
                choose(digit - 1)
            } else {
                return false
            }
        }
        return true
    }
}

struct ProfilePickerView: View {
    @ObservedObject var model: ProfilePickerModel
    let choose: (Int) -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Label("Profils", systemImage: "square.stack.3d.up").font(.headline).padding(.bottom, 4)
            ForEach(Array(model.items.enumerated()), id: \.element.id) { index, item in
                HStack(spacing: 12) {
                    Text("\(item.number)")
                        .font(.caption.monospacedDigit().weight(.semibold))
                        .frame(width: 22, height: 22)
                        .background(RoundedRectangle(cornerRadius: 6).fill(Color.primary.opacity(0.1)))
                    VStack(alignment: .leading, spacing: 2) {
                        Text(item.name).font(.system(size: 13, weight: .semibold)).lineLimit(1)
                        Text(item.summary).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                    }
                    Spacer(minLength: 0)
                }
                .padding(.horizontal, 10)
                .frame(height: 46)
                .background(
                    RoundedRectangle(cornerRadius: 10, style: .continuous)
                        .fill(index == model.selected ? Color.accentColor.opacity(0.22) : Color.clear)
                )
                .contentShape(Rectangle())
                .onTapGesture { choose(index) }
            }
            Text("↑ ↓ ou le raccourci pour choisir · ↩ ou 1-9 pour appliquer · Échap pour annuler")
                .font(.caption2)
                .foregroundStyle(.tertiary)
                .padding(.top, 4)
        }
        .padding(16)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }
}

// MARK: - Retour automatique

@MainActor
final class RevertModel: ObservableObject {
    @Published var lines: [String] = []
    @Published var secondsLeft = 10
    /// Part du délai restante, de 1 à 0.
    @Published var remaining = 1.0
}

/// Confirmation façon « changement de résolution » : sans réponse, les écrans reviennent sur leur source.
@MainActor
final class RevertPrompt {
    let model = RevertModel()
    private var panel: KeyPanel?

    func show(on screen: NSScreen?, keep: @escaping () -> Void, revert: @escaping () -> Void) {
        guard panel == nil else { return }
        let size = NSSize(width: 420, height: 170)
        let panel = KeyPanel(contentRect: NSRect(origin: .zero, size: size), styleMask: [.borderless, .nonactivatingPanel],
                             backing: .buffered, defer: false)
        panel.level = .modalPanel
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        panel.contentView = BlurView.make(size: size, cornerRadius: 16, material: .popover,
                                          content: RevertView(model: model, keep: keep, revert: revert))
        panel.onKey = { event in
            switch Int(event.keyCode) {
            case kVK_Return, kVK_ANSI_KeypadEnter: keep()
            case kVK_Escape: revert()
            default: return false
            }
            return true
        }
        if let frame = (screen ?? NSScreen.main)?.visibleFrame {
            panel.setFrameOrigin(NSPoint(x: frame.midX - size.width / 2, y: frame.midY - size.height / 2))
        }
        self.panel = panel
        NSApp.activate(ignoringOtherApps: true)
        panel.makeKeyAndOrderFront(nil)
    }

    func close() {
        panel?.orderOut(nil)
        panel = nil
    }
}

struct RevertView: View {
    @ObservedObject var model: RevertModel
    let keep: () -> Void
    let revert: () -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Label("Garder cette source ?", systemImage: "arrow.uturn.backward").font(.headline)
            ForEach(model.lines, id: \.self) { Text($0).font(.callout) }
            ProgressView(value: max(0, min(1, model.remaining))).progressViewStyle(.linear)
            Text(model.secondsLeft <= 1 ? "Retour automatique dans 1 seconde." : "Retour automatique dans \(model.secondsLeft) secondes.")
                .font(.caption)
                .foregroundStyle(.secondary)
            HStack {
                Spacer()
                Button("Revenir maintenant", action: revert)
                Button("Garder", action: keep).keyboardShortcut(.defaultAction)
            }
        }
        .padding(18)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }
}
