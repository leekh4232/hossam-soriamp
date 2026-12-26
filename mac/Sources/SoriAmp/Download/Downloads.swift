import AppKit
import SoriAmpCore

/// 받기 목록·저장 설정·진행 중인 작업. 받기 창과 MCP가 함께 씀
/// 목록과 설정은 화면 스레드에서만 고침(정보 가져오기·받기는 백그라운드에서 하고 결과만 화면 스레드로 넘김)
final class Downloads {
    static let shared = Downloads()

    /// 목록·진행 상태가 바뀜(화면 스레드)
    static let changed = Notification.Name("SoriAmpDownloadsChanged")
    /// 작업이 끝남(화면 스레드)
    static let finished = Notification.Name("SoriAmpDownloadsFinished")

    private(set) var items: [DownloadItem] = []
    var options = JobOptions()
    private(set) var current: JobRunner?
    /// 받는 중인 작업 스레드가 반쪽 파일까지 정리하고 끝나면 신호를 보냄
    private var workerDone = DispatchSemaphore(value: 0)
    var running: Bool { current != nil }
    private(set) var lastResult: JobResult?
    private(set) var lastItems: [DownloadItem] = []
    private(set) var lastSummary = ""
    private(set) var lastFolder: String?
    private(set) var cleanupFolder: String?
    private(set) var lastElapsed: TimeInterval = 0

    private let defaults = UserDefaults.standard
    private var log: [String] = []
    private let logLock = NSLock()
    /// 정보는 한 번에 3개씩 가져옴. 세마포어로 기다리면 긴 재생목록이 스레드를 다 차지해 yt-dlp 출력을 읽지 못함
    private let fetchQueue: OperationQueue = {
        let q = OperationQueue()
        q.maxConcurrentOperationCount = 3
        q.qualityOfService = .userInitiated
        return q
    }()

    /// 정보를 가져오는 중인 항목. 목록에서 빼면 그 yt-dlp도 끝냄
    private var fetching: [Int: RunContext] = [:]

    /// 마지막으로 넣은 주소에서 재생목록을 어떻게 처리했는지(받기 창 알림 띠와 MCP가 보여 줌)
    private(set) var notices: [String] = []

    /// 재생목록 자리 표시 항목이 영상 항목들로 바뀜(MCP가 기다리는 항목을 이어받게)
    private var expandHandlers: [Int: (DownloadItem, [DownloadItem]) -> Void] = [:]
    private var nextHandler = 0

    private init() {
        options.outDir = defaults.string(forKey: "download.outdir")
            ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Downloads").path
        options.save = defaults.string(forKey: "download.save") ?? "each"
        options.jobs = defaults.object(forKey: "download.jobs") as? Int ?? 3
    }

    // MARK: 설정

    var newFormat: String {
        get { defaults.string(forKey: "download.format") == "mp4" ? "mp4" : "mp3" }
        set { defaults.set(newValue, forKey: "download.format") }
    }

    var agentAuto: Bool {
        get { defaults.bool(forKey: "download.agentAuto") }
        set { defaults.set(newValue, forKey: "download.agentAuto") }
    }

    var agent: String {
        get {
            if let a = defaults.string(forKey: "download.agent"), AgentCleanup.agents.contains(where: { $0.key == a }) { return a }
            return AgentCleanup.installed().first ?? "claude"
        }
        set { defaults.set(newValue, forKey: "download.agent") }
    }

    var addToPlaylist: Bool {
        get { defaults.bool(forKey: "download.addToPlaylist") }
        set { defaults.set(newValue, forKey: "download.addToPlaylist") }
    }

    /// 다음에 열 때도 쓰는 설정만 저장(로그인 정보는 기억하지 않음)
    func saveOptions() {
        defaults.set(options.outDir, forKey: "download.outdir")
        defaults.set(options.save, forKey: "download.save")
        defaults.set(options.jobs, forKey: "download.jobs")
    }

    // MARK: 기록

    private static let clock: DateFormatter = {
        let f = DateFormatter()
        f.dateFormat = "HH:mm:ss "
        return f
    }()

    /// 어느 스레드에서나 부를 수 있음
    func addLog(_ msg: String) {
        logLock.lock()
        log.append(Self.clock.string(from: Date()) + msg)
        if log.count > 300 { log.removeFirst(log.count - 300) }
        logLock.unlock()
    }

    func recentLog(_ n: Int) -> [String] {
        logLock.lock()
        defer { logLock.unlock() }
        return Array(log.suffix(n))
    }

    func notify() { NotificationCenter.default.post(name: Self.changed, object: self) }

    // MARK: 목록

    func find(_ id: Int) -> DownloadItem? { items.first { $0.id == id } }

    func onExpand(_ handler: @escaping (DownloadItem, [DownloadItem]) -> Void) -> Int {
        nextHandler += 1
        expandHandlers[nextHandler] = handler
        return nextHandler
    }

    func removeExpand(_ token: Int) { expandHandlers[token] = nil }

    /// 주소를 목록에 넣고 정보를 가져옴. 영상+재생목록 주소는 choose가 "video"·"list"·nil(건너뜀) 중 하나를 고름
    @discardableResult
    func addUrls(_ urls: [String], fmt: String, choose: (String) -> String?) -> [DownloadItem] {
        var keys = Set(items.map { DownloadText.urlKey($0.url) })
        var added: [DownloadItem] = []
        notices = []
        for raw in urls {
            var u = raw
            let (v, list) = DownloadText.videoAndList(u)
            if v != nil, let list {
                if DownloadText.isPersonalList(list) {
                    u = DownloadText.onlyVideo(u)
                    addNotice("개인 재생목록은 빼고 영상만 넣습니다: " + u)
                } else {
                    switch choose(u) {
                    case "video": u = DownloadText.onlyVideo(u)
                    case "list": u = DownloadText.onlyList(u)
                    default: continue
                    }
                }
            }
            guard keys.insert(DownloadText.urlKey(u)).inserted else {
                addLog("이미 목록에 있어 건너뜁니다: " + u)
                continue
            }
            let it = DownloadItem(url: u, fmt: fmt)
            items.append(it)
            added.append(it)
            fetch(it)
        }
        notify()
        return added
    }

    private func addNotice(_ msg: String) {
        notices.append(msg)
        addLog(msg)
    }

    private func fetch(_ it: DownloadItem) {
        it.state = .loading
        it.label = "정보 가져오는 중…"
        let ctx = RunContext(cookies: options.cookies.isEmpty ? nil : options.cookies)
        fetching[it.id]?.cancel()
        fetching[it.id] = ctx
        let url = it.url
        fetchQueue.addOperation {
            var info: MediaInfo?
            var entries: [String]?
            var excluded = ""
            var failure: String?
            do {
                let r = try Engine.fetch(url, ctx)
                (info, entries) = (r.info, r.entries)
                excluded = DownloadText.mixNote(url, count: (r.entries?.count ?? 0) + r.unavailable + r.live)
                    + YouTube.unavailableNote(r.unavailable) + YouTube.liveNote(r.live)
            } catch {
                failure = error.localizedDescription
            }
            let (i, e, n, f) = (info, entries, excluded, failure)
            DispatchQueue.main.async {
                // 그사이 다시 가져오기 시작했거나 목록에서 뺐으면 버림
                guard self.fetching[it.id] === ctx else { return }
                self.fetching[it.id] = nil
                self.fetched(it, i, e, n, f)
            }
        }
    }

    private func fetched(_ it: DownloadItem, _ info: MediaInfo?, _ entries: [String]?, _ excluded: String, _ failure: String?) {
        guard items.contains(where: { $0 === it }) else { return }
        if let failure {
            let (s, h) = DownloadText.friendly(failure)
            it.state = .blocked
            it.label = "받을 수 없음 · " + s
            it.error = s
            it.hint = h
            it.checked = false
            addLog("정보를 가져오지 못했습니다: \(it.url) | \(failure)")
        } else if let entries {
            // 재생목록: 자리 표시 항목을 안의 영상들로 바꿈
            var at = items.firstIndex { $0 === it } ?? items.count
            items.removeAll { $0 === it }
            var keys = Set(items.map { DownloadText.urlKey($0.url) })
            var children: [DownloadItem] = []
            for u in entries where keys.insert(DownloadText.urlKey(u)).inserted {
                let child = DownloadItem(url: u, fmt: it.fmt)
                child.quality = it.quality
                child.codec = it.codec
                child.cover = it.cover
                items.insert(child, at: min(at, items.count))
                at += 1
                children.append(child)
                fetch(child)
            }
            var notice = "재생목록에서 \(children.count)개를 넣었습니다" + excluded
            let repeated = entries.count - children.count
            if repeated > 0 { notice += " · 중복 영상 \(repeated)개 제외" }
            addNotice(notice)
            for h in expandHandlers.values { h(it, children) }
        } else if let info {
            it.fill(info)
        }
        notify()
    }

    func refetch(_ it: DownloadItem) {
        if let c = current, c.items.contains(where: { $0 === it }) { return }
        it.error = ""
        it.hint = ""
        it.checked = true
        fetch(it)
        notify()
    }

    func remove(_ list: [DownloadItem]) {
        for it in list {
            if let c = current, c.items.contains(where: { $0 === it }) { continue }
            items.removeAll { $0 === it }
            fetching.removeValue(forKey: it.id)?.cancel()
        }
        notify()
    }

    func clearDone() {
        items.removeAll { $0.state == .done }
        notify()
    }

    // MARK: 받기

    /// 받을 항목: 체크했고 정보를 다 가져온 것
    func targets() -> [DownloadItem] {
        items.filter { $0.checked && [.ready, .failed, .stopped, .done].contains($0.state) }
    }

    /// 예상 필요 공간(바이트). 저장 폴더·임시 폴더의 남은 공간과 비교할 때 씀
    static func neededSpace(_ list: [DownloadItem]) -> Int64 {
        let rates: [String: Double] = ["최고": 1.5e6, "2160p": 2.5e6, "1440p": 1.2e6, "1080p": 0.6e6, "720p": 0.3e6, "480p": 0.15e6]
        let need = list.reduce(0.0) { $0 + ($1.info?.duration ?? 0) * ($1.fmt == "mp3" ? 60000 : rates[$1.quality] ?? 1.5e6) }
        return Int64(need * 1.2)
    }

    /// 그 경로가 든 볼륨의 남은 공간(못 읽으면 nil)
    static func freeSpace(_ path: String) -> Int64? {
        var url = URL(fileURLWithPath: path)
        // 아직 없는 폴더면 있는 위쪽 폴더로 봄
        while !FileManager.default.fileExists(atPath: url.path) && url.path != "/" { url.deleteLastPathComponent() }
        return (try? url.resourceValues(forKeys: [.volumeAvailableCapacityForImportantUsageKey]))?.volumeAvailableCapacityForImportantUsage
    }

    /// 남은 공간이 모자라면 그 폴더 설명, 아니면 nil
    func spaceWarning(_ list: [DownloadItem]) -> String? {
        let need = Self.neededSpace(list)
        for (path, what) in [(options.outDir, "저장 폴더"), (FileManager.default.temporaryDirectory.path, "임시 폴더")] {
            if let free = Self.freeSpace(path), need > free {
                return "\(what)의 남은 공간(\(Self.size(free)))이 예상 필요 공간(약 \(Self.size(need)))보다 적습니다. 중간에 공간이 모자라 실패할 수 있습니다"
            }
        }
        return nil
    }

    static func size(_ n: Int64) -> String {
        let u = ["B", "KB", "MB", "GB", "TB"]
        var v = Double(n)
        var i = 0
        while v >= 1024 && i < u.count - 1 {
            v /= 1024
            i += 1
        }
        return i == 0 ? "\(n) B" : String(format: "%.1f %@", v, u[i])
    }

    /// 받기 시작. 시작하지 못하면 이유 목록을 돌려줌
    func start(_ list: [DownloadItem]) -> [String] {
        if running { return ["이미 받는 중입니다"] }
        let errs = options.validate(list)
        if !errs.isEmpty { return errs }
        do {
            try FileManager.default.createDirectory(atPath: options.outDir, withIntermediateDirectories: true)
            let probe = (options.outDir as NSString).appendingPathComponent(".soriamp_write_test_" + UUID().uuidString)
            try Data().write(to: URL(fileURLWithPath: probe))
            try FileManager.default.removeItem(atPath: probe)
        } catch {
            return ["저장 폴더에 쓸 수 없습니다: \(options.outDir) (\(DownloadText.friendly(error.localizedDescription).short))"]
        }
        let missing = Self.missingTools()
        if !missing.isEmpty { return missing }
        saveOptions()
        for it in list {
            it.state = .queued
            it.pct = 0
            it.label = "차례 기다리는 중"
            it.error = ""
            it.hint = ""
            it.saved = []
        }
        let run = JobRunner(items: list, options: options, log: { [weak self] in self?.addLog($0) })
        current = run
        cleanupFolder = nil
        addLog("받기 시작: \(list.count)개 · 저장 방식 \(options.save) · \(options.outDir)")
        let ended = DispatchSemaphore(value: 0)
        workerDone = ended
        let t = Thread {
            let result = run.run()
            ended.signal()
            DispatchQueue.main.async { self.done(run, result) }
        }
        t.name = "download"
        t.start()
        notify()
        return []
    }

    /// 받기에 필요한 외부 도구 점검
    static func missingTools() -> [String] {
        var missing: [String] = []
        if Tools.path("yt-dlp") == nil { missing.append("yt-dlp가 없습니다. 환경설정 > 업데이트에서 [지금 확인]을 누르면 받습니다") }
        if Tools.path("ffmpeg") == nil || Tools.path("ffprobe") == nil {
            missing.append("ffmpeg가 없습니다. 터미널에서 brew install ffmpeg 를 실행해 주세요")
        }
        return missing
    }

    func stop() {
        guard let c = current else { return }
        addLog("[중지] 진행 중인 작업을 멈춥니다…")
        c.ctx.cancel()
        notify()
    }

    /// 앱을 끝낼 때: 바로 끝내면 yt-dlp·ffmpeg와 임시 폴더가 남으므로 정리가 끝날 때까지 잠깐 기다림
    func stopForQuit() {
        guard running else { return }
        stop()
        _ = workerDone.wait(timeout: .now() + 5)
    }

    private func done(_ run: JobRunner, _ result: JobResult) {
        current = nil
        lastResult = result
        lastItems = run.items
        lastElapsed = Date().timeIntervalSince(run.started)
        var failed = result.failed
        let mergeFailed = run.options.save == "merge" && !failed.isEmpty
        let fm = FileManager.default
        for it in run.items {
            if mergeFailed || it.state == .failed {
                let k = failed.firstIndex { $0.name == it.name }
                let err = k.map { failed[$0] } ?? failed.first ?? (name: "", error: "실패")
                if let k, !mergeFailed { failed.remove(at: k) }
                let (s, h) = DownloadText.friendly(err.error)
                it.state = .failed
                it.label = "실패 · " + s
                it.error = s
                it.hint = h
                it.checked = true
            } else if it.state == .done {
                it.pct = 100
                it.checked = false
                it.saved = it.saved.filter { fm.fileExists(atPath: $0) }
            } else {
                it.state = result.cancelled ? .stopped : .ready
                it.label = result.cancelled ? "중지됨" : ""
                it.pct = 0
            }
        }
        let saved = result.saved.filter { fm.fileExists(atPath: $0) }
        var folder = result.album
        if folder == nil && !saved.isEmpty {
            let dirs = Array(Set(saved.map { ($0 as NSString).deletingLastPathComponent })).sorted()
            folder = dirs.count == 1 ? dirs[0] : Self.commonDir(dirs)
        }
        lastFolder = folder ?? run.options.outDir
        let nFail = run.items.filter { $0.state == .failed }.count
        let took = Self.took(lastElapsed)
        lastSummary = result.cancelled ? "중지했습니다 · 파일 \(saved.count)개 저장"
            : nFail > 0 ? "파일 \(saved.count)개 저장 · 실패 \(nFail)개"
            : "다 받았습니다 · 파일 \(saved.count)개"
        if result.kept > 0 { lastSummary += " · 이미 있던 곡 \(result.kept)개" }
        lastSummary += " · 걸린 시간 \(took)"
        addLog("끝: 저장 \(saved.count)개 · 실패 \(nFail)개" + (result.cancelled ? " · 중지됨" : "") + " · \(took)")
        cleanupFolder = result.cancelled ? nil : AgentCleanup.folderFor(run.items, result, outdir: run.options.outDir)
        if let f = cleanupFolder, agentAuto { _ = runCleanup(f) }
        if addToPlaylist && !saved.isEmpty {
            PlayerController.shared.add(saved.map { URL(fileURLWithPath: $0) }, replace: false)
        }
        notify()
        NotificationCenter.default.post(name: Self.finished, object: self)
    }

    static func took(_ t: TimeInterval) -> String {
        let s = Int(t)
        return String(format: "%ld분 %02ld초", s / 60, s % 60)
    }

    private static func commonDir(_ dirs: [String]) -> String {
        var common = dirs[0]
        for d in dirs.dropFirst() {
            while !(d + "/").hasPrefix(common + "/") {
                let parent = (common as NSString).deletingLastPathComponent
                if parent == common || parent.isEmpty { return dirs[0] }
                common = parent
            }
        }
        return common
    }

    /// 에이전트로 앨범 정리. 실패하면 이유를 돌려줌
    func runCleanup(_ folder: String) -> String? {
        do {
            try AgentCleanup.launch(agent, folder: folder)
            addLog("[에이전트 정리] \(AgentCleanup.nameOf(agent))를 터미널에서 열었습니다: \(folder)")
            return nil
        } catch {
            addLog("[에이전트 정리] 열지 못했습니다: " + error.localizedDescription)
            return error.localizedDescription
        }
    }

    // MARK: 상태 보고(MCP)

    func itemReport(_ it: DownloadItem) -> [String: Any] {
        let chapters = it.chapterText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? 0
            : it.chapterText.components(separatedBy: "\n").filter { !$0.trimmingCharacters(in: .whitespaces).isEmpty }.count
        return [
            "id": it.id,
            "title": it.title,
            "name": it.name,
            "url": it.url,
            "state": Self.stateName(it.state),
            "progress": (it.pct * 10).rounded() / 10,
            "label": it.label,
            "format": it.fmt,
            "duration": it.info?.duration ?? 0,
            "chapters": chapters,
            "chapter_mode": ["off", "embed", "split"][max(0, min(2, it.chapterMode))],
            "error": it.error,
            "hint": it.hint,
            "saved": it.saved,
        ]
    }

    static func stateName(_ s: ItemState) -> String {
        switch s {
        case .loading: return "정보 가져오는 중"
        case .ready: return "대기"
        case .blocked: return "받을 수 없음"
        case .queued: return "차례 기다림"
        case .running: return "받는 중"
        case .done: return "완료"
        case .failed: return "실패"
        case .stopped: return "중지됨"
        }
    }

    func report() -> [String: Any] {
        var r: [String: Any] = [
            "running": running,
            "items": items.map(itemReport),
            "options": [
                "save": options.save, "outdir": options.outDir, "jobs": options.jobs,
                "merge_name": options.mergeName, "album_name": options.albumName,
            ] as [String: Any],
            "log": recentLog(15),
        ]
        if let run = current {
            r["job"] = [
                "title": run.title,
                "overall": (run.overall * 10).rounded() / 10,
                "merge_progress": run.mergePct,
                "merge_label": run.mergeLabel,
                "elapsed_seconds": Int(Date().timeIntervalSince(run.started)),
                "stopping": run.ctx.isCancelled,
            ] as [String: Any]
        }
        if let last = lastResult {
            r["last"] = [
                "summary": lastSummary,
                "folder": lastFolder.map { $0 as Any } ?? NSNull(),
                "saved": last.saved.filter { FileManager.default.fileExists(atPath: $0) },
                "failed": last.failed.map { ["name": $0.name, "error": DownloadText.friendly($0.error).short] },
                "cancelled": last.cancelled,
                "cleanup_folder": cleanupFolder.map { $0 as Any } ?? NSNull(),
            ] as [String: Any]
        }
        return r
    }
}
