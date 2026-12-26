using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SoriAmp.Core
{
    /// 여러 곡을 한 앨범 폴더로 묶음(mp3만)
    /// 새 앨범은 폴더를 새로 만들고, 기존 앨범은 그 폴더의 곡 사이에 끼워 넣음
    /// 변환·분할·태그는 임시 폴더에서 하고 Finish에서 번호를 매겨 완성된 파일만 옮김(동기화 폴더가 쓰는 중인 파일을 잡지 않게)
    public sealed class AlbumBuilder
    {
        public string Name;
        public string Folder;
        /// 새 곡을 이 곡(파일 이름) 바로 뒤에 넣음. null이면 맨 앞
        readonly string after;
        readonly bool atEnd = true;
        /// 받은 곡을 모아 두는 임시 폴더. 앨범에 넣고 나면 지움
        public readonly string Stage;
        readonly SortedDictionary<int, List<string>> parts = new SortedDictionary<int, List<string>>();
        readonly object sync = new object();

        public AlbumBuilder(string name, string outdir, string folder = null, int? insertAt = null)
        {
            if (folder != null)
            {
                Folder = folder;
                var info = Scan(folder);
                Name = string.IsNullOrEmpty(name) ? info.Name : name;
                if (insertAt is int p && p >= 0 && p < info.Tracks.Count)
                {
                    atEnd = false;
                    after = p > 0 ? info.Tracks[p - 1] : null;
                }
            }
            else
            {
                Name = name;
                string bas = Path.Combine(outdir, DownloadText.Sanitize(name));
                Folder = bas;
                for (int n = 2; Directory.Exists(Folder) || File.Exists(Folder); n++) Folder = $"{bas} ({n})";
                // 폴더는 Finish에서 만듦(모두 실패하면 빈 폴더를 남기지 않게)
            }
            Stage = Path.Combine(Path.GetTempPath(), "soriamp_album_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(Stage);
        }

        /// 기존 앨범 폴더의 곡(파일 이름순)과 앨범 이름(첫 곡의 앨범 태그, 없으면 폴더 이름)
        public static (string Name, List<string> Tracks) Scan(string folder)
        {
            var tracks = Directory.GetFiles(folder, "*.mp3").Select(Path.GetFileName).Where(f => !f.StartsWith("._"))
                .OrderBy(f => f, LogicalComparer.Instance).ToList();
            string name = "";
            foreach (var f in tracks)
            {
                try { name = ID3.Read(Path.Combine(folder, f)).Album?.Trim() ?? ""; } catch { }
                if (name.Length > 0) break;
            }
            return (name.Length > 0 ? name : Path.GetFileName(folder.TrimEnd('\\', '/')), tracks);
        }

        /// index번째 항목의 다음 곡 임시 경로
        public string NextPath(string title, int index)
        {
            lock (sync)
            {
                if (!parts.TryGetValue(index, out var list)) parts[index] = list = new List<string>();
                string path = Path.Combine(Stage, $"_new {index:000}.{list.Count + 1:000} - {DownloadText.Sanitize(title)}.mp3");
                list.Add(path);
                return path;
            }
        }

        /// 실패한 항목이 실패 전에 만든 곡을 지우고 앨범에서 뺌
        public void Discard(int index)
        {
            lock (sync)
            {
                if (!parts.TryGetValue(index, out var list)) return;
                foreach (var f in list) try { File.Delete(f); } catch { }
                parts.Remove(index);
            }
        }

        /// 기존 곡까지 번호를 다시 매기고 앨범·트랙 번호(n/전체)·앨범 가수를 씀. 넣지 못하면 기존 앨범은 그대로 두고 예외를 냄
        /// 항목 번호마다 새로 넣은 곡의 경로를 돌려줌
        public Dictionary<int, List<string>> Finish(Action<string> log)
        {
            var fresh = parts.Values.SelectMany(l => l).Where(File.Exists).ToList();
            if (fresh.Count == 0)
            {
                // 받은 곡이 없으면 기존 앨범을 건드리지 않음
                try { Directory.Delete(Stage, true); } catch { }
                return new Dictionary<int, List<string>>();
            }
            // 받는 동안 폴더가 바뀌었을 수 있어 다시 읽음
            bool created = !Directory.Exists(Folder);
            Directory.CreateDirectory(Folder);
            var names = Scan(Folder).Tracks;
            int k = atEnd ? names.Count : after == null ? 0 : names.IndexOf(after) is int at && at >= 0 ? at + 1 : names.Count;
            var old = names.Select(f => Path.Combine(Folder, f)).ToList();
            var files = old.Take(k).Concat(fresh).Concat(old.Skip(k)).ToList();
            var artists = new HashSet<string>(files.Select(f => { try { return ID3.Read(f).Artist?.Trim() ?? ""; } catch { return ""; } }).Where(a => a.Length > 0));
            string albumArtist = artists.Count == 1 ? artists.First() : "Various Artists";
            string album = DownloadText.CleanTitle(Name);
            Dictionary<string, string> Tags(int i) =>
                new Dictionary<string, string> { ["TALB"] = album, ["TPE2"] = albumArtist, ["TRCK"] = $"{i + 1}/{files.Count}" };
            List<string> Targets() => files.Select((f, i) =>
                Path.Combine(Folder, DownloadText.Renumber(Path.GetFileName(f), i + 1, files.Count))).ToList();

            var targets = Targets();
            void Place()
            {
                for (int i = 0; i < files.Count; i++)
                    if (fresh.Contains(files[i])) ID3.SetFrames(files[i], Tags(i));
                MoveAll(files, targets);
            }
            try { Place(); }
            catch (Exception e) when (k < old.Count && (e is IOException || e is UnauthorizedAccessException))
            {
                // 끼워 넣으려면 기존 곡의 이름을 바꿔야 하는데 재생 중이거나 읽기 전용임: 그대로 두고 맨 뒤에 넣음
                log("기존 곡의 이름을 바꾸지 못해 새 곡을 앨범 맨 뒤에 넣었습니다: " + e.Message);
                files = old.Concat(fresh).ToList();
                targets = old.Concat(Targets().Skip(old.Count)).ToList();
                Place();
            }
            catch when (created)
            {
                // 새 앨범에 하나도 넣지 못하면 빈 폴더를 남기지 않음
                try { Directory.Delete(Folder); } catch { }
                throw;
            }
            for (int i = 0; i < files.Count; i++)
            {
                if (fresh.Contains(files[i])) continue;
                try { ID3.SetFrames(targets[i], Tags(i)); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    log($"앨범·트랙 태그를 쓰지 못했습니다: {Path.GetFileName(targets[i])} | {e.Message}");
                }
            }
            try { Directory.Delete(Stage, true); } catch { }
            return parts.ToDictionary(p => p.Key, p => p.Value.Select(f => files.IndexOf(f)).Where(i => i >= 0).Select(i => targets[i]).ToList());
        }

        /// Finish가 실패한 뒤 받은 곡을 저장 폴더로 옮겨 남김. 항목 번호마다 옮긴 경로를 돌려줌
        public Dictionary<int, List<string>> KeepIn(string outdir)
        {
            var kept = new Dictionary<int, List<string>>();
            foreach (var p in parts)
                foreach (var f in p.Value.Where(File.Exists))
                {
                    // 임시 이름 "_new 000.001 - 제목.mp3"에서 제목만 남김
                    string name = Path.GetFileNameWithoutExtension(f);
                    string bas = Path.Combine(outdir, name.Substring(name.IndexOf(" - ", StringComparison.Ordinal) + 3)), to = bas + ".mp3";
                    for (int n = 2; File.Exists(to); n++) to = $"{bas} ({n}).mp3";
                    try { File.Move(f, to); } catch { continue; }
                    if (!kept.TryGetValue(p.Key, out var list)) kept[p.Key] = list = new List<string>();
                    list.Add(to);
                }
            if (!Directory.EnumerateFiles(Stage).Any()) try { Directory.Delete(Stage, true); } catch { }
            return kept;
        }

        /// 모두 옮기거나 하나도 옮기지 않음. 서로의 이름을 덮지 않게 임시 이름을 거침
        static void MoveAll(List<string> files, List<string> targets)
        {
            var moves = new FileMoves();
            string id = Guid.NewGuid().ToString("N");
            try
            {
                var waiting = new List<(string Temp, string Target)>();
                for (int i = 0; i < files.Count; i++)
                {
                    if (string.Equals(files[i], targets[i], StringComparison.OrdinalIgnoreCase)) continue;
                    string temp = Path.Combine(Path.GetDirectoryName(targets[i]), $".renumber_{id}_{i}.mp3");
                    moves.Move(files[i], temp);
                    waiting.Add((temp, targets[i]));
                }
                foreach (var (temp, target) in waiting) moves.Move(temp, target);
            }
            catch
            {
                moves.Undo();
                throw;
            }
        }
    }
}
