import Foundation

public struct TagInfo: Equatable {
    public var title = ""
    public var artist = ""
    public var album = ""
    public var year = ""
    public var comment = ""
    public var genre = ""
    public var track = ""

    public init() {}

    public var isEmpty: Bool {
        [title, artist, album, year, comment, genre, track].allSatisfy { $0.isEmpty }
    }

    /// 비어 있는 칸만 other로 채움
    public func filling(from other: TagInfo) -> TagInfo {
        var r = self
        if r.title.isEmpty { r.title = other.title }
        if r.artist.isEmpty { r.artist = other.artist }
        if r.album.isEmpty { r.album = other.album }
        if r.year.isEmpty { r.year = other.year }
        if r.comment.isEmpty { r.comment = other.comment }
        if r.genre.isEmpty { r.genre = other.genre }
        if r.track.isEmpty { r.track = other.track }
        return r
    }
}

/// mp3의 ID3v1·ID3v2(2.2/2.3/2.4) 태그 읽기와 ID3v2 쓰기
/// 쓸 때 앨범 그림(APIC) 같은 다른 프레임은 그대로 남김
public enum ID3 {
    public enum WriteError: Error {
        case unreadable
    }

    struct RawFrame {
        var id: String
        var flags: [UInt8]
        var content: [UInt8]
    }

    struct V2Tag {
        var major: UInt8
        var totalLength: Int      // 헤더·꼬리 포함, 파일 맨 앞에서 차지하는 길이
        var frames: [RawFrame]
        var info: TagInfo
    }

    public static let genres = [
        "Blues", "Classic Rock", "Country", "Dance", "Disco", "Funk", "Grunge", "Hip-Hop", "Jazz", "Metal",
        "New Age", "Oldies", "Other", "Pop", "R&B", "Rap", "Reggae", "Rock", "Techno", "Industrial",
        "Alternative", "Ska", "Death Metal", "Pranks", "Soundtrack", "Euro-Techno", "Ambient", "Trip-Hop",
        "Vocal", "Jazz+Funk", "Fusion", "Trance", "Classical", "Instrumental", "Acid", "House", "Game",
        "Sound Clip", "Gospel", "Noise", "AlternRock", "Bass", "Soul", "Punk", "Space", "Meditative",
        "Instrumental Pop", "Instrumental Rock", "Ethnic", "Gothic", "Darkwave", "Techno-Industrial",
        "Electronic", "Pop-Folk", "Eurodance", "Dream", "Southern Rock", "Comedy", "Cult", "Gangsta", "Top 40",
        "Christian Rap", "Pop/Funk", "Jungle", "Native American", "Cabaret", "New Wave", "Psychadelic", "Rave",
        "Showtunes", "Trailer", "Lo-Fi", "Tribal", "Acid Punk", "Acid Jazz", "Polka", "Retro", "Musical",
        "Rock & Roll", "Hard Rock",
    ]

    // MARK: 읽기

    public static func read(url: URL) -> TagInfo? {
        guard let data = try? Data(contentsOf: url, options: .alwaysMapped) else { return nil }
        let v2 = readV2(data)?.info ?? TagInfo()
        let v1 = readV1(data) ?? TagInfo()
        let merged = v2.filling(from: v1)
        return merged.isEmpty ? nil : merged
    }

    /// 사용자 정의 글(TXXX, 예: REPLAYGAIN_TRACK_GAIN)과 가사(USLT)
    public static func extras(url: URL) -> (userText: [String: String], lyrics: String?) {
        guard let data = try? Data(contentsOf: url, options: .alwaysMapped), let tag = readV2(data) else { return ([:], nil) }
        return extras(tag.frames)
    }

    static func extras(_ frames: [RawFrame]) -> (userText: [String: String], lyrics: String?) {
        var text: [String: String] = [:]
        var lyrics: String?
        for f in frames {
            switch f.id {
            case "TXXX", "TXX":
                if let (k, v) = decodeUserText(f.content), !k.isEmpty { text[k] = v }
            case "USLT", "ULT":
                if lyrics == nil {
                    let s = decodeComment(f.content).trimmingCharacters(in: .whitespacesAndNewlines)
                    if !s.isEmpty { lyrics = s }
                }
            default: break
            }
        }
        return (text, lyrics)
    }

    /// 인코딩 1바이트 + 설명 + 값
    static func decodeUserText(_ content: [UInt8]) -> (String, String)? {
        guard content.count > 1 else { return nil }
        let enc = content[0]
        let rest = Array(content[1...])
        let wide = enc == 1 || enc == 2
        var i = 0
        if wide {
            while i + 1 < rest.count && !(rest[i] == 0 && rest[i + 1] == 0) { i += 2 }
        } else {
            while i < rest.count && rest[i] != 0 { i += 1 }
        }
        let key = decodeString(Array(rest[..<i]), encoding: enc)
        let start = min(rest.count, i + (wide ? 2 : 1))
        // UTF-16 값은 BOM이 따로 붙으므로 설명과 따로 풂
        return (key, decodeString(Array(rest[start...]), encoding: enc))
    }

    public static func readV1(_ data: Data) -> TagInfo? {
        guard data.count >= 128 else { return nil }
        let b = [UInt8](data.suffix(128))
        guard b[0] == 0x54, b[1] == 0x41, b[2] == 0x47 else { return nil }  // "TAG"
        func field(_ start: Int, _ len: Int) -> String {
            TextDecoding.decodeLegacy(Array(b[start..<(start + len)]))
        }
        var t = TagInfo()
        t.title = field(3, 30)
        t.artist = field(33, 30)
        t.album = field(63, 30)
        t.year = field(93, 4)
        // ID3v1.1: 설명 칸 29번째 바이트가 0이면 30번째가 트랙 번호
        if b[125] == 0 && b[126] != 0 {
            t.comment = field(97, 28)
            t.track = String(b[126])
        } else {
            t.comment = field(97, 30)
        }
        if Int(b[127]) < genres.count { t.genre = genres[Int(b[127])] }
        return t
    }

    static func readV2(_ data: Data) -> V2Tag? {
        guard data.count >= 10 else { return nil }
        let h = [UInt8](data.prefix(10))
        guard h[0] == 0x49, h[1] == 0x44, h[2] == 0x33 else { return nil }  // "ID3"
        let major = h[3]
        guard (2...4).contains(major) else { return nil }
        let flags = h[5]
        let size = syncsafe(h[6], h[7], h[8], h[9])
        let footer = (major == 4 && flags & 0x10 != 0) ? 10 : 0
        guard data.count >= 10 + size else { return nil }
        var body = [UInt8](data[10..<(10 + size)])
        if flags & 0x80 != 0 && major < 4 { body = removeUnsync(body) }

        var pos = 0
        if flags & 0x40 != 0 && body.count >= 4 {
            pos = major == 4 ? syncsafe(body[0], body[1], body[2], body[3]) : be32(body, 0) + 4
        }

        var frames: [RawFrame] = []
        var info = TagInfo()
        let headerSize = major == 2 ? 6 : 10
        while pos + headerSize <= body.count {
            if body[pos] == 0 { break }
            let id: String
            let frameSize: Int
            var frameFlags: [UInt8] = []
            if major == 2 {
                id = String(decoding: body[pos..<(pos + 3)], as: UTF8.self)
                frameSize = Int(body[pos + 3]) << 16 | Int(body[pos + 4]) << 8 | Int(body[pos + 5])
            } else {
                id = String(decoding: body[pos..<(pos + 4)], as: UTF8.self)
                frameSize = major == 4
                    ? syncsafe(body[pos + 4], body[pos + 5], body[pos + 6], body[pos + 7])
                    : be32(body, pos + 4)
                frameFlags = [body[pos + 8], body[pos + 9]]
            }
            let start = pos + headerSize
            guard frameSize > 0, start + frameSize <= body.count else { break }
            let content = Array(body[start..<(start + frameSize)])
            frames.append(RawFrame(id: id, flags: frameFlags, content: content))
            apply(id: id, content: content, to: &info)
            pos = start + frameSize
        }
        return V2Tag(major: major, totalLength: 10 + size + footer, frames: frames, info: info)
    }

    private static func apply(id: String, content: [UInt8], to info: inout TagInfo) {
        switch id {
        case "TIT2", "TT2": info.title = decodeText(content)
        case "TPE1", "TP1": info.artist = decodeText(content)
        case "TALB", "TAL": info.album = decodeText(content)
        case "TYER", "TDRC", "TYE":
            if info.year.isEmpty { info.year = String(decodeText(content).prefix(4)) }
        case "TCON", "TCO": info.genre = normalizeGenre(decodeText(content))
        case "TRCK", "TRK": info.track = decodeText(content)
        case "COMM", "COM":
            if info.comment.isEmpty { info.comment = decodeComment(content) }
        default: break
        }
    }

    /// "(13)", "13", "(13)Pop" 같은 숫자 장르를 이름으로 바꿈
    static func normalizeGenre(_ g: String) -> String {
        var s = g
        if s.hasPrefix("("), let close = s.firstIndex(of: ")") {
            let num = s[s.index(after: s.startIndex)..<close]
            let rest = s[s.index(after: close)...]
            if !rest.isEmpty { return String(rest) }
            s = String(num)
        }
        if let n = Int(s), n >= 0, n < genres.count { return genres[n] }
        return s
    }

    static func decodeText(_ content: [UInt8]) -> String {
        guard let enc = content.first else { return "" }
        return decodeString(Array(content.dropFirst()), encoding: enc)
    }

    static func decodeComment(_ content: [UInt8]) -> String {
        guard content.count > 4 else { return "" }
        let enc = content[0]
        let rest = Array(content[4...])  // 인코딩 1바이트 + 언어 3바이트 다음
        let wide = enc == 1 || enc == 2
        var i = 0
        // 설명(description) 문자열을 건너뜀
        if wide {
            while i + 1 < rest.count && !(rest[i] == 0 && rest[i + 1] == 0) { i += 2 }
            i += 2
        } else {
            while i < rest.count && rest[i] != 0 { i += 1 }
            i += 1
        }
        guard i <= rest.count else { return "" }
        return decodeString(Array(rest[i...]), encoding: enc)
    }

    static func decodeString(_ bytes: [UInt8], encoding: UInt8) -> String {
        var s: String
        switch encoding {
        case 1:
            s = String(bytes: trimWideNull(bytes), encoding: .utf16) ?? ""
        case 2:
            s = String(bytes: trimWideNull(bytes), encoding: .utf16BigEndian) ?? ""
        case 3:
            s = String(decoding: bytes.prefix { $0 != 0 }, as: UTF8.self)
        default:
            s = TextDecoding.decodeLegacy(bytes)
        }
        if let nul = s.firstIndex(of: "\0") { s = String(s[..<nul]) }
        return s.trimmingCharacters(in: .whitespaces)
    }

    private static func trimWideNull(_ b: [UInt8]) -> [UInt8] {
        var i = 0
        if b.count >= 2 && ((b[0] == 0xFF && b[1] == 0xFE) || (b[0] == 0xFE && b[1] == 0xFF)) { i = 2 }
        while i + 1 < b.count {
            if b[i] == 0 && b[i + 1] == 0 { return Array(b[..<i]) }
            i += 2
        }
        return b
    }

    // MARK: 쓰기

    /// ID3v2 태그를 새로 쓰고, 파일에 ID3v1 태그가 있으면 그것도 맞춰 고침
    public static func write(_ info: TagInfo, to url: URL) throws {
        guard let data = try? Data(contentsOf: url) else { throw WriteError.unreadable }
        let old = readV2(data)
        // 2.4 태그였으면 2.4로, 그 밖에는 가장 널리 읽히는 2.3으로 씀
        let major: UInt8 = old?.major == 4 ? 4 : 3
        let managed: Set<String> = ["TIT2", "TPE1", "TALB", "TYER", "TDRC", "TCON", "TRCK", "COMM"]
        let kept = (old?.major == 3 || old?.major == 4) ? old!.frames.filter { !managed.contains($0.id) } : []

        var frames: [RawFrame] = []
        func text(_ id: String, _ value: String) {
            guard !value.isEmpty else { return }
            frames.append(RawFrame(id: id, flags: [0, 0], content: encodeText(value, major: major)))
        }
        text("TIT2", info.title)
        text("TPE1", info.artist)
        text("TALB", info.album)
        text(major == 4 ? "TDRC" : "TYER", info.year)
        text("TCON", info.genre)
        text("TRCK", info.track)
        if !info.comment.isEmpty {
            frames.append(RawFrame(id: "COMM", flags: [0, 0], content: encodeComment(info.comment, major: major)))
        }
        frames += kept

        var body: [UInt8] = []
        for f in frames {
            body += Array(f.id.utf8.prefix(4))
            body += major == 4 ? toSyncsafe(f.content.count) : toBE32(f.content.count)
            body += f.flags.count == 2 ? f.flags : [0, 0]
            body += f.content
        }
        body += [UInt8](repeating: 0, count: 1024)  // 다음에 고칠 때 쓸 여유 공간

        var out: [UInt8] = [0x49, 0x44, 0x33, major, 0, 0] + toSyncsafe(body.count) + body
        let audioStart = old?.totalLength ?? 0
        var audio = [UInt8](data[min(audioStart, data.count)...])

        if audio.count >= 128, audio[audio.count - 128] == 0x54, audio[audio.count - 127] == 0x41,
           audio[audio.count - 126] == 0x47 {
            let v1 = buildV1(info, existing: Array(audio.suffix(128)))
            audio.replaceSubrange((audio.count - 128)..., with: v1)
        }
        out += audio
        try Data(out).write(to: url, options: .atomic)
    }

    /// 텍스트 프레임 몇 개만 바꿔 씀(예: TALB·TPE2·TRCK). 값이 비면 그 프레임을 뺌. 다른 프레임은 그대로 둠
    /// 태그가 없거나 2.2 태그면 2.3 태그를 새로 만듦
    public static func setFrames(_ values: [String: String], to url: URL) throws {
        guard let data = try? Data(contentsOf: url) else { throw WriteError.unreadable }
        let old = readV2(data)
        let major: UInt8 = old?.major == 4 ? 4 : 3
        var frames = (old?.major == 3 || old?.major == 4) ? old!.frames.filter { values[$0.id] == nil } : []
        var at = 0
        for key in values.keys.sorted() {
            guard let value = values[key], !value.isEmpty else { continue }
            frames.insert(RawFrame(id: key, flags: [0, 0], content: encodeText(value, major: major)), at: at)
            at += 1
        }
        var body: [UInt8] = []
        for f in frames {
            body += Array(f.id.utf8.prefix(4))
            body += major == 4 ? toSyncsafe(f.content.count) : toBE32(f.content.count)
            body += f.flags.count == 2 ? f.flags : [0, 0]
            body += f.content
        }
        body += [UInt8](repeating: 0, count: 1024)
        var out: [UInt8] = [0x49, 0x44, 0x33, major, 0, 0] + toSyncsafe(body.count) + body
        out += [UInt8](data[min(old?.totalLength ?? 0, data.count)...])
        try Data(out).write(to: url, options: .atomic)
    }

    /// 프레임 하나의 텍스트(없으면 "")
    public static func frameText(_ id: String, in url: URL) -> String {
        guard let data = try? Data(contentsOf: url, options: .alwaysMapped),
              let f = readV2(data)?.frames.first(where: { $0.id == id }) else { return "" }
        return decodeText(f.content)
    }

    static func encodeText(_ s: String, major: UInt8) -> [UInt8] {
        if major == 4 { return [3] + Array(s.utf8) }
        return [1, 0xFF, 0xFE] + utf16LE(s)
    }

    static func encodeComment(_ s: String, major: UInt8) -> [UInt8] {
        let lang = Array("eng".utf8)
        if major == 4 { return [3] + lang + [0] + Array(s.utf8) }
        return [1] + lang + [0xFF, 0xFE, 0, 0] + [0xFF, 0xFE] + utf16LE(s)
    }

    private static func utf16LE(_ s: String) -> [UInt8] {
        s.utf16.flatMap { [UInt8($0 & 0xFF), UInt8($0 >> 8)] }
    }

    static func buildV1(_ info: TagInfo, existing: [UInt8]) -> [UInt8] {
        var b = existing
        func put(_ s: String, _ start: Int, _ len: Int) {
            var bytes = Array(s.data(using: TextDecoding.cp949, allowLossyConversion: true) ?? Data())
            // 한글 글자 중간에서 잘리지 않게 2바이트 글자 경계에서 자름
            if bytes.count > len {
                var cut = 0
                while cut < len {
                    let w = bytes[cut] >= 0x80 ? 2 : 1
                    if cut + w > len { break }
                    cut += w
                }
                bytes = Array(bytes[..<cut])
            }
            for i in 0..<len { b[start + i] = i < bytes.count ? bytes[i] : 0 }
        }
        put(info.title, 3, 30)
        put(info.artist, 33, 30)
        put(info.album, 63, 30)
        put(info.year, 93, 4)
        if let n = Int(info.track), (1...255).contains(n) {
            put(info.comment, 97, 28)
            b[125] = 0
            b[126] = UInt8(n)
        } else {
            put(info.comment, 97, 30)
        }
        if let g = genres.firstIndex(where: { $0.caseInsensitiveCompare(info.genre) == .orderedSame }) {
            b[127] = UInt8(g)
        }
        return b
    }

    // MARK: 숫자 변환

    static func syncsafe(_ a: UInt8, _ b: UInt8, _ c: UInt8, _ d: UInt8) -> Int {
        Int(a & 0x7F) << 21 | Int(b & 0x7F) << 14 | Int(c & 0x7F) << 7 | Int(d & 0x7F)
    }

    static func toSyncsafe(_ v: Int) -> [UInt8] {
        [UInt8((v >> 21) & 0x7F), UInt8((v >> 14) & 0x7F), UInt8((v >> 7) & 0x7F), UInt8(v & 0x7F)]
    }

    static func be32(_ b: [UInt8], _ i: Int) -> Int {
        Int(b[i]) << 24 | Int(b[i + 1]) << 16 | Int(b[i + 2]) << 8 | Int(b[i + 3])
    }

    static func toBE32(_ v: Int) -> [UInt8] {
        [UInt8((v >> 24) & 0xFF), UInt8((v >> 16) & 0xFF), UInt8((v >> 8) & 0xFF), UInt8(v & 0xFF)]
    }

    static func removeUnsync(_ b: [UInt8]) -> [UInt8] {
        var out: [UInt8] = []
        out.reserveCapacity(b.count)
        var i = 0
        while i < b.count {
            out.append(b[i])
            if b[i] == 0xFF && i + 1 < b.count && b[i + 1] == 0 { i += 1 }
            i += 1
        }
        return out
    }
}
