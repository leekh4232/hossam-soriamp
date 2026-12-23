import Foundation
import SoriAmpCore

/// 받기 쪽에서 쓰는 오류. 메시지는 사용자에게 그대로 보임
struct DownloadError: LocalizedError {
    let message: String
    init(_ message: String) { self.message = message }
    var errorDescription: String? { message }
}

struct CancelledError: LocalizedError {
    var errorDescription: String? { "중지됨" }
}

/// 작업 전체가 함께 쓰는 상태: 중지 여부와 실행 중인 외부 프로그램
final class RunContext {
    private let lock = NSLock()
    private var procs: [ObjectIdentifier: Process] = [:]
    private var cancelled = false
    var log: (String) -> Void = { _ in }
    var cookies: String?  // yt-dlp --cookies-from-browser 값(없으면 nil)

    init(cookies: String? = nil) { self.cookies = cookies }

    var isCancelled: Bool {
        lock.lock(); defer { lock.unlock() }
        return cancelled
    }

    func cancel() {
        lock.lock()
        cancelled = true
        let list = Array(procs.values)
        lock.unlock()
        // pgrep을 부르므로 화면 스레드를 막지 않게 뒤에서 끝냄
        DispatchQueue.global(qos: .userInitiated).async {
            for p in list { Self.killTree(p) }
        }
    }

    /// yt-dlp_macos는 한 파일짜리 실행기라 실제 일은 자식 프로세스가 하고, ffmpeg도 자식으로 띄움
    /// 부모만 끝내면 자식이 계속 받으므로 자손을 먼저 끝내고 부모를 끝냄
    static func killTree(_ p: Process) {
        guard p.isRunning else { return }
        let root = p.processIdentifier
        var all: [pid_t] = []
        var queue: [pid_t] = [root]
        while let pid = queue.popLast() {
            let r = Tools.run("/usr/bin/pgrep", ["-P", String(pid)], timeout: 5)
            let kids = String(decoding: r.stdout, as: UTF8.self).split(separator: "\n").compactMap { pid_t($0.trimmingCharacters(in: .whitespaces)) }
            all += kids
            queue += kids
        }
        for pid in all.reversed() { kill(pid, SIGKILL) }
        kill(root, SIGKILL)
    }

    func track(_ p: Process) {
        lock.lock()
        procs[ObjectIdentifier(p)] = p
        let stop = cancelled
        lock.unlock()
        // 시작 직후에 중지를 누른 경우
        if stop { Self.killTree(p) }
    }

    func untrack(_ p: Process) {
        lock.lock()
        procs[ObjectIdentifier(p)] = nil
        lock.unlock()
    }

    func check() throws {
        if isCancelled { throw CancelledError() }
    }
}

/// yt-dlp·ffmpeg로 받고 바꾸는 일. 모두 백그라운드 스레드에서 부름
enum Engine {
    static let mp3Encode = ["-c:a", "libmp3lame", "-b:a", "320k", "-compression_level", "0"]
    private static let pathLock = NSLock()
    private static var fm: FileManager { .default }

    // MARK: 도구

    static func ytdlp() throws -> String {
        guard let p = Tools.path("yt-dlp") else { throw DownloadError("yt-dlp가 없음. 환경설정 > 업데이트에서 [지금 확인]을 누르면 받음") }
        return p
    }

    static func ffmpeg() throws -> String {
        guard let p = Tools.path("ffmpeg") else { throw DownloadError("ffmpeg가 필요함. 터미널에서 brew install ffmpeg 실행") }
        return p
    }

    static func ffprobe() throws -> String {
        guard let p = Tools.path("ffprobe") else { throw DownloadError("ffprobe가 필요함. 터미널에서 brew install ffmpeg 실행") }
        return p
    }

    /// yt-dlp 공통 인자: 경고 끄기, 앱이 찾은 ffmpeg 위치, 브라우저 로그인 정보
    private static func ytArgs(_ ctx: RunContext?) -> [String] {
        var a = ["--no-warnings", "--ignore-config"]
        if let ff = Tools.path("ffmpeg") { a += ["--ffmpeg-location", (ff as NSString).deletingLastPathComponent] }
        if let c = ctx?.cookies, !c.isEmpty { a += ["--cookies-from-browser", c] }
        return a
    }

    struct RunResult {
        var status: Int32
        var stdout: String
        var stderr: String
    }

    /// 외부 프로그램을 돌리며 표준 출력·오류의 줄을 넘김. 중지하면 바로 끝냄
    static func run(_ exe: String, _ args: [String], _ ctx: RunContext?, onLine: ((String) -> Void)? = nil) throws -> RunResult {
        try ctx?.check()
        let p = Process()
        p.executableURL = URL(fileURLWithPath: exe)
        p.arguments = args
        var env = ProcessInfo.processInfo.environment
        // Tools.run과 같게: 앱이 받은 deno를 yt-dlp가 찾을 수 있게 bin 폴더를 맨 앞에 둠
        env["PATH"] = ToolUpdater.binDir.path + ":/opt/homebrew/bin:/usr/local/bin:" + (env["PATH"] ?? "/usr/bin:/bin")
        p.environment = env
        let outPipe = Pipe()
        let errPipe = Pipe()
        p.standardOutput = outPipe
        p.standardError = errPipe
        p.standardInput = FileHandle.nullDevice
        let lock = NSLock()
        var out = ""
        var err = ""
        let group = DispatchGroup()

        /// 끝까지 읽으며 줄 단위로 넘김(\r도 줄 끝으로 봄)
        func pump(_ h: FileHandle, _ isOut: Bool) {
            group.enter()
            DispatchQueue.global(qos: .utility).async {
                var buf = Data()
                func emit(_ d: Data) {
                    let line = String(decoding: d, as: UTF8.self)
                    lock.lock()
                    if isOut { out += line + "\n" } else { err += line + "\n" }
                    lock.unlock()
                    onLine?(line)
                }
                while true {
                    let chunk = h.availableData
                    if chunk.isEmpty { break }
                    buf.append(chunk)
                    while let i = buf.firstIndex(where: { $0 == 0x0A || $0 == 0x0D }) {
                        emit(buf.subdata(in: buf.startIndex..<i))
                        buf.removeSubrange(buf.startIndex...i)
                    }
                }
                if !buf.isEmpty { emit(buf) }
                group.leave()
            }
        }
        do {
            try p.run()
        } catch {
            throw DownloadError("\((exe as NSString).lastPathComponent)를 실행하지 못함: \(error.localizedDescription)")
        }
        ctx?.track(p)
        pump(outPipe.fileHandleForReading, true)
        pump(errPipe.fileHandleForReading, false)
        p.waitUntilExit()
        ctx?.untrack(p)
        // 끝난 뒤에도 남은 자식이 파이프를 잡고 있으면 오래 기다리지 않음
        _ = group.wait(timeout: .now() + 10)
        try ctx?.check()
        lock.lock(); defer { lock.unlock() }
        return RunResult(status: p.terminationStatus, stdout: out, stderr: err)
    }

    /// ffmpeg 실행과 진행률. total이 있으면 '라벨 N%'를 progress로 알림
    static func runFfmpeg(_ args: [String], total: Double, _ ctx: RunContext?, label: String, progress: ((String) -> Void)?) throws {
        let all = ["-y", "-hide_banner", "-nostats", "-loglevel", "error", "-progress", "pipe:1"] + args
        let r = try run(try ffmpeg(), all, ctx) { line in
            if total > 0, line.hasPrefix("out_time_us="), let us = Double(line.dropFirst(12)) {
                progress?("\(label) \(min(99, Int(us / 1e6 / total * 100)))%")
            }
        }
        if r.status != 0 {
            let e = r.stderr.trimmingCharacters(in: .whitespacesAndNewlines)
            throw DownloadError("ffmpeg 실패: " + (e.count > 500 ? String(e.suffix(500)) : e))
        }
    }

    static func probe(_ path: String) -> [String: Any] {
        guard let exe = try? ffprobe(),
              let r = try? run(exe, ["-v", "error", "-print_format", "json", "-show_streams", "-show_format", path], nil),
              let j = json(r.stdout) else { return [:] }
        return j
    }

    static func probeDuration(_ path: String) -> Double {
        num(probe(path)["format"] as? [String: Any], "duration") ?? 0
    }

    // MARK: 유튜브 정보

    static func json(_ text: String) -> [String: Any]? {
        guard let d = text.data(using: .utf8) else { return nil }
        return (try? JSONSerialization.jsonObject(with: d)) as? [String: Any]
    }

    private static func str(_ d: [String: Any]?, _ k: String) -> String? {
        guard let v = d?[k], !(v is NSNull) else { return nil }
        if let s = v as? String { return s }
        if let n = v as? NSNumber { return n.stringValue }
        return "\(v)"
    }

    static func num(_ d: [String: Any]?, _ k: String) -> Double? {
        guard let v = d?[k] else { return nil }
        if let n = v as? NSNumber { return n.doubleValue }
        if let s = v as? String { return Double(s) }
        return nil
    }

    private static func strs(_ d: [String: Any]?, _ k: String) -> [String] {
        guard let a = d?[k] as? [Any] else { return [] }
        return a.compactMap { $0 as? String ?? ($0 as? NSNumber)?.stringValue }
    }

    private static func toInfo(_ j: [String: Any], _ url: String) -> MediaInfo {
        var info = MediaInfo()
        info.url = str(j, "webpage_url") ?? url
        info.title = str(j, "title") ?? ""
        info.track = str(j, "track")
        info.uploader = str(j, "uploader") ?? str(j, "channel") ?? ""
        info.album = str(j, "album")
        info.duration = num(j, "duration") ?? 0
        info.trackNumber = str(j, "track_number")
        info.category = strs(j, "categories").first
        info.artists = strs(j, "artists")
        if info.artists.isEmpty, let a = str(j, "artist") { info.artists.append(a) }
        let albumArtists = strs(j, "album_artists")
        info.albumArtist = str(j, "album_artist") ?? (albumArtists.isEmpty ? nil : albumArtists.joined(separator: ", "))
        var year = str(j, "release_year")
        if year?.isEmpty ?? true, let rd = str(j, "release_date"), rd.count >= 4 { year = String(rd.prefix(4)) }
        info.year = (year?.isEmpty ?? true) ? nil : year
        if let thumbs = j["thumbnails"] as? [[String: Any]] {
            info.thumbnail = thumbs.filter { str($0, "url") != nil }
                .max { (num($0, "height") ?? 0) < (num($1, "height") ?? 0) }
                .flatMap { str($0, "url") }
        }
        info.thumbnail = info.thumbnail ?? str(j, "thumbnail")
        if let chs = j["chapters"] as? [[String: Any]] {
            info.chapters = chs.map { Chapter(num($0, "start_time") ?? 0, num($0, "end_time"), str($0, "title") ?? "") }
        }
        return info
    }

    /// 주소 하나의 정보. 재생목록이면 안의 영상 주소 목록과 비공개·삭제로 빠진 수를, 영상이면 정보를 돌려줌
    static func fetch(_ url: String, _ ctx: RunContext) throws -> (info: MediaInfo?, entries: [String]?, unavailable: Int) {
        let r = try run(try ytdlp(), ytArgs(ctx) + ["-J", "--flat-playlist"] + DownloadText.mixLimitArgs(url) + [url], ctx)
        guard r.status == 0, let j = json(r.stdout) else { throw DownloadError(lastError(r.stderr, "정보를 가져오지 못함")) }
        if str(j, "_type") == "playlist" {
            let all = j["entries"] as? [[String: Any]] ?? []
            let visible = all.filter { !YouTube.isUnavailable(title: str($0, "title")) }
            var entries = visible.compactMap { x -> String? in
                if let u = str(x, "url"), u.hasPrefix("http") { return u }
                return str(x, "id").map { "https://www.youtube.com/watch?v=" + $0 }
            }
            // 믹스에 주소의 영상이 빠져 있으면 맨 앞에 넣음
            let (video, list) = DownloadText.videoAndList(url)
            if let video, DownloadText.isMix(list), !entries.contains(where: { DownloadText.urlKey($0) == "v:" + video }) {
                entries = [DownloadText.onlyVideo(url)] + entries.prefix(DownloadText.mixLimit - 1)
            }
            return (nil, entries, all.count - visible.count)
        }
        return (toInfo(j, url), nil, 0)
    }

    private static func lastError(_ stderr: String, _ fallback: String) -> String {
        let lines = stderr.components(separatedBy: "\n").map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
        return lines.last { $0.contains("ERROR") } ?? lines.last ?? fallback
    }

    // MARK: 받기

    /// 원본 받기. mp4는 고른 화질의 영상+음성을 mp4로 합치고, mp3는 최고 음질 음성 원본을 그대로 받음
    private static func downloadSource(_ item: DownloadItem, _ work: String, _ ctx: RunContext, _ key: String,
                                       _ progress: @escaping (String) -> Void) throws -> (path: String, duration: Double) {
        var args = ytArgs(ctx)
        args += ["--no-playlist", "--newline", "--progress", "--no-simulate", "--print", "after_move:filepath",
                 "--progress-template", "download:SADL %(progress.downloaded_bytes)s %(progress.total_bytes)s %(progress.total_bytes_estimate)s",
                 "-o", (work as NSString).appendingPathComponent(key + ".%(ext)s")]
        if item.fmt == "mp4" {
            args += ["-f", DownloadText.videoFormat(item.quality, item.codec), "--merge-output-format", "mp4", "--remux-video", "mp4"]
        } else {
            args += ["-f", "bestaudio/best"]
        }
        args.append(item.url)
        progress("다운로드 0%")
        let exe = try ytdlp()
        var attempt = 0
        while true {
            let r = try run(exe, args, ctx) { line in
                guard line.hasPrefix("SADL ") else { return }
                let p = line.split(separator: " ").map(String.init)
                func at(_ i: Int) -> Double { i < p.count ? Double(p[i]) ?? 0 : 0 }
                let done = at(1)
                var total = at(2)
                if total <= 0 { total = at(3) }
                if total > 0 { progress("다운로드 \(min(100, Int(done / total * 100)))%") }
            }
            let path = r.stdout.components(separatedBy: "\n").map { $0.trimmingCharacters(in: .whitespaces) }
                .last { !$0.isEmpty && !$0.hasPrefix("SADL ") && fm.fileExists(atPath: $0) }
            if r.status == 0, let path {
                let d = probeDuration(path)
                return (path, d > 0 ? d : item.info?.duration ?? 0)
            }
            let err = lastError(r.stderr, "받지 못함")
            // 유튜브가 가끔 403을 돌려줌: 새 주소를 다시 받아 최대 3번 더 시도
            if attempt >= 3 || !err.contains("403") { throw DownloadError(err) }
            ctx.log("403 오류로 다시 시도합니다 (\(attempt + 1)/3): \(item.name)")
            for _ in 0..<(10 * (attempt + 1)) {
                try ctx.check()
                Thread.sleep(forTimeInterval: 0.5)
            }
            attempt += 1
        }
    }

    /// 썸네일 중 가장 큰 것을 받아 정사각형 jpg로 자름(해상도는 줄이지 않음)
    private static func makeCover(_ info: MediaInfo?, _ work: String, _ key: String, _ ctx: RunContext) throws -> String? {
        guard let t = info?.thumbnail, !t.isEmpty, let u = URL(string: t) else { return nil }
        do {
            let thumb = (work as NSString).appendingPathComponent(key + "_thumb")
            try ToolUpdater.download(u).write(to: URL(fileURLWithPath: thumb))
            let output = (work as NSString).appendingPathComponent(key + "_square.jpg")
            try runFfmpeg(["-i", thumb, "-vf", "crop='min(iw,ih)':'min(iw,ih)'", "-q:v", "2", output], total: 0, ctx, label: "", progress: nil)
            return fm.fileExists(atPath: output) ? output : nil
        } catch is CancelledError {
            throw CancelledError()
        } catch {
            ctx.log("커버를 만들지 못했습니다: " + error.localizedDescription)
            return nil
        }
    }

    private static func ffmetaEscape(_ s: String?) -> String {
        var r = ""
        for ch in s ?? "" {
            if "=;#\\\n".contains(ch) { r.append("\\") }
            r.append(ch)
        }
        return r
    }

    @discardableResult
    private static func writeChapters(_ chapters: [Chapter], _ path: String) throws -> String {
        var lines = [";FFMETADATA1"]
        for c in chapters {
            lines += ["[CHAPTER]", "TIMEBASE=1/1000", "START=\(Int64(c.start * 1000))",
                      "END=\(Int64((c.end ?? c.start) * 1000))", "title=" + ffmetaEscape(c.title)]
        }
        try (lines.joined(separator: "\n") + "\n").write(toFile: path, atomically: true, encoding: .utf8)
        return path
    }

    /// mp3 태그 묶음: ffmpeg가 ID3v2.3(UTF-16)으로 씀
    struct Mp3Tags {
        var title: String?, artist: String?, album: String?, albumArtist: String?, year: String?, track: String?, genre: String?
    }

    private static func tagsFor(_ info: MediaInfo, _ title: String, _ order: TitleOrder, _ customTitle: String?) -> Mp3Tags {
        let m = DownloadText.tags(info, title, order, customTitle)
        return Mp3Tags(title: m.title, artist: m.artist, album: m.album, albumArtist: m.albumArtist, year: m.year, track: m.trackNo,
                       genre: (customTitle?.isEmpty ?? true) ? DownloadText.genre(info.category) : "Misc")
    }

    /// 원본(또는 그 구간)을 320kbps mp3로 바꾸며 태그·커버·챕터를 함께 넣음(한 번만 인코딩)
    private static func encodeMp3(_ src: String, _ output: String, start: Double?, end: Double?, cover: String?, tags: Mp3Tags,
                                  chapters: [Chapter]?, work: String, total: Double, _ ctx: RunContext, label: String,
                                  progress: ((String) -> Void)?) throws {
        var a: [String] = []
        if let s = start { a += ["-ss", sec(s)] }
        if let e = end { a += ["-to", sec(e)] }
        a += ["-i", src]
        try encodeMp3(inputs: a, filter: nil, output, cover: cover, tags: tags, chapters: chapters, work: work, total: total, ctx,
                      label: label, progress: progress)
    }

    /// inputs: 앞쪽 입력 인자들. filter가 있으면 그 결과 [a]를 음성으로 씀(병합)
    private static func encodeMp3(inputs: [String], filter: String?, _ output: String, cover: String?, tags: Mp3Tags,
                                  chapters: [Chapter]?, work: String, total: Double, _ ctx: RunContext, label: String,
                                  progress: ((String) -> Void)?) throws {
        var a = inputs
        var next = inputs.filter { $0 == "-i" }.count
        var coverAt = -1, metaAt = -1
        if let cover {
            a += ["-i", cover]
            coverAt = next
            next += 1
        }
        if let chapters, !chapters.isEmpty {
            let path = (work as NSString).appendingPathComponent("chapters_\(UUID().uuidString).txt")
            a += ["-i", try writeChapters(chapters, path)]
            metaAt = next
            next += 1
        }
        if let filter { a += ["-filter_complex", filter, "-map", "[a]"] } else { a += ["-map", "0:a:0"] }
        if coverAt > 0 {
            a += ["-map", "\(coverAt):0", "-c:v", "copy", "-disposition:v:0", "attached_pic",
                  "-metadata:s:v", "title=Album cover", "-metadata:s:v", "comment=Cover (front)"]
        }
        // 원본 태그는 버림. -1로 끄면 챕터 제목까지 지워지므로, 챕터가 있으면 전역 태그가 없는 챕터 파일에서 가져오게 함
        let from = metaAt > 0 ? String(metaAt) : "-1"
        a += ["-map_metadata", from, "-map_chapters", from]
        a += mp3Encode
        a += ["-id3v2_version", "3", "-write_id3v1", "0"]
        func meta(_ k: String, _ v: String?) {
            if let v, !v.isEmpty { a += ["-metadata", k + "=" + v] }
        }
        meta("title", tags.title)
        meta("artist", tags.artist)
        meta("album", tags.album)
        meta("album_artist", tags.albumArtist)
        meta("date", tags.year)
        meta("track", tags.track)
        meta("genre", tags.genre)
        a.append(output)
        try runFfmpeg(a, total: total, ctx, label: label, progress: progress)
    }

    private static func sec(_ s: Double) -> String {
        var t = String(format: "%.3f", s)
        while t.hasSuffix("0") { t.removeLast() }
        if t.hasSuffix(".") { t.removeLast() }
        return t
    }

    static func uniquePath(_ path: String) -> String {
        let ns = path as NSString
        let dir = ns.deletingLastPathComponent
        let ext = ns.pathExtension
        let stem = (ns.lastPathComponent as NSString).deletingPathExtension
        var p = path
        var n = 2
        while fm.fileExists(atPath: p) {
            p = (dir as NSString).appendingPathComponent(ext.isEmpty ? "\(stem) (\(n))" : "\(stem) (\(n)).\(ext)")
            n += 1
        }
        return p
    }

    private static func uniqueDir(_ path: String) throws -> String {
        var cand = path
        var n = 2
        while fm.fileExists(atPath: cand) {
            cand = "\(path) (\(n))"
            n += 1
        }
        try fm.createDirectory(atPath: cand, withIntermediateDirectories: true)
        return cand
    }

    static func newWork(_ prefix: String) throws -> String {
        let d = fm.temporaryDirectory.appendingPathComponent(prefix + String(UUID().uuidString.prefix(8))).path
        try fm.createDirectory(atPath: d, withIntermediateDirectories: true)
        return d
    }

    private static func deleteDir(_ d: String) { try? fm.removeItem(atPath: d) }

    // MARK: 항목 하나

    /// 항목 하나를 받아 저장함. album이 있으면 그 앨범의 곡으로(mp3만, 번호·앨범 태그는 album.finish가 마무리)
    static func processSingle(_ item: DownloadItem, outdir: String, _ ctx: RunContext, progress: @escaping (String) -> Void,
                              album: AlbumBuilder?, index: Int) throws -> [String] {
        let work = try newWork("soriamp_dl_")
        defer { deleteDir(work) }
        var current: String?  // 쓰는 중인 결과 파일: 중지·실패하면 반쪽 파일이 남지 않게 지움
        do {
            let (src, duration) = try downloadSource(item, work, ctx, "src", progress)
            let name = DownloadText.sanitize(item.name)
            let chText = item.chapterText.trimmingCharacters(in: .whitespacesAndNewlines)
            var chapters = try item.chapterMode > 0 && !chText.isEmpty
                ? DownloadText.parseChapters(item.chapterText, duration: duration) : []
            let mode = chapters.isEmpty ? 0 : item.chapterMode
            let cover = try item.fmt == "mp3" && item.cover ? makeCover(item.info, work, "cover", ctx) : nil
            var results: [String] = []
            let info = item.info ?? MediaInfo()

            if mode == 2 {  // 챕터별 파일로 분할
                var folder = ""
                if album == nil {
                    pathLock.lock()
                    defer { pathLock.unlock() }
                    folder = try uniqueDir((outdir as NSString).appendingPathComponent(name))
                }
                let (split, bare) = DownloadText.splitBareChapters(chapters)  // 구분 기호 없는 '곡명 가수' → '가수 - 곡명'
                chapters = split
                let order: TitleOrder = bare || DownloadText.chapterArtistFirst(chapters.map(\.title)) ? .artistFirst : .songFirst
                for (i, c) in chapters.enumerated() {
                    let end = c.end ?? duration
                    let label = "분할 \(i + 1)/\(chapters.count)"
                    let output = album?.nextPath(c.title, index)
                        ?? (folder as NSString).appendingPathComponent(DownloadText.numberedName(i + 1, chapters.count, c.title, item.fmt))
                    current = output
                    if item.fmt == "mp4" && item.accurateSplit {
                        // 다시 인코딩해 지정한 시각 그대로 자름(H.264·AAC, 화질 손실이 눈에 띄지 않는 CRF 18)
                        try runFfmpeg(["-ss", sec(c.start), "-i", src, "-t", sec(end - c.start), "-map", "0:v:0", "-map", "0:a:0?",
                                       "-c:v", "libx264", "-crf", "18", "-preset", "medium", "-pix_fmt", "yuv420p",
                                       "-c:a", "aac", "-b:a", "256k", "-movflags", "+faststart", output],
                                      total: end - c.start, ctx, label: label, progress: progress)
                    } else if item.fmt == "mp4" {
                        // 재인코딩 없이 자름: 시작점이 앞쪽 키프레임으로 몇 초 당겨질 수 있음
                        try runFfmpeg(["-ss", sec(c.start), "-i", src, "-t", sec(end - c.start), "-map", "0", "-c", "copy",
                                       "-avoid_negative_ts", "make_zero", "-movflags", "+faststart", output],
                                      total: end - c.start, ctx, label: label, progress: progress)
                    } else {
                        var tags = tagsFor(info, c.title, order, nil)
                        if album == nil {
                            tags.album = DownloadText.cleanTitle(item.name)
                            tags.track = "\(i + 1)/\(chapters.count)"
                            tags.albumArtist = DownloadText.cleanTitle(DownloadText.albumArtistOf(info) ?? "")
                        }
                        try encodeMp3(src, output, start: c.start, end: end, cover: cover, tags: tags, chapters: nil, work: work,
                                      total: end - c.start, ctx, label: label, progress: progress)
                    }
                    results.append(output)
                    current = nil
                }
                return results
            }

            var target: String
            if let album {
                target = album.nextPath(item.name, index)
            } else {
                // 이름을 정하자마자 빈 파일로 잡아 둠(같은 이름의 다른 작업과 겹치지 않게)
                pathLock.lock()
                defer { pathLock.unlock() }
                try fm.createDirectory(atPath: outdir, withIntermediateDirectories: true)
                target = uniquePath((outdir as NSString).appendingPathComponent(name + "." + item.fmt))
                _ = fm.createFile(atPath: target, contents: Data())
            }
            current = target
            if item.fmt == "mp4" {
                if mode == 1 {
                    let meta = try writeChapters(chapters, (work as NSString).appendingPathComponent("chapters.txt"))
                    try runFfmpeg(["-i", src, "-i", meta, "-map", "0", "-map_metadata", "0",
                                   "-map_chapters", "1", "-c", "copy", "-movflags", "+faststart", target],
                                  total: duration, ctx, label: "챕터 넣는 중", progress: progress)
                } else {
                    try? fm.removeItem(atPath: target)
                    try fm.moveItem(atPath: src, toPath: target)
                }
            } else {
                let custom = item.customTitle.trimmingCharacters(in: .whitespaces)
                let tags = tagsFor(info, info.title.isEmpty ? item.name : info.title, .video, custom)
                try encodeMp3(src, target, start: nil, end: nil, cover: cover, tags: tags, chapters: mode == 1 ? chapters : nil,
                              work: work, total: duration, ctx, label: "mp3 변환", progress: progress)
                if album == nil {
                    current = nil
                    target = keepBetterMp3(target, ctx)  // 같은 곡이 이미 있으면 음질이 더 좋은 파일만 남김
                }
            }
            current = nil
            return [target]
        } catch {
            if let current { try? fm.removeItem(atPath: current) }
            throw error
        }
    }

    // MARK: 같은 곡 정리

    private static func songKey(_ path: String) -> (stem: String, tag: String?) {
        let base = ((path as NSString).lastPathComponent as NSString).deletingPathExtension
        let stem = base.replacingOccurrences(of: #" \(\d+\)$"#, with: "", options: .regularExpression).lowercased()
        guard let t = ID3.read(url: URL(fileURLWithPath: path)) else { return (stem, nil) }
        let title = t.title.trimmingCharacters(in: .whitespaces).lowercased()
        let artist = t.artist.trimmingCharacters(in: .whitespaces).lowercased()
        return (stem, !title.isEmpty && !artist.isEmpty ? title + "\u{1}" + artist : nil)
    }

    private static func quality(_ path: String) -> (bitrate: Double, rate: Double) {
        let j = probe(path)
        let f = j["format"] as? [String: Any]
        let a = (j["streams"] as? [[String: Any]])?.first { $0["codec_type"] as? String == "audio" }
        return (num(a, "bit_rate") ?? num(f, "bit_rate") ?? 0, num(a, "sample_rate") ?? 0)
    }

    private static func better(_ x: (bitrate: Double, rate: Double), _ y: (bitrate: Double, rate: Double)) -> Bool {
        x.bitrate != y.bitrate ? x.bitrate > y.bitrate : x.rate > y.rate
    }

    /// 휴지통으로 옮김(못 하면 지움)
    static func toTrash(_ path: String) {
        do {
            try fm.trashItem(at: URL(fileURLWithPath: path), resultingItemURL: nil)
        } catch {
            try? fm.removeItem(atPath: path)
        }
    }

    /// 같은 폴더에 같은 곡 mp3가 이미 있으면 음질이 더 좋은 파일 하나만 남김(같으면 기존 파일). 남은 파일 경로를 돌려줌
    /// 같은 곡: 파일 이름이 같거나(' (2)' 번호 무시) 태그의 곡명·가수가 같음. 밀려난 파일은 휴지통으로
    private static func keepBetterMp3(_ fresh: String, _ ctx: RunContext) -> String {
        let folder = (fresh as NSString).deletingLastPathComponent
        let (stem, tag) = songKey(fresh)
        let freshStd = (fresh as NSString).standardizingPath
        var same: [String] = []
        for f in (try? fm.contentsOfDirectory(atPath: folder)) ?? [] where f.lowercased().hasSuffix(".mp3") {
            let old = (folder as NSString).appendingPathComponent(f)
            if (old as NSString).standardizingPath.lowercased() == freshStd.lowercased() { continue }
            let (s, t) = songKey(old)
            if s == stem || (tag != nil && t == tag) { same.append(old) }
        }
        if same.isEmpty { return fresh }
        let qualities = same.map { ($0, quality($0)) }
        let bestOld = qualities.max { better($1.1, $0.1) }!
        if better(quality(fresh), bestOld.1) {
            let target = songKey(bestOld.0).stem == stem ? bestOld.0 : fresh
            for old in same {
                toTrash(old)
                ctx.log("같은 곡의 더 낮은 음질 파일을 휴지통으로 옮김: " + (old as NSString).lastPathComponent)
            }
            if target != fresh { try? fm.moveItem(atPath: fresh, toPath: target) }
            return fm.fileExists(atPath: target) ? target : fresh
        }
        toTrash(fresh)
        ctx.log("같은 곡이 이미 같거나 더 좋은 음질로 있어 기존 파일을 남김: " + (bestOld.0 as NSString).lastPathComponent)
        return bestOld.0
    }

    // MARK: 병합

    private static func streamSig(_ path: String) -> String {
        let streams = probe(path)["streams"] as? [[String: Any]] ?? []
        let v = streams.first { $0["codec_type"] as? String == "video" }
        let a = streams.first { $0["codec_type"] as? String == "audio" }
        return [str(v, "codec_name"), str(v, "width"), str(v, "height"), str(v, "r_frame_rate"), str(v, "pix_fmt"),
                str(a, "codec_name"), str(a, "sample_rate"), str(a, "channels")].map { $0 ?? "" }.joined(separator: "|")
    }

    /// 모든 항목을 받아 하나로 이어 붙임. 각 항목(또는 항목 안의 챕터)이 병합 파일의 챕터가 됨
    static func processMerge(_ items: [DownloadItem], outdir: String, mergedName: String, albumName: String?, jobs: Int,
                             _ ctx: RunContext, onItem: @escaping (Int, String?, String?) -> Void,
                             mergeProgress: @escaping (String) -> Void) throws -> [String] {
        let fmt = items[0].fmt
        let work = try newWork("soriamp_merge_")
        defer { deleteDir(work) }
        var output: String?
        do {
            var parts = [(path: String, duration: Double)](repeating: ("", 0), count: items.count)
            var failure: Error?
            let sync = NSLock()
            parallel(items.count, jobs) { i in
                sync.lock()
                let stop = failure != nil
                sync.unlock()
                if stop || ctx.isCancelled { return }
                do {
                    onItem(i, "다운로드 중", nil)
                    let r = try downloadSource(items[i], work, ctx, String(format: "part%03ld", i)) { onItem(i, nil, $0) }
                    sync.lock()
                    parts[i] = r
                    sync.unlock()
                    onItem(i, "받음", nil)
                } catch {
                    sync.lock()
                    if failure == nil { failure = error }
                    sync.unlock()
                    ctx.cancel()  // 하나라도 실패하면 나머지를 멈춤
                }
            }
            if let failure { throw failure }
            try ctx.check()

            var chapters: [Chapter] = []
            var offset = 0.0
            for (i, part) in parts.enumerated() {
                let dur = part.duration
                // 병합에서는 챕터 방식과 관계없이 챕터 목록이 있으면 그대로 씀
                let text = items[i].chapterText.trimmingCharacters(in: .whitespacesAndNewlines)
                let inner = try text.isEmpty ? [] : DownloadText.parseChapters(items[i].chapterText, duration: dur)
                if inner.isEmpty {
                    chapters.append(Chapter(offset, offset + dur, items[i].name))
                } else {
                    chapters += inner.map { Chapter(offset + $0.start, offset + ($0.end ?? dur), $0.title) }
                }
                offset += dur
            }
            let total = offset
            let meta = try writeChapters(chapters, (work as NSString).appendingPathComponent("chapters.txt"))
            try fm.createDirectory(atPath: outdir, withIntermediateDirectories: true)
            let out = uniquePath((outdir as NSString).appendingPathComponent(DownloadText.sanitize(mergedName) + "." + fmt))
            output = out
            let n = parts.count
            let inputs = parts.flatMap { ["-i", $0.path] }
            let album = (albumName?.isEmpty ?? true) ? mergedName : albumName!

            if fmt == "mp3" {
                // 원본 음성을 한 번만 인코딩(mp3를 다시 mp3로 만들지 않음)
                var flt = ""
                for i in 0..<n { flt += "[\(i):a]aresample=48000:resampler=soxr:precision=28,aformat=channel_layouts=stereo[a\(i)];" }
                for i in 0..<n { flt += "[a\(i)]" }
                flt += "concat=n=\(n):v=0:a=1[a]"
                let first = items[0]
                let cover = try first.cover ? makeCover(first.info, work, "cover", ctx) : nil
                var tags = Mp3Tags(title: DownloadText.cleanTitle(mergedName),
                                   artist: DownloadText.cleanTitle(DownloadText.channelName(first.info?.uploader)),
                                   album: DownloadText.cleanTitle(album), albumArtist: nil, year: nil, track: nil,
                                   genre: DownloadText.genre(first.info?.category))
                if tags.artist?.isEmpty ?? true { tags.artist = "Unknown Artist" }
                try encodeMp3(inputs: inputs, filter: flt, out, cover: cover, tags: tags, chapters: chapters, work: work,
                              total: total, ctx, label: "병합", progress: mergeProgress)
                return [out]
            }

            let sigs = parts.map { streamSig($0.path) }
            if Set(sigs).count == 1 {
                ctx.log("형식이 모두 같아 재인코딩 없이 이어 붙입니다")
                let lst = (work as NSString).appendingPathComponent("list.txt")
                let body = parts.map { "file '" + $0.path.replacingOccurrences(of: "'", with: "'\\''") + "'" }.joined(separator: "\n") + "\n"
                try body.write(toFile: lst, atomically: true, encoding: .utf8)
                try runFfmpeg(["-f", "concat", "-safe", "0", "-i", lst, "-i", meta, "-map", "0", "-map_chapters", "1",
                               "-c", "copy", "-metadata", "album=" + album, "-movflags", "+faststart", out],
                              total: total, ctx, label: "병합", progress: mergeProgress)
                return [out]
            }

            // 해상도·코덱이 달라 그대로 못 붙임: 가장 큰 해상도 기준 H.264로 맞춰 인코딩(음성은 무손실 ALAC)
            ctx.log("영상 형식이 서로 달라 H.264로 다시 인코딩해 병합합니다 (시간이 걸립니다)")
            let dims = sigs.map { s -> (w: Double, h: Double, fps: Double) in
                let p = s.components(separatedBy: "|")
                return (Double(p[1]) ?? 0, Double(p[2]) ?? 0, fps(p[3]))
            }
            let big = dims.max { $0.w * $0.h < $1.w * $1.h }!
            let w = Int(big.w) / 2 * 2, h = Int(big.h) / 2 * 2
            let rate = min(60, Int(dims.map(\.fps).max() ?? 30))
            var fl = ""
            for i in 0..<n {
                fl += "[\(i):v]scale=\(w):\(h):force_original_aspect_ratio=decrease,pad=\(w):\(h):(ow-iw)/2:(oh-ih)/2,setsar=1,fps=\(rate),format=yuv420p[v\(i)];"
                fl += "[\(i):a]aresample=48000:resampler=soxr:precision=28,aformat=channel_layouts=stereo[a\(i)];"
            }
            for i in 0..<n { fl += "[v\(i)][a\(i)]" }
            fl += "concat=n=\(n):v=1:a=1[v][a]"
            try runFfmpeg(inputs + ["-i", meta, "-filter_complex", fl, "-map", "[v]", "-map", "[a]", "-map_chapters", String(n),
                                    "-c:v", "libx264", "-crf", "18", "-preset", "medium", "-c:a", "alac", "-metadata", "album=" + album,
                                    "-movflags", "+faststart", out],
                          total: total, ctx, label: "재인코딩 병합", progress: mergeProgress)
            return [out]
        } catch {
            if let output { try? fm.removeItem(atPath: output) }  // 반쪽만 만들어진 병합 파일은 지움
            throw error
        }
    }

    private static func fps(_ rate: String) -> Double {
        if rate.isEmpty || rate == "0/0" { return 30 }
        let p = rate.components(separatedBy: "/")
        let a = Double(p[0]) ?? 0
        let b = p.count > 1 ? Double(p[1]) ?? 0 : 1
        return b > 0 ? (a / b).rounded() : 30
    }

    /// count개의 일을 최대 jobs개씩 함께 돌리고 모두 끝날 때까지 기다림
    static func parallel(_ count: Int, _ jobs: Int, _ work: @escaping (Int) -> Void) {
        final class Counter { var next = 0 }
        let lock = NSLock()
        let counter = Counter()
        let group = DispatchGroup()
        for _ in 0..<max(1, min(jobs, count)) {
            group.enter()
            let t = Thread {
                while true {
                    lock.lock()
                    let i = counter.next
                    counter.next += 1
                    lock.unlock()
                    if i >= count { break }
                    work(i)
                }
                group.leave()
            }
            t.start()
        }
        group.wait()
    }
}
