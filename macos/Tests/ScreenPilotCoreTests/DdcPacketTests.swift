import XCTest
@testable import ScreenPilotCore

final class DdcPacketTests: XCTestCase {
    /// Réponse de l'écran avec sa somme de contrôle (0x50 ^ tous les octets).
    private func reply(_ bytes: [UInt8]) -> [UInt8] {
        bytes + [DdcPacket.checksum(0x50, bytes)]
    }

    func testGetVcpRequest() {
        // 0x6E ^ 0x82 ^ 0x01 ^ 0x10 = 0xFD
        XCTAssertEqual(DdcPacket.getVcpRequest(0x10), [0x82, 0x01, 0x10, 0xFD])
    }

    func testSetVcpRequestCarriesSixteenBitValue() {
        let packet = DdcPacket.setVcpRequest(0x60, value: 0x0111)
        XCTAssertEqual(Array(packet.prefix(5)), [0x84, 0x03, 0x60, 0x01, 0x11])
        XCTAssertEqual(packet[5], 0x6E ^ 0x51 ^ 0x84 ^ 0x03 ^ 0x60 ^ 0x01 ^ 0x11)
    }

    func testCapabilitiesRequestCarriesOffset() {
        let packet = DdcPacket.capabilitiesRequest(offset: 0x0120)
        XCTAssertEqual(Array(packet.prefix(4)), [0x83, 0xF3, 0x01, 0x20])
        XCTAssertEqual(packet[4], 0x6E ^ 0x51 ^ 0x83 ^ 0xF3 ^ 0x01 ^ 0x20)
    }

    func testVcpReplyIsDecoded() throws {
        let value = try DdcPacket.parseVcpReply(reply([0x6E, 0x88, 0x02, 0x00, 0x10, 0x00, 0x00, 0x64, 0x00, 0x32]), code: 0x10)
        XCTAssertEqual(value, VcpValue(current: 50, maximum: 100, codeType: 0))
    }

    func testVcpReplyKeepsHighByteOfInput() throws {
        let value = try DdcPacket.parseVcpReply(reply([0x6E, 0x88, 0x02, 0x00, 0x60, 0x01, 0x00, 0x14, 0x01, 0x0F]), code: 0x60)
        XCTAssertEqual(value.current, 0x010F)
        XCTAssertEqual(value.maximum, 0x14)
    }

    func testBadChecksumIsRejected() {
        var bytes = reply([0x6E, 0x88, 0x02, 0x00, 0x10, 0x00, 0x00, 0x64, 0x00, 0x32])
        bytes[10] ^= 0xFF
        XCTAssertThrowsError(try DdcPacket.parseVcpReply(bytes, code: 0x10)) { error in
            guard case DdcError.invalidReply = error else { return XCTFail("\(error)") }
        }
    }

    func testReplyForAnotherCodeIsRejected() {
        XCTAssertThrowsError(try DdcPacket.parseVcpReply(reply([0x6E, 0x88, 0x02, 0x00, 0x12, 0x00, 0x00, 0x64, 0x00, 0x32]), code: 0x10))
    }

    func testUnsupportedCodeIsReported() {
        XCTAssertThrowsError(try DdcPacket.parseVcpReply(reply([0x6E, 0x88, 0x02, 0x01, 0xE0, 0x00, 0x00, 0x00, 0x00, 0x00]), code: 0xE0)) { error in
            XCTAssertEqual(error as? DdcError, .unsupported(0xE0))
        }
    }

    func testShortReplyIsRejected() {
        XCTAssertThrowsError(try DdcPacket.parseVcpReply([0x6E, 0x88], code: 0x10))
    }

    func testCapabilitiesFragmentIsDecoded() throws {
        let data = Array("(prot(monitor)".utf8)
        let frame: [UInt8] = [0x6E, 0x80 | UInt8(3 + data.count), 0xE3, 0x00, 0x20] + data
        var bytes = reply(frame)
        bytes += [UInt8](repeating: 0, count: DdcPacket.capabilitiesReplyLength - bytes.count)
        XCTAssertEqual(try DdcPacket.parseCapabilitiesReply(bytes, offset: 0x20), data)
    }

    func testEmptyCapabilitiesFragmentEndsTheString() throws {
        let bytes = reply([0x6E, 0x83, 0xE3, 0x01, 0x00]) + [UInt8](repeating: 0, count: 10)
        XCTAssertEqual(try DdcPacket.parseCapabilitiesReply(bytes, offset: 0x100), [])
    }

    func testCapabilitiesFragmentAtWrongOffsetIsRejected() {
        let bytes = reply([0x6E, 0x84, 0xE3, 0x00, 0x00, 0x41]) + [UInt8](repeating: 0, count: 10)
        XCTAssertThrowsError(try DdcPacket.parseCapabilitiesReply(bytes, offset: 0x20))
    }
}
