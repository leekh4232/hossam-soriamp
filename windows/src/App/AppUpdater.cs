using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using SoriAmp.Core;
using SoriAmp.UI;

namespace SoriAmp
{
    /// GitHub 릴리스로 SoriAmp 자체를 업데이트함
    /// 릴리스에는 Hossam-SoriAmp-Windows-<버전>.zip 과 그 체크섬 파일 .zip.sha256 이 올라가 있어야 함(.github/workflows/release.yml)
    /// 새 버전이 있으면 먼저 묻고, 받은 파일은 체크섬이 맞을 때만 바꾼 뒤 다시 실행함
    static class AppUpdater
    {
        public const string Repo = "leekh4232/hossam-soriamp";
        public const string ExeName = "Hossam SoriAmp.exe";
        /// 0.4.1까지의 실행 파일 이름. 그 판의 업데이터가 압축 안에서 이 이름을 찾으므로 같은 파일을 이 이름으로도 넣음
        public const string LegacyExeName = "SoriAmp.exe";

        public static bool AutoCheck
        {
            get => Settings.GetBool("app.autoCheck", true);
            set => Settings.Set("app.autoCheck", value);
        }

        public static string CurrentVersion
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                return $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
            }
        }

        static string ExePath => Application.ExecutablePath;
        static string ExeDir => Path.GetDirectoryName(ExePath);

        sealed class Release
        {
            public string Version, Notes, Zip, Sum, ZipName;
        }

        /// 앱을 켤 때: 하루 한 번만 확인함. 새 버전이 없으면 아무것도 안 띄움
        public static void CheckOnLaunch()
        {
            if (!AutoCheck) return;
            if (Settings.GetDate("app.lastCheck") is DateTime last && (DateTime.UtcNow - last).TotalHours < 24) return;
            Check(false);
        }

        static bool checking, installing;
        /// 확인하는 사이에 사용자가 메뉴로 다시 확인하면 그 결과를 알려 줌
        static bool tellResult;

        /// userInitiated면 "최신임"이나 실패도 알려 줌
        public static void Check(bool userInitiated)
        {
            if (installing)
            {
                if (userInitiated) Menus.Alert("업데이트를 설치하는 중입니다", "끝나면 Hossam SoriAmp가 다시 실행됩니다");
                return;
            }
            tellResult |= userInitiated;
            if (checking) return;
            checking = true;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Release r = null;
                Exception error = null;
                try { r = LatestRelease(); } catch (Exception e) { error = e; }
                UIThread.Post(() =>
                {
                    userInitiated = tellResult;
                    checking = tellResult = false;
                    // 확인하지 못했으면 다음에 켤 때 다시 확인함
                    if (error == null) Settings.SetDate("app.lastCheck", DateTime.UtcNow);
                    if (error != null)
                    {
                        if (userInitiated) Menus.Alert("업데이트를 확인할 수 없음", error.Message);
                    }
                    else if (r != null && AppVersion.IsNewer(r.Version, CurrentVersion)) Offer(r);
                    else if (userInitiated) Menus.Alert("최신 버전입니다", "Hossam SoriAmp " + CurrentVersion);
                });
            });
        }

        static Release LatestRelease()
        {
            Dictionary<string, object> j;
            try
            {
                j = Net.Json($"https://api.github.com/repos/{Repo}/releases/latest");
            }
            catch (AppException e) when (e.Status == 404)
            {
                return null;  // 아직 올린 릴리스가 없음
            }
            if (!(j.TryGetValue("tag_name", out object tagObj) && tagObj is string tag)) return null;
            var assets = (j.TryGetValue("assets", out object a) ? a as System.Collections.IEnumerable : null)?
                .OfType<Dictionary<string, object>>().ToList() ?? new List<Dictionary<string, object>>();
            // 같은 릴리스에 Mac판(Hossam-SoriAmp-<버전>.zip)도 올라가므로 Windows 이름만 고름
            Dictionary<string, object> Find(string suffix) => assets.FirstOrDefault(x =>
                x.TryGetValue("name", out object n) && n is string s && s.Contains("Windows") && s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
            var zip = Find(".zip");
            var sum = Find(".zip.sha256");
            if (zip == null || sum == null) return null;
            return new Release
            {
                Version = tag,
                Notes = j.TryGetValue("body", out object b) ? b as string ?? "" : "",
                Zip = zip["browser_download_url"] as string,
                Sum = sum["browser_download_url"] as string,
                ZipName = zip["name"] as string,
            };
        }

        static void Offer(Release r)
        {
            string notes = r.Notes.Length > 600 ? r.Notes.Substring(0, 600) + "…" : r.Notes;
            string text = $"Hossam SoriAmp 새 버전 {r.Version.TrimStart('v', 'V')}\n지금 쓰는 버전: {CurrentVersion}\n\n{notes}";
            if (!Menus.Confirm("Hossam SoriAmp 업데이트", text, "업데이트 후 다시 실행함")) return;
            installing = true;
            PlayerController.Shared.ShowFlash("새 버전 내려받는 중…", 120);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Exception error = null;
                try { Install(r); } catch (Exception e) { error = e; }
                UIThread.Post(() =>
                {
                    if (error == null)
                    {
                        Relaunch();
                        return;
                    }
                    installing = false;
                    PlayerController.Shared.ShowFlash("업데이트 실패", 3);
                    Menus.Alert("업데이트하지 못함", error.Message);
                });
            });
        }

        /// 새 파일을 받아 지금 실행 파일 자리에 넣음. 쓰는 중인 파일은 이름을 .old로 바꿔 비켜 둠(다음 실행 때 지움)
        /// 도중에 실패하면 옮긴 파일을 모두 되돌려 지금 앱이 그대로 켜지게 함
        static void Install(Release r)
        {
            string sums = System.Text.Encoding.UTF8.GetString(Net.Download(r.Sum, 60));
            string expected = Checksum.Expected(sums, r.ZipName) ?? throw new AppException("체크섬을 찾을 수 없음");
            byte[] data = Net.Download(r.Zip);
            if (Net.Sha256(data) != expected) throw new AppException("체크섬이 맞지 않아 설치하지 않음");

            string work = Path.Combine(Path.GetTempPath(), "SoriAmp-update-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            var moves = new FileMoves();
            try
            {
                string zip = Path.Combine(work, "update.zip");
                File.WriteAllBytes(zip, data);
                string root = Path.Combine(work, "x");
                ZipFile.ExtractToDirectory(zip, root);
                // 압축 안에 폴더가 하나 더 있어도 실행 파일이 있는 곳을 뿌리로 봄
                string fresh = Directory.GetFiles(root, ExeName, SearchOption.AllDirectories).FirstOrDefault()
                               ?? throw new AppException($"받은 파일에 {ExeName}가 없음");
                string src = Path.GetDirectoryName(fresh);
                var name = AssemblyName.GetAssemblyName(fresh);
                if (name.Name != Assembly.GetExecutingAssembly().GetName().Name) throw new AppException("받은 파일이 SoriAmp가 아님");

                foreach (string file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
                {
                    string rel = file.Substring(src.Length).TrimStart('\\', '/');
                    string dest = Path.Combine(ExeDir, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    if (File.Exists(dest))
                    {
                        if (Same(file, dest)) continue;
                        moves.Move(dest, SetAside.NameFor(dest));
                    }
                    moves.Copy(file, dest);
                }
            }
            catch (Exception e)
            {
                moves.Undo();
                if (!(e is UnauthorizedAccessException)) throw;
                throw new AppException($"{ExeDir} 폴더에 쓸 수 없음. 쓰기 권한이 있는 폴더로 옮기거나 새 버전을 직접 받아 덮어쓰세요");
            }
            finally
            {
                try { Directory.Delete(work, true); } catch { }
            }
        }

        static bool Same(string a, string b)
        {
            var fa = new FileInfo(a);
            var fb = new FileInfo(b);
            if (fa.Length != fb.Length) return false;
            return Net.Sha256(File.ReadAllBytes(a)) == Net.Sha256(File.ReadAllBytes(b));
        }

        /// 지금 앱이 끝나기를 기다렸다가 뜨도록 새 앱을 띄우고 종료함. 옛 이름으로 켜져 있었어도 새 이름으로 띄움
        static void Relaunch()
        {
            Process.Start(new ProcessStartInfo(Path.Combine(ExeDir, ExeName), "--wait-pid=" + Process.GetCurrentProcess().Id) { UseShellExecute = false });
            Program.Quit();
        }

        /// 지난 업데이트에서 비켜 둔 .old 파일을 지움
        public static void CleanupOldFiles()
        {
            try
            {
                // 앱을 다른 파일이 있는 폴더에 두었을 수 있어 앱이 만든 것만 지움
                foreach (string dir in new[] { ExeDir, Path.Combine(ExeDir, "Fonts") }.Where(Directory.Exists))
                    foreach (string f in Directory.GetFiles(dir, "*.old").Where(SetAside.IsOurs))
                        try { File.Delete(f); } catch { }
            }
            catch { }
        }
    }
}
