import AppKit
import ApplicationServices
import Carbon.HIToolbox
import ScreenPilotCore

/// État d'un raccourci de la config après enregistrement.
enum HotkeyStatus: Equatable {
    case active
    case invalidCombo
    case invalidCommand
    /// Déjà pris par une autre app (ou un raccourci système).
    case alreadyUsed
    /// La même combinaison apparaît deux fois.
    case duplicate

    var text: String {
        switch self {
        case .active: return "Actif"
        case .invalidCombo: return "Combinaison invalide"
        case .invalidCommand: return "Action invalide"
        case .alreadyUsed: return "Déjà utilisé par une autre application"
        case .duplicate: return "Combinaison en double"
        }
    }
}

/// Raccourcis globaux par l'API Carbon `RegisterEventHotKey` : aucune autorisation d'accessibilité requise.
@MainActor
final class HotkeyManager {
    private var refs: [EventHotKeyRef] = []
    private var actions: [UInt32: HotkeyAction] = [:]
    private var handlerRef: EventHandlerRef?
    private let log: Log
    var onAction: ((HotkeyAction) -> Void)?
    /// Pendant la saisie d'un raccourci dans les réglages, les raccourcis existants ne se déclenchent pas.
    var suspended = false

    private(set) var statuses: [String: HotkeyStatus] = [:]

    init(log: Log) {
        self.log = log
        var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, event, userData in
            guard let event, let userData else { return OSStatus(eventNotHandledErr) }
            var hotKeyID = EventHotKeyID()
            GetEventParameter(event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID),
                              nil, MemoryLayout<EventHotKeyID>.size, nil, &hotKeyID)
            let manager = Unmanaged<HotkeyManager>.fromOpaque(userData).takeUnretainedValue()
            let id = hotKeyID.id
            MainActor.assumeIsolated { manager.fire(id) }
            return noErr
        }, 1, &spec, Unmanaged.passUnretained(self).toOpaque(), &handlerRef)
    }

    /// Remplace tous les raccourcis par ceux de la config.
    func apply(_ hotkeys: [String: String]) {
        for ref in refs { UnregisterEventHotKey(ref) }
        refs.removeAll()
        actions.removeAll()
        statuses.removeAll()

        var seen = Set<HotkeyCombo>()
        var nextId: UInt32 = 1
        for (comboText, command) in hotkeys.sorted(by: { $0.key < $1.key }) {
            guard let combo = HotkeyCombo.parse(comboText) else {
                statuses[comboText] = .invalidCombo
                continue
            }
            guard let action = HotkeyAction.parse(command) else {
                statuses[comboText] = .invalidCommand
                continue
            }
            guard seen.insert(combo).inserted else {
                statuses[comboText] = .duplicate
                continue
            }
            var ref: EventHotKeyRef?
            let id = EventHotKeyID(signature: OSType(0x5343_504C), id: nextId) // « SCPL »
            let status = RegisterEventHotKey(combo.keyCode, Self.carbonModifiers(combo.modifiers), id, GetApplicationEventTarget(), 0, &ref)
            if status == noErr, let ref {
                refs.append(ref)
                actions[nextId] = action
                statuses[comboText] = .active
                nextId += 1
            } else {
                statuses[comboText] = .alreadyUsed
                log.info("Raccourci \(comboText) refusé (\(status))")
            }
        }
        log.info("Raccourcis : \(statuses.filter { $0.value == .active }.count) actif(s) sur \(hotkeys.count)")
    }

    private func fire(_ id: UInt32) {
        guard !suspended, let action = actions[id] else { return }
        onAction?(action)
    }

    static func carbonModifiers(_ modifiers: HotkeyCombo.Modifiers) -> UInt32 {
        var flags: UInt32 = 0
        if modifiers.contains(.command) { flags |= UInt32(cmdKey) }
        if modifiers.contains(.option) { flags |= UInt32(optionKey) }
        if modifiers.contains(.control) { flags |= UInt32(controlKey) }
        if modifiers.contains(.shift) { flags |= UInt32(shiftKey) }
        return flags
    }
}

/// Molette avec modificateur, n'importe où : une interception d'événements, qui demande l'autorisation
/// « Accessibilité ». Le cran est consommé (la fenêtre dessous ne défile pas).
@MainActor
final class WheelMonitor {
    private var tap: CFMachPort?
    private var source: CFRunLoopSource?
    private var required: CGEventFlags = []
    private var accumulated: Double = 0
    private var retryTimer: Timer?
    private let log: Log
    /// Sens du cran (+1 vers le haut, -1 vers le bas) et position du curseur.
    var onNotch: ((Int) -> Void)?

    private(set) var isRunning = false

    init(log: Log) {
        self.log = log
    }

    static var isTrusted: Bool { AXIsProcessTrusted() }

    /// Ouvre la demande d'autorisation de macOS (Réglages Système > Confidentialité > Accessibilité).
    static func requestTrust() {
        let options = [kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: true] as CFDictionary
        _ = AXIsProcessTrustedWithOptions(options)
    }

    /// Active ou coupe l'écoute selon la config. Sans autorisation, réessaie toutes les 2 s.
    func configure(enabled: Bool, modifiers: String) {
        stop()
        guard enabled else { return }
        required = Self.flags(modifiers)
        guard !required.isEmpty else {
            log.info("Molette : modificateurs invalides « \(modifiers) »")
            return
        }
        if !start() {
            retryTimer = Timer.scheduledTimer(withTimeInterval: 2, repeats: true) { [weak self] _ in
                MainActor.assumeIsolated {
                    guard let self, Self.isTrusted, self.start() else { return }
                    self.retryTimer?.invalidate()
                    self.retryTimer = nil
                }
            }
        }
    }

    func stop() {
        retryTimer?.invalidate()
        retryTimer = nil
        if let tap { CGEvent.tapEnable(tap: tap, enable: false) }
        if let source { CFRunLoopRemoveSource(CFRunLoopGetMain(), source, .commonModes) }
        tap = nil
        source = nil
        isRunning = false
    }

    private func start() -> Bool {
        guard Self.isTrusted else { return false }
        let mask = CGEventMask(1 << CGEventType.scrollWheel.rawValue)
        guard let tap = CGEvent.tapCreate(tap: .cgSessionEventTap, place: .headInsertEventTap, options: .defaultTap,
                                          eventsOfInterest: mask, callback: { _, type, event, userInfo in
            guard let userInfo else { return Unmanaged.passUnretained(event) }
            let monitor = Unmanaged<WheelMonitor>.fromOpaque(userInfo).takeUnretainedValue()
            return MainActor.assumeIsolated { monitor.handle(type, event) }
        }, userInfo: Unmanaged.passUnretained(self).toOpaque()) else {
            log.info("Molette : interception refusée par macOS")
            return false
        }
        let source = CFMachPortCreateRunLoopSource(kCFAllocatorDefault, tap, 0)
        CFRunLoopAddSource(CFRunLoopGetMain(), source, .commonModes)
        CGEvent.tapEnable(tap: tap, enable: true)
        self.tap = tap
        self.source = source
        isRunning = true
        log.info("Molette avec modificateur active")
        return true
    }

    private func handle(_ type: CGEventType, _ event: CGEvent) -> Unmanaged<CGEvent>? {
        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
            if let tap { CGEvent.tapEnable(tap: tap, enable: true) }
            return Unmanaged.passUnretained(event)
        }
        guard type == .scrollWheel else { return Unmanaged.passUnretained(event) }
        let relevant: CGEventFlags = [.maskControl, .maskAlternate, .maskShift, .maskCommand]
        let held = event.flags.intersection(relevant)
        // Maj en plus est accepté : pas fin, comme au clavier.
        guard held.isSuperset(of: required), held.subtracting(required).subtracting(.maskShift).isEmpty else {
            return Unmanaged.passUnretained(event)
        }

        // Défilement « naturel » : le sens est inversé par rapport au doigt ou à la molette.
        let inverted = NSEvent(cgEvent: event)?.isDirectionInvertedFromDevice ?? false
        if event.getIntegerValueField(.scrollWheelEventIsContinuous) != 0 {
            // Trackpad ou souris à défilement fluide : un cran tous les 24 points.
            accumulated += Double(event.getIntegerValueField(.scrollWheelEventPointDeltaAxis1)) * (inverted ? -1 : 1)
            while abs(accumulated) >= 24 {
                let sign = accumulated > 0 ? 1 : -1
                accumulated -= Double(sign) * 24
                onNotch?(sign)
            }
        } else {
            let delta = event.getIntegerValueField(.scrollWheelEventDeltaAxis1)
            if delta != 0 { onNotch?((delta > 0 ? 1 : -1) * (inverted ? -1 : 1)) }
        }
        return nil
    }

    /// « Ctrl+Alt » → masques CoreGraphics ; vide si un nom est inconnu.
    static func flags(_ text: String) -> CGEventFlags {
        var flags: CGEventFlags = []
        for part in text.split(separator: "+").map({ $0.trimmingCharacters(in: .whitespaces).lowercased() }) {
            switch part {
            case "ctrl", "control": flags.insert(.maskControl)
            case "alt", "option": flags.insert(.maskAlternate)
            case "shift": flags.insert(.maskShift)
            case "cmd", "command", "win": flags.insert(.maskCommand)
            default: return []
            }
        }
        return flags
    }
}

/// Écrans CoreGraphics (NSScreen) et écrans DDC : qui est où.
@MainActor
enum ScreenLocator {
    static func displayID(_ screen: NSScreen) -> CGDirectDisplayID {
        (screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber)?.uint32Value ?? 0
    }

    /// Écran macOS qui affiche cet écran DDC.
    static func screen(for entry: MonitorEntry) -> NSScreen? {
        guard let edid = entry.physical.edid, !entry.isDetached else { return nil }
        let matches = NSScreen.screens.filter { screen in
            let id = displayID(screen)
            return CGDisplayIsBuiltin(id) == 0
                && edid.matches(vendor: CGDisplayVendorNumber(id), model: CGDisplayModelNumber(id), serial: CGDisplaySerialNumber(id))
        }
        return matches.first
    }

    static var screenUnderCursor: NSScreen? {
        let point = NSEvent.mouseLocation
        return NSScreen.screens.first { NSMouseInRect(point, $0.frame, false) }
    }

    /// Écran DDC affiché sur `screen`.
    static func entry(on screen: NSScreen?, among entries: [MonitorEntry]) -> MonitorEntry? {
        guard let screen else { return nil }
        return entries.first { self.screen(for: $0) == screen }
    }
}
