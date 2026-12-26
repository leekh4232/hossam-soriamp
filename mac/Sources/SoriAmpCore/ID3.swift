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
    public enum WriteError: LocalizedError {
        case unreadable
        case tooLarge

        public var errorDescription: String? {
            switch self {
            case .unreadable: return "파일을 읽을 수 없습니다"
            case .tooLarge: return "태그가 너무 커서 저장할 수 없습니다"
            }
        }
    }

    /// 2.2 태그의 세 글자 이름은 읽을 때 2.3의 네 글자 이름으로 바꿔 둠
    struct RawFrame: Equatable {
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
        return extras(tag.frames, major: tag.major)
    }

    static func extras(_ frames: [RawFrame], major: UInt8 = 3) -> (userText: [String: String], lyrics: String?) {
        var text: [String: String] = [:]
        var lyrics: String?
        for f in frames {
            guard let content = payload(f, major: major) else { continue }
            switch f.id {
            case "TXXX":
                if let (k, v) = decodeUserText(content), !k.isEmpty { text[k] = v }
            case "USLT":
                if lyrics == nil {
                    let s = decodeComment(content).trimmingCharacters(in: .whitespacesAndNewlines)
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
            if major == 2 { return V2Tag(major: major, totalLength: 10 + size + footer, frames: [], info: TagInfo()) }  // 압축한 2.2 태그는 규격대로 무시함
            pos = major == 4 ? syncsafe(body[0], body[1], body[2], body[3]) : be32(body, 0) + 4
        }

        var frames: [RawFrame] = []
        let headerSize = major == 2 ? 6 : 10
        while pos + headerSize <= body.count, isFrameID(body, pos, major) {
            let start = pos + headerSize
            let frameSize = frameSize(body, pos, major)
            guard start + frameSize <= body.count else { break }
            pos = start + frameSize
            // 내용이 없는 프레임은 규격에 어긋나지만 뒤의 프레임을 읽을 수 있게 건너뜀
            guard frameSize > 0 else { continue }
            var content = Array(body[start..<pos])
            if major == 2 {
                let id = String(decoding: body[(start - 6)..<(start - 3)], as: UTF8.self)
                if let f = upgraded(id, content) { frames.append(f) }
                continue
            }
            var frameFlags = [body[start - 2], body[start - 1]]
            // 2.4는 프레임마다 따로 unsync를 걺. 풀어서 들고 있다가 그대로 씀
            // 머리말에만 표시하고 실제로는 걸지 않는 프로그램이 있어, 동기 바이트가 남아 있으면 그대로 둠
            if major == 4, frameFlags[1] & 0x02 != 0 || (flags & 0x80 != 0 && !zip(content, content.dropFirst()).contains { $0 == 0xFF && $1 >= 0xE0 }) {
                content = removeUnsync(content)
                frameFlags[1] &= ~0x02
            }
            frames.append(RawFrame(id: String(decoding: body[(start - 10)..<(start - 6)], as: UTF8.self), flags: frameFlags, content: content))
        }
        var info = TagInfo()
        for f in frames { if let c = payload(f, major: major) { apply(id: f.id, content: c, to: &info) } }
        if let i = commentIndex(frames, major: major), let c = payload(frames[i], major: major) { info.comment = decodeComment(c) }
        return V2Tag(major: major, totalLength: 10 + size + footer, frames: frames, info: info)
    }

    private static func isFrameID(_ b: [UInt8], _ i: Int, _ major: UInt8) -> Bool {
        let n = major == 2 ? 3 : 4
        // iTunes가 2.2의 세 글자 이름을 2.3 태그에 넣으며 넷째 자리를 비워 둔 경우도 받음
        return i + n <= b.count && b[i..<(i + n)].enumerated().allSatisfy { k, c in
            (0x41...0x5A).contains(c) || (0x30...0x39).contains(c) || (k == 3 && (c == 0 || c == 0x20))
        }
    }

    private static func frameSize(_ b: [UInt8], _ pos: Int, _ major: UInt8) -> Int {
        if major == 2 { return Int(b[pos + 3]) << 16 | Int(b[pos + 4]) << 8 | Int(b[pos + 5]) }
        let plain = be32(b, pos + 4)
        guard major == 4 else { return plain }
        let safe = syncsafe(b[pos + 4], b[pos + 5], b[pos + 6], b[pos + 7])
        guard safe != plain else { return safe }
        // 옛 iTunes는 2.4 태그에도 2.3 방식의 크기를 씀. 다음 프레임이 제자리에 있는 쪽을 고름
        func fits(_ size: Int) -> Bool {
            let next = pos + 10 + size
            return next == b.count || (next < b.count && (b[next] == 0 || isFrameID(b, next, major)))
        }
        return b[(pos + 4)..<(pos + 8)].contains { $0 >= 0x80 } || (!fits(safe) && fits(plain)) ? plain : safe
    }

    /// 프레임 앞에 붙은 부가 정보를 뗀 내용. 압축하거나 암호를 건 프레임은 nil(들고만 있다가 그대로 다시 씀)
    static func payload(_ f: RawFrame, major: UInt8) -> [UInt8]? {
        guard f.flags.count == 2, f.flags[1] != 0 else { return f.content }
        let flag = f.flags[1]
        let packed: UInt8 = major == 4 ? 0x0C : 0xC0, grouped: UInt8 = major == 4 ? 0x40 : 0x20
        guard flag & packed == 0 else { return nil }
        let skip = (flag & grouped != 0 ? 1 : 0) + (major == 4 && flag & 0x01 != 0 ? 4 : 0)
        return Array(f.content.dropFirst(skip))
    }

    private static let upgradedIDs = [
        "BUF": "RBUF", "CNT": "PCNT", "COM": "COMM", "CRA": "AENC", "ETC": "ETCO", "GEO": "GEOB", "IPL": "IPLS", "MCI": "MCDI",
        "MLL": "MLLT", "POP": "POPM", "REV": "RVRB", "SLT": "SYLT", "STC": "SYTC", "TAL": "TALB", "TBP": "TBPM", "TCM": "TCOM",
        "TCO": "TCON", "TCP": "TCMP", "TCR": "TCOP", "TDA": "TDAT", "TDY": "TDLY", "TEN": "TENC", "TFT": "TFLT", "TIM": "TIME",
        "TKE": "TKEY", "TLA": "TLAN", "TLE": "TLEN", "TMT": "TMED", "TOA": "TOPE", "TOF": "TOFN", "TOL": "TOLY", "TOR": "TORY",
        "TOT": "TOAL", "TP1": "TPE1", "TP2": "TPE2", "TP3": "TPE3", "TP4": "TPE4", "TPA": "TPOS", "TPB": "TPUB", "TRC": "TSRC",
        "TRD": "TRDA", "TRK": "TRCK", "TS2": "TSO2", "TSA": "TSOA", "TSC": "TSOC", "TSI": "TSIZ", "TSP": "TSOP", "TSS": "TSSE",
        "TST": "TSOT", "TT1": "TIT1", "TT2": "TIT2", "TT3": "TIT3", "TXT": "TEXT", "TXX": "TXXX", "TYE": "TYER", "UFI": "UFID",
        "ULT": "USLT", "WAF": "WOAF", "WAR": "WOAR", "WAS": "WOAS", "WCM": "WCOM", "WCP": "WCOP", "WPB": "WPUB", "WXX": "WXXX",
    ]

    /// 2.2 프레임을 2.3 프레임으로. 그림만 형식이 달라 내용도 고침. 2.3에 짝이 없는 프레임은 nil
    private static func upgraded(_ id: String, _ content: [UInt8]) -> RawFrame? {
        if id == "PIC" {
            guard content.count > 5 else { return nil }
            let kind = String(decoding: content[1..<4], as: UTF8.self).uppercased()
            let mime = kind == "-->" ? kind : "image/" + (kind == "JPG" ? "jpeg" : kind.lowercased())
            return RawFrame(id: "APIC", flags: [0, 0], content: [content[0]] + Array(mime.utf8) + [0] + content[4...])
        }
        return upgradedIDs[id].map { RawFrame(id: $0, flags: [0, 0], content: content) }
    }

    private static func apply(id: String, content: [UInt8], to info: inout TagInfo) {
        switch id {
        case "TIT2": info.title = decodeText(content)
        case "TPE1": info.artist = decodeText(content)
        case "TALB": info.album = decodeText(content)
        case "TYER", "TDRC":
            if info.year.isEmpty { info.year = String(decodeText(content).prefix(4)) }
        case "TCON": info.genre = normalizeGenre(decodeText(content))
        case "TRCK": info.track = decodeText(content)
        default: break
        }
    }

    /// 사용자가 쓴 설명 프레임의 위치. iTunes가 음량·갭리스 값을 넣는 iTunNORM·iTunSMPB 같은 것은 설명으로 보지 않음
    private static func commentIndex(_ frames: [RawFrame], major: UInt8) -> Int? {
        var named: Int?
        for (i, f) in frames.enumerated() where f.id == "COMM" {
            guard let c = payload(f, major: major), c.count > 4 else { continue }
            let label = decodeUserText([c[0]] + c[4...])?.0 ?? ""
            if label.isEmpty { return i }
            if named == nil, !label.hasPrefix("iTun") { named = i }
        }
        return named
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
        let major = writeMajor(old)
        let before = old?.info ?? TagInfo()
        var frames = old?.frames ?? []
        // 고치지 않은 칸은 원래 프레임을 그대로 둠. 여러 가수나 월·일까지 적힌 날짜처럼 칸에 다 보이지 않는 내용을 지키기 위함
        func text(_ ids: [String], _ new: String, _ old: String) {
            guard new != old else { return }
            let at = frames.firstIndex { ids.contains($0.id) } ?? frames.count
            frames.removeAll { ids.contains($0.id) }
            guard !new.isEmpty else { return }
            frames.insert(RawFrame(id: ids[0], flags: [0, 0], content: encodeText(new, major: major)), at: min(at, frames.count))
        }
        text(["TIT2"], info.title, before.title)
        text(["TPE1"], info.artist, before.artist)
        text(["TALB"], info.album, before.album)
        text(major == 4 ? ["TDRC", "TYER"] : ["TYER", "TDRC"], info.year, before.year)
        text(["TCON"], info.genre, before.genre)
        text(["TRCK"], info.track, before.track)
        if info.comment != before.comment {
            let at = commentIndex(frames, major: major)
            if let at { frames.remove(at: at) }
            if !info.comment.isEmpty {
                frames.insert(RawFrame(id: "COMM", flags: [0, 0], content: encodeComment(info.comment, major: major)), at: at ?? frames.count)
            }
        }

        var audio = data.dropFirst(old?.totalLength ?? 0)
        if let v1 = readV1(audio) {
            audio = audio.dropLast(128) + buildV1(info, before: before.filling(from: v1), existing: Array(audio.suffix(128)))
        }
        try save(frames, major: major, audio: audio, to: url)
    }

    /// 2.4 태그였으면 2.4로, 그 밖에는 가장 널리 읽히는 2.3으로 씀
    private static func writeMajor(_ old: V2Tag?) -> UInt8 { old?.major == 4 ? 4 : 3 }

    private static func save(_ frames: [RawFrame], major: UInt8, audio: Data, to url: URL) throws {
        var body: [UInt8] = []
        for f in frames {
            body += Array(f.id.utf8.prefix(4))
            body += major == 4 ? toSyncsafe(f.content.count) : toBE32(f.content.count)
            body += f.flags
            body += f.content
        }
        body += [UInt8](repeating: 0, count: 1024)  // 다음에 고칠 때 쓸 여유 공간
        guard body.count < 1 << 28 else { throw WriteError.tooLarge }
        try SafeFile.write(Data([0x49, 0x44, 0x33, major, 0, 0] + toSyncsafe(body.count) + body) + audio, to: url)
    }

    /// 텍스트 프레임 몇 개만 바꿔 씀(예: TALB·TPE2·TRCK). 값이 비면 그 프레임을 뺌. 다른 프레임은 그대로 둠
    /// 태그가 없거나 2.2 태그면 2.3 태그로 씀
    public static func setFrames(_ values: [String: String], to url: URL) throws {
        guard let data = try? Data(contentsOf: url) else { throw WriteError.unreadable }
        let old = readV2(data)
        let major = writeMajor(old)
        let new = values.sorted { $0.key < $1.key }.filter { !$0.value.isEmpty }
            .map { RawFrame(id: $0.key, flags: [0, 0], content: encodeText($0.value, major: major)) }
        try save(new + (old?.frames ?? []).filter { values[$0.id] == nil }, major: major,
                 audio: data.dropFirst(old?.totalLength ?? 0), to: url)
    }

    /// 프레임 하나의 텍스트(없으면 "")
    public static func frameText(_ id: String, in url: URL) -> String {
        guard let data = try? Data(contentsOf: url, options: .alwaysMapped),
              let tag = readV2(data), let f = tag.frames.first(where: { $0.id == id }) else { return "" }
        return payload(f, major: tag.major).map(decodeText) ?? ""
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

    /// before와 달라진 칸만 고침
    static func buildV1(_ info: TagInfo, before: TagInfo, existing: [UInt8]) -> [UInt8] {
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
        if info.title != before.title { put(info.title, 3, 30) }
        if info.artist != before.artist { put(info.artist, 33, 30) }
        if info.album != before.album { put(info.album, 63, 30) }
        if info.year != before.year { put(info.year, 93, 4) }
        if info.track != before.track || info.comment != before.comment {
            // "3/12"처럼 전체 곡 수가 붙은 번호는 앞의 수만 씀
            if let n = info.track.split(separator: "/").first.flatMap({ Int($0) }), (1...255).contains(n) {
                put(info.comment, 97, 28)
                b[125] = 0
                b[126] = UInt8(n)
            } else {
                put(info.comment, 97, 30)
            }
        }
        if info.genre != before.genre {
            b[127] = UInt8(genres.firstIndex { $0.caseInsensitiveCompare(info.genre) == .orderedSame } ?? 255)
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
