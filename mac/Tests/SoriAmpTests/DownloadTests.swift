import Foundation
import Testing
@testable import SoriAmp
import SoriAmpCore

private func folder() throws -> String {
    let d = FileManager.default.temporaryDirectory.appendingPathComponent("soriamp_test_" + UUID().uuidString).path
    try FileManager.default.createDirectory(atPath: d, withIntermediateDirectories: true)
    return d
}

private func song(_ dir: String, _ name: String, artist: String = "가수") throws -> String {
    let p = dir + "/" + name
    try Data(repeating: 0x55, count: 64).write(to: URL(fileURLWithPath: p))
    try ID3.setFrames(["TIT2": name, "TPE1": artist], to: URL(fileURLWithPath: p))
    return p
}

private func names(_ dir: String) throws -> [String] {
    try FileManager.default.contentsOfDirectory(atPath: dir).sorted()
}

private func tag(_ dir: String, _ name: String) -> TagInfo? { ID3.read(url: URL(fileURLWithPath: dir + "/" + name)) }

@Suite struct AlbumTests {
    @Test func 기존_앨범의_숫자_순서를_지키며_사이에_넣음() throws {
        let d = try folder()
        for n in ["1 - a.mp3", "2 - b.mp3", "10 - c.mp3"] { _ = try song(d, n) }
        let b = try AlbumBuilder(name: "앨범", outdir: "", folder: d, insertAt: 2)
        _ = try song((b.nextPath("새 곡", 0) as NSString).deletingLastPathComponent, (b.nextPath("새 곡", 1) as NSString).lastPathComponent)
        let saved = try b.finish { _ in }
        #expect(try names(d) == ["01 - a.mp3", "02 - b.mp3", "03 - 새 곡.mp3", "04 - c.mp3"])
        #expect(saved == [1: [d + "/03 - 새 곡.mp3"]])
        #expect(tag(d, "04 - c.mp3")?.track == "4/4" && tag(d, "04 - c.mp3")?.album == "앨범")
    }

    @Test func 새_곡이_없으면_앨범을_건드리지_않음() throws {
        let d = try folder()
        for n in ["1 - a.mp3", "10 - c.mp3"] { _ = try song(d, n) }
        let b = try AlbumBuilder(name: "앨범", outdir: "", folder: d)
        _ = b.nextPath("실패한 곡", 0)
        b.discard(0)
        #expect(try b.finish { _ in }.isEmpty)
        #expect(try names(d) == ["1 - a.mp3", "10 - c.mp3"] && tag(d, "1 - a.mp3")?.track == "")
    }

    @Test func 도중에_실패하면_이름을_모두_되돌림() throws {
        let d = try folder(), out = try folder()
        for n in ["1 - a.mp3", "2 - b.mp3"] { _ = try song(d, n) }
        let b = try AlbumBuilder(name: "앨범", outdir: out, folder: d)
        let fresh = b.nextPath("새 곡", 0)
        _ = try song((fresh as NSString).deletingLastPathComponent, (fresh as NSString).lastPathComponent)
        let before = try names(d)
        // 폴더의 2번 곡을 옮길 수 없게 잠금
        try FileManager.default.setAttributes([.immutable: true], ofItemAtPath: d + "/2 - b.mp3")
        let e = #expect(throws: AlbumBuilder.Failure.self) { try b.finish { _ in } }
        try FileManager.default.setAttributes([.immutable: false], ofItemAtPath: d + "/2 - b.mp3")
        #expect(try names(d) == before)
        // 받은 새 곡은 버리지 않고 저장 폴더에 남김
        #expect(try names(out) == ["새 곡.mp3"] && e?.kept == [0: [out + "/새 곡.mp3"]])
    }

    @Test func 읽을_수_없는_앨범_폴더는_시작하지_않음() throws {
        #expect(throws: (any Error).self) { try AlbumBuilder(name: "", outdir: "", folder: "/없는 폴더") }
    }
}

@Suite(.enabled(if: Tools.path("ffmpeg") != nil && Tools.path("ffprobe") != nil)) struct FileTagTests {
    @Test(arguments: ["flac", "ogg", "opus", "m4a", "wav"]) func 형식마다_제목과_가수를_읽음(ext: String) throws {
        let p = try folder() + "/01." + ext
        try Engine.runFfmpeg(["-f", "lavfi", "-i", "sine=duration=1"] + (ext == "ogg" ? ["-c:a", "flac"] : [])
            + ["-metadata", "title=제목", "-metadata", "artist=가수", "-metadata", "album=앨범", p], total: 0, nil, label: "", progress: nil)
        let t = MetadataLoader.load(Track(url: URL(fileURLWithPath: p)))
        #expect(t.title == "제목" && t.artist == "가수" && t.album == "앨범")
        #expect(abs((t.duration ?? 0) - 1) < 0.1)
    }

    /// ffmpeg에 없는 기능을 쓰면 합치기가 늘 실패함
    @Test func 합칠_음성을_맞추는_필터를_쓸_수_있음() throws {
        let p = try folder() + "/out.wav"
        try Engine.runFfmpeg(["-f", "lavfi", "-i", "sine=duration=1:r=44100", "-af", Engine.sameAudio, p], total: 0, nil, label: "", progress: nil)
        #expect(abs(Engine.probeDuration(p) - 1) < 0.01)
    }
}

@Suite(.enabled(if: Tools.path("ffmpeg") != nil && Tools.path("ffprobe") != nil)) struct SameSongTests {
    private func tone(_ dir: String, _ name: String, seconds: Int, kbps: Int, title: String = "제목", artist: String = "가수") throws -> String {
        let p = dir + "/" + name
        try Engine.runFfmpeg(["-f", "lavfi", "-i", "sine=duration=\(seconds)", "-b:a", "\(kbps)k", "-metadata", "title=" + title,
                              "-metadata", "artist=" + artist, "-id3v2_version", "3", p], total: 0, nil, label: "", progress: nil)
        return p
    }

    @Test func 이름만_같고_다른_곡은_둘_다_남김() throws {
        let d = try folder(), w = try folder()
        _ = try tone(d, "곡.mp3", seconds: 5, kbps: 64, artist: "다른 가수")
        _ = try tone(d, "라이브.mp3", seconds: 9, kbps: 64)
        try Data().write(to: URL(fileURLWithPath: d + "/빈 파일.mp3"))
        let r = try Engine.saveBetterMp3(tone(w, "out.mp3", seconds: 5, kbps: 320), as: d + "/곡.mp3", RunContext())
        #expect(r.isNew && r.files == [d + "/곡 (2).mp3"])
        #expect(try names(d).count == 4)
    }

    @Test func 같은_곡은_음질이_좋은_쪽을_남김() throws {
        let d = try folder(), w = try folder()
        _ = try tone(d, "있던 곡.mp3", seconds: 5, kbps: 320)
        let r = try Engine.saveBetterMp3(tone(w, "out.mp3", seconds: 5, kbps: 128), as: d + "/곡.mp3", RunContext())
        #expect(!r.isNew && r.files == [d + "/있던 곡.mp3"])
        #expect(try names(d) == ["있던 곡.mp3"])
    }
}

@Suite struct BrokenFileTests {
    /// ffprobe는 빈 flac의 샘플레이트를 0으로 알려 줌. 그대로 재생에 넘기면 앱이 꺼짐
    @Test func 빈_파일은_열지_않음() throws {
        let f = URL(fileURLWithPath: try folder() + "/빈 곡.flac")
        try Data().write(to: f)
        #expect(throws: (any Error).self) { try MediaResolver.localFile(f) }
    }
}

@Suite struct ToolRunTests {
    @Test func 출력을_붙잡은_자손과_없는_도구를_끝없이_기다리지_않음() {
        let start = Date()
        let held = Tools.run("/bin/sh", ["-c", "echo 앞부분; sleep 30"], timeout: 0.5)
        #expect(held.status != 0)
        #expect(Tools.run("/없는/도구", [], timeout: 30).status != 0)
        #expect(Date().timeIntervalSince(start) < 10)
    }
}

@Suite struct AlbumPositionTests {
    @Test @MainActor func 받기가_끝나면_넣을_위치를_새로_읽음() throws {
        let d = try folder()
        _ = try song(d, "1 - 가.mp3")
        let model = DownloadModel()
        let before = model.d.options
        defer { model.d.options = before }
        model.d.options.albumExisting = true
        model.d.options.albumDir = d
        model.fillAlbumPositions(d)
        _ = try song(d, "2 - 나.mp3")
        model.onFinished()
        #expect(model.albumPositions.last == "2번 곡 뒤 · 2 - 나.mp3")
    }
}
