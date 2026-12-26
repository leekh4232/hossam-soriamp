using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

namespace SoriAmp.Core
{
    /// 잃으면 안 되는 상태 파일(설정, 마지막 재생목록). 쓸 때마다 앞의 것을 .bak으로 남기고, 읽지 못하면 .bak을 읽음
    public static class KeptFile
    {
        /// parse는 내용이 깨졌으면 null을 돌려주거나 예외를 냄. 둘 다 읽지 못하면 null
        public static T Read<T>(string path, Func<byte[], T> parse) where T : class
        {
            foreach (string file in new[] { path, path + ".bak" })
            {
                if (!File.Exists(file)) continue;
                for (int i = 0; i < 10; i++)
                {
                    try
                    {
                        if (parse(File.ReadAllBytes(file)) is T value) return value;
                        break;
                    }
                    catch (IOException) { Thread.Sleep(100); }  // 백신·동기화 프로그램이 잠깐 잡고 있을 수 있음
                    catch { break; }
                }
                // 곧 새 내용으로 덮이므로 손으로 되살릴 수 있게 따로 둠
                try { File.Copy(file, path + ".broken", true); } catch { }
            }
            return null;
        }

        public static void Write(string path, byte[] bytes)
        {
            string temp = path + ".tmp";
            File.WriteAllBytes(temp, bytes);
            if (File.Exists(path)) File.Replace(temp, path, path + ".bak", true);
            else File.Move(temp, path);
        }
    }

    /// 업데이트할 때 쓰는 중인 파일을 비켜 두는 이름
    public static class SetAside
    {
        /// 앞서 비켜 둔 파일을 AI 프로그램이 켠 mcp 프로세스가 아직 쓰고 있으면 지울 수 없어 이름을 늘 새로 지음
        public static string NameFor(string path) => $"{path}.{Guid.NewGuid():N}.old";

        /// 앱이 비켜 둔 파일인지. 0.5.3까지는 번호 없이 .old만 붙였으므로 원래 이름의 파일이 옆에 있을 때만 앱의 것으로 봄
        public static bool IsOurs(string path)
        {
            if (Regex.IsMatch(path, @"\.[0-9a-f]{32}\.old$")) return true;
            string original = Path.ChangeExtension(path, null), ext = Path.GetExtension(original).ToLowerInvariant();
            return path.EndsWith(".old") && (Path.GetFileName(original).EndsWith("SoriAmp.exe") || ext == ".ttf" || ext == ".otf") && File.Exists(original);
        }
    }

    /// 여러 파일을 옮기다 실패하면 처음 상태로 되돌림
    public sealed class FileMoves
    {
        readonly List<(string From, string To)> done = new List<(string, string)>();

        public void Move(string from, string to)
        {
            File.Move(from, to);
            done.Add((from, to));
        }

        public void Copy(string from, string to)
        {
            using (File.Open(to, FileMode.CreateNew)) { }  // 이미 있는 파일은 건드리지 않음
            done.Add((null, to));  // 복사하다 멈추면 반쪽 파일이 남으므로 먼저 적음
            File.Copy(from, to, true);
        }

        public void Undo()
        {
            for (int i = done.Count - 1; i >= 0; i--)
            {
                var (from, to) = done[i];
                try
                {
                    if (from == null) File.Delete(to);
                    else File.Move(to, from);
                }
                catch { }
            }
            done.Clear();
        }
    }
}
