using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using SoriAmp.Core;

namespace SoriAmp
{
    /// 내장 테마와 사용자가 가져온 테마(.wsz에서 색만 뽑은 것) 관리
    static class ThemeStore
    {
        static string Dir
        {
            get
            {
                string d = Path.Combine(Settings.Directory, "Themes");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        public static List<Theme> Imported
        {
            get
            {
                var list = new List<Theme>();
                foreach (var f in Directory.EnumerateFiles(Dir, "*.json"))
                {
                    try
                    {
                        if (Core.Theme.FromJson(File.ReadAllText(f, Encoding.UTF8)) is Core.Theme t) list.Add(t);
                    }
                    catch { }
                }
                return list.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
        }

        public static List<Theme> All => Core.Theme.BuiltIns.Concat(Imported).ToList();

        public static Theme Theme(string name) => name == null ? null : All.FirstOrDefault(t => t.Name == name);

        /// 클래식 스킨 파일(.wsz, zip 형식)에서 재생목록 색(pledit.txt)과 시각화 색(viscolor.txt)을 읽어 새 테마로 저장
        public static Theme ImportSkin(string path, Theme baseTheme)
        {
            string pledit = null, vis = null;
            try
            {
                using (var z = ZipFile.OpenRead(path))
                {
                    string Find(string name)
                    {
                        var e = z.Entries.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                        if (e == null) return null;
                        using (var s = e.Open())
                        using (var ms = new MemoryStream())
                        {
                            s.CopyTo(ms);
                            return TextDecoding.DecodeFile(ms.ToArray());
                        }
                    }
                    pledit = Find("pledit.txt");
                    vis = Find("viscolor.txt");
                }
            }
            catch { throw new AppException("스킨 압축을 풀 수 없음"); }
            if (pledit == null && vis == null) throw new AppException("스킨에 색 정보(pledit.txt, viscolor.txt)가 없음");
            // 같은 이름의 테마를 덮어쓰거나 내장 테마에 가려지지 않게 함
            var theme = Core.Theme.Unique(WinampSkinColors.Theme(Path.GetFileNameWithoutExtension(path), baseTheme, pledit, vis), All);
            File.WriteAllText(Path.Combine(Dir, theme.Name + ".json"), theme.ToJson(), new UTF8Encoding(false));
            return theme;
        }
    }
}
