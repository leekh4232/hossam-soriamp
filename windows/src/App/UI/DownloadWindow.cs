using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using SoriAmp.Audio;
using SoriAmp.Core;
using SoriAmp.Download;
using SoriAmp.UI.Tube;

namespace SoriAmp.UI
{
    /// 유튜브 받기 창. 영상·재생목록을 mp3·mp4로 받고 챕터 분할·병합·앨범 묶기·태그까지 함
    /// 모양(색·둥근 단추·글꼴·밝은/어두운 테마)은 직접 그림(Tube/TubeKit.cs)
    sealed class DownloadWindow : PanelForm
    {
        protected override bool ScalesItself => true;

        public static new void Show() => Present("download", Make);

        /// 주소를 넣은 채로 엶(재생목록의 유튜브 곡 → 받기). 고른 곡만 받게 주소에 붙은 재생목록은 뗌
        public static void ShowWith(IEnumerable<string> urls)
        {
            var w = Present("download", Make);
            w.AddUrls(string.Join("\n", urls.Select(u => DownloadText.VideoAndList(u).Video == null ? u : DownloadText.OnlyVideo(u))));
        }

        /// 테마는 창의 부품(필드)을 만들기 전에 골라야 글 칸 바탕색까지 맞음
        static DownloadWindow Make()
        {
            TK.P = Palette.Pick();
            return new DownloadWindow();
        }

        static readonly string[] SaveKeys = { "each", "merge", "album" };
        static readonly (string Text, string Key)[] CookieBrowsers =
            { ("사용 안 함 (권장)", ""), ("Chrome", "chrome"), ("Edge", "edge"), ("Firefox", "firefox"), ("Brave", "brave"), ("Whale", "whale") };

        readonly Downloads d = Downloads.Shared;
        readonly Timer timer = new Timer { Interval = 400 };
        bool binding;
        string shownNotices = "";

        // 머리줄·알림
        readonly Control header;
        readonly Chip depChip = new Chip("도구 점검 중…") { Cursor = Cursors.Hand };
        readonly Chip ytChip = new Chip("yt-dlp ?");
        readonly Banner depBanner = new Banner(), infoBanner = new Banner(), resultBanner = new Banner();

        // 주소 칸
        readonly Card urlCard;
        readonly TextField url = new TextField(big: true);
        readonly Segmented newFmt = new Segmented("mp3", "mp4");

        // 목록
        readonly Card listCard;
        readonly TLabel count = new TLabel("", "sub");
        readonly TButton btnAll, btnClear, btnDel;
        readonly ItemTable table = new ItemTable();

        // 오른쪽 탭
        readonly Card sideCard;
        readonly Tabs tabs = new Tabs();

        // 항목 탭
        readonly TLabel head = new TLabel("", "h2", wrap: true);
        readonly TLabel headSub = new TLabel("", "hint", wrap: true);
        readonly TLabel lockNote = new TLabel("", "warn", wrap: true);
        readonly Segmented fmt = new Segmented("mp3 음원", "mp4 영상");
        readonly TextField name = new TextField();
        readonly Dropdown quality = new Dropdown(DownloadText.VideoQualities.Select(q => q == "최고" ? q + " (권장)" : q).ToArray());
        readonly Dropdown codec = new Dropdown(DownloadText.VideoCodecs.Select((c, i) => i == 0 ? c + " (권장)" : c).ToArray());
        readonly TCheck cover = new TCheck("썸네일을 앨범 커버로 넣기 (권장)");
        readonly Dropdown chMode = new Dropdown(DownloadText.ChapterModes);
        readonly TCheck accurate = new TCheck("정확하게 자르기 (다시 인코딩, 느림)");
        readonly TextField chText = new TextField(multiline: true, font: TK.Mono);
        readonly TLabel chNote = new TLabel("", "hint", wrap: true);
        readonly TLabel preview = new TLabel("", "sub", wrap: true);
        readonly TButton resetChapters;
        FormRow rowQuality, rowCodec, rowCover, rowAccurate;
        Control itemEmpty;
        Scroller itemScroll;

        // 저장 탭
        readonly RadioCard[] saveCards =
        {
            new RadioCard("각각 저장 (권장)", "항목마다 파일을 따로 만듭니다. 챕터별 분할 항목은 폴더 하나에 번호순으로 둡니다."),
            new RadioCard("하나로 병합", "모든 항목을 한 파일로 잇고, 각 항목(또는 그 챕터)을 챕터로 넣습니다. 형식이 모두 같아야 합니다."),
            new RadioCard("한 앨범으로 묶기 (mp3)", "모든 곡을 한 폴더에 01번부터 번호를 매기고 앨범·트랙 태그를 맞춥니다."),
        };
        readonly TextField mergeName = new TextField();
        readonly Segmented albumTarget = new Segmented("새 앨범 (권장)", "기존 앨범에 추가");
        readonly TextField albumName = new TextField();
        readonly TextField albumDir = ReadOnlyField();
        readonly Dropdown albumPos = new Dropdown();
        readonly TLabel albumInfo = new TLabel("", "hint", wrap: true);
        readonly TextField outDir = ReadOnlyField();
        readonly TLabel space = new TLabel("", "hint");
        readonly Dropdown jobs = new Dropdown(Enumerable.Range(1, 8).Select(i => $"{i}개 동시에").ToArray());
        readonly Dropdown cookies = new Dropdown(CookieBrowsers.Select(c => c.Text).ToArray());
        readonly TCheck addToPlaylist = new TCheck("다 받으면 SoriAmp 재생목록 끝에 추가");
        readonly TCheck agentAuto = new TCheck("mp3 앨범을 받은 뒤 에이전트로 자동 정리하기");
        readonly Dropdown agent = new Dropdown();
        Control mergeBox, albumBox;
        FormRow rowAlbumDir, rowAlbumPos;
        TButton pickOut, pickAlbum;

        // 기록 탭
        readonly TextField logBox = new TextField(multiline: true, font: TK.F(12, false, "Consolas")) { Editable = false };

        // 아래
        readonly Card bottomCard;
        readonly TLabel status = new TLabel("목록에 주소를 넣으면 받을 수 있습니다", "sub");
        readonly TProgress overall = new TProgress();
        readonly TButton openFolder, stop, start;
        readonly HRow bottomRow;

        DownloadWindow() : base("유튜브 받기", 1240, 800)
        {
            var P = TK.P;
            Font = TK.Body;
            BackColor = P.Bg;
            ForeColor = P.Text;
            MinimizeBox = true;
            ShowInTaskbar = true;
            KeyPreview = false;
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize = new Size(Math.Min(TK.Px(1240), area.Width - 40), Math.Min(TK.Px(800), area.Height - 60));
            MinimumSize = new Size(Math.Min(TK.Px(980), area.Width - 40), Math.Min(TK.Px(640), area.Height - 60));

            // 머리줄
            header = BuildHeader();

            // 주소 칸
            url.Placeholder = "유튜브 주소를 붙여 넣으세요. 여러 개를 한 번에 넣거나 이 창으로 끌어다 놓아도 됩니다";
            url.Box.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; AddFromField(); }
            };
            newFmt.Selected = d.NewFormat == "mp4" ? 1 : 0;
            newFmt.Picked += i => d.NewFormat = i == 1 ? "mp4" : "mp3";
            urlCard = new Card(new Padding(14, 12, 14, 12));
            var urlRow = new HRow(10, url, url, newFmt, new TButton("목록에 추가", Kind.Primary, AddFromField)) { Dock = DockStyle.Fill };
            urlCard.Body.Controls.Add(urlRow);

            // 목록
            btnAll = new TButton("모두 체크", Kind.Ghost, ToggleAll);
            btnClear = new TButton("완료 항목 비우기", Kind.Ghost, d.ClearDone);
            btnDel = new TButton("고른 항목 빼기", Kind.Ghost, () => d.Remove(table.Selected));
            listCard = new Card(new Padding(6, 8, 6, 6));
            var barHost = new Panel { Dock = DockStyle.Top, Height = TK.Px(38), Padding = new Padding(TK.Px(10), 0, TK.Px(4), TK.Px(4)) };
            barHost.Controls.Add(new HRow(4, count, count, btnAll, btnClear, btnDel) { Dock = DockStyle.Fill });
            table.Dock = DockStyle.Fill;
            listCard.Body.Controls.Add(table);
            listCard.Body.Controls.Add(barHost);
            table.SelectionChanged += () => { BindItems(); RefreshCounts(); };
            table.CheckToggled += _ => { RefreshCounts(); RefreshSaveTab(); };
            table.DeletePressed += () => d.Remove(table.Selected);
            table.PastePressed += () =>
            {
                try { if (Clipboard.ContainsText()) AddUrls(Clipboard.GetText()); } catch { }
            };
            table.RowMenu += p => { if (table.Selected.Count > 0) Popup(RowMenu(), table, p); };

            // 오른쪽 탭
            resetChapters = new TButton("유튜브 챕터로 되돌리기", Kind.Ghost, () =>
            {
                var sel = table.Selected;
                if (sel.Count == 1) chText.Text = sel[0].YtChapters.Replace("\n", "\r\n");
            });
            sideCard = new Card(new Padding(12, 6, 8, 10));
            tabs.Dock = DockStyle.Fill;
            tabs.Add("항목 설정", BuildItemTab());
            tabs.Add("저장", BuildSaveTab());
            tabs.Add("기록", BuildLogTab());
            tabs.Changed += i => { if (i == 2) RefreshLog(); };
            sideCard.Body.Controls.Add(tabs);

            // 아래
            openFolder = new TButton("저장 폴더 열기", Kind.Ghost, () => Open(d.LastFolder ?? d.Options.OutDir));
            stop = new TButton("중지", Kind.Danger, d.Stop) { Visible = false };
            start = new TButton("받기 시작", Kind.Primary, Start) { MinWidth = TK.Px(150) };
            bottomCard = new Card(new Padding(16, 12, 14, 12));
            var pcol = new VStack(6);
            pcol.Controls.Add(status);
            pcol.Controls.Add(overall);
            bottomRow = new HRow(14, pcol, pcol, openFolder, stop, start) { Dock = DockStyle.Fill };
            bottomCard.Body.Controls.Add(bottomRow);

            Controls.Add(header);
            Controls.Add(depBanner);
            Controls.Add(infoBanner);
            Controls.Add(resultBanner);
            Controls.Add(urlCard);
            Controls.Add(listCard);
            Controls.Add(sideCard);
            Controls.Add(bottomCard);

            EnableDrop(this);
            d.Changed += OnChanged;
            d.Finished += OnFinished;
            FormClosed += (s, e) =>
            {
                d.Changed -= OnChanged;
                d.Finished -= OnFinished;
                timer.Dispose();
            };
            timer.Tick += (s, e) => { table.Invalidate(); RefreshProgress(); };
            timer.Start();
            LoadOptions();
            SyncRows();
            BindItems();
            RefreshProgress();
            CheckTools();
            if (d.LastResult != null) ShowResult();
            try
            {
                string clip = Clipboard.ContainsText() ? Clipboard.GetText().Trim() : "";
                if (DownloadText.ExtractUrls(clip).Any(u => YouTube.IsYouTubeURL(u)) && d.Items.Count == 0) url.Text = clip;
            }
            catch { }
        }

        /// 경로를 보여 주기만 하는 칸(글자는 흐리게 하지 않음)
        static TextField ReadOnlyField()
        {
            var f = new TextField();
            f.Box.ReadOnly = true;
            return f;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            TK.TitleBar(this);
        }

        // MARK: 배치

        /// 위에서부터 머리줄·알림·주소 칸, 맨 아래 진행 칸, 가운데는 목록(왼쪽 약 63%)과 설정 탭
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (bottomCard == null) return;
            int padX = TK.Px(18), gap = TK.Px(12);
            int w = ClientSize.Width - padX * 2;
            int y = TK.Px(14);
            header.SetBounds(padX, y, w, header.GetPreferredSize(new Size(w, 0)).Height);
            y += header.Height + gap;
            foreach (var b in new[] { depBanner, infoBanner, resultBanner })
            {
                if (!b.Visible) continue;
                int h = b.GetPreferredSize(new Size(w, 0)).Height;
                b.SetBounds(padX, y, w, h);
                y += h + gap;
            }
            int uh = url.GetPreferredSize(Size.Empty).Height + TK.Px(24) + 2;
            urlCard.SetBounds(padX, y, w, uh);
            y += uh + gap;
            int bh = bottomRow.GetPreferredSize(new Size(w - TK.Px(30), 0)).Height + TK.Px(24) + 2;
            int bottom = ClientSize.Height - TK.Px(16);
            bottomCard.SetBounds(padX, bottom - bh, w, bh);
            int midH = bottom - bh - gap - y, lack = TK.Px(200) - midH;
            if (lack > 0 && WindowState == FormWindowState.Normal && IsHandleCreated)
            {
                // 알림이 여러 개 떠서 목록 자리가 모자라면 창을 화면 안에서 키움
                var area = Area;
                int height = Math.Min(Height + lack, area.Height);
                if (height > Height)
                {
                    // 배치 중에 바뀐 크기로는 다시 배치하지 않으므로 커진 만큼 여기서 더함
                    int before = ClientSize.Height;
                    SetBounds(Left, Math.Max(area.Top, Math.Min(Top, area.Bottom - height)), Width, height);
                    int grown = ClientSize.Height - before;
                    bottomCard.Top += grown;
                    midH += grown;
                }
            }
            midH = Math.Max(0, midH);
            int sideW = Math.Max(TK.Px(400), (int)((w - gap) * 0.37));
            listCard.SetBounds(padX, y, w - gap - sideW, midH);
            sideCard.SetBounds(padX + w - sideW, y, sideW, midH);
        }

        Control BuildHeader()
        {
            var title = new VStack(0);
            title.Controls.Add(new TLabel("유튜브 받기", "h1"));
            title.Controls.Add(new TLabel("유튜브 영상·재생목록을 mp3 320kbps 음원이나 mp4 영상으로 받습니다", "sub"));
            depChip.Click += (s, e) => CheckTools();
            var tools = new TButton("도구 ▾", Kind.Ghost);
            tools.Click += (s, e) => Popup(ToolsMenu(), tools, new Point(0, tools.Height + TK.Px(2)));
            return new HRow(10, title, new AppMark(), title, depChip, ytChip, tools);
        }

        static void Popup(ContextMenuStrip m, Control owner, Point p)
        {
            m.Closed += (s, e) => owner.BeginInvoke((Action)m.Dispose);
            m.Show(owner, p);
        }

        ContextMenuStrip ToolsMenu()
        {
            var m = TK.Menu();
            m.Item("필수 도구 다시 점검", CheckTools);
            m.Item("yt-dlp 최신 버전 확인·업데이트", UpdateTools);
            m.Items.Add(new ToolStripSeparator());
            string mode = Palette.Mode;
            m.Item("테마: 시스템 설정 따름", () => SetTheme("system"), check: mode == "system");
            m.Item("테마: 밝게", () => SetTheme("light"), check: mode == "light");
            m.Item("테마: 어둡게", () => SetTheme("dark"), check: mode == "dark");
            m.Items.Add(new ToolStripSeparator());
            m.Item("에이전트 정리 프롬프트 보기", ShowPrompt);
            m.Item("저장 폴더 열기", () => Open(d.Options.OutDir));
            return m;
        }

        /// 테마를 바꾸면 창을 다시 엶(목록·진행 상태는 Downloads에 있어 그대로 이어짐)
        void SetTheme(string mode)
        {
            Palette.Mode = mode;
            var bounds = Bounds;
            BeginInvoke((Action)(() =>
            {
                Close();
                Show();
                if (Application.OpenForms.OfType<DownloadWindow>().FirstOrDefault() is DownloadWindow w) w.Bounds = bounds;
            }));
        }

        void CheckTools()
        {
            var missing = Downloads.Tools();
            depChip.Text = missing.Count == 0 ? "필수 도구 준비됨" : $"필수 도구 {missing.Count}개 없음";
            depChip.Tone = missing.Count == 0 ? "ok" : "err";
            string v = ToolUpdater.InstalledVersion(ToolUpdater.Tool.YtDlp);
            ytChip.Text = "yt-dlp " + (string.IsNullOrEmpty(v) ? (Audio.Tools.Find("yt-dlp") != null ? "설치됨" : "없음") : v);
            if (missing.Count == 0) depBanner.Visible = false;
            else depBanner.Show("err", "받기에 필요한 도구가 없습니다", string.Join("\n", missing),
                ("yt-dlp 받기", UpdateTools, Kind.Primary));
            PerformLayout();
        }

        void UpdateTools()
        {
            infoBanner.Show("info", "yt-dlp 최신 버전을 확인하는 중입니다…");
            PerformLayout();
            ToolUpdater.Check(r =>
            {
                if (IsDisposed) return;
                if (r.Failures.Count > 0) infoBanner.Show("err", "도구를 업데이트하지 못했습니다", string.Join("\n", r.Failures));
                else if (r.Updated.Count > 0) infoBanner.Show("ok", "도구를 업데이트했습니다", string.Join(" · ", r.Updated));
                else infoBanner.Show("ok", "yt-dlp가 이미 최신 버전입니다");
                CheckTools();
            });
        }

        void EnableDrop(Control c)
        {
            c.AllowDrop = true;
            c.DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.UnicodeText) || e.Data.GetDataPresent(DataFormats.Text) ? DragDropEffects.Copy : DragDropEffects.None;
            c.DragDrop += (s, e) =>
            {
                if ((e.Data.GetData(DataFormats.UnicodeText) ?? e.Data.GetData(DataFormats.Text)) is string text) AddUrls(text);
            };
            foreach (Control child in c.Controls) EnableDrop(child);
        }

        // MARK: 항목 탭

        Control BuildItemTab()
        {
            var host = new Panel();
            var empty = new VStack(4);
            var e1 = new TLabel("항목을 고르면 여기서 설정합니다", "h2");
            var e2 = new TLabel("형식·화질·저장 이름·챕터를 항목마다 바꿀 수 있습니다.\n여러 항목을 고르면 함께 바뀝니다.", "sub", wrap: true);
            empty.Controls.Add(e1);
            empty.Controls.Add(e2);
            var emptyHost = new CenterBox(empty) { Dock = DockStyle.Fill };
            itemEmpty = emptyHost;

            var v = new VStack(12) { Padding = new Padding(TK.Px(4), TK.Px(6), TK.Px(8), TK.Px(8)) };
            v.Controls.Add(head);
            v.Controls.Add(headSub);
            v.Controls.Add(lockNote);
            var grid = new VStack(10);
            grid.Controls.Add(new FormRow("형식", fmt));
            name.Placeholder = "비우면 영상 제목";
            grid.Controls.Add(new FormRow("저장 이름", name));
            grid.Controls.Add(rowQuality = new FormRow("화질", quality));
            grid.Controls.Add(rowCodec = new FormRow("코덱", codec));
            grid.Controls.Add(rowCover = new FormRow("커버", cover));
            grid.Controls.Add(new FormRow("챕터", chMode));
            grid.Controls.Add(rowAccurate = new FormRow("", accurate));
            v.Controls.Add(grid);
            var chHead = new TLabel("챕터 목록", "section");
            v.Controls.Add(new HRow(10, chHead, chHead, resetChapters));
            chText.Placeholder = "00:00 가수 - 곡명\n03:45 가수 - 곡명\n…  (한 줄에 하나, 'MM:SS 제목' 또는 'H:MM:SS 제목')";
            chText.Box.ScrollBars = ScrollBars.None;  // 기본 스크롤 막대는 모양이 달라 숨김(휠·키보드로 넘김)
            v.Controls.Add(chText);
            v.Controls.Add(chNote);
            v.Controls.Add(new TLabel("저장될 이름 미리보기", "section"));
            v.Controls.Add(preview);
            itemScroll = new Scroller(v) { Dock = DockStyle.Fill };

            fmt.Picked += i => Apply(it => it.SetFormat(i == 1 ? "mp4" : "mp3"), rebind: true);
            name.TextChanged += (s, e) => Apply(it => it.CustomTitle = name.Text, single: true);
            quality.Picked += i => Apply(it => it.Quality = DownloadText.VideoQualities[i]);
            codec.Picked += i => Apply(it => it.Codec = i);
            cover.CheckedChanged += (s, e) => Apply(it => it.Cover = cover.Checked);
            chMode.Picked += i => Apply(it => it.ChapterMode = i, rebind: true);
            accurate.CheckedChanged += (s, e) => Apply(it => it.AccurateSplit = accurate.Checked);
            chText.TextChanged += (s, e) => Apply(it => it.ChapterText = chText.Text.Replace("\r\n", "\n"), single: true);

            host.Controls.Add(itemScroll);
            host.Controls.Add(emptyHost);
            return host;
        }

        /// 가운데에 놓는 칸(빈 상태 안내)
        sealed class CenterBox : Panel
        {
            readonly Control inner;

            public CenterBox(Control inner)
            {
                this.inner = inner;
                Controls.Add(inner);
            }

            protected override void OnLayout(LayoutEventArgs e)
            {
                int w = Math.Min(Width - TK.Px(20), TK.Px(360));
                int h = inner.GetPreferredSize(new Size(w, 0)).Height;
                inner.SetBounds((Width - w) / 2, (Height - h) / 2, w, h);
            }
        }

        void Apply(Action<DownloadItem> change, bool single = false, bool rebind = false)
        {
            if (binding) return;
            var sel = table.Selected.Where(i => i.Editable).ToList();
            if (single && sel.Count != 1) return;
            foreach (var it in sel) change(it);
            table.Invalidate();
            if (rebind) BindItems();
            else { RefreshVisibility(); RefreshPreview(); }
            RefreshSaveTab();
        }

        void BindItems()
        {
            var sel = table.Selected;
            itemScroll.Visible = sel.Count > 0;
            itemEmpty.Visible = sel.Count == 0;
            if (sel.Count == 0) return;
            binding = true;
            var it = sel[0];
            bool many = sel.Count > 1;
            bool editable = sel.All(x => x.Editable);
            head.Text = many ? $"{sel.Count}개 항목" : it.Title;
            headSub.Text = many ? "여기서 바꾼 설정이 고른 항목 모두에 들어갑니다"
                : string.Join("  ·  ", new[] { DownloadText.ChannelName(it.Info?.Uploader), Duration(it.Info?.Duration ?? 0), it.Url }.Where(s => !string.IsNullOrEmpty(s)));
            string lockText = sel.Any(x => x.State == ItemState.Loading) ? "정보를 가져오는 중이라 아직 바꿀 수 없습니다"
                : sel.Any(x => x.State == ItemState.Blocked) ? "받을 수 없는 항목입니다" + (it.Hint.Length > 0 ? ". " + it.Hint : "")
                : sel.Any(x => x.State == ItemState.Queued || x.State == ItemState.Running) ? "받는 중인 항목은 바꿀 수 없습니다" : "";
            lockNote.Text = lockText;
            lockNote.Visible = lockText.Length > 0;
            bool sameFmt = sel.Select(x => x.Fmt).Distinct().Count() == 1;
            fmt.Selected = sameFmt ? (it.Fmt == "mp4" ? 1 : 0) : -1;
            name.Text = many ? "" : it.CustomTitle;
            name.Placeholder = many ? "여러 항목은 각각 정함" : "비우면 영상 제목";
            name.Editable = editable && !many;
            quality.Selected = Math.Max(0, Array.IndexOf(DownloadText.VideoQualities, it.Quality));
            codec.Selected = it.Codec;
            cover.Checked = it.Cover;
            int rec = DownloadText.DefaultChapterMode(it.Fmt, it.YtChapters);
            for (int i = 0; i < DownloadText.ChapterModes.Length; i++)
                chMode.Items[i] = DownloadText.ChapterModes[i] + (i == rec && !many ? " (권장)" : "");
            chMode.Selected = it.ChapterMode;
            accurate.Checked = it.AccurateSplit;
            chText.Text = many ? "" : it.ChapterText.Replace("\n", "\r\n");
            chText.Placeholder = many ? "여러 항목을 고르면 챕터 목록은 고칠 수 없습니다" : "00:00 가수 - 곡명\n03:45 가수 - 곡명\n…  (한 줄에 하나)";
            chText.Editable = editable && !many;
            resetChapters.Enabled = editable && !many && it.YtChapters.Length > 0;
            foreach (Control c in new Control[] { fmt, quality, codec, cover, chMode, accurate }) c.Enabled = editable;
            binding = false;
            RefreshVisibility();
            RefreshPreview();
        }

        void RefreshVisibility()
        {
            var sel = table.Selected;
            bool mp4 = sel.Any(x => x.Fmt == "mp4"), mp3 = sel.Any(x => x.Fmt == "mp3");
            rowQuality.Visible = rowCodec.Visible = mp4;
            rowCover.Visible = mp3;
            rowAccurate.Visible = mp4 && sel.Any(x => x.ChapterMode == 2);
        }

        void RefreshPreview()
        {
            var sel = table.Selected;
            if (sel.Count != 1)
            {
                chNote.Text = preview.Text = "";
                return;
            }
            var names = sel[0].PreviewNames(out string note, out bool error);
            chNote.Text = note;
            chNote.Role = error ? "err" : sel[0].ChapterMode == 2 && note.Contains("구분이 없어") ? "warn" : sel[0].ChapterMode > 0 && !string.IsNullOrWhiteSpace(sel[0].ChapterText) ? "ok" : "hint";
            var shown = names.Take(12).ToList();
            if (names.Count > 12) shown.Add($"… 외 {names.Count - 12}개");
            preview.Text = string.Join("\n", shown);
        }

        // MARK: 저장 탭

        Control BuildSaveTab()
        {
            var v = new VStack(10) { Padding = new Padding(TK.Px(4), TK.Px(6), TK.Px(8), TK.Px(8)) };
            v.Controls.Add(new TLabel("저장 방식", "section"));
            foreach (var c in saveCards) v.Controls.Add(c);

            mergeName.Placeholder = "비우면 첫 항목 제목 외 N개";
            var mg = new VStack(8);
            mg.Controls.Add(new FormRow("병합 파일 이름", mergeName, labelWidth: 104));
            mergeBox = mg;
            v.Controls.Add(mg);

            var ag = new VStack(8);
            ag.Controls.Add(new FormRow("앨범 대상", albumTarget));
            albumName.Placeholder = "비우면 첫 항목 제목 외 N개";
            ag.Controls.Add(new FormRow("앨범 이름", albumName));
            albumDir.Placeholder = "기존 앨범 폴더를 고르세요";
            pickAlbum = new TButton("찾아보기", Kind.Normal, PickAlbum);
            ag.Controls.Add(rowAlbumDir = new FormRow("앨범 폴더", new HRow(8, albumDir, albumDir, pickAlbum)));
            ag.Controls.Add(rowAlbumPos = new FormRow("넣을 위치", albumPos));
            var infoRow = new FormRow("", albumInfo);
            ag.Controls.Add(infoRow);
            albumBox = ag;
            v.Controls.Add(ag);

            v.Controls.Add(new TLabel("저장 폴더", "section") { Margin = new Padding(0, TK.Px(4), 0, 0) });
            pickOut = new TButton("바꾸기", Kind.Normal, PickOut);
            v.Controls.Add(new HRow(8, outDir, outDir, pickOut));
            v.Controls.Add(space);
            v.Controls.Add(new FormRow("동시 작업", jobs, "권장 3개. 유튜브가 막으면(429) 줄여 주세요"));
            v.Controls.Add(new FormRow("로그인 정보", cookies, "로봇 확인·연령 제한·회원 전용 영상은 유튜브에 로그인한 브라우저를 고르면 받을 수 있습니다"));

            v.Controls.Add(new TLabel("받은 뒤", "section") { Margin = new Padding(0, TK.Px(4), 0, 0) });
            v.Controls.Add(addToPlaylist);
            v.Controls.Add(agentAuto);
            var prompt = new TButton("프롬프트 보기", Kind.Ghost, ShowPrompt);
            v.Controls.Add(new FormRow("에이전트", new HRow(8, agent, agent, prompt),
                "챕터별 mp3에 뒤쪽의 반복 구간이 아주 큰 파일 하나로 섞여 나오는 영상이 있습니다. 받기가 끝나면 설치된 AI 에이전트를 앨범 폴더에서 새 터미널 창으로 열어 그 파일을 지우고 번호를 다시 매기게 합니다. 삭제 전에 에이전트가 승인을 물으면 직접 확인해 주세요. 꺼 두어도 받기가 끝난 뒤 알림 띠의 [에이전트로 정리] 단추로 한 번씩 실행할 수 있습니다"));

            for (int i = 0; i < saveCards.Length; i++)
            {
                int k = i;
                saveCards[i].Picked += () =>
                {
                    if (binding || d.Running) return;
                    d.Options.Save = SaveKeys[k];
                    d.SaveOptions();
                    RefreshSaveTab();
                };
            }
            mergeName.TextChanged += (s, e) => { if (!binding) d.Options.MergeName = mergeName.Text; };
            albumName.TextChanged += (s, e) => { if (!binding) d.Options.AlbumName = albumName.Text; };
            albumTarget.Picked += i =>
            {
                if (binding) return;
                d.Options.AlbumExisting = i == 1;
                RefreshSaveTab();
            };
            albumPos.Picked += i => { if (!binding) d.Options.AlbumPos = i <= 0 ? (int?)null : i - 1; };
            jobs.Picked += i => { if (!binding) { d.Options.Jobs = i + 1; d.SaveOptions(); } };
            cookies.Picked += i => { if (!binding) d.Options.Cookies = CookieBrowsers[Math.Max(0, i)].Key; };
            addToPlaylist.CheckedChanged += (s, e) => { if (!binding) d.AddToPlaylist = addToPlaylist.Checked; };
            agentAuto.CheckedChanged += (s, e) => { if (!binding) d.AgentAuto = agentAuto.Checked; };
            agent.Picked += i => { if (!binding && i >= 0) d.Agent = AgentCleanup.Agents[i].Key; };
            return new Scroller(v);
        }

        Control BuildLogTab()
        {
            var host = new Panel();
            logBox.Dock = DockStyle.Fill;
            var clear = new TButton("지우기", Kind.Ghost, () => logBox.Text = "");
            var refresh = new TButton("새로 고침", Kind.Ghost, RefreshLog);
            var spacer = new TLabel("");
            var row = new HRow(6, spacer, spacer, refresh, clear) { Dock = DockStyle.Bottom, Height = clear.Height + TK.Px(8) };
            var top = new Panel { Dock = DockStyle.Top, Height = TK.Px(6) };
            host.Controls.Add(logBox);
            host.Controls.Add(row);
            host.Controls.Add(top);
            return host;
        }

        void LoadOptions()
        {
            ShowOptions();
            binding = true;
            addToPlaylist.Checked = d.AddToPlaylist;
            agentAuto.Checked = d.AgentAuto;
            var have = AgentCleanup.Installed();
            agent.Items.Clear();
            foreach (var a in AgentCleanup.Agents) agent.Items.Add(have.Contains(a.Key) ? a.Name : a.Name + " (설치 안 됨)");
            agent.Selected = Math.Max(0, Array.FindIndex(AgentCleanup.Agents, a => a.Key == d.Agent));
            binding = false;
            RefreshSaveTab();
        }

        /// 받기 설정을 칸에 보임. 창이 열려 있는 동안 MCP가 바꾼 것도 보이게 목록이 바뀔 때마다 부름
        void ShowOptions()
        {
            binding = true;
            var o = d.Options;
            bool otherAlbum = albumDir.Text != o.AlbumDir;
            mergeName.Text = o.MergeName;
            albumName.Text = o.AlbumName;
            albumDir.Text = o.AlbumDir;
            outDir.Text = o.OutDir;
            jobs.Selected = Math.Max(1, Math.Min(8, o.Jobs)) - 1;
            cookies.Selected = Math.Max(0, Array.FindIndex(CookieBrowsers, c => c.Key == o.Cookies));
            binding = false;
            if (otherAlbum) RefreshAlbumPositions();
        }

        void RefreshAlbumPositions()
        {
            var o = d.Options;
            if (o.AlbumExisting && Directory.Exists(o.AlbumDir)) FillAlbumPositions(o.AlbumDir);
        }

        void RefreshSaveTab()
        {
            string save = d.Options.Save;
            int k = Math.Max(0, Array.IndexOf(SaveKeys, save));
            for (int i = 0; i < saveCards.Length; i++) saveCards[i].On = i == k;
            mergeBox.Visible = save == "merge";
            albumBox.Visible = save == "album";
            bool existing = d.Options.AlbumExisting;
            albumTarget.Selected = existing ? 1 : 0;
            rowAlbumDir.Visible = rowAlbumPos.Visible = albumInfo.Parent.Visible = existing;
            int n = d.Targets().Count;
            string ph = "비우면 첫 항목 제목" + (n > 1 ? $" 외 {n - 1}개" : "");
            mergeName.Placeholder = ph;
            albumName.Placeholder = existing ? "비우면 기존 앨범 이름" : ph;
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(d.Options.OutDir)));
                space.Text = $"남은 공간 {Downloads.Size(drive.AvailableFreeSpace)}";
            }
            catch { space.Text = ""; }
        }

        void PickOut()
        {
            using (var dlg = new FolderBrowserDialog { SelectedPath = d.Options.OutDir, Description = "받은 파일을 저장할 폴더" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                d.Options.OutDir = outDir.Text = dlg.SelectedPath;
                d.SaveOptions();
                RefreshSaveTab();
                RefreshProgress();
            }
        }

        void PickAlbum()
        {
            using (var dlg = new FolderBrowserDialog { SelectedPath = Directory.Exists(d.Options.AlbumDir) ? d.Options.AlbumDir : d.Options.OutDir, Description = "곡을 넣을 기존 앨범 폴더" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                d.Options.AlbumDir = albumDir.Text = dlg.SelectedPath;
                FillAlbumPositions(dlg.SelectedPath);
            }
        }

        void FillAlbumPositions(string folder)
        {
            binding = true;
            albumPos.Items.Clear();
            string albumTitle;
            List<string> tracks;
            try { (albumTitle, tracks) = AlbumBuilder.Scan(folder); }
            catch (Exception e)
            {
                binding = false;
                albumInfo.Text = "폴더를 읽을 수 없습니다: " + e.Message;
                return;
            }
            albumPos.Items.Add("맨 뒤 (권장)");
            albumPos.Items.Add("맨 앞");
            for (int i = 0; i < tracks.Count; i++) albumPos.Items.Add($"{i + 1}번 곡 뒤 · {tracks[i]}");
            int pos = d.Options.AlbumPos is int p ? p + 1 : 0;
            albumPos.Selected = Math.Min(pos, albumPos.Items.Count - 1);
            binding = false;
            albumInfo.Text = $"앨범 '{albumTitle}' · {tracks.Count}곡. 넣은 뒤 모든 곡의 번호와 트랙 태그를 다시 매깁니다";
        }

        void ShowPrompt()
        {
            using (var f = new Form
            {
                Text = "에이전트에게 보내는 프롬프트", ClientSize = new Size(TK.Px(640), TK.Px(480)), StartPosition = FormStartPosition.CenterParent,
                Icon = Program.AppIcon, BackColor = TK.P.Bg, Padding = new Padding(TK.Px(14)), AutoScaleMode = AutoScaleMode.None,
            })
            {
                var box = new TextField(multiline: true) { Dock = DockStyle.Fill, Editable = false, BackColor = TK.P.Bg };
                box.Text = AgentCleanup.Prompt.Replace("\n", "\r\n");
                box.Box.ForeColor = TK.P.Text;
                f.Controls.Add(box);
                f.HandleCreated += (s, e) => TK.TitleBar(f);
                f.ShowDialog(this);
            }
        }

        // MARK: 목록

        void AddFromField()
        {
            if (AddUrls(url.Text)) url.Text = "";
        }

        public bool AddUrls(string text)
        {
            var urls = DownloadText.ExtractUrls(text);
            if (urls.Count == 0)
            {
                if (text.Trim().Length > 0) MessageBox.Show(this, "주소를 찾지 못했습니다.\n'https://www.youtube.com/…' 형식의 주소를 넣어 주세요", "유튜브 받기");
                return false;
            }
            var added = d.AddUrls(urls, d.NewFormat, AskPlaylist);
            if (added.Count > 0)
            {
                SyncRows();
                table.SelectOnly(added[0]);
            }
            return true;
        }

        string AskPlaylist(string u)
        {
            var r = MessageBox.Show(this, "재생목록 안의 영상 주소입니다.\n\n" + u + "\n\n[예] 재생목록 전체   [아니요] 이 영상만   [취소] 넣지 않음",
                "유튜브 받기", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);
            return r == DialogResult.Yes ? "list" : r == DialogResult.No ? "video" : null;
        }

        void ToggleAll()
        {
            bool all = d.Items.Where(i => i.State != ItemState.Blocked).All(i => i.Checked);
            foreach (var it in d.Items.Where(i => i.State != ItemState.Blocked)) it.Checked = !all;
            table.Invalidate();
            RefreshCounts();
        }

        ContextMenuStrip RowMenu()
        {
            var sel = table.Selected;
            var one = sel[0];
            var m = TK.Menu();
            m.Item("브라우저에서 열기", () => Open(one.Url));
            m.Item("주소 복사", () =>
            {
                try { Clipboard.SetText(string.Join("\r\n", sel.Select(x => x.Url))); }
                catch (System.Runtime.InteropServices.ExternalException)
                {
                    MessageBox.Show(this, "다른 프로그램이 클립보드를 쓰고 있어 복사하지 못했습니다. 다시 눌러 주세요", "유튜브 받기");
                }
            });
            if (one.Saved.Count > 0)
            {
                m.Item("저장한 위치 열기", () => Reveal(one.Saved[0]));
                m.Item("받은 파일 재생", () => PlayerController.Shared.Add(sel.SelectMany(x => x.Saved).Where(File.Exists), true));
            }
            var retry = sel.Where(x => x.State == ItemState.Blocked || x.State == ItemState.Failed).ToList();
            m.Item("정보 다시 가져오기", () => retry.ForEach(d.Refetch), enabled: retry.Count > 0);
            m.Items.Add(new ToolStripSeparator());
            m.Item("목록에서 빼기", () => d.Remove(sel));
            return m;
        }

        static string Duration(double sec) => sec > 0 ? DownloadText.FormatTime(sec) : "";

        void SyncRows()
        {
            table.SetItems(d.Items.ToList());
            RefreshCounts();
        }

        void RefreshCounts()
        {
            int n = d.Items.Count, sel = table.Selected.Count, loading = d.Items.Count(i => i.State == ItemState.Loading);
            var parts = new List<string> { $"모두 {n}개" };
            if (sel > 0) parts.Add($"고름 {sel}개");
            if (loading > 0) parts.Add($"정보 가져오는 중 {loading}개");
            count.Text = string.Join(" · ", parts);
            btnClear.Enabled = d.Items.Any(i => i.State == ItemState.Done);
            btnDel.Enabled = sel > 0;
            btnAll.Enabled = n > 0;
            RefreshButtons();
        }

        void RefreshButtons()
        {
            int n = d.Targets().Count;
            start.Enabled = !d.Running && n > 0;
            start.Text = d.Running ? "받는 중…" : n > 0 ? $"받기 시작 ({n})" : "받기 시작";
            stop.Visible = d.Running;
            stop.Enabled = d.Running && !d.Current.Ctx.Cancelled;
            bool idle = !d.Running;
            foreach (Control c in new Control[] { saveCards[0], saveCards[1], saveCards[2], mergeName, albumTarget, albumName, pickAlbum, albumPos, jobs, cookies, pickOut })
                c.Enabled = idle;
            stop.Parent?.PerformLayout();
        }

        void RefreshProgress()
        {
            if (d.Current is JobRunner run)
            {
                overall.Value = (int)(run.Overall * 10);
                int done = run.Items.Count(i => i.State == ItemState.Done), active = run.Items.Count(i => i.State == ItemState.Running),
                    queued = run.Items.Count(i => i.State == ItemState.Queued), failed = run.Items.Count(i => i.State == ItemState.Failed);
                var el = DateTime.Now - run.Started;
                status.Text = run.Ctx.Cancelled ? "멈추는 중…"
                    : $"{run.Overall:0}%  ·  완료 {done} · 진행 {active} · 대기 {queued} · 실패 {failed}" +
                      (run.Options.Save == "merge" && run.MergeLabel.Length > 0 ? "  ·  " + run.MergeLabel : "") + $"  ·  {(int)el.TotalMinutes}분 {el.Seconds:00}초";
            }
            else if (d.Items.Count == 0) status.Text = "목록에 주소를 넣으면 받을 수 있습니다";
            else
            {
                double total = d.Items.Sum(i => i.Info?.Duration ?? 0);
                status.Text = $"{d.Items.Count}개 항목 · 전체 길이 {(total > 0 ? DownloadText.FormatTime(total) : "-")} · 저장: {d.Options.OutDir}";
                if (d.LastResult == null) overall.Value = 0;
            }
        }

        void RefreshLog()
        {
            logBox.Text = string.Join("\r\n", d.RecentLog(300));
            logBox.Box.SelectionStart = logBox.Box.TextLength;
            logBox.Box.ScrollToCaret();
        }

        void OnChanged()
        {
            if (IsDisposed) return;
            SyncRows();
            RefreshProgress();
            ShowOptions();
            RefreshSaveTab();
            string notices = string.Join("\n", d.Notices);
            if (notices != shownNotices)
            {
                shownNotices = notices;
                if (notices.Length > 0)
                {
                    infoBanner.Show("info", d.Notices.Contains(YouTube.LiveNotice) ? "받을 수 없는 주소가 있습니다" : "재생목록 주소를 처리했습니다", notices);
                    PerformLayout();
                }
            }
            // 고른 항목이 정보를 다 받으면 설정 칸을 다시 채움(입력 중인 칸은 건드리지 않음)
            if (table.Selected.Count > 0 && !chText.Box.Focused && !name.Box.Focused) BindItems();
        }

        void OnFinished(JobResult r)
        {
            if (IsDisposed) return;
            ShowResult();
            RefreshAlbumPositions();
            RefreshLog();
            if (WindowState == FormWindowState.Minimized || !ContainsFocus) FlashWindow();
        }

        void ShowResult()
        {
            var r = d.LastResult;
            var fails = d.LastItems.Where(i => i.State == ItemState.Failed).ToList();
            var acts = new List<(string, Action, Kind)> { ("폴더 열기", () => Open(d.LastFolder), Kind.Primary) };
            if (d.CleanupFolder != null)
                acts.Add(("에이전트로 정리", () =>
                {
                    if (d.CleanupFolder != null && d.RunCleanup(d.CleanupFolder) is string err) MessageBox.Show(this, err, "에이전트 정리");
                }, Kind.Normal));
            string took = $"{(int)d.LastElapsed.TotalMinutes}분 {d.LastElapsed.Seconds:00}초";
            int saved = r.Saved.Count;
            if (r.Cancelled) resultBanner.Show("warn", $"중지했습니다 · 파일 {saved}개 저장", $"걸린 시간 {took} · {d.LastFolder}", acts.ToArray());
            else if (fails.Count > 0)
            {
                string detail = string.Join("\n", fails.Take(5).Select(i => $"• {Cut(i.Name, 60)} — {i.Error}"));
                if (fails.FirstOrDefault(i => i.Hint.Length > 0) is DownloadItem h) detail += "\n" + h.Hint;
                detail += "\n실패한 항목은 체크된 채로 남겨 두었습니다. '받기 시작'을 누르면 다시 받습니다.";
                resultBanner.Show("err", $"파일 {saved}개 저장 · 실패 {fails.Count}개", detail, acts.ToArray());
            }
            else resultBanner.Show("ok", $"다 받았습니다 · 파일 {saved}개", $"걸린 시간 {took} · {d.LastFolder}", acts.ToArray());
            overall.Value = !r.Cancelled && fails.Count == 0 ? 1000 : overall.Value;
            RefreshCounts();
            RefreshSaveTab();
            PerformLayout();
        }

        static string Cut(string s, int n) => s.Length > n ? s.Substring(0, n) + "…" : s;

        void Start()
        {
            var targets = d.Targets();
            if (targets.Count == 0) return;
            int loading = d.Items.Count(i => i.Checked && i.State == ItemState.Loading);
            if (loading > 0 && MessageBox.Show(this, $"정보를 가져오는 중인 {loading}개는 빼고 시작할까요?", "유튜브 받기", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            if (d.SpaceWarning(targets) is string warn &&
                MessageBox.Show(this, warn + "\n그래도 시작할까요?", "유튜브 받기", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            var errs = d.Start(targets);
            if (errs.Count > 0)
            {
                MessageBox.Show(this, "받기 전에 고칠 것이 있습니다.\n\n• " + string.Join("\n• ", errs), "유튜브 받기", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            resultBanner.Visible = false;
            PerformLayout();
            BindItems();
            RefreshCounts();
        }

        // MARK: 도우미

        static void Open(string target)
        {
            try { if (!string.IsNullOrEmpty(target)) Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
        }

        static void Reveal(string path)
        {
            try { Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool FlashWindow(IntPtr h, bool invert);

        void FlashWindow() => FlashWindow(Handle, true);
    }
}
