import AppKit

/// 같은 계정에서 앱이 하나만 돌게 함. 잠금을 못 잡은 쪽은 열 파일을 먼저 켜진 쪽에 넘기고 끝남
/// 잠금(flock)은 프로세스가 죽으면 저절로 풀리므로 파일이 남아도 다음 실행을 막지 않음
enum SingleInstance {
    private static var held: [String: Int32] = [:]

    /// 잠금을 잡으면 true. 0.5.6까지의 앱과도 함께 켜지지 않게 옛 폴더가 있으면 그쪽을 먼저 잡음
    static func acquire() -> Bool {
        let fm = FileManager.default
        if fm.fileExists(atPath: AppData.oldFolder.path), !lock(AppData.oldFolder) { return false }
        try? fm.createDirectory(at: AppData.folder, withIntermediateDirectories: true)
        return lock(AppData.folder)
    }

    /// 잠금 파일을 만들 수 없는 환경이면 막지 않고 켬
    private static func lock(_ folder: URL) -> Bool {
        let path = folder.appendingPathComponent("app.lock").path
        // O_CLOEXEC: yt-dlp 같은 자식이 잠금을 물려받으면 앱이 죽은 뒤에도 풀리지 않음
        let fd = held[path] ?? open(path, O_RDWR | O_CREAT | O_CLOEXEC, 0o600)
        if fd < 0 { return true }
        held[path] = fd
        return flock(fd, LOCK_EX | LOCK_NB) == 0 || errno != EWOULDBLOCK
    }

    /// 먼저 켜진 쪽의 창을 앞으로 부르고 urls를 넘김. 그쪽이 켜지거나 끝나는 중이면 최대 20초 기다림
    /// 기다리는 사이 그쪽이 끝나 잠금을 잡으면 false(이쪽이 앱으로 켜져야 함)
    static func handOff(_ urls: [URL]) -> Bool {
        let request = Json.text(["tool": "activate", "args": ["items": urls.map(\.absoluteString)]] as [String: Any]) + "\n"
        let until = Date().addingTimeInterval(20)
        // 방금 켜진 이쪽이 앞자리를 내줘야 먼저 켜진 쪽이 창을 앞으로 가져올 수 있음
        if let id = Bundle.main.bundleIdentifier {
            DispatchQueue.main.sync { NSApp.yieldActivation(toApplicationWithBundleIdentifier: id) }
        }
        while Date() < until {
            if acquire() { return false }
            if let c = ControlServer.connect() {
                defer { close(c) }
                // 멈춘 앱을 끝없이 기다리지 않게 함
                var limit = timeval(tv_sec: 20, tv_usec: 0)
                setsockopt(c, SOL_SOCKET, SO_RCVTIMEO, &limit, socklen_t(MemoryLayout<timeval>.size))
                Socket.write(c, request)
                if Socket.readLine(c) != nil { return true }
            }
            Thread.sleep(forTimeInterval: 0.2)
        }
        FileHandle.standardError.write(Data("이미 켜진 SoriAmp가 답하지 않음\n".utf8))
        return true
    }

    /// 잠금이 없던 옛 버전(0.2.x)이 켜져 있으면 그 앱. 새 버전은 Info.plist의 SoriAmpSingleInstance로 가려냄
    static func oldVersion() -> NSRunningApplication? {
        guard let id = Bundle.main.bundleIdentifier else { return nil }
        return NSRunningApplication.runningApplications(withBundleIdentifier: id).first { app in
            guard app.processIdentifier != getpid(), let url = app.bundleURL, let b = Bundle(url: url) else { return false }
            return b.object(forInfoDictionaryKey: "SoriAmpSingleInstance") == nil
        }
    }

    /// 옛 버전에는 제어 소켓이 없어 시스템에 부탁해 창을 부르고 파일을 넘김
    static func handOff(_ urls: [URL], toOld app: NSRunningApplication, done: @escaping () -> Void) {
        guard let bundle = app.bundleURL else { return done() }
        // 옛 버전은 스스로 앞으로 나오지 않으므로 이쪽에서 앞으로 보냄
        let finish = { _ = app.activate(options: .activateAllWindows); done() }
        let c = NSWorkspace.OpenConfiguration()
        if urls.isEmpty {
            NSWorkspace.shared.openApplication(at: bundle, configuration: c) { _, _ in finish() }
        } else {
            NSWorkspace.shared.open(urls, withApplicationAt: bundle, configuration: c) { _, _ in finish() }
        }
    }
}
