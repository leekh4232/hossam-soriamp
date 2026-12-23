import Foundation

/// 유튜브 곡을 고른 때부터 소리가 날 때까지 걸린 시간을 단계별로 적음
/// play-timing.log에 남기며 주소와 제목은 적지 않음
final class PlayTiming {
    private let kind: String
    private let remembered: Bool
    private let start = Date()
    /// 재생 주소를 얻은 때, 유튜브가 열어 주는 때까지 기다린 때, 출력 장치를 맞춘 때
    var lookedUp: Date?
    var waited: Date?
    var opened: Date?

    init(kind: String, remembered: Bool) {
        self.kind = kind
        self.remembered = remembered
    }

    /// 첫 소리를 출력에 넘긴 때 부름. connected는 ffmpeg가 주소를 연 때
    func finish(connected: Date?, prepared: Bool) {
        guard let lookedUp, let waited, let opened else { return }
        let now = Date()
        let connection = prepared ? "미리" : connected.map { Self.seconds(opened, $0) } ?? "모름"
        let sound = Self.seconds(prepared ? opened : connected ?? opened, now)
        Self.log("\(kind) 주소=\(remembered ? "기억" : "새로") 조회=\(Self.seconds(start, lookedUp)) "
            + "대기=\(Self.seconds(lookedUp, waited)) 출력준비=\(Self.seconds(waited, opened)) "
            + "연결=\(connection) 첫소리=\(sound) 합계=\(Self.seconds(start, now))")
    }

    func failed(_ stage: String) {
        Self.log("\(kind) \(stage) 실패 합계=\(Self.seconds(start, Date()))")
    }

    static func seconds(_ from: Date, _ to: Date) -> String {
        String(format: "%.2f", max(0, to.timeIntervalSince(from)))
    }

    private static let queue = DispatchQueue(label: "SoriAmp.playTiming", qos: .utility)
    private static let stamp: DateFormatter = {
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX")
        f.dateFormat = "yyyy-MM-dd HH:mm:ss"
        return f
    }()

    static func log(_ text: String) {
        let now = Date()
        queue.async {
            let file = PlayerController.supportDirectory.appendingPathComponent("play-timing.log")
            var data = (try? Data(contentsOf: file)) ?? Data()
            if data.count > 200_000 { data = Data() }  // 끝없이 커지지 않게 새로 시작함
            data.append(Data("\(stamp.string(from: now)) \(text)\n".utf8))
            try? data.write(to: file)
        }
    }
}
