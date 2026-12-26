import Foundation

/// GitHub 릴리스 한 판의 웹 주소
/// 로그인 없는 api.github.com은 인터넷 주소마다 시간당 60번뿐이라 최신 버전과 파일 주소를 웹 주소에서 알아냄
public struct ReleasePage: Equatable {
    public let url: URL
    public let tag: String

    /// releases/latest가 넘겨준 끝 주소(…/releases/tag/<태그>). 태그 주소가 아니면 nil
    public init?(_ url: URL) {
        let p = url.pathComponents
        guard p.count == 6, p[3] == "releases", p[4] == "tag" else { return nil }
        self.url = url
        tag = p[5]
    }

    /// 릴리스가 하나도 없으면 releases/latest는 릴리스 목록으로 넘김
    public static func isEmptyList(_ url: URL) -> Bool { url.pathComponents.count == 4 && url.lastPathComponent == "releases" }

    public func file(_ name: String) -> URL {
        url.deletingLastPathComponent().deletingLastPathComponent()
            .appendingPathComponent("download").appendingPathComponent(tag).appendingPathComponent(name)
    }
}
