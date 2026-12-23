import Foundation

/// 운영체제의 자격 증명 저장소에 둔 글 하나. 잠겼거나 접근을 거부당해 쓸 수 없으면 nil이나 false
public protocol FeedbackStore {
    /// 값을 읽지 않고 있는지만 봄
    var exists: Bool { get }
    func load() -> String?
    func save(_ value: String) -> Bool
    /// 원래 없었어도 true
    func delete() -> Bool
}

public enum FeedbackSignedIn {
    case no, yes
    /// 저장소를 쓸 수 없어 앱을 끄면 로그아웃됨
    case untilExit
}

/// 이 앱의 GitHub 로그인. 토큰은 FeedbackSender 밖으로 나가지 않음
final class FeedbackAccount {
    private struct Tokens: Codable {
        var access: String
        /// 만료 시각(유닉스 초). 없으면 만료되지 않음
        var accessUntil: Double?
        var refresh: String?
        var refreshUntil: Double?

        /// 토큰이 없는 답(오류)이면 nil
        init?(_ answer: [String: Any]) {
            guard let access = answer["access_token"] as? String, !access.isEmpty else { return nil }
            func until(_ key: String) -> Double? { (answer[key] as? Double).map { Date().timeIntervalSince1970 + $0 } }
            self.access = access
            accessUntil = until("expires_in")
            refresh = answer["refresh_token"] as? String
            refreshUntil = until("refresh_token_expires_in")
        }

        static func alive(_ until: Double?, early: Double = 0) -> Bool {
            until.map { Date().timeIntervalSince1970 + early < $0 } ?? true
        }
    }

    /// 만료되기 5분 전부터 갱신함
    private static let refreshEarly = 300.0

    private let store: FeedbackStore
    /// 갱신이 겹치면 한쪽의 새 토큰이 무효가 되므로 갱신하는 동안에도 쥠
    private let lock = NSLock()
    /// 저장소에 넣지 못한 토큰. 앱이 켜져 있는 동안만 기억함
    private var memory: Tokens?

    init(store: FeedbackStore) { self.store = store }

    func signedIn() -> FeedbackSignedIn {
        lock.withLock { memory != nil ? .untilExit : store.exists ? .yes : .no }
    }

    /// 쓸 수 있는 토큰. 만료됐으면 갱신함. 로그인해야 하면 nil
    func token(_ github: FeedbackGitHub) throws -> String? {
        try lock.withLock {
            guard let tokens = memory ?? stored() else { return nil }
            if Tokens.alive(tokens.accessUntil, early: Self.refreshEarly) { return tokens.access }
            var fresh: Tokens?
            if let refresh = tokens.refresh, Tokens.alive(tokens.refreshUntil) {
                // 연결 실패는 여기서 던져져 옛 토큰이 남음
                fresh = Tokens(try github.token(["grant_type": "refresh_token", "refresh_token": refresh]))
            }
            keep(fresh)
            return fresh?.access
        }
    }

    /// 기기 로그인. 코드와 페이지를 onCode로 넘기고 사용자가 브라우저에서 마칠 때까지 기다림
    func signIn(_ github: FeedbackGitHub, _ job: FeedbackJob, onCode: (String, String) -> Void) throws -> String {
        let answer = try github.deviceCode()
        try job.check()
        guard let device = answer["device_code"] as? String, let code = answer["user_code"] as? String,
              let url = answer["verification_uri"] as? String, FeedbackGitHub.isGitHub(url) else {
            throw FeedbackGitHub.loginFailure(answer["error"] as? String)
        }
        let until = Date().addingTimeInterval(answer["expires_in"] as? Double ?? 900)
        var interval = answer["interval"] as? Int ?? 5
        onCode(code, url)
        while true {
            try job.wait(interval)
            guard Date() < until else { throw FeedbackGitHub.loginFailure("expired_token") }
            let result = Result {
                try github.token(["device_code": device, "grant_type": "urn:ietf:params:oauth:grant-type:device_code"])
            }
            // 취소한 뒤에 도착한 토큰은 보관하지 않음
            try job.check()
            // 잠깐 끊긴 것일 수 있어 코드가 만료될 때까지 천천히 다시 물음
            if case .failure(FeedbackFailure.unreachable) = result {
                interval += 5
                continue
            }
            let answer = try result.get()
            if let tokens = Tokens(answer) {
                lock.withLock { keep(tokens) }
                return tokens.access
            }
            switch answer["error"] as? String {
            case "authorization_pending": break
            case "slow_down": interval = max(interval + 5, answer["interval"] as? Int ?? 0)
            case let error: throw FeedbackGitHub.loginFailure(error)
            }
        }
    }

    func signOut() -> Bool {
        lock.withLock {
            memory = nil
            return store.delete()
        }
    }

    /// 서버가 받지 않는 토큰을 버림
    func expire() {
        lock.withLock { keep(nil) }
    }

    private func stored() -> Tokens? {
        store.load().flatMap { try? JSONDecoder().decode(Tokens.self, from: Data($0.utf8)) }
    }

    /// 새 토큰으로 바로 바꿔 둠. nil이면 버림. 잠금을 쥔 채 부름
    private func keep(_ tokens: Tokens?) {
        memory = nil
        if let tokens {
            if let data = try? JSONEncoder().encode(tokens), store.save(String(decoding: data, as: UTF8.self)) { return }
            memory = tokens
        }
        // 무효가 된 옛 토큰을 남기지 않음
        _ = store.delete()
    }
}
