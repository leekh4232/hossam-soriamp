import Foundation
import Testing
@testable import SoriAmpCore

/// 임시 폴더를 Application Support로 삼음. 실제 자료 폴더는 만지지 않음
struct DataFolderTests {
    private func inTemp(_ body: (URL, URL, URL) throws -> Void) throws {
        let base = FileManager.default.temporaryDirectory.appendingPathComponent("soriamp-test-\(UUID().uuidString)")
        let old = base.appendingPathComponent("SoriAmp"), new = base.appendingPathComponent("mallang-soriamp")
        try FileManager.default.createDirectory(at: old.appendingPathComponent("Themes"), withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: base) }
        try write("목록", old, "마지막 재생목록.m3u8")
        try write("스킨", old, "Themes/a.json")
        try write("", old, "app.lock")
        try body(base, old, new)
    }

    private func write(_ text: String, _ folder: URL, _ name: String) throws {
        try Data(text.utf8).write(to: folder.appendingPathComponent(name))
    }

    private func read(_ folder: URL, _ name: String) -> String? {
        (try? Data(contentsOf: folder.appendingPathComponent(name))).map { String(decoding: $0, as: UTF8.self) }
    }

    @Test func 옛_자료를_복사하고_옛_폴더는_남김() throws {
        try inTemp { base, old, new in
            // 지난번에 멈춘 복사본과, 잠금만 든 새 폴더가 있어도 됨
            for name in [".mallang-soriamp-copying", "mallang-soriamp"] {
                try FileManager.default.createDirectory(at: base.appendingPathComponent(name), withIntermediateDirectories: true)
            }
            try write("", new, "app.lock")
            #expect(DataFolder.current(in: base).path == old.path)
            try DataFolder.migrate(in: base)
            #expect(DataFolder.current(in: base).path == new.path)
            for folder in [old, new] {
                #expect(read(folder, "마지막 재생목록.m3u8") == "목록")
                #expect(read(folder, "Themes/a.json") == "스킨")
            }
            #expect(read(new, "app.lock") == nil)
            #expect(try FileManager.default.contentsOfDirectory(atPath: base.path).sorted() == ["SoriAmp", "mallang-soriamp"])
        }
    }

    @Test func 새_폴더에_자료가_있으면_그대로_둠() throws {
        try inTemp { base, _, new in
            try FileManager.default.createDirectory(at: new, withIntermediateDirectories: true)
            try write("새 목록", new, "마지막 재생목록.m3u8")
            try DataFolder.migrate(in: base)
            #expect(read(new, "마지막 재생목록.m3u8") == "새 목록")
            #expect(read(new, "Themes/a.json") == nil)
        }
    }

    @Test func 실패하면_옛_폴더를_계속_씀() throws {
        try inTemp { base, old, new in
            let locked = old.appendingPathComponent("Themes/a.json").path
            try FileManager.default.setAttributes([.posixPermissions: 0], ofItemAtPath: locked)
            #expect(throws: (any Error).self) { try DataFolder.migrate(in: base) }
            #expect(DataFolder.current(in: base).path == old.path)
            #expect(!FileManager.default.fileExists(atPath: new.path))
            #expect(read(old, "마지막 재생목록.m3u8") == "목록")
            try FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: locked)
            try DataFolder.migrate(in: base)
            #expect(read(new, "Themes/a.json") == "스킨", "다음에 켤 때 다시 함")
        }
    }

    @Test func 옛_자료가_없으면_새_폴더를_씀() throws {
        try inTemp { base, old, new in
            try FileManager.default.removeItem(at: old)
            try DataFolder.migrate(in: base)
            #expect(DataFolder.current(in: base).path == new.path)
            #expect(!FileManager.default.fileExists(atPath: new.path))
        }
    }
}
