using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SoriAmp.Audio
{
    /// 외부 도구(yt-dlp, deno, ffmpeg, ffprobe) 찾기와 실행
    /// 탐색기에서 켠 앱은 설치 직후 바뀐 PATH를 모르므로 레지스트리의 PATH와 winget·scoop·choco 경로도 살펴봄
    static class Tools
    {
        static readonly Dictionary<string, string> cache = new Dictionary<string, string>();
        static readonly object sync = new object();

        static IEnumerable<string> SearchDirs()
        {
            var dirs = new List<string> { ToolUpdater.BinDir, AppDomain.CurrentDomain.BaseDirectory };
            string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            foreach (var p in new[]
            {
                Environment.GetEnvironmentVariable("PATH"),
                Registry.GetValue(@"HKEY_CURRENT_USER\Environment", "Path", null) as string,
                Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Environment", "Path", null) as string,
            })
            {
                if (p == null) continue;
                dirs.AddRange(Environment.ExpandEnvironmentVariables(p).Split(';').Select(s => s.Trim().Trim('"')).Where(s => s.Length > 0));
            }
            dirs.Add(Path.Combine(local, @"Microsoft\WinGet\Links"));
            dirs.Add(Path.Combine(user, @"scoop\shims"));
            dirs.Add(@"C:\ProgramData\chocolatey\bin");
            dirs.Add(@"C:\ffmpeg\bin");
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"ffmpeg\bin"));
            return dirs.Distinct(StringComparer.OrdinalIgnoreCase);
        }

        public static string Find(string name)
        {
            lock (sync)
            {
                if (cache.TryGetValue(name, out string p) && File.Exists(p)) return p;
            }
            string exe = name + ".exe";
            var candidates = new List<string>();
            foreach (var d in SearchDirs())
            {
                try
                {
                    string f = Path.Combine(d, exe);
                    if (File.Exists(f)) candidates.Add(f);
                }
                catch { }
            }
            string managed = Path.Combine(ToolUpdater.BinDir, exe);
            string found;
            if (File.Exists(managed))
                found = managed;  // 앱이 직접 받아 최신으로 유지하는 것을 먼저 씀
            else
                found = name == "yt-dlp" ? NewestYtdlp(candidates) : candidates.FirstOrDefault();
            if (found != null)
                lock (sync) cache[name] = found;
            return found;
        }

        /// yt-dlp는 오래된 버전이면 유튜브를 열지 못하므로 여러 개가 깔려 있으면 가장 최신 것을 씀
        static string NewestYtdlp(List<string> paths)
        {
            if (paths.Count <= 1) return paths.FirstOrDefault();
            int[] Version(string p) => Encoding.UTF8.GetString(Run(p, new[] { "--version" }, 15000).Stdout).Trim()
                .Split('.').Select(s => int.TryParse(s, out int n) ? n : 0).ToArray();
            return paths.Select(p => (p, v: Version(p))).OrderByDescending(x => x.v, new VersionComparer()).First().p;
        }

        sealed class VersionComparer : IComparer<int[]>
        {
            public int Compare(int[] a, int[] b)
            {
                for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
                {
                    int x = i < a.Length ? a[i] : 0, y = i < b.Length ? b[i] : 0;
                    if (x != y) return x.CompareTo(y);
                }
                return 0;
            }
        }

        /// 도구를 새로 설치한 뒤 다시 찾게 함
        public static void ResetCache()
        {
            lock (sync) cache.Clear();
        }

        public struct Result
        {
            public int Status;
            public byte[] Stdout;
            public string Stderr;
        }

        /// Windows 명령줄 규칙에 맞게 인자 하나를 따옴표로 감쌈
        public static string Quote(string a)
        {
            if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"', '&', '|', '^', '<', '>' }) < 0) return a;
            var sb = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in a)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') { sb.Append('\\', slashes * 2 + 1); sb.Append('"'); }
                else { sb.Append('\\', slashes); sb.Append(c); }
                slashes = 0;
            }
            sb.Append('\\', slashes * 2);
            sb.Append('"');
            return sb.ToString();
        }

        public static ProcessStartInfo StartInfo(string path, IEnumerable<string> args)
        {
            var psi = new ProcessStartInfo(path, string.Join(" ", args.Select(Quote)))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                StandardErrorEncoding = Encoding.UTF8,
            };
            // 앱이 받은 deno를 yt-dlp가 찾을 수 있게 bin 폴더를 맨 앞에 둠
            psi.EnvironmentVariables["PATH"] = ToolUpdater.BinDir + ";" + (Environment.GetEnvironmentVariable("PATH") ?? "");
            // yt-dlp가 한글 제목을 깨뜨리지 않고 UTF-8로 내보내게 함
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            psi.EnvironmentVariables["PYTHONUTF8"] = "1";
            return psi;
        }

        // MARK: 실행 중인 프로그램

        static readonly HashSet<Process> running = new HashSet<Process>();
        static volatile bool quitting;

        /// 프로그램을 켜서 끝날 때까지 use를 돌림. temp가 있으면 그 폴더를 임시 폴더로 쓰게 함
        public static void Use(ProcessStartInfo psi, string temp, Action<Process> use)
        {
            // yt-dlp.exe는 임시 폴더에 자신을 풀고 돎. 중간에 끝내면 그것이 남으므로 따로 만든 폴더에 풀어 함께 지움
            string own = temp == null && Path.GetFileNameWithoutExtension(psi.FileName).StartsWith("yt-dlp", StringComparison.OrdinalIgnoreCase)
                ? NewWork(RunPrefix) : null;
            temp = temp ?? own;
            if (temp != null) psi.EnvironmentVariables["TEMP"] = psi.EnvironmentVariables["TMP"] = temp;
            using (var p = new Process { StartInfo = psi })
            {
                lock (running) running.Add(p);
                try
                {
                    if (quitting) throw new OperationCanceledException();
                    p.Start();
                    if (quitting) KillTree(p);  // 켜는 사이에 앱을 끈 경우
                    use(p);
                }
                finally
                {
                    if (own != null) DeleteDir(own);
                    lock (running)
                    {
                        running.Remove(p);
                        Monitor.PulseAll(running);
                    }
                }
            }
        }

        /// 앱을 끝낼 때: 실행 중인 프로그램을 끝내고 임시 폴더까지 치워지기를 잠깐 기다림
        public static void StopAll()
        {
            quitting = true;
            lock (running)
            {
                foreach (var p in running) Task.Run(() => KillTree(p));
                var clock = Stopwatch.StartNew();
                while (running.Count > 0 && clock.ElapsedMilliseconds < 5000) Monitor.Wait(running, 200);
            }
        }

        /// yt-dlp.exe는 한 파일짜리 실행기라 실제 일은 자식 프로세스가 함. 부모만 끝내면 자식이 계속 돌므로 트리째 끝냄
        public static void KillTree(Process p)
        {
            try
            {
                if (p.HasExited) return;
                using (var t = Process.Start(new ProcessStartInfo("taskkill", $"/PID {p.Id} /T /F") { UseShellExecute = false, CreateNoWindow = true }))
                    t.WaitForExit(5000);
            }
            catch { }
            try { if (!p.HasExited) p.Kill(); } catch { }
        }

        public const string RunPrefix = "soriamp_run_";

        /// 앞서 갑자기 꺼졌거나 다른 프로그램이 잡고 있어 지우지 못한 실행용 임시 폴더를 치움. 앱을 켤 때 한 번 부름
        public static void CleanupLeftovers()
        {
            var left = Directory.GetDirectories(Path.GetTempPath(), RunPrefix + "*");
            Task.Run(() => { foreach (var d in left) DeleteDir(d); });
        }

        public static string NewWork(string prefix)
        {
            string d = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(d);
            return d;
        }

        public static void DeleteDir(string d)
        {
            // 막 끝낸 프로그램이나 백신이 파일을 놓을 때까지 잠깐 못 지울 수 있음
            for (int i = 0; i < 50 && Directory.Exists(d); i++)
                try { Directory.Delete(d, true); } catch { Thread.Sleep(100); }
        }

        /// 끝날 때까지 기다림. 화면 스레드에서 부르지 말 것
        public static Result Run(string path, IEnumerable<string> args, int timeoutMs, Action<ProcessStartInfo> setup = null)
        {
            try
            {
                var result = new Result();
                var info = StartInfo(path, args);
                setup?.Invoke(info);
                Use(info, null, p =>
                {
                    p.StandardInput.Close();
                    var outMs = new MemoryStream();
                    var outTask = p.StandardOutput.BaseStream.CopyToAsync(outMs);
                    var errTask = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        KillTree(p);
                        p.WaitForExit(5000);
                    }
                    outTask.Wait(5000);
                    errTask.Wait(5000);
                    result = new Result { Status = p.HasExited ? p.ExitCode : -1, Stdout = outMs.ToArray(), Stderr = errTask.IsCompleted ? errTask.Result : "" };
                });
                return result;
            }
            catch (Exception e)
            {
                return new Result { Status = -1, Stdout = new byte[0], Stderr = e.Message };
            }
        }
    }
}
