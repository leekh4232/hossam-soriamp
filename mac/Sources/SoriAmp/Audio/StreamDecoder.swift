import AVFoundation
import Foundation
import SoriAmpCore

/// ffmpeg로 인터넷 주소(라디오, 유튜브 오디오)를 풀어 32비트 부동소수점 PCM 버퍼로 넘김
/// 샘플레이트는 원본 그대로 두고(-ar을 쓰지 않음) 채널만 스테레오로 맞춤
final class StreamDecoder {
    let format: AVAudioFormat
    let url: URL
    let createdAt = Date()
    let startAt: Double
    private var process: Process?
    private let lock = NSLock()
    private var _stopped = false
    private var _queuedFrames = 0
    private var _connectedAt: Date?
    /// 미리 띄운 동안 푼 소리를 넘기지 않고 모아 둠. deliverLock으로 순서를 지킴
    private let deliverLock = NSLock()
    private var holding = false
    private var held: [AVAudioPCMBuffer] = []
    private var ended = false
    private var endError: String?

    /// 백그라운드 스레드에서 불림
    var onBuffer: ((AVAudioPCMBuffer) -> Void)?
    /// 스트림이 끝나거나 끊김. 백그라운드 스레드에서 불림
    var onEnd: ((_ error: String?) -> Void)?
    /// 라디오 방송국이 보내는 현재 곡 제목
    var onTitle: ((String) -> Void)?

    /// 미리 풀어 둘 최대 길이(초). 이보다 많이 쌓이면 읽기를 멈춰 ffmpeg가 기다리게 함
    private let maxAhead: Double = 6

    init(url: URL, sampleRate: Double, startAt: Double = 0) {
        self.url = url
        self.startAt = startAt
        format = AVAudioFormat(standardFormatWithSampleRate: sampleRate, channels: 2)!
    }

    private var stopped: Bool {
        lock.lock(); defer { lock.unlock() }
        return _stopped
    }

    /// ffmpeg가 주소를 열고 형식을 알아낸 때
    var connectedAt: Date? {
        lock.lock(); defer { lock.unlock() }
        return _connectedAt
    }

    func bufferPlayed(frames: Int) {
        lock.lock()
        _queuedFrames -= frames
        lock.unlock()
    }

    private var queuedSeconds: Double {
        lock.lock(); defer { lock.unlock() }
        return Double(_queuedFrames) / format.sampleRate
    }

    /// 미리 띄웠는데 소리를 하나도 받지 못하고 끝남
    var failed: Bool {
        deliverLock.lock(); defer { deliverLock.unlock() }
        return holding && ended && held.isEmpty
    }

    /// 모아 둔 소리를 넘기고 그 뒤로는 바로 넘김. onBuffer와 onEnd를 정한 뒤에 부름
    func release() {
        deliverLock.lock(); defer { deliverLock.unlock() }
        holding = false
        held.forEach { onBuffer?($0) }
        held = []
        if ended { onEnd?(endError) }
    }

    /// holding이면 release를 부를 때까지 앞부분(maxAhead)을 모아 둠
    func start(holding: Bool = false) throws {
        self.holding = holding
        guard let ffmpeg = Tools.path("ffmpeg") else {
            throw NSError(domain: "SoriAmp", code: 1, userInfo: [NSLocalizedDescriptionKey: "ffmpeg를 찾을 수 없음"])
        }
        // 방송 중에 바뀐 곡 제목은 verbose에서만 알려 줌
        var args = ["-nostdin", "-hide_banner", "-nostats", "-loglevel", "verbose"]
        if startAt > 0 { args += ["-ss", String(format: "%.3f", startAt)] }
        if !url.isFileURL {
            args += ["-reconnect", "1", "-reconnect_streamed", "1", "-reconnect_delay_max", "5",
                     // 소식 없이 끊긴 연결을 끝없이 기다리지 않게 함(마이크로초)
                     "-rw_timeout", "15000000"]
        }
        args += ["-i", url.isFileURL ? url.path : url.absoluteString, "-vn", "-ac", "2", "-f", "f32le", "-"]

        let p = Process()
        p.executableURL = URL(fileURLWithPath: ffmpeg)
        p.arguments = args
        let out = Pipe()
        let err = Pipe()
        p.standardOutput = out
        p.standardError = err
        p.standardInput = FileHandle.nullDevice
        try p.run()
        process = p

        var lastError = ""
        var partial = Data()
        err.fileHandleForReading.readabilityHandler = { [weak self] h in
            let d = h.availableData
            if d.isEmpty { h.readabilityHandler = nil; return }
            // 줄이 여러 번에 나뉘어 올 수 있으므로 끝까지 온 줄만 읽음
            partial.append(d)
            guard let end = partial.lastIndex(of: 0x0A) else { return }
            let lines = partial[..<end].split(separator: 0x0A)
            partial = Data(partial[(end + 1)...])
            for bytes in lines {
                let line = TextDecoding.decodeLegacy(Array(bytes))  // CP949로 보내는 방송국이 있음
                if line.hasPrefix("Input #0"), let self {
                    self.lock.lock()
                    self._connectedAt = Date()
                    self.lock.unlock()
                } else if let r = line.range(of: "StreamTitle") {
                    let rest = line[r.upperBound...]
                    if let colon = rest.firstIndex(of: ":") {
                        let title = rest[rest.index(after: colon)...].trimmingCharacters(in: .whitespaces)
                        if !title.isEmpty { self?.onTitle?(title) }
                    }
                } else if line.localizedCaseInsensitiveContains("error"), !line.contains(" decode errors") {  // 끝의 집계 줄은 뺌
                    lastError = line
                }
            }
        }

        let thread = Thread { [weak self] in
            self?.readLoop(out.fileHandleForReading)
            let msg = lastError.isEmpty ? nil : lastError
            if let self, !self.stopped { self.finish(msg) }
        }
        thread.qualityOfService = .userInitiated
        thread.start()
    }

    func stop() {
        lock.lock()
        _stopped = true
        lock.unlock()
        // 읽기를 멈춘 ffmpeg는 파이프 쓰기에서 막혀 SIGTERM(terminate)으로 끝나지 않고 계속 남으므로 바로 끝냄
        if let p = process, p.isRunning { kill(p.processIdentifier, SIGKILL) }
        process = nil
    }

    private func readLoop(_ fh: FileHandle) {
        let bytesPerFrame = 8  // 스테레오 Float32
        let chunkFrames = 4096
        var pending = Data()
        while !stopped {
            while queuedSeconds > maxAhead && !stopped { usleep(40_000) }
            let d = fh.availableData
            if d.isEmpty { break }
            pending.append(d)
            let whole = pending.count / (chunkFrames * bytesPerFrame) * chunkFrames
            if whole > 0 {
                emit(pending.prefix(whole * bytesPerFrame), frames: whole)
                pending = pending.subdata(in: (whole * bytesPerFrame)..<pending.count)
            }
        }
        let rest = pending.count / bytesPerFrame
        if rest > 0 && !stopped { emit(pending.prefix(rest * bytesPerFrame), frames: rest) }
    }

    private func emit(_ data: Data, frames: Int) {
        guard let buf = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: AVAudioFrameCount(frames)),
              let ch = buf.floatChannelData else { return }
        buf.frameLength = AVAudioFrameCount(frames)
        data.withUnsafeBytes { raw in
            let f = raw.bindMemory(to: Float.self)
            let l = ch[0], r = ch[1]
            for i in 0..<frames {
                l[i] = f[2 * i]
                r[i] = f[2 * i + 1]
            }
        }
        lock.lock()
        _queuedFrames += frames
        lock.unlock()
        deliverLock.lock(); defer { deliverLock.unlock() }
        if holding { held.append(buf) } else { onBuffer?(buf) }
    }

    private func finish(_ error: String?) {
        deliverLock.lock(); defer { deliverLock.unlock() }
        ended = true
        endError = error
        if !holding { onEnd?(error) }
    }
}
