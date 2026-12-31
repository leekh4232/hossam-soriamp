import Foundation

/// GitHub과 주고받는 부분. 토큰과 device_code는 오류 글에 넣지 않음
public struct FeedbackGitHub {
    /// 모든 Hossam 앱이 함께 쓰는 GitHub App의 Client ID. 공개해도 되는 값임
    private static let clientID = "Iv23li9tblDqvQfLGF2q"
    private static let repo = "leekh4232/mallang-soriamp"
    public static let issuesPage = "https://github.com/\(repo)/issues"
    /// GitHub 쪽 허용을 해제하는 곳
    public static let revokePage = "https://github.com/settings/apps/authorizations"

    // 시험에서만 가짜 서버로 바꿈
    var login = "https://github.com"
    var api = "https://api.github.com"

    static func isGitHub(_ url: String) -> Bool { url.hasPrefix("https://github.com/") }

    // MARK: 로그인

    func deviceCode() throws -> [String: Any] {
        try login("/login/device/code", [:])
    }

    func token(_ fields: [String: String]) throws -> [String: Any] {
        try login("/login/oauth/access_token", fields)
    }

    /// 로그인 실패는 HTTP 200에 error로도 오므로 답을 그대로 돌려줌
    private func login(_ path: String, _ fields: [String: String]) throws -> [String: Any] {
        let form = Scrobble.formBody(fields.merging(["client_id": Self.clientID]) { a, _ in a })
        let answer: Answer
        do {
            answer = try Self.post(login + path, form, ["Accept": "application/json", "Content-Type": "application/x-www-form-urlencoded"])
        } catch {
            throw FeedbackFailure.unreachable("GitHub에 연결하지 못했습니다. 인터넷 연결을 확인한 뒤 다시 보내세요.")
        }
        if answer.status == 429 || answer.status >= 500 {
            throw FeedbackFailure.unreachable("GitHub 로그인이 잠시 되지 않습니다 (HTTP \(answer.status)). 조금 뒤에 다시 보내세요.")
        }
        if answer.status != 200 && answer.json["error"] == nil {
            throw FeedbackFailure.failed("GitHub 로그인을 시작하지 못했습니다 (HTTP \(answer.status)).")
        }
        return answer.json
    }

    /// 로그인이 거절된 까닭
    static func loginFailure(_ error: String?) -> FeedbackFailure {
        switch error {
        case "expired_token": return .failed("로그인 코드의 시간이 지났습니다. 다시 보내면 새 코드를 받습니다.")
        case "access_denied": return .failed("GitHub에서 로그인을 취소했습니다. 다시 보내면 새 코드를 받습니다.")
        case "device_flow_disabled": return .failed("이 앱의 GitHub 로그인이 꺼져 있습니다. 앱을 만든 사람이 설정을 고쳐야 합니다.")
        case "incorrect_client_credentials": return .failed("이 앱의 GitHub 로그인 설정이 맞지 않습니다. 앱을 만든 사람이 고쳐야 합니다.")
        case let error?: return .failed("GitHub 로그인에 실패했습니다 (\(error)).")
        case nil: return .failed("GitHub 로그인에 실패했습니다.")
        }
    }

    // MARK: 이슈 등록

    func createIssue(token: String, title: String, body: String) throws -> FeedbackIssue {
        let data = try JSONSerialization.data(withJSONObject: ["title": title, "body": body])
        let answer: Answer
        do {
            answer = try Self.post("\(api)/repos/\(Self.repo)/issues", data, [
                "Accept": "application/vnd.github+json", "Content-Type": "application/json",
                "X-GitHub-Api-Version": "2026-03-10", "Authorization": "Bearer \(token)",
            ])
        } catch Lost.notConnected {
            throw FeedbackFailure.failed("GitHub에 연결하지 못해 보내지 못했습니다. 인터넷 연결을 확인한 뒤 다시 보내세요.")
        } catch {
            throw FeedbackFailure.unknown
        }
        switch answer.status {
        case 200..<300:
            guard let number = answer.json["number"] as? Int, let url = answer.json["html_url"] as? String,
                  Self.isGitHub(url) else { throw FeedbackFailure.unknown }
            return FeedbackIssue(number: number, url: url)
        case 401: throw FeedbackFailure.unauthorized
        case 500...: throw FeedbackFailure.unknown  // 등록한 뒤에 응답만 실패했을 수 있음
        default: throw FeedbackFailure.failed(Self.refusal(answer))
        }
    }

    private static func refusal(_ answer: Answer) -> String {
        let limited = answer.status == 429 || answer.status == 403
            && (answer.header("Retry-After") != nil || answer.header("X-RateLimit-Remaining") == "0")
        let reason: String
        switch answer.status {
        case _ where limited: reason = "짧은 시간에 요청이 많아 GitHub이 잠시 막았습니다. 조금 뒤에 다시 보내세요"
        case 403: reason = "이 계정으로는 이슈를 등록할 수 없다고 GitHub이 답했습니다. 앱의 권한이나 저장소·계정의 제한 때문일 수 있습니다"
        case 404: reason = "저장소를 찾지 못했거나, 이 로그인으로는 그 저장소에 이슈를 등록할 수 없습니다. 앱의 권한이나 저장소 설정 때문일 수 있습니다"
        case 410: reason = "이 저장소는 지금 이슈를 받지 않습니다"
        case 422: reason = "GitHub이 제목이나 내용을 받지 않았습니다"
        default: reason = "GitHub이 요청을 받지 않았습니다"
        }
        let message = (answer.json["message"] as? String ?? "").prefix(300)
        return "\(reason) (HTTP \(answer.status))." + (message.isEmpty ? "" : "\nGitHub의 답: \(message)")
    }

    // MARK: 요청

    private struct Answer {
        var response: HTTPURLResponse
        var json: [String: Any]
        var status: Int { response.statusCode }
        func header(_ name: String) -> String? { response.value(forHTTPHeaderField: name) }
    }

    private enum Lost: Error {
        /// 연결하기 전에 실패해 요청이 나가지 않음
        case notConnected
        /// 연결한 뒤 응답을 받지 못함
        case noAnswer
    }

    /// 요청마다 세션을 새로 만듦: 끊긴 연결을 다시 쓰다 요청이 두 번 나가는 일이 없고, 쿠키와 캐시도 남지 않음
    private static func post(_ url: String, _ body: Data, _ headers: [String: String]) throws -> Answer {
        var request = URLRequest(url: URL(string: url)!)
        request.httpMethod = "POST"
        request.httpBody = body
        request.allHTTPHeaderFields = headers
        request.setValue("SoriAmp/1.0", forHTTPHeaderField: "User-Agent")
        let config = URLSessionConfiguration.ephemeral
        config.timeoutIntervalForRequest = 30
        config.timeoutIntervalForResource = 60
        let exchange = Exchange()
        let session = URLSession(configuration: config, delegate: exchange, delegateQueue: nil)
        session.dataTask(with: request).resume()
        session.finishTasksAndInvalidate()
        exchange.done.wait()
        // 실패는 본문이 끊겨도 상태 코드만으로 까닭을 알 수 있음
        guard let response = exchange.response, exchange.error == nil || (400..<500).contains(response.statusCode) else {
            throw exchange.sent ? Lost.noAnswer : Lost.notConnected
        }
        return Answer(response: response, json: (try? JSONSerialization.jsonObject(with: exchange.data)) as? [String: Any] ?? [:])
    }

    /// 요청 하나의 답을 모음
    private final class Exchange: NSObject, URLSessionDataDelegate {
        let done = DispatchSemaphore(value: 0)
        var data = Data()
        var response: HTTPURLResponse?
        var error: URLError?
        private var metrics: URLSessionTaskMetrics?

        /// 요청이 나갔을 수 있는지. 확실하지 않으면 나간 것으로 봄
        var sent: Bool {
            switch error?.code {
            case .cannotFindHost, .cannotConnectToHost, .dnsLookupFailed, .secureConnectionFailed, .serverCertificateUntrusted,
                 .serverCertificateHasBadDate, .serverCertificateHasUnknownRoot, .serverCertificateNotYetValid:
                return false
            case .notConnectedToInternet, .timedOut:
                return metrics?.transactionMetrics.contains { $0.requestStartDate != nil } ?? true
            default:
                return true
            }
        }

        /// 다른 주소로 넘어가면 토큰이 든 헤더까지 가므로 리디렉션을 따라가지 않음
        func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                        newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
            completionHandler(nil)
        }

        func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive data: Data) {
            self.data.append(data)
        }

        func urlSession(_ session: URLSession, task: URLSessionTask, didFinishCollecting metrics: URLSessionTaskMetrics) {
            self.metrics = metrics
        }

        func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
            response = task.response as? HTTPURLResponse
            self.error = error.map { $0 as? URLError ?? URLError(.unknown) }
            done.signal()
        }
    }
}
