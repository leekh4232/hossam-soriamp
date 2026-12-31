import Foundation

/// 자료 폴더의 자리. 0.5.6까지는 SoriAmp 폴더를 썼으므로 그 자료를 한 번 복사해 옴
/// 새 폴더는 복사가 다 끝나 확인된 뒤에만 생기므로, 새 폴더에 자료가 있으면 복사를 마친 것임
public enum DataFolder {
    private static let name = "mallang-soriamp"
    private static let copying = ".mallang-soriamp-copying"
    /// 켤 때마다 새로 생기는 것. 이것만 있으면 빈 폴더로 봄
    private static let passing: Set<String> = [".DS_Store", "app.lock", "control.sock"]

    public static func old(in base: URL) -> URL { base.appendingPathComponent("SoriAmp", isDirectory: true) }

    /// 지금 쓸 폴더. 아직 복사하지 않은 옛 자료가 있으면 옛 폴더
    public static func current(in base: URL) -> URL {
        let new = base.appendingPathComponent(name, isDirectory: true)
        return items(new).isEmpty && !items(old(in: base)).isEmpty ? old(in: base) : new
    }

    /// 옛 자료를 새 폴더로 복사함. 옛 폴더는 그대로 두므로 실패해도 잃는 것이 없음
    /// 새 폴더에 이미 자료가 있거나 옛 자료가 없으면 아무것도 하지 않음. 앱이 하나만 켜진 것을 확인한 뒤에 부를 것
    public static func migrate(in base: URL) throws {
        let source = old(in: base)
        guard current(in: base) == source else { return }
        let fm = FileManager.default
        let new = base.appendingPathComponent(name, isDirectory: true)
        let staged = base.appendingPathComponent(copying, isDirectory: true)
        if fm.fileExists(atPath: staged.path) { try fm.removeItem(at: staged) }  // 지난번에 복사하다 멈춘 것
        do {
            try fm.createDirectory(at: staged, withIntermediateDirectories: false)
            for item in items(source) {
                let from = source.appendingPathComponent(item), to = staged.appendingPathComponent(item)
                try fm.copyItem(at: from, to: to)
                guard fm.contentsEqual(atPath: from.path, andPath: to.path) else { throw CocoaError(.fileWriteUnknown) }
            }
            // 자료가 없는 새 폴더가 있으면 비켜 줌. 다른 것이 들어 있으면 rmdir이 실패해 지워지지 않음
            if fm.fileExists(atPath: new.path) {
                passing.forEach { unlink(new.appendingPathComponent($0).path) }
                guard rmdir(new.path) == 0 else { throw CocoaError(.fileWriteFileExists) }
            }
            try fm.moveItem(at: staged, to: new)
        } catch {
            try? fm.removeItem(at: staged)
            throw error
        }
    }

    private static func items(_ folder: URL) -> [String] {
        ((try? FileManager.default.contentsOfDirectory(atPath: folder.path)) ?? []).filter { !passing.contains($0) }
    }
}
