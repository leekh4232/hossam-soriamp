import Foundation

public enum YouTube {
    private static let hosts = ["youtube.com", "youtu.be", "youtube-nocookie.com"]

    public static func isYouTubeURL(_ url: URL) -> Bool {
        guard let h = url.host?.lowercased() else { return false }
        return hosts.contains { h == $0 || h.hasSuffix("." + $0) }
    }

    /// 재생목록 전체를 넣을 주소인지. watch?v=...&list=... 처럼 둘 다 있어도 전체로 봄(개인 목록은 영상 하나)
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

    public static let liveNotice = "지금 방송 중이라 받을 수 없습니다. 방송이 끝난 뒤 다시 받아 주세요."

    /// yt-dlp가 준 영상 정보가 지금 방송 중인 라이브인지
    public static func isLive(_ info: [String: Any]) -> Bool {
        info["live_status"] as? String == "is_live" || info["is_live"] as? Bool == true
    }

    /// 방송 중이라 뺀 영상 수를 알리는 문구. 없으면 빈 글
    public static func liveNote(_ count: Int) -> String {
        count > 0 ? " · 방송 중 \(count)개 제외" : ""
    }

    /// 영상의 챕터를 하나씩 곡으로 바꿈. 챕터가 둘보다 적으면 빈 목록. 앨범은 영상 제목
    public static func chapterTracks(_ url: URL, _ info: MediaInfo) -> [Track] {
        let total = info.duration > 0 ? info.duration : nil
        let valid = info.chapters.filter { c in (c.end ?? total).map { $0 > c.start } ?? true }
        guard valid.count >= 2 else { return [] }
        let (chapters, bare) = DownloadText.splitBareChapters(DownloadText.stripChapterNumbers(valid))
        let order: TitleOrder = bare || DownloadText.chapterArtistFirst(chapters.map(\.title)) ? .artistFirst : .songFirst
        let cleaned = DownloadText.cleanTitle(info.title)
        // 앨범 이름은 경로의 마지막 부분만 보이므로 제목의 빗금을 모양이 같은 글자로 바꿈
        let album = (cleaned.isEmpty ? "YouTube" : cleaned)
            .replacingOccurrences(of: "/", with: "／", options: .literal).replacingOccurrences(of: "\\", with: "＼", options: .literal)
        return chapters.map { c in
            let tag = DownloadText.tags(info, c.title, order, nil)
            let end = c.end ?? total
            return Track(url: url, title: tag.title, artist: tag.artist, album: album, duration: end.map { $0 - c.start },
                         group: album, start: c.start, end: end)
        }
    }

    /// yt-dlp --flat-playlist -J 출력에서 영상 목록과 비공개·삭제로 빠진 수를 꺼냄
    public static func parseFlatPlaylist(_ data: Data) -> (title: String?, entries: [Track], unavailable: Int) {
        guard let root = LooseJSON.object(data) else { return (nil, [], 0) }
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
