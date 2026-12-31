using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SoriAmp.Core
{
    /// SoriAmp를 MCP 서버로 등록할 수 있는 AI 프로그램
    public enum McpAgent { Claude, Codex }

    public enum McpStateKind { NotInstalled, NotRegistered, Registered, Different, Unknown }

    /// Detail: Different는 지금 등록된 명령, Unknown은 이유
    public struct McpState
    {
        public McpStateKind Kind;
        public string Detail;

        public McpState(McpStateKind kind, string detail = null) { Kind = kind; Detail = detail; }
    }

    /// AI 프로그램에 SoriAmp를 등록할 때 쓰는 경로 찾기, 상태 판정, 명령 만들기. 파일과 프로세스는 앱 쪽에서 다룸
    /// 설정은 JavaScriptSerializer가 읽은 모양(Dictionary, object[])으로 받음
    public static class McpSetup
    {
        public const string Server = "mallang-soriamp";
        /// 0.5.6까지 등록하던 이름
        public const string OldServer = "soriamp";

        public static string Name(McpAgent a) => a == McpAgent.Claude ? "Claude Code" : "Codex";
        public static string Exe(McpAgent a) => a == McpAgent.Claude ? "claude" : "codex";

        // MARK: 경로

        /// 탐색기에서 켠 앱은 설치 직후 바뀐 PATH를 모르므로 레지스트리의 PATH와 흔한 설치 위치도 살펴봄
        public static List<string> SearchDirs(string path, string userPath, string home, string appData, string localAppData)
        {
            var dirs = ((path ?? "") + ";" + (userPath ?? "")).Split(';').Select(d => d.Trim().Trim('"')).Where(d => d.Length > 0).ToList();
            dirs.Add(Path.Combine(appData, "npm"));
            dirs.Add(Path.Combine(home, @".local\bin"));
            dirs.Add(Path.Combine(localAppData, @"Microsoft\WinGet\Links"));
            dirs.Add(Path.Combine(localAppData, "pnpm"));
            dirs.Add(Path.Combine(localAppData, @"Volta\bin"));
            dirs.Add(Path.Combine(home, @".bun\bin"));
            dirs.Add(Path.Combine(home, @"scoop\shims"));
            return dirs.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static string Find(string exe, IEnumerable<string> dirs, Func<string, bool> exists)
        {
            foreach (var d in dirs)
                foreach (var ext in new[] { ".exe", ".cmd", ".bat" })
                {
                    try
                    {
                        string f = Path.Combine(d, exe + ext);
                        if (exists(f)) return f;
                    }
                    catch (ArgumentException) { }  // PATH에 쓸 수 없는 글자가 든 경우
                }
            return null;
        }

        /// 압축 파일 안에서 바로 켠 앱은 임시 폴더에서 돎. 그 경로를 등록하면 곧 끊어짐
        public static bool IsTemporary(string path, string tempDir) =>
            path.IndexOf(@"\AppData\Local\Temp\", StringComparison.OrdinalIgnoreCase) >= 0
            || (!string.IsNullOrEmpty(tempDir) && path.StartsWith(tempDir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));

        // MARK: 상태

        /// Claude Code의 사용자 설정(.claude.json)에서 등록한 항목을 봄
        public static McpState ClaudeState(object config, string app, string name = Server)
        {
            if (!(config is Dictionary<string, object> root)) return new McpState(McpStateKind.Unknown, "Claude Code 설정 파일을 읽을 수 없음");
            var entry = ClaudeEntry(root, name);
            return entry == null ? new McpState(McpStateKind.NotRegistered) : State(entry, app);
        }

        public static Dictionary<string, object> ClaudeEntry(object config, string name = Server) => Dict(Dict(config, "mcpServers"), name);

        public static bool CodexNotFound(string stderr) => stderr.Contains("No MCP server named");

        /// `codex mcp get <이름> --json`의 답으로 판정함
        public static McpState CodexState(object reply, string app)
        {
            var transport = Dict(reply, "transport");
            if (transport == null) return new McpState(McpStateKind.Unknown, "Codex의 답을 읽을 수 없음");
            if (((Dictionary<string, object>)reply).TryGetValue("enabled", out object on) && on is bool b && !b)
                return new McpState(McpStateKind.Different, Describe(transport) + " (꺼져 있음)");
            return State(transport, app);
        }

        /// 옛 이름으로 읽은 상태가 0.5.6까지의 이 앱을 가리키면 true. 사용자가 따로 넣은 것이나 꺼 둔 것이면 false
        public static bool IsOldApp(McpState state) => state.Kind == McpStateKind.Different
            && new[] { @"\SoriAmp.exe mcp", @"\Hossam SoriAmp.exe mcp" }.Any(end => state.Detail.Replace('/', '\\').EndsWith(end, StringComparison.OrdinalIgnoreCase));

        // MARK: 설정 폴더

        /// 설정 폴더를 정해 주는 환경 변수
        public static string HomeVariable(McpAgent a) => a == McpAgent.Claude ? "CLAUDE_CONFIG_DIR" : "CODEX_HOME";

        public static string ConfigFile(McpAgent a) => a == McpAgent.Claude ? ".claude.json" : "config.toml";

        public static string ReadText(string path)
        {
            try { return File.ReadAllText(path, Encoding.UTF8); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        /// 설정 글에 옛 이름이 있으면 true. AI 프로그램을 띄우기 전에 거르는 데만 쓰고, 이 앱의 등록인지는 IsOldApp으로 봄
        public static bool MentionsOldName(McpAgent a, string config) =>
            config != null && config.Contains(a == McpAgent.Claude ? $"\"{OldServer}\"" : $"mcp_servers.{OldServer}]");

        /// Orca가 계정마다 따로 두는 설정 폴더 가운데 옛 이름이 있는 것. root는 Orca의 자료 폴더가 있는 폴더
        public static List<string> OrcaHomes(McpAgent a, string root)
        {
            string accounts = Path.Combine(root, "orca", a == McpAgent.Claude ? "claude-profiles" : "codex-accounts");
            string[] folders;
            try { folders = Directory.GetDirectories(accounts); }
            catch (IOException) { return new List<string>(); }
            catch (UnauthorizedAccessException) { return new List<string>(); }
            return folders.Select(d => Path.Combine(d, "home")).Where(h => MentionsOldName(a, ReadText(Path.Combine(h, ConfigFile(a))))).ToList();
        }

        static Dictionary<string, object> Dict(object o, string key) =>
            o is Dictionary<string, object> d && d.TryGetValue(key, out object v) ? v as Dictionary<string, object> : null;

        static string Str(Dictionary<string, object> d, string key) => d.TryGetValue(key, out object v) ? v as string : null;

        static List<string> Args(Dictionary<string, object> d) =>
            d.TryGetValue("args", out object v) && v is object[] a ? a.Select(x => x as string ?? "").ToList() : new List<string>();

        static McpState State(Dictionary<string, object> entry, string app)
        {
            string command = Str(entry, "command");
            bool same = command != null && string.Equals(command.Replace('/', '\\'), app, StringComparison.OrdinalIgnoreCase);
            return same && Args(entry).SequenceEqual(new[] { "mcp" })
                ? new McpState(McpStateKind.Registered)
                : new McpState(McpStateKind.Different, Describe(entry));
        }

        static string Describe(Dictionary<string, object> entry) =>
            Str(entry, "url") ?? string.Join(" ", new[] { Str(entry, "command") ?? "?" }.Concat(Args(entry)));

        /// 명령이 남긴 오류 글에서 빈 줄을 빼고 앞의 몇 줄만 보여 줌
        public static string Reason(string text)
        {
            var lines = (text ?? "").Split('\r', '\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(4).ToList();
            return lines.Count == 0 ? "이유를 알리지 않고 끝남" : string.Join("\n", lines);
        }

        // MARK: 명령

        /// 모든 프로젝트에서 쓰게 사용자 범위로 등록함(Codex는 늘 사용자 설정에 씀)
        public static string[] AddArgs(McpAgent a, string app) => a == McpAgent.Claude
            ? new[] { "mcp", "add", Server, "-s", "user", "--", app, "mcp" }
            : new[] { "mcp", "add", Server, "--", app, "mcp" };

        public static string[] RemoveArgs(McpAgent a, string name = Server) => a == McpAgent.Claude
            ? new[] { "mcp", "remove", name, "-s", "user" }
            : new[] { "mcp", "remove", name };

        public static string[] CodexGetArgs(string name = Server) => new[] { "mcp", "get", name, "--json" };

        /// Claude Code는 있는 이름에 덮어쓰지 못해 지우고 다시 넣어야 함. 다시 넣기가 실패했을 때 원래 항목을 되살리는 명령
        public static string[] ClaudeRestoreArgs(string entryJson) => new[] { "mcp", "add-json", Server, entryJson, "-s", "user" };

        /// 사용자가 PowerShell에 붙여 넣을 명령
        public static string ShellLine(McpAgent a, string[] args) =>
            Exe(a) + " " + string.Join(" ", args.Select(s => s.All(c => c < 128 && (char.IsLetterOrDigit(c) || @"-_.:\".IndexOf(c) >= 0)) ? s : Util.PsQuote(s)));
    }
}
