import AppKit
import SoriAmpCore

/// 불편한 점 보내기: 제목과 내용을 받아 이 앱의 GitHub 저장소에 이슈로 등록하는 창
/// 문구는 Hossam 앱의 공통 규격을 따르며 Windows판과 같아야 함
final class FeedbackPanel: PanelController, NSTextFieldDelegate, NSTextViewDelegate {
    private struct Store: FeedbackStore {
        private static let account = "feedback.github"
        var exists: Bool { Keychain.has(Self.account) }
        func load() -> String? { Keychain.get(Self.account) }
        func save(_ value: String) -> Bool { Keychain.set(Self.account, value) }
        func delete() -> Bool { Keychain.set(Self.account, nil) }
    }

    /// 창이 닫혀도 남아, 키체인을 쓸 수 없을 때의 로그인을 앱이 켜져 있는 동안 기억함
    private static let sender: FeedbackSender = {
        let v = ProcessInfo.processInfo.operatingSystemVersion
        let os = "macOS \(v.majorVersion).\(v.minorVersion)" + (v.patchVersion > 0 ? ".\(v.patchVersion)" : "")
        return FeedbackSender(file: PlayerController.supportDirectory.appendingPathComponent("feedback-draft.json"),
                              about: "Hossam SoriAmp \(AppUpdater.currentVersion) · \(os)", store: Store())
    }()

    private static let width: CGFloat = 520
    private typealias Part = (text: String, link: String?)
    private static let maybeRegistered: [Part] = [
        ("이미 등록됐을 수 있습니다. 다시 보내면 같은 이슈가 두 개 생길 수 있으니 먼저 ", nil),
        ("이슈 목록", FeedbackGitHub.issuesPage), ("을 확인하세요.", nil),
    ]

    private var sender: FeedbackSender { Self.sender }
    /// 진행 중인 보내기
    private var job: FeedbackJob?
    private var loginURL = ""

    private let titleField = NSTextField(string: "")
    private let bodyView = NSTextView(frame: NSRect(x: 0, y: 0, width: width, height: 180))
    private let codeLabel = NSTextField(labelWithString: "")
    private var loginBox: NSStackView!
    private let status = NSTextField(wrappingLabelWithString: "")
    private let who = PanelController.label("", secondary: true)
    private lazy var signOutButton = Self.button("로그아웃", self, #selector(signOut))
    private lazy var closeButton = Self.button("닫기", self, #selector(closeOrCancel))
    private lazy var sendButton = Self.button("전송", self, #selector(send))

    static func show() { _ = present("feedback") { FeedbackPanel() } }

    init() {
        super.init(window: Self.makeWindow("불편한 점 보내기", size: NSSize(width: 560, height: 480)))
        key = "feedback"
        window?.styleMask.remove(.resizable)
        build()
        showDraft()
        if sender.draft.uncertain {
            say([("지난번에 보낸 글의 결과를 받지 못했습니다. ", nil)] + Self.maybeRegistered)
        }
        refresh()
        checkAccount()
    }

    required init?(coder: NSCoder) { fatalError() }

    private func build() {
        titleField.placeholderString = "한 줄로 줄인 제목"
        titleField.delegate = self
        bodyView.isRichText = false
        bodyView.font = .systemFont(ofSize: NSFont.systemFontSize)
        bodyView.textContainerInset = NSSize(width: 2, height: 4)
        bodyView.autoresizingMask = .width
        bodyView.isVerticallyResizable = true
        bodyView.delegate = self
        let scroll = NSScrollView()
        scroll.documentView = bodyView
        scroll.hasVerticalScroller = true
        scroll.borderType = .bezelBorder
        scroll.heightAnchor.constraint(equalToConstant: 180).isActive = true

        codeLabel.font = .monospacedSystemFont(ofSize: 22, weight: .semibold)
        codeLabel.isSelectable = true
        let codeRow = NSStackView(views: [codeLabel, NSView(), Self.button("코드 복사", self, #selector(copyCode)),
                                          Self.button("브라우저 다시 열기", self, #selector(openLogin))])
        loginBox = NSStackView(views: [
            NSTextField(wrappingLabelWithString: "GitHub 로그인이 필요합니다. 브라우저에서 열린 페이지에 이 코드를 입력하고 허용하면 이어서 보냅니다."), codeRow,
        ])
        loginBox.orientation = .vertical
        loginBox.alignment = .leading
        loginBox.isHidden = true
        signOutButton.isHidden = true
        // 링크를 누를 수 있게 함
        status.isSelectable = true
        status.allowsEditingTextAttributes = true
        closeButton.keyEquivalent = "\u{1b}"

        let about = NSTextField(wrappingLabelWithString: "함께 보내는 정보(이것뿐입니다): \(sender.about)")
        about.textColor = .secondaryLabelColor
        let views: [NSView] = [
            NSTextField(wrappingLabelWithString: "이 앱의 GitHub 저장소에 공개 이슈로 등록됩니다. 제목과 내용, 보낸 GitHub 계정은 누구나 볼 수 있으니 비밀번호나 개인 정보는 적지 마세요."),
            Self.label("제목", bold: true), titleField,
            NSStackView(views: [Self.label("내용", bold: true), Self.label("무엇을 하다가 어떤 점이 불편했는지 적어 주세요.", secondary: true)]), scroll,
            about, loginBox, status,
            NSStackView(views: [who, signOutButton, NSView(), closeButton, sendButton]),
        ]
        let stack = NSStackView(views: views)
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 10
        Self.pin(stack, in: window!.contentView!, inset: 20)
        for v in views + loginBox.arrangedSubviews { v.widthAnchor.constraint(equalToConstant: Self.width).isActive = true }
    }

    // MARK: 화면 상태

    private func showDraft() {
        titleField.stringValue = sender.draft.title
        bodyView.string = sender.draft.body
    }

    private func say(_ parts: [Part]) {
        let text = NSMutableAttributedString()
        for p in parts {
            var attributes: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: NSFont.systemFontSize), .foregroundColor: NSColor.labelColor]
            if let link = p.link { attributes[.link] = URL(string: link) }
            text.append(NSAttributedString(string: p.text, attributes: attributes))
        }
        status.attributedStringValue = text
        status.isHidden = parts.isEmpty
        fitHeight()
    }

    private func say(_ text: String) { say([(text, nil)]) }

    private func refresh() {
        let busy = job != nil
        titleField.isEditable = !busy
        bodyView.isEditable = !busy
        signOutButton.isEnabled = !busy
        sendButton.isEnabled = !busy && !titleField.stringValue.trimmingCharacters(in: .whitespaces).isEmpty
        closeButton.title = busy ? "취소" : "닫기"
    }

    private func checkAccount() {
        background({ $0.signedIn() }) { panel, state in
            panel.signOutButton.isHidden = state == .no
            switch state {
            case .no: panel.who.stringValue = "GitHub 로그인 안 됨 (전송할 때 로그인)"
            case .yes: panel.who.stringValue = "GitHub 로그인됨"
            case .untilExit: panel.who.stringValue = "GitHub 로그인됨 (앱을 끄면 로그아웃)"
            }
        }
    }

    /// 네트워크와 키체인을 쓰는 일은 배경에서 하고, 창이 아직 있으면 결과를 화면에 냄
    private func background<T>(_ work: @escaping (FeedbackSender) -> T, _ done: @escaping (FeedbackPanel, T) -> Void) {
        let sender = self.sender
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let result = work(sender)
            DispatchQueue.main.async { if let self { done(self, result) } }
        }
    }

    func controlTextDidChange(_ notification: Notification) {
        let limit = FeedbackDraft.titleLimit
        // 한글을 조합하는 중에 자르면 조합이 깨짐
        let composing = (titleField.currentEditor() as? NSTextView)?.hasMarkedText() == true
        if !composing, titleField.stringValue.count > limit { titleField.stringValue = String(titleField.stringValue.prefix(limit)) }
        edited()
    }

    func textDidChange(_ notification: Notification) { edited() }

    /// 앱이 갑자기 꺼져도 남도록 고칠 때마다 저장함
    private func edited() {
        guard job == nil else { return }
        sender.write(title: titleField.stringValue, body: bodyView.string)
        refresh()
    }

    // MARK: 보내기

    @objc private func send() {
        guard job == nil, !sender.draft.uncertain || confirmAgain() else { return }
        let job = FeedbackJob()
        self.job = job
        refresh()
        say("GitHub 로그인을 확인하는 중…")
        background({ [weak self] sender in
            Result {
                try sender.send(job) { p in
                    DispatchQueue.main.async {
                        if let self, self.job === job { self.show(p) }
                    }
                }
            }
        }, { panel, result in
            // 취소한 뒤에 늦게 온 결과는 버림
            if panel.job === job { panel.finish(result) }
        })
    }

    private func show(_ progress: FeedbackProgress) {
        if case .code(let code, let url) = progress {
            loginBox.isHidden = false
            codeLabel.stringValue = code
            loginURL = url
            say("브라우저에서 로그인을 마치기를 기다리는 중…")
            openLogin()
        } else {
            loginBox.isHidden = true
            closeButton.isEnabled = false  // 보내기 시작한 뒤에는 취소할 수 없음
            say("GitHub에 보내는 중…")
        }
    }

    private func finish(_ result: Result<FeedbackIssue, Error>) {
        endJob()
        switch result {
        case .success(let issue):
            showDraft()
            refresh()
            say([("보냈습니다. ", nil), ("이슈 #\(issue.number) 보기", issue.url)])
        case .failure(FeedbackFailure.unknown):
            say([(FeedbackFailure.unknown.message + " ", nil)] + Self.maybeRegistered)
        case .failure(let error):
            // 예상하지 못한 오류 글에는 토큰이 섞일 수 있어 내용을 보이지 않음
            say(((error as? FeedbackFailure)?.message ?? "예상하지 못한 오류로 보내지 못했습니다.") + "\n쓴 글은 그대로 있습니다.")
        }
    }

    private func endJob() {
        job = nil
        loginBox.isHidden = true
        closeButton.isEnabled = true
        refresh()
        checkAccount()
    }

    /// 앞서 보낸 글이 등록됐는지 모를 때, 그래도 다시 보낼지 물음
    private func confirmAgain() -> Bool {
        let a = NSAlert()
        a.alertStyle = .warning
        a.messageText = "앞서 보낸 글이 이미 등록됐을 수 있습니다."
        a.informativeText = "다시 보내면 같은 이슈가 두 개 생길 수 있습니다. 이슈 목록에서 먼저 확인하세요."
        for title in ["이슈 목록 보기", "다시 보내기", "등록됐으니 글 지우기", "취소"] { a.addButton(withTitle: title) }
        a.buttons[3].keyEquivalent = "\u{1b}"
        switch a.runModal() {
        case .alertFirstButtonReturn:
            open(FeedbackGitHub.issuesPage)
        case .alertSecondButtonReturn:
            return true
        case .alertThirdButtonReturn:
            sender.clear()
            showDraft()
            refresh()
            say([])
        default:
            break
        }
        return false
    }

    // MARK: 로그인

    private func open(_ url: String) {
        if let u = URL(string: url) { NSWorkspace.shared.open(u) }
    }

    @objc private func openLogin() { open(loginURL) }

    @objc private func copyCode() {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(codeLabel.stringValue, forType: .string)
        say("코드를 복사했습니다. 브라우저에서 로그인을 마치기를 기다리는 중…")
    }

    @objc private func signOut() {
        signOutButton.isEnabled = false
        background({ $0.signOut() }) { panel, ok in
            panel.refresh()
            panel.checkAccount()
            panel.say([(ok ? "이 컴퓨터의 로그인 정보를 지웠습니다. " : "이 컴퓨터의 자격 증명 저장소에서 로그인 정보를 지우지 못했습니다. ", nil),
                       ("앱에 준 허용까지 거두려면 ", nil), ("GitHub 설정", FeedbackGitHub.revokePage), ("에서 해제하세요.", nil)])
        }
    }

    // MARK: 취소와 닫기

    @objc private func closeOrCancel() {
        guard let job else {
            close()
            return
        }
        if job.cancel() {
            endJob()
            say(FeedbackFailure.canceled.message + " 쓴 글은 그대로 있습니다.")
        }
    }

    /// 로그인까지는 취소하고 닫음. 등록 요청을 보내기 시작했으면 결과를 받을 때까지 닫지 않음
    @objc func windowShouldClose(_ window: NSWindow) -> Bool {
        if job?.cancel() == false {
            say("이미 GitHub에 보내는 중입니다. 결과를 받은 뒤에 닫을 수 있습니다.")
            return false
        }
        job = nil
        return true
    }
}
