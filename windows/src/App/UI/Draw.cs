using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using SoriAmp.Core;

namespace SoriAmp.UI
{
    enum Weight { Regular, Medium, SemiBold, Bold }

    enum Align { Left, Center, Right }

    static class RGBExt
    {
        public static Color C(this RGB c, double alpha = 1) => Color.FromArgb(
            (int)Math.Round(Math.Max(0, Math.Min(1, alpha)) * 255),
            (int)Math.Round(Math.Max(0, Math.Min(1, c.R)) * 255),
            (int)Math.Round(Math.Max(0, Math.Min(1, c.G)) * 255),
            (int)Math.Round(Math.Max(0, Math.Min(1, c.B)) * 255));
    }

    /// 화면 글꼴: 앱에 넣은 Pretendard(SIL OFL). 찾지 못하면 Windows 기본 한글 글꼴인 맑은 고딕
    /// Pretendard는 CFF 방식 OTF라 GDI+가 읽지 못하므로 글자는 GDI로 그림
    static class AppFonts
    {
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        static extern int AddFontResourceEx(string name, uint fl, IntPtr res);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr CreateFontW(int h, int w, int esc, int orient, int weight, uint italic, uint underline, uint strike,
            uint charset, uint outPrecision, uint clipPrecision, uint quality, uint pitchAndFamily, string face);

        const uint FR_PRIVATE = 0x10;
        static bool hasPretendard;
        static readonly Dictionary<string, IntPtr> cache = new Dictionary<string, IntPtr>();

        /// 실행 파일 옆 Fonts 폴더, 개발 중에는 저장소의 Resources/Fonts에서 글꼴을 등록함
        public static void Register()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            var candidates = new List<string> { Path.Combine(dir, "Fonts") };
            for (var d = new DirectoryInfo(dir); d != null; d = d.Parent) candidates.Add(Path.Combine(d.FullName, "Resources", "Fonts"));
            foreach (var c in candidates)
            {
                if (!Directory.Exists(c)) continue;
                var files = Directory.GetFiles(c, "*.otf").Concat(Directory.GetFiles(c, "*.ttf")).ToList();
                if (files.Count == 0) continue;
                int n = files.Count(f => AddFontResourceEx(f, FR_PRIVATE, IntPtr.Zero) > 0);
                hasPretendard = n > 0;
                return;
            }
        }

        /// 픽셀 크기의 GDI 글꼴. 만든 것은 끝까지 다시 씀
        public static IntPtr Font(int px, Weight weight)
        {
            string key = px + "-" + weight;
            if (cache.TryGetValue(key, out IntPtr f)) return f;
            string face;
            int w;
            if (hasPretendard)
            {
                switch (weight)
                {
                    case Weight.Bold: face = "Pretendard"; w = 700; break;
                    case Weight.SemiBold: face = "Pretendard SemiBold"; w = 400; break;
                    case Weight.Medium: face = "Pretendard Medium"; w = 400; break;
                    default: face = "Pretendard"; w = 400; break;
                }
            }
            else
            {
                face = "Malgun Gothic";
                w = weight >= Weight.SemiBold ? 700 : 400;
            }
            // CLEARTYPE_QUALITY(5), DEFAULT_CHARSET(1)
            f = CreateFontW(-Math.Max(1, px), 0, 0, 0, w, 0, 0, 0, 1, 0, 0, 5, 0, face);
            if (cache.Count > 300) cache.Clear();  // 글꼴 손잡이는 앱이 끝날 때 함께 정리됨
            cache[key] = f;
            return f;
        }

        /// 본 글꼴에 없는 글자(기호·한자·이모지 등)를 대신 그릴 Windows 기본 글꼴. 앞에서부터 찾음
        static readonly string[] FallbackFaces =
            { "Malgun Gothic", "Segoe UI Symbol", "Segoe UI Emoji", "Microsoft YaHei", "Yu Gothic", "Nirmala UI", "Segoe UI" };
        const int EmojiIndex = 2;

        public static IntPtr Fallback(int index, int px, Weight weight)
        {
            string key = "fb" + index + "-" + px + "-" + (weight >= Weight.SemiBold);
            if (cache.TryGetValue(key, out IntPtr f)) return f;
            f = CreateFontW(-Math.Max(1, px), 0, 0, 0, weight >= Weight.SemiBold ? 700 : 400, 0, 0, 0, 1, 0, 0, 5, 0, FallbackFaces[index]);
            cache[key] = f;
            return f;
        }

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        static extern uint GetGlyphIndicesW(IntPtr hdc, string s, int n, [Out] ushort[] glyphs, uint flags);

        // 글자마다 쓸 글꼴: -1은 본 글꼴, 0 이상은 FallbackFaces 번호
        static readonly Dictionary<int, int> fontOf = new Dictionary<int, int>();

        static bool Has(IntPtr font, string ch)
        {
            IntPtr dc = Gdi.MeasureDC;
            IntPtr old = Gdi.SelectObject(dc, font);
            var g = new ushort[ch.Length];
            GetGlyphIndicesW(dc, ch, ch.Length, g, 1);  // GGI_MARK_NONEXISTING_GLYPHS
            Gdi.SelectObject(dc, old);
            return g.All(x => x != 0xFFFF);
        }

        static int FontIndex(string ch)
        {
            int cp = char.ConvertToUtf32(ch, 0);
            if (fontOf.TryGetValue(cp, out int i)) return i;
            i = -1;
            if (ch.Length > 1) i = EmojiIndex;  // 이모지 등 보조 평면 글자
            else if (!Has(Font(16, Weight.Regular), ch))
            {
                i = FallbackFaces.Length - 1;
                for (int k = 0; k < FallbackFaces.Length; k++)
                    if (Has(Fallback(k, 16, Weight.Regular), ch)) { i = k; break; }
            }
            fontOf[cp] = i;
            return i;
        }

        /// 같은 글꼴로 그릴 글자끼리 묶음
        public static List<(string Text, int Font)> Split(string s)
        {
            var runs = new List<(string, int)>();
            var sb = new System.Text.StringBuilder();
            s = Util.FixSurrogates(s);  // 반쪽만 남은 이모지는 글꼴을 고를 때 예외를 냄
            int cur = -1;
            for (int i = 0; i < s.Length; i++)
            {
                string ch = char.IsHighSurrogate(s[i]) && i + 1 < s.Length ? s.Substring(i++, 2) : s[i].ToString();
                // 공백·줄 기호는 앞 글꼴을 그대로 씀
                int f = ch == " " ? cur : FontIndex(ch);
                if (f != cur && sb.Length > 0)
                {
                    runs.Add((sb.ToString(), cur));
                    sb.Clear();
                }
                cur = f;
                sb.Append(ch);
            }
            if (sb.Length > 0) runs.Add((sb.ToString(), cur));
            return runs;
        }

        public static IntPtr For(int index, int px, Weight weight) => index < 0 ? Font(px, weight) : Fallback(index, px, weight);
    }

    /// GDI 글자 그리기. 좌표는 실제 픽셀
    static class Gdi
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct SIZE { public int cx, cy; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct TEXTMETRIC
        {
            public int tmHeight, tmAscent, tmDescent, tmInternalLeading, tmExternalLeading, tmAveCharWidth, tmMaxCharWidth,
                tmWeight, tmOverhang, tmDigitizedAspectX, tmDigitizedAspectY;
            public char tmFirstChar, tmLastChar, tmDefaultChar, tmBreakChar;
            public byte tmItalic, tmUnderlined, tmStruckOut, tmPitchAndFamily, tmCharSet;
        }

        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")] public static extern int SetBkMode(IntPtr hdc, int mode);
        [DllImport("gdi32.dll")] public static extern int SetTextColor(IntPtr hdc, int color);
        [DllImport("gdi32.dll")] public static extern int SetTextAlign(IntPtr hdc, int align);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        public static extern bool ExtTextOutW(IntPtr hdc, int x, int y, uint options, ref RECT rect, string s, int n, IntPtr dx);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        public static extern bool GetTextExtentPoint32W(IntPtr hdc, string s, int n, out SIZE size);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        public static extern bool GetTextMetricsW(IntPtr hdc, out TEXTMETRIC tm);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern int SaveDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern bool RestoreDC(IntPtr hdc, int saved);
        [DllImport("gdi32.dll")] public static extern int IntersectClipRect(IntPtr hdc, int l, int t, int r, int b);

        static IntPtr measureDC;

        /// 그리지 않고 크기만 잴 때 쓰는 DC
        public static IntPtr MeasureDC
        {
            get
            {
                if (measureDC == IntPtr.Zero) measureDC = CreateCompatibleDC(IntPtr.Zero);
                return measureDC;
            }
        }

        public static int Width(IntPtr hdc, string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            GetTextExtentPoint32W(hdc, s, s.Length, out SIZE size);
            return size.cx;
        }
    }

    /// 모든 화면 요소를 코드로 그림. 좌표는 Winamp 원래 크기(메인 창 275×116) 기준이고
    /// 그리기 전에 배율을 곱하므로 창을 키워도 선과 글자가 선명함
    static class Draw
    {
        /// 지금 그리는 Graphics와 실제 픽셀 배율(사용자 배율 × 화면 DPI)
        public static Graphics G;
        public static float K = 1;
        /// 글자에 적용할 잘라내기 영역(원래 좌표). null이면 없음
        static readonly Stack<RectangleF> clips = new Stack<RectangleF>();

        public static void Begin(Graphics g, float k)
        {
            G = g;
            K = k;
            clips.Clear();
            g.ResetTransform();
            g.ScaleTransform(k, k);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }

        public static void PushClip(RectangleF r)
        {
            clips.Push(clips.Count > 0 ? RectangleF.Intersect(clips.Peek(), r) : r);
            G.SetClip(clips.Peek());
        }

        public static void PopClip()
        {
            clips.Pop();
            if (clips.Count > 0) G.SetClip(clips.Peek()); else G.ResetClip();
        }

        public static RectangleF Inset(this RectangleF r, float dx, float dy) => new RectangleF(r.X + dx, r.Y + dy, r.Width - 2 * dx, r.Height - 2 * dy);
        public static float MidX(this RectangleF r) => r.X + r.Width / 2;
        public static float MidY(this RectangleF r) => r.Y + r.Height / 2;
        public static RectangleF R(float x, float y, float w, float h) => new RectangleF(x, y, w, h);

        /// 그림을 칸에 꽉 차게(가운데를 잘라) 그림. 유튜브 썸네일처럼 가로로 긴 그림도 정사각형 칸에 맞춤
        public static void Image(Image img, RectangleF r)
        {
            float w = img.Width, h = img.Height;
            if (w <= 0 || h <= 0) return;
            float k = Math.Max(r.Width / w, r.Height / h);
            var crop = new RectangleF((w - r.Width / k) / 2, (h - r.Height / k) / 2, r.Width / k, r.Height / k);
            var old = G.InterpolationMode;
            G.InterpolationMode = InterpolationMode.HighQualityBicubic;
            G.DrawImage(img, r, crop, GraphicsUnit.Pixel);
            G.InterpolationMode = old;
        }

        public static void Fill(RectangleF r, Color c)
        {
            using (var b = new SolidBrush(c)) G.FillRectangle(b, r);
        }

        public static void Line(PointF a, PointF b, Color c, float width = 0.5f)
        {
            using (var p = new Pen(c, width)) G.DrawLine(p, a, b);
        }

        public static void Line(float x0, float y0, float x1, float y1, Color c, float width = 0.5f) =>
            Line(new PointF(x0, y0), new PointF(x1, y1), c, width);

        /// 위에서 아래로 바뀌는 색
        public static void Gradient(RectangleF r, Color top, Color bottom)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            // GDI+ 그라데이션은 끝에서 색이 되감기는 문제가 있어 붓을 조금 크게 만듦
            var br = new RectangleF(r.X, r.Y - 0.5f, r.Width, r.Height + 1);
            using (var b = new LinearGradientBrush(br, top, bottom, LinearGradientMode.Vertical) { WrapMode = WrapMode.TileFlipXY })
                G.FillRectangle(b, r);
        }

        static void Gradient(GraphicsPath path, RectangleF r, Color top, Color bottom)
        {
            var br = new RectangleF(r.X, r.Y - 0.5f, r.Width, r.Height + 1);
            using (var b = new LinearGradientBrush(br, top, bottom, LinearGradientMode.Vertical) { WrapMode = WrapMode.TileFlipXY })
                G.FillPath(b, path);
        }

        /// 창 바탕: 은은한 세로 그라데이션 + 바깥 입체 테두리
        public static void Body(RectangleF r, Theme t)
        {
            Gradient(r, t.Body.Mixed(t.BodyLight, 0.18).C(), t.Body.Mixed(t.BodyDark, 0.25).C());
            Raised(r, t);
        }

        public static void Raised(RectangleF r, Theme t, bool pressed = false)
        {
            var light = (pressed ? t.BodyDark : t.BodyLight).C();
            var dark = (pressed ? t.BodyLight : t.BodyDark).C();
            var i = r.Inset(0.25f, 0.25f);
            Line(i.Left, i.Top, i.Right, i.Top, light);
            Line(i.Left, i.Top, i.Left, i.Bottom, light);
            Line(i.Left, i.Bottom, i.Right, i.Bottom, dark);
            Line(i.Right, i.Top, i.Right, i.Bottom, dark);
        }

        /// 움푹 들어간 판(LCD, 목록)
        public static void Sunken(RectangleF r, Theme t, Color fill)
        {
            Fill(r, fill);
            Raised(r, t, true);
        }

        static GraphicsPath RoundRect(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Button(RectangleF r, Theme t, bool pressed, bool highlighted = false)
        {
            var b = highlighted ? t.Button.Mixed(t.Accent, 0.25) : t.Button;
            var top = pressed ? b.Mixed(t.BodyDark, 0.25) : b.Mixed(t.BodyLight, 0.35);
            var bottom = pressed ? b.Mixed(t.BodyDark, 0.05) : b.Mixed(t.BodyDark, 0.2);
            using (var path = RoundRect(r, 1.2f))
            {
                Gradient(path, r, top.C(), bottom.C());
                using (var pen = new Pen(t.BodyDark.C(0.9), 0.5f)) G.DrawPath(pen, path);
            }
        }

        public static void TitleBar(RectangleF r, Theme t, bool active, string title)
        {
            var b = active ? t.TitleActive : t.TitleInactive;
            Gradient(r, b.Mixed(t.BodyLight, 0.25).C(), b.Mixed(t.BodyDark, 0.2).C());
            const float size = 7;
            float w = TextWidth(title, size, Weight.Bold);
            var textRect = new RectangleF(r.MidX() - w / 2 - 4, r.Top, w + 8, r.Height);
            // 제목 양옆의 가로줄 장식
            var grip = t.TitleText.Mixed(b, active ? 0.55 : 0.75).C();
            for (float y = r.Top + 4; y <= r.Bottom - 4; y += 2)
            {
                Line(r.Left + 18, y, textRect.Left, y, grip);
                Line(textRect.Right, y, r.Right - 34, y, grip);
            }
            Text(title, textRect, size, t.TitleText.Mixed(b, active ? 0 : 0.4).C(), Weight.Bold, Align.Center);
        }

        /// 제목줄 오른쪽 작은 버튼(메뉴·최소화·접기·닫기)
        public enum TitleButtonKind { Options, Minimize, Shade, Close }

        public static void TitleButton(RectangleF r, TitleButtonKind kind, Theme t, bool pressed)
        {
            Button(r, t, pressed);
            var c = t.ButtonText.C();
            var i = r.Inset(2.2f, 2.2f);
            switch (kind)
            {
                case TitleButtonKind.Options:
                    for (int k = 0; k < 3; k++)
                    {
                        float y = i.Top + k * i.Height / 2;
                        Line(i.Left, y, i.Right, y, c, 0.8f);
                    }
                    break;
                case TitleButtonKind.Minimize:
                    Line(i.Left, i.Bottom, i.Right, i.Bottom, c, 1);
                    break;
                case TitleButtonKind.Shade:
                    using (var p = new Pen(c, 0.7f)) G.DrawRectangle(p, i.X, i.Y, i.Width, i.Height);
                    Fill(new RectangleF(i.X, i.Y, i.Width, 1.2f), c);
                    break;
                case TitleButtonKind.Close:
                    Line(i.Left, i.Top, i.Right, i.Bottom, c, 0.9f);
                    Line(i.Right, i.Top, i.Left, i.Bottom, c, 0.9f);
                    break;
            }
        }

        // MARK: 글자

        static int Px(float size) => Math.Max(1, (int)Math.Round(size * K));

        public static float TextWidth(string s, float size, Weight weight = Weight.Regular, bool mono = false)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            IntPtr dc = Gdi.MeasureDC;
            IntPtr old = Gdi.SelectObject(dc, AppFonts.Font(Px(size), weight));
            float w = mono ? MonoWidths(dc, s, Px(size), weight, out _, out _) : RunsWidth(dc, AppFonts.Split(s), Px(size), weight);
            Gdi.SelectObject(dc, old);
            return w / K;
        }

        /// 숫자는 모두 가장 넓은 숫자 폭으로 잼(시계·재생 시간이 흔들리지 않게)
        /// 숫자는 본 글꼴에 있으므로 숫자 아닌 글자만 대체 글꼴을 따짐. dc에는 본 글꼴이 골라져 있어야 함
        static int MonoWidths(IntPtr dc, string s, int px, Weight weight, out int digit, out int[] widths)
        {
            digit = 0;
            for (char c = '0'; c <= '9'; c++) digit = Math.Max(digit, Gdi.Width(dc, c.ToString()));
            widths = new int[s.Length];
            int total = 0;
            for (int i = 0; i < s.Length; i++)
            {
                widths[i] = char.IsDigit(s[i]) ? digit : RunsWidth(dc, AppFonts.Split(s[i].ToString()), px, weight);
                total += widths[i];
            }
            return total;
        }

        /// 글꼴이 다른 조각들의 폭 합. 끝나면 dc의 글꼴을 본 글꼴로 되돌림
        static int RunsWidth(IntPtr dc, List<(string Text, int Font)> runs, int px, Weight weight)
        {
            int total = 0;
            foreach (var (text, f) in runs)
            {
                Gdi.SelectObject(dc, AppFonts.For(f, px, weight));
                total += Gdi.Width(dc, text);
            }
            Gdi.SelectObject(dc, AppFonts.Font(px, weight));
            return total;
        }

        /// 글꼴 조각들을 차례로 그림. 조각마다 자기 글꼴 높이로 세로 가운데를 맞춤
        static int DrawRuns(IntPtr hdc, List<(string Text, int Font)> runs, int x, float midY, ref Gdi.RECT clip, int px, Weight weight)
        {
            foreach (var (text, f) in runs)
            {
                Gdi.SelectObject(hdc, AppFonts.For(f, px, weight));
                Gdi.GetTextMetricsW(hdc, out Gdi.TEXTMETRIC tm);
                int y = (int)Math.Round(midY - tm.tmHeight / 2.0);
                Gdi.ExtTextOutW(hdc, x, y, 4, ref clip, text, text.Length, IntPtr.Zero);  // ETO_CLIPPED
                x += Gdi.Width(hdc, text);
            }
            Gdi.SelectObject(hdc, AppFonts.Font(px, weight));
            return x;
        }

        /// 원래 좌표의 칸 안에 한 줄 글자를 그림. 칸을 넘는 부분은 잘림
        public static void Text(string s, RectangleF r, float size, Color color, Weight weight = Weight.Regular,
            Align align = Align.Left, bool mono = false)
        {
            if (string.IsNullOrEmpty(s)) return;
            // 잘라내기 영역은 GDI에 따로 알려야 함
            RectangleF box = clips.Count > 0 ? RectangleF.Intersect(r, clips.Peek()) : r;
            if (box.Width <= 0 || box.Height <= 0) return;
            IntPtr hdc = G.GetHdc();
            try
            {
                int saved = Gdi.SaveDC(hdc);
                int px = Px(size);
                Gdi.SelectObject(hdc, AppFonts.Font(px, weight));
                Gdi.SetBkMode(hdc, 1);  // TRANSPARENT
                Gdi.SetTextColor(hdc, color.R | color.G << 8 | color.B << 16);
                Gdi.SetTextAlign(hdc, 0);  // TA_LEFT | TA_TOP
                var clip = new Gdi.RECT
                {
                    Left = (int)Math.Floor(box.Left * K),
                    Top = (int)Math.Floor(box.Top * K),
                    Right = (int)Math.Ceiling(box.Right * K),
                    Bottom = (int)Math.Ceiling(box.Bottom * K),
                };
                float midY = r.MidY() * K;
                int[] widths = null;
                int digit = 0;
                var runs = mono ? null : AppFonts.Split(s);
                int total = mono ? MonoWidths(hdc, s, px, weight, out digit, out widths) : RunsWidth(hdc, runs, px, weight);
                float left = r.Left * K, right = r.Right * K;
                int x = (int)Math.Round(align == Align.Left ? left : align == Align.Right ? right - total : (left + right - total) / 2);
                if (!mono)
                {
                    DrawRuns(hdc, runs, x, midY, ref clip, px, weight);
                }
                else
                {
                    for (int i = 0; i < s.Length; i++)
                    {
                        string ch = s[i].ToString();
                        int cx = x;
                        if (char.IsDigit(s[i])) cx += (digit - Gdi.Width(hdc, ch)) / 2;
                        DrawRuns(hdc, AppFonts.Split(ch), cx, midY, ref clip, px, weight);
                        x += widths[i];
                    }
                }
                Gdi.RestoreDC(hdc, saved);
            }
            finally { G.ReleaseHdc(hdc); }
        }

        /// 켜짐 표시등
        public static void Led(RectangleF r, bool on, Theme t)
        {
            var c = on ? t.Accent : t.Accent.Mixed(t.BodyDark, 0.8);
            if (on)
                using (var glow = new SolidBrush(t.Accent.C(0.35))) G.FillEllipse(glow, r.Inset(-0.8f, -0.8f));
            using (var b = new SolidBrush(c.C())) G.FillEllipse(b, r);
        }

        // MARK: 재생 조작 아이콘

        public enum Glyph { Previous, Play, Pause, Stop, Next, Eject, Download, Connect }

        public static void DrawIcon(Glyph kind, RectangleF r, Color c)
        {
            float s = Math.Min(r.Width, r.Height);
            var box = new RectangleF(r.MidX() - s / 2, r.MidY() - s / 2, s, s);
            float w = box.Width;
            using (var b = new SolidBrush(c))
            {
                void Tri(float x0, float x1, bool right)
                {
                    PointF[] pts = right
                        ? new[] { new PointF(x0, box.Top), new PointF(x1, box.MidY()), new PointF(x0, box.Bottom) }
                        : new[] { new PointF(x1, box.Top), new PointF(x0, box.MidY()), new PointF(x1, box.Bottom) };
                    G.FillPolygon(b, pts);
                }
                switch (kind)
                {
                    case Glyph.Play:
                        Tri(box.Left + w * 0.15f, box.Right - w * 0.05f, true);
                        break;
                    case Glyph.Pause:
                        G.FillRectangle(b, box.Left + w * 0.15f, box.Top, w * 0.25f, box.Height);
                        G.FillRectangle(b, box.Right - w * 0.4f, box.Top, w * 0.25f, box.Height);
                        break;
                    case Glyph.Stop:
                        G.FillRectangle(b, box.Inset(w * 0.08f, w * 0.08f));
                        break;
                    case Glyph.Previous:
                        G.FillRectangle(b, box.Left, box.Top, w * 0.14f, box.Height);
                        Tri(box.Left + w * 0.12f, box.MidX() + w * 0.06f, false);
                        Tri(box.MidX(), box.Right, false);
                        break;
                    case Glyph.Next:
                        Tri(box.Left, box.MidX(), true);
                        Tri(box.MidX() - w * 0.06f, box.Right - w * 0.12f, true);
                        G.FillRectangle(b, box.Right - w * 0.14f, box.Top, w * 0.14f, box.Height);
                        break;
                    case Glyph.Eject:
                        G.FillPolygon(b, new[] { new PointF(box.Left, box.Top + w * 0.62f), new PointF(box.MidX(), box.Top), new PointF(box.Right, box.Top + w * 0.62f) });
                        G.FillRectangle(b, box.Left, box.Bottom - w * 0.22f, w, w * 0.22f);
                        break;
                    case Glyph.Download:
                        // 받침으로 내려오는 화살표
                        G.FillRectangle(b, box.MidX() - w * 0.1f, box.Top, w * 0.2f, w * 0.4f);
                        G.FillPolygon(b, new[] { new PointF(box.Left + w * 0.2f, box.Top + w * 0.36f), new PointF(box.Right - w * 0.2f, box.Top + w * 0.36f), new PointF(box.MidX(), box.Top + w * 0.72f) });
                        G.FillRectangle(b, box.Left, box.Bottom - w * 0.16f, w, w * 0.16f);
                        G.FillRectangle(b, box.Left, box.Bottom - w * 0.4f, w * 0.14f, w * 0.4f);
                        G.FillRectangle(b, box.Right - w * 0.14f, box.Bottom - w * 0.4f, w * 0.14f, w * 0.4f);
                        break;
                    case Glyph.Connect:
                        // 전기 플러그: 두 갈래 핀, 몸통, 줄
                        G.FillRectangle(b, box.Left + w * 0.22f, box.Top, w * 0.14f, w * 0.3f);
                        G.FillRectangle(b, box.Right - w * 0.36f, box.Top, w * 0.14f, w * 0.3f);
                        G.FillRectangle(b, box.Left + w * 0.06f, box.Top + w * 0.3f, w * 0.88f, w * 0.16f);
                        G.FillPolygon(b, new[]
                        {
                            new PointF(box.Left + w * 0.16f, box.Top + w * 0.46f), new PointF(box.Right - w * 0.16f, box.Top + w * 0.46f),
                            new PointF(box.Right - w * 0.32f, box.Top + w * 0.74f), new PointF(box.Left + w * 0.32f, box.Top + w * 0.74f),
                        });
                        G.FillRectangle(b, box.MidX() - w * 0.07f, box.Top + w * 0.74f, w * 0.14f, w * 0.26f);
                        break;
                }
            }
        }

        // MARK: 슬라이더

        /// 가로 슬라이더 홈과 채움. fraction은 0~1
        public static void HTrack(RectangleF r, Theme t, float fraction, Color color, bool fromCenter = false)
        {
            var groove = new RectangleF(r.Left, r.MidY() - 2, r.Width, 4);
            Sunken(groove, t, t.Display.C());
            var inner = groove.Inset(0.75f, 0.75f);
            RectangleF bar;
            if (fromCenter)
            {
                float mid = inner.MidX();
                float x = inner.Left + inner.Width * fraction;
                bar = new RectangleF(Math.Min(mid, x), inner.Top, Math.Abs(x - mid), inner.Height);
            }
            else bar = new RectangleF(inner.Left, inner.Top, inner.Width * fraction, inner.Height);
            Fill(bar, color);
        }

        public static void Thumb(RectangleF r, Theme t, bool pressed)
        {
            Button(r, t, pressed, pressed);
            var c = t.ButtonText.Mixed(t.Button, 0.4).C();
            for (int k = -1; k <= 1; k++)
            {
                float x = r.MidX() + k * 1.6f;
                Line(x, r.Top + 2.5f, x, r.Bottom - 2.5f, c);
            }
        }

        /// Winamp 볼륨처럼 낮으면 초록, 높으면 빨강
        public static Color LevelColor(double v, Theme t)
        {
            RGB green = t.Vis[17], yellow = t.Vis[9], red = t.Vis[2];
            return (v < 0.5 ? green.Mixed(yellow, v * 2) : yellow.Mixed(red, (v - 0.5) * 2)).C();
        }

        /// 크기 조절 손잡이(오른쪽 아래 빗금)
        public static void Grip(RectangleF r, Theme t)
        {
            var c = t.BodyLight.C();
            var d = t.BodyDark.C();
            for (int k = 0; k < 3; k++)
            {
                float o = k * 2.5f;
                Line(r.Right - 1 - o, r.Bottom - 0.5f, r.Right - 0.5f, r.Bottom - 1 - o, c, 0.6f);
                Line(r.Right - 0.3f - o, r.Bottom - 0.2f, r.Right - 0.2f, r.Bottom - 0.3f - o, d, 0.4f);
            }
        }
    }
}
