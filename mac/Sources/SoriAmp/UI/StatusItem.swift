import AppKit

/// 메뉴 막대 아이콘. 메인 창을 닫아도 여기 남아 재생을 이어 감
final class StatusItem: NSObject, NSMenuDelegate {
    static let shared = StatusItem()

    private var item: NSStatusItem?
    private let menu = NSMenu()

    func setup() {
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        let image = NSImage(systemSymbolName: "music.note", accessibilityDescription: "Hossam SoriAmp")
        image?.isTemplate = true
        item.button?.image = image
        item.button?.target = self
        item.button?.action = #selector(clicked)
        item.button?.sendAction(on: [.leftMouseUp, .rightMouseUp])
        menu.delegate = self
        self.item = item
        NotificationCenter.default.addObserver(self, selector: #selector(updateToolTip), name: .soriChanged, object: nil)
        updateToolTip()
    }

    /// 왼쪽 클릭은 창을 다시 열고, 오른쪽 클릭과 control+클릭은 메뉴를 띄움
    @objc private func clicked() {
        guard let item else { return }
        let e = NSApp.currentEvent
        if e?.type == .rightMouseUp || e?.modifierFlags.contains(.control) == true {
            // menu를 붙여 두면 왼쪽 클릭도 메뉴가 되므로 띄우는 동안만 붙임
            item.menu = menu
            item.button?.performClick(nil)
            item.menu = nil
        } else {
            WindowManager.shared.bringAllToFront()
            NSApp.activate(ignoringOtherApps: true)
        }
    }

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        Menus.statusItems().forEach(menu.addItem)
    }

    @objc private func updateToolTip() {
        let c = PlayerController.shared
        let text = c.currentTrack.map { (c.isPlaying ? "▶ " : "") + $0.displayTitle } ?? "Hossam SoriAmp"
        if item?.button?.toolTip != text { item?.button?.toolTip = text }
    }

    /// 처음 숨길 때 한 번만, 앱이 아직 켜져 있다고 알림
    func showHintOnce() {
        let defaults = UserDefaults.standard
        guard item != nil, !defaults.bool(forKey: "trayHintShown") else { return }
        defaults.set(true, forKey: "trayHintShown")
        NSApp.activate(ignoringOtherApps: true)
        Menus.alert("Hossam SoriAmp는 메뉴 막대에서 계속 실행 중",
                    "메뉴 막대의 아이콘을 누르면 창이 다시 열립니다. 끝내려면 아이콘을 오른쪽 클릭해 [종료]를 누르세요.")
    }

    func remove() {
        guard let item else { return }
        NSStatusBar.system.removeStatusItem(item)
        self.item = nil
    }
}
