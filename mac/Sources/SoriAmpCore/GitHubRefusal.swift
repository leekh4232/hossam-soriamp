import Foundation

/// GitHub이 조회나 내려받기를 거절한 까닭을 사용자에게 보여 줄 글로 바꿈
public enum GitHubRefusal {
    /// header는 응답 머리글을 이름으로 찾아 줌
    public static func text(status: Int, now: Date = Date(), timeZone: TimeZone = .current,
                            header: (String) -> String?) -> String {
        switch status {
        case 403, 429:
            guard header("X-RateLimit-Remaining") == "0" else {
                return "GitHub이 요청을 잠시 막았습니다(서버 응답 \(status)). 조금 뒤에 다시 확인해 주세요."
            }
            var when = "한 시간쯤 뒤에"
            if let reset = header("X-RateLimit-Reset").flatMap(Double.init), reset > now.timeIntervalSince1970 {
                let f = DateFormatter()
                f.locale = Locale(identifier: "ko_KR")
                f.timeZone = timeZone
                f.dateFormat = "a h:mm"
                // 분 아래를 버리면 풀리기 직전 시각이 되므로 1분을 더함
                when = f.string(from: Date(timeIntervalSince1970: reset + 60)) + " 이후에"
            }
            return "GitHub의 시간당 조회 한도를 넘었습니다(서버 응답 \(status)). 같은 인터넷을 쓰는 다른 앱의 조회도 함께 셉니다. "
                + "\(when) 다시 확인해 주세요."
        case 500...:
            return "GitHub 서버에 문제가 있습니다(서버 응답 \(status)). 조금 뒤에 다시 확인해 주세요."
        default:
            return "서버 응답 \(status)"
        }
    }
}
