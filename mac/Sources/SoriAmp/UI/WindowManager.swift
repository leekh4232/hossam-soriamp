import AppKit
import SoriAmpCore

/// 세 창의 위치·크기·배율·붙이기를 관리
/// 배율은 세 창이 함께 쓰므로 붙어 있는 창들의 모양이 항상 맞음
final class WindowManager: NSObject, NSWindowDelegate {
    static let shared = WindowManager()

    static let minScale: CGFloat = 1
    static let maxScale: CGFloat = 6
    /// 처음 실행할 때와 "기본 크기"의 배율
    static let defaultScale: CGFloat = 1.75

    private(set) var scale: CGFloat = 2
    private(set) var windows: [WindowKind: SkinWindow] = [:]
    private var shaded: Set<WindowKind> = []
    private(set) var playlistSize = CGSize(width: 275, height: 203)
    private(set) var alwaysOnTop = false
    private let defaults = UserDefaults.standard
    private var timer: Timer?
    private var frameCount = 0

    // 끌기 상태
    private var dragKind: WindowKind?
    private var dragGroup: [WindowKind] = []
    private var dragStartFrames: [WindowKind: NSRect] = [:]
    private var dragStartMouse = NSPoint.zero
    private var resizeStartScale: CGFloat = 1
    private var resizeStartSize = CGSize.zero

    func setup() {
        NotificationCenter.default.addObserver(self, selector: #selector(screensChanged),
                                               name: NSApplication.didChangeScreenParametersNotification, object: nil)
        NotificationCenter.default.addObserver(self, selector: #selector(appDidBecomeActive),
                                               name: NSApplication.didBecomeActiveNotification, object: nil)
        let views: [WindowKind: BaseView] = [.main: MainView(), .eq: EQView(), .playlist: PlaylistView()]
        for k in WindowKind.allCases {
            let w = SkinWindow(kind: k, view: views[k]!)
            w.delegate = self
            w.title = k == .main ? "Hossam SoriAmp" : (k == .eq ? "이퀄라이저" : "재생목록")
            windows[k] = w
        }
        restore()
        timer = Timer.scheduledTimer(withTimeInterval: 1.0 / 30, repeats: true) { [weak self] _ in self?.tick() }
        RunLoop.main.add(timer!, forMode: .eventTracking)
        // 숨긴 채 안내 창이 떠 있어도 다음 곡으로 넘어가게 함
        RunLoop.main.add(timer!, forMode: .modalPanel)
    }

    private func tick() {
        frameCount += 1
        // 숨긴 동안에는 그리지 않고 재생 진행(다음 곡·취침 타이머·Last.fm)만 챙김
        if !inTray { windows[.main]?.contentView?.needsDisplay = true }
        if frameCount % 8 == 0 {
            if !inTray { windows[.playlist]?.contentView?.needsDisplay = true }
            PlayerController.shared.tick()
        }
    }

    // MARK: 크기

    func baseSize(_ k: WindowKind) -> CGSize {
        switch k {
        case .main, .eq: return CGSize(width: 275, height: shaded.contains(k) ? 14 : 116)
        case .playlist: return CGSize(width: playlistSize.width, height: shaded.contains(k) ? 14 : playlistSize.height)
        }
    }

    private func pixelSize(_ k: WindowKind) -> NSSize {
        let b = baseSize(k)
        return NSSize(width: (b.width * scale).rounded(), height: (b.height * scale).rounded())
    }

    func isShaded(_ k: WindowKind) -> Bool { shaded.contains(k) }

    /// 최소화로 잠시 숨긴 창도 보이는 창으로 침(종료할 때 상태 저장용)
    /// 메뉴 막대로 숨긴 동안에는 숨기기 전에 보이던 창을 보이는 창으로 침
    func isVisible(_ k: WindowKind) -> Bool {
        if inTray { return trayVisible.contains(k) }
        return (windows[k]?.isVisible ?? false) || hiddenByMinimize.contains(k)
    }

    private var visibleKinds: [WindowKind] { WindowKind.allCases.filter { isVisible($0) } }

    private func topLeft(_ k: WindowKind) -> NSPoint {
        let f = windows[k]!.frame
        return NSPoint(x: f.minX, y: f.maxY)
    }

    private func setFrame(_ k: WindowKind, topLeft tl: NSPoint, size: NSSize) {
        windows[k]!.setFrame(NSRect(x: tl.x, y: tl.y - size.height, width: size.width, height: size.height),
                             display: true)
    }

    /// 숨긴 창의 WindowKind.allCases 안 번호(Snap에 넘길 때 씀)
    private var hiddenIndices: Set<Int> { Set(WindowKind.allCases.indices.filter { !isVisible(WindowKind.allCases[$0]) }) }

    /// 창 높이가 바뀔 때 위쪽은 그대로 두고, 바로 아래 붙어 있던 창들을 함께 올리거나 내림
    /// 숨긴 창도 함께 옮겨야 다시 띄울 때 다른 창과 겹치지 않음
    private func resize(_ k: WindowKind, to size: NSSize) {
        let old = windows[k]!.frame
        let new = NSRect(x: old.minX, y: old.maxY - size.height, width: size.width, height: size.height)
        let dy = new.minY - old.minY
        var below: [WindowKind] = []
        if abs(dy) > 0.5 {
            let kinds = WindowKind.allCases, start = kinds.firstIndex(of: k)!
            below = Snap.attached(from: start, rects: kinds.map { windows[$0]!.frame }, hidden: hiddenIndices) { r, f in
                f.minX < r.maxX - 1 && f.maxX > r.minX + 1 && abs(f.maxY - r.minY) <= 1
            }.subtracting([start]).map { kinds[$0] }
        }
        windows[k]!.setFrame(new, display: true)
        for o in below {
            let f = windows[o]!.frame
            windows[o]!.setFrameOrigin(NSPoint(x: f.minX, y: f.minY + dy))
        }
        save()
    }

    /// 모든 창의 배율을 바꿈. anchor 창의 왼쪽 위를 기준으로 다른 창의 상대 위치도 같은 비율로 늘림
    func setScale(_ s: CGFloat, anchor: WindowKind = .main) {
        let new = max(Self.minScale, min(Self.maxScale, s))
        guard abs(new - scale) > 0.001 else { return }
        let ratio = new / scale
        let a = topLeft(anchor)
        var tls: [WindowKind: NSPoint] = [:]
        for k in WindowKind.allCases {
            let tl = topLeft(k)
            tls[k] = NSPoint(x: a.x + (tl.x - a.x) * ratio, y: a.y + (tl.y - a.y) * ratio)
        }
        scale = new
        for k in WindowKind.allCases {
            setFrame(k, topLeft: tls[k]!, size: pixelSize(k))
            windows[k]?.contentView?.needsDisplay = true
        }
        save()
    }

    func toggleShade(_ k: WindowKind) {
        if shaded.contains(k) { shaded.remove(k) } else { shaded.insert(k) }
        resize(k, to: pixelSize(k))
        windows[k]?.contentView?.needsDisplay = true
    }

    func setVisible(_ k: WindowKind, _ on: Bool) {
        guard k != .main, let w = windows[k] else { return }
        if inTray {
            // 숨긴 동안에는 띄우지 않고 다시 열 때의 상태만 바꿈
            if on { trayVisible.insert(k) } else { trayVisible.remove(k) }
        } else if on {
            w.orderFront(nil)
        } else {
            w.orderOut(nil)
        }
        save()
        PlayerController.shared.changed()
    }

    func toggleVisible(_ k: WindowKind) { setVisible(k, !isVisible(k)) }

    func setAlwaysOnTop(_ on: Bool) {
        alwaysOnTop = on
        for w in windows.values { w.level = on ? .floating : .normal }
        PanelController.applyLevel()
        save()
        PlayerController.shared.changed()
    }

    func setPlaylistSize(_ s: CGSize) {
        playlistSize = CGSize(width: max(275, s.width.rounded()), height: max(116, s.height.rounded()))
        resize(.playlist, to: pixelSize(.playlist))
    }

    /// 보이는 창 전체를 한 장의 그림으로 찍은 대역 창을 Dock으로 내림
    /// 창마다 따로 내리면 메인 창만 애니메이션되고 나머지는 한꺼번에 사라지므로, 하나의 화면처럼 보이게 함
    func minimizeAll() {
        guard minimizeProxy == nil, !inTray else { return }
        let shots: [(NSBitmapImageRep, NSRect)] = visibleKinds.compactMap { k in
            guard let w = windows[k], let v = w.contentView,
                  let rep = v.bitmapImageRepForCachingDisplay(in: v.bounds) else { return nil }
            v.cacheDisplay(in: v.bounds, to: rep)
            return (rep, w.frame)
        }
        guard let first = shots.first else { return }
        let union = shots.dropFirst().reduce(first.1) { $0.union($1.1) }
        let image = NSImage(size: union.size, flipped: false) { _ in
            for (rep, f) in shots {
                rep.draw(in: NSRect(x: f.minX - union.minX, y: f.minY - union.minY, width: f.width, height: f.height))
            }
            return true
        }
        let proxy = NSWindow(contentRect: union, styleMask: [.borderless, .miniaturizable], backing: .buffered, defer: false)
        proxy.isOpaque = false
        proxy.backgroundColor = .clear
        proxy.hasShadow = true
        proxy.isReleasedWhenClosed = false
        proxy.title = "Hossam SoriAmp"
        proxy.level = windows[.main]?.level ?? .normal
        let view = NSImageView(frame: NSRect(origin: .zero, size: union.size))
        view.image = image
        view.imageScaling = .scaleAxesIndependently
        proxy.contentView = view
        proxy.delegate = self
        proxy.orderFront(nil)
        for k in visibleKinds {
            windows[k]?.orderOut(nil)
            hiddenByMinimize.insert(k)
        }
        minimizeProxy = proxy
        proxy.miniaturize(nil)
    }

    private var minimizeProxy: NSWindow?

    /// Dock에서 대역 창을 되살리면 실제 창을 같은 자리에 다시 띄우고 대역 창을 치움
    private func restoreFromProxy() {
        let order: [WindowKind] = [.playlist, .eq, .main]
        for k in order where hiddenByMinimize.contains(k) { windows[k]?.orderFront(nil) }
        windows[.main]?.makeKey()
        hiddenByMinimize = []
        minimizeProxy?.orderOut(nil)
        minimizeProxy = nil
    }

    // MARK: 메뉴 막대로 숨기기

    private(set) var inTray = false
    /// 숨기기 전에 보이던 창. 다시 열 때와 숨긴 채 종료할 때 씀
    private var trayVisible: Set<WindowKind> = []

    /// 세 창을 숨기고 메뉴 막대 아이콘만 남김. 재생은 계속됨
    func hideToTray() {
        guard !inTray else { return }
        if let proxy = minimizeProxy {
            // 최소화 상태: Dock에 대역 창이 남지 않게 먼저 치움
            minimizeProxy = nil
            proxy.close()
            trayVisible = hiddenByMinimize
            hiddenByMinimize = []
        } else {
            trayVisible = Set(visibleKinds)
        }
        inTray = true
        save()
        for w in windows.values { w.orderOut(nil) }
        NSApp.setActivationPolicy(.accessory)
        PlayerController.shared.changed()
        DispatchQueue.main.async { StatusItem.shared.showHintOnce() }
    }

    private func showFromTray() {
        inTray = false
        NSApp.setActivationPolicy(.regular)
        let order: [WindowKind] = [.playlist, .eq, .main]
        for k in order where k == .main || trayVisible.contains(k) { windows[k]?.orderFront(nil) }
        trayVisible = []
        windows[.main]?.makeKey()
        NSApp.activate(ignoringOtherApps: true)
        save()
        PlayerController.shared.changed()
    }

    // MARK: 끌어서 옮기기

    /// 메인 창을 끌면 붙어 있는 창이(숨긴 창도) 함께 움직임. shift를 누르면 혼자 움직임
    func beginDrag(_ k: WindowKind, alone: Bool) {
        dragKind = k
        dragStartMouse = NSEvent.mouseLocation
        let kinds = WindowKind.allCases
        if k == .main && !alone {
            let rects = kinds.map { windows[$0]!.frame }
            let idx = kinds.firstIndex(of: .main)!
            dragGroup = Snap.connected(from: idx, rects: rects, hidden: hiddenIndices, tolerance: 1.5).map { kinds[$0] }
        } else {
            dragGroup = [k]
        }
        dragStartFrames = Dictionary(uniqueKeysWithValues: kinds.map { ($0, windows[$0]!.frame) })
    }

    func continueDrag() {
        guard let k = dragKind, let start = dragStartFrames[k] else { return }
        let m = NSEvent.mouseLocation
        var dx = m.x - dragStartMouse.x
        var dy = m.y - dragStartMouse.y
        let moving = start.offsetBy(dx: dx, dy: dy)
        let others = visibleKinds.filter { !dragGroup.contains($0) }.map { windows[$0]!.frame }
        let screens = NSScreen.screens.map(\.visibleFrame)
        let snap = Snap.offset(for: moving, targets: others, bounds: screens, threshold: 10)
        dx += snap.width
        dy += snap.height
        for g in dragGroup {
            if let f = dragStartFrames[g] { windows[g]!.setFrameOrigin(NSPoint(x: f.minX + dx, y: f.minY + dy)) }
        }
    }

    func endDrag() {
        dragKind = nil
        dragGroup = []
        save()
    }

    // MARK: 끌어서 크기 바꾸기

    func beginResize(_ k: WindowKind) {
        dragKind = k
        dragStartMouse = NSEvent.mouseLocation
        resizeStartScale = scale
        resizeStartSize = playlistSize
    }

    func continueResize() {
        guard let k = dragKind else { return }
        let m = NSEvent.mouseLocation
        let dx = m.x - dragStartMouse.x
        let dy = dragStartMouse.y - m.y
        if k == .playlist {
            setPlaylistSize(CGSize(width: resizeStartSize.width + dx / scale, height: resizeStartSize.height + dy / scale))
        } else {
            // 메인·EQ 창은 모양을 유지한 채 전체 배율을 바꿈
            let startWidth = 275 * resizeStartScale
            setScale(resizeStartScale * (startWidth + dx) / startWidth, anchor: k)
        }
    }

    // MARK: 저장·복원

    func save() {
        guard windows.count == 3 else { return }
        defaults.set(Double(scale), forKey: "scale")
        defaults.set([Double(playlistSize.width), Double(playlistSize.height)], forKey: "playlistSize")
        defaults.set(shaded.map(\.rawValue), forKey: "shaded")
        defaults.set(alwaysOnTop, forKey: "alwaysOnTop")
        for k in WindowKind.allCases {
            let tl = topLeft(k)
            defaults.set([Double(tl.x), Double(tl.y)], forKey: "pos.\(k.rawValue)")
            defaults.set(isVisible(k), forKey: "visible.\(k.rawValue)")
        }
    }

    private func restore() {
        let screen = NSScreen.main?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1440, height: 900)
        if defaults.object(forKey: "scale") != nil {
            scale = CGFloat(defaults.double(forKey: "scale"))
        } else {
            // 처음 실행: 기본 배율로 하되, 세 창을 세로로 쌓아 화면을 넘으면 줄임
            scale = max(1, min(Self.defaultScale, (screen.height - 60) / (116 + 116 + playlistSize.height)))
        }
        if let s = defaults.array(forKey: "playlistSize") as? [Double], s.count == 2 {
            playlistSize = CGSize(width: max(275, s[0]), height: max(116, s[1]))
        }
        shaded = Set((defaults.stringArray(forKey: "shaded") ?? []).compactMap(WindowKind.init(rawValue:)))
        alwaysOnTop = defaults.bool(forKey: "alwaysOnTop")

        // 저장한 자리가 화면 안인 창은 그대로 두고, 화면 밖이 된 창(모니터가 바뀜 등)은 겹치지 않게 그 옆에 놓음
        var frames: [WindowKind: NSRect] = [:]
        for k in WindowKind.allCases {
            guard let p = defaults.array(forKey: "pos.\(k.rawValue)") as? [Double], p.count == 2 else { continue }
            let size = pixelSize(k)
            let saved = NSRect(x: p[0], y: p[1] - size.height, width: size.width, height: size.height)
            if isReachable(saved) { frames[k] = saved }
        }
        // 남은 자리가 하나도 없으면(처음 실행 등) 세 창을 화면 위쪽 가운데에 세로로 쌓음
        let stacks = frames.isEmpty
        let x = screen.midX - 275 * scale / 2
        var y = screen.maxY - 30
        for k in WindowKind.allCases {
            let size = pixelSize(k)
            y -= size.height
            if frames[k] == nil {
                let spot = stacks ? nil : Snap.freeSpot(for: size, beside: WindowKind.allCases.compactMap { frames[$0] },
                                                        screens: NSScreen.screens.map(\.visibleFrame))
                frames[k] = spot ?? NSRect(origin: NSPoint(x: x, y: y), size: size)
            }
            windows[k]!.setFrame(frames[k]!, display: true)
            windows[k]!.level = alwaysOnTop ? .floating : .normal
        }
        windows[.main]!.makeKeyAndOrderFront(nil)
        for k in [WindowKind.eq, .playlist] {
            let key = "visible.\(k.rawValue)"
            if defaults.object(forKey: key) == nil || defaults.bool(forKey: key) { windows[k]!.orderFront(nil) }
        }
    }

    private func isReachable(_ r: NSRect) -> Bool {
        Snap.reachable(r, grip: 14 * scale, screens: NSScreen.screens.map(\.visibleFrame))
    }

    /// 모니터가 빠지거나 해상도가 바뀌면 제목줄을 잡을 수 없게 된 창을 화면 안으로 옮김
    /// 먼저 그런 창들을 한 덩어리로 옮겨 배치를 지키고, 그래도 벗어나는 창만 따로 옮김
    @objc private func screensChanged() {
        let screens = NSScreen.screens.map(\.visibleFrame)
        let lost = WindowKind.allCases.filter { !isReachable(windows[$0]!.frame) }
        guard !screens.isEmpty, let first = lost.first else { return }
        func move(_ k: WindowKind, by d: CGSize) {
            let f = windows[k]!.frame
            windows[k]!.setFrameOrigin(NSPoint(x: f.minX + d.width, y: f.minY + d.height))
        }
        let whole = lost.dropFirst().reduce(windows[first]!.frame) { $0.union(windows[$1]!.frame) }
        let shift = Snap.pullIn(whole, screens: screens)
        lost.forEach { move($0, by: shift) }
        for k in lost where !isReachable(windows[k]!.frame) { move(k, by: Snap.pullIn(windows[k]!.frame, screens: screens)) }
        save()
    }

    // MARK: NSWindowDelegate

    func windowDidBecomeKey(_ notification: Notification) {
        if let key = notification.object as? SkinWindow { raiseTogether(keeping: key) }
        redrawAll()
    }

    /// 다른 앱에 가려져 있다가 창 하나를 누르면 macOS는 그 창만 앞으로 가져오므로, 나머지 창도 함께 올림
    /// 앱 활성화가 끝난 뒤라야 순서 변경이 먹혀서 다음 차례로 미룸. 누른 창은 맨 위에 둠
    private func raiseTogether(keeping key: NSWindow?) {
        DispatchQueue.main.async { [self] in
            guard hiddenByMinimize.isEmpty, !inTray, NSApp.isActive else { return }
            let top = key ?? NSApp.keyWindow
            for k in visibleKinds where windows[k] !== top { windows[k]?.orderFront(nil) }
            top?.orderFront(nil)
        }
    }

    @objc private func appDidBecomeActive() { raiseTogether(keeping: NSApp.keyWindow) }
    func windowDidResignKey(_ notification: Notification) { redrawAll() }

    func windowDidDeminiaturize(_ notification: Notification) {
        guard let proxy = minimizeProxy, notification.object as? NSWindow === proxy else { return }
        restoreFromProxy()
    }

    private var hiddenByMinimize: Set<WindowKind> = []

    func redrawAll() {
        for w in windows.values { w.contentView?.needsDisplay = true }
    }

    func bringAllToFront() {
        if inTray {
            showFromTray()
            return
        }
        if let proxy = minimizeProxy, proxy.isMiniaturized {
            proxy.deminiaturize(nil)
            return
        }
        for k in WindowKind.allCases where isVisible(k) { windows[k]?.orderFront(nil) }
        windows[.main]?.makeKey()
    }
}
