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
            if (agent == McpAgent.Claude)
                return File.Exists(ClaudeConfigPath) ? McpSetup.ClaudeState(ClaudeConfig(), App) : new McpState(McpStateKind.NotRegistered);
            var r = Run(exe, McpSetup.CodexGetArgs);
            if (r.Status != 0)
                return McpSetup.CodexNotFound(r.Stderr) ? new McpState(McpStateKind.NotRegistered) : new McpState(McpStateKind.Unknown, McpSetup.Reason(r.Stderr));
            return McpSetup.CodexState(Parse(Encoding.UTF8.GetString(r.Stdout)), App);
        }

        /// 등록함. 다른 위치로 등록된 것은 바꿈. 실패하면 이유를, 되면 null을 줌
        public static string Register(McpAgent agent)
        {
            string exe = AgentCleanup.ExePath(McpSetup.Exe(agent));
            if (exe == null) return McpSetup.Name(agent) + "를 찾을 수 없음";
            string[] restore = null;
            if (agent == McpAgent.Claude && State(agent).Kind == McpStateKind.Different)
            {
                restore = McpSetup.ClaudeRestoreArgs(Settings.Json().Serialize(McpSetup.ClaudeEntry(ClaudeConfig())));
                var removed = Run(exe, McpSetup.RemoveArgs(agent));
                if (removed.Status != 0) return McpSetup.Reason(removed.Stderr);
            }
            var r = Run(exe, McpSetup.AddArgs(agent, App));
            if (r.Status == 0 && State(agent).Kind == McpStateKind.Registered) return null;
            if (restore != null) Run(exe, restore);
            return r.Status == 0 ? "명령은 끝났지만 등록된 것을 확인하지 못함" : McpSetup.Reason(r.Stderr);
        }

        public static string Unregister(McpAgent agent)
        {
            string exe = AgentCleanup.ExePath(McpSetup.Exe(agent));
            if (exe == null) return McpSetup.Name(agent) + "를 찾을 수 없음";
            var r = Run(exe, McpSetup.RemoveArgs(agent));
            if (r.Status == 0 && State(agent).Kind == McpStateKind.NotRegistered) return null;
            return r.Status == 0 ? "명령은 끝났지만 해제된 것을 확인하지 못함" : McpSetup.Reason(r.Stderr);
        }

        static string ClaudeConfigPath => Path.Combine(
            Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude.json");

        static object ClaudeConfig()
        {
            try { return Parse(File.ReadAllText(ClaudeConfigPath, Encoding.UTF8)); }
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
