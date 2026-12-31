import Foundation

/// SoriAmp를 MCP 서버로 등록할 수 있는 AI 프로그램
public enum McpAgent: String, CaseIterable {
    case claude, codex

    public var name: String { self == .claude ? "Claude Code" : "Codex" }
}

public enum McpState: Equatable {
    case notInstalled
    case notRegistered
    case registered
    /// 같은 이름으로 다른 것이 등록됐거나 0.5.6까지의 앱이 등록한 것임. 값은 지금 등록된 명령
    case different(String)
    case unknown(String)
}

/// AI 프로그램에 SoriAmp를 등록할 때 쓰는 경로 찾기, 상태 판정, 명령 만들기. 파일과 프로세스는 앱 쪽에서 다룸
public enum McpSetup {
    public static let server = "mallang-soriamp"
    /// 0.5.6까지 등록하던 이름
    public static let oldServer = "soriamp"

    // MARK: 경로

    /// Finder에서 띄운 앱은 PATH가 짧아서 흔한 설치 위치를 함께 살펴봄. nodeVersions는 nvm으로 깐 node 버전 폴더 이름
    public static func searchDirs(home: String, path: String, nodeVersions: [String]) -> [String] {
        var dirs = path.split(separator: ":").map(String.init)
        dirs += ["\(home)/.local/bin", "/opt/homebrew/bin", "/usr/local/bin", "\(home)/.npm-global/bin",
                 "\(home)/.claude/local", "\(home)/.volta/bin", "\(home)/.bun/bin", "\(home)/Library/pnpm"]
        dirs += nodeVersions.sorted { $0.compare($1, options: .numeric) == .orderedDescending }
            .map { "\(home)/.nvm/versions/node/\($0)/bin" }
        var seen = Set<String>()
        return dirs.filter { !$0.isEmpty && seen.insert($0).inserted }
    }

    public static func find(_ exe: String, in dirs: [String], isExecutable: (String) -> Bool) -> String? {
        dirs.lazy.map { ($0 as NSString).appendingPathComponent(exe) }.first(where: isExecutable)
    }

    /// 다음에 켤 때 사라질 위치(App Translocation, 임시 폴더)면 true. 그 경로를 등록하면 곧 끊어짐
    public static func isTemporary(_ path: String, tempDir: String) -> Bool {
        if path.contains("/AppTranslocation/") { return true }
        let temps = [tempDir, "/tmp", "/private/tmp", "/var/tmp", "/private/var/tmp", "/var/folders", "/private/var/folders"]
        return temps.contains { dir in
            let d = dir.hasSuffix("/") ? dir : dir + "/"
            return d != "/" && path.hasPrefix(d)
        }
    }

    // MARK: 상태

    /// Claude Code의 사용자 설정(.claude.json)에서 등록한 항목을 봄. 파일이 없으면 nil을 줌
    public static func claudeState(config: Data?, app: String, name: String = server) -> McpState {
        guard let config else { return .notRegistered }
        guard let root = (try? JSONSerialization.jsonObject(with: config)) as? [String: Any] else {
            return .unknown("Claude Code 설정 파일을 읽을 수 없음")
        }
        guard let entry = (root["mcpServers"] as? [String: Any])?[name] as? [String: Any] else { return .notRegistered }
        return state(entry, app: app)
    }

    /// `codex mcp get <이름> --json`의 결과로 판정함
    public static func codexState(status: Int32, stdout: Data, stderr: String, app: String) -> McpState {
        if status != 0 {
            return stderr.contains("No MCP server named") ? .notRegistered : .unknown(reason(stderr))
        }
        guard let root = (try? JSONSerialization.jsonObject(with: stdout)) as? [String: Any],
              let transport = root["transport"] as? [String: Any] else { return .unknown("Codex의 답을 읽을 수 없음") }
        let s = state(transport, app: app)
        if root["enabled"] as? Bool == false { return .different(describe(transport) + " (꺼져 있음)") }
        return s
    }

    /// 옛 이름으로 읽은 상태가 0.5.6까지의 이 앱을 가리키면 true. 사용자가 따로 넣은 것이나 꺼 둔 것이면 false
    public static func isOldApp(_ state: McpState) -> Bool {
        guard case .different(let command) = state else { return false }
        return command.hasSuffix("/SoriAmp mcp") || command.hasSuffix("/Hossam SoriAmp mcp")
    }

    // MARK: 설정 폴더

    /// 설정 폴더를 정해 주는 환경 변수
    public static func homeVariable(_ agent: McpAgent) -> String { agent == .claude ? "CLAUDE_CONFIG_DIR" : "CODEX_HOME" }

    public static func configFile(_ agent: McpAgent) -> String { agent == .claude ? ".claude.json" : "config.toml" }

    /// 설정 글에 옛 이름이 있으면 true. AI 프로그램을 띄우기 전에 거르는 데만 쓰고, 이 앱의 등록인지는 isOldApp으로 봄
    public static func mentionsOldName(_ agent: McpAgent, config: Data?) -> Bool {
        let mark = agent == .claude ? "\"\(oldServer)\"" : "mcp_servers.\(oldServer)]"
        return config.map { String(decoding: $0, as: UTF8.self).contains(mark) } ?? false
    }

    /// Orca가 계정마다 따로 두는 설정 폴더 가운데 옛 이름이 있는 것. base는 Orca의 자료 폴더가 있는 폴더
    public static func orcaHomes(_ agent: McpAgent, in base: URL) -> [String] {
        let accounts = base.appendingPathComponent("orca/" + (agent == .claude ? "claude-profiles" : "codex-accounts")).path
        return ((try? FileManager.default.contentsOfDirectory(atPath: accounts)) ?? []).sorted()
            .map { "\(accounts)/\($0)/home" }
            .filter { mentionsOldName(agent, config: FileManager.default.contents(atPath: "\($0)/\(configFile(agent))")) }
    }

    private static func state(_ entry: [String: Any], app: String) -> McpState {
        func real(_ p: String) -> String { URL(fileURLWithPath: p).resolvingSymlinksInPath().path }
        if let command = entry["command"] as? String, real(command) == real(app), entry["args"] as? [String] == ["mcp"] {
            return .registered
        }
        return .different(describe(entry))
    }

    private static func describe(_ entry: [String: Any]) -> String {
        if let url = entry["url"] as? String { return url }
        return ([entry["command"] as? String ?? "?"] + (entry["args"] as? [String] ?? [])).joined(separator: " ")
    }

    /// 명령이 남긴 오류 글에서 빈 줄을 빼고 앞의 몇 줄만 보여 줌
    public static func reason(_ text: String) -> String {
        let lines = text.components(separatedBy: .newlines).map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
        return lines.isEmpty ? "이유를 알리지 않고 끝남" : lines.prefix(4).joined(separator: "\n")
    }

    // MARK: 명령

    /// 모든 프로젝트에서 쓰게 사용자 범위로 등록함(Codex는 늘 사용자 설정에 씀)
    public static func addArgs(_ agent: McpAgent, app: String) -> [String] {
        agent == .claude ? ["mcp", "add", server, "-s", "user", "--", app, "mcp"] : ["mcp", "add", server, "--", app, "mcp"]
    }

    public static func removeArgs(_ agent: McpAgent, name: String = server) -> [String] {
        ["mcp", "remove", name] + (agent == .claude ? ["-s", "user"] : [])
    }

    public static func codexGetArgs(name: String = server) -> [String] { ["mcp", "get", name, "--json"] }

    /// Claude Code는 있는 이름에 덮어쓰지 못해 지우고 다시 넣어야 함. 다시 넣기가 실패했을 때 원래 항목을 되살리는 명령
    public static func claudeRestoreArgs(config: Data) -> [String]? {
        guard let root = (try? JSONSerialization.jsonObject(with: config)) as? [String: Any],
              let entry = (root["mcpServers"] as? [String: Any])?[server],
              let json = try? JSONSerialization.data(withJSONObject: entry, options: .withoutEscapingSlashes) else { return nil }
        return ["mcp", "add-json", server, String(decoding: json, as: UTF8.self), "-s", "user"]
    }

    /// 사용자가 터미널에 붙여 넣을 명령
    public static func shellLine(_ agent: McpAgent, _ args: [String]) -> String {
        ([agent.rawValue] + args.map(quote)).joined(separator: " ")
    }

    private static func quote(_ s: String) -> String {
        let plain = CharacterSet(charactersIn: "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_./")
        return s.unicodeScalars.allSatisfy(plain.contains) ? s : shellQuote(s)
    }

    /// 셸이 글자 그대로 읽게 작은따옴표로 묶음
    /// .literal이 없으면 결합 문자가 붙은 작은따옴표를 다른 글자로 보고 건너뛰어, 뒤에 이어진 글이 명령으로 실행될 수 있음
    public static func shellQuote(_ s: String) -> String {
        "'" + s.replacingOccurrences(of: "'", with: "'\\''", options: .literal) + "'"
    }
}
