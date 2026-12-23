import Foundation

public enum YouTube {
    private static let hosts: Set<String> = [
        "youtube.com", "www.youtube.com", "m.youtube.com", "music.youtube.com", "youtu.be", "www.youtu.be",
    ]

    public static func isYouTubeURL(_ url: URL) -> Bool {
        guard let h = url.host?.lowercased() else { return false }
        return hosts.contains(h)
    }

    /// 재생목록 주소인지. watch?v=...&list=... 처럼 둘 다 있으면 영상 하나로 봄
    public static func isPlaylistURL(_ url: URL) -> Bool {
        guard isYouTubeURL(url), let c = URLComponents(url: url, resolvingAgainstBaseURL: false) else { return false }
        let names = Set((c.queryItems ?? []).map(\.name))
        return names.contains("list") && !names.contains("v")
    }

    /// 비공개·삭제된 영상은 재생목록에서 제목이 이렇게 표시됨
    public static func isUnavailable(title: String?) -> Bool {
        title == "[Private video]" || title == "[Deleted video]"
    }

    /// yt-dlp --flat-playlist -J 출력에서 영상 목록을 꺼냄
    public static func parseFlatPlaylist(_ data: Data) -> (title: String?, entries: [Track]) {
        guard let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return (nil, []) }
        let title = root["title"] as? String
        let entries = (root["entries"] as? [[String: Any]] ?? []).compactMap { e -> Track? in
            guard let id = e["id"] as? String,
                  let url = URL(string: "https://www.youtube.com/watch?v=\(id)") else { return nil }
            let name = e["title"] as? String
            if isUnavailable(title: name) { return nil }
            return Track(url: url, title: name, artist: e["uploader"] as? String ?? e["channel"] as? String,
                         duration: e["duration"] as? Double)
        }
        return (title, entries)
    }
}
