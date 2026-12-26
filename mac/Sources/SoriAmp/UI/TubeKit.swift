import AppKit
import SwiftUI

/// macOS 27 SDK는 @State를 매크로로 풀어서 Xcode 없이 Command Line Tools만 있으면 플러그인을 못 찾음
/// 별칭으로 부르면 매크로 대신 속성 래퍼가 쓰여 두 환경에서 모두 컴파일됨
typealias ViewState<Value> = SwiftUI.State<Value>

// 유튜브 받기 창의 부품. Windows판(Tube/TubeKit.cs)과 같은 색·크기·둥근 모서리로 그림
// 크기는 포인트 단위(Windows판의 96 DPI 픽셀 값과 같은 숫자), 글꼴은 시스템 글꼴 13pt

/// 유튜브 받기 창의 색(밝은·어두운 테마)
struct Palette {
    var dark = false
    var bg, surface, surface2, border, text, sub, faint, accent, accentHover, accentSoft: Color
    var ok, okSoft, warn, warnSoft, err, errSoft, info, infoSoft, track, sel, hover: Color

    static let light = Palette(
        bg: .hex(0xf3f4f6), surface: .hex(0xffffff), surface2: .hex(0xf1f2f5), border: .hex(0xe3e5e9), text: .hex(0x16181b),
        sub: .hex(0x5f6672), faint: .hex(0x9aa1ab), accent: .hex(0xe5383b), accentHover: .hex(0xcc2d30), accentSoft: .hex(0xfdecec),
        ok: .hex(0x15803d), okSoft: .hex(0xe8f6ed), warn: .hex(0xb45309), warnSoft: .hex(0xfdf4e3), err: .hex(0xd42b2b),
        errSoft: .hex(0xfdeeee), info: .hex(0x2f5fd0), infoSoft: .hex(0xeef3fd), track: .hex(0xe6e8ec), sel: .hex(0xfbe9e9),
        hover: .hex(0xf7f8fa))

    static let darkTheme = Palette(
        dark: true,
        bg: .hex(0x0e1012), surface: .hex(0x16181b), surface2: .hex(0x1e2125), border: .hex(0x2a2e34), text: .hex(0xe9ebee),
        sub: .hex(0xa0a6ae), faint: .hex(0x6c727a), accent: .hex(0xef4444), accentHover: .hex(0xf25f5f), accentSoft: .hex(0x3a1d1e),
        ok: .hex(0x4ade80), okSoft: .hex(0x12261a), warn: .hex(0xfbbf24), warnSoft: .hex(0x2b2412), err: .hex(0xf87171),
        errSoft: .hex(0x2f1819), info: .hex(0x7aa2f7), infoSoft: .hex(0x162036), track: .hex(0x2a2e34), sel: .hex(0x2a1c1d),
        hover: .hex(0x1b1e22))

    /// 테마 설정: system(macOS 화면 모드를 따름)·light·dark
    static var mode: String {
        get { UserDefaults.standard.string(forKey: "download.theme") ?? "system" }
        set { UserDefaults.standard.set(newValue, forKey: "download.theme") }
    }

    func tone(_ t: String) -> Color {
        switch t {
        case "ok": return ok
        case "warn": return warn
        case "err": return err
        case "info": return info
        case "faint": return faint
        case "text": return text
        default: return sub
        }
    }

    func soft(_ t: String) -> Color {
        switch t {
        case "ok": return okSoft
        case "warn": return warnSoft
        case "err": return errSoft
        case "info": return infoSoft
        default: return surface
        }
    }
}

extension Color {
    static func hex(_ v: UInt32) -> Color {
        Color(.sRGB, red: Double((v >> 16) & 0xFF) / 255, green: Double((v >> 8) & 0xFF) / 255, blue: Double(v & 0xFF) / 255, opacity: 1)
    }
}

private struct PaletteKey: EnvironmentKey {
    static let defaultValue = Palette.light
}

extension EnvironmentValues {
    var tube: Palette {
        get { self[PaletteKey.self] }
        set { self[PaletteKey.self] = newValue }
    }
}

enum TK {
    static func font(_ size: CGFloat, _ bold: Bool = false) -> Font { .system(size: size, weight: bold ? .semibold : .regular) }
    static let body = font(13)
    static let mono = Font.system(size: 13, design: .monospaced)

    /// 창의 모양으로 NSMenu를 단추 바로 아래에 띄움(드롭다운·도구 메뉴)
    static func popUp(_ items: [NSMenuItem], under anchor: MenuAnchor.Holder) {
        let v = anchor.view
        let m = NSMenu()
        items.forEach(m.addItem)
        m.appearance = v.effectiveAppearance
        m.minimumWidth = v.bounds.width
        m.popUp(positioning: nil, at: NSPoint(x: 0, y: -2), in: v)
    }
}

/// 메뉴를 띄울 자리를 알려고 단추 뒤에 까는 빈 뷰
struct MenuAnchor: NSViewRepresentable {
    final class Holder { lazy var view = NSView() }
    let holder: Holder

    func makeNSView(context: Context) -> NSView { holder.view }
    func updateNSView(_ view: NSView, context: Context) {}
}

/// 둥근 상자 바탕(채움 + 1pt 테두리)
struct BoxBackground: ViewModifier {
    var radius: CGFloat
    var fill: Color
    var stroke: Color?

    func body(content: Content) -> some View {
        content
            .background(RoundedRectangle(cornerRadius: radius, style: .continuous).fill(fill))
            .overlay {
                if let stroke {
                    RoundedRectangle(cornerRadius: radius, style: .continuous).strokeBorder(stroke, lineWidth: 1)
                }
            }
    }
}

extension View {
    func box(_ radius: CGFloat, _ fill: Color, _ stroke: Color? = nil) -> some View {
        modifier(BoxBackground(radius: radius, fill: fill, stroke: stroke))
    }
}

// MARK: - 단추

enum TubeKind { case normal, primary, ghost, danger }

/// 누르면 1pt 내려앉는 모양만 둠(색은 TubeButton이 정함)
private struct PressStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label.offset(y: configuration.isPressed ? 1 : 0)
    }
}

/// 둥근 단추. 원래 앱의 기본·primary·ghost·danger 단추와 같은 모양
struct TubeButton: View {
    let title: String
    var kind: TubeKind = .normal
    var minWidth: CGFloat = 0
    let action: () -> Void
    @Environment(\.tube) private var P
    @Environment(\.isEnabled) private var enabled
    @ViewState private var hover = false

    init(_ title: String, _ kind: TubeKind = .normal, minWidth: CGFloat = 0, action: @escaping () -> Void) {
        self.title = title
        self.kind = kind
        self.minWidth = minWidth
        self.action = action
    }

    private var pad: (h: CGFloat, v: CGFloat) {
        switch kind {
        case .primary: return (20, 9)
        case .ghost: return (10, 6)
        default: return (14, 7)
        }
    }

    private var colors: (fill: Color, stroke: Color?, fg: Color) {
        let h = hover && enabled
        switch kind {
        case .primary:
            return enabled ? (h ? P.accentHover : P.accent, nil, .white) : (P.track, nil, P.faint)
        case .ghost:
            return (h ? P.surface2 : .clear, nil, !enabled ? P.faint : h ? P.text : P.sub)
        case .danger:
            return (P.surface2, h ? P.err : P.border, enabled ? P.err : P.faint)
        case .normal:
            return (P.surface2, h ? P.faint : P.border, enabled ? P.text : P.faint)
        }
    }

    var body: some View {
        let c = colors
        Button(action: action) {
            Text(title)
                .font(TK.font(13, true))
                .lineLimit(1)
                .foregroundStyle(c.fg)
                .padding(.horizontal, pad.h)
                .padding(.vertical, pad.v)
                .frame(minWidth: minWidth)
                .box(9, c.fill, c.stroke)
                .contentShape(RoundedRectangle(cornerRadius: 9))
        }
        .buttonStyle(PressStyle())
        .onHover { hover = $0 }
        .fixedSize()
    }
}

// MARK: - 선택 묶음·탭

/// 좁은 칸에 쓰는 선택 단추 묶음(mp3/mp4 등). 칸 너비는 모두 같음
struct Segmented: View {
    let options: [String]
    let selected: Int
    /// 칸 하나의 너비. nil이면 주어진 너비를 똑같이 나눔
    var segmentWidth: CGFloat?
    let onPick: (Int) -> Void
    @Environment(\.tube) private var P
    @Environment(\.isEnabled) private var enabled

    var body: some View {
        HStack(spacing: 2) {
            ForEach(options.indices, id: \.self) { i in
                Text(options[i])
                    .font(TK.font(13, true))
                    .lineLimit(1)
                    .foregroundStyle(!enabled ? P.faint : i == selected ? P.text : P.sub)
                    .frame(width: segmentWidth)
                    .frame(maxWidth: segmentWidth == nil ? .infinity : nil, minHeight: 28)
                    .background {
                        if i == selected { RoundedRectangle(cornerRadius: 8, style: .continuous).fill(P.surface) }
                    }
                    .overlay {
                        if i == selected { RoundedRectangle(cornerRadius: 8, style: .continuous).strokeBorder(P.border, lineWidth: 1) }
                    }
                    .contentShape(Rectangle())
                    .onTapGesture { if enabled { onPick(i) } }
            }
        }
        .padding(3)
        .box(10, P.surface2, P.border)
    }
}

/// 빨간 밑줄 탭
struct TubeTabs: View {
    let titles: [String]
    @Binding var selected: Int
    @Environment(\.tube) private var P
    @ViewState private var hot: Int?

    var body: some View {
        HStack(spacing: 0) {
            ForEach(titles.indices, id: \.self) { i in
                Text(titles[i])
                    .font(TK.font(13, true))
                    .foregroundStyle(i == selected || i == hot ? P.text : P.sub)
                    .padding(.horizontal, 14)
                    .frame(height: 40)
                    .overlay(alignment: .bottom) {
                        Rectangle().fill(i == selected ? P.accent : .clear).frame(height: 2)
                    }
                    .contentShape(Rectangle())
                    .onHover { inside in
                        if inside { hot = i } else if hot == i { hot = nil }
                    }
                    .onTapGesture { selected = i }
            }
            Spacer(minLength: 0)
        }
        .frame(height: 42)
    }
}

// MARK: - 글 칸·드롭다운·체크

/// 둥근 글 칸. 눌러 쓰는 중이면 테두리가 빨갛게 바뀜
struct TubeField: View {
    let placeholder: String
    @Binding var text: String
    var big = false
    var editable = true
    var onSubmit: () -> Void = {}
    @Environment(\.tube) private var P
    @FocusState private var focused: Bool

    init(placeholder: String, text: Binding<String>, big: Bool = false, editable: Bool = true, onSubmit: @escaping () -> Void = {}) {
        self.placeholder = placeholder
        _text = text
        self.big = big
        self.editable = editable
        self.onSubmit = onSubmit
    }

    var body: some View {
        TextField("", text: $text, prompt: Text(placeholder).foregroundColor(P.faint))
            .textFieldStyle(.plain)
            .font(TK.font(big ? 14 : 13))
            .foregroundStyle(editable ? P.text : P.faint)
            .disabled(!editable)
            .focused($focused)
            .onSubmit(onSubmit)
            .padding(.horizontal, big ? 14 : 10)
            .padding(.vertical, big ? 10 : 7)
            .box(big ? 11 : 9, P.surface2, focused && editable ? P.accent : P.border)
    }
}

/// 경로처럼 보여 주기만 하는 칸
struct TubeReadOnly: View {
    let text: String
    let placeholder: String
    @Environment(\.tube) private var P

    var body: some View {
        Text(text.isEmpty ? placeholder : text)
            .font(TK.body)
            .foregroundStyle(text.isEmpty ? P.faint : P.text)
            .lineLimit(1)
            .truncationMode(.middle)
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(.horizontal, 10)
            .padding(.vertical, 7)
            .box(9, P.surface2, P.border)
            .textSelection(.enabled)
    }
}

/// 여러 줄 글 칸(챕터 목록). 고정폭 글꼴
struct TubeEditor: View {
    let placeholder: String
    @Binding var text: String
    var editable = true
    var height: CGFloat = 170
    @Environment(\.tube) private var P
    @FocusState private var focused: Bool

    init(placeholder: String, text: Binding<String>, editable: Bool = true, height: CGFloat = 170) {
        self.placeholder = placeholder
        _text = text
        self.editable = editable
        self.height = height
    }

    var body: some View {
        TextEditor(text: $text)
            .font(TK.mono)
            .foregroundStyle(editable ? P.text : P.faint)
            .scrollContentBackground(.hidden)
            .disabled(!editable)
            .focused($focused)
            .padding(.horizontal, 4)
            .padding(.vertical, 6)
            .overlay(alignment: .topLeading) {
                if text.isEmpty {
                    Text(placeholder)
                        .font(TK.mono)
                        .foregroundStyle(P.faint)
                        .padding(.horizontal, 9)
                        .padding(.vertical, 6)
                        .allowsHitTesting(false)
                }
            }
            .frame(height: height)
            .box(9, P.surface2, focused && editable ? P.accent : P.border)
    }
}

/// 둥근 드롭다운. 누르면 시스템 메뉴로 고름
struct TubeDropdown: View {
    let items: [String]
    let selected: Int
    let onPick: (Int) -> Void
    @Environment(\.tube) private var P
    @Environment(\.isEnabled) private var enabled
    @ViewState private var hover = false
    @ViewState private var anchor = MenuAnchor.Holder()

    var body: some View {
        Button {
            TK.popUp(items.indices.map { i in ActionItem(items[i], checked: i == selected) { onPick(i) } }, under: anchor)
        } label: {
            HStack(spacing: 8) {
                Text(selected >= 0 && selected < items.count ? items[selected] : "")
                    .font(TK.body)
                    .lineLimit(1)
                    .foregroundStyle(enabled ? P.text : P.faint)
                Spacer(minLength: 0)
                Image(systemName: "chevron.down")
                    .font(.system(size: 10, weight: .semibold))
                    .foregroundStyle(enabled ? P.sub : P.faint)
            }
            .padding(.leading, 10)
            .padding(.trailing, 12)
            .frame(maxWidth: .infinity, minHeight: 32)
            .box(9, P.surface2, hover && enabled ? P.faint : P.border)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .background(MenuAnchor(holder: anchor))
        .onHover { hover = $0 }
    }
}

/// 체크 상자 그림(목록의 체크 칸과 TubeCheck가 함께 씀)
struct CheckMark: View {
    let on: Bool
    var enabled = true
    var hover = false
    @Environment(\.tube) private var P

    var body: some View {
        ZStack {
            if on {
                RoundedRectangle(cornerRadius: 5, style: .continuous).fill(enabled ? P.accent : P.track)
                GeometryReader { g in
                    Path { p in
                        let w = g.size.width, h = g.size.height
                        p.move(to: CGPoint(x: w * 0.25, y: h * 0.53))
                        p.addLine(to: CGPoint(x: w * 0.43, y: h * 0.71))
                        p.addLine(to: CGPoint(x: w * 0.76, y: h * 0.32))
                    }
                    .stroke(enabled ? Color.white : P.faint, style: StrokeStyle(lineWidth: 2, lineCap: .round, lineJoin: .round))
                }
            } else {
                RoundedRectangle(cornerRadius: 5, style: .continuous).fill(P.surface2)
                RoundedRectangle(cornerRadius: 5, style: .continuous).strokeBorder(hover && enabled ? P.faint : P.border, lineWidth: 1)
            }
        }
        .frame(width: 18, height: 18)
    }
}

struct TubeCheck: View {
    let title: String
    let on: Bool
    let onToggle: (Bool) -> Void
    @Environment(\.tube) private var P
    @Environment(\.isEnabled) private var enabled
    @ViewState private var hover = false

    var body: some View {
        HStack(spacing: 8) {
            CheckMark(on: on, enabled: enabled, hover: hover)
            Text(title).font(TK.body).foregroundStyle(enabled ? P.text : P.faint)
        }
        .frame(minHeight: 22)
        .contentShape(Rectangle())
        .onHover { hover = $0 }
        .onTapGesture { if enabled { onToggle(!on) } }
    }
}

/// 저장 방식 고르기 카드(동그라미 + 굵은 제목 + 설명)
struct RadioCard: View {
    let title: String
    let desc: String
    let on: Bool
    let onPick: () -> Void
    @Environment(\.tube) private var P
    @Environment(\.isEnabled) private var enabled
    @ViewState private var hover = false

    var body: some View {
        HStack(alignment: .top, spacing: 9) {
            ZStack {
                Circle().fill(P.surface)
                Circle().strokeBorder(on ? P.accent : hover && enabled ? P.faint : P.sub, lineWidth: 1)
                if on { Circle().fill(enabled ? P.accent : P.faint).frame(width: 8, height: 8) }
            }
            .frame(width: 17, height: 17)
            .padding(.top, 1)
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(TK.font(13, true)).foregroundStyle(enabled ? P.text : P.faint)
                Text(desc).font(TK.font(12)).foregroundStyle(P.faint).fixedSize(horizontal: false, vertical: true)
            }
            Spacer(minLength: 0)
        }
        .padding(.leading, 12)
        .padding(.trailing, 12)
        .padding(.vertical, 9)
        .box(11, on ? P.accentSoft : P.surface2, on ? P.accent : P.border)
        .contentShape(Rectangle())
        .onHover { hover = $0 }
        .onTapGesture { if enabled { onPick() } }
    }
}

// MARK: - 진행 막대·칩·표식·카드·알림 띠

struct TubeProgress: View {
    /// 0~1
    let value: Double
    var height: CGFloat = 10
    @Environment(\.tube) private var P

    var body: some View {
        GeometryReader { g in
            ZStack(alignment: .leading) {
                RoundedRectangle(cornerRadius: height / 2).fill(P.track)
                if value > 0 {
                    RoundedRectangle(cornerRadius: height / 2).fill(P.accent)
                        .frame(width: max(height, g.size.width * min(1, value)))
                }
            }
        }
        .frame(height: height)
    }
}

/// 머리줄의 작은 상태 표시(필수 도구·yt-dlp 버전)
struct Chip: View {
    let text: String
    var tone = "sub"
    @Environment(\.tube) private var P

    var body: some View {
        Text(text)
            .font(TK.font(12, true))
            .foregroundStyle(tone == "ok" ? P.ok : tone == "err" ? P.err : P.sub)
            .padding(.horizontal, 10)
            .padding(.vertical, 4)
            .box(10, P.surface2, tone == "err" ? P.err : P.border)
    }
}

/// 빨간 둥근 사각형 안의 내려받기 화살표
struct AppMark: View {
    var size: CGFloat = 34

    var body: some View {
        let s = size
        ZStack {
            RoundedRectangle(cornerRadius: s * 0.88 * 0.22, style: .continuous)
                .fill(LinearGradient(colors: [.hex(0xff5f57), .hex(0xc81e2b)], startPoint: .topLeading, endPoint: .bottomTrailing))
                .frame(width: s * 0.88, height: s * 0.88)
            Path { p in
                let cx = s / 2
                p.move(to: CGPoint(x: cx, y: s * 0.25))
                p.addLine(to: CGPoint(x: cx, y: s * 0.60))
                p.move(to: CGPoint(x: s * 0.34, y: s * 0.46))
                p.addLine(to: CGPoint(x: cx, y: s * 0.62))
                p.addLine(to: CGPoint(x: s * 0.66, y: s * 0.46))
                p.move(to: CGPoint(x: s * 0.30, y: s * 0.75))
                p.addLine(to: CGPoint(x: s * 0.70, y: s * 0.75))
            }
            .stroke(Color.white, style: StrokeStyle(lineWidth: s * 0.085, lineCap: .round, lineJoin: .round))
        }
        .frame(width: s, height: s)
    }
}

/// 흰(어두운 테마는 짙은) 둥근 카드
struct Card<Content: View>: View {
    var padding = EdgeInsets(top: 12, leading: 14, bottom: 12, trailing: 14)
    @ViewBuilder let content: Content
    @Environment(\.tube) private var P

    var body: some View {
        content
            .padding(padding)
            .box(14, P.surface, P.border)
    }
}

/// 알림 띠에 붙는 단추
struct BannerAction {
    let title: String
    let kind: TubeKind
    let action: () -> Void
}

/// 알림 띠(도구 없음·업데이트 결과·받기 결과)
struct BannerData {
    var tone: String
    var title: String
    var text = ""
    var actions: [BannerAction] = []
}

struct TubeBanner: View {
    let data: BannerData
    let onClose: () -> Void
    @Environment(\.tube) private var P

    var body: some View {
        HStack(alignment: .top, spacing: 10) {
            Text(data.tone == "ok" ? "✓" : data.tone == "info" ? "i" : "!")
                .font(TK.font(15, true))
                .foregroundStyle(P.tone(data.tone))
                .frame(width: 22)
            VStack(alignment: .leading, spacing: 2) {
                Text(data.title).font(TK.font(14, true)).foregroundStyle(P.text).fixedSize(horizontal: false, vertical: true)
                if !data.text.isEmpty {
                    Text(data.text).font(TK.body).foregroundStyle(P.sub).fixedSize(horizontal: false, vertical: true)
                }
            }
            Spacer(minLength: 10)
            HStack(spacing: 6) {
                ForEach(data.actions.indices, id: \.self) { i in
                    TubeButton(data.actions[i].title, data.actions[i].kind, action: data.actions[i].action)
                }
                TubeButton("✕", .ghost, action: onClose)
            }
        }
        .padding(.leading, 14)
        .padding(.trailing, 10)
        .padding(.vertical, 10)
        .box(12, P.soft(data.tone), data.tone == "info" ? P.info : P.tone(data.tone))
    }
}

/// 왼쪽에 이름표, 오른쪽에 칸, 그 아래 도움말
struct FormRow<Field: View>: View {
    let label: String
    var hint: String?
    var labelWidth: CGFloat = 84
    var top = false
    @ViewBuilder let field: Field
    @Environment(\.tube) private var P

    var body: some View {
        HStack(alignment: top ? .top : .center, spacing: 12) {
            Text(label)
                .font(TK.body)
                .foregroundStyle(P.sub)
                .frame(width: labelWidth, alignment: .leading)
                .padding(.top, top ? 6 : 0)
            VStack(alignment: .leading, spacing: 4) {
                field
                if let hint, !hint.isEmpty {
                    Text(hint).font(TK.font(12)).foregroundStyle(P.faint).fixedSize(horizontal: false, vertical: true)
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        }
    }
}

/// 작은 굵은 회색 제목(저장 방식·챕터 목록 등)
struct SectionTitle: View {
    let text: String
    @Environment(\.tube) private var P

    var body: some View {
        Text(text).font(TK.font(11, true)).foregroundStyle(P.sub)
    }
}
