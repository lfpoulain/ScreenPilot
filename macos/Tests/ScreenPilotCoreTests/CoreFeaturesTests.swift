import XCTest
@testable import ScreenPilotCore

final class HotkeyTests: XCTestCase {
    func testCommandsRoundTrip() {
        for text in ["brightness +step", "brightness -fineStep", "brightness ProArt +10", "input LG Ultra HDMI1", "profile Mac sur ProArt", "profiles"] {
            XCTAssertEqual(HotkeyAction.parse(text)?.format(), text, text)
        }
        XCTAssertEqual(HotkeyAction.parse("brightness LG Ultra -step"), .brightness(monitor: "LG Ultra", sign: -1, step: .normal))
        XCTAssertEqual(HotkeyAction.parse("input LG Ultra HDMI1"), .input(monitor: "LG Ultra", input: "HDMI1"))
    }

    func testInvalidCommands() {
        for text in ["", "brightness", "brightness +", "brightness +0", "brightness +101", "brightness step", "input ProArt", "profile", "profiles x", "dance"] {
            XCTAssertNil(HotkeyAction.parse(text), text)
        }
    }

    func testCombosFromWindowsConfig() throws {
        let combo = try XCTUnwrap(HotkeyCombo.parse("Ctrl+Alt+Shift+Up"))
        XCTAssertEqual(combo.modifiers, [.control, .option, .shift])
        XCTAssertEqual(combo.key, "Up")
        XCTAssertEqual(combo.keyCode, 0x7E)
        XCTAssertEqual(combo.description, "Ctrl+Alt+Shift+Up")
        XCTAssertEqual(combo.symbols, "⌃⌥⇧↑")
        XCTAssertEqual(HotkeyCombo.parse("Win+p")?.description, "Cmd+P")
        XCTAssertEqual(HotkeyCombo.parse("ctrl+alt+1")?.keyCode, 0x12)
    }

    func testFunctionKeysAloneAreAccepted() {
        XCTAssertEqual(HotkeyCombo.parse("F13")?.keyCode, 0x69)
        XCTAssertEqual(HotkeyCombo.parse("F1")?.keyCode, 0x7A)
        XCTAssertEqual(HotkeyCombo.parse("F20")?.keyCode, 0x5A)
        XCTAssertNil(HotkeyCombo.parse("P"), "une lettre seule capturerait la frappe")
        XCTAssertNil(HotkeyCombo.parse("Ctrl+Alt+F25"))
        XCTAssertNil(HotkeyCombo.parse("Hyper+P"))
        XCTAssertNil(HotkeyCombo.parse("Ctrl+"))
        XCTAssertEqual(HotkeyCombo.keyName(forKeyCode: 0x7D), "Down")
    }
}

final class BrightnessControllerTests: XCTestCase {
    func testApplyDeltaRespectsBoundsWithoutPullingBack() {
        XCTAssertEqual(BrightnessController.applyDelta(50, 5, low: 5, high: 100), 55)
        XCTAssertEqual(BrightnessController.applyDelta(98, 5, low: 5, high: 100), 100)
        XCTAssertEqual(BrightnessController.applyDelta(7, -5, low: 5, high: 100), 5)
        // Déjà sous le plancher (réglé au slider) : on ne le remonte pas en baissant.
        XCTAssertEqual(BrightnessController.applyDelta(2, -5, low: 5, high: 100), 2)
        XCTAssertEqual(BrightnessController.applyDelta(2, 5, low: 5, high: 100), 7)
    }

    func testBoundsFromConfigPercentages() {
        var monitor = MonitorConfig()
        monitor.brightnessMin = 10
        monitor.brightnessMax = 80
        XCTAssertTrue(BrightnessController.bounds(monitor, maximum: 50) == (5, 40))
        XCTAssertTrue(BrightnessController.bounds(nil, maximum: 100) == (5, 100))
    }

    private func makeRegistry(_ backend: FakeDdcBackend = .makeDefault()) -> MonitorRegistry {
        var timing = DdcTiming()
        timing.minGap = 0
        timing.afterSet = 0
        timing.retryBackoff = [0, 0, 0]
        let registry = MonitorRegistry(backend: backend, cache: nil, timing: timing, log: Log(enabled: false))
        registry.refresh()
        return registry
    }

    func testStepsChainFromLastTargetAndAccelerate() async throws {
        let backend = FakeDdcBackend.makeDefault()
        let registry = makeRegistry(backend)
        var clock = Date()
        let controller = BrightnessController(registry: registry, config: { AppConfig() }, log: Log(enabled: false), now: { clock })
        let proArt = registry.monitors[0]

        var feedback = await controller.adjust([proArt], sign: 1, step: .normal)
        XCTAssertEqual(feedback.first?.value, 55)
        clock += 0.05
        feedback = await controller.adjust([proArt], sign: 1, step: .normal)
        XCTAssertEqual(feedback.first?.value, 60)
        clock += 0.05
        feedback = await controller.adjust([proArt], sign: 1, step: .fine)
        XCTAssertEqual(feedback.first?.value, 61)
        clock += 0.05
        // Quatrième geste en moins de 300 ms : pas doublé.
        feedback = await controller.adjust([proArt], sign: 1, step: .normal)
        XCTAssertEqual(feedback.first?.value, 71)

        try await proArt.queue.setCoalesced(VcpCodes.brightness, value: 71)
        XCTAssertEqual(backend.monitors[0].values[VcpCodes.brightness], 71)
    }

    func testUncontrollableMonitorReportsUnavailable() async {
        let registry = makeRegistry()
        let controller = BrightnessController(registry: registry, config: { AppConfig() }, log: Log(enabled: false))
        let feedback = await controller.adjust([registry.monitors[2]], sign: -1, step: .normal)
        XCTAssertEqual(feedback.first?.available, false)
    }
}

final class ProfileAndDetachTests: XCTestCase {
    private var timing: DdcTiming {
        var timing = DdcTiming()
        timing.minGap = 0
        timing.afterSet = 0
        timing.retryBackoff = [0, 0, 0]
        return timing
    }

    private func config() throws -> AppConfig {
        var config = try ConfigStore.decode(Data(IdentityAndConfigTests.windowsConfig.utf8))
        config.profiles["Jour"] = [
            "AUS-27A1-FAKE000001": ProfileTarget(input: "PC", brightness: 70),
            "GSM-5B7F-FAKE000002": ProfileTarget(input: "12", brightness: nil),
            "DEL-A0C4-FAKE000003": ProfileTarget(input: nil, brightness: 40),
            "XXX-0000-ABSENT": ProfileTarget(input: "0F", brightness: nil),
        ]
        return config
    }

    func testApplyProfileReportsEachMonitor() async throws {
        let backend = FakeDdcBackend.makeDefault()
        let registry = MonitorRegistry(backend: backend, cache: nil, timing: timing, log: Log(enabled: false))
        registry.refresh()
        let config = try config()
        let service = ProfileService(registry: registry, config: { config }, log: Log(enabled: false))

        let result = await service.apply("jour")
        XCTAssertTrue(result.found)
        XCTAssertEqual(result.profile, "Jour")
        XCTAssertEqual(result.appliedCount, 2)
        XCTAssertEqual(backend.monitors[0].values[VcpCodes.brightness], 70)
        XCTAssertEqual(backend.monitors[1].values[VcpCodes.inputSource], 0x12)
        XCTAssertEqual(result.steps.first { $0.monitorKey == "DEL-A0C4-FAKE000003" }?.detail, "non pilotable en DDC/CI")
        XCTAssertEqual(result.steps.first { $0.monitorKey == "XXX-0000-ABSENT" }?.detail, "écran non connecté")

        let missing = await service.apply("Nuit")
        XCTAssertFalse(missing.found)
    }

    func testSourceAlreadyActiveIsCheckedOnTheMonitor() async throws {
        let backend = FakeDdcBackend.makeDefault()
        let registry = MonitorRegistry(backend: backend, cache: nil, timing: timing, log: Log(enabled: false))
        registry.refresh()
        let proArt = registry.monitors[0]
        try await registry.readState(proArt)  // PC (0F) d'après l'état
        backend.monitors[0].values[VcpCodes.inputSource] = 0x11  // l'écran a changé seul de source

        let config = try config()
        let service = ProfileService(registry: registry, config: { config }, log: Log(enabled: false))
        _ = await service.apply("Jour")
        XCTAssertEqual(backend.monitors[0].values[VcpCodes.inputSource], 0x0F)
    }

    func testCaptureAndSummary() async throws {
        let registry = MonitorRegistry(backend: FakeDdcBackend.makeDefault(), cache: nil, timing: timing, log: Log(enabled: false))
        registry.refresh()
        for entry in registry.monitors { if await registry.ensureDetected(entry) == .ok { try await registry.readState(entry) } }
        var config = try config()
        let service = ProfileService(registry: registry, config: { config }, log: Log(enabled: false))

        let captured = service.captureCurrent()
        XCTAssertEqual(captured["AUS-27A1-FAKE000001"], ProfileTarget(input: "0F", brightness: 50))
        XCTAssertNil(captured["DEL-A0C4-FAKE000003"])

        config.profiles["Capturé"] = captured
        XCTAssertTrue(service.summary("Capturé").contains("ProArt : PC, 50 %"), service.summary("Capturé"))
    }

    func testMonitorLeavingAfterASwitchIsKeptDetachedAndCanReturn() async throws {
        let backend = FakeDdcBackend.makeDefault()
        backend.monitors[0].homeInput = 0x0F
        let registry = MonitorRegistry(backend: backend, cache: nil, timing: timing, log: Log(enabled: false))
        registry.refresh()
        let proArt = registry.monitors[0]
        try await registry.readState(proArt)

        try await registry.setInput(proArt, code: 0x11)
        registry.noteInputSwitch(proArt, previous: 0x0F)
        registry.refresh()

        let detached = try XCTUnwrap(registry.entry(for: proArt.key))
        XCTAssertTrue(detached.isDetached)
        XCTAssertEqual(detached.returnInput, 0x0F)
        XCTAssertEqual(detached.state.status, .onOtherSource)
        XCTAssertEqual(registry.monitors.count, 3)
        XCTAssertEqual(registry.monitors.last?.key, proArt.key)

        // Retour : la file conservée envoie la source, l'écran réapparaît à l'énumération suivante.
        try await registry.setInput(detached, code: 0x0F)
        registry.refresh()
        XCTAssertEqual(registry.entry(for: proArt.key)?.isDetached, false)
    }

    func testMonitorUnpluggedWithoutSwitchIsForgotten() {
        let backend = FakeDdcBackend.makeDefault()
        let registry = MonitorRegistry(backend: backend, cache: nil, timing: timing, log: Log(enabled: false))
        registry.refresh()
        backend.monitors[1].connected = false
        registry.refresh()
        XCTAssertEqual(registry.monitors.count, 2)
        XCTAssertNil(registry.entry(for: MonitorKey(manufacturer: "GSM", productCode: "5B7F", serial: "FAKE000002")))
    }

    func testEdidMatchesCoreGraphicsNumbers() {
        let edid = EdidInfo(manufacturer: "AUS", productCode: "2762", serial: "KB1", productName: "PA27A", numericSerial: 42)
        XCTAssertEqual(edid.vendorNumber, 0x06B3)
        XCTAssertEqual(edid.productId, 0x2762)
        XCTAssertTrue(edid.matches(vendor: 0x06B3, model: 0x2762, serial: 42))
        XCTAssertTrue(edid.matches(vendor: 0x06B3, model: 0x2762, serial: 0))
        XCTAssertFalse(edid.matches(vendor: 0x06B3, model: 0x2762, serial: 7))
        XCTAssertFalse(edid.matches(vendor: 0x1E6D, model: 0x2762, serial: 42))
    }
}

final class CliRelayTests: XCTestCase {
    func testCommandGoesThroughTheSocket() async throws {
        let path = "/tmp/sp-\(UInt32.random(in: 0...UInt32.max)).sock"
        let server = CliRelayServer(path: path, log: Log(enabled: false)) { args in
            CliRelay.Response(stdout: "reçu : \(args.joined(separator: " "))\n", stderr: "", exitCode: 2)
        }
        try server.start()
        defer { server.stop() }

        let response = await Task.detached { CliRelay.send(["brightness", "ProArt", "+10"], path: path, timeout: 5) }.value
        XCTAssertEqual(response, CliRelay.Response(stdout: "reçu : brightness ProArt +10\n", stderr: "", exitCode: 2))
    }

    func testNoAppMeansNoRelay() {
        XCTAssertNil(CliRelay.send(["list"], path: "/tmp/sp-absent-\(UUID().uuidString.prefix(8)).sock"))
    }

    func testProfileCommandThroughTheRunner() async throws {
        let backend = FakeDdcBackend.makeDefault()
        var config = try ConfigStore.decode(Data(IdentityAndConfigTests.windowsConfig.utf8))
        config.profiles["Soir"] = ["AUS-27A1-FAKE000001": ProfileTarget(input: "Mac", brightness: 30)]
        var out = ""
        let output = CliOutput(out: { out += $0 }, err: { _ in })
        var timing = DdcTiming()
        timing.minGap = 0
        timing.afterSet = 0
        let code = await CliRunner.run(["profile", "soir"], output: output, config: config, cache: nil, timing: timing) { _ in backend }
        XCTAssertEqual(code, CliRunner.exitOk)
        XCTAssertTrue(out.contains("ok  ProArt : luminosité 30, Mac"), out)
        XCTAssertEqual(backend.monitors[0].values[VcpCodes.inputSource], 0x11)
    }
}
