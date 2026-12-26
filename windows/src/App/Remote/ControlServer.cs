using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using SoriAmp.Core;
using SoriAmp.Download;
using SoriAmp.UI;

namespace SoriAmp.Remote
{
    /// 실행 중인 SoriAmp를 밖에서 조작하는 통로(이름 있는 파이프). MCP 서버(SoriAmp.exe mcp)가 씀
    /// 요청 한 줄 {"tool":이름,"args":{…}} → 응답 한 줄 {"ok":true,"result":…} 또는 {"ok":false,"error":"…"}
    /// 파이프는 지금 Windows 사용자만 열 수 있게 권한을 검
    static class ControlServer
    {
        public static string PipeName => "SoriAmp.Control." + WindowsIdentity.GetCurrent().User.Value;

        static Thread thread;

        public static void Start()
        {
            if (thread != null) return;
            thread = new Thread(Listen) { IsBackground = true, Name = "control-pipe" };
            thread.Start();
        }

        static NamedPipeServerStream NewPipe()
        {
            var security = new PipeSecurity();
            security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
            return new NamedPipeServerStream(PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, PipeOptions.None, 65536, 65536, security);
        }

        static void Listen()
        {
            while (true)
            {
                NamedPipeServerStream pipe;
                try
                {
                    pipe = NewPipe();
                    pipe.WaitForConnection();
                }
                catch (Exception e)
                {
                    System.Diagnostics.Debug.WriteLine(e);
                    Thread.Sleep(1000);
                    continue;
                }
                new Thread(() => Serve(pipe)) { IsBackground = true }.Start();
            }
        }

        static void Serve(NamedPipeServerStream pipe)
        {
            using (pipe)
            {
                try
                {
                    var reader = new StreamReader(pipe, new UTF8Encoding(false));
                    string line = reader.ReadLine();
                    if (line == null) return;
                    Dictionary<string, object> reply;
                    try
                    {
                        var req = Settings.Json().DeserializeObject(line) as Dictionary<string, object> ?? throw new AppException("요청을 읽을 수 없음");
                        string tool = req.TryGetValue("tool", out object t) ? t as string : null;
                        var args = req.TryGetValue("args", out object a) ? a as Dictionary<string, object> : null;
                        reply = new Dictionary<string, object> { ["ok"] = true, ["result"] = Commands.Run(tool, args ?? new Dictionary<string, object>()) };
                    }
                    catch (Exception e)
                    {
                        reply = new Dictionary<string, object> { ["ok"] = false, ["error"] = e.Message };
                    }
                    var bytes = new UTF8Encoding(false).GetBytes(Settings.Json().Serialize(reply) + "\n");
                    pipe.Write(bytes, 0, bytes.Length);
                    pipe.Flush();
                    pipe.WaitForPipeDrain();
                }
                catch (IOException) { }
            }
        }
    }

    /// MCP 도구 하나하나의 실제 동작. 파이프 스레드에서 불리고, 앱 상태는 화면 스레드에서만 만짐
    static class Commands
    {
        static PlayerController C => PlayerController.Shared;
        static Downloads D => Downloads.Shared;

        public static object Run(string tool, Dictionary<string, object> a)
        {
            switch (tool)
            {
                case "status": return UIThread.Invoke(Status);
                case "playback": return UIThread.Invoke(() => Playback(Str(a, "action")));
                case "seek": return UIThread.Invoke(() => Seek(a));
                case "set": return UIThread.Invoke(() => Set(a));
                case "open": return Open(a);
                case "playlist": return UIThread.Invoke(() => PlaylistReport(Int(a, "offset") ?? 0, Int(a, "limit") ?? 50));
                case "play_index": return UIThread.Invoke(() => PlayIndex(Int(a, "index") ?? throw new AppException("index가 필요함")));
                case "show": return UIThread.Invoke(() => Show(Str(a, "window") ?? "main"));
                case "download": return Download(a);
                case "download_start": return UIThread.Invoke(() => StartDownload(Ids(a)));
                case "download_status": return UIThread.Invoke(() => D.Report());
                case "download_stop": return UIThread.Invoke(() => { bool was = D.Running; D.Stop(); return (object)(was ? "멈추는 중" : "받는 중인 작업이 없음"); });
                case "download_clear": return UIThread.Invoke(() => Clear(Bool(a, "done_only") ?? false));
                default: throw new AppException("알 수 없는 도구: " + tool);
            }
        }

        // MARK: 인자 읽기

        static string Str(Dictionary<string, object> a, string k) => a.TryGetValue(k, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        static double? Num(Dictionary<string, object> a, string k)
        {
            if (!a.TryGetValue(k, out object v) || v == null) return null;
            double d;
            try { d = Convert.ToDouble(v, CultureInfo.InvariantCulture); }
            catch { throw new AppException(k + "는 숫자여야 함"); }
            if (double.IsNaN(d) || Math.Abs(d) > int.MaxValue) throw new AppException(k + "가 너무 큰 수임");
            return d;
        }

        static int? Int(Dictionary<string, object> a, string k) => Num(a, k) is double d ? (int)Math.Round(d) : (int?)null;

        static bool? Bool(Dictionary<string, object> a, string k) => a.TryGetValue(k, out object v) && v is bool b ? b : (bool?)null;

        static List<string> Strs(Dictionary<string, object> a, string k)
        {
            if (!a.TryGetValue(k, out object v) || v == null) return new List<string>();
            if (v is string s) return new List<string> { s };
            return v is IEnumerable e ? e.OfType<object>().Select(x => Convert.ToString(x, CultureInfo.InvariantCulture)).ToList() : new List<string>();
        }

        static List<int> Ids(Dictionary<string, object> a) => Strs(a, "ids").Select(s => int.TryParse(s, out int n) ? n : -1).Where(n => n >= 0).ToList();

        // MARK: 재생

        static Dictionary<string, object> TrackInfo(Track t, int index) => t == null ? null : new Dictionary<string, object>
        {
            ["index"] = index,
            ["title"] = t.DisplayTitle,
            ["artist"] = t.Artist,
            ["album"] = t.Album ?? t.GroupName,
            ["duration"] = t.Duration,
            ["location"] = t.Location,
            ["source"] = t.Source.ToString(),
        };

        static object Status()
        {
            var cur = C.CurrentTrack;
            var s = new Dictionary<string, object>
            {
                ["state"] = C.IsOpening ? "opening" : C.IsPlaying ? "playing" : C.IsPaused ? "paused" : "stopped",
                ["track"] = TrackInfo(cur, C.Playlist.CurrentIndex ?? -1),
                ["position"] = Math.Round(C.CurrentTime, 1),
                ["duration"] = Math.Round(C.Duration, 1),
                ["stream_title"] = C.StreamTitle,
                ["volume"] = (int)Math.Round(C.Volume * 100),
                ["shuffle"] = C.Shuffle,
                ["repeat"] = C.RepeatOn,
                ["eq"] = C.EqOn,
                ["playlist_count"] = C.Playlist.Count,
                ["format"] = C.Kbps > 0 || C.Khz > 0 ? $"{C.Kbps} kbps · {C.Khz} kHz" : null,
            };
            if (C.SleepAt is DateTime at) s["sleep_at"] = at.ToString("HH:mm");
            var dl = new Dictionary<string, object> { ["running"] = D.Running, ["items"] = D.Items.Count };
            if (D.Current is JobRunner run) dl["overall"] = Math.Round(run.Overall, 1);
            if (D.LastResult != null) dl["last"] = D.LastSummary;
            s["downloads"] = dl;
            return s;
        }

        static object Playback(string action)
        {
            switch (action)
            {
                case "play": C.Play(); break;
                case "pause": if (C.WantsPlaying) C.Pause(); break;  // 멈춘 곡에 pause를 부르면 다시 재생됨
                case "toggle": C.TogglePlayPause(); break;
                case "stop": C.Stop(); break;
                case "next": C.Next(); break;
                case "previous": C.Previous(); break;
                case "next_album": C.NextAlbum(); break;
                case "previous_album": C.PreviousAlbum(); break;
                default: throw new AppException("action은 play·pause·toggle·stop·next·previous·next_album·previous_album 중 하나");
            }
            return Status();
        }

        static object Seek(Dictionary<string, object> a)
        {
            if (!C.Engine.CanSeek) throw new AppException("지금 곡은 위치를 옮길 수 없음(라디오이거나 재생 중이 아님)");
            if (Num(a, "seconds") is double s) C.Seek(Math.Max(0, s));
            else if (Num(a, "delta") is double d) C.SeekBy(d);
            else throw new AppException("seconds 또는 delta가 필요함");
            return Status();
        }

        static object Set(Dictionary<string, object> a)
        {
            if (Num(a, "volume") is double v) C.Volume = Math.Max(0, Math.Min(100, v)) / 100.0;
            if (Bool(a, "shuffle") is bool sh) C.Shuffle = sh;
            if (Bool(a, "repeat") is bool r) C.RepeatOn = r;
            if (Bool(a, "eq") is bool eq) C.EqOn = eq;
            return Status();
        }

        static object Open(Dictionary<string, object> a)
        {
            var items = Strs(a, "items").Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            if (items.Count == 0) throw new AppException("items에 파일·폴더 경로나 주소를 넣어 주세요");
            var missing = items.Where(x => !x.Contains("://") && !File.Exists(x) && !Directory.Exists(x)).ToList();
            if (missing.Count > 0) throw new AppException("찾을 수 없는 경로: " + string.Join(", ", missing));
            var odd = items.Where(x => x.Contains("://") && !x.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !x.StartsWith("https://", StringComparison.OrdinalIgnoreCase)).ToList();
            if (odd.Count > 0) throw new AppException("열 수 없는 주소: " + string.Join(", ", odd));
            bool replace = Bool(a, "replace") ?? false;
            // 폴더를 훑어 목록에 넣을 때까지 기다려 실제로 넣은 곡 수를 답함
            var finished = new ManualResetEventSlim();
            int added = 0;
            UIThread.Invoke(() =>
            {
                C.Add(items, replace, done: n =>
                {
                    added = n;
                    finished.Set();
                });
                return 0;
            });
            if (!finished.Wait(120000)) return new Dictionary<string, object> { ["note"] = "폴더를 아직 읽는 중. playlist로 확인" };
            bool youtube = items.Any(YouTube.IsYouTubeURL);
            if (added == 0 && !youtube) throw new AppException("재생할 수 있는 파일이 없음");
            return new Dictionary<string, object>
            {
                ["added"] = added,
                ["replace"] = replace,
                ["note"] = youtube ? "유튜브 주소는 목록을 읽은 뒤 몇 초 안에 들어감(added에는 세지 않음)" : null,
                ["playlist_count"] = UIThread.Invoke(() => C.Playlist.Count),
            };
        }

        static object PlaylistReport(int offset, int limit)
        {
            var p = C.Playlist;
            limit = Math.Max(1, Math.Min(500, limit));
            offset = Math.Min(p.Count, Math.Max(0, offset));
            return new Dictionary<string, object>
            {
                ["count"] = p.Count,
                ["current"] = p.CurrentIndex,
                ["total_duration"] = Math.Round(p.TotalDuration),
                ["tracks"] = Enumerable.Range(offset, Math.Max(0, Math.Min(limit, p.Count - offset))).Select(i => TrackInfo(p.Tracks[i], i)).ToArray(),
            };
        }

        static object PlayIndex(int i)
        {
            if (i < 0 || i >= C.Playlist.Count) throw new AppException($"index는 0부터 {C.Playlist.Count - 1}까지");
            C.PlayIndex(i);
            return Status();
        }

        static object Show(string window)
        {
            if (window == "downloads") DownloadWindow.Show();
            else WindowManager.Shared.BringAllToFront();
            return "열었음";
        }

        // MARK: 받기

        /// 주소를 받기 목록에 넣고 정보를 다 가져오면 설정을 맞춰 받기 시작함(start가 false면 넣기만)
        static object Download(Dictionary<string, object> a)
        {
            var urls = Strs(a, "urls").SelectMany(DownloadText.ExtractUrls).Distinct().ToList();
            if (urls.Count == 0) throw new AppException("urls에 유튜브 영상·재생목록 주소를 넣어 주세요");
            CheckOptions(a);  // 틀린 값이면 목록에 넣기 전에 알림
            string fmt = Str(a, "format") ?? "mp3";
            bool whole = Bool(a, "whole_playlist") ?? true;
            bool start = Bool(a, "start") ?? true;
            int waitSeconds = Math.Max(10, Math.Min(600, Int(a, "wait_seconds") ?? 180));

            // 목록에 넣고 창을 띄움(사용자가 진행을 볼 수 있게)
            var waiting = UIThread.Invoke(() =>
            {
                DownloadWindow.Show();
                var added = D.AddUrls(urls, fmt, u => whole ? "list" : "video");
                var set = new List<DownloadItem>(added);
                D.Expanded += Expand;
                void Expand(DownloadItem parent, List<DownloadItem> children)
                {
                    lock (set)
                        if (set.Remove(parent)) set.AddRange(children);
                }
                return (set, (Action<DownloadItem, List<DownloadItem>>)Expand);
            });
            var items = waiting.Item1;
            try
            {
                // 정보를 다 가져올 때까지 기다림(재생목록은 펼친 영상까지)
                var until = DateTime.Now.AddSeconds(waitSeconds);
                while (DateTime.Now < until)
                {
                    bool loading = UIThread.Invoke(() => { lock (items) return items.Any(i => i.State == ItemState.Loading); });
                    if (!loading) break;
                    Thread.Sleep(300);
                }
            }
            finally { UIThread.Invoke(() => { D.Expanded -= waiting.Item2; return 0; }); }

            return UIThread.Invoke(() =>
            {
                List<DownloadItem> list;
                lock (items) list = items.Where(D.Items.Contains).ToList();
                var ready = list.Where(i => i.State == ItemState.Ready).ToList();
                foreach (var it in ready) ApplyItemOptions(it, a, ready.Count == 1);
                ApplyJobOptions(a);
                var report = new Dictionary<string, object>
                {
                    ["items"] = list.Select(D.ItemReport).ToArray(),
                    ["notices"] = D.Notices.ToArray(),
                    ["skipped_already_listed"] = list.Count == 0 && D.Notices.Count == 0 ? "모든 주소가 이미 받기 목록에 있음. download_start로 받을 수 있음" : null,
                };
                var notReady = list.Where(i => i.State == ItemState.Loading).ToList();
                if (notReady.Count > 0) report["note"] = $"{notReady.Count}개는 아직 정보를 가져오는 중. 끝나면 download_start로 받음";
                if (!start || ready.Count == 0)
                {
                    report["started"] = false;
                    D.Notify();  // 바꾼 저장 설정이 열려 있는 받기 창에도 보이게
                    return (object)report;
                }
                // 이번 항목만 받음: 다른 항목은 체크를 풀어 둠
                foreach (var it in D.Items) it.Checked = ready.Contains(it);
                var errs = D.Start(ready);
                report["started"] = errs.Count == 0;
                if (errs.Count > 0) report["errors"] = errs.ToArray();
                else report["next"] = "download_status로 진행 상황을 확인";
                D.Notify();
                return report;
            });
        }

        static void CheckOptions(Dictionary<string, object> a)
        {
            void One(string k, params string[] allowed)
            {
                if (Str(a, k) is string v && !allowed.Contains(v)) throw new AppException($"{k}는 {string.Join("·", allowed)} 중 하나");
            }
            One("format", "mp3", "mp4");
            One("quality", DownloadText.VideoQualities.ToArray());
            One("codec", "best", "compatible");
            One("chapters", "off", "embed", "split");
            One("save", "each", "merge", "album");
            One("cookies_browser", "none", "chrome", "edge", "firefox", "brave", "whale");
            Int(a, "album_position");
            Int(a, "jobs");
            if (Str(a, "chapter_text") is string text) DownloadText.ParseChapters(text, null);
        }

        static void ApplyItemOptions(DownloadItem it, Dictionary<string, object> a, bool single)
        {
            if (Str(a, "format") is string f) it.SetFormat(f);
            if (Str(a, "quality") is string q) it.Quality = q;
            if (Str(a, "codec") is string c) it.Codec = c == "compatible" ? 1 : 0;
            if (Bool(a, "cover") is bool cv) it.Cover = cv;
            if (Bool(a, "accurate_split") is bool ac) it.AccurateSplit = ac;
            switch (Str(a, "chapters"))
            {
                case "off": it.ChapterMode = 0; break;
                case "embed": it.ChapterMode = 1; break;
                case "split": it.ChapterMode = 2; break;
            }
            if (single && Str(a, "name") is string n) it.CustomTitle = n;  // 저장 이름·챕터 목록은 항목이 하나일 때만
            if (single && Str(a, "chapter_text") is string ct)
            {
                DownloadText.ParseChapters(ct, it.Info?.Duration);  // 형식이 틀리면 여기서 이유와 함께 멈춤
                it.ChapterText = ct.Replace("\r\n", "\n");
                if (Str(a, "chapters") == null) it.ChapterMode = DownloadText.DefaultChapterMode(it.Fmt, it.ChapterText);
            }
        }

        static void ApplyJobOptions(Dictionary<string, object> a)
        {
            var o = D.Options;
            // 저장 방식과 이름은 호출마다 정함: 앞선 호출(또는 창)에서 고른 병합·앨범이 남아 엉뚱하게 묶이지 않게
            o.Save = Str(a, "save") ?? "each";
            if (Str(a, "outdir") is string dir) o.OutDir = Path.GetFullPath(Environment.ExpandEnvironmentVariables(dir));
            o.MergeName = Str(a, "merge_name") ?? "";
            o.AlbumName = Str(a, "album_name") ?? "";
            o.AlbumExisting = Str(a, "album_dir") != null;
            if (o.AlbumExisting)
            {
                o.AlbumDir = Path.GetFullPath(Environment.ExpandEnvironmentVariables(Str(a, "album_dir")));
                o.AlbumPos = Int(a, "album_position");
            }
            if (Int(a, "jobs") is int j) o.Jobs = Math.Max(1, Math.Min(8, j));
            if (Str(a, "cookies_browser") is string cb) o.Cookies = cb == "none" ? "" : cb;
        }

        static object StartDownload(List<int> ids)
        {
            var targets = ids.Count > 0 ? ids.Select(D.Find).Where(i => i != null).ToList() : D.Targets();
            targets = targets.Where(i => i.State != ItemState.Loading && i.State != ItemState.Blocked).ToList();
            if (targets.Count == 0) throw new AppException("받을 항목이 없음(정보를 가져오는 중이거나 받을 수 없는 항목만 있음)");
            foreach (var it in D.Items) it.Checked = targets.Contains(it);
            var errs = D.Start(targets);
            D.Notify();
            if (errs.Count > 0) throw new AppException(string.Join(" / ", errs));
            return new Dictionary<string, object> { ["started"] = targets.Count, ["next"] = "download_status로 진행 상황을 확인" };
        }

        static object Clear(bool doneOnly)
        {
            int before = D.Items.Count;
            if (doneOnly) D.ClearDone();
            else D.Remove(D.Items.ToList());
            return new Dictionary<string, object> { ["removed"] = before - D.Items.Count, ["left"] = D.Items.Count };
        }
    }
}
