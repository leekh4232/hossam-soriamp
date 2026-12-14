import AppKit

final class AppDelegate: NSObject, NSApplicationDelegate {
    private var pendingOpen: [URL] = []
    private var launched = false

    func applicationDidFinishLaunching(_ notification: Notification) {
        AppFonts.register()
        let bar = Menus.buildMainMenu()
        Menus.attachRefresher(bar)
        NSApp.mainMenu = bar
        PlayerController.shared.restore()
        WindowManager.shared.setup()
        NowPlaying.shared.setup()
        StatusItem.shared.setup()
        ControlServer.start()  // MCP 서버(SoriAmp mcp)가 붙는 제어 소켓
        launched = true
        // 터미널에서 실행 인자로 준 파일·주소: SoriAmp <파일|유튜브 주소|라디오 주소>...
        let args = CommandLine.arguments.dropFirst().filter { !$0.hasPrefix("-") }
        pendingOpen += args.compactMap { a in
            a.hasPrefix("http://") || a.hasPrefix("https://") ? URL(string: a) : URL(fileURLWithPath: a)
        }
        if !pendingOpen.isEmpty {
            PlayerController.shared.add(pendingOpen, replace: true)
            pendingOpen = []
        }
        NSApp.activate(ignoringOtherApps: true)
        AppUpdater.checkOnLaunch()
        // yt-dlp·deno를 하루 한 번 최신으로 맞춤
        ToolUpdater.checkOnLaunch { report in
            if !report.updated.isEmpty {
                PlayerController.shared.showFlash("업데이트함: " + report.updated.joined(separator: ", "), seconds: 4)
            }
        }
    }

    /// Finder에서 파일을 끌어 아이콘에 놓거나 "다음으로 열기"로 열었을 때
    func application(_ application: NSApplication, open urls: [URL]) {
        if launched {
            PlayerController.shared.add(urls, replace: true)
            if WindowManager.shared.inTray { WindowManager.shared.bringAllToFront() }
        } else {
            pendingOpen += urls
        }
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        WindowManager.shared.bringAllToFront()
        return true
    }

    func applicationWillTerminate(_ notification: Notification) {
        PlayerController.shared.engine.stop()
        PlayerController.shared.save()
        WindowManager.shared.save()
        StatusItem.shared.remove()
        Downloads.shared.stopForQuit()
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

let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
app.setActivationPolicy(.regular)
app.run()
