using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SoriAmp.Core
{
    public sealed class TagInfo
    {
        public string Title = "";
        public string Artist = "";
        public string Album = "";
        public string Year = "";
        public string Comment = "";
        public string Genre = "";
        public string Track = "";

        public bool IsEmpty => new[] { Title, Artist, Album, Year, Comment, Genre, Track }.All(string.IsNullOrEmpty);

        public TagInfo Clone() => (TagInfo)MemberwiseClone();

        // 비어 있는 칸만 other로 채운 새 값
        public TagInfo Filling(TagInfo other)
        {
            var r = Clone();
            if (string.IsNullOrEmpty(r.Title)) r.Title = other.Title;
            if (string.IsNullOrEmpty(r.Artist)) r.Artist = other.Artist;
            if (string.IsNullOrEmpty(r.Album)) r.Album = other.Album;
            if (string.IsNullOrEmpty(r.Year)) r.Year = other.Year;
            if (string.IsNullOrEmpty(r.Comment)) r.Comment = other.Comment;
            if (string.IsNullOrEmpty(r.Genre)) r.Genre = other.Genre;
            if (string.IsNullOrEmpty(r.Track)) r.Track = other.Track;
            return r;
        }
    }

    // mp3의 ID3v1·ID3v2(2.2/2.3/2.4) 태그 읽기와 ID3v2 쓰기
    // 쓸 때 앨범 그림(APIC) 같은 다른 프레임은 그대로 남김
    public static class ID3
    {
        internal sealed class RawFrame
        {
            public string Id;
            public byte[] Flags;
            public byte[] Content;

            public RawFrame(string id, byte[] flags, byte[] content)
            {
                Id = id;
                Flags = flags;
                Content = content;
            }
        }

        internal sealed class V2Tag
        {
            public byte Major;
            public int TotalLength;      // 헤더·꼬리 포함, 파일 맨 앞에서 차지하는 길이
            public List<RawFrame> Frames;
            public TagInfo Info;
        }

        public static readonly IReadOnlyList<string> Genres = new[]
        {
            "Blues", "Classic Rock", "Country", "Dance", "Disco", "Funk", "Grunge", "Hip-Hop", "Jazz", "Metal",
            "New Age", "Oldies", "Other", "Pop", "R&B", "Rap", "Reggae", "Rock", "Techno", "Industrial",
            "Alternative", "Ska", "Death Metal", "Pranks", "Soundtrack", "Euro-Techno", "Ambient", "Trip-Hop",
            "Vocal", "Jazz+Funk", "Fusion", "Trance", "Classical", "Instrumental", "Acid", "House", "Game",
            "Sound Clip", "Gospel", "Noise", "AlternRock", "Bass", "Soul", "Punk", "Space", "Meditative",
            "Instrumental Pop", "Instrumental Rock", "Ethnic", "Gothic", "Darkwave", "Techno-Industrial",
            "Electronic", "Pop-Folk", "Eurodance", "Dream", "Southern Rock", "Comedy", "Cult", "Gangsta", "Top 40",
            "Christian Rap", "Pop/Funk", "Jungle", "Native American", "Cabaret", "New Wave", "Psychadelic", "Rave",
            "Showtunes", "Trailer", "Lo-Fi", "Tribal", "Acid Punk", "Acid Jazz", "Polka", "Retro", "Musical",
            "Rock & Roll", "Hard Rock",
        };

        static readonly Encoding Utf16LEStrict = new UnicodeEncoding(false, false, true);
        static readonly Encoding Utf16BEStrict = new UnicodeEncoding(true, false, true);

        // 읽기

        // 파일 전체를 읽지 않고 앞쪽 ID3v2 태그와 끝 128바이트만 읽음
        public static TagInfo Read(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var head = ReadTagBytes(fs);
                    var v2 = (head == null ? null : ReadV2(head))?.Info ?? new TagInfo();
                    TagInfo v1 = null;
                    if (fs.Length >= 128)
                    {
                        fs.Seek(-128, SeekOrigin.End);
                        v1 = ReadV1(ReadExactly(fs, 128));
                    }
                    var merged = v2.Filling(v1 ?? new TagInfo());
                    return merged.IsEmpty ? null : merged;
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException)
            {
                return null;
            }
        }

        // 사용자 정의 글(TXXX, 예: REPLAYGAIN_TRACK_GAIN)과 가사(USLT)
        public static (Dictionary<string, string> UserText, string Lyrics) Extras(string path)
        {
            var tag = ReadTagFile(path);
            return tag == null ? (new Dictionary<string, string>(), null) : Extras(tag.Frames);
        }

        internal static (Dictionary<string, string> UserText, string Lyrics) Extras(IEnumerable<RawFrame> frames)
        {
            var text = new Dictionary<string, string>();
            string lyrics = null;
            foreach (var f in frames)
            {
                switch (f.Id)
                {
                    case "TXXX":
                    case "TXX":
                        if (DecodeUserText(f.Content) is var kv && kv != null && kv.Value.Key.Length > 0) text[kv.Value.Key] = kv.Value.Value;
                        break;
                    case "USLT":
                    case "ULT":
                        if (lyrics == null)
                        {
                            var s = DecodeComment(f.Content).Trim();
                            if (s.Length > 0) lyrics = s;
                        }
                        break;
                }
            }
            return (text, lyrics);
        }

        // 앨범 그림(APIC, 2.2는 PIC) 가운데 첫 번째의 그림 데이터. 없으면 null
        public static byte[] Picture(string path)
        {
            var tag = ReadTagFile(path);
            if (tag == null) return null;
            foreach (var f in tag.Frames)
            {
                if (f.Id != "APIC" && f.Id != "PIC") continue;
                var c = f.Content;
                if (tag.Major == 4 && f.Flags.Length == 2)
                {
                    // 압축·암호화된 프레임은 풀 수 없으니 건너뜀
                    if ((f.Flags[1] & 0x0C) != 0) continue;
                    if ((f.Flags[1] & 0x02) != 0) c = RemoveUnsync(c);
                    if ((f.Flags[1] & 0x01) != 0) c = c.Length >= 4 ? c.Skip(4).ToArray() : new byte[0];
                }
                else if (f.Flags.Length == 2 && (f.Flags[1] & 0xC0) != 0)
                {
                    continue;  // 2.3의 압축·암호화 표시
                }
                var data = PictureData(c, f.Id == "PIC");
                if (data != null) return data;
            }
            return null;
        }

        // 인코딩 1바이트 + (MIME 문자열 0 | 형식 3글자) + 그림 종류 1바이트 + 설명 + 그림 데이터
        internal static byte[] PictureData(byte[] c, bool v22)
        {
            if (c.Length < 2) return null;
            byte enc = c[0];
            int i = 1;
            if (v22)
            {
                i += 3;
            }
            else
            {
                while (i < c.Length && c[i] != 0) i++;
                i++;
            }
            i++;  // 그림 종류
            if (i > c.Length) return null;
            bool wide = enc == 1 || enc == 2;
            if (wide)
            {
                while (i + 1 < c.Length && !(c[i] == 0 && c[i + 1] == 0)) i += 2;
                i += 2;
            }
            else
            {
                while (i < c.Length && c[i] != 0) i++;
                i++;
            }
            if (i >= c.Length) return null;
            var data = new byte[c.Length - i];
            Array.Copy(c, i, data, 0, data.Length);
            return data;
        }

        // 인코딩 1바이트 + 설명 + 값
        internal static KeyValuePair<string, string>? DecodeUserText(byte[] content)
        {
            if (content.Length <= 1) return null;
            byte enc = content[0];
            var rest = content.Skip(1).ToArray();
            bool wide = enc == 1 || enc == 2;
            int i = 0;
            if (wide)
            {
                while (i + 1 < rest.Length && !(rest[i] == 0 && rest[i + 1] == 0)) i += 2;
            }
            else
            {
                while (i < rest.Length && rest[i] != 0) i++;
            }
            var key = DecodeString(rest.Take(i).ToArray(), enc);
            int start = Math.Min(rest.Length, i + (wide ? 2 : 1));
            // UTF-16 값은 BOM이 따로 붙으므로 설명과 따로 풂
            return new KeyValuePair<string, string>(key, DecodeString(rest.Skip(start).ToArray(), enc));
        }

        // data의 끝 128바이트를 봄
        public static TagInfo ReadV1(byte[] data)
        {
            if (data.Length < 128) return null;
            var b = new byte[128];
            Array.Copy(data, data.Length - 128, b, 0, 128);
            if (b[0] != 0x54 || b[1] != 0x41 || b[2] != 0x47) return null;  // "TAG"
            string Field(int start, int len)
            {
                var part = new byte[len];
                Array.Copy(b, start, part, 0, len);
                return TextDecoding.DecodeLegacy(part);
            }
            var t = new TagInfo
            {
                Title = Field(3, 30),
                Artist = Field(33, 30),
                Album = Field(63, 30),
                Year = Field(93, 4),
            };
            // ID3v1.1: 설명 칸 29번째 바이트가 0이면 30번째가 트랙 번호
            if (b[125] == 0 && b[126] != 0)
            {
                t.Comment = Field(97, 28);
                t.Track = b[126].ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            else
            {
                t.Comment = Field(97, 30);
            }
            if (b[127] < Genres.Count) t.Genre = Genres[b[127]];
            return t;
        }

        static byte[] ReadExactly(Stream s, int count)
        {
            var buf = new byte[count];
            int got = 0;
            while (got < count)
            {
                int n = s.Read(buf, got, count - got);
                if (n <= 0) break;
                got += n;
            }
            if (got < count) Array.Resize(ref buf, got);
            return buf;
        }

        // 파일 맨 앞의 ID3v2 태그 바이트(헤더 포함). 태그가 없으면 null
        static byte[] ReadTagBytes(Stream s)
        {
            s.Seek(0, SeekOrigin.Begin);
            var h = ReadExactly(s, 10);
            if (h.Length < 10 || h[0] != 0x49 || h[1] != 0x44 || h[2] != 0x33) return null;
            int size = Syncsafe(h[6], h[7], h[8], h[9]);
            var body = ReadExactly(s, size);
            var all = new byte[10 + body.Length];
            Array.Copy(h, all, 10);
            Array.Copy(body, 0, all, 10, body.Length);
            return all;
        }

        static V2Tag ReadTagFile(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var head = ReadTagBytes(fs);
                    return head == null ? null : ReadV2(head);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException)
            {
                return null;
            }
        }

        internal static V2Tag ReadV2(byte[] data)
        {
            if (data.Length < 10) return null;
            var h = data;
            if (h[0] != 0x49 || h[1] != 0x44 || h[2] != 0x33) return null;  // "ID3"
            byte major = h[3];
            if (major < 2 || major > 4) return null;
            byte flags = h[5];
            int size = Syncsafe(h[6], h[7], h[8], h[9]);
            int footer = (major == 4 && (flags & 0x10) != 0) ? 10 : 0;
            if (data.Length < 10 + size) return null;
            var body = new byte[size];
            Array.Copy(data, 10, body, 0, size);
            if ((flags & 0x80) != 0 && major < 4) body = RemoveUnsync(body);

            int pos = 0;
            if ((flags & 0x40) != 0 && body.Length >= 4)
            {
                pos = major == 4 ? Syncsafe(body[0], body[1], body[2], body[3]) : BE32(body, 0) + 4;
            }

            var frames = new List<RawFrame>();
            var info = new TagInfo();
            int headerSize = major == 2 ? 6 : 10;
            while (pos >= 0 && pos + headerSize <= body.Length)
            {
                if (body[pos] == 0) break;
                string id;
                int frameSize;
                var frameFlags = new byte[0];
                if (major == 2)
                {
                    id = Encoding.UTF8.GetString(body, pos, 3);
                    frameSize = body[pos + 3] << 16 | body[pos + 4] << 8 | body[pos + 5];
                }
                else
                {
                    id = Encoding.UTF8.GetString(body, pos, 4);
                    frameSize = major == 4 ? FrameSizeV4(body, pos) : BE32(body, pos + 4);
                    frameFlags = new[] { body[pos + 8], body[pos + 9] };
                    // 태그 전체에만 적힌 되돌림 표시는 다시 쓸 때 사라지므로 프레임에 옮겨 적음
                    if (major == 4 && (flags & 0x80) != 0) frameFlags[1] |= 0x02;
                }
                int start = pos + headerSize;
                if (frameSize <= 0 || start + frameSize > body.Length || start + frameSize < 0) break;
                var content = new byte[frameSize];
                Array.Copy(body, start, content, 0, frameSize);
                frames.Add(new RawFrame(id, frameFlags, content));
                Apply(id, content, info);
                pos = start + frameSize;
            }
            var comment = MainComment(frames);
            if (comment != null) info.Comment = DecodeComment(comment.Content);
            return new V2Tag { Major = major, TotalLength = 10 + size + footer, Frames = frames, Info = info };
        }

        // 2.4의 프레임 크기는 바이트마다 7비트만 쓰는데, 옛 iTunes는 2.3처럼 8비트로 씀. 다음 프레임이 이어지는 쪽을 고름
        static int FrameSizeV4(byte[] body, int pos)
        {
            int safe = Syncsafe(body[pos + 4], body[pos + 5], body[pos + 6], body[pos + 7]), plain = BE32(body, pos + 4);
            if (safe == plain) return safe;
            bool Follows(int size)
            {
                long next = (long)pos + 10 + size;
                if (size < 0 || next > body.Length) return false;
                if (next + 4 > body.Length || body[next] == 0) return true;
                for (long i = next; i < next + 4; i++)
                    if (!(body[i] >= 'A' && body[i] <= 'Z' || body[i] >= '0' && body[i] <= '9')) return false;
                return true;
            }
            bool isSafe = (body[pos + 4] | body[pos + 5] | body[pos + 6] | body[pos + 7]) < 0x80;
            return isSafe && (Follows(safe) || !Follows(plain)) ? safe : plain;
        }

        // 사용자가 보는 설명. 다른 프로그램이 이름을 붙여 넣은 것(iTunNORM 등)보다 이름 없는 것을 먼저 고름
        static RawFrame MainComment(IEnumerable<RawFrame> frames)
        {
            var all = frames.Where(f => f.Id == "COMM" || f.Id == "COM").ToList();
            string Name(RawFrame f) => f.Content.Length > 4
                ? DecodeUserText(f.Content.Take(1).Concat(f.Content.Skip(4)).ToArray())?.Key ?? "" : "";
            return all.FirstOrDefault(f => Name(f).Length == 0) ?? all.FirstOrDefault(f => !Name(f).StartsWith("iTun", StringComparison.Ordinal));
        }

        // 2.2의 세 글자 이름을 2.3 이름으로. 내용은 그림(PIC)만 다르고 나머지는 같음
        static readonly Dictionary<string, string> V22Names = (
            "TT1 TIT1 TT2 TIT2 TT3 TIT3 TP1 TPE1 TP2 TPE2 TP3 TPE3 TP4 TPE4 TAL TALB TYE TYER TCO TCON TRK TRCK TPA TPOS TPB TPUB " +
            "TCM TCOM TEN TENC TCR TCOP TBP TBPM TKE TKEY TLA TLAN TLE TLEN TMT TMED TOA TOPE TOF TOFN TOL TOLY TOR TORY TOT TOAL " +
            "TRC TSRC TSI TSIZ TSS TSSE TXT TEXT TDA TDAT TIM TIME TCP TCMP TS2 TSO2 TSA TSOA TSC TSOC TSP TSOP TST TSOT TXX TXXX " +
            "COM COMM ULT USLT PIC APIC UFI UFID IPL IPLS CNT PCNT POP POPM GEO GEOB MCI MCDI " +
            "WAF WOAF WAR WOAR WAS WOAS WCM WCOM WCP WCOP WPB WPUB WXX WXXX")
            .Split(' ').Select((name, i) => (name, i)).GroupBy(x => x.i / 2).ToDictionary(g => g.First().name, g => g.Last().name);

        // 다시 쓸 수 있는 모양의 프레임. 2.2 태그는 2.3으로 바꿈
        static List<RawFrame> Writable(V2Tag tag)
        {
            if (tag == null) return new List<RawFrame>();
            if (tag.Major != 2) return tag.Frames.ToList();
            return tag.Frames.Where(f => V22Names.ContainsKey(f.Id)).Select(f =>
            {
                var content = f.Content;
                if (f.Id == "PIC" && content.Length > 4)
                {
                    string format = Encoding.ASCII.GetString(content, 1, 3);
                    string mime = format == "JPG" ? "image/jpeg" : format == "PNG" ? "image/png" : format;
                    content = content.Take(1).Concat(Encoding.ASCII.GetBytes(mime + "\0")).Concat(content.Skip(4)).ToArray();
                }
                return new RawFrame(V22Names[f.Id], new byte[] { 0, 0 }, content);
            }).ToList();
        }

        // 태그와 그 뒤의 소리를 이은 파일 내용
        static List<byte> Join(byte major, IEnumerable<RawFrame> frames, IEnumerable<byte> audio)
        {
            var body = new List<byte>();
            foreach (var f in frames)
            {
                body.AddRange(Encoding.UTF8.GetBytes(f.Id).Take(4));
                body.AddRange(major == 4 ? ToSyncsafe(f.Content.Length) : ToBE32(f.Content.Length));
                body.AddRange(f.Flags.Length == 2 ? f.Flags : new byte[] { 0, 0 });
                body.AddRange(f.Content);
            }
            body.AddRange(new byte[1024]);  // 다음에 고칠 때 쓸 여유 공간

            var output = new List<byte> { 0x49, 0x44, 0x33, major, 0, 0 };
            output.AddRange(ToSyncsafe(body.Count));
            output.AddRange(body);
            output.AddRange(audio);
            return output;
        }

        static void Apply(string id, byte[] content, TagInfo info)
        {
            switch (id)
            {
                case "TIT2": case "TT2": info.Title = DecodeText(content); break;
                case "TPE1": case "TP1": info.Artist = DecodeText(content); break;
                case "TALB": case "TAL": info.Album = DecodeText(content); break;
                case "TYER": case "TDRC": case "TYE":
                    if (info.Year.Length == 0)
                    {
                        var y = DecodeText(content);
                        info.Year = y.Length > 4 ? y.Substring(0, 4) : y;
                    }
                    break;
                case "TCON": case "TCO": info.Genre = NormalizeGenre(DecodeText(content)); break;
                case "TRCK": case "TRK": info.Track = DecodeText(content); break;
            }
        }

        // "(13)", "13", "(13)Pop" 같은 숫자 장르를 이름으로 바꿈
        internal static string NormalizeGenre(string g)
        {
            var s = g;
            int close;
            if (s.StartsWith("(", StringComparison.Ordinal) && (close = s.IndexOf(')')) >= 0)
            {
                var num = s.Substring(1, close - 1);
                var rest = s.Substring(close + 1);
                if (rest.Length > 0) return rest;
                s = num;
            }
            if (Util.ParseInt(s) is int n && n >= 0 && n < Genres.Count) return Genres[n];
            return s;
        }

        internal static string DecodeText(byte[] content)
        {
            if (content.Length == 0) return "";
            return DecodeString(content.Skip(1).ToArray(), content[0]);
        }

        internal static string DecodeComment(byte[] content)
        {
            if (content.Length <= 4) return "";
            byte enc = content[0];
            var rest = content.Skip(4).ToArray();  // 인코딩 1바이트 + 언어 3바이트 다음
            bool wide = enc == 1 || enc == 2;
            int i = 0;
            // 설명(description) 문자열을 건너뜀
            if (wide)
            {
                while (i + 1 < rest.Length && !(rest[i] == 0 && rest[i + 1] == 0)) i += 2;
                i += 2;
            }
            else
            {
                while (i < rest.Length && rest[i] != 0) i++;
                i++;
            }
            if (i > rest.Length) return "";
            return DecodeString(rest.Skip(i).ToArray(), enc);
        }

        internal static string DecodeString(byte[] bytes, byte encoding)
        {
            string s;
            switch (encoding)
            {
                case 1:
                {
                    // BOM으로 바이트 순서를 정함. BOM이 없으면 Windows 태거가 흔히 쓰는 리틀엔디언으로 봄
                    var b = TrimWideNull(bytes);
                    if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) s = TryDecode(Utf16BEStrict, b, 2);
                    else if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) s = TryDecode(Utf16LEStrict, b, 2);
                    else s = TryDecode(Utf16LEStrict, b, 0);
                    break;
                }
                case 2:
                    s = TryDecode(Utf16BEStrict, TrimWideNull(bytes), 0);
                    break;
                case 3:
                {
                    int n = Array.IndexOf(bytes, (byte)0);
                    s = Encoding.UTF8.GetString(bytes, 0, n < 0 ? bytes.Length : n);
                    break;
                }
                default:
                    s = TextDecoding.DecodeLegacy(bytes);
                    break;
            }
            int nul = s.IndexOf('\0');
            if (nul >= 0) s = s.Substring(0, nul);
            return Util.TrimWs(s);
        }

        static string TryDecode(Encoding e, byte[] b, int start)
        {
            try { return e.GetString(b, start, b.Length - start); }
            catch (DecoderFallbackException) { return ""; }
        }

        static byte[] TrimWideNull(byte[] b)
        {
            int i = 0;
            if (b.Length >= 2 && ((b[0] == 0xFF && b[1] == 0xFE) || (b[0] == 0xFE && b[1] == 0xFF))) i = 2;
            while (i + 1 < b.Length)
            {
                if (b[i] == 0 && b[i + 1] == 0) return b.Take(i).ToArray();
                i += 2;
            }
            return b;
        }

        // 쓰기

        // ID3v2 태그를 새로 쓰고, 파일에 ID3v1 태그가 있으면 그것도 맞춰 고침
        // 같은 폴더의 임시 파일에 다 쓴 뒤 바꿔치기함
        public static void Write(TagInfo info, string path)
        {
            byte[] data;
            try { data = File.ReadAllBytes(path); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                throw new IOException("파일을 읽을 수 없음: " + path, e);
            }
            var old = ReadV2(data);
            // 2.4 태그였으면 2.4로, 그 밖에는 가장 널리 읽히는 2.3으로 씀
            byte major = old?.Major == 4 ? (byte)4 : (byte)3;
            var managed = new HashSet<string> { "TIT2", "TPE1", "TALB", "TYER", "TDRC", "TCON", "TRCK" };
            var kept = Writable(old).Where(f => !managed.Contains(f.Id)).ToList();
            kept.Remove(MainComment(kept));

            var frames = new List<RawFrame>();
            void Text(string id, string value)
            {
                if (string.IsNullOrEmpty(value)) return;
                frames.Add(new RawFrame(id, new byte[] { 0, 0 }, EncodeText(value, major)));
            }
            Text("TIT2", info.Title);
            Text("TPE1", info.Artist);
            Text("TALB", info.Album);
            Text(major == 4 ? "TDRC" : "TYER", info.Year);
            Text("TCON", info.Genre);
            Text("TRCK", info.Track);
            if (!string.IsNullOrEmpty(info.Comment))
                frames.Add(new RawFrame("COMM", new byte[] { 0, 0 }, EncodeComment(info.Comment, major)));
            frames.AddRange(kept);

            int audioStart = Math.Min(old?.TotalLength ?? 0, data.Length);
            var audio = new byte[data.Length - audioStart];
            Array.Copy(data, audioStart, audio, 0, audio.Length);

            int n = audio.Length;
            if (n >= 128 && audio[n - 128] == 0x54 && audio[n - 127] == 0x41 && audio[n - 126] == 0x47)
            {
                var existing = new byte[128];
                Array.Copy(audio, n - 128, existing, 0, 128);
                var v1 = BuildV1(info, existing);
                Array.Copy(v1, 0, audio, n - 128, 128);
            }
            Util.WriteAtomic(path, Join(major, frames, audio).ToArray());
        }

        /// 텍스트 프레임 몇 개만 바꿔 씀(예: TALB·TPE2·TRCK). 값이 비면 그 프레임을 뺌. 다른 프레임은 그대로 둠
        /// 태그가 없으면 2.3 태그를 새로 만들고, 2.2 태그는 2.3으로 바꿈
        public static void SetFrames(string path, IDictionary<string, string> values)
        {
            byte[] data;
            try { data = File.ReadAllBytes(path); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                throw new IOException("파일을 읽을 수 없음: " + path, e);
            }
            var old = ReadV2(data);
            byte major = old?.Major == 4 ? (byte)4 : (byte)3;
            var frames = Writable(old).Where(f => !values.ContainsKey(f.Id)).ToList();
            int at = 0;
            foreach (var kv in values)
            {
                if (string.IsNullOrEmpty(kv.Value)) continue;
                frames.Insert(at++, new RawFrame(kv.Key, new byte[] { 0, 0 }, EncodeText(kv.Value, major)));
            }
            Util.WriteAtomic(path, Join(major, frames, data.Skip(Math.Min(old?.TotalLength ?? 0, data.Length))).ToArray());
        }

        /// 프레임 하나의 텍스트(없으면 "")
        public static string FrameText(string path, string id)
        {
            byte[] head;
            try
            {
                using (var fs = File.OpenRead(path))
                {
                    var h = new byte[10];
                    if (fs.Read(h, 0, 10) < 10 || h[0] != 0x49 || h[1] != 0x44 || h[2] != 0x33) return "";
                    int size = Syncsafe(h[6], h[7], h[8], h[9]) + 10;
                    head = new byte[Math.Min(size, (int)fs.Length)];
                    fs.Position = 0;
                    fs.Read(head, 0, head.Length);
                }
            }
            catch { return ""; }
            var tag = ReadV2(head);
            var f = tag?.Frames.FirstOrDefault(x => x.Id == id);
            return f == null ? "" : DecodeText(f.Content);
        }

        internal static byte[] EncodeText(string s, byte major)
        {
            if (major == 4) return new byte[] { 3 }.Concat(Encoding.UTF8.GetBytes(s)).ToArray();
            return new byte[] { 1, 0xFF, 0xFE }.Concat(Encoding.Unicode.GetBytes(s)).ToArray();
        }

        internal static byte[] EncodeComment(string s, byte major)
        {
            var lang = Encoding.ASCII.GetBytes("eng");
            if (major == 4) return new byte[] { 3 }.Concat(lang).Concat(new byte[] { 0 }).Concat(Encoding.UTF8.GetBytes(s)).ToArray();
            return new byte[] { 1 }.Concat(lang).Concat(new byte[] { 0xFF, 0xFE, 0, 0, 0xFF, 0xFE }).Concat(Encoding.Unicode.GetBytes(s)).ToArray();
        }

        internal static byte[] BuildV1(TagInfo info, byte[] existing)
        {
            var b = (byte[])existing.Clone();
            void Put(string s, int start, int len)
            {
                var bytes = TextDecoding.Cp949.GetBytes(s ?? "");
                // 한글 글자 중간에서 잘리지 않게 2바이트 글자 경계에서 자름
                if (bytes.Length > len)
                {
                    int cut = 0;
                    while (cut < len)
                    {
                        int w = bytes[cut] >= 0x80 ? 2 : 1;
                        if (cut + w > len) break;
                        cut += w;
                    }
                    bytes = bytes.Take(cut).ToArray();
                }
                for (int i = 0; i < len; i++) b[start + i] = i < bytes.Length ? bytes[i] : (byte)0;
            }
            Put(info.Title, 3, 30);
            Put(info.Artist, 33, 30);
            Put(info.Album, 63, 30);
            Put(info.Year, 93, 4);
            if (Util.ParseInt(info.Track) is int n && n >= 1 && n <= 255)
            {
                Put(info.Comment, 97, 28);
                b[125] = 0;
                b[126] = (byte)n;
            }
            else
            {
                Put(info.Comment, 97, 30);
            }
            for (int g = 0; g < Genres.Count; g++)
            {
                if (string.Equals(Genres[g], info.Genre, StringComparison.OrdinalIgnoreCase))
                {
                    b[127] = (byte)g;
                    break;
                }
            }
            return b;
        }

        // 숫자 변환

        internal static int Syncsafe(byte a, byte b, byte c, byte d) =>
            (a & 0x7F) << 21 | (b & 0x7F) << 14 | (c & 0x7F) << 7 | (d & 0x7F);

        internal static byte[] ToSyncsafe(int v) =>
            new[] { (byte)((v >> 21) & 0x7F), (byte)((v >> 14) & 0x7F), (byte)((v >> 7) & 0x7F), (byte)(v & 0x7F) };

        // 2.3 프레임 크기. 손상된 파일에서 음수가 되면 그 프레임에서 읽기를 멈춤
        internal static int BE32(byte[] b, int i) => b[i] << 24 | b[i + 1] << 16 | b[i + 2] << 8 | b[i + 3];

        internal static byte[] ToBE32(int v) =>
            new[] { (byte)((v >> 24) & 0xFF), (byte)((v >> 16) & 0xFF), (byte)((v >> 8) & 0xFF), (byte)(v & 0xFF) };

        internal static byte[] RemoveUnsync(byte[] b)
        {
            var output = new List<byte>(b.Length);
            int i = 0;
            while (i < b.Length)
            {
                output.Add(b[i]);
                if (b[i] == 0xFF && i + 1 < b.Length && b[i + 1] == 0) i++;
                i++;
            }
            return output.ToArray();
        }
    }
}
