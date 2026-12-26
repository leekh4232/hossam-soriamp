import Foundation

/// yt-dlp·ffprobe가 쓴 JSON 읽기
public enum LooseJSON {
    private static let loneSurrogate = Rx(#"\\u[dD][89abAB][0-9a-fA-F]{2}(?!\\u[dD][c-fC-F])|(?<!\\u[dD][89abAB][0-9a-fA-F]{2})\\u[dD][c-fC-F][0-9a-fA-F]{2}"#)

    /// 제목에 반쪽만 남은 이모지가 하나라도 있으면 Foundation이 전체를 거절하므로, 그 글자만 바꿔 다시 읽음
    public static func object(_ data: Data) -> [String: Any]? {
        func parse(_ d: Data) -> [String: Any]? { (try? JSONSerialization.jsonObject(with: d)) as? [String: Any] }
        return parse(data) ?? parse(Data(loneSurrogate.replace(String(decoding: data, as: UTF8.self), #"\\ufffd"#).utf8))
    }
}
