using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SoriAmp.UI.Tube
{
    /// 유튜브 받기 창의 색(밝은·어두운 테마)
    sealed class Palette
    {
        public bool Dark;
        public Color Bg, Surface, Surface2, Border, Text, Sub, Faint, Accent, AccentHover, AccentSoft,
            Ok, OkSoft, Warn, WarnSoft, Err, ErrSoft, Info, InfoSoft, Track, Sel, Hover;

        static Color H(string hex) => ColorTranslator.FromHtml(hex);

        public static readonly Palette Light = new Palette
        {
            Bg = H("#f3f4f6"), Surface = H("#ffffff"), Surface2 = H("#f1f2f5"), Border = H("#e3e5e9"), Text = H("#16181b"),
            Sub = H("#5f6672"), Faint = H("#9aa1ab"), Accent = H("#e5383b"), AccentHover = H("#cc2d30"), AccentSoft = H("#fdecec"),
            Ok = H("#15803d"), OkSoft = H("#e8f6ed"), Warn = H("#b45309"), WarnSoft = H("#fdf4e3"), Err = H("#d42b2b"),
            ErrSoft = H("#fdeeee"), InfoSoft = H("#eef3fd"), Info = H("#2f5fd0"), Track = H("#e6e8ec"), Sel = H("#fbe9e9"),
            Hover = H("#f7f8fa"),
        };

        public static readonly Palette DarkTheme = new Palette
        {
            Dark = true,
            Bg = H("#0e1012"), Surface = H("#16181b"), Surface2 = H("#1e2125"), Border = H("#2a2e34"), Text = H("#e9ebee"),
            Sub = H("#a0a6ae"), Faint = H("#6c727a"), Accent = H("#ef4444"), AccentHover = H("#f25f5f"), AccentSoft = H("#3a1d1e"),
            Ok = H("#4ade80"), OkSoft = H("#12261a"), Warn = H("#fbbf24"), WarnSoft = H("#2b2412"), Err = H("#f87171"),
            ErrSoft = H("#2f1819"), InfoSoft = H("#162036"), Info = H("#7aa2f7"), Track = H("#2a2e34"), Sel = H("#2a1c1d"),
            Hover = H("#1b1e22"),
        };

        /// 테마 설정: system(Windows 앱 모드를 따름)·light·dark
        public static string Mode
        {
            get => Settings.GetString("download.theme") ?? "system";
            set => Settings.Set("download.theme", value);
        }

        static bool SystemDark()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
            }
            catch { return false; }
        }

        public static Palette Pick() => Mode == "dark" || (Mode == "system" && SystemDark()) ? DarkTheme : Light;

        public Color Tone(string tone)
        {
            switch (tone)
            {
                case "ok": return Ok;
                case "warn": return Warn;
                case "err": return Err;
                case "info": return Info;
                case "faint": return Faint;
                case "text": return Text;
                default: return Sub;
            }
        }

        public Color Soft(string tone) => tone == "ok" ? OkSoft : tone == "warn" ? WarnSoft : tone == "err" ? ErrSoft : tone == "info" ? InfoSoft : Surface;
    }

    /// 그리기 도우미. 크기는 96 DPI 기준 픽셀로 적고 Px()로 화면 배율을 곱함
    /// 글꼴은 Segoe UI 13px이고 한글은 Windows가 맑은 고딕으로 이어 그림
    static class TK
    {
        public static Palette P = Palette.Light;
        public static readonly float S;
        static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();

        static TK()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) S = g.DpiX / 96f;
        }

        public static int Px(float v) => (int)Math.Round(v * S);

        public static Font F(float px, bool bold = false, string face = "Segoe UI")
        {
            string key = face + px + bold;
            if (!fonts.TryGetValue(key, out Font f))
                fonts[key] = f = new Font(face, px * 0.75f, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
            return f;
        }

        public static Font Body => F(13);
        public static Font Mono => F(13, false, "Consolas");

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            rad = Math.Min(rad, Math.Min(r.Width, r.Height) / 2);
            float d = rad * 2;
            if (d <= 0.5f)
            {
                p.AddRectangle(r);
                return p;
            }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// 둥근 상자. 테두리는 화면 배율에 맞춘 1px
        public static void Box(Graphics g, Rectangle r, float radius, Color fill, Color? border = null)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float bw = Math.Max(1f, (float)Math.Floor(S));
            var rf = new RectangleF(r.X + bw / 2, r.Y + bw / 2, r.Width - bw, r.Height - bw);
            using (var path = Round(rf, Px(radius)))
            {
                if (fill.A > 0) using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                if (border is Color c) using (var pen = new Pen(c, bw)) g.DrawPath(pen, path);
            }
        }

        public static void Text(Graphics g, string s, Font f, Rectangle r, Color c, TextFormatFlags flags = 0) =>
            TextRenderer.DrawText(g, s ?? "", f, r, c, flags | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping);

        public const TextFormatFlags Line = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

        public static Size Measure(string s, Font f, int wrapWidth = 0)
        {
            if (string.IsNullOrEmpty(s)) s = " ";
            if (wrapWidth <= 0) return TextRenderer.MeasureText(s, f, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            return TextRenderer.MeasureText(s, f, new Size(wrapWidth, 0), TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.WordBreak);
        }

        public static int LineHeight(Font f) => Measure("가Ag", f).Height;

        /// 체크 상자 그림(목록의 체크 칸과 TCheck가 함께 씀)
        public static void Check(Graphics g, Rectangle box, bool on, bool enabled, bool hover)
        {
            if (on)
            {
                Box(g, box, 5, enabled ? P.Accent : P.Track);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var pen = new Pen(enabled ? Color.White : P.Faint, Math.Max(1.6f, 2f * S)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(pen, new[]
                    {
                        new PointF(box.X + box.Width * 0.25f, box.Y + box.Height * 0.53f),
                        new PointF(box.X + box.Width * 0.43f, box.Y + box.Height * 0.71f),
                        new PointF(box.X + box.Width * 0.76f, box.Y + box.Height * 0.32f),
                    });
            }
            else Box(g, box, 5, P.Surface2, hover && enabled ? P.Faint : P.Border);
        }

        /// 둥근 메뉴(드롭다운·우클릭·도구 메뉴)
        public static ContextMenuStrip Menu()
        {
            return new ContextMenuStrip
            {
                Renderer = new MenuRenderer(), Font = Body, ShowImageMargin = false, ShowCheckMargin = true,
                BackColor = P.Surface, ForeColor = P.Text, Padding = new Padding(Px(4)),
            };
        }

        public static ToolStripMenuItem Item(this ContextMenuStrip m, string text, Action click, bool check = false, bool enabled = true)
        {
            var it = new ToolStripMenuItem(text.Replace("&", "&&")) { Checked = check, Enabled = enabled, Padding = new Padding(Px(4), Px(5), Px(10), Px(5)), ForeColor = P.Text };
            if (click != null) it.Click += (s, e) => click();
            m.Items.Add(it);
            return it;
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string idList);

        /// 어두운 테마면 제목 표시줄도 어둡게(Windows 10 1809+)
        public static void TitleBar(Form f)
        {
            int on = P.Dark ? 1 : 0;
            try
            {
                if (DwmSetWindowAttribute(f.Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(f.Handle, 19, ref on, 4);
            }
            catch { }
        }

        /// 어두운 테마면 글 칸의 기본 스크롤 막대도 어둡게
        public static void DarkScroll(Control c)
        {
            if (!P.Dark) return;
            void apply() { try { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch { } }
            if (c.IsHandleCreated) apply();
            else c.HandleCreated += (s, e) => apply();
        }

        /// 크기가 바뀐 부품을 품은 묶음들이 다시 배치되게 함
        public static void Relayout(Control c)
        {
            for (var p = c?.Parent; p != null; p = p.Parent)
            {
                p.PerformLayout();
                if (p is Form) break;
            }
        }
    }

    sealed class MenuRenderer : ToolStripProfessionalRenderer
    {
        Palette P => TK.P;

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var b = new SolidBrush(P.Surface)) e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            var r = e.ToolStrip.ClientRectangle;
            using (var pen = new Pen(P.Border)) e.Graphics.DrawRectangle(pen, 0, 0, r.Width - 1, r.Height - 1);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            var r = new Rectangle(TK.Px(2), 0, e.Item.Width - TK.Px(4), e.Item.Height);
            TK.Box(e.Graphics, r, 6, P.AccentSoft);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? P.Text : P.Faint;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var g = e.Graphics;
            var r = e.ImageRectangle;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(P.Accent, Math.Max(1.6f, 2f * TK.S)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLines(pen, new[]
                {
                    new PointF(r.X + r.Width * 0.2f, r.Y + r.Height * 0.52f),
                    new PointF(r.X + r.Width * 0.42f, r.Y + r.Height * 0.74f),
                    new PointF(r.X + r.Width * 0.82f, r.Y + r.Height * 0.28f),
                });
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (var pen = new Pen(P.Border)) e.Graphics.DrawLine(pen, TK.Px(8), y, e.Item.Width - TK.Px(8), y);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = P.Sub;
            base.OnRenderArrow(e);
        }
    }

    /// 직접 그리는 부품의 바탕. 깜빡이지 않게 이중 버퍼를 씀
    class TControl : Control
    {
        protected bool hover, down;
        protected Palette P => TK.P;

        public TControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected void Fill(Graphics g)
        {
            using (var b = new SolidBrush(BackColor)) g.FillRectangle(b, ClientRectangle);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    }

    enum Kind { Normal, Primary, Ghost, Danger }

    /// 둥근 단추(기본·primary·ghost·danger)
    sealed class TButton : TControl
    {
        Kind kind;
        public int MinWidth;

        public TButton(string text, Kind kind = Kind.Normal, Action click = null)
        {
            this.kind = kind;
            Text = text;
            Font = TK.F(13, true);
            Cursor = Cursors.Hand;
            TabStop = false;
            if (click != null) Click += (s, e) => click();
            Size = GetPreferredSize(Size.Empty);
        }

        public Kind Kind
        {
            get => kind;
            set { kind = value; Size = GetPreferredSize(Size.Empty); Invalidate(); }
        }

        Padding Pad => kind == Kind.Primary ? new Padding(TK.Px(20), TK.Px(9), TK.Px(20), TK.Px(9))
            : kind == Kind.Ghost ? new Padding(TK.Px(10), TK.Px(6), TK.Px(10), TK.Px(6))
            : new Padding(TK.Px(14), TK.Px(7), TK.Px(14), TK.Px(7));

        public override Size GetPreferredSize(Size proposed)
        {
            var t = TK.Measure(Text, Font);
            var p = Pad;
            return new Size(Math.Max(MinWidth, t.Width + p.Horizontal + 2), TK.LineHeight(Font) + p.Vertical + 2);
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Size = GetPreferredSize(Size.Empty);
            Invalidate();
            TK.Relayout(this);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Fill(g);
            var r = ClientRectangle;
            Color fg;
            switch (kind)
            {
                case Kind.Primary:
                    if (Enabled) TK.Box(g, r, 9, hover ? P.AccentHover : P.Accent, hover ? P.AccentHover : P.Accent);
                    else TK.Box(g, r, 9, P.Track, P.Track);
                    fg = Enabled ? Color.White : P.Faint;
                    break;
                case Kind.Ghost:
                    if (hover && Enabled) TK.Box(g, r, 9, P.Surface2);
                    fg = !Enabled ? P.Faint : hover ? P.Text : P.Sub;
                    break;
                case Kind.Danger:
                    TK.Box(g, r, 9, P.Surface2, hover && Enabled ? P.Err : P.Border);
                    fg = Enabled ? P.Err : P.Faint;
                    break;
                default:
                    TK.Box(g, r, 9, P.Surface2, hover && Enabled ? P.Faint : P.Border);
                    fg = Enabled ? P.Text : P.Faint;
                    break;
            }
            if (down && Enabled) r.Offset(0, 1);
            TK.Text(g, Text, Font, r, fg, TextFormatFlags.HorizontalCenter | TK.Line);
        }
    }

    /// 좁은 칸에 쓰는 선택 단추 묶음(mp3/mp4 등). 칸 너비는 모두 같음
    sealed class Segmented : TControl
    {
        readonly string[] options;
        int selected = -1;
        public event Action<int> Picked;

        public Segmented(params string[] options)
        {
            this.options = options;
            Font = TK.F(13, true);
            Cursor = Cursors.Hand;
            Size = GetPreferredSize(Size.Empty);
        }

        public int Selected
        {
            get => selected;
            set { selected = value; Invalidate(); }
        }

        public override Size GetPreferredSize(Size proposed)
        {
            int w = options.Max(o => TK.Measure(o, Font).Width) + TK.Px(28);
            return new Size(options.Length * w + TK.Px(6) + TK.Px(2) * (options.Length - 1) + 2, TK.LineHeight(Font) + TK.Px(10) + TK.Px(6) + 4);
        }

        Rectangle Seg(int i)
        {
            int pad = TK.Px(3), gap = TK.Px(2);
            int w = (Width - pad * 2 - gap * (options.Length - 1)) / options.Length;
            return new Rectangle(pad + i * (w + gap), pad, w, Height - pad * 2);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Fill(g);
            TK.Box(g, ClientRectangle, 10, P.Surface2, P.Border);
            for (int i = 0; i < options.Length; i++)
            {
                var r = Seg(i);
                if (i == selected) TK.Box(g, r, 8, P.Surface, P.Border);
                TK.Text(g, options[i], Font, r, !Enabled ? P.Faint : i == selected ? P.Text : P.Sub, TextFormatFlags.HorizontalCenter | TK.Line);
            }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (!Enabled || e.Button != MouseButtons.Left) return;
            for (int i = 0; i < options.Length; i++)
                if (Seg(i).Contains(e.Location))
                {
                    Selected = i;
                    Picked?.Invoke(i);
                }
        }
    }

    /// 글. 역할(h1·h2·sub·hint·section·ok·warn·err)에 따라 글꼴과 색이 정해지고, Wrap이면 줄을 바꿈
    sealed class TLabel : TControl
    {
        string role;
        public bool Wrap;

        public TLabel(string text = "", string role = "text", bool wrap = false)
        {
            this.role = role;
            Wrap = wrap;
            Text = text;
            Font = FontOf(role);
            Size = GetPreferredSize(Size.Empty);
        }

        static Font FontOf(string role)
        {
            switch (role)
            {
                case "h1": return TK.F(19, true);
                case "h2": return TK.F(15, true);
                case "section": return TK.F(11, true);
                case "hint": return TK.F(12);
                case "bold": return TK.F(13, true);
                default: return TK.F(13);
            }
        }

        public string Role
        {
            get => role;
            set { role = value; Font = FontOf(value); Invalidate(); TK.Relayout(this); }
        }

        Color Fore
        {
            get
            {
                switch (role)
                {
                    case "sub": case "section": return P.Sub;
                    case "hint": return P.Faint;
                    case "ok": return P.Ok;
                    case "warn": return P.Warn;
                    case "err": return P.Err;
                    default: return P.Text;
                }
            }
        }

        public Color? Color;

        public override Size GetPreferredSize(Size proposed)
        {
            if (Text.Length == 0) return new Size(0, 0);
            if (Wrap && proposed.Width > 0) return new Size(proposed.Width, TK.Measure(Text, Font, proposed.Width).Height);
            return TK.Measure(Text, Font);
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
            if (!Wrap) Size = GetPreferredSize(Size.Empty);
            TK.Relayout(this);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Fill(e.Graphics);
            var flags = Wrap ? TextFormatFlags.WordBreak | TextFormatFlags.NoPadding : TK.Line;
            TK.Text(e.Graphics, Text, Font, ClientRectangle, Color ?? Fore, flags);
        }
    }

    /// 둥근 글 칸. 안에 테두리 없는 TextBox를 품음. 빈 칸 안내 글은 직접 그림
    sealed class TextField : TControl
    {
        public readonly TextBox Box;
        readonly Label cue;
        readonly bool multi, big;
        public int MultiHeight = 170;

        public TextField(bool multiline = false, bool big = false, Font font = null)
        {
            multi = multiline;
            this.big = big;
            Box = new TextBox
            {
                BorderStyle = BorderStyle.None, BackColor = P.Surface2, ForeColor = P.Text, Font = font ?? (big ? TK.F(14) : TK.Body),
                Multiline = multiline, AcceptsReturn = multiline, ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None,
            };
            cue = new Label { AutoSize = true, BackColor = P.Surface2, ForeColor = P.Faint, Font = Box.Font, Location = new Point(multiline ? 2 : 1, multiline ? 1 : 0), Cursor = Cursors.IBeam, UseMnemonic = false };
            cue.Click += (s, e) => Box.Focus();
            Box.Controls.Add(cue);
            Controls.Add(Box);
            Box.TextChanged += (s, e) => { cue.Visible = Box.TextLength == 0; OnTextChanged(e); };
            Box.GotFocus += (s, e) => Invalidate();
            Box.LostFocus += (s, e) => Invalidate();
            Cursor = Cursors.IBeam;
            if (multiline) TK.DarkScroll(Box);
            Box.ReadOnlyChanged += (s, e) => Box.BackColor = P.Surface2;  // 읽기 전용이 되어도 칸 색을 그대로
            Size = GetPreferredSize(Size.Empty);
        }

        public string Placeholder
        {
            get => cue.Text;
            set => cue.Text = value;
        }

        public override string Text
        {
            get => Box?.Text ?? "";
            set { if (Box != null && Box.Text != value) Box.Text = value; }
        }

        /// 고칠 수 있는지(못 고치면 흐리게 보이고 읽기만 됨)
        public bool Editable
        {
            get => !Box.ReadOnly;
            set { Box.ReadOnly = !value; Box.ForeColor = value ? P.Text : P.Faint; Invalidate(); }
        }

        Padding Pad => big ? new Padding(TK.Px(14), TK.Px(10), TK.Px(14), TK.Px(10))
            : multi ? new Padding(TK.Px(8), TK.Px(6), TK.Px(4), TK.Px(6)) : new Padding(TK.Px(10), TK.Px(7), TK.Px(10), TK.Px(7));

        public override Size GetPreferredSize(Size proposed)
        {
            if (multi) return new Size(TK.Px(200), TK.Px(MultiHeight));
            return new Size(TK.Px(200), TK.LineHeight(Box.Font) + Pad.Vertical + 2);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            var p = Pad;
            int h = multi ? Height - p.Vertical - 2 : TK.LineHeight(Box.Font);
            Box.SetBounds(p.Left + 1, multi ? p.Top + 1 : (Height - h) / 2, Math.Max(10, Width - p.Horizontal - 2), Math.Max(10, h));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Box.Focus();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Fill(g);
            TK.Box(g, ClientRectangle, big ? 11 : 9, P.Surface2, Box.Focused && !Box.ReadOnly ? P.Accent : P.Border);
        }
    }

    /// 고르기 칸(QComboBox 대신). 누르면 둥근 메뉴로 고름
    sealed class Dropdown : TControl
    {
        public readonly List<string> Items = new List<string>();
        int selected = -1;
        public event Action<int> Picked;

        public Dropdown(params string[] items)
        {
            Items.AddRange(items);
            Font = TK.Body;
            Cursor = Cursors.Hand;
            TabStop = true;
            SetStyle(ControlStyles.Selectable, true);
            Size = GetPreferredSize(Size.Empty);
        }

        public int Selected
        {
            get => selected;
            set { selected = value; Invalidate(); }
        }

        public override Size GetPreferredSize(Size proposed) =>
            new Size(TK.Px(160), TK.LineHeight(Font) + TK.Px(14) + 2);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Fill(g);
            TK.Box(g, ClientRectangle, 9, P.Surface2, Focused ? P.Accent : hover && Enabled ? P.Faint : P.Border);
            var r = new Rectangle(TK.Px(10), 0, Width - TK.Px(36), Height);
            TK.Text(g, selected >= 0 && selected < Items.Count ? Items[selected] : "", Font, r, Enabled ? P.Text : P.Faint, TK.Line);
            // 아래 화살표
            float cx = Width - TK.Px(16), cy = Height / 2f;
            float s = TK.Px(4);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Enabled ? P.Sub : P.Faint, Math.Max(1.4f, 1.5f * TK.S)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLines(pen, new[] { new PointF(cx - s, cy - s / 2), new PointF(cx, cy + s / 2), new PointF(cx + s, cy - s / 2) });
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (Enabled && e.Button == MouseButtons.Left) Open();
        }

        void Open()
        {
            Focus();
            var m = TK.Menu();
            for (int i = 0; i < Items.Count; i++)
            {
                int k = i;
                m.Item(Items[i], () => Pick(k), check: i == selected);
            }
            m.MinimumSize = new Size(Width, 0);
            foreach (ToolStripItem it in m.Items) it.AutoSize = true;
            m.Closed += (s, e) => BeginInvoke((Action)m.Dispose);
            m.Show(this, new Point(0, Height + TK.Px(2)));
        }

        void Pick(int i)
        {
            if (i < 0 || i >= Items.Count) return;
            Selected = i;
            Picked?.Invoke(i);
        }

        protected override bool IsInputKey(Keys k) => k == Keys.Up || k == Keys.Down || base.IsInputKey(k);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!Enabled) return;
            if (e.KeyCode == Keys.Up && selected > 0) Pick(selected - 1);
            else if (e.KeyCode == Keys.Down && selected < Items.Count - 1) Pick(selected + 1);
            else if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter || e.KeyCode == Keys.F4) Open();
        }
    }

    /// 체크 상자
    sealed class TCheck : TControl
    {
        bool on;
        public event EventHandler CheckedChanged;

        public TCheck(string text)
        {
            Text = text;
            Font = TK.Body;
            Cursor = Cursors.Hand;
            Size = GetPreferredSize(Size.Empty);
        }

        public bool Checked
        {
            get => on;
            set
            {
                if (on == value) return;
                on = value;
                Invalidate();
                CheckedChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public override Size GetPreferredSize(Size proposed)
        {
            var t = TK.Measure(Text, Font);
            return new Size(TK.Px(18 + 8) + t.Width + 2, Math.Max(TK.Px(22), t.Height + TK.Px(4)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Fill(g);
            int s = TK.Px(18);
            TK.Check(g, new Rectangle(0, (Height - s) / 2, s, s), on, Enabled, hover);
            TK.Text(g, Text, Font, new Rectangle(s + TK.Px(8), 0, Width - s - TK.Px(8), Height), Enabled ? P.Text : P.Faint, TK.Line);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (Enabled && e.Button == MouseButtons.Left) Checked = !Checked;
        }
    }

    /// 저장 방식 고르기 카드(동그라미 + 굵은 제목 + 설명)
    sealed class RadioCard : TControl
    {
        readonly string title, desc;
        bool on;
        public event Action Picked;

        public RadioCard(string title, string desc)
        {
            this.title = title;
            this.desc = desc;
            Cursor = Cursors.Hand;
        }

        public bool On
        {
            get => on;
            set { on = value; Invalidate(); }
        }

        int TextX => TK.Px(12 + 26);

        public override Size GetPreferredSize(Size proposed)
        {
            int w = Math.Max(TK.Px(200), proposed.Width);
            int th = TK.LineHeight(TK.F(13, true));
            int dh = TK.Measure(desc, TK.F(12), w - TextX - TK.Px(12)).Height;
            return new Size(w, TK.Px(9) + th + TK.Px(2) + dh + TK.Px(9) + 2);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Fill(g);
            TK.Box(g, ClientRectangle, 11, on ? P.AccentSoft : P.Surface2, on ? P.Accent : P.Border);
            int th = TK.LineHeight(TK.F(13, true));
            int top = TK.Px(9) + 1;
            // 동그라미
            int d = TK.Px(17);
            var c = new Rectangle(TK.Px(12), top + (th - d) / 2, d, d);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(P.Surface)) g.FillEllipse(b, c);
            using (var pen = new Pen(on ? P.Accent : hover && Enabled ? P.Faint : P.Sub, Math.Max(1f, TK.S))) g.DrawEllipse(pen, c);
            if (on)
            {
                int dd = TK.Px(8);
                using (var b = new SolidBrush(Enabled ? P.Accent : P.Faint)) g.FillEllipse(b, c.X + (d - dd) / 2f, c.Y + (d - dd) / 2f, dd, dd);
            }
            Color fg = Enabled ? P.Text : P.Faint;
            TK.Text(g, title, TK.F(13, true), new Rectangle(TextX, top, Width - TextX - TK.Px(12), th), fg, TK.Line);
            TK.Text(g, desc, TK.F(12), new Rectangle(TextX, top + th + TK.Px(2), Width - TextX - TK.Px(12), Height - top - th), P.Faint,
                TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (Enabled && e.Button == MouseButtons.Left) Picked?.Invoke();
        }
    }

    /// 진행 막대(둥근 홈 + 빨간 막대)
    sealed class TProgress : TControl
    {
        int value;

        public TProgress() { Height = TK.Px(10); }

        /// 0~1000
        public int Value
        {
            get => value;
            set { int v = Math.Max(0, Math.Min(1000, value)); if (v != this.value) { this.value = v; Invalidate(); } }
        }

        public override Size GetPreferredSize(Size proposed) => new Size(TK.Px(100), TK.Px(10));

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Fill(g);
            TK.Box(g, ClientRectangle, 5, P.Track);
            if (value > 0)
            {
                int w = Math.Max(Height, (int)(Width * value / 1000.0));
                TK.Box(g, new Rectangle(0, 0, w, Height), 5, P.Accent);
            }
        }
    }

    /// 머리줄의 작은 상태 표시(필수 도구 준비됨 등)
    sealed class Chip : TControl
    {
        string tone = "";

        public Chip(string text)
        {
            Text = text;
            Font = TK.F(12, true);
            Size = GetPreferredSize(Size.Empty);
        }

        public string Tone
        {
            get => tone;
            set { tone = value; Invalidate(); }
        }

        public override Size GetPreferredSize(Size proposed)
        {
            var t = TK.Measure(Text, Font);
            return new Size(t.Width + TK.Px(20) + 2, t.Height + TK.Px(6) + 2);
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Size = GetPreferredSize(Size.Empty);
            Invalidate();
            TK.Relayout(this);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Fill(g);
            TK.Box(g, ClientRectangle, 10, P.Surface2, tone == "err" ? P.Err : P.Border);
            TK.Text(g, Text, Font, ClientRectangle, tone == "ok" ? P.Ok : tone == "err" ? P.Err : P.Sub, TextFormatFlags.HorizontalCenter | TK.Line);
        }
    }

    /// 앱 아이콘(빨간 둥근 네모 안의 흰 내려받기 화살표)
    sealed class AppMark : TControl
    {
        public AppMark() { Size = new Size(TK.Px(34), TK.Px(34)); }

        public override Size GetPreferredSize(Size proposed) => new Size(TK.Px(34), TK.Px(34));

        public static void Paint(Graphics g, RectangleF area)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = Math.Min(area.Width, area.Height);
            float x = area.X, y = area.Y;
            var box = new RectangleF(x + s * 0.06f, y + s * 0.06f, s * 0.88f, s * 0.88f);
            using (var path = TK.Round(box, s * 0.22f))
            using (var b = new LinearGradientBrush(new PointF(x, y), new PointF(x + s, y + s), ColorTranslator.FromHtml("#ff5f57"), ColorTranslator.FromHtml("#c81e2b")))
                g.FillPath(b, path);
            using (var pen = new Pen(Color.White, s * 0.085f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                float cx = x + s / 2;
                g.DrawLine(pen, cx, y + s * 0.25f, cx, y + s * 0.60f);
                g.DrawLines(pen, new[] { new PointF(x + s * 0.34f, y + s * 0.46f), new PointF(cx, y + s * 0.62f), new PointF(x + s * 0.66f, y + s * 0.46f) });
                g.DrawLine(pen, x + s * 0.30f, y + s * 0.75f, x + s * 0.70f, y + s * 0.75f);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Fill(e.Graphics);
            Paint(e.Graphics, ClientRectangle);
        }
    }

    /// 흰(어두운 테마는 짙은) 둥근 카드. 안쪽 부품은 Body에 넣음
    sealed class Card : Panel
    {
        public readonly Panel Body;

        public Card(Padding pad)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = TK.P.Bg;
            Padding = new Padding(TK.Px(pad.Left), TK.Px(pad.Top), TK.Px(pad.Right), TK.Px(pad.Bottom));
            Body = new Panel { Dock = DockStyle.Fill, BackColor = TK.P.Surface };
            Controls.Add(Body);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (var b = new SolidBrush(BackColor)) e.Graphics.FillRectangle(b, ClientRectangle);
            TK.Box(e.Graphics, ClientRectangle, 14, TK.P.Surface, TK.P.Border);
        }
    }

    /// 위에서 아래로 쌓는 묶음. 부품은 모두 묶음 너비를 채우고 높이는 부품이 정함
    sealed class VStack : Panel
    {
        public int Gap;

        public VStack(int gap = 10)
        {
            Gap = TK.Px(gap);
        }

        int Arrange(int width, bool apply)
        {
            int y = Padding.Top;
            bool first = true;
            foreach (Control c in Controls)
            {
                if (!c.Visible && apply) continue;
                if (!apply && !c.Visible) continue;
                if (!first) y += Gap;
                first = false;
                int w = Math.Max(1, width - Padding.Horizontal - c.Margin.Horizontal);
                int h = c.GetPreferredSize(new Size(w, 0)).Height;
                if (apply) c.SetBounds(Padding.Left + c.Margin.Left, y + c.Margin.Top, w, h);
                y += h + c.Margin.Vertical;
            }
            return y + Padding.Bottom;
        }

        public override Size GetPreferredSize(Size proposed) => new Size(proposed.Width, Arrange(proposed.Width > 0 ? proposed.Width : Width, false));

        protected override void OnLayout(LayoutEventArgs e)
        {
            int h = Arrange(Width, true);
            if (h != Height && Parent != null && !(Parent is Form)) Parent.PerformLayout();
        }
    }

    /// 옆으로 늘어놓는 줄. Fill로 정한 부품이 남는 너비를 모두 가짐. 높이는 가장 큰 부품을 따르고 가운데 맞춤
    sealed class HRow : Panel
    {
        public Control FillControl;
        public int Gap;

        public HRow(int gap = 10, Control fill = null, params Control[] items)
        {
            Gap = TK.Px(gap);
            FillControl = fill;
            foreach (var c in items) Controls.Add(c);
        }

        List<Control> Shown => Controls.Cast<Control>().Where(c => c.Visible).ToList();

        int FillWidth(int width)
        {
            var shown = Shown;
            int fixedW = shown.Where(c => c != FillControl).Sum(c => c.GetPreferredSize(Size.Empty).Width + c.Margin.Horizontal);
            return Math.Max(TK.Px(40), width - fixedW - Gap * Math.Max(0, shown.Count - 1));
        }

        int RowHeight(int width)
        {
            int fw = FillWidth(width);
            return Shown.Select(c => c.GetPreferredSize(new Size(c == FillControl ? fw : 0, 0)).Height + c.Margin.Vertical).DefaultIfEmpty(0).Max();
        }

        public override Size GetPreferredSize(Size proposed)
        {
            int width = proposed.Width > 0 ? proposed.Width : Width;
            var shown = Shown;
            int w = shown.Sum(c => c.GetPreferredSize(Size.Empty).Width + c.Margin.Horizontal) + Gap * Math.Max(0, shown.Count - 1);
            return new Size(FillControl != null ? width : w, RowHeight(width));
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            int fw = FillWidth(Width);
            int x = 0;
            foreach (var c in Shown)
            {
                var ps = c.GetPreferredSize(new Size(c == FillControl ? fw : 0, 0));
                int w = c == FillControl ? fw : ps.Width;
                int h = Math.Min(Height, ps.Height);
                c.SetBounds(x + c.Margin.Left, (Height - h) / 2, w, h);
                x += w + c.Margin.Horizontal + Gap;
            }
            int need = RowHeight(Width);
            if (need != Height && Parent != null && !(Parent is Form)) Parent.PerformLayout();
        }
    }

    /// 왼쪽 이름표 + 오른쪽 입력(+ 아래 도움말)
    sealed class FormRow : Panel
    {
        public readonly TLabel Label;
        public readonly Control Field;
        public readonly TLabel Hint;
        readonly int labelWidth;

        public FormRow(string label, Control field, string hint = null, int labelWidth = 84)
        {
            Label = new TLabel(label, "sub");
            Field = field;
            this.labelWidth = TK.Px(labelWidth);
            Controls.Add(Label);
            Controls.Add(field);
            if (hint != null)
            {
                Hint = new TLabel(hint, "hint", wrap: true);
                Controls.Add(Hint);
            }
        }

        int FieldWidth(int width) => Math.Max(TK.Px(60), width - labelWidth - TK.Px(12));

        int Measure(int width, bool apply)
        {
            int fw = FieldWidth(width);
            int fx = width - fw;
            int fh = Field.GetPreferredSize(new Size(fw, 0)).Height;
            int lh = Label.GetPreferredSize(Size.Empty).Height;
            bool top = Field is TextField tf && tf.Box.Multiline;
            int rowH = Math.Max(fh, lh);
            if (apply)
            {
                Label.SetBounds(0, top ? TK.Px(6) : (rowH - lh) / 2, labelWidth, lh);
                Field.SetBounds(fx, (rowH - fh) / 2, fw, fh);
            }
            int y = rowH;
            if (Hint != null && Hint.Visible && Hint.Text.Length > 0)
            {
                int hh = Hint.GetPreferredSize(new Size(fw, 0)).Height;
                if (apply) Hint.SetBounds(fx, y + TK.Px(4), fw, hh);
                y += TK.Px(4) + hh;
            }
            return y;
        }

        public override Size GetPreferredSize(Size proposed) => new Size(proposed.Width, Measure(proposed.Width > 0 ? proposed.Width : Width, false));

        protected override void OnLayout(LayoutEventArgs e)
        {
            int h = Measure(Width, true);
            if (h != Height && Parent != null && !(Parent is Form)) Parent.PerformLayout();
        }
    }

    /// 세로로 넘치는 내용을 담는 칸. 얇은 스크롤 막대를 직접 그림
    sealed class Scroller : TControl
    {
        public readonly VStack Content;
        int offset, max;
        bool dragging;
        int dragY, dragOffset;

        public Scroller(VStack content)
        {
            Content = content;
            Controls.Add(content);
        }

        int BarW => TK.Px(10);

        protected override void OnLayout(LayoutEventArgs e)
        {
            int w = Math.Max(1, Width - BarW - TK.Px(2));
            int h = Content.GetPreferredSize(new Size(w, 0)).Height;
            max = Math.Max(0, h - Height);
            offset = Math.Max(0, Math.Min(offset, max));
            Content.SetBounds(0, -offset, w, h);
            Invalidate();
        }

        Rectangle Thumb
        {
            get
            {
                if (max <= 0) return Rectangle.Empty;
                int total = Height + max;
                int th = Math.Max(TK.Px(30), Height * Height / total);
                int ty = (int)((Height - th) * (offset / (double)max));
                return new Rectangle(Width - BarW + TK.Px(2), ty + TK.Px(2), BarW - TK.Px(4), th - TK.Px(4));
            }
        }

        public void ScrollTo(int y)
        {
            offset = Math.Max(0, Math.Min(y, max));
            Content.Top = -offset;
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ScrollTo(offset - e.Delta * TK.Px(60) / 120);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            var t = Thumb;
            if (t.IsEmpty || e.X < Width - BarW) return;
            if (t.Contains(e.Location))
            {
                dragging = true;
                dragY = e.Y;
                dragOffset = offset;
            }
            else ScrollTo(offset + (e.Y < t.Y ? -Height : Height));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!dragging) return;
            var t = Thumb;
            int track = Height - t.Height - TK.Px(4);
            if (track > 0) ScrollTo(dragOffset + (int)((e.Y - dragY) * (max / (double)track)));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            dragging = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Fill(e.Graphics);
            var t = Thumb;
            if (!t.IsEmpty) TK.Box(e.Graphics, t, 4, P.Border);
        }
    }

    /// 탭 머리줄(굵은 글씨, 고른 탭 아래 빨간 줄) + 내용 칸
    sealed class Tabs : Panel
    {
        readonly Strip strip;
        readonly Panel host = new Panel { Dock = DockStyle.Fill };
        readonly List<Control> pages = new List<Control>();
        public event Action<int> Changed;

        public Tabs()
        {
            strip = new Strip(this) { Dock = DockStyle.Top, Height = TK.Px(42) };
            Controls.Add(host);
            Controls.Add(strip);
        }

        public int Selected { get; private set; }

        public void Add(string title, Control page)
        {
            strip.Titles.Add(title);
            page.Dock = DockStyle.Fill;
            page.Visible = pages.Count == 0;
            pages.Add(page);
            host.Controls.Add(page);
        }

        public void Select(int i)
        {
            Selected = i;
            for (int k = 0; k < pages.Count; k++) pages[k].Visible = k == i;
            strip.Invalidate();
            Changed?.Invoke(i);
        }

        sealed class Strip : TControl
        {
            readonly Tabs owner;
            public readonly List<string> Titles = new List<string>();
            int hot = -1;

            public Strip(Tabs owner)
            {
                this.owner = owner;
                Font = TK.F(13, true);
                Cursor = Cursors.Hand;
            }

            Rectangle Tab(int i)
            {
                int x = 0;
                for (int k = 0; k < Titles.Count; k++)
                {
                    int w = TK.Measure(Titles[k], Font).Width + TK.Px(28);
                    if (k == i) return new Rectangle(x, 0, w, Height);
                    x += w;
                }
                return Rectangle.Empty;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                Fill(g);
                for (int i = 0; i < Titles.Count; i++)
                {
                    var r = Tab(i);
                    bool sel = i == owner.Selected;
                    TK.Text(g, Titles[i], Font, r, sel || i == hot ? P.Text : P.Sub, TextFormatFlags.HorizontalCenter | TK.Line);
                    if (sel) using (var b = new SolidBrush(P.Accent)) g.FillRectangle(b, r.X, r.Bottom - TK.Px(2), r.Width, TK.Px(2));
                }
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                int h = Enumerable.Range(0, Titles.Count).FirstOrDefault(i => Tab(i).Contains(e.Location), -1);
                if (h != hot) { hot = h; Invalidate(); }
            }

            protected override void OnMouseLeave(EventArgs e) { hot = -1; base.OnMouseLeave(e); }

            protected override void OnMouseClick(MouseEventArgs e)
            {
                base.OnMouseClick(e);
                for (int i = 0; i < Titles.Count; i++)
                    if (Tab(i).Contains(e.Location)) owner.Select(i);
            }
        }
    }

    static class Ext
    {
        public static int FirstOrDefault(this IEnumerable<int> xs, Func<int, bool> f, int fallback)
        {
            foreach (var x in xs) if (f(x)) return x;
            return fallback;
        }
    }

    /// 알림 띠(완료·실패·경고·안내). 오른쪽에 단추를 둘 수 있음
    sealed class Banner : Panel
    {
        readonly TLabel icon = new TLabel("", "h2");
        readonly TLabel title = new TLabel("", "bold", wrap: true);
        readonly TLabel text = new TLabel("", "sub", wrap: true);
        readonly List<TButton> actions = new List<TButton>();
        readonly TButton close;
        string tone = "info";

        public Banner()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            title.Font = TK.F(14, true);
            close = new TButton("✕", Kind.Ghost, () => { Visible = false; TK.Relayout(this); });
            Controls.Add(icon);
            Controls.Add(title);
            Controls.Add(text);
            Controls.Add(close);
            Visible = false;
        }

        public void Show(string tone, string title, string text = "", params (string Text, Action Click, Kind Kind)[] acts)
        {
            this.tone = tone;
            var P = TK.P;
            BackColor = P.Bg;
            foreach (var b in actions) { Controls.Remove(b); b.Dispose(); }
            actions.Clear();
            foreach (var a in acts)
            {
                var b = new TButton(a.Text, a.Kind, a.Click);
                actions.Add(b);
                Controls.Add(b);
            }
            foreach (Control c in Controls) c.BackColor = P.Soft(tone);
            icon.Text = tone == "ok" ? "✓" : tone == "info" ? "i" : "!";
            icon.Color = P.Tone(tone);
            this.title.Text = title;
            this.text.Text = text ?? "";
            this.text.Visible = !string.IsNullOrEmpty(text);
            Visible = true;
            PerformLayout();
            Invalidate();
            TK.Relayout(this);
        }

        int Arrange(int width, bool apply)
        {
            int padL = TK.Px(14), padT = TK.Px(10), padR = TK.Px(10);
            int iconW = TK.Px(22), gap = TK.Px(10);
            int cw = close.Width;
            int actW = actions.Sum(b => b.Width) + TK.Px(6) * Math.Max(0, actions.Count - 1);
            int textX = padL + iconW + gap;
            int textW = Math.Max(TK.Px(100), width - textX - gap - actW - (actions.Count > 0 ? gap : 0) - cw - padR);
            int th = title.GetPreferredSize(new Size(textW, 0)).Height;
            int bh = text.Visible ? text.GetPreferredSize(new Size(textW, 0)).Height : 0;
            int textH = th + (bh > 0 ? TK.Px(2) + bh : 0);
            int inner = Math.Max(textH, Math.Max(actions.Count > 0 ? actions.Max(b => b.Height) : 0, cw > 0 ? close.Height : 0));
            int h = padT * 2 + inner;
            if (apply)
            {
                icon.SetBounds(padL, padT, iconW, TK.LineHeight(icon.Font));
                title.SetBounds(textX, padT, textW, th);
                if (text.Visible) text.SetBounds(textX, padT + th + TK.Px(2), textW, bh);
                int x = width - padR - cw;
                close.SetBounds(x, padT, close.Width, close.Height);
                x -= gap;
                for (int i = actions.Count - 1; i >= 0; i--)
                {
                    var b = actions[i];
                    x -= b.Width;
                    b.SetBounds(x, (h - b.Height) / 2, b.Width, b.Height);
                    x -= TK.Px(6);
                }
            }
            return h;
        }

        public override Size GetPreferredSize(Size proposed) => new Size(proposed.Width, Arrange(proposed.Width > 0 ? proposed.Width : Width, false));

        protected override void OnLayout(LayoutEventArgs e) => Arrange(Width, true);

        protected override void OnPaint(PaintEventArgs e)
        {
            var P = TK.P;
            using (var b = new SolidBrush(P.Bg)) e.Graphics.FillRectangle(b, ClientRectangle);
            TK.Box(e.Graphics, ClientRectangle, 12, P.Soft(tone), tone == "info" ? P.Info : P.Tone(tone));
        }
    }
}
