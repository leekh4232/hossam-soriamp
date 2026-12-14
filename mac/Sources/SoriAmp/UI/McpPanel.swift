import AppKit
import SoriAmpCore

/// AI 연결: Claude Code·Codex에 SoriAmp의 MCP 서버를 등록하고 해제하는 창
final class McpPanel: PanelController {
    /// 프로그램 하나의 줄
    private final class Row {
        let agent: McpAgent
        var state: McpState?
        let status = PanelController.label("")
        let detail = PanelController.label("", secondary: true)
        let add = NSButton()
        let remove = NSButton()

        init(_ agent: McpAgent) { self.agent = agent }
    }

    private let rows = McpAgent.allCases.map(Row.init)
    private let refreshButton = NSButton()
    private let failText = NSTextField(wrappingLabelWithString: "")
    private let failCommand = NSTextField(wrappingLabelWithString: "")
    private var failBox: NSStackView!
    private var busy = false

    static func show() { present("mcp") { McpPanel() }.refresh() }

    init() {
        super.init(window: Self.makeWindow("AI 연결 (MCP 등록)", size: NSSize(width: 560, height: 300)))
        key = "mcp"
        window?.styleMask.remove(.resizable)
        build()
    }

    required init?(coder: NSCoder) { fatalError() }

    private func wrapped(_ s: String, secondary: Bool = true) -> NSTextField {
        let l = NSTextField(wrappingLabelWithString: s)
        l.isSelectable = false
        if secondary { l.textColor = .secondaryLabelColor }
        return l
    }

    private func build() {
        var views: [NSView] = [wrapped("등록하면 AI 프로그램에 말로 부탁해 SoriAmp의 재생과 유튜브 받기를 조작할 수 있음. 한 번 등록하면 모든 프로젝트에서 쓸 수 있음", secondary: false)]
        if McpRegistry.isTemporary {
            let l = wrapped("지금은 임시 위치에서 켜져 있어 등록할 수 없음. SoriAmp를 끝내고 응용 프로그램 폴더로 옮긴 뒤 다시 켜서 등록해야 함", secondary: false)
            l.textColor = .systemRed
            views.append(l)
        }
        for (i, r) in rows.enumerated() {
            views.append(NSBox.separator())
            for (b, title, action) in [(r.add, "등록", #selector(add(_:))), (r.remove, "해제", #selector(remove(_:)))] {
                b.title = title
                b.bezelStyle = .rounded
                b.tag = i
                b.target = self
                b.action = action
            }
            r.detail.font = .systemFont(ofSize: NSFont.smallSystemFontSize)
            r.detail.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
            let text = NSStackView(views: [NSStackView(views: [Self.label(r.agent.name, bold: true), r.status]), r.detail])
            text.orientation = .vertical
            text.alignment = .leading
            text.spacing = 3
            views.append(NSStackView(views: [text, NSView(), r.add, r.remove]))
        }
        failText.textColor = .systemRed
        failCommand.font = .monospacedSystemFont(ofSize: NSFont.smallSystemFontSize, weight: .regular)
        failBox = NSStackView(views: [NSBox.separator(), failText, wrapped("터미널에서 아래 명령을 직접 실행해도 됨"), failCommand,
                                      Self.button("명령 복사", self, #selector(copyCommand))])
        failBox.orientation = .vertical
        failBox.alignment = .leading
        failBox.isHidden = true
        refreshButton.title = "다시 확인"
        refreshButton.bezelStyle = .rounded
        refreshButton.target = self
        refreshButton.action = #selector(recheck)
        let close = Self.button("닫기", self, #selector(closeWindow))
        close.keyEquivalent = "\u{1b}"
        views += [failBox, NSBox.separator(),
                  wrapped("이미 열려 있는 AI 대화에는 적용되지 않음. 등록한 뒤 새로 여는 대화부터 쓸 수 있음"),
                  NSStackView(views: [NSView(), refreshButton, close])]
        let stack = NSStackView(views: views)
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 12
        Self.pin(stack, in: window!.contentView!, inset: 20)
        stack.widthAnchor.constraint(equalToConstant: 520).isActive = true
        for v in views + failBox.arrangedSubviews.dropLast() { v.widthAnchor.constraint(equalToConstant: 520).isActive = true }
    }

    // MARK: 상태

    private func refresh() { run("") { nil } }

    /// 배경에서 일을 하고 상태를 다시 읽음. 일이 이유를 돌려주면 직접 할 명령(manual)과 함께 보여 줌
    private func run(_ manual: String, _ work: @escaping () -> String?) {
        guard !busy else { return }
        busy = true
        failBox.isHidden = true
        update()
        DispatchQueue.global(qos: .userInitiated).async {
            let error = work()
            let states = McpAgent.allCases.map(McpRegistry.state)
            DispatchQueue.main.async {
                self.busy = false
                for (r, s) in zip(self.rows, states) { r.state = s }
                if let error {
                    self.failText.stringValue = error
                    self.failCommand.stringValue = manual
                    self.failBox.isHidden = false
                }
                self.update()
            }
        }
    }

    private func update() {
        refreshButton.isEnabled = !busy
        for r in rows {
            var (status, detail, color) = ("확인 중…", " ", NSColor.secondaryLabelColor)
            var canAdd = false, canRemove = false
            r.add.title = "등록"
            if !busy, let s = r.state {
                switch s {
                case .notInstalled:
                    (status, detail) = ("설치 안 됨", "\(r.agent.name)를 설치한 뒤 [다시 확인]을 누르면 등록할 수 있음")
                case .notRegistered:
                    (status, detail, canAdd) = ("등록 안 됨", McpRegistry.isTemporary ? " " : "[등록]을 누르면 이 SoriAmp를 연결함", true)
                case .registered:
                    (status, detail, color, canRemove) = ("등록됨", McpRegistry.app, .systemGreen, true)
                case .different(let command):
                    (status, detail, color, canAdd, canRemove) = ("다른 위치로 등록됨", command, .systemOrange, true, true)
                    r.add.title = "바꾸기"
                case .unknown(let why):
                    (status, detail, color) = ("확인 못 함", why.components(separatedBy: "\n").joined(separator: " "), .systemRed)
                }
            }
            r.status.stringValue = status
            r.status.textColor = color
            r.detail.stringValue = detail
            r.detail.toolTip = detail
            r.add.isEnabled = canAdd && !McpRegistry.isTemporary
            r.remove.isEnabled = canRemove
        }
        // 실패 안내가 나오고 들어갈 때 창 위쪽을 그대로 두고 높이만 맞춤
        guard let w = window, let content = w.contentView else { return }
        content.layoutSubtreeIfNeeded()
        let size = w.frameRect(forContentRect: NSRect(origin: .zero, size: content.fittingSize)).size
        w.setFrame(NSRect(x: w.frame.minX, y: w.frame.maxY - size.height, width: size.width, height: size.height), display: true)
    }

    // MARK: 버튼

    @objc private func recheck() { refresh() }

    @objc private func add(_ b: NSButton) {
        let r = rows[b.tag]
        var manual = McpSetup.shellLine(r.agent, McpSetup.addArgs(r.agent, app: McpRegistry.app))
        if case .different(let command) = r.state {
            guard confirm("\(r.agent.name)의 soriamp 등록을 바꿀까요?",
                          "지금 등록: \(command)\n바꿀 등록: \(McpRegistry.app) mcp", "바꾸기") else { return }
            // Claude Code는 있는 이름에 덮어쓰지 못함
            if r.agent == .claude { manual = McpSetup.shellLine(r.agent, McpSetup.removeArgs(r.agent)) + "; " + manual }
        }
        run(manual) { McpRegistry.register(r.agent).map { "\(r.agent.name)에 등록하지 못함: " + $0 } }
    }

    @objc private func remove(_ b: NSButton) {
        let r = rows[b.tag]
        guard confirm("\(r.agent.name)에서 SoriAmp 등록을 해제할까요?",
                      "새로 여는 대화부터 \(r.agent.name)가 SoriAmp를 조작할 수 없음. 언제든 다시 등록할 수 있음", "해제") else { return }
        run(McpSetup.shellLine(r.agent, McpSetup.removeArgs(r.agent))) {
            McpRegistry.unregister(r.agent).map { "\(r.agent.name)에서 해제하지 못함: " + $0 }
        }
    }

    private func confirm(_ title: String, _ text: String, _ ok: String) -> Bool {
        let a = NSAlert()
        a.messageText = title
        a.informativeText = text
        a.addButton(withTitle: ok)
        a.addButton(withTitle: "취소")
        return a.runModal() == .alertFirstButtonReturn
    }

    @objc private func copyCommand() {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(failCommand.stringValue, forType: .string)
    }

    @objc private func closeWindow() { close() }
}
