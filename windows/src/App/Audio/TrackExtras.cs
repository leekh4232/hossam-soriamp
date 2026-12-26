using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using SoriAmp.Core;

namespace SoriAmp.Audio
{
    /// 로컬 파일의 음량 평준화 값과 가사. 백그라운드에서 부름
    static class TrackExtras
    {
        public sealed class Info
        {
            public ReplayGainValues ReplayGain;
            public Lyrics Lyrics;
        }

        public static Info Load(string path)
        {
            var info = new Info();
            if (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return info;
            string embedded = null;
            try
            {
                if (Path.GetExtension(path).Equals(".mp3", StringComparison.OrdinalIgnoreCase))
                {
                    var e = ID3.Extras(path);
                    info.ReplayGain = ReplayGain.Values(e.UserText);
                    embedded = e.Lyrics;
                }
                else
                {
                    var tags = TagReader.Read(path)?.Text ?? new Dictionary<string, string>();
                    info.ReplayGain = ReplayGain.Values(tags);
                    embedded = tags.FirstOrDefault(kv => kv.Key == "lyrics" || kv.Key == "unsyncedlyrics").Value;
                }
            }
            catch { }
            // 같은 폴더의 같은 이름 .lrc 파일이 태그 안의 가사보다 먼저임
            try
            {
                string lrc = Path.ChangeExtension(path, ".lrc");
                if (File.Exists(lrc))
                {
                    var l = Lyrics.Parse(TextDecoding.DecodeFile(File.ReadAllBytes(lrc)));
                    if (l.Lines.Count > 0) info.Lyrics = l;
                }
            }
            catch { }
            if (info.Lyrics == null && embedded != null)
            {
                var l = Lyrics.Parse(embedded);
                if (l.Lines.Count > 0) info.Lyrics = l;
            }
            return info;
        }
    }

    /// 앨범 아트 찾기. 백그라운드 스레드에서 부름
    static class Artwork
    {
        /// 로컬 파일: 태그에 든 그림, 없으면 같은 폴더의 cover·folder·front 그림
        public static Image ForFile(string path)
        {
            byte[] data = null;
            try
            {
                data = Path.GetExtension(path).Equals(".mp3", StringComparison.OrdinalIgnoreCase)
                    ? ID3.Picture(path)
                    : TagReader.Read(path)?.Picture;
            }
            catch { }
            var img = Decode(data);
            if (img != null) return img;
            try
            {
                string dir = Path.GetDirectoryName(path);
                var names = new[] { "cover", "folder", "front", "album", "albumart" };
                var pick = Directory.EnumerateFiles(dir).FirstOrDefault(f =>
                    new[] { ".jpg", ".jpeg", ".png", ".bmp" }.Contains(Path.GetExtension(f).ToLowerInvariant())
                    && names.Contains(Path.GetFileNameWithoutExtension(f).ToLowerInvariant()));
                if (pick != null) return Decode(File.ReadAllBytes(pick));
            }
            catch { }
            return null;
        }

        /// 인터넷 그림(유튜브 썸네일 등)
        public static Image Download(string url)
        {
            try { return Decode(Net.Download(url, 15)); }
            catch { return null; }
        }

        static Image Decode(byte[] data)
        {
            if (data == null || data.Length == 0) return null;
            try
            {
                // 스트림을 닫아도 그림을 쓸 수 있게 복사본을 만듦
                using (var ms = new MemoryStream(data))
                using (var img = Image.FromStream(ms))
                    return new Bitmap(img);
            }
            catch { return null; }
        }

        /// SMTC 썸네일용 원본 바이트
        public static byte[] Png(Image img)
        {
            if (img == null) return null;
            using (var ms = new MemoryStream())
            {
                img.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                return ms.ToArray();
            }
        }
    }
}
