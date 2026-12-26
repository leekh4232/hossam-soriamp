import AVFoundation
import SoriAmpCore

/// 재생 엔진: 플레이어 → 10밴드 EQ → 믹서 → 출력
/// 내부 처리는 모두 32비트 부동소수점이고, EQ를 끄면 EQ 단계는 신호를 그대로 통과시킴
final class AudioEngine {
    enum State {
        case stopped
        case playing
        case paused
    }

    private(set) var state: State = .stopped
    private let engine = AVAudioEngine()
    private let player = AVAudioPlayerNode()
    private let eq = AVAudioUnitEQ(numberOfBands: 10)
    private var graphFormat: AVAudioFormat?

    private var file: AVAudioFile?
    private var stream: StreamDecoder?
    /// 다음 곡을 위해 미리 띄워 둔 스트림
    private var prepared: StreamDecoder?
    private var streamURL: URL?
    private var streamEnded = false
    /// 곡이 영상의 한 챕터이면 영상에서 시작하는 시각(초)과 끝에서 자르는 장치. 그 밖의 시각은 모두 챕터 기준임
    private var streamStart: Double = 0
    private var cutsAtEnd = false
    private var cut: ChapterCut?
    private var position = PlayPosition()
    /// 지금 곡에서 예약한 프레임 수
    private var segmentFrames: AVAudioFramePosition = 0
    /// 갭리스로 이어 붙여 둔 다음 곡
    private var nextFile: AVAudioFile?
    private var boundDevice: AudioDeviceID?
    private var generation = 0
    private var ignoreConfigChangeUntil = Date.distantPast

    private(set) var duration: Double = 0
    private(set) var sourceSampleRate: Double = 0
    private(set) var sourceChannels = 0
    private(set) var sourceBitDepth = 0
    private(set) var isLive = false

    var hasSource: Bool { file != nil || streamURL != nil }
    var canSeek: Bool { file != nil || (streamURL != nil && !isLive && duration > 0) }

    /// 곡이 끝까지 재생됨
    var onFinish: (() -> Void)?
    /// 갭리스로 이어 붙인 다음 곡이 시작됨
    var onAdvance: (() -> Void)?
    var onStreamTitle: ((String) -> Void)?
    var onError: ((String) -> Void)?
    /// 스트림의 첫 소리를 출력에 넘김. 주소를 연 때와 미리 띄워 둔 스트림인지를 함께 넘김
    var onStreamStarted: ((_ connectedAt: Date?, _ prepared: Bool) -> Void)?
    /// 재생하려던 스트림이 소리를 하나도 내지 못하고 끝남. 열려던 위치(초)를 함께 넘김
    var onOpenFailed: ((_ message: String, _ position: Double) -> Void)?
    /// 인터넷 곡이 끝나기 전에 연결이 끊김. 받아 둔 소리를 다 재생한 위치(초)를 넘김
    var onInterrupted: ((_ position: Double) -> Void)?

    /// 출력 장치 샘플레이트를 곡에 맞출지(설정)
    var matchDeviceRate = true
    /// 출력 장치를 독점할지(설정)
    var exclusive = false

    private var userVolume: Float = 1
    /// 음량 평준화 값(1 이하)
    private var gainFactor: Float = 1
    /// 취침 타이머가 소리를 줄일 때 쓰는 값(0~1)
    private var fadeFactor: Float = 1

    private let visLock = NSLock()
    private var visSamples = [Float](repeating: 0, count: 1024)

    init() {
        engine.attach(player)
        engine.attach(eq)
        for (i, band) in eq.bands.enumerated() {
            band.filterType = .parametric
            band.frequency = Float(EQPreset.frequencies[i])
            band.bandwidth = 1.0
            band.gain = 0
            band.bypass = false
        }
        connectGraph(AVAudioFormat(standardFormatWithSampleRate: 44100, channels: 2)!)
        NotificationCenter.default.addObserver(forName: .AVAudioEngineConfigurationChange, object: engine,
                                               queue: .main) { [weak self] _ in self?.handleConfigurationChange() }
        watchDevices()
    }

    /// 장치를 직접 고정한 뒤에는 시스템 기본 출력이 바뀌어도 엔진이 따라가지 않으므로 따로 지켜봄
    /// 고른 장치가 빠졌다가 다시 꽂히면 그 장치로 돌아감
    private func watchDevices() {
        func watch(_ selector: AudioObjectPropertySelector, _ needsRebuild: @escaping (AudioEngine) -> Bool) {
            var addr = AudioObjectPropertyAddress(mSelector: selector, mScope: kAudioObjectPropertyScopeGlobal,
                                                  mElement: kAudioObjectPropertyElementMain)
            AudioObjectAddPropertyListenerBlock(AudioObjectID(kAudioObjectSystemObject), &addr, .main) { [weak self] _, _ in
                if let self, needsRebuild(self) { self.rebuildOutput() }
            }
        }
        watch(kAudioHardwarePropertyDefaultOutputDevice) {
            OutputDevice.selectedUID == nil && OutputDevice.hoggedDevice == nil && $0.boundDevice != nil
                && $0.boundDevice != OutputDevice.defaultDevice
        }
        watch(kAudioHardwarePropertyDevices) {
            OutputDevice.selectedUID != nil && $0.boundDevice != OutputDevice.target
        }
    }

    // MARK: 그래프

    private func connectGraph(_ f: AVAudioFormat) {
        eq.removeTap(onBus: 0)
        engine.disconnectNodeOutput(player)
        engine.disconnectNodeOutput(eq)
        engine.connect(player, to: eq, format: f)
        engine.connect(eq, to: engine.mainMixerNode, format: f)
        engine.connect(engine.mainMixerNode, to: engine.outputNode, format: nil)
        // 시각화용 복사본. 소리에는 영향 없음
        eq.installTap(onBus: 0, bufferSize: 1024, format: nil) { [weak self] buf, _ in self?.capture(buf) }
        graphFormat = f
    }

    /// 곡 형식에 맞게 그래프와 출력 장치 샘플레이트를 맞춤
    private func prepare(for f: AVAudioFormat) {
        let wantRate = matchDeviceRate && abs(OutputDevice.currentRate - f.sampleRate) >= 0.5
            && OutputDevice.supports(f.sampleRate)
        if let g = graphFormat, g.sampleRate == f.sampleRate, g.channelCount == f.channelCount, !wantRate {
            startEngine()
            return
        }
        ignoreConfigChangeUntil = Date().addingTimeInterval(1.5)
        engine.stop()
        if wantRate { OutputDevice.setRate(f.sampleRate) }
        connectGraph(f)
        startEngine()
    }

    /// 엔진을 켤 수 없으면 false
    @discardableResult
    private func startEngine() -> Bool {
        guard !engine.isRunning else { return true }
        if bindDevice(), let g = graphFormat { connectGraph(g) }
        engine.prepare()
        do {
            try engine.start()
        } catch {
            onError?("오디오 출력 장치를 열 수 없음: \(error.localizedDescription)")
        }
        return engine.isRunning
    }

    /// 고른 출력 장치로 엔진을 연결하고 독점 모드를 맞춤. 장치를 바꿨으면 true. 엔진이 멈춘 상태에서 부름
    private func bindDevice() -> Bool {
        guard let dev = OutputDevice.target else { return false }
        var changed = false
        // 시스템 기본 출력을 쓰고 한 번도 고정한 적이 없으면 엔진이 알아서 따라가게 둠
        // 독점할 때는 기본 출력이 옮겨 가도 따라가지 않게 장치를 고정함
        // 엔진을 다시 켜면 고정을 놓고 기본 출력으로 돌아갈 때가 있어 엔진이 실제로 쓰는 장치와 비교함
        if (OutputDevice.selectedUID != nil || boundDevice != nil || exclusive)
            && engine.outputNode.auAudioUnit.deviceID != dev {
            do {
                try engine.outputNode.auAudioUnit.setDeviceID(dev)
                boundDevice = dev
                changed = true
            } catch {
                onError?("출력 장치를 바꿀 수 없음: \(error.localizedDescription)")
            }
        }
        if exclusive {
            // 엔진이 실제로 소리를 내는 장치를 독점함
            let actual = engine.outputNode.auAudioUnit.deviceID
            if !OutputDevice.hog(actual != 0 ? actual : dev) { onError?("다른 앱이 장치를 독점하고 있어 독점 모드를 쓸 수 없음") }
        } else {
            OutputDevice.releaseHog()
        }
        return changed
    }

    /// 출력 장치나 독점 모드를 바꾼 뒤 엔진을 다시 세움
    func rebuildOutput() {
        ignoreConfigChangeUntil = Date().addingTimeInterval(1.5)
        rebuild()
    }

    /// 헤드폰 연결 같은 장치 변경 뒤에 엔진을 다시 세우고 같은 위치에서 이어 재생
    private func handleConfigurationChange() {
        let wait = ignoreConfigChangeUntil.timeIntervalSinceNow
        guard wait > 0 else { rebuild(); return }
        // 스스로 장치를 바꾼 직후의 알림은 넘기되, 그사이 장치가 정말 빠져 엔진이 멈췄으면 다시 세움
        DispatchQueue.main.asyncAfter(deadline: .now() + wait) { [weak self] in
            if let self, self.state == .playing, !self.engine.isRunning { self.rebuild() }
        }
    }

    private func rebuild() {
        let t = currentTime
        let was = state
        engine.stop()
        if let g = graphFormat {
            if matchDeviceRate { OutputDevice.setRate(g.sampleRate) }
            connectGraph(g)
        }
        startEngine()
        guard was != .stopped, hasSource else { return }
        restart(at: t, play: was == .playing)
    }

    // MARK: 불러오기

    /// macOS는 열기에 성공하고도 풀지는 못하는 파일이 있음. 그대로 재생하면 곧바로 끝난 곡이 되므로 앞부분을 읽어 봄
    private static func open(_ url: URL) throws -> AVAudioFile {
        let f = try AVAudioFile(forReading: url)
        if f.length > 0, let probe = AVAudioPCMBuffer(pcmFormat: f.processingFormat, frameCapacity: 1) {
            try f.read(into: probe)
            f.framePosition = 0
        }
        return f
    }

    func loadFile(_ url: URL) throws {
        stop()
        let f = try Self.open(url)
        file = f
        stream = nil
        streamURL = nil
        isLive = false
        let rate = f.processingFormat.sampleRate
        duration = Double(f.length) / rate
        sourceSampleRate = f.fileFormat.sampleRate
        sourceChannels = Int(f.fileFormat.channelCount)
        sourceBitDepth = Int(f.fileFormat.streamDescription.pointee.mBitsPerChannel)
        prepare(for: f.processingFormat)
    }

    /// 인터넷 주소. live이면 라디오처럼 끝이 없고 탐색할 수 없음
    /// start는 영상에서 이 곡이 시작하는 시각(초)이고, cutsAtEnd이면 duration만큼만 재생함
    func loadStream(_ url: URL, sampleRate: Double, channels: Int, duration: Double?, live: Bool,
                    start: Double = 0, cutsAtEnd: Bool = false) {
        stop()
        streamStart = start
        self.cutsAtEnd = cutsAtEnd && duration != nil
        file = nil
        streamURL = url
        isLive = live
        self.duration = duration ?? 0
        sourceSampleRate = sampleRate
        sourceChannels = channels
        sourceBitDepth = 0
        prepare(for: AVAudioFormat(standardFormatWithSampleRate: sampleRate, channels: 2)!)
    }

    /// 다음에 열 주소에 미리 연결해 앞부분을 풀어 둠. 이미 해 두었으면 그대로 둠. 열지 못했으면 false
    func prepareStream(_ url: URL, sampleRate: Double, start: Double) -> Bool {
        // 오래 세워 둔 연결은 끊겼을 수 있어 새로 띄움
        if let p = prepared, p.url == url, p.startAt == start, Date().timeIntervalSince(p.createdAt) < 600 { return !p.failed }
        discardPrepared()
        let dec = StreamDecoder(url: url, sampleRate: sampleRate, startAt: start)
        do { try dec.start(holding: true) } catch { return false }
        prepared = dec
        return true
    }

    func discardPrepared() {
        prepared?.stop()
        prepared = nil
    }

    /// 미리 띄워 둔 스트림이 지금 열 것과 같으면 꺼내 줌
    private func takePrepared(_ url: URL, rate: Double, at t: Double) -> StreamDecoder? {
        guard let p = prepared, p.url == url, p.format.sampleRate == rate, p.startAt == t, !p.failed else { return nil }
        prepared = nil
        return p
    }

    func unload() {
        discardPrepared()
        close()
    }

    /// 지금 곡을 닫음. 미리 띄워 둔 다음 스트림은 남김
    func close() {
        stop()
        file = nil
        streamURL = nil
        duration = 0
        sourceSampleRate = 0
        sourceChannels = 0
    }

    // MARK: 재생 조작

    func play() {
        guard hasSource else { return }
        switch state {
        case .paused:
            if streamURL != nil && streamEnded || !engine.isRunning {
                restart(at: currentTime, play: true)
            } else {
                player.play()
                state = .playing
            }
        case .playing:
            restart(at: 0, play: true)  // Winamp처럼 재생 중에 누르면 처음부터
        case .stopped:
            restart(at: position.start, play: true)
        }
    }

    func pause() {
        switch state {
        case .playing:
            _ = currentTime  // 멈추면 플레이어가 시각을 알려 주지 않으므로 지금 위치를 적어 둠
            player.pause()
            state = .paused
        case .paused:
            play()
        case .stopped:
            break
        }
    }

    /// 불러만 둔 곡을 지금 위치에서 일시정지한 상태로 만듦
    func standBy() {
        guard hasSource, state == .stopped else { return }
        restart(at: position.start, play: false)
    }

    func stop() {
        generation += 1
        stream?.stop()
        stream = nil
        cut = nil
        nextFile = nil
        player.stop()
        state = .stopped
        position.begin(at: 0)
        clearVis()
    }

    func seek(to t: Double) {
        guard canSeek else { return }
        let target = max(0, min(t, max(0, duration - 0.05)))
        if state == .stopped {
            position.begin(at: target)
            return
        }
        restart(at: target, play: state == .playing)
    }

    private func restart(at t: Double, play: Bool) {
        generation += 1
        let gen = generation
        stream?.stop()
        stream = nil
        nextFile = nil
        player.stop()
        position.begin(at: t)
        guard startEngine() else { state = .stopped; return }
        state = play ? .playing : .paused

        if let file {
            let rate = file.processingFormat.sampleRate
            let frame = AVAudioFramePosition(t * rate)
            let remaining = file.length - frame
            guard remaining > 0 else {
                DispatchQueue.main.async { [weak self] in self?.finished(gen) }
                return
            }
            segmentFrames = remaining
            // 한 번에 예약할 수 있는 길이가 32비트까지라 하루가 넘는 파일은 나누어 예약함
            var from = frame
            while file.length - from > Self.maxSegment {
                player.scheduleSegment(file, startingFrame: from, frameCount: AVAudioFrameCount(Self.maxSegment), at: nil)
                from += Self.maxSegment
            }
            player.scheduleSegment(file, startingFrame: from, frameCount: AVAudioFrameCount(file.length - from), at: nil,
                                   completionCallbackType: .dataPlayedBack) { [weak self] _ in
                DispatchQueue.main.async { self?.segmentDone(gen) }
            }
            if play { player.play() }
        } else if let url = streamURL {
            startStream(url, at: t, gen: gen, play: play)
        }
    }

    private static let maxSegment: AVAudioFramePosition = 1 << 30

    private func startStream(_ url: URL, at t: Double, gen: Int, play: Bool) {
        guard let rate = graphFormat?.sampleRate else { return }
        let from = isLive ? 0 : streamStart + t
        let ready = takePrepared(url, rate: rate, at: from)
        let dec = ready ?? StreamDecoder(url: url, sampleRate: rate, startAt: from)
        let cut = cutsAtEnd ? ChapterCut(seconds: duration - t, rate: rate) : nil
        self.cut = cut
        segmentFrames = AVAudioFramePosition(((duration - t) * rate).rounded())
        streamEnded = false
        var started = false
        var pending = 0
        var delivered = 0
        let pendingLock = NSLock()

        // 받아 둔 소리를 다 재생함. 끝까지 받지 못했으면 끊긴 것으로 알림
        let drained = { [weak self] in
            guard let self else { return }
            pendingLock.lock(); let reached = from + Double(delivered) / rate; pendingLock.unlock()
            if self.isLive {
                self.onError?("방송 연결이 끊어짐")
                self.stop()
            } else if !url.isFileURL, self.duration > 0, self.streamStart + self.duration - reached > 3 {
                let position = max(0, reached - self.streamStart)
                self.stop()
                self.onInterrupted?(position)
            } else {
                self.finished(gen)
            }
        }

        let schedule = { [weak self, weak dec] (buf: AVAudioPCMBuffer, edge: ChapterCut.Edge) in
            guard let self else { return }
            let frames = Int(buf.frameLength)
            pendingLock.lock(); pending += 1; delivered += frames; pendingLock.unlock()
            if edge == .last {
                // 챕터가 끝나면 영상이 남았어도 더 받지 않음. 이 조각이 다 재생되면 곡이 끝남
                DispatchQueue.main.async {
                    dec?.stop()
                    if self.generation == gen { self.streamEnded = true }
                }
            }
            self.player.scheduleBuffer(buf, at: nil, options: [], completionCallbackType: .dataPlayedBack) { _ in
                dec?.bufferPlayed(frames: frames)
                pendingLock.lock(); pending -= 1; let left = pending; pendingLock.unlock()
                DispatchQueue.main.async {
                    if edge == .continues { self.chapterDone(gen) }
                    if self.generation == gen, self.streamEnded, left == 0 { drained() }
                }
            }
            if !started {
                started = true
                // 첫 소리가 준비된 뒤에 재생을 시작해야 시간 표시가 앞서 나가지 않음
                DispatchQueue.main.async {
                    guard self.generation == gen, self.state == .playing else { return }
                    self.player.play()
                    self.onStreamStarted?(dec?.connectedAt, ready != nil)
                }
            }
        }
        dec.onBuffer = { buf in
            guard let cut else { schedule(buf, .inside); return }
            let parts = cut.split(Int(buf.frameLength))
            if parts.count == 1, parts[0].frames == Int(buf.frameLength) { schedule(buf, parts[0].edge); return }
            var from = 0
            for p in parts {
                if let piece = Self.slice(buf, from: from, frames: p.frames) { schedule(piece, p.edge) }
                from += p.frames
            }
        }
        dec.onEnd = { [weak self] error in
            DispatchQueue.main.async {
                guard let self, self.generation == gen else { return }
                self.streamEnded = true
                pendingLock.lock(); let left = pending; pendingLock.unlock()
                if left == 0 {
                    if !started {
                        let message = error.map { "재생할 수 없음: \($0)" } ?? "스트림을 열 수 없음"
                        let wasPlaying = self.state == .playing
                        self.stop()
                        if wasPlaying { self.onOpenFailed?(message, t) } else { self.onError?(message) }
                    } else {
                        drained()
                    }
                }
            }
        }
        dec.onTitle = { [weak self] title in
            DispatchQueue.main.async {
                guard let self, self.generation == gen else { return }
                self.onStreamTitle?(title)
            }
        }
        do {
            if ready == nil { try dec.start() } else { dec.release() }
            stream = dec
        } catch {
            onError?(error.localizedDescription)
            stop()
        }
        _ = play
    }

    private static func slice(_ buf: AVAudioPCMBuffer, from: Int, frames: Int) -> AVAudioPCMBuffer? {
        guard let piece = AVAudioPCMBuffer(pcmFormat: buf.format, frameCapacity: AVAudioFrameCount(frames)),
              let src = buf.floatChannelData, let dst = piece.floatChannelData else { return nil }
        piece.frameLength = AVAudioFrameCount(frames)
        for c in 0..<Int(buf.format.channelCount) { dst[c].update(from: src[c] + from, count: frames) }
        return piece
    }

    /// 지금 챕터가 끝나면 연결을 끊지 않고 같은 영상의 다음 챕터로 이어 가게 함(nil이면 챕터 끝에서 멈춤)
    /// 이미 다음 챕터의 소리를 넘겼거나 챕터를 재생하고 있지 않으면 false
    func queueChapter(_ next: ChapterCut.Next?) -> Bool { cut?.queue(next) ?? false }

    /// 이어 붙인 챕터의 소리가 나기 시작함
    private func chapterDone(_ gen: Int) {
        guard gen == generation, let next = cut?.takeCrossed() else { return }
        position.advance(by: segmentFrames)
        segmentFrames = AVAudioFramePosition((next.duration * (graphFormat?.sampleRate ?? sourceSampleRate)).rounded())
        streamStart = next.start
        duration = next.duration
        onAdvance?()
    }

    private func finished(_ gen: Int) {
        guard gen == generation else { return }
        stop()
        onFinish?()
    }

    // MARK: 갭리스

    var hasQueuedNext: Bool { nextFile != nil }

    /// 지금 곡 바로 뒤에 다음 파일을 이어 붙여 곡 사이가 끊기지 않게 함
    /// 형식(샘플레이트·채널)이 지금 곡과 같아야 하며, 다르면 false를 돌려주고 평소처럼 곡이 끝난 뒤 새로 엶
    func queueNext(_ url: URL) -> Bool {
        guard state != .stopped, let cur = file, nextFile == nil,
              let f = try? Self.open(url),
              f.processingFormat.sampleRate == cur.processingFormat.sampleRate,
              f.processingFormat.channelCount == cur.processingFormat.channelCount,
              f.length > 0 else { return false }
        let gen = generation
        player.scheduleFile(f, at: nil, completionCallbackType: .dataPlayedBack) { [weak self] _ in
            DispatchQueue.main.async { self?.segmentDone(gen) }
        }
        nextFile = f
        return true
    }

    /// 예약한 구간 하나가 다 재생됨. 이어 붙인 곡이 있으면 그 곡으로 넘어감
    private func segmentDone(_ gen: Int) {
        guard gen == generation else { return }
        guard let next = nextFile else { finished(gen); return }
        nextFile = nil
        file = next
        position.advance(by: segmentFrames)
        segmentFrames = next.length
        duration = Double(next.length) / next.processingFormat.sampleRate
        sourceSampleRate = next.fileFormat.sampleRate
        sourceChannels = Int(next.fileFormat.channelCount)
        sourceBitDepth = Int(next.fileFormat.streamDescription.pointee.mBitsPerChannel)
        onAdvance?()
    }

    var currentTime: Double {
        guard hasSource else { return 0 }
        let played = state == .playing ? player.lastRenderTime.flatMap(player.playerTime(forNodeTime:)) : nil
        return position.now(sampleTime: played?.sampleTime, rate: played?.sampleRate ?? 0, duration: duration)
    }

    // MARK: 소리 조절

    /// 0~1. 1이면 신호를 그대로 보냄
    func setVolume(_ v: Double) {
        userVolume = Float(max(0, min(1, v)))
        applyVolume()
    }

    /// 음량 평준화 값. 1이면 손대지 않음
    func setGain(_ g: Double) {
        gainFactor = Float(max(0, min(1, g)))
        applyVolume()
    }

    func setFade(_ f: Double) {
        fadeFactor = Float(max(0, min(1, f)))
        applyVolume()
    }

    private func applyVolume() { player.volume = userVolume * gainFactor * fadeFactor }

    /// -1(왼쪽) ~ 1(오른쪽)
    func setBalance(_ b: Double) { player.pan = Float(max(-1, min(1, b))) }

    func setEQ(enabled: Bool, preamp: Double, bands: [Double]) {
        eq.bypass = !enabled
        eq.globalGain = Float(preamp)
        for (i, g) in bands.prefix(10).enumerated() { eq.bands[i].gain = Float(g) }
    }

    // MARK: 시각화

    private func capture(_ buf: AVAudioPCMBuffer) {
        guard let ch = buf.floatChannelData else { return }
        let n = Int(buf.frameLength)
        let chans = Int(buf.format.channelCount)
        guard n > 0, chans > 0 else { return }
        var mono = [Float](repeating: 0, count: n)
        for c in 0..<chans {
            let p = ch[c]
            for i in 0..<n { mono[i] += p[i] }
        }
        let k = 1 / Float(chans)
        for i in 0..<n { mono[i] *= k }
        visLock.lock()
        visSamples = mono
        visLock.unlock()
    }

    private func clearVis() {
        visLock.lock()
        visSamples = [Float](repeating: 0, count: 1024)
        visLock.unlock()
    }

    /// 최근 출력 신호와 그 샘플레이트
    func visSnapshot() -> (samples: [Float], rate: Double) {
        visLock.lock(); defer { visLock.unlock() }
        let s = state == .playing ? visSamples : [Float](repeating: 0, count: 1024)
        return (s, graphFormat?.sampleRate ?? 44100)
    }

    var outputRate: Double { OutputDevice.currentRate }
}
