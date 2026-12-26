import Foundation
import SoriAmpCore

/// 내장 테마와 사용자가 가져온 테마(.wsz에서 색만 뽑은 것) 관리
final class ThemeStore {
    static let shared = ThemeStore()

    private var directory: URL {
        let d = PlayerController.supportDirectory.appendingPathComponent("Themes", isDirectory: true)
        try? FileManager.default.createDirectory(at: d, withIntermediateDirectories: true)
        return d
    }

    var imported: [Theme] {
        let files = (try? FileManager.default.contentsOfDirectory(at: directory, includingPropertiesForKeys: nil)) ?? []
        return files.filter { $0.pathExtension == "json" }
            .compactMap { try? JSONDecoder().decode(Theme.self, from: Data(contentsOf: $0)) }
            .sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
    }

    var all: [Theme] { Theme.builtIns + imported }

    func theme(named name: String?) -> Theme? {
        guard let name else { return nil }
        return all.first { $0.name == name }
    }

    /// 클래식 스킨 파일에서 재생목록 색(pledit.txt)과 시각화 색(viscolor.txt)을 읽어 새 테마로 저장
    func importSkin(_ url: URL, base: Theme) throws -> Theme {
        let tmp = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: tmp) }
        try FileManager.default.createDirectory(at: tmp, withIntermediateDirectories: true)
        let r = Tools.run("/usr/bin/ditto", ["-x", "-k", url.path, tmp.path], timeout: 30)
        guard r.status == 0 else {
            throw NSError(domain: "SoriAmp", code: 2, userInfo: [NSLocalizedDescriptionKey: "스킨 압축을 풀 수 없음"])
        }
        func find(_ name: String) -> String? {
            let items = FileManager.default.enumerator(at: tmp, includingPropertiesForKeys: nil)?.allObjects as? [URL] ?? []
            guard let f = items.first(where: { $0.lastPathComponent.lowercased() == name }),
                  let d = try? Data(contentsOf: f) else { return nil }
            return TextDecoding.decodeFile(d)
        }
        let pledit = find("pledit.txt")
        let vis = find("viscolor.txt")
        guard pledit != nil || vis != nil else {
            throw NSError(domain: "SoriAmp", code: 3,
                          userInfo: [NSLocalizedDescriptionKey: "스킨에 색 정보(pledit.txt, viscolor.txt)가 없음"])
        }
        let name = url.deletingPathExtension().lastPathComponent
        let theme = Theme.unique(WinampSkinColors.theme(named: name, base: base, pledit: pledit, viscolor: vis), among: all)
        let out = directory.appendingPathComponent(theme.name + ".json")
        let enc = JSONEncoder()
        enc.outputFormatting = [.prettyPrinted, .sortedKeys]
        try enc.encode(theme).write(to: out, options: .atomic)
        return theme
    }
}
