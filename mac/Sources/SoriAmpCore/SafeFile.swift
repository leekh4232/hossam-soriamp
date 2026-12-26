import Foundation

/// 이미 있는 파일을 안전하게 바꿔 씀. 끝까지 쓴 뒤에 바꾸므로 도중에 실패해도 원래 내용이 남음
public enum SafeFile {
    public static func write(_ data: Data, to url: URL) throws {
        // 심볼릭 링크를 그대로 쓰면 링크가 새 파일로 바뀌고 원본은 옛 내용으로 남음
        let target = url.resolvingSymlinksInPath()
        let fm = FileManager.default
        guard fm.fileExists(atPath: target.path) else {
            try data.write(to: target, options: .atomic)
            return
        }
        // 파일을 통째로 바꾸는 방식은 읽기 전용 파일도 바꿔 버리므로 먼저 막음
        guard fm.isWritableFile(atPath: target.path) else { throw CocoaError(.fileWriteNoPermission, userInfo: [NSFilePathErrorKey: target.path]) }
        let temp = target.deletingLastPathComponent().appendingPathComponent(".soriamp-\(UUID().uuidString)")
        do {
            try data.write(to: temp)
            // Finder 태그와 만든 날짜를 지킴
            _ = try fm.replaceItemAt(target, withItemAt: temp)
        } catch {
            try? fm.removeItem(at: temp)
            throw error
        }
    }
}
