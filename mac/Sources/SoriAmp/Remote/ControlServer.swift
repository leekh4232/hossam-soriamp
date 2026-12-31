import AppKit
import SoriAmpCore

/// 실행 중인 SoriAmp를 밖에서 조작하는 통로(유닉스 도메인 소켓). MCP 서버(SoriAmp mcp)가 씀
/// 요청 한 줄 {"tool":이름,"args":{…}} → 응답 한 줄 {"ok":true,"result":…} 또는 {"ok":false,"error":"…"}
/// 소켓 파일은 지금 사용자만 열 수 있게 권한을 0600으로 둠
enum ControlServer {
    private static func socketPath(_ folder: URL) -> String { folder.appendingPathComponent("control.sock").path }

    /// 켜져 있는 앱에 붙음. 0.5.6까지의 앱이 켜져 있으면 옛 폴더의 소켓에 붙음
    static func connect() -> Int32? {
        Socket.connect(socketPath(AppData.folder)) ?? Socket.connect(socketPath(AppData.oldFolder))
    }

    private static var listening: Int32 = -1

    static func start() {
        guard listening < 0 else { return }
        let path = socketPath(AppData.folder)
        try? FileManager.default.createDirectory(atPath: (path as NSString).deletingLastPathComponent,
                                                 withIntermediateDirectories: true)
        // 다른 SoriAmp가 이미 듣고 있으면 그대로 둠. 남은 소켓 파일이면 지우고 새로 엶
        if let fd = Socket.connect(path) {
            close(fd)
            return
        }
        unlink(path)
        guard let fd = Socket.listen(path) else { return }
        chmod(path, 0o600)
        listening = fd
        // 0.5.6까지의 MCP 서버를 쓰는 열린 대화와 옛 앱이 이 앱을 찾게 함
        let old = socketPath(AppData.oldFolder)
        if old != path {
            unlink(old)
            symlink(path, old)
        }
        let t = Thread {
            while true {
                let c = accept(fd, nil, nil)
                if c < 0 {
                    if errno == EINTR { continue }
                    break
                }
                // 상대가 벌써 끊었으면 실패함. 그대로 답을 쓰면 SIGPIPE로 앱이 죽으므로 버림
                guard Socket.noSigPipe(c) else {
                    close(c)
                    continue
                }
                DispatchQueue.global(qos: .userInitiated).async { serve(c) }
            }
        }
        t.name = "control-socket"
        t.start()
    }

    /// 앱을 끝낼 때 소켓 파일을 지움
    static func stop() {
        guard listening >= 0 else { return }
        close(listening)
        listening = -1
        unlink(socketPath(AppData.folder))
        unlink(socketPath(AppData.oldFolder))
    }

    private static func serve(_ c: Int32) {
        defer { close(c) }
        // 요청을 끝까지 보내지 않는 상대가 스레드를 붙잡고 있지 않게 함
        var wait = timeval(tv_sec: 10, tv_usec: 0)
        setsockopt(c, SOL_SOCKET, SO_RCVTIMEO, &wait, socklen_t(MemoryLayout<timeval>.size))
        guard let line = Socket.readLine(c, limit: 4 << 20) else { return }
        var reply: [String: Any]
        do {
            guard let req = Json.parse(line) as? [String: Any] else { throw DownloadError("요청을 읽을 수 없음") }
            let tool = req["tool"] as? String
            let args = req["args"] as? [String: Any] ?? [:]
            let result = try Commands.run(tool, args)
            reply = ["ok": true, "result": result]
        } catch {
            reply = ["ok": false, "error": error.localizedDescription]
        }
        Socket.write(c, Json.text(reply) + "\n")
    }
}

/// 소켓·JSON 도우미(앱과 mcp 모드가 함께 씀)
enum Socket {
    private static func address(_ path: String) -> sockaddr_un? {
        var addr = sockaddr_un()
        addr.sun_family = sa_family_t(AF_UNIX)
        let bytes = Array(path.utf8) + [0]
        guard bytes.count <= MemoryLayout.size(ofValue: addr.sun_path) else { return nil }
        withUnsafeMutableBytes(of: &addr.sun_path) { raw in
            raw.copyBytes(from: bytes)
        }
        addr.sun_len = UInt8(MemoryLayout<sockaddr_un>.size)
        return addr
    }

    @discardableResult
    static func noSigPipe(_ fd: Int32) -> Bool {
        var one: Int32 = 1
        return setsockopt(fd, SOL_SOCKET, SO_NOSIGPIPE, &one, socklen_t(MemoryLayout<Int32>.size)) == 0
    }

    /// 듣는 소켓을 만듦. 실패하면 nil
    static func listen(_ path: String) -> Int32? {
        guard var addr = address(path) else { return nil }
        let fd = socket(AF_UNIX, SOCK_STREAM, 0)
        guard fd >= 0 else { return nil }
        let ok = withUnsafePointer(to: &addr) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { bind(fd, $0, socklen_t(MemoryLayout<sockaddr_un>.size)) }
        }
        guard ok == 0, Darwin.listen(fd, 16) == 0 else {
            close(fd)
            return nil
        }
        return fd
    }

    /// 소켓에 붙음. 듣는 쪽이 없으면 nil
    static func connect(_ path: String) -> Int32? {
        guard var addr = address(path) else { return nil }
        let fd = socket(AF_UNIX, SOCK_STREAM, 0)
        guard fd >= 0 else { return nil }
        let ok = withUnsafePointer(to: &addr) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { Darwin.connect(fd, $0, socklen_t(MemoryLayout<sockaddr_un>.size)) }
        }
        guard ok == 0 else {
            close(fd)
            return nil
        }
        noSigPipe(fd)
        return fd
    }

    /// 줄바꿈까지 읽음(줄바꿈 없이 닫히면 거기까지). limit바이트를 넘으면 nil
    static func readLine(_ fd: Int32, limit: Int = .max) -> String? {
        var data = Data()
        let size = 65536
        var buf = [UInt8](repeating: 0, count: size)
        while true {
            let n = read(fd, &buf, size)
            if n < 0 && errno == EINTR { continue }
            if n <= 0 { break }
            data.append(contentsOf: buf[0..<n])
            if data.count > limit { return nil }
            if let i = data.firstIndex(of: 0x0A) { return String(decoding: data[data.startIndex..<i], as: UTF8.self) }
        }
        return data.isEmpty ? nil : String(decoding: data, as: UTF8.self)
    }

    static func write(_ fd: Int32, _ text: String) {
        let bytes = Array(text.utf8)
        var sent = 0
        while sent < bytes.count {
            let n = bytes[sent...].withUnsafeBytes { Darwin.write(fd, $0.baseAddress, $0.count) }
            if n < 0 && errno == EINTR { continue }
            if n <= 0 { return }
            sent += n
        }
    }
}

enum Json {
    static func parse(_ text: String) -> Any? {
        guard let d = text.data(using: .utf8) else { return nil }
        return try? JSONSerialization.jsonObject(with: d, options: [.fragmentsAllowed])
    }

    /// JSON으로 못 바꾸는 값이면 "null"(JSONSerialization은 잘못된 값에 예외를 던져 앱이 죽으므로 먼저 확인)
    static func text(_ obj: Any) -> String {
        guard JSONSerialization.isValidJSONObject(obj),
              let d = try? JSONSerialization.data(withJSONObject: obj, options: [.withoutEscapingSlashes]) else {
            return "null"
        }
        return String(decoding: d, as: UTF8.self)
    }
}

/// MCP 도구 하나하나의 실제 동작. 소켓 스레드에서 불리고, 앱 상태는 화면 스레드에서만 만짐
enum Commands {
    private static var c: PlayerController { .shared }
    private static var d: Downloads { .shared }

    /// 화면 스레드에서 돌리고 결과를 기다림. 화면 스레드에서 부르면 바로 돌림
    static func onMain<T>(_ f: () throws -> T) rethrows -> T {
        if Thread.isMainThread { return try f() }
        return try DispatchQueue.main.sync(execute: f)
    }

    static func run(_ tool: String?, _ a: [String: Any]) throws -> Any {
        switch tool {
        case "status": return onMain(status)
        case "playback": return try onMain { try playback(str(a, "action")) }
        case "seek": return try onMain { try seek(a) }
        case "set": return try onMain { try set(a) }
        case "open": return try open(a)
        case "playlist": return try onMain { try playlistReport(int(a, "offset") ?? 0, int(a, "limit") ?? 50) }
        case "play_index":
            guard let i = try int(a, "index") else { throw DownloadError("index가 필요함") }
            return try onMain { try playIndex(i) }
        // MCP 도구가 아니라 두 번째로 켠 SoriAmp가 보내는 요청(SingleInstance)
        case "activate":
            let urls = strs(a, "items").compactMap { URL(string: $0) }
            return onMain { () -> Any in
                delegate.activate(urls)
                return "열었음"
            }
        case "show": return onMain { show(str(a, "window") ?? "main") }
        case "download": return try download(a)
        case "download_start": return try onMain { try startDownload(ids(a)) }
        case "download_status": return onMain { d.report() }
        case "download_stop":
            return onMain { () -> Any in
                let was = d.running
                d.stop()
                return was ? "멈추는 중" : "받는 중인 작업이 없음"
            }
        case "download_clear": return onMain { clear(bool(a, "done_only") ?? false) }
        default: throw DownloadError("알 수 없는 도구: " + (tool ?? ""))
        }
    }

    // MARK: 인자 읽기

    private static func str(_ a: [String: Any], _ k: String) -> String? {
        guard let v = a[k], !(v is NSNull) else { return nil }
        if let s = v as? String { return s }
        if let n = v as? NSNumber { return n.stringValue }
        return "\(v)"
    }

    private static func num(_ a: [String: Any], _ k: String) throws -> Double? {
        guard let v = a[k], !(v is NSNull) else { return nil }
        if let x = (v as? NSNumber)?.doubleValue ?? (v as? String).flatMap(Double.init), x.isFinite { return x }
        throw DownloadError(k + "는 숫자여야 함")
    }

    private static func int(_ a: [String: Any], _ k: String) throws -> Int? {
        guard let x = try num(a, k) else { return nil }
        guard let i = Int(exactly: x.rounded()) else { throw DownloadError(k + "가 너무 큰 수임") }
        return i
    }

    /// JSON의 true·false만 받음(숫자 1·0은 아님)
    private static func bool(_ a: [String: Any], _ k: String) -> Bool? {
        guard let n = a[k] as? NSNumber, CFGetTypeID(n) == CFBooleanGetTypeID() else { return nil }
        return n.boolValue
    }

    private static func strs(_ a: [String: Any], _ k: String) -> [String] {
        guard let v = a[k], !(v is NSNull) else { return [] }
        if let s = v as? String { return [s] }
        return (v as? [Any] ?? []).map { ($0 as? String) ?? (($0 as? NSNumber)?.stringValue ?? "\($0)") }
    }

    private static func ids(_ a: [String: Any]) -> [Int] { strs(a, "ids").compactMap { Int($0) }.filter { $0 >= 0 } }

    private static func nul(_ v: Any?) -> Any { v ?? NSNull() }

    /// ~와 상대 경로를 풀어 절대 경로로
    static func fullPath(_ p: String) -> String {
        URL(fileURLWithPath: (p as NSString).expandingTildeInPath).standardizedFileURL.path
    }

    // MARK: 재생

    private static func trackInfo(_ t: Track?, _ index: Int) -> Any {
        guard let t else { return NSNull() }
        let source: String
        switch t.source {
        case .file: source = "File"
        case .youtube: source = "YouTube"
        case .radio: source = "Radio"
        }
        return [
            "index": index,
            "title": t.displayTitle,
            "artist": nul(t.artist),
            "album": nul(t.album ?? t.groupName),
            "duration": nul(t.duration),
            "location": t.url.isFileURL ? t.url.path : t.url.absoluteString,
            "source": source,
        ] as [String: Any]
    }

    private static func round1(_ v: Double) -> Double { (v * 10).rounded() / 10 }

    private static func status() -> Any {
        var s: [String: Any] = [
            "state": c.isOpening ? "opening" : c.isPlaying ? "playing" : c.engine.state == .paused ? "paused" : "stopped",
            "track": trackInfo(c.currentTrack, c.playlist.currentIndex ?? -1),
            "position": round1(c.currentTime),
            "duration": round1(c.duration),
            "stream_title": nul(c.streamTitle),
            "volume": Int((c.volume * 100).rounded()),
            "shuffle": c.shuffle,
            "repeat": c.repeatOn,
            "eq": c.eqOn,
            "playlist_count": c.playlist.count,
            "format": c.kbps > 0 || c.khz > 0 ? "\(c.kbps) kbps · \(c.khz) kHz" as Any : NSNull(),
        ]
        if let at = c.sleepAt {
            let f = DateFormatter()
            f.dateFormat = "HH:mm"
            s["sleep_at"] = f.string(from: at)
        }
        var dl: [String: Any] = ["running": d.running, "items": d.items.count]
        if let run = d.current { dl["overall"] = round1(run.overall) }
        if d.lastResult != nil { dl["last"] = d.lastSummary }
        s["downloads"] = dl
        return s
    }

    private static func playback(_ action: String?) throws -> Any {
        switch action {
        case "play": c.play()
        case "pause": if c.wantsPlaying { c.pause() }  // 멈춘 곡에 pause를 부르면 다시 재생됨
        case "toggle": c.togglePlayPause()
        case "stop": c.stop()
        case "next": c.next()
        case "previous": c.previous()
        case "next_album": c.nextAlbum()
        case "previous_album": c.previousAlbum()
        default: throw DownloadError("action은 play·pause·toggle·stop·next·previous·next_album·previous_album 중 하나")
        }
        return status()
    }

    private static func seek(_ a: [String: Any]) throws -> Any {
        guard c.engine.canSeek else { throw DownloadError("지금 곡은 위치를 옮길 수 없음(라디오이거나 재생 중이 아님)") }
        if let s = try num(a, "seconds") {
            c.seek(to: max(0, s))
        } else if let dd = try num(a, "delta") {
            c.seek(by: dd)
        } else {
            throw DownloadError("seconds 또는 delta가 필요함")
        }
        return status()
    }

    private static func set(_ a: [String: Any]) throws -> Any {
        if let v = try num(a, "volume") { c.volume = max(0, min(100, v)) / 100 }
        if let sh = bool(a, "shuffle") { c.shuffle = sh }
        if let r = bool(a, "repeat") { c.repeatOn = r }
        if let eq = bool(a, "eq") { c.eqOn = eq }
        return status()
    }

    private static func open(_ a: [String: Any]) throws -> Any {
        let items = strs(a, "items").map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
        if items.isEmpty { throw DownloadError("items에 파일·폴더 경로나 주소를 넣어 주세요") }
        let fm = FileManager.default
        let missing = items.filter { !$0.contains("://") && !fm.fileExists(atPath: fullPath($0)) }
        if !missing.isEmpty { throw DownloadError("찾을 수 없는 경로: " + missing.joined(separator: ", ")) }
        let replace = bool(a, "replace") ?? false
        let urls = try items.map { item -> URL in
            guard item.contains("://") else { return URL(fileURLWithPath: fullPath(item)) }
            guard let u = URL(string: item), ["http", "https", "file"].contains(u.scheme?.lowercased()) else {
                throw DownloadError("열 수 없는 주소: " + item)
            }
            return u
        }
        // 폴더를 훑어 목록에 넣을 때까지 기다려 실제로 넣은 곡 수를 답함
        let finished = DispatchSemaphore(value: 0)
        var added = 0
        onMain {
            c.add(urls, replace: replace) { n in
                added = n
                finished.signal()
            }
        }
        guard finished.wait(timeout: .now() + 120) == .success else { return ["note": "폴더를 아직 읽는 중. playlist로 확인"] }
        let youtube = urls.contains(where: YouTube.isYouTubeURL)
        if added == 0 && !youtube { throw DownloadError("재생할 수 있는 파일이 없음") }
        return onMain {
            [
                "added": added,
                "replace": replace,
                "note": youtube ? "유튜브 주소는 목록을 읽은 뒤 몇 초 안에 들어감(added에는 세지 않음)" as Any : NSNull(),
                "playlist_count": c.playlist.count,
            ] as [String: Any]
        }
    }

    private static func playlistReport(_ offset: Int, _ limit: Int) throws -> Any {
        let p = c.playlist
        let lim = max(1, min(500, limit))
        let off = min(p.count, max(0, offset))
        let end = min(p.count, off + lim)
        return [
            "count": p.count,
            "current": nul(p.currentIndex),
            "total_duration": p.totalDuration.rounded(),
            "tracks": off < end ? (off..<end).map { trackInfo(p.tracks[$0], $0) } : [Any](),
        ] as [String: Any]
    }

    private static func playIndex(_ i: Int) throws -> Any {
        if i < 0 || i >= c.playlist.count { throw DownloadError("index는 0부터 \(c.playlist.count - 1)까지") }
        c.playIndex(i)
        return status()
    }

    private static func show(_ window: String) -> Any {
        if window == "downloads" {
            DownloadWindow.show()
        } else {
            WindowManager.shared.bringAllToFront()
            NSApp.activate(ignoringOtherApps: true)
        }
        return "열었음"
    }

    // MARK: 받기

    /// 기다리는 항목 목록. 재생목록이 펼쳐지면 자리 표시 항목을 안의 영상들로 바꿈(화면 스레드에서만 만짐)
    private final class Waiting {
        var items: [DownloadItem] = []
    }

    /// 주소를 받기 목록에 넣고 정보를 다 가져오면 설정을 맞춰 받기 시작함(start가 false면 넣기만)
    private static func download(_ a: [String: Any]) throws -> Any {
        var urls: [String] = []
        for u in strs(a, "urls").flatMap(DownloadText.extractUrls) where !urls.contains(u) { urls.append(u) }
        if urls.isEmpty { throw DownloadError("urls에 유튜브 영상·재생목록 주소를 넣어 주세요") }
        let fmt = str(a, "format") ?? "mp3"
        if fmt != "mp3" && fmt != "mp4" { throw DownloadError("format은 mp3 또는 mp4") }
        let whole = bool(a, "whole_playlist") ?? true
        let start = bool(a, "start") ?? true
        let waitSeconds = try max(10, min(600, int(a, "wait_seconds") ?? 180))

        try checkOptions(a)  // 틀린 값이면 목록에 넣기 전에 알림

        // 목록에 넣고 창을 띄움(사용자가 진행을 볼 수 있게)
        let waiting = Waiting()
        let token = onMain { () -> Int in
            DownloadWindow.show()
            waiting.items = d.addUrls(urls, fmt: fmt) { _ in whole ? "list" : "video" }
            return d.onExpand { parent, children in
                if let i = waiting.items.firstIndex(where: { $0 === parent }) {
                    waiting.items.remove(at: i)
                    waiting.items += children
                }
            }
        }
        defer { onMain { d.removeExpand(token) } }
        // 정보를 다 가져올 때까지 기다림(재생목록은 펼친 영상까지)
        let until = Date().addingTimeInterval(Double(waitSeconds))
        while Date() < until {
            let loading = onMain { waiting.items.contains { $0.state == .loading } }
            if !loading { break }
            Thread.sleep(forTimeInterval: 0.3)
        }

        return try onMain { () -> Any in
            let list = waiting.items.filter { it in d.items.contains { $0 === it } }
            let ready = list.filter { $0.state == .ready }
            for it in ready { try applyItemOptions(it, a, single: ready.count == 1) }
            try applyJobOptions(a)
            var report: [String: Any] = [
                "items": list.map(d.itemReport),
                "notices": d.notices,
                "skipped_already_listed": list.isEmpty && d.notices.isEmpty ? "모든 주소가 이미 받기 목록에 있음. download_start로 받을 수 있음" as Any : NSNull(),
            ]
            let notReady = list.filter { $0.state == .loading }
            if !notReady.isEmpty { report["note"] = "\(notReady.count)개는 아직 정보를 가져오는 중. 끝나면 download_start로 받음" }
            if !start || ready.isEmpty {
                report["started"] = false
                d.notify()  // 바꾼 저장 설정이 열려 있는 받기 창에도 보이게
                return report
            }
            // 이번 항목만 받음: 다른 항목은 체크를 풀어 둠
            for it in d.items { it.checked = ready.contains { $0 === it } }
            let errs = d.start(ready)
            report["started"] = errs.isEmpty
            if errs.isEmpty { report["next"] = "download_status로 진행 상황을 확인" } else { report["errors"] = errs }
            d.notify()
            return report
        }
    }

    private static func checkOptions(_ a: [String: Any]) throws {
        func one(_ k: String, of allowed: [String]) throws {
            if let v = str(a, k), !allowed.contains(v) { throw DownloadError("\(k)는 " + allowed.joined(separator: "·") + " 중 하나") }
        }
        try one("quality", of: DownloadText.videoQualities)
        try one("codec", of: ["best", "compatible"])
        try one("chapters", of: ["off", "embed", "split"])
        try one("save", of: ["each", "merge", "album"])
        try one("cookies_browser", of: ["none", "chrome", "safari", "edge", "firefox", "brave", "whale"])
        _ = try int(a, "album_position")
        _ = try int(a, "jobs")
        if let text = str(a, "chapter_text") { _ = try DownloadText.parseChapters(text, duration: nil) }
    }

    private static func applyItemOptions(_ it: DownloadItem, _ a: [String: Any], single: Bool) throws {
        if let f = str(a, "format") { it.setFormat(f) }
        if let q = str(a, "quality") {
            it.quality = q
        }
        if let cd = str(a, "codec") { it.codec = cd == "compatible" ? 1 : 0 }
        if let cv = bool(a, "cover") { it.cover = cv }
        if let ac = bool(a, "accurate_split") { it.accurateSplit = ac }
        switch str(a, "chapters") {
        case "off": it.chapterMode = 0
        case "embed": it.chapterMode = 1
        case "split": it.chapterMode = 2
        default: break
        }
        if single, let n = str(a, "name") { it.customTitle = n }  // 저장 이름·챕터 목록은 항목이 하나일 때만
        if single, let ct = str(a, "chapter_text") {
            _ = try DownloadText.parseChapters(ct, duration: it.info?.duration)  // 형식이 틀리면 여기서 이유와 함께 멈춤
            it.chapterText = ct.replacingOccurrences(of: "\r\n", with: "\n")
            if str(a, "chapters") == nil { it.chapterMode = DownloadText.defaultChapterMode(it.fmt, it.chapterText) }
        }
    }

    private static func applyJobOptions(_ a: [String: Any]) throws {
        // 저장 방식과 이름은 호출마다 정함: 앞선 호출(또는 창)에서 고른 병합·앨범이 남아 엉뚱하게 묶이지 않게
        let s = str(a, "save") ?? "each"
        d.options.save = s
        if let dir = str(a, "outdir") { d.options.outDir = fullPath(dir) }
        d.options.mergeName = str(a, "merge_name") ?? ""
        d.options.albumName = str(a, "album_name") ?? ""
        d.options.albumExisting = str(a, "album_dir") != nil
        if let dir = str(a, "album_dir") {
            d.options.albumDir = fullPath(dir)
            d.options.albumPos = try int(a, "album_position")
        }
        if let j = try int(a, "jobs") { d.options.jobs = max(1, min(8, j)) }
        if let cb = str(a, "cookies_browser") { d.options.cookies = cb == "none" ? "" : cb }
    }

    private static func startDownload(_ ids: [Int]) throws -> Any {
        var targets = ids.isEmpty ? d.targets() : ids.compactMap { d.find($0) }
        targets = targets.filter { $0.state != .loading && $0.state != .blocked }
        if targets.isEmpty { throw DownloadError("받을 항목이 없음(정보를 가져오는 중이거나 받을 수 없는 항목만 있음)") }
        for it in d.items { it.checked = targets.contains { $0 === it } }
        let errs = d.start(targets)
        d.notify()
        if !errs.isEmpty { throw DownloadError(errs.joined(separator: " / ")) }
        return ["started": targets.count, "next": "download_status로 진행 상황을 확인"] as [String: Any]
    }

    private static func clear(_ doneOnly: Bool) -> Any {
        let before = d.items.count
        if doneOnly { d.clearDone() } else { d.remove(d.items) }
        return ["removed": before - d.items.count, "left": d.items.count]
    }
}
