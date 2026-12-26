import AppKit
import SwiftUI
import UniformTypeIdentifiers
import SoriAmpCore

/// 유튜브 받기 창. 영상·재생목록을 mp3·mp4로 받고 챕터 분할·병합·앨범 묶기·태그까지 함
/// 모양(색·둥근 단추·글꼴·밝은/어두운 테마)은 TubeKit.swift의 부품으로 그림
final class DownloadWindow: PanelController {
    static func show() { _ = open() }

    /// 주소를 넣은 채로 엶(재생목록의 유튜브 곡 → 받기). 고른 곡만 받게 주소에 붙은 재생목록은 뗌
    static func show(with urls: [String]) {
        let songs = urls.map { DownloadText.videoAndList($0).video == nil ? $0 : DownloadText.onlyVideo($0) }
        open().model.addUrls(songs.joined(separator: "\n"))
    }

    private static func open() -> DownloadWindow {
        present("download") { DownloadWindow() }
    }

    let model = DownloadModel()
    private var observers: [NSObjectProtocol] = []
    private var timer: Timer?

    init() {
        let area = NSScreen.main?.visibleFrame.size ?? NSSize(width: 1440, height: 900)
        let w = Self.makeWindow("유튜브 받기", size: NSSize(width: min(1240, area.width - 40), height: min(800, area.height - 60)))
        w.styleMask.insert(.miniaturizable)
        super.init(window: w)
        key = "download"
        model.window = w
        model.applyTheme()
        let host = NSHostingController(rootView: DownloadRoot(model: model)
            .frame(minWidth: min(980, area.width - 40), minHeight: min(640, area.height - 60)))
        host.sizingOptions = [.minSize]  // 창에 정한 최소 크기는 지워지므로 내용의 최소 크기를 따르게 함
        w.contentViewController = host
        w.setContentSize(NSSize(width: min(1240, area.width - 40), height: min(800, area.height - 60)))

        let nc = NotificationCenter.default
        observers.append(nc.addObserver(forName: Downloads.changed, object: nil, queue: .main) { [weak self] _ in
            self?.model.onChanged()
        })
        observers.append(nc.addObserver(forName: Downloads.finished, object: nil, queue: .main) { [weak self] _ in
            self?.model.onFinished()
        })
        timer = Timer.scheduledTimer(withTimeInterval: 0.4, repeats: true) { [weak self] _ in self?.model.tick() }
        model.start()
    }

    required init?(coder: NSCoder) { fatalError() }

    override func windowWillClose(_ notification: Notification) {
        timer?.invalidate()
        timer = nil
        observers.forEach { NotificationCenter.default.removeObserver($0) }
        observers = []
        super.windowWillClose(notification)
    }
}

/// 창의 화면 상태. 목록·설정 자체는 Downloads.shared에 있고 여기서는 고른 항목·알림 띠·탭 같은 화면 상태만 둠
final class DownloadModel: ObservableObject {
    static let saveKeys = ["each", "merge", "album"]
    static let cookieBrowsers: [(text: String, key: String)] = [
        ("사용 안 함 (권장)", ""), ("Chrome", "chrome"), ("Safari", "safari"), ("Edge", "edge"),
        ("Firefox", "firefox"), ("Brave", "brave"), ("Whale", "whale"),
    ]

    let d = Downloads.shared
    weak var window: NSWindow?

    /// 목록·진행 상태가 바뀌면 올려 화면을 다시 그리게 함
    @Published var rev = 0
    @Published var selection = Set<Int>()
    @Published var tab = 0
    @Published var url = ""
    @Published var depBanner: BannerData?
    @Published var infoBanner: BannerData?
    @Published var resultBanner: BannerData?
    @Published var depText = "도구 점검 중…"
    @Published var depTone = "sub"
    @Published var ytText = "yt-dlp ?"
    @Published var logText = ""
    @Published var albumPositions: [String] = []
    @Published var albumInfo = ""
    @Published var showPrompt = false
    @Published var finalProgress = 0.0
    private var anchor: Int?
    private var shownNotices: [String] = []
    /// 위쪽 알림으로 알린 라이브 항목
    private var shownLive: Set<Int> = []

    var selected: [DownloadItem] { d.items.filter { selection.contains($0.id) } }

    func touch() { rev &+= 1 }

    func start() {
        refreshAlbumPositions()
        checkTools()
        if d.lastResult != nil { showResult() }
        let clip = NSPasteboard.general.string(forType: .string)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        let hasYouTube = DownloadText.extractUrls(clip).contains { URL(string: $0).map(YouTube.isYouTubeURL) ?? false }
        if hasYouTube && d.items.isEmpty { url = clip }
    }

    // MARK: 테마

    func applyTheme() {
        switch Palette.mode {
        case "light": window?.appearance = NSAppearance(named: .aqua)
        case "dark": window?.appearance = NSAppearance(named: .darkAqua)
        default: window?.appearance = nil
        }
    }

    func setTheme(_ mode: String) {
        Palette.mode = mode
        applyTheme()
        touch()
    }

    // MARK: 알림·갱신

    func onChanged() {
        let ids = Set(d.items.map(\.id))
        if !selection.isSubset(of: ids) { selection = selection.intersection(ids) }
        if d.notices != shownNotices {
            shownNotices = d.notices
            if !shownNotices.isEmpty {
                infoBanner = BannerData(tone: "info", title: "재생목록 주소를 처리했습니다", text: shownNotices.joined(separator: "\n"))
            }
        }
        // 목록의 칸에서는 글이 잘리므로 위에도 알림
        let live = Set(d.items.filter { $0.state == .blocked && $0.error == YouTube.liveNotice }.map(\.id))
        if !live.isSubset(of: shownLive) {
            infoBanner = BannerData(tone: "warn", title: "받을 수 없는 주소가 있습니다", text: YouTube.liveNotice)
        }
        shownLive = live
        touch()
    }

    func tick() {
        if d.running || d.items.contains(where: { $0.state == .loading }) { touch() }
    }

    func onFinished() {
        refreshAlbumPositions()
        showResult()
        refreshLog()
        if let w = window, !w.isKeyWindow || w.isMiniaturized || !NSApp.isActive {
            NSApp.requestUserAttention(.informationalRequest)
        }
    }

    func refreshLog() { logText = d.recentLog(300).joined(separator: "\n") }

    // MARK: 도구

    func checkTools() {
        let missing = Downloads.missingTools()
        depText = missing.isEmpty ? "필수 도구 준비됨" : "필수 도구 \(missing.count)개 없음"
        depTone = missing.isEmpty ? "ok" : "err"
        let v = ToolUpdater.installedVersion(.ytdlp) ?? ""
        ytText = "yt-dlp " + (v.isEmpty ? (Tools.path("yt-dlp") != nil ? "설치됨" : "없음") : v)
        if missing.isEmpty {
            depBanner = nil
        } else {
            depBanner = BannerData(tone: "err", title: "받기에 필요한 도구가 없습니다", text: missing.joined(separator: "\n"),
                                   actions: [BannerAction(title: "yt-dlp 받기", kind: .primary) { [weak self] in self?.updateTools() }])
        }
    }

    func updateTools() {
        infoBanner = BannerData(tone: "info", title: "yt-dlp 최신 버전을 확인하는 중입니다…")
        ToolUpdater.check { [weak self] r in
            guard let self else { return }
            if !r.failures.isEmpty {
                self.infoBanner = BannerData(tone: "err", title: "도구를 업데이트하지 못했습니다", text: r.failures.joined(separator: "\n"))
            } else if !r.updated.isEmpty {
                self.infoBanner = BannerData(tone: "ok", title: "도구를 업데이트했습니다", text: r.updated.joined(separator: " · "))
            } else {
                self.infoBanner = BannerData(tone: "ok", title: "yt-dlp가 이미 최신 버전입니다")
            }
            self.checkTools()
        }
    }

    func toolsMenu() -> [NSMenuItem] {
        let mode = Palette.mode
        return [
            ActionItem("필수 도구 다시 점검") { [weak self] in self?.checkTools() },
            ActionItem("yt-dlp 최신 버전 확인·업데이트") { [weak self] in self?.updateTools() },
            .separator(),
            ActionItem("테마: 시스템 설정 따름", checked: mode == "system") { [weak self] in self?.setTheme("system") },
            ActionItem("테마: 밝게", checked: mode == "light") { [weak self] in self?.setTheme("light") },
            ActionItem("테마: 어둡게", checked: mode == "dark") { [weak self] in self?.setTheme("dark") },
            .separator(),
            ActionItem("에이전트 정리 프롬프트 보기") { [weak self] in self?.showPrompt = true },
            ActionItem("저장 폴더 열기") { [weak self] in Self.open(self?.d.options.outDir) },
        ]
    }

    // MARK: 목록

    func addFromField() {
        if addUrls(url) { url = "" }
    }

    @discardableResult
    func addUrls(_ text: String) -> Bool {
        let urls = DownloadText.extractUrls(text)
        if urls.isEmpty {
            if !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                alert("주소를 찾지 못했습니다.\n'https://www.youtube.com/…' 형식의 주소를 넣어 주세요")
            }
            return false
        }
        let added = d.addUrls(urls, fmt: d.newFormat) { [weak self] u in self?.askPlaylist(u) }
        if let first = added.first {
            selection = [first.id]
            anchor = first.id
        }
        return true
    }

    private func askPlaylist(_ u: String) -> String? {
        let a = NSAlert()
        a.messageText = "재생목록 안의 영상 주소입니다"
        a.informativeText = u
        a.addButton(withTitle: "재생목록 전체")
        a.addButton(withTitle: "이 영상만")
        a.addButton(withTitle: "넣지 않음")
        switch a.runModal() {
        case .alertFirstButtonReturn: return "list"
        case .alertSecondButtonReturn: return "video"
        default: return nil
        }
    }

    /// 행 누르기: ⌘는 하나씩 더하고 빼기, ⇧는 범위
    func click(_ it: DownloadItem) {
        let flags = NSEvent.modifierFlags
        let ids = d.items.map(\.id)
        if flags.contains(.command) {
            if selection.contains(it.id) { selection.remove(it.id) } else { selection.insert(it.id) }
            anchor = it.id
        } else if flags.contains(.shift), let a = anchor, let i0 = ids.firstIndex(of: a), let i1 = ids.firstIndex(of: it.id) {
            selection = Set(ids[min(i0, i1)...max(i0, i1)])
        } else {
            selection = [it.id]
            anchor = it.id
        }
    }

    func toggleCheck(_ it: DownloadItem) {
        guard it.state != .blocked else { return }
        it.checked.toggle()
        touch()
    }

    func toggleAll() {
        let list = d.items.filter { $0.state != .blocked }
        let all = list.allSatisfy(\.checked)
        list.forEach { $0.checked = !all }
        touch()
    }

    func removeSelected() { d.remove(selected) }

    func paste() {
        if let s = NSPasteboard.general.string(forType: .string) { addUrls(s) }
    }

    func rowMenu(_ list: [DownloadItem]) -> [NSMenuItem] {
        guard let one = list.first else { return [] }
        var items: [NSMenuItem] = [
            ActionItem("브라우저에서 열기") { Self.open(one.url) },
            ActionItem("주소 복사") {
                NSPasteboard.general.clearContents()
                NSPasteboard.general.setString(list.map(\.url).joined(separator: "\n"), forType: .string)
            },
        ]
        if let first = one.saved.first {
            items.append(ActionItem("저장한 위치 열기") { NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: first)]) })
            items.append(ActionItem("받은 파일 재생") {
                let files = list.flatMap(\.saved).filter { FileManager.default.fileExists(atPath: $0) }
                PlayerController.shared.add(files.map { URL(fileURLWithPath: $0) }, replace: true)
            })
        }
        let retry = list.filter { $0.state == .blocked || $0.state == .failed }
        let again = ActionItem("정보 다시 가져오기") { [weak self] in retry.forEach { self?.d.refetch($0) } }
        again.isEnabled = !retry.isEmpty
        items.append(again)
        items.append(.separator())
        items.append(ActionItem("목록에서 빼기") { [weak self] in self?.d.remove(list) })
        return items
    }

    // MARK: 항목 설정

    func apply(single: Bool = false, _ change: (DownloadItem) -> Void) {
        let sel = selected.filter(\.editable)
        if single && sel.count != 1 { return }
        sel.forEach(change)
        touch()
    }

    // MARK: 저장 설정

    func setSave(_ k: Int) {
        guard !d.running else { return }
        d.options.save = Self.saveKeys[k]
        d.saveOptions()
        touch()
    }

    func pickOut() {
        guard let dir = pickFolder("받은 파일을 저장할 폴더", start: d.options.outDir) else { return }
        d.options.outDir = dir
        d.saveOptions()
        touch()
    }

    func pickAlbum() {
        var isDir: ObjCBool = false
        let exists = FileManager.default.fileExists(atPath: d.options.albumDir, isDirectory: &isDir) && isDir.boolValue
        guard let dir = pickFolder("곡을 넣을 기존 앨범 폴더", start: exists ? d.options.albumDir : d.options.outDir) else { return }
        d.options.albumDir = dir
        fillAlbumPositions(dir)
        touch()
    }

    private func pickFolder(_ message: String, start: String) -> String? {
        let p = NSOpenPanel()
        p.canChooseDirectories = true
        p.canChooseFiles = false
        p.canCreateDirectories = true
        p.allowsMultipleSelection = false
        p.message = message
        p.directoryURL = URL(fileURLWithPath: start)
        guard p.runModal() == .OK, let u = p.url else { return nil }
        return u.path
    }

    private func refreshAlbumPositions() {
        let o = d.options
        if o.albumExisting && FileManager.default.fileExists(atPath: o.albumDir) { fillAlbumPositions(o.albumDir) }
    }

    func fillAlbumPositions(_ folder: String) {
        let info = AlbumBuilder.scan(folder)
        albumPositions = ["맨 뒤 (권장)", "맨 앞"] + info.tracks.enumerated().map { "\($0.offset + 1)번 곡 뒤 · \($0.element)" }
        if let p = d.options.albumPos, p + 1 >= albumPositions.count { d.options.albumPos = nil }
        albumInfo = "앨범 '\(info.name)' · \(info.tracks.count)곡. 넣은 뒤 모든 곡의 번호와 트랙 태그를 다시 매깁니다"
    }

    var spaceText: String {
        guard let free = Downloads.freeSpace(d.options.outDir) else { return "" }
        return "남은 공간 \(Downloads.size(free))"
    }

    // MARK: 받기

    func startDownload() {
        let targets = d.targets()
        if targets.isEmpty { return }
        let loading = d.items.filter { $0.checked && $0.state == .loading }.count
        if loading > 0 && !confirm("정보를 가져오는 중인 \(loading)개는 빼고 시작할까요?") { return }
        if let warn = d.spaceWarning(targets), !confirm(warn + "\n그래도 시작할까요?", warning: true) { return }
        let errs = d.start(targets)
        if !errs.isEmpty {
            alert("받기 전에 고칠 것이 있습니다.\n\n• " + errs.joined(separator: "\n• "), warning: true)
            return
        }
        resultBanner = nil
        finalProgress = 0
        touch()
    }

    var overall: Double {
        if let run = d.current { return run.overall / 100 }
        return finalProgress
    }

    var statusText: String {
        if let run = d.current {
            if run.ctx.isCancelled { return "멈추는 중…" }
            let items = run.items
            let count = { (s: ItemState) in items.filter { $0.state == s }.count }
            let el = Int(Date().timeIntervalSince(run.started))
            var s = String(format: "%.0f%%", run.overall)
                + "  ·  완료 \(count(.done)) · 진행 \(count(.running)) · 대기 \(count(.queued)) · 실패 \(count(.failed))"
            if run.options.save == "merge" && !run.mergeLabel.isEmpty { s += "  ·  " + run.mergeLabel }
            return s + String(format: "  ·  %ld분 %02ld초", el / 60, el % 60)
        }
        if d.items.isEmpty { return "목록에 주소를 넣으면 받을 수 있습니다" }
        let total = d.items.reduce(0.0) { $0 + ($1.info?.duration ?? 0) }
        return "\(d.items.count)개 항목 · 전체 길이 \(total > 0 ? DownloadText.formatTime(total) : "-") · 저장: \(d.options.outDir)"
    }

    func showResult() {
        guard let r = d.lastResult else { return }
        let fails = d.lastItems.filter { $0.state == .failed }
        var acts = [BannerAction(title: "폴더 열기", kind: .primary) { [weak self] in Self.open(self?.d.lastFolder) }]
        if d.cleanupFolder != nil {
            acts.append(BannerAction(title: "에이전트로 정리", kind: .normal) { [weak self] in
                guard let self, let f = self.d.cleanupFolder else { return }
                if let err = self.d.runCleanup(f) { self.alert(err, title: "에이전트 정리") }
            })
        }
        let took = Downloads.took(d.lastElapsed)
        let saved = r.saved.count
        let folder = d.lastFolder ?? ""
        let kept = r.kept > 0 ? "같은 곡이 이미 있어 그대로 둔 곡 \(r.kept)개 · " : ""
        if r.cancelled {
            resultBanner = BannerData(tone: "warn", title: "중지했습니다 · 파일 \(saved)개 저장", text: "걸린 시간 \(took) · \(folder)", actions: acts)
        } else if !fails.isEmpty {
            var detail = fails.prefix(5).map { "• \(Self.cut($0.name, 60)) — \($0.error)" }.joined(separator: "\n")
            if let h = fails.first(where: { !$0.hint.isEmpty }) { detail += "\n" + h.hint }
            detail += "\n실패한 항목은 체크된 채로 남겨 두었습니다. '받기 시작'을 누르면 다시 받습니다."
            resultBanner = BannerData(tone: "err", title: "파일 \(saved)개 저장 · 실패 \(fails.count)개", text: detail, actions: acts)
        } else {
            resultBanner = BannerData(tone: "ok", title: "다 받았습니다 · 파일 \(saved)개", text: "\(kept)걸린 시간 \(took) · \(folder)", actions: acts)
        }
        if !r.cancelled && fails.isEmpty { finalProgress = 1 }
        touch()
    }

    // MARK: 도우미

    static func cut(_ s: String, _ n: Int) -> String { s.count > n ? String(s.prefix(n)) + "…" : s }

    /// 주소는 브라우저로, 경로는 Finder로 엶
    static func open(_ target: String?) {
        guard let t = target, !t.isEmpty else { return }
        if t.contains("://") {
            if let u = URL(string: t) { NSWorkspace.shared.open(u) }
        } else {
            NSWorkspace.shared.open(URL(fileURLWithPath: t))
        }
    }

    func alert(_ text: String, title: String = "유튜브 받기", warning: Bool = false) {
        let a = NSAlert()
        a.messageText = title
        a.informativeText = text
        a.alertStyle = warning ? .warning : .informational
        a.runModal()
    }

    func confirm(_ text: String, warning: Bool = false) -> Bool {
        let a = NSAlert()
        a.messageText = "유튜브 받기"
        a.informativeText = text
        a.alertStyle = warning ? .warning : .informational
        a.addButton(withTitle: "예")
        a.addButton(withTitle: "아니요")
        return a.runModal() == .alertFirstButtonReturn
    }
}

// MARK: - 화면

/// 창의 모양(밝게·어둡게)에 맞는 색을 고름
struct DownloadRoot: View {
    @ObservedObject var model: DownloadModel
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        DownloadView(model: model)
            .environment(\.tube, scheme == .dark ? .darkTheme : .light)
    }
}

struct DownloadView: View {
    @ObservedObject var model: DownloadModel
    @ViewState private var toolsAnchor = MenuAnchor.Holder()
    @Environment(\.tube) private var P
    private var d: Downloads { model.d }

    var body: some View {
        let _ = model.rev
        VStack(spacing: 12) {
            header
            if let b = model.depBanner { TubeBanner(data: b) { model.depBanner = nil } }
            if let b = model.infoBanner { TubeBanner(data: b) { model.infoBanner = nil } }
            if let b = model.resultBanner { TubeBanner(data: b) { model.resultBanner = nil } }
            urlCard
            GeometryReader { g in
                let sideW = max(400, (g.size.width - 12) * 0.37)
                let listW = max(200, g.size.width - 12 - sideW)
                HStack(spacing: 12) {
                    listCard(listW).frame(width: listW)
                    sideCard.frame(width: sideW)
                }
            }
            .frame(minHeight: 200)
            bottomCard
        }
        .padding(.horizontal, 18)
        .padding(.top, 14)
        .padding(.bottom, 16)
        .font(TK.body)
        .foregroundStyle(P.text)
        .tint(P.accent)
        .background(P.bg)
        .onDrop(of: [.url, .plainText], isTargeted: nil) { providers in
            drop(providers)
            return true
        }
        .sheet(isPresented: $model.showPrompt) {
            PromptSheet(palette: P) { model.showPrompt = false }
        }
    }

    private func drop(_ providers: [NSItemProvider]) {
        for p in providers {
            if p.canLoadObject(ofClass: URL.self) {
                _ = p.loadObject(ofClass: URL.self) { u, _ in
                    guard let s = u?.absoluteString else { return }
                    DispatchQueue.main.async { Menus.afterMainQueue { model.addUrls(s) } }
                }
            } else if p.canLoadObject(ofClass: String.self) {
                _ = p.loadObject(ofClass: String.self) { s, _ in
                    guard let s else { return }
                    DispatchQueue.main.async { Menus.afterMainQueue { model.addUrls(s) } }
                }
            }
        }
    }

    // MARK: 머리줄

    private var header: some View {
        HStack(spacing: 10) {
            AppMark()
            VStack(alignment: .leading, spacing: 0) {
                Text("유튜브 받기").font(TK.font(19, true)).foregroundStyle(P.text)
                Text("유튜브 영상·재생목록을 mp3 320kbps 음원이나 mp4 영상으로 받습니다").font(TK.body).foregroundStyle(P.sub)
            }
            Spacer(minLength: 10)
            Chip(text: model.depText, tone: model.depTone)
                .onTapGesture { model.checkTools() }
            Chip(text: model.ytText)
            TubeButton("도구 ▾", .ghost) { TK.popUp(model.toolsMenu(), under: toolsAnchor) }
                .background(MenuAnchor(holder: toolsAnchor))
        }
    }

    // MARK: 주소 칸

    private var urlCard: some View {
        Card {
            HStack(spacing: 10) {
                TubeField(placeholder: "유튜브 주소를 붙여 넣으세요. 여러 개를 한 번에 넣거나 이 창으로 끌어다 놓아도 됩니다",
                          text: $model.url, big: true, onSubmit: model.addFromField)
                Segmented(options: ["mp3", "mp4"], selected: d.newFormat == "mp4" ? 1 : 0, segmentWidth: 52) { i in
                    d.newFormat = i == 1 ? "mp4" : "mp3"
                    model.touch()
                }
                .fixedSize()
                TubeButton("목록에 추가", .primary, action: model.addFromField)
            }
        }
    }

    // MARK: 목록

    private var countText: String {
        var parts = ["모두 \(d.items.count)개"]
        let sel = model.selected.count
        if sel > 0 { parts.append("고름 \(sel)개") }
        let loading = d.items.filter { $0.state == .loading }.count
        if loading > 0 { parts.append("정보 가져오는 중 \(loading)개") }
        return parts.joined(separator: " · ")
    }

    private func listCard(_ width: CGFloat) -> some View {
        Card(padding: EdgeInsets(top: 8, leading: 6, bottom: 6, trailing: 6)) {
            VStack(spacing: 0) {
                HStack(spacing: 4) {
                    Text(countText).font(TK.body).foregroundStyle(P.sub).lineLimit(1)
                    Spacer(minLength: 4)
                    TubeButton("모두 체크", .ghost, action: model.toggleAll).disabled(d.items.isEmpty)
                    TubeButton("완료 항목 비우기", .ghost) { d.clearDone() }.disabled(!d.items.contains { $0.state == .done })
                    TubeButton("고른 항목 빼기", .ghost, action: model.removeSelected).disabled(model.selection.isEmpty)
                }
                .padding(.leading, 10)
                .padding(.trailing, 4)
                .padding(.bottom, 4)
                .frame(height: 38)
                ItemTable(model: model, col: Col(listWidth: width))
            }
            .frame(maxHeight: .infinity)
        }
    }

    // MARK: 오른쪽 탭

    private var sideCard: some View {
        Card(padding: EdgeInsets(top: 6, leading: 12, bottom: 10, trailing: 8)) {
            VStack(spacing: 0) {
                TubeTabs(titles: ["항목 설정", "저장", "기록"], selected: $model.tab)
                Rectangle().fill(P.border).frame(height: 1)
                Group {
                    switch model.tab {
                    case 0: ItemTab(model: model)
                    case 1: SaveTab(model: model)
                    default: LogTab(model: model)
                    }
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }
        .onChange(of: model.tab) { _, t in if t == 2 { model.refreshLog() } }
    }

    // MARK: 아래

    private var bottomCard: some View {
        let n = d.targets().count
        let running = d.running
        return Card(padding: EdgeInsets(top: 12, leading: 16, bottom: 12, trailing: 14)) {
            HStack(spacing: 14) {
                VStack(alignment: .leading, spacing: 6) {
                    Text(model.statusText).font(TK.body).foregroundStyle(P.sub).lineLimit(1).truncationMode(.middle)
                    TubeProgress(value: model.overall)
                }
                TubeButton("저장 폴더 열기", .ghost) { DownloadModel.open(d.lastFolder ?? d.options.outDir) }
                if running {
                    TubeButton("중지", .danger) { d.stop() }.disabled(d.current?.ctx.isCancelled ?? true)
                }
                TubeButton(running ? "받는 중…" : n > 0 ? "받기 시작 (\(n))" : "받기 시작", .primary, minWidth: 150,
                           action: model.startDownload)
                    .disabled(running || n == 0)
            }
        }
    }
}

// MARK: - 받기 목록 표

private struct Col {
    let check: CGFloat = 36
    let length: CGFloat = 70
    let format: CGFloat = 58
    var chapters: CGFloat = 104
    var status: CGFloat = 220

    /// 좁으면 제목 칸을 220만큼 남기고 상태 칸을 먼저 줄임. 그래도 모자라면 챕터 칸을 뺌(고르면 오른쪽에 나옴)
    init(listWidth: CGFloat) {
        let rest = listWidth - 230 - check - length - format
        if rest < chapters + 130 { chapters = 0 }
        status = max(130, min(status, rest - chapters))
    }
}

private struct ItemTable: View {
    @ObservedObject var model: DownloadModel
    let col: Col
    @Environment(\.tube) private var P

    var body: some View {
        let _ = model.rev
        let items = model.d.items
        Group {
            if items.isEmpty {
                empty
            } else {
                VStack(spacing: 0) {
                    head
                    ScrollView {
                        LazyVStack(spacing: 0) {
                            ForEach(items, id: \.id) { it in row(it) }
                        }
                    }
                }
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(P.surface)
        .focusable()
        .focusEffectDisabled()
        .onDeleteCommand(perform: model.removeSelected)
        .onPasteCommand(of: [.plainText, .url]) { _ in model.paste() }
    }

    private var empty: some View {
        VStack(spacing: 0) {
            Text("⇣").font(.system(size: 44)).foregroundStyle(P.faint)
            Text("받을 영상이 아직 없습니다").font(TK.font(15, true)).foregroundStyle(P.text)
            Text("위 칸에 주소를 붙여 넣거나, 브라우저 주소를 이 창으로 끌어다 놓으세요.\n재생목록 주소를 넣으면 안의 영상이 모두 들어옵니다.")
                .font(TK.body)
                .foregroundStyle(P.sub)
                .multilineTextAlignment(.center)
                .padding(.top, 8)
                .padding(.horizontal, 20)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .contentShape(Rectangle())
    }

    private var head: some View {
        HStack(spacing: 0) {
            Color.clear.frame(width: col.check)
            headText("제목").padding(.leading, 8).frame(maxWidth: .infinity, alignment: .leading)
            headText("길이").padding(.leading, 6).frame(width: col.length, alignment: .leading)
            headText("형식").padding(.leading, 6).frame(width: col.format, alignment: .leading)
            if col.chapters > 0 { headText("챕터").padding(.leading, 6).frame(width: col.chapters, alignment: .leading) }
            headText("상태").padding(.leading, 6).frame(width: col.status, alignment: .leading)
        }
        .frame(height: 36)
        .overlay(alignment: .bottom) { Rectangle().fill(P.border).frame(height: 1) }
    }

    private func headText(_ s: String) -> some View {
        Text(s).font(TK.font(12, true)).foregroundStyle(P.sub).lineLimit(1)
    }

    static func chapterCount(_ it: DownloadItem) -> Int {
        it.chapterText.components(separatedBy: "\n").filter { !$0.trimmingCharacters(in: .whitespaces).isEmpty }.count
    }

    /// 제목 아래 줄에 덧붙이는 알림과 그 색
    private static func note(_ it: DownloadItem) -> (String, String) {
        if (it.state == .blocked || it.state == .failed) && !it.error.isEmpty { return (it.error, "err") }
        var notes: [String] = []
        var tone = "sub"
        let custom = it.customTitle.trimmingCharacters(in: .whitespaces)
        if !custom.isEmpty { notes.append("저장 이름: " + custom) }
        let dur = it.info?.duration ?? 0
        if dur > 3 * 3600 && chapterCount(it) == 0 {
            notes.append("\(Int(dur / 3600))시간 넘는 영상 · 챕터 없음")
            tone = "warn"
        }
        return (notes.joined(separator: " · "), tone)
    }

    private func row(_ it: DownloadItem) -> some View {
        let blocked = it.state == .blocked
        let state = it.state
        let label = it.label
        let pct = it.pct
        let custom = it.customTitle.trimmingCharacters(in: .whitespaces)
        let (note, tone) = Self.note(it)
        let uploader = DownloadText.channelName(it.info?.uploader)
        let dur = it.info?.duration ?? 0
        let n = Self.chapterCount(it)
        let mode = ["안 씀", "표시", "분할"][max(0, min(2, it.chapterMode))]
        let shown = !label.isEmpty ? label : state == .ready ? "대기" : state == .loading ? "정보 가져오는 중…" : Downloads.stateName(state)
        let selected = model.selection.contains(it.id)
        return HStack(spacing: 0) {
            CheckMark(on: it.checked && !blocked, enabled: !blocked)
                .padding(.leading, 4)
                .frame(width: col.check, height: 54)
                .contentShape(Rectangle())
                .onTapGesture { model.toggleCheck(it) }
            VStack(alignment: .leading, spacing: 3) {
                Text(custom.isEmpty ? it.title : custom)
                    .font(TK.font(13, true))
                    .foregroundStyle(blocked ? P.faint : P.text)
                    .lineLimit(1)
                HStack(spacing: 0) {
                    if !uploader.isEmpty { Text(uploader).foregroundStyle(P.sub).lineLimit(1) }
                    if !note.isEmpty {
                        Text((uploader.isEmpty ? "" : "  · ") + note).foregroundStyle(P.tone(tone)).lineLimit(1)
                    }
                }
                .font(TK.font(11))
            }
            .padding(.horizontal, 8)
            .frame(maxWidth: .infinity, alignment: .leading)
            cell(dur > 0 ? DownloadText.formatTime(dur) : "-", col.length)
            cell(state == .loading ? "" : it.fmt, col.format)
            if col.chapters > 0 { cell(state == .loading || blocked ? "" : n > 0 ? "\(n)개 · \(mode)" : "없음", col.chapters) }
            statusCell(state, shown, pct)
                .padding(.leading, 8)
                .padding(.trailing, 12)
                .frame(width: col.status, alignment: .leading)
        }
        .frame(height: 54)
        .background(selected ? P.sel : Color.clear)
        .overlay(alignment: .bottom) { Rectangle().fill(P.border).frame(height: 1) }
        .contentShape(Rectangle())
        .onTapGesture { model.click(it) }
        .help(it.title + "\n" + it.url + (it.hint.isEmpty ? "" : "\n\n" + it.hint))
        .contextMenu {
            let list = selected ? model.selected : [it]
            ForEach(Array(model.rowMenu(list).enumerated()), id: \.offset) { _, item in
                if item.isSeparatorItem {
                    Divider()
                } else {
                    Button(item.title) { (item as? ActionItem)?.perform() }.disabled(!item.isEnabled)
                }
            }
        }
    }

    private func cell(_ text: String, _ width: CGFloat) -> some View {
        Text(text)
            .font(TK.body)
            .foregroundStyle(P.text)
            .lineLimit(1)
            .padding(.leading, 6)
            .padding(.trailing, 2)
            .frame(width: width, alignment: .leading)
    }

    @ViewBuilder
    private func statusCell(_ state: ItemState, _ label: String, _ pct: Double) -> some View {
        if state == .running {
            VStack(spacing: 6) {
                HStack(spacing: 4) {
                    Text(label).foregroundStyle(P.sub).lineLimit(1)
                    Spacer(minLength: 0)
                    Text(String(format: "%.0f%%", pct)).foregroundStyle(P.text).frame(width: 44, alignment: .trailing)
                }
                .font(TK.body)
                TubeProgress(value: min(pct, 100) / 100, height: 6)
            }
        } else {
            let (color, dot): (String, String) = {
                switch state {
                case .done: return ("ok", "●")
                case .failed, .blocked: return ("err", "●")
                case .stopped: return ("warn", "●")
                case .queued: return ("info", "○")
                case .loading: return ("sub", "◌")
                default: return ("sub", "○")
                }
            }()
            Text(dot + " " + label).font(TK.body).foregroundStyle(P.tone(color)).lineLimit(1)
        }
    }
}

extension ActionItem {
    /// SwiftUI 오른쪽 클릭 메뉴에서 같은 동작을 부름
    func perform() {
        if let a = action { NSApp.sendAction(a, to: target, from: self) }
    }
}

// MARK: - 항목 설정 탭

struct ItemTab: View {
    @ObservedObject var model: DownloadModel
    @Environment(\.tube) private var P

    var body: some View {
        let _ = model.rev
        let sel = model.selected
        if sel.isEmpty {
            VStack(spacing: 4) {
                Text("항목을 고르면 여기서 설정합니다").font(TK.font(15, true)).foregroundStyle(P.text)
                Text("형식·화질·저장 이름·챕터를 항목마다 바꿀 수 있습니다.\n여러 항목을 고르면 함께 바뀝니다.")
                    .font(TK.body)
                    .foregroundStyle(P.sub)
                    .multilineTextAlignment(.center)
            }
            .frame(maxWidth: 360)
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else {
            ScrollView {
                form(sel)
                    .padding(.leading, 4)
                    .padding(.top, 10)
                    .padding(.trailing, 8)
                    .padding(.bottom, 8)
            }
        }
    }

    private func form(_ sel: [DownloadItem]) -> some View {
        let it = sel[0]
        let many = sel.count > 1
        let editable = sel.allSatisfy(\.editable)
        let sameFmt = Set(sel.map(\.fmt)).count == 1
        let mp4 = sel.contains { $0.fmt == "mp4" }, mp3 = sel.contains { $0.fmt == "mp3" }
        let rec = DownloadText.defaultChapterMode(it.fmt, it.ytChapters)
        let modes = DownloadText.chapterModes.enumerated().map { $0.element + ($0.offset == rec && !many ? " (권장)" : "") }
        let sub = many ? "여기서 바꾼 설정이 고른 항목 모두에 들어갑니다"
            : [DownloadText.channelName(it.info?.uploader), (it.info?.duration ?? 0) > 0 ? DownloadText.formatTime(it.info?.duration ?? 0) : "", it.url]
                .filter { !$0.isEmpty }.joined(separator: "  ·  ")
        let why = [it.error, it.hint].filter { !$0.isEmpty }.joined(separator: ". ")
        let lock = sel.contains { $0.state == .loading } ? "정보를 가져오는 중이라 아직 바꿀 수 없습니다"
            : sel.contains { $0.state == .blocked } ? (why.isEmpty ? "받을 수 없는 항목입니다" : why)
            : sel.contains { $0.state == .queued || $0.state == .running } ? "받는 중인 항목은 바꿀 수 없습니다" : ""
        let preview = many ? nil : it.previewNames()

        return VStack(alignment: .leading, spacing: 12) {
            VStack(alignment: .leading, spacing: 4) {
                Text(many ? "\(sel.count)개 항목" : it.title).font(TK.font(15, true)).foregroundStyle(P.text)
                    .fixedSize(horizontal: false, vertical: true)
                Text(sub).font(TK.font(12)).foregroundStyle(P.faint).fixedSize(horizontal: false, vertical: true)
                if !lock.isEmpty {
                    Text(lock).font(TK.body).foregroundStyle(P.warn).fixedSize(horizontal: false, vertical: true)
                }
            }
            VStack(alignment: .leading, spacing: 10) {
                FormRow(label: "형식") {
                    Segmented(options: ["mp3 음원", "mp4 영상"], selected: sameFmt ? (it.fmt == "mp4" ? 1 : 0) : -1) { i in
                        model.apply { $0.setFormat(i == 1 ? "mp4" : "mp3") }
                    }
                    .disabled(!editable)
                }
                FormRow(label: "저장 이름") {
                    TubeField(placeholder: many ? "여러 항목은 각각 정함" : "비우면 영상 제목", text: Binding(
                        get: { many ? "" : it.customTitle },
                        set: { v in model.apply(single: true) { $0.customTitle = v } }
                    ), editable: editable && !many)
                }
                if mp4 {
                    FormRow(label: "화질") {
                        TubeDropdown(items: DownloadText.videoQualities.map { $0 == "최고" ? $0 + " (권장)" : $0 },
                                     selected: DownloadText.videoQualities.firstIndex(of: it.quality) ?? 0) { i in
                            model.apply { $0.quality = DownloadText.videoQualities[i] }
                        }
                        .disabled(!editable)
                    }
                    FormRow(label: "코덱") {
                        TubeDropdown(items: DownloadText.videoCodecs.enumerated().map { $0.offset == 0 ? $0.element + " (권장)" : $0.element },
                                     selected: it.codec) { i in model.apply { $0.codec = i } }
                            .disabled(!editable)
                    }
                }
                if mp3 {
                    FormRow(label: "커버") {
                        TubeCheck(title: "썸네일을 앨범 커버로 넣기 (권장)", on: it.cover) { v in model.apply { $0.cover = v } }
                            .disabled(!editable)
                    }
                }
                FormRow(label: "챕터") {
                    TubeDropdown(items: modes, selected: it.chapterMode) { i in model.apply { $0.chapterMode = i } }
                        .disabled(!editable)
                }
                if mp4 && sel.contains(where: { $0.chapterMode == 2 }) {
                    FormRow(label: "") {
                        TubeCheck(title: "정확하게 자르기 (다시 인코딩, 느림)", on: it.accurateSplit) { v in model.apply { $0.accurateSplit = v } }
                            .disabled(!editable)
                    }
                }
            }
            HStack {
                SectionTitle(text: "챕터 목록")
                Spacer()
                TubeButton("유튜브 챕터로 되돌리기", .ghost) {
                    model.apply(single: true) { $0.chapterText = $0.ytChapters }
                }
                .disabled(!editable || many || it.ytChapters.isEmpty)
            }
            TubeEditor(placeholder: many ? "여러 항목을 고르면 챕터 목록은 고칠 수 없습니다"
                                         : "00:00 가수 - 곡명\n03:45 가수 - 곡명\n…  (한 줄에 하나, 'MM:SS 제목' 또는 'H:MM:SS 제목')",
                       text: Binding(
                           get: { many ? "" : it.chapterText },
                           set: { v in model.apply(single: true) { $0.chapterText = v } }
                       ),
                       editable: editable && !many)
            if let p = preview {
                if !p.note.isEmpty {
                    let tone = p.error ? "err"
                        : it.chapterMode == 2 && p.note.contains("구분이 없어") ? "warn"
                        : it.chapterMode > 0 && !it.chapterText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? "ok" : "faint"
                    Text(p.note).font(TK.font(12)).foregroundStyle(P.tone(tone)).fixedSize(horizontal: false, vertical: true)
                }
                SectionTitle(text: "저장될 이름 미리보기")
                let shown = Array(p.names.prefix(12)) + (p.names.count > 12 ? ["… 외 \(p.names.count - 12)개"] : [])
                Text(shown.joined(separator: "\n")).font(TK.body).foregroundStyle(P.sub)
                    .fixedSize(horizontal: false, vertical: true)
                    .textSelection(.enabled)
            }
        }
    }
}

// MARK: - 저장 탭

struct SaveTab: View {
    @ObservedObject var model: DownloadModel
    @Environment(\.tube) private var P
    private var d: Downloads { model.d }

    private static let cards = [
        ("각각 저장 (권장)", "항목마다 파일을 따로 만듭니다. 챕터별 분할 항목은 폴더 하나에 번호순으로 둡니다."),
        ("하나로 병합", "모든 항목을 한 파일로 잇고, 각 항목(또는 그 챕터)을 챕터로 넣습니다. 형식이 모두 같아야 합니다."),
        ("한 앨범으로 묶기 (mp3)", "모든 곡을 한 폴더에 01번부터 번호를 매기고 앨범·트랙 태그를 맞춥니다."),
    ]

    var body: some View {
        let _ = model.rev
        let o = d.options
        let idle = !d.running
        let n = d.targets().count
        let ph = "비우면 첫 항목 제목" + (n > 1 ? " 외 \(n - 1)개" : "")
        let k = max(0, DownloadModel.saveKeys.firstIndex(of: o.save) ?? 0)
        let have = AgentCleanup.installed()
        let agentNames = AgentCleanup.agents.map { have.contains($0.key) ? $0.name : $0.name + " (설치 안 됨)" }

        ScrollView {
            VStack(alignment: .leading, spacing: 10) {
                SectionTitle(text: "저장 방식")
                ForEach(Self.cards.indices, id: \.self) { i in
                    RadioCard(title: Self.cards[i].0, desc: Self.cards[i].1, on: i == k) { model.setSave(i) }
                        .disabled(!idle)
                }
                if o.save == "merge" {
                    FormRow(label: "병합 파일 이름", labelWidth: 104) {
                        TubeField(placeholder: ph, text: Binding(get: { d.options.mergeName }, set: { d.options.mergeName = $0 }),
                                  editable: idle)
                    }
                }
                if o.save == "album" {
                    FormRow(label: "앨범 대상") {
                        Segmented(options: ["새 앨범 (권장)", "기존 앨범에 추가"], selected: o.albumExisting ? 1 : 0) { i in
                            d.options.albumExisting = i == 1
                            model.touch()
                        }
                        .disabled(!idle)
                    }
                    FormRow(label: "앨범 이름") {
                        TubeField(placeholder: o.albumExisting ? "비우면 기존 앨범 이름" : ph,
                                  text: Binding(get: { d.options.albumName }, set: { d.options.albumName = $0 }), editable: idle)
                    }
                    if o.albumExisting {
                        FormRow(label: "앨범 폴더") {
                            HStack(spacing: 8) {
                                TubeReadOnly(text: o.albumDir, placeholder: "기존 앨범 폴더를 고르세요")
                                TubeButton("찾아보기", action: model.pickAlbum).disabled(!idle)
                            }
                        }
                        FormRow(label: "넣을 위치") {
                            TubeDropdown(items: model.albumPositions.isEmpty ? ["맨 뒤 (권장)"] : model.albumPositions,
                                         selected: o.albumPos.map { $0 + 1 } ?? 0) { i in
                                d.options.albumPos = i <= 0 ? nil : i - 1
                                model.touch()
                            }
                            .disabled(!idle)
                        }
                        if !model.albumInfo.isEmpty {
                            FormRow(label: "") {
                                Text(model.albumInfo).font(TK.font(12)).foregroundStyle(P.faint).fixedSize(horizontal: false, vertical: true)
                            }
                        }
                    }
                }

                SectionTitle(text: "저장 폴더").padding(.top, 4)
                HStack(spacing: 8) {
                    TubeReadOnly(text: o.outDir, placeholder: "")
                    TubeButton("바꾸기", action: model.pickOut).disabled(!idle)
                }
                Text(model.spaceText).font(TK.font(12)).foregroundStyle(P.faint)
                FormRow(label: "동시 작업", hint: "권장 3개. 유튜브가 막으면(429) 줄여 주세요") {
                    TubeDropdown(items: (1...8).map { "\($0)개 동시에" }, selected: max(1, min(8, o.jobs)) - 1) { i in
                        d.options.jobs = i + 1
                        d.saveOptions()
                        model.touch()
                    }
                    .disabled(!idle)
                }
                FormRow(label: "로그인 정보", hint: "로봇 확인·연령 제한·회원 전용 영상은 유튜브에 로그인한 브라우저를 고르면 받을 수 있습니다") {
                    TubeDropdown(items: DownloadModel.cookieBrowsers.map(\.text),
                                 selected: DownloadModel.cookieBrowsers.firstIndex(where: { $0.key == o.cookies }) ?? 0) { i in
                        d.options.cookies = DownloadModel.cookieBrowsers[i].key
                        model.touch()
                    }
                    .disabled(!idle)
                }

                SectionTitle(text: "받은 뒤").padding(.top, 4)
                TubeCheck(title: "다 받으면 SoriAmp 재생목록 끝에 추가", on: d.addToPlaylist) { v in
                    d.addToPlaylist = v
                    model.touch()
                }
                TubeCheck(title: "mp3 앨범을 받은 뒤 에이전트로 자동 정리하기", on: d.agentAuto) { v in
                    d.agentAuto = v
                    model.touch()
                }
                FormRow(label: "에이전트", hint: "챕터별 mp3에 뒤쪽의 반복 구간이 아주 큰 파일 하나로 섞여 나오는 영상이 있습니다. 받기가 끝나면 설치된 AI 에이전트를 앨범 폴더에서 새 터미널 창으로 열어 그 파일을 지우고 번호를 다시 매기게 합니다. 삭제 전에 에이전트가 승인을 물으면 직접 확인해 주세요. 꺼 두어도 받기가 끝난 뒤 알림 띠의 [에이전트로 정리] 단추로 한 번씩 실행할 수 있습니다") {
                    HStack(spacing: 8) {
                        TubeDropdown(items: agentNames, selected: AgentCleanup.agents.firstIndex(where: { $0.key == d.agent }) ?? 0) { i in
                            d.agent = AgentCleanup.agents[i].key
                            model.touch()
                        }
                        TubeButton("프롬프트 보기", .ghost) { model.showPrompt = true }
                    }
                }
            }
            .padding(.leading, 4)
            .padding(.top, 10)
            .padding(.trailing, 8)
            .padding(.bottom, 8)
        }
    }
}

// MARK: - 기록 탭

struct LogTab: View {
    @ObservedObject var model: DownloadModel
    @Environment(\.tube) private var P

    var body: some View {
        VStack(spacing: 6) {
            ScrollViewReader { proxy in
                ScrollView {
                    VStack(alignment: .leading, spacing: 0) {
                        Text(model.logText)
                            .font(.system(size: 12, design: .monospaced))
                            .foregroundStyle(P.text)
                            .textSelection(.enabled)
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .padding(10)
                        Color.clear.frame(height: 1).id("end")
                    }
                }
                .box(9, P.surface2, P.border)
                .onChange(of: model.logText) { _, _ in proxy.scrollTo("end", anchor: .bottom) }
                .onAppear { proxy.scrollTo("end", anchor: .bottom) }
            }
            HStack(spacing: 6) {
                Spacer()
                TubeButton("새로 고침", .ghost, action: model.refreshLog)
                TubeButton("지우기", .ghost) { model.logText = "" }
            }
        }
        .padding(.top, 6)
    }
}

// MARK: - 프롬프트 보기

struct PromptSheet: View {
    let palette: Palette
    let onClose: () -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("에이전트에게 보내는 프롬프트").font(TK.font(15, true)).foregroundStyle(palette.text)
            ScrollView {
                Text(AgentCleanup.prompt)
                    .font(TK.body)
                    .foregroundStyle(palette.text)
                    .textSelection(.enabled)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(10)
            }
            .box(9, palette.surface2, palette.border)
            HStack {
                Spacer()
                TubeButton("닫기", .primary, action: onClose)
            }
        }
        .padding(14)
        .frame(width: 640, height: 480)
        .background(palette.bg)
        .environment(\.tube, palette)
    }
}
