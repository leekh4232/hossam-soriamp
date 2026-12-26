import AppKit
import SoriAmpCore

enum WindowKind: String, CaseIterable {
    case main
    case eq
    case playlist
}

/// 테두리 없는 창. 키 입력을 받아 단축키로 넘김
final class SkinWindow: NSWindow {
    let kind: WindowKind

    init(kind: WindowKind, view: BaseView) {
        self.kind = kind
        super.init(contentRect: .zero, styleMask: [.borderless, .miniaturizable], backing: .buffered, defer: false)
        contentView = view
        isOpaque = true
        backgroundColor = .black
        hasShadow = true
        isMovable = false
        isReleasedWhenClosed = false
        collectionBehavior = [.managed, .fullScreenNone]
        acceptsMouseMovedEvents = true
    }

    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { kind == .main }

    // 어느 창에서 최소화하든(⌘M 포함) 세 창이 한 화면처럼 함께 내려가게 함
    override func miniaturize(_ sender: Any?) { WindowManager.shared.minimizeAll() }
    override func performMiniaturize(_ sender: Any?) { WindowManager.shared.minimizeAll() }

    override func keyDown(with event: NSEvent) {
        if let v = contentView as? BaseView, v.handleKey(event) { return }
        if KeyCommands.handle(event) { return }
        super.keyDown(with: event)
    }
}

/// 세 창의 공통 바탕. 좌표는 원래 크기 기준이고 배율은 그리기와 마우스 변환에서만 적용함
class BaseView: NSView {
    let kind: WindowKind
    private enum Mode {
        case none
        case control
        case move
        case resize
    }

    private var mode: Mode = .none

    init(kind: WindowKind) {
        self.kind = kind
        super.init(frame: .zero)
        registerForDraggedTypes([.fileURL, .URL, .string])
        NotificationCenter.default.addObserver(forName: .soriChanged, object: nil, queue: .main) { [weak self] _ in
            self?.needsDisplay = true
        }
    }

    required init?(coder: NSCoder) { fatalError() }

    var controller: PlayerController { .shared }
    var theme: Theme { controller.theme }
    var scale: CGFloat { WindowManager.shared.scale }
    var isShaded: Bool { WindowManager.shared.isShaded(kind) }
    var isActive: Bool { window?.isKeyWindow ?? false }
    /// 원래 크기 기준의 너비·높이
    var baseSize: CGSize { WindowManager.shared.baseSize(kind) }

    override var isFlipped: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override var acceptsFirstResponder: Bool { true }

    override func draw(_ dirtyRect: NSRect) {
        guard let ctx = NSGraphicsContext.current?.cgContext else { return }
        ctx.saveGState()
        ctx.scaleBy(x: scale, y: scale)
        ctx.setShouldAntialias(true)
        drawContent()
        ctx.restoreGState()
    }

    func drawContent() {}

    func basePoint(_ e: NSEvent) -> CGPoint {
        let p = convert(e.locationInWindow, from: nil)
        return CGPoint(x: p.x / scale, y: p.y / scale)
    }

    /// 원래 좌표의 사각형을 화면 좌표(이 뷰)로
    func viewRect(_ r: CGRect) -> CGRect {
        CGRect(x: r.minX * scale, y: r.minY * scale, width: r.width * scale, height: r.height * scale)
    }

    // MARK: 하위 클래스가 고치는 부분

    /// 버튼·슬라이더를 눌렀으면 true
    func controlDown(_ p: CGPoint, _ e: NSEvent) -> Bool { false }
    func controlDragged(_ p: CGPoint, _ e: NSEvent) {}
    func controlUp(_ p: CGPoint, _ e: NSEvent) {}
    /// 크기 조절 손잡이 영역
    var resizeRect: CGRect? { nil }
    /// 제목줄 높이(두 번 누르면 접기)
    var titleHeight: CGFloat { 14 }
    func handleKey(_ e: NSEvent) -> Bool { false }
    func dropped(_ urls: [URL], at p: CGPoint) {
        controller.add(urls, replace: false)
    }

    // MARK: 마우스

    override func mouseDown(with e: NSEvent) {
        let p = basePoint(e)
        if controlDown(p, e) {
            mode = .control
            return
        }
        if e.clickCount == 2 && p.y < titleHeight {
            WindowManager.shared.toggleShade(kind)
            mode = .none
            return
        }
        if let r = resizeRect, r.contains(p) {
            mode = .resize
            WindowManager.shared.beginResize(kind)
            return
        }
        mode = .move
        WindowManager.shared.beginDrag(kind, alone: e.modifierFlags.contains(.shift))
    }

    override func mouseDragged(with e: NSEvent) {
        switch mode {
        case .control: controlDragged(basePoint(e), e)
        case .move: WindowManager.shared.continueDrag()
        case .resize: WindowManager.shared.continueResize()
        case .none: break
        }
    }

    override func mouseUp(with e: NSEvent) {
        switch mode {
        case .control: controlUp(basePoint(e), e)
        case .move: WindowManager.shared.endDrag()
        case .resize: WindowManager.shared.endDrag()
        case .none: break
        }
        mode = .none
    }

    override func rightMouseDown(with e: NSEvent) {
        NSMenu.popUpContextMenu(Menus.mainMenuItems(), with: e, for: self)
    }

    override func scrollWheel(with e: NSEvent) {
        let d = e.hasPreciseScrollingDeltas ? e.scrollingDeltaY / 200 : e.scrollingDeltaY / 20
        controller.nudgeVolume(by: Double(d))
    }

    // MARK: 파일 끌어 놓기

    override func draggingEntered(_ sender: NSDraggingInfo) -> NSDragOperation { .copy }

    override func performDragOperation(_ sender: NSDraggingInfo) -> Bool {
        let pb = sender.draggingPasteboard
        var urls = (pb.readObjects(forClasses: [NSURL.self], options: nil) as? [URL]) ?? []
        if urls.isEmpty, let s = pb.string(forType: .string), let u = URL(string: s.trimmingCharacters(in: .whitespacesAndNewlines)),
           u.scheme?.hasPrefix("http") == true {
            urls = [u]
        }
        guard !urls.isEmpty else { return false }
        let p = convert(sender.draggingLocation, from: nil)
        dropped(urls, at: CGPoint(x: p.x / scale, y: p.y / scale))
        return true
    }

    /// 마우스가 rect 안에 있을 때 눌린 상태로 그릴지
    func isPressed(_ id: String) -> Bool { pressedID == id && pressedInside }
    var pressedID: String?
    var pressedInside = false
}
