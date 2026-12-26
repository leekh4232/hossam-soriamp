using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SoriAmp.Audio;
using SoriAmp.Core;

namespace SoriAmp.Download
{
    sealed class CancelledException : Exception
    {
        public CancelledException() : base("중지됨") { }
    }

    /// 작업 전체가 함께 쓰는 상태: 중지 여부와 실행 중인 외부 프로그램
    sealed class RunContext
    {
        readonly HashSet<Process> procs = new HashSet<Process>();
        public volatile bool Cancelled;
        public Action<string> Log = _ => { };
        public string Cookies;  // yt-dlp --cookies-from-browser 값(없으면 null)

        public void Cancel()
        {
            Process[] running;
            lock (procs)
            {
                Cancelled = true;
                running = procs.ToArray();
            }
            // taskkill을 기다리므로 화면 스레드를 막지 않게 뒤에서 끝냄
            foreach (var p in running) Task.Run(() => Tools.KillTree(p));
        }

        public void Track(Process p)
        {
            bool stop;
            lock (procs)
            {
                procs.Add(p);
                stop = Cancelled;
            }
            if (stop) Tools.KillTree(p);  // 시작 직후에 중지를 누른 경우
        }

        public void Untrack(Process p) { lock (procs) procs.Remove(p); }

        public void Check()
        {
            if (Cancelled) throw new CancelledException();
        }
    }

    /// yt-dlp·ffmpeg로 받고 바꾸는 일. 모두 백그라운드 스레드에서 부름
    static class Engine
    {
        public static readonly string[] Mp3Encode = { "-c:a", "libmp3lame", "-b:a", "320k", "-compression_level", "0" };

        static readonly object pathLock = new object();
        /// 다른 항목이 아직 쓰는 중인 mp3. 같은 곡을 찾을 때 뺌(pathLock)
        static readonly HashSet<string> writing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        /// 같은 곡 정리는 한 번에 하나만
        static readonly object keepLock = new object();

        // MARK: 도구

        public static string YtDlp => Tools.Find("yt-dlp") ?? throw new AppException("yt-dlp가 없음. 환경설정 > 업데이트에서 [지금 확인]을 누르면 받음");
        public static string Ffmpeg => Tools.Find("ffmpeg") ?? throw new AppException("ffmpeg가 필요함. 명령 프롬프트에서 winget install Gyan.FFmpeg 실행");
        public static string Ffprobe => Tools.Find("ffprobe") ?? throw new AppException("ffprobe가 필요함. 명령 프롬프트에서 winget install Gyan.FFmpeg 실행");

        /// yt-dlp 공통 인자: 경고 끄기, 앱이 찾은 ffmpeg 위치, 브라우저 로그인 정보
        static List<string> YtArgs(RunContext ctx)
        {
            var a = new List<string> { "--no-warnings", "--ignore-config" };
            if (Tools.Find("ffmpeg") is string ff) { a.Add("--ffmpeg-location"); a.Add(Path.GetDirectoryName(ff)); }
            if (!string.IsNullOrEmpty(ctx?.Cookies)) { a.Add("--cookies-from-browser"); a.Add(ctx.Cookies); }
            return a;
        }

        /// 외부 프로그램을 돌리며 표준 출력·오류의 줄을 넘김. 중지하면 바로 끝냄. temp가 있으면 그 폴더를 임시 폴더로 쓰게 함
        static (int Status, string Stdout, string Stderr) Run(string exe, IEnumerable<string> args, RunContext ctx, Action<string> onLine = null, string temp = null)
        {
            ctx?.Check();
            var psi = Tools.StartInfo(exe, args);
            psi.StandardOutputEncoding = Encoding.UTF8;
            var stdout = new StringBuilder();
            var stderr = new StringBuilder();
            int status = -1;
            Tools.Use(psi, temp, p =>
            {
                p.OutputDataReceived += (s, e) =>
                {
                    if (e.Data == null) return;
                    lock (stdout) stdout.AppendLine(e.Data);
                    onLine?.Invoke(e.Data);
                };
                p.ErrorDataReceived += (s, e) =>
                {
                    if (e.Data == null) return;
                    lock (stderr) stderr.AppendLine(e.Data);
                    onLine?.Invoke(e.Data);
                };
                ctx?.Track(p);
                try
                {
                    p.StandardInput.Close();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    p.WaitForExit();
                }
                finally { ctx?.Untrack(p); }
                status = p.ExitCode;
            });
            ctx?.Check();
            return (status, stdout.ToString(), stderr.ToString());
        }

        /// ffmpeg 실행과 진행률. total이 있으면 '라벨 N%'를 progress로 알림
        public static void RunFfmpeg(IEnumerable<string> args, double total, RunContext ctx, string label, Action<string> progress)
        {
            var all = new List<string> { "-y", "-hide_banner", "-nostats", "-loglevel", "error", "-progress", "pipe:1" };
            all.AddRange(args);
            var r = Run(Ffmpeg, all, ctx, line =>
            {
                if (total > 0 && line.StartsWith("out_time_us=") && long.TryParse(line.Substring(12), out long us))
                    progress?.Invoke($"{label} {Math.Min(99, (int)(us / 1e6 / total * 100))}%");
            });
            if (r.Status != 0)
            {
                string err = r.Stderr.Trim();
                throw new AppException("ffmpeg 실패: " + (err.Length > 500 ? err.Substring(err.Length - 500) : err));
            }
        }

        public static Dictionary<string, object> Probe(string path)
        {
            var r = Run(Ffprobe, new[] { "-v", "error", "-print_format", "json", "-show_streams", "-show_format", path }, null);
            return Settings.Json().DeserializeObject(r.Stdout) as Dictionary<string, object> ?? new Dictionary<string, object>();
        }

        public static double ProbeDuration(string path)
        {
            try
            {
                var f = Probe(path).TryGetValue("format", out object v) ? v as Dictionary<string, object> : null;
                return Num(f, "duration") ?? 0;
            }
            catch { return 0; }
        }

        // MARK: 유튜브 정보

        static string Str(Dictionary<string, object> d, string k) => d != null && d.TryGetValue(k, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        static double? Num(Dictionary<string, object> d, string k)
        {
            if (d == null || !d.TryGetValue(k, out object v) || v == null) return null;
            if (v is string s) return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double r) ? r : (double?)null;
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { return null; }
        }

        static List<string> Strs(Dictionary<string, object> d, string k) =>
            d != null && d.TryGetValue(k, out object v) && v is IEnumerable e && !(v is string) ? e.OfType<object>().Select(x => Convert.ToString(x, CultureInfo.InvariantCulture)).ToList() : new List<string>();

        static Dictionary<string, object> Json(string text) => Settings.Json().DeserializeObject(text) as Dictionary<string, object>;

        static MediaInfo ToInfo(Dictionary<string, object> j, string url)
        {
            var info = new MediaInfo
            {
                Url = Str(j, "webpage_url") ?? url,
                Title = Str(j, "title") ?? "",
                Track = Str(j, "track"),
                Uploader = Str(j, "uploader") ?? Str(j, "channel") ?? "",
                Album = Str(j, "album"),
                Duration = Num(j, "duration") ?? 0,
                TrackNumber = Str(j, "track_number"),
                Category = Strs(j, "categories").FirstOrDefault(),
            };
            info.Artists = Strs(j, "artists");
            if (info.Artists.Count == 0 && Str(j, "artist") is string a) info.Artists.Add(a);
            var albumArtists = Strs(j, "album_artists");
            info.AlbumArtist = Str(j, "album_artist") ?? (albumArtists.Count > 0 ? string.Join(", ", albumArtists) : null);
            string year = Str(j, "release_year");
            if (string.IsNullOrEmpty(year) && Str(j, "release_date") is string rd && rd.Length >= 4) year = rd.Substring(0, 4);
            info.Year = string.IsNullOrEmpty(year) ? null : year;
            if (j.TryGetValue("thumbnails", out object t) && t is IEnumerable list)
                info.Thumbnail = list.OfType<Dictionary<string, object>>().Where(x => Str(x, "url") != null)
                    .OrderByDescending(x => Num(x, "height") ?? 0).Select(x => Str(x, "url")).FirstOrDefault();
            info.Thumbnail = info.Thumbnail ?? Str(j, "thumbnail");
            if (j.TryGetValue("chapters", out object c) && c is IEnumerable chs)
                info.Chapters = chs.OfType<Dictionary<string, object>>()
                    .Select(x => new Chapter(Num(x, "start_time") ?? 0, Num(x, "end_time"), Str(x, "title") ?? "")).ToList();
            return info;
        }

        static bool IsLive(Dictionary<string, object> j) => Str(j, "live_status") == "is_live" || Str(j, "is_live") == "True";

        /// 주소 하나의 정보. 재생목록이면 안의 영상 주소 목록과 비공개·삭제로 빠진 수, 방송 중이라 빠진 수를, 영상이면 정보를 돌려줌
        public static (MediaInfo Info, List<string> Entries, int Unavailable, int Live) Fetch(string url, RunContext ctx)
        {
            var args = YtArgs(ctx);
            args.AddRange(new[] { "-J", "--flat-playlist" });
            args.AddRange(DownloadText.MixLimitArgs(url));
            args.Add(url);
            var r = Run(YtDlp, args, ctx);
            var j = r.Status == 0 ? Json(r.Stdout) : null;
            if (j == null) throw new AppException(LastError(r.Stderr, "정보를 가져오지 못함"));
            if (Str(j, "_type") == "playlist")
            {
                var all = j.TryGetValue("entries", out object e) && e is IEnumerable list
                    ? list.OfType<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>();
                var visible = all.Where(x => !YouTube.IsUnavailable(Str(x, "title"))).ToList();
                int live = visible.RemoveAll(IsLive);
                var entries = visible
                    .Select(x => Str(x, "url") is string u && u.StartsWith("http") ? u : (Str(x, "id") is string id ? "https://www.youtube.com/watch?v=" + id : null))
                    .Where(u => u != null).ToList();
                // 믹스에 주소의 영상이 빠져 있으면 맨 앞에 넣음
                var (video, mix) = DownloadText.VideoAndList(url);
                if (video != null && DownloadText.IsMix(mix) && !all.Any(x => Str(x, "id") == video))
                    entries = entries.Take(DownloadText.MixLimit - 1).Prepend(DownloadText.OnlyVideo(url)).ToList();
                return (null, entries, all.Count - visible.Count - live, live);
            }
            if (IsLive(j)) throw new AppException(YouTube.LiveNotice);
            return (ToInfo(j, url), null, 0, 0);
        }

        static string LastError(string stderr, string fallback)
        {
            var lines = stderr.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            return lines.LastOrDefault(l => l.Contains("ERROR")) ?? lines.LastOrDefault() ?? fallback;
        }

        // MARK: 받기

        /// 원본 받기. mp4는 고른 화질의 영상+음성을 mp4로 합치고, mp3는 최고 음질 음성 원본을 그대로 받음
        static (string Path, double Duration) DownloadSource(DownloadItem item, string work, RunContext ctx, string key, Action<string> progress)
        {
            var args = YtArgs(ctx);
            args.AddRange(new[] { "--no-playlist", "--newline", "--progress", "--no-simulate", "--print", "after_move:filepath",
                "--progress-template", "download:SADL %(progress.downloaded_bytes)s %(progress.total_bytes)s %(progress.total_bytes_estimate)s",
                "-o", Path.Combine(work, key + ".%(ext)s") });
            if (item.Fmt == "mp4")
                args.AddRange(new[] { "-f", DownloadText.VideoFormat(item.Quality, item.Codec), "--merge-output-format", "mp4", "--remux-video", "mp4" });
            else
                args.AddRange(new[] { "-f", "bestaudio/best" });
            args.Add(item.Url);
            progress("다운로드 0%");
            for (int attempt = 0; ; attempt++)
            {
                var r = Run(YtDlp, args, ctx, line =>
                {
                    if (!line.StartsWith("SADL ")) return;
                    var p = line.Split(' ');
                    double done = ParseD(p.ElementAtOrDefault(1)), total = ParseD(p.ElementAtOrDefault(2));
                    if (total <= 0) total = ParseD(p.ElementAtOrDefault(3));
                    if (total > 0) progress($"다운로드 {Math.Min(100, (int)(done / total * 100))}%");
                }, work);
                string path = r.Stdout.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0 && !l.StartsWith("SADL ") && File.Exists(l));
                if (r.Status == 0 && path != null)
                {
                    double d = ProbeDuration(path);
                    return (path, d > 0 ? d : item.Info?.Duration ?? 0);
                }
                string err = LastError(r.Stderr, "받지 못함");
                // 유튜브가 가끔 403을 돌려줌: 새 주소를 다시 받아 최대 3번 더 시도
                if (attempt >= 3 || !err.Contains("403")) throw new AppException(err);
                ctx.Log($"403 오류로 다시 시도합니다 ({attempt + 1}/3): {item.Name}");
                for (int i = 0; i < 10 * (attempt + 1); i++)
                {
                    ctx.Check();
                    Thread.Sleep(500);
                }
            }
        }

        static double ParseD(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;

        /// 썸네일 중 가장 큰 것을 받아 정사각형 jpg로 자름(해상도는 줄이지 않음)
        static string MakeCover(MediaInfo info, string work, string key, RunContext ctx)
        {
            if (string.IsNullOrEmpty(info?.Thumbnail)) return null;
            try
            {
                string thumb = Path.Combine(work, key + "_thumb");
                File.WriteAllBytes(thumb, Net.Download(info.Thumbnail, 30));
                string output = Path.Combine(work, key + "_square.jpg");
                RunFfmpeg(new[] { "-i", thumb, "-vf", "crop='min(iw,ih)':'min(iw,ih)'", "-q:v", "2", output }, 0, ctx, "", null);
                return File.Exists(output) ? output : null;
            }
            catch (CancelledException) { throw; }
            catch (Exception e)
            {
                ctx.Log("커버를 만들지 못했습니다: " + e.Message);
                return null;
            }
        }

        static string FfmetaEscape(string s) => Regex.Replace(s ?? "", @"([=;#\\\n])", @"\$1");

        static string WriteChapters(IList<Chapter> chapters, string path)
        {
            var lines = new List<string> { ";FFMETADATA1" };
            foreach (var c in chapters)
            {
                lines.Add("[CHAPTER]");
                lines.Add("TIMEBASE=1/1000");
                lines.Add("START=" + (long)(c.Start * 1000));
                lines.Add("END=" + (long)((c.End ?? c.Start) * 1000));
                lines.Add("title=" + FfmetaEscape(c.Title));
            }
            File.WriteAllText(path, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
            return path;
        }

        /// mp3 태그 묶음: ffmpeg가 ID3v2.3(UTF-16)으로 씀
        sealed class Mp3Tags
        {
            public string Title, Artist, Album, AlbumArtist, Year, Track, Genre;
        }

        static Mp3Tags TagsFor(MediaInfo info, string title, TitleOrder order, string customTitle)
        {
            var m = DownloadText.Tags(info, title, order, customTitle);
            return new Mp3Tags
            {
                Title = m.Title, Artist = m.Artist, Album = m.Album, AlbumArtist = m.AlbumArtist, Year = m.Year, Track = m.TrackNo,
                Genre = string.IsNullOrEmpty(customTitle) ? DownloadText.Genre(info?.Category) : "Misc",
            };
        }

        /// 원본(또는 그 구간)을 320kbps mp3로 바꾸며 태그·커버·챕터를 함께 넣음(한 번만 인코딩)
        static void EncodeMp3(string src, string output, double? start, double? end, string cover, Mp3Tags tags, IList<Chapter> chapters,
                              string work, double total, RunContext ctx, string label, Action<string> progress)
        {
            var a = new List<string>();
            if (start is double s) a.AddRange(new[] { "-ss", Sec(s) });
            if (end is double e) a.AddRange(new[] { "-to", Sec(e) });
            a.AddRange(new[] { "-i", src });
            EncodeMp3(a, null, output, start, end, cover, tags, chapters, work, total, ctx, label, progress);
        }

        /// inputs: 앞쪽 입력 인자들. filter가 있으면 그 결과 [a]를 음성으로 씀(병합)
        static void EncodeMp3(List<string> inputs, string filter, string output, double? start, double? end, string cover, Mp3Tags tags,
                              IList<Chapter> chapters, string work, double total, RunContext ctx, string label, Action<string> progress)
        {
            var a = new List<string>(inputs);
            int next = inputs.Count(x => x == "-i"), coverAt = -1, metaAt = -1;
            if (cover != null) { a.AddRange(new[] { "-i", cover }); coverAt = next++; }
            if (chapters != null && chapters.Count > 0)
            {
                a.AddRange(new[] { "-i", WriteChapters(chapters, Path.Combine(work, "chapters_" + Guid.NewGuid().ToString("N") + ".txt")) });
                metaAt = next++;
            }
            if (filter != null) a.AddRange(new[] { "-filter_complex", filter, "-map", "[a]" });
            else a.AddRange(new[] { "-map", "0:a:0" });
            if (coverAt > 0)
                a.AddRange(new[] { "-map", coverAt + ":0", "-c:v", "copy", "-disposition:v:0", "attached_pic",
                    "-metadata:s:v", "title=Album cover", "-metadata:s:v", "comment=Cover (front)" });
            // 원본 태그는 버림. -1로 끄면 챕터 제목까지 지워지므로, 챕터가 있으면 전역 태그가 없는 챕터 파일에서 가져오게 함
            string from = metaAt > 0 ? metaAt.ToString() : "-1";
            a.AddRange(new[] { "-map_metadata", from, "-map_chapters", from });
            a.AddRange(Mp3Encode);
            a.AddRange(new[] { "-id3v2_version", "3", "-write_id3v1", "0" });
            void Meta(string k, string v)
            {
                if (!string.IsNullOrEmpty(v)) { a.Add("-metadata"); a.Add(k + "=" + v); }
            }
            Meta("title", tags.Title);
            Meta("artist", tags.Artist);
            Meta("album", tags.Album);
            Meta("album_artist", tags.AlbumArtist);
            Meta("date", tags.Year);
            Meta("track", tags.Track);
            Meta("genre", tags.Genre);
            a.Add(output);
            RunFfmpeg(a, total, ctx, label, progress);
        }

        static string Sec(double s) => s.ToString("0.###", CultureInfo.InvariantCulture);

        public static string UniquePath(string path)
        {
            string dir = Path.GetDirectoryName(path), stem = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
            for (int n = 2; File.Exists(path); n++) path = Path.Combine(dir, $"{stem} ({n}){ext}");
            return path;
        }

        static string UniqueDir(string path)
        {
            string cand = path;
            for (int n = 2; Directory.Exists(cand) || File.Exists(cand); n++) cand = $"{path} ({n})";
            Directory.CreateDirectory(cand);
            return cand;
        }

        // MARK: 항목 하나

        /// 항목 하나를 받아 저장함. album이 있으면 그 앨범의 곡으로(mp3만, 번호·앨범 태그는 album.Finish가 마무리)
        public static List<string> ProcessSingle(DownloadItem item, string outdir, RunContext ctx, Action<string> progress, AlbumBuilder album, int index)
        {
            string work = Tools.NewWork("soriamp_dl_");
            string reserved = null;
            string current = null;  // 쓰는 중인 결과 파일: 중지·실패하면 반쪽 파일이 남지 않게 지움
            try
            {
                var (src, duration) = DownloadSource(item, work, ctx, "src", progress);
                string name = DownloadText.Sanitize(item.Name);
                var chapters = item.ChapterMode > 0 && item.ChapterText.Trim().Length > 0 ? DownloadText.ParseChapters(item.ChapterText, duration) : new List<Chapter>();
                int mode = chapters.Count > 0 ? item.ChapterMode : 0;
                string cover = item.Fmt == "mp3" && item.Cover ? MakeCover(item.Info, work, "cover", ctx) : null;
                var results = new List<string>();
                var info = item.Info ?? new MediaInfo();

                if (mode == 2)  // 챕터별 파일로 분할
                {
                    // 모두 나눈 뒤에 옮김: 중간에 실패하거나 중지해도 저장 폴더에 일부만 남지 않음
                    string stage = Path.Combine(work, "split");
                    Directory.CreateDirectory(stage);
                    var (split, bare) = DownloadText.SplitBareChapters(chapters);  // 구분 기호 없는 '곡명 가수' → '가수 - 곡명'
                    chapters = split;
                    var order = bare || DownloadText.ChapterArtistFirst(chapters.Select(c => c.Title)) ? TitleOrder.ArtistFirst : TitleOrder.SongFirst;
                    for (int i = 0; i < chapters.Count; i++)
                    {
                        var c = chapters[i];
                        double end = c.End ?? duration;
                        string label = $"분할 {i + 1}/{chapters.Count}";
                        string output = album != null ? album.NextPath(c.Title, index)
                            : Path.Combine(stage, DownloadText.NumberedName(i + 1, chapters.Count, c.Title, item.Fmt));
                        current = output;
                        if (item.Fmt == "mp4" && item.AccurateSplit)
                        {
                            // 다시 인코딩해 지정한 시각 그대로 자름(H.264·AAC, 화질 손실이 눈에 띄지 않는 CRF 18)
                            RunFfmpeg(new[] { "-ss", Sec(c.Start), "-i", src, "-t", Sec(end - c.Start), "-map", "0:v:0", "-map", "0:a:0?",
                                "-c:v", "libx264", "-crf", "18", "-preset", "medium", "-pix_fmt", "yuv420p",
                                "-c:a", "aac", "-b:a", "256k", "-movflags", "+faststart", output }, end - c.Start, ctx, label, progress);
                        }
                        else if (item.Fmt == "mp4")
                        {
                            // 재인코딩 없이 자름: 시작점이 앞쪽 키프레임으로 몇 초 당겨질 수 있음
                            RunFfmpeg(new[] { "-ss", Sec(c.Start), "-i", src, "-t", Sec(end - c.Start), "-map", "0", "-c", "copy",
                                "-avoid_negative_ts", "make_zero", "-movflags", "+faststart", output }, end - c.Start, ctx, label, progress);
                        }
                        else
                        {
                            var tags = TagsFor(info, c.Title, order, null);
                            if (album == null)
                            {
                                tags.Album = DownloadText.CleanTitle(item.Name);
                                tags.Track = $"{i + 1}/{chapters.Count}";
                                tags.AlbumArtist = DownloadText.CleanTitle(DownloadText.AlbumArtistOf(info) ?? "");
                            }
                            EncodeMp3(src, output, c.Start, end, cover, tags, null, work, end - c.Start, ctx, label, progress);
                        }
                        results.Add(output);
                        current = null;
                    }
                    if (album != null) return results;
                    string folder;
                    lock (pathLock) folder = UniqueDir(Path.Combine(outdir, name));
                    var moves = new FileMoves();
                    try
                    {
                        foreach (var f in results) moves.Move(f, Path.Combine(folder, Path.GetFileName(f)));
                    }
                    catch
                    {
                        moves.Undo();
                        try { Directory.Delete(folder); } catch { }
                        throw;
                    }
                    return results.Select(f => Path.Combine(folder, Path.GetFileName(f))).ToList();
                }

                string target;
                if (album != null) target = album.NextPath(item.Name, index);
                else
                    lock (pathLock)  // 이름을 정하자마자 빈 파일로 잡아 둠(같은 이름의 다른 작업과 겹치지 않게)
                    {
                        Directory.CreateDirectory(outdir);
                        target = UniquePath(Path.Combine(outdir, name + "." + item.Fmt));
                        File.WriteAllBytes(target, new byte[0]);
                        writing.Add(target);
                    }
                current = reserved = target;
                if (item.Fmt == "mp4")
                {
                    if (mode == 1)
                        RunFfmpeg(new[] { "-i", src, "-i", WriteChapters(chapters, Path.Combine(work, "chapters.txt")), "-map", "0", "-map_metadata", "0",
                            "-map_chapters", "1", "-c", "copy", "-movflags", "+faststart", target }, duration, ctx, "챕터 넣는 중", progress);
                    else
                    {
                        File.Delete(target);
                        File.Move(src, target);
                    }
                }
                else
                {
                    var tags = TagsFor(info, info.Title.Length > 0 ? info.Title : item.Name, TitleOrder.Video, item.CustomTitle.Trim());
                    EncodeMp3(src, target, null, null, cover, tags, mode == 1 ? chapters : null, work, duration, ctx, "mp3 변환", progress);
                    if (album == null)
                    {
                        current = null;
                        lock (keepLock) target = KeepBetterMp3(target, ctx);  // 같은 곡이 이미 있으면 음질이 더 좋은 파일만 남김
                    }
                }
                current = null;
                return new List<string> { target };
            }
            catch
            {
                if (current != null) try { File.Delete(current); } catch { }
                throw;
            }
            finally
            {
                if (reserved != null) lock (pathLock) writing.Remove(reserved);
                Tools.DeleteDir(work);
            }
        }

        // MARK: 같은 곡 정리

        /// 파일 이름에서 ' (2)' 같은 번호를 뺀 것
        static string Stem(string path) => Regex.Replace(Path.GetFileNameWithoutExtension(path), @" \(\d+\)$", "").ToLowerInvariant();

        static TagInfo TagsOf(string path)
        {
            try { return ID3.Read(path); } catch { return new TagInfo(); }
        }

        static (double Bitrate, double Rate) Quality(string path)
        {
            try
            {
                var j = Probe(path);
                var f = j.TryGetValue("format", out object v) ? v as Dictionary<string, object> : null;
                var a = j.TryGetValue("streams", out object s) && s is IEnumerable list
                    ? list.OfType<Dictionary<string, object>>().FirstOrDefault(x => Str(x, "codec_type") == "audio") : null;
                return (Num(a, "bit_rate") ?? Num(f, "bit_rate") ?? 0, Num(a, "sample_rate") ?? 0);
            }
            catch { return (0, 0); }
        }

        static int Compare((double B, double R) x, (double B, double R) y) => x.B != y.B ? x.B.CompareTo(y.B) : x.R.CompareTo(y.R);

        /// 휴지통으로 옮김. 휴지통이 없는 곳(네트워크·이동식 드라이브)에서는 곧바로 지워지므로 건드리지 않고 false
        static bool ToTrash(string path)
        {
            try
            {
                if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))).DriveType != DriveType.Fixed) return false;
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                return true;
            }
            catch { return false; }
        }

        /// 같은 폴더에 같은 곡 mp3가 이미 있으면 음질이 더 좋은 파일 하나만 남김(같으면 기존 파일). 남은 파일 경로를 돌려줌
        /// 밀려난 기존 파일은 휴지통으로 옮기고, 옮기지 못하면 둘 다 남김
        static string KeepBetterMp3(string fresh, RunContext ctx)
        {
            HashSet<string> skip;
            lock (pathLock) skip = new HashSet<string>(writing, StringComparer.OrdinalIgnoreCase) { fresh };
            var tags = TagsOf(fresh);
            double length = ProbeDuration(fresh);
            var same = Directory.GetFiles(Path.GetDirectoryName(fresh), "*.mp3")
                .Where(f => !skip.Contains(f) && SameSong.Tags(tags, TagsOf(f)) && SameSong.Length(length, ProbeDuration(f))).ToList();
            if (same.Count == 0) return fresh;
            string bestOld = same.OrderByDescending(Quality, Comparer<(double, double)>.Create(Compare)).First();
            if (Compare(Quality(fresh), Quality(bestOld)) <= 0)
            {
                File.Delete(fresh);  // 방금 받은 것
                ctx.Log("같은 곡이 이미 같거나 더 좋은 음질로 있어 기존 파일을 남김: " + Path.GetFileName(bestOld));
                return bestOld;
            }
            foreach (var old in same)
                ctx.Log((ToTrash(old) ? "같은 곡의 더 낮은 음질 파일을 휴지통으로 옮김: " : "같은 곡이 있지만 휴지통으로 옮길 수 없어 두 파일을 모두 남김: ") + Path.GetFileName(old));
            if (Stem(bestOld) != Stem(fresh) || File.Exists(bestOld)) return fresh;
            File.Move(fresh, bestOld);
            return bestOld;
        }

        // MARK: 병합

        static string StreamSig(string path)
        {
            var j = Probe(path);
            var streams = j.TryGetValue("streams", out object s) && s is IEnumerable list ? list.OfType<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>();
            var v = streams.FirstOrDefault(x => Str(x, "codec_type") == "video");
            var a = streams.FirstOrDefault(x => Str(x, "codec_type") == "audio");
            return string.Join("|", Str(v, "codec_name"), Str(v, "width"), Str(v, "height"), Str(v, "r_frame_rate"), Str(v, "pix_fmt"),
                Str(a, "codec_name"), Str(a, "sample_rate"), Str(a, "channels"));
        }

        /// 모든 항목을 받아 하나로 이어 붙임. 각 항목(또는 항목 안의 챕터)이 병합 파일의 챕터가 됨
        public static List<string> ProcessMerge(List<DownloadItem> items, string outdir, string mergedName, string albumName, int jobs, RunContext ctx,
                                                Action<int, string, string> onItem, Action<string> mergeProgress)
        {
            string fmt = items[0].Fmt;
            string work = Tools.NewWork("soriamp_merge_");
            string output = null;
            try
            {
                var parts = new (string Path, double Duration)[items.Count];
                Exception failure = null;
                Parallel(items.Count, jobs, i =>
                {
                    if (failure != null || ctx.Cancelled) return;
                    try
                    {
                        onItem(i, "다운로드 중", null);
                        parts[i] = DownloadSource(items[i], work, ctx, $"part{i:000}", text => onItem(i, null, text));
                        onItem(i, "받음", null);
                    }
                    catch (Exception e)
                    {
                        if (failure == null) failure = e;
                        ctx.Cancel();  // 하나라도 실패하면 나머지를 멈춤
                    }
                });
                if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
                ctx.Check();

                var chapters = new List<Chapter>();
                double offset = 0;
                for (int i = 0; i < items.Count; i++)
                {
                    var (_, dur) = parts[i];
                    // 병합에서는 챕터 방식과 관계없이 챕터 목록이 있으면 그대로 씀
                    var inner = items[i].ChapterText.Trim().Length > 0 ? DownloadText.ParseChapters(items[i].ChapterText, dur) : new List<Chapter>();
                    if (inner.Count > 0) chapters.AddRange(inner.Select(c => new Chapter(offset + c.Start, offset + (c.End ?? dur), c.Title)));
                    else chapters.Add(new Chapter(offset, offset + dur, items[i].Name));
                    offset += dur;
                }
                double total = offset;
                string meta = WriteChapters(chapters, Path.Combine(work, "chapters.txt"));
                Directory.CreateDirectory(outdir);
                output = UniquePath(Path.Combine(outdir, DownloadText.Sanitize(mergedName) + "." + fmt));
                int n = parts.Length;
                var inputs = parts.SelectMany(p => new[] { "-i", p.Path }).ToList();
                string album = string.IsNullOrEmpty(albumName) ? mergedName : albumName;

                if (fmt == "mp3")
                {
                    // 원본 음성을 한 번만 인코딩(mp3를 다시 mp3로 만들지 않음)
                    var flt = new StringBuilder();
                    for (int i = 0; i < n; i++) flt.Append($"[{i}:a]aresample=48000:filter_size=128:cutoff=0.98,aformat=channel_layouts=stereo[a{i}];");
                    for (int i = 0; i < n; i++) flt.Append($"[a{i}]");
                    flt.Append($"concat=n={n}:v=0:a=1[a]");
                    var first = items[0];
                    string cover = first.Cover ? MakeCover(first.Info, work, "cover", ctx) : null;
                    var tags = new Mp3Tags
                    {
                        Title = DownloadText.CleanTitle(mergedName),
                        Artist = DownloadText.CleanTitle(DownloadText.ChannelName(first.Info?.Uploader)),
                        Album = DownloadText.CleanTitle(album),
                        Genre = DownloadText.Genre(first.Info?.Category),
                    };
                    if (string.IsNullOrEmpty(tags.Artist)) tags.Artist = "Unknown Artist";
                    EncodeMp3(inputs, flt.ToString(), output, null, null, cover, tags, chapters, work, total, ctx, "병합", mergeProgress);
                    return new List<string> { output };
                }

                var sigs = parts.Select(p => StreamSig(p.Path)).ToList();
                if (sigs.Distinct().Count() == 1)
                {
                    ctx.Log("형식이 모두 같아 재인코딩 없이 이어 붙입니다");
                    string lst = Path.Combine(work, "list.txt");
                    File.WriteAllLines(lst, parts.Select(p => "file '" + p.Path.Replace("'", "'\\''") + "'"), new UTF8Encoding(false));
                    RunFfmpeg(new[] { "-f", "concat", "-safe", "0", "-i", lst, "-i", meta, "-map", "0", "-map_chapters", "1",
                        "-c", "copy", "-metadata", "album=" + album, "-movflags", "+faststart", output }, total, ctx, "병합", mergeProgress);
                    return new List<string> { output };
                }

                // 해상도·코덱이 달라 그대로 못 붙임: 가장 큰 해상도 기준 H.264로 맞춰 인코딩(음성은 무손실 ALAC)
                ctx.Log("영상 형식이 서로 달라 H.264로 다시 인코딩해 병합합니다 (시간이 걸립니다)");
                var dims = sigs.Select(s => s.Split('|')).Select(p => (W: ParseD(p[1]), H: ParseD(p[2]), Fps: Fps(p[3]))).ToList();
                var big = dims.OrderByDescending(d => d.W * d.H).First();
                int w = (int)big.W / 2 * 2, h = (int)big.H / 2 * 2;
                int fps = Math.Min(60, (int)dims.Max(d => d.Fps));
                var fl = new StringBuilder();
                for (int i = 0; i < n; i++)
                    fl.Append($"[{i}:v]scale={w}:{h}:force_original_aspect_ratio=decrease,pad={w}:{h}:(ow-iw)/2:(oh-ih)/2,setsar=1,fps={fps},format=yuv420p[v{i}];" +
                              $"[{i}:a]aresample=48000:filter_size=128:cutoff=0.98,aformat=channel_layouts=stereo[a{i}];");
                for (int i = 0; i < n; i++) fl.Append($"[v{i}][a{i}]");
                fl.Append($"concat=n={n}:v=1:a=1[v][a]");
                RunFfmpeg(inputs.Concat(new[] { "-i", meta, "-filter_complex", fl.ToString(), "-map", "[v]", "-map", "[a]", "-map_chapters", n.ToString(),
                    "-c:v", "libx264", "-crf", "18", "-preset", "medium", "-c:a", "alac", "-metadata", "album=" + album, "-movflags", "+faststart", output }),
                    total, ctx, "재인코딩 병합", mergeProgress);
                return new List<string> { output };
            }
            catch
            {
                if (output != null) try { File.Delete(output); } catch { }  // 반쪽만 만들어진 병합 파일은 지움
                throw;
            }
            finally { Tools.DeleteDir(work); }
        }

        static double Fps(string rate)
        {
            if (string.IsNullOrEmpty(rate) || rate == "0/0") return 30;
            var p = rate.Split('/');
            double a = ParseD(p[0]), b = p.Length > 1 ? ParseD(p[1]) : 1;
            return b > 0 ? Math.Round(a / b) : 30;
        }

        /// count개의 일을 최대 jobs개씩 함께 돌리고 모두 끝날 때까지 기다림
        public static void Parallel(int count, int jobs, Action<int> work)
        {
            int next = -1;
            var threads = Enumerable.Range(0, Math.Max(1, Math.Min(jobs, count))).Select(_ => new Thread(() =>
            {
                int i;
                while ((i = Interlocked.Increment(ref next)) < count) work(i);
            }) { IsBackground = true }).ToList();
            threads.ForEach(t => t.Start());
            threads.ForEach(t => t.Join());
        }
    }
}
