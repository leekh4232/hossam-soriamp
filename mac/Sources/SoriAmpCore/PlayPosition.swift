/// 지금 곡의 재생 위치 계산. 플레이어는 일시정지했거나 막 다시 시작했을 때 시각을 알려 주지 않으므로 마지막 위치를 기억해 둠
public struct PlayPosition {
    /// 재생을 시작한(정지 중이면 시작할) 위치(초)
    public private(set) var start: Double = 0
    /// 지금 곡이 시작된 플레이어 샘플 위치. 갭리스로 다음 곡을 이어 붙이면 앞 곡 길이만큼 늘어남
    private var base: Int64 = 0
    private var last: Double = 0

    public init() {}

    /// 플레이어를 새로 시작하며 곡의 t초부터 재생함
    public mutating func begin(at t: Double) {
        start = t
        base = 0
        last = t
    }

    /// 플레이어를 멈추지 않고 다음 곡의 처음으로 넘어감. frames는 앞 곡에서 재생한 길이
    public mutating func advance(by frames: Int64) {
        start = 0
        base += frames
        last = 0
    }

    /// 지금 위치(초). sampleTime은 플레이어가 재생한 샘플 수이고, 모르면(nil) 마지막 위치를 돌려줌
    public mutating func now(sampleTime: Int64?, rate: Double, duration: Double) -> Double {
        if let sampleTime, rate > 0 {
            let t = max(0, start + Double(sampleTime - base) / rate)
            last = duration > 0 ? min(t, duration) : t
        }
        return last
    }
}
