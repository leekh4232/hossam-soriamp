import AppKit
import MediaPlayer
import SoriAmpCore

/// 키보드 재생 키, AirPods, 제어 센터의 "지금 재생 중"과 연결
final class NowPlaying {
    static let shared = NowPlaying()

    private var lastSignature = ""

    func setup() {
        let cc = MPRemoteCommandCenter.shared()
        let c = PlayerController.shared
        func on(_ cmd: MPRemoteCommand, _ f: @escaping () -> Void) {
            cmd.isEnabled = true
            cmd.addTarget { _ in f(); return .success }
        }
        on(cc.playCommand) { if !c.wantsPlaying { c.play() } }
        on(cc.pauseCommand) { if c.wantsPlaying { c.pause() } }
        on(cc.togglePlayPauseCommand) { c.togglePlayPause() }
        on(cc.stopCommand) { c.stop() }
        on(cc.nextTrackCommand) { c.next() }
        on(cc.previousTrackCommand) { c.previous() }
        cc.changePlaybackPositionCommand.isEnabled = true
        cc.changePlaybackPositionCommand.addTarget { e in
            guard let e = e as? MPChangePlaybackPositionCommandEvent, c.engine.canSeek else { return .commandFailed }
            c.seek(to: e.positionTime)
            return .success
        }
    }

    /// 상태가 바뀌었을 때만 알림. 볼륨을 움직일 때처럼 자주 불려도 같은 내용이면 건너뜀
    /// force는 탐색처럼 재생 위치만 바뀐 경우에 씀
    func refresh(force: Bool = false) {
        let c = PlayerController.shared
        let center = MPNowPlayingInfoCenter.default()
        guard let t = c.currentTrack, c.engine.hasSource || c.isOpening else {
            if lastSignature != "none" {
                center.nowPlayingInfo = nil
                center.playbackState = .stopped
                lastSignature = "none"
            }
            return
        }
        let title = t.source == .radio ? (c.streamTitle ?? t.displayTitle) : (t.title ?? t.fileName)
        let state: MPNowPlayingPlaybackState = c.wantsPlaying ? .playing : (c.isPaused ? .paused : .stopped)
        let art = c.artwork.map { ObjectIdentifier($0).hashValue } ?? 0
        let sig = "\(t.id)|\(title)|\(t.artist ?? "")|\(state.rawValue)|\(c.duration)|\(art)"
        guard force || sig != lastSignature else { return }
        lastSignature = sig

        var info: [String: Any] = [
            MPMediaItemPropertyTitle: title,
            MPNowPlayingInfoPropertyElapsedPlaybackTime: c.currentTime,
            MPNowPlayingInfoPropertyPlaybackRate: c.isPlaying ? 1.0 : 0.0,
            MPNowPlayingInfoPropertyIsLiveStream: t.source == .radio,
            MPNowPlayingInfoPropertyMediaType: MPNowPlayingInfoMediaType.audio.rawValue,
        ]
        if t.source == .radio { info[MPMediaItemPropertyArtist] = t.displayTitle } else if let a = t.artist { info[MPMediaItemPropertyArtist] = a }
        if let a = t.album { info[MPMediaItemPropertyAlbumTitle] = a }
        if c.duration > 0 { info[MPMediaItemPropertyPlaybackDuration] = c.duration }
        if let img = c.artwork {
            info[MPMediaItemPropertyArtwork] = MPMediaItemArtwork(boundsSize: img.size) { _ in img }
        }
        center.nowPlayingInfo = info
        center.playbackState = state
    }
}
