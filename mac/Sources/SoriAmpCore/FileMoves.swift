import Foundation

/// 여러 파일의 이름을 잇달아 바꾸다가 실패하면 앞서 옮긴 것을 되돌림
public final class FileMoves {
    private var done: [(from: URL, to: URL)] = []

    public init() {}

    public func move(_ from: URL, to: URL) throws {
        try FileManager.default.moveItem(at: from, to: to)
        done.append((from, to))
    }

    public func undo() {
        for m in done.reversed() { try? FileManager.default.moveItem(at: m.to, to: m.from) }
        done = []
    }
}

/// 실행 중인 앱 묶음을 새 묶음으로 바꿈
public enum AppSwap {
    /// current가 있는 폴더에 fresh의 이름으로 넣고 그 자리를 돌려줌. 실패하면 원래 앱을 제자리에 되돌림
    /// 새 앱을 같은 폴더에 먼저 다 복사한 뒤 이름만 바꾸므로, 앱이 없는 순간이 아주 짧고 반쪽만 복사된 앱이 남지 않음
    public static func install(_ fresh: URL, replacing current: URL) throws -> URL {
        let fm = FileManager.default
        let folder = current.deletingLastPathComponent()
        let target = folder.appendingPathComponent(fresh.lastPathComponent)
        let side = folder.appendingPathComponent(".SoriAmp-update-\(UUID().uuidString)", isDirectory: true)
        let old = side.appendingPathComponent("old", isDirectory: true)
        try fm.createDirectory(at: old, withIntermediateDirectories: true)
        let staged = side.appendingPathComponent(fresh.lastPathComponent)
        let moves = FileMoves()
        do {
            try fm.copyItem(at: fresh, to: staged)
            try moves.move(current, to: old.appendingPathComponent(current.lastPathComponent))
            // 옛 이름(SoriAmp.app)으로 실행 중인데 새 이름의 앱도 있는 경우
            if fm.fileExists(atPath: target.path) { try moves.move(target, to: old.appendingPathComponent(target.lastPathComponent)) }
            try moves.move(staged, to: target)
        } catch {
            moves.undo()
            // 되돌리지 못한 앱이 남아 있으면 지우지 않음
            if ((try? fm.contentsOfDirectory(atPath: old.path)) ?? []).isEmpty { try? fm.removeItem(at: side) }
            throw error
        }
        for app in (try? fm.contentsOfDirectory(at: old, includingPropertiesForKeys: nil)) ?? [] {
            try? fm.trashItem(at: app, resultingItemURL: nil)
        }
        try? fm.removeItem(at: side)
        return target
    }
}
