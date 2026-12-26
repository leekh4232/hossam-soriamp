import AppKit
import SoriAmpCore
import UniformTypeIdentifiers

/// 동작을 클로저로 받는 메뉴 항목
final class ActionItem: NSMenuItem {
    private let handler: () -> Void

    init(_ title: String, key: String = "", modifiers: NSEvent.ModifierFlags = [.command], checked: Bool = false,
         _ handler: @escaping () -> Void) {
        self.handler = handler
        super.init(title: title, action: #selector(run), keyEquivalent: key)
        keyEquivalentModifierMask = modifiers
        target = self
        state = checked ? .on : .off
    }

    required init(coder: NSCoder) { fatalError() }

    @objc private func run() { handler() }
}

enum Menus {
    private static var c: PlayerController { .shared }
    private static var wm: WindowManager { .shared }

    static func popUp(_ menu: NSMenu, in view: BaseView, at p: CGPoint) {
        menu.popUp(positioning: nil, at: NSPoint(x: p.x * view.scale, y: p.y * view.scale), in: view)
    }

    static func submenu(_ title: String, _ items: [NSMenuItem]) -> NSMenuItem {
        let item = NSMenuItem(title: title, action: nil, keyEquivalent: "")
        let m = NSMenu(title: title)
        items.forEach(m.addItem)
        item.submenu = m
        return item
    }

    // MARK: 메인 창 오른쪽 클릭·옵션 메뉴

    static func mainMenuItems() -> NSMenu {
        let m = NSMenu()
        m.addItem(ActionItem("Hossam SoriAmp 정보") { showAbout() })
        m.addItem(ActionItem("업데이트 확인…") { AppUpdater.check(userInitiated: true) })
        m.addItem(.separator())
        m.addItem(ActionItem("파일 열기…") { openFiles(replace: true) })
        m.addItem(ActionItem("폴더 열기…") { openFolder(replace: true) })
        m.addItem(ActionItem("주소 열기 (유튜브·라디오)…") { URLPanel.show() })
        m.addItem(ActionItem("라디오 찾기…") { RadioPanel.show() })
        m.addItem(.separator())
        m.addItem(ActionItem("이퀄라이저", checked: wm.isVisible(.eq)) { wm.toggleVisible(.eq) })
        m.addItem(ActionItem("재생목록", checked: wm.isVisible(.playlist)) { wm.toggleVisible(.playlist) })
        m.addItem(ActionItem("가사") { LyricsPanel.show() })
        m.addItem(.separator())
        m.addItem(submenu("테마", themeItems()))
        m.addItem(submenu("크기", scaleItems()))
        m.addItem(submenu("시각화", visItems()))
        m.addItem(.separator())
        m.addItem(submenu("재생", playbackItems()))
        m.addItem(submenu("출력 장치", outputItems()))
        m.addItem(ActionItem("항상 위에", checked: wm.alwaysOnTop) { wm.setAlwaysOnTop(!wm.alwaysOnTop) })
        m.addItem(ActionItem("AI 연결 (MCP 등록)…") { McpPanel.show() })
        m.addItem(ActionItem("환경설정…") { PreferencesWindow.show() })
        m.addItem(ActionItem("불편한 점 보내기…") { FeedbackPanel.show() })
        m.addItem(.separator())
        m.addItem(ActionItem("메뉴 막대로 숨기기") { wm.hideToTray() })
        m.addItem(ActionItem("종료") { NSApp.terminate(nil) })
        return m
    }

    // MARK: 메뉴 막대 아이콘 메뉴

    static func statusItems() -> [NSMenuItem] {
        var now = c.currentTrack?.displayTitle ?? "재생할 곡 없음"
        if now.count > 60 { now = String(now.prefix(59)) + "…" }
        let title = NSMenuItem(title: now, action: nil, keyEquivalent: "")
        title.isEnabled = false
        // 숨긴 상태에서도 새로 띄우는 창이 앞에 오게 함
        func front(_ show: @escaping () -> Void) -> () -> Void {
            { NSApp.activate(ignoringOtherApps: true); show() }
        }
        return [
            title,
            .separator(),
            c.wantsPlaying ? ActionItem("일시정지") { c.pause() } : ActionItem("재생") { c.play() },
            ActionItem("정지") { c.stop() },
            ActionItem("이전 곡") { c.previous() },
            ActionItem("다음 곡") { c.next() },
            ActionItem("이전 앨범") { c.previousAlbum() },
            ActionItem("다음 앨범") { c.nextAlbum() },
            .separator(),
            ActionItem("셔플", checked: c.shuffle) { c.shuffle.toggle() },
            ActionItem("반복", checked: c.repeatOn) { c.repeatOn.toggle() },
            submenu("취침 타이머", sleepItems()),
            submenu("출력 장치", outputItems()),
            .separator(),
            ActionItem("파일 열기…") { openFiles(replace: true) },
            ActionItem("폴더 열기…") { openFolder(replace: true) },
            ActionItem("주소 열기 (유튜브·라디오)…", front { URLPanel.show() }),
            ActionItem("유튜브 받기…", front { DownloadWindow.show() }),
            ActionItem("가사", front { LyricsPanel.show() }),
            ActionItem("AI 연결 (MCP 등록)…", front { McpPanel.show() }),
            ActionItem("환경설정…", front { PreferencesWindow.show() }),
            ActionItem("불편한 점 보내기…", front { FeedbackPanel.show() }),
            ActionItem("업데이트 확인…", front { AppUpdater.check(userInitiated: true) }),
            .separator(),
            wm.inTray ? ActionItem("Hossam SoriAmp 창 열기") { wm.bringAllToFront() }
                      : ActionItem("메뉴 막대로 숨기기") { wm.hideToTray() },
            ActionItem("종료") { NSApp.terminate(nil) },
        ]
    }

    static func playbackItems() -> [NSMenuItem] {
        [ActionItem("이전 곡") { c.previous() },
         ActionItem("재생") { c.play() },
         ActionItem("일시정지") { c.pause() },
         ActionItem("정지") { c.stop() },
         ActionItem("다음 곡") { c.next() },
         ActionItem("이전 앨범  (⇧Z)") { c.previousAlbum() },
         ActionItem("다음 앨범  (⇧B)") { c.nextAlbum() },
         .separator(),
         ActionItem("5초 뒤로") { c.seek(by: -5) },
         ActionItem("5초 앞으로") { c.seek(by: 5) },
         ActionItem("곡으로 이동…") { JumpPanel.show() },
         .separator(),
         ActionItem("셔플", checked: c.shuffle) { c.shuffle.toggle() },
         ActionItem("반복", checked: c.repeatOn) { c.repeatOn.toggle() },
         ActionItem("갭리스 재생", checked: c.gapless) { c.gapless.toggle() },
         submenu("음량 평준화", replayGainItems()),
         .separator(),
         submenu("취침 타이머", sleepItems())]
    }

    static func replayGainItems() -> [NSMenuItem] {
        let names: [(ReplayGain.Mode, String)] = [(.off, "끄기 (원음 그대로)"), (.track, "곡 기준"), (.album, "앨범 기준")]
        return names.map { m, title in ActionItem(title, checked: c.replayGainMode == m) { c.replayGainMode = m } }
    }

    static func sleepItems() -> [NSMenuItem] {
        let off = c.sleepAt == nil && !c.sleepAfterTrack
        var items: [NSMenuItem] = [ActionItem("끄기", checked: off) { c.setSleep(minutes: nil) }]
        if let at = c.sleepAt {
            let left = max(1, Int((at.timeIntervalSinceNow / 60).rounded(.up)))
            let info = NSMenuItem(title: "\(left)분 남음", action: nil, keyEquivalent: "")
            info.isEnabled = false
            items.append(info)
        }
        items.append(.separator())
        items += [15, 30, 45, 60, 90].map { (m: Int) in ActionItem("\(m)분 뒤") { c.setSleep(minutes: m) } }
        items.append(ActionItem("이 곡이 끝나면", checked: c.sleepAfterTrack) { c.setSleepAfterTrack() })
        return items
    }

    static func outputItems() -> [NSMenuItem] {
        let selected = OutputDevice.selectedUID
        var items: [NSMenuItem] = [ActionItem("시스템 기본 출력", checked: selected == nil) { c.setOutputDevice(nil) }]
        items.append(.separator())
        items += OutputDevice.all.map { d in ActionItem(d.name, checked: d.uid == selected) { c.setOutputDevice(d.uid) } }
        if let name = OutputDevice.missingName { items.append(ActionItem("\(name) (연결 안 됨)", checked: true) {}) }
        items.append(.separator())
        items.append(ActionItem("독점 모드", checked: c.exclusive) { c.exclusive.toggle() })
        return items
    }

    static func themeItems() -> [NSMenuItem] {
        var items: [NSMenuItem] = Theme.builtIns.map { t in
            let title = t.inspiredBy.map { "\(t.name)  (\($0))" } ?? t.name
            return ActionItem(title, checked: c.theme.name == t.name) { c.setTheme(t) }
        }
        let imported = ThemeStore.shared.imported
        if !imported.isEmpty {
            items.append(.separator())
            items += imported.map { t in ActionItem(t.name, checked: c.theme.name == t.name) { c.setTheme(t) } }
        }
        items.append(.separator())
        items.append(ActionItem("클래식 스킨(.wsz)에서 색 가져오기…") { importSkin() })
        return items
    }

    static func scaleItems() -> [NSMenuItem] {
        let current = wm.scale
        var items: [NSMenuItem] = [1, 1.25, 1.5, 1.75, 2, 2.5, 3, 4].map { (s: CGFloat) in
            ActionItem("\(Int(s * 100))%", checked: abs(current - s) < 0.01) { wm.setScale(s) }
        }
        items.append(.separator())
        items.append(ActionItem("크게") { wm.setScale(wm.scale * 1.1) })
        items.append(ActionItem("작게") { wm.setScale(wm.scale / 1.1) })
        return items
    }

    static func visItems() -> [NSMenuItem] {
        var items: [NSMenuItem] = VisMode.allCases.map { m in
            ActionItem(m.label, checked: c.visMode == m) { c.visMode = m }
        }
        items.append(.separator())
        items.append(ActionItem("피크 표시", checked: c.visPeaks) { c.visPeaks.toggle() })
        return items
    }

    static func visMenu() -> NSMenu {
        let m = NSMenu()
        visItems().forEach(m.addItem)
        return m
    }

    // MARK: EQ 프리셋 메뉴

    static func presetMenu() -> NSMenu {
        let m = NSMenu()
        // 지금 적용된 프리셋 왼쪽에 체크 표시
        func item(_ p: EQPreset) -> NSMenuItem { ActionItem(p.name, checked: c.isApplied(p)) { c.apply(p) } }
        m.addItem(submenu("불러오기", EQPreset.builtIns.map(item)
                + (c.userPresets.isEmpty ? [] : [.separator()] + c.userPresets.map(item))))
        m.addItem(ActionItem("평탄하게") { c.apply(.flat) })
        m.addItem(.separator())
        m.addItem(ActionItem("현재 설정을 프리셋으로 저장…") {
            guard let name = ask("프리셋 이름", default: "내 프리셋") else { return }
            var p = c.currentPreset
            p.name = name
            c.userPresets.removeAll { $0.name == name }
            c.userPresets.append(p)
        })
        if !c.userPresets.isEmpty {
            m.addItem(submenu("내 프리셋 삭제", c.userPresets.map { p in
                ActionItem(p.name) { c.userPresets.removeAll { $0.name == p.name } }
            }))
        }
        if let t = c.currentTrack, t.url.isFileURL {
            m.addItem(.separator())
            m.addItem(ActionItem("이 곡 전용으로 저장 (AUTO)") {
                var p = c.currentPreset
                p.name = t.displayTitle
                c.autoPresets[t.url.path] = p
                c.eqAuto = true
                c.showFlash("이 곡의 EQ를 저장함")
            })
            if c.autoPresets[t.url.path] != nil {
                m.addItem(ActionItem("이 곡 전용 EQ 지우기") { c.autoPresets[t.url.path] = nil })
            }
        }
        m.addItem(.separator())
        m.addItem(ActionItem("EQF 파일 불러오기…") { importEQF() })
        m.addItem(ActionItem("EQF 파일로 내보내기…") { exportEQF() })
        return m
    }

    // MARK: 파일 대화상자

    static let audioTypes: [UTType] = MetadataLoader.audioExtensions.compactMap { UTType(filenameExtension: $0) }
        + playlistTypes

    /// 저장 창의 기본 형식이 되도록 m3u8을 맨 앞에 둠
    private static let playlistTypes = ["m3u8", "m3u", "pls"].compactMap { UTType(filenameExtension: $0) }

    static func openFiles(replace: Bool) {
        let p = NSOpenPanel()
        p.allowsMultipleSelection = true
        p.canChooseDirectories = false
        p.allowedContentTypes = audioTypes
        p.message = replace ? "재생할 파일을 고르세요" : "재생목록에 추가할 파일을 고르세요"
        NSApp.activate(ignoringOtherApps: true)
        guard p.runModal() == .OK else { return }
        c.add(p.urls, replace: replace)
    }

    static func openFolder(replace: Bool = false) {
        let p = NSOpenPanel()
        p.canChooseDirectories = true
        p.canChooseFiles = false
        p.allowsMultipleSelection = true
        p.message = "폴더 안의 음악 파일을 모두 추가함"
        NSApp.activate(ignoringOtherApps: true)
        guard p.runModal() == .OK else { return }
        c.add(p.urls, replace: replace)
    }

    static func loadPlaylist() {
        let p = NSOpenPanel()
        p.allowedContentTypes = playlistTypes
        NSApp.activate(ignoringOtherApps: true)
        guard p.runModal() == .OK, let url = p.url else { return }
        c.add([url], replace: true)
    }

    static func savePlaylist() {
        let p = NSSavePanel()
        p.nameFieldStringValue = "재생목록.m3u8"
        p.allowedContentTypes = playlistTypes
        p.message = "확장자를 .pls로 쓰면 PLS 형식으로 저장함"
        NSApp.activate(ignoringOtherApps: true)
        guard p.runModal() == .OK, let url = p.url else { return }
        do {
            try PlaylistFile.write(c.playlist.tracks, to: url)
        } catch {
            alert("저장하지 못함", error.localizedDescription)
        }
    }

    static func importSkin() {
        let p = NSOpenPanel()
        p.allowedContentTypes = [UTType(filenameExtension: "wsz"), UTType(filenameExtension: "zip")].compactMap { $0 }
        p.message = "클래식 Winamp 스킨에서 재생목록·시각화 색을 가져와 새 테마를 만듦"
        NSApp.activate(ignoringOtherApps: true)
        guard p.runModal() == .OK, let url = p.url else { return }
        do {
            let t = try ThemeStore.shared.importSkin(url, base: c.theme)
            c.setTheme(t)
        } catch {
            alert("가져오지 못함", error.localizedDescription)
        }
    }

    static func importEQF() {
        let p = NSOpenPanel()
        p.allowedContentTypes = [UTType(filenameExtension: "eqf"), UTType(filenameExtension: "q1")].compactMap { $0 }
        NSApp.activate(ignoringOtherApps: true)
        guard p.runModal() == .OK, let url = p.url else { return }
        let data: Data
        do { data = try Data(contentsOf: url) } catch {
            alert("읽지 못함", error.localizedDescription)
            return
        }
        let presets = EQFFile.parse(data)
        guard let first = presets.first else {
            alert("읽지 못함", "Winamp EQ 파일 형식이 아님")
            return
        }
        c.apply(first)
        for p in presets where !c.userPresets.contains(where: { $0.name == p.name }) { c.userPresets.append(p) }
    }

    static func exportEQF() {
        let p = NSSavePanel()
        p.nameFieldStringValue = "SoriAmp.eqf"
        p.allowedContentTypes = [UTType(filenameExtension: "eqf")].compactMap { $0 }
        NSApp.activate(ignoringOtherApps: true)
        guard p.runModal() == .OK, let url = p.url else { return }
        var preset = c.currentPreset
        preset.name = url.deletingPathExtension().lastPathComponent
        do {
            try EQFFile.serialize([preset]).write(to: url, options: .atomic)
        } catch {
            alert("저장하지 못함", error.localizedDescription)
        }
    }

    // MARK: 알림

    /// 메인 큐의 일 안에서 알림 창을 띄우면 닫을 때까지 메인 큐가 멈춰, 다음 곡으로 넘어가지 않고 MCP도 답하지 못함.
    /// 그 자리에서는 이것으로 메인 큐의 일을 끝낸 뒤에 띄움
    static func afterMainQueue(_ show: @escaping () -> Void) {
        RunLoop.main.perform(show)
    }

    static func alert(_ title: String, _ text: String) {
        let a = NSAlert()
        a.messageText = title
        a.informativeText = text
        a.runModal()
    }

    static func ask(_ title: String, default value: String) -> String? {
        let a = NSAlert()
        a.messageText = title
        let field = NSTextField(frame: NSRect(x: 0, y: 0, width: 240, height: 24))
        field.stringValue = value
        a.accessoryView = field
        a.addButton(withTitle: "확인")
        a.addButton(withTitle: "취소")
        a.window.initialFirstResponder = field
        guard a.runModal() == .alertFirstButtonReturn else { return nil }
        let s = field.stringValue.trimmingCharacters(in: .whitespaces)
        return s.isEmpty ? nil : s
    }

    static func showAbout() {
        NSApp.activate(ignoringOtherApps: true)
        NSApp.orderFrontStandardAboutPanel(options: [
            .applicationName: "Hossam SoriAmp",
            .credits: NSAttributedString(string: "Winamp 2.x를 다시 해석한 macOS 음악 플레이어\n원음 그대로의 출력을 가장 중요하게 여김"),
        ])
    }

    // MARK: 메뉴 막대

    static func buildMainMenu() -> NSMenu {
        let bar = NSMenu()
        func top(_ title: String, _ items: [NSMenuItem]) {
            let item = NSMenuItem(title: title, action: nil, keyEquivalent: "")
            let m = NSMenu(title: title)
            items.forEach(m.addItem)
            item.submenu = m
            bar.addItem(item)
        }
        top("Hossam SoriAmp", [
            ActionItem("Hossam SoriAmp 정보") { showAbout() },
            ActionItem("업데이트 확인…") { AppUpdater.check(userInitiated: true) },
            .separator(),
            ActionItem("환경설정…", key: ",") { PreferencesWindow.show() },
            ActionItem("AI 연결 (MCP 등록)…") { McpPanel.show() },
            ActionItem("불편한 점 보내기…") { FeedbackPanel.show() },
            .separator(),
            NSMenuItem(title: "Hossam SoriAmp 가리기", action: #selector(NSApplication.hide(_:)), keyEquivalent: "h"),
            .separator(),
            NSMenuItem(title: "Hossam SoriAmp 종료", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q"),
        ])
        top("파일", [
            ActionItem("파일 열기…", key: "o") { openFiles(replace: true) },
            ActionItem("폴더 열기…", key: "o", modifiers: [.command, .shift]) { openFolder(replace: true) },
            ActionItem("파일 추가…", key: "l") { openFiles(replace: false) },
            ActionItem("주소 열기 (유튜브·라디오)…", key: "u") { URLPanel.show() },
            ActionItem("라디오 찾기…", key: "r", modifiers: [.command, .shift]) { RadioPanel.show() },
            ActionItem("유튜브 받기 (mp3·mp4)…", key: "d") { DownloadWindow.show() },
            .separator(),
            ActionItem("재생목록 불러오기…") { loadPlaylist() },
            ActionItem("재생목록 저장…", key: "s") { savePlaylist() },
            .separator(),
            ActionItem("파일 정보…", key: "i") { FileInfoPanel.show(for: c.currentTrack) },
        ])
        let edit = [
            NSMenuItem(title: "잘라내기", action: #selector(NSText.cut(_:)), keyEquivalent: "x"),
            NSMenuItem(title: "복사", action: #selector(NSText.copy(_:)), keyEquivalent: "c"),
            NSMenuItem(title: "붙여넣기", action: #selector(NSText.paste(_:)), keyEquivalent: "v"),
            NSMenuItem(title: "모두 선택", action: #selector(NSText.selectAll(_:)), keyEquivalent: "a"),
        ]
        top("편집", edit)
        top("재생", playbackItems())
        top("출력 장치", outputItems())
        top("보기", [
            ActionItem("이퀄라이저", key: "e", modifiers: [.command, .option]) { wm.toggleVisible(.eq) },
            ActionItem("재생목록", key: "p", modifiers: [.command, .option]) { wm.toggleVisible(.playlist) },
            ActionItem("가사", key: "l", modifiers: [.command, .option]) { LyricsPanel.show() },
            .separator(),
            ActionItem("크게", key: "=") { wm.setScale(wm.scale * 1.1) },
            ActionItem("작게", key: "-") { wm.setScale(wm.scale / 1.1) },
            ActionItem("기본 크기", key: "0") { wm.setScale(WindowManager.defaultScale) },
            .separator(),
            ActionItem("메인 창 접기", key: "w", modifiers: [.control]) { wm.toggleShade(.main) },
            ActionItem("항상 위에", key: "a", modifiers: [.control]) { wm.setAlwaysOnTop(!wm.alwaysOnTop) },
            .separator(),
            submenu("테마", []),
            submenu("시각화", []),
        ])
        let window = NSMenuItem(title: "윈도우", action: nil, keyEquivalent: "")
        let wmenu = NSMenu(title: "윈도우")
        // 세 창을 한 화면처럼 함께 내림. 시스템 기본 동작(창마다 따로 내림)을 쓰지 않으려고 직접 연결함
        wmenu.addItem(ActionItem("최소화", key: "m") { wm.minimizeAll() })
        wmenu.addItem(ActionItem("모두 앞으로 가져오기") { wm.bringAllToFront() })
        window.submenu = wmenu
        bar.addItem(window)
        NSApp.windowsMenu = wmenu
        top("도움말", [
            ActionItem("사용법") { NSWorkspace.shared.open(URL(string: "https://hossam.kr/apps/hossam-soriamp/manual.html")!) },
        ])
        return bar
    }

    /// 메뉴 막대의 체크 표시는 열 때마다 새로 만듦
    final class Refresher: NSObject, NSMenuDelegate {
        static let shared = Refresher()

        func menuNeedsUpdate(_ menu: NSMenu) {
            switch menu.title {
            case "재생": replace(menu, playbackItems())
            case "출력 장치": replace(menu, outputItems())
            case "테마": replace(menu, themeItems())
            case "시각화": replace(menu, visItems())
            default: break
            }
        }

        private func replace(_ menu: NSMenu, _ items: [NSMenuItem]) {
            menu.removeAllItems()
            items.forEach(menu.addItem)
        }
    }

    static func attachRefresher(_ bar: NSMenu) {
        func walk(_ m: NSMenu) {
            if ["재생", "출력 장치", "테마", "시각화"].contains(m.title) { m.delegate = Refresher.shared }
            for i in m.items { if let s = i.submenu { walk(s) } }
        }
        walk(bar)
    }
}

/// 어느 창에서나 통하는 Winamp 단축키
enum KeyCommands {
    static func handle(_ e: NSEvent) -> Bool {
        let c = PlayerController.shared
        let mods = e.modifierFlags.intersection([.command, .control, .option])
        guard mods.isEmpty else { return false }
        let letter = ShortcutKey.letter(e.charactersIgnoringModifiers, keyCode: e.keyCode)
        // ⇧Z·⇧B: 이전·다음 앨범
        if e.modifierFlags.contains(.shift) {
            switch letter {
            case "z": c.previousAlbum(); return true
            case "b": c.nextAlbum(); return true
            default: break
            }
        }
        switch e.keyCode {
        case 123: c.seek(by: -5); return true      // ←
        case 124: c.seek(by: 5); return true       // →
        case 126: c.nudgeVolume(by: 0.02); return true  // ↑
        case 125: c.nudgeVolume(by: -0.02); return true  // ↓
        case 49: c.togglePlayPause(); return true  // space
        default: break
        }
        switch letter {
        case "z": c.previous()
        case "x": c.play()
        case "c": c.pause()
        case "v": c.stop()
        case "b": c.next()
        case "l": Menus.openFiles(replace: true)
        case "j": JumpPanel.show()
        case "s": c.shuffle.toggle()
        case "r": c.repeatOn.toggle()
        default: return false
        }
        return true
    }
}
