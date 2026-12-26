using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using SoriAmp.Audio;
using SoriAmp.Core;
using SoriAmp.UI.Tube;

namespace SoriAmp.UI
{
    /// 보조 창의 공통 바탕. 같은 종류의 창은 하나만 띄움
    class PanelForm : Form
    {
        static readonly Dictionary<string, PanelForm> open = new Dictionary<string, PanelForm>();
        public static readonly Font UIFont = new Font("Malgun Gothic", 9f);
        public static readonly Font SmallFont = new Font("Malgun Gothic", 8f);
        public static readonly Font BoldFont = new Font("Malgun Gothic", 9f, FontStyle.Bold);

        protected static T Present<T>(string key, Func<T> make) where T : PanelForm
        {
            if (open.TryGetValue(key, out PanelForm f) && f is T existing && !existing.IsDisposed)
            {
                if (existing.WindowState == FormWindowState.Minimized) existing.WindowState = FormWindowState.Normal;
                existing.Activate();
                return existing;
            }
            var p = make();
            open[key] = p;
            p.FormClosed += (s, e) => open.Remove(key);
            p.TopMost = WindowManager.Shared.AlwaysOnTop;
            p.Show();
            p.Activate();
            return p;
        }

        /// 「항상 위에」를 바꾸면 이미 열린 보조 창도 따르게 함
        public static void ApplyTopMost(bool on)
        {
            foreach (var f in open.Values) f.TopMost = on;
        }

        protected PanelForm(string title, int width, int height)
        {
            Text = title;
            Font = UIFont;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(width, height);
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = false;
            MinimizeBox = false;
            KeyPreview = true;
            Icon = Program.AppIcon;
        }

        /// 크기에 화면 배율을 스스로 곱해 만드는 창이면 true
        protected virtual bool ScalesItself => false;
        bool scaled;

        /// 창의 크기는 모두 96 DPI 기준으로 적고, 내용이 다 들어간 뒤 뜨기 직전에 화면 배율을 한 번 곱함
        /// (AutoScaleMode.Dpi는 내용이 들어가기 전에 끝나 버려 글자만 커지고 창과 칸은 그대로였음)
        protected override void CreateHandle()
        {
            if (!scaled && !ScalesItself)
            {
                scaled = true;
                Scale(new SizeF(TK.S, TK.S));
                if (content != null) Fit();
                else Size = new Size(Math.Min(Width, Area.Width), Math.Min(Height, Area.Height));
            }
            base.CreateHandle();
        }

        protected Rectangle Area => (IsHandleCreated ? Screen.FromControl(this) : Screen.FromPoint(MousePosition)).WorkingArea;

        Control content, footer;

        /// 내용 길이에 창 크기를 맞춤. 화면보다 길면 내용만 스크롤하고 단추 줄은 늘 아래에 보임
        protected void SetContent(Control col, Control buttons)
        {
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            scroll.Controls.Add(col);
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(14, 4, 14, 14) };
            bottom.Controls.Add(buttons);
            Controls.Add(scroll);
            Controls.Add(bottom);
            content = col;
            footer = bottom;
            foreach (var c in new[] { col, buttons })
                c.SizeChanged += (s, e) => { if (IsHandleCreated) Fit(); };
        }

        /// 창이 화면 높이에 걸려 스크롤될 때 방금 나온 내용을 보이게 함
        protected void Reveal(Control c) => ((Panel)content.Parent).ScrollControlIntoView(c);

        void Fit()
        {
            var area = Area;
            var buttons = footer.PreferredSize;
            int width = Math.Max(content.Width, buttons.Width), height = content.Height + buttons.Height, most = area.Height - (Height - ClientSize.Height);
            if (height > most)
            {
                height = most;
                width += SystemInformation.VerticalScrollBarWidth;
            }
            ClientSize = new Size(width, height);
            if (IsHandleCreated && Bottom > area.Bottom) Top = area.Bottom - Height;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) Close();
        }

        protected static Label Lbl(string text, bool bold = false, bool secondary = false, bool small = false)
        {
            return new Label
            {
                Text = text,
                UseMnemonic = false,  // 장치와 곡 이름의 &를 단축키 표시로 읽지 않게
                AutoSize = true,
                Font = bold ? BoldFont : small ? SmallFont : UIFont,
                ForeColor = secondary ? SystemColors.GrayText : SystemColors.ControlText,
                Margin = new Padding(3, 6, 3, 3),
            };
        }

        /// 줄바꿈되는 설명 글
        protected static Label Help(string text, int width = 520)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                MaximumSize = new Size(width, 0),
                Font = SmallFont,
                ForeColor = SystemColors.GrayText,
                Margin = new Padding(20, 0, 3, 6),
            };
        }

        protected static Button Btn(string text, Action click)
        {
            var b = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(75, 0), Padding = new Padding(6, 2, 6, 2), UseVisualStyleBackColor = true };
            b.Click += (s, e) => click();
            return b;
        }

        protected static FlowLayoutPanel Column() => new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(14),
        };

        /// 내용만큼 커지는 세로 줄
        protected static FlowLayoutPanel Stack(int padding = 0) => new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Margin = new Padding(0),
            Padding = new Padding(padding),
        };

        protected static FlowLayoutPanel Row(params Control[] items)
        {
            var p = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0) };
            p.Controls.AddRange(items);
            return p;
        }
    }

    // MARK: - 파일 정보

    sealed class FileInfoPanel : PanelForm
    {
        Track track;
        readonly Dictionary<string, TextBox> fields = new Dictionary<string, TextBox>();
        static readonly (string Key, string Title)[] Order =
        {
            ("title", "제목"), ("artist", "아티스트"), ("album", "앨범"), ("year", "연도"), ("track", "트랙"), ("genre", "장르"), ("comment", "설명"),
        };
        readonly TextBox pathBox = new TextBox { ReadOnly = true, BorderStyle = BorderStyle.None, Width = 400 };
        readonly Label formatLabel = new Label { AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
        readonly Button saveButton;
        readonly Label mp3Only = Lbl("태그 수정은 mp3 파일만 지원함", secondary: true);

        public static void Show(Track t)
        {
            if (t == null) return;
            Present("info", () => new FileInfoPanel()).Load(t);
        }

        FileInfoPanel() : base("파일 정보", 540, 400)
        {
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(16), AutoScroll = true };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            void AddRow(string title, Control c)
            {
                var l = Lbl(title, true);
                l.Anchor = AnchorStyles.Right;
                grid.Controls.Add(l);
                c.Anchor = AnchorStyles.Left | AnchorStyles.Right;
                grid.Controls.Add(c);
            }
            pathBox.BackColor = SystemColors.Control;
            AddRow("위치", pathBox);
            AddRow("형식", formatLabel);
            foreach (var (k, title) in Order)
            {
                var f = new TextBox();
                fields[k] = f;
                AddRow(title, f);
            }
            saveButton = Btn("태그 저장", Save);
            var close = Btn("닫기", Close);
            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(12) };
            buttons.Controls.Add(saveButton);
            buttons.Controls.Add(close);
            buttons.Controls.Add(mp3Only);
            Controls.Add(grid);
            Controls.Add(buttons);
            AcceptButton = saveButton;
        }

        new void Load(Track t)
        {
            track = t;
            pathBox.Text = t.Location;
            bool isMP3 = t.IsFile && t.Extension == "mp3";
            var info = new TagInfo();
            if (isMP3 && ID3.Read(t.Location) is TagInfo tag) info = tag;
            else
            {
                info.Title = t.Title ?? "";
                info.Artist = t.Artist ?? "";
                info.Album = t.Album ?? "";
            }
            var values = new Dictionary<string, string>
            {
                ["title"] = info.Title, ["artist"] = info.Artist, ["album"] = info.Album, ["year"] = info.Year,
                ["track"] = info.Track, ["genre"] = info.Genre, ["comment"] = info.Comment,
            };
            foreach (var kv in fields)
            {
                kv.Value.Text = values[kv.Key] ?? "";
                kv.Value.ReadOnly = !isMP3;
            }
            saveButton.Enabled = isMP3;
            mp3Only.Visible = !isMP3;

            var c = PlayerController.Shared;
            var parts = new List<string>();
            if (t.Id == c.CurrentTrack?.Id && c.Engine.HasSource)
            {
                var e = c.Engine;
                parts.Add($"{e.SourceSampleRate / 1000:0.0} kHz");
                if (e.SourceBitDepth > 0) parts.Add($"{e.SourceBitDepth}비트");
                parts.Add(e.SourceChannels == 1 ? "모노" : "스테레오");
                if (c.Kbps > 0) parts.Add($"{c.Kbps} kbps");
                parts.Add($"출력 {e.OutputRate / 1000:0.0} kHz" + (c.Exclusive ? " (독점)" : ""));
            }
            if (t.Duration is double d) parts.Add(TimeFormat.Long(d));
            switch (t.Source)
            {
                case TrackSource.YouTube: parts.Insert(0, "유튜브"); break;
                case TrackSource.Radio: parts.Insert(0, "인터넷 라디오"); break;
                default: parts.Insert(0, t.Extension.ToUpperInvariant()); break;
            }
            formatLabel.Text = string.Join(" · ", parts);
        }

        void Save()
        {
            var t = track;
            if (t == null) return;
            var info = new TagInfo
            {
                Title = fields["title"].Text, Artist = fields["artist"].Text, Album = fields["album"].Text, Year = fields["year"].Text,
                Track = fields["track"].Text, Genre = fields["genre"].Text, Comment = fields["comment"].Text,
            };
            var c = PlayerController.Shared;
            // 재생 중인 파일을 고쳐 쓰면 위치가 어긋나므로 잠시 멈춤
            bool wasCurrent = t.Id == c.CurrentTrack?.Id && c.Engine.HasSource;
            double time = c.CurrentTime;
            bool playing = c.IsPlaying, paused = c.IsPaused, saved = false;
            if (wasCurrent) c.Engine.Unload();
            try
            {
                ID3.Write(info, t.Location);
                c.RefreshMetadata(t);
                c.ShowFlash("태그를 저장함");
                saved = true;
            }
            catch (Exception e)
            {
                Menus.Alert("저장하지 못함", e.Message);
            }
            if (wasCurrent && c.Playlist.IndexOf(t.Id) is int i)
                c.PlayIndex(i, playing, position: time, paused: paused);
            // 저장하지 못했으면 쓰던 글이 사라지지 않게 창을 남김
            if (saved) Close();
        }
    }

    // MARK: - 주소 열기

    sealed class URLPanel : PanelForm
    {
        readonly TextBox field = new TextBox { Multiline = true, Width = 520, Height = 48, ScrollBars = ScrollBars.Vertical };
        readonly CheckBox replace = new CheckBox { Text = "지금 목록을 바꾸고 바로 재생", AutoSize = true };

        public static new void Show() => Present("url", () => new URLPanel());

        URLPanel() : base("주소 열기", 560, 190)
        {
            var col = Stack(14);
            col.Controls.Add(Lbl("유튜브 영상·재생목록 주소 또는 인터넷 라디오 주소(http://…, .pls, .m3u)"));
            try
            {
                string clip = Clipboard.ContainsText() ? Clipboard.GetText().Trim() : "";
                if (clip.StartsWith("http")) field.Text = clip;
            }
            catch { }
            col.Controls.Add(field);
            col.Controls.Add(Help("유튜브는 영상 없이 최고 음질 오디오만 재생함. 재생목록 주소를 넣으면 모든 곡을 추가함. 여러 주소는 줄을 바꿔 넣음", 520));
            var ok = Btn("추가", Add);
            col.Controls.Add(replace);
            SetContent(col, Row(Btn("취소", Close), ok));
            AcceptButton = ok;
        }

        void Add()
        {
            var urls = field.Text.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(s => s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (urls.Count == 0)
            {
                System.Media.SystemSounds.Beep.Play();
                return;
            }
            PlayerController.Shared.Add(urls, replace.Checked);
            Close();
        }
    }

    // MARK: - 라디오 찾기

    sealed class RadioPanel : PanelForm
    {
        sealed class Station
        {
            public string Name, Url, Country, Codec, Tags;
            public int Bitrate;
        }

        /// 처음 보여 줄 방송(SomaFM, 광고 없는 청취자 후원 방송)
        static readonly List<Station> Presets = new[]
        {
            ("Groove Salad", "groovesalad", "앰비언트·다운템포"), ("Drone Zone", "dronezone", "앰비언트"),
            ("Secret Agent", "secretagent", "라운지"), ("Lush", "lush", "보컬·일렉트로닉"),
            ("Indie Pop Rocks!", "indiepop", "인디팝"), ("Beat Blender", "beatblender", "딥하우스"),
            ("Sonic Universe", "sonicuniverse", "재즈"), ("Folk Forward", "folkfwd", "포크"),
            ("Underground 80s", "u80s", "80년대"), ("Left Coast 70s", "seventies", "70년대"),
        }.Select(x => new Station
        {
            Name = "SomaFM: " + x.Item1, Url = $"https://ice2.somafm.com/{x.Item2}-256-mp3", Country = "US", Codec = "MP3", Bitrate = 256, Tags = x.Item3,
        }).ToList();

        List<Station> stations = Presets;
        readonly ListView table = new ListView { View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, Dock = DockStyle.Fill };
        readonly TextBox search = new TextBox { Width = 380 };
        readonly CheckBox koreaOnly = new CheckBox { Text = "한국 방송만", AutoSize = true, Margin = new Padding(10, 5, 3, 3) };
        readonly Label status = Lbl("", secondary: true);
        /// 늦게 온 옛 검색 결과를 버리기 위한 번호
        int searchToken;
        const string Hint = "음질이 높은 방송부터 보여 줌. 두 번 누르면 재생목록에 추가";

        public static new void Show() => Present("radio", () => new RadioPanel());

        RadioPanel() : base("라디오 찾기", 760, 500)
        {
            search.SetCue("방송 이름 또는 장르(jazz, kpop, classical…)");
            search.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; RunSearch(); } };
            koreaOnly.CheckedChanged += (s, e) => RunSearch();
            // 열 너비에는 창의 배율이 닿지 않아 직접 곱함
            foreach (var (title, w) in new[] { ("방송", 300), ("장르", 180), ("나라", 50), ("형식", 60), ("kbps", 60) })
                table.Columns.Add(title, TK.Px(w));
            table.DoubleClick += (s, e) => AddSelected();
            status.Text = Hint;
            var top = Row(search, Btn("찾기", RunSearch), koreaOnly);
            top.Dock = DockStyle.Top;
            top.Padding = new Padding(10, 10, 10, 4);
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10) };
            var play = Btn("바로 재생", PlaySelected);
            bottom.Controls.Add(play);
            bottom.Controls.Add(Btn("재생목록에 추가", AddSelected));
            bottom.Controls.Add(status);
            var holder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 0, 10, 0) };
            holder.Controls.Add(table);
            Controls.Add(holder);
            Controls.Add(top);
            Controls.Add(bottom);
            Reload();
        }

        void Reload()
        {
            table.BeginUpdate();
            table.Items.Clear();
            foreach (var s in stations)
                table.Items.Add(new ListViewItem(new[] { s.Name, s.Tags, s.Country, s.Codec, s.Bitrate > 0 ? s.Bitrate.ToString() : "" }));
            table.EndUpdate();
        }

        void RunSearch() => RunSearch(search.Text.Trim(), false);

        void RunSearch(string q, bool byName)
        {
            int token = ++searchToken;
            if (q.Length == 0 && !koreaOnly.Checked)
            {
                stations = Presets;
                status.Text = Hint;
                Reload();
                return;
            }
            status.Text = "찾는 중…";
            bool korea = koreaOnly.Checked;
            // radio-browser.info: 누구나 쓰는 공개 방송 목록
            var query = new List<string> { "order=bitrate", "reverse=true", "limit=150", "hidebroken=true" };
            bool tagSearch = q.Length > 0 && !byName && !q.Contains(" ");
            if (q.Length > 0) query.Add((tagSearch ? "tag=" : "name=") + Uri.EscapeDataString(q.ToLowerInvariant()));
            if (korea) query.Add("countrycode=KR");
            string url = "https://all.api.radio-browser.info/json/stations/search?" + string.Join("&", query);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var found = new List<Station>();
                string failure = null;
                try
                {
                    var arr = Settings.Json().DeserializeObject(Encoding.UTF8.GetString(Net.Download(url, 15))) as IEnumerable
                        ?? throw new AppException("서버가 답하지 않음");
                    foreach (var o in arr.OfType<Dictionary<string, object>>())
                    {
                        string Str(string k) => o.TryGetValue(k, out object v) ? v as string : null;
                        string u = Str("url_resolved");
                        if (string.IsNullOrEmpty(u)) u = Str("url");
                        string name = Str("name");
                        if (string.IsNullOrEmpty(u) || name == null) continue;
                        found.Add(new Station
                        {
                            Name = name.Trim(), Url = u, Country = Str("countrycode") ?? "", Codec = Str("codec") ?? "",
                            Bitrate = (int)Settings.ToDouble(o.TryGetValue("bitrate", out object b) ? b : null), Tags = Str("tags") ?? "",
                        });
                    }
                }
                catch (Exception e) { failure = e.Message; }
                UIThread.Post(() =>
                {
                    if (IsDisposed || token != searchToken) return;
                    if (failure != null)
                    {
                        status.Text = "방송 목록을 받지 못함: " + failure;
                        return;
                    }
                    // 장르로 못 찾으면 이름으로 다시 찾음
                    if (found.Count == 0 && tagSearch)
                    {
                        RunSearch(q, true);
                        return;
                    }
                    stations = found;
                    status.Text = found.Count == 0 ? "찾지 못함" : $"{found.Count}개 방송";
                    Reload();
                });
            });
        }

        Station Selected => table.SelectedIndices.Count > 0 && table.SelectedIndices[0] < stations.Count ? stations[table.SelectedIndices[0]] : null;

        void AddSelected()
        {
            if (!(Selected is Station s)) return;
            PlayerController.Shared.AddRadio(s.Url, s.Name, false);
            PlayerController.Shared.ShowFlash("추가함: " + s.Name);
        }

        void PlaySelected()
        {
            if (!(Selected is Station s)) return;
            var c = PlayerController.Shared;
            c.AddRadio(s.Url, s.Name, false);
            c.PlayIndex(c.Playlist.Count - 1);
        }
    }

    // MARK: - 곡으로 이동

    sealed class JumpPanel : PanelForm
    {
        readonly TextBox search = new TextBox { Dock = DockStyle.Top };
        readonly ListBox table = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
        /// 창을 띄워 둔 동안 목록이 바뀔 수 있어 번호가 아니라 id로 기억함
        List<Guid> matches = new List<Guid>();

        public static new void Show()
        {
            var p = Present("jump", () => new JumpPanel());
            p.search.Text = "";
            p.Filter();
            p.search.Focus();
        }

        JumpPanel() : base("곡으로 이동", 480, 420)
        {
            search.SetCue("제목·가수·파일 이름으로 찾기");
            search.TextChanged += (s, e) => Filter();
            // 검색칸에서 위·아래 화살표로 목록을 움직이고 엔터로 재생
            search.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Down) table.SelectedIndex = Math.Min(matches.Count - 1, table.SelectedIndex + 1);
                else if (e.KeyCode == Keys.Up) table.SelectedIndex = Math.Min(matches.Count - 1, Math.Max(0, table.SelectedIndex - 1));
                else if (e.KeyCode == Keys.Enter) PlaySelected();
                else return;
                e.Handled = true;
                e.SuppressKeyPress = true;
            };
            table.DoubleClick += (s, e) => PlaySelected();
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 8, 0, 0) };
            bottom.Controls.Add(Btn("재생", PlaySelected));
            var holder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
            var inner = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 8, 0, 0) };
            inner.Controls.Add(table);
            holder.Controls.Add(inner);
            holder.Controls.Add(search);
            holder.Controls.Add(bottom);
            Controls.Add(holder);
            Filter();
        }

        void Filter()
        {
            string q = search.Text.ToLowerInvariant();
            var tracks = PlayerController.Shared.Playlist.Tracks;
            var found = Enumerable.Range(0, tracks.Count)
                .Where(i => q.Length == 0 || tracks[i].DisplayTitle.ToLowerInvariant().Contains(q) || tracks[i].FileName.ToLowerInvariant().Contains(q))
                .ToList();
            matches = found.Select(i => tracks[i].Id).ToList();
            table.BeginUpdate();
            table.Items.Clear();
            foreach (int i in found) table.Items.Add($"{i + 1}. {tracks[i].DisplayTitle}");
            table.EndUpdate();
            if (matches.Count > 0) table.SelectedIndex = 0;
        }

        void PlaySelected()
        {
            int r = table.SelectedIndex;
            if (r < 0 || r >= matches.Count) return;
            var c = PlayerController.Shared;
            if (!(c.Playlist.IndexOf(matches[r]) is int i))
            {
                // 그사이 목록에서 지운 곡
                System.Media.SystemSounds.Beep.Play();
                Filter();
                return;
            }
            c.PlayIndex(i);
            Close();
        }
    }

    // MARK: - 환경설정

    sealed class PreferencesWindow : PanelForm
    {
        public static new void Show() => Present("prefs", () => new PreferencesWindow());

        readonly PlayerController c = PlayerController.Shared;
        readonly Label deviceLabel = Lbl("", secondary: true);
        readonly ComboBox devicePopup = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 320 };
        readonly ComboBox gainPopup = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
        readonly TrackBar falloff = new TrackBar { Minimum = 0, Maximum = 100, TickStyle = TickStyle.None, Width = 200 };
        readonly Label toolsLabel = Lbl("", secondary: true);
        readonly Label ffmpegLabel = Lbl("", secondary: true);
        List<string> deviceIds = new List<string>();
        readonly List<Action> refreshers = new List<Action>();
        /// 코드로 칸을 채우는 중. 사용자가 고른 것으로 보지 않음
        bool filling;

        PreferencesWindow() : base("환경설정", 640, 500)
        {
            var tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(12, 4) };
            void Tab(string title, params Control[] items)
            {
                var page = new TabPage(title) { UseVisualStyleBackColor = true };
                var col = Column();
                col.Controls.AddRange(items);
                page.Controls.Add(col);
                tabs.TabPages.Add(page);
            }

            devicePopup.SelectedIndexChanged += (s, e) =>
            {
                int i = devicePopup.SelectedIndex;
                if (filling || i < 0 || i >= deviceIds.Count) return;
                c.SetOutputDevice(deviceIds[i]);
                UpdateDevice();
            };
            gainPopup.Items.AddRange(new object[] { "끄기 (원음 그대로)", "곡 기준", "앨범 기준" });
            gainPopup.SelectedIndexChanged += (s, e) =>
                c.ReplayGainMode = gainPopup.SelectedIndex == 1 ? ReplayGainMode.Track : gainPopup.SelectedIndex == 2 ? ReplayGainMode.Album : ReplayGainMode.Off;
            refreshers.Add(() => gainPopup.SelectedIndex = c.ReplayGainMode == ReplayGainMode.Track ? 1 : c.ReplayGainMode == ReplayGainMode.Album ? 2 : 0);
            falloff.Value = (int)Math.Round(c.VisFalloff * 100);
            falloff.ValueChanged += (s, e) => c.VisFalloff = falloff.Value / 100.0;
            UpdateTools();

            Tab("음질",
                Row(Lbl("출력 장치"), devicePopup),
                deviceLabel,
                Check("독점 모드", () => c.Exclusive, v => { c.Exclusive = v; UpdateDevice(); }),
                Help("켜 두는 동안 이 장치를 SoriAmp만 쓰게 해 Windows 오디오 엔진(믹서·리샘플러)을 거치지 않고 원음 그대로 내보냄. 그동안 다른 앱의 소리는 다른 출력 장치로 나가거나, 다른 장치가 없으면 나지 않음. Windows 소리 설정의 \"앱이 이 장치를 단독으로 제어하도록 허용\"이 켜져 있어야 함"),
                Check("출력 장치 샘플레이트를 곡에 맞춤 (권장)", () => c.MatchDeviceRate, v => { c.MatchDeviceRate = v; UpdateDevice(); }),
                Help("44.1kHz 곡은 44.1kHz로, 96kHz 곡은 96kHz로 장치를 바꿔 Windows의 리샘플링 없이 원음 그대로 내보냄. 장치가 지원하지 않는 값이면 그대로 둠. 끄면 장치 설정을 그대로 둠"),
                Check("EQ 클리핑 방지 (권장)", () => c.EqHeadroom, v => c.EqHeadroom = v),
                Help("EQ로 올린 만큼 전체 음량을 낮춰 소리가 찌그러지지 않게 함"),
                Lbl("볼륨을 100%로 두고 EQ와 음량 평준화를 끄면 신호에 아무 처리도 하지 않음", secondary: true));

            Tab("재생",
                Check("갭리스 재생 (권장)", () => c.Gapless, v => c.Gapless = v),
                Help("형식이 같은 다음 곡을 미리 이어 붙여 라이브·클래식 앨범처럼 이어지는 곡 사이가 끊기지 않게 함"),
                Row(Lbl("음량 평준화"), gainPopup),
                Help("파일 태그의 ReplayGain 값으로 곡마다 다른 음량을 맞춤. 소리를 줄이는 쪽으로만 적용해 찌그러지지 않음. 값이 없는 곡과 유튜브·라디오는 그대로 재생함"));

            Tab("화면",
                Check("곡 제목 흐르게 하기", () => c.ScrollTitle, v => c.ScrollTitle = v),
                Check("시각화 피크 표시", () => c.VisPeaks, v => c.VisPeaks = v),
                Check("남은 시간으로 표시", () => c.ShowRemaining, v => c.ShowRemaining = v),
                Row(Lbl("시각화 떨어지는 속도"), falloff),
                Check("파일 탐색기의 \"연결 프로그램\"에 SoriAmp 등록", () => Program.IsRegistered, v => { if (v) Program.Register(); else Program.Unregister(); }),
                Help("음악 파일을 오른쪽 클릭했을 때 \"연결 프로그램\" 목록에 SoriAmp를 넣음. 기본 앱은 바꾸지 않음"));

            Tab("Last.fm", LastFMViews());

            var checkNow = Btn("지금 확인", null);
            checkNow.Click += (s, e) => CheckTools(checkNow);
            Tab("업데이트",
                Check("Hossam SoriAmp 새 버전 자동 확인 (권장)", () => AppUpdater.AutoCheck, v => AppUpdater.AutoCheck = v),
                Help($"하루 한 번 GitHub 릴리스를 확인하고, 새 버전이 있으면 설치할지 물어봄. 지금 버전 {AppUpdater.CurrentVersion}"),
                Btn("지금 Hossam SoriAmp 업데이트 확인", () => AppUpdater.Check(true)),
                new Label { BorderStyle = BorderStyle.Fixed3D, Height = 2, Width = 560, Margin = new Padding(3, 10, 3, 10) },
                Check("yt-dlp·deno 자동 업데이트 (권장)", () => ToolUpdater.AutoUpdate, v => ToolUpdater.AutoUpdate = v),
                Help("유튜브 재생에 쓰는 도구. 하루 한 번 GitHub에서 최신 버전을 받아 %APPDATA%\\SoriAmp\\bin에 둠. 유튜브 재생이 막히면 바로 확인함. 받은 파일은 체크섬이 맞을 때만 설치함"),
                Row(checkNow, toolsLabel),
                ffmpegLabel);

            Controls.Add(tabs);
            RefreshValues();
            c.Changed += RefreshValues;
            FormClosed += (s, e) => c.Changed -= RefreshValues;
        }

        CheckBox Check(string title, Func<bool> on, Action<bool> changed)
        {
            var b = new CheckBox { Text = title, AutoSize = true, Margin = new Padding(3, 8, 3, 2) };
            b.CheckedChanged += (s, e) => { if (!filling) changed(b.Checked); };
            refreshers.Add(() => b.Checked = on());
            return b;
        }

        object shownDevice;

        /// 메뉴와 단축키, AI가 바꾼 값을 열린 창에도 보임
        void RefreshValues()
        {
            if (filling) return;
            filling = true;
            refreshers.ForEach(r => r());
            filling = false;
            var device = (OutputDevice.SelectedId, OutputDevice.HoggedId, c.Engine.OutputRate);
            if (!device.Equals(shownDevice))
            {
                shownDevice = device;
                FillDevices();
                UpdateDevice();
            }
            if (lfmButton.Enabled && LastFM.IsConnected != lfmShown) UpdateLastFM();
        }

        /// 다른 창에 있는 동안 장치를 꽂거나 뺐을 수 있음
        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            shownDevice = null;
            RefreshValues();
        }

        void FillDevices()
        {
            var list = OutputDevice.All;
            deviceIds = new List<string> { null };
            deviceIds.AddRange(list.Select(d => d.Id));
            // 고른 장치가 빠져 있어도 고른 것으로 보여야 시스템 기본 출력으로 되돌릴 수 있음
            string gone = OutputDevice.MissingName;
            if (gone != null) deviceIds.Add(OutputDevice.SelectedId);
            filling = true;
            devicePopup.Items.Clear();
            devicePopup.Items.Add("시스템 기본 출력");
            foreach (var d in list) devicePopup.Items.Add(d.Name);
            if (gone != null) devicePopup.Items.Add(gone + " (연결 안 됨)");
            devicePopup.SelectedIndex = Math.Max(0, deviceIds.IndexOf(OutputDevice.SelectedId));
            filling = false;
        }

        void UpdateDevice()
        {
            deviceLabel.Text = $"현재 출력: {OutputDevice.DeviceName} · {OutputDevice.CurrentRate / 1000.0:0.0} kHz" +
                               (OutputDevice.HoggedId != null ? " · 독점 중" : "");
        }

        // MARK: Last.fm

        readonly TextBox lfmKey = new TextBox { Width = 340 };
        readonly TextBox lfmSecret = new TextBox { Width = 340, UseSystemPasswordChar = true };
        readonly Label lfmStatus = Lbl("", secondary: true);
        Button lfmButton;
        bool lfmShown;

        Control[] LastFMViews()
        {
            lfmKey.Text = LastFM.ApiKey;
            lfmKey.SetCue("API 키");
            lfmSecret.Text = LastFM.Secret;
            lfmSecret.SetCue("Shared secret");
            lfmButton = Btn("연결", LastFMButton);
            UpdateLastFM();
            var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true };
            grid.Controls.Add(Lbl("API 키"));
            grid.Controls.Add(lfmKey);
            grid.Controls.Add(Lbl("비밀값"));
            grid.Controls.Add(lfmSecret);
            return new Control[]
            {
                Check("들은 곡을 Last.fm에 기록", () => LastFM.Enabled, v => LastFM.Enabled = v),
                Help("30초보다 긴 곡을 절반 또는 4분 넘게 들으면 기록함. 인터넷이 끊겨 보내지 못한 기록은 모아 두었다가 다음에 함께 보냄"),
                Help("Last.fm에서 API 계정을 만든 뒤 API 키와 Shared secret을 넣고 연결을 누르면 브라우저에서 허용을 받음. 비밀값과 로그인 정보는 Windows 자격 증명 관리자에 저장함"),
                Btn("API 키 만들기 페이지 열기", () => OpenUrl("https://www.last.fm/api/account/create")),
                grid,
                Row(lfmButton, lfmStatus),
            };
        }

        void UpdateLastFM()
        {
            lfmShown = LastFM.IsConnected;
            if (lfmShown)
            {
                lfmButton.Text = "연결 해제";
                lfmStatus.Text = "연결됨: " + (LastFM.UserName ?? "");
            }
            else
            {
                lfmButton.Text = "연결";
                lfmStatus.Text = "연결 안 됨";
            }
            lfmKey.Enabled = !lfmShown;
            lfmSecret.Enabled = !lfmShown;
        }

        void LastFMButton()
        {
            if (LastFM.IsConnected)
            {
                LastFM.Disconnect();
                UpdateLastFM();
                return;
            }
            if (lfmKey.Text.Trim().Length == 0 || lfmSecret.Text.Trim().Length == 0)
            {
                lfmStatus.Text = "API 키와 비밀값을 모두 넣으세요";
                return;
            }
            lfmButton.Enabled = false;
            lfmStatus.Text = "연결 중…";
            LastFM.Connect(lfmKey.Text, lfmSecret.Text, this, error =>
            {
                if (IsDisposed) return;
                lfmButton.Enabled = true;
                UpdateLastFM();
                if (error != null) lfmStatus.Text = "연결 실패: " + error;
            });
        }

        public static void OpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

        // MARK: 도구

        void UpdateTools()
        {
            string Version(ToolUpdater.Tool t)
            {
                if (ToolUpdater.InstalledVersion(t) is string v && File.Exists(ToolUpdater.Executable(t))) return v;
                return Tools.Find(ToolUpdater.Name(t)) != null ? "시스템 설치본" : "없음";
            }
            string text = $"yt-dlp {Version(ToolUpdater.Tool.YtDlp)} · deno {Version(ToolUpdater.Tool.Deno)}";
            if (ToolUpdater.LastCheck is DateTime last) text += " · 마지막 확인 " + last.ToLocalTime().ToString("g");
            toolsLabel.Text = text;
            ffmpegLabel.Text = Tools.Find("ffmpeg") != null
                ? "ffmpeg 있음"
                : "ffmpeg 없음  →  명령 프롬프트에서 winget install Gyan.FFmpeg 실행 (ogg·opus·라디오·유튜브 재생에 필요)";
        }

        void CheckTools(Button sender)
        {
            sender.Enabled = false;
            toolsLabel.Text = "확인 중…";
            ToolUpdater.Check(report =>
            {
                if (IsDisposed) return;
                sender.Enabled = true;
                Tools.ResetCache();
                UpdateTools();
                if (report.Failures.Count > 0) toolsLabel.Text += " · 실패: " + string.Join(", ", report.Failures);
                else if (report.Updated.Count == 0) toolsLabel.Text += " · 최신임";
            });
        }
    }

    // MARK: - 가사

    /// 지금 곡의 가사. 시간이 있는 가사(LRC)면 부르는 줄을 강조하고 가운데로 따라감
    sealed class LyricsPanel : PanelForm
    {
        public static new void Show() => Present("lyrics", () => new LyricsPanel());

        readonly PlayerController c = PlayerController.Shared;
        readonly RichTextBox text = new RichTextBox
        {
            Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, ScrollBars = RichTextBoxScrollBars.Vertical,
            BackColor = SystemColors.Window, DetectUrls = false,
        };
        Guid? shownTrack;
        Lyrics shownLyrics;
        readonly List<(int Start, int Length)> ranges = new List<(int, int)>();
        int? current;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 200 };
        readonly Font baseFont = new Font("Malgun Gothic", 11f);
        readonly Font boldFont = new Font("Malgun Gothic", 12.5f, FontStyle.Bold);

        LyricsPanel() : base("가사", 420, 520)
        {
            var holder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 16, 12, 16), BackColor = SystemColors.Window };
            holder.Controls.Add(text);
            Controls.Add(holder);
            Action changed = Update;
            c.Changed += changed;
            FormClosed += (s, e) =>
            {
                c.Changed -= changed;
                timer.Stop();
            };
            timer.Tick += (s, e) => Follow();
            timer.Start();
            Update();
        }

        new void Update()
        {
            var t = c.CurrentTrack;
            Text = t != null ? "가사 — " + t.DisplayTitle : "가사";
            if (t?.Id == shownTrack && ReferenceEquals(c.Lyrics, shownLyrics)) return;
            shownTrack = t?.Id;
            shownLyrics = c.Lyrics;
            current = null;
            ranges.Clear();
            text.Clear();
            text.SelectionAlignment = HorizontalAlignment.Center;
            var l = c.Lyrics;
            if (l != null)
            {
                var sb = new StringBuilder();
                foreach (var line in l.Lines)
                {
                    string s = string.IsNullOrEmpty(line.Text) ? " " : line.Text;
                    ranges.Add((sb.Length, s.Length));
                    sb.Append(s).Append('\n');
                }
                text.Text = sb.ToString().TrimEnd('\n');
                text.SelectAll();
                text.SelectionFont = baseFont;
                text.SelectionColor = l.IsSynced ? SystemColors.GrayText : SystemColors.WindowText;
                text.SelectionAlignment = HorizontalAlignment.Center;
            }
            else
            {
                text.Text = t == null ? "재생 중인 곡이 없음"
                    : "가사 없음\n\n같은 폴더에 같은 이름의 .lrc 파일을 두거나\n파일 태그에 가사를 넣으면 여기에 보임";
                text.SelectAll();
                text.SelectionFont = baseFont;
                text.SelectionColor = SystemColors.GrayText;
                text.SelectionAlignment = HorizontalAlignment.Center;
            }
            text.Select(0, 0);
            Follow();
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        /// 부르는 줄을 굵게 하고 창 가운데로 옮김
        void Follow()
        {
            var l = shownLyrics;
            if (l == null || !l.IsSynced) return;
            int? i = l.IndexAt(c.CurrentTime);
            if (i == current) return;
            if (current is int old && old < ranges.Count)
            {
                text.Select(ranges[old].Start, ranges[old].Length);
                text.SelectionFont = baseFont;
                text.SelectionColor = SystemColors.GrayText;
            }
            current = i;
            if (!(i is int k) || k >= ranges.Count) { text.Select(0, 0); return; }
            text.Select(ranges[k].Start, ranges[k].Length);
            text.SelectionFont = boldFont;
            text.SelectionColor = SystemColors.WindowText;
            // 그 줄이 창 가운데 오게 스크롤
            var pos = text.GetPositionFromCharIndex(ranges[k].Start);
            int lineH = TextRenderer.MeasureText("가", boldFont).Height;
            int delta = (pos.Y - (text.ClientSize.Height - lineH) / 2) / Math.Max(1, lineH);
            const int EM_LINESCROLL = 0xB6;
            SendMessage(text.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)delta);
            text.Select(0, 0);
        }
    }

    static class CueBanner
    {
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

        /// 입력칸이 비었을 때 흐리게 보이는 안내 글
        public static void SetCue(this TextBox box, string cue)
        {
            const int EM_SETCUEBANNER = 0x1501;
            if (box.IsHandleCreated) SendMessage(box.Handle, EM_SETCUEBANNER, (IntPtr)1, cue);
            else box.HandleCreated += (s, e) => SendMessage(box.Handle, EM_SETCUEBANNER, (IntPtr)1, cue);
        }
    }
}
