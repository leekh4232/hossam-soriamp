import Foundation
import SoriAmpCore

/// Claude Code·Codex에 SoriAmp의 MCP 서버를 등록하고 해제함
/// 설정 파일은 읽기만 하고, 고치는 일은 각 프로그램의 명령에 맡김. 모두 배경에서 부를 것
enum McpRegistry {
    static var app: String { Bundle.main.executablePath ?? CommandLine.arguments[0] }
    static var isTemporary: Bool { McpSetup.isTemporary(app, tempDir: NSTemporaryDirectory()) }

    static func state(_ agent: McpAgent) -> McpState {
        guard let exe = AgentCleanup.exePath(agent.rawValue) else { return .notInstalled }
        let now = state(agent, exe, McpSetup.server)
        return now == .notRegistered ? oldEntry(agent, exe) ?? now : now
    }

    /// home은 AI 프로그램의 설정 폴더. nil이면 기본 자리
    private static func state(_ agent: McpAgent, _ exe: String, _ name: String, home: String? = nil) -> McpState {
        switch agent {
        case .claude:
            return McpSetup.claudeState(config: config(agent, home), app: app, name: name)
        case .codex:
            let r = run(agent, exe, McpSetup.codexGetArgs(name: name), home: home)
            return McpSetup.codexState(status: r.status, stdout: r.stdout, stderr: r.stderr, app: app)
        }
    }

    // MARK: 0.5.6까지의 등록

    /// 앞선 판의 앱이 옛 이름으로 등록한 것. 없으면 nil
    private static func oldEntry(_ agent: McpAgent, _ exe: String, home: String? = nil) -> McpState? {
        // 켤 때마다 AI 프로그램을 띄우지 않게 설정 글만 먼저 봄
        guard McpSetup.mentionsOldName(agent, config: config(agent, home)) else { return nil }
        let old = state(agent, exe, McpSetup.oldServer, home: home)
        return McpSetup.isOldApp(old) ? old : nil
    }

    private static func removeOldEntry(_ agent: McpAgent, _ exe: String, home: String? = nil) {
        if oldEntry(agent, exe, home: home) != nil { _ = run(agent, exe, McpSetup.removeArgs(agent, name: McpSetup.oldServer), home: home) }
    }

    /// 앞선 판으로 등록해 둔 AI 프로그램을 이 앱으로 이어 줌. 새 등록을 확인한 뒤에만 옛 등록을 지움
    /// Orca의 계정별 설정도 옛 등록이 있는 것만 이어 줌
    static func carryOver() {
        guard Bundle.main.bundleURL.pathExtension == "app", !isTemporary else { return }
        let support = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        for agent in McpAgent.allCases {
            guard let exe = AgentCleanup.exePath(agent.rawValue) else { continue }
            for home in [nil] + McpSetup.orcaHomes(agent, in: support) where oldEntry(agent, exe, home: home) != nil {
                switch state(agent, exe, McpSetup.server, home: home) {
                case .notRegistered: _ = register(agent, home: home)
                case .registered: removeOldEntry(agent, exe, home: home)
                default: break
                }
            }
        }
    }

    /// 등록함. 다른 위치로 등록된 것은 바꿈. 실패하면 이유를 줌
    static func register(_ agent: McpAgent, home: String? = nil) -> String? {
        guard let exe = AgentCleanup.exePath(agent.rawValue) else { return "\(agent.name)를 찾을 수 없음" }
        var restore: [String]?
        if agent == .claude, case .different = state(agent, exe, McpSetup.server, home: home), let old = config(agent, home) {
            restore = McpSetup.claudeRestoreArgs(config: old)
            let r = run(agent, exe, McpSetup.removeArgs(agent), home: home)
            if r.status != 0 { return McpSetup.reason(r.stderr) }
        }
        let r = run(agent, exe, McpSetup.addArgs(agent, app: app), home: home)
        if r.status == 0, state(agent, exe, McpSetup.server, home: home) == .registered {
            removeOldEntry(agent, exe, home: home)
            return nil
        }
        if let restore { _ = run(agent, exe, restore, home: home) }
        return r.status == 0 ? "명령은 끝났지만 등록된 것을 확인하지 못함" : McpSetup.reason(r.stderr)
    }

    static func unregister(_ agent: McpAgent) -> String? {
        guard let exe = AgentCleanup.exePath(agent.rawValue) else { return "\(agent.name)를 찾을 수 없음" }
        removeOldEntry(agent, exe)
        if state(agent) == .notRegistered { return nil }
        let r = run(agent, exe, McpSetup.removeArgs(agent))
        if r.status == 0, state(agent) == .notRegistered { return nil }
        return r.status == 0 ? "명령은 끝났지만 해제된 것을 확인하지 못함" : McpSetup.reason(r.stderr)
    }

    private static func config(_ agent: McpAgent, _ home: String?) -> Data? {
        let env = ProcessInfo.processInfo.environment
        let user = env["HOME"] ?? NSHomeDirectory()
        let dir = home ?? env[McpSetup.homeVariable(agent)] ?? (agent == .claude ? user : user + "/.codex")
        return FileManager.default.contents(atPath: "\(dir)/\(McpSetup.configFile(agent))")
    }

    /// 출력을 파일로 받음. 파이프로 받으면 멈춘 프로그램의 자식이 파이프를 쥐고 있어 시간 제한이 듣지 않음
    private static func run(_ agent: McpAgent, _ exe: String, _ args: [String], home: String? = nil, timeout: TimeInterval = 30) -> Tools.Result {
        let fm = FileManager.default
        let dir = fm.temporaryDirectory.appendingPathComponent("soriamp_mcp_" + UUID().uuidString)
        defer { try? fm.removeItem(at: dir) }
        let out = dir.appendingPathComponent("out"), err = dir.appendingPathComponent("err")
        let p = Process()
        p.executableURL = URL(fileURLWithPath: exe)
        p.arguments = args
        // 어느 프로젝트 폴더의 설정도 섞이지 않게 홈에서 돌림
        p.currentDirectoryURL = fm.homeDirectoryForCurrentUser
        var env = ProcessInfo.processInfo.environment
        // npm으로 깐 프로그램은 같은 폴더의 node가 PATH에 있어야 돎
        env["PATH"] = (exe as NSString).deletingLastPathComponent + ":/opt/homebrew/bin:/usr/local/bin:" + (env["PATH"] ?? "/usr/bin:/bin")
        if let home { env[McpSetup.homeVariable(agent)] = home }
        p.environment = env
        p.standardInput = FileHandle.nullDevice
        let done = DispatchSemaphore(value: 0)
        p.terminationHandler = { _ in done.signal() }
        do {
            try fm.createDirectory(at: dir, withIntermediateDirectories: true)
            fm.createFile(atPath: out.path, contents: nil)
            fm.createFile(atPath: err.path, contents: nil)
            p.standardOutput = try FileHandle(forWritingTo: out)
            p.standardError = try FileHandle(forWritingTo: err)
            try p.run()
        } catch {
            return Tools.Result(status: -1, stdout: Data(), stderr: error.localizedDescription)
        }
        if done.wait(timeout: .now() + timeout) == .timedOut {
            p.terminate()
            if done.wait(timeout: .now() + 3) == .timedOut { kill(p.processIdentifier, SIGKILL) }
            return Tools.Result(status: -1, stdout: Data(), stderr: "\(Int(timeout))초 안에 끝나지 않아 멈춤")
        }
        return Tools.Result(status: p.terminationStatus, stdout: fm.contents(atPath: out.path) ?? Data(),
                            stderr: String(decoding: fm.contents(atPath: err.path) ?? Data(), as: UTF8.self))
    }
}
