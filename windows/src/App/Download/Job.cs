using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using SoriAmp.Audio;
using SoriAmp.Core;

namespace SoriAmp.Download
{
    enum ItemState { Loading, Ready, Blocked, Queued, Running, Done, Failed, Stopped }

    /// 받기 목록의 항목 하나. 화면 스레드에서 고치고, 받는 동안에는 작업 스레드가 진행률 칸만 씀
    sealed class DownloadItem
    {
        static int lastId;

        public readonly int Id = System.Threading.Interlocked.Increment(ref lastId);
        public string Url;
        public MediaInfo Info;
        public string Fmt = "mp3";
        public string Quality = "최고";
        public int Codec;
        public bool Cover = true;
        public string CustomTitle = "";
        public int ChapterMode;
        public bool AccurateSplit;
        public string ChapterText = "";
        public string YtChapters = "";
        public bool Checked = true;

        public volatile ItemState State = ItemState.Loading;
        public double Pct;
        public string Label = "정보 가져오는 중…";
        public string Error = "";
        public string Hint = "";
        public List<string> Saved = new List<string>();

        public string Title => Info?.Title is string t && t.Length > 0 ? t : Url;
        public string Name => CustomTitle.Trim().Length > 0 ? CustomTitle.Trim() : (Info?.Title is string t && t.Length > 0 ? t : "untitled");
        public bool Editable => State == ItemState.Ready || State == ItemState.Done || State == ItemState.Failed || State == ItemState.Stopped;

        /// 정보를 받은 뒤 채움. 챕터가 있으면 형식에 맞는 권장 챕터 방식으로
        public void Fill(MediaInfo info)
        {
            Info = info;
            Url = info.Url;
            YtChapters = DownloadText.ChaptersToText(info.Chapters);
            ChapterText = YtChapters;
            ChapterMode = DownloadText.DefaultChapterMode(Fmt, YtChapters);
            State = ItemState.Ready;
            Label = "";
        }

        /// 형식을 바꿀 때 챕터 방식을 손대지 않았으면 새 형식의 권장값으로 바꿈
        public void SetFormat(string fmt)
        {
            if (Fmt == fmt) return;
            if (ChapterMode == DownloadText.DefaultChapterMode(Fmt, YtChapters)) ChapterMode = DownloadText.DefaultChapterMode(fmt, YtChapters);
            Fmt = fmt;
        }

        /// 저장될 파일 이름 미리보기(챕터 분할이면 여러 줄)
        public List<string> PreviewNames(out string note, out bool error)
        {
            note = "";
            error = false;
            string name = DownloadText.Sanitize(Name);
            if (ChapterText.Trim().Length == 0)
            {
                note = "챕터가 없습니다. 아래 칸에 'MM:SS 제목' 줄을 넣으면 챕터로 씁니다";
                return new List<string> { name + "." + Fmt };
            }
            List<Chapter> chapters;
            try { chapters = DownloadText.ParseChapters(ChapterText, Info?.Duration); }
            catch (FormatException e)
            {
                note = "챕터 목록 오류: " + e.Message;
                error = true;
                return new List<string>();
            }
            if (ChapterMode == 2)
            {
                chapters = DownloadText.SplitBareChapters(chapters).Chapters;
                int seps = chapters.Count(c => Regex.IsMatch(c.Title, @"\s[-–—|]\s"));
                note = $"챕터 {chapters.Count}개 → 파일 {chapters.Count}개로 나눕니다 (폴더: {name})";
                if (seps * 2 < chapters.Count && Fmt == "mp3")
                    note += ". 제목에 '가수 - 곡명' 구분이 없어 태그의 곡명에 가수 이름이 들어갈 수 있습니다";
                return chapters.Select((c, i) => DownloadText.NumberedName(i + 1, chapters.Count, c.Title, Fmt)).ToList();
            }
            note = $"챕터 {chapters.Count}개" + (ChapterMode == 1 ? " → 한 파일 안에 챕터로 표시합니다" : " (챕터 방식이 '사용 안 함'이라 쓰지 않습니다)");
            return new List<string> { name + "." + Fmt };
        }
    }

    /// 저장 설정
    sealed class JobOptions
    {
        public string Save = "each";          // each, merge, album
        public string OutDir = "";
        public string MergeName = "";
        public string AlbumName = "";
        public bool AlbumExisting;            // 기존 앨범 폴더에 넣기
        public string AlbumDir = "";
        public int? AlbumPos;                 // 기존 앨범의 몇 번째 곡 뒤(null이면 맨 뒤)
        public int Jobs = 3;
        public string Cookies = "";           // 로그인 정보를 읽을 브라우저(chrome, edge, firefox, brave, whale), 빈 값이면 안 씀

        public JobOptions Clone() => (JobOptions)MemberwiseClone();

        /// 시작 전 점검. 문제가 있으면 한국어 오류 목록
        public List<string> Validate(List<DownloadItem> items)
        {
            var errs = new List<string>();
            if (items.Count == 0) errs.Add("받을 항목이 없습니다");
            if (string.IsNullOrWhiteSpace(OutDir)) errs.Add("저장 폴더를 정해 주세요");
            foreach (var it in items)
                if (it.ChapterText.Trim().Length > 0 && (it.ChapterMode > 0 || Save == "merge"))
                {
                    try { DownloadText.ParseChapters(it.ChapterText, it.Info?.Duration); }
                    catch (FormatException e) { errs.Add($"{it.Name}: {e.Message}"); }
                }
            if (Save == "merge")
            {
                if (items.Select(i => i.Fmt).Distinct().Count() > 1) errs.Add("하나로 병합하려면 모든 항목의 형식(mp4/mp3)이 같아야 합니다");
                if (items.Count < 2) errs.Add("하나로 병합하려면 항목이 두 개 이상이어야 합니다");
            }
            if (Save == "album" && items.Any(i => i.Fmt != "mp3")) errs.Add("한 앨범으로 묶으려면 모든 항목의 형식이 mp3여야 합니다");
            if (Save == "album" && AlbumExisting && (string.IsNullOrEmpty(AlbumDir) || !Directory.Exists(AlbumDir)))
                errs.Add("추가할 기존 앨범 폴더를 찾을 수 없습니다");
            return errs;
        }
    }

    sealed class JobResult
    {
        public List<string> Saved = new List<string>();
        public List<(string Name, string Error)> Failed = new List<(string, string)>();
        public bool Cancelled;
        public string Album;
    }

    /// 여러 곡을 한 앨범 폴더로 묶음(mp3만)
    /// 새 앨범은 폴더를 새로 만들고, 기존 앨범은 그 폴더의 곡 사이에 끼워 넣음
    /// 변환·분할·태그는 임시 폴더에서 하고 Finish에서 번호를 매겨 완성된 파일만 옮김(동기화 폴더가 쓰는 중인 파일을 잡지 않게)
    sealed class AlbumBuilder
    {
        public string Name;
        public string Folder;
        readonly List<string> existing = new List<string>();
        readonly int insertAt;
        readonly string stage;
        readonly SortedDictionary<int, List<string>> parts = new SortedDictionary<int, List<string>>();
        readonly object sync = new object();

        public AlbumBuilder(string name, string outdir, string folder = null, int? insertAt = null)
        {
            if (folder != null)
            {
                Folder = folder;
                var info = Scan(folder);
                existing = info.Tracks.Select(f => Path.Combine(folder, f)).ToList();
                Name = string.IsNullOrEmpty(name) ? info.Name : name;
                int n = existing.Count;
                this.insertAt = insertAt is int p && p >= 0 ? Math.Min(p, n) : n;
            }
            else
            {
                Name = name;
                string bas = Path.Combine(outdir, DownloadText.Sanitize(name));
                Folder = bas;
                for (int n = 2; Directory.Exists(Folder) || File.Exists(Folder); n++) Folder = $"{bas} ({n})";
                this.insertAt = 0;  // 폴더는 Finish에서 만듦(모두 실패하면 빈 폴더를 남기지 않게)
            }
            stage = Path.Combine(Path.GetTempPath(), "soriamp_album_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(stage);
        }

        /// 기존 앨범 폴더의 곡(파일 이름순)과 앨범 이름(첫 곡의 앨범 태그, 없으면 폴더 이름)
        public static (string Name, List<string> Tracks) Scan(string folder)
        {
            var tracks = Directory.GetFiles(folder, "*.mp3").Select(Path.GetFileName).Where(f => !f.StartsWith("."))
                .OrderBy(f => f, StringComparer.Ordinal).ToList();
            string name = "";
            foreach (var f in tracks)
            {
                try { name = ID3.Read(Path.Combine(folder, f)).Album?.Trim() ?? ""; } catch { }
                if (name.Length > 0) break;
            }
            return (name.Length > 0 ? name : Path.GetFileName(folder.TrimEnd('\\', '/')), tracks);
        }

        /// index번째 항목의 다음 곡 임시 경로
        public string NextPath(string title, int index)
        {
            lock (sync)
            {
                if (!parts.TryGetValue(index, out var list)) parts[index] = list = new List<string>();
                string path = Path.Combine(stage, $"_new {index:000}.{list.Count + 1:000} - {DownloadText.Sanitize(title)}.mp3");
                list.Add(path);
                return path;
            }
        }

        /// 실패한 항목이 실패 전에 만든 곡을 지우고 앨범에서 뺌
        public void Discard(int index)
        {
            lock (sync)
            {
                if (!parts.TryGetValue(index, out var list)) return;
                foreach (var f in list) try { File.Delete(f); } catch { }
                parts.Remove(index);
            }
        }

        /// 기존 곡까지 번호를 다시 매기고 앨범·트랙 번호(n/전체)·앨범 가수를 씀
        public List<string> Finish()
        {
            var fresh = parts.Values.SelectMany(l => l).Where(File.Exists).ToList();
            var old = existing.Where(File.Exists).ToList();
            int k = Math.Min(insertAt, old.Count);
            var files = old.Take(k).Concat(fresh).Concat(old.Skip(k)).ToList();
            var artists = new HashSet<string>(files.Select(f => { try { return ID3.Read(f).Artist?.Trim() ?? ""; } catch { return ""; } }).Where(a => a.Length > 0));
            string albumArtist = artists.Count == 1 ? artists.First() : "Various Artists";
            var targets = files.Select((f, i) => Path.Combine(Folder, DownloadText.Renumber(Path.GetFileName(f), i + 1, files.Count))).ToList();
            if (fresh.Count > 0) Directory.CreateDirectory(Folder);
            // 이름이 바뀌는 기존 곡은 다른 곡 이름과 겹치지 않게 임시 이름을 거쳐 바꿈
            var moving = new Dictionary<string, string>();
            for (int i = 0; i < files.Count; i++)
                if (old.Contains(files[i]) && !string.Equals(files[i], targets[i], StringComparison.OrdinalIgnoreCase))
                {
                    string tmp = Path.Combine(Folder, $".renumber_{moving.Count:00000}.mp3");
                    File.Move(files[i], tmp);
                    moving[files[i]] = tmp;
                }
            var done = new List<string>();
            string album = DownloadText.CleanTitle(Name);
            for (int i = 0; i < files.Count; i++)
            {
                string f = files[i], t = targets[i];
                var tags = new Dictionary<string, string> { ["TALB"] = album, ["TPE2"] = albumArtist, ["TRCK"] = $"{i + 1}/{files.Count}" };
                if (old.Contains(f))
                {
                    if (moving.TryGetValue(f, out string tmp)) File.Move(tmp, t);
                    ID3.SetFrames(t, tags);
                }
                else
                {
                    ID3.SetFrames(f, tags);
                    File.Move(f, t);
                }
                done.Add(t);
            }
            try { Directory.Delete(stage, true); } catch { }
            return done;
        }
    }

    /// 작업 하나를 끝까지 돌림. 항목 진행률은 다운로드 0~50%, 변환·분할 50~100%(병합은 다운로드 0~100%, 병합 단계는 따로)
    sealed class JobRunner
    {
        public readonly List<DownloadItem> Items;
        public readonly JobOptions Options;
        public readonly RunContext Ctx = new RunContext();
        public double MergePct;
        public string MergeLabel = "";
        public readonly DateTime Started = DateTime.Now;
        public string Title;
        readonly Action<string> log;

        public JobRunner(List<DownloadItem> items, JobOptions options, Action<string> log)
        {
            Items = items;
            Options = options;
            this.log = log;
            Ctx.Log = log;
            Ctx.Cookies = string.IsNullOrEmpty(options.Cookies) ? null : options.Cookies;
            string first = items[0].Name;
            Title = items.Count == 1 ? first : $"{first} 외 {items.Count - 1}개";
        }

        public double Overall
        {
            get
            {
                double avg = Items.Average(it => it.State == ItemState.Done || it.State == ItemState.Failed ? 100 : it.Pct);
                return Options.Save == "merge" ? avg * 0.5 + MergePct * 0.5 : avg;
            }
        }

        void OnItem(int i, string status, string text)
        {
            var it = Items[i];
            if (status != null)
            {
                if (status.StartsWith("완료") || status == "받음") { it.Pct = 100; it.Label = status; }
                else if (status == "실패") it.Label = status;
                else { it.State = ItemState.Running; it.Label = status; }
                log($"[{i + 1}/{Items.Count}] {status}: {it.Name}");
            }
            if (text != null)
            {
                it.State = ItemState.Running;
                it.Label = text;
                var m = Regex.Match(text, @"(\d+)%");
                int p = m.Success ? int.Parse(m.Groups[1].Value) : 0;
                var sp = Regex.Match(text, @"^분할 (\d+)/(\d+)");
                if (Options.Save == "merge") it.Pct = p;
                else if (text.StartsWith("다운로드")) it.Pct = p * 0.5;
                else if (sp.Success)
                {
                    int k = int.Parse(sp.Groups[1].Value), n = int.Parse(sp.Groups[2].Value);
                    it.Pct = 50 + 50 * ((k - 1) + p / 100.0) / n;
                }
                else it.Pct = 50 + p / 2.0;
            }
        }

        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);

        public JobResult Run()
        {
            // 받는 동안 컴퓨터가 잠들지 않게 함(화면은 꺼져도 됨)
            SetThreadExecutionState(0x80000000 | 0x00000001);
            try { return RunInner(); }
            finally { SetThreadExecutionState(0x80000000); }
        }

        JobResult RunInner()
        {
            var o = Options;
            var result = new JobResult();
            Directory.CreateDirectory(o.OutDir);
            int jobs = Math.Max(1, Math.Min(8, o.Jobs));
            string mergedName = o.MergeName.Trim().Length > 0 ? o.MergeName.Trim() : Title;
            string albumName = o.AlbumName.Trim();

            if (o.Save == "merge")
            {
                try
                {
                    result.Saved.AddRange(Engine.ProcessMerge(Items, o.OutDir, mergedName, albumName.Length > 0 ? albumName : mergedName, jobs, Ctx,
                        OnItem, text =>
                        {
                            var m = Regex.Match(text, @"(\d+)%");
                            if (m.Success) MergePct = int.Parse(m.Groups[1].Value);
                            MergeLabel = text;
                        }));
                    MergePct = 100;
                    foreach (var it in Items)
                    {
                        it.State = ItemState.Done;
                        it.Label = "완료";
                        it.Saved = result.Saved.ToList();
                    }
                }
                catch (CancelledException) { result.Cancelled = true; }
                catch (Exception e) { result.Failed.Add((mergedName, e.Message)); }
                return result;
            }

            AlbumBuilder album = null;
            if (o.Save == "album")
                album = o.AlbumExisting ? new AlbumBuilder(albumName, o.OutDir, o.AlbumDir, o.AlbumPos)
                    : new AlbumBuilder(albumName.Length > 0 ? albumName : mergedName, o.OutDir);
            var sync = new object();
            Engine.Parallel(Items.Count, jobs, i =>
            {
                if (Ctx.Cancelled) return;
                OnItem(i, "시작", null);
                try
                {
                    var outs = Engine.ProcessSingle(Items[i], o.OutDir, Ctx, text => OnItem(i, null, text), album, i);
                    Items[i].State = ItemState.Done;
                    OnItem(i, outs.Count > 1 ? $"완료 · 파일 {outs.Count}개" : "완료", null);
                    lock (sync)
                    {
                        Items[i].Saved = outs;
                        if (album == null) result.Saved.AddRange(outs);
                    }
                }
                catch (CancelledException)
                {
                    lock (sync) result.Cancelled = true;
                    album?.Discard(i);  // 받다 만 항목의 곡이 앨범에 섞이지 않게
                }
                catch (Exception e)
                {
                    lock (sync)
                    {
                        if (Ctx.Cancelled) { result.Cancelled = true; album?.Discard(i); }
                        else
                        {
                            Items[i].State = ItemState.Failed;
                            OnItem(i, "실패", null);
                            result.Failed.Add((Items[i].Name, e.Message));
                            album?.Discard(i);
                        }
                    }
                }
            });
            if (album != null)
            {
                // 중지했어도 끝까지 받은 곡은 앨범에 넣음
                var files = album.Finish();
                result.Saved.AddRange(files);
                result.Album = album.Folder;
                foreach (var it in Items.Where(x => x.State == ItemState.Done)) it.Saved = files;
            }
            result.Cancelled |= Ctx.Cancelled;
            return result;
        }
    }

    /// 받은 mp3 앨범을 설치된 AI 에이전트(Claude Code·Codex·Gemini)로 정리함
    /// 에이전트는 사용자가 지켜보는 새 터미널 창에서 대화형으로 돌고, 삭제 같은 위험한 일은 에이전트의 승인 절차를 그대로 거침
    static class AgentCleanup
    {
        public static readonly (string Key, string Name, string Exe, string[] Pre)[] Agents =
        {
            ("claude", "Claude Code", "claude", new string[0]),
            ("codex", "Codex", "codex", new string[0]),
            ("gemini", "Gemini CLI", "gemini", new[] { "-i" }),  // -i: 프롬프트를 넣고 대화형으로 계속
        };

        public const string Prompt =
@"이 폴더는 유튜브 영상을 챕터별 mp3 로 나눠 받은 앨범입니다. 아래 순서대로 정리해 주세요. 이 폴더 안의 mp3 파일만 다루고 폴더 밖과 mp3 가 아닌 파일은 건드리지 마세요.

[1단계 현황 파악]
- 폴더의 mp3 를 파일명 순서대로 모두 나열하고 파일마다 용량, 재생 길이(ffprobe 나 mutagen 으로 확인), 트랙 번호(ID3 TRCK), 제목 태그를 표로 만드세요.

[2단계 반복 구간 파일 찾기]
- 이 영상은 어느 챕터 이후부터 영상이 처음부터 다시 반복되는 매우 긴 구간이 붙어 있는 경우가 있습니다. mp3 로 나누면 그 구간이 다른 곡보다 훨씬 용량이 큰 파일 하나로 나옵니다. 그 파일을 찾으세요.
- 판정 기준: 재생 길이나 용량이 나머지 파일 중앙값의 5배 이상이거나 재생 길이가 1시간 이상인 파일. 같은 곡명이 앞쪽 곡에서 다시 나오는 파일이 있으면 함께 근거로 삼으세요.
- 후보가 없으면 아무것도 삭제하지 말고 표만 보여 주고 3단계로 넘어가세요.
- 후보가 애매하면(기준에 걸쳤지만 앨범의 마지막 정상 곡일 수도 있는 경우) 삭제하지 말고 근거를 보여 주며 저에게 물어보세요.

[3단계 삭제]
- 기준에 분명히 걸린 파일만 삭제하세요. 삭제 전에 지울 파일의 이름, 용량, 재생 길이와 지우는 이유를 먼저 알리세요.

[4단계 번호 다시 매기기]
- 남은 파일을 지금의 파일명 순서 그대로 01부터 빠짐없이 순서대로 다시 번호를 매기세요. 파일명 형식은 '번호 - 곡명.mp3' 이고 번호는 두 자리(남은 곡이 100개 이상이면 세 자리)로 0을 채우세요. 곡명 글자는 바꾸지 마세요. 파일명 앞의 기존 번호만 새 번호로 바꿉니다.
- 파일명이 서로 겹쳐 덮어쓰지 않도록 임시 이름을 거쳐서 바꾸세요.
- 각 파일의 트랙 번호 태그(ID3 TRCK)도 새 번호와 같게 '번호/전체곡수' 형식으로 다시 쓰세요. 제목 앨범 가수 커버 같은 다른 태그는 그대로 두세요. 이미 번호가 모두 맞으면 바꾸지 마세요.

[5단계 확인과 보고]
- 최종 목록을 다시 읽어 파일명 번호가 01부터 끊김 없이 이어지는지, 트랙 번호 태그와 파일명 번호가 같은지 확인하세요.
- 마지막에 한국어로 짧게 보고하세요: 삭제한 파일(이름과 용량), 남은 곡 수, 번호를 바꾼 파일 수.
";

        /// 프롬프트를 한 줄로 폄. npm으로 깐 에이전트(claude.cmd 등)는 줄바꿈이 든 인자를 잘라 먹기 때문
        /// 같은 이유로 프롬프트에는 큰따옴표·& | < > % ^ ! 같은 셸 특수문자를 쓰지 않음
        public static string FlatPrompt() =>
            string.Join(" ", Prompt.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));

        public static string ExePath(string key)
        {
            var a = Agents.FirstOrDefault(x => x.Key == key);
            if (a.Key == null) return null;
            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            string user = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Environment", "Path", null) as string ?? "";
            var dirs = (path + ";" + Environment.ExpandEnvironmentVariables(user)).Split(';').Select(d => d.Trim().Trim('"')).Where(d => d.Length > 0).ToList();
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"));
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @".local\bin"));
            foreach (var d in dirs.Distinct(StringComparer.OrdinalIgnoreCase))
                foreach (var ext in new[] { ".exe", ".cmd", ".bat" })
                {
                    try
                    {
                        string f = Path.Combine(d, a.Exe + ext);
                        if (File.Exists(f)) return f;
                    }
                    catch { }
                }
            return null;
        }

        public static List<string> Installed() => Agents.Where(a => ExePath(a.Key) != null).Select(a => a.Key).ToList();

        public static string NameOf(string key) => Agents.FirstOrDefault(a => a.Key == key).Name ?? key;

        static string PsQuote(string s) => "'" + s.Replace("'", "''") + "'";

        /// folder를 현재 폴더로 새 PowerShell 창을 열어 에이전트에 프롬프트를 넘김. 못 열면 AppException
        public static void Launch(string key, string folder)
        {
            var a = Agents.FirstOrDefault(x => x.Key == key);
            if (a.Key == null) throw new AppException("알 수 없는 에이전트: " + key);
            if (!Directory.Exists(folder)) throw new AppException("폴더를 찾을 수 없음: " + folder);
            string exe = ExePath(key) ?? throw new AppException($"{a.Name}가 설치돼 있지 않음 ({a.Exe} 명령을 찾지 못함)");
            string work = Path.Combine(Path.GetTempPath(), "soriamp_agent_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(work);
            string promptFile = Path.Combine(work, "prompt.txt");
            File.WriteAllText(promptFile, FlatPrompt(), new UTF8Encoding(false));
            string script = Path.Combine(work, "run.ps1");
            var lines = new[]
            {
                "$Host.UI.RawUI.WindowTitle = " + PsQuote("SoriAmp 앨범 정리 - " + a.Name),
                "Set-Location -LiteralPath " + PsQuote(folder),
                "$p = Get-Content -Raw -Encoding UTF8 -LiteralPath " + PsQuote(promptFile),
                "& " + PsQuote(exe) + " " + string.Join(" ", a.Pre.Concat(new[] { "$p" })),
            };
            // BOM: PowerShell 5.1이 한글 경로를 올바로 읽게
            File.WriteAllText(script, string.Join("\r\n", lines) + "\r\n", new UTF8Encoding(true));
            Process.Start(new ProcessStartInfo("powershell.exe", $"-NoExit -ExecutionPolicy Bypass -File \"{script}\"")
            {
                UseShellExecute = true,
                WorkingDirectory = folder,
            });
        }

        /// 정리할 mp3 앨범 폴더: 앨범으로 묶었거나, 챕터별로 나눈 mp3가 한 폴더에 든 경우만(여러 폴더면 없음)
        public static string FolderFor(List<DownloadItem> items, JobResult result, string outdir)
        {
            string folder = result.Album;
            if (folder == null)
            {
                bool split = items.Any(it => it.Fmt == "mp3" && it.ChapterMode == 2);
                var dirs = result.Saved.Where(p => p.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)).Select(Path.GetDirectoryName)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (split && dirs.Count == 1 && !string.Equals(Path.GetFullPath(dirs[0]).TrimEnd('\\'), Path.GetFullPath(outdir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    folder = dirs[0];
            }
            if (folder != null && Directory.Exists(folder) && Directory.GetFiles(folder, "*.mp3").Length >= 2) return folder;
            return null;
        }
    }
}
