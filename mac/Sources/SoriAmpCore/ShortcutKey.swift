/// 글자 단축키에서 눌린 글자
public enum ShortcutKey {
    /// 단축키로 쓰는 글자의 자판 자리(ANSI 키 코드)
    private static let positions: [UInt16: String] = [
        1: "s", 6: "z", 7: "x", 8: "c", 9: "v", 11: "b", 15: "r", 37: "l", 38: "j",
    ]

    /// 한글처럼 영문이 아닌 입력 상태에서는 X 자리를 눌러도 ㅌ이 들어오므로 자판 자리로 알아냄
    public static func letter(_ characters: String?, keyCode: UInt16) -> String? {
        if let c = characters, !c.isEmpty, c.allSatisfy(\.isASCII) { return c.lowercased() }
        return positions[keyCode]
    }
}
