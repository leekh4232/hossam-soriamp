import Foundation
import SoriAmpCore

/// Claude Code·Codex에 SoriAmp의 MCP 서버를 등록하고 해제함
/// 설정 파일은 읽기만 하고, 고치는 일은 각 프로그램의 명령에 맡김. 모두 배경에서 부를 것
enum McpRegistry {
    static var app: String { Bundle.main.executablePath ?? CommandLine.arguments[0] }
    static var isTemporary: Bool { McpSetup.isTemporary(app, tempDir: NSTemporaryDirectory()) }

    static func state(_ agent: McpAgent) -> McpState {
        guard let exe = AgentCleanup.exePath(agent.rawValue) else { return .notInstalled }
        switch agent {
        case .claude:
            return McpSetup.claudeState(config: claudeConfig(), app: app)
        case .codex:
            let r = run(exe, McpSetup.codexGetArgs)
            return McpSetup.codexState(status: r.status, stdout: r.stdout, stderr: r.stderr, app: app)
        }
    }

    /// 등록함. 다른 위치로 등록된 것은 바꿈. 실패하면 이유를 줌
    static func register(_ agent: McpAgent) -> String? {
        guard let exe = AgentCleanup.exePath(agent.rawValue) else { return "\(agent.name)를 찾을 수 없음" }
        var restore: [String]?
        if agent == .claude, case .different = state(agent), let old = claudeConfig() {
            restore = McpSetup.claudeRestoreArgs(config: old)
            let r = run(exe, McpSetup.removeArgs(agent))
            if r.status != 0 { return McpSetup.reason(r.stderr) }
        }
        let r = run(exe, McpSetup.addArgs(agent, app: app))
        if r.status == 0, state(agent) == .registered { return nil }
        if let restore { _ = run(exe, restore) }
        return r.status == 0 ? "명령은 끝났지만 등록된 것을 확인하지 못함" : McpSetup.reason(r.stderr)
    }

    static func unregister(_ agent: McpAgent) -> String? {
        guard let exe = AgentCleanup.exePath(agent.rawValue) else { return "\(agent.name)를 찾을 수 없음" }
        let r = run(exe, McpSetup.removeArgs(agent))
        if r.status == 0, state(agent) == .notRegistered { return nil }
        return r.status == 0 ? "명령은 끝났지만 해제된 것을 확인하지 못함" : McpSetup.reason(r.stderr)
    }

    private static func claudeConfig() -> Data? {
        let env = ProcessInfo.processInfo.environment
        let dir = env["CLAUDE_CONFIG_DIR"] ?? env["HOME"] ?? NSHomeDirectory()
        return FileManager.default.contents(atPath: dir + "/.claude.json")
    }

    /// 출력을 파일로 받음. 파이프로 받으면 멈춘 프로그램의 자식이 파이프를 쥐고 있어 시간 제한이 듣지 않음
    private static func run(_ exe: String, _ args: [String], timeout: TimeInterval = 30) -> Tools.Result {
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
