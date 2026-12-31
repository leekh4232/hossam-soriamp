using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace SoriAmp
{
    /// 자료 폴더(%APPDATA%\mallang-soriamp)의 기록 파일에 때와 함께 덧붙임. 쓰지 못해도 앱은 그대로 돎
    static class LogFile
    {
        const int MaxBytes = 200000;
        static readonly object sync = new object();

        public static void Append(string name, string text)
        {
            try
            {
                string file = Path.Combine(Settings.Directory, name);
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " + text + "\r\n";
                lock (sync)
                {
                    // 끝없이 커지지 않게 새로 시작함
                    if (File.Exists(file) && new FileInfo(file).Length > MaxBytes) File.Delete(file);
                    File.AppendAllText(file, line, new UTF8Encoding(false));
                }
            }
            catch { }
        }
    }

    /// 처리하지 못한 예외를 error.log에 남김
    /// 예외 메시지에는 파일 경로·주소·토큰이 들 수 있어 종류와 오류 번호, 부른 자리만 적음
    static class ErrorLog
    {
        static string last;

        public static void Write(string where, Exception error)
        {
            var text = new StringBuilder($"{where} {AppUpdater.CurrentVersion} {Environment.OSVersion.Version}");
            for (var e = error; e != null; e = e.InnerException)
                text.Append($"\r\n{e.GetType().FullName} 0x{e.HResult:X8}\r\n{e.StackTrace}");
            string entry = text.ToString();
            // 화면을 그릴 때마다 나는 오류가 파일을 채우지 않게 잇달아 같은 것은 한 번만 적음
            if (entry == last) return;
            last = entry;
            LogFile.Append("error.log", entry);
        }
    }
}
