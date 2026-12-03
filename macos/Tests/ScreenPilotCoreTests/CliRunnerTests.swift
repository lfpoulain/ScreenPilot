import XCTest
@testable import ScreenPilotCore

final class CliRunnerTests: XCTestCase {
    private final class Capture: @unchecked Sendable {
        var out = ""
        var err = ""
        lazy var output = CliOutput(out: { [unowned self] in self.out += $0 }, err: { [unowned self] in self.err += $0 })
    }

    private var timing: DdcTiming {
        var timing = DdcTiming()
        timing.minGap = 0
        timing.afterSet = 0
        timing.retryBackoff = [0, 0, 0]
        return timing
    }

    /// Lance le CLI sur les écrans simulés par défaut, avec la config Windows des tests.
    private func run(_ arguments: [String], backend: FakeDdcBackend = .makeDefault()) async throws -> (Int32, Capture, FakeDdcBackend) {
        let capture = Capture()
        let config = try ConfigStore.decode(Data(IdentityAndConfigTests.windowsConfig.utf8))
        let code = await CliRunner.run(arguments, output: capture.output, config: config, cache: nil, timing: timing) { _ in backend }
        return (code, capture, backend)
    }

    func testListShowsNamesSourcesAndUncontrollableMonitor() async throws {
        let (code, capture, _) = try await run(["list"])
        XCTAssertEqual(code, CliRunner.exitOk)
        XCTAssertTrue(capture.out.contains("ProArt"), capture.out)
        XCTAssertTrue(capture.out.contains("AUS-27A1-FAKE000001"), capture.out)
        XCTAssertTrue(capture.out.contains("PC"), capture.out)
        XCTAssertTrue(capture.out.contains("50/100"), capture.out)
        XCTAssertTrue(capture.out.contains("non pilotable"), capture.out)
    }

    func testListJson() async throws {
        let (code, capture, _) = try await run(["list", "--json"])
        XCTAssertEqual(code, CliRunner.exitOk)
        let rows = try XCTUnwrap(try JSONSerialization.jsonObject(with: Data(capture.out.utf8)) as? [[String: Any]])
        XCTAssertEqual(rows.count, 3)
        XCTAssertEqual(rows[0]["name"] as? String, "ProArt")
        XCTAssertEqual(rows[0]["status"] as? String, "ok")
        XCTAssertEqual((rows[0]["input"] as? [String: Any])?["label"] as? String, "PC")
        XCTAssertEqual(rows[2]["status"] as? String, "noDdc")
    }

    func testInputByCustomName() async throws {
        let (code, capture, backend) = try await run(["input", "ProArt", "Mac"])
        XCTAssertEqual(code, CliRunner.exitOk, capture.err)
        XCTAssertEqual(backend.monitors[0].values[0x60], 0x11)
        XCTAssertTrue(capture.out.contains("ProArt -> Mac"), capture.out)
    }

    func testBrightnessAbsoluteAndRelative() async throws {
        let backend = FakeDdcBackend.makeDefault()
        var (code, capture, _) = try await run(["brightness", "1", "30"], backend: backend)
        XCTAssertEqual(code, CliRunner.exitOk, capture.err)
        XCTAssertEqual(backend.monitors[1].values[0x10], 30)

        (code, capture, _) = try await run(["brightness", "LG HDR 4K", "+15"], backend: backend)
        XCTAssertEqual(code, CliRunner.exitOk, capture.err)
        XCTAssertEqual(backend.monitors[1].values[0x10], 45)

        (code, capture, _) = try await run(["brightness", "1", "-80"], backend: backend)
        XCTAssertEqual(backend.monitors[1].values[0x10], 0)

        (code, capture, _) = try await run(["brightness", "1"], backend: backend)
        XCTAssertTrue(capture.out.contains("luminosité 0/100"), capture.out)
    }

    func testVcpGetAndSet() async throws {
        let (code, capture, backend) = try await run(["vcp", "0", "set", "0x62", "55"])
        XCTAssertEqual(code, CliRunner.exitOk, capture.err)
        XCTAssertEqual(backend.monitors[0].values[0x62], 55)
        XCTAssertTrue(capture.out.contains("VCP 0x62 = 55"), capture.out)
    }

    func testCapsJson() async throws {
        let (code, capture, _) = try await run(["caps", "ProArt", "--json"])
        XCTAssertEqual(code, CliRunner.exitOk, capture.err)
        let object = try XCTUnwrap(try JSONSerialization.jsonObject(with: Data(capture.out.utf8)) as? [String: Any])
        XCTAssertEqual(object["model"] as? String, "PA27A")
        XCTAssertEqual((object["vcp"] as? [String: [String]])?["60"], ["0F", "11", "12"])
    }

    func testExitCodes() async throws {
        var (code, capture, _) = try await run(["brightness", "Inconnu", "20"])
        XCTAssertEqual(code, CliRunner.exitMonitorNotFound)
        XCTAssertTrue(capture.err.contains("AUS-27A1-FAKE000001"), capture.err)

        (code, capture, _) = try await run(["brightness", "DELL P2419H", "20"])
        XCTAssertEqual(code, CliRunner.exitNoDdcResponse)

        (code, _, _) = try await run(["brightness", "0", "150"])
        XCTAssertEqual(code, CliRunner.exitInvalidArgument)

        (code, _, _) = try await run(["input", "0", "ZZZ"])
        XCTAssertEqual(code, CliRunner.exitInvalidArgument)

        (code, _, _) = try await run(["vcp", "0", "get", "100"])
        XCTAssertEqual(code, CliRunner.exitInvalidArgument)

        (code, _, _) = try await run(["frobnicate"])
        XCTAssertEqual(code, CliRunner.exitInvalidArgument)

        (code, capture, _) = try await run(["--help"])
        XCTAssertEqual(code, CliRunner.exitOk)
        XCTAssertTrue(capture.out.contains("screenpilot list"))
    }
}
