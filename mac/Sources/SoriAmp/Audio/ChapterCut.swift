import Foundation

/// 이어지는 영상 소리를 챕터의 끝에서 나눔. 연결 하나에 하나씩 만들고 여러 스레드에서 부름
final class ChapterCut {
    struct Next {
        var start: Double
        var duration: Double
    }

    enum Edge {
        /// 챕터 안쪽
        case inside
        /// 여기서 챕터가 끝나고 소리를 더 받지 않음
        case last
        /// 여기서 챕터가 끝나고 같은 영상의 다음 챕터로 이어짐
        case continues
    }

    private let lock = NSLock()
    private let rate: Double
    private var remaining: Int
    private var closed = false
    private var queued: Next?
    /// 소리는 이미 넘겼고 재생은 아직 닿지 않은 다음 챕터
    private var crossed: Next?

    /// seconds는 연결을 시작한 자리에서 챕터 끝까지의 길이
    init(seconds: Double, rate: Double) {
        self.rate = rate
        remaining = max(1, Int((seconds * rate).rounded()))
    }

    /// 이 챕터 뒤에 이어질 챕터를 정함(nil이면 끊음). 이미 다음 챕터의 소리를 넘겼으면 바꿀 수 없어 false
    func queue(_ next: Next?) -> Bool {
        lock.lock(); defer { lock.unlock() }
        guard crossed == nil else { return false }
        queued = next
        return true
    }

    func takeCrossed() -> Next? {
        lock.lock(); defer { lock.unlock() }
        defer { crossed = nil }
        return crossed
    }

    /// 새로 받은 소리(프레임 수)를 챕터 경계에서 나눔. 빈 목록이면 버림
    func split(_ count: Int) -> [(frames: Int, edge: Edge)] {
        lock.lock(); defer { lock.unlock() }
        var parts: [(frames: Int, edge: Edge)] = []
        var left = count
        while left > 0, !closed {
            if left < remaining {
                remaining -= left
                parts.append((left, .inside))
                break
            }
            left -= remaining
            if let next = queued {
                parts.append((remaining, .continues))
                remaining = max(1, Int((next.duration * rate).rounded()))
                crossed = next
                queued = nil
            } else {
                parts.append((remaining, .last))
                closed = true
            }
        }
        return parts
    }
}
