import XCTest
@testable import ScreenPilotCore

final class MonitorQueueTests: XCTestCase {
    private var fastTiming: DdcTiming {
        var timing = DdcTiming()
        timing.minGap = 0
        timing.afterSet = 0
        timing.coalesceInterval = 0.1
        timing.retryBackoff = [0.01, 0.01, 0.01]
        return timing
    }

    private func makeQueue(_ monitor: FakeDdcBackend.FakeMonitor, delay: TimeInterval = 0, timing: DdcTiming? = nil) -> (MonitorQueue, FakeDdcBackend) {
        let backend = FakeDdcBackend(monitors: [monitor], delay: delay)
        let physical = backend.enumerate()[0]
        return (MonitorQueue(backend: backend, physical: physical, label: "test", timing: timing ?? fastTiming, log: Log(enabled: false)), backend)
    }

    private func fake(values: [UInt8: UInt32] = [0x10: 50]) -> FakeDdcBackend.FakeMonitor {
        FakeDdcBackend.FakeMonitor(edid: EdidInfo(manufacturer: "AUS", productCode: "27A1", serial: "T1", productName: "Test"), capabilities: "(vcp(10))", values: values)
    }

    func testReadAndWrite() async throws {
        let monitor = fake()
        let (queue, _) = makeQueue(monitor)
        defer { queue.stop() }
        try await queue.setVcp(0x10, value: 70)
        let value = try await queue.getVcp(0x10)
        XCTAssertEqual(value.current, 70)
    }

    func testRetriesThenSucceeds() async throws {
        let monitor = fake()
        monitor.failuresBeforeSuccess = 3
        let (queue, _) = makeQueue(monitor)
        defer { queue.stop() }
        let value = try await queue.getVcp(0x10)
        XCTAssertEqual(value.current, 50)
    }

    func testGivesUpAfterFourAttempts() async {
        let monitor = fake()
        monitor.failuresBeforeSuccess = 4
        let (queue, _) = makeQueue(monitor)
        defer { queue.stop() }
        do {
            _ = try await queue.getVcp(0x10)
            XCTFail("la lecture aurait dû échouer")
        } catch {
            XCTAssertEqual(error as? DdcError, .noResponse("échec simulé"))
        }
        // La commande suivante repart de zéro.
        let value = try? await queue.getVcp(0x10)
        XCTAssertEqual(value?.current, 50)
    }

    func testUnsupportedCodeIsNotRetried() async {
        let monitor = fake()
        let (queue, _) = makeQueue(monitor, delay: 0.05)
        defer { queue.stop() }
        let start = Date()
        do {
            _ = try await queue.getVcp(0xE0)
            XCTFail("la lecture aurait dû échouer")
        } catch {
            XCTAssertEqual(error as? DdcError, .unsupported(0xE0))
        }
        XCTAssertLessThan(Date().timeIntervalSince(start), 0.15)
    }

    func testCommandsRunInOrder() async throws {
        let monitor = fake()
        let (queue, _) = makeQueue(monitor)
        defer { queue.stop() }
        async let a: Void = queue.setVcp(0x10, value: 10)
        async let b: Void = queue.setVcp(0x10, value: 20)
        _ = try await (a, b)
        try await queue.setVcp(0x10, value: 30)
        XCTAssertEqual(monitor.writes.last?.value, 30)
    }

    func testMinimumGapBetweenCommands() async throws {
        var timing = fastTiming
        timing.minGap = 0.05
        let (queue, _) = makeQueue(fake(), timing: timing)
        defer { queue.stop() }
        let start = Date()
        for _ in 0..<4 { _ = try await queue.getVcp(0x10) }
        // Trois intervalles imposés entre quatre lectures.
        XCTAssertGreaterThanOrEqual(Date().timeIntervalSince(start), 0.15)
    }

    func testCoalescedWritesKeepOnlyTheLatestValue() async {
        let monitor = fake()
        let (queue, _) = makeQueue(monitor, delay: 0.02)
        defer { queue.stop() }

        let done = expectation(description: "écritures")
        done.expectedFulfillmentCount = 50
        let start = Date()
        for value in 1...50 {
            queue.setCoalesced(0x10, value: UInt32(value)) { _ in done.fulfill() }
            Thread.sleep(forTimeInterval: 0.005)
        }
        await fulfillment(of: [done], timeout: 5)

        let writes = monitor.writes.filter { $0.code == 0x10 }
        XCTAssertEqual(writes.last?.value, 50)
        // Au plus une écriture par intervalle de 100 ms (+ la première et une de marge), quelle que soit la machine.
        let bound = Int(Date().timeIntervalSince(start) / 0.1) + 2
        XCTAssertLessThanOrEqual(writes.count, bound)
        XCTAssertLessThan(writes.count, 50)
    }

    func testStopFailsPendingCommands() async {
        let (queue, _) = makeQueue(fake(), delay: 0.1)
        let first = Task { try await queue.getVcp(0x10) }
        try? await Task.sleep(nanoseconds: 20_000_000)
        let second = Task { try await queue.getVcp(0x10) }
        try? await Task.sleep(nanoseconds: 20_000_000)
        queue.stop()
        _ = try? await first.value
        do {
            _ = try await second.value
            XCTFail("la commande en attente aurait dû échouer")
        } catch {
            XCTAssertEqual(error as? DdcError, .cancelled)
        }
    }
}
