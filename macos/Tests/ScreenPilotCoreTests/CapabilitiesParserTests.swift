import XCTest
@testable import ScreenPilotCore

final class CapabilitiesParserTests: XCTestCase {
    // Chaînes réelles relevées sur le poste de dev (ASUS PA27A, ViewSonic VX3276-QHD).
    static let pa27a = "(prot(monitor) type(LCD)model(PA27A) cmds(01 02 03 07 0C F3) vcp(02 04 05 08 10 12 14(04 05 08) 16 18 1A 52 60(0F 10 11 12 13) 62 8D(01 02) AC AE B6 C6 C8 CC(01 02 03 04 05 06 07 08 09 0A 0C 0D 11 12 14 1A 1E 1F 23 30 31) D6(01 05) DF )mccs_ver(2.2)asset_eep(32)mpu(01)mswhql(1))"
    static let vx3276 = "(prot(monitor)type(LCD)model(RTK)cmds(01 02 03 07 0C E3 F3)vcp(02 04 05 06 08 0B 0C 10 12 14(01 08 06 05 04 0B)  16 18 1A 52 60(0F 10 11 12) 87 AC AE B2 B6 C6 C8 CA CC(03 04 0a 0c 05 01 06 07 16 09 02 0d) D6(01 04 05) DF FD FF)mswhql(1)asset_eep(40)mccs_ver(2.2))"

    func testPa27aRealStringListsFiveInputsAndCoreCodes() {
        let caps = CapabilitiesParser.parse(Self.pa27a)
        XCTAssertEqual(caps.model, "PA27A")
        XCTAssertEqual(caps.type, "LCD")
        XCTAssertEqual(caps.mccsVersion, "2.2")
        XCTAssertEqual(caps.inputSources, [0x0F, 0x10, 0x11, 0x12, 0x13])
        XCTAssertTrue(caps.supports(VcpCodes.brightness))
        XCTAssertTrue(caps.supports(VcpCodes.contrast))
        XCTAssertTrue(caps.supports(VcpCodes.volume))
        XCTAssertEqual(caps.vcp[VcpCodes.powerMode], [0x01, 0x05])
        XCTAssertEqual(caps.vcp[VcpCodes.brightness], [])
        XCTAssertEqual(caps.vcp[0xCC]?.count, 21)
    }

    func testVx3276RealStringWithLowercaseHexAndDoubleSpaces() {
        let caps = CapabilitiesParser.parse(Self.vx3276)
        XCTAssertEqual(caps.model, "RTK")
        XCTAssertEqual(caps.inputSources, [0x0F, 0x10, 0x11, 0x12])
        XCTAssertTrue(caps.vcp[0xCC]?.contains(0x0A) == true)
        XCTAssertTrue(caps.vcp[0xCC]?.contains(0x0C) == true)
        XCTAssertTrue(caps.supports(0xFF))
    }

    func testCodesWithoutSpacesAreSplitInPairs() {
        let caps = CapabilitiesParser.parse("(model(X)vcp(1012 60(0F1011)D6(0104)))")
        XCTAssertTrue(caps.supports(0x10))
        XCTAssertTrue(caps.supports(0x12))
        XCTAssertEqual(caps.inputSources, [0x0F, 0x10, 0x11])
        XCTAssertEqual(caps.vcp[0xD6], [0x01, 0x04])
    }

    func testTruncatedStringKeepsWhatWasRead() {
        let caps = CapabilitiesParser.parse("(prot(monitor)model(Trunc)vcp(10 12 60(0F 11")
        XCTAssertEqual(caps.model, "Trunc")
        XCTAssertTrue(caps.supports(0x10))
        XCTAssertEqual(caps.inputSources, [0x0F, 0x11])
    }

    func testNestedGroupsInValuesAreIgnored() {
        let caps = CapabilitiesParser.parse("(vcp(60(0F (AA BB) 11) 10))")
        XCTAssertEqual(caps.inputSources, [0x0F, 0x11])
        XCTAssertTrue(caps.supports(0x10))
    }

    func testMissingOuterParensAndTrailingNullsAreTolerated() {
        let caps = CapabilitiesParser.parse("model(Y)vcp(10 60(01 03))\0\0")
        XCTAssertEqual(caps.model, "Y")
        XCTAssertEqual(caps.inputSources, [0x01, 0x03])
        XCTAssertFalse(caps.raw.contains("\0"))
    }

    func testGarbageGivesEmptyCapabilities() {
        let caps = CapabilitiesParser.parse("???")
        XCTAssertNil(caps.model)
        XCTAssertTrue(caps.vcp.isEmpty)
        XCTAssertTrue(caps.inputSources.isEmpty)
    }

    func testRepeatedVcpKeyIsMerged() {
        let caps = CapabilitiesParser.parse("(vcp(10 12)vcp(60(11 12)))")
        XCTAssertTrue(caps.supports(0x10))
        XCTAssertEqual(caps.inputSources, [0x11, 0x12])
    }
}
