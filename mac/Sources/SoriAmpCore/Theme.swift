import Foundation

/// 화면 전체의 색 구성. 모든 그림은 코드로 그리므로 테마는 색만 가짐
/// 내장 테마는 BuiltInThemes.swift에 있음
public struct Theme: Codable, Equatable {
    public var name: String
    /// 색을 가져온 원본 스킨 이름. 사용자가 가져온 스킨이면 파일 이름
    public var inspiredBy: String?
    public var body: RGB            // 창 바탕
    public var bodyLight: RGB       // 입체 테두리의 밝은 쪽
    public var bodyDark: RGB        // 입체 테두리의 어두운 쪽
    public var titleActive: RGB
    public var titleInactive: RGB
    public var titleText: RGB
    public var display: RGB         // LCD 바탕
    public var displayText: RGB
    public var displayDim: RGB      // 꺼진 표시등 글자
    public var button: RGB
    public var buttonText: RGB
    public var accent: RGB          // 켜진 표시등, 슬라이더 손잡이 강조
    public var listText: RGB
    public var listCurrent: RGB
    public var listBackground: RGB
    public var listSelected: RGB
    /// Winamp viscolor.txt와 같은 순서의 24색
    /// 0 바탕, 1 점무늬, 2~17 스펙트럼(위→아래), 18~22 오실로스코프, 23 피크
    public var vis: [RGB]
}

extension Theme {
    /// 창 바탕 위에 바로 쓰는 글자. 단추 글자색이 바탕에 묻히는 테마에서는 읽히는 다른 색을 씀
    public var bodyText: RGB {
        [buttonText, titleText, RGB(1, 1, 1)].first { $0.contrast(with: body) >= 3 } ?? RGB(0, 0, 0)
    }

    /// 창 바탕 위의 꺼진 표시등 글자
    public var bodyDim: RGB { bodyText.mixed(with: body, 0.75) }

    /// 가져온 테마의 이름이 이미 있으면 「이름 (2)」로 바꿈. 색까지 같은 테마가 이미 있으면 그 테마를 돌려줌
    public static func unique(_ theme: Theme, among existing: [Theme]) -> Theme {
        var t = theme
        var n = 2
        while let same = existing.first(where: { $0.name.lowercased() == t.name.lowercased() }) {
            t.name = same.name
            if same == t { return same }
            t.name = "\(theme.name) (\(n))"
            n += 1
        }
        return t
    }
}
