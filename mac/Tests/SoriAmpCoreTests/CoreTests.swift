import CoreGraphics
import Foundation
import Testing
@testable import SoriAmpCore

private func tracks(_ n: Int) -> [Track] {
    (0..<n).map { Track(url: URL(fileURLWithPath: "/music/\($0).mp3"), title: "곡\($0)", duration: 60) }
}

@Suite struct PlaylistTests {
    @Test func 다음곡_반복꺼짐이면_끝에서_멈춤() {
        let p = Playlist(tracks: tracks(3))
        p.currentIndex = 2
        #expect(p.nextIndex(shuffle: false, repeat: false) == nil)
        #expect(p.nextIndex(shuffle: false, repeat: true) == 0)
        p.currentIndex = 0
        #expect(p.previousIndex(shuffle: false, repeat: true) == 2)
    }

    @Test func 셔플은_모든곡을_한번씩_재생() {
        let p = Playlist(tracks: tracks(10))
        p.currentIndex = 0
        p.resetShuffle()
        var seen: Set<Int> = [0]
        while let i = p.nextIndex(shuffle: true, repeat: false) {
            #expect(!seen.contains(i))
            seen.insert(i)
            p.currentIndex = i
        }
        #expect(seen.count == 10)
    }

    @Test func 셔플에서_미리_본_다음곡이_그대로_나옴() {
        let p = Playlist(tracks: tracks(4))
        p.currentIndex = 0
        p.resetShuffle()
        // 세 바퀴를 돌며 순서가 새로 섞이는 자리까지 봄
        for _ in 0..<12 {
            let peeked = p.peekNextIndex(shuffle: true, repeat: true)
            #expect(p.peekNextIndex(shuffle: true, repeat: true) == peeked)
            #expect(peeked != p.currentIndex)
            #expect(p.nextIndex(shuffle: true, repeat: true) == peeked)
            p.currentIndex = peeked
        }
    }

    @Test func 정렬해도_현재곡과_선택이_유지됨() {
        let p = Playlist(tracks: tracks(5))
        let current = p.tracks[3].id
        p.currentID = current
        p.selection = [p.tracks[1].id]
        p.reverse()
        #expect(p.currentTrack?.id == current)
        #expect(p.selectedIndices == [3])
    }

    @Test func 선택한곡_옮기기는_목록끝을_넘지않음() {
        let p = Playlist(tracks: tracks(5))
        p.selection = [p.tracks[0].id, p.tracks[1].id]
        let moved = p.moveSelected(by: 10)
        #expect(moved == 3)
        #expect(p.tracks.map(\.title) == ["곡2", "곡3", "곡4", "곡0", "곡1"])
    }

    @Test func 크롭과_선택삭제() {
        let p = Playlist(tracks: tracks(4))
        p.selection = [p.tracks[1].id, p.tracks[2].id]
        p.crop()
        #expect(p.tracks.map(\.title) == ["곡1", "곡2"])
        p.selection = [p.tracks[0].id]
        p.removeSelected()
        #expect(p.tracks.map(\.title) == ["곡2"])
    }
}

@Suite struct PlaylistFileTests {
    @Test func 유튜브_챕터를_곡으로_나눔() {
        let url = URL(string: "https://www.youtube.com/watch?v=abc")!
        var info = MediaInfo()
        info.title = "AC/DC 모음"
        info.uploader = "채널"
        info.duration = 300
        info.chapters = [Chapter(0, 100.5, "1. 가수A - 노래1"), Chapter(100.5, 200, "2. 가수B - 노래2"), Chapter(200, nil, "3. 가수A - 노래3")]
        let list = YouTube.chapterTracks(url, info)
        #expect(list.map(\.title) == ["노래1", "노래2", "노래3"])
        #expect(list.map(\.artist) == ["가수A", "가수B", "가수A"])
        #expect(list.map(\.duration) == [100.5, 99.5, 100])
        #expect(list[0].groupName == "AC／DC 모음")
        #expect(list[0].continues(into: list[1]))
        #expect(!list[0].continues(into: list[2]))
        info.chapters.removeLast(2)
        #expect(YouTube.chapterTracks(url, info).isEmpty)

        for format in [PlaylistFormat.m3u, .pls] {
            let back = PlaylistFile.parse(PlaylistFile.serialize(list, format: format), base: URL(fileURLWithPath: "/"), format: format)
            #expect(back.map(\.start) == [0, 100.5, 200])
            #expect(back.map(\.end) == [100.5, 200, 300])
            #expect(back.map(\.duration) == [100.5, 99.5, 100])
            #expect(back.map(\.displayTitle) == list.map(\.displayTitle))
            if format == .m3u { #expect(back.map(\.artist) == list.map(\.artist)) }
        }
    }

    @Test func 저장했다_읽어도_가수가_두번_붙지_않음() {
        let url = URL(string: "https://www.youtube.com/watch?v=abc")!
        let text = PlaylistFile.serialize([Track(url: url, title: "노래", artist: "가수")], format: .m3u)
        var t = PlaylistFile.parse(text, base: URL(fileURLWithPath: "/"), format: .m3u)[0]
        t.artist = "가수"
        #expect(t.displayTitle == "가수 - 노래")
        let doubled = "#EXTINF:1,가수 - 가수 - 가수 - 노래\n\(url.absoluteString)\n"
        #expect(PlaylistFile.parse(doubled, base: URL(fileURLWithPath: "/"), format: .m3u)[0].title == "가수 - 노래")
    }

    @Test func m3u_읽기_쓰기() {
        let original = [Track(url: URL(fileURLWithPath: "/a/노래.mp3"), title: "노래", duration: 125),
                         Track(url: URL(string: "https://ice1.somafm.com/groovesalad-128-mp3")!, title: "라디오")]
        let text = PlaylistFile.serialize(original, format: .m3u)
        let parsed = PlaylistFile.parse(text, base: URL(fileURLWithPath: "/"), format: .m3u)
        #expect(parsed.map(\.url) == original.map(\.url))
        #expect(parsed[0].duration == 125)
        #expect(parsed[1].source == .radio)
    }

    @Test func pls_상대경로() {
        let text = "[playlist]\nFile1=sub\\b.mp3\nTitle1=비\nLength1=30\nFile2=http://x.com/stream\nNumberOfEntries=2\n"
        let parsed = PlaylistFile.parse(text, base: URL(fileURLWithPath: "/music"), format: .pls)
        #expect(parsed.count == 2)
        #expect(parsed[0].url.path == "/music/sub/b.mp3")
        #expect(parsed[0].title == "비")
    }

    @Test func 유튜브_주소_구분() {
        #expect(YouTube.isYouTubeURL(URL(string: "https://youtu.be/abc")!))
        #expect(YouTube.isPlaylistURL(URL(string: "https://www.youtube.com/playlist?list=PL1")!))
        #expect(YouTube.isPlaylistURL(URL(string: "https://www.youtube.com/watch?v=a&list=PL1")!))
        #expect(YouTube.isPlaylistURL(URL(string: "https://youtu.be/abc?list=PL1")!))
        #expect(YouTube.isPlaylistURL(URL(string: "https://www.youtube.com/watch?v=a&list=RDa")!), "자동 믹스")
        #expect(!YouTube.isPlaylistURL(URL(string: "https://www.youtube.com/watch?v=a&list=LL")!), "개인 목록은 영상 하나")
        #expect(!YouTube.isPlaylistURL(URL(string: "https://www.youtube.com/watch?v=a")!))
        #expect(Track(url: URL(string: "https://music.youtube.com/watch?v=a")!).source == .youtube)
    }
}

@Suite struct EQTests {
    @Test func eqf_왕복() {
        let p = EQPreset(name: "테스트", preamp: -3.8, bands: [12, -12, 0, 3.8, 0, 0, 0, 0, 0, 0])
        let back = EQFFile.parse(EQFFile.serialize([p]))
        #expect(back.count == 1)
        #expect(back[0].name == "테스트")
        #expect(abs(back[0].bands[0] - 12) < 0.01)
        #expect(abs(back[0].bands[1] + 12) < 0.01)
        #expect(abs(back[0].preamp + 3.8) < 0.4)
    }

    @Test func 헤드룸은_최대증폭만큼_낮춤() {
        #expect(EQPreset(name: "", bands: [3, 6, -2]).headroomPreamp == -6)
        #expect(EQPreset.flat.headroomPreamp == 0)
    }
}

@Suite struct ID3Tests {
    private func tempMP3(_ bytes: [UInt8]) throws -> URL {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString + ".mp3")
        try Data(bytes).write(to: url)
        return url
    }

    @Test func 태그쓰고_다시읽기_한글() throws {
        let audio: [UInt8] = [0xFF, 0xFB, 0x90, 0x00] + [UInt8](repeating: 0x11, count: 400)
        let url = try tempMP3(audio)
        var info = TagInfo()
        info.title = "소리 테스트"
        info.artist = "아티스트"
        info.album = "앨범"
        info.year = "2001"
        info.comment = "메모"
        info.track = "7"
        try ID3.write(info, to: url)
        let back = ID3.read(url: url)
        #expect(back?.title == "소리 테스트")
        #expect(back?.artist == "아티스트")
        #expect(back?.comment == "메모")
        #expect(back?.track == "7")
        // 오디오 데이터는 그대로 남아야 함
        let data = try Data(contentsOf: url)
        #expect(Array(data.suffix(audio.count)) == audio)
    }

    @Test func 앨범그림_프레임은_보존() throws {
        // APIC 프레임 하나만 있는 2.3 태그
        let apic: [UInt8] = [0, 0x69, 0x6D, 0x61, 0x67, 0x65, 0x2F, 0x6A, 0x70, 0x67, 0, 3, 0, 1, 2, 3]
        var frame = Array("APIC".utf8) + ID3.toBE32(apic.count) + [0, 0] + apic
        frame += [UInt8](repeating: 0, count: 10)
        let tag: [UInt8] = [0x49, 0x44, 0x33, 3, 0, 0] + ID3.toSyncsafe(frame.count) + frame
        let url = try tempMP3(tag + [0xFF, 0xFB, 0x90, 0x00])
        var info = TagInfo()
        info.title = "새 제목"
        try ID3.write(info, to: url)
        let parsed = ID3.readV2(try Data(contentsOf: url))
        #expect(parsed?.frames.contains { $0.id == "APIC" && $0.content == apic } == true)
        #expect(parsed?.info.title == "새 제목")
    }

    @Test func v1_CP949_한글() throws {
        var v1 = [UInt8](repeating: 0, count: 128)
        v1[0] = 0x54; v1[1] = 0x41; v1[2] = 0x47
        let name = Array("가요".data(using: TextDecoding.cp949)!)
        for (i, c) in name.enumerated() { v1[3 + i] = c }
        v1[127] = 13
        let info = ID3.readV1(Data(v1))
        #expect(info?.title == "가요")
        #expect(info?.genre == "Pop")
    }
}

@Suite struct SnapTests {
    @Test func 가까운_가장자리에_붙음() {
        let target = CGRect(x: 0, y: 0, width: 100, height: 50)
        let moving = CGRect(x: 105, y: 3, width: 100, height: 50)
        let d = Snap.offset(for: moving, targets: [target], bounds: [], threshold: 10)
        #expect(d.width == -5)
        #expect(d.height == -3)
    }

    @Test func 붙어있는_창_묶음() {
        let rects = [CGRect(x: 0, y: 100, width: 100, height: 50),
                     CGRect(x: 0, y: 50, width: 100, height: 50),
                     CGRect(x: 0, y: 0, width: 100, height: 50),
                     CGRect(x: 500, y: 0, width: 100, height: 50)]
        #expect(Snap.connected(from: 0, rects: rects) == [0, 1, 2])
    }

    @Test func 숨긴_창은_따라오지만_보이는_창을_잇지_않음() {
        let main = CGRect(x: 0, y: 100, width: 100, height: 50)
        let eq = CGRect(x: 0, y: 50, width: 100, height: 50)
        let playlist = CGRect(x: 0, y: 0, width: 100, height: 50)
        #expect(Snap.connected(from: 0, rects: [main, eq, playlist], hidden: [2]) == [0, 1, 2])
        #expect(Snap.connected(from: 0, rects: [main, eq, playlist], hidden: [1]) == [0, 1])
        #expect(Snap.connected(from: 0, rects: [main, eq, playlist], hidden: [1, 2]) == [0, 1, 2])
    }

    @Test func 화면_밖이_된_창은_겹치지_않는_자리에_놓음() {
        let screen = CGRect(x: 0, y: 0, width: 1000, height: 600)
        let size = CGSize(width: 200, height: 100)
        // 아래에 자리가 있으면 바로 아래
        let high = CGRect(x: 300, y: 400, width: 200, height: 100)
        #expect(Snap.freeSpot(for: size, beside: [high], screens: [screen]) == CGRect(x: 300, y: 300, width: 200, height: 100))
        // 화면 맨 아래에 붙어 있고 위는 다른 창이 있으면 오른쪽
        let low = CGRect(x: 300, y: 0, width: 200, height: 100), above = low.offsetBy(dx: 0, dy: 100)
        #expect(Snap.freeSpot(for: size, beside: [low, above], screens: [screen]) == CGRect(x: 500, y: 0, width: 200, height: 100))
        // 들어갈 자리가 없음
        #expect(Snap.freeSpot(for: CGSize(width: 900, height: 550), beside: [low], screens: [screen]) == nil)
    }
}

@Suite struct PlayPositionTests {
    @Test func 플레이어가_시각을_모르면_마지막_위치를_보여_줌() {
        var p = PlayPosition()
        p.begin(at: 10)
        #expect(p.now(sampleTime: nil, rate: 0, duration: 60) == 10)
        #expect(p.now(sampleTime: 88200, rate: 44100, duration: 60) == 12)
        #expect(p.now(sampleTime: nil, rate: 0, duration: 60) == 12)
        #expect(p.now(sampleTime: 44100 * 100, rate: 44100, duration: 60) == 60)
    }

    @Test func 이어_붙인_곡은_처음부터_셈() {
        var p = PlayPosition()
        p.begin(at: 0)
        _ = p.now(sampleTime: 441000, rate: 44100, duration: 10)
        p.advance(by: 441000)
        #expect(p.now(sampleTime: nil, rate: 0, duration: 30) == 0)
        #expect(p.now(sampleTime: 441000 + 44100, rate: 44100, duration: 30) == 1)
        p.begin(at: 0)
        #expect(p.now(sampleTime: nil, rate: 0, duration: 30) == 0)
    }
}

@Suite struct ShortcutKeyTests {
    @Test func 한글_입력_상태에서도_글자를_알아냄() {
        #expect(ShortcutKey.letter("ㅋ", keyCode: 6) == "z")
        #expect(ShortcutKey.letter("ㅌ", keyCode: 7) == "x")
        #expect(ShortcutKey.letter("Z", keyCode: 6) == "z")
        // 영문 자판 배열이 다르면(드보락 등) 자리보다 글자를 따름
        #expect(ShortcutKey.letter("j", keyCode: 8) == "j")
        #expect(ShortcutKey.letter("ㅁ", keyCode: 0) == nil)
    }
}

@Suite struct GitHubRefusalTests {
    private func text(_ status: Int, _ headers: [String: String] = [:]) -> String {
        GitHubRefusal.text(status: status, now: Date(timeIntervalSince1970: 0), timeZone: TimeZone(secondsFromGMT: 0)!) { headers[$0] }
    }

    @Test func 조회_한도를_넘으면_까닭과_다시_할_시각을_알림() {
        let s = text(403, ["X-RateLimit-Remaining": "0", "X-RateLimit-Reset": "55200"])  // 15:20
        #expect(s.contains("조회 한도를 넘었습니다"))
        #expect(s.contains("오후 3:21 이후에"))
        #expect(text(429, ["X-RateLimit-Remaining": "0"]).contains("한 시간쯤 뒤에"))
    }

    @Test func 한도가_아닌_거절은_한도라고_하지_않음() {
        #expect(!text(403).contains("한도"))
        #expect(text(503).contains("GitHub 서버에 문제"))
        #expect(text(404) == "서버 응답 404")
    }
}

@Suite struct ThemeTests {
    @Test func 내장테마_10개_시각화색_24개() {
        #expect(Theme.builtIns.count == 10)
        #expect(Theme.builtIns.allSatisfy { $0.vis.count == 24 })
    }

    @Test func pledit와_viscolor로_테마만들기() {
        let pledit = "[Text]\nNormal=#112233\nCurrent=#FFFFFF\nNormalBG=#000000\nSelectedBG=#0000C6\n"
        let vis = "1,2,3, // a\n4,5,6\n"
        let t = WinampSkinColors.theme(named: "x", base: .base291, pledit: pledit, viscolor: vis)
        #expect(t.listText == RGB(hex: "#112233"))
        #expect(t.vis.count == 24)
        #expect(t.vis[1] == RGB(r255: 4, g255: 5, b255: 6))
        #expect(t.vis[2] == Theme.base291.vis[2])
    }

    @Test func 시간표시() {
        #expect(TimeFormat.short(125) == "2:05")
        #expect(TimeFormat.long(3725) == "1:02:05")
        #expect(TimeFormat.clock(65) == "01:05")
    }
}

@Suite struct SpectrumTests {
    @Test func 사인파는_해당대역이_가장큼() {
        let sr = 44100.0
        let samples = (0..<1024).map { Float(sin(2 * Double.pi * 1000 * Double($0) / sr)) * 0.5 }
        let bands = SpectrumAnalyzer().bands(samples, count: 19, sampleRate: sr)
        let peak = bands.indices.max { bands[$0] < bands[$1] }!
        let f0 = 50 * pow(16000.0 / 50, Double(peak) / 19)
        let f1 = 50 * pow(16000.0 / 50, Double(peak + 1) / 19)
        #expect(f0 <= 1100 && f1 >= 900)
    }
}

@Suite struct ReleasePageTests {
    @Test func 넘겨준_주소에서_태그와_파일_주소를_읽음() throws {
        // 저장소 이름이 바뀌면 끝 주소에는 새 이름이 들어 있음
        let p = try #require(ReleasePage(URL(string: "https://github.com/new/name/releases/tag/v0.5.5")!))
        #expect(p.tag == "v0.5.5")
        #expect(p.file("a-0.5.5.zip.sha256").absoluteString == "https://github.com/new/name/releases/download/v0.5.5/a-0.5.5.zip.sha256")
        #expect(ReleasePage(URL(string: "https://github.com/a/b/releases/tag/v1%2B2")!)?.tag == "v1+2")
    }

    @Test func 태그_주소가_아니면_최신으로_보지_않음() throws {
        let list = URL(string: "https://github.com/a/b/releases")!
        #expect(ReleasePage(list) == nil && ReleasePage.isEmptyList(list))
        for s in ["https://github.com/a/b/releases/latest", "https://github.com/login", "https://github.com/a/b/releases/tag", "http://wifi.example/"] {
            let u = URL(string: s)!
            #expect(ReleasePage(u) == nil && !ReleasePage.isEmptyList(u))
        }
    }
}

@Suite struct ChecksumTests {
    @Test func picksHashForNamedFile() {
        let a = String(repeating: "a", count: 64), b = String(repeating: "B", count: 64)
        let sums = "\(a)  yt-dlp\n\(b)  yt-dlp_macos\n"
        #expect(Checksum.expected(in: sums, for: "yt-dlp_macos") == b.lowercased())
        #expect(Checksum.expected(in: "\(a) *deno.zip", for: "deno.zip") == a)
        #expect(Checksum.expected(in: sums, for: "없는파일") == nil)
    }
}

@Suite struct AppVersionTests {
    @Test func comparesVersions() {
        #expect(AppVersion.isNewer("v0.2.0", than: "0.1.9"))
        #expect(AppVersion.isNewer("0.10.0", than: "0.9.9"))
        #expect(!AppVersion.isNewer("v0.2", than: "0.2.0"))
        #expect(!AppVersion.isNewer("0.1.0", than: "0.1.1"))
    }
}

@Suite struct LyricsTests {
    @Test func lrc_시간순_정렬과_정보태그_무시() {
        let text = "[ar:가수]\n[ti:제목]\n[00:12.50]둘째 줄\n[00:01.00][00:20]반복 줄\n[01:02:30]셋째 줄"
        let l = Lyrics.parse(text)
        #expect(l.isSynced)
        #expect(l.lines.map(\.text) == ["반복 줄", "둘째 줄", "반복 줄", "셋째 줄"])
        #expect(l.lines.map { $0.time ?? -1 } == [1, 12.5, 20, 62.3])
        #expect(l.index(at: 0.5) == nil)
        #expect(l.index(at: 13) == 1)
        #expect(l.index(at: 999) == 3)
    }

    @Test func lrc_offset은_가사를_앞당김() {
        let l = Lyrics.parse("[offset:500]\n[00:10.00]가")
        #expect(l.lines.first?.time == 9.5)
    }

    @Test func 시간없는_가사는_일반가사() {
        let l = Lyrics.parse("\n첫 줄\n\n둘째 줄\n")
        #expect(!l.isSynced)
        #expect(l.lines.map(\.text) == ["첫 줄", "", "둘째 줄"])
        #expect(l.index(at: 5) == nil)
    }
}

@Suite struct ReplayGainTests {
    @Test func 값_읽기() {
        #expect(ReplayGain.parseGain("-6.54 dB") == -6.54)
        #expect(ReplayGain.parseGain("+1.20 dB") == 1.2)
        #expect(ReplayGain.parseGain("\u{2212}3,5 dB") == -3.5)
        #expect(ReplayGain.parseGain("없음") == nil)
        let v = ReplayGain.values(from: ["REPLAYGAIN_TRACK_GAIN": "-6 dB", "replaygain_album_gain": "-4 dB"])
        #expect(v == ReplayGain.Values(trackGain: -6, albumGain: -4))
    }

    @Test func 음량은_줄이기만_함() {
        let v = ReplayGain.Values(trackGain: -6.0206, albumGain: 3)
        #expect(abs(ReplayGain.factor(v, mode: .track) - 0.5) < 0.001)
        #expect(ReplayGain.factor(v, mode: .album) == 1)
        #expect(ReplayGain.factor(v, mode: .off) == 1)
        #expect(abs(ReplayGain.factor(ReplayGain.Values(trackGain: -6.0206), mode: .album) - 0.5) < 0.001)
    }

    @Test func id3_TXXX와_USLT() {
        func frame(_ id: String, _ body: [UInt8]) -> ID3.RawFrame { ID3.RawFrame(id: id, flags: [0, 0], content: body) }
        let txxx = frame("TXXX", [3] + Array("REPLAYGAIN_TRACK_GAIN".utf8) + [0] + Array("-7.10 dB".utf8))
        let uslt = frame("USLT", [3] + Array("kor".utf8) + [0] + Array("[00:01.00]안녕\n".utf8))
        let e = ID3.extras([txxx, uslt])
        #expect(e.userText["REPLAYGAIN_TRACK_GAIN"] == "-7.10 dB")
        #expect(e.lyrics == "[00:01.00]안녕")
    }
}

@Suite struct ScrobbleTests {
    @Test func 기록_기준() {
        #expect(Scrobble.threshold(duration: 30) == nil)
        #expect(Scrobble.threshold(duration: 200) == 100)
        #expect(Scrobble.threshold(duration: 1000) == 240)
        #expect(Scrobble.shouldScrobble(duration: 200, played: 100))
        #expect(!Scrobble.shouldScrobble(duration: 200, played: 99))
    }

    @Test func 서명은_format을_빼고_이름순() {
        // md5("api_keyxxmethodauth.getTokensecret")
        let sig = Scrobble.signature(["method": "auth.getToken", "api_key": "xx", "format": "json"], secret: "secret")
        #expect(sig == "8b6693a590f6bfb08f0cdd6c71fedef3")
        #expect(sig == Scrobble.signature(["api_key": "xx", "method": "auth.getToken"], secret: "secret"))
        #expect(String(decoding: Scrobble.formBody(["b": "가 나", "a": "1&2"]), as: UTF8.self)
                == "a=1%262&b=%EA%B0%80%20%EB%82%98")
    }
}

@Suite struct AlbumTests {
    /// 앨범 A 3곡, 앨범 없는 곡 1, 앨범 B 2곡
    private func list() -> Playlist {
        let a = (0..<3).map { Track(url: URL(fileURLWithPath: "/m/A/\($0).mp3"), group: "/m/A") }
        let loose = [Track(url: URL(fileURLWithPath: "/m/x.mp3"))]
        let b = (0..<2).map { Track(url: URL(fileURLWithPath: "/m/B/\($0).mp3"), group: "/m/B") }
        return Playlist(tracks: a + loose + b)
    }

    @Test func 붙어있는_같은앨범이_한구간() {
        #expect(list().albums == [0..<3, 3..<4, 4..<6])
        #expect(list().tracks[0].groupName == "A")
    }

    @Test func 셔플은_앨범안에서만_섞고_앨범순서대로() {
        for _ in 0..<20 {
            let p = list()
            p.currentIndex = 0
            var order = [0]
            while let n = p.nextIndex(shuffle: true, repeat: false) {
                order.append(n)
                p.currentIndex = n
            }
            #expect(order.count == 6)
            #expect(Set(order[0..<3]) == [0, 1, 2])
            #expect(order[3] == 3)
            #expect(Set(order[4..<6]) == [4, 5])
        }
    }

    @Test func 다음_이전_앨범() {
        let p = list()
        p.currentIndex = 1
        #expect(p.nextAlbumIndex(shuffle: false, repeat: false) == 3)
        p.currentIndex = 5
        #expect(p.nextAlbumIndex(shuffle: false, repeat: false) == nil)
        #expect(p.nextAlbumIndex(shuffle: false, repeat: true) == 0)
        #expect(p.previousAlbumIndex(shuffle: false, repeat: false) == 3)
        p.currentIndex = 0
        #expect(p.previousAlbumIndex(shuffle: false, repeat: true) == 4)
        let s = p.nextAlbumIndex(shuffle: true, repeat: false)
        #expect(s == 3)
        p.currentIndex = 3
        #expect([4, 5].contains(p.nextAlbumIndex(shuffle: true, repeat: false) ?? -1))
    }

    @Test func m3u에_앨범이_저장됨() {
        let text = PlaylistFile.serialize(list().tracks, format: .m3u)
        let back = PlaylistFile.parse(text, base: URL(fileURLWithPath: "/"), format: .m3u)
        #expect(back.map(\.group) == ["/m/A", "/m/A", "/m/A", nil, "/m/B", "/m/B"])
    }
}

// 유튜브 받기의 글자 처리. 기준값은 Windows판 테스트(windows/tests/CoreTests.cs)와 같음
@Suite struct DownloadTextTests {
    @Test func 받기_제목_정리() {
        let titles = ["🎄[MV] IU(아이유) _ Blueming(블루밍) (Official Video) ♥", "【playlist】 𝐏𝐥𝐚𝐲𝐥𝐢𝐬𝐭｜어쿠스틱 감성 모음",
                      "NewJeans (뉴진스) 'Ditto' Official MV (side A)", "AC/DC - Back In Black: Live?", "con", "  ...  ",
                      "[가사] 아이유 - 밤편지 [4K]", "Hello | World"]
        #expect(titles.map { DownloadText.cleanTitle($0) } == [
            "IU(아이유) _ Blueming(블루밍) (Official Video)", "Playlist 어쿠스틱 감성 모음", "NewJeans (뉴진스) 'Ditto' Official MV (side A)",
            "AC/DC - Back In Black: Live?", "con", "", "아이유 - 밤편지 [4K]", "Hello World"])
        #expect(titles.map { DownloadText.sanitize($0) } == [
            "IU(아이유) _ Blueming(블루밍)", "Playlist 어쿠스틱 감성 모음", "NewJeans (뉴진스) 'Ditto' Official MV (side A)",
            "ACDC - Back In Black Live", "_con", "untitled", "아이유 - 밤편지", "Hello World"])
    }

    @Test func 받기_챕터_정리와_가수_나누기() {
        func check(_ input: [String], _ strip: [String], _ bare: [String], _ changed: Bool, _ artistFirst: Bool) {
            let chs = input.enumerated().map { Chapter(Double($0.offset * 100), Double(($0.offset + 1) * 100), $0.element) }
            let st = DownloadText.stripChapterNumbers(chs)
            #expect(st.map(\.title) == strip, "번호 떼기")
            let (b, ch) = DownloadText.splitBareChapters(st)
            #expect(b.map(\.title) == bare, "가수 나누기")
            #expect(ch == changed, "바뀜")
            #expect(DownloadText.chapterArtistFirst(b.map(\.title)) == artistFirst, "가수 먼저")
        }
        check(["1. Remioromen - 粉雪", "2. YUI - Good-bye days", "3. Aqua Timez - 千の夜をこえて"],
              ["Remioromen - 粉雪", "YUI - Good-bye days", "Aqua Timez - 千の夜をこえて"],
              ["Remioromen - 粉雪", "YUI - Good-bye days", "Aqua Timez - 千の夜をこえて"], false, true)
        check(["粉雪(Konayuki) Remioromen", "Good-bye days YUI", "千の夜をこえて Aqua Timez", "Aozora Remioromen"],
              ["粉雪(Konayuki) Remioromen", "Good-bye days YUI", "千の夜をこえて Aqua Timez", "Aozora Remioromen"],
              ["Remioromen - 粉雪(Konayuki)", "YUI - Good-bye days", "千の夜をこえて Aqua Timez", "Remioromen - Aozora"], true, true)
        check(["Last Christmas Wham!", "White Christmas", "Merry Christmas Mr. Lawrence"],
              ["Last Christmas Wham!", "White Christmas", "Merry Christmas Mr. Lawrence"],
              ["Last Christmas Wham!", "White Christmas", "Merry Christmas Mr. Lawrence"], false, true)
        check(["'Ah-Choo' - Lovelyz", "Cover - IU", "Ditto - NewJeans"],
              ["'Ah-Choo' - Lovelyz", "Cover - IU", "Ditto - NewJeans"],
              ["'Ah-Choo' - Lovelyz", "Cover - IU", "Ditto - NewJeans"], false, false)
        check(["DAY6(데이식스) - 예뻤어", "aespa (에스파) - Next Level"],
              ["DAY6(데이식스) - 예뻤어", "aespa (에스파) - Next Level"],
              ["DAY6(데이식스) - 예뻤어", "aespa (에스파) - Next Level"], false, true)
        check(["Winter Song (1994)", "Snow Flower (2004)"],
              ["Winter Song", "Snow Flower"], ["Winter Song", "Snow Flower"], false, true)
    }

    @Test func 받기_챕터_목록_읽기() throws {
        let c = try DownloadText.parseChapters("00:00 첫 곡\n\n03:05 - 둘째\n1:02:03 셋째", duration: 4000)
        #expect(c.count == 3)
        #expect(c[1].start == 185)
        #expect(c[1].end == 3723)
        #expect(c[2].end == 4000)
        #expect(c[1].title == "둘째")
        #expect(DownloadText.formatTime(185) == "03:05")
        #expect(DownloadText.formatTime(3723) == "1:02:03")
        func err(_ text: String, _ d: Double?) -> String {
            do {
                _ = try DownloadText.parseChapters(text, duration: d)
                return ""
            } catch {
                return (error as? ChapterFormatError)?.message ?? ""
            }
        }
        #expect(err("00:00 a\n잘못된 줄", nil).hasPrefix("2번째 줄"), "형식 오류 줄 번호")
        #expect(err("01:00 a\n00:30 b", nil).hasPrefix("시각이 앞 줄보다"), "순서 오류")
        #expect(err("00:00 a\n10:00 b", 300).hasPrefix("마지막 챕터 시각"), "길이 초과")
        #expect(DownloadText.chaptersToText(Array(c.prefix(2))) == "00:00 첫 곡\n03:05 둘째")
        #expect(DownloadText.defaultChapterMode("mp3", "00:00 a") == 2)
        #expect(DownloadText.defaultChapterMode("mp4", "00:00 a") == 1)
        #expect(DownloadText.defaultChapterMode("mp3", " ") == 0)
    }

    @Test func 받기_곡정보() {
        let empty = MediaInfo()
        var m = DownloadText.music(empty, "IU - 밤편지 (Official MV)", .video)
        #expect(m.title == "밤편지" && m.artist == "IU")
        m = DownloadText.music(empty, "밤편지 - 아이유", .songFirst)
        #expect(m.title == "밤편지" && m.artist == "아이유")
        m = DownloadText.music(empty, "아이유 - '밤편지'", .artistFirst)
        #expect(m.title == "밤편지" && m.artist == "아이유")
        var official = MediaInfo()
        official.track = "Real Song"
        official.artists = ["A", "B"]
        official.album = "Alb"
        official.year = "2020"
        official.trackNumber = "3"
        m = DownloadText.music(official, "x", .video)
        #expect(m.title == "Real Song" && m.artist == "A, B" && m.album == "Alb" && m.year == "2020" && m.trackNo == "3")
        m = DownloadText.music(empty, "그냥 제목", .video)
        #expect(m.title == "그냥 제목" && m.artist == nil)
        var topic = MediaInfo()
        topic.uploader = "아이유 - Topic"
        #expect(DownloadText.tags(topic, "그냥 제목", .video, nil).artist == "아이유")
        #expect(DownloadText.genre("Music") == "Pop")
        #expect(DownloadText.genre("없는 분류") == "Misc")
    }

    @Test func 받기_주소() {
        let u = DownloadText.extractUrls("이거 youtu.be/abcdefghijk) 와 \"https://www.youtube.com/watch?v=AAAAAAAAAAA&list=PL123\" 그리고 youtu.be/abcdefghijk")
        #expect(u == ["https://youtu.be/abcdefghijk", "https://www.youtube.com/watch?v=AAAAAAAAAAA&list=PL123"])
        let a = DownloadText.videoAndList(u[0])
        #expect(a.video == "abcdefghijk" && a.list == nil)
        let b = DownloadText.videoAndList(u[1])
        #expect(b.video == "AAAAAAAAAAA" && b.list == "PL123")
        #expect(DownloadText.urlKey("https://www.youtube.com/shorts/BBBBBBBBBBB") == "v:BBBBBBBBBBB")
        #expect(DownloadText.onlyVideo(u[1]) == "https://www.youtube.com/watch?v=AAAAAAAAAAA")
        #expect(DownloadText.onlyList(u[1]) == "https://www.youtube.com/playlist?list=PL123")
        #expect(DownloadText.isPersonalList("LL") && !DownloadText.isPersonalList("RDabc") && !DownloadText.isPersonalList("PL1"), "개인 목록")
        let mix = "https://www.youtube.com/watch?v=AAAAAAAAAAA&list=RDabc"
        #expect(DownloadText.onlyList(mix + "&start_radio=1") == mix)
        #expect(DownloadText.urlKey(mix) == "l:RDabc")
        #expect(DownloadText.mixLimitArgs(mix) == ["--playlist-items", ":50"] && DownloadText.mixLimitArgs(u[1]).isEmpty)
        #expect(DownloadText.mixNote(mix, count: 50) == " · 믹스 50곡까지" && DownloadText.mixNote(mix, count: 49).isEmpty)
        #expect(DownloadText.videoFormat("1080p", 0) == "bestvideo*[height<=1080]+bestaudio/best[height<=1080]")
        #expect(DownloadText.friendly("ERROR: HTTP Error 429: Too Many Requests").short == "요청이 너무 많아 유튜브가 잠시 막았습니다")
        #expect(DownloadText.friendly("ERROR: [youtube] abcdefghijk: 이상한 일").short == "이상한 일")
    }

    @Test func 받기_앨범_번호와_태그_바꾸기() throws {
        #expect(DownloadText.renumber("_new 001.002 - 밤편지.mp3", 3, 12) == "03 - 밤편지.mp3")
        #expect(DownloadText.renumber("1999 - Prince.mp3", 1, 120) == "001 - 1999 - Prince.mp3")
        #expect(DownloadText.renumber("07 - 노래.mp3", 2, 9) == "02 - 노래.mp3")
        #expect(DownloadText.numberedName(1, 5, "곡", "mp3") == "01 - 곡.mp3")
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("soriamp-test-\(UUID().uuidString).mp3")
        defer { try? FileManager.default.removeItem(at: url) }
        try Data([0xFF, 0xFB, 0x90, 0x00] + [UInt8](repeating: 0, count: 400)).write(to: url)
        var info = TagInfo()
        info.title = "곡명"
        info.artist = "가수"
        info.album = "옛 앨범"
        try ID3.write(info, to: url)
        try ID3.setFrames(["TALB": "새 앨범", "TPE2": "여러 가수", "TRCK": "2/9"], to: url)
        let t = ID3.read(url: url)
        #expect(t?.title == "곡명" && t?.artist == "가수" && t?.album == "새 앨범" && t?.track == "2/9")
        #expect(ID3.frameText("TPE2", in: url) == "여러 가수")
        #expect(ID3.frameText("TCOM", in: url) == "")
        try ID3.setFrames(["TPE2": ""], to: url)
        #expect(ID3.frameText("TPE2", in: url) == "")
        #expect(ID3.read(url: url)?.album == "새 앨범")
        #expect(try Data(contentsOf: url).dropFirst(10).contains(0xFB), "오디오 보존")
    }
}

struct McpSetupTests {
    private let app = "/Applications/SoriAmp.app/Contents/MacOS/SoriAmp"

    private func claude(_ entry: String) -> McpState {
        McpSetup.claudeState(config: Data(#"{"numStartups":3,"mcpServers":{"other":{"command":"x"},\#(entry)}}"#.utf8), app: app)
    }

    @Test func 클로드_상태() {
        #expect(McpSetup.claudeState(config: nil, app: app) == .notRegistered)
        #expect(McpSetup.claudeState(config: Data("{}".utf8), app: app) == .notRegistered)
        #expect(claude(#""soriamp":{"command":"x"}"#) == .notRegistered)
        #expect(claude(#""mallang-soriamp":{"type":"stdio","command":"\#(app)","args":["mcp"],"env":{}}"#) == .registered)
        #expect(claude(#""mallang-soriamp":{"command":"/옛 위치/SoriAmp","args":["mcp"]}"#) == .different("/옛 위치/SoriAmp mcp"))
        #expect(claude(#""mallang-soriamp":{"command":"\#(app)"}"#) == .different(app), "mcp 인수가 없으면 앱만 켜짐")
        #expect(claude(#""mallang-soriamp":{"type":"http","url":"http://localhost:1"}"#) == .different("http://localhost:1"))
        guard case .unknown = McpSetup.claudeState(config: Data("{깨짐".utf8), app: app) else { Issue.record("깨진 설정"); return }
    }

    @Test func 코덱스_상태() {
        func state(_ status: Int32, _ out: String, _ err: String = "") -> McpState {
            McpSetup.codexState(status: status, stdout: Data(out.utf8), stderr: err, app: app)
        }
        func entry(_ command: String, _ enabled: Bool) -> String {
            #"{"name":"mallang-soriamp","enabled":\#(enabled),"transport":{"type":"stdio","command":"\#(command)","args":["mcp"],"env":null}}"#
        }
        #expect(state(1, "", "Error: No MCP server named 'mallang-soriamp' found.\n") == .notRegistered)
        #expect(state(1, "", "Error: failed\n\n  Caused by: x\n") == .unknown("Error: failed\nCaused by: x"))
        #expect(state(0, entry(app, true)) == .registered)
        #expect(state(0, entry("/x/SoriAmp", true)) == .different("/x/SoriAmp mcp"))
        #expect(state(0, entry(app, false)) == .different(app + " mcp (꺼져 있음)"))
        #expect(state(0, "?") == .unknown("Codex의 답을 읽을 수 없음"))
    }

    @Test func 앞선_판의_등록() {
        func old(_ command: String, _ args: String) -> McpState {
            McpSetup.claudeState(config: Data(#"{"mcpServers":{"soriamp":{"command":"\#(command)","args":\#(args)}}}"#.utf8), app: app, name: McpSetup.oldServer)
        }
        #expect(McpSetup.isOldApp(old("/Applications/Hossam SoriAmp.app/Contents/MacOS/Hossam SoriAmp", #"["mcp"]"#)))
        #expect(McpSetup.isOldApp(old("/Applications/SoriAmp.app/Contents/MacOS/SoriAmp2", #"["mcp"]"#)) == false, "사용자가 넣은 다른 것")
        #expect(McpSetup.isOldApp(old("/x/SoriAmp", "[]")) == false)
        #expect(McpSetup.isOldApp(.notRegistered) == false)
        #expect(McpSetup.removeArgs(.codex, name: McpSetup.oldServer) == ["mcp", "remove", "soriamp"])
    }

    @Test func 옛_등록이_있는_Orca_계정만_찾음() throws {
        let base = FileManager.default.temporaryDirectory.appendingPathComponent("soriamp_test_" + UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: base) }
        func write(_ path: String, _ text: String) throws {
            let file = base.appendingPathComponent(path)
            try FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
            try Data(text.utf8).write(to: file)
        }
        #expect(McpSetup.orcaHomes(.claude, in: base).isEmpty, "Orca가 없음")
        try write("orca/claude-profiles/a/home/.claude.json", #"{"mcpServers":{"soriamp":{"command":"/x/SoriAmp","args":["mcp"]}}}"#)
        try write("orca/claude-profiles/b/home/.claude.json", #"{"mcpServers":{"mallang-soriamp":{}}}"#)
        try write("orca/claude-profiles/c/home/settings.json", "{}")
        try write("orca/claude-profiles/selected-host", "")
        try write("orca/codex-accounts/d/home/config.toml", "[mcp_servers.soriamp]\ncommand = \"/x/SoriAmp\"\n")
        try write("orca/codex-accounts/e/home/config.toml", "[mcp_servers.mallang-soriamp]\n")
        #expect(McpSetup.orcaHomes(.claude, in: base) == [base.path + "/orca/claude-profiles/a/home"])
        #expect(McpSetup.orcaHomes(.codex, in: base) == [base.path + "/orca/codex-accounts/d/home"])
    }

    @Test func 등록_명령() {
        #expect(McpSetup.addArgs(.claude, app: app) == ["mcp", "add", "mallang-soriamp", "-s", "user", "--", app, "mcp"])
        #expect(McpSetup.addArgs(.codex, app: app) == ["mcp", "add", "mallang-soriamp", "--", app, "mcp"])
        #expect(McpSetup.removeArgs(.claude) == ["mcp", "remove", "mallang-soriamp", "-s", "user"])
        #expect(McpSetup.removeArgs(.codex) == ["mcp", "remove", "mallang-soriamp"])
        #expect(McpSetup.shellLine(.claude, McpSetup.addArgs(.claude, app: app)) == "claude mcp add mallang-soriamp -s user -- \(app) mcp")
        #expect(McpSetup.shellLine(.codex, McpSetup.addArgs(.codex, app: "/A b/It's")) == #"codex mcp add mallang-soriamp -- '/A b/It'\''s' mcp"#)
        let old = Data(#"{"mcpServers":{"mallang-soriamp":{"command":"/x"}}}"#.utf8)
        #expect(McpSetup.claudeRestoreArgs(config: old) == ["mcp", "add-json", "mallang-soriamp", #"{"command":"/x"}"#, "-s", "user"])
        #expect(McpSetup.claudeRestoreArgs(config: Data("{}".utf8)) == nil)
    }

    @Test func 실행파일_찾기와_임시위치() {
        let dirs = McpSetup.searchDirs(home: "/h", path: "/usr/bin:/opt/homebrew/bin", nodeVersions: ["v9.1.0", "v22.3.0"])
        #expect(dirs.prefix(3) == ["/usr/bin", "/opt/homebrew/bin", "/h/.local/bin"])
        #expect(dirs.filter { $0 == "/opt/homebrew/bin" }.count == 1)
        #expect(dirs.suffix(2) == ["/h/.nvm/versions/node/v22.3.0/bin", "/h/.nvm/versions/node/v9.1.0/bin"], "새 node 먼저")
        let there: Set = ["/h/.local/bin/claude", "/h/.bun/bin/claude"]
        #expect(McpSetup.find("claude", in: dirs, isExecutable: there.contains) == "/h/.local/bin/claude")
        #expect(McpSetup.find("codex", in: dirs, isExecutable: there.contains) == nil)
        #expect(!McpSetup.isTemporary(app, tempDir: "/var/folders/ab/T/"))
        #expect(!McpSetup.isTemporary("/Users/a/tmp/SoriAmp", tempDir: ""))
        #expect(McpSetup.isTemporary("/private/var/folders/ab/X/AppTranslocation/1-2/d/SoriAmp.app/Contents/MacOS/SoriAmp", tempDir: ""))
        #expect(McpSetup.isTemporary("/private/tmp/SoriAmp.app/Contents/MacOS/SoriAmp", tempDir: ""))
        #expect(McpSetup.isTemporary("/my/temp/SoriAmp", tempDir: "/my/temp/"))
    }
}
