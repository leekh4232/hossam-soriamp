import Foundation

/// 외부 도구(yt-dlp, ffmpeg, ffprobe) 찾기와 실행
/// Finder에서 실행한 앱은 PATH가 짧아서 Homebrew·pyenv 경로를 직접 살펴봄
enum Tools {
    private static var cache: [String: String] = [:]
    private static let lock = NSLock()

    static func path(_ name: String) -> String? {
        lock.lock()
        let known = cache[name]
        lock.unlock()
        // 찾은 뒤에 지워졌으면 다시 찾음
        if let known, FileManager.default.isExecutableFile(atPath: known) { return known }
        let home = FileManager.default.homeDirectoryForCurrentUser.path
        let dirs = ["/opt/homebrew/bin", "/usr/local/bin", "\(home)/.local/bin", "\(home)/.pyenv/shims",
                    "\(home)/Library/Python/3.12/bin", "\(home)/Library/Python/3.13/bin", "/usr/bin"]
        let candidates = dirs.map { "\($0)/\(name)" }.filter { FileManager.default.isExecutableFile(atPath: $0) }
        let managed = ToolUpdater.binDir.appendingPathComponent(name).path
        var found: String?
        if FileManager.default.isExecutableFile(atPath: managed) {
            // 앱이 직접 받아 최신으로 유지하는 것을 먼저 씀
            found = managed
        } else {
            // yt-dlp는 오래된 버전이면 유튜브를 열지 못하므로 여러 개가 깔려 있으면 가장 최신 것을 씀
            found = name == "yt-dlp" ? newestYtdlp(candidates) : candidates.first
        }
        if found == nil {
            // 마지막 수단: 로그인 셸의 PATH로 찾음
            let r = run("/bin/zsh", ["-lc", "command -v \(name)"], timeout: 5)
            let p = String(decoding: r.stdout, as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines)
            if r.status == 0, FileManager.default.isExecutableFile(atPath: p) { found = p }
        }
        if let found {
            lock.lock()
            cache[name] = found
            lock.unlock()
        }
        return found
    }

    /// 버전 문자열(예: 2026.08.19)을 숫자 묶음으로 비교해 가장 새 것을 고름
    private static func newestYtdlp(_ paths: [String]) -> String? {
        guard paths.count > 1 else { return paths.first }
        func version(_ p: String) -> [Int] {
            let out = String(decoding: run(p, ["--version"], timeout: 15).stdout, as: UTF8.self)
            return out.trimmingCharacters(in: .whitespacesAndNewlines).split(separator: ".").map { Int($0) ?? 0 }
        }
        return paths.map { ($0, version($0)) }.max { $0.1.lexicographicallyPrecedes($1.1) }?.0
    }

    /// 도구를 새로 설치한 뒤 다시 찾게 함
    static func resetCache() {
        lock.lock()
        cache.removeAll()
        lock.unlock()
    }

    struct Result {
        var status: Int32
        var stdout: Data
        var stderr: String
    }

    // MARK: 실행

    /// 이 앱이 쓰는 임시 폴더. 끝낼 때 지우고, 갑자기 꺼져 남은 것은 다음에 켤 때 지움
    static let tempDir = FileManager.default.temporaryDirectory
        .appendingPathComponent("SoriAmp-\(ProcessInfo.processInfo.processIdentifier)", isDirectory: true)

    static func removeStaleTempDirs() {
        let fm = FileManager.default
        for name in (try? fm.contentsOfDirectory(atPath: fm.temporaryDirectory.path)) ?? [] {
            guard name.hasPrefix("SoriAmp-"), let pid = pid_t(name.dropFirst("SoriAmp-".count)),
                  kill(pid, 0) != 0, errno == ESRCH else { continue }
            try? fm.removeItem(at: fm.temporaryDirectory.appendingPathComponent(name))
        }
    }

    /// 외부 도구의 환경 변수. scratch는 도구가 끝난 뒤 지울 폴더
    /// yt-dlp는 임시 폴더에 자신을 풀고 돌아, 도중에 끝내면 그것이 남으므로 실행마다 폴더를 따로 줌
    static func environment(for path: String) -> (env: [String: String], scratch: URL?) {
        var env = ProcessInfo.processInfo.environment
        // 앱이 받은 deno를 yt-dlp가 찾을 수 있게 bin 폴더를 맨 앞에 둠
        env["PATH"] = ToolUpdater.binDir.path + ":/opt/homebrew/bin:/usr/local/bin:" + (env["PATH"] ?? "/usr/bin:/bin")
        guard (path as NSString).lastPathComponent == "yt-dlp" else { return (env, nil) }
        let scratch = tempDir.appendingPathComponent(UUID().uuidString)
        guard (try? FileManager.default.createDirectory(at: scratch, withIntermediateDirectories: true)) != nil else { return (env, nil) }
        env["TMPDIR"] = scratch.path
        return (env, scratch)
    }

    private static var running: [ObjectIdentifier: Process] = [:]

    static func track(_ p: Process) {
        lock.lock(); defer { lock.unlock() }
        running[ObjectIdentifier(p)] = p
    }

    static func untrack(_ p: Process) {
        lock.lock(); defer { lock.unlock() }
        running[ObjectIdentifier(p)] = nil
    }

    /// 앱을 끝낼 때: 돌고 있는 외부 도구를 모두 끝내고 임시 폴더를 지움
    static func shutDown() {
        lock.lock()
        let list = Array(running.values)
        lock.unlock()
        list.forEach(killTree)
        try? FileManager.default.removeItem(at: tempDir)
    }

    /// yt-dlp_macos는 한 파일짜리 실행기라 실제 일은 자식 프로세스가 하고, ffmpeg도 자식으로 띄움
    /// 부모만 끝내면 자식이 계속 받으므로 자손을 먼저 끝내고 부모를 끝냄
    static func killTree(_ p: Process) {
        guard p.isRunning else { return }
        let root = p.processIdentifier
        var all: [pid_t] = [root]
        var queue: [pid_t] = [root]
        while let pid = queue.popLast() {
            let r = run("/usr/bin/pgrep", ["-P", String(pid)], timeout: 5)
            let kids = String(decoding: r.stdout, as: UTF8.self).split(separator: "\n").compactMap { pid_t($0.trimmingCharacters(in: .whitespaces)) }
            all += kids
            queue += kids
        }
        for pid in all.reversed() { kill(pid, SIGKILL) }
    }

    /// 끝날 때까지 기다림. 메인 스레드에서 부르지 말 것
    static func run(_ path: String, _ args: [String], timeout: TimeInterval) -> Result {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: path)
        p.arguments = args
        let (env, scratch) = environment(for: path)
        p.environment = env
        defer { if let scratch { try? FileManager.default.removeItem(at: scratch) } }
        let out = Pipe()
        let err = Pipe()
        p.standardOutput = out
        p.standardError = err
        p.standardInput = FileHandle.nullDevice
        let read = DispatchGroup()
        let dataLock = NSLock()
        var data = [Data(), Data()]
        for (i, pipe) in [out, err].enumerated() {
            read.enter()
            DispatchQueue.global().async {
                let d = pipe.fileHandleForReading.readDataToEndOfFile()
                dataLock.lock(); data[i] = d; dataLock.unlock()
                read.leave()
            }
        }
        do {
            try p.run()
        } catch {
            // 쓰는 쪽을 닫아야 위의 읽기가 끝남
            [out, err].forEach { try? $0.fileHandleForWriting.close() }
            return Result(status: -1, stdout: Data(), stderr: error.localizedDescription)
        }
        track(p)
        defer { untrack(p) }
        if read.wait(timeout: .now() + timeout) == .timedOut {
            killTree(p)
            // 떨어져 나간 자손이 출력을 붙잡고 있어도 끝없이 기다리지 않음
            _ = read.wait(timeout: .now() + 2)
        }
        p.waitUntilExit()
        dataLock.lock(); defer { dataLock.unlock() }
        return Result(status: p.terminationStatus, stdout: data[0], stderr: String(decoding: data[1], as: UTF8.self))
    }
}
