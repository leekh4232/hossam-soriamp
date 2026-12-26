using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using SoriAmp.Audio;
using SoriAmp.Core;

namespace SoriAmp.UI
{
    static class Menus
    {
        static PlayerController C => PlayerController.Shared;
        static WindowManager WM => WindowManager.Shared;
        static readonly Font MenuFont = new Font("Malgun Gothic", 9f);

        /// 메뉴 글자에서 &는 단축키 표시로 읽히므로 두 번 씀
        static ToolStripMenuItem Plain(string title) => new ToolStripMenuItem(title.Replace("&", "&&"));

        static ToolStripMenuItem Item(string title, Action action, bool check = false, string keys = null)
        {
            var i = Plain(title);
            i.Checked = check;
            if (keys != null) i.ShortcutKeyDisplayString = keys;
            if (action != null) i.Click += (s, e) => action();
            return i;
        }

        static ToolStripMenuItem Info(string title)
        {
            var i = Plain(title);
            i.Enabled = false;
            return i;
        }

        static ToolStripSeparator Sep() => new ToolStripSeparator();

        static ToolStripMenuItem Sub(string title, IEnumerable<ToolStripItem> items)
        {
            var i = Plain(title);
            i.DropDownItems.AddRange(items.ToArray());
            return i;
        }

        static ContextMenuStrip Menu(IEnumerable<ToolStripItem> items)
        {
            var m = new ContextMenuStrip { Font = MenuFont, ShowCheckMargin = true, ShowImageMargin = false };
            m.Items.AddRange(items.ToArray());
            return m;
        }

        /// 창 안의 위치(실제 픽셀)에 메뉴를 띄움. 닫히면 버림
        public static void Show(ContextMenuStrip menu, Control owner, Point p)
        {
            menu.Closed += (s, e) => owner.BeginInvoke((Action)menu.Dispose);
            menu.Show(owner, p);
        }

        /// 창의 기본 좌표(275×116 기준)로 위치를 줌
        public static void Show(ContextMenuStrip menu, Control owner, float baseX, float baseY)
        {
            float k = WM.PixelScale;
            Show(menu, owner, new Point((int)Math.Round(baseX * k), (int)Math.Round(baseY * k)));
        }

        // MARK: 메인 창 오른쪽 클릭·옵션 메뉴

        public static ContextMenuStrip MainMenu() => Menu(new ToolStripItem[]
        {
            Item("Hossam SoriAmp 정보", ShowAbout),
            Item("업데이트 확인…", () => AppUpdater.Check(true)),
            Sep(),
            Item("파일 열기…", () => OpenFiles(true), keys: "Ctrl+O"),
            Item("폴더 열기…", () => OpenFolder(true), keys: "Ctrl+Shift+O"),
            Item("파일 추가…", () => OpenFiles(false), keys: "Ctrl+L"),
            Item("주소 열기 (유튜브·라디오)…", URLPanel.Show, keys: "Ctrl+U"),
            Item("라디오 찾기…", RadioPanel.Show, keys: "Ctrl+Shift+R"),
            Item("유튜브 받기 (mp3·mp4)…", DownloadWindow.Show, keys: "Ctrl+D"),
            Item("재생목록 불러오기…", LoadPlaylist),
            Item("재생목록 저장…", SavePlaylist, keys: "Ctrl+S"),
            Item("파일 정보…", () => FileInfoPanel.Show(C.CurrentTrack), keys: "Ctrl+I"),
            Sep(),
            Item("이퀄라이저", () => WM.ToggleVisible(WindowKind.EQ), WM.IsVisible(WindowKind.EQ), "Ctrl+Alt+E"),
            Item("재생목록", () => WM.ToggleVisible(WindowKind.Playlist), WM.IsVisible(WindowKind.Playlist), "Ctrl+Alt+P"),
            Item("가사", LyricsPanel.Show, keys: "Ctrl+Alt+L"),
            Sep(),
            Sub("테마", ThemeItems()),
            Sub("크기", ScaleItems()),
            Sub("시각화", VisItems()),
            Sep(),
            Sub("재생", PlaybackItems()),
            Sub("출력 장치", OutputItems()),
            Item("메인 창 접기", () => WM.ToggleShade(WindowKind.Main), WM.IsShaded(WindowKind.Main), "Ctrl+W"),
            Item("항상 위에", () => WM.SetAlwaysOnTop(!WM.AlwaysOnTop), WM.AlwaysOnTop, "Ctrl+A"),
            Item("AI 연결 (MCP 등록)…", McpPanel.Show),
            Item("환경설정…", PreferencesWindow.Show, keys: "Ctrl+,"),
            Item("불편한 점 보내기…", FeedbackPanel.Show),
            Sub("도움말", new[] { Item("사용법", () => PreferencesWindow.OpenUrl("https://hossam.kr/apps/hossam-soriamp/manual.html")) }),
            Sep(),
            Item("트레이로 숨기기", WM.HideToTray),
            Item("종료", Program.Quit),
        });

        // MARK: 트레이 아이콘 오른쪽 클릭 메뉴

        /// 열 때마다 지금 상태로 항목을 다시 만듦
        public static ContextMenuStrip TrayMenu()
        {
            var m = Menu(new ToolStripItem[0]);
            m.Opening += (s, e) =>
            {
                var old = m.Items.Cast<ToolStripItem>().ToList();
                m.Items.Clear();
                old.ForEach(i => i.Dispose());
                m.Items.AddRange(TrayItems().ToArray());
                // 항목이 없던 메뉴는 열기가 취소된 채로 오므로 되돌림
                e.Cancel = false;
            };
            return m;
        }

        static IEnumerable<ToolStripItem> TrayItems()
        {
            string now = C.CurrentTrack is Track t ? t.DisplayTitle : "재생할 곡 없음";
            if (now.Length > 60) now = Util.Cut(now, 59) + "…";
            return new ToolStripItem[]
            {
                Info(now),
                Sep(),
                C.WantsPlaying ? Item("일시정지", C.Pause) : Item("재생", C.Play),
                Item("정지", C.Stop),
                Item("이전 곡", C.Previous),
                Item("다음 곡", C.Next),
                Item("이전 앨범", C.PreviousAlbum),
                Item("다음 앨범", C.NextAlbum),
                Sep(),
                Item("셔플", () => C.Shuffle = !C.Shuffle, C.Shuffle),
                Item("반복", () => C.RepeatOn = !C.RepeatOn, C.RepeatOn),
                Sub("취침 타이머", SleepItems()),
                Sub("출력 장치", OutputItems()),
                Sep(),
                Item("파일 열기…", () => OpenFiles(true)),
                Item("폴더 열기…", () => OpenFolder(true)),
                Item("주소 열기 (유튜브·라디오)…", URLPanel.Show),
                Item("유튜브 받기…", DownloadWindow.Show),
                Item("가사", LyricsPanel.Show),
                Item("AI 연결 (MCP 등록)…", McpPanel.Show),
                Item("환경설정…", PreferencesWindow.Show),
                Item("불편한 점 보내기…", FeedbackPanel.Show),
                Item("업데이트 확인…", () => AppUpdater.Check(true)),
                Sep(),
                WM.InTray ? Item("Hossam SoriAmp 창 열기", WM.BringAllToFront) : Item("트레이로 숨기기", WM.HideToTray),
                Item("종료", Program.Quit),
            };
        }

        static IEnumerable<ToolStripItem> PlaybackItems() => new ToolStripItem[]
        {
            Item("이전 곡", C.Previous, keys: "Z"),
            Item("재생", C.Play, keys: "X"),
            Item("일시정지", C.Pause, keys: "C"),
            Item("정지", C.Stop, keys: "V"),
            Item("다음 곡", C.Next, keys: "B"),
            Item("이전 앨범", C.PreviousAlbum, keys: "Shift+Z"),
            Item("다음 앨범", C.NextAlbum, keys: "Shift+B"),
            Sep(),
            Item("5초 뒤로", () => C.SeekBy(-5), keys: "←"),
            Item("5초 앞으로", () => C.SeekBy(5), keys: "→"),
            Item("곡으로 이동…", JumpPanel.Show, keys: "J"),
            Sep(),
            Item("셔플", () => C.Shuffle = !C.Shuffle, C.Shuffle, "S"),
            Item("반복", () => C.RepeatOn = !C.RepeatOn, C.RepeatOn, "R"),
            Item("갭리스 재생", () => C.Gapless = !C.Gapless, C.Gapless),
            Sub("음량 평준화", ReplayGainItems()),
            Sep(),
            Sub("취침 타이머", SleepItems()),
        };

        static IEnumerable<ToolStripItem> ReplayGainItems()
        {
            var names = new[] { (ReplayGainMode.Off, "끄기 (원음 그대로)"), (ReplayGainMode.Track, "곡 기준"), (ReplayGainMode.Album, "앨범 기준") };
            return names.Select(x => (ToolStripItem)Item(x.Item2, () => C.ReplayGainMode = x.Item1, C.ReplayGainMode == x.Item1));
        }

        static IEnumerable<ToolStripItem> SleepItems()
        {
            bool off = C.SleepAt == null && !C.SleepAfterTrack;
            var items = new List<ToolStripItem> { Item("끄기", () => C.SetSleep(null), off) };
            if (C.SleepAt is DateTime at)
            {
                int left = Math.Max(1, (int)Math.Ceiling((at - DateTime.UtcNow).TotalMinutes));
                items.Add(Info($"{left}분 남음"));
            }
            items.Add(Sep());
            foreach (int m in new[] { 15, 30, 45, 60, 90 }) items.Add(Item($"{m}분 뒤", () => C.SetSleep(m)));
            items.Add(Item("이 곡이 끝나면", C.SetSleepAfterTrack, C.SleepAfterTrack));
            return items;
        }

        static IEnumerable<ToolStripItem> OutputItems()
        {
            string selected = OutputDevice.SelectedId;
            var items = new List<ToolStripItem> { Item("시스템 기본 출력", () => C.SetOutputDevice(null), selected == null), Sep() };
            items.AddRange(OutputDevice.All.Select(d => (ToolStripItem)Item(d.Name, () => C.SetOutputDevice(d.Id), d.Id == selected)));
            if (OutputDevice.MissingName is string gone) items.Add(Item(gone + " (연결 안 됨)", null, true));
            items.Add(Sep());
            items.Add(Item("독점 모드", () => C.Exclusive = !C.Exclusive, C.Exclusive));
            return items;
        }

        static IEnumerable<ToolStripItem> ThemeItems()
        {
            var items = Core.Theme.BuiltIns.Select(t => (ToolStripItem)Item(
                t.InspiredBy != null ? $"{t.Name}  ({t.InspiredBy})" : t.Name, () => C.SetTheme(t), C.Theme.Name == t.Name)).ToList();
            var imported = ThemeStore.Imported;
            if (imported.Count > 0)
            {
                items.Add(Sep());
                items.AddRange(imported.Select(t => (ToolStripItem)Item(t.Name, () => C.SetTheme(t), C.Theme.Name == t.Name)));
            }
            items.Add(Sep());
            items.Add(Item("클래식 스킨(.wsz)에서 색 가져오기…", ImportSkin));
            return items;
        }

        static IEnumerable<ToolStripItem> ScaleItems()
        {
            float current = WM.Scale;
            var items = new[] { 1f, 1.25f, 1.5f, 1.75f, 2f, 2.5f, 3f, 4f }
                .Select(s => (ToolStripItem)Item($"{(int)(s * 100)}%", () => WM.SetScale(s), Math.Abs(current - s) < 0.01)).ToList();
            items.Add(Sep());
            items.Add(Item("크게", () => WM.SetScale(WM.Scale * 1.1f), keys: "Ctrl+="));
            items.Add(Item("작게", () => WM.SetScale(WM.Scale / 1.1f), keys: "Ctrl+-"));
            items.Add(Item("기본 크기", () => WM.SetScale(WindowManager.DefaultScale), keys: "Ctrl+0"));
            return items;
        }

        static IEnumerable<ToolStripItem> VisItems()
        {
            var items = VisModes.All.Select(m => (ToolStripItem)Item(m.Label(), () => C.VisMode = m, C.VisMode == m)).ToList();
            items.Add(Sep());
            items.Add(Item("피크 표시", () => C.VisPeaks = !C.VisPeaks, C.VisPeaks));
            return items;
        }

        public static ContextMenuStrip VisMenu() => Menu(VisItems());

        // MARK: EQ 프리셋 메뉴

        public static ContextMenuStrip PresetMenu()
        {
            // 지금 적용된 프리셋 왼쪽에 체크 표시
            ToolStripItem P(EQPreset p) => Item(p.Name, () => C.Apply(p), C.IsApplied(p));
            var load = EQPreset.BuiltIns.Select(P).ToList();
            if (C.UserPresets.Count > 0)
            {
                load.Add(Sep());
                load.AddRange(C.UserPresets.Select(P));
            }
            var items = new List<ToolStripItem>
            {
                Sub("불러오기", load),
                Item("평탄하게", () => C.Apply(EQPreset.Flat)),
                Sep(),
                Item("현재 설정을 프리셋으로 저장…", () =>
                {
                    if (!(Ask("프리셋 이름", "내 프리셋") is string name)) return;
                    var p = C.CurrentPreset;
                    p.Name = name;
                    var list = C.UserPresets.Where(x => x.Name != name).ToList();
                    list.Add(p);
                    C.UserPresets = list;
                }),
            };
            if (C.UserPresets.Count > 0)
                items.Add(Sub("내 프리셋 삭제", C.UserPresets.Select(p => (ToolStripItem)Item(p.Name, () =>
                    C.UserPresets = C.UserPresets.Where(x => x.Name != p.Name).ToList()))));
            if (C.CurrentTrack is Track t && t.IsFile)
            {
                items.Add(Sep());
                items.Add(Item("이 곡 전용으로 저장 (AUTO)", () =>
                {
                    var p = C.CurrentPreset;
                    p.Name = t.DisplayTitle;
                    var d = new Dictionary<string, EQPreset>(C.AutoPresets) { [t.Location] = p };
                    C.AutoPresets = d;
                    C.EqAuto = true;
                    C.ShowFlash("이 곡의 EQ를 저장함");
                }));
                if (C.AutoPresets.ContainsKey(t.Location))
                    items.Add(Item("이 곡 전용 EQ 지우기", () =>
                    {
                        var d = new Dictionary<string, EQPreset>(C.AutoPresets);
                        d.Remove(t.Location);
                        C.AutoPresets = d;
                    }));
            }
            items.Add(Sep());
            items.Add(Item("EQF 파일 불러오기…", ImportEQF));
            items.Add(Item("EQF 파일로 내보내기…", ExportEQF));
            return Menu(items);
        }

        // MARK: 파일 대화상자

        static IWin32Window Owner => WM.Windows.Count > 0 ? WM.Main : null;

        static string Patterns(IEnumerable<string> exts) => string.Join(";", exts.Select(e => "*." + e));

        static string AudioFilter =>
            $"음악·재생목록|{Patterns(MetadataLoader.AudioExtensions.Concat(PlaylistFile.Extensions))}|모든 파일|*.*";

        public static void OpenFiles(bool replace)
        {
            using (var d = new OpenFileDialog
            {
                Multiselect = true, Filter = AudioFilter, Title = replace ? "재생할 파일을 고르세요" : "재생목록에 추가할 파일을 고르세요",
            })
            {
                if (d.ShowDialog(Owner) != DialogResult.OK) return;
                C.Add(d.FileNames, replace);
            }
        }

        public static void OpenFolder(bool replace)
        {
            var folders = FolderPicker.Pick(Owner, "폴더 안의 음악 파일을 모두 추가함");
            if (folders.Count > 0) C.Add(folders, replace);
        }

        public static void LoadPlaylist()
        {
            using (var d = new OpenFileDialog { Filter = $"재생목록|{Patterns(PlaylistFile.Extensions)}" })
            {
                if (d.ShowDialog(Owner) != DialogResult.OK) return;
                C.Add(new[] { d.FileName }, true);
            }
        }

        public static void SavePlaylist()
        {
            using (var d = new SaveFileDialog
            {
                FileName = "재생목록.m3u8", Filter = "M3U8 재생목록|*.m3u8|M3U 재생목록|*.m3u|PLS 재생목록|*.pls",
                Title = "확장자를 .pls로 쓰면 PLS 형식으로 저장함",
            })
            {
                if (d.ShowDialog(Owner) != DialogResult.OK) return;
                try { PlaylistFile.Write(C.Playlist.Tracks, d.FileName); }
                catch (Exception e) { Alert("저장하지 못함", e.Message); }
            }
        }

        public static void ImportSkin()
        {
            using (var d = new OpenFileDialog { Filter = "Winamp 스킨|*.wsz;*.zip", Title = "클래식 Winamp 스킨에서 재생목록·시각화 색을 가져와 새 테마를 만듦" })
            {
                if (d.ShowDialog(Owner) != DialogResult.OK) return;
                try { C.SetTheme(ThemeStore.ImportSkin(d.FileName, C.Theme)); }
                catch (Exception e) { Alert("가져오지 못함", e.Message); }
            }
        }

        public static void ImportEQF()
        {
            using (var d = new OpenFileDialog { Filter = "Winamp EQ|*.eqf;*.q1|모든 파일|*.*" })
            {
                if (d.ShowDialog(Owner) != DialogResult.OK) return;
                byte[] data;
                try { data = File.ReadAllBytes(d.FileName); }
                catch (Exception e)
                {
                    Alert("읽지 못함", e.Message);
                    return;
                }
                var presets = EQFFile.Parse(data);
                if (presets.Count == 0)
                {
                    Alert("읽지 못함", "Winamp EQ 파일 형식이 아님");
                    return;
                }
                C.Apply(presets[0]);
                var list = C.UserPresets.ToList();
                list.AddRange(presets.Where(p => !list.Any(x => x.Name == p.Name)));
                C.UserPresets = list;
            }
        }

        public static void ExportEQF()
        {
            using (var d = new SaveFileDialog { FileName = "SoriAmp.eqf", Filter = "Winamp EQ|*.eqf" })
            {
                if (d.ShowDialog(Owner) != DialogResult.OK) return;
                var p = C.CurrentPreset;
                p.Name = Path.GetFileNameWithoutExtension(d.FileName);
                try { File.WriteAllBytes(d.FileName, EQFFile.Serialize(new[] { p })); }
                catch (Exception e) { Alert("저장하지 못함", e.Message); }
            }
        }

        // MARK: 알림

        /// MB_TOPMOST | MB_SETFOREGROUND. 트레이로 숨긴 동안에는 알림이 다른 창 뒤에 숨고 작업 표시줄에도 나오지 않을 수 있음
        const MessageBoxOptions Front = (MessageBoxOptions)0x50000;

        public static void Alert(string title, string text, bool front = false) =>
            MessageBox.Show(Owner, text, title, MessageBoxButtons.OK, MessageBoxIcon.Information,
                MessageBoxDefaultButton.Button1, front ? Front : 0);

        public static bool Confirm(string title, string text, string ok, bool front = false) =>
            MessageBox.Show(Owner, text + $"\n\n[확인]을 누르면 {ok}", title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button1, front ? Front : 0) == DialogResult.OK;

        public static string Ask(string title, string value)
        {
            using (var f = new Form
            {
                Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false,
                StartPosition = FormStartPosition.CenterParent, Font = MenuFont, AutoScaleMode = AutoScaleMode.None,
                ClientSize = new Size(300, 86), TopMost = WM.AlwaysOnTop,
            })
            {
                var box = new TextBox { Text = value, Left = 12, Top = 12, Width = 276 };
                var ok = new Button { Text = "확인", DialogResult = DialogResult.OK, Left = 132, Top = 48, Width = 75 };
                var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel, Left = 213, Top = 48, Width = 75 };
                f.Controls.AddRange(new Control[] { box, ok, cancel });
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                f.Scale(new SizeF(Tube.TK.S, Tube.TK.S));
                if (f.ShowDialog(Owner) != DialogResult.OK) return null;
                string s = box.Text.Trim();
                return s.Length == 0 ? null : s;
            }
        }

        public static void ShowAbout() =>
            MessageBox.Show(Owner, $"Hossam SoriAmp {AppUpdater.CurrentVersion}\n\nWinamp 2.x를 다시 해석한 Windows 음악 플레이어\n원음 그대로의 출력을 가장 중요하게 여김\n\nMIT License",
                "Hossam SoriAmp 정보", MessageBoxButtons.OK, MessageBoxIcon.None);
    }

    /// 어느 창에서나 통하는 Winamp 단축키. 메뉴 막대가 없으므로 Ctrl 단축키도 여기서 처리함
    static class KeyCommands
    {
        public static bool Handle(KeyEventArgs e)
        {
            var c = PlayerController.Shared;
            var wm = WindowManager.Shared;
            if (e.Control)
            {
                switch (e.KeyCode)
                {
                    case Keys.O when e.Shift: Menus.OpenFolder(true); return true;
                    case Keys.O: Menus.OpenFiles(true); return true;
                    case Keys.L when e.Alt: LyricsPanel.Show(); return true;
                    case Keys.L: Menus.OpenFiles(false); return true;
                    case Keys.U: URLPanel.Show(); return true;
                    case Keys.D: DownloadWindow.Show(); return true;
                    case Keys.R when e.Shift: RadioPanel.Show(); return true;
                    case Keys.S: Menus.SavePlaylist(); return true;
                    case Keys.I: FileInfoPanel.Show(c.CurrentTrack); return true;
                    case Keys.E when e.Alt: wm.ToggleVisible(WindowKind.EQ); return true;
                    case Keys.P when e.Alt: wm.ToggleVisible(WindowKind.Playlist); return true;
                    case Keys.Oemplus:
                    case Keys.Add: wm.SetScale(wm.Scale * 1.1f); return true;
                    case Keys.OemMinus:
                    case Keys.Subtract: wm.SetScale(wm.Scale / 1.1f); return true;
                    case Keys.D0:
                    case Keys.NumPad0: wm.SetScale(WindowManager.DefaultScale); return true;
                    case Keys.W: wm.ToggleShade(WindowKind.Main); return true;
                    case Keys.A: wm.SetAlwaysOnTop(!wm.AlwaysOnTop); return true;
                    case Keys.Oemcomma: PreferencesWindow.Show(); return true;
                }
                return false;
            }
            if (e.Alt) return false;
            // Shift+Z·Shift+B: 이전·다음 앨범
            if (e.Shift)
            {
                switch (e.KeyCode)
                {
                    case Keys.Z: c.PreviousAlbum(); return true;
                    case Keys.B: c.NextAlbum(); return true;
                }
            }
            switch (e.KeyCode)
            {
                case Keys.Left: c.SeekBy(-5); return true;
                case Keys.Right: c.SeekBy(5); return true;
                case Keys.Up: c.NudgeVolume(0.02); return true;
                case Keys.Down: c.NudgeVolume(-0.02); return true;
                case Keys.Space: c.TogglePlayPause(); return true;
                case Keys.Z: c.Previous(); return true;
                case Keys.X: c.Play(); return true;
                case Keys.C: c.Pause(); return true;
                case Keys.V: c.Stop(); return true;
                case Keys.B: c.Next(); return true;
                case Keys.L: Menus.OpenFiles(true); return true;
                case Keys.J: JumpPanel.Show(); return true;
                case Keys.S: c.Shuffle = !c.Shuffle; return true;
                case Keys.R: c.RepeatOn = !c.RepeatOn; return true;
            }
            return false;
        }
    }

    /// 여러 폴더를 한꺼번에 고르는 Windows 기본 폴더 선택 창(IFileOpenDialog)
    static class FolderPicker
    {
        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
        class FileOpenDialogRCW { }

        [ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOpenDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(uint c, IntPtr specs);
            void SetFileTypeIndex(uint i);
            void GetFileTypeIndex(out uint i);
            void Advise(IntPtr events, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint fos);
            void GetOptions(out uint fos);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(out IShellItem item);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void GetResult(out IShellItem item);
            void AddPlace(IShellItem item, int fdap);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string ext);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr filter);
            void GetResults(out IShellItemArray items);
            void GetSelectedItems(out IShellItemArray items);
        }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem parent);
            void GetDisplayName(uint sigdn, [MarshalAs(UnmanagedType.LPWStr)] out string name);
            void GetAttributes(uint mask, out uint attribs);
            void Compare(IShellItem item, uint hint, out int order);
        }

        [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemArray
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetPropertyStore(int flags, ref Guid riid, out IntPtr ppv);
            void GetPropertyDescriptionList(IntPtr keyType, ref Guid riid, out IntPtr ppv);
            void GetAttributes(int flags, uint mask, out uint attribs);
            void GetCount(out uint count);
            void GetItemAt(uint index, out IShellItem item);
            void EnumItems(out IntPtr e);
        }

        const uint FOS_PICKFOLDERS = 0x20, FOS_FORCEFILESYSTEM = 0x40, FOS_ALLOWMULTISELECT = 0x200, FOS_PATHMUSTEXIST = 0x800;
        const uint SIGDN_FILESYSPATH = 0x80058000;

        public static List<string> Pick(IWin32Window owner, string title)
        {
            var result = new List<string>();
            var dlg = (IFileOpenDialog)new FileOpenDialogRCW();
            try
            {
                dlg.SetOptions(FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_ALLOWMULTISELECT | FOS_PATHMUSTEXIST);
                dlg.SetTitle(title);
                if (dlg.Show(owner?.Handle ?? IntPtr.Zero) != 0) return result;
                dlg.GetResults(out IShellItemArray items);
                items.GetCount(out uint n);
                for (uint i = 0; i < n; i++)
                {
                    items.GetItemAt(i, out IShellItem item);
                    item.GetDisplayName(SIGDN_FILESYSPATH, out string path);
                    if (!string.IsNullOrEmpty(path)) result.Add(path);
                }
            }
            finally { Marshal.ReleaseComObject(dlg); }
            return result;
        }
    }
}
