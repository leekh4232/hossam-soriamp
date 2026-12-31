import AppKit

final class AppDelegate: NSObject, NSApplicationDelegate {
    private var pendingOpen: [URL] = []
    private var launched = false
    private var lastOpen = Date.distantPast

    /// 앱이 이미 켜져 있으면 열 파일만 넘기고 끝냄. 설정·재생목록·출력 장치·제어 소켓을 만지기 전에 가려냄
    func applicationDidFinishLaunching(_ notification: Notification) {
        // 터미널에서 실행 인자로 준 파일·주소: SoriAmp <파일|유튜브 주소|라디오 주소>...
        let args = CommandLine.arguments.dropFirst().filter { !$0.hasPrefix("-") }
        pendingOpen += args.compactMap { a in
            a.hasPrefix("http://") || a.hasPrefix("https://") ? URL(string: a) : URL(fileURLWithPath: a)
        }
        if hasLock {
            startUnlessOld()
            return
        }
        let urls = pendingOpen
        DispatchQueue.global(qos: .userInitiated).async {
            if SingleInstance.handOff(urls) { exit(0) }
            DispatchQueue.main.async { self.startUnlessOld() }
        }
    }

    private func startUnlessOld() {
        if let old = SingleInstance.oldVersion() {
            SingleInstance.handOff(pendingOpen, toOld: old) { exit(0) }
        } else {
            start()
        }
    }

    private func start() {
        let dataFailure = AppData.prepare()
        _ = SingleInstance.acquire()  // 자료를 옮겨 온 새 폴더도 잠금
        NSApp.setActivationPolicy(.regular)
        AppFonts.register()
        let bar = Menus.buildMainMenu()
        Menus.attachRefresher(bar)
        NSApp.mainMenu = bar
        Tools.removeStaleTempDirs()
        OutputDevice.recover()
        PlayerController.shared.restore()
        WindowManager.shared.setup()
        NowPlaying.shared.setup()
        StatusItem.shared.setup()
        ControlServer.start()  // MCP 서버(SoriAmp mcp)가 붙는 제어 소켓
        launched = true
        if !pendingOpen.isEmpty {
            play(pendingOpen)
            pendingOpen = []
        }
        NSApp.activate(ignoringOtherApps: true)
        if let dataFailure {
            PlayerController.shared.showFlash("자료 폴더를 준비하지 못해 쓰던 폴더를 그대로 씀: \(dataFailure)", seconds: 10)
        }
        DispatchQueue.global(qos: .utility).async { McpRegistry.carryOver() }
        AppUpdater.checkOnLaunch()
        // yt-dlp·deno를 하루 한 번 최신으로 맞춤
        ToolUpdater.checkOnLaunch { report in
            if !report.updated.isEmpty {
                PlayerController.shared.showFlash("업데이트함: " + report.updated.joined(separator: ", "), seconds: 4)
            }
        }
    }

    /// 목록을 바꿔 재생함. 여러 번에 나뉘어 잇달아 들어온 파일은 앞의 것을 지우지 않고 뒤에 붙임
    private func play(_ urls: [URL]) {
        PlayerController.shared.add(urls, replace: Date().timeIntervalSince(lastOpen) > 2)
        lastOpen = Date()
    }

    /// 두 번째로 켠 SoriAmp가 넘긴 것: 파일을 열고 창을 앞으로 가져옴
    func activate(_ urls: [URL]) {
        if !urls.isEmpty { play(urls) }
        WindowManager.shared.bringAllToFront()
        NSApp.activate(ignoringOtherApps: true)
    }

    /// Finder에서 파일을 끌어 아이콘에 놓거나 "다음으로 열기"로 열었을 때
    func application(_ application: NSApplication, open urls: [URL]) {
        if launched {
            play(urls)
            if WindowManager.shared.inTray { WindowManager.shared.bringAllToFront() }
        } else {
            pendingOpen += urls
        }
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        if launched { WindowManager.shared.bringAllToFront() }
        return true
    }

    func applicationWillTerminate(_ notification: Notification) {
        guard launched else { return }  // 두 번째 실행이 저장된 설정을 덮어쓰지 않게
        PlayerController.shared.engine.stop()
        PlayerController.shared.engine.discardPrepared()
        PlayerController.shared.save()
        WindowManager.shared.save()
        StatusItem.shared.remove()
        Downloads.shared.stopForQuit()
        Tools.shutDown()
        ControlServer.stop()
        // 바꿔 둔 출력 장치 샘플레이트를 원래대로
        OutputDevice.restoreOriginal()
        OutputDevice.releaseHog()
    }
}

// SoriAmp mcp: AI 에이전트가 띄우는 MCP 서버로만 돌고 창은 띄우지 않음
if CommandLine.arguments.count > 1 && CommandLine.arguments[1] == "mcp" {
    exit(McpServer.run())
}

// kill·Ctrl+C로 끝내도 정상 종료 절차(출력 장치 샘플레이트 복구, 재생목록 저장)를 밟게 함
var signalSources: [DispatchSourceSignal] = []
for sig in [SIGTERM, SIGINT, SIGHUP] {
    signal(sig, SIG_IGN)
    let src = DispatchSource.makeSignalSource(signal: sig, queue: .main)
    src.setEventHandler { NSApp.terminate(nil) }
    src.resume()
    signalSources.append(src)
}

let hasLock = SingleInstance.acquire()
let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
app.setActivationPolicy(hasLock ? .regular : .accessory)  // 두 번째 실행은 Dock에 나오지 않음
app.run()
