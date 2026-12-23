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
        try text.write(to: url, atomically: true, encoding: .utf8)
    }

    public static func serialize(_ tracks: [Track], format: PlaylistFormat) -> String {
        switch format {
        case .m3u:
            var lines = ["#EXTM3U"]
            for t in tracks {
                // 앨범(폴더) 묶음. 곡마다 적어서 앨범 없는 곡과 섞여도 헷갈리지 않게 함
                if let g = t.group { lines.append("#EXTGRP:\(g)") }
                lines.append("#EXTINF:\(Int((t.duration ?? -1).rounded())),\(t.displayTitle)")
                lines.append(t.url.isFileURL ? t.url.path : t.url.absoluteString)
            }
            return lines.joined(separator: "\n") + "\n"
        case .pls:
            var lines = ["[playlist]"]
            for (i, t) in tracks.enumerated() {
                let n = i + 1
                lines.append("File\(n)=\(t.url.isFileURL ? t.url.path : t.url.absoluteString)")
                lines.append("Title\(n)=\(t.displayTitle)")
                lines.append("Length\(n)=\(Int((t.duration ?? -1).rounded()))")
            }
            lines.append("NumberOfEntries=\(tracks.count)")
            lines.append("Version=2")
            return lines.joined(separator: "\n") + "\n"
        }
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
            if line.hasPrefix("#") { continue }
            if let url = resolve(line, base: base) {
                let title = YouTube.isYouTubeURL(url) ? pendingTitle.map(withoutRepeatedArtist) : pendingTitle
                result.append(Track(url: url, title: title, duration: pendingDuration, group: pendingGroup))
            }
            pendingTitle = nil
            pendingDuration = nil
            pendingGroup = nil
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
        for raw in text.components(separatedBy: .newlines) {
            guard let eq = raw.firstIndex(of: "=") else { continue }
            let key = raw[..<eq].trimmingCharacters(in: .whitespaces).lowercased()
            let value = String(raw[raw.index(after: eq)...]).trimmingCharacters(in: .whitespaces)
            for (prefix, apply) in [
                ("file", { (n: Int) in files[n] = value }),
                ("title", { (n: Int) in titles[n] = value }),
                ("length", { (n: Int) in lengths[n] = Double(value) }),
            ] as [(String, (Int) -> Void)] where key.hasPrefix(prefix) {
                if let n = Int(key.dropFirst(prefix.count)) { apply(n) }
            }
        }
        return files.keys.sorted().compactMap { n in
            guard let url = resolve(files[n]!, base: base) else { return nil }
            let len = lengths[n].flatMap { $0 > 0 ? $0 : nil }
            return Track(url: url, title: titles[n], duration: len)
        }
    }
}
