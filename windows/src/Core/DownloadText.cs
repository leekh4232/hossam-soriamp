using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SoriAmp.Core
{
    /// 챕터 한 칸. End가 null이면 영상 끝까지
    public sealed class Chapter
    {
        public double Start;
        public double? End;
        public string Title;

        public Chapter(double start, double? end, string title)
        {
            Start = start;
            End = end;
            Title = title;
        }
    }

    /// 유튜브 정보 중 받기·태그에 쓰는 것
    public sealed class MediaInfo
    {
        public string Url = "";
        public string Title = "";
        public string Track;
        public List<string> Artists = new List<string>();
        public string Uploader = "";
        public string Album;
        public string AlbumArtist;
        public string Year;
        public string TrackNumber;
        public string Category;
        public double Duration;
        public string Thumbnail;
        public List<Chapter> Chapters = new List<Chapter>();
    }

    /// 태그로 쓸 곡 정보
    public sealed class MusicMeta
    {
        public string Title = "";
        public string Artist;
        public string Album;
        public string AlbumArtist;
        public string Year;
        public string TrackNo;
    }

    /// 챕터 제목의 순서: 영상 제목('가수 - 곡명'), 챕터 '곡명 - 가수', 챕터 '가수 - 곡명'
    public enum TitleOrder { Video, SongFirst, ArtistFirst }

    /// 유튜브 받기에서 쓰는 글자 처리: 파일 이름·태그 정리, 챕터 읽기, 곡명·가수 나누기, 주소 다루기
    /// 화면·외부 도구 없이 테스트할 수 있는 부분만 둠
    public static class DownloadText
    {
        const RegexOptions IC = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

        // MARK: 파일 이름·태그 정리

        static readonly Regex Head = new Regex(@"^\s*[\[【〔「『《〈［][^\]】〕」』》〉］]*[\]】〕」』》〉］]\s*");
        const string KeepSym = "-_&+'\"";

        /// 제목 속 군더더기: [MV], (Official Video), [가사/Lyrics] 처럼 곡 정보가 아닌 괄호
        public static readonly Regex Noise = new Regex(
            @"\s*[\[(【［（][^\])】］）]*(?:\bM/?V\b|official|video|lyric|가사|audio|visuali[sz]er|\b4K\b|\bHD\b)[^\])】］）]*[\])】］）]", IC);

        static readonly Regex Sep = new Regex(@"\s+[-–—_|]\s+");
        const string Quotes = "'\"‘’“”˝`";

        /// 음악 앱이 못 읽는 글자와 말머리를 정리함(파일 이름·태그 공용)
        /// 꾸민 글자는 보통 글자로(NFKC), 이모지·아이콘은 지우고, 맨 앞의 [ ] 【 】 같은 말머리를 뗌
        public static string CleanTitle(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            text = Util.FixSurrogates(text).Normalize(NormalizationForm.FormKC);
            // '𝐏𝐥𝐚𝐲𝐥𝐢𝐬𝐭｜어쿠스틱'처럼 단어 사이에 붙은 구분 막대는 떼어 아래에서 외톨이 부호로 지움
            text = text.Replace("|", " | ");
            var sb = new StringBuilder();
            for (int i = 0, n; i < text.Length; i += n)
            {
                bool pair = char.IsSurrogatePair(text, i);
                n = pair ? 2 : 1;
                string ch = pair ? text.Substring(i, 2) : text[i].ToString();
                var cat = CharUnicodeInfo.GetUnicodeCategory(text, i);
                bool ascii = !pair && ch[0] < 128;
                if (IsSymbol(cat) && !ascii) sb.Append(' ');
                else if (cat == UnicodeCategory.Format || cat == UnicodeCategory.PrivateUse || cat == UnicodeCategory.Surrogate ||
                         cat == UnicodeCategory.OtherNotAssigned || cat == UnicodeCategory.EnclosingMark || IsDecoration(text, i, pair))
                    continue;
                else if (!pair && char.IsWhiteSpace(ch[0])) sb.Append(' ');
                else sb.Append(ch);
            }
            text = sb.ToString();
            // '( official video)'처럼 괄호 안쪽의 빈칸을 붙임: 떨어진 '('가 외톨이 부호로 지워져 짝이 깨지지 않게
            text = Regex.Replace(text, @"([(\[{（［【])\s+", "$1");
            text = Regex.Replace(text, @"\s+([)\]}）］】])", "$1");
            while (Head.IsMatch(text))
            {
                string rest = Head.Replace(text, "", 1);
                if (!HasAlnum(rest) && HasAlnum(text))
                {
                    // 말머리뿐인 제목은 괄호만 벗겨 이름을 남김
                    text = text.Trim(" []【】〔〕「」『』《》〈〉［］".ToCharArray());
                    break;
                }
                text = rest;
            }
            // 아이콘을 지우고 남은 외톨이 문장부호는 지움. '가수 - 곡명'의 '-'는 남김
            var words = text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)
                .Where(w => HasAlnum(w) || w.All(c => KeepSym.IndexOf(c) >= 0));
            return string.Join(" ", words).Trim(' ', '-');
        }

        /// 글자 위에 덧붙인 장식과 이모지 모양 표시. 힌디어·태국어·아랍어의 모음도 같은 분류이지만 글자의 일부라 남김
        static bool IsDecoration(string text, int i, bool pair)
        {
            int c = pair ? char.ConvertToUtf32(text, i) : text[i];
            return c >= 0x0300 && c <= 0x036F || c >= 0xFE00 && c <= 0xFE0F || c >= 0xE0100 && c <= 0xE01EF;
        }

        static bool IsSymbol(UnicodeCategory c) =>
            c == UnicodeCategory.MathSymbol || c == UnicodeCategory.CurrencySymbol || c == UnicodeCategory.ModifierSymbol || c == UnicodeCategory.OtherSymbol;

        static bool HasAlnum(string w)
        {
            for (int i = 0; i < w.Length; i++)
            {
                if (char.IsLetterOrDigit(w, i)) return true;
                var cat = CharUnicodeInfo.GetUnicodeCategory(w, i);
                if (cat == UnicodeCategory.LetterNumber || cat == UnicodeCategory.OtherNumber) return true;
                if (char.IsSurrogatePair(w, i)) i++;
            }
            return false;
        }

        /// 파일 이름으로 쓸 수 있게 정리함. 말머리·군더더기 꼬리·금지 문자를 지우고 길이를 줄임
        public static string Sanitize(string name, int limit = 120)
        {
            if (string.IsNullOrEmpty(name)) return "untitled";
            name = CleanTitle(name);
            string noTail = Noise.Replace(name, "").Trim();
            if (noTail.Length > 0) name = noTail;
            string s = Regex.Replace(name, "[\\\\/*?:\"<>|]", "");
            // 점으로 시작하면 macOS에서 숨김 파일이 되므로 두 판의 이름을 같게 맞춤
            s = Regex.Replace(s, @"\s+", " ").Trim().TrimStart('.', ' ');
            if (s.Length > limit) s = Util.Cut(s, limit).TrimEnd() + "…";
            // Windows는 이름 끝의 점·빈칸을 지우고, CON·NUL 같은 예약 이름을 쓸 수 없음
            s = s.TrimEnd('.', ' ');
            if (Regex.IsMatch(s, @"^(con|prn|aux|nul|com\d|lpt\d)(\..*)?$", IC)) s = "_" + s;
            return s.Length > 0 ? s : "untitled";
        }

        // MARK: 챕터

        static readonly Regex TimeLine = new Regex(@"^\s*((?:\d{1,2}:)?\d{1,3}:\d{2})\s*[-–—|]?\s*(.+?)\s*$");

        public static int ToSeconds(string t)
        {
            int sec = 0;
            foreach (var part in t.Split(':')) sec = sec * 60 + int.Parse(part, CultureInfo.InvariantCulture);
            return sec;
        }

        /// 3:05 또는 1:02:05
        public static string FormatTime(double seconds)
        {
            int sec = (int)Math.Round(seconds, MidpointRounding.ToEven);
            int h = sec / 3600, m = sec % 3600 / 60, s = sec % 60;
            return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m:00}:{s:00}";
        }

        /// 'MM:SS 제목' 줄 목록을 챕터로. 형식이 틀리면 줄 번호와 함께 FormatException
        public static List<Chapter> ParseChapters(string text, double? duration)
        {
            var starts = new List<(int Sec, string Title)>();
            int no = 0;
            foreach (var line in (text ?? "").Replace("\r\n", "\n").Split('\n'))
            {
                no++;
                if (line.Trim().Length == 0) continue;
                var m = TimeLine.Match(line);
                if (!m.Success) throw new FormatException($"{no}번째 줄을 읽을 수 없습니다: {line.Trim()}");
                starts.Add((ToSeconds(m.Groups[1].Value), m.Groups[2].Value));
            }
            for (int i = 1; i < starts.Count; i++)
                if (starts[i].Sec <= starts[i - 1].Sec)
                    throw new FormatException($"시각이 앞 줄보다 빠르거나 같습니다: {FormatTime(starts[i].Sec)}");
            double? dur = duration > 0 ? duration : null;
            if (dur is double d && starts.Count > 0 && starts[starts.Count - 1].Sec >= d)
                throw new FormatException($"마지막 챕터 시각({FormatTime(starts[starts.Count - 1].Sec)})이 영상 길이({FormatTime(d)})를 넘습니다");
            var list = new List<Chapter>();
            for (int i = 0; i < starts.Count; i++)
            {
                double? end = i + 1 < starts.Count ? starts[i + 1].Sec : dur;
                list.Add(new Chapter(starts[i].Sec, end, starts[i].Title));
            }
            // 제목 앞 연속 번호('1..', '02.')는 떼서 파일 번호와 겹치지 않게
            return StripChapterNumbers(list);
        }

        public static string ChaptersToText(IEnumerable<Chapter> chapters) =>
            string.Join("\n", (chapters ?? Enumerable.Empty<Chapter>()).Select(c => FormatTime(c.Start) + " " + c.Title));

        /// 챕터가 있으면 mp3는 챕터별 파일로 분할(2), mp4는 한 파일에 챕터 표시(1)
        public static int DefaultChapterMode(string fmt, string chapterText) =>
            string.IsNullOrWhiteSpace(chapterText) ? 0 : (fmt == "mp3" ? 2 : 1);

        // 설명란의 '44:27 - 46:36 곡명'을 유튜브가 챕터로 만들면 끝 시각이 제목 앞에 남음
        static readonly Regex ChTime = new Regex(@"^\s*(?:\d{1,2}:)?\d{1,2}:\d{2}\s*[-–—~|]?\s*(?=\S)");
        static readonly Regex ChNo = new Regex(@"^\s*(?:No\.?\s*|#)?(\d{1,3})(?:\s*[.):_\-]+\s*|\s+)(?=\S)", IC);
        static readonly Regex ChYear = new Regex(@"\s*[(\[]\s*(?:19|20)\d{2}\s*[)\]]\s*$");

        /// 챕터 제목 앞의 연속 번호('1..', '02.')와 남은 시각, 모든 제목 끝의 발표 연도를 뗌
        /// 번호는 모든 제목이 1씩 늘어나는 연속 번호일 때만 떼므로 '1999 - Prince' 같은 곡명은 그대로 둠
        public static List<Chapter> StripChapterNumbers(List<Chapter> chapters)
        {
            string DropTime(Chapter c)
            {
                var m = ChTime.Match(c.Title);
                if (!m.Success) return c.Title;
                int sec = 0;
                foreach (Match x in Regex.Matches(m.Value, @"\d+")) sec = sec * 60 + int.Parse(x.Value, CultureInfo.InvariantCulture);
                bool near = Math.Abs(sec - c.Start) <= 5 || (c.End is double e && Math.Abs(sec - e) <= 5);
                return near ? c.Title.Substring(m.Length) : c.Title;
            }
            var list = chapters.Select(c => new Chapter(c.Start, c.End, DropTime(c))).ToList();
            if (list.Count >= 2 && list.All(c => ChYear.IsMatch(c.Title)))
                list = list.Select(c => new Chapter(c.Start, c.End, ChYear.Replace(c.Title, ""))).ToList();
            if (list.Count < 2) return list;
            var nums = list.Select(c => ChNo.Match(c.Title)).ToList();
            if (!nums.All(m => m.Success)) return list;
            var vals = nums.Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToList();
            for (int i = 1; i < vals.Count; i++)
                if (vals[i] != vals[i - 1] + 1) return list;
            return list.Select((c, i) => new Chapter(c.Start, c.End, c.Title.Substring(nums[i].Length).Trim())).ToList();
        }

        // MARK: 곡명·가수 나누기

        // 가수 쪽 표시: 'DAY6(데이식스)'처럼 이름 뒤 괄호 속 다른 글자의 이름. feat·remix 같은 곡명 괄호는 제외
        static readonly Regex ArtistMarkRe = new Regex(
            @"^[^()]+\((?!\s*(?:feat|ft)\b)(?![^)]*\b(?:mashup|remix|mix|ver|version|edit|live|cover)\b)\s*[가-힣A-Za-z0-9 .&]+\s*\)\s*$", IC);
        static readonly Regex Hangul = new Regex("[가-힣]");
        static readonly Regex SongMark = new Regex(
            "^[" + Quotes + @"]|\bcover\b|\bver\.|\blive\b|\bclip\b|\bremix\b|\bmedley\b|\bmashup\b|\(\s*(?:feat|ft)\b|원곡", IC);

        static bool ArtistMark(string s)
        {
            if (!ArtistMarkRe.IsMatch(s)) return false;
            int k = s.LastIndexOf('(');
            return Hangul.IsMatch(s.Substring(0, k)) != Hangul.IsMatch(s.Substring(k + 1));
        }

        static string[] SplitSep(string text)
        {
            var m = Sep.Match(text);
            return m.Success ? new[] { text.Substring(0, m.Index), text.Substring(m.Index + m.Length) } : new[] { text };
        }

        /// 챕터 제목들을 함께 보고 '가수 - 곡명' 순서인지 판단함(아니면 '곡명 - 가수')
        /// 같은 이름이 여러 번 나오는 쪽, '이름(한글 이름)' 꼴인 쪽은 가수, 따옴표·cover·ver. 가 붙은 쪽은 곡명
        public static bool ChapterArtistFirst(IEnumerable<string> titles)
        {
            var pairs = new List<(string, string)>();
            foreach (var t in titles)
            {
                var parts = SplitSep(Noise.Replace(t, "").Trim());
                if (parts.Length == 2 && parts.All(x => x.Trim().Length > 0)) pairs.Add((parts[0].Trim(), parts[1].Trim()));
            }
            if (pairs.Count == 0) return true;
            int score = 0;
            foreach (var (side, sign) in new[] { (0, 1), (1, -1) })
            {
                var names = pairs.Select(p => (side == 0 ? p.Item1 : p.Item2).ToLowerInvariant()).ToList();
                score += sign * names.Distinct().Sum(n => names.Count(x => x == n) - 1);
                score += sign * pairs.Count(p => ArtistMark(side == 0 ? p.Item1 : p.Item2)) * 2;
                score -= sign * pairs.Count(p => SongMark.IsMatch(side == 0 ? p.Item1 : p.Item2)) * 2;
            }
            return score >= 0;
        }

        static readonly Regex ParenSplit = new Regex(@"^(.+?\))\s+(\S.*)$");
        static readonly Regex CjkTail = new Regex(@"^(.*[A-Za-z0-9].*?)\s+([぀-ヿ一-鿿가-힣][぀-ヿ一-鿿가-힣 ]*)$");
        static readonly Regex CapsTail = new Regex(@"^(.*[a-z].*?)\s+([A-Z][A-Z0-9.&'!]*(?:\s+[A-Z][A-Z0-9.&'!]*)*)$");
        static readonly HashSet<string> NotArtist = new HashSet<string> { "OST", "MV", "LIVE", "VER", "VER.", "ACOUSTIC", "INST", "INST.", "TV", "SIZE" };
        static readonly Regex FeatTail = new Regex(@"\s*(\((?:feat|ft)\.?[^)]*\))\s*$", IC);

        /// 챕터 제목에 '-' 같은 구분 기호가 없을 때 '곡명 가수'를 나눠 '가수 - 곡명'으로 바꿈
        /// 단서로 챕터 절반 이상이 나뉠 때만 바꿈(곡명만 있는 목록을 잘못 자르지 않게). 바꿨는지를 함께 돌려줌
        public static (List<Chapter> Chapters, bool Changed) SplitBareChapters(List<Chapter> chapters)
        {
            var titles = chapters.Select(c => c.Title).ToList();
            if (titles.Count < 2 || titles.Any(t => Sep.IsMatch(Noise.Replace(t, "")))) return (chapters, false);
            var pairs = new (string Song, string Artist)?[titles.Count];
            for (int i = 0; i < titles.Count; i++)
            {
                var m = ParenSplit.Match(titles[i].Trim());
                if (m.Success) pairs[i] = (m.Groups[1].Value, m.Groups[2].Value);
            }
            // 앞에서 찾은 가수, 그리고 두 챕터 이상의 끝에 같은 말(1~4단어)이 오면 그것도 가수로 봄
            var known = new HashSet<string>(pairs.Where(p => p != null).Select(p => p.Value.Artist.ToLowerInvariant()));
            foreach (var t in titles)
            {
                var w = t.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                for (int k = 1; k <= Math.Min(4, w.Length - 1); k++)
                {
                    string tail = string.Join(" ", w.Skip(w.Length - k));
                    if (titles.Count(x => x.ToLowerInvariant().EndsWith(" " + tail.ToLowerInvariant(), StringComparison.Ordinal)) >= 2)
                        known.Add(tail.ToLowerInvariant());
                }
            }
            for (int i = 0; i < titles.Count; i++)
            {
                if (pairs[i] != null) continue;
                string t = titles[i].Trim();
                var m = CjkTail.Match(t);
                if (!m.Success) m = CapsTail.Match(t);
                if (m.Success && !NotArtist.Contains(m.Groups[2].Value.ToUpperInvariant())) pairs[i] = (m.Groups[1].Value, m.Groups[2].Value);
            }
            // 되풀이되는 끝말은 곡명일 수도 있어 위 단서만으로 절반을 넘겨야 적용함
            if (pairs.Count(p => p != null) * 2 < titles.Count) return (chapters, false);
            for (int i = 0; i < titles.Count; i++)
            {
                string t = titles[i];
                string hit = known.Where(a => t.ToLowerInvariant().EndsWith(" " + a, StringComparison.Ordinal))
                    .OrderByDescending(a => a.Length).FirstOrDefault();
                if (hit != null && (pairs[i] == null || hit.Length > pairs[i].Value.Artist.Length))
                    pairs[i] = (t.Substring(0, t.Length - hit.Length).Trim(), t.Substring(t.Length - hit.Length));
            }
            var output = new List<Chapter>();
            for (int i = 0; i < chapters.Count; i++)
            {
                var c = chapters[i];
                string t = c.Title;
                if (pairs[i] is (string Song, string Artist) p)
                {
                    string song = p.Song.Trim(), artist = p.Artist.Trim();
                    var f = FeatTail.Match(artist);
                    if (f.Success)  // 'Aoyama Thelma (feat. Soulja)' → 피처링은 곡명 쪽으로
                    {
                        song = song + " " + f.Groups[1].Value;
                        artist = artist.Substring(0, f.Index).Trim();
                    }
                    t = artist + " - " + song;
                }
                output.Add(new Chapter(c.Start, c.End, t));
            }
            return (output, true);
        }

        /// 유튜브 정보에서 mp3 태그용 곡 정보를 뽑음
        /// 공식 음원 영상이면 유튜브가 주는 곡명·가수·앨범·연도를 쓰고, 없으면 제목을 나눔(영상은 '가수 - 곡명')
        public static MusicMeta Music(MediaInfo info, string title, TitleOrder order)
        {
            var o = new MusicMeta { Title = title ?? "" };
            if (order == TitleOrder.Video)
            {
                if (!string.IsNullOrEmpty(info.Track)) o.Title = info.Track;
                if (info.Artists.Count > 0) o.Artist = string.Join(", ", info.Artists);
                o.Album = info.Album;
                o.AlbumArtist = info.AlbumArtist;
                o.Year = info.Year;
                o.TrackNo = info.TrackNumber;
            }
            if (string.IsNullOrEmpty(o.Artist))
            {
                string raw = title ?? "";
                string text = Noise.Replace(raw, "").Trim();
                var parts = SplitSep(text);
                if (parts.Length == 2 && parts.All(x => x.Trim().Length > 0))
                {
                    bool songFirst = order == TitleOrder.SongFirst;
                    string song = (songFirst ? parts[0] : parts[1]).Trim();
                    string artist = songFirst ? parts[1] : parts[0];
                    if (song.Length > 1 && Quotes.IndexOf(song[0]) >= 0 && Quotes.IndexOf(song[song.Length - 1]) >= 0)
                        song = song.Substring(1, song.Length - 2).Trim();
                    o.Title = song;
                    o.Artist = artist.Trim();
                }
                else
                {
                    o.Title = text.Length > 0 ? text : raw;
                }
            }
            return o;
        }

        /// 채널 이름 끝의 ' - Topic'을 뗌
        public static string ChannelName(string uploader) => Regex.Replace(uploader ?? "", @"\s*-\s*Topic$", "");

        /// 챕터 분할 앨범의 앨범 가수: 유튜브 음원 정보의 가수, 없으면 채널 이름
        public static string AlbumArtistOf(MediaInfo info)
        {
            string a = string.Join(", ", info.Artists);
            if (a.Length > 0) return a;
            a = ChannelName(info.Uploader);
            return a.Length > 0 ? a : null;
        }

        static readonly Dictionary<string, string> GenreMap = new Dictionary<string, string>
        {
            ["Music"] = "Pop", ["Entertainment"] = "Soundtrack", ["Gaming"] = "Game", ["People & Blogs"] = "Podcast",
            ["News & Politics"] = "News", ["Education"] = "Classical", ["Howto & Style"] = "Misc",
            ["Science & Technology"] = "Tech", ["Film & Animation"] = "Anime OST", ["Sports"] = "Sports", ["Comedy"] = "Comedy",
        };

        public static string Genre(string category) => category != null && GenreMap.TryGetValue(category, out string g) ? g : "Misc";

        /// mp3에 쓸 기본 태그. customTitle이 있으면 그 이름을 곡명으로 씀
        public static MusicMeta Tags(MediaInfo info, string title, TitleOrder order, string customTitle)
        {
            var m = Music(info, title, order);
            string t = CleanTitle(string.IsNullOrEmpty(customTitle) ? m.Title : customTitle);
            if (t.Length == 0) t = "Unknown Title";
            string artist = CleanTitle(m.Artist ?? "");
            if (artist.Length == 0) artist = ChannelName(info.Uploader);
            if (artist.Length == 0) artist = "Unknown Artist";
            return new MusicMeta
            {
                Title = Util.Cut(t, 100),
                Artist = Util.Cut(artist, 100),
                Album = NullIfEmpty(CleanTitle(m.Album ?? "")),
                AlbumArtist = NullIfEmpty(CleanTitle(m.AlbumArtist ?? "")),
                Year = NullIfEmpty(m.Year),
                TrackNo = NullIfEmpty(m.TrackNo),
            };
        }

        static string NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;

        // MARK: 앨범 번호

        static readonly Regex NumberPrefix = new Regex(@"^(_new [\d.]+|\d{1,3})\s*-\s*");

        /// 앨범 폴더의 곡 파일 이름에서 앞 번호를 떼어 새 번호를 붙임. '1999 - …' 같은 곡명은 번호로 보지 않음
        public static string Renumber(string fileName, int index, int total)
        {
            int width = Math.Max(2, total.ToString(CultureInfo.InvariantCulture).Length);
            return index.ToString(CultureInfo.InvariantCulture).PadLeft(width, '0') + " - " + NumberPrefix.Replace(fileName, "", 1);
        }

        /// 챕터별 파일 이름: '01 - 제목.mp3'
        public static string NumberedName(int index, int total, string title, string ext)
        {
            int width = Math.Max(2, total.ToString(CultureInfo.InvariantCulture).Length);
            return index.ToString(CultureInfo.InvariantCulture).PadLeft(width, '0') + " - " + Sanitize(title) + "." + ext;
        }

        // MARK: 주소

        static readonly Regex UrlRe = new Regex(
            @"(?:https?://)?(?:[\w-]+\.)*(?:youtube\.com|youtu\.be|youtube-nocookie\.com)/[^\s""'<>]+|https?://[^\s""'<>]+", IC);

        /// 붙여 넣은 글에서 주소를 뽑음. 따옴표·괄호 같은 끝 글자는 떼고 중복은 뺌
        public static List<string> ExtractUrls(string text)
        {
            var list = new List<string>();
            foreach (Match m in UrlRe.Matches(text ?? ""))
            {
                string u = m.Value.Replace("\\", "").TrimEnd(')', '.', ',', ';', ']', '>');
                if (!u.StartsWith("http", StringComparison.OrdinalIgnoreCase)) u = "https://" + u;
                if (!list.Contains(u)) list.Add(u);
            }
            return list;
        }

        static string Query(string url, string key)
        {
            int q = url.IndexOf('?');
            if (q < 0) return null;
            string query = url.Substring(q + 1);
            int hash = query.IndexOf('#');
            if (hash >= 0) query = query.Substring(0, hash);
            foreach (var part in query.Split('&'))
            {
                int eq = part.IndexOf('=');
                if (eq > 0 && part.Substring(0, eq) == key) return Uri.UnescapeDataString(part.Substring(eq + 1));
            }
            return null;
        }

        /// 주소의 영상 ID와 재생목록 ID. 유튜브 주소가 아니면 둘 다 null
        public static (string Video, string List) VideoAndList(string url)
        {
            if (!YouTube.IsYouTubeURL(url)) return (null, null);
            var uri = new Uri(url);
            string v = Query(url, "v");
            if (string.IsNullOrEmpty(v) && uri.Host.EndsWith("youtu.be", StringComparison.OrdinalIgnoreCase))
                v = uri.AbsolutePath.Trim('/').Split('/')[0];
            if (string.IsNullOrEmpty(v))
            {
                var m = Regex.Match(uri.AbsolutePath, @"^/(?:shorts|live|embed)/([\w-]{11})");
                if (m.Success) v = m.Groups[1].Value;
            }
            string list = Query(url, "list");
            return (string.IsNullOrEmpty(v) ? null : v, string.IsNullOrEmpty(list) ? null : list);
        }

        /// 같은 영상·재생목록인지 비교하는 열쇠
        public static string UrlKey(string url)
        {
            var (v, list) = VideoAndList(url);
            if (list != null && (v == null || IsMix(list))) return "l:" + list;
            return v != null ? "v:" + v : url.TrimEnd('/');
        }

        public static string OnlyVideo(string url) => "https://www.youtube.com/watch?v=" + Uri.EscapeDataString(VideoAndList(url).Video ?? "");

        /// 재생목록 전체를 읽을 주소. 자동 믹스는 재생목록 페이지가 없어 영상 주소에 붙은 채로 읽음
        public static string OnlyList(string url)
        {
            var (video, list) = VideoAndList(url);
            string id = Uri.EscapeDataString(list ?? "");
            return IsMix(list) && video != null ? OnlyVideo(url) + "&list=" + id : "https://www.youtube.com/playlist?list=" + id;
        }

        /// 자동 믹스에서 가져올 최대 곡 수(믹스는 끝없이 이어질 수 있음)
        public const int MixLimit = 50;

        /// 유튜브가 자동으로 만드는 믹스
        public static bool IsMix(string list) => list != null && (list.StartsWith("RD") || list.StartsWith("UL"));

        /// 믹스를 상한까지만 읽는 yt-dlp 인자. 믹스가 아니면 비어 있음
        public static string[] MixLimitArgs(string url) =>
            IsMix(VideoAndList(url).List) ? new[] { "--playlist-items", ":" + MixLimit } : new string[0];

        /// 상한에서 끊은 믹스임을 알리는 문구. 아니면 빈 글
        public static string MixNote(string url, int count) =>
            IsMix(VideoAndList(url).List) && count >= MixLimit ? $" · 믹스 {MixLimit}곡까지" : "";

        /// 좋아요·나중에 볼 동영상 목록은 로그인이 필요한 개인 목록이라 영상만 받음
        public static bool IsPersonalList(string list) =>
            list != null && (list.StartsWith("LL") || list.StartsWith("WL"));

        // MARK: 화질

        public static readonly string[] VideoQualities = { "최고", "2160p", "1440p", "1080p", "720p", "480p" };
        public static readonly string[] VideoCodecs = { "최고 화질 (AV1·VP9 포함)", "호환 우선 (H.264·AAC)" };
        public static readonly string[] ChapterModes = { "사용 안 함", "한 파일에 챕터 표시", "챕터별 파일로 분할" };

        /// yt-dlp 형식 선택 문구
        public static string VideoFormat(string quality, int codec)
        {
            string h = quality == "최고" || string.IsNullOrEmpty(quality) ? "" : $"[height<={quality.TrimEnd('p')}]";
            string best = $"bestvideo*{h}+bestaudio/best{h}";
            return codec == 1 ? $"bestvideo[vcodec^=avc1]{h}+bestaudio[acodec^=mp4a]/best[vcodec^=avc1]{h}/{best}" : best;
        }

        // MARK: 오류 문구

        static readonly (Regex Pattern, string Short, string Hint)[] Errors =
        {
            (new Regex(@"Sign in to confirm you.?re not a bot|not a bot", IC), "유튜브가 로봇이 아닌지 확인을 요구합니다",
                "받기 창의 '로그인 정보'에서 유튜브에 로그인한 브라우저를 고른 뒤 다시 받아 주세요"),
            (new Regex(@"confirm your age|age.restricted|inappropriate for some users", IC), "연령 제한 영상입니다",
                "받기 창의 '로그인 정보'에서 유튜브에 로그인한 브라우저를 고르면 받을 수 있습니다"),
            (new Regex(@"Private video", IC), "비공개 영상입니다", ""),
            (new Regex(@"members.only|Join this channel", IC), "채널 회원 전용 영상입니다", "회원으로 로그인한 브라우저를 고르면 받을 수 있습니다"),
            (new Regex(@"live event will begin|Premieres in|is_upcoming", IC), "아직 시작하지 않은 라이브·최초 공개입니다", "방송이 끝난 뒤 받아 주세요"),
            (new Regex(@"Video unavailable|This video is (?:not available|unavailable)|has been removed|account associated", IC),
                "볼 수 없는 영상입니다", "삭제됐거나 이 지역에서 막힌 영상입니다"),
            (new Regex(@"HTTP Error 429|Too Many Requests", IC), "요청이 너무 많아 유튜브가 잠시 막았습니다", "몇 분 뒤 다시 받거나 동시 작업 수를 줄여 주세요"),
            (new Regex(@"HTTP Error 403|Forbidden", IC), "유튜브가 받기를 거절했습니다 (403, 3번 다시 시도함)",
                "환경설정 > 업데이트에서 yt-dlp·deno를 최신으로 맞춘 뒤 다시 받아 주세요"),
            (new Regex(@"Requested format is not available", IC), "고른 화질·코덱의 영상이 없습니다", "화질을 '최고'로 바꿔 다시 받아 주세요"),
            (new Regex(@"could not find .* cookies|cookies? database|Operation not permitted.*Cookies|failed to decrypt|Could not copy .*cookie", IC | RegexOptions.Singleline),
                "브라우저 로그인 정보를 읽지 못했습니다", "그 브라우저를 모두 닫고 다시 시도해 주세요"),
            (new Regex(@"Errno 28|No space left|not enough space|디스크 공간", IC), "디스크 공간이 모자랍니다", "저장 폴더나 임시 폴더의 공간을 비워 주세요"),
            (new Regex(@"Errno 13|Permission denied|Access (?:to the path .* )?is denied", IC | RegexOptions.Singleline), "파일을 쓸 권한이 없습니다",
                "저장 폴더를 바꾸거나, 그 파일을 연 프로그램을 닫아 주세요"),
            (new Regex(@"WinError 32|being used by another process", IC), "다른 프로그램이 파일을 쓰고 있습니다",
                "Dropbox·백신 등이 잡고 있을 수 있습니다. 잠시 뒤 다시 받아 주세요"),
        };

        static readonly Regex Offline = new Regex(
            @"No such host is known|Name or service not known|Failed to resolve|getaddrinfo failed|Network is unreachable|No route to host|WinError 1005[01]|WinError 10065", IC);

        /// 영상이 아니라 인터넷 연결 때문에 실패했는지
        public static bool IsOffline(string message) => Offline.IsMatch(message ?? "");

        /// 엔진 오류를 짧은 설명과 도움말로
        public static (string Short, string Hint) Friendly(string message)
        {
            message = message ?? "";
            foreach (var (p, s, h) in Errors)
                if (p.IsMatch(message)) return (s, h);
            var lines = message.Trim().Split('\n');
            string line = lines.Length > 0 ? lines[lines.Length - 1].Trim() : "";
            line = Regex.Replace(line, @"^(ERROR:\s*)?(\[[^\]]+\]\s*)?([\w-]{11}:\s*)?", "");
            line = Util.Cut(line, 160);
            return (line.Length > 0 ? line : "알 수 없는 오류", "");
        }
    }
}
