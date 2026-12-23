using System;
using System.Collections;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace SoriAmp.Core
{
    public static class YouTube
    {
        static readonly HashSet<string> Hosts = new HashSet<string>
        {
            "youtube.com", "www.youtube.com", "m.youtube.com", "music.youtube.com", "youtu.be", "www.youtu.be",
        };

        public static bool IsYouTubeURL(string url)
        {
            if (url == null || !Uri.TryCreate(url, UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Host)) return false;
            return Hosts.Contains(u.Host.ToLowerInvariant());
        }

        // 재생목록 주소인지. watch?v=...&list=... 처럼 둘 다 있으면 영상 하나로 봄
        public static bool IsPlaylistURL(string url)
        {
            if (!IsYouTubeURL(url)) return false;
            var u = new Uri(url);
            var names = new HashSet<string>();
            var q = u.Query.StartsWith("?", StringComparison.Ordinal) ? u.Query.Substring(1) : u.Query;
            foreach (var part in q.Split('&'))
            {
                if (part.Length == 0) continue;
                int eq = part.IndexOf('=');
                var name = eq >= 0 ? part.Substring(0, eq) : part;
                try { names.Add(Uri.UnescapeDataString(name)); }
                catch (UriFormatException) { names.Add(name); }
            }
            return names.Contains("list") && !names.Contains("v");
        }

        // 비공개·삭제된 영상은 재생목록에서 제목이 이렇게 표시됨
        public static bool IsUnavailable(string title) => title == "[Private video]" || title == "[Deleted video]";

        // yt-dlp --flat-playlist -J 출력에서 영상 목록을 꺼냄
        public static (string Title, List<Track> Entries) ParseFlatPlaylist(string json)
        {
            IDictionary<string, object> root;
            try { root = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json) as IDictionary<string, object>; }
            catch (ArgumentException) { root = null; }
            catch (InvalidOperationException) { root = null; }
            var entries = new List<Track>();
            if (root == null) return (null, entries);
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
                if (IsUnavailable(name)) continue;
                var artist = (e.TryGetValue("uploader", out var up) ? up as string : null)
                    ?? (e.TryGetValue("channel", out var ch) ? ch as string : null);
                var duration = e.TryGetValue("duration", out var du) ? Util.AsDouble(du) : null;
                entries.Add(new Track(url, title: name, artist: artist, duration: duration));
            }
            return (title, entries);
        }
    }
}
