using System;
using System.Globalization;

namespace SoriAmp.Core
{
    // 0~1 범위의 sRGB 색. JSON에는 "#RRGGBB" 문자열로 저장함
    public struct RGB : IEquatable<RGB>
    {
        public double R;
        public double G;
        public double B;

        public RGB(double r, double g, double b)
        {
            R = r;
            G = g;
            B = b;
        }

        public static RGB FromBytes(int r255, int g255, int b255) => new RGB(r255 / 255.0, g255 / 255.0, b255 / 255.0);

        public static RGB? ParseHex(string hex)
        {
            if (hex == null) return null;
            var s = Util.TrimWs(hex);
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
            if (s.Length != 6 || !uint.TryParse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var v)) return null;
            return FromBytes((int)((v >> 16) & 0xFF), (int)((v >> 8) & 0xFF), (int)(v & 0xFF));
        }

        // 내장 표처럼 값이 틀릴 수 없는 곳에서 씀
        public static RGB Hex(string hex) => ParseHex(hex) ?? throw new FormatException("잘못된 색: " + hex);

        public string ToHex() => string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", Byte(R), Byte(G), Byte(B));

        // t=0이면 자기 자신, t=1이면 other
        public RGB Mixed(RGB other, double t) => new RGB(R + (other.R - R) * t, G + (other.G - G) * t, B + (other.B - B) * t);

        // 두 색의 명암비(WCAG). 1이면 구분되지 않고 21이 가장 큼
        public double Contrast(RGB other)
        {
            double Linear(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            double Luminance(RGB c) => 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
            double a = Luminance(this), b = Luminance(other);
            return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
        }

        static int Byte(double v) => (int)Math.Max(0, Math.Min(255, Util.Round(v * 255)));

        public bool Equals(RGB o) => R == o.R && G == o.G && B == o.B;
        public override bool Equals(object obj) => obj is RGB o && Equals(o);
        public override int GetHashCode() => R.GetHashCode() ^ (G.GetHashCode() * 397) ^ (B.GetHashCode() * 7919);
        public static bool operator ==(RGB a, RGB b) => a.Equals(b);
        public static bool operator !=(RGB a, RGB b) => !a.Equals(b);
        public override string ToString() => ToHex();
    }
}
