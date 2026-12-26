import AppKit
import SoriAmpCore

/// 재생목록 창. 크기를 자유롭게 바꿀 수 있고(최소 275×116), 아래 버튼 메뉴는 창 안에서 위로 펼쳐짐
final class PlaylistView: BaseView {
    private let rowH: CGFloat = 11
    private let fontSize: CGFloat = 7.5
    private var scrollRow: CGFloat = 0
    /// shift 선택의 기준 곡. 목록이 바뀌어도 어긋나지 않게 번호가 아니라 id로 기억함
    private var anchorID: UUID?
    private var dragRow: Int?
    private var dragMoved = 0
    /// 여러 곡을 고른 채 그중 하나를 누른 곡. 끌지 않고 놓으면 이 곡만 고름
    private var clickedID: UUID?
    private var shownCurrentID: UUID?
    private var scrollDrag: CGFloat?
    private var openMenu: String?
    private var hoverItem: Int?

    private struct MenuItem {
        let title: String
        let action: () -> Void
    }

    init() { super.init(kind: .playlist) }
    required init?(coder: NSCoder) { fatalError() }

    private var playlist: Playlist { controller.playlist }
    private var w: CGFloat { baseSize.width }
    private var h: CGFloat { baseSize.height }

    // MARK: 배치

    private var listRect: CGRect { CGRect(x: 12, y: 20, width: w - 32, height: h - 58) }
    private var scrollTrack: CGRect { CGRect(x: w - 15, y: 20, width: 8, height: h - 58) }
    private var closeRect: CGRect { CGRect(x: w - 11, y: 4, width: 9, height: 9) }
    private var shadeRect: CGRect { CGRect(x: w - 21, y: 4, width: 9, height: 9) }
    override var resizeRect: CGRect? { isShaded ? nil : CGRect(x: w - 20, y: h - 20, width: 20, height: 20) }
    override var titleHeight: CGFloat { isShaded ? 14 : 20 }

    private var bottomButtons: [(String, CGRect)] {
        let y = h - 30
        return [("ADD", CGRect(x: 14, y: y, width: 25, height: 18)), ("REM", CGRect(x: 43, y: y, width: 25, height: 18)),
                ("SEL", CGRect(x: 72, y: y, width: 25, height: 18)), ("MISC", CGRect(x: 101, y: y, width: 25, height: 18)),
                ("LIST", CGRect(x: w - 46, y: y, width: 25, height: 18))]
    }

    private var miniTransport: [(String, Draw.Icon, CGRect)] {
        let x0 = w - 150 + 6, y = h - 16
        let icons: [(String, Draw.Icon)] = [("prev", .previous), ("play", .play), ("pause", .pause), ("stop", .stop),
                                             ("next", .next), ("eject", .eject)]
        return icons.enumerated().map { i, v in (v.0, v.1, CGRect(x: x0 + CGFloat(i) * 9, y: y, width: 8, height: 8)) }
    }

    /// 화면의 한 줄: 앨범 제목 줄이거나 곡
    private enum Row {
        case album(Range<Int>)
        case track(Int)

        var firstTrack: Int {
            switch self {
            case .album(let r): return r.lowerBound
            case .track(let i): return i
            }
        }
    }

    /// 접어 둔 앨범(폴더 경로). 앱을 다시 켜도 유지함
    private var collapsed: Set<String> = Set(UserDefaults.standard.stringArray(forKey: "collapsedAlbums") ?? []) {
        didSet { UserDefaults.standard.set(Array(collapsed), forKey: "collapsedAlbums") }
    }

    /// 폴더로 넣은 앨범 앞에는 제목 줄을 끼움. 접은 앨범은 곡을 숨김. 앨범 없이 넣은 곡은 제목 줄 없이 그대로 보임
    private var rows: [Row] {
        var out: [Row] = []
        out.reserveCapacity(playlist.count + 8)
        for r in playlist.albums {
            if let g = playlist.tracks[r.lowerBound].group {
                out.append(.album(r))
                if collapsed.contains(g) { continue }
            }
            out += r.map { .track($0) }
        }
        return out
    }

    /// 곡이 있는 화면 줄. 접은 앨범 안의 곡이면 그 앨범 줄
    private func displayRow(ofTrack i: Int) -> Int {
        let all = rows
        return all.firstIndex {
            switch $0 {
            case .track(let t): return t == i
            case .album(let r): return r.contains(i) && collapsed.contains(playlist.tracks[i].group ?? "")
            }
        } ?? 0
    }

    private func toggleCollapse(_ r: Range<Int>) {
        guard let g = playlist.tracks[r.lowerBound].group else { return }
        if collapsed.contains(g) { collapsed.remove(g) } else { collapsed.insert(g) }
        clampScroll()
    }

    private func setAllCollapsed(_ on: Bool) {
        collapsed = on ? Set(playlist.tracks.compactMap(\.group)) : []
        clampScroll()
    }

    /// 앨범 줄의 접기 표시(▾·▸)를 누르는 자리
    private let disclosureW: CGFloat = 11
    /// 앨범 안 곡의 들여쓰기
    private let indent: CGFloat = 7

    private var visibleRows: Int { max(1, Int(listRect.height / rowH)) }
    private var maxScroll: CGFloat { CGFloat(max(0, rows.count - visibleRows)) }

    private func clampScroll() { scrollRow = max(0, min(scrollRow, maxScroll)) }

    // MARK: 메뉴 내용

    private func items(_ menu: String) -> [MenuItem] {
        let c = controller
        switch menu {
        case "ADD":
            return [MenuItem(title: "라디오 찾기") { RadioPanel.show() },
                    MenuItem(title: "주소 (유튜브·라디오)") { URLPanel.show() },
                    MenuItem(title: "폴더") { Menus.openFolder() },
                    MenuItem(title: "파일") { Menus.openFiles(replace: false) }]
        case "REM":
            return [MenuItem(title: "없는 파일 정리") {
                        let n = c.playlist.removeDead { !$0.isFileURL || FileManager.default.fileExists(atPath: $0.path) }
                        c.showFlash("\(n)개 정리함")
                    },
                    MenuItem(title: "전체 삭제") { c.clearPlaylist() },
                    MenuItem(title: "나머지 삭제") { c.playlist.crop() },
                    MenuItem(title: "선택 삭제") { c.playlist.removeSelected() }]
        case "SEL":
            return [MenuItem(title: "선택 반전") { c.playlist.invertSelection() },
                    MenuItem(title: "선택 해제") { c.playlist.selectNone() },
                    MenuItem(title: "전체 선택") { c.playlist.selectAll() }]
        case "MISC":
            return [MenuItem(title: "파일 정보") {
                        let t = c.playlist.selectedIndices.first.map { c.playlist.tracks[$0] } ?? c.currentTrack
                        FileInfoPanel.show(for: t)
                    },
                    MenuItem(title: "선택한 유튜브 곡 받기") {
                        let urls = c.playlist.selectedIndices.sorted().map { c.playlist.tracks[$0] }
                            .filter { $0.source == .youtube }.map { $0.url.absoluteString }
                        if urls.isEmpty {
                            c.showFlash("재생목록에서 유튜브 곡을 골라 주세요", seconds: 3)
                        } else {
                            DownloadWindow.show(with: urls)
                        }
                    },
                    MenuItem(title: "앨범 모두 펼치기") { self.setAllCollapsed(false) },
                    MenuItem(title: "앨범 모두 접기") { self.setAllCollapsed(true) },
                    MenuItem(title: "무작위 섞기") { c.playlist.randomize() },
                    MenuItem(title: "순서 뒤집기") { c.playlist.reverse() },
                    MenuItem(title: "경로순 정렬") { c.playlist.sortByPath() },
                    MenuItem(title: "파일명순 정렬") { c.playlist.sortByFileName() },
                    MenuItem(title: "제목순 정렬") { c.playlist.sortByTitle() }]
        case "LIST":
            return [MenuItem(title: "목록 불러오기") { Menus.loadPlaylist() },
                    MenuItem(title: "목록 저장") { Menus.savePlaylist() },
                    MenuItem(title: "새 목록") { c.clearPlaylist() }]
        default: return []
        }
    }

    private let menuW: CGFloat = 78

    private func menuRects(_ menu: String) -> [CGRect] {
        guard let btn = bottomButtons.first(where: { $0.0 == menu })?.1 else { return [] }
        let list = items(menu)
        let x = menu == "LIST" ? btn.maxX - menuW : btn.minX
        let bottom = btn.maxY
        // 창을 최소 높이로 줄여도 위쪽 항목이 잘리지 않게 줄 높이를 줄임
        let menuItemH = min(13, bottom / CGFloat(list.count))
        return list.indices.map { i in
            CGRect(x: x, y: bottom - CGFloat(list.count - i) * menuItemH, width: menuW, height: menuItemH)
        }
    }

    // MARK: 그리기

    override func drawContent() {
        let t = theme
        Draw.body(CGRect(origin: .zero, size: baseSize), t)
        if isShaded {
            drawShaded(t)
            return
        }
        Draw.titleBar(CGRect(x: 0, y: 0, width: w, height: 20), t, active: isActive, title: "재생목록")
        Draw.titleButton(shadeRect, .shade, t, pressed: isPressed("shade"))
        Draw.titleButton(closeRect, .close, t, pressed: isPressed("close"))
        drawList(t)
        drawScrollbar(t)
        drawBottom(t)
        if let m = openMenu { drawMenu(m, t) }
    }

    private func drawList(_ t: Theme) {
        let r = listRect
        Draw.sunken(r, t, fill: t.listBackground.ns)
        clampScroll()
        if playlist.currentID != shownCurrentID {
            shownCurrentID = playlist.currentID
            if dragRow == nil && scrollDrag == nil { revealCurrent() }
        }
        NSGraphicsContext.saveGraphicsState()
        NSBezierPath(rect: r.insetBy(dx: 1, dy: 1)).addClip()
        let all = rows
        let first = Int(scrollRow)
        let last = min(all.count, first + visibleRows + 1)
        let current = playlist.currentIndex
        let numW = Draw.textWidth("\(playlist.count).", size: fontSize, mono: true) + 2
        if first < last {
            for k in first..<last {
                let y = r.minY + 1 + CGFloat(k - first) * rowH
                let row = CGRect(x: r.minX + 1, y: y, width: r.width - 2, height: rowH)
                guard case .track(let i) = all[k] else {
                    if case .album(let range) = all[k] { drawAlbumRow(range, row, t, playing: current.map(range.contains) ?? false) }
                    continue
                }
                let track = playlist.tracks[i]
                if playlist.isSelected(i) { Draw.fill(row, t.listSelected.ns) }
                // 앨범 안의 곡은 앨범 줄보다 안쪽에서 시작함
                let ind: CGFloat = track.group != nil ? indent : 0
                let color = (i == current ? t.listCurrent : t.listText).ns
                let dur = track.source == .radio ? "∞" : track.duration.map { TimeFormat.short($0) } ?? ""
                let durW = Draw.textWidth(dur, size: fontSize, mono: true) + 3
                Draw.text("\(i + 1).", in: CGRect(x: row.minX + 1 + ind, y: y, width: numW, height: rowH), size: fontSize,
                          color: color, align: .right, mono: true)
                var title = track.displayTitle
                if track.source == .youtube { title = "▶︎ " + title }
                Draw.text(title, in: CGRect(x: row.minX + numW + 4 + ind, y: y, width: row.width - numW - durW - 6 - ind,
                                            height: rowH),
                          size: fontSize, color: color, weight: i == current ? .semibold : .regular)
                Draw.text(dur, in: CGRect(x: row.maxX - durW - 1, y: y, width: durW, height: rowH), size: fontSize,
                          color: color, align: .right, mono: true)
            }
        }
        if playlist.isEmpty {
            Draw.text("파일·폴더·유튜브 주소를 여기에 끌어다 놓으세요", in: r, size: 7,
                      color: t.listText.mixed(with: t.listBackground, 0.5).ns, align: .center)
        }
        NSGraphicsContext.restoreGraphicsState()
    }

    /// 앨범 제목 줄: 폴더 이름, 곡 수, 전체 길이
    private func drawAlbumRow(_ range: Range<Int>, _ row: CGRect, _ t: Theme, playing: Bool) {
        let tracks = playlist.tracks[range]
        let selected = tracks.allSatisfy { playlist.selection.contains($0.id) }
        Draw.fill(row, (selected ? t.listSelected : t.listText.mixed(with: t.listBackground, 0.82)).ns)
        let color = (playing ? t.listCurrent : t.listText).ns
        let total = tracks.reduce(0) { $0 + ($1.duration ?? 0) }
        let info = "\(tracks.count)곡" + (total > 0 ? " · \(TimeFormat.long(total))" : "")
        let infoW = Draw.textWidth(info, size: fontSize, mono: true) + 3
        let folded = collapsed.contains(tracks.first?.group ?? "")
        Draw.text((folded ? "▸ " : "▾ ") + (tracks.first?.groupName ?? ""),
                  in: CGRect(x: row.minX + 3, y: row.minY, width: row.width - infoW - 8, height: rowH),
                  size: fontSize, color: color, weight: .bold)
        Draw.text(info, in: CGRect(x: row.maxX - infoW - 1, y: row.minY, width: infoW, height: rowH), size: fontSize,
                  color: color, align: .right, mono: true)
    }

    private func drawScrollbar(_ t: Theme) {
        let tr = scrollTrack
        Draw.sunken(tr, t, fill: t.body.mixed(with: t.bodyDark, 0.5).ns)
        let thumbH: CGFloat = 18
        let f = maxScroll > 0 ? scrollRow / maxScroll : 0
        Draw.thumb(CGRect(x: tr.minX, y: tr.minY + f * (tr.height - thumbH), width: tr.width, height: thumbH), t,
                   pressed: scrollDrag != nil)
    }

    private func drawBottom(_ t: Theme) {
        for (id, r) in bottomButtons {
            Draw.button(r, t, pressed: openMenu == id)
            Draw.text(id, in: r, size: 5.5, color: t.buttonText.ns, weight: .bold, align: .center)
        }
        // 오른쪽 정보: 선택 시간/전체 시간, 작은 재생 버튼, 현재 시간
        let info = CGRect(x: w - 150 + 5, y: h - 33, width: 92, height: 13)
        Draw.sunken(info, t, fill: t.display.ns)
        let sel = playlist.selectedDuration
        let total = playlist.totalDuration
        let text = "\(TimeFormat.long(sel))/\(TimeFormat.long(total))"
        Draw.text(text, in: info.insetBy(dx: 2, dy: 0), size: 6.5, color: t.displayText.ns, align: .center, mono: true)
        for (id, icon, r) in miniTransport {
            Draw.icon(icon, in: r.insetBy(dx: 1.3, dy: 1.3), (isPressed(id) ? t.accent : t.buttonText).ns)
        }
        let timeRect = CGRect(x: w - 150 + 62, y: h - 17, width: 35, height: 10)
        Draw.sunken(timeRect, t, fill: t.display.ns)
        if controller.engine.hasSource {
            Draw.text(TimeFormat.clock(controller.currentTime), in: timeRect, size: 6.5, color: t.displayText.ns,
                      align: .center, mono: true)
        }
        if let r = resizeRect { Draw.grip(r.insetBy(dx: 4, dy: 4).offsetBy(dx: 3, dy: 3), t) }
    }

    private func drawMenu(_ m: String, _ t: Theme) {
        let list = items(m)
        let rects = menuRects(m)
        guard let first = rects.first, let last = rects.last else { return }
        let frame = CGRect(x: first.minX, y: first.minY, width: first.width, height: last.maxY - first.minY)
        NSGraphicsContext.saveGraphicsState()
        let shadow = NSShadow()
        shadow.shadowColor = NSColor.black.withAlphaComponent(0.5)
        shadow.shadowBlurRadius = 3
        shadow.shadowOffset = NSSize(width: 0, height: -1)
        shadow.set()
        Draw.fill(frame, t.button.ns)
        NSGraphicsContext.restoreGraphicsState()
        for (i, r) in rects.enumerated() {
            Draw.button(r, t, pressed: hoverItem == i, highlighted: hoverItem == i)
            Draw.text(list[i].title, in: r.insetBy(dx: 4, dy: 0), size: 6.5, color: t.buttonText.ns, weight: .medium)
        }
    }

    private func drawShaded(_ t: Theme) {
        let base = isActive ? t.titleActive : t.titleInactive
        NSGradient(starting: base.mixed(with: t.bodyLight, 0.25).ns, ending: base.mixed(with: t.bodyDark, 0.2).ns)?
            .draw(in: CGRect(x: 0, y: 0, width: w, height: 14), angle: 90)
        let text = controller.marqueeText
        let time = controller.engine.hasSource ? TimeFormat.clock(controller.currentTime) : ""
        Draw.text(text, in: CGRect(x: 6, y: 2, width: w - 70, height: 10), size: 7, color: t.titleText.ns, weight: .medium)
        Draw.text(time, in: CGRect(x: w - 62, y: 2, width: 36, height: 10), size: 7, color: t.titleText.ns, align: .right,
                  mono: true)
        Draw.titleButton(CGRect(x: w - 21, y: 3, width: 9, height: 9), .shade, t, pressed: isPressed("shade"))
        Draw.titleButton(CGRect(x: w - 11, y: 3, width: 9, height: 9), .close, t, pressed: isPressed("close"))
    }

    // MARK: 마우스

    private func row(at p: CGPoint) -> Row? {
        let r = listRect
        guard r.contains(p) else { return nil }
        let k = Int(scrollRow) + Int((p.y - r.minY - 1) / rowH)
        let all = rows
        return all.indices.contains(k) ? all[k] : nil
    }

    /// 화면 줄 위치(y)에 해당하는 곡 번호. 끌어서 옮길 때 씀
    private func trackIndex(atY y: CGFloat) -> Int {
        let all = rows
        let k = Int(scrollRow) + Int(floor((y - listRect.minY - 1) / rowH))
        guard !all.isEmpty else { return 0 }
        if k < 0 { return all[0].firstTrack - 1 }
        if k >= all.count { return playlist.count }
        return all[k].firstTrack
    }

    private var titleButtons: [(String, CGRect)] {
        isShaded ? [("shade", CGRect(x: w - 21, y: 3, width: 9, height: 9)), ("close", CGRect(x: w - 11, y: 3, width: 9, height: 9))]
            : [("shade", shadeRect), ("close", closeRect)]
    }

    override func controlDown(_ p: CGPoint, _ e: NSEvent) -> Bool {
        window?.makeFirstResponder(self)
        if let m = openMenu {
            // 메뉴가 열려 있으면 항목을 실행하거나 닫음
            if let i = menuRects(m).firstIndex(where: { $0.contains(p) }) {
                let action = items(m)[i].action
                openMenu = nil
                action()
                controller.changed()
            } else {
                openMenu = nil
            }
            needsDisplay = true
            return true
        }
        if let (id, _) = titleButtons.first(where: { $0.1.contains(p) }) {
            pressedID = id
            pressedInside = true
            needsDisplay = true
            return true
        }
        guard !isShaded else { return false }
        if let (id, _) = bottomButtons.first(where: { $0.1.contains(p) }) {
            openMenu = id
            hoverItem = nil
            needsDisplay = true
            return true
        }
        if let (id, _, _) = miniTransport.first(where: { $0.2.contains(p) }) {
            pressedID = id
            pressedInside = true
            needsDisplay = true
            return true
        }
        if scrollTrack.contains(p) {
            scrollDrag = p.y
            scrollTo(p)
            return true
        }
        guard listRect.contains(p) else { return false }
        guard let hit = row(at: p) else {
            playlist.selectNone()
            controller.changed()
            return true
        }
        if case .album(let range) = hit {
            // 왼쪽 ▾·▸ 자리를 누르면 접거나 펼침
            if p.x < listRect.minX + 1 + disclosureW {
                toggleCollapse(range)
                controller.changed()
                return true
            }
            // 앨범 줄: 누르면 앨범 곡을 모두 고르고(끌어서 앨범째 옮길 수 있음), 두 번 누르면 앨범을 처음부터 재생
            if e.clickCount == 2 {
                controller.playIndex(playlist.firstOfAlbum(range, shuffle: controller.shuffle))
                return true
            }
            let ids = Set(playlist.tracks[range].map(\.id))
            if e.modifierFlags.contains(.command) {
                if ids.isSubset(of: playlist.selection) { playlist.selection.subtract(ids) } else { playlist.selection.formUnion(ids) }
            } else {
                playlist.selection = ids
                dragRow = range.lowerBound
                dragMoved = 0
            }
            anchorID = playlist.tracks[range.lowerBound].id
            controller.changed()
            return true
        }
        guard case .track(let i) = hit else { return true }
        let id = playlist.tracks[i].id
        if e.clickCount == 2 {
            controller.playIndex(i)
            return true
        }
        if e.modifierFlags.contains(.shift), let a = anchorID.flatMap(playlist.index(of:)) {
            playlist.selection = Set((min(a, i)...max(a, i)).map { playlist.tracks[$0].id })
        } else if e.modifierFlags.contains(.command) {
            if playlist.selection.contains(id) { playlist.selection.remove(id) } else { playlist.selection.insert(id) }
            anchorID = id
        } else {
            if playlist.selection.contains(id) { clickedID = id } else { playlist.selection = [id] }
            anchorID = id
            dragRow = i
            dragMoved = 0
        }
        controller.hintTrack(i, delay: 0)
        controller.changed()
        return true
    }

    override func controlDragged(_ p: CGPoint, _ e: NSEvent) {
        if scrollDrag != nil {
            scrollTo(p)
            return
        }
        if let start = dragRow {
            // 선택한 곡들을 끌어서 순서 바꾸기
            let target = trackIndex(atY: p.y)
            let want = target - start - dragMoved
            if want != 0 {
                clickedID = nil
                dragMoved += playlist.moveSelected(by: want)
                controller.changed()
            }
            if p.y < listRect.minY { scrollRow -= 0.5 } else if p.y > listRect.maxY { scrollRow += 0.5 }
            return
        }
        if let id = pressedID {
            let r = (titleButtons + miniTransport.map { ($0.0, $0.2) }).first { $0.0 == id }?.1
            pressedInside = r?.contains(p) ?? false
            needsDisplay = true
        }
    }

    override func controlUp(_ p: CGPoint, _ e: NSEvent) {
        defer {
            pressedID = nil
            dragRow = nil
            clickedID = nil
            scrollDrag = nil
            needsDisplay = true
        }
        if let id = clickedID, playlist.index(of: id) != nil {
            playlist.selection = [id]
            controller.changed()
        }
        guard let id = pressedID, pressedInside else { return }
        let r = (titleButtons + miniTransport.map { ($0.0, $0.2) }).first { $0.0 == id }?.1
        guard r?.contains(p) == true else { return }
        switch id {
        case "shade": WindowManager.shared.toggleShade(.playlist)
        case "close": WindowManager.shared.setVisible(.playlist, false)
        case "prev": controller.transportButton(next: false, clickCount: e.clickCount)
        case "play": controller.play()
        case "pause": controller.pause()
        case "stop": controller.stop()
        case "next": controller.transportButton(next: true, clickCount: e.clickCount)
        case "eject": Menus.openFiles(replace: true)
        default: break
        }
    }

    override func mouseMoved(with e: NSEvent) {
        let p = basePoint(e)
        guard let m = openMenu else {
            if !isShaded, case .track(let i)? = row(at: p) { controller.hintTrack(i, delay: 0.3) } else { controller.hintTrack(nil, delay: 0) }
            return
        }
        let i = menuRects(m).firstIndex { $0.contains(p) }
        if i != hoverItem {
            hoverItem = i
            needsDisplay = true
        }
    }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        trackingAreas.forEach(removeTrackingArea)
        addTrackingArea(NSTrackingArea(rect: bounds, options: [.mouseMoved, .activeInKeyWindow, .inVisibleRect],
                                       owner: self, userInfo: nil))
    }

    private func scrollTo(_ p: CGPoint) {
        let tr = scrollTrack
        let f = (p.y - tr.minY - 9) / max(1, tr.height - 18)
        scrollRow = (max(0, min(1, f)) * maxScroll).rounded()
        needsDisplay = true
    }

    override func scrollWheel(with e: NSEvent) {
        guard listRect.contains(basePoint(e)) else {
            super.scrollWheel(with: e)
            return
        }
        let d = e.hasPreciseScrollingDeltas ? e.scrollingDeltaY / (rowH * scale) : e.scrollingDeltaY * 3
        scrollRow -= d
        clampScroll()
        needsDisplay = true
    }

    override func dropped(_ urls: [URL], at p: CGPoint) {
        let idx = row(at: p)?.firstTrack ?? (listRect.contains(p) ? playlist.count : nil)
        if let idx, urls.allSatisfy({ !YouTube.isYouTubeURL($0) }) {
            controller.add(urls, replace: false, at: idx)
        } else {
            controller.add(urls, replace: false)
        }
    }

    // MARK: 키보드

    override func handleKey(_ e: NSEvent) -> Bool {
        switch e.keyCode {
        case 51, 117:  // delete, forward delete
            playlist.removeSelected()
        case 36, 76:  // return, enter
            if let i = playlist.selectedIndices.first { controller.playIndex(i) }
        case 125, 126:  // 아래, 위
            let dir = e.keyCode == 125 ? 1 : -1
            if e.modifierFlags.contains(.option) {
                playlist.moveSelected(by: dir)
            } else {
                // 보이는 곡 사이에서만 움직임(접은 앨범의 곡은 건너뜀)
                let visible = rows.compactMap { row -> Int? in if case .track(let i) = row { return i } else { return nil } }
                guard !visible.isEmpty else { return true }
                let cur = playlist.selectedIndices.last ?? playlist.currentIndex ?? -1
                let pos = visible.firstIndex(of: cur) ?? (dir > 0 ? -1 : visible.count)
                let n = visible[max(0, min(visible.count - 1, pos + dir))]
                playlist.selection = [playlist.tracks[n].id]
                anchorID = playlist.tracks[n].id
                controller.hintTrack(n, delay: 0.3)
                let k = displayRow(ofTrack: n)
                if CGFloat(k) < scrollRow { scrollRow = CGFloat(k) }
                if CGFloat(k) >= scrollRow + CGFloat(visibleRows) { scrollRow = CGFloat(k - visibleRows + 1) }
            }
        default:
            return false
        }
        controller.changed()
        return true
    }

    /// 편집 메뉴의 「모두 선택」(⌘A)
    override func selectAll(_ sender: Any?) {
        playlist.selectAll()
        controller.changed()
    }

    /// 현재 곡이 보이게 스크롤
    private func revealCurrent() {
        guard let c = playlist.currentIndex else { return }
        let i = displayRow(ofTrack: c)
        if CGFloat(i) < scrollRow || CGFloat(i) >= scrollRow + CGFloat(visibleRows) {
            scrollRow = CGFloat(i) - CGFloat(visibleRows / 2)
            clampScroll()
        }
    }
}
