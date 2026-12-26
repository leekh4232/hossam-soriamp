import AppKit
import SoriAmpCore

extension RGB {
    var ns: NSColor { NSColor(srgbRed: r, green: g, blue: b, alpha: 1) }
}

/// 모든 화면 요소를 코드로 그림. 좌표는 Winamp 원래 크기(메인 창 275×116) 기준이고
/// 그리기 전에 배율을 곱하므로 창을 키워도 선과 글자가 선명함
enum Draw {
    /// 그림을 칸에 꽉 차게(가운데를 잘라) 그림. 유튜브 썸네일처럼 가로로 긴 그림도 정사각형 칸에 맞춤
    static func image(_ image: NSImage, in r: CGRect) {
        let size = image.size
        guard size.width > 0, size.height > 0 else { return }
        let k = max(r.width / size.width, r.height / size.height)
        let crop = CGRect(x: (size.width - r.width / k) / 2, y: (size.height - r.height / k) / 2,
                          width: r.width / k, height: r.height / k)
        NSGraphicsContext.current?.imageInterpolation = .high
        image.draw(in: r, from: crop, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
    }

    static func fill(_ r: CGRect, _ c: NSColor) {
        c.setFill()
        r.fill()
    }

    static func line(_ a: CGPoint, _ b: CGPoint, _ c: NSColor, width: CGFloat = 0.5) {
        let p = NSBezierPath()
        p.move(to: a)
        p.line(to: b)
        p.lineWidth = width
        c.setStroke()
        p.stroke()
    }

    /// 창 바탕: 은은한 세로 그라데이션 + 바깥 입체 테두리
    static func body(_ r: CGRect, _ t: Theme) {
        NSGradient(starting: t.body.mixed(with: t.bodyLight, 0.18).ns, ending: t.body.mixed(with: t.bodyDark, 0.25).ns)?
            .draw(in: r, angle: 90)
        raised(r, t)
    }

    static func raised(_ r: CGRect, _ t: Theme, pressed: Bool = false) {
        let light = (pressed ? t.bodyDark : t.bodyLight).ns
        let dark = (pressed ? t.bodyLight : t.bodyDark).ns
        let i = r.insetBy(dx: 0.25, dy: 0.25)
        line(CGPoint(x: i.minX, y: i.minY), CGPoint(x: i.maxX, y: i.minY), light)
        line(CGPoint(x: i.minX, y: i.minY), CGPoint(x: i.minX, y: i.maxY), light)
        line(CGPoint(x: i.minX, y: i.maxY), CGPoint(x: i.maxX, y: i.maxY), dark)
        line(CGPoint(x: i.maxX, y: i.minY), CGPoint(x: i.maxX, y: i.maxY), dark)
    }

    /// 움푹 들어간 판(LCD, 목록)
    static func sunken(_ r: CGRect, _ t: Theme, fill c: NSColor) {
        fill(r, c)
        raised(r, t, pressed: true)
    }

    static func button(_ r: CGRect, _ t: Theme, pressed: Bool, highlighted: Bool = false) {
        let base = highlighted ? t.button.mixed(with: t.accent, 0.25) : t.button
        let top = pressed ? base.mixed(with: t.bodyDark, 0.25) : base.mixed(with: t.bodyLight, 0.35)
        let bottom = pressed ? base.mixed(with: t.bodyDark, 0.05) : base.mixed(with: t.bodyDark, 0.2)
        let path = NSBezierPath(roundedRect: r, xRadius: 1.2, yRadius: 1.2)
        NSGradient(starting: top.ns, ending: bottom.ns)?.draw(in: path, angle: 90)
        t.bodyDark.ns.withAlphaComponent(0.9).setStroke()
        path.lineWidth = 0.5
        path.stroke()
    }

    static func titleBar(_ r: CGRect, _ t: Theme, active: Bool, title: String) {
        let base = active ? t.titleActive : t.titleInactive
        NSGradient(starting: base.mixed(with: t.bodyLight, 0.25).ns, ending: base.mixed(with: t.bodyDark, 0.2).ns)?
            .draw(in: r, angle: 90)
        let size: CGFloat = 7
        let w = textWidth(title, size: size, weight: .bold)
        let textRect = CGRect(x: r.midX - w / 2 - 4, y: r.minY, width: w + 8, height: r.height)
        // 제목 양옆의 가로줄 장식
        let grip = t.titleText.mixed(with: base, active ? 0.55 : 0.75).ns
        for y in stride(from: r.minY + 4, through: r.maxY - 4, by: 2) {
            line(CGPoint(x: r.minX + 18, y: y), CGPoint(x: textRect.minX, y: y), grip, width: 0.5)
            line(CGPoint(x: textRect.maxX, y: y), CGPoint(x: r.maxX - 34, y: y), grip, width: 0.5)
        }
        text(title, in: textRect, size: size, color: t.titleText.mixed(with: base, active ? 0 : 0.4).ns,
             weight: .bold, align: .center)
    }

    /// 제목줄 오른쪽 작은 버튼(최소화·접기·닫기)
    enum TitleButton {
        case options
        case minimize
        case shade
        case close
    }

    static func titleButton(_ r: CGRect, _ kind: TitleButton, _ t: Theme, pressed: Bool) {
        button(r, t, pressed: pressed)
        let c = t.buttonText.ns
        let i = r.insetBy(dx: 2.2, dy: 2.2)
        switch kind {
        case .options:
            for k in 0..<3 {
                let y = i.minY + CGFloat(k) * i.height / 2
                line(CGPoint(x: i.minX, y: y), CGPoint(x: i.maxX, y: y), c, width: 0.8)
            }
        case .minimize:
            line(CGPoint(x: i.minX, y: i.maxY), CGPoint(x: i.maxX, y: i.maxY), c, width: 1)
        case .shade:
            let p = NSBezierPath(rect: i)
            p.lineWidth = 0.7
            c.setStroke()
            p.stroke()
            fill(CGRect(x: i.minX, y: i.minY, width: i.width, height: 1.2), c)
        case .close:
            line(CGPoint(x: i.minX, y: i.minY), CGPoint(x: i.maxX, y: i.maxY), c, width: 0.9)
            line(CGPoint(x: i.maxX, y: i.minY), CGPoint(x: i.minX, y: i.maxY), c, width: 0.9)
        }
    }

    // MARK: 글자

    static func font(_ size: CGFloat, weight: NSFont.Weight = .regular, mono: Bool = false) -> NSFont {
        AppFonts.font(size, weight: weight, mono: mono)
    }

    /// 지금 그리는 창의 배율. 글자는 이 배율을 곱한 실제 크기 글꼴로 그려야 선명함
    private static var uiScale: CGFloat { WindowManager.shared.scale }

    static func textWidth(_ s: String, size: CGFloat, weight: NSFont.Weight = .regular, mono: Bool = false) -> CGFloat {
        let k = uiScale
        return (s as NSString).size(withAttributes: [.font: font(size * k, weight: weight, mono: mono)]).width / k
    }

    /// 배율로 늘린 좌표계를 잠시 되돌려 실제 크기 글꼴로 그리고, 글자 기준선을 화면 픽셀에 맞춤
    /// (작은 글꼴을 확대해 그리면 힌팅이 안 맞고 픽셀 경계가 어긋나 흐려 보임)
    static func text(_ s: String, in r: CGRect, size: CGFloat, color: NSColor, weight: NSFont.Weight = .regular,
                     align: NSTextAlignment = .left, mono: Bool = false) {
        guard let ctx = NSGraphicsContext.current?.cgContext else { return }
        let k = uiScale
        let f = font(size * k, weight: weight, mono: mono)
        let para = NSMutableParagraphStyle()
        para.alignment = align
        para.lineBreakMode = .byClipping
        let attrs: [NSAttributedString.Key: Any] = [.font: f, .foregroundColor: color, .paragraphStyle: para]
        // 창이 놓인 모니터의 배율. 주 모니터의 배율을 쓰면 다른 모니터에서 픽셀 경계가 어긋남
        let pixel = 1 / max(1, abs(ctx.convertToDeviceSpace(CGSize(width: 1, height: 1)).width) / k)
        func snap(_ v: CGFloat) -> CGFloat { (v / pixel).rounded() * pixel }
        let h = f.ascender - f.descender
        let rect = CGRect(x: snap(r.minX * k), y: snap(r.midY * k - h / 2), width: r.width * k, height: h)
        ctx.saveGState()
        ctx.scaleBy(x: 1 / k, y: 1 / k)
        ctx.setShouldSmoothFonts(true)
        ctx.setAllowsFontSubpixelPositioning(false)
        ctx.setShouldSubpixelPositionFonts(false)
        (s as NSString).draw(with: rect, options: [.usesLineFragmentOrigin], attributes: attrs)
        ctx.restoreGState()
    }

    /// 켜짐 표시등
    static func led(_ r: CGRect, on: Bool, _ t: Theme) {
        let c = on ? t.accent : t.accent.mixed(with: t.bodyDark, 0.8)
        let p = NSBezierPath(roundedRect: r, xRadius: r.height / 2, yRadius: r.height / 2)
        c.ns.setFill()
        p.fill()
        if on {
            NSGraphicsContext.saveGraphicsState()
            let glow = NSShadow()
            glow.shadowColor = t.accent.ns.withAlphaComponent(0.8)
            glow.shadowBlurRadius = 2
            glow.set()
            p.fill()
            NSGraphicsContext.restoreGraphicsState()
        }
    }

    // MARK: 재생 조작 아이콘

    enum Icon {
        case previous
        case play
        case pause
        case stop
        case next
        case eject
        case download
        case connect
    }

    static func icon(_ kind: Icon, in r: CGRect, _ c: NSColor) {
        c.setFill()
        let s = min(r.width, r.height)
        let box = CGRect(x: r.midX - s / 2, y: r.midY - s / 2, width: s, height: s)
        func tri(_ x0: CGFloat, _ x1: CGFloat, right: Bool) {
            let p = NSBezierPath()
            if right {
                p.move(to: CGPoint(x: x0, y: box.minY))
                p.line(to: CGPoint(x: x1, y: box.midY))
                p.line(to: CGPoint(x: x0, y: box.maxY))
            } else {
                p.move(to: CGPoint(x: x1, y: box.minY))
                p.line(to: CGPoint(x: x0, y: box.midY))
                p.line(to: CGPoint(x: x1, y: box.maxY))
            }
            p.close()
            p.fill()
        }
        let w = box.width
        switch kind {
        case .play:
            tri(box.minX + w * 0.15, box.maxX - w * 0.05, right: true)
        case .pause:
            fill(CGRect(x: box.minX + w * 0.15, y: box.minY, width: w * 0.25, height: box.height), c)
            fill(CGRect(x: box.maxX - w * 0.4, y: box.minY, width: w * 0.25, height: box.height), c)
        case .stop:
            fill(box.insetBy(dx: w * 0.08, dy: w * 0.08), c)
        case .previous:
            fill(CGRect(x: box.minX, y: box.minY, width: w * 0.14, height: box.height), c)
            tri(box.minX + w * 0.12, box.midX + w * 0.06, right: false)
            tri(box.midX, box.maxX, right: false)
        case .next:
            tri(box.minX, box.midX, right: true)
            tri(box.midX - w * 0.06, box.maxX - w * 0.12, right: true)
            fill(CGRect(x: box.maxX - w * 0.14, y: box.minY, width: w * 0.14, height: box.height), c)
        case .eject:
            let p = NSBezierPath()
            p.move(to: CGPoint(x: box.minX, y: box.minY + w * 0.62))
            p.line(to: CGPoint(x: box.midX, y: box.minY))
            p.line(to: CGPoint(x: box.maxX, y: box.minY + w * 0.62))
            p.close()
            p.fill()
            fill(CGRect(x: box.minX, y: box.maxY - w * 0.22, width: w, height: w * 0.22), c)
        case .download:
            // 받침으로 내려오는 화살표
            fill(CGRect(x: box.midX - w * 0.1, y: box.minY, width: w * 0.2, height: w * 0.4), c)
            let p = NSBezierPath()
            p.move(to: CGPoint(x: box.minX + w * 0.2, y: box.minY + w * 0.36))
            p.line(to: CGPoint(x: box.maxX - w * 0.2, y: box.minY + w * 0.36))
            p.line(to: CGPoint(x: box.midX, y: box.minY + w * 0.72))
            p.close()
            p.fill()
            fill(CGRect(x: box.minX, y: box.maxY - w * 0.16, width: w, height: w * 0.16), c)
            fill(CGRect(x: box.minX, y: box.maxY - w * 0.4, width: w * 0.14, height: w * 0.4), c)
            fill(CGRect(x: box.maxX - w * 0.14, y: box.maxY - w * 0.4, width: w * 0.14, height: w * 0.4), c)
        case .connect:
            // 전기 플러그: 두 갈래 핀, 몸통, 줄
            fill(CGRect(x: box.minX + w * 0.22, y: box.minY, width: w * 0.14, height: w * 0.3), c)
            fill(CGRect(x: box.maxX - w * 0.36, y: box.minY, width: w * 0.14, height: w * 0.3), c)
            fill(CGRect(x: box.minX + w * 0.06, y: box.minY + w * 0.3, width: w * 0.88, height: w * 0.16), c)
            let p = NSBezierPath()
            p.move(to: CGPoint(x: box.minX + w * 0.16, y: box.minY + w * 0.46))
            p.line(to: CGPoint(x: box.maxX - w * 0.16, y: box.minY + w * 0.46))
            p.line(to: CGPoint(x: box.maxX - w * 0.32, y: box.minY + w * 0.74))
            p.line(to: CGPoint(x: box.minX + w * 0.32, y: box.minY + w * 0.74))
            p.close()
            p.fill()
            fill(CGRect(x: box.midX - w * 0.07, y: box.minY + w * 0.74, width: w * 0.14, height: w * 0.26), c)
        }
    }

    // MARK: 슬라이더

    /// 가로 슬라이더 홈과 채움. fill은 0~1, color는 채움 색
    static func hTrack(_ r: CGRect, _ t: Theme, fill fraction: CGFloat, color: NSColor, fromCenter: Bool = false) {
        let groove = CGRect(x: r.minX, y: r.midY - 2, width: r.width, height: 4)
        sunken(groove, t, fill: t.display.ns)
        let inner = groove.insetBy(dx: 0.75, dy: 0.75)
        var bar: CGRect
        if fromCenter {
            let mid = inner.midX
            let x = inner.minX + inner.width * fraction
            bar = CGRect(x: min(mid, x), y: inner.minY, width: abs(x - mid), height: inner.height)
        } else {
            bar = CGRect(x: inner.minX, y: inner.minY, width: inner.width * fraction, height: inner.height)
        }
        fill(bar, color)
    }

    static func thumb(_ r: CGRect, _ t: Theme, pressed: Bool) {
        button(r, t, pressed: pressed, highlighted: pressed)
        let c = t.buttonText.mixed(with: t.button, 0.4).ns
        for k in -1...1 {
            let x = r.midX + CGFloat(k) * 1.6
            line(CGPoint(x: x, y: r.minY + 2.5), CGPoint(x: x, y: r.maxY - 2.5), c, width: 0.5)
        }
    }

    /// Winamp 볼륨처럼 낮으면 초록, 높으면 빨강
    static func levelColor(_ v: Double, _ t: Theme) -> NSColor {
        let green = t.vis[17], yellow = t.vis[9], red = t.vis[2]
        return (v < 0.5 ? green.mixed(with: yellow, v * 2) : yellow.mixed(with: red, (v - 0.5) * 2)).ns
    }

    /// 크기 조절 손잡이(오른쪽 아래 빗금)
    static func grip(_ r: CGRect, _ t: Theme) {
        let c = t.bodyLight.ns
        let d = t.bodyDark.ns
        for k in 0..<3 {
            let o = CGFloat(k) * 2.5
            line(CGPoint(x: r.maxX - 1 - o, y: r.maxY - 0.5), CGPoint(x: r.maxX - 0.5, y: r.maxY - 1 - o), c, width: 0.6)
            line(CGPoint(x: r.maxX - 0.3 - o, y: r.maxY - 0.2), CGPoint(x: r.maxX - 0.2, y: r.maxY - 0.3 - o), d, width: 0.4)
        }
    }
}
