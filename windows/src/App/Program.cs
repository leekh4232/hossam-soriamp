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
        static string dataFailure;

        public static Icon AppIcon { get; private set; }

        [STAThread]
        static void Main(string[] argv)
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) => ErrorLog.Write("꺼짐", e.ExceptionObject as Exception);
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
            // 실행 인자로 준 파일·주소: mallang-soriamp.exe <파일|폴더|유튜브 주소|라디오 주소>...
            var items = argv.Where(a => !a.StartsWith("--")).ToList();
            if (RelayToNewName(items)) return;

            // 뮤텍스를 얻은 프로세스만 앱을 켬. 이미 켜져 있으면 그 창에 넘기고 끝냄
            if (!BecomeOnlyInstance(items)) return;

            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => ErrorLog.Write("화면", e.Exception);
            try { AppIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            dataFailure = Settings.PrepareDirectory();
            AppUpdater.CleanupOldFiles();
            Tools.CleanupLeftovers();
            AppFonts.Register();
            OutputDevice.Recover();
            PlayerController.Shared.Restore();
            WindowManager.Shared.Setup();
            UIThread.Init();
            var main = WindowManager.Shared.Main;
            // Windows 종료는 사용자가 취소할 수 있음: 묻는 단계에서는 저장만 하고, 정해진 뒤(FormClosed) 정리함
            main.FormClosing += (s, e) => { if (e.CloseReason == CloseReason.WindowsShutDown) SaveState(); else Shutdown(); };
            main.FormClosed += (s, e) => Shutdown();
            main.Shown += (s, e) => Launched(items);
            SystemEvents.SessionEnding += (s, e) => SaveState();
            Application.Run(main);
            Shutdown();
            GC.KeepAlive(mutex);
        }

        /// 옛 이름(SoriAmp.exe, Hossam SoriAmp.exe)으로 켜졌으면 같은 폴더의 새 이름 실행 파일에 넘기고 끝냄
        /// 0.5.6까지의 업데이터, 옛 바로 가기, 옛 "연결 프로그램" 등록이 옛 이름을 켬
        static bool RelayToNewName(List<string> items)
        {
            string exe = Application.ExecutablePath;
            string target = Path.Combine(Path.GetDirectoryName(exe), AppUpdater.ExeName);
            if (!AppUpdater.LegacyExeNames.Contains(Path.GetFileName(exe), StringComparer.OrdinalIgnoreCase) || !File.Exists(target)) return false;
            Process.Start(new ProcessStartInfo(target, string.Join(" ", items.Select(FullPath).Select(Tools.Quote))) { UseShellExecute = false });
            return true;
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
            if (items.Count > 0) ipc.Open(items, StartStamp());
            WindowManager.Shared.BringAllToFront();
            if (dataFailure != null) PlayerController.Shared.ShowFlash("자료 폴더를 준비하지 못해 쓰던 폴더를 그대로 씀: " + dataFailure, 10);
            ThreadPool.QueueUserWorkItem(_ => Remote.McpRegistry.CarryOver());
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
            // 이미 받겠다고 답한 파일이 화면 스레드에 밀려 있을 수 있어 그 뒤에 닫음
            UIThread.Post(() => WindowManager.Shared.Main.Close());
        }

        static void SaveState()
        {
            PlayerController.Shared.Save();
            WindowManager.Shared.Save();
            Settings.Save();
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
            // 오래 걸릴 수 있어 설정을 다 저장한 뒤에 함
            Download.Downloads.Shared.StopForQuit();
            Tools.StopAll();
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
        [DllImport("user32.dll")]
        static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, ref COPYDATASTRUCT l, int flags, int timeoutMs, out IntPtr result);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);

        /// 켜지는 중이거나 끝나는 중인 앞선 앱을 기다리는 시간. 이 안에 넘기지도 뮤텍스를 얻지도 못하면 켜지 않고 끝냄
        const int WaitMs = 30000;

        /// true면 이 프로세스가 하나뿐인 앱임. false면 이미 켜진 앱에 넘겼거나, 그 앱이 멈춰 있어 포기함
        static bool BecomeOnlyInstance(List<string> items)
        {
            var clock = Stopwatch.StartNew();
            int left;
            while ((left = WaitMs - (int)clock.ElapsedMilliseconds) > 0)
            {
                try
                {
                    if (mutex == null) mutex = new Mutex(false, MutexName);
                    if (mutex.WaitOne(0)) return true;
                }
                catch (AbandonedMutexException) { return true; }  // 앞선 앱이 뮤텍스를 쥔 채 끝남: 얻은 것임
                catch (UnauthorizedAccessException) { }           // 관리자 권한으로 켠 앱이 쥐고 있음
                if (Forward(items, left)) return false;
                Thread.Sleep(100);
            }
            return false;
        }

        /// 프로세스가 시작된 때(밀리초). 탐색기가 한꺼번에 띄운 프로세스인지 가릴 때 차이만 씀
        static int StartStamp()
        {
            using (var p = Process.GetCurrentProcess())
                return unchecked((int)(p.StartTime.ToUniversalTime().Ticks / TimeSpan.TicksPerMillisecond));
        }

        static string FullPath(string item)
        {
            // 경로로 쓸 수 없는 글자가 든 인자 하나 때문에 나머지를 못 넘기면 안 됨
            try { return item.Contains("://") ? item : Path.GetFullPath(item); } catch { return item; }
        }

        /// 켜져 있는 앱이 받았다고 답하면 true. 창이 아직 없거나 앱이 끝나는 중이면 false
        static bool Forward(List<string> items, int timeoutMs)
        {
            IntPtr target = FindWindowEx(HWND_MESSAGE, IntPtr.Zero, null, IpcTitle);
            if (target == IntPtr.Zero) return false;
            GetWindowThreadProcessId(target, out int pid);
            AllowSetForegroundWindow(pid);
            // 상대 경로는 이 프로세스 기준으로 풀어서 넘김
            byte[] bytes = Encoding.Unicode.GetBytes(string.Join("\n", items.Select(FullPath)) + "\0");
            var h = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                var cds = new COPYDATASTRUCT { dwData = (IntPtr)StartStamp(), cbData = bytes.Length, lpData = h.AddrOfPinnedObject() };
                // 앱이 바쁘면 남은 시간만큼 기다림. 그 안에 답이 없으면 보낸 것은 버려짐
                return SendMessageTimeout(target, WM_COPYDATA, IntPtr.Zero, ref cds, 0, timeoutMs, out IntPtr accepted) != IntPtr.Zero
                       && accepted != IntPtr.Zero;
            }
            finally { h.Free(); }
        }

        /// 다른 SoriAmp 프로세스가 보내는 파일 목록을 받는 보이지 않는 창
        sealed class IpcWindow : NativeWindow
        {
            const int BatchMs = 1500;
            /// 0.3.0까지의 판은 시작한 때 대신 늘 1을 보냄
            const int OldSender = 1;
            DateTime lastOpen = DateTime.MinValue;
            int lastStart;

            public IpcWindow() => CreateHandle(new CreateParams { Caption = IpcTitle, Parent = HWND_MESSAGE });

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_COPYDATA)
                {
                    // 끝나는 중에 받으면 잃어버림: 거절하면 보낸 쪽이 기다렸다가 새로 켬
                    if (Quitting || shutDown) { m.Result = IntPtr.Zero; return; }
                    var cds = (COPYDATASTRUCT)Marshal.PtrToStructure(m.LParam, typeof(COPYDATASTRUCT));
                    string text = Marshal.PtrToStringUni(cds.lpData, cds.cbData / 2).TrimEnd('\0');
                    var items = text.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                    m.Result = (IntPtr)1;
                    int start = unchecked((int)cds.dwData.ToInt64());
                    UIThread.Post(() => Open(items, start));
                    return;
                }
                base.WndProc(ref m);
            }

            public void Open(List<string> items, int start)
            {
                WindowManager.Shared.BringAllToFront();
                if (items.Count == 0) return;
                // 탐색기에서 여러 파일을 한꺼번에 열면 파일마다 프로세스가 뜸: 잇달아 오면 앞의 것에 이어 붙임
                // PC가 바쁘면 늦게 닿는 것이 있어, 닿은 때가 벌어져도 시작한 때가 가까우면 한 묶음으로 봄
                bool sameBatch = lastOpen != DateTime.MinValue
                    && ((DateTime.UtcNow - lastOpen).TotalMilliseconds <= BatchMs
                        || start != OldSender && Math.Abs((long)unchecked(start - lastStart)) <= BatchMs);
                lastStart = start;
                PlayerController.Shared.Add(items, !sameBatch);
                lastOpen = DateTime.UtcNow;
            }
        }

        // MARK: 탐색기 "연결 프로그램" 등록 (현재 사용자만, 기본 앱은 바꾸지 않음)

        // 사용자가 기본 앱으로 골라 둔 것이 이 이름을 가리키므로 실행 파일 이름이 달라져도 그대로 둠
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
                    app.SetValue("FriendlyAppName", "말랑말랑 SoriAmp");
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
