import Foundation

public struct Track: Codable, Equatable, Identifiable {
    public let id: UUID
    public var url: URL
    public var title: String?
    public var artist: String?
    public var album: String?
    public var duration: Double?
    /// 폴더로 넣은 곡이 든 폴더 경로. 재생목록에서 앨범으로 묶음
    public var group: String?
    /// 영상의 한 챕터만 곡으로 쓸 때의 시작·끝 시각(초). 영상 전체면 0과 nil. duration은 이 구간의 길이임
    public var start: Double
    public var end: Double?

    public init(url: URL, title: String? = nil, artist: String? = nil, album: String? = nil, duration: Double? = nil,
                group: String? = nil, start: Double = 0, end: Double? = nil) {
        self.id = UUID()
        self.url = url
        self.title = title
        self.artist = artist
        self.album = album
        self.duration = duration
        self.group = group
        self.start = start
        self.end = end
    }

    public var isChapter: Bool { start > 0 || end != nil }

    /// next가 같은 영상에서 바로 이어지는 챕터인지
    public func continues(into next: Track) -> Bool {
        guard let end, url == next.url else { return false }
        return abs(next.start - end) < 0.01
    }

    /// 앨범 줄에 보일 이름(폴더 이름)
    public var groupName: String? {
        group.map { ($0 as NSString).lastPathComponent }
    }

    public enum Source: Equatable {
        case file
        case youtube
        case radio
    }

    public var source: Source {
        if url.isFileURL { return .file }
        return YouTube.isYouTubeURL(url) ? .youtube : .radio
    }

    public var fileName: String {
        url.isFileURL ? url.deletingPathExtension().lastPathComponent : url.absoluteString
    }

    /// 재생목록 파일에는 "가수 - 제목"이 한 줄로 저장되므로, 제목이 이미 가수로 시작하면 또 붙이지 않음
    public var displayTitle: String {
        if let t = title, !t.isEmpty {
            if let a = artist, !a.isEmpty, !t.hasPrefix("\(a) - ") { return "\(a) - \(t)" }
            return t
        }
        return fileName
    }
}

/// 재생목록. 현재 곡과 선택은 위치가 아니라 id로 기억해서 정렬·삭제 뒤에도 유지됨
public final class Playlist {
    public private(set) var tracks: [Track] = [] { didSet { revision += 1 } }
    /// 목록이 바뀔 때마다 늘어남. 저장할 것이 있는지 볼 때 씀
    public private(set) var revision = 0
    public var selection: Set<UUID> = []
    public var currentID: UUID? { didSet { if currentID != nil { removedSpot = nil } } }
    /// 재생하던 곡을 지웠을 때 그 앞뒤에 남은 곡. 다음·이전으로 넘어갈 자리를 잃지 않게 함
    private var removedSpot: (previous: UUID?, next: UUID?)?
    private var shuffleOrder: [UUID] = []
    /// 셔플을 한 바퀴 돈 뒤에 쓸 순서. 다음 곡을 미리 볼 때 정해 두고 실제로 넘어갈 때 그대로 씀
    private var followingOrder: [UUID] = []

    public init(tracks: [Track] = []) {
        self.tracks = tracks
    }

    public var count: Int { tracks.count }
    public var isEmpty: Bool { tracks.isEmpty }

    public var currentIndex: Int? {
        get { currentID.flatMap { index(of: $0) } }
        set { currentID = newValue.flatMap { tracks.indices.contains($0) ? tracks[$0].id : nil } }
    }

    public var currentTrack: Track? { currentIndex.map { tracks[$0] } }

    public func index(of id: UUID) -> Int? { tracks.firstIndex { $0.id == id } }

    public func isSelected(_ i: Int) -> Bool { tracks.indices.contains(i) && selection.contains(tracks[i].id) }

    public var selectedIndices: [Int] { tracks.indices.filter { selection.contains(tracks[$0].id) } }

    // MARK: 추가·삭제

    public func append(_ new: [Track]) { tracks.append(contentsOf: new) }

    public func insert(_ new: [Track], at i: Int) {
        tracks.insert(contentsOf: new, at: max(0, min(i, tracks.count)))
    }

    public func replaceAll(_ new: [Track]) {
        tracks = new
        selection = []
        currentID = nil
        removedSpot = nil
    }

    public func update(_ track: Track) {
        if let i = index(of: track.id) { tracks[i] = track }
    }

    public func removeSelected() {
        keep { !selection.contains($0.id) }
        selection = []
    }

    /// 선택한 곡만 남김
    public func crop() {
        keep { selection.contains($0.id) }
    }

    public func removeAll() {
        replaceAll([])
    }

    /// 파일이 사라진 항목을 지우고 지운 개수를 돌려줌
    @discardableResult
    public func removeDead(exists: (URL) -> Bool) -> Int {
        let before = tracks.count
        keep { exists($0.url) }
        selection.formIntersection(tracks.map(\.id))
        return before - tracks.count
    }

    private func keep(_ stays: (Track) -> Bool) {
        let old = tracks
        let spot = currentIndex
        tracks = old.filter(stays)
        let left = Set(tracks.map(\.id))
        if let spot, !left.contains(old[spot].id) {
            currentID = nil
            removedSpot = (old[..<spot].last { left.contains($0.id) }?.id, old[spot...].first { left.contains($0.id) }?.id)
        } else if let r = removedSpot {
            // 지운 자리 옆의 곡까지 지웠으면 그 너머의 곡으로 옮김
            func near(_ id: UUID?, _ step: Int) -> UUID? {
                guard let id, var i = old.firstIndex(where: { $0.id == id }) else { return nil }
                while old.indices.contains(i) {
                    if left.contains(old[i].id) { return old[i].id }
                    i += step
                }
                return nil
            }
            removedSpot = (near(r.previous, -1), near(r.next, 1))
        }
    }

    /// 재생하던 곡을 지웠으면 이어서 재생할 곡
    public var resumeIndex: Int? { (removedSpot?.next ?? removedSpot?.previous).flatMap(index(of:)) }

    // MARK: 선택

    public func selectAll() { selection = Set(tracks.map(\.id)) }
    public func selectNone() { selection = [] }
    public func invertSelection() { selection = Set(tracks.map(\.id)).subtracting(selection) }

    // MARK: 정렬·순서

    public func sortByTitle() {
        tracks.sort { $0.displayTitle.localizedStandardCompare($1.displayTitle) == .orderedAscending }
    }

    public func sortByFileName() {
        tracks.sort { $0.url.lastPathComponent.localizedStandardCompare($1.url.lastPathComponent) == .orderedAscending }
    }

    public func sortByPath() {
        tracks.sort { $0.url.path.localizedStandardCompare($1.url.path) == .orderedAscending }
    }

    public func reverse() { tracks.reverse() }

    public func randomize() { tracks.shuffle() }

    /// 선택한 곡들을 offset 칸만큼 옮김. 목록 끝을 넘지 않게 offset을 줄이고 실제로 옮긴 칸 수를 돌려줌
    @discardableResult
    public func moveSelected(by offset: Int) -> Int {
        let sel = selectedIndices
        guard let first = sel.first, let last = sel.last, offset != 0 else { return 0 }
        let clamped = max(-first, min(offset, tracks.count - 1 - last))
        guard clamped != 0 else { return 0 }
        var result = [Track?](repeating: nil, count: tracks.count)
        for i in sel { result[i + clamped] = tracks[i] }
        var rest = tracks.indices.filter { !selection.contains(tracks[$0].id) }.map { tracks[$0] }.makeIterator()
        for i in result.indices where result[i] == nil { result[i] = rest.next() }
        tracks = result.compactMap { $0 }
        return clamped
    }

    // MARK: 재생 시간

    public var totalDuration: Double { tracks.reduce(0) { $0 + ($1.duration ?? 0) } }

    public var selectedDuration: Double {
        tracks.reduce(0) { $0 + (selection.contains($1.id) ? ($1.duration ?? 0) : 0) }
    }

    // MARK: 앨범

    /// 같은 앨범(group)이 붙어 있는 구간. 앨범 없이 넣은 곡들이 붙어 있으면 그것도 한 구간으로 봄
    public var albums: [Range<Int>] {
        var result: [Range<Int>] = []
        var start = 0
        for i in tracks.indices where i > 0 && tracks[i].group != tracks[i - 1].group {
            result.append(start..<i)
            start = i
        }
        if !tracks.isEmpty { result.append(start..<tracks.count) }
        return result
    }

    public func albumIndex(containing i: Int) -> Int? { albums.firstIndex { $0.contains(i) } }

    /// 다음 앨범의 첫 곡. 셔플이면 그 앨범 안에서 섞인 순서의 첫 곡
    public func nextAlbumIndex(shuffle: Bool, repeat repeatOn: Bool) -> Int? {
        let list = albums
        guard !list.isEmpty else { return nil }
        let cur = currentIndex.flatMap(albumIndex(containing:)) ?? -1
        var n = cur + 1
        if n >= list.count {
            guard repeatOn || cur == -1 else { return nil }
            n = 0
        }
        return firstOfAlbum(list[n], shuffle: shuffle)
    }

    /// 이전 앨범의 첫 곡
    public func previousAlbumIndex(shuffle: Bool, repeat repeatOn: Bool) -> Int? {
        let list = albums
        guard !list.isEmpty else { return nil }
        let cur = currentIndex.flatMap(albumIndex(containing:)) ?? 0
        var n = cur - 1
        if n < 0 {
            guard repeatOn else { return nil }
            n = list.count - 1
        }
        return firstOfAlbum(list[n], shuffle: shuffle)
    }

    /// 앨범을 처음부터 들을 때의 첫 곡
    public func firstOfAlbum(_ r: Range<Int>, shuffle: Bool) -> Int {
        guard shuffle else { return r.lowerBound }
        ensureShuffleOrder()
        let ids = Set(tracks[r].map(\.id))
        return shuffleOrder.first(where: ids.contains).flatMap(index(of:)) ?? r.lowerBound
    }

    // MARK: 다음·이전 곡

    /// 다음 곡으로 넘어갈 때 부름. 셔플의 마지막 곡이었으면 새로 섞은 순서로 바꿈
    public func nextIndex(shuffle: Bool, repeat repeatOn: Bool) -> Int? {
        let next = peekNextIndex(shuffle: shuffle, repeat: repeatOn)
        if shuffle, next != nil, shuffleOrder.last == currentID {
            shuffleOrder = followingOrder
            followingOrder = []
        }
        return next
    }

    /// 다음 곡을 미리 봄. 여러 번 불러도 같은 곡이고, 이어서 nextIndex를 부르면 그 곡이 나옴
    public func peekNextIndex(shuffle: Bool, repeat repeatOn: Bool) -> Int? {
        guard !tracks.isEmpty else { return nil }
        if shuffle {
            ensureShuffleOrder()
            let pos = currentID.flatMap { shuffleOrder.firstIndex(of: $0) } ?? -1
            if pos + 1 < shuffleOrder.count { return index(of: shuffleOrder[pos + 1]) }
            guard repeatOn else { return nil }
            if followingOrder.isEmpty { prepareFollowingOrder() }
            return index(of: followingOrder[0])
        }
        if let removedSpot { return removedSpot.next.flatMap(index(of:)) ?? (repeatOn ? 0 : nil) }
        guard let i = currentIndex else { return 0 }
        if i + 1 < tracks.count { return i + 1 }
        return repeatOn ? 0 : nil
    }

    public func previousIndex(shuffle: Bool, repeat repeatOn: Bool) -> Int? {
        guard !tracks.isEmpty else { return nil }
        if shuffle {
            ensureShuffleOrder()
            let pos = currentID.flatMap { shuffleOrder.firstIndex(of: $0) } ?? 0
            if pos - 1 >= 0 { return index(of: shuffleOrder[pos - 1]) }
            return repeatOn ? index(of: shuffleOrder[shuffleOrder.count - 1]) : nil
        }
        if let removedSpot { return removedSpot.previous.flatMap(index(of:)) ?? (repeatOn ? tracks.count - 1 : nil) }
        guard let i = currentIndex else { return 0 }
        if i - 1 >= 0 { return i - 1 }
        return repeatOn ? tracks.count - 1 : nil
    }

    /// 셔플을 새로 켤 때 부름. 현재 곡을 그 앨범의 맨 앞에 두고 나머지를 섞음
    public func resetShuffle() {
        shuffleOrder = []
        ensureShuffleOrder()
    }

    /// 셔플 순서: 앨범은 목록 순서대로 두고 앨범 안의 곡만 섞음
    /// 그래서 한 앨범을 다 듣고 나서 다음 앨범으로 넘어감. 앨범이 하나뿐이면 목록 전체를 섞는 것과 같음
    /// 목록이 바뀌거나(추가·삭제·정렬) 앨범 구성이 달라지면 다시 만듦
    private var shuffleSignature: [UUID] = []

    private func ensureShuffleOrder() {
        let ids = tracks.map(\.id)
        if shuffleOrder.count == tracks.count, shuffleSignature == ids { return }
        shuffleSignature = ids
        followingOrder = []
        shuffleOrder = albums.flatMap { r -> [UUID] in
            var part = tracks[r].map(\.id).shuffled()
            if let c = currentID, let p = part.firstIndex(of: c) {
                part.remove(at: p)
                part.insert(c, at: 0)
            }
            return part
        }
    }

    /// 방금 들은 곡(지금 곡)이 바로 다시 나오지 않게 함
    private func prepareFollowingOrder() {
        followingOrder = albums.flatMap { r -> [UUID] in tracks[r].map(\.id).shuffled() }
        if followingOrder.count > 1, followingOrder[0] == currentID, albums.first?.count ?? 0 > 1 { followingOrder.swapAt(0, 1) }
    }
}
