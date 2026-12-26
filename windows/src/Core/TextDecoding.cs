using System;
using System.Linq;
using System.Text;

namespace SoriAmp.Core
{
    public static class TextDecoding
    {
        // 한국어 윈도우 인코딩(CP949, EUC-KR 확장). 쓸 때는 없는 글자를 '?'로 바꿈
        public static readonly Encoding Cp949 = Encoding.GetEncoding(949);

        // 읽을 때는 잘못된 바이트가 있으면 실패해야 다음 인코딩으로 넘어갈 수 있음
        static readonly Encoding Cp949Strict = Encoding.GetEncoding(949, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        static readonly Encoding Utf8Strict = new UTF8Encoding(false, true);
        static readonly Encoding Latin1 = Encoding.GetEncoding(28591);

        // 인코딩 표시가 없는 바이트열을 읽음. 예전 한국어 mp3 태그는 대부분 CP949라서
        // UTF-8 → CP949 → Latin-1 순서로 시도함
        public static string DecodeLegacy(byte[] bytes)
        {
            int end = bytes.Length;
            while (end > 0 && (bytes[end - 1] == 0 || bytes[end - 1] == 0x20)) end--;
            int nul = Array.IndexOf(bytes, (byte)0, 0, end);
            if (nul >= 0) end = nul;
            if (end == 0) return "";
            var b = new byte[end];
            Array.Copy(bytes, b, end);
            if (b.All(x => x < 0x80)) return Encoding.UTF8.GetString(b);
            return TryDecode(Utf8Strict, b) ?? TryDecode(Cp949Strict, b) ?? Latin1.GetString(b);
        }

        // 텍스트 파일(재생목록, 스킨 설정)을 읽음
        public static string DecodeFile(byte[] data)
        {
            // 메모장의 「유니코드」로 저장한 파일. 앞의 두 바이트가 바이트 순서를 알려 줌
            if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE) return Encoding.Unicode.GetString(data, 2, data.Length - 2);
            if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(data, 2, data.Length - 2);
            var s = TryDecode(Utf8Strict, data);
            if (s != null) return s.StartsWith("\uFEFF", StringComparison.Ordinal) ? s.Substring(1) : s;
            return TryDecode(Cp949Strict, data) ?? Latin1.GetString(data);
        }

        static string TryDecode(Encoding e, byte[] b)
        {
            try { return e.GetString(b); }
            catch (DecoderFallbackException) { return null; }
        }
    }
}
