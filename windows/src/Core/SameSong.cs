using System;

namespace SoriAmp.Core
{
    // 받은 mp3와 이미 있는 mp3가 같은 곡인지. 아닌 것을 같다고 하면 사용자의 파일이 휴지통으로 가므로 좁게 봄
    // 제목과 가수가 모두 있고 같으며 길이 차이가 2초 이하일 때만 같은 곡임
    public static class SameSong
    {
        public static bool Tags(TagInfo a, TagInfo b) => Same(a.Title, b.Title) && Same(a.Artist, b.Artist);

        // 길이를 읽지 못했으면(0) 같은 곡으로 보지 않음
        public static bool Length(double a, double b) => a > 0 && b > 0 && Math.Abs(a - b) <= 2;

        static bool Same(string a, string b)
        {
            a = (a ?? "").Trim();
            return a.Length > 0 && string.Equals(a, (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }
}
