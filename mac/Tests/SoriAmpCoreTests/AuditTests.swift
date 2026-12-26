import CoreGraphics
import Foundation
import Testing
@testable import SoriAmpCore

@Suite struct AppSwapTests {
    private func app(_ dir: URL, _ name: String, _ body: String) throws -> URL {
        let u = dir.appendingPathComponent(name)
        try FileManager.default.createDirectory(at: u, withIntermediateDirectories: true)
        try body.write(to: u.appendingPathComponent("v"), atomically: true, encoding: .utf8)
        return u
    }

    private func folder() throws -> URL {
        let u = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: u, withIntermediateDirectories: true)
        return u
    }

    @Test func 옛_이름의_앱도_새_이름으로_바꿈() throws {
        let d = try folder()
        let old = try app(d, "Old.app", "1"), fresh = try app(folder(), "New.app", "2")
        let r = try AppSwap.install(fresh, replacing: old)
        #expect(try FileManager.default.contentsOfDirectory(atPath: d.path) == ["New.app"])
        #expect(try String(contentsOf: r.appendingPathComponent("v"), encoding: .utf8) == "2")
    }

    @Test func 실패하면_지금_앱이_그대로_있음() throws {
        let d = try folder()
        let old = try app(d, "Same.app", "1")
        #expect(throws: (any Error).self) { try AppSwap.install(d.appendingPathComponent("없음/Same.app"), replacing: old) }
        #expect(try FileManager.default.contentsOfDirectory(atPath: d.path) == ["Same.app"])
    }

    @Test func 옮긴_것을_거꾸로_되돌림() throws {
        let d = try folder()
        let a = try app(d, "a", "1"), b = try app(d, "b", "2"), t = d.appendingPathComponent("t")
        let m = FileMoves()
        try m.move(a, to: t)
        try m.move(b, to: a)
        #expect(throws: (any Error).self) { try m.move(b, to: t) }
        m.undo()
        #expect(try String(contentsOf: a.appendingPathComponent("v"), encoding: .utf8) == "1")
        #expect(try String(contentsOf: b.appendingPathComponent("v"), encoding: .utf8) == "2")
    }
}

@Suite struct ScreenTests {
    let screen = CGRect(x: 0, y: 0, width: 1000, height: 800)

    @Test func 제목줄을_잡을_수_없는_창만_옮김() {
        let inside = CGRect(x: 900, y: 100, width: 275, height: 116)
        #expect(Snap.reachable(inside, grip: 14, screens: [screen]))
        // 제목줄은 위쪽이므로 아래만 화면에 걸친 창은 잡을 수 없음
        let above = CGRect(x: 100, y: 780, width: 275, height: 116)
        #expect(!Snap.reachable(above, grip: 14, screens: [screen]))
        #expect(Snap.pullIn(above, screens: [screen]) == CGSize(width: 0, height: -96))
        let far = CGRect(x: 2000, y: 100, width: 275, height: 1000)
        #expect(!Snap.reachable(far, grip: 14, screens: [screen]))
        let d = Snap.pullIn(far, screens: [screen])
        #expect(Snap.reachable(far.offsetBy(dx: d.width, dy: d.height), grip: 14, screens: [screen]))
        #expect(d == CGSize(width: -1275, height: -300))
    }
}

@Suite struct ScrobbleQueueTests {
    @Test func 보낸_기록만_뺌() {
        let q = (0..<4).map { ["track": "곡", "timestamp": "\($0)"] }
        #expect(Scrobble.remove([q[0], q[1]], from: Array(q.dropFirst())) == [q[2], q[3]])
    }

    @Test func 오류_번호에_맞게_나눔() {
        #expect([4, 9, 10, 13, 14, 26].allSatisfy { Scrobble.refusal($0) == .reconnect })
        #expect(Scrobble.refusal(6) == .drop && Scrobble.refusal(11) == .retry && Scrobble.refusal(29) == .retry && Scrobble.refusal(-1) == .retry)
    }
}

@Suite struct ThemeNameTests {
    @Test func 이름이_겹치면_번호를_붙이고_같은_테마는_그대로_씀() {
        let base = Theme.builtIns[0]
        var skin = Theme.builtIns[1]
        skin.name = base.name
        let first = Theme.unique(skin, among: Theme.builtIns)
        #expect(first.name == base.name + " (2)")
        #expect(Theme.unique(skin, among: Theme.builtIns + [first]) == first)
        skin.body = skin.display
        #expect(Theme.unique(skin, among: Theme.builtIns + [first]).name == base.name + " (3)")
    }
}

@Suite struct SameSongRuleTests {
    @Test func 제목과_가수가_같고_길이_차이가_2초_이하() {
        #expect(DownloadText.isSameSong(("A ", "b", 200), ("a", "B", 202)))
        #expect(!DownloadText.isSameSong(("a", "b", 200), ("a", "b", 202.1)))
        #expect(!DownloadText.isSameSong(("a", "b", 200), ("a", "c", 200)))
        #expect(!DownloadText.isSameSong(("", "", 200), ("", "", 200)) && !DownloadText.isSameSong(("a", "b", 0), ("a", "b", 0)))
    }
}

@Suite struct LiveTests {
    @Test func 방송_중인_라이브만_가려냄() {
        #expect(YouTube.isLive(["live_status": "is_live"]) && YouTube.isLive(["is_live": true]))
        #expect(!YouTube.isLive(["live_status": "was_live", "is_live": false]) && !YouTube.isLive(["live_status": NSNull()]) && !YouTube.isLive([:]))
        #expect(YouTube.liveNote(2) == " · 방송 중 2개 제외" && YouTube.liveNote(0).isEmpty)
        #expect(DownloadText.friendly(YouTube.liveNotice).short == YouTube.liveNotice)
    }
}
