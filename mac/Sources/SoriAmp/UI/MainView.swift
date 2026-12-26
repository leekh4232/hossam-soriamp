import AppKit
import SoriAmpCore

/// 메인 창. 배치는 Winamp 2.x 메인 창(275×116)과 같음
final class MainView: BaseView {
    // 원래 좌표의 배치
    private enum L {
        static let options = CGRect(x: 6, y: 3, width: 9, height: 9)
        static let minimize = CGRect(x: 244, y: 3, width: 9, height: 9)
        static let shade = CGRect(x: 254, y: 3, width: 9, height: 9)
        static let close = CGRect(x: 264, y: 3, width: 9, height: 9)
        static let clutter = CGRect(x: 10, y: 22, width: 8, height: 43)
        static let lcd = CGRect(x: 20, y: 22, width: 84, height: 42)
        static let status = CGRect(x: 24, y: 28, width: 8, height: 8)
        static let time = CGRect(x: 36, y: 24, width: 64, height: 16)
        static let vis = CGRect(x: 24, y: 44, width: 76, height: 16)
        // 앨범 아트 모드
        static let art = CGRect(x: 22, y: 24, width: 38, height: 38)
        static let artStatus = CGRect(x: 63, y: 26, width: 6, height: 6)
        static let artTime = CGRect(x: 62, y: 31, width: 39, height: 12)
        static let artVis = CGRect(x: 64, y: 45, width: 36, height: 15)
        static let marquee = CGRect(x: 109, y: 23, width: 157, height: 13)
        static let kbps = CGRect(x: 109, y: 40, width: 20, height: 10)
        static let khz = CGRect(x: 153, y: 40, width: 16, height: 10)
        static let mono = CGRect(x: 205, y: 40, width: 26, height: 10)
        static let stereo = CGRect(x: 233, y: 40, width: 33, height: 10)
        static let volume = CGRect(x: 107, y: 57, width: 68, height: 13)
        static let balance = CGRect(x: 177, y: 57, width: 38, height: 13)
        static let eqButton = CGRect(x: 219, y: 58, width: 23, height: 12)
        static let plButton = CGRect(x: 243, y: 58, width: 23, height: 12)
        static let seek = CGRect(x: 16, y: 72, width: 248, height: 10)
        static let transport: [(String, Draw.Icon, CGRect)] = [
            ("prev", .previous, CGRect(x: 16, y: 88, width: 23, height: 18)),
            ("play", .play, CGRect(x: 39, y: 88, width: 23, height: 18)),
            ("pause", .pause, CGRect(x: 62, y: 88, width: 23, height: 18)),
            ("stop", .stop, CGRect(x: 85, y: 88, width: 23, height: 18)),
            ("next", .next, CGRect(x: 108, y: 88, width: 22, height: 18)),
            ("eject", .eject, CGRect(x: 133, y: 89, width: 20, height: 16)),
            ("download", .download, CGRect(x: 153, y: 89, width: 20, height: 16)),
            ("mcp", .connect, CGRect(x: 173, y: 89, width: 20, height: 16)),
        ]
        static let shuffle = CGRect(x: 195, y: 89, width: 34, height: 15)
        static let repeatButton = CGRect(x: 230, y: 89, width: 20, height: 15)
        static let logo = CGRect(x: 250, y: 89, width: 15, height: 16)
        static let grip = CGRect(x: 265, y: 106, width: 10, height: 10)
        static let clutterLetters = ["O", "A", "I", "D", "V"]
        static let thumbW: CGFloat = 14
        static let seekThumbW: CGFloat = 29
    }

    // 접힌(한 줄) 상태의 배치
    private enum S {
        static let title = CGRect(x: 18, y: 2, width: 87, height: 10)
        static let time = CGRect(x: 107, y: 2, width: 40, height: 10)
        static let transport: [(String, Draw.Icon, CGRect)] = [
            ("prev", .previous, CGRect(x: 150, y: 3, width: 8, height: 8)),
            ("play", .play, CGRect(x: 159, y: 3, width: 8, height: 8)),
            ("pause", .pause, CGRect(x: 168, y: 3, width: 8, height: 8)),
            ("stop", .stop, CGRect(x: 177, y: 3, width: 8, height: 8)),
            ("next", .next, CGRect(x: 186, y: 3, width: 8, height: 8)),
            ("eject", .eject, CGRect(x: 195, y: 3, width: 8, height: 8)),
            ("download", .download, CGRect(x: 204, y: 3, width: 8, height: 8)),
            ("mcp", .connect, CGRect(x: 213, y: 3, width: 8, height: 8)),
        ]
        static let seek = CGRect(x: 223, y: 4, width: 19, height: 6)
    }

    private var dragValue: Double?   // 끄는 동안의 슬라이더 값
    private var marqueeOffset: CGFloat = 0
    private var flashFrames = 0
    private var lastMarqueeText = ""
    private var bars = [Float](repeating: 0, count: 19)
    private var peaks = [Float](repeating: 0, count: 19)
    private let analyzer = SpectrumAnalyzer(size: 1024)

    init() { super.init(kind: .main) }
    required init?(coder: NSCoder) { fatalError() }

    override var resizeRect: CGRect? { isShaded ? nil : L.grip }

    // MARK: 그리기

    override func drawContent() {
        let t = theme
        let size = baseSize
        Draw.body(CGRect(origin: .zero, size: size), t)
        if isShaded {
            drawShaded(t)
            return
        }
        Draw.titleBar(CGRect(x: 0, y: 0, width: 275, height: 14), t, active: isActive, title: "Hossam SoriAmp")
        Draw.titleButton(L.options, .options, t, pressed: isPressed("options"))
        Draw.titleButton(L.minimize, .minimize, t, pressed: isPressed("minimize"))
        Draw.titleButton(L.shade, .shade, t, pressed: isPressed("shade"))
        Draw.titleButton(L.close, .close, t, pressed: isPressed("close"))

        drawClutter(t)
        drawLCD(t)
        drawInfo(t)
        drawSliders(t)
        drawToggles(t)
        drawTransport(t)
        drawLogo(t)
        Draw.grip(L.grip, t)
    }

    private func drawClutter(_ t: Theme) {
        Draw.sunken(L.clutter, t, fill: t.body.mixed(with: t.bodyDark, 0.4).ns)
        let wm = WindowManager.shared
        let on = [false, wm.alwaysOnTop, false, wm.scale >= 3.5, false]
        for (i, ch) in L.clutterLetters.enumerated() {
            let r = CGRect(x: L.clutter.minX, y: L.clutter.minY + 1 + CGFloat(i) * 8.2, width: 8, height: 8)
            let lit = on[i] || isPressed("clutter\(i)")
            Draw.text(ch, in: r, size: 5.5, color: (lit ? t.accent : t.buttonText.mixed(with: t.body, 0.4)).ns,
                      weight: .bold, align: .center)
        }
    }

    /// 앨범 아트 모드에서 보여 줄 커버. 커버가 없는 곡은 보통 배치로 그림
    private var shownArt: NSImage? { controller.visMode == .artwork ? controller.artwork : nil }

    private func drawLCD(_ t: Theme) {
        Draw.sunken(L.lcd, t, fill: t.display.ns)
        // 앨범 아트 모드: 왼쪽에 커버, 오른쪽에 상태·시간·작은 스펙트럼
        let art = shownArt
        if let art { Draw.image(art, in: L.art) }
        let status = art == nil ? L.status : L.artStatus
        let timeRect = art == nil ? L.time : L.artTime
        // 커버 옆은 좁아서 100분이 넘으면 글자를 줄임
        let timeSize: CGFloat = art == nil ? 14.5 : (controller.duration >= 6000 ? 8.5 : 10)
        // 재생 상태 아이콘
        let c = t.displayText.ns
        if controller.isResolving {
            let phase = Int(Date().timeIntervalSince1970 * 4) % 2 == 0
            Draw.icon(.play, in: status, phase ? c : t.displayDim.ns)
        } else if controller.isPlaying {
            Draw.icon(.play, in: status, c)
        } else if controller.isPaused {
            Draw.icon(.pause, in: status, c)
        } else {
            Draw.icon(.stop, in: status, t.displayDim.ns)
        }
        // 시간: 일시정지 중에는 깜빡임
        let hasSource = controller.engine.hasSource
        if hasSource && !(controller.isPaused && Int(Date().timeIntervalSince1970 * 2) % 2 == 1) {
            let cur = controller.currentTime
            let dur = controller.duration
            let remaining = controller.showRemaining && dur > 0
            let s = (remaining ? "-" : " ") + TimeFormat.clock(remaining ? dur - cur : cur)
            Draw.text(s, in: timeRect, size: timeSize, color: c, weight: .semibold, align: .right, mono: true)
        }
        drawVis(t, in: art == nil ? L.vis : L.artVis, bands: art == nil ? 19 : 9, dots: art == nil)
    }

    private func drawVis(_ t: Theme, in r: CGRect, bands: Int, dots showDots: Bool) {
        let mode = controller.visMode
        // 바탕 점무늬
        let dots = t.vis[1].ns
        var y = r.minY + 1
        while showDots && y < r.maxY {
            var x = r.minX + 1
            while x < r.maxX {
                Draw.fill(CGRect(x: x, y: y, width: 0.5, height: 0.5), dots)
                x += 2
            }
            y += 2
        }
        guard mode != .off else { return }
        let snap = controller.engine.visSnapshot()
        // 앨범 아트 모드에서도 커버 옆에 작은 스펙트럼을 보여 줌(커버가 없으면 일반 스펙트럼)
        if mode == .spectrum || mode == .artwork {
            let fresh = analyzer.bands(snap.samples, count: bands, sampleRate: snap.rate)
            let fall = Float(0.02 + controller.visFalloff * 0.06)
            for i in 0..<bands {
                bars[i] = max(fresh[i], bars[i] - fall)
                peaks[i] = max(bars[i], peaks[i] - fall * 0.35)
                let h = CGFloat(bars[i]) * r.height
                let x = r.minX + CGFloat(i) * 4
                // 위는 빨강, 아래는 초록: 높이에 따라 색 줄을 쌓음
                let rows = Int(ceil(h))
                for row in 0..<rows {
                    let yy = r.maxY - CGFloat(row + 1)
                    let idx = 2 + min(15, max(0, Int(r.height) - 1 - row))
                    Draw.fill(CGRect(x: x, y: max(yy, r.maxY - h), width: 3, height: min(1, h - CGFloat(row))), t.vis[idx].ns)
                }
                if controller.visPeaks && peaks[i] > 0.02 {
                    let py = r.maxY - CGFloat(peaks[i]) * r.height
                    Draw.fill(CGRect(x: x, y: max(r.minY, py - 0.75), width: 3, height: 0.75), t.vis[23].ns)
                }
            }
        } else {
            let s = snap.samples
            guard !s.isEmpty else { return }
            let path = NSBezierPath()
            let n = 76
            for i in 0..<n {
                let v = CGFloat(max(-1, min(1, s[i * s.count / n] * 1.6)))
                let p = CGPoint(x: r.minX + CGFloat(i), y: r.midY - v * (r.height / 2 - 0.5))
                if i == 0 { path.move(to: p) } else { path.line(to: p) }
            }
            path.lineWidth = 0.6
            t.vis[18].ns.setStroke()
            path.stroke()
        }
    }

    private func drawInfo(_ t: Theme) {
        Draw.sunken(L.marquee, t, fill: t.display.ns)
        let text = controller.activeFlash ?? controller.marqueeText
        drawMarquee(text, in: L.marquee.insetBy(dx: 2, dy: 0), t)

        Draw.sunken(L.kbps, t, fill: t.display.ns)
        Draw.sunken(L.khz, t, fill: t.display.ns)
        let has = controller.engine.hasSource
        if has {
            let kbps = controller.kbps > 0 ? (controller.kbps > 999 ? String(controller.kbps / 1000) + "M" : String(controller.kbps)) : ""
            Draw.text(kbps, in: L.kbps, size: 6.5, color: t.displayText.ns, weight: .medium, align: .center, mono: true)
            Draw.text(controller.khz > 0 ? String(controller.khz) : "", in: L.khz, size: 6.5, color: t.displayText.ns,
                      weight: .medium, align: .center, mono: true)
        }
        Draw.text("kbps", in: CGRect(x: L.kbps.maxX + 1.5, y: L.kbps.minY, width: 20, height: 10), size: 5.5,
                  color: t.buttonText.ns)
        Draw.text("kHz", in: CGRect(x: L.khz.maxX + 1.5, y: L.khz.minY, width: 20, height: 10), size: 5.5,
                  color: t.buttonText.ns)
        let ch = has ? controller.channels : 0
        Draw.text("MONO", in: L.mono, size: 5.5, color: (ch == 1 ? t.accent : t.displayDim).ns, weight: .bold, align: .center)
        Draw.text("STEREO", in: L.stereo, size: 5.5, color: (ch >= 2 ? t.accent : t.displayDim).ns, weight: .bold, align: .center)
    }

    private func drawMarquee(_ text: String, in r: CGRect, _ t: Theme) {
        let size: CGFloat = 7.5
        let w = Draw.textWidth(text, size: size, weight: .medium)
        NSGraphicsContext.saveGraphicsState()
        NSBezierPath(rect: r).addClip()
        if text != lastMarqueeText {
            lastMarqueeText = text
            marqueeOffset = 0
            flashFrames = 0
        }
        if w > r.width && controller.activeFlash != nil {
            // 긴 안내는 1초 멈췄다가 끝까지 한 번 흐름. 시간은 showFlash가 글 길이에 맞춰 늘려 둠
            flashFrames += 1
            if flashFrames > 30 { marqueeOffset = min(w - r.width, marqueeOffset + 1.2) }
            Draw.text(text, in: CGRect(x: r.minX - marqueeOffset, y: r.minY, width: w + 2, height: r.height), size: size,
                      color: t.displayText.ns, weight: .medium)
        } else if w > r.width && controller.scrollTitle {
            let gap: CGFloat = 30
            marqueeOffset += 0.6
            if marqueeOffset > w + gap { marqueeOffset = 0 }
            for k in 0..<2 {
                let x = r.minX - marqueeOffset + CGFloat(k) * (w + gap)
                Draw.text(text, in: CGRect(x: x, y: r.minY, width: w + 2, height: r.height), size: size,
                          color: t.displayText.ns, weight: .medium)
            }
        } else {
            Draw.text(text, in: CGRect(x: r.minX, y: r.minY, width: max(w + 2, r.width), height: r.height), size: size,
                      color: t.displayText.ns, weight: .medium)
        }
        NSGraphicsContext.restoreGraphicsState()
    }

    private func sliderValue(_ id: String) -> Double {
        if pressedID == id, let v = dragValue { return v }
        switch id {
        case "volume": return controller.volume
        case "balance": return controller.balance
        default:
            let d = controller.duration
            return d > 0 ? controller.currentTime / d : 0
        }
    }

    private func drawSliders(_ t: Theme) {
        // 볼륨
        let v = sliderValue("volume")
        Draw.hTrack(L.volume, t, fill: CGFloat(v), color: Draw.levelColor(v, t))
        Draw.thumb(CGRect(x: L.volume.minX + CGFloat(v) * (L.volume.width - L.thumbW), y: L.volume.minY + 1,
                          width: L.thumbW, height: 11), t, pressed: pressedID == "volume")
        // 밸런스: 가운데에서 벌어지는 만큼 채움
        let b = sliderValue("balance")
        Draw.hTrack(L.balance, t, fill: CGFloat((b + 1) / 2), color: Draw.levelColor(abs(b), t), fromCenter: true)
        Draw.thumb(CGRect(x: L.balance.minX + CGFloat((b + 1) / 2) * (L.balance.width - L.thumbW), y: L.balance.minY + 1,
                          width: L.thumbW, height: 11), t, pressed: pressedID == "balance")
        // 탐색 막대
        let groove = L.seek.insetBy(dx: 0, dy: 2)
        Draw.sunken(groove, t, fill: t.display.ns)
        if controller.engine.canSeek && controller.duration > 0 {
            let f = CGFloat(sliderValue("seek"))
            Draw.fill(CGRect(x: groove.minX + 0.75, y: groove.minY + 0.75, width: (groove.width - 1.5) * f,
                             height: groove.height - 1.5), t.accent.mixed(with: t.display, 0.55).ns)
            Draw.thumb(CGRect(x: L.seek.minX + f * (L.seek.width - L.seekThumbW), y: L.seek.minY, width: L.seekThumbW,
                              height: L.seek.height), t, pressed: pressedID == "seek")
        }
    }

    private func drawToggles(_ t: Theme) {
        let wm = WindowManager.shared
        toggle(L.eqButton, "EQ", on: wm.isVisible(.eq), id: "eqbtn", t)
        toggle(L.plButton, "PL", on: wm.isVisible(.playlist), id: "plbtn", t)
        toggle(L.shuffle, "SHUFFLE", on: controller.shuffle, id: "shuffle", t)
        toggle(L.repeatButton, "REP", on: controller.repeatOn, id: "repeat", t)
    }

    private func toggle(_ r: CGRect, _ label: String, on: Bool, id: String, _ t: Theme) {
        Draw.button(r, t, pressed: isPressed(id))
        Draw.led(CGRect(x: r.minX + 3, y: r.midY - 1.25, width: 2.5, height: 2.5), on: on, t)
        Draw.text(label, in: CGRect(x: r.minX + 6, y: r.minY, width: r.width - 7, height: r.height), size: 5.5,
                  color: t.buttonText.ns, weight: .bold, align: .center)
    }

    private func drawTransport(_ t: Theme) {
        for (id, icon, r) in L.transport {
            Draw.button(r, t, pressed: isPressed(id))
            let s: CGFloat = ["eject", "download", "mcp"].contains(id) ? 6.5 : 7
            Draw.icon(icon, in: CGRect(x: r.midX - s / 2, y: r.midY - s / 2, width: s, height: s), t.buttonText.ns)
        }
    }

    /// 로고: 동심원 음파
    private func drawLogo(_ t: Theme) {
        let r = L.logo
        let c = t.accent.ns
        let center = CGPoint(x: r.minX + 6, y: r.midY)
        Draw.fill(CGRect(x: center.x - 1.4, y: center.y - 1.4, width: 2.8, height: 2.8), c)
        for k in 1...3 {
            let rad = CGFloat(k) * 2.8
            let p = NSBezierPath()
            p.appendArc(withCenter: center, radius: rad, startAngle: -45, endAngle: 45)
            p.lineWidth = 0.8
            c.withAlphaComponent(1 - CGFloat(k) * 0.22).setStroke()
            p.stroke()
        }
    }

    private func drawShaded(_ t: Theme) {
        let bar = CGRect(x: 0, y: 0, width: 275, height: 14)
        let base = isActive ? t.titleActive : t.titleInactive
        NSGradient(starting: base.mixed(with: t.bodyLight, 0.25).ns, ending: base.mixed(with: t.bodyDark, 0.2).ns)?
            .draw(in: bar, angle: 90)
        Draw.titleButton(L.options, .options, t, pressed: isPressed("options"))
        Draw.sunken(S.title, t, fill: t.display.ns)
        drawMarquee(controller.activeFlash ?? controller.marqueeText, in: S.title.insetBy(dx: 1.5, dy: 0), t)
        Draw.sunken(S.time, t, fill: t.display.ns)
        if controller.engine.hasSource {
            Draw.text(TimeFormat.clock(controller.currentTime), in: S.time, size: 7.5, color: t.displayText.ns,
                      weight: .semibold, align: .center, mono: true)
        }
        for (id, icon, r) in S.transport {
            Draw.icon(icon, in: r.insetBy(dx: 1.2, dy: 1.2), (isPressed(id) ? t.accent : t.titleText).ns)
        }
        Draw.sunken(S.seek, t, fill: t.display.ns)
        if controller.duration > 0 {
            let f = CGFloat(sliderValue("seek"))
            Draw.fill(CGRect(x: S.seek.minX + 0.5, y: S.seek.minY + 0.5, width: (S.seek.width - 1) * f,
                             height: S.seek.height - 1), t.accent.ns)
        }
        Draw.titleButton(L.minimize, .minimize, t, pressed: isPressed("minimize"))
        Draw.titleButton(L.shade, .shade, t, pressed: isPressed("shade"))
        Draw.titleButton(L.close, .close, t, pressed: isPressed("close"))
    }

    // MARK: 마우스

    /// 누를 수 있는 곳 목록(id, 영역)
    private var hitAreas: [(String, CGRect)] {
        var a: [(String, CGRect)] = [("options", L.options), ("minimize", L.minimize), ("shade", L.shade), ("close", L.close)]
        if isShaded {
            a += S.transport.map { ($0.0, $0.2) }
            a.append(("seek", S.seek))
            return a
        }
        for i in 0..<5 {
            a.append(("clutter\(i)", CGRect(x: L.clutter.minX, y: L.clutter.minY + 1 + CGFloat(i) * 8.2, width: 8, height: 8)))
        }
        a += L.transport.map { ($0.0, $0.2) }
        // 앨범 아트 모드에서는 시간이 오른쪽에 작게 나오고 나머지는 커버와 작은 스펙트럼임
        a += shownArt == nil ? [("time", L.time), ("vis", L.vis)] : [("time", L.artTime), ("vis", L.lcd)]
        a += [("volume", L.volume), ("balance", L.balance), ("seek", L.seek),
              ("eqbtn", L.eqButton), ("plbtn", L.plButton), ("shuffle", L.shuffle), ("repeat", L.repeatButton),
              ("logo", L.logo)]
        return a
    }

    private func rect(_ id: String) -> CGRect? { hitAreas.first { $0.0 == id }?.1 }

    private let mcpTip: NSString = "AI 연결 (MCP 등록)"  // addToolTip은 owner를 붙잡아 두지 않으므로 들고 있음

    /// 배율을 바꾸거나 접으면 창 크기가 바뀌므로 그때마다 도움말 자리를 다시 잡음
    override func setFrameSize(_ newSize: NSSize) {
        super.setFrameSize(newSize)
        removeAllToolTips()
        if let r = rect("mcp") { addToolTip(viewRect(r), owner: mcpTip, userData: nil) }
    }

    override func controlDown(_ p: CGPoint, _ e: NSEvent) -> Bool {
        guard let (id, _) = hitAreas.first(where: { $0.1.contains(p) }) else { return false }
        if id == "seek" && !controller.engine.canSeek { return false }
        pressedID = id
        pressedInside = true
        switch id {
        case "time":
            controller.showRemaining.toggle()
            pressedID = nil
        case "vis":
            let all = VisMode.allCases
            controller.visMode = all[(all.firstIndex(of: controller.visMode)! + 1) % all.count]
            pressedID = nil
        case "volume", "balance", "seek":
            updateSlider(id, p)
        case "options":
            pressedID = nil
            Menus.popUp(Menus.mainMenuItems(), in: self, at: CGPoint(x: L.options.minX, y: L.options.maxY))
        case "clutter0":
            pressedID = nil
            Menus.popUp(Menus.mainMenuItems(), in: self, at: CGPoint(x: L.clutter.maxX, y: L.clutter.minY))
        case "clutter4":
            pressedID = nil
            Menus.popUp(Menus.visMenu(), in: self, at: CGPoint(x: L.clutter.maxX, y: L.clutter.minY + 33))
        default: break
        }
        needsDisplay = true
        return true
    }

    override func controlDragged(_ p: CGPoint, _ e: NSEvent) {
        guard let id = pressedID, let r = rect(id) else { return }
        if ["volume", "balance", "seek"].contains(id) {
            updateSlider(id, p)
        } else {
            pressedInside = r.contains(p)
        }
        needsDisplay = true
    }

    override func controlUp(_ p: CGPoint, _ e: NSEvent) {
        defer {
            pressedID = nil
            dragValue = nil
            needsDisplay = true
        }
        guard let id = pressedID, let r = rect(id) else { return }
        if id == "seek", let v = dragValue {
            controller.seek(to: v * controller.duration)
            return
        }
        guard r.contains(p), !["volume", "balance"].contains(id) else { return }
        perform(id, e)
    }

    private func updateSlider(_ id: String, _ p: CGPoint) {
        let r = rect(id)!
        let thumb = id == "seek" ? (isShaded ? 0 : L.seekThumbW) : L.thumbW
        let f = Double(max(0, min(1, (p.x - r.minX - thumb / 2) / max(1, r.width - thumb))))
        switch id {
        case "volume":
            controller.volume = f
            dragValue = f
            controller.showFlash("볼륨: \(Int((f * 100).rounded()))%")
        case "balance":
            var b = f * 2 - 1
            if abs(b) < 0.08 { b = 0 }  // 가운데 근처는 정확히 가운데로
            controller.balance = b
            dragValue = b
            let pct = Int((abs(b) * 100).rounded())
            controller.showFlash(b == 0 ? "밸런스: 가운데" : "밸런스: \(pct)% \(b < 0 ? "왼쪽" : "오른쪽")")
        default:
            dragValue = f
            let d = controller.duration
            controller.showFlash("탐색: \(TimeFormat.clock(f * d))/\(TimeFormat.clock(d)) (\(Int(f * 100))%)")
        }
    }

    private func perform(_ id: String, _ e: NSEvent) {
        let wm = WindowManager.shared
        switch id {
        case "prev": controller.transportButton(next: false, clickCount: e.clickCount)
        case "play": controller.play()
        case "pause": controller.pause()
        case "stop": controller.stop()
        case "next": controller.transportButton(next: true, clickCount: e.clickCount)
        case "eject": Menus.openFiles(replace: true)
        case "download": DownloadWindow.show()
        case "mcp": McpPanel.show()
        case "eqbtn": wm.toggleVisible(.eq)
        case "plbtn": wm.toggleVisible(.playlist)
        case "shuffle": controller.shuffle.toggle()
        case "repeat": controller.repeatOn.toggle()
        case "logo": Menus.showAbout()
        case "minimize": wm.minimizeAll()
        case "shade": wm.toggleShade(.main)
        case "close": wm.hideToTray()
        case "clutter1": wm.setAlwaysOnTop(!wm.alwaysOnTop)
        case "clutter2": FileInfoPanel.show(for: controller.currentTrack)
        case "clutter3": wm.setScale(wm.scale >= 3.5 ? wm.scale / 2 : wm.scale * 2)
        default: break
        }
    }

    override func dropped(_ urls: [URL], at p: CGPoint) {
        // 메인 창에 놓으면 목록을 바꾸고 바로 재생(Winamp와 같음)
        controller.add(urls, replace: true)
    }
}
