import Foundation
import SoriAmpCore

/// 재생목록, 스킨, 받은 도구, 제어 소켓을 두는 폴더
enum AppData {
    private static let base = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
    private static var prepared: URL?

    static let oldFolder = DataFolder.old(in: base)

    /// MCP 서버는 앱이 폴더를 옮기기 전에 켜져 있을 수 있어 부를 때마다 살펴봄
    static var folder: URL { prepared ?? DataFolder.current(in: base) }

    /// 앱이 하나만 켜진 것을 확인한 뒤, 자료를 읽기 전에 한 번 부름
    /// 옛 자료를 복사하지 못하면 이번에는 옛 폴더를 그대로 쓰고, 다음에 켤 때 다시 함. 그때는 이유를 돌려줌
    static func prepare() -> String? {
        var failure: String?
        do { try DataFolder.migrate(in: base) } catch { failure = error.localizedDescription }
        prepared = DataFolder.current(in: base)
        return failure
    }
}
