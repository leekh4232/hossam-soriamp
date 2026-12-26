import Foundation

public enum TextDecoding {
    /// 한국어 윈도우 인코딩(CP949, EUC-KR 확장)
    public static let cp949 = String.Encoding(rawValue: CFStringConvertEncodingToNSStringEncoding(
        CFStringEncoding(CFStringEncodings.dosKorean.rawValue)))

    /// 인코딩 표시가 없는 바이트열을 읽음. 예전 한국어 mp3 태그는 대부분 CP949라서
    /// UTF-8 → CP949 → Latin-1 순서로 시도함
    public static func decodeLegacy(_ bytes: [UInt8]) -> String {
        var b = bytes
        while let last = b.last, last == 0 || last == 0x20 { b.removeLast() }
        if let nul = b.firstIndex(of: 0) { b = Array(b[..<nul]) }
        if b.isEmpty { return "" }
        if b.allSatisfy({ $0 < 0x80 }) { return String(decoding: b, as: UTF8.self) }
        if let s = String(bytes: b, encoding: .utf8) { return s }
        if let s = String(bytes: b, encoding: cp949) { return s }
        return String(bytes: b, encoding: .isoLatin1) ?? ""
    }

    /// 텍스트 파일(재생목록, 스킨 설정)을 읽음
    public static func decodeFile(_ data: Data) -> String {
        // 윈도우 메모장의 「유니코드」로 저장한 파일. BOM을 보고 바이트 순서를 정함
        if data.starts(with: [0xFF, 0xFE]) || data.starts(with: [0xFE, 0xFF]), let s = String(data: data, encoding: .utf16) { return s }
        if let s = String(data: data, encoding: .utf8) {
            return s.hasPrefix("\u{FEFF}") ? String(s.dropFirst()) : s
        }
        if let s = String(data: data, encoding: cp949) { return s }
        return String(data: data, encoding: .isoLatin1) ?? ""
    }
}
