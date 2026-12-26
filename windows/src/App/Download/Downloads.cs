using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SoriAmp.Core;

namespace SoriAmp.Download
{
    /// 받기 목록·저장 설정·진행 중인 작업. 받기 창과 MCP가 함께 씀
    /// 목록과 설정은 화면 스레드에서만 고침(정보 가져오기·받기는 백그라운드에서 하고 결과만 화면 스레드로 넘김)
    sealed class Downloads
    {
        public static readonly Downloads Shared = new Downloads();

        public readonly List<DownloadItem> Items = new List<DownloadItem>();
        public readonly JobOptions Options = new JobOptions();
        public JobRunner Current { get; private set; }
        public bool Running => Current != null;
        public JobResult LastResult { get; private set; }
        public List<DownloadItem> LastItems { get; private set; } = new List<DownloadItem>();
        public string LastSummary { get; private set; } = "";
        public string LastFolder { get; private set; }
        public string CleanupFolder { get; private set; }
        public TimeSpan LastElapsed { get; private set; }

        /// 목록·진행 상태가 바뀜(화면 스레드)
        public event Action Changed;
        /// 작업이 끝남(화면 스레드)
        public event Action<JobResult> Finished;

        readonly List<string> log = new List<string>();
        readonly SemaphoreSlim fetchSlots = new SemaphoreSlim(3);
        /// 지금 받는 스레드. 임시 폴더와 반쪽 파일까지 치우고 끝남
        Thread worker;

        /// 마지막으로 넣은 주소에서 재생목록을 어떻게 처리했는지(받기 창 알림 띠와 MCP가 보여 줌)
        public List<string> Notices { get; } = new List<string>();

        Downloads()
        {
            Options.OutDir = Settings.GetString("download.outdir")
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            Options.Save = Settings.GetString("download.save") ?? "each";
            Options.Jobs = Settings.GetInt("download.jobs", 3);
        }

        // MARK: 설정

        public string NewFormat
        {
            get => Settings.GetString("download.format") == "mp4" ? "mp4" : "mp3";
            set => Settings.Set("download.format", value);
        }

        public bool AgentAuto
        {
            get => Settings.GetBool("download.agentAuto");
            set => Settings.Set("download.agentAuto", value);
        }

        public string Agent
        {
            get => Settings.GetString("download.agent") is string a && AgentCleanup.Agents.Any(x => x.Key == a) ? a : (AgentCleanup.Installed().FirstOrDefault() ?? "claude");
            set => Settings.Set("download.agent", value);
        }

        public bool AddToPlaylist
        {
            get => Settings.GetBool("download.addToPlaylist");
            set => Settings.Set("download.addToPlaylist", value);
        }

        /// 다음에 열 때도 쓰는 설정만 저장(로그인 정보는 기억하지 않음)
        public void SaveOptions()
        {
            Settings.Set("download.outdir", Options.OutDir);
            Settings.Set("download.save", Options.Save);
            Settings.Set("download.jobs", Options.Jobs);
        }

        // MARK: 기록

        public void Log(string msg)
        {
            lock (log)
            {
                log.Add(DateTime.Now.ToString("HH:mm:ss ") + msg);
                if (log.Count > 300) log.RemoveRange(0, log.Count - 300);
            }
        }

        public List<string> RecentLog(int n)
        {
            lock (log) return log.Skip(Math.Max(0, log.Count - n)).ToList();
        }

        public void Notify() => Changed?.Invoke();

        // MARK: 목록

        public DownloadItem Find(int id) => Items.FirstOrDefault(i => i.Id == id);

        /// 주소를 목록에 넣고 정보를 가져옴. 영상+재생목록 주소는 choose가 "video"·"list"·null(건너뜀) 중 하나를 고름
        public List<DownloadItem> AddUrls(IEnumerable<string> urls, string fmt, Func<string, string> choose)
        {
            var keys = new HashSet<string>(Items.Select(i => DownloadText.UrlKey(i.Url)));
            var added = new List<DownloadItem>();
            Notices.Clear();
            foreach (var raw in urls)
            {
                string u = raw;
                var (v, list) = DownloadText.VideoAndList(u);
                if (v != null && list != null)
                {
                    if (DownloadText.IsPersonalList(list))
                    {
                        u = DownloadText.OnlyVideo(u);
                        AddNotice("개인 재생목록은 빼고 영상만 넣습니다: " + u);
                    }
                    else
                    {
                        string pick = choose(u);
                        if (pick == "video") u = DownloadText.OnlyVideo(u);
                        else if (pick == "list") u = DownloadText.OnlyList(u);
                        else continue;
                    }
                }
                if (!keys.Add(DownloadText.UrlKey(u)))
                {
                    Log("이미 목록에 있어 건너뜁니다: " + u);
                    continue;
                }
                var it = new DownloadItem { Url = u, Fmt = fmt };
                Items.Add(it);
                added.Add(it);
                Fetch(it);
            }
            Notify();
            return added;
        }

        void AddNotice(string msg)
        {
            Notices.Add(msg);
            Log(msg);
        }

        void Fetch(DownloadItem it)
        {
            it.State = ItemState.Loading;
            it.Label = "정보 가져오는 중…";
            string cookies = string.IsNullOrEmpty(Options.Cookies) ? null : Options.Cookies;
            // 스레드를 잡지 않고 차례를 기다림: 긴 재생목록이 스레드를 다 차지하면 yt-dlp 출력을 읽는 일이 밀림
            fetchSlots.WaitAsync().ContinueWith(_ =>
            {
                MediaInfo info = null;
                List<string> entries = null;
                int unavailable = 0, live = 0;
                string error = null;
                try { (info, entries, unavailable, live) = Engine.Fetch(it.Url, new RunContext { Cookies = cookies }); }
                catch (Exception e) { error = e.Message; }
                finally { fetchSlots.Release(); }
                UIThread.Post(() =>
                {
                    if (!Items.Contains(it)) return;
                    if (error != null)
                    {
                        var (s, h) = DownloadText.Friendly(error);
                        it.State = ItemState.Blocked;
                        it.Label = "받을 수 없음 · " + s;
                        it.Error = s;
                        it.Hint = h;
                        it.Checked = false;
                        if (error == YouTube.LiveNotice) AddNotice(error);  // 목록 칸에서는 글이 잘려 창 위에도 알림
                        else Log($"정보를 가져오지 못했습니다: {it.Url} | {error}");
                    }
                    else if (entries != null)
                    {
                        // 재생목록: 자리 표시 항목을 안의 영상들로 바꿈
                        int at = Items.IndexOf(it);
                        Items.Remove(it);
                        var keys = new HashSet<string>(Items.Select(i => DownloadText.UrlKey(i.Url)));
                        var children = new List<DownloadItem>();
                        foreach (var u in entries)
                        {
                            if (!keys.Add(DownloadText.UrlKey(u))) continue;
                            var child = new DownloadItem { Url = u, Fmt = it.Fmt, Quality = it.Quality, Codec = it.Codec, Cover = it.Cover };
                            Items.Insert(at++, child);
                            children.Add(child);
                            Fetch(child);
                        }
                        string notice = $"재생목록에서 {children.Count}개를 넣었습니다" + DownloadText.MixNote(it.Url, entries.Count + unavailable + live)
                            + YouTube.UnavailableNote(unavailable) + YouTube.LiveNote(live);
                        int repeated = entries.Count - children.Count;
                        if (repeated > 0) notice += $" · 중복 영상 {repeated}개 제외";
                        AddNotice(notice);
                        Expanded?.Invoke(it, children);
                    }
                    else it.Fill(info);
                    Notify();
                });
            }, TaskScheduler.Default);
        }

        /// 재생목록 자리 표시 항목이 영상 항목들로 바뀜(MCP가 기다리는 항목을 이어받게)
        public event Action<DownloadItem, List<DownloadItem>> Expanded;

        public void Refetch(DownloadItem it)
        {
            if (Running && Current.Items.Contains(it)) return;
            it.Error = it.Hint = "";
            it.Checked = true;
            Fetch(it);
            Notify();
        }

        public void Remove(IEnumerable<DownloadItem> items)
        {
            foreach (var it in items.ToList())
                if (!(Running && Current.Items.Contains(it))) Items.Remove(it);
            Notify();
        }

        public void ClearDone()
        {
            Items.RemoveAll(i => i.State == ItemState.Done);
            Notify();
        }

        // MARK: 받기

        /// 받을 항목: 체크했고 정보를 다 가져온 것
        public List<DownloadItem> Targets() =>
            Items.Where(i => i.Checked && (i.State == ItemState.Ready || i.State == ItemState.Failed || i.State == ItemState.Stopped || i.State == ItemState.Done)).ToList();

        /// 예상 필요 공간(바이트). 저장 폴더·임시 폴더의 남은 공간과 비교할 때 씀
        public static long NeededSpace(IEnumerable<DownloadItem> items)
        {
            var rates = new Dictionary<string, double> { ["최고"] = 1.5e6, ["2160p"] = 2.5e6, ["1440p"] = 1.2e6, ["1080p"] = 0.6e6, ["720p"] = 0.3e6, ["480p"] = 0.15e6 };
            double need = items.Sum(it => (it.Info?.Duration ?? 0) * (it.Fmt == "mp3" ? 60000 : (rates.TryGetValue(it.Quality, out double r) ? r : 1.5e6)));
            return (long)(need * 1.2);
        }

        /// 남은 공간이 모자라면 그 폴더 설명, 아니면 null
        public string SpaceWarning(List<DownloadItem> targets)
        {
            long need = NeededSpace(targets);
            foreach (var (path, what) in new[] { (Options.OutDir, "저장 폴더"), (Path.GetTempPath(), "임시 폴더") })
            {
                try
                {
                    var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path)));
                    if (need > drive.AvailableFreeSpace)
                        return $"{what}의 남은 공간({Size(drive.AvailableFreeSpace)})이 예상 필요 공간(약 {Size(need)})보다 적습니다. 중간에 공간이 모자라 실패할 수 있습니다";
                }
                catch { }
            }
            return null;
        }

        public static string Size(long n)
        {
            string[] u = { "B", "KB", "MB", "GB", "TB" };
            double v = n;
            int i = 0;
            while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
            return i == 0 ? $"{n} B" : $"{v:0.0} {u[i]}";
        }

        /// 받기 시작. 시작하지 못하면 이유 목록을 돌려줌
        public List<string> Start(List<DownloadItem> targets)
        {
            if (Running) return new List<string> { "이미 받는 중입니다" };
            var errs = Options.Validate(targets);
            if (errs.Count > 0) return errs;
            try
            {
                Directory.CreateDirectory(Options.OutDir);
                string probe = Path.Combine(Options.OutDir, ".soriamp_write_test_" + Guid.NewGuid().ToString("N"));
                File.WriteAllBytes(probe, new byte[0]);
                File.Delete(probe);
            }
            catch (Exception e)
            {
                return new List<string> { $"저장 폴더에 쓸 수 없습니다: {Options.OutDir} ({DownloadText.Friendly(e.Message).Short})" };
            }
            if (Tools().Count > 0) return Tools();
            SaveOptions();
            foreach (var it in targets)
            {
                it.State = ItemState.Queued;
                it.Pct = 0;
                it.Label = "차례 기다리는 중";
                it.Error = it.Hint = "";
                it.Saved = new List<string>();
            }
            var run = new JobRunner(targets, Options.Clone(), Log);
            Current = run;
            CleanupFolder = null;
            Log($"받기 시작: {targets.Count}개 · 저장 방식 {Options.Save} · {Options.OutDir}");
            worker = new Thread(() =>
            {
                JobResult result;
                try { result = run.Run(); }
                catch (Exception e)
                {
                    result = new JobResult();
                    foreach (var it in targets.Where(x => x.State != ItemState.Done))
                    {
                        it.State = ItemState.Failed;
                        result.Failed.Add((it.Name, e.Message));
                    }
                }
                UIThread.Post(() => Done(run, result));
            }) { IsBackground = true, Name = "download" };
            worker.Start();
            Notify();
            return new List<string>();
        }

        /// 받기에 필요한 외부 도구 점검
        public static List<string> Tools()
        {
            var missing = new List<string>();
            if (Audio.Tools.Find("yt-dlp") == null) missing.Add("yt-dlp가 없습니다. 환경설정 > 업데이트에서 [지금 확인]을 누르면 받습니다");
            if (Audio.Tools.Find("ffmpeg") == null || Audio.Tools.Find("ffprobe") == null)
                missing.Add("ffmpeg가 없습니다. 명령 프롬프트에서 winget install Gyan.FFmpeg 를 실행해 주세요");
            return missing;
        }

        public void Stop()
        {
            if (!Running) return;
            Log("[중지] 진행 중인 작업을 멈춥니다…");
            Current.Ctx.Cancel();
            Notify();
        }

        /// 앱을 끝낼 때: 바로 끝내면 yt-dlp·ffmpeg와 임시 폴더가 남으므로 정리가 끝날 때까지 잠깐 기다림
        public void StopForQuit()
        {
            if (!Running) return;
            Stop();
            worker.Join(5000);
        }

        void Done(JobRunner run, JobResult result)
        {
            Current = null;
            LastResult = result;
            LastItems = run.Items;
            LastElapsed = DateTime.Now - run.Started;
            var failed = result.Failed.ToList();
            bool mergeFailed = run.Options.Save == "merge" && failed.Count > 0;
            foreach (var it in run.Items)
            {
                if (mergeFailed || it.State == ItemState.Failed)
                {
                    int k = failed.FindIndex(f => f.Name == it.Name);
                    var err = k >= 0 ? failed[k] : (failed.Count > 0 ? failed[0] : ("", "실패"));
                    if (k >= 0 && !mergeFailed) failed.RemoveAt(k);
                    var (s, h) = DownloadText.Friendly(err.Item2);
                    it.State = ItemState.Failed;
                    it.Label = "실패 · " + s;
                    it.Error = s;
                    it.Hint = h;
                    it.Checked = true;
                }
                else if (it.State == ItemState.Done)
                {
                    it.Pct = 100;
                    it.Checked = false;
                    it.Saved = it.Saved.Where(File.Exists).ToList();
                }
                else
                {
                    it.State = result.Cancelled ? ItemState.Stopped : ItemState.Ready;
                    it.Label = result.Cancelled ? "중지됨" : "";
                    it.Pct = 0;
                }
            }
            var saved = result.Saved.Where(File.Exists).ToList();
            string folder = result.Album;
            if (folder == null && saved.Count > 0)
            {
                var dirs = saved.Select(Path.GetDirectoryName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                folder = dirs.Count == 1 ? dirs[0] : CommonDir(dirs);
            }
            LastFolder = folder ?? run.Options.OutDir;
            int nFail = run.Items.Count(i => i.State == ItemState.Failed);
            string took = $"{(int)LastElapsed.TotalMinutes}분 {LastElapsed.Seconds:00}초";
            LastSummary = result.Cancelled ? $"중지했습니다 · 파일 {saved.Count}개 저장"
                : nFail > 0 ? $"파일 {saved.Count}개 저장 · 실패 {nFail}개"
                : $"다 받았습니다 · 파일 {saved.Count}개";
            LastSummary += $" · 걸린 시간 {took}";
            Log($"끝: 저장 {saved.Count}개 · 실패 {nFail}개" + (result.Cancelled ? " · 중지됨" : "") + $" · {took}");
            CleanupFolder = result.Cancelled ? null : AgentCleanup.FolderFor(run.Items, result, run.Options.OutDir);
            if (CleanupFolder != null && AgentAuto) RunCleanup(CleanupFolder);
            if (AddToPlaylist && saved.Count > 0) PlayerController.Shared.Add(saved, false);
            Notify();
            Finished?.Invoke(result);
        }

        static string CommonDir(List<string> dirs)
        {
            string common = dirs[0];
            foreach (var d in dirs.Skip(1))
                while (!(d + "\\").StartsWith(common + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    string parent = Path.GetDirectoryName(common);
                    if (parent == null) return dirs[0];
                    common = parent;
                }
            return common;
        }

        /// 에이전트로 앨범 정리. 실패하면 이유를 돌려줌
        public string RunCleanup(string folder)
        {
            try
            {
                AgentCleanup.Launch(Agent, folder);
                Log($"[에이전트 정리] {AgentCleanup.NameOf(Agent)}를 터미널에서 열었습니다: {folder}");
                return null;
            }
            catch (Exception e)
            {
                Log("[에이전트 정리] 열지 못했습니다: " + e.Message);
                return e.Message;
            }
        }

        // MARK: 상태 보고(MCP)

        public Dictionary<string, object> ItemReport(DownloadItem it) => new Dictionary<string, object>
        {
            ["id"] = it.Id,
            ["title"] = it.Title,
            ["name"] = it.Name,
            ["url"] = it.Url,
            ["state"] = StateName(it.State),
            ["progress"] = Math.Round(it.Pct, 1),
            ["label"] = it.Label,
            ["format"] = it.Fmt,
            ["duration"] = it.Info?.Duration ?? 0,
            ["chapters"] = string.IsNullOrWhiteSpace(it.ChapterText) ? 0 : it.ChapterText.Split('\n').Count(l => l.Trim().Length > 0),
            ["chapter_mode"] = new[] { "off", "embed", "split" }[Math.Max(0, Math.Min(2, it.ChapterMode))],
            ["error"] = it.Error,
            ["hint"] = it.Hint,
            ["saved"] = it.Saved.ToArray(),
        };

        public static string StateName(ItemState s)
        {
            switch (s)
            {
                case ItemState.Loading: return "정보 가져오는 중";
                case ItemState.Ready: return "대기";
                case ItemState.Blocked: return "받을 수 없음";
                case ItemState.Queued: return "차례 기다림";
                case ItemState.Running: return "받는 중";
                case ItemState.Done: return "완료";
                case ItemState.Failed: return "실패";
                default: return "중지됨";
            }
        }

        public Dictionary<string, object> Report()
        {
            var r = new Dictionary<string, object>
            {
                ["running"] = Running,
                ["items"] = Items.Select(ItemReport).ToArray(),
                ["options"] = new Dictionary<string, object>
                {
                    ["save"] = Options.Save, ["outdir"] = Options.OutDir, ["jobs"] = Options.Jobs,
                    ["merge_name"] = Options.MergeName, ["album_name"] = Options.AlbumName,
                },
                ["log"] = RecentLog(15).ToArray(),
            };
            if (Current is JobRunner run)
            {
                r["job"] = new Dictionary<string, object>
                {
                    ["title"] = run.Title,
                    ["overall"] = Math.Round(run.Overall, 1),
                    ["merge_progress"] = run.MergePct,
                    ["merge_label"] = run.MergeLabel,
                    ["elapsed_seconds"] = (int)(DateTime.Now - run.Started).TotalSeconds,
                    ["stopping"] = run.Ctx.Cancelled,
                };
            }
            if (LastResult != null)
            {
                r["last"] = new Dictionary<string, object>
                {
                    ["summary"] = LastSummary,
                    ["folder"] = LastFolder,
                    ["saved"] = LastResult.Saved.Where(File.Exists).ToArray(),
                    ["failed"] = LastResult.Failed.Select(f => new Dictionary<string, object> { ["name"] = f.Name, ["error"] = DownloadText.Friendly(f.Error).Short }).ToArray(),
                    ["cancelled"] = LastResult.Cancelled,
                    ["cleanup_folder"] = CleanupFolder,
                };
            }
            return r;
        }
    }
}
