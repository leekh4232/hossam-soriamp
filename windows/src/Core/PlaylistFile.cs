using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SoriAmp.Core
{
    // 재생목록 파일 형식. FromPath를 두려고 enum 대신 두 값만 있는 클래스로 만듦
    public sealed class PlaylistFormat
    {
        public static readonly PlaylistFormat M3u = new PlaylistFormat("m3u");
        public static readonly PlaylistFormat Pls = new PlaylistFormat("pls");

        public string Name { get; }

        PlaylistFormat(string name) { Name = name; }

        public static PlaylistFormat FromPath(string path)
        {
            var name = Util.LastPathComponent(path ?? "");
            int dot = Util.ExtensionDot(name);
            return dot >= 0 && name.Substring(dot + 1).ToLowerInvariant() == "pls" ? Pls : M3u;
        }

        public override string ToString() => Name;
    }

    // m3u·m3u8·pls 읽기와 쓰기. 인터넷 라디오 목록(.pls)도 같은 방식으로 읽음
    public static class PlaylistFile
    {
        public static readonly HashSet<string> Extensions = new HashSet<string> { "m3u", "m3u8", "pls" };

        public static List<Track> Read(string path)
        {
            var text = TextDecoding.DecodeFile(File.ReadAllBytes(path));
            return Parse(text, Path.GetDirectoryName(Path.GetFullPath(path)), PlaylistFormat.FromPath(path));
        }

        public static List<Track> Parse(string text, string baseDir, PlaylistFormat format) =>
            format == PlaylistFormat.Pls ? ParsePLS(text, baseDir) : ParseM3U(text, baseDir);

        // UTF-8(BOM 없음), 줄 끝은 \n. Mac 판과 같은 파일이 나옴
        public static void Write(IEnumerable<Track> tracks, string path)
        {
            var text = Serialize(tracks, PlaylistFormat.FromPath(path));
            Util.WriteAtomic(path, new UTF8Encoding(false).GetBytes(text));
        }

        public static string Serialize(IEnumerable<Track> tracks, PlaylistFormat format)
        {
            var inv = CultureInfo.InvariantCulture;
            var lines = new List<string>();
            if (format == PlaylistFormat.Pls)
            {
                lines.Add("[playlist]");
                int n = 0;
                foreach (var t in tracks)
                {
                    n++;
                    lines.Add("File" + n + "=" + t.Location);
                    lines.Add("Title" + n + "=" + Util.OneLine(t.DisplayTitle));
                    lines.Add("Length" + n + "=" + ((long)Util.Round(t.Duration ?? -1)).ToString(inv));
                    if (t.IsChapter)
                    {
                        lines.Add("Start" + n + "=" + t.Start.ToString("0.000", inv));
                        if (t.End is double end) lines.Add("End" + n + "=" + end.ToString("0.000", inv));
                    }
                }
                lines.Add("NumberOfEntries=" + n);
                lines.Add("Version=2");
            }
            else
            {
                lines.Add("#EXTM3U");
                foreach (var t in tracks)
                {
                    // 앨범(폴더) 묶음. 곡마다 적어서 앨범 없는 곡과 섞여도 헷갈리지 않게 함
                    if (t.Group != null) lines.Add("#EXTGRP:" + Util.OneLine(t.Group));
                    lines.Add("#EXTINF:" + ((long)Util.Round(t.Duration ?? -1)).ToString(inv) + "," + Util.OneLine(t.DisplayTitle));
                    // 제목 줄에는 "가수 - 제목"이 한 덩어리로 들어가므로 다시 읽을 때 나눌 수 있게 가수를 따로 적음
                    if (!string.IsNullOrEmpty(t.Artist)) lines.Add("#EXTART:" + Util.OneLine(t.Artist));
                    if (t.IsChapter)
                    {
                        // 챕터 구간. VLC가 쓰는 표기이고 모르는 프로그램은 #으로 시작하는 줄을 건너뜀
                        lines.Add(StartTag + t.Start.ToString("0.000", inv));
                        if (t.End is double end) lines.Add(StopTag + end.ToString("0.000", inv));
                    }
                    lines.Add(t.Location);
                }
            }
            return string.Join("\n", lines) + "\n";
        }

        const string StartTag = "#EXTVLCOPT:start-time=";
        const string StopTag = "#EXTVLCOPT:stop-time=";

        // 읽은 곡에 챕터 구간을 붙임. 구간은 유튜브 곡에만 씀
        static Track WithChapter(Track t, double? start, double? end)
        {
            if (t.Source != TrackSource.YouTube || start == null && end == null) return t;
            t.Start = Math.Max(0, start ?? 0);
            if (end > t.Start)
            {
                t.End = end;
                t.Duration = end - t.Start;
            }
            t.Album = t.Group;
            return t;
        }

        static readonly Regex DrivePath = new Regex(@"^[A-Za-z]:[\\/]");

        // 항목 문자열을 위치(파일 경로나 인터넷 주소)로 바꿈
        // 인터넷 주소, file://, Windows 절대 경로(C:\, UNC), Mac 재생목록의 /로 시작하는 경로, 상대 경로를 모두 받음
        public static string Resolve(string entry, string baseDir)
        {
            var e = Util.TrimWs(entry);
            if (e.Length == 0) return null;
            if (e.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || e.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return e;
            if (e.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                try { return new Uri(e).LocalPath; }
                catch (UriFormatException) { return null; }
            }
            if (DrivePath.IsMatch(e) || e.StartsWith(@"\\", StringComparison.Ordinal) || e.StartsWith("//", StringComparison.Ordinal))
                return Normalize(e);
            // Mac에서 만든 목록의 절대 경로는 그대로 둠(이 PC에는 없는 경로)
            if (e.StartsWith("/", StringComparison.Ordinal)) return e;
            // \로 시작하면 재생목록이 있는 드라이브의 맨 위에서부터 찾음
            if (e.StartsWith(@"\", StringComparison.Ordinal))
            {
                var root = string.IsNullOrEmpty(baseDir) ? "" : Path.GetPathRoot(baseDir) ?? "";
                return Normalize(root.TrimEnd('\\', '/') + e);
            }
            var rel = e.Replace('/', '\\');
            try { return Normalize(Path.Combine(baseDir ?? "", rel)); }
            catch (ArgumentException) { return (baseDir ?? "").TrimEnd('\\') + "\\" + rel; }
        }

        // ..과 /를 정리함. 경로에 쓸 수 없는 글자가 있으면 그대로 돌려줌
        static string Normalize(string path)
        {
            try { return Path.GetFullPath(path); }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return path.Replace('/', '\\');
            }
        }

        static List<Track> ParseM3U(string text, string baseDir)
        {
            var result = new List<Track>();
            string pendingTitle = null;
            double? pendingDuration = null;
            string pendingGroup = null;
            string pendingArtist = null;
            double? pendingStart = null;
            double? pendingEnd = null;
            foreach (var raw in Util.SplitLines(text))
            {
                var line = Util.TrimWs(raw);
                if (line.Length == 0) continue;
                if (line.StartsWith("#EXTINF:", StringComparison.Ordinal))
                {
                    var info = line.Substring("#EXTINF:".Length);
                    int comma = info.IndexOf(',');
                    if (comma >= 0)
                    {
                        var d = Util.ParseDouble(Util.TrimWs(info.Substring(0, comma))) ?? -1;
                        pendingDuration = d > 0 ? d : (double?)null;
                        pendingTitle = info.Substring(comma + 1);
                    }
                    continue;
                }
                if (line.StartsWith("#EXTGRP:", StringComparison.Ordinal))
                {
                    var g = Util.TrimWs(line.Substring("#EXTGRP:".Length));
                    pendingGroup = g.Length == 0 ? null : g;
                    continue;
                }
                if (line.StartsWith("#EXTART:", StringComparison.Ordinal)) pendingArtist = Util.TrimWs(line.Substring("#EXTART:".Length));
                else if (line.StartsWith(StartTag, StringComparison.Ordinal)) pendingStart = Util.ParseDouble(line.Substring(StartTag.Length));
                else if (line.StartsWith(StopTag, StringComparison.Ordinal)) pendingEnd = Util.ParseDouble(line.Substring(StopTag.Length));
                if (line.StartsWith("#", StringComparison.Ordinal)) continue;
                var loc = Resolve(line, baseDir);
                if (YouTube.IsYouTubeURL(loc)) pendingTitle = WithoutRepeatedArtist(pendingTitle);
                // 제목은 "가수 - 곡명" 한 줄로 저장되므로 가수를 떼어 냄
                if (!string.IsNullOrEmpty(pendingArtist) && pendingTitle != null && pendingTitle.StartsWith(pendingArtist + " - ", StringComparison.Ordinal))
                    pendingTitle = pendingTitle.Substring(pendingArtist.Length + 3);
                if (loc != null)
                    result.Add(WithChapter(new Track(loc, title: pendingTitle, artist: pendingArtist, duration: pendingDuration, group: pendingGroup),
                        pendingStart, pendingEnd));
                pendingTitle = null;
                pendingDuration = null;
                pendingGroup = null;
                pendingArtist = null;
                pendingStart = null;
                pendingEnd = null;
            }
            return result;
        }

        // 0.4.2까지 다시 켤 때마다 "가수 - 가수 - 제목"으로 늘어나 저장된 제목을 되돌림
        static string WithoutRepeatedArtist(string title)
        {
            while (title != null)
            {
                int end = title.IndexOf(" - ", StringComparison.Ordinal) + 3;
                if (end < 3 || string.CompareOrdinal(title, end, title, 0, end) != 0) break;
                title = title.Substring(end);
            }
            return title;
        }

        static List<Track> ParsePLS(string text, string baseDir)
        {
            var files = new Dictionary<int, string>();
            var titles = new Dictionary<int, string>();
            var lengths = new Dictionary<int, double>();
            var starts = new Dictionary<int, double?>();
            var ends = new Dictionary<int, double?>();
            foreach (var raw in Util.SplitLines(text))
            {
                int eq = raw.IndexOf('=');
                if (eq < 0) continue;
                var key = Util.TrimWs(raw.Substring(0, eq)).ToLowerInvariant();
                var value = Util.TrimWs(raw.Substring(eq + 1));
                int? Number(string prefix) => key.StartsWith(prefix, StringComparison.Ordinal) ? Util.ParseInt(key.Substring(prefix.Length)) : null;
                if (Number("file") is int f) files[f] = value;
                if (Number("title") is int t) titles[t] = value;
                if (Number("start") is int s) starts[s] = Util.ParseDouble(value);
                if (Number("end") is int e) ends[e] = Util.ParseDouble(value);
                if (Number("length") is int l)
                {
                    // 숫자가 아니면 Swift처럼 그 번호의 길이를 지움
                    if (Util.ParseDouble(value) is double v) lengths[l] = v; else lengths.Remove(l);
                }
            }
            var result = new List<Track>();
            foreach (var n in files.Keys.OrderBy(k => k))
            {
                var loc = Resolve(files[n], baseDir);
                if (loc == null) continue;
                double? len = lengths.TryGetValue(n, out var v) && v > 0 ? v : (double?)null;
                starts.TryGetValue(n, out double? start);
                ends.TryGetValue(n, out double? end);
                result.Add(WithChapter(new Track(loc, title: titles.TryGetValue(n, out var tt) ? tt : null, duration: len), start, end));
            }
            return result;
        }
    }
}
