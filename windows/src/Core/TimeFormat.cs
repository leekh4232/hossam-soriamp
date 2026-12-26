using System.Globalization;

namespace SoriAmp.Core
{
    public static class TimeFormat
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // 125초 → "2:05", 3725초 → "62:05" (Winamp처럼 시간 단위를 두지 않음)
        public static string Short(double seconds)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) return "0:00";
            long s = (long)seconds;
            return string.Format(Inv, "{0}:{1:00}", s / 60, s % 60);
        }

        // 메인 창 큰 시계: "02:05"
        public static string Clock(double seconds)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) return "00:00";
            long s = (long)seconds;
            return string.Format(Inv, "{0:00}:{1:00}", s / 60, s % 60);
        }

        // 재생목록 아래 합계: 한 시간이 넘으면 "1:02:05"
        public static string Long(double seconds)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) return "0:00";
            long s = (long)seconds;
            if (s >= 3600) return string.Format(Inv, "{0}:{1:00}:{2:00}", s / 3600, (s / 60) % 60, s % 60);
            return Short(seconds);
        }
    }
}
