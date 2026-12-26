import AppKit
import SoriAmpCore

/// 이퀄라이저 창. 배치는 Winamp 2.x EQ 창(275×116)과 같음
final class EQView: BaseView {
    private enum L {
        static let shade = CGRect(x: 254, y: 3, width: 9, height: 9)
        static let close = CGRect(x: 264, y: 3, width: 9, height: 9)
        static let on = CGRect(x: 14, y: 18, width: 26, height: 12)
        static let auto = CGRect(x: 40, y: 18, width: 32, height: 12)
        static let graph = CGRect(x: 86, y: 17, width: 113, height: 19)
        static let presets = CGRect(x: 217, y: 18, width: 44, height: 12)
        static let headroom = CGRect(x: 202, y: 33, width: 59, height: 3)
        static let preamp = CGRect(x: 21, y: 38, width: 14, height: 63)
        static let thumb: CGFloat = 11
        static func band(_ i: Int) -> CGRect { CGRect(x: 78 + CGFloat(i) * 18, y: 38, width: 14, height: 63) }
    }

    private var dragIndex: Int?  // -1은 프리앰프

    init() { super.init(kind: .eq) }
    required init?(coder: NSCoder) { fatalError() }

    // MARK: 그리기

    override func drawContent() {
        let t = theme
        Draw.body(CGRect(origin: .zero, size: baseSize), t)
        if isShaded {
            let bar = CGRect(x: 0, y: 0, width: 275, height: 14)
            Draw.titleBar(bar, t, active: isActive, title: "이퀄라이저 " + (controller.eqOn ? "켜짐" : "꺼짐"))
            Draw.titleButton(L.shade, .shade, t, pressed: isPressed("shade"))
            Draw.titleButton(L.close, .close, t, pressed: isPressed("close"))
            return
        }
        Draw.titleBar(CGRect(x: 0, y: 0, width: 275, height: 14), t, active: isActive, title: "이퀄라이저")
        Draw.titleButton(L.shade, .shade, t, pressed: isPressed("shade"))
        Draw.titleButton(L.close, .close, t, pressed: isPressed("close"))

        toggle(L.on, "ON", on: controller.eqOn, id: "on", t)
        toggle(L.auto, "AUTO", on: controller.eqAuto, id: "auto", t)
        Draw.button(L.presets, t, pressed: isPressed("presets"))
        Draw.text("프리셋", in: L.presets, size: 6, color: t.buttonText.ns, weight: .bold, align: .center)
        drawGraph(t)

        // 찌그러짐 방지 표시
        let hr = controller.eqHeadroom
        Draw.led(CGRect(x: L.headroom.minX, y: L.headroom.minY - 0.5, width: 3, height: 3), on: hr, t)
        Draw.text("클리핑 방지", in: CGRect(x: L.headroom.minX + 4, y: L.headroom.minY - 2.5, width: 55, height: 7), size: 4.8,
                  color: t.bodyText.mixed(with: t.body, 0.25).ns)

        // dB 눈금
        let labelColor = t.bodyText.mixed(with: t.body, 0.2).ns
        Draw.text("+12db", in: CGRect(x: 42, y: 37, width: 30, height: 8), size: 5, color: labelColor)
        Draw.text("+0db", in: CGRect(x: 42, y: 65.5, width: 30, height: 8), size: 5, color: labelColor)
        Draw.text("-12db", in: CGRect(x: 42, y: 94, width: 30, height: 8), size: 5, color: labelColor)

        slider(L.preamp, value: controller.preamp, index: -1, t)
        Draw.text("PREAMP", in: CGRect(x: L.preamp.minX - 8, y: 104, width: 30, height: 7), size: 4.8, color: labelColor,
                  weight: .medium, align: .center)
        for i in 0..<10 {
            let r = L.band(i)
            slider(r, value: controller.eqBands[i], index: i, t)
            Draw.text(EQPreset.labels[i], in: CGRect(x: r.minX - 4, y: 104, width: r.width + 8, height: 7), size: 5,
                      color: labelColor, weight: .medium, align: .center)
        }
    }

    private func toggle(_ r: CGRect, _ label: String, on: Bool, id: String, _ t: Theme) {
        Draw.button(r, t, pressed: isPressed(id))
        Draw.led(CGRect(x: r.minX + 3, y: r.midY - 1.25, width: 2.5, height: 2.5), on: on, t)
        Draw.text(label, in: CGRect(x: r.minX + 6, y: r.minY, width: r.width - 7, height: r.height), size: 5.5,
                  color: t.buttonText.ns, weight: .bold, align: .center)
    }

    private func y(for value: Double, in r: CGRect) -> CGFloat {
        let f = CGFloat((12 - value) / 24)
        return r.minY + f * (r.height - L.thumb)
    }

    private func slider(_ r: CGRect, value: Double, index: Int, _ t: Theme) {
        let groove = CGRect(x: r.midX - 2, y: r.minY, width: 4, height: r.height)
        Draw.sunken(groove, t, fill: t.display.ns)
        let thumbY = y(for: value, in: r)
        let center = y(for: 0, in: r) + L.thumb / 2
        let ty = thumbY + L.thumb / 2
        Draw.fill(CGRect(x: groove.minX + 0.75, y: min(center, ty), width: groove.width - 1.5, height: abs(ty - center)),
                  Draw.levelColor(abs(value) / 12, t))
        Draw.line(CGPoint(x: r.minX, y: center), CGPoint(x: r.minX + 2, y: center), t.bodyLight.ns)
        Draw.line(CGPoint(x: r.maxX - 2, y: center), CGPoint(x: r.maxX, y: center), t.bodyLight.ns)
        Draw.thumb(CGRect(x: r.midX - L.thumb / 2, y: thumbY, width: L.thumb, height: L.thumb), t,
                   pressed: dragIndex == index)
    }

    /// 밴드 값을 부드러운 곡선으로 보여 줌
    private func drawGraph(_ t: Theme) {
        let r = L.graph
        Draw.sunken(r, t, fill: t.display.ns)
        let inner = r.insetBy(dx: 2, dy: 2)
        Draw.line(CGPoint(x: inner.minX, y: inner.midY), CGPoint(x: inner.maxX, y: inner.midY), t.displayDim.ns, width: 0.4)
        let pre = inner.midY - CGFloat(controller.preamp / 12) * inner.height / 2
        Draw.line(CGPoint(x: inner.minX, y: pre), CGPoint(x: inner.maxX, y: pre), t.displayDim.mixed(with: t.displayText, 0.3).ns,
                  width: 0.4)
        let v = controller.eqBands
        let pts = v.enumerated().map { i, g in
            CGPoint(x: inner.minX + CGFloat(i) * inner.width / 9, y: inner.midY - CGFloat(g / 12) * inner.height / 2)
        }
        let path = NSBezierPath()
        path.move(to: pts[0])
        for i in 0..<(pts.count - 1) {
            // 카트멀-롬 곡선을 베지어로 바꿔 매끄럽게 이음
            let p0 = pts[max(0, i - 1)], p1 = pts[i], p2 = pts[i + 1], p3 = pts[min(pts.count - 1, i + 2)]
            let c1 = CGPoint(x: p1.x + (p2.x - p0.x) / 6, y: p1.y + (p2.y - p0.y) / 6)
            let c2 = CGPoint(x: p2.x - (p3.x - p1.x) / 6, y: p2.y - (p3.y - p1.y) / 6)
            path.curve(to: p2, controlPoint1: c1, controlPoint2: c2)
        }
        path.lineWidth = 0.8
        (controller.eqOn ? t.displayText : t.displayDim).ns.setStroke()
        NSGraphicsContext.saveGraphicsState()
        NSBezierPath(rect: inner).addClip()
        path.stroke()
        NSGraphicsContext.restoreGraphicsState()
    }

    // MARK: 마우스

    private var buttons: [(String, CGRect)] {
        var a = [("shade", L.shade), ("close", L.close)]
        if !isShaded {
            a += [("on", L.on), ("auto", L.auto), ("presets", L.presets),
                  ("headroom", L.headroom.insetBy(dx: 0, dy: -2.5))]
        }
        return a
    }

    override func controlDown(_ p: CGPoint, _ e: NSEvent) -> Bool {
        if let (id, _) = buttons.first(where: { $0.1.contains(p) }) {
            if id == "presets" {
                Menus.popUp(Menus.presetMenu(), in: self, at: CGPoint(x: L.presets.minX, y: L.presets.maxY))
                return true
            }
            pressedID = id
            pressedInside = true
            needsDisplay = true
            return true
        }
        guard !isShaded else { return false }
        let sliders = [(-1, L.preamp)] + (0..<10).map { ($0, L.band($0)) }
        guard let (idx, _) = sliders.first(where: { $0.1.insetBy(dx: -2, dy: 0).contains(p) }) else { return false }
        dragIndex = idx
        if e.clickCount == 2 {
            set(idx, 0)  // 두 번 누르면 0dB로
        } else {
            setFromPoint(idx, p)
        }
        return true
    }

    override func controlDragged(_ p: CGPoint, _ e: NSEvent) {
        if let idx = dragIndex {
            setFromPoint(idx, p)
        } else if let id = pressedID, let r = buttons.first(where: { $0.0 == id })?.1 {
            pressedInside = r.contains(p)
            needsDisplay = true
        }
    }

    override func controlUp(_ p: CGPoint, _ e: NSEvent) {
        defer {
            dragIndex = nil
            pressedID = nil
            needsDisplay = true
        }
        guard dragIndex == nil, let id = pressedID, let r = buttons.first(where: { $0.0 == id })?.1, r.contains(p) else { return }
        switch id {
        case "shade": WindowManager.shared.toggleShade(.eq)
        case "close": WindowManager.shared.setVisible(.eq, false)
        case "on": controller.eqOn.toggle()
        case "auto": controller.eqAuto.toggle()
        case "headroom": controller.eqHeadroom.toggle()
        default: break
        }
    }

    private func setFromPoint(_ idx: Int, _ p: CGPoint) {
        let r = idx < 0 ? L.preamp : L.band(idx)
        let f = Double((p.y - r.minY - L.thumb / 2) / (r.height - L.thumb))
        var v = 12 - max(0, min(1, f)) * 24
        if abs(v) < 0.6 { v = 0 }
        set(idx, (v * 10).rounded() / 10)
    }

    private func set(_ idx: Int, _ v: Double) {
        if idx < 0 {
            controller.preamp = v
            controller.showFlash(String(format: "프리앰프: %+.1f dB", v))
        } else {
            controller.eqBands[idx] = v
            let hz = EQPreset.labels[idx]
            controller.showFlash(String(format: "EQ %@Hz: %+.1f dB", hz, v))
        }
    }
}
