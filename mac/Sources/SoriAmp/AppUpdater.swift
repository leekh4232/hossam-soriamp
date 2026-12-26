import AppKit
import CryptoKit
import SoriAmpCore

/// GitHub 릴리스로 SoriAmp 자체를 업데이트함
/// 릴리스에는 Hossam-SoriAmp-<버전>.zip 과 그 체크섬 파일 .zip.sha256 이 올라가 있어야 함(.github/workflows/release.yml)
/// 새 버전이 있으면 먼저 묻고, 받은 파일은 체크섬이 맞을 때만 앱을 바꾼 뒤 다시 실행함
enum AppUpdater {
    static let repo = "leekh4232/hossam-soriamp"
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
        var sum: URL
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
            if userInitiated { Menus.alert("업데이트를 설치하는 중입니다", "끝나면 Hossam SoriAmp가 다시 실행됩니다") }
            return
        }
        tellResult = tellResult || userInitiated
        guard !checking else { return }
        checking = true
        DispatchQueue.global(qos: .utility).async {
            let result = Result { try latestRelease() }
            DispatchQueue.main.async {
                let userInitiated = tellResult
                checking = false
                tellResult = false
                // 확인하지 못했으면 다음에 켤 때 다시 확인함
                if case .success = result { defaults.set(Date(), forKey: "app.lastCheck") }
                Menus.afterMainQueue {
                    switch result {
                    case .success(let r?) where AppVersion.isNewer(r.version, than: currentVersion):
                        offer(r)
                    case .success:
                        if userInitiated { Menus.alert("최신 버전입니다", "Hossam SoriAmp \(currentVersion)") }
                    case .failure(let e):
                        if userInitiated { Menus.alert("업데이트를 확인할 수 없음", e.localizedDescription) }
                    }
                }
            }
        }
    }

    private static func latestRelease() throws -> Release? {
        let j: [String: Any]
        do {
            j = try ToolUpdater.json(URL(string: "https://api.github.com/repos/\(repo)/releases/latest")!)
        } catch let e as ToolUpdater.Failure where e.status == 404 {
            return nil  // 아직 올린 릴리스가 없음
        }
        guard let tag = j["tag_name"] as? String, let assets = j["assets"] as? [[String: Any]] else { return nil }
        // 같은 릴리스에 Windows판(Hossam-SoriAmp-Windows-<버전>.zip)도 올라가므로 그것은 건너뜀
        func url(_ suffix: String) -> URL? {
            (assets.first {
                guard let name = $0["name"] as? String else { return false }
                return name.hasSuffix(suffix) && !name.contains("Windows")
            }?["browser_download_url"] as? String)
                .flatMap(URL.init(string:))
        }
        guard let zip = url(".zip"), let sum = url(".zip.sha256") else { return nil }
        return Release(version: tag, notes: j["body"] as? String ?? "", zip: zip, sum: sum)
    }

    private static func offer(_ r: Release) {
        let a = NSAlert()
        a.messageText = "Hossam SoriAmp 새 버전 \(r.version.trimmingCharacters(in: CharacterSet(charactersIn: "vV")))"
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

    /// 새 앱을 받아 지금 앱이 있던 폴더에 받은 앱의 이름으로 넣음(옛 SoriAmp.app은 Hossam SoriAmp.app이 됨). 원래 앱은 휴지통으로 보냄
    private static func install(_ r: Release) throws -> URL {
        guard let current = bundleURL else { throw ToolUpdater.Failure("앱 묶음으로 실행 중이 아님") }
        // 내려받은 자리에서 바로 켜면 macOS가 읽기 전용 자리에서 실행하므로 바꿀 수 없음
        guard !current.path.contains("/AppTranslocation/") else {
            throw ToolUpdater.Failure("Hossam SoriAmp를 응용 프로그램 폴더로 옮긴 뒤 다시 켜서 업데이트하세요")
        }
        let fm = FileManager.default
        let sums = String(decoding: try ToolUpdater.download(r.sum), as: UTF8.self)
        guard let expected = Checksum.expected(in: sums, for: r.zip.lastPathComponent) else {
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
