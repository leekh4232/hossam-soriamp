import Foundation

/// 챕터 한 칸. end가 nil이면 영상 끝까지
public struct Chapter: Equatable {
    public var start: Double
    public var end: Double?
    public var title: String

    public init(_ start: Double, _ end: Double?, _ title: String) {
        self.start = start
        self.end = end
        self.title = title
    }
}

/// 유튜브 정보 중 받기·태그에 쓰는 것
public struct MediaInfo {
    public var url = ""
    public var title = ""
    public var track: String?
    public var artists: [String] = []
    public var uploader = ""
    public var album: String?
    public var albumArtist: String?
    public var year: String?
    public var trackNumber: String?
    public var category: String?
    public var duration: Double = 0
    public var thumbnail: String?
    public var chapters: [Chapter] = []

    public init() {}
}

/// 태그로 쓸 곡 정보
public struct MusicMeta {
    public var title = ""
    public var artist: String?
    public var album: String?
    public var albumArtist: String?
    public var year: String?
    public var trackNo: String?

    public init() {}
}

/// 챕터 제목의 순서: 영상 제목('가수 - 곡명'), 챕터 '곡명 - 가수', 챕터 '가수 - 곡명'
public enum TitleOrder { case video, songFirst, artistFirst }

/// 챕터 목록 형식 오류. 메시지에 줄 번호나 이유가 들어감
public struct ChapterFormatError: LocalizedError {
    public let message: String
    public var errorDescription: String? { message }
}

/// 정규식 도우미. .NET판과 같게 UTF-16 위치로 다룸
struct Rx {
    let re: NSRegularExpression

    init(_ pattern: String, ignoreCase: Bool = false, dotAll: Bool = false) {
        var o: NSRegularExpression.Options = []
        if ignoreCase { o.insert(.caseInsensitive) }
        if dotAll { o.insert(.dotMatchesLineSeparators) }
        re = try! NSRegularExpression(pattern: pattern, options: o)
    }

    private func all(_ s: String) -> NSRange { NSRange(location: 0, length: (s as NSString).length) }

    func match(_ s: String) -> NSTextCheckingResult? { re.firstMatch(in: s, range: all(s)) }
    func isMatch(_ s: String) -> Bool { match(s) != nil }
    func matches(_ s: String) -> [NSTextCheckingResult] { re.matches(in: s, range: all(s)) }
    func replace(_ s: String, _ template: String) -> String {
        re.stringByReplacingMatches(in: s, range: all(s), withTemplate: template)
    }

    /// 처음 하나만 바꿈
    func replaceFirst(_ s: String, _ with: String) -> String {
        guard let m = match(s) else { return s }
        return (s as NSString).replacingCharacters(in: m.range, with: with)
    }

    /// 맞은 묶음의 글자(없으면 nil)
    static func group(_ m: NSTextCheckingResult, _ i: Int, in s: String) -> String? {
        let r = m.range(at: i)
        return r.location == NSNotFound ? nil : (s as NSString).substring(with: r)
    }
}

/// 유튜브 받기에서 쓰는 글자 처리: 파일 이름·태그 정리, 챕터 읽기, 곡명·가수 나누기, 주소 다루기
/// 화면·외부 도구 없이 테스트할 수 있는 부분만 둠(Windows판 DownloadText.cs와 같은 동작)
public enum DownloadText {
    private static func u16(_ s: String) -> Int { (s as NSString).length }

    private static func words(_ s: String) -> [String] {
        s.components(separatedBy: .whitespacesAndNewlines).filter { !$0.isEmpty }
    }

    private static func trim(_ s: String, _ chars: String) -> String {
        s.trimmingCharacters(in: CharacterSet(charactersIn: chars))
    }

    // MARK: 파일 이름·태그 정리

    private static let head = Rx(#"^\s*[\[【〔「『《〈［][^\]】〕」』》〉］]*[\]】〕」』》〉］]\s*"#)
    private static let keepSym = "-_&+'\""

    /// 제목 속 군더더기: [MV], (Official Video), [가사/Lyrics] 처럼 곡 정보가 아닌 괄호
    static let noise = Rx(
        #"\s*[\[(【［（][^\])】］）]*(?:\bM/?V\b|official|video|lyric|가사|audio|visuali[sz]er|\b4K\b|\bHD\b)[^\])】］）]*[\])】］）]"#,
        ignoreCase: true)

    private static let sep = Rx(#"\s+[-–—_|]\s+"#)
    private static let quotes = "'\"‘’“”˝`"

    /// 음악 앱이 못 읽는 글자와 말머리를 정리함(파일 이름·태그 공용)
    /// 꾸민 글자는 보통 글자로(NFKC), 이모지·아이콘은 지우고, 맨 앞의 [ ] 【 】 같은 말머리를 뗌
    public static func cleanTitle(_ input: String?) -> String {
        guard var text = input, !text.isEmpty else { return "" }
        text = text.precomposedStringWithCompatibilityMapping
        // '𝐏𝐥𝐚𝐲𝐥𝐢𝐬𝐭｜어쿠스틱'처럼 단어 사이에 붙은 구분 막대는 떼어 아래에서 외톨이 부호로 지움
        text = text.replacingOccurrences(of: "|", with: " | ")
        var out = String.UnicodeScalarView()
        for ch in text.unicodeScalars {
            let cat = ch.properties.generalCategory
            let ascii = ch.value < 128
            switch cat {
            case .mathSymbol, .currencySymbol, .modifierSymbol, .otherSymbol:
                if ascii { out.append(ch) } else { out.append(" ") }
            case .format, .privateUse, .surrogate, .unassigned, .enclosingMark:
                continue
            case .nonspacingMark:
                // 글자 위에 덧붙인 장식과 이모지 모양 표시만 지움. 힌디어·태국어·아랍어의 모음은 글자의 일부라 남김
                if !isDecoration(ch) { out.append(ch) }
            default:
                if ch.properties.isWhitespace { out.append(" ") } else { out.append(ch) }
            }
        }
        text = String(out)
        // '( official video)'처럼 괄호 안쪽의 빈칸을 붙임: 떨어진 '('가 외톨이 부호로 지워져 짝이 깨지지 않게
        text = Rx(#"([(\[{（［【])\s+"#).replace(text, "$1")
        text = Rx(#"\s+([)\]}）］】])"#).replace(text, "$1")
        while head.isMatch(text) {
            let rest = head.replaceFirst(text, "")
            // 말머리뿐인 제목은 괄호만 벗겨 이름을 남김
            guard hasAlnum(rest) || !hasAlnum(text) else {
                text = trim(text, " []【】〔〕「」『』《》〈〉［］")
                break
            }
            text = rest
        }
        // 아이콘을 지우고 남은 외톨이 문장부호는 지움. '가수 - 곡명'의 '-'는 남김
        let kept = words(text).filter { w in hasAlnum(w) || w.allSatisfy { keepSym.contains($0) } }
        return trim(kept.joined(separator: " "), " -")
    }

    private static func isDecoration(_ ch: Unicode.Scalar) -> Bool {
        (0x0300...0x036F).contains(ch.value) || (0xFE00...0xFE0F).contains(ch.value) || (0xE0100...0xE01EF).contains(ch.value)
    }

    private static func hasAlnum(_ w: String) -> Bool {
        w.unicodeScalars.contains { s in
            switch s.properties.generalCategory {
            case .uppercaseLetter, .lowercaseLetter, .titlecaseLetter, .modifierLetter, .otherLetter,
                 .decimalNumber, .letterNumber, .otherNumber:
                return true
            default:
                return false
            }
        }
    }

    /// 파일 이름으로 쓸 수 있게 정리함. 말머리·군더더기 꼬리·금지 문자를 지우고 길이를 줄임
    public static func sanitize(_ input: String?, limit: Int = 120) -> String {
        guard var name = input, !name.isEmpty else { return "untitled" }
        name = cleanTitle(name)
        let noTail = noise.replace(name, "").trimmingCharacters(in: .whitespaces)
        if !noTail.isEmpty { name = noTail }
        var s = Rx(#"[\\/*?:"<>|]"#).replace(name, "")
        s = Rx(#"\s+"#).replace(s, " ").trimmingCharacters(in: .whitespaces)
        // 점으로 시작하면 숨김 파일이 됨
        while let first = s.first, first == "." || first == " " { s.removeFirst() }
        if s.count > limit || tooLongForFile(s) {
            s = String(s.prefix(limit))
            while tooLongForFile(s) { s.removeLast() }
            s = s.trimmingCharacters(in: .whitespaces) + "…"
        }
        // Windows는 이름 끝의 점·빈칸을 지우고 CON·NUL 같은 예약 이름을 쓸 수 없음(두 판의 파일 이름을 같게 맞춤)
        while let last = s.last, last == "." || last == " " { s.removeLast() }
        if Rx(#"^(con|prn|aux|nul|com\d|lpt\d)(\..*)?$"#, ignoreCase: true).isMatch(s) { s = "_" + s }
        return s.isEmpty ? "untitled" : s
    }

    /// macOS의 파일 이름은 풀어 쓴 자모로 세어 255자까지임. 번호·확장자·「(2)」가 붙을 자리를 남김
    private static func tooLongForFile(_ s: String) -> Bool { s.decomposedStringWithCanonicalMapping.utf16.count > 200 }

    // MARK: 챕터

    private static let timeLine = Rx(#"^\s*((?:\d{1,2}:)?\d{1,3}:\d{2})\s*[-–—|]?\s*(.+?)\s*$"#)

    public static func toSeconds(_ t: String) -> Int {
        t.split(separator: ":", omittingEmptySubsequences: false).reduce(0) { $0 * 60 + (Int($1) ?? 0) }
    }

    /// 3:05 또는 1:02:05
    public static func formatTime(_ seconds: Double) -> String {
        let sec = Int(seconds.rounded(.toNearestOrEven))
        let h = sec / 3600, m = sec % 3600 / 60, s = sec % 60
        return h > 0 ? String(format: "%ld:%02ld:%02ld", h, m, s) : String(format: "%02ld:%02ld", m, s)
    }

    /// 'MM:SS 제목' 줄 목록을 챕터로. 형식이 틀리면 줄 번호와 함께 ChapterFormatError
    public static func parseChapters(_ text: String?, duration: Double?) throws -> [Chapter] {
        var starts: [(sec: Int, title: String)] = []
        var no = 0
        let lines = (text ?? "").replacingOccurrences(of: "\r\n", with: "\n").components(separatedBy: "\n")
        for line in lines {
            no += 1
            let t = line.trimmingCharacters(in: .whitespacesAndNewlines)
            if t.isEmpty { continue }
            guard let m = timeLine.match(line), let time = Rx.group(m, 1, in: line), let title = Rx.group(m, 2, in: line) else {
                throw ChapterFormatError(message: "\(no)번째 줄을 읽을 수 없습니다: \(t)")
            }
            starts.append((toSeconds(time), title))
        }
        for i in starts.indices.dropFirst() where starts[i].sec <= starts[i - 1].sec {
            throw ChapterFormatError(message: "시각이 앞 줄보다 빠르거나 같습니다: \(formatTime(Double(starts[i].sec)))")
        }
        let dur: Double? = (duration ?? 0) > 0 ? duration : nil
        if let d = dur, let last = starts.last, Double(last.sec) >= d {
            throw ChapterFormatError(message: "마지막 챕터 시각(\(formatTime(Double(last.sec))))이 영상 길이(\(formatTime(d)))를 넘습니다")
        }
        var list: [Chapter] = []
        for i in starts.indices {
            let end: Double? = i + 1 < starts.count ? Double(starts[i + 1].sec) : dur
            list.append(Chapter(Double(starts[i].sec), end, starts[i].title))
        }
        // 제목 앞 연속 번호('1..', '02.')는 떼서 파일 번호와 겹치지 않게
        return stripChapterNumbers(list)
    }

    public static func chaptersToText(_ chapters: [Chapter]) -> String {
        chapters.map { formatTime($0.start) + " " + $0.title }.joined(separator: "\n")
    }

    /// 챕터가 있으면 mp3는 챕터별 파일로 분할(2), mp4는 한 파일에 챕터 표시(1)
    public static func defaultChapterMode(_ fmt: String, _ chapterText: String) -> Int {
        chapterText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? 0 : (fmt == "mp3" ? 2 : 1)
    }

    // 설명란의 '44:27 - 46:36 곡명'을 유튜브가 챕터로 만들면 끝 시각이 제목 앞에 남음
    private static let chTime = Rx(#"^\s*(?:\d{1,2}:)?\d{1,2}:\d{2}\s*[-–—~|]?\s*(?=\S)"#)
    private static let chNo = Rx(#"^\s*(?:No\.?\s*|#)?(\d{1,3})(?:\s*[.):_\-]+\s*|\s+)(?=\S)"#, ignoreCase: true)
    private static let chYear = Rx(#"\s*[(\[]\s*(?:19|20)\d{2}\s*[)\]]\s*$"#)

    /// 챕터 제목 앞의 연속 번호('1..', '02.')와 남은 시각, 모든 제목 끝의 발표 연도를 뗌
    /// 번호는 모든 제목이 1씩 늘어나는 연속 번호일 때만 떼므로 '1999 - Prince' 같은 곡명은 그대로 둠
    public static func stripChapterNumbers(_ chapters: [Chapter]) -> [Chapter] {
        func dropTime(_ c: Chapter) -> String {
            guard let m = chTime.match(c.title) else { return c.title }
            let value = (c.title as NSString).substring(with: m.range)
            var sec = 0
            for x in Rx(#"\d+"#).matches(value) { sec = sec * 60 + (Int((value as NSString).substring(with: x.range)) ?? 0) }
            let near = abs(Double(sec) - c.start) <= 5 || (c.end.map { abs(Double(sec) - $0) <= 5 } ?? false)
            return near ? (c.title as NSString).substring(from: m.range.length) : c.title
        }
        var list = chapters.map { Chapter($0.start, $0.end, dropTime($0)) }
        if list.count >= 2 && list.allSatisfy({ chYear.isMatch($0.title) }) {
            list = list.map { Chapter($0.start, $0.end, chYear.replace($0.title, "")) }
        }
        if list.count < 2 { return list }
        let nums = list.map { chNo.match($0.title) }
        guard nums.allSatisfy({ $0 != nil }) else { return list }
        let ms = nums.map { $0! }
        let vals = zip(list, ms).map { Int(Rx.group($1, 1, in: $0.title) ?? "") ?? -1 }
        for i in vals.indices.dropFirst() where vals[i] != vals[i - 1] + 1 { return list }
        return zip(list, ms).map { c, m in
            Chapter(c.start, c.end, (c.title as NSString).substring(from: m.range.length).trimmingCharacters(in: .whitespaces))
        }
    }

    // MARK: 곡명·가수 나누기

    // 가수 쪽 표시: 'DAY6(데이식스)'처럼 이름 뒤 괄호 속 다른 글자의 이름. feat·remix 같은 곡명 괄호는 제외
    private static let artistMarkRe = Rx(
        #"^[^()]+\((?!\s*(?:feat|ft)\b)(?![^)]*\b(?:mashup|remix|mix|ver|version|edit|live|cover)\b)\s*[가-힣A-Za-z0-9 .&]+\s*\)\s*$"#,
        ignoreCase: true)
    private static let hangul = Rx("[가-힣]")
    private static let songMark = Rx(
        "^[" + quotes + #"]|\bcover\b|\bver\.|\blive\b|\bclip\b|\bremix\b|\bmedley\b|\bmashup\b|\(\s*(?:feat|ft)\b|원곡"#,
        ignoreCase: true)

    private static func artistMark(_ s: String) -> Bool {
        guard artistMarkRe.isMatch(s) else { return false }
        let ns = s as NSString
        let k = ns.range(of: "(", options: .backwards).location
        return hangul.isMatch(ns.substring(to: k)) != hangul.isMatch(ns.substring(from: k + 1))
    }

    private static func splitSep(_ text: String) -> [String] {
        guard let m = sep.match(text) else { return [text] }
        let ns = text as NSString
        return [ns.substring(to: m.range.location), ns.substring(from: m.range.location + m.range.length)]
    }

    private static func blank(_ s: String) -> Bool { s.trimmingCharacters(in: .whitespaces).isEmpty }

    /// 챕터 제목들을 함께 보고 '가수 - 곡명' 순서인지 판단함(아니면 '곡명 - 가수')
    /// 같은 이름이 여러 번 나오는 쪽, '이름(한글 이름)' 꼴인 쪽은 가수, 따옴표·cover·ver. 가 붙은 쪽은 곡명
    public static func chapterArtistFirst(_ titles: [String]) -> Bool {
        var pairs: [(String, String)] = []
        for t in titles {
            let parts = splitSep(noise.replace(t, "").trimmingCharacters(in: .whitespaces))
            if parts.count == 2 && !parts.contains(where: blank) {
                pairs.append((parts[0].trimmingCharacters(in: .whitespaces), parts[1].trimmingCharacters(in: .whitespaces)))
            }
        }
        if pairs.isEmpty { return true }
        var score = 0
        for (side, sign) in [(0, 1), (1, -1)] {
            let pick: ((String, String)) -> String = { side == 0 ? $0.0 : $0.1 }
            let names = pairs.map { pick($0).lowercased() }
            score += sign * Set(names).reduce(0) { acc, n in acc + names.filter { $0 == n }.count - 1 }
            score += sign * pairs.filter { artistMark(pick($0)) }.count * 2
            score -= sign * pairs.filter { songMark.isMatch(pick($0)) }.count * 2
        }
        return score >= 0
    }

    private static let parenSplit = Rx(#"^(.+?\))\s+(\S.*)$"#)
    private static let cjkTail = Rx(#"^(.*[A-Za-z0-9].*?)\s+([぀-ヿ一-鿿가-힣][぀-ヿ一-鿿가-힣 ]*)$"#)
    private static let capsTail = Rx(#"^(.*[a-z].*?)\s+([A-Z][A-Z0-9.&'!]*(?:\s+[A-Z][A-Z0-9.&'!]*)*)$"#)
    private static let notArtist: Set<String> = ["OST", "MV", "LIVE", "VER", "VER.", "ACOUSTIC", "INST", "INST.", "TV", "SIZE"]
    private static let featTail = Rx(#"\s*(\((?:feat|ft)\.?[^)]*\))\s*$"#, ignoreCase: true)

    /// 챕터 제목에 '-' 같은 구분 기호가 없을 때 '곡명 가수'를 나눠 '가수 - 곡명'으로 바꿈
    /// 단서로 챕터 절반 이상이 나뉠 때만 바꿈(곡명만 있는 목록을 잘못 자르지 않게). 바꿨는지를 함께 돌려줌
    public static func splitBareChapters(_ chapters: [Chapter]) -> (chapters: [Chapter], changed: Bool) {
        let titles = chapters.map(\.title)
        if titles.count < 2 || titles.contains(where: { sep.isMatch(noise.replace($0, "")) }) { return (chapters, false) }
        var pairs = [(song: String, artist: String)?](repeating: nil, count: titles.count)
        for i in titles.indices {
            let t = titles[i].trimmingCharacters(in: .whitespaces)
            if let m = parenSplit.match(t), let a = Rx.group(m, 1, in: t), let b = Rx.group(m, 2, in: t) { pairs[i] = (a, b) }
        }
        // 앞에서 찾은 가수, 그리고 두 챕터 이상의 끝에 같은 말(1~4단어)이 오면 그것도 가수로 봄
        var known = Set(pairs.compactMap { $0?.artist.lowercased() })
        for t in titles {
            let w = words(t)
            let upper = min(4, w.count - 1)
            guard upper >= 1 else { continue }
            for k in 1...upper {
                let tail = w.suffix(k).joined(separator: " ").lowercased()
                if titles.filter({ $0.lowercased().hasSuffix(" " + tail) }).count >= 2 { known.insert(tail) }
            }
        }
        for i in titles.indices where pairs[i] == nil {
            let t = titles[i].trimmingCharacters(in: .whitespaces)
            guard let m = cjkTail.match(t) ?? capsTail.match(t),
                  let a = Rx.group(m, 1, in: t), let b = Rx.group(m, 2, in: t) else { continue }
            if !notArtist.contains(b.uppercased()) { pairs[i] = (a, b) }
        }
        // 되풀이되는 끝말은 곡명일 수도 있어 위 단서만으로 절반을 넘겨야 적용함
        if pairs.compactMap({ $0 }).count * 2 < titles.count { return (chapters, false) }
        for i in titles.indices {
            let t = titles[i]
            let hit = known.filter { t.lowercased().hasSuffix(" " + $0) }.max { u16($0) < u16($1) }
            if let hit, pairs[i] == nil || u16(hit) > u16(pairs[i]!.artist) {
                let ns = t as NSString
                let cut = ns.length - u16(hit)
                pairs[i] = (ns.substring(to: cut).trimmingCharacters(in: .whitespaces), ns.substring(from: cut))
            }
        }
        var output: [Chapter] = []
        for (i, c) in chapters.enumerated() {
            var t = c.title
            if let p = pairs[i] {
                var song = p.song.trimmingCharacters(in: .whitespaces)
                var artist = p.artist.trimmingCharacters(in: .whitespaces)
                // 'Aoyama Thelma (feat. Soulja)' → 피처링은 곡명 쪽으로
                if let f = featTail.match(artist), let feat = Rx.group(f, 1, in: artist) {
                    song = song + " " + feat
                    artist = (artist as NSString).substring(to: f.range.location).trimmingCharacters(in: .whitespaces)
                }
                t = artist + " - " + song
            }
            output.append(Chapter(c.start, c.end, t))
        }
        return (output, true)
    }

    /// 유튜브 정보에서 mp3 태그용 곡 정보를 뽑음
    /// 공식 음원 영상이면 유튜브가 주는 곡명·가수·앨범·연도를 쓰고, 없으면 제목을 나눔(영상은 '가수 - 곡명')
    public static func music(_ info: MediaInfo, _ title: String?, _ order: TitleOrder) -> MusicMeta {
        var o = MusicMeta()
        o.title = title ?? ""
        if order == .video {
            if let t = info.track, !t.isEmpty { o.title = t }
            if !info.artists.isEmpty { o.artist = info.artists.joined(separator: ", ") }
            o.album = info.album
            o.albumArtist = info.albumArtist
            o.year = info.year
            o.trackNo = info.trackNumber
        }
        if o.artist?.isEmpty ?? true {
            let raw = title ?? ""
            let text = noise.replace(raw, "").trimmingCharacters(in: .whitespaces)
            let parts = splitSep(text)
            if parts.count == 2 && !parts.contains(where: blank) {
                let songFirst = order == .songFirst
                var song = (songFirst ? parts[0] : parts[1]).trimmingCharacters(in: .whitespaces)
                let artist = songFirst ? parts[1] : parts[0]
                if song.count > 1, let f = song.first, let l = song.last, quotes.contains(f), quotes.contains(l) {
                    song = String(song.dropFirst().dropLast()).trimmingCharacters(in: .whitespaces)
                }
                o.title = song
                o.artist = artist.trimmingCharacters(in: .whitespaces)
            } else {
                o.title = text.isEmpty ? raw : text
            }
        }
        return o
    }

    /// 채널 이름 끝의 ' - Topic'을 뗌
    public static func channelName(_ uploader: String?) -> String {
        Rx(#"\s*-\s*Topic$"#).replace(uploader ?? "", "")
    }

    /// 챕터 분할 앨범의 앨범 가수: 유튜브 음원 정보의 가수, 없으면 채널 이름
    public static func albumArtistOf(_ info: MediaInfo) -> String? {
        var a = info.artists.joined(separator: ", ")
        if !a.isEmpty { return a }
        a = channelName(info.uploader)
        return a.isEmpty ? nil : a
    }

    private static let genreMap = [
        "Music": "Pop", "Entertainment": "Soundtrack", "Gaming": "Game", "People & Blogs": "Podcast",
        "News & Politics": "News", "Education": "Classical", "Howto & Style": "Misc",
        "Science & Technology": "Tech", "Film & Animation": "Anime OST", "Sports": "Sports", "Comedy": "Comedy",
    ]

    public static func genre(_ category: String?) -> String { category.flatMap { genreMap[$0] } ?? "Misc" }

    /// mp3에 쓸 기본 태그. customTitle이 있으면 그 이름을 곡명으로 씀
    public static func tags(_ info: MediaInfo, _ title: String?, _ order: TitleOrder, _ customTitle: String?) -> MusicMeta {
        let m = music(info, title, order)
        var t = cleanTitle((customTitle?.isEmpty ?? true) ? m.title : customTitle)
        if t.isEmpty { t = "Unknown Title" }
        var artist = cleanTitle(m.artist ?? "")
        if artist.isEmpty { artist = channelName(info.uploader) }
        if artist.isEmpty { artist = "Unknown Artist" }
        var r = MusicMeta()
        r.title = String(t.prefix(100))
        r.artist = String(artist.prefix(100))
        r.album = nonEmpty(cleanTitle(m.album ?? ""))
        r.albumArtist = nonEmpty(cleanTitle(m.albumArtist ?? ""))
        r.year = nonEmpty(m.year)
        r.trackNo = nonEmpty(m.trackNo)
        return r
    }

    private static func nonEmpty(_ s: String?) -> String? { (s?.isEmpty ?? true) ? nil : s }

    // MARK: 앨범 번호

    private static let numberPrefix = Rx(#"^(_new [\d.]+|\d{1,3})\s*-\s*"#)

    private static func padded(_ index: Int, _ total: Int) -> String {
        let width = max(2, String(total).count)
        let s = String(index)
        return String(repeating: "0", count: max(0, width - s.count)) + s
    }

    /// 앨범 폴더의 곡 파일 이름에서 앞 번호를 떼어 새 번호를 붙임. '1999 - …' 같은 곡명은 번호로 보지 않음
    public static func renumber(_ fileName: String, _ index: Int, _ total: Int) -> String {
        padded(index, total) + " - " + numberPrefix.replaceFirst(fileName, "")
    }

    /// 챕터별 파일 이름: '01 - 제목.mp3'
    public static func numberedName(_ index: Int, _ total: Int, _ title: String, _ ext: String) -> String {
        padded(index, total) + " - " + sanitize(title) + "." + ext
    }

    /// 받은 곡과 이미 있는 곡이 같은 곡인지. 제목과 가수가 모두 같고 길이 차이가 2초 이하일 때만 같은 곡으로 봄
    public static func isSameSong(_ a: (title: String, artist: String, duration: Double),
                                  _ b: (title: String, artist: String, duration: Double)) -> Bool {
        func key(_ s: String) -> String { s.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() }
        return !key(a.title).isEmpty && !key(a.artist).isEmpty && key(a.title) == key(b.title) && key(a.artist) == key(b.artist)
            && a.duration > 0 && b.duration > 0 && abs(a.duration - b.duration) <= 2
    }

    // MARK: 주소

    private static let urlRe = Rx(
        #"(?:https?://)?(?:[\w-]+\.)*(?:youtube\.com|youtu\.be|youtube-nocookie\.com)/[^\s"'<>]+|https?://[^\s"'<>]+"#,
        ignoreCase: true)

    /// 붙여 넣은 글에서 주소를 뽑음. 따옴표·괄호 같은 끝 글자는 떼고 중복은 뺌
    public static func extractUrls(_ text: String?) -> [String] {
        let s = text ?? ""
        var list: [String] = []
        for m in urlRe.matches(s) {
            var u = (s as NSString).substring(with: m.range).replacingOccurrences(of: "\\", with: "")
            while let last = u.last, ").,;]>".contains(last) { u.removeLast() }
            if !u.lowercased().hasPrefix("http") { u = "https://" + u }
            if !list.contains(u) { list.append(u) }
        }
        return list
    }

    private static func query(_ url: String, _ key: String) -> String? {
        guard let q = url.firstIndex(of: "?") else { return nil }
        var query = String(url[url.index(after: q)...])
        if let hash = query.firstIndex(of: "#") { query = String(query[..<hash]) }
        for part in query.split(separator: "&", omittingEmptySubsequences: false) {
            guard let eq = part.firstIndex(of: "="), eq > part.startIndex else { continue }
            if part[..<eq] == key {
                let v = String(part[part.index(after: eq)...])
                return v.removingPercentEncoding ?? v
            }
        }
        return nil
    }

    /// 주소의 영상 ID와 재생목록 ID. 유튜브 주소가 아니면 둘 다 nil
    public static func videoAndList(_ url: String) -> (video: String?, list: String?) {
        guard let uri = URL(string: url), YouTube.isYouTubeURL(uri) else { return (nil, nil) }
        var v = query(url, "v")
        if v?.isEmpty ?? true, uri.host?.lowercased().hasSuffix("youtu.be") == true {
            v = uri.path.split(separator: "/").first.map(String.init)
        }
        if v?.isEmpty ?? true, let m = Rx(#"^/(?:shorts|live|embed)/([\w-]{11})"#).match(uri.path) {
            v = Rx.group(m, 1, in: uri.path)
        }
        let list = query(url, "list")
        return ((v?.isEmpty ?? true) ? nil : v, (list?.isEmpty ?? true) ? nil : list)
    }

    /// 같은 영상·재생목록인지 비교하는 열쇠
    public static func urlKey(_ url: String) -> String {
        let (v, list) = videoAndList(url)
        if let list, v == nil || isMix(list) { return "l:" + list }
        if let v { return "v:" + v }
        var u = url
        while u.hasSuffix("/") { u.removeLast() }
        return u
    }

    private static let unreserved = CharacterSet(charactersIn:
        "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~")

    private static func escape(_ s: String?) -> String {
        (s ?? "").addingPercentEncoding(withAllowedCharacters: unreserved) ?? ""
    }

    public static func onlyVideo(_ url: String) -> String {
        "https://www.youtube.com/watch?v=" + escape(videoAndList(url).video)
    }

    /// 재생목록 전체를 읽을 주소. 자동 믹스는 재생목록 페이지가 없어 영상 주소에 붙은 채로 읽음
    public static func onlyList(_ url: String) -> String {
        let (video, list) = videoAndList(url)
        if isMix(list), video != nil { return onlyVideo(url) + "&list=" + escape(list) }
        return "https://www.youtube.com/playlist?list=" + escape(list)
    }

    /// 자동 믹스에서 가져올 최대 곡 수(믹스는 끝없이 이어질 수 있음)
    public static let mixLimit = 50

    /// 유튜브가 자동으로 만드는 믹스
    public static func isMix(_ list: String?) -> Bool {
        guard let list else { return false }
        return list.hasPrefix("RD") || list.hasPrefix("UL")
    }

    /// 믹스를 상한까지만 읽는 yt-dlp 인자. 믹스가 아니면 비어 있음
    public static func mixLimitArgs(_ url: String) -> [String] {
        isMix(videoAndList(url).list) ? ["--playlist-items", ":\(mixLimit)"] : []
    }

    /// 상한에서 끊은 믹스임을 알리는 문구. 아니면 빈 글
    public static func mixNote(_ url: String, count: Int) -> String {
        isMix(videoAndList(url).list) && count >= mixLimit ? " · 믹스 \(mixLimit)곡까지" : ""
    }

    /// 좋아요·나중에 볼 동영상 목록은 로그인이 필요한 개인 목록이라 영상만 받음
    public static func isPersonalList(_ list: String?) -> Bool {
        guard let list else { return false }
        return list.hasPrefix("LL") || list.hasPrefix("WL")
    }

    // MARK: 화질

    public static let videoQualities = ["최고", "2160p", "1440p", "1080p", "720p", "480p"]
    public static let videoCodecs = ["최고 화질 (AV1·VP9 포함)", "호환 우선 (H.264·AAC)"]
    public static let chapterModes = ["사용 안 함", "한 파일에 챕터 표시", "챕터별 파일로 분할"]

    /// yt-dlp 형식 선택 문구
    public static func videoFormat(_ quality: String?, _ codec: Int) -> String {
        var h = ""
        if let q = quality, !q.isEmpty, q != "최고" {
            h = "[height<=\(q.hasSuffix("p") ? String(q.dropLast()) : q)]"
        }
        let best = "bestvideo*\(h)+bestaudio/best\(h)"
        return codec == 1 ? "bestvideo[vcodec^=avc1]\(h)+bestaudio[acodec^=mp4a]/best[vcodec^=avc1]\(h)/\(best)" : best
    }

    // MARK: 오류 문구

    private static let errors: [(Rx, String, String)] = [
        (Rx(#"Sign in to confirm you.?re not a bot|not a bot"#, ignoreCase: true), "유튜브가 로봇이 아닌지 확인을 요구합니다",
         "받기 창의 '로그인 정보'에서 유튜브에 로그인한 브라우저를 고른 뒤 다시 받아 주세요"),
        (Rx(#"confirm your age|age.restricted|inappropriate for some users"#, ignoreCase: true), "연령 제한 영상입니다",
         "받기 창의 '로그인 정보'에서 유튜브에 로그인한 브라우저를 고르면 받을 수 있습니다"),
        (Rx(#"Private video"#, ignoreCase: true), "비공개 영상입니다", ""),
        (Rx(#"members.only|Join this channel"#, ignoreCase: true), "채널 회원 전용 영상입니다", "회원으로 로그인한 브라우저를 고르면 받을 수 있습니다"),
        (Rx(#"live event will begin|Premieres in|is_upcoming"#, ignoreCase: true), "아직 시작하지 않은 라이브·최초 공개입니다", "방송이 끝난 뒤 받아 주세요"),
        (Rx(#"Video unavailable|This video is (?:not available|unavailable)|has been removed|account associated"#, ignoreCase: true),
         "볼 수 없는 영상입니다", "삭제됐거나 이 지역에서 막힌 영상입니다"),
        (Rx(#"HTTP Error 429|Too Many Requests"#, ignoreCase: true), "요청이 너무 많아 유튜브가 잠시 막았습니다", "몇 분 뒤 다시 받거나 동시 작업 수를 줄여 주세요"),
        (Rx(#"HTTP Error 403|Forbidden"#, ignoreCase: true), "유튜브가 받기를 거절했습니다 (403, 3번 다시 시도함)",
         "환경설정 > 업데이트에서 yt-dlp·deno를 최신으로 맞춘 뒤 다시 받아 주세요"),
        (Rx(#"Requested format is not available"#, ignoreCase: true), "고른 화질·코덱의 영상이 없습니다", "화질을 '최고'로 바꿔 다시 받아 주세요"),
        (Rx(#"Operation not permitted.*Safari|com\.apple\.Safari.*Operation not permitted"#, ignoreCase: true, dotAll: true),
         "Safari 로그인 정보를 읽을 권한이 없습니다",
         "시스템 설정 > 개인정보 보호 및 보안 > 전체 디스크 접근 권한에서 Hossam SoriAmp를 켜고 앱을 다시 열거나, 다른 브라우저를 골라 주세요"),
        (Rx(#"could not find .* cookies|cookies? database|Operation not permitted.*Cookies|failed to decrypt|Could not copy .*cookie"#,
            ignoreCase: true, dotAll: true),
         "브라우저 로그인 정보를 읽지 못했습니다", "그 브라우저를 모두 닫고 다시 시도해 주세요"),
        (Rx(#"Errno 28|No space left|not enough space|디스크 공간"#, ignoreCase: true), "디스크 공간이 모자랍니다", "저장 폴더나 임시 폴더의 공간을 비워 주세요"),
        (Rx(#"Errno 13|Permission denied|Access (?:to the path .* )?is denied"#, ignoreCase: true, dotAll: true), "파일을 쓸 권한이 없습니다",
         "저장 폴더를 바꾸거나, 그 파일을 연 프로그램을 닫아 주세요"),
        (Rx(#"WinError 32|being used by another process"#, ignoreCase: true), "다른 프로그램이 파일을 쓰고 있습니다",
         "Dropbox·백신 등이 잡고 있을 수 있습니다. 잠시 뒤 다시 받아 주세요"),
    ]

    private static let offline = Rx(#"nodename nor servname|Name or service not known|Failed to resolve|getaddrinfo failed|Network is unreachable|No route to host|network connection was lost|appears to be offline"#, ignoreCase: true)

    /// 영상이 아니라 인터넷 연결 때문에 실패했는지
    public static func isOffline(_ message: String) -> Bool { offline.isMatch(message) }

    /// 엔진 오류를 짧은 설명과 도움말로
    public static func friendly(_ message: String?) -> (short: String, hint: String) {
        let message = message ?? ""
        for (p, s, h) in errors where p.isMatch(message) { return (s, h) }
        let lines = message.trimmingCharacters(in: .whitespacesAndNewlines).components(separatedBy: "\n")
        var line = (lines.last ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        line = Rx(#"^(ERROR:\s*)?(\[[^\]]+\]\s*)?([\w-]{11}:\s*)?"#).replaceFirst(line, "")
        if line.count > 160 { line = String(line.prefix(160)) }
        return (line.isEmpty ? "알 수 없는 오류" : line, "")
    }
}
