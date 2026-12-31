using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using SoriAmp.Core;

namespace SoriAmp.Tests
{
    // 테스트 프레임워크 없이 도는 콘솔 테스트. Mac 판 CoreTests.swift를 옮기고 Windows 전용 부분을 더함
    static partial class CoreTests
    {
        static int failed;
        static int passed;

        static int Main()
        {
            Console.OutputEncoding = Encoding.UTF8;
            var tests = new (string Name, Action Run)[]
            {
                // PlaylistTests
                ("다음곡_반복꺼짐이면_끝에서_멈춤", 다음곡_반복꺼짐이면_끝에서_멈춤),
                ("셔플은_모든곡을_한번씩_재생", 셔플은_모든곡을_한번씩_재생),
                ("셔플에서_미리_본_다음곡이_그대로_나옴", 셔플에서_미리_본_다음곡이_그대로_나옴),
                ("정렬해도_현재곡과_선택이_유지됨", 정렬해도_현재곡과_선택이_유지됨),
                ("선택한곡_옮기기는_목록끝을_넘지않음", 선택한곡_옮기기는_목록끝을_넘지않음),
                ("크롭과_선택삭제", 크롭과_선택삭제),
                // PlaylistFileTests
                ("유튜브_챕터를_곡으로_나눔", 유튜브_챕터를_곡으로_나눔),
                ("저장했다_읽어도_가수가_두번_붙지_않음", 저장했다_읽어도_가수가_두번_붙지_않음),
                ("m3u_읽기_쓰기", m3u_읽기_쓰기),
                ("pls_상대경로", pls_상대경로),
                ("유튜브_주소_구분", 유튜브_주소_구분),
                // EQTests
                ("eqf_왕복", eqf_왕복),
                ("헤드룸은_최대증폭만큼_낮춤", 헤드룸은_최대증폭만큼_낮춤),
                // ID3Tests
                ("태그쓰고_다시읽기_한글", 태그쓰고_다시읽기_한글),
                ("앨범그림_프레임은_보존", 앨범그림_프레임은_보존),
                ("v1_CP949_한글", v1_CP949_한글),
                // SnapTests
                ("가까운_가장자리에_붙음", 가까운_가장자리에_붙음),
                ("붙어있는_창_묶음", 붙어있는_창_묶음),
                ("숨긴_창은_따라오지만_보이는_창을_잇지_않음", 숨긴_창은_따라오지만_보이는_창을_잇지_않음),
                ("화면_밖이_된_창은_겹치지_않는_자리에_놓음", 화면_밖이_된_창은_겹치지_않는_자리에_놓음),
                // GitHubRefusalTests
                ("조회_한도를_넘으면_까닭과_다시_할_시각을_알림", 조회_한도를_넘으면_까닭과_다시_할_시각을_알림),
                ("한도가_아닌_거절은_한도라고_하지_않음", 한도가_아닌_거절은_한도라고_하지_않음),
                ("끝_주소에서_최신_릴리스를_읽음", 끝_주소에서_최신_릴리스를_읽음),
                // ThemeTests
                ("내장테마_10개_시각화색_24개", 내장테마_10개_시각화색_24개),
                ("pledit와_viscolor로_테마만들기", pledit와_viscolor로_테마만들기),
                ("시간표시", 시간표시),
                // SpectrumTests
                ("사인파는_해당대역이_가장큼", 사인파는_해당대역이_가장큼),
                // ChecksumTests, AppVersionTests
                ("picksHashForNamedFile", picksHashForNamedFile),
                ("comparesVersions", comparesVersions),
                // LyricsTests
                ("lrc_시간순_정렬과_정보태그_무시", lrc_시간순_정렬과_정보태그_무시),
                ("lrc_offset은_가사를_앞당김", lrc_offset은_가사를_앞당김),
                ("시간없는_가사는_일반가사", 시간없는_가사는_일반가사),
                // ReplayGainTests
                ("값_읽기", 값_읽기),
                ("음량은_줄이기만_함", 음량은_줄이기만_함),
                ("id3_TXXX와_USLT", id3_TXXX와_USLT),
                // ScrobbleTests
                ("기록_기준", 기록_기준),
                ("서명은_format을_빼고_이름순", 서명은_format을_빼고_이름순),
                // AlbumTests
                ("붙어있는_같은앨범이_한구간", 붙어있는_같은앨범이_한구간),
                ("셔플은_앨범안에서만_섞고_앨범순서대로", 셔플은_앨범안에서만_섞고_앨범순서대로),
                ("다음_이전_앨범", 다음_이전_앨범),
                ("m3u에_앨범이_저장됨", m3u에_앨범이_저장됨),
                // Windows 전용
                ("윈도우_경로_해석", 윈도우_경로_해석),
                ("곡_종류와_파일이름", 곡_종류와_파일이름),
                ("테마_JSON_왕복", 테마_JSON_왕복),
                ("EQ_사전_왕복", EQ_사전_왕복),
                ("앨범그림_읽기", 앨범그림_읽기),
                ("무음은_모두_0", 무음은_모두_0),
                ("재생목록_파일_쓰고_읽기", 재생목록_파일_쓰고_읽기),
                ("유튜브_목록_JSON", 유튜브_목록_JSON),
                ("파일_텍스트_인코딩", 파일_텍스트_인코딩),
                ("탐색기_순서_정렬", 탐색기_순서_정렬),
                // 유튜브 받기(이름 정리·챕터·태그 글자 처리)
                ("받기_제목_정리", 받기_제목_정리),
                ("받기_챕터_정리와_가수_나누기", 받기_챕터_정리와_가수_나누기),
                ("받기_챕터_목록_읽기", 받기_챕터_목록_읽기),
                ("받기_곡정보", 받기_곡정보),
                ("받기_주소", 받기_주소),
                ("받기_앨범_번호와_태그_바꾸기", 받기_앨범_번호와_태그_바꾸기),
                // AI 프로그램에 MCP 등록
                ("MCP_클로드_상태", MCP_클로드_상태),
                ("MCP_코덱스_상태", MCP_코덱스_상태),
                ("MCP_앞선_판의_등록", MCP_앞선_판의_등록),
                ("MCP_옛_등록이_있는_Orca_계정만_찾음", MCP_옛_등록이_있는_Orca_계정만_찾음),
                ("MCP_등록_명령", MCP_등록_명령),
                ("MCP_실행파일_찾기와_임시위치", MCP_실행파일_찾기와_임시위치),
                // 불편한 점 보내기(FeedbackTests.cs)
                ("상태파일은_깨지면_앞의_것을_읽음", 상태파일은_깨지면_앞의_것을_읽음),
                ("파일을_옮기다_실패하면_되돌림", 파일을_옮기다_실패하면_되돌림),
                ("앨범에_끼워_넣기", 앨범에_끼워_넣기),
                ("앨범에_넣지_못하면_그대로_둠", 앨범에_넣지_못하면_그대로_둠),
                ("배율을_거듭_바꿔도_붙은_창이_벌어지지_않음", 배율을_거듭_바꿔도_붙은_창이_벌어지지_않음),
                ("바탕_위의_글자가_읽힘", 바탕_위의_글자가_읽힘),
                ("앨범에_전혀_넣지_못하면_새_곡을_저장_폴더에_남김", 앨범에_전혀_넣지_못하면_새_곡을_저장_폴더에_남김),
                ("같은_곡_판정은_좁게", 같은_곡_판정은_좁게),
                ("태그를_고쳐도_다른_정보가_남음", 태그를_고쳐도_다른_정보가_남음),
                ("재생하던_곡을_지워도_자리를_지킴", 재생하던_곡을_지워도_자리를_지킴),
                ("재생목록에_가수와_한줄_제목이_남음", 재생목록에_가수와_한줄_제목이_남음),
                ("유니코드_파일_읽기", 유니코드_파일_읽기),
                ("이름과_제목의_특이한_글자", 이름과_제목의_특이한_글자),
                ("유튜브가_아닌_주소", 유튜브가_아닌_주소),
                ("명령줄_따옴표", 명령줄_따옴표),
                ("폴더_훑기", 폴더_훑기),
                ("잇달아_누른_횟수", 잇달아_누른_횟수),
                ("받는_동안_앨범_폴더가_바뀜", 받는_동안_앨범_폴더가_바뀜),
                ("거절된_기록만_버림", 거절된_기록만_버림),
                ("화면_밖_창을_끌어옴", 화면_밖_창을_끌어옴),
                ("같은_이름의_테마", 같은_이름의_테마),
                ("자료_폴더_옮기기", 자료_폴더_옮기기),
                ("비켜_둔_파일만_지움", 비켜_둔_파일만_지움),

                ("보내기_처음이면_로그인하고_이어서_등록함", 보내기_처음이면_로그인하고_이어서_등록함),
                ("보내기_로그인이_거절되면_까닭을_알리고_글을_남김", 보내기_로그인이_거절되면_까닭을_알리고_글을_남김),
                ("보내기_로그인_중_잠깐_끊겨도_이어_감", 보내기_로그인_중_잠깐_끊겨도_이어_감),
                ("보내기_로그인까지만_취소할_수_있음", 보내기_로그인까지만_취소할_수_있음),
                ("보내기_만료된_토큰은_둘_다_바꿈", 보내기_만료된_토큰은_둘_다_바꿈),
                ("보내기_갱신을_거절당하면_다시_로그인하고_끊기면_로그인을_남김", 보내기_갱신을_거절당하면_다시_로그인하고_끊기면_로그인을_남김),
                ("보내기_저장소를_못쓰면_켜져_있는_동안만_기억함", 보내기_저장소를_못쓰면_켜져_있는_동안만_기억함),
                ("보내기_토큰을_받지_않으면_한번만_다시_로그인함", 보내기_토큰을_받지_않으면_한번만_다시_로그인함),
                ("보내기_확실한_실패는_까닭을_알리고_앞선_의심을_지우지_않음", 보내기_확실한_실패는_까닭을_알리고_앞선_의심을_지우지_않음),
                ("보내기_결과를_모르면_표시하고_다시_보내지_않음", 보내기_결과를_모르면_표시하고_다시_보내지_않음),
            };
            foreach (var (name, run) in tests)
            {
                try
                {
                    run();
                    passed++;
                    Console.WriteLine("PASS " + name);
                }
                catch (Exception e)
                {
                    failed++;
                    Console.WriteLine("FAIL " + name + ": " + e.Message);
                }
            }
            Console.WriteLine($"{passed} passed, {failed} failed, {tests.Length} total");
            return failed > 0 ? 1 : 0;
        }

        // 검사 도구

        static void Check(bool ok, string what = "조건")
        {
            if (!ok) throw new Exception(what + " 실패");
        }

        static void Eq<T>(T expected, T actual, string what = "값")
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new Exception($"{what}: 기대 {Show(expected)}, 실제 {Show(actual)}");
        }

        static void Seq<T>(IEnumerable<T> expected, IEnumerable<T> actual, string what = "목록")
        {
            if (!expected.SequenceEqual(actual))
                throw new Exception($"{what}: 기대 [{string.Join(", ", expected.Select(Show))}], 실제 [{string.Join(", ", actual.Select(Show))}]");
        }

        static string Show<T>(T v) => v == null ? "null" : v.ToString();

        static List<Track> MakeTracks(int n) =>
            Enumerable.Range(0, n).Select(i => new Track($@"C:\music\{i}.mp3", title: "곡" + i, duration: 60)).ToList();

        // PlaylistTests

        static void 다음곡_반복꺼짐이면_끝에서_멈춤()
        {
            var p = new Playlist(MakeTracks(3));
            p.CurrentIndex = 2;
            Eq(null, p.NextIndex(false, false));
            Eq(0, p.NextIndex(false, true));
            p.CurrentIndex = 0;
            Eq(2, p.PreviousIndex(false, true));
        }

        static void 셔플은_모든곡을_한번씩_재생()
        {
            var p = new Playlist(MakeTracks(10));
            p.CurrentIndex = 0;
            p.ResetShuffle();
            var seen = new HashSet<int> { 0 };
            while (p.NextIndex(true, false) is int i)
            {
                Check(!seen.Contains(i), "같은 곡 두 번");
                seen.Add(i);
                p.CurrentIndex = i;
            }
            Eq(10, seen.Count);
        }

        static void 셔플에서_미리_본_다음곡이_그대로_나옴()
        {
            var p = new Playlist(MakeTracks(4));
            p.CurrentIndex = 0;
            p.ResetShuffle();
            // 세 바퀴를 돌며 순서가 새로 섞이는 자리까지 봄
            for (int k = 0; k < 12; k++)
            {
                var peeked = p.PeekNextIndex(true, true);
                Eq(peeked, p.PeekNextIndex(true, true));
                Check(peeked != p.CurrentIndex, "같은 곡이 이어짐");
                Eq(peeked, p.NextIndex(true, true));
                p.CurrentIndex = peeked;
            }
        }

        static void 정렬해도_현재곡과_선택이_유지됨()
        {
            var p = new Playlist(MakeTracks(5));
            var current = p.Tracks[3].Id;
            p.CurrentID = current;
            p.Selection = new HashSet<Guid> { p.Tracks[1].Id };
            p.Reverse();
            Eq(current, p.CurrentTrack?.Id);
            Seq(new[] { 3 }, p.SelectedIndices);
        }

        static void 선택한곡_옮기기는_목록끝을_넘지않음()
        {
            var p = new Playlist(MakeTracks(5));
            p.Selection = new HashSet<Guid> { p.Tracks[0].Id, p.Tracks[1].Id };
            var moved = p.MoveSelected(10);
            Eq(3, moved);
            Seq(new[] { "곡2", "곡3", "곡4", "곡0", "곡1" }, p.Tracks.Select(t => t.Title));
        }

        static void 크롭과_선택삭제()
        {
            var p = new Playlist(MakeTracks(4));
            p.Selection = new HashSet<Guid> { p.Tracks[1].Id, p.Tracks[2].Id };
            p.Crop();
            Seq(new[] { "곡1", "곡2" }, p.Tracks.Select(t => t.Title));
            p.Selection = new HashSet<Guid> { p.Tracks[0].Id };
            p.RemoveSelected();
            Seq(new[] { "곡2" }, p.Tracks.Select(t => t.Title));
        }

        // PlaylistFileTests

        static void 유튜브_챕터를_곡으로_나눔()
        {
            const string url = "https://www.youtube.com/watch?v=abc";
            var info = new MediaInfo { Title = "AC/DC 모음", Uploader = "채널", Duration = 300 };
            info.Chapters.Add(new Chapter(0, 100.5, "1. 가수A - 노래1"));
            info.Chapters.Add(new Chapter(100.5, 200, "2. 가수B - 노래2"));
            info.Chapters.Add(new Chapter(200, null, "3. 가수A - 노래3"));
            var list = YouTube.ChapterTracks(url, info);
            Seq(new[] { "노래1", "노래2", "노래3" }, list.Select(t => t.Title));
            Seq(new[] { "가수A", "가수B", "가수A" }, list.Select(t => t.Artist));
            Seq(new double?[] { 100.5, 99.5, 100 }, list.Select(t => t.Duration));
            Eq("AC／DC 모음", list[0].GroupName);
            Check(list[0].ContinuesInto(list[1]), "바로 다음 챕터");
            Check(!list[0].ContinuesInto(list[2]), "떨어진 챕터");
            info.Chapters.RemoveRange(1, 2);
            Eq(0, YouTube.ChapterTracks(url, info).Count);

            foreach (var format in new[] { PlaylistFormat.M3u, PlaylistFormat.Pls })
            {
                var back = PlaylistFile.Parse(PlaylistFile.Serialize(list, format), @"C:\", format);
                Seq(new[] { 0, 100.5, 200 }, back.Select(t => t.Start));
                Seq(new double?[] { 100.5, 200, 300 }, back.Select(t => t.End));
                Seq(new double?[] { 100.5, 99.5, 100 }, back.Select(t => t.Duration));
                Seq(list.Select(t => t.DisplayTitle), back.Select(t => t.DisplayTitle));
                if (format == PlaylistFormat.M3u) Seq(list.Select(t => t.Artist), back.Select(t => t.Artist));
            }
        }

        static void 저장했다_읽어도_가수가_두번_붙지_않음()
        {
            const string url = "https://www.youtube.com/watch?v=abc";
            var text = PlaylistFile.Serialize(new[] { new Track(url, title: "노래", artist: "가수") }, PlaylistFormat.M3u);
            var t = PlaylistFile.Parse(text, @"C:\", PlaylistFormat.M3u)[0];
            t.Artist = "가수";
            Eq("가수 - 노래", t.DisplayTitle);
            var doubled = "#EXTINF:1,가수 - 가수 - 가수 - 노래\n" + url + "\n";
            Eq("가수 - 노래", PlaylistFile.Parse(doubled, @"C:\", PlaylistFormat.M3u)[0].Title);
        }

        static void m3u_읽기_쓰기()
        {
            var original = new[]
            {
                new Track(@"C:\a\노래.mp3", title: "노래", duration: 125),
                new Track("https://ice1.somafm.com/groovesalad-128-mp3", title: "라디오"),
            };
            var text = PlaylistFile.Serialize(original, PlaylistFormat.M3u);
            var parsed = PlaylistFile.Parse(text, @"C:\", PlaylistFormat.M3u);
            Seq(original.Select(t => t.Location), parsed.Select(t => t.Location));
            Eq(125.0, parsed[0].Duration);
            Eq(TrackSource.Radio, parsed[1].Source);
        }

        static void pls_상대경로()
        {
            var text = "[playlist]\nFile1=sub\\b.mp3\nTitle1=비\nLength1=30\nFile2=http://x.com/stream\nNumberOfEntries=2\n";
            var parsed = PlaylistFile.Parse(text, @"C:\music", PlaylistFormat.Pls);
            Eq(2, parsed.Count);
            Eq(@"C:\music\sub\b.mp3", parsed[0].Location);
            Eq("비", parsed[0].Title);
            Eq(30.0, parsed[0].Duration);
            Eq("http://x.com/stream", parsed[1].Location);
        }

        static void 유튜브_주소_구분()
        {
            Check(YouTube.IsYouTubeURL("https://youtu.be/abc"), "youtu.be");
            Check(YouTube.IsPlaylistURL("https://www.youtube.com/playlist?list=PL1"), "재생목록");
            Check(YouTube.IsPlaylistURL("https://www.youtube.com/watch?v=a&list=PL1"), "영상+목록");
            Check(YouTube.IsPlaylistURL("https://youtu.be/abc?list=PL1"), "짧은 주소+목록");
            Check(YouTube.IsPlaylistURL("https://www.youtube.com/watch?v=a&list=RDa"), "자동 믹스");
            Check(!YouTube.IsPlaylistURL("https://www.youtube.com/watch?v=a&list=LL"), "개인 목록은 영상 하나");
            Check(!YouTube.IsPlaylistURL("https://www.youtube.com/watch?v=a"), "영상 하나");
            Eq(TrackSource.YouTube, new Track("https://music.youtube.com/watch?v=a").Source);
        }

        // EQTests

        static void eqf_왕복()
        {
            var p = new EQPreset("테스트", -3.8, new double[] { 12, -12, 0, 3.8, 0, 0, 0, 0, 0, 0 });
            var back = EQFFile.Parse(EQFFile.Serialize(new[] { p }));
            Eq(1, back.Count);
            Eq("테스트", back[0].Name);
            Check(Math.Abs(back[0].Bands[0] - 12) < 0.01, "밴드0");
            Check(Math.Abs(back[0].Bands[1] + 12) < 0.01, "밴드1");
            Check(Math.Abs(back[0].Preamp + 3.8) < 0.4, "프리앰프");
        }

        static void 헤드룸은_최대증폭만큼_낮춤()
        {
            Eq(-6.0, new EQPreset("", bands: new double[] { 3, 6, -2 }).HeadroomPreamp);
            Eq(0.0, EQPreset.Flat.HeadroomPreamp);
        }

        // ID3Tests

        static string TempMP3(byte[] bytes)
        {
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".mp3");
            File.WriteAllBytes(path, bytes);
            return path;
        }

        static void 태그쓰고_다시읽기_한글()
        {
            var audio = new byte[] { 0xFF, 0xFB, 0x90, 0x00 }.Concat(Enumerable.Repeat((byte)0x11, 400)).ToArray();
            var path = TempMP3(audio);
            try
            {
                var info = new TagInfo { Title = "소리 테스트", Artist = "아티스트", Album = "앨범", Year = "2001", Comment = "메모", Track = "7" };
                ID3.Write(info, path);
                var back = ID3.Read(path);
                Eq("소리 테스트", back?.Title);
                Eq("아티스트", back?.Artist);
                Eq("메모", back?.Comment);
                Eq("7", back?.Track);
                // 오디오 데이터는 그대로 남아야 함
                var data = File.ReadAllBytes(path);
                Seq(audio, data.Skip(data.Length - audio.Length));
            }
            finally { File.Delete(path); }
        }

        // APIC 프레임 하나만 있는 2.3 태그
        static readonly byte[] Apic = { 0, 0x69, 0x6D, 0x61, 0x67, 0x65, 0x2F, 0x6A, 0x70, 0x67, 0, 3, 0, 1, 2, 3 };

        static byte[] ApicTag()
        {
            var frame = Encoding.ASCII.GetBytes("APIC").Concat(ID3.ToBE32(Apic.Length)).Concat(new byte[] { 0, 0 }).Concat(Apic)
                .Concat(new byte[10]).ToArray();
            return new byte[] { 0x49, 0x44, 0x33, 3, 0, 0 }.Concat(ID3.ToSyncsafe(frame.Length)).Concat(frame).ToArray();
        }

        static void 앨범그림_프레임은_보존()
        {
            var path = TempMP3(ApicTag().Concat(new byte[] { 0xFF, 0xFB, 0x90, 0x00 }).ToArray());
            try
            {
                ID3.Write(new TagInfo { Title = "새 제목" }, path);
                var parsed = ID3.ReadV2(File.ReadAllBytes(path));
                Check(parsed?.Frames.Any(f => f.Id == "APIC" && f.Content.SequenceEqual(Apic)) == true, "APIC 보존");
                Eq("새 제목", parsed?.Info.Title);
            }
            finally { File.Delete(path); }
        }

        static void v1_CP949_한글()
        {
            var v1 = new byte[128];
            v1[0] = 0x54; v1[1] = 0x41; v1[2] = 0x47;
            var name = TextDecoding.Cp949.GetBytes("가요");
            for (int i = 0; i < name.Length; i++) v1[3 + i] = name[i];
            v1[127] = 13;
            var info = ID3.ReadV1(v1);
            Eq("가요", info?.Title);
            Eq("Pop", info?.Genre);
        }

        // SnapTests

        static void 가까운_가장자리에_붙음()
        {
            var target = new RectangleF(0, 0, 100, 50);
            var moving = new RectangleF(105, 3, 100, 50);
            var d = Snap.Offset(moving, new[] { target }, new RectangleF[0], 10);
            Eq(-5f, d.Width);
            Eq(-3f, d.Height);
        }

        static void 붙어있는_창_묶음()
        {
            var rects = new[]
            {
                new RectangleF(0, 100, 100, 50),
                new RectangleF(0, 50, 100, 50),
                new RectangleF(0, 0, 100, 50),
                new RectangleF(500, 0, 100, 50),
            };
            Check(Snap.Connected(0, rects, new int[0]).SetEquals(new[] { 0, 1, 2 }), "묶음");
        }

        static void 숨긴_창은_따라오지만_보이는_창을_잇지_않음()
        {
            var rects = new[] { new RectangleF(0, 0, 100, 50), new RectangleF(0, 50, 100, 50), new RectangleF(0, 100, 100, 50) };
            Check(Snap.Connected(0, rects, new[] { 2 }).SetEquals(new[] { 0, 1, 2 }), "맨 아래 창을 숨김");
            Check(Snap.Connected(0, rects, new[] { 1 }).SetEquals(new[] { 0, 1 }), "가운데 창을 숨김");
            Check(Snap.Connected(0, rects, new[] { 1, 2 }).SetEquals(new[] { 0, 1, 2 }), "둘 다 숨김");
        }

        static void 화면_밖이_된_창은_겹치지_않는_자리에_놓음()
        {
            var screens = new[] { new RectangleF(0, 0, 1000, 600) };
            var size = new SizeF(200, 100);
            // 아래에 자리가 있으면 바로 아래
            var high = new RectangleF(300, 100, 200, 100);
            Check(Snap.FreeSpot(size, new[] { high }, screens) == new RectangleF(300, 200, 200, 100), "바로 아래");
            // 화면 맨 아래에 붙어 있고 위는 다른 창이 있으면 오른쪽
            var low = new RectangleF(300, 500, 200, 100);
            var above = new RectangleF(300, 400, 200, 100);
            Check(Snap.FreeSpot(size, new[] { low, above }, screens) == new RectangleF(500, 500, 200, 100), "오른쪽");
            Check(Snap.FreeSpot(new SizeF(900, 550), new[] { low }, screens) == null, "들어갈 자리가 없음");
        }

        // GitHubRefusalTests

        static string Refusal(int status, string remaining = null, string reset = null) =>
            GitHubRefusal.Text(status, DateTimeOffset.FromUnixTimeSeconds(0),
                name => name == "X-RateLimit-Remaining" ? remaining : name == "X-RateLimit-Reset" ? reset : null);

        static void 조회_한도를_넘으면_까닭과_다시_할_시각을_알림()
        {
            string s = Refusal(403, "0", "55200");  // 15:20
            Check(s.Contains("조회 한도를 넘었습니다"), s);
            Check(s.Contains("오후 3:21 이후에"), s);
            Check(Refusal(429, "0").Contains("한 시간쯤 뒤에"), "시각을 모를 때");
        }

        static void 한도가_아닌_거절은_한도라고_하지_않음()
        {
            Check(!Refusal(403).Contains("한도"), "한도가 아닌 403");
            Check(Refusal(503).Contains("GitHub 서버에 문제"), "503");
            Eq("서버 응답 404", Refusal(404));
        }

        static void 끝_주소에서_최신_릴리스를_읽음()
        {
            Check(ReleasePage.TryRead("https://github.com/new/name/releases/tag/v1.2.3%2B4?a=b", out var page), "태그 주소");
            Eq("v1.2.3+4", page.Tag);
            Eq("https://github.com/new/name/releases/tag/v1.2.3%2B4", page.Address);
            Eq("https://github.com/new/name/releases/download/v1.2.3%2B4/a.zip", page.Asset("a.zip"));
            Check(ReleasePage.TryRead("https://github.com/a/b/releases", out page) && page == null, "릴리스가 없음");
            foreach (string s in new[] { "https://github.com/a/b/releases/latest", "https://github.com/a/b/releases/tag/", "https://github.com/login", "https://example.com/a/b/releases/tag/v1", "" })
                Check(!ReleasePage.TryRead(s, out _), "알 수 없음 " + s);
        }

        // ThemeTests

        static void 내장테마_10개_시각화색_24개()
        {
            Eq(10, Theme.BuiltIns.Count);
            Check(Theme.BuiltIns.All(t => t.Vis.Length == 24), "24색");
        }

        static void pledit와_viscolor로_테마만들기()
        {
            var pledit = "[Text]\nNormal=#112233\nCurrent=#FFFFFF\nNormalBG=#000000\nSelectedBG=#0000C6\n";
            var vis = "1,2,3, // a\n4,5,6\n";
            var t = WinampSkinColors.Theme("x", Theme.Base291, pledit, vis);
            Eq(RGB.ParseHex("#112233"), (RGB?)t.ListText);
            Eq(24, t.Vis.Length);
            Eq(RGB.FromBytes(4, 5, 6), t.Vis[1]);
            Eq(Theme.Base291.Vis[2], t.Vis[2]);
            // 원본 내장 테마는 바뀌지 않아야 함
            Eq("베이스 2.91", Theme.Base291.Name);
        }

        static void 시간표시()
        {
            Eq("2:05", TimeFormat.Short(125));
            Eq("1:02:05", TimeFormat.Long(3725));
            Eq("01:05", TimeFormat.Clock(65));
        }

        // SpectrumTests

        static float[] Sine(double hz, double sr, int n = 1024) =>
            Enumerable.Range(0, n).Select(i => (float)Math.Sin(2 * Math.PI * hz * i / sr) * 0.5f).ToArray();

        static void 사인파는_해당대역이_가장큼()
        {
            double sr = 44100;
            var bands = new SpectrumAnalyzer().Bands(Sine(1000, sr), 19, sr);
            int peak = Enumerable.Range(0, bands.Length).Aggregate((a, b) => bands[b] > bands[a] ? b : a);
            double f0 = 50 * Math.Pow(16000.0 / 50, peak / 19.0);
            double f1 = 50 * Math.Pow(16000.0 / 50, (peak + 1) / 19.0);
            Check(f0 <= 1100 && f1 >= 900, $"최고 대역 {f0:0}~{f1:0}Hz");
        }

        // ChecksumTests

        static void picksHashForNamedFile()
        {
            string a = new string('a', 64), b = new string('B', 64);
            var sums = $"{a}  yt-dlp\n{b}  yt-dlp_macos\n";
            Eq(b.ToLowerInvariant(), Checksum.Expected(sums, "yt-dlp_macos"));
            Eq(a, Checksum.Expected($"{a} *deno.zip", "deno.zip"));
            Eq(null, Checksum.Expected(sums, "없는파일"));
            // Windows용 deno 체크섬: PowerShell Get-FileHash 목록 형식
            string listed = "\r\nAlgorithm : SHA256\r\nHash      : " + b + "\r\nPath      : C:\\a\\deno\\target\\release\\deno-x86_64-pc-windows-msvc.zip\r\n\r\n";
            Eq(b.ToLowerInvariant(), Checksum.Expected(listed, "deno-x86_64-pc-windows-msvc.zip"));
            Eq(null, Checksum.Expected(listed, "deno.zip"));
        }

        // AppVersionTests

        static void comparesVersions()
        {
            Check(AppVersion.IsNewer("v0.2.0", "0.1.9"), "0.2.0 > 0.1.9");
            Check(AppVersion.IsNewer("0.10.0", "0.9.9"), "0.10.0 > 0.9.9");
            Check(!AppVersion.IsNewer("v0.2", "0.2.0"), "0.2 == 0.2.0");
            Check(!AppVersion.IsNewer("0.1.0", "0.1.1"), "0.1.0 < 0.1.1");
        }

        // LyricsTests

        static void lrc_시간순_정렬과_정보태그_무시()
        {
            var text = "[ar:가수]\n[ti:제목]\n[00:12.50]둘째 줄\n[00:01.00][00:20]반복 줄\n[01:02:30]셋째 줄";
            var l = Lyrics.Parse(text);
            Check(l.IsSynced, "동기 가사");
            Seq(new[] { "반복 줄", "둘째 줄", "반복 줄", "셋째 줄" }, l.Lines.Select(x => x.Text));
            Seq(new[] { 1, 12.5, 20, 62.3 }, l.Lines.Select(x => x.Time ?? -1));
            Eq(null, l.IndexAt(0.5));
            Eq(1, l.IndexAt(13));
            Eq(3, l.IndexAt(999));
        }

        static void lrc_offset은_가사를_앞당김()
        {
            var l = Lyrics.Parse("[offset:500]\n[00:10.00]가");
            Eq(9.5, l.Lines.FirstOrDefault()?.Time);
        }

        static void 시간없는_가사는_일반가사()
        {
            var l = Lyrics.Parse("\n첫 줄\n\n둘째 줄\n");
            Check(!l.IsSynced, "일반 가사");
            Seq(new[] { "첫 줄", "", "둘째 줄" }, l.Lines.Select(x => x.Text));
            Eq(null, l.IndexAt(5));
        }

        // ReplayGainTests

        static void 값_읽기()
        {
            Eq(-6.54, ReplayGain.ParseGain("-6.54 dB"));
            Eq(1.2, ReplayGain.ParseGain("+1.20 dB"));
            Eq(-3.5, ReplayGain.ParseGain("\u22123,5 dB"));
            Eq(null, ReplayGain.ParseGain("없음"));
            var v = ReplayGain.Values(new Dictionary<string, string> { ["REPLAYGAIN_TRACK_GAIN"] = "-6 dB", ["replaygain_album_gain"] = "-4 dB" });
            Eq(new ReplayGainValues(-6, -4), v);
            Eq("album", ReplayGainMode.Album.ToKey());
            Eq(ReplayGainMode.Track, ReplayGain.FromKey("track"));
            Eq(null, ReplayGain.FromKey("이상한값"));
        }

        static void 음량은_줄이기만_함()
        {
            var v = new ReplayGainValues(-6.0206, 3);
            Check(Math.Abs(ReplayGain.Factor(v, ReplayGainMode.Track) - 0.5) < 0.001, "곡");
            Eq(1.0, ReplayGain.Factor(v, ReplayGainMode.Album));
            Eq(1.0, ReplayGain.Factor(v, ReplayGainMode.Off));
            Check(Math.Abs(ReplayGain.Factor(new ReplayGainValues(-6.0206), ReplayGainMode.Album) - 0.5) < 0.001, "앨범 없음");
        }

        static void id3_TXXX와_USLT()
        {
            ID3.RawFrame Frame(string id, byte[] body) => new ID3.RawFrame(id, new byte[] { 0, 0 }, body);
            var utf8 = new UTF8Encoding(false);
            var txxx = Frame("TXXX", new byte[] { 3 }.Concat(utf8.GetBytes("REPLAYGAIN_TRACK_GAIN")).Concat(new byte[] { 0 }).Concat(utf8.GetBytes("-7.10 dB")).ToArray());
            var uslt = Frame("USLT", new byte[] { 3 }.Concat(utf8.GetBytes("kor")).Concat(new byte[] { 0 }).Concat(utf8.GetBytes("[00:01.00]안녕\n")).ToArray());
            var e = ID3.Extras(new[] { txxx, uslt });
            Eq("-7.10 dB", e.UserText.TryGetValue("REPLAYGAIN_TRACK_GAIN", out var g) ? g : null);
            Eq("[00:01.00]안녕", e.Lyrics);
        }

        // ScrobbleTests

        static void 기록_기준()
        {
            Eq(null, Scrobble.Threshold(30));
            Eq(100.0, Scrobble.Threshold(200));
            Eq(240.0, Scrobble.Threshold(1000));
            Check(Scrobble.ShouldScrobble(200, 100), "100초");
            Check(!Scrobble.ShouldScrobble(200, 99), "99초");
        }

        static void 서명은_format을_빼고_이름순()
        {
            // md5("api_keyxxmethodauth.getTokensecret")
            var sig = Scrobble.Signature(new Dictionary<string, string> { ["method"] = "auth.getToken", ["api_key"] = "xx", ["format"] = "json" }, "secret");
            Eq("8b6693a590f6bfb08f0cdd6c71fedef3", sig);
            Eq(sig, Scrobble.Signature(new Dictionary<string, string> { ["api_key"] = "xx", ["method"] = "auth.getToken" }, "secret"));
            Eq("a=1%262&b=%EA%B0%80%20%EB%82%98", Scrobble.FormBody(new Dictionary<string, string> { ["b"] = "가 나", ["a"] = "1&2" }));
        }

        // AlbumTests

        // 앨범 A 3곡, 앨범 없는 곡 1, 앨범 B 2곡
        static Playlist AlbumList()
        {
            var a = Enumerable.Range(0, 3).Select(i => new Track($@"C:\m\A\{i}.mp3", group: @"C:\m\A"));
            var loose = new[] { new Track(@"C:\m\x.mp3") };
            var b = Enumerable.Range(0, 2).Select(i => new Track($@"C:\m\B\{i}.mp3", group: @"C:\m\B"));
            return new Playlist(a.Concat(loose).Concat(b));
        }

        static void 붙어있는_같은앨범이_한구간()
        {
            Seq(new[] { (0, 3), (3, 4), (4, 6) }, AlbumList().Albums);
            Eq("A", AlbumList().Tracks[0].GroupName);
        }

        static void 셔플은_앨범안에서만_섞고_앨범순서대로()
        {
            for (int k = 0; k < 20; k++)
            {
                var p = AlbumList();
                p.CurrentIndex = 0;
                var order = new List<int> { 0 };
                while (p.NextIndex(true, false) is int n)
                {
                    order.Add(n);
                    p.CurrentIndex = n;
                }
                Eq(6, order.Count);
                Check(new HashSet<int>(order.Take(3)).SetEquals(new[] { 0, 1, 2 }), "앨범 A");
                Eq(3, order[3]);
                Check(new HashSet<int>(order.Skip(4)).SetEquals(new[] { 4, 5 }), "앨범 B");
            }
        }

        static void 다음_이전_앨범()
        {
            var p = AlbumList();
            p.CurrentIndex = 1;
            Eq(3, p.NextAlbumIndex(false, false));
            p.CurrentIndex = 5;
            Eq(null, p.NextAlbumIndex(false, false));
            Eq(0, p.NextAlbumIndex(false, true));
            Eq(3, p.PreviousAlbumIndex(false, false));
            p.CurrentIndex = 0;
            Eq(4, p.PreviousAlbumIndex(false, true));
            Eq(3, p.NextAlbumIndex(true, false));
            p.CurrentIndex = 3;
            Check(new[] { 4, 5 }.Contains(p.NextAlbumIndex(true, false) ?? -1), "셔플 다음 앨범");
        }

        static void m3u에_앨범이_저장됨()
        {
            var text = PlaylistFile.Serialize(AlbumList().Tracks, PlaylistFormat.M3u);
            var back = PlaylistFile.Parse(text, @"C:\", PlaylistFormat.M3u);
            Seq(new[] { @"C:\m\A", @"C:\m\A", @"C:\m\A", null, @"C:\m\B", @"C:\m\B" }, back.Select(t => t.Group));
        }

        // Windows 전용

        static void 윈도우_경로_해석()
        {
            const string b = @"C:\music\list";
            Eq(@"D:\곡\a.mp3", PlaylistFile.Resolve(@"D:\곡\a.mp3", b));
            Eq(@"D:\곡\a.mp3", PlaylistFile.Resolve("D:/곡/a.mp3", b));
            Eq(@"\\server\share\a.mp3", PlaylistFile.Resolve(@"\\server\share\a.mp3", b));
            Eq(@"C:\music\a b.mp3", PlaylistFile.Resolve("file:///C:/music/a%20b.mp3", b));
            Eq(@"C:\music\x.mp3", PlaylistFile.Resolve(@"..\x.mp3", b));
            Eq(@"C:\music\x.mp3", PlaylistFile.Resolve("../x.mp3", b));
            Eq(@"C:\music\list\sub\y.mp3", PlaylistFile.Resolve(@"sub\y.mp3", b));
            Eq(@"C:\top\z.mp3", PlaylistFile.Resolve(@"\top\z.mp3", b));
            Eq("/Users/me/Music/a.mp3", PlaylistFile.Resolve("/Users/me/Music/a.mp3", b));
            Eq("HTTPS://x.com/a", PlaylistFile.Resolve("  HTTPS://x.com/a ", b));
            Eq(null, PlaylistFile.Resolve("   ", b));
            Eq(PlaylistFormat.Pls, PlaylistFormat.FromPath(@"C:\a\B.PLS"));
            Eq(PlaylistFormat.M3u, PlaylistFormat.FromPath(@"C:\a\b.m3u8"));
        }

        static void 곡_종류와_파일이름()
        {
            var f = new Track(@"C:\음악\가수 - 노래.MP3");
            Check(f.IsFile, "파일");
            Eq(TrackSource.File, f.Source);
            Eq("가수 - 노래", f.FileName);
            Eq("mp3", f.Extension);
            Eq("가수 - 노래", f.DisplayTitle);
            var r = new Track("HTTP://radio.example.com/stream", title: "곡", artist: "가수");
            Check(!r.IsFile, "인터넷");
            Eq(TrackSource.Radio, r.Source);
            Eq("", r.Extension);
            Eq("HTTP://radio.example.com/stream", r.FileName);
            Eq("가수 - 곡", r.DisplayTitle);
            var c = f.Clone();
            c.Title = "새 제목";
            Eq(f.Id, c.Id);
            Eq(null, f.Title);
            var p = new Playlist(new[] { f });
            p.Update(c);
            Eq("새 제목", p.Tracks[0].Title);
            Eq(null, new Track(@"C:\a.mp3").GroupName);
            Eq("앨범", new Track(@"C:\a.mp3", group: @"C:\음악\앨범\").GroupName);
        }

        static void 테마_JSON_왕복()
        {
            foreach (var t in Theme.BuiltIns)
            {
                var json = t.ToJson();
                var back = Theme.FromJson(json);
                // displayDim처럼 섞어 만든 색은 #RRGGBB로 저장하면서 반올림되므로 JSON끼리 비교함
                Eq(json, back.ToJson(), t.Name + " 왕복");
                Check(back.Equals(Theme.FromJson(json)), t.Name + " 같음");
            }
            Check(Theme.Base291.ToJson().Contains("\"displayDim\":\"#003100\""), "displayDim 키와 값");
            var custom = Theme.Bento.Clone();
            custom.InspiredBy = null;
            Check(!custom.ToJson().Contains("inspiredBy"), "nil 값은 적지 않음");
            Eq(null, Theme.FromJson(custom.ToJson()).InspiredBy);
            Check(Theme.Bento.InspiredBy != null, "Clone은 원본을 바꾸지 않음");
            try { Theme.FromJson("{\"name\":\"x\"}"); throw new Exception("빠진 값을 받아들임"); }
            catch (FormatException) { }
        }

        static void EQ_사전_왕복()
        {
            foreach (var p in EQPreset.BuiltIns)
            {
                var d = p.ToDict();
                Check(EQPreset.FromDict(d).Equals(p), p.Name);
            }
            // JavaScriptSerializer는 정수를 int, 소수를 decimal로 돌려줌
            var json = new System.Web.Script.Serialization.JavaScriptSerializer();
            var text = json.Serialize(new EQPreset("한글", -2.5, new double[] { 1, 2.5 }).ToDict());
            var back = EQPreset.FromDict((Dictionary<string, object>)json.DeserializeObject(text));
            Eq("한글", back.Name);
            Eq(-2.5, back.Preamp);
            Seq(new double[] { 1, 2.5, 0, 0, 0, 0, 0, 0, 0, 0 }, back.Bands);
            var copy = back.Clone();
            copy.Bands[0] = 9;
            Eq(1.0, back.Bands[0]);
        }

        static void 앨범그림_읽기()
        {
            var path = TempMP3(ApicTag().Concat(new byte[] { 0xFF, 0xFB, 0x90, 0x00 }).ToArray());
            try
            {
                Seq(new byte[] { 1, 2, 3 }, ID3.Picture(path) ?? new byte[0]);
            }
            finally { File.Delete(path); }

            // UTF-16 설명이 붙은 2.3 APIC, 2.2 PIC
            var wide = new byte[] { 1 }.Concat(Encoding.ASCII.GetBytes("image/png")).Concat(new byte[] { 0, 3, 0xFF, 0xFE, 0x41, 0, 0, 0, 9, 8 }).ToArray();
            Seq(new byte[] { 9, 8 }, ID3.PictureData(wide, false));
            var pic = new byte[] { 0 }.Concat(Encoding.ASCII.GetBytes("JPG")).Concat(new byte[] { 3, 0x61, 0, 7 }).ToArray();
            Seq(new byte[] { 7 }, ID3.PictureData(pic, true));

            var none = TempMP3(new byte[] { 0xFF, 0xFB, 0x90, 0x00 });
            try { Eq(null, ID3.Picture(none)); }
            finally { File.Delete(none); }
        }

        static void 무음은_모두_0()
        {
            var a = new SpectrumAnalyzer();
            Check(a.Bands(new float[1024], 19, 44100).All(x => x == 0), "무음 막대");
            Check(a.Magnitudes(new float[1024]).All(x => x == 0), "무음 크기");
            // 1kHz는 1024점 FFT에서 약 23.2번 칸. 같은 분석기를 다시 써도 결과가 같아야 함
            var m1 = a.Magnitudes(Sine(1000, 44100));
            var m2 = a.Magnitudes(Sine(1000, 44100));
            int peak = Enumerable.Range(0, m1.Length).Aggregate((x, y) => m1[y] > m1[x] ? y : x);
            Check(peak == 23, "1kHz 최고 칸 " + peak);
            Seq(m1, m2);
            // 직류 0.5: X_0 = 0.5 * 창의 합(N/2) → 2|X_0|/N = 0.5
            var dc = a.Magnitudes(Enumerable.Repeat(0.5f, 1024).ToArray());
            Check(Math.Abs(dc[0] - 0.5) < 1e-4, "직류 " + dc[0]);
        }

        static void 재생목록_파일_쓰고_읽기()
        {
            var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            Directory.CreateDirectory(dir);
            try
            {
                var list = new[]
                {
                    new Track(Path.Combine(dir, "가.mp3"), title: "가", duration: 61.4, group: dir),
                    new Track("http://x.com/s", title: "라디오"),
                };
                foreach (var name in new[] { "a.m3u8", "a.pls" })
                {
                    var path = Path.Combine(dir, name);
                    PlaylistFile.Write(list, path);
                    var bytes = File.ReadAllBytes(path);
                    Check(!(bytes[0] == 0xEF && bytes[1] == 0xBB), "BOM 없음");
                    Check(!bytes.Contains((byte)'\r'), "\\n 줄바꿈");
                    var back = PlaylistFile.Read(path);
                    Seq(list.Select(t => t.Location), back.Select(t => t.Location), name);
                    Eq(61.0, back[0].Duration);
                }
                // CP949로 저장된 옛 재생목록
                var old = Path.Combine(dir, "old.m3u");
                File.WriteAllBytes(old, TextDecoding.Cp949.GetBytes("#EXTINF:10,옛 노래\r\n노래.mp3\r\n"));
                var o = PlaylistFile.Read(old);
                Eq("옛 노래", o[0].Title);
                Eq(Path.Combine(dir, "노래.mp3"), o[0].Location);
                Eq(Path.GetFileName(dir), new Track("x", group: dir).GroupName);
            }
            finally { Directory.Delete(dir, true); }
        }

        static void 유튜브_목록_JSON()
        {
            var json = "{\"title\":\"목록\",\"entries\":[" +
                "{\"id\":\"a1\",\"title\":\"첫 곡\",\"uploader\":\"올린이\",\"duration\":215}," +
                "{\"id\":\"b2\",\"title\":\"[Private video]\"}," +
                "{\"id\":\"c3\",\"title\":\"셋째\",\"channel\":\"채널\",\"duration\":61.5}," +
                "{\"title\":\"id 없음\"}]}";
            var (title, entries, unavailable) = YouTube.ParseFlatPlaylist(json);
            Eq("목록", title);
            Eq(2, entries.Count);
            Eq(1, unavailable);
            Eq("https://www.youtube.com/watch?v=a1", entries[0].Location);
            Eq("올린이", entries[0].Artist);
            Eq(215.0, entries[0].Duration);
            Eq("채널", entries[1].Artist);
            Eq(61.5, entries[1].Duration);
            Eq(TrackSource.YouTube, entries[1].Source);
            var bad = YouTube.ParseFlatPlaylist("이건 JSON이 아님");
            Eq(null, bad.Title);
            Eq(0, bad.Entries.Count);
        }

        static void 파일_텍스트_인코딩()
        {
            Eq("가나", TextDecoding.DecodeFile(new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("가나")).ToArray()));
            Eq("가나", TextDecoding.DecodeFile(TextDecoding.Cp949.GetBytes("가나")));
            // 끝의 0·공백을 먼저 지우고 그다음 첫 0에서 자름(Mac 판과 같은 순서)
            Eq("가나", TextDecoding.DecodeLegacy(TextDecoding.Cp949.GetBytes("가나").Concat(new byte[] { 0x20, 0, 0x20, 0 }).ToArray()));
            Eq("가나  ", TextDecoding.DecodeLegacy(TextDecoding.Cp949.GetBytes("가나  ").Concat(new byte[] { 0, 0x41 }).ToArray()));
            Eq("é", TextDecoding.DecodeLegacy(new byte[] { 0xE9 }));
            Eq("", TextDecoding.DecodeLegacy(new byte[] { 0, 0x20 }));
        }

        static void 탐색기_순서_정렬()
        {
            var p = new Playlist(new[] { @"C:\z\10.mp3", @"C:\y\2.mp3", @"C:\x\b.mp3", @"C:\w\A.mp3" }.Select(x => new Track(x)));
            p.SortByFileName();
            Seq(new[] { "2", "10", "A", "b" }, p.Tracks.Select(t => t.FileName));
            p.SortByPath();
            Seq(new[] { "A", "b", "2", "10" }, p.Tracks.Select(t => t.FileName));
            p.SortByTitle();
            Seq(new[] { "2", "10", "A", "b" }, p.Tracks.Select(t => t.DisplayTitle));
        }

        static void 받기_제목_정리()
        {
            var titles = new[] { "🎄[MV] IU(아이유) _ Blueming(블루밍) (Official Video) ♥", "【playlist】 𝐏𝐥𝐚𝐲𝐥𝐢𝐬𝐭｜어쿠스틱 감성 모음",
                "NewJeans (뉴진스) 'Ditto' Official MV (side A)", "AC/DC - Back In Black: Live?", "con", "  ...  ", "[가사] 아이유 - 밤편지 [4K]", "Hello | World" };
            Seq(new[] { "IU(아이유) _ Blueming(블루밍) (Official Video)", "Playlist 어쿠스틱 감성 모음", "NewJeans (뉴진스) 'Ditto' Official MV (side A)",
                "AC/DC - Back In Black: Live?", "con", "", "아이유 - 밤편지 [4K]", "Hello World" }, titles.Select(DownloadText.CleanTitle));
            Seq(new[] { "IU(아이유) _ Blueming(블루밍)", "Playlist 어쿠스틱 감성 모음", "NewJeans (뉴진스) 'Ditto' Official MV (side A)",
                "ACDC - Back In Black Live", "_con", "untitled", "아이유 - 밤편지", "Hello World" }, titles.Select(t => DownloadText.Sanitize(t)));
        }

        static void 받기_챕터_정리와_가수_나누기()
        {
            void Case(string[] input, string[] strip, string[] bare, bool changed, bool artistFirst)
            {
                var chs = input.Select((t, i) => new Chapter(i * 100, (i + 1) * 100, t)).ToList();
                var st = DownloadText.StripChapterNumbers(chs);
                Seq(strip, st.Select(c => c.Title), "번호 떼기");
                var (b, ch) = DownloadText.SplitBareChapters(st);
                Seq(bare, b.Select(c => c.Title), "가수 나누기");
                Eq(changed, ch, "바뀜");
                Eq(artistFirst, DownloadText.ChapterArtistFirst(b.Select(c => c.Title)), "가수 먼저");
            }
            Case(new[] { "1. Remioromen - 粉雪", "2. YUI - Good-bye days", "3. Aqua Timez - 千の夜をこえて" },
                new[] { "Remioromen - 粉雪", "YUI - Good-bye days", "Aqua Timez - 千の夜をこえて" },
                new[] { "Remioromen - 粉雪", "YUI - Good-bye days", "Aqua Timez - 千の夜をこえて" }, false, true);
            Case(new[] { "粉雪(Konayuki) Remioromen", "Good-bye days YUI", "千の夜をこえて Aqua Timez", "Aozora Remioromen" },
                new[] { "粉雪(Konayuki) Remioromen", "Good-bye days YUI", "千の夜をこえて Aqua Timez", "Aozora Remioromen" },
                new[] { "Remioromen - 粉雪(Konayuki)", "YUI - Good-bye days", "千の夜をこえて Aqua Timez", "Remioromen - Aozora" }, true, true);
            Case(new[] { "Last Christmas Wham!", "White Christmas", "Merry Christmas Mr. Lawrence" },
                new[] { "Last Christmas Wham!", "White Christmas", "Merry Christmas Mr. Lawrence" },
                new[] { "Last Christmas Wham!", "White Christmas", "Merry Christmas Mr. Lawrence" }, false, true);
            Case(new[] { "'Ah-Choo' - Lovelyz", "Cover - IU", "Ditto - NewJeans" },
                new[] { "'Ah-Choo' - Lovelyz", "Cover - IU", "Ditto - NewJeans" },
                new[] { "'Ah-Choo' - Lovelyz", "Cover - IU", "Ditto - NewJeans" }, false, false);
            Case(new[] { "DAY6(데이식스) - 예뻤어", "aespa (에스파) - Next Level" },
                new[] { "DAY6(데이식스) - 예뻤어", "aespa (에스파) - Next Level" },
                new[] { "DAY6(데이식스) - 예뻤어", "aespa (에스파) - Next Level" }, false, true);
            Case(new[] { "Winter Song (1994)", "Snow Flower (2004)" },
                new[] { "Winter Song", "Snow Flower" }, new[] { "Winter Song", "Snow Flower" }, false, true);
        }

        static void 받기_챕터_목록_읽기()
        {
            var c = DownloadText.ParseChapters("00:00 첫 곡\n\n03:05 - 둘째\n1:02:03 셋째", 4000);
            Eq(3, c.Count);
            Eq(185.0, c[1].Start);
            Eq((double?)3723, c[1].End);
            Eq((double?)4000, c[2].End);
            Eq("둘째", c[1].Title);
            Eq("03:05", DownloadText.FormatTime(185));
            Eq("1:02:03", DownloadText.FormatTime(3723));
            string Err(string text, double? d)
            {
                try { DownloadText.ParseChapters(text, d); return ""; }
                catch (FormatException e) { return e.Message; }
            }
            Check(Err("00:00 a\n잘못된 줄", null).StartsWith("2번째 줄"), "형식 오류 줄 번호");
            Check(Err("01:00 a\n00:30 b", null).StartsWith("시각이 앞 줄보다"), "순서 오류");
            Check(Err("00:00 a\n10:00 b", 300).StartsWith("마지막 챕터 시각"), "길이 초과");
            Eq("00:00 첫 곡\n03:05 둘째", DownloadText.ChaptersToText(c.Take(2)));
            Eq(2, DownloadText.DefaultChapterMode("mp3", "00:00 a"));
            Eq(1, DownloadText.DefaultChapterMode("mp4", "00:00 a"));
            Eq(0, DownloadText.DefaultChapterMode("mp3", " "));
        }

        static void 받기_곡정보()
        {
            var empty = new MediaInfo();
            var m = DownloadText.Music(empty, "IU - 밤편지 (Official MV)", TitleOrder.Video);
            Eq("밤편지", m.Title); Eq("IU", m.Artist);
            m = DownloadText.Music(empty, "밤편지 - 아이유", TitleOrder.SongFirst);
            Eq("밤편지", m.Title); Eq("아이유", m.Artist);
            m = DownloadText.Music(empty, "아이유 - '밤편지'", TitleOrder.ArtistFirst);
            Eq("밤편지", m.Title); Eq("아이유", m.Artist);
            var official = new MediaInfo { Track = "Real Song", Artists = new List<string> { "A", "B" }, Album = "Alb", Year = "2020", TrackNumber = "3" };
            m = DownloadText.Music(official, "x", TitleOrder.Video);
            Eq("Real Song", m.Title); Eq("A, B", m.Artist); Eq("Alb", m.Album); Eq("2020", m.Year); Eq("3", m.TrackNo);
            m = DownloadText.Music(empty, "그냥 제목", TitleOrder.Video);
            Eq("그냥 제목", m.Title); Eq(null, m.Artist);
            var t = DownloadText.Tags(new MediaInfo { Uploader = "아이유 - Topic" }, "그냥 제목", TitleOrder.Video, null);
            Eq("아이유", t.Artist);
            Eq("Pop", DownloadText.Genre("Music"));
            Eq("Misc", DownloadText.Genre("없는 분류"));
        }

        static void 받기_주소()
        {
            var u = DownloadText.ExtractUrls("이거 youtu.be/abcdefghijk) 와 \"https://www.youtube.com/watch?v=AAAAAAAAAAA&list=PL123\" 그리고 youtu.be/abcdefghijk");
            Seq(new[] { "https://youtu.be/abcdefghijk", "https://www.youtube.com/watch?v=AAAAAAAAAAA&list=PL123" }, u);
            Eq(("abcdefghijk", (string)null), DownloadText.VideoAndList(u[0]));
            Eq(("AAAAAAAAAAA", "PL123"), DownloadText.VideoAndList(u[1]));
            Eq("v:BBBBBBBBBBB", DownloadText.UrlKey("https://www.youtube.com/shorts/BBBBBBBBBBB"));
            Eq("https://www.youtube.com/watch?v=AAAAAAAAAAA", DownloadText.OnlyVideo(u[1]));
            Eq("https://www.youtube.com/playlist?list=PL123", DownloadText.OnlyList(u[1]));
            Check(DownloadText.IsPersonalList("LL") && !DownloadText.IsPersonalList("RDabc") && !DownloadText.IsPersonalList("PL1"), "개인 목록");
            string mix = "https://www.youtube.com/watch?v=AAAAAAAAAAA&list=RDabc";
            Eq(mix, DownloadText.OnlyList(mix + "&start_radio=1"));
            Eq("l:RDabc", DownloadText.UrlKey(mix));
            Seq(new[] { "--playlist-items", ":50" }, DownloadText.MixLimitArgs(mix));
            Eq(0, DownloadText.MixLimitArgs(u[1]).Length);
            Eq(" · 믹스 50곡까지", DownloadText.MixNote(mix, 50));
            Eq("", DownloadText.MixNote(mix, 49));
            Eq("bestvideo*[height<=1080]+bestaudio/best[height<=1080]", DownloadText.VideoFormat("1080p", 0));
            Eq("요청이 너무 많아 유튜브가 잠시 막았습니다", DownloadText.Friendly("ERROR: HTTP Error 429: Too Many Requests").Short);
            Eq(("지금 방송 중이라 받을 수 없습니다. 방송이 끝난 뒤 다시 받아 주세요.", ""), DownloadText.Friendly(YouTube.LiveNotice));
            Eq("아직 시작하지 않은 라이브·최초 공개입니다", DownloadText.Friendly("ERROR: [youtube] x: This live event will begin in 3 hours.").Short);
            Eq(" · 방송 중 2개 제외", YouTube.LiveNote(2));
            Eq("", YouTube.LiveNote(0));
            Eq("이상한 일", DownloadText.Friendly("ERROR: [youtube] abcdefghijk: 이상한 일").Short);
        }

        static void 받기_앨범_번호와_태그_바꾸기()
        {
            Eq("03 - 밤편지.mp3", DownloadText.Renumber("_new 001.002 - 밤편지.mp3", 3, 12));
            Eq("001 - 1999 - Prince.mp3", DownloadText.Renumber("1999 - Prince.mp3", 1, 120));
            Eq("02 - 노래.mp3", DownloadText.Renumber("07 - 노래.mp3", 2, 9));
            Eq("01 - 곡.mp3", DownloadText.NumberedName(1, 5, "곡", "mp3"));
            string path = Path.Combine(Path.GetTempPath(), "soriamp-test-" + Guid.NewGuid().ToString("N") + ".mp3");
            try
            {
                File.WriteAllBytes(path, new byte[] { 0xFF, 0xFB, 0x90, 0x00 }.Concat(new byte[400]).ToArray());
                ID3.Write(new TagInfo { Title = "곡명", Artist = "가수", Album = "옛 앨범" }, path);
                ID3.SetFrames(path, new Dictionary<string, string> { ["TALB"] = "새 앨범", ["TPE2"] = "여러 가수", ["TRCK"] = "2/9" });
                var t = ID3.Read(path);
                Eq("곡명", t.Title); Eq("가수", t.Artist); Eq("새 앨범", t.Album); Eq("2/9", t.Track);
                Eq("여러 가수", ID3.FrameText(path, "TPE2"));
                Eq("", ID3.FrameText(path, "TCOM"));
                ID3.SetFrames(path, new Dictionary<string, string> { ["TPE2"] = "" });
                Eq("", ID3.FrameText(path, "TPE2"));
                Eq("새 앨범", ID3.Read(path).Album);
                Check(File.ReadAllBytes(path).Skip(10).Any(b => b == 0xFB), "오디오 보존");
            }
            finally { try { File.Delete(path); } catch { } }
        }

        // AI 프로그램에 MCP 등록

        const string App = @"C:\Users\가 나\SoriAmp\SoriAmp.exe";

        static Dictionary<string, object> Obj(params (string Key, object Value)[] items) => items.ToDictionary(x => x.Key, x => x.Value);

        static Dictionary<string, object> Entry(string command, params object[] args) => Obj(("command", command), ("args", args));

        static McpState Claude(Dictionary<string, object> entry) =>
            McpSetup.ClaudeState(Obj(("numStartups", 3), ("mcpServers", Obj(("other", Entry("x")), ("mallang-soriamp", entry)))), App);

        static void MCP_클로드_상태()
        {
            Eq(McpStateKind.Unknown, McpSetup.ClaudeState(null, App).Kind);
            Eq(McpStateKind.NotRegistered, McpSetup.ClaudeState(Obj(), App).Kind);
            Eq(McpStateKind.NotRegistered, McpSetup.ClaudeState(Obj(("mcpServers", Obj(("soriamp", Entry("x"))))), App).Kind);
            Eq(McpStateKind.Registered, Claude(Entry(App, "mcp")).Kind);
            Eq(McpStateKind.Registered, Claude(Entry(App.ToLowerInvariant().Replace('\\', '/'), "mcp")).Kind, "대소문자와 빗금");
            Eq(new McpState(McpStateKind.Different, @"D:\SoriAmp.exe mcp"), Claude(Entry(@"D:\SoriAmp.exe", "mcp")));
            Eq(new McpState(McpStateKind.Different, App), Claude(Entry(App)), "mcp 인수가 없으면 앱만 켜짐");
            Eq(new McpState(McpStateKind.Different, "http://localhost:1"), Claude(Obj(("url", "http://localhost:1"))));
        }

        static void MCP_코덱스_상태()
        {
            Dictionary<string, object> Reply(string command, bool on) => Obj(("enabled", on), ("transport", Entry(command, "mcp")));
            Check(McpSetup.CodexNotFound("Error: No MCP server named 'mallang-soriamp' found.\r\n"));
            Eq("Error: failed\nCaused by: x", McpSetup.Reason("Error: failed\r\n\r\n  Caused by: x\r\n"));
            Eq(McpStateKind.Registered, McpSetup.CodexState(Reply(App, true), App).Kind);
            Eq(new McpState(McpStateKind.Different, @"D:\S.exe mcp"), McpSetup.CodexState(Reply(@"D:\S.exe", true), App));
            Eq(new McpState(McpStateKind.Different, App + " mcp (꺼져 있음)"), McpSetup.CodexState(Reply(App, false), App));
            Eq(McpStateKind.Unknown, McpSetup.CodexState(null, App).Kind);
        }

        static void MCP_앞선_판의_등록()
        {
            McpState Old(string command, params object[] args) =>
                McpSetup.ClaudeState(Obj(("mcpServers", Obj(("soriamp", Entry(command, args))))), App, McpSetup.OldServer);
            Check(McpSetup.IsOldApp(Old(@"C:\Users\a\HossamApps\Hossam SoriAmp\Hossam SoriAmp.exe", "mcp")), "0.5.6까지");
            Check(McpSetup.IsOldApp(Old("D:/Apps/SoriAmp.exe", "mcp")), "0.4.1까지");
            Check(!McpSetup.IsOldApp(Old(@"D:\my-soriamp.exe", "mcp")) && !McpSetup.IsOldApp(Old(@"D:\SoriAmp.exe")), "사용자가 넣은 다른 것");
            Seq(new[] { "mcp", "remove", "soriamp" }, McpSetup.RemoveArgs(McpAgent.Codex, McpSetup.OldServer));
        }

        static void MCP_옛_등록이_있는_Orca_계정만_찾음()
        {
            InTempDir(root =>
            {
                void Write(string path, string text)
                {
                    string file = Path.Combine(root, path);
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    File.WriteAllText(file, text);
                }
                Eq(0, McpSetup.OrcaHomes(McpAgent.Claude, root).Count, "Orca가 없음");
                Write(@"orca\claude-profiles\a\home\.claude.json", @"{""mcpServers"":{""soriamp"":{""command"":""C:\\x\\SoriAmp.exe"",""args"":[""mcp""]}}}");
                Write(@"orca\claude-profiles\b\home\.claude.json", @"{""mcpServers"":{""mallang-soriamp"":{}}}");
                Write(@"orca\claude-profiles\c\home\settings.json", "{}");
                Write(@"orca\claude-profiles\selected-host", "");
                Write(@"orca\codex-accounts\d\home\config.toml", "[mcp_servers.soriamp]\ncommand = 'C:\\x\\SoriAmp.exe'\n");
                Write(@"orca\codex-accounts\e\home\config.toml", "[mcp_servers.mallang-soriamp]\n");
                Eq(Path.Combine(root, @"orca\claude-profiles\a\home"), string.Join("|", McpSetup.OrcaHomes(McpAgent.Claude, root)));
                Eq(Path.Combine(root, @"orca\codex-accounts\d\home"), string.Join("|", McpSetup.OrcaHomes(McpAgent.Codex, root)));
            });
        }

        static void MCP_등록_명령()
        {
            Seq(new[] { "mcp", "add", "mallang-soriamp", "-s", "user", "--", App, "mcp" }, McpSetup.AddArgs(McpAgent.Claude, App));
            Seq(new[] { "mcp", "add", "mallang-soriamp", "--", App, "mcp" }, McpSetup.AddArgs(McpAgent.Codex, App));
            Seq(new[] { "mcp", "remove", "mallang-soriamp", "-s", "user" }, McpSetup.RemoveArgs(McpAgent.Claude));
            Seq(new[] { "mcp", "remove", "mallang-soriamp" }, McpSetup.RemoveArgs(McpAgent.Codex));
            Eq("claude mcp add mallang-soriamp -s user -- '" + App + "' mcp", McpSetup.ShellLine(McpAgent.Claude, McpSetup.AddArgs(McpAgent.Claude, App)));
            Eq(@"codex mcp add mallang-soriamp -- D:\SoriAmp.exe mcp", McpSetup.ShellLine(McpAgent.Codex, McpSetup.AddArgs(McpAgent.Codex, @"D:\SoriAmp.exe")));
        }

        static void MCP_실행파일_찾기와_임시위치()
        {
            var dirs = McpSetup.SearchDirs(@"C:\Windows;""C:\q r""; ", @"C:\windows;D:\u", @"C:\h", @"C:\h\r", @"C:\h\l");
            Seq(new[] { @"C:\Windows", @"C:\q r", @"D:\u", @"C:\h\r\npm", @"C:\h\.local\bin" }, dirs.Take(5));
            var there = new HashSet<string> { @"C:\h\r\npm\claude.cmd", @"C:\h\.local\bin\claude.exe" };
            Eq(@"C:\h\r\npm\claude.cmd", McpSetup.Find("claude", dirs, there.Contains));
            Eq(null, McpSetup.Find("codex", dirs, there.Contains));
            Check(!McpSetup.IsTemporary(App, @"C:\h\l\Temp\"), "보통 위치");
            Check(!McpSetup.IsTemporary(App, ""), "임시 폴더를 모를 때");
            Check(McpSetup.IsTemporary(@"C:\Users\a\AppData\Local\Temp\Temp1_SoriAmp.zip\SoriAmp.exe", ""), "압축 파일 안");
            Check(McpSetup.IsTemporary(@"D:\tmp\SoriAmp.exe", @"d:\TMP"), "바뀐 임시 폴더");
        }
    }
}
