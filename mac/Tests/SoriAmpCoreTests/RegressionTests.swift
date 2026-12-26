import Foundation
import Testing
@testable import SoriAmpCore

private func temp(_ bytes: [UInt8], _ name: String = "t.mp3") throws -> URL {
    let dir = FileManager.default.temporaryDirectory.appendingPathComponent("soriamp-test-\(UUID().uuidString)")
    try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
    let url = dir.appendingPathComponent(name)
    try Data(bytes).write(to: url)
    return url
}

private func frame(_ id: String, _ content: [UInt8], size: [UInt8]? = nil, flags: [UInt8] = [0, 0]) -> [UInt8] {
    Array(id.utf8) + (size ?? ID3.toBE32(content.count)) + flags + content
}

private func tag(_ major: UInt8, _ body: [UInt8], flags: UInt8 = 0) -> [UInt8] {
    [0x49, 0x44, 0x33, major, 0, flags] + ID3.toSyncsafe(body.count) + body + [0xFF, 0xFB, 0x90, 0x00, 1, 2, 3]
}

private func latin(_ s: String) -> [UInt8] { [0] + Array(s.utf8) }

@Suite struct TagKeepingTests {
    /// 앨범만 고쳐 저장하고 다시 읽음
    private func changeAlbum(_ url: URL) throws -> ID3.V2Tag {
        var info = try #require(ID3.read(url: url))
        info.album = "새 앨범"
        try ID3.write(info, to: url)
        let data = try Data(contentsOf: url)
        #expect(data.suffix(7) == Data([0xFF, 0xFB, 0x90, 0x00, 1, 2, 3]), "소리 데이터 보존")
        let t = try #require(ID3.readV2(data))
        #expect(t.info.album == "새 앨범")
        return t
    }

    @Test func 옛_2점2_태그의_그림과_가사를_지킴() throws {
        func old(_ id: String, _ c: [UInt8]) -> [UInt8] { Array(id.utf8) + [0, UInt8(c.count >> 8), UInt8(c.count & 0xFF)] + c }
        let body = old("TT2", latin("Title")) + old("PIC", [0] + Array("JPG".utf8) + [3, 0, 9, 8, 7])
            + old("ULT", [0] + Array("eng".utf8) + [0] + Array("words".utf8)) + [0, 0, 0]
        let t = try changeAlbum(try temp(tag(2, body)))
        #expect(t.major == 3 && t.info.title == "Title")
        #expect(t.frames.first { $0.id == "APIC" }?.content == [0] + Array("image/jpeg".utf8) + [0, 3, 0, 9, 8, 7])
        #expect(ID3.extras(t.frames).lyrics == "words")
    }

    @Test func 고치지_않은_칸의_원래_내용을_지킴() throws {
        let norm = [UInt8(0)] + Array("eng".utf8) + Array("iTunNORM".utf8) + [0] + Array(" 000001".utf8)
        let mine = [UInt8(0)] + Array("eng".utf8) + [0] + Array("my note".utf8)
        let body = frame("TPE1", [3] + Array("A\0B".utf8)) + frame("TDRC", [3] + Array("2020-05-06".utf8))
            + frame("COMM", norm) + frame("COMM", mine)
        let url = try temp(tag(4, body))
        #expect(ID3.read(url: url)?.comment == "my note", "iTunNORM을 설명으로 보이지 않음")
        let t = try changeAlbum(url)
        #expect(t.frames.first { $0.id == "TPE1" }?.content == [3] + Array("A\0B".utf8))
        #expect(t.frames.first { $0.id == "TDRC" }?.content == [3] + Array("2020-05-06".utf8))
        #expect(t.frames.filter { $0.id == "COMM" }.map(\.content) == [norm, mine])
        // 설명을 고쳐도 다른 설명 프레임은 남음
        var info = t.info
        info.comment = "다른 글"
        try ID3.write(info, to: url)
        let after = try #require(ID3.readV2(try Data(contentsOf: url)))
        #expect(after.info.comment == "다른 글")
        #expect(after.frames.filter { $0.id == "COMM" }.first?.content == norm)
    }

    @Test func 크기를_잘못_쓴_옛_iTunes_태그도_끝까지_읽음() throws {
        // 2.4인데 크기가 일반 정수(300 = 00 00 01 2C)
        let picture = latin("image/png") + [0, 3, 0] + [UInt8](repeating: 7, count: 287)
        let body = frame("APIC", picture) + frame("TIT2", latin("After"))
        let t = try changeAlbum(try temp(tag(4, body)))
        #expect(t.info.title == "After")
        #expect(t.frames.first { $0.id == "APIC" }?.content == picture)
    }

    @Test func 빈_프레임_뒤와_표시가_붙은_프레임을_읽음() throws {
        let text = [UInt8(3)] + Array("제목".utf8)
        let body = frame("TENC", []) + frame("TIT2", [0, 0, 0, UInt8(text.count)] + text, flags: [0, 1])
            + frame("PRIV", [0x61, 0, 0xFF, 0x00, 0xE0], flags: [0, 2]) + frame("TXXX", [1, 2, 3], flags: [0, 0x08])
        let t = try changeAlbum(try temp(tag(4, body)))
        #expect(t.info.title == "제목")
        #expect(t.frames.first { $0.id == "PRIV" }?.content == [0x61, 0, 0xFF, 0xE0], "unsync를 풀어 저장")
        #expect(t.frames.first { $0.id == "TXXX" }?.flags == [0, 8], "압축된 프레임은 그대로")
    }

    @Test func v1_태그의_트랙과_고치지_않은_칸() throws {
        var v1 = [UInt8](repeating: 0, count: 128)
        v1.replaceSubrange(0..<3, with: Array("TAG".utf8))
        v1.replaceSubrange(3..<8, with: Array("Title".utf8))
        v1[126] = 3
        v1[127] = 200
        let url = try temp([0xFF, 0xFB, 0x90, 0] + [UInt8](repeating: 1, count: 200) + v1)
        var info = try #require(ID3.read(url: url))
        info.track = "3/12"
        info.artist = "가수"
        try ID3.write(info, to: url)
        let tail = [UInt8](try Data(contentsOf: url).suffix(128))
        #expect(tail[126] == 3 && tail[127] == 200)
        #expect(ID3.readV1(Data(tail))?.title == "Title" && ID3.readV1(Data(tail))?.artist == "가수")
    }

    @Test func 심볼릭_링크와_읽기_전용_파일() throws {
        let real = try temp(Array("old".utf8), "real.txt")
        let link = real.deletingLastPathComponent().appendingPathComponent("link.txt")
        try FileManager.default.createSymbolicLink(at: link, withDestinationURL: real)
        try SafeFile.write(Data("new".utf8), to: link)
        #expect(try String(contentsOf: real, encoding: .utf8) == "new")
        #expect(try FileManager.default.destinationOfSymbolicLink(atPath: link.path) == real.path)
        try FileManager.default.setAttributes([.posixPermissions: 0o444], ofItemAtPath: real.path)
        #expect(throws: (any Error).self) { try SafeFile.write(Data("x".utf8), to: real) }
        #expect(try String(contentsOf: real, encoding: .utf8) == "new")
        #expect(try FileManager.default.contentsOfDirectory(atPath: real.deletingLastPathComponent().path).count == 2, "임시 파일이 남지 않음")
    }
}

@Suite struct ShellQuoteTests {
    @Test func 결합_문자가_붙은_따옴표도_글자로_남음() throws {
        for mark in ["", "\u{301}", "\u{FE0F}", "\u{20E3}", "\u{E31}", "’", "\n", "$(echo X)", "`echo X`", "\""] {
            let name = "a'\(mark); echo INJECTED; echo '\(mark)b"
            let p = Process()
            p.executableURL = URL(fileURLWithPath: "/bin/zsh")
            p.arguments = ["-f", "-c", "print -rn -- " + McpSetup.shellQuote(name)]
            let out = Pipe()
            p.standardOutput = out
            try p.run()
            let data = out.fileHandleForReading.readDataToEndOfFile()
            p.waitUntilExit()
            #expect(data == Data(name.utf8), "\(mark.unicodeScalars.map(\.value))")
        }
    }
}

@Suite struct PlaylistKeepingTests {
    private func track(_ s: String) -> Track { Track(url: URL(fileURLWithPath: "/m/\(s).mp3"), title: s) }

    @Test func 재생하던_곡을_지워도_다음_자리를_기억함() {
        let p = Playlist(tracks: ["a", "b", "c", "d", "e"].map(track))
        func remove(_ i: Int...) {
            p.selection = Set(i.map { p.tracks[$0].id })
            p.removeSelected()
        }
        p.currentIndex = 2
        remove(2)
        #expect(p.nextIndex(shuffle: false, repeat: false) == 2 && p.previousIndex(shuffle: false, repeat: false) == 1)
        #expect(p.resumeIndex == 2)
        remove(2)  // d도 지움
        #expect(p.nextIndex(shuffle: false, repeat: false).map { p.tracks[$0].title } == "e")
        remove(2)  // e도 지움: 뒤에 남은 곡이 없음
        #expect(p.nextIndex(shuffle: false, repeat: false) == nil && p.nextIndex(shuffle: false, repeat: true) == 0)
        #expect(p.resumeIndex == 1)
        p.currentIndex = 0
        #expect(p.nextIndex(shuffle: false, repeat: false) == 1 && p.resumeIndex == nil)
    }

    @Test func 가수와_줄바꿈이_저장_뒤에도_맞음() {
        let t = [Track(url: URL(string: "https://youtu.be/AAAAAAAAAAA")!, title: "노래", artist: "가수"),
                 Track(url: URL(fileURLWithPath: "/m/a%20#&'.mp3"), title: "첫 줄\n/m/fake.mp3\r\nx", artist: nil, group: "앨\n범")]
        let base = URL(fileURLWithPath: "/m")
        let m = PlaylistFile.parse(PlaylistFile.serialize(t, format: .m3u), base: base, format: .m3u)
        #expect(m.count == 2 && m[0].artist == "가수" && m[0].title == "노래")
        #expect(m[1].url.path == "/m/a%20#&'.mp3" && m[1].title?.hasPrefix("첫 줄 /m/fake.mp3") == true)
        let s = PlaylistFile.parse(PlaylistFile.serialize(t, format: .pls), base: base, format: .pls)
        #expect(s.count == 2 && s[1].url.path == "/m/a%20#&'.mp3")
    }

    @Test func UTF16_글_파일() {
        for e in [String.Encoding.utf16LittleEndian, .utf16BigEndian] {
            let bom: [UInt8] = e == .utf16LittleEndian ? [0xFF, 0xFE] : [0xFE, 0xFF]
            #expect(TextDecoding.decodeFile(Data(bom) + "가사 [00:01]".data(using: e)!) == "가사 [00:01]")
        }
    }

    @Test func 백분이_넘는_시계() { #expect(TimeFormat.clock(6125) == "102:05") }
}

@Suite struct DownloadNameTests {
    @Test func 긴_한글_제목도_파일로_만들_수_있음() throws {
        for title in [String(repeating: "각", count: 100), String(repeating: "가", count: 300), String(repeating: "a", count: 300)] {
            let url = try temp([1], "_new 001.001 - " + DownloadText.sanitize(title) + " (2).mp3")
            #expect(FileManager.default.fileExists(atPath: url.path))
        }
        #expect(DownloadText.sanitize("짧은 제목") == "짧은 제목")
    }

    @Test func 숨김_파일이_되거나_이름을_잃지_않음() {
        #expect(DownloadText.sanitize("...Ready for It?") == "Ready for It")
        #expect(DownloadText.cleanTitle("[뉴스]") == "뉴스" && DownloadText.sanitize("【속보】 ♥") == "속보")
        #expect(DownloadText.cleanTitle("हिन्दी") == "हिन्दी" && DownloadText.cleanTitle("ที่รัก") == "ที่รัก".precomposedStringWithCompatibilityMapping)
        #expect(DownloadText.cleanTitle("Z\u{0335}\u{0489}a\u{FE0F}lgo") == "Zalgo")
    }

    @Test func 유튜브가_아닌_주소를_유튜브로_보지_않음() {
        #expect(DownloadText.videoAndList("https://example.com/watch?v=AAAAAAAAAAA&list=PL1") == (nil, nil))
        #expect(DownloadText.videoAndList("https://notyoutube.com/shorts/AAAAAAAAAAA") == (nil, nil))
        #expect(DownloadText.urlKey("https://example.com/a?v=1") != DownloadText.urlKey("https://example.org/a?v=1"))
        #expect(DownloadText.videoAndList("https://www.youtube-nocookie.com/embed/AAAAAAAAAAA").video == "AAAAAAAAAAA")
    }

    @Test func 반쪽_이모지가_든_JSON() {
        let j = LooseJSON.object(Data(#"{"a":"x\ud83d","b":"\ude00y","c":"\ud83d\ude00","d":"\\ud83d"}"#.utf8))
        #expect(j?["a"] as? String == "x\u{FFFD}" && j?["b"] as? String == "\u{FFFD}y" && j?["c"] as? String == "😀")
    }

    @Test func 사파리_권한_안내() {
        let e = "ERROR: [Errno 1] Operation not permitted: '/Users/x/Library/Containers/com.apple.Safari/Data/Library/Cookies/Cookies.binarycookies'"
        #expect(DownloadText.friendly(e).hint.contains("전체 디스크 접근"))
    }
}
