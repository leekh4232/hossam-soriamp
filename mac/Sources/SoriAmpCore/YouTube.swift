import Foundation

public enum YouTube {
    private static let hosts: Set<String> = [
        "youtube.com", "www.youtube.com", "m.youtube.com", "music.youtube.com", "youtu.be", "www.youtu.be",
    ]

    public static func isYouTubeURL(_ url: URL) -> Bool {
        guard let h = url.host?.lowercased() else { return false }
        return hosts.contains(h)
    }

    /// 재생목록 전체를 넣을 주소인지. watch?v=...&list=... 처럼 둘 다 있어도 전체로 봄(자동 믹스·개인 목록은 영상 하나)
    public static func isPlaylistURL(_ url: URL) -> Bool {
        let (video, list) = DownloadText.videoAndList(url.absoluteString)
        return isYouTubeURL(url) && list != nil && (video == nil || !DownloadText.isPersonalList(list))
    }

    /// 비공개·삭제된 영상은 재생목록에서 제목이 이렇게 표시됨
    public static func isUnavailable(title: String?) -> Bool {
        title == "[Private video]" || title == "[Deleted video]"
    }

    /// 빠진 영상 수를 알리는 문구. 메인 창 표시 칸에 들어가게 짧게 씀. 없으면 빈 글
    public static func unavailableNote(_ count: Int) -> String {
        count > 0 ? " · 비공개·삭제 \(count)개 제외" : ""
    }

    /// yt-dlp --flat-playlist -J 출력에서 영상 목록과 비공개·삭제로 빠진 수를 꺼냄
    public static func parseFlatPlaylist(_ data: Data) -> (title: String?, entries: [Track], unavailable: Int) {
        guard let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return (nil, [], 0) }
        let title = root["title"] as? String
        var unavailable = 0
        let entries = (root["entries"] as? [[String: Any]] ?? []).compactMap { e -> Track? in
            guard let id = e["id"] as? String,
                  let url = URL(string: "https://www.youtube.com/watch?v=\(id)") else { return nil }
            let name = e["title"] as? String
            if isUnavailable(title: name) {
                unavailable += 1
                return nil
            }
            return Track(url: url, title: name, artist: e["uploader"] as? String ?? e["channel"] as? String,
                         duration: e["duration"] as? Double)
        }
        return (title, entries, unavailable)
    }
}
