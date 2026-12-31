using System;
using System.IO;
using System.Linq;

namespace SoriAmp.Core
{
    /// 자료 폴더의 자리. 0.5.6까지는 SoriAmp 폴더를 썼으므로 그 자료를 한 번 복사해 옴
    /// 새 폴더는 복사가 다 끝나 확인된 뒤에만 생기므로, 새 폴더에 자료가 있으면 복사를 마친 것임
    public static class DataFolder
    {
        const string Name = "mallang-soriamp", OldName = "SoriAmp", Copying = ".mallang-soriamp-copying";

        /// 지금 쓸 폴더. 아직 복사하지 않은 옛 자료가 있으면 옛 폴더
        public static string Current(string root) =>
            Path.Combine(root, IsEmpty(Path.Combine(root, Name)) && !IsEmpty(Path.Combine(root, OldName)) ? OldName : Name);

        /// 옛 자료를 새 폴더로 복사함. 옛 폴더는 그대로 두므로 실패해도 잃는 것이 없음
        /// 새 폴더에 이미 자료가 있거나 옛 자료가 없으면 아무것도 하지 않음. 앱이 하나만 켜진 것을 확인한 뒤에 부를 것
        public static void Migrate(string root)
        {
            string source = Path.Combine(root, OldName), target = Path.Combine(root, Name), staged = Path.Combine(root, Copying);
            if (Current(root) != source) return;
            if (Directory.Exists(staged)) Directory.Delete(staged, true);  // 지난번에 복사하다 멈춘 것
            try
            {
                Copy(source, staged);
                if (Directory.Exists(target)) Directory.Delete(target);  // 비어 있지 않으면 예외를 내고 지우지 않음
                Directory.Move(staged, target);
            }
            catch
            {
                try { Directory.Delete(staged, true); } catch { }
                throw;
            }
        }

        static bool IsEmpty(string folder) => !Directory.Exists(folder) || !Directory.EnumerateFileSystemEntries(folder).Any();

        static void Copy(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string file in Directory.GetFiles(from))
            {
                string copy = Path.Combine(to, Path.GetFileName(file));
                File.Copy(file, copy);
                if (!Same(file, copy)) throw new IOException(Path.GetFileName(file) + " 파일이 다르게 복사됨");
            }
            foreach (string dir in Directory.GetDirectories(from)) Copy(dir, Path.Combine(to, Path.GetFileName(dir)));
        }

        static bool Same(string a, string b) =>
            new FileInfo(a).Length == new FileInfo(b).Length && File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b));
    }
}
