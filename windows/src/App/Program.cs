using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using SoriAmp.Audio;
using SoriAmp.UI;

namespace SoriAmp
{
    static class Program
    {
        const string MutexName = "Local\\SoriAmp.Instance";
        const string IpcTitle = "SoriAmp.IPC";
        static Mutex mutex;
        static IpcWindow ipc;
        static bool shutDown;

        public static Icon AppIcon { get; private set; }

        [STAThread]
        static void Main(string[] argv)
        {
            // AI 에이전트용 MCP 서버: 화면 없이 표준 입출력으로 돌고, 실행 중인 앱에 명령을 넘김
            if (argv.Length > 0 && argv[0] == "mcp")
            {
                Environment.Exit(Remote.McpServer.Run());
                return;
            }
            // 업데이트 뒤 다시 켤 때: 앞선 프로세스가 끝나기를 기다림
            foreach (var a in argv.Where(a => a.StartsWith("--wait-pid=")))
            {
                try { Process.GetProcessById(int.Parse(a.Substring(11))).WaitForExit(15000); } catch { }
            }
            // 실행 인자로 준 파일·주소: SoriAmp.exe <파일|폴더|유튜브 주소|라디오 주소>...
            var items = argv.Where(a => !a.StartsWith("--")).ToList();

            mutex = new Mutex(true, MutexName, out bool first);
            if (!first)
            {
                // 이미 켜져 있으면 그 창에 넘기고 끝냄
                if (Forward(items)) return;
                try { mutex.WaitOne(3000); } catch (AbandonedMutexException) { }
            }

            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => Debug.WriteLine(e.Exception);
            try { AppIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            AppUpdater.CleanupOldFiles();
            AppFonts.Register();
            PlayerController.Shared.Restore();
            WindowManager.Shared.Setup();
            UIThread.Init();
            var main = WindowManager.Shared.Main;
            main.FormClosing += (s, e) => Shutdown();
            main.Shown += (s, e) => Launched(items);
            SystemEvents.SessionEnding += (s, e) => Shutdown();
            Application.Run(main);
            Shutdown();
            GC.KeepAlive(mutex);
        }

        static void Launched(List<string> items)
        {
            var main = WindowManager.Shared.Main;
            NowPlaying.Shared.Setup(main.Handle);
            TrayIcon.Setup();
            WindowManager.Shared.ShowSecondary();
            ipc = new IpcWindow();
            Remote.ControlServer.Start();
            if (OpenWithEnabled) Register();
            if (items.Count > 0) PlayerController.Shared.Add(items, true);
            WindowManager.Shared.BringAllToFront();
            AppUpdater.CheckOnLaunch();
            // yt-dlp·deno를 하루 한 번 최신으로 맞춤
            ToolUpdater.CheckOnLaunch(report =>
            {
                if (report.Updated.Count > 0)
                    PlayerController.Shared.ShowFlash("업데이트함: " + string.Join(", ", report.Updated), 4);
            });
        }

        /// [종료]를 눌러 정말 끝내는 중. 아니면 메인 창을 닫아도 트레이에 남음
        public static bool Quitting { get; private set; }

        public static void Quit()
        {
            Quitting = true;
            WindowManager.Shared.Main.Close();
        }

        static void Shutdown()
        {
            if (shutDown) return;
            shutDown = true;
            TrayIcon.Remove();
            var c = PlayerController.Shared;
            try { c.Engine.Stop(); } catch { }
            c.Save();
            WindowManager.Shared.Save();
            try { c.Engine.Shutdown(); } catch { }
            // 바꿔 둔 출력 장치 샘플레이트와 기본 장치를 원래대로
            OutputDevice.RestoreOriginal();
            OutputDevice.ReleaseHog();
            Settings.Save();
            ipc?.DestroyHandle();
        }

        // MARK: 하나만 실행

        const int WM_COPYDATA = 0x004A;
        static readonly IntPtr HWND_MESSAGE = new IntPtr(-3);

        [StructLayout(LayoutKind.Sequential)]
        struct COPYDATASTRUCT
        {
            public IntPtr dwData;
            public int cbData;
            public IntPtr lpData;
        }

        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref COPYDATASTRUCT l);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);

        static bool Forward(List<string> items)
        {
            IntPtr target = IntPtr.Zero;
            for (int i = 0; i < 30 && target == IntPtr.Zero; i++)
            {
                target = FindWindowEx(HWND_MESSAGE, IntPtr.Zero, null, IpcTitle);
                if (target == IntPtr.Zero) Thread.Sleep(100);
            }
            if (target == IntPtr.Zero) return false;
            GetWindowThreadProcessId(target, out int pid);
            AllowSetForegroundWindow(pid);
            // 상대 경로는 이 프로세스 기준으로 풀어서 넘김
            var full = items.Select(a => a.Contains("://") ? a : Path.GetFullPath(a));
            byte[] bytes = Encoding.Unicode.GetBytes(string.Join("\n", full) + "\0");
            var h = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                var cds = new COPYDATASTRUCT { dwData = (IntPtr)1, cbData = bytes.Length, lpData = h.AddrOfPinnedObject() };
                SendMessage(target, WM_COPYDATA, IntPtr.Zero, ref cds);
            }
            finally { h.Free(); }
            return true;
        }

        /// 다른 SoriAmp 프로세스가 보내는 파일 목록을 받는 보이지 않는 창
        sealed class IpcWindow : NativeWindow
        {
            DateTime lastOpen = DateTime.MinValue;

            public IpcWindow() => CreateHandle(new CreateParams { Caption = IpcTitle, Parent = HWND_MESSAGE });

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_COPYDATA)
                {
                    var cds = (COPYDATASTRUCT)Marshal.PtrToStructure(m.LParam, typeof(COPYDATASTRUCT));
                    string text = Marshal.PtrToStringUni(cds.lpData, cds.cbData / 2).TrimEnd('\0');
                    var items = text.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                    m.Result = (IntPtr)1;
                    UIThread.Post(() => Open(items));
                    return;
                }
                base.WndProc(ref m);
            }

            void Open(List<string> items)
            {
                WindowManager.Shared.BringAllToFront();
                if (items.Count == 0) return;
                // 탐색기에서 여러 파일을 한꺼번에 열면 파일마다 프로세스가 뜸: 잇달아 오면 앞의 것에 이어 붙임
                bool replace = (DateTime.UtcNow - lastOpen).TotalSeconds > 1.5;
                lastOpen = DateTime.UtcNow;
                PlayerController.Shared.Add(items, replace);
            }
        }

        // MARK: 탐색기 "연결 프로그램" 등록 (현재 사용자만, 기본 앱은 바꾸지 않음)

        const string AppKey = @"Software\Classes\Applications\SoriAmp.exe";

        static bool OpenWithEnabled => Settings.GetBool("openWith", true);

        static string Command => $"\"{Application.ExecutablePath}\" \"%1\"";

        static readonly string[] OpenWithExtensions = MetadataLoader.AudioExtensions.Concat(Core.PlaylistFile.Extensions).ToArray();

        public static bool IsRegistered
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(AppKey + @"\shell\open\command"))
                    return k?.GetValue(null) as string == Command;
            }
        }

        public static void Register()
        {
            try
            {
                using (var app = Registry.CurrentUser.CreateSubKey(AppKey))
                {
                    app.SetValue("FriendlyAppName", "SoriAmp");
                    using (var cmd = app.CreateSubKey(@"shell\open\command")) cmd.SetValue(null, Command);
                    using (var icon = app.CreateSubKey("DefaultIcon")) icon.SetValue(null, $"\"{Application.ExecutablePath}\",0");
                    using (var types = app.CreateSubKey("SupportedTypes"))
                        foreach (var e in OpenWithExtensions) types.SetValue("." + e, "");
                }
                foreach (var e in OpenWithExtensions)
                    using (var k = Registry.CurrentUser.CreateSubKey($@"Software\Classes\.{e}\OpenWithList\SoriAmp.exe")) { }
                Settings.Set("openWith", true);
            }
            catch { }
        }

        public static void Unregister()
        {
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(AppKey, false);
                foreach (var e in OpenWithExtensions)
                    Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\.{e}\OpenWithList\SoriAmp.exe", false);
            }
            catch { }
            Settings.Set("openWith", false);
        }
    }
}
