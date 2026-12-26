import CryptoKit
import Foundation

/// Last.fm 기록 규칙과 요청 서명
public enum Scrobble {
    /// Last.fm 규칙: 30초보다 긴 곡을 절반 또는 4분 가운데 먼저 오는 만큼 들었을 때 기록함
    public static func threshold(duration: Double) -> Double? {
        guard duration > 30 else { return nil }
        return min(duration / 2, 240)
    }

    public static func shouldScrobble(duration: Double, played: Double) -> Bool {
        guard let t = threshold(duration: duration) else { return false }
        return played >= t
    }

    /// 기록 전송이 거절됐을 때 할 일
    public enum Refusal: Equatable {
        case reconnect  // 로그인이나 API 키가 막힘: 기록은 두고 다시 연결하게 함
        case drop       // 내용이 잘못돼 다시 보내도 거절됨: 그 기록만 버림
        case retry      // 잠깐의 문제: 다음에 다시 보냄
    }

    /// Last.fm 오류 번호로 나눔(https://www.last.fm/api/errorcodes)
    public static func refusal(_ code: Int) -> Refusal {
        switch code {
        case 4, 9, 10, 13, 14, 26: return .reconnect
        case 5, 6, 7: return .drop
        default: return .retry
        }
    }

    /// 보내는 동안 바뀌었을 수 있는 목록에서 보낸 기록만 뺌
    public static func remove(_ sent: [[String: String]], from queue: [[String: String]]) -> [[String: String]] {
        var left = queue
        for item in sent { if let i = left.firstIndex(of: item) { left.remove(at: i) } }
        return left
    }

    /// api_sig: 이름순으로 이름과 값을 이어 붙이고 비밀값을 더한 MD5. format·callback은 빼야 함
    public static func signature(_ params: [String: String], secret: String) -> String {
        let joined = params.filter { $0.key != "format" && $0.key != "callback" }
            .sorted { $0.key < $1.key }
            .map { $0.key + $0.value }
            .joined() + secret
        return Insecure.MD5.hash(data: Data(joined.utf8)).map { String(format: "%02x", $0) }.joined()
    }

    /// 폼 본문(application/x-www-form-urlencoded)
    public static func formBody(_ params: [String: String]) -> Data {
        var allowed = CharacterSet.alphanumerics
        allowed.insert(charactersIn: "-._~")
        let s = params.sorted { $0.key < $1.key }.map { k, v in
            (k.addingPercentEncoding(withAllowedCharacters: allowed) ?? k) + "="
                + (v.addingPercentEncoding(withAllowedCharacters: allowed) ?? v)
        }.joined(separator: "&")
        return Data(s.utf8)
    }
}
