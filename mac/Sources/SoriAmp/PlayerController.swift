import AppKit
import SoriAmpCore

extension Notification.Name {
    /// 화면을 다시 그려야 할 때(재생 상태, 재생목록, 설정, 테마 변경)
    static let soriChanged = Notification.Name("SoriAmpChanged")
}

enum VisMode: String, CaseIterable {
    case spectrum
    case oscilloscope
    case artwork
    case off

    var label: String {
        switch self {
        case .spectrum: return "스펙트럼"
        case .oscilloscope: return "오실로스코프"
        case .artwork: return "앨범 아트"
        case .off: return "끄기"
        }
    }
}

/// 앱의 상태와 동작을 한곳에 모음. 모든 메서드는 메인 스레드에서 부름
final class PlayerController {
    static let shared = PlayerController()

    let engine = AudioEngine()
    let playlist = Playlist()
    private let defaults = UserDefaults.standard

    // MARK: 상태

    var volume: Double = 1.0 { didSet { engine.setVolume(volume); defaults.set(volume, forKey: "volume"); changed() } }
    var balance: Double = 0 { didSet { engine.setBalance(balance); defaults.set(balance, forKey: "balance"); changed() } }
    var eqBands: [Double] = Array(repeating: 0, count: 10) { didSet { applyEQ() } }
    var preamp: Double = 0 { didSet { applyEQ() } }
    var eqOn = true { didSet { applyEQ() } }
    var eqAuto = false { didSet { defaults.set(eqAuto, forKey: "eqAuto"); changed() } }
    /// EQ로 소리를 키우면 그만큼 전체를 낮춰 찌그러짐을 막음
    var eqHeadroom = true { didSet { applyEQ() } }
    var shuffle = false {
        didSet {
            if shuffle { playlist.resetShuffle() }
            defaults.set(shuffle, forKey: "shuffle")
            changed()
        }
    }
    var repeatOn = false { didSet { defaults.set(repeatOn, forKey: "repeat"); changed() } }
    var visMode: VisMode = .spectrum { didSet { defaults.set(visMode.rawValue, forKey: "visMode"); changed() } }
    var showRemaining = false { didSet { defaults.set(showRemaining, forKey: "showRemaining"); changed() } }
    var scrollTitle = true { didSet { defaults.set(scrollTitle, forKey: "scrollTitle"); changed() } }
    var visPeaks = true { didSet { defaults.set(visPeaks, forKey: "visPeaks"); changed() } }
    var visFalloff: Double = 0.6 { didSet { defaults.set(visFalloff, forKey: "visFalloff") } }
    var matchDeviceRate = true {
        didSet {
            engine.matchDeviceRate = matchDeviceRate
            defaults.set(matchDeviceRate, forKey: "matchDeviceRate")
            if !matchDeviceRate { OutputDevice.restoreOriginal() }
            changed()
        }
    }

    /// 형식이 같은 다음 곡을 미리 이어 붙여 곡 사이가 끊기지 않게 함
    var gapless = true { didSet { defaults.set(gapless, forKey: "gapless"); changed() } }
    /// 음량 평준화. 기본은 꺼 둠(원음 그대로)
    var replayGainMode: ReplayGain.Mode = .off {
        didSet { defaults.set(replayGainMode.rawValue, forKey: "replayGain"); applyGain(); changed() }
    }
    /// 출력 장치를 독점해 다른 앱 소리가 섞이지 않게 함
    var exclusive = false {
        didSet {
            defaults.set(exclusive, forKey: "exclusive")
            engine.exclusive = exclusive
            engine.rebuildOutput()
            changed()
        }
    }

    /// 출력 장치를 바꿈. nil이면 시스템 기본 출력을 따라감
    func setOutputDevice(_ uid: String?) {
        guard uid != OutputDevice.selectedUID else { return }
        // 앞 장치의 샘플레이트와 독점을 먼저 풀어 둠
        OutputDevice.restoreOriginal()
        OutputDevice.releaseHog()
        OutputDevice.selectedUID = uid
        engine.rebuildOutput()
        showFlash("출력: \(OutputDevice.deviceName)", seconds: 2)
    }

    var userPresets: [EQPreset] = [] { didSet { savePresets() } }
    /// AUTO가 켜져 있을 때 곡별로 불러올 EQ (파일 경로 → 프리셋)
    var autoPresets: [String: EQPreset] = [:] { didSet { savePresets() } }

    var theme: Theme = .base291 { didSet { changed() } }

    /// 재생 중인 곡의 형식
    private(set) var kbps = 0
    private(set) var khz = 0
    private(set) var channels = 0
    /// 라디오 방송국이 보내는 현재 곡 제목
    private(set) var streamTitle: String?
    /// 지금 곡의 앨범 아트(없으면 nil)
    private(set) var artwork: NSImage?
    private var artworkToken = 0
    /// 곡의 주소나 형식을 알아내 여는 동안 true
    private(set) var isOpening = false
    /// 여는 중인 곡이 열리면 바로 재생할지. 그동안 누른 일시정지를 기억함
    private var playWhenOpened = true
    /// 폴더나 유튜브 목록을 읽고 있는 수
    private var readingLists = 0
    var isResolving: Bool { isOpening || readingLists > 0 }
    /// 지금 곡의 가사(없으면 nil)
    private(set) var lyrics: Lyrics?
    private var replayGain = ReplayGain.Values()
    private var extrasToken = 0
    /// 갭리스로 이어 붙인 다음 곡과, 이어 붙이기를 이미 시도한 곡
    private var gaplessNext: (index: Int, id: UUID)?
    private var gaplessTriedID: UUID?
    // 유튜브 주소 미리 얻기
    private var prefetching = false
    private var prefetchedAt = Date.distantPast
    private var prefetched: Set<URL> = []
    private var prefetchFailed: [URL: Date] = [:]
    private var prefetchFailures = 0
    private var prefetchPausedUntil = Date.distantPast
    private var hintID: UUID?
    private var hintFrom = Date.distantPast
    /// 지금 여는 유튜브 곡의 단계별 시간
    private var timing: PlayTiming?
    /// 주소가 열리지 않거나 끊겨 새로 얻어 다시 여는 곡
    private var reopenedID: UUID?
    /// 지금 곡을 열거나 탐색한 위치(초). 여기서 더 나아가야 제대로 재생되는 것으로 봄
    private var startedAt: Double = 0

    // 취침 타이머
    private(set) var sleepAt: Date?
    private(set) var sleepAfterTrack = false
    private var fadeStart: Date?

    // Last.fm 기록용
    private var listenID: UUID?
    private var listenStart = Date()
    private var listened: Double = 0
    private var scrobbled = false
    private var lastTick = Date()

    /// 잠깐 표시할 안내(탐색 위치, 볼륨 값, 오류)
    private(set) var flash: String?
    private var flashUntil = Date.distantPast

    var isPlaying: Bool { engine.state == .playing }
    var isPaused: Bool { engine.state == .paused }
    /// 재생 중이거나 곡이 열리는 대로 재생할 참임
    var wantsPlaying: Bool { isPlaying || (isOpening && playWhenOpened) }
    var currentTrack: Track? { playlist.currentTrack }

    /// 곡을 새로 열거나 멈출 때마다 늘어남. 늦게 끝난 앞의 열기를 가려냄
    private var resolveToken = 0
    /// 목록을 비우거나 바꿀 때마다 늘어남. 늦게 읽은 앞의 목록을 가려냄
    private var listToken = 0

    private init() {
        engine.onFinish = { [weak self] in self?.trackFinished() }
        engine.onAdvance = { [weak self] in self?.gaplessAdvanced() }
        engine.onError = { [weak self] msg in self?.showFlash(msg, seconds: 5) }
        engine.onStreamStarted = { [weak self] connected, prepared in
            self?.timing?.finish(connected: connected, prepared: prepared)
            self?.timing = nil
        }
        engine.onOpenFailed = { [weak self] msg, position in self?.openFailed(msg, at: position) }
        engine.onInterrupted = { [weak self] position in self?.openFailed("인터넷 연결이 끊어짐", at: position) }
        engine.onStreamTitle = { [weak self] title in
            self?.streamTitle = title
            self?.changed()
        }
    }

    func changed() {
        NotificationCenter.default.post(name: .soriChanged, object: nil)
        NowPlaying.shared.refresh()
    }

    func showFlash(_ text: String, seconds: Double = 1.5) {
        flash = text
        // 표시 칸에 다 들어가지 않는 글은 끝까지 흐를 만큼 더 보임
        let scroll = text.count > 20 ? 2.5 + Double(text.count - 20) * 0.22 : 0
        flashUntil = Date().addingTimeInterval(max(seconds, scroll))
        changed()
    }

    /// 키보드와 휠로 볼륨을 조금 바꿈
    func nudgeVolume(by delta: Double) {
        volume = max(0, min(1, volume + delta))
        showFlash("볼륨: \(Int((volume * 100).rounded()))%")
    }

    /// 표시할 안내. 시간이 지나면 nil
    var activeFlash: String? {
        guard let f = flash, Date() < flashUntil else { return nil }
        return f
    }

    var currentTime: Double { engine.currentTime }
    var duration: Double { engine.duration > 0 ? engine.duration : (currentTrack?.duration ?? 0) }

    /// 메인 창 제목줄에 흐를 글자
    var marqueeText: String {
        if isResolving { return "불러오는 중…" }
        guard let t = currentTrack, let i = playlist.currentIndex else { return "Hossam SoriAmp" }
        var s = "\(i + 1). \(t.displayTitle)"
        if t.source == .radio, let st = streamTitle { s += " — \(st)" }
        if let d = t.duration, d > 0 { s += " (\(TimeFormat.short(d)))" }
        return s
    }

    // MARK: EQ

    private func applyEQ() {
        let headroom = eqHeadroom ? EQPreset(name: "", bands: eqBands).headroomPreamp : 0
        engine.setEQ(enabled: eqOn, preamp: preamp + headroom, bands: eqBands)
        defaults.set(eqBands, forKey: "eqBands")
        defaults.set(preamp, forKey: "preamp")
        defaults.set(eqOn, forKey: "eqOn")
        defaults.set(eqHeadroom, forKey: "eqHeadroom")
        changed()
    }

    func apply(_ preset: EQPreset) {
        eqBands = preset.bands
        preamp = preset.preamp
    }

    var currentPreset: EQPreset { EQPreset(name: "현재", preamp: preamp, bands: eqBands) }

    /// 지금 EQ 값이 이 프리셋과 같은지(프리셋 메뉴의 체크 표시용). 슬라이더를 움직이면 소수점 오차가 생겨 조금 너그럽게 비교함
    func isApplied(_ preset: EQPreset) -> Bool {
        abs(preset.preamp - preamp) < 0.05 && zip(preset.bands, eqBands).allSatisfy { abs($0 - $1) < 0.05 }
    }

    private func savePresets() {
        defaults.set(try? JSONEncoder().encode(userPresets), forKey: "userPresets")
        defaults.set(try? JSONEncoder().encode(autoPresets), forKey: "autoPresets")
    }

    // MARK: 재생

    func play() {
        if isOpening {
            playWhenOpened = true
        } else if engine.hasSource {
            engine.play()
        } else if !playlist.isEmpty {
            playIndex(playlist.currentIndex ?? playlist.resumeIndex ?? 0)
            return
        }
        changed()
    }

    func pause() {
        if isOpening {
            playWhenOpened.toggle()
            showFlash(playWhenOpened ? "열리면 재생함" : "열리면 멈춘 채로 둠", seconds: 2)
        } else {
            engine.pause()
        }
        changed()
    }

    func togglePlayPause() { wantsPlaying ? pause() : play() }

    func stop() {
        cancelOpening()
        engine.stop()
        changed()
    }

    /// 여는 중인 곡과, 실패한 뒤 곧 넘어갈 다음 곡을 취소함
    private func cancelOpening() {
        resolveToken += 1
        guard isOpening else { return }
        isOpening = false
        timing = nil
        flashUntil = .distantPast
    }

    /// 재생을 멈추고 목록을 비움
    func clearPlaylist() {
        cancelOpening()
        listToken += 1
        engine.unload()
        playlist.removeAll()
        changed()
    }

    func next() {
        guard let i = playlist.nextIndex(shuffle: shuffle, repeat: true) else { return }
        playIndex(i, kind: "다음")
    }

    func previous() {
        guard let i = playlist.previousIndex(shuffle: shuffle, repeat: true) else { return }
        playIndex(i, kind: "이전")
    }

    /// 재생기의 이전·다음 버튼. 한 번 누르면 곡, 두 번 누르면 앨범을 넘기고 더 이어 누르면 앨범을 하나씩 더 넘김
    /// 첫 누름에서 곧바로 곡을 넘겨 반응이 늦지 않게 하고, 두 번째 누름이 오면 첫 누름 전 곡을 기준으로 앨범을 넘김
    /// 앨범이 하나뿐이면 넘길 앨범이 없으므로 누른 만큼 곡을 넘김
    private var trackBeforeClick: UUID?

    func transportButton(next isNext: Bool, clickCount: Int) {
        guard clickCount >= 2, playlist.albums.count > 1 else {
            trackBeforeClick = playlist.currentID
            isNext ? next() : previous()
            return
        }
        if clickCount == 2, let id = trackBeforeClick, playlist.index(of: id) != nil { playlist.currentID = id }
        isNext ? nextAlbum() : previousAlbum()
    }

    /// 다음 앨범의 첫 곡으로. 앨범은 폴더로 넣은 곡들이 붙어 있는 묶음
    func nextAlbum() {
        guard let i = playlist.nextAlbumIndex(shuffle: shuffle, repeat: true) else { return }
        playIndex(i)
        if let n = playlist.currentTrack?.groupName { showFlash("앨범: \(n)", seconds: 2) }
    }

    func previousAlbum() {
        guard let i = playlist.previousAlbumIndex(shuffle: shuffle, repeat: true) else { return }
        playIndex(i)
        if let n = playlist.currentTrack?.groupName { showFlash("앨범: \(n)", seconds: 2) }
    }

    private func trackFinished() {
        if sleepAfterTrack {
            cancelSleep()
            showFlash("취침 타이머: 곡이 끝나 멈춤", seconds: 3)
            engine.stop()
            changed()
            return
        }
        if let i = playlist.nextIndex(shuffle: shuffle, repeat: repeatOn) {
            playIndex(i, kind: "자동")
        } else {
            engine.stop()
            changed()
        }
    }

    func seek(to t: Double) {
        engine.seek(to: t)
        startedAt = currentTime
        // 탐색하면 이어 붙인 다음 곡이 풀리므로 다시 붙일 수 있게 함
        gaplessNext = nil
        gaplessTriedID = nil
        prepareGapless()
        changed()
        NowPlaying.shared.refresh(force: true)
    }

    func seek(by delta: Double) {
        guard engine.canSeek else { return }
        seek(to: currentTime + delta)
    }

    /// 재생목록의 i번째 곡을 불러와 재생. position은 시작할 위치(초), kind는 시간 기록에 적을 까닭
    func playIndex(_ i: Int, autoplay: Bool = true, retried: Bool = false, at position: Double = 0, kind: String = "고름") {
        guard playlist.tracks.indices.contains(i) else { return }
        let track = playlist.tracks[i]
        // 사용자가 고른 곡이면 앞서 이어진 실패를 세지 않음
        if kind != "자동" && kind != "다시" { failureCount = 0 }
        playlist.currentIndex = i
        streamTitle = nil
        resolveToken += 1
        let token = resolveToken
        isOpening = false
        startedAt = position
        // 앞 곡을 닫지 않으면 여는 동안이나 실패한 뒤에 앞 곡이 이 곡의 제목으로 재생됨
        engine.close()
        trackStarting(track)

        if eqAuto, track.url.isFileURL, let p = autoPresets[track.url.path] { apply(p) }

        let ext = track.url.pathExtension.lowercased()
        if track.source == .file && !MetadataLoader.ffmpegOnly.contains(ext) {
            do {
                try engine.loadFile(track.url)
                setFileFormat(track.url)
                if position > 0 { engine.seek(to: position) }
                if autoplay { engine.play() }
            } catch {
                showFlash("열 수 없는 파일: \(track.url.lastPathComponent)", seconds: 3)
                skipAfterFailure()
            }
            changed()
            return
        }

        let timing = track.source == .youtube && autoplay
            ? PlayTiming(kind: kind, remembered: MediaResolver.cachedYouTube(track.url) != nil) : nil
        self.timing = timing
        isOpening = true
        playWhenOpened = autoplay
        changed()
        DispatchQueue.global(qos: .userInitiated).async {
            let result: Result<MediaResolver.StreamInfo, Error>
            switch track.source {
            case .youtube: result = Result { try MediaResolver.youtube(track.url, timing: timing) }
            case .radio: result = Result { try MediaResolver.radio(track.url) }
            case .file: result = Result { try MediaResolver.localFile(track.url) }
            }
            DispatchQueue.main.async {
                guard token == self.resolveToken else { return }
                self.isOpening = false
                // 여는 동안 목록에서 지웠으면 재생하지 않음
                guard let now = self.playlist.index(of: track.id) else { self.changed(); return }
                switch result {
                case .success(let info):
                    var t = self.playlist.tracks[now]  // 여는 동안 읽은 태그를 지우지 않게 지금 정보에 더함
                    if track.source == .youtube, !track.isChapter {
                        t.title = t.title ?? info.title
                        t.artist = t.artist ?? info.artist
                        // 옛 버전이 저장한 목록에는 "가수 - 제목"이 제목으로 들어 있음
                        if let a = t.artist, !a.isEmpty, let s = t.title, s.hasPrefix("\(a) - ") { t.title = String(s.dropFirst(a.count + 3)) }
                    }
                    if track.source == .radio, t.title == nil { t.title = info.title }
                    // 챕터는 끝 시각이 있으면 그 구간의 길이, 없으면 영상 끝까지
                    let length = track.end != nil ? track.duration : info.duration.map { $0 - track.start }
                    t.duration = length ?? t.duration
                    self.playlist.update(t)
                    if let thumb = info.thumbnail { self.loadArtwork { Artwork.download(thumb) } }
                    self.engine.loadStream(info.url, sampleRate: info.sampleRate, channels: info.channels,
                                           duration: length, live: track.source == .radio,
                                           start: track.start, cutsAtEnd: track.end != nil)
                    self.setFormat(kbps: info.bitrateKbps)
                    if position > 0 { self.engine.seek(to: position) }
                    timing?.opened = Date()
                    if self.playWhenOpened { self.engine.play() }
                case .failure(let e):
                    timing?.failed("주소 조회")
                    let offline = DownloadText.isOffline(e.localizedDescription)
                    if track.source == .youtube, !retried, !offline {
                        // yt-dlp가 오래돼서 막혔을 수 있으므로 최신 버전을 받아 보고 한 번 더 시도함
                        self.isOpening = true
                        self.showFlash("yt-dlp 업데이트 확인 중…", seconds: 60)
                        ToolUpdater.checkAfterFailure { updated in
                            guard token == self.resolveToken else { return }
                            self.isOpening = false
                            // 확인하는 동안 목록이 바뀌었을 수 있어 자리를 다시 찾음
                            guard let i = self.playlist.index(of: track.id) else { self.changed(); return }
                            if updated {
                                self.showFlash("yt-dlp를 새 버전으로 바꿔 다시 시도함", seconds: 3)
                                self.playIndex(i, autoplay: self.playWhenOpened, retried: true, at: position, kind: "다시")
                            } else {
                                self.showFlash(e.localizedDescription, seconds: 5)
                                self.skipAfterFailure()
                            }
                            self.changed()
                        }
                        return
                    }
                    // 인터넷이 끊겼으면 다음 곡도 열리지 않으므로 이 곡에서 멈춰 둠
                    self.showFlash(offline ? "인터넷에 연결할 수 없음" : e.localizedDescription, seconds: 5)
                    if track.source != .radio, !offline { self.skipAfterFailure() }
                }
                self.changed()
            }
        }
    }

    /// 스트림이 열리지 않거나 도중에 끊김. 유튜브는 기억해 둔 주소가 만료됐을 수 있으므로 버리고 그 자리에서 한 번만 다시 엶
    private func openFailed(_ message: String, at position: Double) {
        guard let i = playlist.currentIndex else { return }
        let track = playlist.tracks[i]
        timing?.failed("연결")
        timing = nil
        if track.source == .youtube {
            MediaResolver.forgetYouTube(track.url)
            if reopenedID != track.id {
                reopenedID = track.id
                playIndex(i, at: position, kind: "다시")
                return
            }
            reopenedID = nil
        }
        showFlash(message, seconds: 5)
        if track.source != .radio { skipAfterFailure() }
    }

    /// 새 곡을 열 때마다: 앨범 아트, 가사, 음량 평준화 값, Last.fm 기록 준비
    private func trackStarting(_ track: Track) {
        artworkToken += 1
        artwork = nil
        if track.url.isFileURL { loadArtwork { Artwork.forFile(track.url) } }
        lyrics = nil
        replayGain = ReplayGain.Values()
        applyGain()
        extrasToken += 1
        let token = extrasToken
        if track.url.isFileURL {
            DispatchQueue.global(qos: .utility).async {
                let info = TrackExtras.load(track.url)
                DispatchQueue.main.async {
                    guard token == self.extrasToken else { return }
                    self.lyrics = info.lyrics
                    self.replayGain = info.replayGain
                    self.applyGain()
                    self.changed()
                }
            }
        }
        gaplessNext = nil
        gaplessTriedID = nil
        listenID = track.id
        listenStart = Date()
        listened = 0
        scrobbled = false
        nowPlayingSent = false
    }

    private func applyGain() {
        engine.setGain(ReplayGain.factor(replayGain, mode: replayGainMode))
    }

    private func setFileFormat(_ url: URL) {
        let size = (try? FileManager.default.attributesOfItem(atPath: url.path)[.size] as? Int) ?? 0
        setFormat(kbps: engine.duration > 0 ? Int(Double(size) * 8 / engine.duration / 1000) : 0)
    }

    // MARK: 갭리스

    /// 곡이 끝나기 10초 전에 다음 곡을 엔진에 이어 붙임
    private func prepareGapless() {
        if let cur = currentTrack, cur.end != nil {
            queueNextChapter(after: cur)
            return
        }
        // 처음부터 다시 재생하거나 출력 장치가 바뀌면 이어 붙인 곡이 풀리므로 다시 붙임
        if gaplessNext != nil, !engine.hasQueuedNext {
            gaplessNext = nil
            gaplessTriedID = nil
        }
        guard gapless, !sleepAfterTrack, isPlaying, let cur = currentTrack, cur.source == .file,
              gaplessTriedID != cur.id, engine.duration > 0, engine.duration - currentTime < 10 else { return }
        gaplessTriedID = cur.id
        guard let i = playlist.peekNextIndex(shuffle: shuffle, repeat: repeatOn), i != playlist.currentIndex else { return }
        let next = playlist.tracks[i]
        guard next.source == .file, !MetadataLoader.ffmpegOnly.contains(next.url.pathExtension.lowercased()),
              engine.queueNext(next.url) else { return }
        gaplessNext = (i, next.id)
    }

    /// 다음 곡이 같은 영상의 바로 다음 챕터이면 연결을 끊지 않고 이어 가게 함. 소리는 약 6초 앞서 풀리므로 미리 정해 둠
    private func queueNextChapter(after cur: Track) {
        let next = sleepAfterTrack ? nil : playlist.peekNextIndex(shuffle: shuffle, repeat: repeatOn).flatMap { i in
            cur.continues(into: playlist.tracks[i]) ? i : nil
        }
        let following = next.map { playlist.tracks[$0] }
        // 끝을 모르는 챕터는 이어 붙이지 않고 새로 엶
        if let i = next, let t = following, t.end != nil, let duration = t.duration {
            if engine.queueChapter(.init(start: t.start, duration: duration)) { gaplessNext = (i, t.id) }
        } else if engine.queueChapter(nil) {
            gaplessNext = nil
        }
    }

    /// 이어 붙인 곡이 시작됨. 곡을 새로 열지 않고 표시만 바꿈
    private func gaplessAdvanced() {
        guard !sleepAfterTrack, let g = gaplessNext, let i = playlist.peekNextIndex(shuffle: shuffle, repeat: repeatOn),
              playlist.tracks[i].id == g.id else {
            // 취침 타이머가 "이 곡 끝나면"이거나 이어 붙인 뒤에 셔플·반복·순서를 바꿨으면 평소처럼 곡이 끝난 것으로 처리
            engine.stop()
            trackFinished()
            return
        }
        let track = playlist.tracks[i]
        startedAt = 0
        _ = playlist.nextIndex(shuffle: shuffle, repeat: repeatOn)  // 셔플의 마지막 곡이었으면 새 순서로 바꿈
        playlist.currentIndex = i
        streamTitle = nil
        let sameVideo = track.isChapter ? artwork : nil
        trackStarting(track)
        if track.isChapter {
            artwork = sameVideo
            prepareGapless()
        } else {
            if eqAuto, let p = autoPresets[track.url.path] { apply(p) }
            setFileFormat(track.url)
        }
        changed()
    }

    // MARK: 유튜브 곡 준비

    /// 지금 곡이 나오는 동안 다음 유튜브 곡의 앞부분을 풀어 두어 곡 사이의 기다림을 줄임. 주소는 prefetchAddress가 얻음
    /// 셔플·순서 바꾸기·삭제로 다음 곡이 바뀌면 다음 tick에서 새 곡으로 바꿈
    private func prepareNextStream() {
        if engine.state == .stopped && !isResolving { engine.discardPrepared() }
        // 곡을 빠르게 넘기는 동안에는 연결하지 않음
        guard isPlaying, currentTime > 2 else { return }
        guard let next = trackAfterCurrent, next.source == .youtube, next.id != playlist.currentID,
              let info = MediaResolver.cachedYouTube(next.url) else {
            engine.discardPrepared()
            return
        }
        if let at = info.availableAt, Date() < at { return }
        if !engine.prepareStream(info.url, sampleRate: info.sampleRate, start: next.start) {
            MediaResolver.forgetYouTube(next.url)
            prefetchFailed[next.url] = Date()
        }
    }

    /// 「다음」 버튼은 반복을 꺼도 처음으로 돌아가므로 항상 반복으로 봄
    private var trackAfterCurrent: Track? {
        playlist.peekNextIndex(shuffle: shuffle, repeat: true).map { playlist.tracks[$0] }
    }

    /// 목록에서 마우스를 올리거나 고른 곡. delay초 동안 그대로면 이 곡의 주소를 먼저 얻음
    func hintTrack(_ i: Int?, delay: Double) {
        let id = i.map { playlist.tracks[$0].id }
        if id != hintID { hintFrom = Date().addingTimeInterval(delay) } else if delay == 0 { hintFrom = Date() }
        hintID = id
    }

    /// 재생목록 유튜브 곡의 주소를 뒤에서 하나씩 얻어, 직접 고른 곡도 바로 열리게 함
    /// 유튜브가 막지 않게 사이를 두고 묻고, 세 번 잇달아 실패하면 30분 쉼
    private func prefetchAddress() {
        let now = Date()
        guard !prefetching, !isResolving, now >= prefetchPausedUntil, let track = prefetchTarget(now) else { return }
        prefetching = true
        DispatchQueue.global(qos: .userInitiated).async {
            _ = try? MediaResolver.lookUpYouTube(track.url)
            let ok = MediaResolver.cachedYouTube(track.url) != nil
            PlayTiming.log("뒤에서 조회=\(PlayTiming.seconds(now, Date())) \(ok ? "성공" : "실패")")
            DispatchQueue.main.async {
                self.prefetching = false
                self.prefetchedAt = Date()
                if ok {
                    self.prefetched.insert(track.url)
                    self.prefetchFailures = 0
                    return
                }
                self.prefetchFailed[track.url] = Date()
                self.prefetchFailures += 1
                if self.prefetchFailures >= 3 {
                    self.prefetchFailures = 0
                    self.prefetchPausedUntil = Date().addingTimeInterval(1800)
                }
            }
        }
    }

    /// 주소를 얻을 곡: 고르려는 곡 → 다음 곡 → 지금 곡에서 가까운 곡(앞뒤 50곡까지)
    private func prefetchTarget(_ now: Date) -> Track? {
        if now >= hintFrom, let id = hintID, let i = playlist.index(of: id), needsAddress(playlist.tracks[i], now) {
            return playlist.tracks[i]
        }
        if isPlaying, currentTime > 2, let next = trackAfterCurrent, needsAddress(next, now) { return next }
        guard now.timeIntervalSince(prefetchedAt) >= 15 else { return nil }
        let center = playlist.currentIndex ?? 0
        for distance in 0...50 {
            for i in [center + distance, center - distance] where playlist.tracks.indices.contains(i) {
                if needsAddress(playlist.tracks[i], now) { return playlist.tracks[i] }
            }
        }
        return nil
    }

    /// 실패한 곡은 1시간 뒤에 다시 묻고, 재생하지 않는 동안에는 만료된 주소를 새로 얻지 않음
    private func needsAddress(_ t: Track, _ now: Date) -> Bool {
        t.source == .youtube && MediaResolver.cachedYouTube(t.url) == nil && (isPlaying || !prefetched.contains(t.url))
            && now.timeIntervalSince(prefetchFailed[t.url] ?? .distantPast) > 3600
    }

    // MARK: 주기 작업

    /// 화면 타이머가 약 0.25초마다 부름
    func tick() {
        noteHealthyPlayback()
        let now = Date()
        let dt = min(1, now.timeIntervalSince(lastTick))
        lastTick = now
        prepareGapless()
        prepareNextStream()
        prefetchAddress()
        trackListening(dt)
        checkSleep(now)
        saveChangedPlaylist(now)
    }

    // MARK: Last.fm

    private var nowPlayingSent = false

    private func trackListening(_ dt: Double) {
        guard isPlaying, let t = currentTrack, t.id == listenID, t.source != .radio,
              let artist = t.artist, !artist.isEmpty, let title = t.title, !title.isEmpty else { return }
        if !nowPlayingSent {
            nowPlayingSent = true
            LastFM.nowPlaying(artist: artist, title: title, album: t.album, duration: duration)
        }
        listened += dt
        if !scrobbled, Scrobble.shouldScrobble(duration: duration, played: listened) {
            scrobbled = true
            LastFM.scrobble(artist: artist, title: title, album: t.album, duration: duration, started: listenStart)
        }
    }

    // MARK: 취침 타이머

    func setSleep(minutes: Int?) {
        cancelSleep()
        if let m = minutes {
            sleepAt = Date().addingTimeInterval(Double(m) * 60)
            showFlash("취침 타이머: \(m)분 뒤 멈춤", seconds: 2)
        }
        changed()
    }

    func setSleepAfterTrack() {
        cancelSleep()
        sleepAfterTrack = true
        showFlash("취침 타이머: 이 곡이 끝나면 멈춤", seconds: 2)
        changed()
    }

    func cancelSleep() {
        sleepAt = nil
        sleepAfterTrack = false
        fadeStart = nil
        engine.setFade(1)
    }

    /// 정한 시각이 되면 8초 동안 소리를 줄인 뒤 일시정지하고 볼륨을 되돌림
    private func checkSleep(_ now: Date) {
        guard let at = sleepAt, now >= at else { return }
        guard isPlaying else {
            // 곡을 여는 중이면 열린 뒤에 재생되지 않게 함
            if isOpening {
                stop()
                showFlash("취침 타이머: 멈춤", seconds: 3)
            }
            cancelSleep()
            changed()
            return
        }
        if fadeStart == nil { fadeStart = now }
        let k = now.timeIntervalSince(fadeStart!) / 8
        if k >= 1 {
            engine.pause()
            cancelSleep()
            showFlash("취침 타이머: 멈춤", seconds: 3)
            changed()
        } else {
            engine.setFade(1 - k)
        }
    }

    private func loadArtwork(_ find: @escaping () -> NSImage?) {
        let token = artworkToken
        DispatchQueue.global(qos: .utility).async {
            let image = find()
            DispatchQueue.main.async {
                guard token == self.artworkToken, let image else { return }
                self.artwork = image
                self.changed()
            }
        }
    }

    private func setFormat(kbps: Int) {
        self.kbps = kbps
        khz = Int((engine.sourceSampleRate / 1000).rounded())
        channels = engine.sourceChannels
    }

    /// 열 수 없는 곡은 잠시 뒤 다음 곡으로 넘어감(목록 전체가 실패하면 멈춤)
    private var failureCount = 0
    private func skipAfterFailure() {
        failureCount += 1
        guard failureCount < playlist.count else { failureCount = 0; return }
        let token = resolveToken
        let failed = playlist.currentID
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.4) {
            // 그사이 다른 곡을 골랐거나 정지를 눌렀으면 그대로 둠
            guard token == self.resolveToken else { return }
            if let n = self.playlist.nextIndex(shuffle: self.shuffle, repeat: self.repeatOn), self.playlist.tracks[n].id != failed {
                self.playIndex(n, kind: "자동")
            } else {
                self.failureCount = 0
            }
        }
    }

    /// 재생에 성공하면 실패 횟수를 지움. 이어서 연 곡은 시작 위치가 0이 아니므로 실제로 나아간 만큼을 봄
    func noteHealthyPlayback() {
        if isPlaying && currentTime > startedAt + 3 {
            failureCount = 0
            reopenedID = nil
        }
    }

    // MARK: 재생목록에 넣기

    /// 넣는 순서를 지키면서 화면을 막지 않고 폴더를 훑는 줄
    private let listQueue = DispatchQueue(label: "SoriAmp.lists", qos: .userInitiated)

    /// replace면 목록을 바꾸고 첫 곡을 재생, 아니면 뒤에 붙임
    /// done은 목록에 넣은 뒤 불리고 넣은 곡 수를 받음. 유튜브 곡은 나중에 따로 들어가므로 세지 않음
    func add(_ urls: [URL], replace: Bool, at index: Int? = nil, done: ((Int) -> Void)? = nil) {
        let youtube = urls.filter { YouTube.isYouTubeURL($0) }
        let others = urls.filter { !YouTube.isYouTubeURL($0) }
        let token = listToken
        readingLists += 1
        listQueue.async {
            let tracks = MetadataLoader.expand(others)
            DispatchQueue.main.async {
                self.readingLists -= 1
                guard token == self.listToken else { done?(0); self.changed(); return }
                if tracks.isEmpty, !others.isEmpty { self.showFlash("재생할 수 있는 파일이 없음", seconds: 3) }
                self.insert(tracks, replace: replace, at: index)
                if !youtube.isEmpty { self.addYouTube(youtube, replace: replace && tracks.isEmpty) }
                done?(tracks.count)
                self.changed()
            }
        }
        changed()
    }

    /// start는 넣은 곡 가운데 처음 재생할 위치
    private func insert(_ tracks: [Track], replace: Bool, at index: Int?, start: Int = 0) {
        guard !tracks.isEmpty else { return }
        if replace {
            engine.unload()
            playlist.replaceAll(tracks)
        } else if let index {
            playlist.insert(tracks, at: index)
        } else {
            playlist.append(tracks)
            // 빈 목록에 넣었으면 재생을 누를 때 start부터 나오게 함
            if start > 0 && playlist.count == tracks.count { playlist.currentIndex = start }
        }
        loadMetadata(tracks)
        if replace { playIndex(start) }
        changed()
    }

    func addYouTube(_ urls: [URL], replace: Bool) {
        let token = listToken
        readingLists += 1
        showFlash("유튜브 목록을 읽는 중…", seconds: 30)
        DispatchQueue.global(qos: .userInitiated).async {
            var all: [Track] = []
            var start = 0
            var notes = ""
            var failures: [String] = []
            for u in urls {
                do {
                    let r = try MediaResolver.youtubeEntries(u)
                    if all.isEmpty { start = r.start }
                    all += r.tracks
                    notes += r.note
                } catch { failures.append(error.localizedDescription) }
            }
            DispatchQueue.main.async {
                self.readingLists -= 1
                guard token == self.listToken else { self.changed(); return }
                if let failure = failures.first {
                    self.showFlash(all.isEmpty ? failure : "유튜브 \(all.count)곡 추가 · 주소 \(failures.count)개 실패: \(failure)", seconds: 8)
                } else {
                    self.showFlash("유튜브 \(all.count)곡 추가" + notes, seconds: notes.isEmpty ? 1.5 : 8)
                }
                self.insert(all, replace: replace, at: nil, start: start)
                self.changed()
            }
        }
    }

    func addRadio(_ url: URL, name: String?, replace: Bool) {
        let t = Track(url: url, title: name)
        insert([t], replace: replace, at: nil)
    }

    private func loadMetadata(_ tracks: [Track]) {
        let files = tracks.filter { $0.url.isFileURL }
        guard !files.isEmpty else { return }
        DispatchQueue.global(qos: .utility).async {
            var batch: [Track] = []
            func flush() {
                let b = batch
                batch = []
                DispatchQueue.main.async {
                    b.forEach { self.playlist.update($0) }
                    self.changed()
                }
            }
            for t in files {
                batch.append(MetadataLoader.load(t))
                if batch.count >= 25 { flush() }
            }
            flush()
        }
    }

    func refreshMetadata(_ track: Track) {
        playlist.update(MetadataLoader.load(track))
        changed()
    }

    // MARK: 저장·복원

    private var savedPlaylistURL: URL {
        let dir = Self.supportDirectory
        return dir.appendingPathComponent("마지막 재생목록.m3u8")
    }

    static var supportDirectory: URL {
        let dir = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("SoriAmp", isDirectory: true)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        return dir
    }

    func restore() {
        // 값을 하나 넣을 때마다 함께 저장되는 것들이 있으므로, 먼저 모두 읽은 뒤에 넣음
        let savedPreamp = defaults.double(forKey: "preamp")
        let savedEQOn = defaults.object(forKey: "eqOn") as? Bool ?? true
        let savedHeadroom = defaults.object(forKey: "eqHeadroom") as? Bool ?? true
        let savedUserPresets = defaults.data(forKey: "userPresets")
        let savedAutoPresets = defaults.data(forKey: "autoPresets")

        if defaults.object(forKey: "volume") != nil { volume = defaults.double(forKey: "volume") } else { volume = 1 }
        balance = defaults.double(forKey: "balance")
        if let b = defaults.array(forKey: "eqBands") as? [Double], b.count == 10 { eqBands = b }
        preamp = savedPreamp
        eqOn = savedEQOn
        eqHeadroom = savedHeadroom
        eqAuto = defaults.bool(forKey: "eqAuto")
        shuffle = defaults.bool(forKey: "shuffle")
        repeatOn = defaults.bool(forKey: "repeat")
        visMode = VisMode(rawValue: defaults.string(forKey: "visMode") ?? "") ?? .spectrum
        showRemaining = defaults.bool(forKey: "showRemaining")
        if defaults.object(forKey: "scrollTitle") != nil { scrollTitle = defaults.bool(forKey: "scrollTitle") }
        if defaults.object(forKey: "visPeaks") != nil { visPeaks = defaults.bool(forKey: "visPeaks") }
        if defaults.object(forKey: "visFalloff") != nil { visFalloff = defaults.double(forKey: "visFalloff") }
        if defaults.object(forKey: "matchDeviceRate") != nil { matchDeviceRate = defaults.bool(forKey: "matchDeviceRate") }
        engine.matchDeviceRate = matchDeviceRate
        if defaults.object(forKey: "gapless") != nil { gapless = defaults.bool(forKey: "gapless") }
        replayGainMode = ReplayGain.Mode(rawValue: defaults.string(forKey: "replayGain") ?? "") ?? .off
        if defaults.bool(forKey: "exclusive") { exclusive = true }
        if let d = savedUserPresets, let p = try? JSONDecoder().decode([EQPreset].self, from: d) { userPresets = p }
        if let d = savedAutoPresets, let p = try? JSONDecoder().decode([String: EQPreset].self, from: d) { autoPresets = p }
        theme = ThemeStore.shared.theme(named: defaults.string(forKey: "theme")) ?? .base291

        restorePlaylist()
        applyEQ()
        changed()
    }

    private func restorePlaylist() {
        let file = savedPlaylistURL
        guard FileManager.default.fileExists(atPath: file.path) else { return }
        do {
            let tracks = try PlaylistFile.read(file)
            playlist.replaceAll(tracks)
            loadMetadata(tracks)
            playlist.currentIndex = defaults.integer(forKey: "currentIndex")
        } catch {
            // 읽지 못한 목록을 빈 목록으로 덮어쓰지 않게 다른 이름으로 옮겨 둠. 옮기지도 못하면 이번에는 저장하지 않음
            let kept = "읽지 못한 재생목록 \(Int(Date().timeIntervalSince1970)).m3u8"
            let moved = (try? FileManager.default.moveItem(at: file, to: file.deletingLastPathComponent().appendingPathComponent(kept))) != nil
            canSavePlaylist = moved
            showFlash("마지막 재생목록을 읽지 못함" + (moved ? ". \(kept)(으)로 옮겨 둠" : ""), seconds: 10)
        }
        savedRevision = playlist.revision
    }

    private var canSavePlaylist = true
    private var savedRevision = 0
    private var savedAt = Date.distantPast

    /// 앱이 갑자기 꺼져도 목록이 남게, 바뀌었으면 5초마다 저장함
    private func saveChangedPlaylist(_ now: Date) {
        guard now.timeIntervalSince(savedAt) >= 5 else { return }
        savedAt = now
        if playlist.revision != savedRevision { savePlaylist() }
        saveCurrentIndex()
    }

    private func savePlaylist() {
        guard canSavePlaylist else { return }
        do {
            try PlaylistFile.write(playlist.tracks, to: savedPlaylistURL)
            savedRevision = playlist.revision
        } catch {
            showFlash("재생목록을 저장하지 못함: \(error.localizedDescription)", seconds: 5)
        }
    }

    private func saveCurrentIndex() {
        let i = playlist.currentIndex ?? playlist.resumeIndex ?? 0
        if defaults.integer(forKey: "currentIndex") != i { defaults.set(i, forKey: "currentIndex") }
    }

    func save() {
        savePlaylist()
        saveCurrentIndex()
        defaults.set(theme.name, forKey: "theme")
    }

    func setTheme(_ t: Theme) {
        theme = t
        defaults.set(t.name, forKey: "theme")
    }
}
