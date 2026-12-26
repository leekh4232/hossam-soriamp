using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using SoriAmp.Core;

namespace SoriAmp.Audio
{
    /// yt-dlp와 deno를 %APPDATA%\SoriAmp\bin에 직접 받아 최신으로 유지함
    /// 유튜브는 자주 바뀌어서 yt-dlp가 오래되면 재생이 막힘. deno는 yt-dlp가 유튜브를 해석할 때 쓰는 JS 런타임
    /// 받은 파일은 릴리스에 함께 올라오는 SHA-256 체크섬과 맞을 때만 설치함
    static class ToolUpdater
    {
        public static string BinDir => Path.Combine(Settings.Directory, "bin");

        static readonly object sync = new object();
        /// 확인하는 동안 결과를 기다리는 곳들. 확인 중이 아니면 null
        static List<Action<Report>> waiting;
        static DateTime lastTry;
        static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);

        public static bool AutoUpdate
        {
            get => Settings.GetBool("tools.autoUpdate", true);
            set => Settings.Set("tools.autoUpdate", value);
        }

        public enum Tool { YtDlp, Deno }
        public static readonly Tool[] All = { Tool.YtDlp, Tool.Deno };

        public static string Name(Tool t) => t == Tool.YtDlp ? "yt-dlp" : "deno";
        public static string Executable(Tool t) => Path.Combine(BinDir, Name(t) + ".exe");
        static string Repo(Tool t) => t == Tool.YtDlp ? "yt-dlp/yt-dlp" : "denoland/deno";

        public static string InstalledVersion(Tool t) => Settings.GetString("tools." + Name(t) + ".version");
        public static DateTime? LastCheck => Settings.GetDate("tools.lastCheck");

        public sealed class Report
        {
            public List<string> Updated = new List<string>();
            public List<string> Failures = new List<string>();
        }

        /// 앱을 켤 때: 자동 업데이트가 켜져 있고 마지막 확인 뒤 하루가 지났으면 뒤에서 확인함
        public static void CheckOnLaunch(Action<Report> done)
        {
            if (!AutoUpdate) return;
            bool missing = All.Any(t => !File.Exists(Executable(t)));
            if (!missing && LastCheck is DateTime last && DateTime.UtcNow - last < CheckInterval) return;
            Check(done);
        }

        /// 유튜브 재생이 실패했을 때: 10분에 한 번까지만 확인함. 새 버전을 설치했으면 true
        public static void CheckAfterFailure(Action<bool> done)
        {
            if (!AutoUpdate) { done(false); return; }
            bool recent;
            lock (sync) recent = waiting == null && DateTime.UtcNow - lastTry < TimeSpan.FromMinutes(10);
            if (recent) { done(false); return; }
            Check(r => done(r.Updated.Count > 0));
        }

        /// 최신 버전을 확인하고 필요하면 설치함. 끝나면 화면 스레드에서 done을 부름
        public static void Check(Action<Report> done)
        {
            lock (sync)
            {
                if (waiting != null) { waiting.Add(done); return; }  // 이미 확인 중이면 그 결과를 함께 받음
                waiting = new List<Action<Report>> { done };
                lastTry = DateTime.UtcNow;
            }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var report = new Report();
                foreach (var tool in All)
                {
                    try
                    {
                        string v = Update(tool);
                        if (v != null) report.Updated.Add(Name(tool) + " " + v);
                    }
                    catch (Exception e)
                    {
                        report.Failures.Add(Name(tool) + ": " + e.Message);
                    }
                }
                if (report.Failures.Count == 0) Settings.SetDate("tools.lastCheck", DateTime.UtcNow);
                if (report.Updated.Count > 0) Tools.ResetCache();
                List<Action<Report>> all;
                lock (sync)
                {
                    all = waiting;
                    waiting = null;
                }
                UIThread.Post(() => all.ForEach(d => d(report)));
            });
        }

        /// 새 버전을 설치했으면 그 버전, 이미 최신이면 null
        static string Update(Tool tool)
        {
            var release = Net.Json("https://api.github.com/repos/" + Repo(tool) + "/releases/latest");
            if (!(release.TryGetValue("tag_name", out object tagObj) && tagObj is string tag) ||
                !(release.TryGetValue("assets", out object assetsObj) && assetsObj is System.Collections.IEnumerable assetList))
                throw new AppException("릴리스 정보를 읽을 수 없음");
            var assets = assetList.OfType<Dictionary<string, object>>().ToList();
            if (tag == InstalledVersion(tool) && File.Exists(Executable(tool))) return null;

            string Asset(string n)
            {
                var a = assets.FirstOrDefault(x => x.TryGetValue("name", out object v) && (v as string) == n);
                if (a == null || !(a.TryGetValue("browser_download_url", out object u) && u is string s)) throw new AppException(n + " 파일이 릴리스에 없음");
                return s;
            }
            bool Has(string n) => assets.Any(x => x.TryGetValue("name", out object v) && (v as string) == n);

            string name, sumsName;
            if (tool == Tool.YtDlp)
            {
                // 파이썬 없이 혼자 도는 Windows용 실행 파일
                name = RuntimeInformation.OSArchitecture == Architecture.Arm64 && Has("yt-dlp_arm64.exe") ? "yt-dlp_arm64.exe" : "yt-dlp.exe";
                sumsName = "SHA2-256SUMS";
            }
            else
            {
                name = RuntimeInformation.OSArchitecture == Architecture.Arm64 && Has("deno-aarch64-pc-windows-msvc.zip")
                    ? "deno-aarch64-pc-windows-msvc.zip" : "deno-x86_64-pc-windows-msvc.zip";
                sumsName = name + ".sha256sum";
            }
            string sums = Encoding.UTF8.GetString(Net.Download(Asset(sumsName)));
            string expected = Checksum.Expected(sums, name) ?? throw new AppException("체크섬을 찾을 수 없음");
            byte[] data = Net.Download(Asset(name));
            if (Net.Sha256(data) != expected) throw new AppException("체크섬이 맞지 않아 설치하지 않음");

            Directory.CreateDirectory(BinDir);
            string work = Path.Combine(Path.GetTempPath(), "SoriAmp-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                string fresh = Path.Combine(work, Name(tool) + ".exe");
                if (name.EndsWith(".zip"))
                {
                    string zip = Path.Combine(work, name);
                    File.WriteAllBytes(zip, data);
                    using (var z = ZipFile.OpenRead(zip))
                    {
                        var entry = z.Entries.FirstOrDefault(e => e.Name.Equals(Name(tool) + ".exe", StringComparison.OrdinalIgnoreCase))
                                    ?? throw new AppException("압축을 풀 수 없음");
                        entry.ExtractToFile(fresh, true);
                    }
                }
                else
                {
                    File.WriteAllBytes(fresh, data);
                }
                // 받은 파일이 실제로 도는지 확인한 뒤에 교체함
                if (Tools.Run(fresh, new[] { "--version" }, 60000).Status != 0) throw new AppException("받은 파일이 실행되지 않음");
                string target = Executable(tool), ready = target + ".new", old = target + ".old";
                File.Copy(fresh, ready, true);  // 임시 폴더가 다른 드라이브여도 바꾸는 일은 이름 바꾸기로 끝나게
                try { File.Delete(old); } catch { }
                var moves = new FileMoves();
                try
                {
                    // 실행 중인 파일은 지울 수 없지만 이름은 바꿀 수 있어서 옮겨 두고 바꿈
                    if (File.Exists(target)) moves.Move(target, old);
                    moves.Move(ready, target);
                }
                catch
                {
                    moves.Undo();
                    throw;
                }
                try { File.Delete(old); } catch { }
                Settings.Set("tools." + Name(tool) + ".version", tag);
                return tag;
            }
            finally
            {
                try { Directory.Delete(work, true); } catch { }
            }
        }
    }
}
