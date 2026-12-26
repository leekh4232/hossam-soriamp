using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;

namespace SoriAmp.Core
{
    // 화면 전체의 색 구성. 모든 그림은 코드로 그리므로 테마는 색만 가짐
    // 내장 테마는 BuiltInThemes.cs에 있음
    public sealed partial class Theme : IEquatable<Theme>
    {
        public string Name;
        // 색을 가져온 원본 스킨 이름. 사용자가 가져온 스킨이면 파일 이름
        public string InspiredBy;
        public RGB Body;            // 창 바탕
        public RGB BodyLight;       // 입체 테두리의 밝은 쪽
        public RGB BodyDark;        // 입체 테두리의 어두운 쪽
        public RGB TitleActive;
        public RGB TitleInactive;
        public RGB TitleText;
        public RGB Display;         // LCD 바탕
        public RGB DisplayText;
        public RGB DisplayDim;      // 꺼진 표시등 글자
        public RGB Button;
        public RGB ButtonText;
        public RGB Accent;          // 켜진 표시등, 슬라이더 손잡이 강조
        public RGB ListText;
        public RGB ListCurrent;
        public RGB ListBackground;
        public RGB ListSelected;
        // Winamp viscolor.txt와 같은 순서의 24색
        // 0 바탕, 1 점무늬, 2~17 스펙트럼(위→아래), 18~22 오실로스코프, 23 피크
        public RGB[] Vis;

        // 창 바탕 위에 바로 쓰는 글자. 단추 글자색이 바탕에 묻히는 테마에서는 읽히는 다른 색을 씀
        public RGB BodyText => new[] { ButtonText, TitleText, new RGB(1, 1, 1), new RGB(0, 0, 0) }.First(c => c.Contrast(Body) >= 3);

        // 창 바탕 위의 꺼진 표시등 글자
        public RGB BodyDim => BodyText.Mixed(Body, 0.75);

        public Theme() { Vis = new RGB[0]; }

        public Theme(string name, string inspiredBy,
            RGB body, RGB bodyLight, RGB bodyDark,
            RGB titleActive, RGB titleInactive, RGB titleText,
            RGB display, RGB displayText, RGB displayDim,
            RGB button, RGB buttonText, RGB accent,
            RGB listText, RGB listCurrent, RGB listBackground, RGB listSelected,
            RGB[] vis)
        {
            Name = name; InspiredBy = inspiredBy;
            Body = body; BodyLight = bodyLight; BodyDark = bodyDark;
            TitleActive = titleActive; TitleInactive = titleInactive; TitleText = titleText;
            Display = display; DisplayText = displayText; DisplayDim = displayDim;
            Button = button; ButtonText = buttonText; Accent = accent;
            ListText = listText; ListCurrent = listCurrent; ListBackground = listBackground; ListSelected = listSelected;
            Vis = vis;
        }

        // Swift 구조체처럼 값 복사가 필요할 때 씀. 내장 테마를 고치기 전에 반드시 복사함
        public Theme Clone()
        {
            var t = (Theme)MemberwiseClone();
            t.Vis = (RGB[])Vis.Clone();
            return t;
        }

        // 색 칸 이름과 값. JSON 키는 Mac 판(Swift Codable)과 같게 맞춰 파일을 서로 주고받을 수 있게 함
        IEnumerable<KeyValuePair<string, RGB>> Colors()
        {
            yield return new KeyValuePair<string, RGB>("body", Body);
            yield return new KeyValuePair<string, RGB>("bodyLight", BodyLight);
            yield return new KeyValuePair<string, RGB>("bodyDark", BodyDark);
            yield return new KeyValuePair<string, RGB>("titleActive", TitleActive);
            yield return new KeyValuePair<string, RGB>("titleInactive", TitleInactive);
            yield return new KeyValuePair<string, RGB>("titleText", TitleText);
            yield return new KeyValuePair<string, RGB>("display", Display);
            yield return new KeyValuePair<string, RGB>("displayText", DisplayText);
            yield return new KeyValuePair<string, RGB>("displayDim", DisplayDim);
            yield return new KeyValuePair<string, RGB>("button", Button);
            yield return new KeyValuePair<string, RGB>("buttonText", ButtonText);
            yield return new KeyValuePair<string, RGB>("accent", Accent);
            yield return new KeyValuePair<string, RGB>("listText", ListText);
            yield return new KeyValuePair<string, RGB>("listCurrent", ListCurrent);
            yield return new KeyValuePair<string, RGB>("listBackground", ListBackground);
            yield return new KeyValuePair<string, RGB>("listSelected", ListSelected);
        }

        public Dictionary<string, object> ToDict()
        {
            var d = new Dictionary<string, object> { ["name"] = Name };
            // Swift는 nil인 선택 값을 아예 적지 않음
            if (InspiredBy != null) d["inspiredBy"] = InspiredBy;
            foreach (var c in Colors()) d[c.Key] = c.Value.ToHex();
            d["vis"] = Vis.Select(v => v.ToHex()).ToArray();
            return d;
        }

        public string ToJson() => NewSerializer().Serialize(ToDict());

        // 값이 빠졌거나 색이 잘못됐으면 FormatException
        public static Theme FromJson(string json)
        {
            var d = NewSerializer().DeserializeObject(json) as IDictionary<string, object>
                ?? throw new FormatException("테마 JSON이 객체가 아님");
            return FromDict(d);
        }

        public static Theme FromDict(IDictionary<string, object> d)
        {
            RGB Color(string key)
            {
                if (!d.TryGetValue(key, out var v) || !(v is string s)) throw new FormatException("테마 값 없음: " + key);
                return RGB.ParseHex(s) ?? throw new FormatException("잘못된 색: " + s);
            }
            if (!d.TryGetValue("name", out var n) || !(n is string name)) throw new FormatException("테마 값 없음: name");
            string inspired = null;
            if (d.TryGetValue("inspiredBy", out var ib) && ib != null)
                inspired = ib as string ?? throw new FormatException("테마 값이 문자열이 아님: inspiredBy");
            if (!d.TryGetValue("vis", out var vo) || !(vo is IEnumerable list) || vo is string) throw new FormatException("테마 값 없음: vis");
            var vis = new List<RGB>();
            foreach (var item in list)
            {
                if (!(item is string s)) throw new FormatException("잘못된 색");
                vis.Add(RGB.ParseHex(s) ?? throw new FormatException("잘못된 색: " + s));
            }
            return new Theme(name, inspired,
                Color("body"), Color("bodyLight"), Color("bodyDark"),
                Color("titleActive"), Color("titleInactive"), Color("titleText"),
                Color("display"), Color("displayText"), Color("displayDim"),
                Color("button"), Color("buttonText"), Color("accent"),
                Color("listText"), Color("listCurrent"), Color("listBackground"), Color("listSelected"),
                vis.ToArray());
        }

        static JavaScriptSerializer NewSerializer() => new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        // 가져온 테마의 이름이 이미 있으면 「이름 (2)」로 바꿈. 색까지 같은 테마가 이미 있으면 그 테마를 돌려줌
        public static Theme Unique(Theme theme, IList<Theme> existing)
        {
            var t = theme.Clone();
            for (int n = 2; existing.FirstOrDefault(x => x.Name.Equals(t.Name, StringComparison.OrdinalIgnoreCase)) is Theme same; n++)
            {
                t.Name = same.Name;
                if (same.ToJson() == t.ToJson()) return same;
                t.Name = $"{theme.Name} ({n})";
            }
            return t;
        }

        public bool Equals(Theme o)
        {
            if (o is null) return false;
            if (ReferenceEquals(this, o)) return true;
            return Name == o.Name && InspiredBy == o.InspiredBy
                && Colors().Select(c => c.Value).SequenceEqual(o.Colors().Select(c => c.Value))
                && Vis.SequenceEqual(o.Vis);
        }

        public override bool Equals(object obj) => Equals(obj as Theme);
        public override int GetHashCode() => (Name ?? "").GetHashCode() ^ Body.GetHashCode();
    }
}
