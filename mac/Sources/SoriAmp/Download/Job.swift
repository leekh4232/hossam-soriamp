import Foundation
import SoriAmpCore

enum ItemState { case loading, ready, blocked, queued, running, done, failed, stopped }

/// 받기 목록의 항목 하나. 화면 스레드에서 고치고, 받는 동안에는 작업 스레드가 진행 칸(state·pct·label)만 씀
/// 진행 칸은 두 스레드가 함께 만지므로 잠금을 거쳐 읽고 씀
final class DownloadItem {
    private static let idLock = NSLock()
    private static var lastId = 0
    private static let lock = NSLock()

    let id: Int
    var url: String
    var info: MediaInfo?
    var fmt = "mp3"
    var quality = "최고"
    var codec = 0
    var cover = true
    var customTitle = ""
    var chapterMode = 0
    var accurateSplit = false
    var chapterText = ""
    var ytChapters = ""
    var checked = true
    var error = ""
    var hint = ""

    private var _state = ItemState.loading
    private var _pct = 0.0
    private var _label = "정보 가져오는 중…"
    private var _saved: [String] = []

    var state: ItemState {
        get { Self.lock.lock(); defer { Self.lock.unlock() }; return _state }
        set { Self.lock.lock(); _state = newValue; Self.lock.unlock() }
    }
    var pct: Double {
        get { Self.lock.lock(); defer { Self.lock.unlock() }; return _pct }
        set { Self.lock.lock(); _pct = newValue; Self.lock.unlock() }
    }
    var label: String {
        get { Self.lock.lock(); defer { Self.lock.unlock() }; return _label }
        set { Self.lock.lock(); _label = newValue; Self.lock.unlock() }
    }
    var saved: [String] {
        get { Self.lock.lock(); defer { Self.lock.unlock() }; return _saved }
        set { Self.lock.lock(); _saved = newValue; Self.lock.unlock() }
    }

    init(url: String, fmt: String = "mp3") {
        Self.idLock.lock()
        Self.lastId += 1
        id = Self.lastId
        Self.idLock.unlock()
        self.url = url
        self.fmt = fmt
    }

    var title: String {
        if let t = info?.title, !t.isEmpty { return t }
        return url
    }

    var name: String {
        let c = customTitle.trimmingCharacters(in: .whitespaces)
        if !c.isEmpty { return c }
        if let t = info?.title, !t.isEmpty { return t }
        return "untitled"
    }

    var editable: Bool { [.ready, .done, .failed, .stopped].contains(state) }

    /// 정보를 받은 뒤 채움. 챕터가 있으면 형식에 맞는 권장 챕터 방식으로
    func fill(_ info: MediaInfo) {
        self.info = info
        url = info.url
        ytChapters = DownloadText.chaptersToText(info.chapters)
        chapterText = ytChapters
        chapterMode = DownloadText.defaultChapterMode(fmt, ytChapters)
        state = .ready
        label = ""
    }

    /// 형식을 바꿀 때 챕터 방식을 손대지 않았으면 새 형식의 권장값으로 바꿈
    func setFormat(_ f: String) {
        if fmt == f { return }
        if chapterMode == DownloadText.defaultChapterMode(fmt, ytChapters) { chapterMode = DownloadText.defaultChapterMode(f, ytChapters) }
        fmt = f
    }

    /// 저장될 파일 이름 미리보기(챕터 분할이면 여러 줄)
    func previewNames() -> (names: [String], note: String, error: Bool) {
        let n = DownloadText.sanitize(name)
        if chapterText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            return ([n + "." + fmt], "챕터가 없습니다. 아래 칸에 'MM:SS 제목' 줄을 넣으면 챕터로 씁니다", false)
        }
        var chapters: [Chapter]
        do {
            chapters = try DownloadText.parseChapters(chapterText, duration: info?.duration)
        } catch {
            return ([], "챕터 목록 오류: " + error.localizedDescription, true)
        }
        if chapterMode == 2 {
            chapters = DownloadText.splitBareChapters(chapters).chapters
            let seps = chapters.filter { $0.title.range(of: #"\s[-–—|]\s"#, options: .regularExpression) != nil }.count
            var note = "챕터 \(chapters.count)개 → 파일 \(chapters.count)개로 나눕니다 (폴더: \(n))"
            if seps * 2 < chapters.count && fmt == "mp3" {
                note += ". 제목에 '가수 - 곡명' 구분이 없어 태그의 곡명에 가수 이름이 들어갈 수 있습니다"
            }
            return (chapters.enumerated().map { DownloadText.numberedName($0.offset + 1, chapters.count, $0.element.title, fmt) }, note, false)
        }
        let note = "챕터 \(chapters.count)개" + (chapterMode == 1 ? " → 한 파일 안에 챕터로 표시합니다" : " (챕터 방식이 '사용 안 함'이라 쓰지 않습니다)")
        return ([n + "." + fmt], note, false)
    }
}

/// 저장 설정
struct JobOptions {
    var save = "each"          // each, merge, album
    var outDir = ""
    var mergeName = ""
    var albumName = ""
    var albumExisting = false  // 기존 앨범 폴더에 넣기
    var albumDir = ""
    var albumPos: Int?         // 기존 앨범의 몇 번째 곡 뒤(nil이면 맨 뒤)
    var jobs = 3
    var cookies = ""           // 로그인 정보를 읽을 브라우저(chrome, safari, firefox 등), 빈 값이면 안 씀

    /// 시작 전 점검. 문제가 있으면 한국어 오류 목록
    func validate(_ items: [DownloadItem]) -> [String] {
        var errs: [String] = []
        if items.isEmpty { errs.append("받을 항목이 없습니다") }
        if outDir.trimmingCharacters(in: .whitespaces).isEmpty { errs.append("저장 폴더를 정해 주세요") }
        for it in items where !it.chapterText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty && (it.chapterMode > 0 || save == "merge") {
            do {
                _ = try DownloadText.parseChapters(it.chapterText, duration: it.info?.duration)
            } catch {
                errs.append("\(it.name): \(error.localizedDescription)")
            }
        }
        if save == "merge" {
            if Set(items.map(\.fmt)).count > 1 { errs.append("하나로 병합하려면 모든 항목의 형식(mp4/mp3)이 같아야 합니다") }
            if items.count < 2 { errs.append("하나로 병합하려면 항목이 두 개 이상이어야 합니다") }
        }
        if save == "album" && items.contains(where: { $0.fmt != "mp3" }) { errs.append("한 앨범으로 묶으려면 모든 항목의 형식이 mp3여야 합니다") }
        var isDir: ObjCBool = false
        if save == "album" && albumExisting && (albumDir.isEmpty || !FileManager.default.fileExists(atPath: albumDir, isDirectory: &isDir) || !isDir.boolValue) {
            errs.append("추가할 기존 앨범 폴더를 찾을 수 없습니다")
        }
        return errs
    }
}

final class JobResult {
    /// 이번에 새로 만든 파일
    var saved: [String] = []
    /// 같은 곡이 이미 있어 새로 저장하지 않은 항목 수
    var kept = 0
    var failed: [(name: String, error: String)] = []
    var cancelled = false
    var album: String?
}

/// 여러 곡을 한 앨범 폴더로 묶음(mp3만)
/// 새 앨범은 폴더를 새로 만들고, 기존 앨범은 그 폴더의 곡 사이에 끼워 넣음
/// 변환·분할·태그는 임시 폴더에서 하고 finish에서 번호를 매겨 완성된 파일만 옮김(동기화 폴더가 쓰는 중인 파일을 잡지 않게)
final class AlbumBuilder {
    var name: String
    let folder: String
    /// 이 곡 바로 뒤에 넣음(파일 이름). nil이면 맨 앞
    private var after: String?
    private let atEnd: Bool
    private let stage: String
    /// 앨범에 넣지 못한 새 곡을 둘 저장 폴더
    private let outdir: String
    private var parts: [Int: [String]] = [:]
    private let sync = NSLock()
    private var fm: FileManager { .default }

    init(name: String, outdir: String, folder existingFolder: String? = nil, insertAt pos: Int? = nil) throws {
        self.outdir = outdir
        if let f = existingFolder {
            folder = f
            // 읽을 수 없는 폴더를 빈 앨범으로 보면 1번부터 다시 매기므로 여기서 멈춤
            _ = try FileManager.default.contentsOfDirectory(atPath: f)
            let info = Self.scan(f)
            self.name = name.isEmpty ? info.name : name
            atEnd = pos.map { $0 < 0 || $0 >= info.tracks.count } ?? true
            after = pos.flatMap { $0 > 0 && $0 <= info.tracks.count ? info.tracks[$0 - 1] : nil }
        } else {
            self.name = name
            let base = (outdir as NSString).appendingPathComponent(DownloadText.sanitize(name))
            var cand = base
            var n = 2
            while FileManager.default.fileExists(atPath: cand) {
                cand = "\(base) (\(n))"
                n += 1
            }
            folder = cand
            atEnd = true  // 폴더는 finish에서 만듦(모두 실패하면 빈 폴더를 남기지 않게)
        }
        stage = try Engine.newWork("soriamp_album_")
    }

    /// 기존 앨범 폴더의 곡(파일 이름순, 1·2·10처럼 숫자는 크기순)과 앨범 이름(첫 곡의 앨범 태그, 없으면 폴더 이름)
    static func scan(_ folder: String) -> (name: String, tracks: [String]) {
        let files = (try? FileManager.default.contentsOfDirectory(atPath: folder)) ?? []
        let tracks = files.filter { $0.lowercased().hasSuffix(".mp3") && !$0.hasPrefix(".") }
            .sorted { $0.localizedStandardCompare($1) == .orderedAscending }
        var name = ""
        for f in tracks {
            name = ID3.read(url: URL(fileURLWithPath: (folder as NSString).appendingPathComponent(f)))?.album
                .trimmingCharacters(in: .whitespaces) ?? ""
            if !name.isEmpty { break }
        }
        return (name.isEmpty ? (folder as NSString).lastPathComponent : name, tracks)
    }

    struct Failure: LocalizedError {
        /// 저장 폴더에 따로 남긴 새 곡
        var kept: [Int: [String]]
        var reason: String
        var errorDescription: String? {
            let n = kept.values.joined().count
            return n > 0 ? "앨범에 넣지 못해 받은 곡 \(n)개를 저장 폴더에 따로 둠: \(reason)" : "앨범을 마무리하지 못함: \(reason)"
        }
    }

    /// index번째 항목의 다음 곡 임시 경로
    func nextPath(_ title: String, _ index: Int) -> String {
        sync.lock()
        defer { sync.unlock() }
        var list = parts[index] ?? []
        let file = String(format: "_new %03ld.%03ld - ", index, list.count + 1) + DownloadText.sanitize(title) + ".mp3"
        let path = (stage as NSString).appendingPathComponent(file)
        list.append(path)
        parts[index] = list
        return path
    }

    /// 실패한 항목이 실패 전에 만든 곡을 지우고 앨범에서 뺌
    func discard(_ index: Int) {
        sync.lock()
        defer { sync.unlock() }
        for f in parts[index] ?? [] { try? fm.removeItem(atPath: f) }
        parts[index] = nil
    }

    /// 기존 곡까지 번호를 다시 매기고 앨범·트랙 번호(n/전체)·앨범 가수를 씀. 항목 번호마다 새로 들어간 파일을 돌려줌
    /// 새 곡이 없으면 기존 앨범을 건드리지 않음. 이름을 바꾸다 실패하면 모두 되돌리고 새 곡은 저장 폴더에 남김(Failure)
    func finish(log: (String) -> Void) throws -> [Int: [String]] {
        defer { try? fm.removeItem(atPath: stage) }
        let fresh = parts.keys.sorted().flatMap { i in (parts[i] ?? []).filter(fm.fileExists).map { (index: i, path: $0) } }
        guard !fresh.isEmpty else { return [:] }
        // 받는 동안 폴더가 바뀌었을 수 있어 다시 읽음
        let old = Self.scan(folder).tracks
        let k = atEnd ? old.count : after.map { (old.firstIndex(of: $0) ?? old.count - 1) + 1 } ?? 0
        let total = old.count + fresh.count
        func path(_ name: String) -> String { (folder as NSString).appendingPathComponent(name) }
        func target(_ file: String, _ i: Int) -> String {
            path(DownloadText.renumber((file as NSString).lastPathComponent, i + 1, total))
        }
        let olds = old.enumerated().map { n, name in
            let i = n < k ? n : n + fresh.count
            return (from: path(name), to: target(name, i), track: i + 1)
        }
        let news = fresh.enumerated().map { n, f in (index: f.index, from: f.path, to: target(f.path, k + n), track: k + n + 1) }

        let artists = Set((olds.map(\.from) + news.map(\.from)).map {
            ID3.read(url: URL(fileURLWithPath: $0))?.artist.trimmingCharacters(in: .whitespaces) ?? ""
        }.filter { !$0.isEmpty })
        let common = ["TALB": DownloadText.cleanTitle(name), "TPE2": artists.count == 1 ? artists.first! : "Various Artists"]
        func tag(_ file: String, _ track: Int) throws {
            try ID3.setFrames(common.merging(["TRCK": "\(track)/\(total)"]) { $1 }, to: URL(fileURLWithPath: file))
        }
        for n in news { try tag(n.from, n.track) }

        let created = !fm.fileExists(atPath: folder)
        let moves = FileMoves()
        func move(_ a: String, _ b: String) throws { try moves.move(URL(fileURLWithPath: a), to: URL(fileURLWithPath: b)) }
        var hidden: [String] = []
        do {
            // 다른 디스크면 오래 걸리므로 새 곡을 먼저 숨김 이름으로 들여놓고, 그 뒤에 이름만 바꿈
            for n in news { hidden.append(try Engine.bringIn(n.from, to: folder)) }
            // 이름이 바뀌는 기존 곡은 다른 곡 이름과 겹치지 않게 임시 이름을 거쳐 바꿈
            let renamed = olds.filter { $0.from != $0.to }.map { (from: $0.from, tmp: path(".renumber_\(UUID().uuidString).mp3"), to: $0.to) }
            for r in renamed { try move(r.from, r.tmp) }
            for r in renamed { try move(r.tmp, r.to) }
            for (h, n) in zip(hidden, news) { try move(h, n.to) }
        } catch {
            moves.undo()
            var kept: [Int: [String]] = [:]
            for (i, n) in news.enumerated() {
                // 임시 이름 "_new 000.001 - 제목.mp3"에서 제목만 남김
                let file = (n.from as NSString).lastPathComponent.components(separatedBy: " - ").dropFirst().joined(separator: " - ")
                let path = (outdir as NSString).appendingPathComponent(file)
                if let p = try? Engine.reveal(i < hidden.count ? hidden[i] : n.from, as: path) { kept[n.index, default: []].append(p) }
            }
            if created { try? fm.removeItem(atPath: folder) }
            throw Failure(kept: kept, reason: error.localizedDescription)
        }
        // 태그를 못 고친 기존 곡(잠긴 파일 등)이 있어도 곡과 순서는 그대로이므로 알리고 넘어감
        for o in olds {
            do { try tag(o.to, o.track) } catch {
                log("태그를 고치지 못했습니다: \((o.to as NSString).lastPathComponent) | \(error.localizedDescription)")
            }
        }
        return Dictionary(grouping: news, by: \.index).mapValues { $0.map(\.to) }
    }
}

/// 작업 하나를 끝까지 돌림. 항목 진행률은 다운로드 0~50%, 변환·분할 50~100%(병합은 다운로드 0~100%, 병합 단계는 따로)
final class JobRunner {
    let items: [DownloadItem]
    let options: JobOptions
    let ctx = RunContext()
    let started = Date()
    let title: String
    private let log: (String) -> Void
    private let lock = NSLock()
    private var _mergePct = 0.0
    private var _mergeLabel = ""

    var mergePct: Double {
        get { lock.lock(); defer { lock.unlock() }; return _mergePct }
        set { lock.lock(); _mergePct = newValue; lock.unlock() }
    }
    var mergeLabel: String {
        get { lock.lock(); defer { lock.unlock() }; return _mergeLabel }
        set { lock.lock(); _mergeLabel = newValue; lock.unlock() }
    }

    init(items: [DownloadItem], options: JobOptions, log: @escaping (String) -> Void) {
        self.items = items
        self.options = options
        self.log = log
        ctx.log = log
        ctx.cookies = options.cookies.isEmpty ? nil : options.cookies
        let first = items[0].name
        title = items.count == 1 ? first : "\(first) 외 \(items.count - 1)개"
    }

    var overall: Double {
        let avg = items.map { $0.state == .done || $0.state == .failed ? 100 : $0.pct }.reduce(0, +) / Double(max(1, items.count))
        return options.save == "merge" ? avg * 0.5 + mergePct * 0.5 : avg
    }

    private static func percent(_ text: String) -> Int {
        guard let r = text.range(of: #"\d+(?=%)"#, options: .regularExpression) else { return 0 }
        return Int(text[r]) ?? 0
    }

    private func onItem(_ i: Int, _ status: String?, _ text: String?) {
        let it = items[i]
        if let status {
            if status.hasPrefix("완료") || status == "받음" {
                it.pct = 100
                it.label = status
            } else if status == "실패" {
                it.label = status
            } else {
                it.state = .running
                it.label = status
            }
            log("[\(i + 1)/\(items.count)] \(status): \(it.name)")
        }
        if let text {
            it.state = .running
            it.label = text
            let p = Double(Self.percent(text))
            if options.save == "merge" {
                it.pct = p
            } else if text.hasPrefix("다운로드") {
                it.pct = p * 0.5
            } else if let r = text.range(of: #"^분할 \d+/\d+"#, options: .regularExpression) {
                let nums = text[r].dropFirst(3).split(separator: "/").compactMap { Double($0) }
                if nums.count == 2, nums[1] > 0 { it.pct = 50 + 50 * ((nums[0] - 1) + p / 100) / nums[1] }
            } else {
                it.pct = 50 + p / 2
            }
        }
    }

    func run() -> JobResult {
        // 받는 동안 컴퓨터가 잠들지 않게 함(화면은 꺼져도 됨)
        let activity = ProcessInfo.processInfo.beginActivity(options: [.idleSystemSleepDisabled, .userInitiated], reason: "유튜브 받기")
        defer { ProcessInfo.processInfo.endActivity(activity) }
        return runInner()
    }

    private func fail(_ list: [DownloadItem], _ error: Error, _ result: JobResult) {
        for it in list {
            it.state = .failed
            result.failed.append((it.name, error.localizedDescription))
        }
    }

    private func runInner() -> JobResult {
        let o = options
        let result = JobResult()
        try? FileManager.default.createDirectory(atPath: o.outDir, withIntermediateDirectories: true)
        let jobs = max(1, min(8, o.jobs))
        let mn = o.mergeName.trimmingCharacters(in: .whitespaces)
        let mergedName = mn.isEmpty ? title : mn
        let albumName = o.albumName.trimmingCharacters(in: .whitespaces)

        if o.save == "merge" {
            do {
                result.saved += try Engine.processMerge(items, outdir: o.outDir, mergedName: mergedName,
                                                        albumName: albumName.isEmpty ? mergedName : albumName, jobs: jobs, ctx,
                                                        onItem: { [weak self] in self?.onItem($0, $1, $2) },
                                                        mergeProgress: { [weak self] text in
                                                            guard let self else { return }
                                                            if text.contains("%") { self.mergePct = Double(Self.percent(text)) }
                                                            self.mergeLabel = text
                                                        })
                mergePct = 100
                for it in items {
                    it.state = .done
                    it.label = "완료"
                    it.saved = result.saved
                }
            } catch is CancelledError {
                result.cancelled = true
            } catch {
                result.failed.append((mergedName, error.localizedDescription))
            }
            return result
        }

        let album: AlbumBuilder?
        if o.save == "album" {
            do {
                album = try o.albumExisting
                    ? AlbumBuilder(name: albumName, outdir: o.outDir, folder: o.albumDir, insertAt: o.albumPos)
                    : AlbumBuilder(name: albumName.isEmpty ? mergedName : albumName, outdir: o.outDir)
            } catch {
                fail(items, error, result)
                return result
            }
        } else {
            album = nil
        }
        let sync = NSLock()
        Engine.parallel(items.count, jobs) { [self] i in
            if ctx.isCancelled { return }
            onItem(i, "시작", nil)
            do {
                let (outs, isNew) = try Engine.processSingle(items[i], outdir: o.outDir, ctx, progress: { self.onItem(i, nil, $0) },
                                                    album: album, index: i)
                items[i].state = .done
                onItem(i, !isNew ? "완료 · 같은 곡이 이미 있음" : outs.count > 1 ? "완료 · 파일 \(outs.count)개" : "완료", nil)
                sync.lock()
                items[i].saved = outs
                if !isNew { result.kept += 1 } else if album == nil { result.saved += outs }
                sync.unlock()
            } catch is CancelledError {
                sync.lock()
                result.cancelled = true
                sync.unlock()
                album?.discard(i)  // 받다 만 항목의 곡이 앨범에 섞이지 않게
            } catch {
                sync.lock()
                if ctx.isCancelled {
                    result.cancelled = true
                    album?.discard(i)
                } else {
                    items[i].state = .failed
                    onItem(i, "실패", nil)
                    result.failed.append((items[i].name, error.localizedDescription))
                    album?.discard(i)
                }
                sync.unlock()
            }
        }
        if let album {
            // 중지했어도 끝까지 받은 곡은 앨범에 넣음
            var files: [Int: [String]] = [:]
            do {
                files = try album.finish(log: log)
                if !files.isEmpty { result.album = album.folder }
            } catch {
                files = (error as? AlbumBuilder.Failure)?.kept ?? [:]
                fail(items.filter { $0.state == .done }, error, result)
            }
            result.saved += files.sorted { $0.key < $1.key }.flatMap(\.value)
            for (i, list) in files { items[i].saved = list }
        }
        if ctx.isCancelled { result.cancelled = true }
        return result
    }
}

/// 받은 mp3 앨범을 설치된 AI 에이전트(Claude Code·Codex·Gemini)로 정리함
/// 에이전트는 사용자가 지켜보는 새 터미널 창에서 대화형으로 돌고, 삭제 같은 위험한 일은 에이전트의 승인 절차를 그대로 거침
enum AgentCleanup {
    struct Agent {
        let key: String
        let name: String
        let exe: String
        let pre: [String]
    }

    static let agents = [
        Agent(key: "claude", name: "Claude Code", exe: "claude", pre: []),
        Agent(key: "codex", name: "Codex", exe: "codex", pre: []),
        Agent(key: "gemini", name: "Gemini CLI", exe: "gemini", pre: ["-i"]),  // -i: 프롬프트를 넣고 대화형으로 계속
    ]

    static let prompt = """
    이 폴더는 유튜브 영상을 챕터별 mp3 로 나눠 받은 앨범입니다. 아래 순서대로 정리해 주세요. 이 폴더 안의 mp3 파일만 다루고 폴더 밖과 mp3 가 아닌 파일은 건드리지 마세요.

    [1단계 현황 파악]
    - 폴더의 mp3 를 파일명 순서대로 모두 나열하고 파일마다 용량, 재생 길이(ffprobe 나 mutagen 으로 확인), 트랙 번호(ID3 TRCK), 제목 태그를 표로 만드세요.

    [2단계 반복 구간 파일 찾기]
    - 이 영상은 어느 챕터 이후부터 영상이 처음부터 다시 반복되는 매우 긴 구간이 붙어 있는 경우가 있습니다. mp3 로 나누면 그 구간이 다른 곡보다 훨씬 용량이 큰 파일 하나로 나옵니다. 그 파일을 찾으세요.
    - 판정 기준: 재생 길이나 용량이 나머지 파일 중앙값의 5배 이상이거나 재생 길이가 1시간 이상인 파일. 같은 곡명이 앞쪽 곡에서 다시 나오는 파일이 있으면 함께 근거로 삼으세요.
    - 후보가 없으면 아무것도 삭제하지 말고 표만 보여 주고 3단계로 넘어가세요.
    - 후보가 애매하면(기준에 걸쳤지만 앨범의 마지막 정상 곡일 수도 있는 경우) 삭제하지 말고 근거를 보여 주며 저에게 물어보세요.

    [3단계 삭제]
    - 기준에 분명히 걸린 파일만 삭제하세요. 삭제 전에 지울 파일의 이름, 용량, 재생 길이와 지우는 이유를 먼저 알리세요.

    [4단계 번호 다시 매기기]
    - 남은 파일을 지금의 파일명 순서 그대로 01부터 빠짐없이 순서대로 다시 번호를 매기세요. 파일명 형식은 '번호 - 곡명.mp3' 이고 번호는 두 자리(남은 곡이 100개 이상이면 세 자리)로 0을 채우세요. 곡명 글자는 바꾸지 마세요. 파일명 앞의 기존 번호만 새 번호로 바꿉니다.
    - 파일명이 서로 겹쳐 덮어쓰지 않도록 임시 이름을 거쳐서 바꾸세요.
    - 각 파일의 트랙 번호 태그(ID3 TRCK)도 새 번호와 같게 '번호/전체곡수' 형식으로 다시 쓰세요. 제목 앨범 가수 커버 같은 다른 태그는 그대로 두세요. 이미 번호가 모두 맞으면 바꾸지 마세요.

    [5단계 확인과 보고]
    - 최종 목록을 다시 읽어 파일명 번호가 01부터 끊김 없이 이어지는지, 트랙 번호 태그와 파일명 번호가 같은지 확인하세요.
    - 마지막에 한국어로 짧게 보고하세요: 삭제한 파일(이름과 용량), 남은 곡 수, 번호를 바꾼 파일 수.

    """

    /// 프롬프트를 한 줄로 폄(Windows판과 같은 글을 넘김)
    static func flatPrompt() -> String {
        prompt.components(separatedBy: "\n").map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }.joined(separator: " ")
    }

    static func exePath(_ key: String) -> String? {
        guard let a = agents.first(where: { $0.key == key }) else { return nil }
        let home = FileManager.default.homeDirectoryForCurrentUser.path
        let nodes = (try? FileManager.default.contentsOfDirectory(atPath: home + "/.nvm/versions/node")) ?? []
        let dirs = McpSetup.searchDirs(home: home, path: ProcessInfo.processInfo.environment["PATH"] ?? "", nodeVersions: nodes)
        return McpSetup.find(a.exe, in: dirs, isExecutable: FileManager.default.isExecutableFile)
    }

    static func installed() -> [String] { agents.filter { exePath($0.key) != nil }.map(\.key) }

    static func nameOf(_ key: String) -> String { agents.first { $0.key == key }?.name ?? key }

    /// folder를 현재 폴더로 터미널 창을 새로 열어 에이전트에 프롬프트를 넘김. 못 열면 DownloadError
    static func launch(_ key: String, folder: String) throws {
        guard let a = agents.first(where: { $0.key == key }) else { throw DownloadError("알 수 없는 에이전트: " + key) }
        var isDir: ObjCBool = false
        guard FileManager.default.fileExists(atPath: folder, isDirectory: &isDir), isDir.boolValue else {
            throw DownloadError("폴더를 찾을 수 없음: " + folder)
        }
        guard let exe = exePath(key) else { throw DownloadError("\(a.name)가 설치돼 있지 않음 (\(a.exe) 명령을 찾지 못함)") }
        // 앱을 꺼도 에이전트가 계속 쓰므로 앱의 임시 폴더 밖에 둠
        let work = try Engine.newWork("soriamp_agent_", in: FileManager.default.temporaryDirectory)
        let promptFile = (work as NSString).appendingPathComponent("prompt.txt")
        try flatPrompt().write(toFile: promptFile, atomically: true, encoding: .utf8)
        let script = (work as NSString).appendingPathComponent("run.command")
        let exeDir = (exe as NSString).deletingLastPathComponent
        let lines = [
            "#!/bin/zsh -l",
            // npm으로 깐 에이전트는 node가 PATH에 있어야 돎
            "export PATH=" + McpSetup.shellQuote(exeDir) + ":/opt/homebrew/bin:/usr/local/bin:\"$PATH\"",
            "printf '\\033]0;%s\\007' " + McpSetup.shellQuote("SoriAmp 앨범 정리 - " + a.name),
            "cd " + McpSetup.shellQuote(folder) + " || exit 1",
            "p=\"$(cat " + McpSetup.shellQuote(promptFile) + ")\"",
            ([McpSetup.shellQuote(exe)] + a.pre.map(McpSetup.shellQuote) + ["\"$p\""]).joined(separator: " "),
        ]
        try (lines.joined(separator: "\n") + "\n").write(toFile: script, atomically: true, encoding: .utf8)
        try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: script)
        let r = Tools.run("/usr/bin/open", ["-a", "Terminal", script], timeout: 15)
        if r.status != 0 { throw DownloadError("터미널을 열지 못함: " + r.stderr.trimmingCharacters(in: .whitespacesAndNewlines)) }
    }

    /// 정리할 mp3 앨범 폴더: 앨범으로 묶었거나, 챕터별로 나눈 mp3가 한 폴더에 든 경우만(여러 폴더면 없음)
    static func folderFor(_ items: [DownloadItem], _ result: JobResult, outdir: String) -> String? {
        func std(_ p: String) -> String { (p as NSString).standardizingPath }
        var folder = result.album
        if folder == nil {
            let split = items.contains { $0.fmt == "mp3" && $0.chapterMode == 2 }
            let dirs = Array(Set(result.saved.filter { $0.lowercased().hasSuffix(".mp3") }.map { std(($0 as NSString).deletingLastPathComponent) }))
            if split && dirs.count == 1 && dirs[0] != std(outdir) { folder = dirs[0] }
        }
        guard let f = folder else { return nil }
        let mp3s = ((try? FileManager.default.contentsOfDirectory(atPath: f)) ?? []).filter { $0.lowercased().hasSuffix(".mp3") }
        return mp3s.count >= 2 ? f : nil
    }
}
