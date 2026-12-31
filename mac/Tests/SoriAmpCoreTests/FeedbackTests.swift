import Foundation
import Testing
@testable import SoriAmpCore

/// 이 컴퓨터에 띄운 가짜 GitHub. 답을 차례대로 하나씩 하고, 답이 떨어지면 닫혀 연결되지 않음
private final class FakeServer {
    enum Reply {
        case json(Int, String, header: String = "")
        /// 요청을 받고 답하지 않은 채 끊음
        case drop
    }

    struct Call {
        var head: String
        var body: String
    }

    let url: String
    private let lock = NSLock()
    private var seen: [Call] = []
    var calls: [Call] { lock.withLock { seen } }

    init(_ replies: [Reply]) {
        let listener = socket(AF_INET, SOCK_STREAM, 0)
        var address = sockaddr_in()
        address.sin_family = sa_family_t(AF_INET)
        address.sin_addr.s_addr = inet_addr("127.0.0.1")
        var size = socklen_t(MemoryLayout<sockaddr_in>.size)
        withUnsafeMutablePointer(to: &address) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                precondition(bind(listener, $0, size) == 0 && listen(listener, 5) == 0 && getsockname(listener, $0, &size) == 0)
            }
        }
        url = "http://127.0.0.1:\(UInt16(bigEndian: address.sin_port))"
        if replies.isEmpty {
            close(listener)
            return
        }
        Thread.detachNewThread { [self] in
            for reply in replies {
                let client = accept(listener, nil, nil)
                var on: Int32 = 1
                setsockopt(client, SOL_SOCKET, SO_NOSIGPIPE, &on, socklen_t(MemoryLayout<Int32>.size))
                let call = Self.receive(client)
                lock.withLock { seen.append(call) }
                if case .json(let status, let body, let header) = reply {
                    let answer = "HTTP/1.1 \(status) X\r\nContent-Length: \(body.utf8.count)\r\nConnection: close\r\n\(header)\r\n\(body)"
                    _ = Array(answer.utf8).withUnsafeBytes { write(client, $0.baseAddress, $0.count) }
                }
                close(client)
            }
            close(listener)
        }
    }

    private static func receive(_ client: Int32) -> Call {
        var raw = Data()
        var buffer = [UInt8](repeating: 0, count: 4096)
        let gap = Data("\r\n\r\n".utf8)
        while true {
            if let end = raw.range(of: gap) {
                let head = String(decoding: raw[..<end.lowerBound], as: UTF8.self)
                let length = head.lowercased().components(separatedBy: "\r\n").first { $0.hasPrefix("content-length:") }
                    .flatMap { Int($0.dropFirst(15).trimmingCharacters(in: .whitespaces)) } ?? 0
                let body = raw[end.upperBound...]
                if body.count >= length { return Call(head: head, body: String(decoding: body, as: UTF8.self)) }
            }
            let n = read(client, &buffer, buffer.count)
            if n <= 0 { return Call(head: String(decoding: raw, as: UTF8.self), body: "") }
            raw.append(contentsOf: buffer[..<n])
        }
    }
}

/// 키체인 대신 쓰는 저장소
private final class MemoryStore: FeedbackStore {
    var value: String?
    var broken = false

    /// 만료까지 left초 남은 로그인을 보관함
    static func signedIn(_ left: Double) -> MemoryStore {
        let store = MemoryStore()
        let now = Date().timeIntervalSince1970
        store.value = #"{"access":"ghu_old","accessUntil":\#(now + left),"refresh":"ghr_old","refreshUntil":\#(now + 86400)}"#
        return store
    }

    var exists: Bool { !broken && value != nil }
    func load() -> String? { broken ? nil : value }
    func save(_ value: String) -> Bool {
        if !broken { self.value = value }
        return !broken
    }
    func delete() -> Bool {
        if !broken { value = nil }
        return !broken
    }
}

/// 가짜 서버와 메모리 저장소에 붙인 보내기. 실제 GitHub과 키체인에는 닿지 않음
private final class Lab {
    let server: FakeServer
    let store: MemoryStore
    let sender: FeedbackSender
    let file = FileManager.default.temporaryDirectory.appendingPathComponent("soriamp-feedback-\(UUID().uuidString).json")
    var waits: [Int] = []

    init(_ store: MemoryStore, _ replies: [FakeServer.Reply], uncertain: Bool = false) {
        self.store = store
        server = FakeServer(replies)
        try? JSONEncoder().encode(draft(uncertain: uncertain)).write(to: file)
        sender = FeedbackSender(file: file, about: "앱 1.0 · OS 1", store: store, github: FeedbackGitHub(login: server.url, api: server.url))
    }

    deinit { try? FileManager.default.removeItem(at: file) }

    func send(_ progress: (FeedbackJob, FeedbackProgress) -> Void = { _, _ in }) -> Result<FeedbackIssue, FeedbackFailure> {
        let job = FeedbackJob()
        job.onWait = { self.waits.append($0) }
        do {
            return .success(try sender.send(job) { progress(job, $0) })
        } catch {
            return .failure(error as? FeedbackFailure ?? .failed("뜻밖의 오류: \(error)"))
        }
    }

    /// 앱을 다시 켰을 때 읽을 글
    var saved: FeedbackDraft { FeedbackSender(file: file, about: "", store: MemoryStore()).draft }
}

private let code = FakeServer.Reply.json(200, #"{"device_code":"DEV-SECRET","user_code":"ABCD-1234","expires_in":900,"interval":5,"verification_uri":"https://github.com/login/device"}"#)
private let token = FakeServer.Reply.json(200, #"{"access_token":"ghu_new","expires_in":28800,"refresh_token":"ghr_new","refresh_token_expires_in":15897600}"#)
private let created = FakeServer.Reply.json(201, #"{"number":12,"html_url":"https://github.com/leekh4232/mallang-soriamp/issues/12"}"#)
private let sent = Result<FeedbackIssue, FeedbackFailure>.success(
    FeedbackIssue(number: 12, url: "https://github.com/leekh4232/mallang-soriamp/issues/12"))
private func error(_ name: String) -> FakeServer.Reply { .json(200, #"{"error":"\#(name)"}"#) }
private func draft(uncertain: Bool) -> FeedbackDraft { FeedbackDraft(title: "제목", body: "내용", uncertain: uncertain) }

private extension Result where Failure == FeedbackFailure {
    var why: String {
        if case .failure(let f) = self { return f.message }
        return ""
    }
}

@Suite struct FeedbackTests {
    @Test func 처음_보내면_로그인하고_이어서_등록함() throws {
        let slow = FakeServer.Reply.json(200, #"{"error":"slow_down","interval":12}"#)
        let lab = Lab(MemoryStore(), [code, error("authorization_pending"), slow, token, created])
        var seen: [FeedbackProgress] = []
        #expect(lab.send { seen.append($1) } == sent)
        #expect(seen == [.code("ABCD-1234", url: "https://github.com/login/device"), .posting])
        #expect(lab.waits == [5, 5, 12])
        #expect(lab.store.value?.contains("ghr_new") == true)
        #expect(lab.sender.signedIn() == .yes)
        #expect(lab.saved == FeedbackDraft())

        let calls = lab.server.calls
        try #require(calls.count == 5)
        #expect(calls[0].head.hasPrefix("POST /login/device/code "))
        #expect(calls[0].head.contains("Accept: application/json"))
        #expect(calls[1].body.contains("device_code=DEV-SECRET"))
        #expect(calls[4].head.hasPrefix("POST /repos/leekh4232/mallang-soriamp/issues "))
        #expect(calls[4].head.contains("Authorization: Bearer ghu_new"))
        let body = try JSONSerialization.jsonObject(with: Data(calls[4].body.utf8)) as? [String: String]
        #expect(body == ["title": "제목", "body": "내용\n\n---\n\n앱 1.0 · OS 1"], "보여 준 것만 보냄")
    }

    @Test func 로그인이_거절되면_까닭을_알리고_글을_남김() {
        for (name, text) in [("expired_token", "시간이 지났습니다"), ("access_denied", "취소했습니다"), ("incorrect_device_code", "(incorrect_device_code)")] {
            let lab = Lab(MemoryStore(), [code, error(name)])
            let result = lab.send()
            #expect(result.why.contains(text))
            #expect(!result.why.contains("DEV-SECRET"))
            #expect(lab.saved == draft(uncertain: false))
        }
        let expired = #"{"device_code":"D","user_code":"U","expires_in":0,"verification_uri":"https://github.com/login/device"}"#
        #expect(Lab(MemoryStore(), [.json(200, expired)]).send().why.contains("시간이 지났습니다"))
        #expect(Lab(MemoryStore(), [.json(400, #"{"error":"device_flow_disabled"}"#)]).send().why.contains("로그인이 꺼져 있습니다"))
        let elsewhere = #"{"device_code":"D","user_code":"U","verification_uri":"https://example.com/"}"#
        let result = Lab(MemoryStore(), [.json(200, elsewhere)]).send { _, _ in Issue.record("GitHub이 아닌 주소를 열면 안 됨") }
        #expect(result == .failure(.failed("GitHub 로그인에 실패했습니다.")))
    }

    @Test func 로그인_중_잠깐_끊겨도_이어_감() {
        let lab = Lab(MemoryStore(), [code, .drop, .json(503, "{}"), token, created])
        #expect(lab.send() == sent)
        #expect(lab.waits == [5, 10, 15])
    }

    @Test func 로그인까지만_취소할_수_있음() {
        let login = Lab(MemoryStore(), [code, token])
        let canceled = login.send { job, _ in #expect(job.cancel()) }
        #expect(canceled == .failure(.canceled))
        #expect(login.server.calls.count == 1)
        #expect(login.sender.signedIn() == .no)
        #expect(login.saved == draft(uncertain: false))

        let posting = Lab(.signedIn(3600), [created])
        let result = posting.send { job, progress in
            #expect(progress == .posting)
            #expect(!job.cancel())
            #expect(posting.saved == draft(uncertain: true), "보내기 전에 적어 둠")
        }
        #expect(result == sent)
    }

    @Test func 만료된_토큰은_둘_다_바꿈() throws {
        let lab = Lab(.signedIn(10), [token, created])
        #expect(lab.send() == sent)
        let refresh = try #require(lab.server.calls.first).body
        #expect(refresh.contains("grant_type=refresh_token") && refresh.contains("refresh_token=ghr_old"))
        #expect(lab.store.value?.contains("_old") == false)
    }

    @Test func 갱신을_거절당하면_다시_로그인하고_끊기면_로그인을_남김() {
        let lab = Lab(.signedIn(10), [.drop, error("bad_refresh_token"), code, token, created])
        guard case .failure(.unreachable) = lab.send() else {
            Issue.record("연결 실패여야 함")
            return
        }
        #expect(lab.store.value?.contains("ghr_old") == true)
        #expect(lab.send() == sent)
        #expect(lab.store.value?.contains("ghr_new") == true)
    }

    @Test func 저장소를_못쓰면_켜져_있는_동안만_기억함() {
        let store = MemoryStore()
        store.broken = true
        let lab = Lab(store, [code, token, created, created])
        #expect(lab.send() == sent)
        #expect(lab.sender.signedIn() == .untilExit)
        #expect(lab.send() == sent)
        #expect(!lab.sender.signOut())
        #expect(lab.sender.signedIn() == .no)
    }

    @Test func 토큰을_받지_않으면_한번만_다시_로그인함() {
        let rejected = FakeServer.Reply.json(401, "{}")
        let lab = Lab(.signedIn(3600), [rejected, code, token, rejected])
        #expect(lab.send() == .failure(.unauthorized))
        #expect(lab.server.calls.count == 4)
        #expect(lab.saved == draft(uncertain: false))
    }

    @Test func 확실한_실패는_까닭을_알리고_앞선_의심을_지우지_않음() {
        let replies: [(FakeServer.Reply, String)] = [
            (.json(403, #"{"message":"Resource not accessible"}"#), "Resource not accessible"),
            (.json(403, "{}", header: "Retry-After: 60\r\n"), "조금 뒤에"),
            (.json(403, "{}", header: "X-RateLimit-Remaining: 0\r\n"), "조금 뒤에"),
            (.json(429, "{}"), "조금 뒤에"),
            (.json(404, #"{"message":"Not Found"}"#), "Not Found"),
            (.json(410, "{}"), "이슈를 받지 않습니다"),
            (.json(422, #"{"message":"Validation Failed"}"#), "Validation Failed"),
            (.json(307, "{}", header: "Location: /elsewhere\r\n"), "HTTP 307"),
        ]
        for (reply, text) in replies {
            let lab = Lab(.signedIn(3600), [reply], uncertain: true)
            #expect(lab.send().why.contains(text))
            #expect(lab.saved == draft(uncertain: true))
        }
        let offline = Lab(.signedIn(3600), [])
        #expect(offline.send().why.contains("연결하지 못해"))
        #expect(offline.saved == draft(uncertain: false))
    }

    @Test func 결과를_모르면_표시하고_다시_보내지_않음() {
        for reply in [FakeServer.Reply.drop, .json(502, "{}"), .json(201, "{}")] {
            let lab = Lab(.signedIn(3600), [reply, created])
            #expect(lab.send() == .failure(.unknown))
            #expect(lab.server.calls.count == 1)
            #expect(lab.saved == draft(uncertain: true))
        }
    }
}
