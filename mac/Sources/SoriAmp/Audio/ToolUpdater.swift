import CryptoKit
import Foundation
import SoriAmpCore

/// yt-dlp와 deno를 앱 지원 폴더(bin)에 직접 받아 최신으로 유지함
/// 유튜브는 자주 바뀌어서 yt-dlp가 오래되면 재생이 막힘. deno는 yt-dlp가 유튜브를 해석할 때 쓰는 JS 런타임
/// 받은 파일은 릴리스에 함께 올라오는 SHA-256 체크섬과 맞을 때만 설치함
enum ToolUpdater {
    static let binDir = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        .appendingPathComponent("SoriAmp/bin")

    private static let defaults = UserDefaults.standard
    private static let queue = DispatchQueue(label: "SoriAmp.ToolUpdater")
    /// 확인이 끝나기를 기다리는 쪽(메인 스레드에서만 만짐). 비어 있지 않으면 확인하는 중임
    private static var waiting: [(Report) -> Void] = []
    private static let checking = DispatchGroup()
    /// 실패한 확인까지 친 마지막 시각
    private static var lastTry = Date.distantPast
    private static let checkInterval: TimeInterval = 24 * 3600

    static var autoUpdate: Bool {
        get { defaults.object(forKey: "tools.autoUpdate") as? Bool ?? true }
        set { defaults.set(newValue, forKey: "tools.autoUpdate") }
    }

    static func installedVersion(_ tool: Tool) -> String? { defaults.string(forKey: "tools.\(tool.rawValue).version") }
    static var lastCheck: Date? { defaults.object(forKey: "tools.lastCheck") as? Date }

    enum Tool: String, CaseIterable {
        case ytdlp = "yt-dlp", deno

        var executable: URL { ToolUpdater.binDir.appendingPathComponent(rawValue) }
        fileprivate var repo: String { self == .ytdlp ? "yt-dlp/yt-dlp" : "denoland/deno" }
    }

    struct Report {
        var updated: [String] = []
        var failures: [String] = []
    }

    /// 앱을 켤 때: 자동 업데이트가 켜져 있고 마지막 확인 뒤 하루가 지났으면 뒤에서 확인함
    static func checkOnLaunch(done: @escaping (Report) -> Void) {
        guard autoUpdate else { return }
        let missing = Tool.allCases.contains { !FileManager.default.isExecutableFile(atPath: $0.executable.path) }
        if !missing, let last = lastCheck, Date().timeIntervalSince(last) < checkInterval { return }
        check(done: done)
    }

    /// 유튜브 재생이 실패했을 때: 10분에 한 번까지만 확인함. 새 버전을 설치했으면 true
    static func checkAfterFailure(done: @escaping (Bool) -> Void) {
        guard autoUpdate else { done(false); return }
        if waiting.isEmpty, Date().timeIntervalSince(max(lastTry, lastCheck ?? .distantPast)) < 600 { done(false); return }
        check { done(!$0.updated.isEmpty) }
    }

    /// yt-dlp의 경로. 처음 켜서 아직 받는 중이면 다 받을 때까지 기다림. 메인 스레드에서 부르지 말 것
    static func ytdlp() -> String? {
        if let p = Tools.path("yt-dlp") { return p }
        _ = checking.wait(timeout: .now() + 180)
        return Tools.path("yt-dlp")
    }

    /// 최신 버전을 확인하고 필요하면 설치함. 끝나면 메인 스레드에서 done을 부름. 이미 확인 중이면 그 결과를 함께 받음
    static func check(done: @escaping (Report) -> Void) {
        waiting.append(done)
        guard waiting.count == 1 else { return }
        lastTry = Date()
        checking.enter()
        queue.async {
            var report = Report()
            for tool in Tool.allCases {
                do {
                    if let v = try update(tool) { report.updated.append("\(tool.rawValue) \(v)") }
                } catch {
                    report.failures.append("\(tool.rawValue): \(error.localizedDescription)")
                }
            }
            // 인터넷이 끊겨 실패한 것을 확인한 것으로 치면 하루 동안 다시 보지 않게 됨
            if report.failures.isEmpty { defaults.set(Date(), forKey: "tools.lastCheck") }
            if !report.updated.isEmpty { Tools.resetCache() }
            checking.leave()
            DispatchQueue.main.async {
                let list = waiting
                waiting = []
                list.forEach { $0(report) }
            }
        }
    }

    // MARK: 설치

    struct Failure: LocalizedError {
        var errorDescription: String?
        /// 서버가 거절했으면 그 응답 번호
        var status: Int?
        init(_ s: String, status: Int? = nil) {
            errorDescription = s
            self.status = status
        }
    }

    /// 새 버전을 설치했으면 그 버전, 이미 최신이면 nil
    private static func update(_ tool: Tool) throws -> String? {
        guard let page = try latestPage(tool.repo) else { throw Failure("최신 버전을 알아낼 수 없음") }
        let fm = FileManager.default
        if page.tag == installedVersion(tool), fm.isExecutableFile(atPath: tool.executable.path) { return nil }

        func asset(_ name: String) throws -> Data {
            do {
                return try download(page.file(name))
            } catch let e as Failure where e.status == 404 {
                throw Failure("\(name) 파일이 릴리스에 없음")
            }
        }
        let name: String
        let sumsName: String
        switch tool {
        case .ytdlp:
            // 파이썬 없이 혼자 도는 맥용 실행 파일(Apple Silicon·Intel 공용)
            name = "yt-dlp_macos"
            sumsName = "SHA2-256SUMS"
        case .deno:
            #if arch(arm64)
            name = "deno-aarch64-apple-darwin.zip"
            #else
            name = "deno-x86_64-apple-darwin.zip"
            #endif
            sumsName = name + ".sha256sum"
        }
        let sums = String(decoding: try asset(sumsName), as: UTF8.self)
        guard let expected = Checksum.expected(in: sums, for: name) else { throw Failure("체크섬을 찾을 수 없음") }
        let data = try asset(name)
        let actual = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
        guard actual == expected else { throw Failure("체크섬이 맞지 않아 설치하지 않음") }

        try fm.createDirectory(at: binDir, withIntermediateDirectories: true)
        let work = fm.temporaryDirectory.appendingPathComponent("SoriAmp-\(UUID().uuidString)")
        try fm.createDirectory(at: work, withIntermediateDirectories: true)
        defer { try? fm.removeItem(at: work) }
        let fresh: URL
        if name.hasSuffix(".zip") {
            let zip = work.appendingPathComponent(name)
            try data.write(to: zip)
            let r = Tools.run("/usr/bin/ditto", ["-x", "-k", zip.path, work.path], timeout: 120)
            fresh = work.appendingPathComponent(tool.rawValue)
            guard r.status == 0, fm.fileExists(atPath: fresh.path) else { throw Failure("압축을 풀 수 없음") }
        } else {
            fresh = work.appendingPathComponent(tool.rawValue)
            try data.write(to: fresh)
        }
        try fm.setAttributes([.posixPermissions: 0o755], ofItemAtPath: fresh.path)
        // 받은 파일이 실제로 도는지 확인한 뒤에 교체함
        let test = Tools.run(fresh.path, ["--version"], timeout: 60)
        guard test.status == 0 else { throw Failure("받은 파일이 실행되지 않음") }
        if fm.fileExists(atPath: tool.executable.path) {
            _ = try fm.replaceItemAt(tool.executable, withItemAt: fresh)
        } else {
            try fm.moveItem(at: fresh, to: tool.executable)
        }
        defaults.set(page.tag, forKey: "tools.\(tool.rawValue).version")
        return page.tag
    }

    // MARK: 네트워크

    /// 저장소의 최신 릴리스. 올린 릴리스가 없으면 nil
    static func latestPage(_ repo: String) throws -> ReleasePage? {
        var req = URLRequest(url: URL(string: "https://github.com/\(repo)/releases/latest")!, timeoutInterval: 60)
        req.httpMethod = "HEAD"
        let end = try fetch(req).url
        if let page = ReleasePage(end) { return page }
        guard ReleasePage.isEmptyList(end) else { throw Failure("최신 버전을 알아낼 수 없음") }
        return nil
    }

    static func download(_ url: URL) throws -> Data { try fetch(URLRequest(url: url, timeoutInterval: 300)).data }

    /// 받은 내용과, 넘겨주기를 모두 따라간 끝 주소
    private static func fetch(_ request: URLRequest) throws -> (data: Data, url: URL) {
        var req = request
        req.setValue("SoriAmp/1.0", forHTTPHeaderField: "User-Agent")
        var result: Result<(data: Data, url: URL), Error> = .failure(Failure("내려받기 실패"))
        let sem = DispatchSemaphore(value: 0)
        URLSession.shared.dataTask(with: req) { data, response, error in
            if let error {
                result = .failure(error)
            } else if let http = response as? HTTPURLResponse, http.statusCode != 200 {
                let text = GitHubRefusal.text(status: http.statusCode) { http.value(forHTTPHeaderField: $0) }
                result = .failure(Failure(text, status: http.statusCode))
            } else if let data, let url = response?.url {
                result = .success((data, url))
            }
            sem.signal()
        }.resume()
        sem.wait()
        return try result.get()
    }

    static func json(_ url: URL) throws -> [String: Any] {
        guard let obj = try JSONSerialization.jsonObject(with: download(url)) as? [String: Any] else {
            throw Failure("릴리스 정보를 읽을 수 없음")
        }
        return obj
    }
}
