import AVFoundation
import SoriAmpCore

/// 재생 전에 필요한 정보(실제 오디오 주소, 샘플레이트, 길이)를 구함. 모두 백그라운드에서 부름
enum MediaResolver {
    struct StreamInfo {
        var url: URL
        var sampleRate: Double
        var channels: Int
        var bitrateKbps: Int
        var duration: Double?
        var title: String?
        var artist: String?
        var thumbnail: URL? = nil
        /// 유튜브가 이 시각 전에는 주소를 열어 주지 않음(403)
        var availableAt: Date? = nil
        /// 유튜브 영상의 제목·채널·챕터. 챕터를 곡으로 나눌 때 씀
        var media = MediaInfo()
    }

    enum Failure: Error, LocalizedError {
        case missingTool(String)
        case failed(String)

        var errorDescription: String? {
            switch self {
            case .missingTool(let t): return "\(t)가 필요함. 터미널에서 brew install \(t) 실행"
            case .failed(let m): return m
            }
        }
    }

    /// 유튜브 오디오 주소는 몇 시간 뒤 만료되므로 until까지만 기억함
    private static var youtubeCache: [String: (info: StreamInfo, until: Date)] = [:]
    /// 지금 확인하고 있는 주소
    private static var resolving: Set<String> = []
    private static let cacheLock = NSCondition()

    /// 기억해 둔 주소. 곧 만료되면 nil
    static func cachedYouTube(_ page: URL) -> StreamInfo? {
        cacheLock.lock(); defer { cacheLock.unlock() }
        return fresh(page.absoluteString)
    }

    /// 열리지 않은 주소를 버려 다음에 새로 얻게 함
    static func forgetYouTube(_ page: URL) {
        cacheLock.lock(); defer { cacheLock.unlock() }
        youtubeCache[page.absoluteString] = nil
    }

    /// cacheLock을 잡고 부름
    private static func fresh(_ key: String) -> StreamInfo? {
        guard let c = youtubeCache[key], Date() < c.until else { return nil }
        return c.info
    }

    /// 주소에 적힌 만료 시각의 10분 전. 적혀 있지 않으면 1시간 뒤
    private static func rememberUntil(_ url: URL) -> Date {
        let expire = URLComponents(url: url, resolvingAgainstBaseURL: false)?.queryItems?
            .first { $0.name == "expire" }?.value.flatMap(Double.init)
        return expire.map { Date(timeIntervalSince1970: $0 - 600) } ?? Date().addingTimeInterval(3600)
    }

    /// 바로 재생할 유튜브 오디오 스트림. 유튜브가 열어 주는 시각까지 기다림
    static func youtube(_ page: URL, timing: PlayTiming? = nil) throws -> StreamInfo {
        let info = try lookUpYouTube(page)
        timing?.lookedUp = Date()
        // 대개 몇 초 뒤라서 그때까지 기다림
        if let wait = info.availableAt?.timeIntervalSinceNow, wait > 0, wait < 60 { Thread.sleep(forTimeInterval: wait) }
        timing?.waited = Date()
        return info
    }

    /// 유튜브 영상의 최고 음질 오디오 스트림. 기억해 둔 것이 있으면 그것을 돌려줌
    static func lookUpYouTube(_ page: URL) throws -> StreamInfo {
        let key = page.absoluteString
        cacheLock.lock()
        // 같은 주소를 이미 확인하고 있으면(미리 얻는 중에 그 곡으로 넘어감) yt-dlp를 또 띄우지 않고 기다림
        while resolving.contains(key) { cacheLock.wait() }
        if let info = fresh(key) {
            cacheLock.unlock()
            return info
        }
        resolving.insert(key)
        cacheLock.unlock()
        defer {
            cacheLock.lock()
            resolving.remove(key)
            cacheLock.broadcast()
            cacheLock.unlock()
        }
        guard let ytdlp = ToolUpdater.ytdlp() else { throw Failure.missingTool("yt-dlp") }
        // bestaudio: 영상 없이 가장 좋은 오디오(대개 Opus 약 160kbps, 48kHz)
        let r = Tools.run(ytdlp, ["-J", "--no-playlist", "--no-warnings", "-f", "bestaudio/best", key], timeout: 60)
        guard r.status == 0, let json = LooseJSON.object(r.stdout),
              let urlString = json["url"] as? String, let url = URL(string: urlString) else {
            let msg = r.stderr.components(separatedBy: .newlines).first { $0.contains("ERROR") } ?? "유튜브 주소를 열 수 없음"
            throw Failure.failed(msg)
        }
        var info = StreamInfo(url: url,
                              sampleRate: (json["asr"] as? Double).flatMap { $0 > 0 ? $0 : nil } ?? 48000,
                              channels: (json["audio_channels"] as? Int) ?? 2,
                              bitrateKbps: Int((json["abr"] as? Double) ?? 0),
                              duration: json["duration"] as? Double,
                              title: json["track"] as? String ?? json["title"] as? String,
                              artist: json["artist"] as? String ?? json["uploader"] as? String ?? json["channel"] as? String,
                              thumbnail: (json["thumbnail"] as? String).flatMap(URL.init(string:)),
                              availableAt: (json["available_at"] as? Double).map { Date(timeIntervalSince1970: $0 + 0.5) })
        info.media.title = json["title"] as? String ?? ""
        info.media.uploader = json["uploader"] as? String ?? json["channel"] as? String ?? ""
        info.media.duration = info.duration ?? 0
        info.media.chapters = (json["chapters"] as? [[String: Any]] ?? []).compactMap { c in
            (c["start_time"] as? Double).map { Chapter($0, c["end_time"] as? Double, c["title"] as? String ?? "") }
        }
        cacheLock.lock()
        youtubeCache[key] = (info, rememberUntil(url))
        cacheLock.unlock()
        return info
    }

    /// 유튜브 재생목록이나 영상 주소를 재생목록 항목으로 바꿈. 영상 하나를 열 때 챕터가 있으면 챕터마다 한 곡
    /// start는 처음 재생할 위치(재생목록 안의 영상 주소면 그 영상), note는 빠진 영상 안내(없으면 빈 글)
    static func youtubeEntries(_ page: URL) throws -> (tracks: [Track], start: Int, note: String) {
        guard let ytdlp = ToolUpdater.ytdlp() else { throw Failure.missingTool("yt-dlp") }
        if YouTube.isPlaylistURL(page) {
            let address = page.absoluteString
            let r = Tools.run(ytdlp, ["--flat-playlist", "-J", "--no-warnings"] + DownloadText.mixLimitArgs(address)
                + [DownloadText.onlyList(address)], timeout: 120)
            let (_, listed, unavailable) = YouTube.parseFlatPlaylist(r.stdout)
            var entries = listed
            let note = DownloadText.mixNote(address, count: entries.count + unavailable) + YouTube.unavailableNote(unavailable)
            let first = DownloadText.onlyVideo(address)
            let start = entries.firstIndex { $0.url.absoluteString == first }
            // 믹스에 주소의 영상이 빠져 있으면 맨 앞에 넣음
            let (video, list) = DownloadText.videoAndList(address)
            if start == nil, video != nil, DownloadText.isMix(list), let url = URL(string: first) {
                entries = [Track(url: url)] + entries.prefix(DownloadText.mixLimit - 1)
            }
            guard r.status == 0, !entries.isEmpty else { throw Failure.failed("재생목록을 읽을 수 없음") }
            return (entries, start ?? 0, note)
        }
        let info = try lookUpYouTube(page)
        let personal = DownloadText.videoAndList(page.absoluteString).list != nil
        let note = personal ? " · 개인 목록 제외" : ""
        let chapters = YouTube.chapterTracks(page, info.media)
        if !chapters.isEmpty { return (chapters, 0, " · 챕터로 나눔" + note) }
        return ([Track(url: page, title: info.title, artist: info.artist, duration: info.duration)], 0, note)
    }

    /// AVAudioFile이 열지 못하는 로컬 파일(ogg, opus 등)의 형식
    static func localFile(_ url: URL) throws -> StreamInfo {
        let unreadable = Failure.failed("열 수 없는 파일: \(url.lastPathComponent)")
        guard FileManager.default.fileExists(atPath: url.path) else { throw unreadable }
        guard let ffprobe = Tools.path("ffprobe") else { throw Failure.missingTool("ffmpeg") }
        let r = Tools.run(ffprobe, ["-v", "error", "-select_streams", "a:0",
                                    "-show_entries", "stream=sample_rate,channels:format=duration,bit_rate",
                                    "-of", "json", url.path], timeout: 20)
        guard r.status == 0, let json = LooseJSON.object(r.stdout),
              let stream = (json["streams"] as? [[String: Any]])?.first,
              let rate = Double(stream["sample_rate"] as? String ?? ""), rate > 0 else {
            throw unreadable
        }
        let format = json["format"] as? [String: Any]
        return StreamInfo(url: url, sampleRate: rate, channels: stream["channels"] as? Int ?? 2,
                          bitrateKbps: (Int(format?["bit_rate"] as? String ?? "") ?? 0) / 1000,
                          duration: Double(format?["duration"] as? String ?? ""), title: nil, artist: nil)
    }

    /// 인터넷 라디오: 주소가 .pls/.m3u면 안의 첫 방송 주소로 바꾸고 ffprobe로 형식을 확인
    static func radio(_ address: URL) throws -> StreamInfo {
        var url = address
        let ext = url.pathExtension.lowercased()
        if PlaylistFile.extensions.contains(ext) {
            let text = TextDecoding.decodeFile(try Data(contentsOf: url))
            // HLS 방송의 m3u8은 짧은 조각의 목록이라 주소를 그대로 ffmpeg에 넘겨야 이어서 재생됨
            if !text.contains("#EXT-X-") {
                let list = PlaylistFile.parse(text, base: url.deletingLastPathComponent(), format: PlaylistFormat(url: url))
                guard let first = list.first else { throw Failure.failed("방송 목록이 비어 있음") }
                url = first.url
            }
        }
        guard let ffprobe = Tools.path("ffprobe") else { throw Failure.missingTool("ffmpeg") }
        let r = Tools.run(ffprobe, ["-v", "error", "-select_streams", "a:0",
                                    "-show_entries", "stream=sample_rate,channels,bit_rate:format_tags=icy-name,icy-br",
                                    "-of", "json", url.absoluteString], timeout: 20)
        guard r.status == 0, let json = LooseJSON.object(r.stdout),
              let stream = (json["streams"] as? [[String: Any]])?.first,
              let rate = Double(stream["sample_rate"] as? String ?? ""), rate > 0 else {
            throw Failure.failed("방송에 연결할 수 없음")
        }
        let tags = (json["format"] as? [String: Any])?["tags"] as? [String: Any]
        let br = Int(stream["bit_rate"] as? String ?? "").map { $0 / 1000 } ?? Int(tags?["icy-br"] as? String ?? "") ?? 0
        return StreamInfo(url: url, sampleRate: rate, channels: stream["channels"] as? Int ?? 2,
                          bitrateKbps: br, duration: nil, title: tags?["icy-name"] as? String, artist: nil)
    }
}

/// 로컬 파일의 제목·가수·길이
enum MetadataLoader {
    static let audioExtensions: Set<String> = ["mp3", "m4a", "aac", "alac", "flac", "wav", "wave", "aif", "aiff",
                                               "aifc", "caf", "mp2", "ogg", "opus", "wma", "ape", "wv"]
    /// AVAudioFile이 직접 못 여는 형식은 ffmpeg로 풀어 재생함
    static let ffmpegOnly: Set<String> = ["ogg", "opus", "wma", "ape", "wv"]

    static func load(_ track: Track) -> Track {
        // 외장 디스크를 잠시 뺀 경우처럼 파일이 없으면 저장해 둔 정보를 그대로 둠
        guard track.url.isFileURL, FileManager.default.fileExists(atPath: track.url.path) else { return track }
        var t = track
        let ext = t.url.pathExtension.lowercased()
        if ext == "mp3", let tag = ID3.read(url: t.url) {
            if !tag.title.isEmpty { t.title = tag.title }
            if !tag.artist.isEmpty { t.artist = tag.artist }
            if !tag.album.isEmpty { t.album = tag.album }
        } else {
            let common = commonMetadata(t.url)
            // macOS는 flac·ogg·opus 등의 태그를 읽지 못함
            if common.isEmpty { t = ffprobeTags(t) }
            for (key, v) in common {
                switch key {
                case .commonKeyTitle: t.title = v
                case .commonKeyArtist: t.artist = v
                case .commonKeyAlbumName: t.album = v
                default: break
                }
            }
        }
        if let f = try? AVAudioFile(forReading: t.url), f.length > 0 {
            t.duration = Double(f.length) / f.processingFormat.sampleRate
        } else if let ffprobe = Tools.path("ffprobe") {
            let r = Tools.run(ffprobe, ["-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", t.url.path],
                              timeout: 10)
            t.duration = Double(String(decoding: r.stdout, as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines)) ?? t.duration
        }
        return t
    }

    /// ffprobe로 읽은 제목·가수·앨범. 형식에 따라 파일 전체나 소리 스트림에 붙어 있음
    private static func ffprobeTags(_ track: Track) -> Track {
        guard let ffprobe = Tools.path("ffprobe") else { return track }
        let r = Tools.run(ffprobe, ["-v", "error", "-show_entries", "format_tags:stream_tags", "-of", "json", track.url.path], timeout: 10)
        let j = LooseJSON.object(r.stdout) ?? [:]
        let places = [j["format"] as? [String: Any]] + (j["streams"] as? [[String: Any]] ?? [])
        var tags: [String: String] = [:]
        for place in places {
            for (k, v) in place?["tags"] as? [String: Any] ?? [:] {
                if let s = v as? String, !s.isEmpty, tags[k.lowercased()] == nil { tags[k.lowercased()] = s }
            }
        }
        var t = track
        t.title = tags["title"] ?? t.title
        t.artist = tags["artist"] ?? t.artist
        t.album = tags["album"] ?? t.album
        return t
    }

    /// m4a 등의 공통 태그. 백그라운드 스레드에서 비동기 API를 기다림
    private static func commonMetadata(_ url: URL) -> [(AVMetadataKey, String)] {
        let sem = DispatchSemaphore(value: 0)
        var result: [(AVMetadataKey, String)] = []
        Task.detached {
            let asset = AVURLAsset(url: url)
            if let items = try? await asset.load(.commonMetadata) {
                for item in items {
                    guard let key = item.commonKey, let v = try? await item.load(.stringValue), !v.isEmpty else { continue }
                    result.append((key, v))
                }
            }
            sem.signal()
        }
        sem.wait()
        return result
    }

    /// 폴더는 안쪽까지 훑어 오디오 파일만 이름순으로 모음
    static func expand(_ urls: [URL]) -> [Track] {
        var result: [Track] = []
        let fm = FileManager.default
        for url in urls {
            if !url.isFileURL {
                result.append(Track(url: url))
                continue
            }
            var isDir: ObjCBool = false
            guard fm.fileExists(atPath: url.path, isDirectory: &isDir) else { continue }
            if isDir.boolValue {
                let items = (fm.enumerator(at: url, includingPropertiesForKeys: nil,
                                           options: [.skipsHiddenFiles])?.allObjects as? [URL]) ?? []
                let files = items.filter { audioExtensions.contains($0.pathExtension.lowercased()) }
                    .sorted { $0.path.localizedStandardCompare($1.path) == .orderedAscending }
                // 폴더로 넣은 곡은 그 곡이 든 폴더를 앨범으로 묶음(하위 폴더마다 따로)
                result += files.map { Track(url: $0, group: $0.deletingLastPathComponent().path) }
            } else if PlaylistFile.extensions.contains(url.pathExtension.lowercased()) {
                result += (try? PlaylistFile.read(url)) ?? []
            } else if audioExtensions.contains(url.pathExtension.lowercased()) {
                result.append(Track(url: url))
            }
        }
        return result
    }
}
