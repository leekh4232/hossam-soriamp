import AppKit
import SoriAmpCore

/// 보조 창의 공통 바탕. 같은 종류의 창은 하나만 띄움
class PanelController: NSWindowController, NSWindowDelegate {
    private static var open: [String: PanelController] = [:]

    static func present<T: PanelController>(_ key: String, make: () -> T) -> T {
        if let p = open[key] as? T {
            p.window?.makeKeyAndOrderFront(nil)
            NSApp.activate(ignoringOtherApps: true)
            return p
        }
        let p = make()
        open[key] = p
        p.window?.delegate = p
        p.window?.center()
        p.window?.level = WindowManager.shared.alwaysOnTop ? .floating : .normal
        p.window?.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
        return p
    }

    /// 「항상 위에」를 바꾸면 이미 열린 보조 창도 따르게 함
    static func applyLevel() {
        for p in open.values { p.window?.level = WindowManager.shared.alwaysOnTop ? .floating : .normal }
    }

    var key = ""

    func windowWillClose(_ notification: Notification) {
        PanelController.open[key] = nil
    }

    /// 안내가 나오고 들어갈 때 창 위쪽을 그대로 두고 높이만 내용에 맞춤
    func fitHeight() {
        guard let w = window, let content = w.contentView else { return }
        content.layoutSubtreeIfNeeded()
        let size = w.frameRect(forContentRect: NSRect(origin: .zero, size: content.fittingSize)).size
        w.setFrame(NSRect(x: w.frame.minX, y: w.frame.maxY - size.height, width: size.width, height: size.height), display: true)
    }

    static func makeWindow(_ title: String, size: NSSize) -> NSWindow {
        let w = NSWindow(contentRect: NSRect(origin: .zero, size: size), styleMask: [.titled, .closable, .resizable],
                         backing: .buffered, defer: false)
        w.title = title
        w.isReleasedWhenClosed = false
        return w
    }

    static func label(_ s: String, bold: Bool = false, secondary: Bool = false) -> NSTextField {
        let l = NSTextField(labelWithString: s)
        if bold { l.font = .boldSystemFont(ofSize: NSFont.systemFontSize) }
        if secondary { l.textColor = .secondaryLabelColor }
        l.lineBreakMode = .byTruncatingMiddle
        return l
    }

    static func button(_ title: String, _ target: AnyObject, _ action: Selector) -> NSButton {
        NSButton(title: title, target: target, action: action)
    }

    static func pin(_ v: NSView, in parent: NSView, inset: CGFloat = 16) {
        v.translatesAutoresizingMaskIntoConstraints = false
        parent.addSubview(v)
        NSLayoutConstraint.activate([
            v.leadingAnchor.constraint(equalTo: parent.leadingAnchor, constant: inset),
            v.trailingAnchor.constraint(equalTo: parent.trailingAnchor, constant: -inset),
            v.topAnchor.constraint(equalTo: parent.topAnchor, constant: inset),
            v.bottomAnchor.constraint(equalTo: parent.bottomAnchor, constant: -inset),
        ])
    }

    /// 한 열짜리 표
    static func table(_ columns: [(String, String, CGFloat)], owner: NSTableViewDataSource & NSTableViewDelegate)
        -> (NSScrollView, NSTableView) {
        let t = NSTableView()
        for (id, title, width) in columns {
            let col = NSTableColumn(identifier: NSUserInterfaceItemIdentifier(id))
            col.title = title
            col.width = width
            t.addTableColumn(col)
        }
        t.dataSource = owner
        t.delegate = owner
        t.usesAlternatingRowBackgroundColors = true
        t.allowsMultipleSelection = false
        let s = NSScrollView()
        s.documentView = t
        s.hasVerticalScroller = true
        s.borderType = .bezelBorder
        return (s, t)
    }

    static func cell(_ t: NSTableView, _ id: NSUserInterfaceItemIdentifier, _ text: String) -> NSView {
        let tf = (t.makeView(withIdentifier: id, owner: nil) as? NSTextField) ?? {
            let f = NSTextField(labelWithString: "")
            f.identifier = id
            f.lineBreakMode = .byTruncatingTail
            return f
        }()
        tf.stringValue = text
        return tf
    }
}

// MARK: - 파일 정보

final class FileInfoPanel: PanelController {
    private var track: Track?
    private var fields: [String: NSTextField] = [:]
    private let order = [("title", "제목"), ("artist", "아티스트"), ("album", "앨범"), ("year", "연도"),
                         ("track", "트랙"), ("genre", "장르"), ("comment", "설명")]

    static func show(for track: Track?) {
        guard let track else { return }
        let p = present("info") { FileInfoPanel(track: track) }
        p.load(track)
    }

    init(track: Track) {
        super.init(window: Self.makeWindow("파일 정보", size: NSSize(width: 520, height: 430)))
        key = "info"
        self.track = track
        build()
    }

    required init?(coder: NSCoder) { fatalError() }

    private let pathLabel = PanelController.label("", secondary: true)
    private let formatLabel = PanelController.label("")
    private let saveButton = NSButton()

    private func build() {
        let grid = NSGridView()
        grid.rowSpacing = 6
        grid.columnSpacing = 10
        grid.addRow(with: [Self.label("위치", bold: true), pathLabel])
        grid.addRow(with: [Self.label("형식", bold: true), formatLabel])
        for (k, title) in order {
            let f = NSTextField(string: "")
            f.placeholderString = title
            fields[k] = f
            grid.addRow(with: [Self.label(title, bold: true), f])
        }
        grid.column(at: 0).xPlacement = .trailing
        grid.column(at: 1).width = 380
        saveButton.title = "태그 저장"
        saveButton.target = self
        saveButton.action = #selector(save)
        saveButton.keyEquivalent = "\r"
        let close = Self.button("닫기", self, #selector(closeWindow))
        close.keyEquivalent = "\u{1b}"
        let buttons = NSStackView(views: [NSView(), close, saveButton])
        let stack = NSStackView(views: [grid, buttons])
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 14
        buttons.translatesAutoresizingMaskIntoConstraints = false
        Self.pin(stack, in: window!.contentView!, inset: 20)
        buttons.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true
        // 남는 높이를 첫 줄이 가져가 「위치」 아래가 비지 않게 함
        window!.styleMask.remove(.resizable)
        fitHeight()
    }

    func load(_ t: Track) {
        track = t
        pathLabel.stringValue = t.url.isFileURL ? t.url.path : t.url.absoluteString
        let isMP3 = t.url.isFileURL && t.url.pathExtension.lowercased() == "mp3"
        var info = TagInfo()
        if isMP3, let tag = ID3.read(url: t.url) {
            info = tag
        } else {
            info.title = t.title ?? ""
            info.artist = t.artist ?? ""
            info.album = t.album ?? ""
        }
        let values = ["title": info.title, "artist": info.artist, "album": info.album, "year": info.year,
                      "track": info.track, "genre": info.genre, "comment": info.comment]
        for (k, f) in fields {
            f.stringValue = values[k] ?? ""
            f.isEditable = isMP3
        }
        saveButton.isEnabled = isMP3
        saveButton.toolTip = isMP3 ? nil : "태그 수정은 mp3 파일만 지원함"

        let c = PlayerController.shared
        var parts: [String] = []
        if t.id == c.currentTrack?.id, c.engine.hasSource {
            let e = c.engine
            parts.append(String(format: "%.1f kHz", e.sourceSampleRate / 1000))
            if e.sourceBitDepth > 0 { parts.append("\(e.sourceBitDepth)비트") }
            parts.append(e.sourceChannels == 1 ? "모노" : "스테레오")
            if c.kbps > 0 { parts.append("\(c.kbps) kbps") }
            parts.append(String(format: "출력 %.1f kHz", e.outputRate / 1000))
        }
        if let d = t.duration { parts.append(TimeFormat.long(d)) }
        switch t.source {
        case .youtube: parts.insert("유튜브", at: 0)
        case .radio: parts.insert("인터넷 라디오", at: 0)
        case .file: parts.insert(t.url.pathExtension.uppercased(), at: 0)
        }
        formatLabel.stringValue = parts.joined(separator: " · ")
    }

    @objc private func save() {
        guard let t = track else { return }
        var info = TagInfo()
        info.title = fields["title"]!.stringValue
        info.artist = fields["artist"]!.stringValue
        info.album = fields["album"]!.stringValue
        info.year = fields["year"]!.stringValue
        info.track = fields["track"]!.stringValue
        info.genre = fields["genre"]!.stringValue
        info.comment = fields["comment"]!.stringValue
        let c = PlayerController.shared
        // 재생 중인 파일을 고쳐 쓰면 위치가 어긋나므로 잠시 멈춤
        let wasCurrent = t.id == c.currentTrack?.id && c.engine.hasSource
        let time = c.currentTime
        let state = c.engine.state
        if wasCurrent { c.engine.unload() }
        var saved = false
        do {
            try ID3.write(info, to: t.url)
            c.refreshMetadata(t)
            c.showFlash("태그를 저장함")
            saved = true
        } catch {
            Menus.alert("저장하지 못함", error.localizedDescription)
        }
        if wasCurrent, let i = c.playlist.index(of: t.id) {
            c.playIndex(i, autoplay: state == .playing, at: time)
            if state == .paused { c.engine.standBy() }
            c.changed()
        }
        // 저장하지 못했으면 쓰던 글이 사라지지 않게 창을 남김
        if saved { close() }
    }

    @objc private func closeWindow() { close() }
}

// MARK: - 주소 열기

final class URLPanel: PanelController {
    private let field = NSTextField(string: "")
    private let replace = NSButton(checkboxWithTitle: "지금 목록을 바꾸고 바로 재생", target: nil, action: nil)

    static func show() { _ = present("url") { URLPanel() } }

    init() {
        super.init(window: Self.makeWindow("주소 열기", size: NSSize(width: 560, height: 170)))
        key = "url"
        field.placeholderString = "유튜브 영상·재생목록 주소 또는 인터넷 라디오 주소(http://…, .pls, .m3u)"
        if let s = NSPasteboard.general.string(forType: .string), s.hasPrefix("http") { field.stringValue = s }
        let help = Self.label("유튜브는 영상 없이 최고 음질 오디오만 재생함. 재생목록 주소를 넣으면 모든 곡을 추가함", secondary: true)
        help.lineBreakMode = .byWordWrapping
        let ok = Self.button("추가", self, #selector(add))
        ok.keyEquivalent = "\r"
        let cancel = Self.button("취소", self, #selector(cancel))
        cancel.keyEquivalent = "\u{1b}"
        let buttons = NSStackView(views: [replace, NSView(), cancel, ok])
        let stack = NSStackView(views: [field, help, buttons])
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 10
        Self.pin(stack, in: window!.contentView!, inset: 20)
        field.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true
        buttons.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true
    }

    required init?(coder: NSCoder) { fatalError() }

    @objc private func add() {
        let lines = field.stringValue.components(separatedBy: CharacterSet.whitespacesAndNewlines)
        let urls = lines.compactMap { URL(string: $0) }.filter { $0.scheme?.hasPrefix("http") == true }
        guard !urls.isEmpty else {
            NSSound.beep()
            return
        }
        PlayerController.shared.add(urls, replace: replace.state == .on)
        close()
    }

    @objc private func cancel() { close() }
}

// MARK: - 라디오 찾기

final class RadioPanel: PanelController, NSTableViewDataSource, NSTableViewDelegate, NSSearchFieldDelegate {
    struct Station {
        var name: String
        var url: URL
        var country: String
        var codec: String
        var bitrate: Int
        var tags: String
    }

    /// 처음 보여 줄 방송(SomaFM, 광고 없는 청취자 후원 방송)
    static let presets: [Station] = [
        ("Groove Salad", "groovesalad", "앰비언트·다운템포"), ("Drone Zone", "dronezone", "앰비언트"),
        ("Secret Agent", "secretagent", "라운지"), ("Lush", "lush", "보컬·일렉트로닉"),
        ("Indie Pop Rocks!", "indiepop", "인디팝"), ("Beat Blender", "beatblender", "딥하우스"),
        ("Sonic Universe", "sonicuniverse", "재즈"), ("Folk Forward", "folkfwd", "포크"),
        ("Underground 80s", "u80s", "80년대"), ("Left Coast 70s", "seventies", "70년대"),
    ].map { name, id, tag in
        Station(name: "SomaFM: \(name)", url: URL(string: "https://ice2.somafm.com/\(id)-256-mp3")!, country: "US",
                codec: "MP3", bitrate: 256, tags: tag)
    }

    private var stations: [Station] = RadioPanel.presets
    /// 늦게 온 옛 검색 결과를 버리기 위한 번호
    private var searchToken = 0
    private static let hint = "음질이 높은 방송부터 보여 줌. 두 번 누르면 재생목록에 추가"
    private var table: NSTableView!
    private let search = NSSearchField()
    private let koreaOnly = NSButton(checkboxWithTitle: "한국 방송만", target: nil, action: nil)
    private let status = PanelController.label("", secondary: true)

    static func show() { _ = present("radio") { RadioPanel() } }

    init() {
        super.init(window: Self.makeWindow("라디오 찾기", size: NSSize(width: 720, height: 480)))
        key = "radio"
        search.placeholderString = "방송 이름 또는 장르(jazz, kpop, classical…)"
        search.delegate = self
        search.sendsWholeSearchString = true
        search.target = self
        search.action = #selector(runSearch)
        koreaOnly.target = self
        koreaOnly.action = #selector(runSearch)
        let (scroll, t) = Self.table([("name", "방송", 240), ("tags", "장르", 150), ("country", "나라", 44),
                                       ("codec", "형식", 56), ("bitrate", "kbps", 50)], owner: self)
        table = t
        // 창 너비가 달라지면 방송 이름 칸만 늘고 줄어 오른쪽 kbps 칸이 잘리지 않게 함
        table.columnAutoresizingStyle = .firstColumnOnlyAutoresizingStyle
        table.doubleAction = #selector(addSelected)
        table.target = self
        status.stringValue = Self.hint
        let add = Self.button("재생목록에 추가", self, #selector(addSelected))
        let play = Self.button("바로 재생", self, #selector(playSelected))
        play.keyEquivalent = "\r"
        let top = NSStackView(views: [search, koreaOnly])
        let bottom = NSStackView(views: [status, NSView(), add, play])
        let stack = NSStackView(views: [top, scroll, bottom])
        stack.orientation = .vertical
        stack.spacing = 10
        Self.pin(stack, in: window!.contentView!)
        for v in [top, scroll, bottom] { v.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true }
        scroll.heightAnchor.constraint(greaterThanOrEqualToConstant: 300).isActive = true
    }

    required init?(coder: NSCoder) { fatalError() }

    @objc private func runSearch() { find(byName: false) }

    private func find(byName: Bool) {
        let q = search.stringValue.trimmingCharacters(in: .whitespaces)
        searchToken += 1
        let token = searchToken
        guard !q.isEmpty || koreaOnly.state == .on else {
            stations = Self.presets
            status.stringValue = Self.hint
            table.reloadData()
            return
        }
        status.stringValue = "찾는 중…"
        // radio-browser.info: 누구나 쓰는 공개 방송 목록
        var c = URLComponents(string: "https://all.api.radio-browser.info/json/stations/search")!
        var items = [URLQueryItem(name: "order", value: "bitrate"), URLQueryItem(name: "reverse", value: "true"),
                     URLQueryItem(name: "limit", value: "150"), URLQueryItem(name: "hidebroken", value: "true")]
        let byName = byName || q.contains(" ")
        if !q.isEmpty { items.append(URLQueryItem(name: byName ? "name" : "tag", value: q.lowercased())) }
        if koreaOnly.state == .on { items.append(URLQueryItem(name: "countrycode", value: "KR")) }
        c.queryItems = items
        var req = URLRequest(url: c.url!)
        req.setValue("SoriAmp/1.0", forHTTPHeaderField: "User-Agent")
        req.timeoutInterval = 15
        URLSession.shared.dataTask(with: req) { [weak self] data, _, error in
            var found: [Station] = []
            let list = data.flatMap { try? JSONSerialization.jsonObject(with: $0) as? [[String: Any]] }
            if let arr = list {
                for s in arr {
                    guard let u = (s["url_resolved"] as? String).flatMap(URL.init(string:)) ?? (s["url"] as? String).flatMap(URL.init(string:)),
                          let name = s["name"] as? String else { continue }
                    found.append(Station(name: name.trimmingCharacters(in: .whitespaces), url: u,
                                         country: s["countrycode"] as? String ?? "", codec: s["codec"] as? String ?? "",
                                         bitrate: s["bitrate"] as? Int ?? 0, tags: s["tags"] as? String ?? ""))
                }
            }
            DispatchQueue.main.async {
                guard let self, token == self.searchToken else { return }
                guard list != nil else {
                    self.status.stringValue = "방송 목록을 받지 못함: " + (error?.localizedDescription ?? "서버가 답하지 않음")
                    return
                }
                // 장르로 못 찾으면 이름으로 다시 찾음
                if found.isEmpty && !q.isEmpty && !byName {
                    self.find(byName: true)
                    return
                }
                self.stations = found
                self.status.stringValue = found.isEmpty ? "찾지 못함" : "\(found.count)개 방송"
                self.table.reloadData()
            }
        }.resume()
    }

    func numberOfRows(in tableView: NSTableView) -> Int { stations.count }

    func tableView(_ tableView: NSTableView, viewFor tableColumn: NSTableColumn?, row: Int) -> NSView? {
        guard let id = tableColumn?.identifier else { return nil }
        let s = stations[row]
        let text: String
        switch id.rawValue {
        case "name": text = s.name
        case "tags": text = s.tags
        case "country": text = s.country
        case "codec": text = s.codec
        default: text = s.bitrate > 0 ? String(s.bitrate) : ""
        }
        return Self.cell(tableView, id, text)
    }

    private var selected: Station? {
        let r = table.selectedRow
        return stations.indices.contains(r) ? stations[r] : nil
    }

    @objc private func addSelected() {
        guard let s = selected else { return }
        PlayerController.shared.addRadio(s.url, name: s.name, replace: false)
        PlayerController.shared.showFlash("추가함: \(s.name)")
    }

    @objc private func playSelected() {
        guard let s = selected else { return }
        let c = PlayerController.shared
        c.addRadio(s.url, name: s.name, replace: false)
        c.playIndex(c.playlist.count - 1)
    }
}

// MARK: - 곡으로 이동

final class JumpPanel: PanelController, NSTableViewDataSource, NSTableViewDelegate, NSSearchFieldDelegate {
    private var table: NSTableView!
    private let search = NSSearchField()
    /// 창을 띄워 둔 동안 목록이 바뀔 수 있어 번호가 아니라 id로 기억함
    private var matches: [(id: UUID, title: String)] = []

    static func show() {
        let p = present("jump") { JumpPanel() }
        p.search.stringValue = ""
        p.filter()
        p.window?.makeFirstResponder(p.search)
    }

    init() {
        super.init(window: Self.makeWindow("곡으로 이동", size: NSSize(width: 480, height: 420)))
        key = "jump"
        search.placeholderString = "제목·가수·파일 이름으로 찾기"
        search.delegate = self
        let (scroll, t) = Self.table([("title", "곡", 420)], owner: self)
        table = t
        table.headerView = nil
        table.doubleAction = #selector(playSelected)
        table.target = self
        let play = Self.button("재생", self, #selector(playSelected))
        play.keyEquivalent = "\r"
        let stack = NSStackView(views: [search, scroll, play])
        stack.orientation = .vertical
        stack.alignment = .trailing
        stack.spacing = 10
        Self.pin(stack, in: window!.contentView!)
        for v in [search, scroll] { v.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true }
        filter()
    }

    required init?(coder: NSCoder) { fatalError() }

    func controlTextDidChange(_ obj: Notification) { filter() }

    func control(_ control: NSControl, textView: NSTextView, doCommandBy sel: Selector) -> Bool {
        // 검색칸에서 위·아래 화살표로 목록을 움직이고 엔터로 재생
        switch sel {
        case #selector(NSResponder.moveDown(_:)):
            table.selectRowIndexes([min(matches.count - 1, table.selectedRow + 1)], byExtendingSelection: false)
        case #selector(NSResponder.moveUp(_:)):
            table.selectRowIndexes([max(0, table.selectedRow - 1)], byExtendingSelection: false)
        case #selector(NSResponder.insertNewline(_:)):
            playSelected()
        default:
            return false
        }
        table.scrollRowToVisible(table.selectedRow)
        return true
    }

    private func filter() {
        let q = search.stringValue.lowercased()
        let tracks = PlayerController.shared.playlist.tracks
        matches = tracks.enumerated().filter { _, t in
            q.isEmpty || t.displayTitle.lowercased().contains(q) || t.fileName.lowercased().contains(q)
        }.map { ($0.element.id, "\($0.offset + 1). \($0.element.displayTitle)") }
        table.reloadData()
        if !matches.isEmpty { table.selectRowIndexes([0], byExtendingSelection: false) }
    }

    func numberOfRows(in tableView: NSTableView) -> Int { matches.count }

    func tableView(_ tableView: NSTableView, viewFor tableColumn: NSTableColumn?, row: Int) -> NSView? {
        Self.cell(tableView, NSUserInterfaceItemIdentifier("title"), matches[row].title)
    }

    @objc private func playSelected() {
        let r = table.selectedRow
        guard matches.indices.contains(r) else { return }
        let c = PlayerController.shared
        guard let i = c.playlist.index(of: matches[r].id) else {
            // 그사이 목록에서 지운 곡
            NSSound.beep()
            filter()
            return
        }
        c.playIndex(i)
        close()
    }
}

// MARK: - 환경설정

final class PreferencesWindow: PanelController {
    static func show() { _ = present("prefs") { PreferencesWindow() } }

    private let c = PlayerController.shared
    private var checks: [String: NSButton] = [:]
    private let deviceLabel = PanelController.label("")
    private let falloff = NSSlider(value: 0.6, minValue: 0, maxValue: 1, target: nil, action: nil)
    private let toolsLabel = PanelController.label("", secondary: true)
    private let ffmpegLabel = PanelController.label("", secondary: true)

    init() {
        super.init(window: Self.makeWindow("환경설정", size: NSSize(width: 600, height: 470)))
        key = "prefs"
        build()
        NotificationCenter.default.addObserver(self, selector: #selector(refresh), name: .soriChanged, object: nil)
    }

    override func windowWillClose(_ notification: Notification) {
        NotificationCenter.default.removeObserver(self)
        super.windowWillClose(notification)
    }

    func windowDidBecomeKey(_ notification: Notification) { refresh() }

    /// 메뉴와 단축키로 바꾼 값과 장치 목록을 열린 창에도 보임
    @objc private func refresh() {
        let values = ["exclusive": c.exclusive, "matchRate": c.matchDeviceRate, "headroom": c.eqHeadroom, "gapless": c.gapless,
                      "scroll": c.scrollTitle, "peaks": c.visPeaks, "remaining": c.showRemaining, "lastfm": LastFM.enabled,
                      "appUpdate": AppUpdater.autoCheck, "autoUpdate": ToolUpdater.autoUpdate]
        for (id, on) in values { checks[id]?.state = on ? .on : .off }
        gainPopup.selectItem(at: ReplayGain.Mode.allCases.firstIndex(of: c.replayGainMode) ?? 0)
        fillDevices()
        updateDevice()
        updateLastFM()
    }

    required init?(coder: NSCoder) { fatalError() }

    private func check(_ id: String, _ title: String, _ on: Bool, help: String? = nil) -> NSView {
        let b = NSButton(checkboxWithTitle: title, target: self, action: #selector(toggled(_:)))
        b.identifier = NSUserInterfaceItemIdentifier(id)
        b.state = on ? .on : .off
        checks[id] = b
        guard let help else { return b }
        let h = Self.label(help, secondary: true)
        h.font = .systemFont(ofSize: NSFont.smallSystemFontSize)
        h.lineBreakMode = .byWordWrapping
        h.preferredMaxLayoutWidth = 480
        let s = NSStackView(views: [b, h])
        s.orientation = .vertical
        s.alignment = .leading
        s.spacing = 2
        h.translatesAutoresizingMaskIntoConstraints = false
        return s
    }

    private func build() {
        updateDevice()
        falloff.doubleValue = c.visFalloff
        falloff.target = self
        falloff.action = #selector(falloffChanged)
        updateTools()
        let checkNow = Self.button("지금 확인", self, #selector(checkTools))
        devicePopup.target = self
        devicePopup.action = #selector(deviceChosen)
        fillDevices()
        gainPopup.addItems(withTitles: ["끄기 (원음 그대로)", "곡 기준", "앨범 기준"])
        gainPopup.selectItem(at: ReplayGain.Mode.allCases.firstIndex(of: c.replayGainMode) ?? 0)
        gainPopup.target = self
        gainPopup.action = #selector(gainChosen)

        let sound: [NSView] = [
            NSStackView(views: [Self.label("출력 장치"), devicePopup]),
            deviceLabel,
            check("exclusive", "독점 모드", c.exclusive,
                  help: "켜 두는 동안 이 장치를 SoriAmp만 쓰게 해 다른 앱 소리가 섞이지 않게 함. 그동안 다른 앱의 소리는 다른 출력 장치로 나가거나, 다른 장치가 없으면 나지 않음"),
            check("matchRate", "출력 장치 샘플레이트를 곡에 맞춤 (권장)", c.matchDeviceRate,
                  help: "44.1kHz 곡은 44.1kHz로, 96kHz 곡은 96kHz로 장치를 바꿔 macOS의 리샘플링 없이 원음 그대로 내보냄. 끄면 장치 설정을 그대로 둠"),
            check("headroom", "EQ 클리핑 방지 (권장)", c.eqHeadroom,
                  help: "EQ로 올린 만큼 전체 음량을 낮춰 소리가 찌그러지지 않게 함"),
            Self.label("볼륨을 100%로 두고 EQ와 음량 평준화를 끄면 신호에 아무 처리도 하지 않음", secondary: true),
        ]
        let play: [NSView] = [
            check("gapless", "갭리스 재생 (권장)", c.gapless,
                  help: "형식이 같은 다음 곡을 미리 이어 붙여 라이브·클래식 앨범처럼 이어지는 곡 사이가 끊기지 않게 함"),
            NSStackView(views: [Self.label("음량 평준화"), gainPopup]),
            helpLabel("파일 태그의 ReplayGain 값으로 곡마다 다른 음량을 맞춤. 소리를 줄이는 쪽으로만 적용해 찌그러지지 않음. 값이 없는 곡과 유튜브·라디오는 그대로 재생함"),
        ]
        let screen: [NSView] = [
            check("scroll", "곡 제목 흐르게 하기", c.scrollTitle),
            check("peaks", "시각화 피크 표시", c.visPeaks),
            check("remaining", "남은 시간으로 표시", c.showRemaining),
            NSStackView(views: [Self.label("시각화 떨어지는 속도"), falloff]),
        ]
        let update: [NSView] = [
            check("appUpdate", "Hossam SoriAmp 새 버전 자동 확인 (권장)", AppUpdater.autoCheck,
                  help: "하루 한 번 GitHub 릴리스를 확인하고, 새 버전이 있으면 설치할지 물어봄. 지금 버전 \(AppUpdater.currentVersion)"),
            NSBox.separator(),
            check("autoUpdate", "yt-dlp·deno 자동 업데이트 (권장)", ToolUpdater.autoUpdate,
                  help: "유튜브 재생에 쓰는 도구. 하루 한 번 GitHub에서 최신 버전을 받아 앱 지원 폴더에 둠. 유튜브 재생이 막히면 바로 확인함. 받은 파일은 체크섬이 맞을 때만 설치함"),
            NSStackView(views: [checkNow, toolsLabel]),
            ffmpegLabel,
        ]
        let tabs = NSTabView()
        for (title, views) in [("음질", sound), ("재생", play), ("화면", screen), ("Last.fm", lastFMViews()), ("업데이트", update)] {
            let item = NSTabViewItem()
            item.label = title
            let stack = NSStackView(views: views)
            stack.orientation = .vertical
            stack.alignment = .leading
            stack.spacing = 10
            let holder = NSView()
            stack.translatesAutoresizingMaskIntoConstraints = false
            holder.addSubview(stack)
            NSLayoutConstraint.activate([
                stack.leadingAnchor.constraint(equalTo: holder.leadingAnchor, constant: 16),
                stack.trailingAnchor.constraint(lessThanOrEqualTo: holder.trailingAnchor, constant: -16),
                stack.topAnchor.constraint(equalTo: holder.topAnchor, constant: 16),
            ])
            item.view = holder
            tabs.addTabViewItem(item)
        }
        Self.pin(tabs, in: window!.contentView!, inset: 12)
        falloff.widthAnchor.constraint(equalToConstant: 200).isActive = true
        devicePopup.widthAnchor.constraint(equalToConstant: 300).isActive = true
    }

    private let devicePopup = NSPopUpButton()
    private let gainPopup = NSPopUpButton()
    private var deviceUIDs: [String?] = []

    private func helpLabel(_ s: String) -> NSTextField {
        let h = Self.label(s, secondary: true)
        h.font = .systemFont(ofSize: NSFont.smallSystemFontSize)
        h.lineBreakMode = .byWordWrapping
        h.preferredMaxLayoutWidth = 480
        return h
    }

    private func fillDevices() {
        let list = OutputDevice.all
        var titles = ["시스템 기본 출력"] + list.map(\.name)
        deviceUIDs = [nil] + list.map(\.uid)
        // 고른 장치가 빠져 있어도 고른 것으로 보여야 시스템 기본 출력으로 되돌릴 수 있음
        if let name = OutputDevice.missingName {
            titles.append("\(name) (연결 안 됨)")
            deviceUIDs.append(OutputDevice.selectedUID)
        }
        if devicePopup.itemTitles != titles {
            devicePopup.removeAllItems()
            // addItems(withTitles:)는 이름이 같은 장치를 하나로 합침
            titles.forEach { devicePopup.menu?.addItem(withTitle: $0, action: nil, keyEquivalent: "") }
        }
        devicePopup.selectItem(at: deviceUIDs.firstIndex(of: OutputDevice.selectedUID) ?? 0)
    }

    @objc private func deviceChosen() {
        let i = devicePopup.indexOfSelectedItem
        guard deviceUIDs.indices.contains(i) else { return }
        c.setOutputDevice(deviceUIDs[i])
        updateDevice()
    }

    @objc private func gainChosen() {
        let i = gainPopup.indexOfSelectedItem
        guard ReplayGain.Mode.allCases.indices.contains(i) else { return }
        c.replayGainMode = ReplayGain.Mode.allCases[i]
    }

    // MARK: Last.fm

    private let lfmKey = NSTextField(string: "")
    private let lfmSecret = NSSecureTextField(string: "")
    private let lfmStatus = PanelController.label("", secondary: true)
    private let lfmButton = NSButton()

    private func lastFMViews() -> [NSView] {
        lfmKey.stringValue = LastFM.apiKey
        lfmKey.placeholderString = "API 키"
        lfmSecret.stringValue = LastFM.secret
        lfmSecret.placeholderString = "Shared secret"
        lfmButton.bezelStyle = .rounded
        lfmButton.target = self
        lfmButton.action = #selector(lastFMButton)
        let link = Self.button("API 키 만들기 페이지 열기", self, #selector(openLastFMAPI))
        let grid = NSGridView(views: [[Self.label("API 키"), lfmKey], [Self.label("비밀값"), lfmSecret]])
        grid.column(at: 0).xPlacement = .trailing
        grid.column(at: 1).width = 340
        updateLastFM()
        return [
            check("lastfm", "들은 곡을 Last.fm에 기록", LastFM.enabled,
                  help: "30초보다 긴 곡을 절반 또는 4분 넘게 들으면 기록함. 인터넷이 끊겨 보내지 못한 기록은 모아 두었다가 다음에 함께 보냄"),
            helpLabel("Last.fm에서 API 계정을 만든 뒤 API 키와 Shared secret을 넣고 연결을 누르면 브라우저에서 허용을 받음. 비밀값과 로그인 정보는 macOS 키체인에 저장함"),
            link,
            grid,
            NSStackView(views: [lfmButton, lfmStatus]),
        ]
    }

    private var lfmConnecting = false

    private func updateLastFM() {
        guard !lfmConnecting else { return }
        if LastFM.isConnected {
            lfmButton.title = "연결 해제"
            lfmStatus.stringValue = "연결됨: \(LastFM.userName ?? "")"
        } else {
            lfmButton.title = "연결"
            lfmStatus.stringValue = "연결 안 됨"
        }
        lfmKey.isEnabled = !LastFM.isConnected
        lfmSecret.isEnabled = !LastFM.isConnected
    }

    @objc private func openLastFMAPI() {
        NSWorkspace.shared.open(URL(string: "https://www.last.fm/api/account/create")!)
    }

    @objc private func lastFMButton() {
        if LastFM.isConnected {
            LastFM.disconnect()
            updateLastFM()
            return
        }
        guard !lfmKey.stringValue.isEmpty, !lfmSecret.stringValue.isEmpty else {
            lfmStatus.stringValue = "API 키와 비밀값을 모두 넣으세요"
            return
        }
        lfmButton.isEnabled = false
        lfmConnecting = true
        lfmStatus.stringValue = "연결 중…"
        LastFM.connect(apiKey: lfmKey.stringValue, secret: lfmSecret.stringValue) { [weak self] error in
            self?.lfmButton.isEnabled = true
            self?.lfmConnecting = false
            self?.updateLastFM()
            if let error { self?.lfmStatus.stringValue = "연결 실패: \(error)" }
        }
    }

    private func updateDevice() {
        deviceLabel.stringValue = String(format: "현재 출력: %@ · %.1f kHz", OutputDevice.deviceName, OutputDevice.currentRate / 1000)
    }

    @objc private func toggled(_ b: NSButton) {
        let on = b.state == .on
        switch b.identifier?.rawValue {
        case "matchRate": c.matchDeviceRate = on
        case "headroom": c.eqHeadroom = on
        case "scroll": c.scrollTitle = on
        case "peaks": c.visPeaks = on
        case "remaining": c.showRemaining = on
        case "autoUpdate": ToolUpdater.autoUpdate = on
        case "appUpdate": AppUpdater.autoCheck = on
        case "exclusive": c.exclusive = on
        case "gapless": c.gapless = on
        case "lastfm": LastFM.enabled = on
        default: break
        }
        updateDevice()
    }

    @objc private func falloffChanged() { c.visFalloff = falloff.doubleValue }

    private func updateTools() {
        func version(_ t: ToolUpdater.Tool) -> String {
            if let v = ToolUpdater.installedVersion(t), FileManager.default.isExecutableFile(atPath: t.executable.path) { return v }
            return Tools.path(t.rawValue) != nil ? "시스템 설치본" : "없음"
        }
        var text = "yt-dlp \(version(.ytdlp)) · deno \(version(.deno))"
        if let last = ToolUpdater.lastCheck {
            text += " · 마지막 확인 " + DateFormatter.localizedString(from: last, dateStyle: .short, timeStyle: .short)
        }
        toolsLabel.stringValue = text
        let ffmpeg = Tools.path("ffmpeg") != nil
        ffmpegLabel.stringValue = ffmpeg ? "ffmpeg 있음" : "ffmpeg 없음  →  터미널에서 brew install ffmpeg"
    }

    @objc private func checkTools(_ sender: NSButton) {
        sender.isEnabled = false
        toolsLabel.stringValue = "확인 중…"
        ToolUpdater.check { [weak self] report in
            sender.isEnabled = true
            self?.updateTools()
            if !report.failures.isEmpty {
                self?.toolsLabel.stringValue += " · 실패: " + report.failures.joined(separator: " / ")
            } else if report.updated.isEmpty {
                self?.toolsLabel.stringValue += " · 최신임"
            }
        }
    }
}

extension NSBox {
    static func separator() -> NSBox {
        let b = NSBox()
        b.boxType = .separator
        return b
    }
}

// MARK: - 가사

/// 지금 곡의 가사. 시간이 있는 가사(LRC)면 부르는 줄을 강조하고 가운데로 따라감
final class LyricsPanel: PanelController {
    static func show() { _ = present("lyrics") { LyricsPanel() } }

    private let c = PlayerController.shared
    private let text = NSTextView()
    private let scroll = NSScrollView()
    private var shownTrack: UUID?
    private var shownLyrics: Lyrics?
    private var ranges: [NSRange] = []
    private var current: Int?
    private var timer: Timer?
    private let baseFont = NSFont.systemFont(ofSize: 15)
    private let boldFont = NSFont.boldSystemFont(ofSize: 17)

    init() {
        super.init(window: Self.makeWindow("가사", size: NSSize(width: 420, height: 520)))
        key = "lyrics"
        text.isEditable = false
        text.isSelectable = true
        text.drawsBackground = false
        text.textContainerInset = NSSize(width: 12, height: 24)
        text.isVerticallyResizable = true
        text.autoresizingMask = [.width]
        text.textContainer?.widthTracksTextView = true
        scroll.documentView = text
        scroll.hasVerticalScroller = true
        scroll.drawsBackground = false
        Self.pin(scroll, in: window!.contentView!, inset: 0)
        NotificationCenter.default.addObserver(self, selector: #selector(update), name: .soriChanged, object: nil)
        timer = Timer.scheduledTimer(withTimeInterval: 0.2, repeats: true) { [weak self] _ in self?.follow() }
        update()
    }

    required init?(coder: NSCoder) { fatalError() }

    override func windowWillClose(_ notification: Notification) {
        timer?.invalidate()
        NotificationCenter.default.removeObserver(self)
        super.windowWillClose(notification)
    }

    @objc private func update() {
        let t = c.currentTrack
        window?.title = t.map { "가사 — \($0.displayTitle)" } ?? "가사"
        guard t?.id != shownTrack || c.lyrics != shownLyrics else { return }
        shownTrack = t?.id
        shownLyrics = c.lyrics
        current = nil
        let center = NSMutableParagraphStyle()
        center.alignment = .center
        center.paragraphSpacing = 8
        let out = NSMutableAttributedString()
        ranges = []
        if let l = c.lyrics {
            for (i, line) in l.lines.enumerated() {
                let start = out.length
                out.append(NSAttributedString(string: line.text.isEmpty ? " " : line.text,
                                              attributes: [.font: baseFont, .foregroundColor: l.isSynced ? NSColor.secondaryLabelColor : NSColor.labelColor,
                                                           .paragraphStyle: center]))
                ranges.append(NSRange(location: start, length: out.length - start))
                if i < l.lines.count - 1 { out.append(NSAttributedString(string: "\n")) }
            }
        } else {
            let msg = t == nil ? "재생 중인 곡이 없음"
                : "가사 없음\n\n같은 폴더에 같은 이름의 .lrc 파일을 두거나\n파일 태그에 가사를 넣으면 여기에 보임"
            out.append(NSAttributedString(string: msg, attributes: [.font: baseFont, .foregroundColor: NSColor.secondaryLabelColor,
                                                                    .paragraphStyle: center]))
        }
        text.textStorage?.setAttributedString(out)
        text.scroll(.zero)
        follow()
    }

    /// 부르는 줄을 굵게 하고 창 가운데로 옮김
    private func follow() {
        guard let l = shownLyrics, l.isSynced else { return }
        let i = l.index(at: c.currentTime)
        guard i != current, let storage = text.textStorage else { return }
        if let old = current, ranges.indices.contains(old) {
            storage.addAttributes([.font: baseFont, .foregroundColor: NSColor.secondaryLabelColor], range: ranges[old])
        }
        current = i
        guard let i, ranges.indices.contains(i), let lm = text.layoutManager, let tc = text.textContainer else { return }
        storage.addAttributes([.font: boldFont, .foregroundColor: NSColor.labelColor], range: ranges[i])
        let glyphs = lm.glyphRange(forCharacterRange: ranges[i], actualCharacterRange: nil)
        var rect = lm.boundingRect(forGlyphRange: glyphs, in: tc)
        rect.origin.y += text.textContainerInset.height
        let visible = scroll.contentView.bounds.height
        let y = max(0, rect.midY - visible / 2)
        NSAnimationContext.runAnimationGroup { ctx in
            ctx.duration = 0.25
            scroll.contentView.animator().setBoundsOrigin(NSPoint(x: 0, y: y))
        }
        scroll.reflectScrolledClipView(scroll.contentView)
    }
}
