import XCTest
@testable import ScreenPilotCore

final class ProportionalLinkTests: XCTestCase {
    private func rounded(_ targets: [String: Double]) -> [String: Double] {
        targets.mapValues { $0.rounded() }
    }

    func testKeepsRatiosAfterManyGesturesThroughTheLimits() {
        let link = ProportionalLink<String>()
        var current: [String: Double] = ["a": 20, "b": 60]
        // Allers-retours jusqu'aux butées, en repartant à chaque fois des valeurs arrondies.
        for position in [100.0, 2, 0, 75, 100, 1, 40] {
            current = rounded(link.targets(current: current, percent: position))
        }
        XCTAssertEqual(current["a"], 20)
        XCTAssertEqual(current["b"], 60)
    }

    func testClampsToTheLimitsWithoutLosingTheRatio() {
        let link = ProportionalLink<String>()
        let high = link.targets(current: ["a": 30, "b": 60], percent: 90)
        XCTAssertEqual(high["a"]!, 60, accuracy: 0.001)
        XCTAssertEqual(high["b"]!, 100, accuracy: 0.001)

        let zero = link.targets(current: high, percent: 0)
        XCTAssertEqual(zero.values.max(), 0)

        let back = link.targets(current: zero, percent: 45)
        XCTAssertEqual(back["a"]!, 30, accuracy: 0.001)
        XCTAssertEqual(back["b"]!, 60, accuracy: 0.001)
    }

    func testResetTakesTheNewProportions() {
        let link = ProportionalLink<String>()
        _ = link.targets(current: ["a": 20, "b": 60], percent: 40)
        link.reset()
        let targets = link.targets(current: ["a": 50, "b": 50], percent: 80)
        XCTAssertEqual(targets["a"]!, 80, accuracy: 0.001)
        XCTAssertEqual(targets["b"]!, 80, accuracy: 0.001)
    }

    func testNewMonitorTakesNewProportions() {
        let link = ProportionalLink<String>()
        _ = link.targets(current: ["a": 20, "b": 60], percent: 40)
        let targets = link.targets(current: ["a": 20, "b": 60, "c": 40], percent: 40)
        XCTAssertEqual(targets["a"]!, 20, accuracy: 0.001)
        XCTAssertEqual(targets["c"]!, 40, accuracy: 0.001)
    }

    func testAllAtZeroMoveTogether() {
        let link = ProportionalLink<String>()
        let targets = link.targets(current: ["a": 0, "b": 0], percent: 30)
        XCTAssertEqual(targets["a"], 30)
        XCTAssertEqual(targets["b"], 30)
    }

    func testConfigUpdateWritesAtomicallyAndReloads() throws {
        let url = FileManager.default.temporaryDirectory
            .appendingPathComponent(UUID().uuidString, isDirectory: true)
            .appendingPathComponent("config.json")
        defer { try? FileManager.default.removeItem(at: url.deletingLastPathComponent()) }

        let store = ConfigStore(url: url)
        XCTAssertFalse(store.current.flyout.proportional)
        XCTAssertNil(store.update { $0.flyout.proportional = true })

        let reloaded = ConfigStore(url: url)
        XCTAssertTrue(reloaded.current.flyout.proportional)
        XCTAssertNil(reloaded.loadError)
    }

    func testLiveBrightnessUpdatesStateAndCoalescesWrites() async throws {
        let backend = FakeDdcBackend.makeDefault()
        var timing = DdcTiming()
        timing.minGap = 0
        timing.afterSet = 0
        let registry = MonitorRegistry(backend: backend, cache: nil, timing: timing, log: Log(enabled: false))
        registry.refresh()
        let entry = registry.monitors[0]
        try await registry.readState(entry)

        for percent in stride(from: 10.0, through: 90, by: 10) {
            let state = registry.setBrightnessLive(entry, percent: percent)
            XCTAssertEqual(state.brightness, Int(percent))
        }
        // La dernière valeur finit par être écrite.
        try await entry.queue.setCoalesced(VcpCodes.brightness, value: 90)
        XCTAssertEqual(backend.monitors[0].values[VcpCodes.brightness], 90)
        XCTAssertLessThan(backend.monitors[0].writes.count, 9)
    }
}
