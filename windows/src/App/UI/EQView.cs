using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using SoriAmp.Core;
using static SoriAmp.UI.Draw;

namespace SoriAmp.UI
{
    /// 이퀄라이저 창. 배치는 Winamp 2.x EQ 창(275×116)과 같음
    sealed class EQView : SkinForm
    {
        static class L
        {
            public static readonly RectangleF Shade = R(254, 3, 9, 9);
            public static readonly RectangleF Close = R(264, 3, 9, 9);
            public static readonly RectangleF On = R(14, 18, 26, 12);
            public static readonly RectangleF Auto = R(40, 18, 32, 12);
            public static readonly RectangleF Graph = R(86, 17, 113, 19);
            public static readonly RectangleF Presets = R(217, 18, 44, 12);
            public static readonly RectangleF Headroom = R(202, 33, 59, 3);
            public static readonly RectangleF Preamp = R(21, 38, 14, 63);
            public const float Thumb = 11;
            public static RectangleF Band(int i) => R(78 + i * 18, 38, 14, 63);
        }

        int? dragIndex;  // -1은 프리앰프

        public EQView() : base(WindowKind.EQ) { }

        // MARK: 그리기

        protected override void DrawContent()
        {
            var t = Theme;
            Body(new RectangleF(PointF.Empty, BaseSize), t);
            if (IsShaded)
            {
                TitleBar(R(0, 0, 275, 14), t, IsActive, "이퀄라이저 " + (Controller.EqOn ? "켜짐" : "꺼짐"));
                TitleButton(L.Shade, TitleButtonKind.Shade, t, IsPressed("shade"));
                TitleButton(L.Close, TitleButtonKind.Close, t, IsPressed("close"));
                return;
            }
            TitleBar(R(0, 0, 275, 14), t, IsActive, "이퀄라이저");
            TitleButton(L.Shade, TitleButtonKind.Shade, t, IsPressed("shade"));
            TitleButton(L.Close, TitleButtonKind.Close, t, IsPressed("close"));

            Toggle(L.On, "ON", Controller.EqOn, "on", t);
            Toggle(L.Auto, "AUTO", Controller.EqAuto, "auto", t);
            Button(L.Presets, t, IsPressed("presets"));
            Text("프리셋", L.Presets, 6, t.ButtonText.C(), Weight.Bold, Align.Center);
            DrawGraph(t);

            // 찌그러짐 방지 표시
            Led(R(L.Headroom.Left, L.Headroom.Top - 0.5f, 3, 3), Controller.EqHeadroom, t);
            Text("클리핑 방지", R(L.Headroom.Left + 4, L.Headroom.Top - 2.5f, 55, 7), 4.8f, t.BodyText.Mixed(t.Body, 0.25).C());

            // dB 눈금
            var labelColor = t.BodyText.Mixed(t.Body, 0.2).C();
            Text("+12db", R(42, 37, 30, 8), 5, labelColor);
            Text("+0db", R(42, 65.5f, 30, 8), 5, labelColor);
            Text("-12db", R(42, 94, 30, 8), 5, labelColor);

            Slider(L.Preamp, Controller.Preamp, -1, t);
            Text("PREAMP", R(L.Preamp.Left - 8, 104, 30, 7), 4.8f, labelColor, Weight.Medium, Align.Center);
            for (int i = 0; i < 10; i++)
            {
                var r = L.Band(i);
                Slider(r, Controller.EqBands[i], i, t);
                Text(EQPreset.Labels[i], R(r.Left - 4, 104, r.Width + 8, 7), 5, labelColor, Weight.Medium, Align.Center);
            }
        }

        void Toggle(RectangleF r, string label, bool on, string id, Theme t)
        {
            Button(r, t, IsPressed(id));
            Led(R(r.Left + 3, r.MidY() - 1.25f, 2.5f, 2.5f), on, t);
            Text(label, R(r.Left + 6, r.Top, r.Width - 7, r.Height), 5.5f, t.ButtonText.C(), Weight.Bold, Align.Center);
        }

        static float Y(double value, RectangleF r) => r.Top + (float)((12 - value) / 24) * (r.Height - L.Thumb);

        void Slider(RectangleF r, double value, int index, Theme t)
        {
            var groove = R(r.MidX() - 2, r.Top, 4, r.Height);
            Sunken(groove, t, t.Display.C());
            float thumbY = Y(value, r);
            float center = Y(0, r) + L.Thumb / 2;
            float ty = thumbY + L.Thumb / 2;
            Fill(R(groove.Left + 0.75f, Math.Min(center, ty), groove.Width - 1.5f, Math.Abs(ty - center)), LevelColor(Math.Abs(value) / 12, t));
            Line(r.Left, center, r.Left + 2, center, t.BodyLight.C());
            Line(r.Right - 2, center, r.Right, center, t.BodyLight.C());
            Thumb(R(r.MidX() - L.Thumb / 2, thumbY, L.Thumb, L.Thumb), t, dragIndex == index);
        }

        /// 밴드 값을 부드러운 곡선으로 보여 줌
        void DrawGraph(Theme t)
        {
            var r = L.Graph;
            Sunken(r, t, t.Display.C());
            var inner = r.Inset(2, 2);
            Line(inner.Left, inner.MidY(), inner.Right, inner.MidY(), t.DisplayDim.C(), 0.4f);
            float pre = inner.MidY() - (float)(Controller.Preamp / 12) * inner.Height / 2;
            Line(inner.Left, pre, inner.Right, pre, t.DisplayDim.Mixed(t.DisplayText, 0.3).C(), 0.4f);
            var v = Controller.EqBands;
            var pts = v.Select((g, i) => new PointF(inner.Left + i * inner.Width / 9, inner.MidY() - (float)(g / 12) * inner.Height / 2)).ToArray();
            using (var path = new GraphicsPath())
            {
                for (int i = 0; i < pts.Length - 1; i++)
                {
                    // 카트멀-롬 곡선을 베지어로 바꿔 매끄럽게 이음
                    PointF p0 = pts[Math.Max(0, i - 1)], p1 = pts[i], p2 = pts[i + 1], p3 = pts[Math.Min(pts.Length - 1, i + 2)];
                    var c1 = new PointF(p1.X + (p2.X - p0.X) / 6, p1.Y + (p2.Y - p0.Y) / 6);
                    var c2 = new PointF(p2.X - (p3.X - p1.X) / 6, p2.Y - (p3.Y - p1.Y) / 6);
                    path.AddBezier(p1, c1, c2, p2);
                }
                PushClip(inner);
                using (var pen = new Pen((Controller.EqOn ? t.DisplayText : t.DisplayDim).C(), 0.8f)) G.DrawPath(pen, path);
                PopClip();
            }
        }

        // MARK: 마우스

        List<(string Id, RectangleF Rect)> Buttons
        {
            get
            {
                var a = new List<(string, RectangleF)> { ("shade", L.Shade), ("close", L.Close) };
                if (!IsShaded)
                    a.AddRange(new[] { ("on", L.On), ("auto", L.Auto), ("presets", L.Presets), ("headroom", L.Headroom.Inset(0, -2.5f)) });
                return a;
            }
        }

        protected override bool ControlDown(PointF p, MouseEventArgs e)
        {
            var hit = Buttons.FirstOrDefault(b => b.Rect.Contains(p));
            if (hit.Id != null)
            {
                if (hit.Id == "presets")
                {
                    Menus.Show(Menus.PresetMenu(), this, L.Presets.Left, L.Presets.Bottom);
                    return true;
                }
                pressedID = hit.Id;
                pressedInside = true;
                Invalidate();
                return true;
            }
            if (IsShaded) return false;
            var sliders = new[] { (-1, L.Preamp) }.Concat(Enumerable.Range(0, 10).Select(i => (i, L.Band(i))));
            foreach (var (idx, r) in sliders)
            {
                if (!r.Inset(-2, 0).Contains(p)) continue;
                dragIndex = idx;
                if (e.Clicks == 2) Set(idx, 0);  // 두 번 누르면 0dB로
                else SetFromPoint(idx, p);
                return true;
            }
            return false;
        }

        protected override void ControlDragged(PointF p, MouseEventArgs e)
        {
            if (dragIndex is int idx) SetFromPoint(idx, p);
            else if (pressedID != null)
            {
                pressedInside = Buttons.First(b => b.Id == pressedID).Rect.Contains(p);
                Invalidate();
            }
        }

        protected override void ControlUp(PointF p, MouseEventArgs e)
        {
            bool dragging = dragIndex != null;
            string id = pressedID;
            dragIndex = null;
            pressedID = null;
            Invalidate();
            if (dragging || id == null || !Buttons.First(b => b.Id == id).Rect.Contains(p)) return;
            switch (id)
            {
                case "shade": WindowManager.Shared.ToggleShade(WindowKind.EQ); break;
                case "close": WindowManager.Shared.SetVisible(WindowKind.EQ, false); break;
                case "on": Controller.EqOn = !Controller.EqOn; break;
                case "auto": Controller.EqAuto = !Controller.EqAuto; break;
                case "headroom": Controller.EqHeadroom = !Controller.EqHeadroom; break;
            }
        }

        void SetFromPoint(int idx, PointF p)
        {
            var r = idx < 0 ? L.Preamp : L.Band(idx);
            double f = (p.Y - r.Top - L.Thumb / 2) / (r.Height - L.Thumb);
            double v = 12 - Math.Max(0, Math.Min(1, f)) * 24;
            if (Math.Abs(v) < 0.6) v = 0;
            Set(idx, Math.Round(v * 10) / 10);
        }

        void Set(int idx, double v)
        {
            string db = v.ToString("+0.0;-0.0;+0.0", CultureInfo.InvariantCulture);
            if (idx < 0)
            {
                Controller.Preamp = v;
                Controller.ShowFlash($"프리앰프: {db} dB");
            }
            else
            {
                Controller.SetBand(idx, v);
                Controller.ShowFlash($"EQ {EQPreset.Labels[idx]}Hz: {db} dB");
            }
        }
    }
}
