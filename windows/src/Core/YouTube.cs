using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;

namespace SoriAmp.Core
{
    public static class YouTube
    {
        static readonly HashSet<string> Hosts = new HashSet<string>
        {
            "youtube.com", "www.youtube.com", "m.youtube.com", "music.youtube.com", "youtu.be", "www.youtu.be",
            "youtube-nocookie.com", "www.youtube-nocookie.com",
        };

        public static bool IsYouTubeURL(string url)
        {
            if (url == null || !Uri.TryCreate(url, UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Host)) return false;
            return Hosts.Contains(u.Host.ToLowerInvariant());
        }

        // 재생목록 전체를 넣을 주소인지. watch?v=...&list=... 처럼 둘 다 있어도 전체로 봄(개인 목록은 영상 하나)
        public static bool IsPlaylistURL(string url)
        {
            var (video, list) = DownloadText.VideoAndList(url ?? "");
            return IsYouTubeURL(url) && list != null && (video == null || !DownloadText.IsPersonalList(list));
        }

        // 비공개·삭제된 영상은 재생목록에서 제목이 이렇게 표시됨
        public static bool IsUnavailable(string title) => title == "[Private video]" || title == "[Deleted video]";

        // 빠진 영상 수를 알리는 문구. 메인 창 표시 칸에 들어가게 짧게 씀. 없으면 빈 글
        public static string UnavailableNote(int count) => count > 0 ? $" · 비공개·삭제 {count}개 제외" : "";

        public const string LiveNotice = "지금 방송 중이라 받을 수 없습니다. 방송이 끝난 뒤 다시 받아 주세요.";

        // 재생목록에서 빠진 방송 중인 라이브 수를 알리는 문구. 없으면 빈 글
        public static string LiveNote(int count) => count > 0 ? $" · 방송 중 {count}개 제외" : "";

        // 영상의 챕터를 하나씩 곡으로 바꿈. 챕터가 둘보다 적으면 빈 목록. 앨범은 영상 제목
        public static List<Track> ChapterTracks(string url, MediaInfo info)
        {
            double? total = info.Duration > 0 ? info.Duration : (double?)null;
            var valid = info.Chapters.Where(c => !((c.End ?? total) <= c.Start)).ToList();
            if (valid.Count < 2) return new List<Track>();
            var (chapters, bare) = DownloadText.SplitBareChapters(DownloadText.StripChapterNumbers(valid));
            var order = bare || DownloadText.ChapterArtistFirst(chapters.Select(c => c.Title)) ? TitleOrder.ArtistFirst : TitleOrder.SongFirst;
            string cleaned = DownloadText.CleanTitle(info.Title);
            // 앨범 이름은 경로의 마지막 부분만 보이므로 제목의 빗금을 모양이 같은 글자로 바꿈
            string album = (cleaned.Length == 0 ? "YouTube" : cleaned).Replace('/', '／').Replace('\\', '＼');
            return chapters.Select(c =>
            {
                var tag = DownloadText.Tags(info, c.Title, order, null);
                double? end = c.End ?? total;
                return new Track(url, tag.Title, tag.Artist, album, end - c.Start, album, c.Start, end);
            }).ToList();
        }

        // yt-dlp --flat-playlist -J 출력에서 영상 목록과 비공개·삭제로 빠진 수를 꺼냄
        public static (string Title, List<Track> Entries, int Unavailable) ParseFlatPlaylist(string json)
        {
            IDictionary<string, object> root;
            try { root = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json) as IDictionary<string, object>; }
            catch (ArgumentException) { root = null; }
            catch (InvalidOperationException) { root = null; }
            var entries = new List<Track>();
            int unavailable = 0;
            if (root == null) return (null, entries, 0);
            var title = root.TryGetValue("title", out var t) ? t as string : null;
            // Swift처럼 entries 안에 객체가 아닌 값이 하나라도 있으면 목록 전체를 버림
            var list = new List<IDictionary<string, object>>();
            if (root.TryGetValue("entries", out var eo) && eo is IEnumerable items && !(eo is string))
            {
                foreach (var item in items)
                {
                    if (item is IDictionary<string, object> d) list.Add(d);
                    else { list.Clear(); break; }
                }
            }
            foreach (var e in list)
            {
                if (!e.TryGetValue("id", out var io) || !(io is string id)) continue;
                var url = "https://www.youtube.com/watch?v=" + id;
                if (!Uri.TryCreate(url, UriKind.Absolute, out _)) continue;
                var name = e.TryGetValue("title", out var no) ? no as string : null;
                if (IsUnavailable(name))
                {
                    unavailable++;
                    continue;
                }
                var artist = (e.TryGetValue("uploader", out var up) ? up as string : null)
                    ?? (e.TryGetValue("channel", out var ch) ? ch as string : null);
                var duration = e.TryGetValue("duration", out var du) ? Util.AsDouble(du) : null;
                entries.Add(new Track(url, title: name, artist: artist, duration: duration));
            }
            return (title, entries, unavailable);
        }
    }
}
