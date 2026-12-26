using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using SoriAmp.Core;

namespace SoriAmp.UI
{
    enum WindowKind { Main, EQ, Playlist }

    /// 세 창의 공통 바탕. 테두리 없는 창이며 좌표는 원래 크기 기준이고 배율은 그리기와 마우스 변환에서만 적용함
    class SkinForm : Form
    {
        public readonly WindowKind Kind;
        enum Mode { None, Control, Move, Resize }
        Mode mode = Mode.None;

        public SkinForm(WindowKind kind)
        {
            Kind = kind;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = kind == WindowKind.Main;
            AllowDrop = true;
            KeyPreview = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
            Text = kind == WindowKind.Main ? "Hossam SoriAmp" : kind == WindowKind.EQ ? "이퀄라이저" : "재생목록";
            BackColor = Color.Black;
            if (Program.AppIcon != null) Icon = Program.AppIcon;
            PlayerController.Shared.Changed += () => { if (IsHandleCreated && Visible) Invalidate(); };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ClassStyle |= 0x20000;      // CS_DROPSHADOW
                cp.Style |= 0x20000 | 0x80000; // WS_MINIMIZEBOX | WS_SYSMENU: 작업 표시줄에서 눌러 내리고 올릴 수 있게
                return cp;
            }
        }

        [DllImport("imm32.dll")]
        static extern IntPtr ImmAssociateContext(IntPtr window, IntPtr context);

        /// 글자를 넣는 칸이 없는 창이므로 입력기를 떼어 냄. 붙어 있으면 한글 상태에서 글자 키가 모두 VK_PROCESSKEY로 와 단축키가 듣지 않음
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ImmAssociateContext(Handle, IntPtr.Zero);
        }

        protected PlayerController Controller => PlayerController.Shared;
        protected Theme Theme => Controller.Theme;
        protected float Scale_ => WindowManager.Shared.PixelScale;
        protected bool IsShaded => WindowManager.Shared.IsShaded(Kind);
        protected bool IsActive => ActiveForm == this;
        protected SizeF BaseSize => WindowManager.Shared.BaseSize(Kind);

        protected override void OnActivated(EventArgs e) { base.OnActivated(e); WindowManager.Shared.RedrawAll(); }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); WindowManager.Shared.RedrawAll(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Draw.Begin(e.Graphics, Scale_);
            try { DrawContent(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            Draw.G = null;
        }

        protected virtual void DrawContent() { }

        protected PointF BasePoint(Point p) => new PointF(p.X / Scale_, p.Y / Scale_);

        // MARK: 하위 클래스가 고치는 부분

        /// 버튼·슬라이더를 눌렀으면 true
        protected virtual bool ControlDown(PointF p, MouseEventArgs e) => false;
        protected virtual void ControlDragged(PointF p, MouseEventArgs e) { }
        protected virtual void ControlUp(PointF p, MouseEventArgs e) { }
        /// 크기 조절 손잡이 영역
        protected virtual RectangleF? ResizeRect => null;
        /// 제목줄 높이(두 번 누르면 접기)
        protected virtual float TitleHeight => 14;
        public virtual bool HandleKey(KeyEventArgs e) => false;
        protected virtual void Dropped(List<string> items, PointF p) => Controller.Add(items, false);
        /// 오른쪽 클릭 메뉴
        protected virtual ContextMenuStrip ContextMenuAt(PointF p) => Menus.MainMenu();

        // MARK: 마우스

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            var p = BasePoint(e.Location);
            if (e.Button == MouseButtons.Right)
            {
                Menus.Show(ContextMenuAt(p), this, e.Location);
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            Capture = true;
            if (ControlDown(p, e))
            {
                mode = Mode.Control;
                return;
            }
            if (e.Clicks == 2 && p.Y < TitleHeight)
            {
                WindowManager.Shared.ToggleShade(Kind);
                mode = Mode.None;
                return;
            }
            if (ResizeRect is RectangleF r && r.Contains(p))
            {
                mode = Mode.Resize;
                WindowManager.Shared.BeginResize(Kind);
                return;
            }
            mode = Mode.Move;
            WindowManager.Shared.BeginDrag(Kind, (ModifierKeys & Keys.Shift) != 0);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            switch (mode)
            {
                case Mode.Control: ControlDragged(BasePoint(e.Location), e); break;
                case Mode.Move: WindowManager.Shared.ContinueDrag(); break;
                case Mode.Resize: WindowManager.Shared.ContinueResize(); break;
                default:
                    Cursor = ResizeRect is RectangleF r && r.Contains(BasePoint(e.Location)) ? Cursors.SizeNWSE : Cursors.Default;
                    break;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            switch (mode)
            {
                case Mode.Control: ControlUp(BasePoint(e.Location), e); break;
                case Mode.Move:
                case Mode.Resize: WindowManager.Shared.EndDrag(); break;
            }
            mode = Mode.None;
            Capture = false;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            WheelVolume(e.Delta);
        }

        protected void WheelVolume(int delta)
        {
            var c = Controller;
            c.Volume = Math.Max(0, Math.Min(1, c.Volume + delta / 120.0 * 0.05));
            c.ShowFlash($"볼륨: {(int)Math.Round(c.Volume * 100)}%");
        }

        // MARK: 키

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            var e = new KeyEventArgs(keyData);
            if (HandleKey(e) || KeyCommands.Handle(e)) return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // MARK: 파일 끌어 놓기

        protected override void OnDragEnter(DragEventArgs e)
        {
            base.OnDragEnter(e);
            if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText))
                e.Effect = DragDropEffects.Copy;
        }

        protected override void OnDragDrop(DragEventArgs e)
        {
            base.OnDragDrop(e);
            var items = new List<string>();
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files) items.AddRange(files);
            else if (e.Data.GetData(DataFormats.UnicodeText) is string s)
            {
                s = s.Trim();
                if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    items.Add(s);
            }
            if (items.Count == 0) return;
            Activate();
            Dropped(items, BasePoint(PointToClient(new Point(e.X, e.Y))));
        }

        /// 눌린 상태로 그릴지
        protected bool IsPressed(string id) => pressedID == id && pressedInside;
        protected string pressedID;
        protected bool pressedInside;

        /// 창을 닫으면 숨기기만 함. 메인 창을 닫으면 트레이로 들어가고, 메뉴의 [종료]로만 앱을 끝냄
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && !Program.Quitting)
            {
                e.Cancel = true;
                if (Kind == WindowKind.Main) WindowManager.Shared.HideToTray();
                else WindowManager.Shared.SetVisible(Kind, false);
                return;
            }
            base.OnFormClosing(e);
        }
    }
}
