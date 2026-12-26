using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using SoriAmp.Core;
using static SoriAmp.UI.Draw;

namespace SoriAmp.UI
{
    /// 메인 창. 배치는 Winamp 2.x 메인 창(275×116)과 같음
    sealed class MainView : SkinForm
    {
        // 원래 좌표의 배치
        static class L
        {
            public static readonly RectangleF Options = R(6, 3, 9, 9);
            public static readonly RectangleF Minimize = R(244, 3, 9, 9);
            public static readonly RectangleF Shade = R(254, 3, 9, 9);
            public static readonly RectangleF Close = R(264, 3, 9, 9);
            public static readonly RectangleF Clutter = R(10, 22, 8, 43);
            public static readonly RectangleF Lcd = R(20, 22, 84, 42);
            public static readonly RectangleF Status = R(24, 28, 8, 8);
            public static readonly RectangleF Time = R(36, 24, 64, 16);
            public static readonly RectangleF Vis = R(24, 44, 76, 16);
            // 앨범 아트 모드
            public static readonly RectangleF Art = R(22, 24, 38, 38);
            public static readonly RectangleF ArtStatus = R(63, 26, 6, 6);
            public static readonly RectangleF ArtTime = R(62, 31, 39, 12);
            public static readonly RectangleF ArtVis = R(64, 45, 36, 15);
            public static readonly RectangleF Marquee = R(109, 23, 157, 13);
            public static readonly RectangleF Kbps = R(109, 40, 20, 10);
            public static readonly RectangleF Khz = R(153, 40, 16, 10);
            public static readonly RectangleF Mono = R(205, 40, 26, 10);
            public static readonly RectangleF Stereo = R(233, 40, 33, 10);
            public static readonly RectangleF Volume = R(107, 57, 68, 13);
            public static readonly RectangleF Balance = R(177, 57, 38, 13);
            public static readonly RectangleF EqButton = R(219, 58, 23, 12);
            public static readonly RectangleF PlButton = R(243, 58, 23, 12);
            public static readonly RectangleF Seek = R(16, 72, 248, 10);
            public static readonly (string Id, Glyph Icon, RectangleF Rect)[] Transport =
            {
                ("prev", Glyph.Previous, R(16, 88, 23, 18)),
                ("play", Glyph.Play, R(39, 88, 23, 18)),
                ("pause", Glyph.Pause, R(62, 88, 23, 18)),
                ("stop", Glyph.Stop, R(85, 88, 23, 18)),
                ("next", Glyph.Next, R(108, 88, 22, 18)),
                ("eject", Glyph.Eject, R(133, 89, 20, 16)),
                ("download", Glyph.Download, R(153, 89, 20, 16)),
                ("mcp", Glyph.Connect, R(173, 89, 20, 16)),
            };
            public static readonly RectangleF Shuffle = R(195, 89, 34, 15);
            public static readonly RectangleF Repeat = R(230, 89, 20, 15);
            public static readonly RectangleF Logo = R(250, 89, 15, 16);
            public static readonly RectangleF Grip = R(265, 106, 10, 10);
            public static readonly string[] ClutterLetters = { "O", "A", "I", "D", "V" };
            public const float ThumbW = 14;
            public const float SeekThumbW = 29;
        }

        // 접힌(한 줄) 상태의 배치
        static class S
        {
            public static readonly RectangleF Title = R(18, 2, 87, 10);
            public static readonly RectangleF Time = R(107, 2, 40, 10);
            public static readonly (string Id, Glyph Icon, RectangleF Rect)[] Transport =
            {
                ("prev", Glyph.Previous, R(150, 3, 8, 8)),
                ("play", Glyph.Play, R(159, 3, 8, 8)),
                ("pause", Glyph.Pause, R(168, 3, 8, 8)),
                ("stop", Glyph.Stop, R(177, 3, 8, 8)),
                ("next", Glyph.Next, R(186, 3, 8, 8)),
                ("eject", Glyph.Eject, R(195, 3, 8, 8)),
                ("download", Glyph.Download, R(204, 3, 8, 8)),
                ("mcp", Glyph.Connect, R(213, 3, 8, 8)),
            };
            public static readonly RectangleF Seek = R(223, 4, 19, 6);
        }

        double? dragValue;   // 끄는 동안의 슬라이더 값
        float marqueeOffset;
        string lastMarqueeText = "";
        int flashFrames;
        /// 앨범 아트 모드에서 보여 줄 커버. 커버가 없는 곡은 보통 배치로 그림
        Image ShownArt => Controller.VisMode == VisMode.Artwork ? Controller.Artwork : null;
        readonly float[] bars = new float[19];
        readonly float[] peaks = new float[19];
        readonly SpectrumAnalyzer analyzer = new SpectrumAnalyzer(1024);

        public MainView() : base(WindowKind.Main) { }

        protected override RectangleF? ResizeRect => IsShaded ? (RectangleF?)null : L.Grip;

        static double Now => (Environment.TickCount & int.MaxValue) / 1000.0;

        // MARK: 그리기

        protected override void DrawContent()
        {
            var t = Theme;
            var size = BaseSize;
            Body(new RectangleF(PointF.Empty, size), t);
            if (IsShaded)
            {
                DrawShaded(t);
                return;
            }
            TitleBar(R(0, 0, 275, 14), t, IsActive, "Hossam SoriAmp");
            TitleButton(L.Options, TitleButtonKind.Options, t, IsPressed("options"));
            TitleButton(L.Minimize, TitleButtonKind.Minimize, t, IsPressed("minimize"));
            TitleButton(L.Shade, TitleButtonKind.Shade, t, IsPressed("shade"));
            TitleButton(L.Close, TitleButtonKind.Close, t, IsPressed("close"));

            DrawClutter(t);
            DrawLCD(t);
            DrawInfo(t);
            DrawSliders(t);
            DrawToggles(t);
            DrawTransport(t);
            DrawLogo(t);
            Grip(L.Grip, t);
        }

        void DrawClutter(Theme t)
        {
            Sunken(L.Clutter, t, t.Body.Mixed(t.BodyDark, 0.4).C());
            var wm = WindowManager.Shared;
            bool[] on = { false, wm.AlwaysOnTop, false, wm.Scale >= 3.5, false };
            for (int i = 0; i < 5; i++)
            {
                var r = R(L.Clutter.Left, L.Clutter.Top + 1 + i * 8.2f, 8, 8);
                bool lit = on[i] || IsPressed("clutter" + i);
                Text(L.ClutterLetters[i], r, 5.5f, (lit ? t.Accent : t.ButtonText.Mixed(t.Body, 0.4)).C(), Weight.Bold, Align.Center);
            }
        }

        void DrawLCD(Theme t)
        {
            Sunken(L.Lcd, t, t.Display.C());
            // 앨범 아트 모드: 왼쪽에 커버, 오른쪽에 상태·시간·작은 스펙트럼
            var art = ShownArt;
            if (art != null) Image(art, L.Art);
            var status = art == null ? L.Status : L.ArtStatus;
            var timeRect = art == null ? L.Time : L.ArtTime;
            // 커버 옆은 좁아서 100분이 넘으면 글자를 줄임
            float timeSize = art == null ? 14.5f : Controller.Duration >= 6000 ? 8.5f : 10;
            var c = t.DisplayText.C();
            if (Controller.IsResolving)
            {
                bool phase = (int)(Now * 4) % 2 == 0;
                DrawIcon(Glyph.Play, status, phase ? c : t.DisplayDim.C());
            }
            else if (Controller.IsPlaying) DrawIcon(Glyph.Play, status, c);
            else if (Controller.IsPaused) DrawIcon(Glyph.Pause, status, c);
            else DrawIcon(Glyph.Stop, status, t.DisplayDim.C());
            // 시간: 일시정지 중에는 깜빡임
            if (Controller.Engine.HasSource && !(Controller.IsPaused && (int)(Now * 2) % 2 == 1))
            {
                double cur = Controller.CurrentTime, dur = Controller.Duration;
                bool remaining = Controller.ShowRemaining && dur > 0;
                string s = (remaining ? "-" : " ") + TimeFormat.Clock(remaining ? dur - cur : cur);
                Text(s, timeRect, timeSize, c, Weight.SemiBold, Align.Right, true);
            }
            DrawVis(t, art == null ? L.Vis : L.ArtVis, art == null ? 19 : 9, art == null);
        }

        void DrawVis(Theme t, RectangleF r, int bandCount, bool showDots)
        {
            var mode = Controller.VisMode;
            // 바탕 점무늬
            if (showDots)
                using (var dots = new SolidBrush(t.Vis[1].C()))
                    for (float y = r.Top + 1; y < r.Bottom; y += 2)
                        for (float x = r.Left + 1; x < r.Right; x += 2)
                            G.FillRectangle(dots, x, y, 0.5f, 0.5f);
            if (mode == VisMode.Off) return;
            var snap = Controller.Engine.VisSnapshot();
            // 앨범 아트 모드에서도 커버 옆에 작은 스펙트럼을 보여 줌(커버가 없으면 일반 스펙트럼)
            if (mode == VisMode.Spectrum || mode == VisMode.Artwork)
            {
                var fresh = analyzer.Bands(snap.Samples, bandCount, snap.Rate);
                float fall = (float)(0.02 + Controller.VisFalloff * 0.06);
                for (int i = 0; i < bandCount; i++)
                {
                    bars[i] = Math.Max(fresh[i], bars[i] - fall);
                    peaks[i] = Math.Max(bars[i], peaks[i] - fall * 0.35f);
                    float h = bars[i] * r.Height;
                    float x = r.Left + i * 4;
                    // 위는 빨강, 아래는 초록: 높이에 따라 색 줄을 쌓음
                    int rows = (int)Math.Ceiling(h);
                    for (int row = 0; row < rows; row++)
                    {
                        float yy = r.Bottom - (row + 1);
                        int idx = 2 + Math.Min(15, Math.Max(0, (int)r.Height - 1 - row));
                        Fill(R(x, Math.Max(yy, r.Bottom - h), 3, Math.Min(1, h - row)), t.Vis[idx].C());
                    }
                    if (Controller.VisPeaks && peaks[i] > 0.02f)
                    {
                        float py = r.Bottom - peaks[i] * r.Height;
                        Fill(R(x, Math.Max(r.Top, py - 0.75f), 3, 0.75f), t.Vis[23].C());
                    }
                }
            }
            else
            {
                var s = snap.Samples;
                if (s.Length == 0) return;
                const int n = 76;
                var pts = new PointF[n];
                for (int i = 0; i < n; i++)
                {
                    float v = Math.Max(-1, Math.Min(1, s[i * s.Length / n] * 1.6f));
                    pts[i] = new PointF(r.Left + i, r.MidY() - v * (r.Height / 2 - 0.5f));
                }
                using (var p = new Pen(t.Vis[18].C(), 0.6f)) G.DrawLines(p, pts);
            }
        }

        void DrawInfo(Theme t)
        {
            Sunken(L.Marquee, t, t.Display.C());
            DrawMarquee(Controller.ActiveFlash ?? Controller.MarqueeText, L.Marquee.Inset(2, 0), t);

            Sunken(L.Kbps, t, t.Display.C());
            Sunken(L.Khz, t, t.Display.C());
            bool has = Controller.Engine.HasSource;
            if (has)
            {
                int k = Controller.Kbps;
                string kbps = k > 0 ? (k > 999 ? (k / 1000) + "M" : k.ToString()) : "";
                Text(kbps, L.Kbps, 6.5f, t.DisplayText.C(), Weight.Medium, Align.Center, true);
                Text(Controller.Khz > 0 ? Controller.Khz.ToString() : "", L.Khz, 6.5f, t.DisplayText.C(), Weight.Medium, Align.Center, true);
            }
            Text("kbps", R(L.Kbps.Right + 1.5f, L.Kbps.Top, 20, 10), 5.5f, t.ButtonText.C());
            Text("kHz", R(L.Khz.Right + 1.5f, L.Khz.Top, 20, 10), 5.5f, t.ButtonText.C());
            int ch = has ? Controller.Channels : 0;
            Text("MONO", L.Mono, 5.5f, (ch == 1 ? t.Accent : t.DisplayDim).C(), Weight.Bold, Align.Center);
            Text("STEREO", L.Stereo, 5.5f, (ch >= 2 ? t.Accent : t.DisplayDim).C(), Weight.Bold, Align.Center);
        }

        void DrawMarquee(string text, RectangleF r, Theme t)
        {
            const float size = 7.5f;
            float w = TextWidth(text, size, Weight.Medium);
            PushClip(r);
            if (text != lastMarqueeText)
            {
                lastMarqueeText = text;
                marqueeOffset = 0;
                flashFrames = 0;
            }
            if (w > r.Width && Controller.ActiveFlash != null)
            {
                // 긴 안내는 1초 멈췄다가 끝까지 한 번 흐름. 시간은 ShowFlash가 글 길이에 맞춰 늘려 둠
                if (++flashFrames > 30) marqueeOffset = Math.Min(w - r.Width, marqueeOffset + 1.2f);
                Text(text, R(r.Left - marqueeOffset, r.Top, w + 2, r.Height), size, t.DisplayText.C(), Weight.Medium);
            }
            else if (w > r.Width && Controller.ScrollTitle)
            {
                const float gap = 30;
                marqueeOffset += 0.6f;
                if (marqueeOffset > w + gap) marqueeOffset = 0;
                for (int k = 0; k < 2; k++)
                {
                    float x = r.Left - marqueeOffset + k * (w + gap);
                    Text(text, R(x, r.Top, w + 2, r.Height), size, t.DisplayText.C(), Weight.Medium);
                }
            }
            else Text(text, R(r.Left, r.Top, Math.Max(w + 2, r.Width), r.Height), size, t.DisplayText.C(), Weight.Medium);
            PopClip();
        }

        double SliderValue(string id)
        {
            if (pressedID == id && dragValue is double v) return v;
            switch (id)
            {
                case "volume": return Controller.Volume;
                case "balance": return Controller.Balance;
                default:
                    double d = Controller.Duration;
                    return d > 0 ? Math.Min(1, Controller.CurrentTime / d) : 0;
            }
        }

        void DrawSliders(Theme t)
        {
            // 볼륨
            double v = SliderValue("volume");
            HTrack(L.Volume, t, (float)v, LevelColor(v, t));
            Thumb(R(L.Volume.Left + (float)v * (L.Volume.Width - L.ThumbW), L.Volume.Top + 1, L.ThumbW, 11), t, pressedID == "volume");
            // 밸런스: 가운데에서 벌어지는 만큼 채움
            double b = SliderValue("balance");
            HTrack(L.Balance, t, (float)((b + 1) / 2), LevelColor(Math.Abs(b), t), true);
            Thumb(R(L.Balance.Left + (float)((b + 1) / 2) * (L.Balance.Width - L.ThumbW), L.Balance.Top + 1, L.ThumbW, 11), t, pressedID == "balance");
            // 탐색 막대
            var groove = L.Seek.Inset(0, 2);
            Sunken(groove, t, t.Display.C());
            if (Controller.Engine.CanSeek && Controller.Duration > 0)
            {
                float f = (float)SliderValue("seek");
                Fill(R(groove.Left + 0.75f, groove.Top + 0.75f, (groove.Width - 1.5f) * f, groove.Height - 1.5f), t.Accent.Mixed(t.Display, 0.55).C());
                Thumb(R(L.Seek.Left + f * (L.Seek.Width - L.SeekThumbW), L.Seek.Top, L.SeekThumbW, L.Seek.Height), t, pressedID == "seek");
            }
        }

        void DrawToggles(Theme t)
        {
            var wm = WindowManager.Shared;
            Toggle(L.EqButton, "EQ", wm.IsVisible(WindowKind.EQ), "eqbtn", t);
            Toggle(L.PlButton, "PL", wm.IsVisible(WindowKind.Playlist), "plbtn", t);
            Toggle(L.Shuffle, "SHUFFLE", Controller.Shuffle, "shuffle", t);
            Toggle(L.Repeat, "REP", Controller.RepeatOn, "repeat", t);
        }

        void Toggle(RectangleF r, string label, bool on, string id, Theme t)
        {
            Button(r, t, IsPressed(id));
            Led(R(r.Left + 3, r.MidY() - 1.25f, 2.5f, 2.5f), on, t);
            Text(label, R(r.Left + 6, r.Top, r.Width - 7, r.Height), 5.5f, t.ButtonText.C(), Weight.Bold, Align.Center);
        }

        void DrawTransport(Theme t)
        {
            foreach (var (id, icon, r) in L.Transport)
            {
                Button(r, t, IsPressed(id));
                float s = id == "eject" || id == "download" || id == "mcp" ? 6.5f : 7;
                DrawIcon(icon, R(r.MidX() - s / 2, r.MidY() - s / 2, s, s), t.ButtonText.C());
            }
        }

        /// 로고: 동심원 음파
        void DrawLogo(Theme t)
        {
            var r = L.Logo;
            var center = new PointF(r.Left + 6, r.MidY());
            Fill(R(center.X - 1.4f, center.Y - 1.4f, 2.8f, 2.8f), t.Accent.C());
            for (int k = 1; k <= 3; k++)
            {
                float rad = k * 2.8f;
                using (var p = new Pen(t.Accent.C(1 - k * 0.22), 0.8f))
                    G.DrawArc(p, center.X - rad, center.Y - rad, rad * 2, rad * 2, -45, 90);
            }
        }

        void DrawShaded(Theme t)
        {
            var bar = R(0, 0, 275, 14);
            var b = IsActive ? t.TitleActive : t.TitleInactive;
            Gradient(bar, b.Mixed(t.BodyLight, 0.25).C(), b.Mixed(t.BodyDark, 0.2).C());
            TitleButton(L.Options, TitleButtonKind.Options, t, IsPressed("options"));
            Sunken(S.Title, t, t.Display.C());
            DrawMarquee(Controller.ActiveFlash ?? Controller.MarqueeText, S.Title.Inset(1.5f, 0), t);
            Sunken(S.Time, t, t.Display.C());
            if (Controller.Engine.HasSource)
                Text(TimeFormat.Clock(Controller.CurrentTime), S.Time, 7.5f, t.DisplayText.C(), Weight.SemiBold, Align.Center, true);
            foreach (var (id, icon, r) in S.Transport)
                DrawIcon(icon, r.Inset(1.2f, 1.2f), (IsPressed(id) ? t.Accent : t.TitleText).C());
            Sunken(S.Seek, t, t.Display.C());
            if (Controller.Duration > 0)
            {
                float f = (float)SliderValue("seek");
                Fill(R(S.Seek.Left + 0.5f, S.Seek.Top + 0.5f, (S.Seek.Width - 1) * f, S.Seek.Height - 1), t.Accent.C());
            }
            TitleButton(L.Minimize, TitleButtonKind.Minimize, t, IsPressed("minimize"));
            TitleButton(L.Shade, TitleButtonKind.Shade, t, IsPressed("shade"));
            TitleButton(L.Close, TitleButtonKind.Close, t, IsPressed("close"));
        }

        // MARK: 마우스

        /// 누를 수 있는 곳 목록(id, 영역)
        List<(string Id, RectangleF Rect)> HitAreas
        {
            get
            {
                var a = new List<(string, RectangleF)> { ("options", L.Options), ("minimize", L.Minimize), ("shade", L.Shade), ("close", L.Close) };
                if (IsShaded)
                {
                    a.AddRange(S.Transport.Select(x => (x.Id, x.Rect)));
                    a.Add(("seek", S.Seek));
                    return a;
                }
                for (int i = 0; i < 5; i++) a.Add(("clutter" + i, R(L.Clutter.Left, L.Clutter.Top + 1 + i * 8.2f, 8, 8)));
                a.AddRange(L.Transport.Select(x => (x.Id, x.Rect)));
                // 앨범 아트 모드에서는 시간이 오른쪽에 작게 나오고 나머지는 커버와 작은 스펙트럼임
                bool art = ShownArt != null;
                a.AddRange(new[]
                {
                    ("time", art ? L.ArtTime : L.Time), ("vis", art ? L.Lcd : L.Vis), ("volume", L.Volume), ("balance", L.Balance), ("seek", L.Seek),
                    ("eqbtn", L.EqButton), ("plbtn", L.PlButton), ("shuffle", L.Shuffle), ("repeat", L.Repeat), ("logo", L.Logo),
                });
                return a;
            }
        }

        RectangleF? Rect(string id)
        {
            foreach (var (i, r) in HitAreas) if (i == id) return r;
            return null;
        }

        readonly ToolTip tip = new ToolTip();
        string tipText;

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            string text = Rect("mcp") is RectangleF r && r.Contains(BasePoint(e.Location)) ? "AI 연결 (MCP 등록)" : null;
            if (text == tipText) return;  // 움직일 때마다 다시 넣으면 깜빡임
            tipText = text;
            tip.SetToolTip(this, text);
        }

        protected override bool ControlDown(PointF p, MouseEventArgs e)
        {
            var hit = HitAreas.FirstOrDefault(h => h.Rect.Contains(p));
            string id = hit.Id;
            if (id == null) return false;
            if (id == "seek" && !Controller.Engine.CanSeek) return false;
            pressedID = id;
            pressedInside = true;
            switch (id)
            {
                case "time":
                    Controller.ShowRemaining = !Controller.ShowRemaining;
                    pressedID = null;
                    break;
                case "vis":
                    var all = VisModes.All;
                    Controller.VisMode = all[(Array.IndexOf(all, Controller.VisMode) + 1) % all.Length];
                    pressedID = null;
                    break;
                case "volume":
                case "balance":
                case "seek":
                    UpdateSlider(id, p);
                    break;
                case "options":
                    pressedID = null;
                    Menus.Show(Menus.MainMenu(), this, L.Options.Left, L.Options.Bottom);
                    break;
                case "clutter0":
                    pressedID = null;
                    Menus.Show(Menus.MainMenu(), this, L.Clutter.Right, L.Clutter.Top);
                    break;
                case "clutter4":
                    pressedID = null;
                    Menus.Show(Menus.VisMenu(), this, L.Clutter.Right, L.Clutter.Top + 33);
                    break;
            }
            Invalidate();
            return true;
        }

        protected override void ControlDragged(PointF p, MouseEventArgs e)
        {
            if (pressedID == null || !(Rect(pressedID) is RectangleF r)) return;
            if (pressedID == "volume" || pressedID == "balance" || pressedID == "seek") UpdateSlider(pressedID, p);
            else pressedInside = r.Contains(p);
            Invalidate();
        }

        protected override void ControlUp(PointF p, MouseEventArgs e)
        {
            string id = pressedID;
            double? v = dragValue;
            pressedID = null;
            dragValue = null;
            Invalidate();
            if (id == null || !(Rect(id) is RectangleF r)) return;
            if (id == "seek" && v is double sv)
            {
                Controller.Seek(sv * Controller.Duration);
                return;
            }
            if (!r.Contains(p) || id == "volume" || id == "balance") return;
            Perform(id, e);
        }

        void UpdateSlider(string id, PointF p)
        {
            var r = Rect(id).Value;
            float thumb = id == "seek" ? (IsShaded ? 0 : L.SeekThumbW) : L.ThumbW;
            double f = Math.Max(0, Math.Min(1, (p.X - r.Left - thumb / 2) / Math.Max(1, r.Width - thumb)));
            switch (id)
            {
                case "volume":
                    Controller.Volume = f;
                    dragValue = f;
                    Controller.ShowFlash($"볼륨: {(int)Math.Round(f * 100)}%");
                    break;
                case "balance":
                    double b = f * 2 - 1;
                    if (Math.Abs(b) < 0.08) b = 0;  // 가운데 근처는 정확히 가운데로
                    Controller.Balance = b;
                    dragValue = b;
                    int pct = (int)Math.Round(Math.Abs(b) * 100);
                    Controller.ShowFlash(b == 0 ? "밸런스: 가운데" : $"밸런스: {pct}% {(b < 0 ? "왼쪽" : "오른쪽")}");
                    break;
                default:
                    dragValue = f;
                    double d = Controller.Duration;
                    Controller.ShowFlash($"탐색: {TimeFormat.Clock(f * d)}/{TimeFormat.Clock(d)} ({(int)(f * 100)}%)");
                    break;
            }
        }

        void Perform(string id, MouseEventArgs e)
        {
            var wm = WindowManager.Shared;
            switch (id)
            {
                case "prev":
                case "next": Controller.TransportButton(id); break;
                case "play": Controller.Play(); break;
                case "pause": Controller.Pause(); break;
                case "stop": Controller.Stop(); break;
                case "eject": Menus.OpenFiles(true); break;
                case "download": DownloadWindow.Show(); break;
                case "mcp": McpPanel.Show(); break;
                case "eqbtn": wm.ToggleVisible(WindowKind.EQ); break;
                case "plbtn": wm.ToggleVisible(WindowKind.Playlist); break;
                case "shuffle": Controller.Shuffle = !Controller.Shuffle; break;
                case "repeat": Controller.RepeatOn = !Controller.RepeatOn; break;
                case "logo": Menus.ShowAbout(); break;
                case "minimize": wm.MinimizeAll(); break;
                case "shade": wm.ToggleShade(WindowKind.Main); break;
                case "close": Close(); break;
                case "clutter1": wm.SetAlwaysOnTop(!wm.AlwaysOnTop); break;
                case "clutter2": FileInfoPanel.Show(Controller.CurrentTrack); break;
                case "clutter3": wm.SetScale(wm.Scale >= 3.5 ? wm.Scale / 2 : wm.Scale * 2); break;
            }
        }

        protected override void Dropped(List<string> items, PointF p)
        {
            // 메인 창에 놓으면 목록을 바꾸고 바로 재생(Winamp와 같음)
            Controller.Add(items, true);
        }
    }
}
