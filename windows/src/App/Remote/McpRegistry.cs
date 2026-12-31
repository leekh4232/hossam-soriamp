using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Forms;
using SoriAmp.Audio;
using SoriAmp.Core;
using SoriAmp.Download;

namespace SoriAmp.Remote
{
    /// Claude Code·Codex에 SoriAmp의 MCP 서버를 등록하고 해제함
    /// 설정 파일은 읽기만 하고, 고치는 일은 각 프로그램의 명령에 맡김. 모두 배경에서 부를 것
    static class McpRegistry
    {
        const int TimeoutMs = 30000;

        public static string App => Application.ExecutablePath;
        public static bool IsTemporary => McpSetup.IsTemporary(App, Path.GetTempPath());

        public static McpState State(McpAgent agent)
        {
            string exe = AgentCleanup.ExePath(McpSetup.Exe(agent));
            if (exe == null) return new McpState(McpStateKind.NotInstalled);
            var now = State(agent, exe, McpSetup.Server);
            return now.Kind == McpStateKind.NotRegistered ? OldEntry(agent, exe) ?? now : now;
        }

        static McpState State(McpAgent agent, string exe, string name)
        {
            if (agent == McpAgent.Claude)
                return File.Exists(ClaudeConfigPath) ? McpSetup.ClaudeState(ClaudeConfig(), App, name) : new McpState(McpStateKind.NotRegistered);
            var r = Run(exe, McpSetup.CodexGetArgs(name));
            if (r.Status != 0)
                return McpSetup.CodexNotFound(r.Stderr) ? new McpState(McpStateKind.NotRegistered) : new McpState(McpStateKind.Unknown, McpSetup.Reason(r.Stderr));
            return McpSetup.CodexState(Parse(Encoding.UTF8.GetString(r.Stdout)), App);
        }

        // MARK: 0.5.6까지의 등록

        /// 앞선 판의 앱이 옛 이름으로 등록한 것. 없으면 null
        static McpState? OldEntry(McpAgent agent, string exe)
        {
            if (!MentionsOldName(agent)) return null;
            var old = State(agent, exe, McpSetup.OldServer);
            return McpSetup.IsOldApp(old) ? old : (McpState?)null;
        }

        /// 켤 때마다 AI 프로그램을 띄우지 않게 설정 글만 먼저 봄
        static bool MentionsOldName(McpAgent agent)
        {
            bool claude = agent == McpAgent.Claude;
            string text = ReadText(claude ? ClaudeConfigPath : CodexConfigPath);
            return text != null && text.Contains(claude ? $"\"{McpSetup.OldServer}\"" : $"mcp_servers.{McpSetup.OldServer}]");
        }

        static void RemoveOldEntry(McpAgent agent, string exe)
        {
            if (OldEntry(agent, exe) != null) Run(exe, McpSetup.RemoveArgs(agent, McpSetup.OldServer));
        }

        /// 앞선 판으로 등록해 둔 AI 프로그램을 이 앱으로 이어 줌. 새 등록을 확인한 뒤에만 옛 등록을 지움
        public static void CarryOver()
        {
            if (IsTemporary) return;
            foreach (var agent in new[] { McpAgent.Claude, McpAgent.Codex })
            {
                if (!MentionsOldName(agent)) continue;
                string exe = AgentCleanup.ExePath(McpSetup.Exe(agent));
                if (exe == null || OldEntry(agent, exe) == null) continue;
                var now = State(agent, exe, McpSetup.Server).Kind;
                if (now == McpStateKind.NotRegistered) Register(agent);
                else if (now == McpStateKind.Registered) RemoveOldEntry(agent, exe);
            }
        }

        /// 등록함. 다른 위치로 등록된 것은 바꿈. 실패하면 이유를, 되면 null을 줌
        public static string Register(McpAgent agent)
        {
            string exe = AgentCleanup.ExePath(McpSetup.Exe(agent));
            if (exe == null) return McpSetup.Name(agent) + "를 찾을 수 없음";
            string[] restore = null;
            if (agent == McpAgent.Claude && State(agent, exe, McpSetup.Server).Kind == McpStateKind.Different)
            {
                restore = McpSetup.ClaudeRestoreArgs(Settings.Json().Serialize(McpSetup.ClaudeEntry(ClaudeConfig())));
                var removed = Run(exe, McpSetup.RemoveArgs(agent));
                if (removed.Status != 0) return McpSetup.Reason(removed.Stderr);
            }
            var r = Run(exe, McpSetup.AddArgs(agent, App));
            if (r.Status == 0 && State(agent, exe, McpSetup.Server).Kind == McpStateKind.Registered)
            {
                RemoveOldEntry(agent, exe);
                return null;
            }
            if (restore != null) Run(exe, restore);
            return r.Status == 0 ? "명령은 끝났지만 등록된 것을 확인하지 못함" : McpSetup.Reason(r.Stderr);
        }

        public static string Unregister(McpAgent agent)
        {
            string exe = AgentCleanup.ExePath(McpSetup.Exe(agent));
            if (exe == null) return McpSetup.Name(agent) + "를 찾을 수 없음";
            RemoveOldEntry(agent, exe);
            if (State(agent).Kind == McpStateKind.NotRegistered) return null;
            var r = Run(exe, McpSetup.RemoveArgs(agent));
            if (r.Status == 0 && State(agent).Kind == McpStateKind.NotRegistered) return null;
            return r.Status == 0 ? "명령은 끝났지만 해제된 것을 확인하지 못함" : McpSetup.Reason(r.Stderr);
        }

        static string ClaudeConfigPath => Path.Combine(
            Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude.json");

        static string CodexConfigPath => Path.Combine(Environment.GetEnvironmentVariable("CODEX_HOME")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex"), "config.toml");

        static object ClaudeConfig() => ReadText(ClaudeConfigPath) is string text ? Parse(text) : null;

        static string ReadText(string path)
        {
            try { return File.ReadAllText(path, Encoding.UTF8); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        static object Parse(string json)
        {
            try { return Settings.Json().DeserializeObject(json); }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        static Tools.Result Run(string exe, string[] args)
        {
            var clock = Stopwatch.StartNew();
            var r = Tools.Run(exe, args, TimeoutMs);
            if (r.Status != 0 && clock.ElapsedMilliseconds >= TimeoutMs) r.Stderr = $"{TimeoutMs / 1000}초 안에 끝나지 않아 멈춤";
            return r;
        }
    }
}
