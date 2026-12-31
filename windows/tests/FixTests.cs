using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using SoriAmp.Core;

namespace SoriAmp.Tests
{
    // 저장·재생목록·받기에서 고친 것들의 시험
    static partial class CoreTests
    {
        static readonly byte[] Audio = new byte[] { 0xFF, 0xFB, 0x90, 0x00 }.Concat(Enumerable.Repeat((byte)0x11, 400)).ToArray();

        static void InTempDir(Action<string> test)
        {
            string dir = Path.Combine(Path.GetTempPath(), "soriamp-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try { test(dir); }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        static string Song(string dir, string file, string title, string artist, string album = "")
        {
            string path = Path.Combine(dir, file);
            File.WriteAllBytes(path, Audio);
            ID3.Write(new TagInfo { Title = title, Artist = artist, Album = album }, path);
            return path;
        }

        static List<string> Names(string dir) => Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(f => f, StringComparer.Ordinal).ToList();

        static void 상태파일은_깨지면_앞의_것을_읽음()
        {
            InTempDir(dir =>
            {
                string file = Path.Combine(dir, "a.json");
                string Load() => KeptFile.Read(file, b => { var s = Encoding.UTF8.GetString(b); return s.StartsWith("ok") ? s : null; });
                Eq(null, Load(), "없는 파일");
                KeptFile.Write(file, Encoding.UTF8.GetBytes("ok 1"));
                KeptFile.Write(file, Encoding.UTF8.GetBytes("ok 2"));
                Eq("ok 2", Load());
                File.WriteAllText(file, "");
                Eq("ok 1", Load(), "깨진 뒤");
                Check(File.Exists(file + ".broken"), "깨진 것을 남김");
                File.WriteAllText(file + ".bak", "");
                Eq(null, Load(), "둘 다 깨짐");
            });
        }

        static void 파일을_옮기다_실패하면_되돌림()
        {
            InTempDir(dir =>
            {
                string P(string n) => Path.Combine(dir, n);
                File.WriteAllText(P("app"), "옛 앱");
                File.WriteAllText(P("new"), "새 앱");
                File.WriteAllText(P("mine"), "사용자 파일");
                var moves = new FileMoves();
                moves.Move(P("app"), P("app.old"));
                moves.Copy(P("new"), P("app"));
                bool failed = false;
                try { moves.Copy(P("new"), P("mine")); } catch (IOException) { failed = true; }
                Check(failed, "이미 있는 파일");
                moves.Undo();
                Eq("옛 앱", File.ReadAllText(P("app")));
                Eq("사용자 파일", File.ReadAllText(P("mine")));
                Seq(new[] { "app", "mine", "new" }, Names(dir));
            });
        }

        static void 앨범에_끼워_넣기()
        {
            InTempDir(dir =>
            {
                Song(dir, "01 - 가.mp3", "가", "A", "모음");
                Song(dir, "02 - 나.mp3", "나", "A", "모음");
                File.WriteAllText(Path.Combine(dir, "._01 - 가.mp3"), "macOS 부속 파일");
                var album = new AlbumBuilder("", dir, dir, 1);
                Eq("모음", album.Name);
                Song(album.Stage, Path.GetFileName(album.NextPath("새 곡", 4)), "새 곡", "B");
                album.NextPath("받지 못한 곡", 5);
                var made = album.Finish(_ => { });
                Seq(new[] { "._01 - 가.mp3", "01 - 가.mp3", "02 - 새 곡.mp3", "03 - 나.mp3" }, Names(dir));
                Seq(new[] { Path.Combine(dir, "02 - 새 곡.mp3") }, made[4], "항목의 새 곡");
                Eq(0, made[5].Count);
                Eq("3/3", ID3.Read(Path.Combine(dir, "03 - 나.mp3")).Track);
                Check(!Directory.Exists(album.Stage), "임시 폴더 정리");
            });
        }

        static void 앨범에_넣지_못하면_그대로_둠()
        {
            InTempDir(dir =>
            {
                Song(dir, "01 - 가.mp3", "가", "A");
                Song(dir, "02 - 나.mp3", "나", "A");
                var before = Directory.GetFiles(dir).ToDictionary(f => f, File.ReadAllBytes);
                var empty = new AlbumBuilder("새 이름", dir, dir, 0);
                empty.NextPath("받지 못한 곡", 0);
                Eq(0, empty.Finish(_ => { }).Count);
                foreach (var f in before) Seq(f.Value, File.ReadAllBytes(f.Key), "새 곡이 없을 때 " + f.Key);

                // 기존 곡을 다른 프로그램이 쓰고 있으면 이름을 바꾸지 않고 맨 뒤에 넣음
                var album = new AlbumBuilder("", dir, dir, 0);
                Song(album.Stage, Path.GetFileName(album.NextPath("새 곡", 0)), "새 곡", "B");
                string note = "";
                using (File.Open(Path.Combine(dir, "02 - 나.mp3"), FileMode.Open, FileAccess.Read, FileShare.Read)) album.Finish(s => note += s);
                Seq(new[] { "01 - 가.mp3", "02 - 나.mp3", "03 - 새 곡.mp3" }, Names(dir));
                Check(note.Contains("맨 뒤"), note);
            });
        }

        static void 앨범에_전혀_넣지_못하면_새_곡을_저장_폴더에_남김()
        {
            InTempDir(dir =>
            {
                File.WriteAllText(Path.Combine(dir, "새 곡.mp3"), "다른 파일");
                var album = new AlbumBuilder("모음", dir);
                Song(album.Stage, Path.GetFileName(album.NextPath("새 곡", 3)), "새 곡", "B");
                File.WriteAllText(album.Folder, "폴더를 만들 수 없게 함");
                bool failed = false;
                try { album.Finish(_ => { }); } catch (IOException) { failed = true; }
                Check(failed, "넣지 못함");
                Seq(new[] { Path.Combine(dir, "새 곡 (2).mp3") }, album.KeepIn(dir)[3]);
                Eq("새 곡", ID3.Read(Path.Combine(dir, "새 곡 (2).mp3")).Title);
                Check(!Directory.Exists(album.Stage), "임시 폴더 정리");
            });
        }

        static void 배율을_거듭_바꿔도_붙은_창이_벌어지지_않음()
        {
            List<Size> Sizes(float s) => new[] { new SizeF(275, 116), new SizeF(275, 116), new SizeF(363, 262) }
                .Select(z => new Size((int)Math.Round(z.Width * s), (int)Math.Round(z.Height * s))).ToList();
            List<Rectangle> Stacked(float s)
            {
                int top = 0;
                return Sizes(s).Select(z => { var r = new Rectangle(new Point(0, top), z); top += z.Height; return r; }).ToList();
            }
            var rects = Stacked(1.75f);
            float scale = 1.75f;
            foreach (float next in new[] { 1.925f, 2.1175f, 1.93f, 1.7f, 1.33f, 1.51f, 1.75f })
            {
                rects = Snap.Scaled(rects, Sizes(next), 0, next / scale);
                scale = next;
                Check(rects[0].Bottom == rects[1].Top && rects[1].Bottom == rects[2].Top, "배율 " + next);
            }
            Seq(Stacked(1.75f), rects);

            rects = Stacked(1);
            rects[1] = new Rectangle(new Point(0, 119), rects[1].Size);
            rects[2] = new Rectangle(new Point(2, 237), rects[2].Size);
            Seq(Stacked(1), Snap.Scaled(rects, Sizes(1), 0, 1), "조금 벌어진 창은 맞댐");
            rects[1] = new Rectangle(new Point(900, 700), rects[1].Size);
            rects[2] = new Rectangle(new Point(-500, 300), rects[2].Size);
            Seq(rects, Snap.Scaled(rects, Sizes(1), 0, 1), "떨어진 창은 그대로 둠");
            Seq(new[] { new Point(0, 0), new Point(1800, 1400), new Point(-1000, 600) }, Snap.Scaled(rects, Sizes(2), 0, 2).Select(r => r.Location));
        }

        static void 바탕_위의_글자가_읽힘()
        {
            foreach (var t in Theme.BuiltIns)
            {
                Check(t.BodyText.Contrast(t.Body) >= 3, t.Name);
                Check(t.BodyDim.Contrast(t.Body) < t.BodyText.Contrast(t.Body), t.Name + " 꺼진 표시등");
            }
            Eq(Theme.BuiltIns[0].ButtonText, Theme.BuiltIns[0].BodyText);
            Check(Theme.BuiltIns.Any(t => t.BodyText == t.TitleText), "단추 글자가 묻히는 테마는 제목 글자색");
        }

        static void 같은_곡_판정은_좁게()
        {
            TagInfo T(string title, string artist) => new TagInfo { Title = title, Artist = artist };
            Check(SameSong.Tags(T("Song", "A "), T("song", "a")), "대소문자");
            Check(!SameSong.Tags(T("Song", "A"), T("Song", "B")), "다른 가수");
            Check(!SameSong.Tags(T("Song", ""), T("Song", "")), "가수 없음");
            Check(!SameSong.Tags(T("", ""), T("", "")), "태그 없음");
            Check(SameSong.Length(200, 202) && !SameSong.Length(200, 203) && !SameSong.Length(0, 0), "길이");
        }

        static void 태그를_고쳐도_다른_정보가_남음()
        {
            RawFrameBytes("COMM", Encoding.ASCII.GetBytes("\0engiTunNORM\0 0001"), out var norm);
            RawFrameBytes("COMM", Encoding.ASCII.GetBytes("\0eng\0memo"), out var memo);
            RawFrameBytes("TCOM", Encoding.ASCII.GetBytes("\0Composer"), out var composer);
            var path = TempMP3(Tag(3, norm.Concat(memo).Concat(composer)).Concat(Audio).ToArray());
            try
            {
                Eq("memo", ID3.Read(path).Comment, "이름 없는 설명을 먼저");
                ID3.Write(new TagInfo { Title = "제목", Comment = "새 메모" }, path);
                Eq("새 메모", ID3.Read(path).Comment);
                Eq("Composer", ID3.FrameText(path, "TCOM"));
                Eq(2, ID3.ReadV2(File.ReadAllBytes(path)).Frames.Count(f => f.Id == "COMM"), "iTunNORM 보존");
            }
            finally { File.Delete(path); }

            // 2.2 태그는 2.3으로 바뀌며 그림이 남음
            byte[] V22(string id, byte[] c) => Encoding.ASCII.GetBytes(id).Concat(new[] { (byte)(c.Length >> 16), (byte)(c.Length >> 8), (byte)c.Length }).Concat(c).ToArray();
            path = TempMP3(Tag(2, V22("TT2", Encoding.ASCII.GetBytes("\0Old")).Concat(V22("PIC", new byte[] { 0, 0x4A, 0x50, 0x47, 3, 0, 9, 8, 7 }))).Concat(Audio).ToArray());
            try
            {
                ID3.SetFrames(path, new Dictionary<string, string> { ["TALB"] = "앨범" });
                Eq("Old", ID3.Read(path).Title);
                Seq(new byte[] { 9, 8, 7 }, ID3.Picture(path), "그림");
                var data = File.ReadAllBytes(path);
                Seq(Audio, data.Skip(data.Length - Audio.Length), "소리");
            }
            finally { File.Delete(path); }

            // 옛 iTunes가 2.4에 8비트 크기로 쓴 태그
            var big = new byte[] { 3 }.Concat(Enumerable.Repeat((byte)'a', 299)).ToArray();
            var body = Encoding.ASCII.GetBytes("TIT2").Concat(ID3.ToBE32(big.Length)).Concat(new byte[2]).Concat(big)
                .Concat(Encoding.ASCII.GetBytes("TPE1")).Concat(ID3.ToBE32(3)).Concat(new byte[] { 0, 0, 3, (byte)'I', (byte)'U' });
            path = TempMP3(Tag(4, body).Concat(Audio).ToArray());
            try
            {
                Eq(299, ID3.Read(path).Title.Length);
                Eq("IU", ID3.Read(path).Artist);
            }
            finally { File.Delete(path); }
        }

        static void RawFrameBytes(string id, byte[] content, out byte[] frame) =>
            frame = Encoding.ASCII.GetBytes(id).Concat(ID3.ToBE32(content.Length)).Concat(new byte[2]).Concat(content).ToArray();

        static byte[] Tag(byte major, IEnumerable<byte> frames)
        {
            var body = frames.Concat(new byte[16]).ToArray();
            return new byte[] { 0x49, 0x44, 0x33, major, 0, 0 }.Concat(ID3.ToSyncsafe(body.Length)).Concat(body).ToArray();
        }

        static void 재생하던_곡을_지워도_자리를_지킴()
        {
            var t = Enumerable.Range(0, 5).Select(i => new Track(@"C:\" + i + ".mp3")).ToList();
            Playlist Fresh(int current) { var p = new Playlist(t); p.CurrentIndex = current; return p; }
            void Remove(Playlist p, params int[] which)
            {
                p.Selection = new HashSet<Guid>(which.Select(i => t[i].Id));
                p.RemoveSelected();
            }
            int At(Playlist p, int? i) => i is int k ? t.FindIndex(x => x.Id == p.Tracks[k].Id) : -1;

            var list = Fresh(2);
            Remove(list, 2);
            Eq(3, At(list, list.PeekNextIndex(false, false)));
            Eq(1, At(list, list.PreviousIndex(false, false)));
            Eq(3, At(list, list.ResumeIndex));
            Remove(list, 3);
            Eq(4, At(list, list.PeekNextIndex(false, false)), "옆 곡까지 지움");
            Remove(list, 4);
            Eq(-1, At(list, list.PeekNextIndex(false, false)), "뒤가 없음");
            Eq(0, At(list, list.PeekNextIndex(false, true)), "뒤가 없고 반복");
            Eq(1, At(list, list.ResumeIndex));
            list.CurrentIndex = 0;
            Eq(null, list.ResumeIndex, "곡을 고른 뒤");

            list = Fresh(0);
            list.Selection = new HashSet<Guid> { t[3].Id };
            list.Crop();
            Eq(3, At(list, list.PeekNextIndex(false, false)));
            list = Fresh(4);
            list.RemoveDead(x => x.Id != t[1].Id);
            Eq(4, At(list, list.CurrentIndex), "다른 곡만 지움");
        }

        static void 재생목록에_가수와_한줄_제목이_남음()
        {
            var tracks = new List<Track> { new Track(@"C:\a.mp3", "제목\r\n둘째 줄", "가수", duration: 3), new Track(@"C:\b.mp3", "A - B"), new Track(@"C:\c.mp3", "가수 - 노래", "가수") };
            var back = PlaylistFile.Parse(PlaylistFile.Serialize(tracks, PlaylistFormat.M3u), @"C:\", PlaylistFormat.M3u);
            Eq(3, back.Count);
            Eq("가수", back[0].Artist);
            Check(back[0].Title.StartsWith("제목") && back[0].Title.EndsWith("둘째 줄") && !back[0].Title.Contains("\n"), back[0].Title);
            Eq(null, back[1].Artist);
            Eq("A - B", back[1].Title);
            Eq("가수 - 노래", back[2].DisplayTitle);
        }

        static void 유니코드_파일_읽기()
        {
            foreach (var e in new[] { Encoding.Unicode, Encoding.BigEndianUnicode, new UTF8Encoding(true) })
                Eq("[00:01.00]가사", TextDecoding.DecodeFile(e.GetPreamble().Concat(e.GetBytes("[00:01.00]가사")).ToArray()), e.WebName);
        }

        static void 이름과_제목의_특이한_글자()
        {
            string broken = "잘린 " + "😀".Substring(0, 1);
            DownloadText.CleanTitle(broken);
            DownloadText.Sanitize(broken);
            Eq("हिन्दी गाना", DownloadText.CleanTitle("हिन्दी गाना"), "결합 모음");
            Eq("밤편지", DownloadText.CleanTitle("[MV] 밤편지"));
            Eq("MV", DownloadText.CleanTitle("[MV]"), "말머리뿐인 제목");
            Eq("hidden", DownloadText.Sanitize("...hidden"));
            string cut = DownloadText.Sanitize(string.Concat(Enumerable.Repeat("😀", 300)));
            Eq(cut, Util.FixSurrogates(cut), "이모지 가운데서 자르지 않음");
            Eq("125:07", TimeFormat.Clock(125 * 60 + 7));
        }

        static void 유튜브가_아닌_주소()
        {
            Eq(((string)null, (string)null), DownloadText.VideoAndList("https://example.com/watch?v=AAAAAAAAAAA&list=PL1"));
            Eq("AAAAAAAAAAA", DownloadText.VideoAndList("https://www.youtube-nocookie.com/embed/AAAAAAAAAAA").Video);
            Check(DownloadText.IsOffline("ERROR: [youtube] x: Unable to download API page: Failed to resolve 'www.youtube.com' ([Errno 11001] getaddrinfo failed)"), "인터넷 끊김");
            Check(!DownloadText.IsOffline("ERROR: [youtube] x: Video unavailable"), "영상 문제");
        }

        static void 명령줄_따옴표()
        {
            Eq("'a''b'", Util.PsQuote("a'b"));
            Eq("'a\u2019\u2019b'", Util.PsQuote("a\u2019b"));
        }

        static void 폴더_훑기()
        {
            InTempDir(dir =>
            {
                Directory.CreateDirectory(Path.Combine(dir, "안", "더 안"));
                File.WriteAllText(Path.Combine(dir, "1.mp3"), "");
                File.WriteAllText(Path.Combine(dir, "안", "더 안", "2.mp3"), "");
                Seq(new[] { "1.mp3", "2.mp3" }, Util.FilesUnder(dir).Select(f => f.Name).OrderBy(n => n));
                Eq(0, Util.FilesUnder(Path.Combine(dir, "없음")).Count);
            });
        }

        static void 잇달아_누른_횟수()
        {
            var run = new ClickRun();
            var at = new DateTime(2026, 1, 1);
            Eq(1, run.Press("next", at, 500));
            Eq(2, run.Press("next", at.AddMilliseconds(400), 500));
            Eq(3, run.Press("next", at.AddMilliseconds(800), 500));
            Eq(1, run.Press("prev", at.AddMilliseconds(900), 500));
            Eq(1, run.Press("prev", at.AddMilliseconds(2000), 500));
        }

        static void 받는_동안_앨범_폴더가_바뀜()
        {
            InTempDir(dir =>
            {
                foreach (var n in new[] { "01 - 가.mp3", "02 - 나.mp3", "03 - 다.mp3" }) Song(dir, n, n, "가수");
                var album = new AlbumBuilder(null, null, dir, 2);
                var fresh = album.NextPath("새 곡", 0);
                Song(Path.GetDirectoryName(fresh), Path.GetFileName(fresh), "새 곡", "가수");
                File.Delete(Path.Combine(dir, "01 - 가.mp3"));
                Song(dir, "04 - 라.mp3", "라", "가수");
                album.Finish(_ => { });
                Seq(new[] { "01 - 나.mp3", "02 - 새 곡.mp3", "03 - 다.mp3", "04 - 라.mp3" }, Names(dir));
            });
        }

        static void 거절된_기록만_버림()
        {
            var q = Enumerable.Range(0, 4).Select(i => new Dictionary<string, string> { ["track"] = "곡", ["timestamp"] = i.ToString() }).ToList();
            Seq(new[] { "2", "3" }, Scrobble.Remove(q.Take(2), q.Skip(1)).Select(d => d["timestamp"]));
            Check(new[] { 4, 9, 10, 13, 14, 26 }.All(c => Scrobble.RefusalOf(c) == Scrobble.Refusal.Reconnect), "다시 연결");
            Eq(Scrobble.Refusal.Drop, Scrobble.RefusalOf(6));
            foreach (int c in new[] { 11, 29, -1 }) Eq(Scrobble.Refusal.Retry, Scrobble.RefusalOf(c));
        }

        static void 화면_밖_창을_끌어옴()
        {
            var screens = new[] { new System.Drawing.RectangleF(0, 0, 1000, 800) };
            Check(Snap.Reachable(new System.Drawing.RectangleF(100, 700, 275, 116), 14, screens), "제목줄이 보임");
            // 제목줄은 위쪽이므로 아래만 화면에 걸친 창은 잡을 수 없음
            var above = new System.Drawing.RectangleF(100, -96, 275, 116);
            Check(!Snap.Reachable(above, 14, screens), "제목줄이 가려짐");
            Eq(new System.Drawing.SizeF(0, 96), Snap.PullIn(above, screens));
            Eq(new System.Drawing.SizeF(-1275, -100), Snap.PullIn(new System.Drawing.RectangleF(2000, 100, 275, 1000), screens), "화면보다 큰 창");
        }

        static void 같은_이름의_테마()
        {
            var builtIns = Theme.BuiltIns.ToList();
            var skin = builtIns[1].Clone();
            skin.Name = builtIns[0].Name;
            var first = Theme.Unique(skin, builtIns);
            Eq(builtIns[0].Name + " (2)", first.Name);
            var saved = builtIns.Concat(new[] { Theme.FromJson(first.ToJson()) }).ToList();
            Eq(first.Name, Theme.Unique(skin, saved).Name, "다시 가져옴");
            skin.Body = skin.Display;
            Eq(builtIns[0].Name + " (3)", Theme.Unique(skin, saved).Name);
        }

        static void 자료_폴더_옮기기()
        {
            InTempDir(root =>
            {
                string old = Path.Combine(root, "SoriAmp"), now = Path.Combine(root, "mallang-soriamp");
                Eq(now, DataFolder.Current(root), "옛 자료 없음");
                Directory.CreateDirectory(Path.Combine(old, "Themes"));
                Directory.CreateDirectory(now);
                Directory.CreateDirectory(Path.Combine(root, ".mallang-soriamp-copying"));
                File.WriteAllText(Path.Combine(old, "settings.json"), "{}");
                File.WriteAllText(Path.Combine(old, "Themes", "a.json"), "스킨");
                Eq(old, DataFolder.Current(root), "아직 옮기지 않음");
                // 다른 프로그램이 잡고 있어 읽을 수 없으면 옛 폴더를 계속 씀
                bool failed = false;
                using (File.Open(Path.Combine(old, "settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
                    try { DataFolder.Migrate(root); } catch (IOException) { failed = true; }
                Check(failed && DataFolder.Current(root) == old, "실패");
                DataFolder.Migrate(root);
                Eq(now, DataFolder.Current(root), "옮김");
                Eq("스킨", File.ReadAllText(Path.Combine(now, "Themes", "a.json")));
                Check(File.Exists(Path.Combine(old, "settings.json")), "옛 자료 보존");
                Eq(2, Directory.GetDirectories(root).Length, "남은 임시 폴더 없음");
                File.WriteAllText(Path.Combine(now, "settings.json"), "새 설정");
                DataFolder.Migrate(root);
                Eq("새 설정", File.ReadAllText(Path.Combine(now, "settings.json")), "새 폴더에 자료가 있음");
            });
        }

        static void 비켜_둔_파일만_지움()
        {
            InTempDir(dir =>
            {
                string P(string n) => Path.Combine(dir, n);
                foreach (var n in new[] { "Hossam SoriAmp.exe", "a.ttf", "일기.txt" }) File.WriteAllText(P(n), "");
                Check(SetAside.IsOurs(SetAside.NameFor(P("Hossam SoriAmp.exe"))), "새 이름");
                Check(SetAside.IsOurs(P("Hossam SoriAmp.exe.old")) && SetAside.IsOurs(P("a.ttf.old")), "0.5.3까지의 이름");
                Check(!SetAside.IsOurs(P("일기.txt.old")) && !SetAside.IsOurs(P("일기.old")) && !SetAside.IsOurs(P("b.ttf.old")), "사용자 파일");
            });
        }
    }
}
