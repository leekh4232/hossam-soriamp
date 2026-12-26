using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using SoriAmp.Core;

namespace SoriAmp.UI
{
    /// 세 창의 위치·크기·배율·붙이기를 관리
    /// 배율은 세 창이 함께 쓰므로 붙어 있는 창들의 모양이 항상 맞음
    sealed class WindowManager
    {
        public static readonly WindowManager Shared = new WindowManager();

        public const float MinScale = 1;
        public const float MaxScale = 6;
        /// 처음 실행할 때와 "기본 크기"의 배율
        public const float DefaultScale = 1.75f;
        static readonly WindowKind[] AllKinds = { WindowKind.Main, WindowKind.EQ, WindowKind.Playlist };

        /// 사용자가 정한 배율
        public float Scale { get; private set; } = 2;
        /// 실제 픽셀 배율. Windows 화면 배율(100%·125%·150%…)을 곱함
        public float PixelScale => Scale * dpi;
        float dpi = 1;

        public readonly Dictionary<WindowKind, SkinForm> Windows = new Dictionary<WindowKind, SkinForm>();
        readonly HashSet<WindowKind> shaded = new HashSet<WindowKind>();
        public SizeF PlaylistSize { get; private set; } = new SizeF(275, 203);
        public bool AlwaysOnTop { get; private set; }
        Timer timer;
        int frameCount;

        // 끌기 상태
        WindowKind? dragKind;
        List<WindowKind> dragGroup = new List<WindowKind>();
        Dictionary<WindowKind, Rectangle> dragStartFrames = new Dictionary<WindowKind, Rectangle>();
        Point dragStartMouse;
        float resizeStartScale = 1;
        SizeF resizeStartSize;

        public SkinForm Main => Windows[WindowKind.Main];

        public void Setup()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX / 96f;
            Windows[WindowKind.Main] = new MainView();
            Windows[WindowKind.EQ] = new EQView();
            Windows[WindowKind.Playlist] = new PlaylistView();
            // EQ·재생목록 창은 메인 창에 딸려 있어 함께 최소화되고 함께 앞으로 옴
            Windows[WindowKind.EQ].Owner = Main;
            Windows[WindowKind.Playlist].Owner = Main;
            Restore();
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (s, e) => screensChanged = true;
            timer = new Timer { Interval = 33 };
            timer.Tick += (s, e) => Tick();
            timer.Start();
        }

        void Tick()
        {
            frameCount++;
            if (Main.WindowState == FormWindowState.Minimized || InTray)
            {
                if (frameCount % 8 == 0) PlayerController.Shared.Tick();
                return;
            }
            if (screensChanged) PullWindowsIn();
            Main.Invalidate();
            if (frameCount % 8 == 0)
            {
                Windows[WindowKind.Playlist].Invalidate();
                PlayerController.Shared.Tick();
            }
        }

        // MARK: 크기

        public SizeF BaseSize(WindowKind k)
        {
            if (k == WindowKind.Playlist) return new SizeF(PlaylistSize.Width, shaded.Contains(k) ? 14 : PlaylistSize.Height);
            return new SizeF(275, shaded.Contains(k) ? 14 : 116);
        }

        Size PixelSize(WindowKind k)
        {
            var b = BaseSize(k);
            return new Size((int)Math.Round(b.Width * PixelScale), (int)Math.Round(b.Height * PixelScale));
        }

        public bool IsShaded(WindowKind k) => shaded.Contains(k);

        public bool IsVisible(WindowKind k) => Windows.TryGetValue(k, out SkinForm w) && w.Visible;

        List<WindowKind> VisibleKinds => AllKinds.Where(IsVisible).ToList();

        List<RectangleF> AllBounds => AllKinds.Select(k => (RectangleF)Windows[k].Bounds).ToList();

        /// 숨긴 창의 AllKinds 안 번호(Snap에 넘길 때 씀)
        HashSet<int> HiddenIndices => new HashSet<int>(Enumerable.Range(0, AllKinds.Length).Where(i => !IsVisible(AllKinds[i])));

        /// 창 높이가 바뀔 때 위쪽은 그대로 두고, 바로 아래 붙어 있던 창들을 함께 올리거나 내림
        /// 숨긴 창도 함께 옮겨야 다시 띄울 때 다른 창과 겹치지 않음
        void Resize(WindowKind k, Size size)
        {
            var old = Windows[k].Bounds;
            int dy = size.Height - old.Height;
            var below = new List<WindowKind>();
            if (dy != 0)
            {
                below = Snap.Attached(Array.IndexOf(AllKinds, k), AllBounds, HiddenIndices, (r, f) =>
                    f.Left < r.Right - 1 && f.Right > r.Left + 1 && Math.Abs(f.Top - r.Bottom) <= 1)
                    .Select(i => AllKinds[i]).Where(o => o != k).ToList();
            }
            Windows[k].Bounds = new Rectangle(old.Location, size);
            foreach (var o in below)
            {
                var f = Windows[o].Bounds;
                Windows[o].Location = new Point(f.Left, f.Top + dy);
            }
            Windows[k].Invalidate();
            Save();
        }

        /// 모든 창의 배율을 바꿈. anchor 창의 왼쪽 위를 기준으로 다른 창의 상대 위치도 같은 비율로 늘림
        public void SetScale(float s, WindowKind anchor = WindowKind.Main)
        {
            float next = Math.Max(MinScale, Math.Min(MaxScale, s));
            if (Math.Abs(next - Scale) < 0.001) return;
            float ratio = next / Scale;
            var a = Windows[anchor].Location;
            var tls = AllKinds.ToDictionary(k => k, k =>
            {
                var tl = Windows[k].Location;
                return new Point((int)Math.Round(a.X + (tl.X - a.X) * ratio), (int)Math.Round(a.Y + (tl.Y - a.Y) * ratio));
            });
            Scale = next;
            foreach (var k in AllKinds)
            {
                Windows[k].Bounds = new Rectangle(tls[k], PixelSize(k));
                Windows[k].Invalidate();
            }
            Save();
        }

        public void ToggleShade(WindowKind k)
        {
            if (!shaded.Remove(k)) shaded.Add(k);
            Resize(k, PixelSize(k));
        }

        public void SetVisible(WindowKind k, bool on)
        {
            if (k == WindowKind.Main || !Windows.TryGetValue(k, out SkinForm w)) return;
            if (on) w.Show(); else w.Hide();
            Save();
            PlayerController.Shared.OnChanged();
        }

        public void ToggleVisible(WindowKind k) => SetVisible(k, !IsVisible(k));

        public void SetAlwaysOnTop(bool on)
        {
            AlwaysOnTop = on;
            foreach (var w in Windows.Values) w.TopMost = on;
            PanelForm.ApplyTopMost(on);
            Save();
            PlayerController.Shared.OnChanged();
        }

        public void SetPlaylistSize(SizeF s)
        {
            PlaylistSize = new SizeF(Math.Max(275, (float)Math.Round(s.Width)), Math.Max(116, (float)Math.Round(s.Height)));
            Resize(WindowKind.Playlist, PixelSize(WindowKind.Playlist));
        }

        /// 메인 창을 내리면 딸린 창도 함께 내려감
        public void MinimizeAll() => Main.WindowState = FormWindowState.Minimized;

        // MARK: 끌어서 옮기기

        /// 메인 창을 끌면 붙어 있는 창이(숨긴 창도) 함께 움직임. Shift를 누르면 혼자 움직임
        public void BeginDrag(WindowKind k, bool alone)
        {
            dragKind = k;
            dragStartMouse = Cursor.Position;
            if (k == WindowKind.Main && !alone)
            {
                int idx = Array.IndexOf(AllKinds, WindowKind.Main);
                dragGroup = Snap.Connected(idx, AllBounds, HiddenIndices, 1.5f).Select(i => AllKinds[i]).ToList();
            }
            else dragGroup = new List<WindowKind> { k };
            dragStartFrames = AllKinds.ToDictionary(o => o, o => Windows[o].Bounds);
        }

        public void ContinueDrag()
        {
            if (!(dragKind is WindowKind k) || !dragStartFrames.TryGetValue(k, out Rectangle start)) return;
            var m = Cursor.Position;
            float dx = m.X - dragStartMouse.X, dy = m.Y - dragStartMouse.Y;
            var moving = new RectangleF(start.X + dx, start.Y + dy, start.Width, start.Height);
            var others = VisibleKinds.Where(o => !dragGroup.Contains(o)).Select(o => (RectangleF)Windows[o].Bounds).ToList();
            var snap = Snap.Offset(moving, others, Screens, 10 * dpi);
            dx += snap.Width;
            dy += snap.Height;
            foreach (var g in dragGroup)
                if (dragStartFrames.TryGetValue(g, out Rectangle f))
                    Windows[g].Location = new Point((int)Math.Round(f.X + dx), (int)Math.Round(f.Y + dy));
        }

        public void EndDrag()
        {
            dragKind = null;
            dragGroup = new List<WindowKind>();
            Save();
        }

        // MARK: 끌어서 크기 바꾸기

        public void BeginResize(WindowKind k)
        {
            dragKind = k;
            dragStartMouse = Cursor.Position;
            resizeStartScale = Scale;
            resizeStartSize = PlaylistSize;
        }

        public void ContinueResize()
        {
            if (!(dragKind is WindowKind k)) return;
            var m = Cursor.Position;
            float dx = m.X - dragStartMouse.X, dy = m.Y - dragStartMouse.Y;
            if (k == WindowKind.Playlist)
            {
                SetPlaylistSize(new SizeF(resizeStartSize.Width + dx / PixelScale, resizeStartSize.Height + dy / PixelScale));
            }
            else
            {
                // 메인·EQ 창은 모양을 유지한 채 전체 배율을 바꿈
                float startWidth = 275 * resizeStartScale * dpi;
                SetScale(resizeStartScale * (startWidth + dx) / startWidth, k);
            }
        }

        // MARK: 저장·복원

        static string Key(WindowKind k) => k == WindowKind.Main ? "main" : k == WindowKind.EQ ? "eq" : "playlist";

        public void Save()
        {
            if (Windows.Count < 3) return;
            Settings.Set("scale", (double)Scale);
            Settings.Set("playlistSize", new[] { (double)PlaylistSize.Width, PlaylistSize.Height });
            Settings.Set("shaded", shaded.Select(Key).ToArray());
            Settings.Set("alwaysOnTop", AlwaysOnTop);
            // 최소화된 동안은 위치가 화면 밖 값이라 저장하지 않음. 트레이에 숨긴 동안은 창이 모두 안 보여서 보임 여부를 덮어쓰면 안 됨
            if (Main.WindowState == FormWindowState.Minimized || InTray) return;
            foreach (var k in AllKinds)
            {
                var tl = Windows[k].Location;
                Settings.Set("pos." + Key(k), new[] { (double)tl.X, tl.Y });
                Settings.Set("visible." + Key(k), k == WindowKind.Main || IsVisible(k));
            }
        }

        void Restore()
        {
            var screen = Screen.PrimaryScreen.WorkingArea;
            if (Settings.Has("scale")) Scale = Math.Max(MinScale, Math.Min(MaxScale, (float)Settings.GetDouble("scale", DefaultScale)));
            if (Settings.GetDoubles("playlistSize") is double[] ps && ps.Length == 2)
                PlaylistSize = new SizeF(Math.Max(275, (float)ps[0]), Math.Max(116, (float)ps[1]));
            if (!Settings.Has("scale"))
            {
                // 처음 실행: 기본 배율로 하되, 세 창을 세로로 쌓아 화면을 넘으면 줄임
                Scale = Math.Max(1, Math.Min(DefaultScale, (screen.Height - 60) / dpi / (116 + 116 + PlaylistSize.Height)));
            }
            foreach (var s in Settings.GetStrings("shaded") ?? new string[0])
                foreach (var k in AllKinds) if (Key(k) == s) shaded.Add(k);
            AlwaysOnTop = Settings.GetBool("alwaysOnTop");

            // 저장한 자리에서 제목줄을 잡을 수 있는 창은 그대로 두고, 화면 밖이 된 창(모니터가 바뀜 등)은 겹치지 않게 그 옆에 놓음
            var frames = new Dictionary<WindowKind, Rectangle>();
            foreach (var k in AllKinds)
            {
                if (!(Settings.GetDoubles("pos." + Key(k)) is double[] p) || p.Length != 2) continue;
                var saved = new Rectangle(new Point((int)p[0], (int)p[1]), PixelSize(k));
                if (IsReachable(saved)) frames[k] = saved;
            }
            // 남은 자리가 하나도 없으면(처음 실행 등) 세 창을 화면 위쪽 가운데에 세로로 쌓음
            bool stacks = frames.Count == 0;
            var screens = Screens;
            int x = screen.Left + (screen.Width - (int)(275 * PixelScale)) / 2;
            int y = screen.Top + 30;
            foreach (var k in AllKinds)
            {
                var size = PixelSize(k);
                if (!frames.ContainsKey(k))
                {
                    var placed = AllKinds.Where(frames.ContainsKey).Select(o => (RectangleF)frames[o]).ToList();
                    var spot = stacks ? null : Snap.FreeSpot(size, placed, screens);
                    frames[k] = spot is RectangleF r ? Rectangle.Round(r) : new Rectangle(new Point(x, y), size);
                }
                y += size.Height;
                Windows[k].Bounds = frames[k];
                Windows[k].TopMost = AlwaysOnTop;
            }
        }

        static List<RectangleF> Screens => Screen.AllScreens.Select(s => (RectangleF)s.WorkingArea).ToList();

        bool IsReachable(Rectangle r) => Snap.Reachable(r, 14 * PixelScale, Screens);

        /// 모니터 구성이 바뀜. 최소화하거나 트레이에 숨긴 동안에는 자리를 알 수 없어 다시 보일 때 처리함
        bool screensChanged;

        /// 모니터가 빠지거나 해상도가 바뀌어 제목줄을 잡을 수 없게 된 창을 화면 안으로 옮김
        /// 먼저 그런 창들을 한 덩어리로 옮겨 배치를 지키고, 그래도 벗어나는 창만 따로 옮김
        void PullWindowsIn()
        {
            screensChanged = false;
            var lost = AllKinds.Where(k => !IsReachable(Windows[k].Bounds)).ToList();
            if (lost.Count == 0) return;
            void Move(WindowKind k, SizeF d) => Windows[k].Location += Size.Round(d);
            var shift = Snap.PullIn(lost.Select(k => Windows[k].Bounds).Aggregate(Rectangle.Union), Screens);
            foreach (var k in lost) Move(k, shift);
            foreach (var k in lost.Where(k => !IsReachable(Windows[k].Bounds)).ToList()) Move(k, Snap.PullIn(Windows[k].Bounds, Screens));
            Save();
        }

        /// 메인 창을 띄운 뒤 부름
        public void ShowSecondary()
        {
            foreach (var k in new[] { WindowKind.EQ, WindowKind.Playlist })
                if (Settings.GetBool("visible." + Key(k), true)) Windows[k].Show();
        }

        public void RedrawAll()
        {
            foreach (var w in Windows.Values) w.Invalidate();
        }

        // MARK: 트레이로 숨기기

        /// 메인 창을 닫아 트레이에만 남아 있는 상태
        public bool InTray { get; private set; }
        readonly List<WindowKind> trayHidden = new List<WindowKind>();

        /// 세 창을 숨기고 재생은 계속함. 다시 열 때 보이던 창만 되살림
        public void HideToTray()
        {
            if (InTray) return;
            Save();
            InTray = true;
            trayHidden.Clear();
            // 최소화하면 딸린 창도 안 보이는 것으로 나오므로 최소화하기 전에 저장한 값을 봄
            bool minimized = Main.WindowState == FormWindowState.Minimized;
            trayHidden.AddRange(new[] { WindowKind.EQ, WindowKind.Playlist }
                .Where(k => minimized ? Settings.GetBool("visible." + Key(k), true) : IsVisible(k)));
            foreach (var k in trayHidden) Windows[k].Hide();
            Main.Hide();
            TrayIcon.ShowHintOnce();
        }

        void ShowFromTray()
        {
            if (!InTray) return;
            InTray = false;
            Main.Show();
            if (Main.WindowState == FormWindowState.Minimized) Main.WindowState = FormWindowState.Normal;
            foreach (var k in trayHidden) Windows[k].Show();
            trayHidden.Clear();
        }

        public void BringAllToFront()
        {
            ShowFromTray();
            if (Main.WindowState == FormWindowState.Minimized) Main.WindowState = FormWindowState.Normal;
            Main.Activate();
        }
    }
}
