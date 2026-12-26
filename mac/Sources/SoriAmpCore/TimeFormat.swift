import Foundation

public enum TimeFormat {
    /// 125초 → "2:05", 3725초 → "62:05" (Winamp처럼 시간 단위를 두지 않음)
    public static func short(_ seconds: Double) -> String {
        guard seconds.isFinite, seconds >= 0 else { return "0:00" }
        let s = Int(seconds)
        return String(format: "%d:%02d", s / 60, s % 60)
    }

    /// 메인 창 큰 시계: "02:05". 100분부터는 분이 세 자리가 됨
    public static func clock(_ seconds: Double) -> String {
        guard seconds.isFinite, seconds >= 0 else { return "00:00" }
        let s = Int(seconds)
        return String(format: "%02d:%02d", s / 60, s % 60)
    }

    /// 재생목록 아래 합계: 한 시간이 넘으면 "1:02:05"
    public static func long(_ seconds: Double) -> String {
        guard seconds.isFinite, seconds >= 0 else { return "0:00" }
        let s = Int(seconds)
        if s >= 3600 { return String(format: "%d:%02d:%02d", s / 3600, (s / 60) % 60, s % 60) }
        return short(seconds)
    }
}
