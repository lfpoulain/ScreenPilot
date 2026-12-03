import XCTest
@testable import ScreenPilotCore

final class IdentityAndConfigTests: XCTestCase {
    func testKeyMatchesWindowsFormat() {
        let key = MonitorKey.from(edid: EdidInfo(manufacturer: "aus", productCode: "2760", serial: "M1LMQS123456", productName: "PA27A"), index: 0)
        XCTAssertEqual(key.description, "AUS-2760-M1LMQS123456")
    }

    func testKeyWithoutSerialUsesPort() {
        let key = MonitorKey.from(edid: EdidInfo(manufacturer: "GSM", productCode: "5B7F", serial: "0", productName: "LG"), index: 2)
        XCTAssertEqual(key.description, "GSM-5B7F-PORT2")
    }

    func testKeyCleansSeparatorsAndOddCharacters() {
        let key = MonitorKey.from(edid: EdidInfo(manufacturer: "DEL", productCode: "A0C4", serial: "AB-12 é", productName: ""), index: 0)
        XCTAssertEqual(key.serial, "AB_12__")
    }

    func testKeyWithoutEdid() {
        XCTAssertEqual(MonitorKey.from(edid: nil, index: 1).description, "UNK-0000-PORT1")
    }

    func testKeyParse() {
        XCTAssertEqual(MonitorKey.parse("AUS-2760-ABC-1"), MonitorKey(manufacturer: "AUS", productCode: "2760", serial: "ABC-1"))
        XCTAssertNil(MonitorKey.parse("AUS-2760"))
        XCTAssertNil(MonitorKey.parse("--"))
    }

    func testInputSourcesParse() {
        XCTAssertEqual(InputSources.parse("hdmi1"), 0x11)
        XCTAssertEqual(InputSources.parse("0x0f"), 0x0F)
        XCTAssertEqual(InputSources.parse("11"), 0x11)
        XCTAssertEqual(InputSources.parse("F"), 0x0F)
        XCTAssertNil(InputSources.parse("123"))
        XCTAssertNil(InputSources.parse("ZZ"))
        XCTAssertNil(InputSources.parse(""))
        XCTAssertEqual(InputSources.display(0x11), "HDMI1 (11)")
        XCTAssertEqual(InputSources.display(0x1B), "0x1B")
    }

    /// Fichier tel que l'écrit ScreenPilot Windows.
    static let windowsConfig = """
    {
      "schemaVersion": 3,
      "monitors": {
        "AUS-27A1-FAKE000001": {
          "name": "ProArt",
          "inputs": { "0F": "PC", "11": { "name": "Mac", "hidden": false }, "13": { "hidden": true }, "1B": { "name": "Switch", "manual": true } },
          "autoRevertSeconds": 10,
          "brightnessMin": 5,
          "brightnessMax": 100
        }
      },
      "profiles": { "Soir": { "AUS-27A1-FAKE000001": { "input": "0F", "brightness": 30 } } },
      "brightness": { "step": 5, "fineStep": 1, "acceleration": true, "target": "underCursor", "wheel": { "enabled": true, "modifiers": "Ctrl+Alt", "trayIcon": true } },
      "hotkeys": { "Ctrl+Alt+P": "profiles" },
      "flyout": { "proportional": true },
      "language": "fr",
      "futureField": 42
    }
    """

    func testWindowsConfigIsRead() throws {
        let config = try ConfigStore.decode(Data(Self.windowsConfig.utf8))
        let key = MonitorKey(manufacturer: "AUS", productCode: "27A1", serial: "FAKE000001")
        let monitor = try XCTUnwrap(config.monitor(key))
        XCTAssertEqual(monitor.name, "ProArt")
        XCTAssertEqual(monitor.input(0x0F)?.name, "PC")
        XCTAssertEqual(monitor.input(0x11)?.name, "Mac")
        XCTAssertEqual(monitor.input(0x13)?.hidden, true)
        XCTAssertEqual(monitor.input(0x1B)?.manual, true)
        XCTAssertEqual(monitor.autoRevertSeconds, 10)
        XCTAssertEqual(config.profiles["Soir"]?["AUS-27A1-FAKE000001"], ProfileTarget(input: "0F", brightness: 30))
        XCTAssertTrue(config.flyout.proportional)
        XCTAssertEqual(config.hotkeys, ["Ctrl+Alt+P": "profiles"])
    }

    func testMissingFieldsTakeDefaults() throws {
        let config = try ConfigStore.decode(Data(#"{"monitors": {"X-Y-Z": {}}}"#.utf8))
        XCTAssertEqual(config.brightness.step, 5)
        XCTAssertEqual(config.hotkeys, AppConfig.defaultHotkeys)
        XCTAssertEqual(config.monitors["X-Y-Z"]?.brightnessMin, 5)
        XCTAssertNil(config.monitors["X-Y-Z"]?.autoRevertSeconds)
    }

    func testMonitorKeyLookupIgnoresCase() throws {
        let config = try ConfigStore.decode(Data(#"{"monitors": {"aus-27a1-fake000001": {"name": "ProArt"}}}"#.utf8))
        XCTAssertEqual(config.monitor(MonitorKey(manufacturer: "AUS", productCode: "27A1", serial: "FAKE000001"))?.name, "ProArt")
    }

    func testInputsAreWrittenLikeWindows() throws {
        var config = AppConfig()
        var monitor = MonitorConfig()
        monitor.inputs = ["0F": InputConfig(name: "PC"), "13": InputConfig(hidden: true)]
        config.monitors["K-0-1"] = monitor
        let text = String(decoding: try ConfigStore.encode(config), as: UTF8.self)
        XCTAssertTrue(text.contains(#""0F" : "PC""#), text)
        XCTAssertTrue(text.contains(#""hidden" : true"#), text)
        XCTAssertEqual(try ConfigStore.decode(Data(text.utf8)), config)
    }

    func testDisplayNamesUseCustomNamesThenMccs() throws {
        let config = try ConfigStore.decode(Data(Self.windowsConfig.utf8))
        let key = MonitorKey(manufacturer: "AUS", productCode: "27A1", serial: "FAKE000001")
        XCTAssertEqual(DisplayNames.monitorName(config, key: key, edidName: "PA27A"), "ProArt")
        XCTAssertEqual(DisplayNames.inputLabel(config, key: key, code: 0x0F), "PC")
        XCTAssertEqual(DisplayNames.inputLabel(config, key: key, code: 0x12), "HDMI2 (12)")

        let visible = DisplayNames.inputs(config, key: key, announced: [0x0F, 0x11, 0x13], includeHidden: false)
        XCTAssertEqual(visible.map(\.code), [0x0F, 0x11, 0x1B])
        XCTAssertEqual(visible.map(\.label), ["PC", "Mac", "Switch"])

        XCTAssertEqual(DisplayNames.resolveInput(config, key: key, text: "mac"), 0x11)
        XCTAssertEqual(DisplayNames.resolveInput(config, key: key, text: "HDMI2"), 0x12)
        XCTAssertNil(DisplayNames.resolveInput(config, key: key, text: "Inconnue"))
    }
}
