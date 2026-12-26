import Foundation

public enum PlaylistFormat {
    case m3u
    case pls

    public init(url: URL) {
        self = url.pathExtension.lowercased() == "pls" ? .pls : .m3u
    }
}

/// m3u·m3u8·pls 읽기와 쓰기. 인터넷 라디오 목록(.pls)도 같은 방식으로 읽음
public enum PlaylistFile {
    public static let extensions: Set<String> = ["m3u", "m3u8", "pls"]

    public static func read(_ url: URL) throws -> [Track] {
        let text = TextDecoding.decodeFile(try Data(contentsOf: url))
        return parse(text, base: url.deletingLastPathComponent(), format: PlaylistFormat(url: url))
    }

    public static func parse(_ text: String, base: URL, format: PlaylistFormat) -> [Track] {
        switch format {
        case .m3u: return parseM3U(text, base: base)
        case .pls: return parsePLS(text, base: base)
        }
    }

    public static func write(_ tracks: [Track], to url: URL) throws {
        let text = serialize(tracks, format: PlaylistFormat(url: url))
        try SafeFile.write(Data(text.utf8), to: url)
    }

    public static func serialize(_ tracks: [Track], format: PlaylistFormat) -> String {
        switch format {
        case .m3u:
            var lines = ["#EXTM3U"]
            for t in tracks {
                // 앨범(폴더) 묶음. 곡마다 적어서 앨범 없는 곡과 섞여도 헷갈리지 않게 함
                if let g = t.group { lines.append("#EXTGRP:\(oneLine(g))") }
                lines.append("#EXTINF:\(Int((t.duration ?? -1).rounded())),\(oneLine(t.displayTitle))")
                // 제목 줄에는 "가수 - 제목"이 한 덩어리로 들어가므로 다시 읽을 때 나눌 수 있게 가수를 따로 적음
                if let a = t.artist, !a.isEmpty { lines.append("#EXTART:\(oneLine(a))") }
                if t.isChapter {
                    // 챕터 구간. VLC가 쓰는 표기이고 모르는 프로그램은 #으로 시작하는 줄을 건너뜀
                    lines.append("#EXTVLCOPT:start-time=\(seconds(t.start))")
                    if let end = t.end { lines.append("#EXTVLCOPT:stop-time=\(seconds(end))") }
                }
                lines.append(t.url.isFileURL ? t.url.path : t.url.absoluteString)
            }
            return lines.joined(separator: "\n") + "\n"
        case .pls:
            var lines = ["[playlist]"]
            for (i, t) in tracks.enumerated() {
                let n = i + 1
                lines.append("File\(n)=\(t.url.isFileURL ? t.url.path : t.url.absoluteString)")
                lines.append("Title\(n)=\(oneLine(t.displayTitle))")
                lines.append("Length\(n)=\(Int((t.duration ?? -1).rounded()))")
                if t.isChapter {
                    lines.append("Start\(n)=\(seconds(t.start))")
                    if let end = t.end { lines.append("End\(n)=\(seconds(end))") }
                }
            }
            lines.append("NumberOfEntries=\(tracks.count)")
            lines.append("Version=2")
            return lines.joined(separator: "\n") + "\n"
        }
    }

    /// 제목에 줄바꿈이 있으면 다시 읽을 때 뒷부분이 다른 곡으로 읽힘
    private static func oneLine(_ s: String) -> String {
        s.components(separatedBy: .newlines).joined(separator: " ")
    }

    private static func seconds(_ s: Double) -> String { String(format: "%.3f", s) }

    /// 읽은 곡에 챕터 구간을 붙임. 구간은 유튜브 곡에만 씀
    private static func withChapter(_ track: Track, start: Double?, end: Double?) -> Track {
        guard track.source == .youtube, start != nil || end != nil else { return track }
        var t = track
        t.start = max(0, start ?? 0)
        if let end, end > t.start {
            t.end = end
            t.duration = end - t.start
        }
        t.album = t.group
        return t
    }

    /// 항목 문자열을 주소로 바꿈. 절대 경로, file://, http(s)://, 상대 경로를 모두 받음
    public static func resolve(_ entry: String, base: URL) -> URL? {
        let e = entry.trimmingCharacters(in: .whitespaces)
        guard !e.isEmpty else { return nil }
        if let u = URL(string: e), let scheme = u.scheme?.lowercased(), ["http", "https", "file"].contains(scheme) {
            return u
        }
        let path = e.replacingOccurrences(of: "\\", with: "/")
        if path.hasPrefix("/") { return URL(fileURLWithPath: path) }
        return base.appendingPathComponent(path).standardizedFileURL
    }

    private static func parseM3U(_ text: String, base: URL) -> [Track] {
        var result: [Track] = []
        var pendingTitle: String?
        var pendingDuration: Double?
        var pendingGroup: String?
        var pendingArtist: String?
        var pendingStart: Double?
        var pendingEnd: Double?
        for raw in text.components(separatedBy: .newlines) {
            let line = raw.trimmingCharacters(in: .whitespaces)
            if line.isEmpty { continue }
            if line.hasPrefix("#EXTINF:") {
                let info = line.dropFirst("#EXTINF:".count)
                if let comma = info.firstIndex(of: ",") {
                    let d = Double(info[..<comma].trimmingCharacters(in: .whitespaces)) ?? -1
                    pendingDuration = d > 0 ? d : nil
                    pendingTitle = String(info[info.index(after: comma)...])
                }
                continue
            }
            if line.hasPrefix("#EXTGRP:") {
                let g = line.dropFirst("#EXTGRP:".count).trimmingCharacters(in: .whitespaces)
                pendingGroup = g.isEmpty ? nil : g
                continue
            }
            if line.hasPrefix("#EXTART:") {
                pendingArtist = line.dropFirst("#EXTART:".count).trimmingCharacters(in: .whitespaces)
                continue
            }
            if line.hasPrefix("#EXTVLCOPT:start-time=") {
                pendingStart = Double(line.dropFirst("#EXTVLCOPT:start-time=".count))
                continue
            }
            if line.hasPrefix("#EXTVLCOPT:stop-time=") {
                pendingEnd = Double(line.dropFirst("#EXTVLCOPT:stop-time=".count))
                continue
            }
            if line.hasPrefix("#") { continue }
            if let url = resolve(line, base: base) {
                var title = YouTube.isYouTubeURL(url) ? pendingTitle.map(withoutRepeatedArtist) : pendingTitle
                // 제목은 "가수 - 곡명" 한 줄로 저장되므로 가수를 떼어 냄
                if let a = pendingArtist, !a.isEmpty, let t = title, t.hasPrefix("\(a) - ") { title = String(t.dropFirst(a.count + 3)) }
                result.append(withChapter(Track(url: url, title: title, artist: pendingArtist, duration: pendingDuration, group: pendingGroup),
                                          start: pendingStart, end: pendingEnd))
            }
            pendingTitle = nil
            pendingDuration = nil
            pendingGroup = nil
            pendingArtist = nil
            pendingStart = nil
            pendingEnd = nil
        }
        return result
    }

    /// 0.4.2까지 다시 켤 때마다 "가수 - 가수 - 제목"으로 늘어나 저장된 제목을 되돌림
    private static func withoutRepeatedArtist(_ title: String) -> String {
        var t = title
        while let dash = t.range(of: " - "), t[dash.upperBound...].hasPrefix(t[..<dash.upperBound]) {
            t = String(t[dash.upperBound...])
        }
        return t
    }

    private static func parsePLS(_ text: String, base: URL) -> [Track] {
        var files: [Int: String] = [:]
        var titles: [Int: String] = [:]
        var lengths: [Int: Double] = [:]
        var starts: [Int: Double] = [:]
        var ends: [Int: Double] = [:]
        for raw in text.components(separatedBy: .newlines) {
            guard let eq = raw.firstIndex(of: "=") else { continue }
            let key = raw[..<eq].trimmingCharacters(in: .whitespaces).lowercased()
            let value = String(raw[raw.index(after: eq)...]).trimmingCharacters(in: .whitespaces)
            for (prefix, apply) in [
                ("file", { (n: Int) in files[n] = value }),
                ("title", { (n: Int) in titles[n] = value }),
                ("length", { (n: Int) in lengths[n] = Double(value) }),
                ("start", { (n: Int) in starts[n] = Double(value) }),
                ("end", { (n: Int) in ends[n] = Double(value) }),
            ] as [(String, (Int) -> Void)] where key.hasPrefix(prefix) {
                if let n = Int(key.dropFirst(prefix.count)) { apply(n) }
            }
        }
        return files.keys.sorted().compactMap { n in
            guard let url = resolve(files[n]!, base: base) else { return nil }
            let len = lengths[n].flatMap { $0 > 0 ? $0 : nil }
            return withChapter(Track(url: url, title: titles[n], duration: len), start: starts[n], end: ends[n])
        }
    }
}
