import AppKit
import CryptoKit
import SoriAmpCore

/// GitHub 릴리스로 SoriAmp 자체를 업데이트함
/// 릴리스에는 mallang-soriamp-<버전>.zip 과 그 체크섬 파일 .zip.sha256 이 올라가 있어야 함(.github/workflows/release.yml)
/// 새 버전이 있으면 먼저 묻고, 받은 파일은 체크섬이 맞을 때만 앱을 바꾼 뒤 다시 실행함
enum AppUpdater {
    static let repo = "leekh4232/mallang-soriamp"
    private static let defaults = UserDefaults.standard

    static var autoCheck: Bool {
        get { defaults.object(forKey: "app.autoCheck") as? Bool ?? true }
        set { defaults.set(newValue, forKey: "app.autoCheck") }
    }

    static var currentVersion: String {
        Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "0"
    }

    /// 앱 묶음(.app)으로 실행 중일 때만 스스로 바꿀 수 있음(swift run 으로 띄운 개발용 실행 파일은 제외)
    private static var bundleURL: URL? {
        let url = Bundle.main.bundleURL
        return url.pathExtension == "app" ? url : nil
    }

    private struct Release {
        var version: String
        var notes: String
        var zip: URL
        var sums: String
    }

    /// 앱을 켤 때: 하루 한 번만 확인함. 새 버전이 없으면 아무것도 안 띄움
    static func checkOnLaunch() {
        guard autoCheck, bundleURL != nil else { return }
        if let last = defaults.object(forKey: "app.lastCheck") as? Date, Date().timeIntervalSince(last) < 24 * 3600 { return }
        check(userInitiated: false)
    }

    private static var checking = false
    private static var installing = false
    /// 확인하는 사이에 사용자가 메뉴로 다시 확인하면 그 결과를 알려 줌
    private static var tellResult = false

    /// userInitiated면 "최신임"이나 실패도 알려 줌
    static func check(userInitiated: Bool) {
        if installing {
            if userInitiated { tell("업데이트를 설치하는 중입니다", "끝나면 말랑말랑 SoriAmp가 다시 실행됩니다") }
            return
        }
        tellResult = tellResult || userInitiated
        guard !checking else { return }
        checking = true
        DispatchQueue.global(qos: .utility).async {
            let result = Result { try newerRelease() }
            DispatchQueue.main.async {
                let userInitiated = tellResult
                checking = false
                tellResult = false
                // 확인하지 못했으면 다음에 켤 때 다시 확인함
                if case .success = result { defaults.set(Date(), forKey: "app.lastCheck") }
                Menus.afterMainQueue {
                    switch result {
                    case .success(let r?):
                        offer(r)
                    case .success:
                        if userInitiated { tell("최신 버전입니다", "말랑말랑 SoriAmp \(currentVersion)") }
                    case .failure(let e):
                        if userInitiated { tell("업데이트를 확인할 수 없음", e.localizedDescription) }
                    }
                }
            }
        }
    }

    /// 사용자가 누른 확인의 결과. 확인하는 사이에 다른 앱으로 옮겨 갔어도 그 창 뒤에 숨지 않게 함
    private static func tell(_ title: String, _ text: String) {
        NSApp.activate(ignoringOtherApps: true)
        Menus.alert(title, text)
    }

    /// 지금보다 새 버전. 없으면 nil
    private static func newerRelease() throws -> Release? {
        #if arch(x86_64)
        return nil  // 배포 파일은 Apple 칩용이라 Intel 맥에서 바꾸면 앱이 열리지 않음
        #else
        guard let page = try ToolUpdater.latestPage(repo), AppVersion.isNewer(page.tag, than: currentVersion) else { return nil }
        let zip = page.file("mallang-soriamp-\(number(page.tag)).zip")
        let sums: Data
        do {
            sums = try ToolUpdater.download(zip.appendingPathExtension("sha256"))
        } catch let e as ToolUpdater.Failure where e.status == 404 {
            return nil  // Windows판이 먼저 올라가고 Mac판은 아직 올리는 중임
        }
        // 바뀐 점은 API로만 읽을 수 있음. 조회 한도에 막혀도 업데이트는 그대로 할 수 있게 함
        let api = URL(string: "https://api.github.com/repos/\(repo)/releases/tags/")!.appendingPathComponent(page.tag)
        var notes = (try? ToolUpdater.json(api))?["body"] as? String ?? ""
        if notes.isEmpty { notes = "바뀐 점은 아래 주소에서 볼 수 있습니다\n\(page.url.absoluteString)" }
        return Release(version: page.tag, notes: notes, zip: zip, sums: String(decoding: sums, as: UTF8.self))
        #endif
    }

    private static func number(_ tag: String) -> String { tag.trimmingCharacters(in: CharacterSet(charactersIn: "vV")) }

    private static func offer(_ r: Release) {
        let a = NSAlert()
        a.messageText = "말랑말랑 SoriAmp 새 버전 \(number(r.version))"
        let notes = r.notes.count > 600 ? String(r.notes.prefix(600)) + "…" : r.notes
        a.informativeText = "지금 쓰는 버전: \(currentVersion)\n\n\(notes)"
        a.addButton(withTitle: "업데이트 후 다시 실행")
        a.addButton(withTitle: "나중에")
        NSApp.activate(ignoringOtherApps: true)
        guard a.runModal() == .alertFirstButtonReturn else { return }
        installing = true
        PlayerController.shared.showFlash("새 버전 내려받는 중…", seconds: 120)
        DispatchQueue.global(qos: .userInitiated).async {
            let result = Result { try install(r) }
            DispatchQueue.main.async {
                installing = false
                switch result {
                case .success(let app): relaunch(app)
                case .failure(let e):
                    PlayerController.shared.showFlash("업데이트 실패", seconds: 3)
                    Menus.afterMainQueue { Menus.alert("업데이트하지 못함", e.localizedDescription) }
                }
            }
        }
    }

    /// 새 앱을 받아 지금 앱이 있던 폴더에 받은 앱의 이름으로 넣음(앞선 판의 앱 이름이 달라도 새 이름이 됨). 원래 앱은 휴지통으로 보냄
    private static func install(_ r: Release) throws -> URL {
        guard let current = bundleURL else { throw ToolUpdater.Failure("앱 묶음으로 실행 중이 아님") }
        // 내려받은 자리에서 바로 켜면 macOS가 읽기 전용 자리에서 실행하므로 바꿀 수 없음
        guard !current.path.contains("/AppTranslocation/") else {
            throw ToolUpdater.Failure("말랑말랑 SoriAmp를 응용 프로그램 폴더로 옮긴 뒤 다시 켜서 업데이트하세요")
        }
        let fm = FileManager.default
        guard let expected = Checksum.expected(in: r.sums, for: r.zip.lastPathComponent) else {
            throw ToolUpdater.Failure("체크섬을 찾을 수 없음")
        }
        let data = try ToolUpdater.download(r.zip)
        let actual = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
        guard actual == expected else { throw ToolUpdater.Failure("체크섬이 맞지 않아 설치하지 않음") }

        let work = fm.temporaryDirectory.appendingPathComponent("SoriAmp-update-\(UUID().uuidString)")
        try fm.createDirectory(at: work, withIntermediateDirectories: true)
        defer { try? fm.removeItem(at: work) }
        let zip = work.appendingPathComponent("update.zip")
        try data.write(to: zip)
        guard Tools.run("/usr/bin/ditto", ["-x", "-k", zip.path, work.path], timeout: 120).status == 0,
              let fresh = try fm.contentsOfDirectory(at: work, includingPropertiesForKeys: nil)
                .first(where: { $0.pathExtension == "app" }) else { throw ToolUpdater.Failure("압축을 풀 수 없음") }
        // 다른 앱이 섞여 들어오지 않게 번들 ID를 확인함
        guard Bundle(url: fresh)?.bundleIdentifier == Bundle.main.bundleIdentifier else {
            throw ToolUpdater.Failure("받은 파일이 SoriAmp가 아님")
        }
        do {
            return try AppSwap.install(fresh, replacing: current)
        } catch {
            throw ToolUpdater.Failure("앱을 바꾸지 못함(지금 앱은 그대로 있음): \(error.localizedDescription)")
        }
    }

    /// 지금 앱이 끝나기를 기다렸다가 새 앱을 띄우는 작은 셸을 남기고 종료함
    private static func relaunch(_ app: URL) {
        let pid = ProcessInfo.processInfo.processIdentifier
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/bin/sh")
        p.arguments = ["-c", "while kill -0 \(pid) 2>/dev/null; do sleep 0.2; done; /usr/bin/open \"$0\"", app.path]
        try? p.run()
        NSApp.terminate(nil)
    }
}
