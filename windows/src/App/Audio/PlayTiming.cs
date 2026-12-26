using System;
using System.Globalization;

namespace SoriAmp.Audio
{
    /// 유튜브 곡을 고른 때부터 소리가 날 때까지 걸린 시간을 단계별로 적음
    /// play-timing.log에 남기며 주소와 제목은 적지 않음
    sealed class PlayTiming
    {
        readonly string kind;
        readonly bool remembered;
        readonly DateTime start = DateTime.UtcNow;
        /// 재생 주소를 얻은 때, 유튜브가 열어 주는 때까지 기다린 때, 출력 장치를 맞춘 때
        public DateTime? LookedUp, Waited, Opened;

        public PlayTiming(string kind, bool remembered)
        {
            this.kind = kind;
            this.remembered = remembered;
        }

        /// 첫 소리를 출력에 넘긴 때 부름. connected는 ffmpeg가 주소를 연 때
        public void Finish(DateTime? connected, bool prepared)
        {
            if (!(LookedUp is DateTime lookedUp) || !(Waited is DateTime waited) || !(Opened is DateTime opened)) return;
            var now = DateTime.UtcNow;
            string connection = prepared ? "미리" : connected is DateTime c ? Seconds(opened, c) : "모름";
            string sound = Seconds(prepared ? opened : connected ?? opened, now);
            Log($"{kind} 주소={(remembered ? "기억" : "새로")} 조회={Seconds(start, lookedUp)} 대기={Seconds(lookedUp, waited)} " +
                $"출력준비={Seconds(waited, opened)} 연결={connection} 첫소리={sound} 합계={Seconds(start, now)}");
        }

        public void Failed(string stage) => Log($"{kind} {stage} 실패 합계={Seconds(start, DateTime.UtcNow)}");

        public static string Seconds(DateTime from, DateTime to) =>
            Math.Max(0, (to - from).TotalSeconds).ToString("0.00", CultureInfo.InvariantCulture);

        public static void Log(string text) => LogFile.Append("play-timing.log", text);
    }
}
