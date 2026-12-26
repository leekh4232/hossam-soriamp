using System;
using System.Collections.Generic;
using System.Linq;

namespace SoriAmp.Core
{
    public enum TrackSource
    {
        File,
        YouTube,
        Radio,
    }

    // 재생목록 한 줄. Mac 판의 구조체처럼 쓰려고 고칠 때는 Clone()한 뒤 Playlist.Update로 바꿔 넣음
    public sealed class Track
    {
        public Guid Id { get; }
        // 로컬 파일은 Windows 전체 경로, 인터넷 주소는 http(s):// 로 시작하는 문자열
        public string Location;
        public string Title;
        public string Artist;
        public string Album;
        public double? Duration;
        // 폴더로 넣은 곡이 든 폴더 경로. 재생목록에서 앨범으로 묶음
        public string Group;
        // 영상의 한 챕터만 곡으로 쓸 때의 시작·끝 시각(초). 영상 전체면 0과 null. Duration은 이 구간의 길이임
        public double Start;
        public double? End;

        public Track(string location, string title = null, string artist = null, string album = null, double? duration = null,
            string group = null, double start = 0, double? end = null)
        {
            Id = Guid.NewGuid();
            Location = location;
            Title = title;
            Artist = artist;
            Album = album;
            Duration = duration;
            Group = group;
            Start = start;
            End = end;
        }

        Track(Track o)
        {
            Id = o.Id;
            Location = o.Location;
            Title = o.Title;
            Artist = o.Artist;
            Album = o.Album;
            Duration = o.Duration;
            Group = o.Group;
            Start = o.Start;
            End = o.End;
        }

        // 같은 Id를 가진 복사본
        public Track Clone() => new Track(this);

        public bool IsFile =>
            !(Location.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || Location.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

        public bool IsChapter => Start > 0 || End != null;

        // next가 같은 영상에서 바로 이어지는 챕터인지
        public bool ContinuesInto(Track next) => End is double end && Location == next.Location && Math.Abs(next.Start - end) < 0.01;

        // 앨범 줄에 보일 이름(폴더 이름)
        public string GroupName => Group == null ? null : Util.LastPathComponent(Group);

        public TrackSource Source
        {
            get
            {
                if (IsFile) return TrackSource.File;
                return YouTube.IsYouTubeURL(Location) ? TrackSource.YouTube : TrackSource.Radio;
            }
        }

        public string FileName
        {
            get
            {
                if (!IsFile) return Location;
                var name = Util.LastPathComponent(Location);
                int dot = Util.ExtensionDot(name);
                return dot < 0 ? name : name.Substring(0, dot);
            }
        }

        // 확장자(점 없이 소문자). 인터넷 주소는 ""
        public string Extension
        {
            get
            {
                if (!IsFile) return "";
                var name = Util.LastPathComponent(Location);
                int dot = Util.ExtensionDot(name);
                return dot < 0 ? "" : name.Substring(dot + 1).ToLowerInvariant();
            }
        }

        public string DisplayTitle
        {
            get
            {
                if (!string.IsNullOrEmpty(Title))
                {
                    // 재생목록 파일에는 "가수 - 제목"이 한 줄로 저장되므로, 제목이 이미 가수로 시작하면 또 붙이지 않음
                    if (!string.IsNullOrEmpty(Artist) && !Title.StartsWith(Artist + " - ", StringComparison.Ordinal)) return Artist + " - " + Title;
                    return Title;
                }
                return FileName;
            }
        }

        // 정렬용 경로. 인터넷 주소는 주소의 경로 부분
        internal string UrlPath
        {
            get
            {
                if (IsFile) return Location;
                return Uri.TryCreate(Location, UriKind.Absolute, out var u) ? Uri.UnescapeDataString(u.AbsolutePath) : Location;
            }
        }

        internal string LastComponent => Util.LastPathComponent(UrlPath);
    }

    // 재생목록. 현재 곡과 선택은 위치가 아니라 id로 기억해서 정렬·삭제 뒤에도 유지됨
    public sealed class Playlist
    {
        static readonly Random Rng = new Random();

        List<Track> tracks;
        public IReadOnlyList<Track> Tracks => tracks;
        public HashSet<Guid> Selection = new HashSet<Guid>();
        Guid? currentID;
        public Guid? CurrentID
        {
            get => currentID;
            set
            {
                currentID = value;
                if (value != null) removedSpot = null;
            }
        }

        // 재생하던 곡을 지웠을 때 그 앞뒤에 남은 곡. 다음·이전으로 넘어갈 자리를 잃지 않게 함
        (Guid? Previous, Guid? Next)? removedSpot;
        List<Guid> shuffleOrder = new List<Guid>();
        List<Guid> shuffleSignature = new List<Guid>();
        // 셔플을 한 바퀴 돈 뒤에 쓸 순서. 다음 곡을 미리 볼 때 정해 두고 실제로 넘어갈 때 그대로 씀
        List<Guid> followingOrder = new List<Guid>();

        public Playlist(IEnumerable<Track> tracks = null)
        {
            this.tracks = tracks?.ToList() ?? new List<Track>();
        }

        public int Count => tracks.Count;
        public bool IsEmpty => tracks.Count == 0;

        public int? CurrentIndex
        {
            get => CurrentID is Guid id ? IndexOf(id) : null;
            set => CurrentID = value is int i && i >= 0 && i < tracks.Count ? tracks[i].Id : (Guid?)null;
        }

        public Track CurrentTrack => CurrentIndex is int i ? tracks[i] : null;

        public int? IndexOf(Guid id)
        {
            int i = tracks.FindIndex(t => t.Id == id);
            return i < 0 ? (int?)null : i;
        }

        public bool IsSelected(int i) => i >= 0 && i < tracks.Count && Selection.Contains(tracks[i].Id);

        public List<int> SelectedIndices => Enumerable.Range(0, tracks.Count).Where(i => Selection.Contains(tracks[i].Id)).ToList();

        // 추가·삭제

        public void Append(IEnumerable<Track> items) => tracks.AddRange(items);

        public void Insert(IEnumerable<Track> items, int at) => tracks.InsertRange(Math.Max(0, Math.Min(at, tracks.Count)), items);

        public void ReplaceAll(IEnumerable<Track> items)
        {
            tracks = items.ToList();
            Selection = new HashSet<Guid>();
            CurrentID = null;
            removedSpot = null;
        }

        public void Update(Track track)
        {
            if (IndexOf(track.Id) is int i) tracks[i] = track;
        }

        public void RemoveSelected()
        {
            Keep(t => !Selection.Contains(t.Id));
            Selection = new HashSet<Guid>();
        }

        // 선택한 곡만 남김
        public void Crop() => Keep(t => Selection.Contains(t.Id));

        public void RemoveAll() => ReplaceAll(new Track[0]);

        // 파일이 사라진 항목을 지우고 지운 개수를 돌려줌
        public int RemoveDead(Func<Track, bool> exists)
        {
            int before = tracks.Count;
            Keep(exists);
            Selection.IntersectWith(tracks.Select(t => t.Id));
            return before - tracks.Count;
        }

        void Keep(Func<Track, bool> stays)
        {
            var old = tracks;
            int? spot = CurrentIndex;
            tracks = old.Where(stays).ToList();
            var left = new HashSet<Guid>(tracks.Select(t => t.Id));
            // i번째부터 step 쪽으로 가며 처음 만나는 남은 곡
            Guid? Near(int i, int step)
            {
                for (; i >= 0 && i < old.Count; i += step) if (left.Contains(old[i].Id)) return old[i].Id;
                return null;
            }
            if (spot is int s)
            {
                if (left.Contains(old[s].Id)) return;
                CurrentID = null;
                removedSpot = (Near(s, -1), Near(s, 1));
            }
            else if (removedSpot != null)
            {
                // 지운 자리 옆의 곡까지 지웠으면 그 너머의 곡으로 옮김
                var (previous, next) = removedSpot.Value;
                removedSpot = (Near(old.FindIndex(t => t.Id == previous), -1), Near(old.FindIndex(t => t.Id == next), 1));
            }
        }

        // 재생하던 곡을 지웠으면 이어서 재생할 곡
        public int? ResumeIndex => (removedSpot?.Next ?? removedSpot?.Previous) is Guid id ? IndexOf(id) : null;

        // 선택

        public void SelectAll() => Selection = new HashSet<Guid>(tracks.Select(t => t.Id));
        public void SelectNone() => Selection = new HashSet<Guid>();
        public void InvertSelection()
        {
            var old = Selection;
            Selection = new HashSet<Guid>(tracks.Select(t => t.Id).Where(id => !old.Contains(id)));
        }

        // 정렬·순서

        // OrderBy는 안정 정렬이라 같은 이름끼리는 원래 순서를 지킴
        void SortBy(Func<Track, string> key) => tracks = tracks.OrderBy(key, LogicalComparer.Instance).ToList();

        public void SortByTitle() => SortBy(t => t.DisplayTitle);
        public void SortByFileName() => SortBy(t => t.LastComponent);
        public void SortByPath() => SortBy(t => t.UrlPath);

        public void Reverse() => tracks.Reverse();

        public void Randomize() => Shuffle(tracks);

        static void Shuffle<T>(List<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = Rng.Next(i + 1);
                var tmp = list[i];
                list[i] = list[j];
                list[j] = tmp;
            }
        }

        // 선택한 곡들을 offset 칸만큼 옮김. 목록 끝을 넘지 않게 offset을 줄이고 실제로 옮긴 칸 수를 돌려줌
        public int MoveSelected(int offset)
        {
            var sel = SelectedIndices;
            if (sel.Count == 0 || offset == 0) return 0;
            int first = sel[0], last = sel[sel.Count - 1];
            int clamped = Math.Max(-first, Math.Min(offset, tracks.Count - 1 - last));
            if (clamped == 0) return 0;
            var result = new Track[tracks.Count];
            foreach (var i in sel) result[i + clamped] = tracks[i];
            using (var rest = tracks.Where(t => !Selection.Contains(t.Id)).GetEnumerator())
            {
                for (int i = 0; i < result.Length; i++)
                {
                    if (result[i] == null && rest.MoveNext()) result[i] = rest.Current;
                }
            }
            tracks = result.Where(t => t != null).ToList();
            return clamped;
        }

        // 재생 시간

        public double TotalDuration => tracks.Sum(t => t.Duration ?? 0);

        public double SelectedDuration => tracks.Sum(t => Selection.Contains(t.Id) ? t.Duration ?? 0 : 0);

        // 앨범

        // 같은 앨범(Group)이 붙어 있는 구간 [Start, End). 앨범 없이 넣은 곡들이 붙어 있으면 그것도 한 구간으로 봄
        public List<(int Start, int End)> Albums
        {
            get
            {
                var result = new List<(int Start, int End)>();
                int start = 0;
                for (int i = 1; i < tracks.Count; i++)
                {
                    if (tracks[i].Group == tracks[i - 1].Group) continue;
                    result.Add((start, i));
                    start = i;
                }
                if (tracks.Count > 0) result.Add((start, tracks.Count));
                return result;
            }
        }

        public int? AlbumIndex(int i)
        {
            int n = Albums.FindIndex(r => r.Start <= i && i < r.End);
            return n < 0 ? (int?)null : n;
        }

        // 다음 앨범의 첫 곡. 셔플이면 그 앨범 안에서 섞인 순서의 첫 곡
        public int? NextAlbumIndex(bool shuffle, bool repeat)
        {
            var list = Albums;
            if (list.Count == 0) return null;
            int cur = (CurrentIndex is int ci ? AlbumIndex(ci) : null) ?? -1;
            int n = cur + 1;
            if (n >= list.Count)
            {
                if (!(repeat || cur == -1)) return null;
                n = 0;
            }
            return FirstOfAlbum(list[n], shuffle);
        }

        // 이전 앨범의 첫 곡
        public int? PreviousAlbumIndex(bool shuffle, bool repeat)
        {
            var list = Albums;
            if (list.Count == 0) return null;
            int cur = (CurrentIndex is int ci ? AlbumIndex(ci) : null) ?? 0;
            int n = cur - 1;
            if (n < 0)
            {
                if (!repeat) return null;
                n = list.Count - 1;
            }
            return FirstOfAlbum(list[n], shuffle);
        }

        // 앨범을 처음부터 들을 때의 첫 곡
        public int FirstOfAlbum((int Start, int End) r, bool shuffle)
        {
            if (!shuffle) return r.Start;
            EnsureShuffleOrder();
            var ids = new HashSet<Guid>(tracks.Skip(r.Start).Take(r.End - r.Start).Select(t => t.Id));
            foreach (var id in shuffleOrder)
            {
                if (ids.Contains(id)) return IndexOf(id) ?? r.Start;
            }
            return r.Start;
        }

        // 다음·이전 곡

        // 다음 곡으로 넘어갈 때 부름. 셔플의 마지막 곡이었으면 새로 섞은 순서로 바꿈
        public int? NextIndex(bool shuffle, bool repeat)
        {
            int? next = PeekNextIndex(shuffle, repeat);
            if (shuffle && next != null && CurrentID is Guid id && shuffleOrder[shuffleOrder.Count - 1] == id)
            {
                shuffleOrder = followingOrder;
                followingOrder = new List<Guid>();
            }
            return next;
        }

        // 다음 곡을 미리 봄. 여러 번 불러도 같은 곡이고, 이어서 NextIndex를 부르면 그 곡이 나옴
        public int? PeekNextIndex(bool shuffle, bool repeat)
        {
            if (tracks.Count == 0) return null;
            if (removedSpot != null)
            {
                if (!(removedSpot.Value.Next is Guid after && IndexOf(after) is int n)) return repeat ? 0 : (int?)null;
                return shuffle ? FirstOfAlbum(Albums[AlbumIndex(n).Value], true) : n;
            }
            if (shuffle)
            {
                EnsureShuffleOrder();
                int pos = CurrentID is Guid id ? shuffleOrder.IndexOf(id) : -1;
                if (pos + 1 < shuffleOrder.Count) return IndexOf(shuffleOrder[pos + 1]);
                if (!repeat) return null;
                if (followingOrder.Count == 0) PrepareFollowingOrder();
                return IndexOf(followingOrder[0]);
            }
            if (!(CurrentIndex is int i)) return 0;
            if (i + 1 < tracks.Count) return i + 1;
            return repeat ? 0 : (int?)null;
        }

        public int? PreviousIndex(bool shuffle, bool repeat)
        {
            if (tracks.Count == 0) return null;
            if (shuffle)
            {
                EnsureShuffleOrder();
                int pos = 0;
                if (CurrentID is Guid id)
                {
                    int p = shuffleOrder.IndexOf(id);
                    if (p >= 0) pos = p;
                }
                if (pos - 1 >= 0) return IndexOf(shuffleOrder[pos - 1]);
                return repeat ? IndexOf(shuffleOrder[shuffleOrder.Count - 1]) : null;
            }
            if (removedSpot != null)
                return removedSpot.Value.Previous is Guid before && IndexOf(before) is int n ? n : repeat ? tracks.Count - 1 : (int?)null;
            if (!(CurrentIndex is int i)) return 0;
            if (i - 1 >= 0) return i - 1;
            return repeat ? tracks.Count - 1 : (int?)null;
        }

        // 셔플을 새로 켤 때 부름. 현재 곡을 그 앨범의 맨 앞에 두고 나머지를 섞음
        public void ResetShuffle()
        {
            shuffleOrder = new List<Guid>();
            EnsureShuffleOrder();
        }

        // 셔플 순서: 앨범은 목록 순서대로 두고 앨범 안의 곡만 섞음
        // 그래서 한 앨범을 다 듣고 나서 다음 앨범으로 넘어감. 앨범이 하나뿐이면 목록 전체를 섞는 것과 같음
        // 목록이 바뀌거나(추가·삭제·정렬) 앨범 구성이 달라지면 다시 만듦
        void EnsureShuffleOrder()
        {
            var ids = tracks.Select(t => t.Id).ToList();
            if (shuffleOrder.Count == tracks.Count && shuffleSignature.SequenceEqual(ids)) return;
            shuffleSignature = ids;
            followingOrder = new List<Guid>();
            shuffleOrder = Albums.SelectMany(r =>
            {
                var part = tracks.Skip(r.Start).Take(r.End - r.Start).Select(t => t.Id).ToList();
                Shuffle(part);
                if (CurrentID is Guid c)
                {
                    int p = part.IndexOf(c);
                    if (p >= 0)
                    {
                        part.RemoveAt(p);
                        part.Insert(0, c);
                    }
                }
                return part;
            }).ToList();
        }

        // 방금 들은 곡(지금 곡)이 바로 다시 나오지 않게 함
        void PrepareFollowingOrder()
        {
            var albums = Albums;
            followingOrder = albums.SelectMany(r =>
            {
                var part = tracks.Skip(r.Start).Take(r.End - r.Start).Select(t => t.Id).ToList();
                Shuffle(part);
                return part;
            }).ToList();
            bool firstAlbumHasMore = albums.Count > 0 && albums[0].End - albums[0].Start > 1;
            if (followingOrder.Count > 1 && followingOrder[0] == CurrentID && firstAlbumHasMore)
            {
                var tmp = followingOrder[0];
                followingOrder[0] = followingOrder[1];
                followingOrder[1] = tmp;
            }
        }
    }
}
