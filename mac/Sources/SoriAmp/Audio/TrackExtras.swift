import AVFoundation
import SoriAmpCore

/// 로컬 파일의 음량 평준화 값과 가사. 백그라운드에서 부름
enum TrackExtras {
    struct Info {
        var replayGain = ReplayGain.Values()
        var lyrics: Lyrics?
    }

    static func load(_ url: URL) -> Info {
        guard url.isFileURL else { return Info() }
        var info = Info()
        var embeddedLyrics: String?
        if url.pathExtension.lowercased() == "mp3" {
            let e = ID3.extras(url: url)
            info.replayGain = ReplayGain.values(from: e.userText)
            embeddedLyrics = e.lyrics
        } else {
            let tags = ffprobeTags(url) ?? assetTags(url)
            info.replayGain = ReplayGain.values(from: tags)
            embeddedLyrics = tags.first { ["lyrics", "unsyncedlyrics", "©lyr"].contains($0.key.lowercased()) }?.value
        }
        // 같은 폴더의 같은 이름 .lrc 파일이 태그 안의 가사보다 먼저임
        let lrc = url.deletingPathExtension().appendingPathExtension("lrc")
        if let data = try? Data(contentsOf: lrc) {
            let l = Lyrics.parse(TextDecoding.decodeFile(data))
            if !l.lines.isEmpty { info.lyrics = l }
        }
        if info.lyrics == nil, let s = embeddedLyrics {
            let l = Lyrics.parse(s)
            if !l.lines.isEmpty { info.lyrics = l }
        }
        return info
    }

    /// flac·ogg·opus·m4a의 태그. ffprobe가 형식을 가장 고르게 읽음
    private static func ffprobeTags(_ url: URL) -> [String: String]? {
        guard let ffprobe = Tools.path("ffprobe") else { return nil }
        let r = Tools.run(ffprobe, ["-v", "error", "-show_entries", "format_tags:stream_tags", "-of", "json", url.path],
                          timeout: 10)
        guard r.status == 0, let json = LooseJSON.object(r.stdout) else { return nil }
        var tags: [String: String] = [:]
        for s in (json["streams"] as? [[String: Any]]) ?? [] {
            for (k, v) in (s["tags"] as? [String: Any]) ?? [:] { if let v = v as? String { tags[k] = v } }
        }
        for (k, v) in ((json["format"] as? [String: Any])?["tags"] as? [String: Any]) ?? [:] {
            if let v = v as? String { tags[k] = v }
        }
        return tags
    }

    /// ffmpeg가 없을 때: AVFoundation이 읽는 태그(m4a의 가사와 iTunes 사용자 태그)
    private static func assetTags(_ url: URL) -> [String: String] {
        let sem = DispatchSemaphore(value: 0)
        var tags: [String: String] = [:]
        Task.detached {
            let asset = AVURLAsset(url: url)
            if let items = try? await asset.load(.metadata) {
                for item in items {
                    guard let v = try? await item.load(.stringValue), !v.isEmpty else { continue }
                    if item.identifier == .iTunesMetadataLyrics || item.identifier == .id3MetadataUnsynchronizedLyric {
                        tags["lyrics"] = v
                    } else if let key = item.key as? String {
                        // iTunes 사용자 태그는 "com.apple.iTunes:replaygain_track_gain"처럼 앞에 이름공간이 붙음
                        tags[key.components(separatedBy: ":").last ?? key] = v
                    }
                }
            }
            sem.signal()
        }
        sem.wait()
        return tags
    }
}
