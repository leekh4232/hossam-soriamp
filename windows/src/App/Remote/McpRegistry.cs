using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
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

        /// home은 AI 프로그램의 설정 폴더. null이면 기본 자리
        static McpState State(McpAgent agent, string exe, string name, string home = null)
        {
            if (agent == McpAgent.Claude)
                return File.Exists(ConfigPath(agent, home)) ? McpSetup.ClaudeState(ClaudeConfig(home), App, name) : new McpState(McpStateKind.NotRegistered);
            var r = Run(agent, exe, McpSetup.CodexGetArgs(name), home);
            if (r.Status != 0)
                return McpSetup.CodexNotFound(r.Stderr) ? new McpState(McpStateKind.NotRegistered) : new McpState(McpStateKind.Unknown, McpSetup.Reason(r.Stderr));
            return McpSetup.CodexState(Parse(Encoding.UTF8.GetString(r.Stdout)), App);
        }

        // MARK: 0.5.6까지의 등록

        /// 앞선 판의 앱이 옛 이름으로 등록한 것. 없으면 null
        static McpState? OldEntry(McpAgent agent, string exe, string home = null)
        {
            // 켤 때마다 AI 프로그램을 띄우지 않게 설정 글만 먼저 봄
            if (!McpSetup.MentionsOldName(agent, McpSetup.ReadText(ConfigPath(agent, home)))) return null;
            var old = State(agent, exe, McpSetup.OldServer, home);
            return McpSetup.IsOldApp(old) ? old : (McpState?)null;
        }

        static void RemoveOldEntry(McpAgent agent, string exe, string home = null)
        {
            if (OldEntry(agent, exe, home) != null) Run(agent, exe, McpSetup.RemoveArgs(agent, McpSetup.OldServer), home);
        }

        /// 앞선 판으로 등록해 둔 AI 프로그램을 이 앱으로 이어 줌. 새 등록을 확인한 뒤에만 옛 등록을 지움
        /// Orca의 계정별 설정도 옛 등록이 있는 것만 이어 줌
        public static void CarryOver()
        {
            if (IsTemporary) return;
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            foreach (var agent in new[] { McpAgent.Claude, McpAgent.Codex })
            {
                string exe = AgentCleanup.ExePath(McpSetup.Exe(agent));
                if (exe == null) continue;
                foreach (string home in new string[] { null }.Concat(McpSetup.OrcaHomes(agent, appData)))
                {
                    if (OldEntry(agent, exe, home) == null) continue;
                    var now = State(agent, exe, McpSetup.Server, home).Kind;
                    if (now == McpStateKind.NotRegistered) Register(agent, home);
                    else if (now == McpStateKind.Registered) RemoveOldEntry(agent, exe, home);
                }
            }
        }

        /// 등록함. 다른 위치로 등록된 것은 바꿈. 실패하면 이유를, 되면 null을 줌
        public static string Register(McpAgent agent, string home = null)
        {
            string exe = AgentCleanup.ExePath(McpSetup.Exe(agent));
            if (exe == null) return McpSetup.Name(agent) + "를 찾을 수 없음";
            string[] restore = null;
            if (agent == McpAgent.Claude && State(agent, exe, McpSetup.Server, home).Kind == McpStateKind.Different)
            {
                restore = McpSetup.ClaudeRestoreArgs(Settings.Json().Serialize(McpSetup.ClaudeEntry(ClaudeConfig(home))));
                var removed = Run(agent, exe, McpSetup.RemoveArgs(agent), home);
                if (removed.Status != 0) return McpSetup.Reason(removed.Stderr);
            }
            var r = Run(agent, exe, McpSetup.AddArgs(agent, App), home);
            if (r.Status == 0 && State(agent, exe, McpSetup.Server, home).Kind == McpStateKind.Registered)
            {
                RemoveOldEntry(agent, exe, home);
                return null;
            }
            if (restore != null) Run(agent, exe, restore, home);
            return r.Status == 0 ? "명령은 끝났지만 등록된 것을 확인하지 못함" : McpSetup.Reason(r.Stderr);
        }

        public static string Unregister(McpAgent agent)
        {
            string exe = AgentCleanup.ExePath(McpSetup.Exe(agent));
            if (exe == null) return McpSetup.Name(agent) + "를 찾을 수 없음";
            RemoveOldEntry(agent, exe);
            if (State(agent).Kind == McpStateKind.NotRegistered) return null;
            var r = Run(agent, exe, McpSetup.RemoveArgs(agent));
            if (r.Status == 0 && State(agent).Kind == McpStateKind.NotRegistered) return null;
            return r.Status == 0 ? "명령은 끝났지만 해제된 것을 확인하지 못함" : McpSetup.Reason(r.Stderr);
        }

        static string ConfigPath(McpAgent agent, string home)
        {
            string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string dir = home ?? Environment.GetEnvironmentVariable(McpSetup.HomeVariable(agent))
                ?? (agent == McpAgent.Claude ? user : Path.Combine(user, ".codex"));
            return Path.Combine(dir, McpSetup.ConfigFile(agent));
        }

        static object ClaudeConfig(string home) => McpSetup.ReadText(ConfigPath(McpAgent.Claude, home)) is string text ? Parse(text) : null;

        static object Parse(string json)
        {
            try { return Settings.Json().DeserializeObject(json); }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        static Tools.Result Run(McpAgent agent, string exe, string[] args, string home = null)
        {
            var clock = Stopwatch.StartNew();
            var r = Tools.Run(exe, args, TimeoutMs, psi => { if (home != null) psi.EnvironmentVariables[McpSetup.HomeVariable(agent)] = home; });
            if (r.Status != 0 && clock.ElapsedMilliseconds >= TimeoutMs) r.Stderr = $"{TimeoutMs / 1000}초 안에 끝나지 않아 멈춤";
            return r;
        }
    }
}
