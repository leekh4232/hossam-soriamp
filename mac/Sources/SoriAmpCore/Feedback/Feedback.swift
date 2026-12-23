import Foundation

/// 「불편한 점 보내기」: GitHub에 로그인해 이 앱의 저장소에 이슈를 등록함
/// Hossam 앱의 공통 규격(hossam-repo-sync의 docs/feedback-spec.md)을 따름
/// Windows판 windows/src/Core/Feedback과 문구·순서가 같아야 함

public enum FeedbackFailure: Error, Equatable {
    /// 등록되지 않은 것이 확실함
    case failed(String)
    /// 로그인 서버에 닿지 못했거나 서버가 잠시 답하지 못함. 등록되지 않은 것이 확실함
    case unreachable(String)
    /// 토큰이 더는 통하지 않음(HTTP 401)
    case unauthorized
    /// 보냈지만 등록됐는지 모름. 저절로 다시 보내면 안 됨
    case unknown
    case canceled

    public var message: String {
        switch self {
        case .failed(let s), .unreachable(let s): return s
        case .unauthorized: return "GitHub이 로그인을 받지 않았습니다. 로그아웃한 뒤 다시 보내세요."
        case .unknown: return "GitHub의 응답을 받지 못해 등록됐는지 알 수 없습니다."
        case .canceled: return "취소했습니다."
        }
    }
}

public struct FeedbackIssue: Equatable {
    public var number: Int
    public var url: String
}

/// 쓰던 글
public struct FeedbackDraft: Codable, Equatable {
    public static let titleLimit = 256

    public var title = ""
    public var body = ""
    /// 보냈지만 등록됐는지 모르는 글
    public var uncertain = false
}

public enum FeedbackProgress: Equatable {
    /// 브라우저에서 넣을 코드와 그 페이지
    case code(String, url: String)
    /// 등록 요청을 보내기 시작함
    case posting
}

/// 보내기 한 번의 취소와 전송. 둘이 겹쳐도 잠금 하나로 판단해 하나만 일어남
public final class FeedbackJob {
    private enum State { case open, posting, canceled }

    private let condition = NSCondition()
    private var state = State.open
    /// 시험에서만 씀: 기다리는 대신 몇 초인지 넘김
    var onWait: ((Int) -> Void)?

    public init() {}

    /// 이미 보내기 시작했으면 false
    public func cancel() -> Bool {
        condition.withLock {
            guard state != .posting else { return false }
            state = .canceled
            condition.broadcast()
            return true
        }
    }

    func check() throws {
        try condition.withLock { try checkLocked() }
    }

    func startPost() throws {
        try condition.withLock {
            try checkLocked()
            state = .posting
        }
    }

    /// 등록되지 않은 것이 확실해 다시 취소할 수 있게 함
    func endPost() {
        condition.withLock { state = .open }
    }

    func wait(_ seconds: Int) throws {
        if let onWait {
            onWait(seconds)
            return try check()
        }
        let until = Date().addingTimeInterval(TimeInterval(seconds))
        try condition.withLock {
            while state != .canceled, condition.wait(until: until) {}
            try checkLocked()
        }
    }

    private func checkLocked() throws {
        if state == .canceled { throw FeedbackFailure.canceled }
    }
}

/// 쓰던 글을 지키고 이슈로 등록함. 앱에 하나만 두고 창이 닫혀도 남김
public final class FeedbackSender {
    /// 함께 보내는 정보
    public let about: String
    private let file: URL
    private let github: FeedbackGitHub
    private let account: FeedbackAccount
    private let lock = NSLock()
    private var current: FeedbackDraft

    public convenience init(file: URL, about: String, store: FeedbackStore) {
        self.init(file: file, about: about, store: store, github: FeedbackGitHub())
    }

    init(file: URL, about: String, store: FeedbackStore, github: FeedbackGitHub) {
        self.file = file
        self.about = about
        self.github = github
        account = FeedbackAccount(store: store)
        current = (try? JSONDecoder().decode(FeedbackDraft.self, from: Data(contentsOf: file))) ?? FeedbackDraft()
    }

    // 자격 증명 저장소를 읽으므로 화면 스레드에서 부르지 않음
    public func signedIn() -> FeedbackSignedIn { account.signedIn() }
    /// 이 컴퓨터의 로그인 정보를 지움. 저장소에서 지우지 못하면 false
    public func signOut() -> Bool { account.signOut() }

    public var draft: FeedbackDraft { lock.withLock { current } }

    /// 쓰던 글을 남김. 「결과를 모름」 표시는 그대로 둠
    public func write(title: String, body: String) {
        change { $0.title = title; $0.body = body }
    }

    /// 글과 「결과를 모름」 표시를 지움
    public func clear() {
        change { $0 = FeedbackDraft() }
    }

    private func change(_ edit: (inout FeedbackDraft) -> Void) {
        lock.withLock {
            edit(&current)
            // 저장하지 못해도 글은 창에 남아 있으므로 막지 않음
            if current.title.isEmpty && current.body.isEmpty {
                try? FileManager.default.removeItem(at: file)
            } else {
                try? JSONEncoder().encode(current).write(to: file, options: .atomic)
            }
        }
    }

    /// 로그인이 필요하면 이어서 하고, 쓰던 글을 이슈로 등록함. 오래 걸리므로 화면 스레드에서 부르지 않음
    public func send(_ job: FeedbackJob, progress: (FeedbackProgress) -> Void) throws -> FeedbackIssue {
        let draft = self.draft
        try job.check()
        var token = try account.token(github)
        var signedInNow = false
        while true {
            if token == nil {
                token = try account.signIn(github, job) { progress(.code($0, url: $1)) }
                signedInNow = true
            }
            try job.startPost()
            // 응답 전에 앱이 꺼져도 다음에 켤 때 알 수 있게 먼저 적어 둠
            change { $0.uncertain = true }
            progress(.posting)
            do {
                let issue = try github.createIssue(token: token ?? "", title: draft.title.trimmingCharacters(in: .whitespacesAndNewlines),
                                                   body: Self.issueBody(draft.body, about: about))
                clear()
                return issue
            } catch let failure as FeedbackFailure {
                // 등록되지 않은 것이 확실하면 보내기 전 표시로 되돌림
                if failure != .unknown { change { $0.uncertain = draft.uncertain } }
                guard failure == .unauthorized, !signedInNow else { throw failure }
            }
            account.expire()
            token = nil
            job.endPost()
        }
    }

    /// 화면에 보여 준 정보 말고는 아무것도 붙이지 않음
    static func issueBody(_ body: String, about: String) -> String {
        let text = body.trimmingCharacters(in: .whitespacesAndNewlines)
        return (text.isEmpty ? "" : text + "\n\n") + "---\n\n" + about
    }
}
