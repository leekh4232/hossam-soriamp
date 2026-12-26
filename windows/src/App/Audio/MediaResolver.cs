using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using SoriAmp.Core;

namespace SoriAmp.Audio
{
    /// 재생 전에 필요한 정보(실제 오디오 주소, 샘플레이트, 길이)를 구함. 모두 백그라운드에서 부름
    static class MediaResolver
    {
        public sealed class StreamInfo
        {
            public string Url;
            public int SampleRate;
            public int Channels;
            public int BitrateKbps;
            public double? Duration;
            public string Title;
            public string Artist;
            public string Thumbnail;
            /// 유튜브가 이 시각 전에는 주소를 열어 주지 않음(403)
            public DateTime? AvailableAt;
            /// 유튜브 영상의 제목·채널·챕터. 챕터를 곡으로 나눌 때 씀
            public MediaInfo Media;
        }

        public static AppException MissingTool(string tool) =>
            new AppException(tool == "ffmpeg"
                ? "ffmpeg가 필요함. 명령 프롬프트에서 winget install Gyan.FFmpeg 실행"
                : tool + "가 필요함. 환경설정 > 업데이트에서 설치");

        /// 유튜브 오디오 주소는 몇 시간 뒤 만료되므로 Until까지만 기억함
        static readonly Dictionary<string, (StreamInfo Info, DateTime Until)> youtubeCache = new Dictionary<string, (StreamInfo, DateTime)>();
        /// 지금 확인하고 있는 주소
        static readonly HashSet<string> resolving = new HashSet<string>();
        static readonly object cacheLock = new object();

        /// 기억해 둔 주소. 곧 만료되면 null
        public static StreamInfo CachedYouTube(string page)
        {
            lock (cacheLock) return youtubeCache.TryGetValue(page, out var c) && DateTime.UtcNow < c.Until ? c.Info : null;
        }

        /// 주소에 적힌 만료 시각의 10분 전. 적혀 있지 않으면 1시간 뒤
        static DateTime RememberUntil(string url)
        {
            var expire = Regex.Match(url, @"[?&]expire=(\d{1,11})(&|$)");
            return expire.Success ? UnixTime(long.Parse(expire.Groups[1].Value) - 600) : DateTime.UtcNow.AddHours(1);
        }

        static DateTime UnixTime(double seconds) => new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds);

        /// 열리지 않은 주소를 버려 다음에 새로 얻게 함
        public static void ForgetYouTube(string page)
        {
            lock (cacheLock) youtubeCache.Remove(page);
        }

        static Dictionary<string, object> ParseJson(byte[] data)
        {
            try { return Settings.Json().DeserializeObject(Encoding.UTF8.GetString(data)) as Dictionary<string, object>; }
            catch { return null; }
        }

        static string Str(Dictionary<string, object> d, string k) => d != null && d.TryGetValue(k, out object v) ? v as string : null;

        static double? Num(Dictionary<string, object> d, string k)
        {
            if (d == null || !d.TryGetValue(k, out object v) || v == null) return null;
            if (v is string s) return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double r) ? r : (double?)null;
            return Settings.ToDouble(v, double.NaN) is double x && !double.IsNaN(x) ? x : (double?)null;
        }

        static string FirstError(string stderr, string fallback) =>
            stderr.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Contains("ERROR")) ?? fallback;

        /// 바로 재생할 유튜브 오디오 스트림. 유튜브가 열어 주는 시각까지 기다림
        public static StreamInfo YouTubeStream(string page, PlayTiming timing = null)
        {
            var info = LookUpYouTube(page);
            if (timing != null) timing.LookedUp = DateTime.UtcNow;
            // 대개 몇 초 뒤라서 그때까지 기다림
            if (info.AvailableAt is DateTime at)
            {
                double wait = (at - DateTime.UtcNow).TotalSeconds;
                if (wait > 0 && wait < 60) Thread.Sleep((int)(wait * 1000) + 1);
            }
            if (timing != null) timing.Waited = DateTime.UtcNow;
            return info;
        }

        /// 유튜브 영상의 최고 음질 오디오 스트림. 기억해 둔 것이 있으면 그것을 돌려줌
        public static StreamInfo LookUpYouTube(string page)
        {
            lock (cacheLock)
            {
                // 같은 주소를 이미 확인하고 있으면(미리 얻는 중에 그 곡으로 넘어감) yt-dlp를 또 띄우지 않고 기다림
                while (resolving.Contains(page)) Monitor.Wait(cacheLock);
                if (CachedYouTube(page) is StreamInfo cached) return cached;
                resolving.Add(page);
            }
            try
            {
                return FetchYouTube(page);
            }
            finally
            {
                lock (cacheLock)
                {
                    resolving.Remove(page);
                    Monitor.PulseAll(cacheLock);
                }
            }
        }

        static StreamInfo FetchYouTube(string page)
        {
            string ytdlp = Tools.Find("yt-dlp") ?? throw MissingTool("yt-dlp");
            // bestaudio: 영상 없이 가장 좋은 오디오(대개 Opus 약 160kbps, 48kHz)
            var r = Tools.Run(ytdlp, new[] { "-J", "--no-playlist", "--no-warnings", "-f", "bestaudio/best", page }, 60000);
            var json = r.Status == 0 ? ParseJson(r.Stdout) : null;
            string url = Str(json, "url");
            if (url == null) throw new AppException(FirstError(r.Stderr, "유튜브 주소를 열 수 없음"));
            var info = new StreamInfo
            {
                Url = url,
                SampleRate = Num(json, "asr") is double asr && asr > 0 ? (int)asr : 48000,
                Channels = (int)(Num(json, "audio_channels") ?? 2),
                BitrateKbps = (int)(Num(json, "abr") ?? 0),
                Duration = Num(json, "duration"),
                Title = Str(json, "track") ?? Str(json, "title"),
                Artist = Str(json, "artist") ?? Str(json, "uploader") ?? Str(json, "channel"),
                Thumbnail = JpegThumbnail(json),
                AvailableAt = Num(json, "available_at") is double at ? UnixTime(at + 0.5) : (DateTime?)null,
            };
            info.Media = new MediaInfo
            {
                Title = Str(json, "title") ?? "",
                Uploader = Str(json, "uploader") ?? Str(json, "channel") ?? "",
                Duration = info.Duration ?? 0,
            };
            if (json.TryGetValue("chapters", out object found) && found is IEnumerable chapters)
                info.Media.Chapters = chapters.OfType<Dictionary<string, object>>().Where(c => Num(c, "start_time") != null)
                    .Select(c => new Chapter(Num(c, "start_time").Value, Num(c, "end_time"), Str(c, "title") ?? "")).ToList();
            lock (cacheLock) youtubeCache[page] = (info, RememberUntil(url));
            return info;
        }

        /// Windows 기본 그림 해독기는 webp를 못 읽으므로 jpg 썸네일을 고름(가장 큰 것)
        static string JpegThumbnail(Dictionary<string, object> json)
        {
            if (json != null && json.TryGetValue("thumbnails", out object t) && t is IEnumerable list)
            {
                var best = list.OfType<Dictionary<string, object>>()
                    .Where(d => Str(d, "url") is string u && (u.Contains(".jpg") || u.Contains(".png")))
                    .OrderByDescending(d => (Num(d, "width") ?? 0) * (Num(d, "height") ?? 0))
                    .ThenByDescending(d => Num(d, "preference") ?? -1000)
                    .FirstOrDefault();
                if (best != null) return Str(best, "url");
            }
            string one = Str(json, "thumbnail");
            return one != null && !one.Contains(".webp") ? one : null;
        }

        /// 유튜브 재생목록이나 영상 주소를 재생목록 항목으로 바꿈. 영상 하나를 열 때 챕터가 있으면 챕터마다 한 곡
        /// Start는 처음 재생할 위치(재생목록 안의 영상 주소면 그 영상), Note는 빠진 영상 안내(없으면 빈 글)
        public static (List<Track> Tracks, int Start, string Note) YouTubeEntries(string page)
        {
            string ytdlp = Tools.Find("yt-dlp") ?? throw MissingTool("yt-dlp");
            if (YouTube.IsPlaylistURL(page))
            {
                var r = Tools.Run(ytdlp, new[] { "--flat-playlist", "-J", "--no-warnings" }
                    .Concat(DownloadText.MixLimitArgs(page)).Append(DownloadText.OnlyList(page)).ToArray(), 120000);
                var (_, entries, unavailable) = YouTube.ParseFlatPlaylist(Encoding.UTF8.GetString(r.Stdout));
                string note = DownloadText.MixNote(page, entries.Count + unavailable) + YouTube.UnavailableNote(unavailable);
                string first = DownloadText.OnlyVideo(page);
                int start = entries.FindIndex(t => t.Location == first);
                // 믹스에 주소의 영상이 빠져 있으면 맨 앞에 넣음
                var (video, list) = DownloadText.VideoAndList(page);
                if (start < 0 && video != null && DownloadText.IsMix(list))
                    entries = entries.Take(DownloadText.MixLimit - 1).Prepend(new Track(first)).ToList();
                if (r.Status != 0 || entries.Count == 0) throw new AppException("재생목록을 읽을 수 없음");
                return (entries, Math.Max(0, start), note);
            }
            var info = LookUpYouTube(page);
            bool personal = DownloadText.VideoAndList(page).List != null;
            string rest = personal ? " · 개인 목록 제외" : "";
            var split = YouTube.ChapterTracks(page, info.Media);
            if (split.Count > 0) return (split, 0, " · 챕터로 나눔" + rest);
            return (new List<Track> { new Track(page, info.Title, info.Artist, null, info.Duration) }, 0, rest);
        }

        /// Windows가 직접 못 여는 로컬 파일(ogg, opus 등)의 형식
        public static StreamInfo LocalFile(string path)
        {
            string ffprobe = Tools.Find("ffprobe") ?? throw MissingTool("ffmpeg");
            var r = Tools.Run(ffprobe, new[] { "-v", "error", "-select_streams", "a:0",
                "-show_entries", "stream=sample_rate,channels:format=duration,bit_rate", "-of", "json", path }, 20000);
            var json = r.Status == 0 ? ParseJson(r.Stdout) : null;
            var stream = FirstStream(json);
            // 빈 파일이나 깨진 파일은 샘플레이트가 0으로 나옴
            if (!(Num(stream, "sample_rate") is double rate) || rate <= 0) throw new AppException("열 수 없는 파일: " + Path.GetFileName(path));
            var format = json.TryGetValue("format", out object f) ? f as Dictionary<string, object> : null;
            return new StreamInfo
            {
                Url = path,
                SampleRate = (int)rate,
                Channels = (int)(Num(stream, "channels") ?? 2),
                BitrateKbps = (int)((Num(format, "bit_rate") ?? 0) / 1000),
                Duration = Num(format, "duration"),
            };
        }

        static Dictionary<string, object> FirstStream(Dictionary<string, object> json)
        {
            if (json != null && json.TryGetValue("streams", out object s) && s is IEnumerable list)
                return list.OfType<Dictionary<string, object>>().FirstOrDefault();
            return null;
        }

        /// 인터넷 라디오: 주소가 .pls/.m3u면 안의 첫 방송 주소로 바꾸고 ffprobe로 형식을 확인
        public static StreamInfo Radio(string address)
        {
            string url = address;
            string ext = ExtensionOf(url);
            if (PlaylistFile.Extensions.Contains(ext))
            {
                byte[] data = Net.Download(url, 20);
                string text = TextDecoding.DecodeFile(data), baseDir = url.Substring(0, url.LastIndexOf('/') + 1);
                // 방송 주소 목록이 아니라 HLS 방송 자체이면 그대로 ffmpeg에 맡김(안의 조각을 열면 몇 초 뒤 끝남)
                if (!text.Contains("#EXT-X-"))
                    url = PlaylistFile.Parse(text, baseDir, PlaylistFormat.FromPath(url))
                        .FirstOrDefault()?.Location ?? throw new AppException("방송 목록이 비어 있음");
            }
            string ffprobe = Tools.Find("ffprobe") ?? throw MissingTool("ffmpeg");
            var r = Tools.Run(ffprobe, new[] { "-v", "error", "-select_streams", "a:0",
                "-show_entries", "stream=sample_rate,channels,bit_rate:format_tags=icy-name,icy-br", "-of", "json", url }, 20000);
            var json = r.Status == 0 ? ParseJson(r.Stdout) : null;
            var stream = FirstStream(json);
            if (!(Num(stream, "sample_rate") is double rate) || rate <= 0) throw new AppException("방송에 연결할 수 없음");
            Dictionary<string, object> tags = null;
            if (json.TryGetValue("format", out object f) && f is Dictionary<string, object> fd && fd.TryGetValue("tags", out object t))
                tags = t as Dictionary<string, object>;
            int br = Num(stream, "bit_rate") is double b ? (int)(b / 1000) : (int)(Num(tags, "icy-br") ?? 0);
            return new StreamInfo
            {
                Url = url,
                SampleRate = (int)rate,
                Channels = (int)(Num(stream, "channels") ?? 2),
                BitrateKbps = br,
                Title = Str(tags, "icy-name"),
            };
        }

        static string ExtensionOf(string url)
        {
            string path = Uri.TryCreate(url, UriKind.Absolute, out Uri u) ? u.AbsolutePath : url;
            int slash = path.LastIndexOf('/'), dot = path.LastIndexOf('.');
            return dot > slash ? path.Substring(dot + 1).ToLowerInvariant() : "";
        }
    }

    /// 로컬 파일의 제목·가수·길이
    static class MetadataLoader
    {
        public static readonly HashSet<string> AudioExtensions = new HashSet<string>
        {
            "mp3", "m4a", "aac", "alac", "flac", "wav", "wave", "aif", "aiff", "aifc", "caf", "mp2", "ogg", "opus", "wma", "ape", "wv",
        };

        /// Windows(Media Foundation)가 직접 못 여는 형식은 ffmpeg로 풀어 재생함
        public static readonly HashSet<string> FfmpegOnly = new HashSet<string> { "ogg", "opus", "ape", "wv", "caf" };

        /// 백그라운드(MTA) 스레드에서 부름
        public static Track Load(Track track)
        {
            if (!track.IsFile) return track;
            var t = track.Clone();
            string ext = t.Extension;
            if (ext == "mp3")
            {
                var tag = ID3.Read(t.Location);
                if (tag != null)
                {
                    if (tag.Title.Length > 0) t.Title = tag.Title;
                    if (tag.Artist.Length > 0) t.Artist = tag.Artist;
                    if (tag.Album.Length > 0) t.Album = tag.Album;
                }
            }
            else
            {
                var tags = TagReader.Read(t.Location);
                if (tags == null || tags.Text.Count == 0) tags = FfprobeTags(t.Location);
                if (tags.Get("title") is string ti && ti.Length > 0) t.Title = ti;
                if (tags.Get("artist") is string ar && ar.Length > 0) t.Artist = ar;
                if (tags.Get("album") is string al && al.Length > 0) t.Album = al;
            }
            if (!FfmpegOnly.Contains(ext))
            {
                try
                {
                    using (var d = DecoderFactory.Open(t.Location))
                        if (d.LengthFrames > 0) t.Duration = (double)d.LengthFrames / d.SampleRate;
                }
                catch { }
            }
            if (t.Duration == null && Tools.Find("ffprobe") is string ffprobe)
            {
                var r = Tools.Run(ffprobe, new[] { "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", t.Location }, 10000);
                if (double.TryParse(Encoding.UTF8.GetString(r.Stdout).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                    t.Duration = d;
            }
            return t;
        }

        /// TagReader가 읽지 못하는 형식(wma·ape·wav 등)의 태그. 형식에 따라 파일 전체나 소리 스트림에 붙어 있음
        static FileTags FfprobeTags(string path)
        {
            var tags = new FileTags();
            if (!(Tools.Find("ffprobe") is string ffprobe)) return tags;
            var r = Tools.Run(ffprobe, new[] { "-v", "error", "-show_entries", "format_tags:stream_tags", "-of", "json", path }, 10000);
            Dictionary<string, object> Dict(object o) => o as Dictionary<string, object> ?? new Dictionary<string, object>();
            object Get(Dictionary<string, object> d, string key) => d.TryGetValue(key, out object v) ? v : null;
            Dictionary<string, object> json;
            try { json = Dict(Settings.Json().DeserializeObject(Encoding.UTF8.GetString(r.Stdout))); }
            catch (ArgumentException) { return tags; }
            foreach (var place in new[] { Get(json, "format") }.Concat(Get(json, "streams") as object[] ?? new object[0]))
                foreach (var kv in Dict(Get(Dict(place), "tags")))
                    if (kv.Value is string v && v.Length > 0 && !tags.Text.ContainsKey(kv.Key.ToLowerInvariant())) tags.Text[kv.Key.ToLowerInvariant()] = v;
            return tags;
        }

        /// 폴더는 안쪽까지 훑어 오디오 파일만 이름순으로 모음
        public static List<Track> Expand(IEnumerable<string> items)
        {
            var result = new List<Track>();
            foreach (string item in items)
            {
                if (item.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || item.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(new Track(item));
                    continue;
                }
                if (Directory.Exists(item))
                {
                    var files = Util.FilesUnder(item)
                        .Where(f => !f.Name.StartsWith(".") && (f.Attributes & FileAttributes.Hidden) == 0 && AudioExtensions.Contains(Ext(f.Name)))
                        .Select(f => f.FullName)
                        .OrderBy(f => f, LogicalComparer.Instance);
                    // 폴더로 넣은 곡은 그 곡이 든 폴더를 앨범으로 묶음(하위 폴더마다 따로)
                    result.AddRange(files.Select(f => new Track(f, group: Path.GetDirectoryName(f))));
                }
                else if (File.Exists(item))
                {
                    string ext = Ext(item);
                    if (PlaylistFile.Extensions.Contains(ext))
                    {
                        try { result.AddRange(PlaylistFile.Read(item)); } catch { }
                    }
                    else if (AudioExtensions.Contains(ext)) result.Add(new Track(item));
                }
            }
            return result;
        }

        static string Ext(string path) => Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
    }
}
