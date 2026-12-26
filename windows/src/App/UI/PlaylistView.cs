using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using SoriAmp.Core;
using static SoriAmp.UI.Draw;

namespace SoriAmp.UI
{
    /// 재생목록 창. 크기를 자유롭게 바꿀 수 있고(최소 275×116), 아래 버튼 메뉴는 창 안에서 위로 펼쳐짐
    sealed class PlaylistView : SkinForm
    {
        const float RowH = 11;
        const float FontSize = 7.5f;
        float scrollRow;
        /// Shift 선택의 기준 곡. 목록이 바뀌어도 어긋나지 않게 번호가 아니라 id로 기억함
        Guid? anchorID;
        /// 여러 곡을 고른 채 그중 하나를 누른 곡. 끌지 않고 놓으면 이 곡만 고름
        Guid? clickedID;
        Guid? shownCurrentID;
        int? dragRow;
        int dragMoved;
        float? scrollDrag;
        string openMenu;
        int? hoverItem;

        struct MenuItem
        {
            public string Title;
            public Action Action;
            public MenuItem(string title, Action action) { Title = title; Action = action; }
        }

        public PlaylistView() : base(WindowKind.Playlist)
        {
            collapsed = new HashSet<string>(Settings.GetStrings("collapsedAlbums") ?? new string[0]);
        }

        Playlist Playlist => Controller.Playlist;
        float W => BaseSize.Width;
        float H => BaseSize.Height;

        // MARK: 배치

        RectangleF ListRect => R(12, 20, W - 32, H - 58);
        RectangleF ScrollTrack => R(W - 15, 20, 8, H - 58);
        RectangleF CloseRect => R(W - 11, 4, 9, 9);
        RectangleF ShadeRect => R(W - 21, 4, 9, 9);
        protected override RectangleF? ResizeRect => IsShaded ? (RectangleF?)null : R(W - 20, H - 20, 20, 20);
        protected override float TitleHeight => IsShaded ? 14 : 20;

        List<(string Id, RectangleF Rect)> BottomButtons
        {
            get
            {
                float y = H - 30;
                return new List<(string, RectangleF)>
                {
                    ("ADD", R(14, y, 25, 18)), ("REM", R(43, y, 25, 18)), ("SEL", R(72, y, 25, 18)), ("MISC", R(101, y, 25, 18)),
                    ("LIST", R(W - 46, y, 25, 18)),
                };
            }
        }

        List<(string Id, Glyph Icon, RectangleF Rect)> MiniTransport
        {
            get
            {
                float x0 = W - 150 + 6, y = H - 16;
                var icons = new[] { ("prev", Glyph.Previous), ("play", Glyph.Play), ("pause", Glyph.Pause), ("stop", Glyph.Stop), ("next", Glyph.Next), ("eject", Glyph.Eject) };
                return icons.Select((v, i) => (v.Item1, v.Item2, R(x0 + i * 9, y, 8, 8))).ToList();
            }
        }

        /// 화면의 한 줄: 앨범 제목 줄(Start..End)이거나 곡(Track)
        struct Row
        {
            public bool IsAlbum;
            public int Start, End;   // 앨범 줄일 때 [Start, End)
            public int Track;        // 곡 줄일 때
            public int FirstTrack => IsAlbum ? Start : Track;
        }

        /// 접어 둔 앨범(폴더 경로). 앱을 다시 켜도 유지함
        HashSet<string> collapsed;

        void SaveCollapsed() => Settings.Set("collapsedAlbums", collapsed.ToArray());

        /// 폴더로 넣은 앨범 앞에는 제목 줄을 끼움. 접은 앨범은 곡을 숨김. 앨범 없이 넣은 곡은 제목 줄 없이 그대로 보임
        List<Row> Rows
        {
            get
            {
                var output = new List<Row>(Playlist.Count + 8);
                foreach (var (s, e) in Playlist.Albums)
                {
                    if (Playlist.Tracks[s].Group is string g)
                    {
                        output.Add(new Row { IsAlbum = true, Start = s, End = e });
                        if (collapsed.Contains(g)) continue;
                    }
                    for (int i = s; i < e; i++) output.Add(new Row { Track = i });
                }
                return output;
            }
        }

        /// 곡이 있는 화면 줄. 접은 앨범 안의 곡이면 그 앨범 줄
        int DisplayRow(int track)
        {
            var all = Rows;
            for (int k = 0; k < all.Count; k++)
            {
                var r = all[k];
                if (!r.IsAlbum && r.Track == track) return k;
                if (r.IsAlbum && r.Start <= track && track < r.End && collapsed.Contains(Playlist.Tracks[track].Group ?? "")) return k;
            }
            return 0;
        }

        void ToggleCollapse(int start)
        {
            if (!(Playlist.Tracks[start].Group is string g)) return;
            if (!collapsed.Remove(g)) collapsed.Add(g);
            SaveCollapsed();
            ClampScroll();
        }

        void SetAllCollapsed(bool on)
        {
            collapsed = on ? new HashSet<string>(Playlist.Tracks.Select(t => t.Group).Where(g => g != null)) : new HashSet<string>();
            SaveCollapsed();
            ClampScroll();
        }

        /// 앨범 줄의 접기 표시(▾·▸)를 누르는 자리
        const float DisclosureW = 11;
        /// 앨범 안 곡의 들여쓰기
        const float Indent = 7;

        int VisibleRows => Math.Max(1, (int)(ListRect.Height / RowH));
        float MaxScroll => Math.Max(0, Rows.Count - VisibleRows);

        void ClampScroll() => scrollRow = Math.Max(0, Math.Min(scrollRow, MaxScroll));

        // MARK: 메뉴 내용

        List<MenuItem> Items(string menu)
        {
            var c = Controller;
            switch (menu)
            {
                case "ADD":
                    return new List<MenuItem>
                    {
                        new MenuItem("라디오 찾기", RadioPanel.Show),
                        new MenuItem("주소 (유튜브·라디오)", URLPanel.Show),
                        new MenuItem("폴더", () => Menus.OpenFolder(false)),
                        new MenuItem("파일", () => Menus.OpenFiles(false)),
                    };
                case "REM":
                    return new List<MenuItem>
                    {
                        new MenuItem("없는 파일 정리", () =>
                        {
                            int n = c.Playlist.RemoveDead(t => !t.IsFile || File.Exists(t.Location));
                            c.ShowFlash($"{n}개 정리함");
                        }),
                        new MenuItem("전체 삭제", c.ClearPlaylist),
                        new MenuItem("나머지 삭제", c.Playlist.Crop),
                        new MenuItem("선택 삭제", c.Playlist.RemoveSelected),
                    };
                case "SEL":
                    return new List<MenuItem>
                    {
                        new MenuItem("선택 반전", c.Playlist.InvertSelection),
                        new MenuItem("선택 해제", c.Playlist.SelectNone),
                        new MenuItem("전체 선택", c.Playlist.SelectAll),
                    };
                case "MISC":
                    return new List<MenuItem>
                    {
                        new MenuItem("파일 정보", () =>
                        {
                            var sel = c.Playlist.SelectedIndices;
                            FileInfoPanel.Show(sel.Count > 0 ? c.Playlist.Tracks[sel[0]] : c.CurrentTrack);
                        }),
                        new MenuItem("선택한 유튜브 곡 받기", () =>
                        {
                            var urls = c.Playlist.SelectedIndices.Select(i => c.Playlist.Tracks[i])
                                .Where(t => t.Source == TrackSource.YouTube).Select(t => t.Location).ToList();
                            if (urls.Count > 0) DownloadWindow.ShowWith(urls);
                            else c.ShowFlash("재생목록에서 유튜브 곡을 골라 주세요", 3);
                        }),
                        new MenuItem("앨범 모두 펼치기", () => SetAllCollapsed(false)),
                        new MenuItem("앨범 모두 접기", () => SetAllCollapsed(true)),
                        new MenuItem("무작위 섞기", c.Playlist.Randomize),
                        new MenuItem("순서 뒤집기", c.Playlist.Reverse),
                        new MenuItem("경로순 정렬", c.Playlist.SortByPath),
                        new MenuItem("파일명순 정렬", c.Playlist.SortByFileName),
                        new MenuItem("제목순 정렬", c.Playlist.SortByTitle),
                    };
                case "LIST":
                    return new List<MenuItem>
                    {
                        new MenuItem("목록 불러오기", Menus.LoadPlaylist),
                        new MenuItem("목록 저장", Menus.SavePlaylist),
                        new MenuItem("새 목록", c.ClearPlaylist),
                    };
                default: return new List<MenuItem>();
            }
        }

        const float MenuW = 78;

        List<RectangleF> MenuRects(string menu)
        {
            var btn = BottomButtons.FirstOrDefault(b => b.Id == menu);
            if (btn.Id == null) return new List<RectangleF>();
            var list = Items(menu);
            float x = menu == "LIST" ? btn.Rect.Right - MenuW : btn.Rect.Left;
            float bottom = btn.Rect.Bottom;
            // 창을 최소 높이로 줄여도 위쪽 항목이 잘리지 않게 줄 높이를 줄임
            float h = Math.Min(13, bottom / list.Count);
            return Enumerable.Range(0, list.Count).Select(i => R(x, bottom - (list.Count - i) * h, MenuW, h)).ToList();
        }

        // MARK: 그리기

        protected override void DrawContent()
        {
            var t = Theme;
            Body(new RectangleF(PointF.Empty, BaseSize), t);
            if (IsShaded)
            {
                DrawShaded(t);
                return;
            }
            TitleBar(R(0, 0, W, 20), t, IsActive, "재생목록");
            TitleButton(ShadeRect, TitleButtonKind.Shade, t, IsPressed("shade"));
            TitleButton(CloseRect, TitleButtonKind.Close, t, IsPressed("close"));
            DrawList(t);
            DrawScrollbar(t);
            DrawBottom(t);
            if (openMenu != null) DrawMenu(openMenu, t);
        }

        void DrawList(Theme t)
        {
            var r = ListRect;
            Sunken(r, t, t.ListBackground.C());
            if (Playlist.CurrentID != shownCurrentID)
            {
                shownCurrentID = Playlist.CurrentID;
                if (dragRow == null && scrollDrag == null) RevealCurrent();
            }
            ClampScroll();
            PushClip(r.Inset(1, 1));
            var all = Rows;
            int first = (int)scrollRow;
            int last = Math.Min(all.Count, first + VisibleRows + 1);
            int? current = Playlist.CurrentIndex;
            float numW = TextWidth($"{Playlist.Count}.", FontSize, Weight.Regular, true) + 2;
            for (int k = first; k < last; k++)
            {
                float y = r.Top + 1 + (k - first) * RowH;
                var row = R(r.Left + 1, y, r.Width - 2, RowH);
                if (all[k].IsAlbum)
                {
                    DrawAlbumRow(all[k].Start, all[k].End, row, t, current is int ci && all[k].Start <= ci && ci < all[k].End);
                    continue;
                }
                int i = all[k].Track;
                var track = Playlist.Tracks[i];
                if (Playlist.IsSelected(i)) Fill(row, t.ListSelected.C());
                // 앨범 안의 곡은 앨범 줄보다 안쪽에서 시작함
                float ind = track.Group != null ? Indent : 0;
                var color = (i == current ? t.ListCurrent : t.ListText).C();
                string dur = track.Source == TrackSource.Radio ? "∞" : track.Duration is double d ? TimeFormat.Short(d) : "";
                float durW = TextWidth(dur, FontSize, Weight.Regular, true) + 3;
                Text($"{i + 1}.", R(row.Left + 1 + ind, y, numW, RowH), FontSize, color, Weight.Regular, Align.Right, true);
                string title = track.DisplayTitle;
                if (track.Source == TrackSource.YouTube) title = "▶ " + title;
                Text(title, R(row.Left + numW + 4 + ind, y, row.Width - numW - durW - 6 - ind, RowH), FontSize, color,
                    i == current ? Weight.SemiBold : Weight.Regular);
                Text(dur, R(row.Right - durW - 1, y, durW, RowH), FontSize, color, Weight.Regular, Align.Right, true);
            }
            if (Playlist.IsEmpty)
                Text("파일·폴더·유튜브 주소를 여기에 끌어다 놓으세요", r, 7, t.ListText.Mixed(t.ListBackground, 0.5).C(), Weight.Regular, Align.Center);
            PopClip();
        }

        /// 앨범 제목 줄: 폴더 이름, 곡 수, 전체 길이
        void DrawAlbumRow(int start, int end, RectangleF row, Theme t, bool playing)
        {
            var tracks = Enumerable.Range(start, end - start).Select(i => Playlist.Tracks[i]).ToList();
            bool selected = tracks.All(x => Playlist.Selection.Contains(x.Id));
            Fill(row, (selected ? t.ListSelected : t.ListText.Mixed(t.ListBackground, 0.82)).C());
            var color = (playing ? t.ListCurrent : t.ListText).C();
            double total = tracks.Sum(x => x.Duration ?? 0);
            string info = $"{tracks.Count}곡" + (total > 0 ? " · " + TimeFormat.Long(total) : "");
            float infoW = TextWidth(info, FontSize, Weight.Regular, true) + 3;
            bool folded = collapsed.Contains(tracks[0].Group ?? "");
            Text((folded ? "▸ " : "▾ ") + (tracks[0].GroupName ?? ""), R(row.Left + 3, row.Top, row.Width - infoW - 8, RowH), FontSize, color, Weight.Bold);
            Text(info, R(row.Right - infoW - 1, row.Top, infoW, RowH), FontSize, color, Weight.Regular, Align.Right, true);
        }

        void DrawScrollbar(Theme t)
        {
            var tr = ScrollTrack;
            Sunken(tr, t, t.Body.Mixed(t.BodyDark, 0.5).C());
            const float thumbH = 18;
            float f = MaxScroll > 0 ? scrollRow / MaxScroll : 0;
            Thumb(R(tr.Left, tr.Top + f * (tr.Height - thumbH), tr.Width, thumbH), t, scrollDrag != null);
        }

        void DrawBottom(Theme t)
        {
            foreach (var (id, r) in BottomButtons)
            {
                Button(r, t, openMenu == id);
                Text(id, r, 5.5f, t.ButtonText.C(), Weight.Bold, Align.Center);
            }
            // 오른쪽 정보: 선택 시간/전체 시간, 작은 재생 버튼, 현재 시간
            var info = R(W - 150 + 5, H - 33, 92, 13);
            Sunken(info, t, t.Display.C());
            string text = $"{TimeFormat.Long(Playlist.SelectedDuration)}/{TimeFormat.Long(Playlist.TotalDuration)}";
            Text(text, info.Inset(2, 0), 6.5f, t.DisplayText.C(), Weight.Regular, Align.Center, true);
            foreach (var (id, icon, r) in MiniTransport)
                DrawIcon(icon, r.Inset(1.3f, 1.3f), (IsPressed(id) ? t.Accent : t.ButtonText).C());
            var timeRect = R(W - 150 + 62, H - 17, 35, 10);
            Sunken(timeRect, t, t.Display.C());
            if (Controller.Engine.HasSource)
                Text(TimeFormat.Clock(Controller.CurrentTime), timeRect, 6.5f, t.DisplayText.C(), Weight.Regular, Align.Center, true);
            if (ResizeRect is RectangleF rr)
            {
                var g = rr.Inset(4, 4);
                g.Offset(3, 3);
                Grip(g, t);
            }
        }

        void DrawMenu(string m, Theme t)
        {
            var list = Items(m);
            var rects = MenuRects(m);
            if (rects.Count == 0) return;
            var frame = R(rects[0].Left, rects[0].Top, rects[0].Width, rects[rects.Count - 1].Bottom - rects[0].Top);
            // 아래로 살짝 그림자
            var shadow = frame;
            shadow.Offset(0.6f, 1);
            Fill(shadow.Inset(-0.6f, -0.6f), Color.FromArgb(70, 0, 0, 0));
            Fill(frame, t.Button.C());
            for (int i = 0; i < rects.Count; i++)
            {
                Button(rects[i], t, hoverItem == i, hoverItem == i);
                Text(list[i].Title, rects[i].Inset(4, 0), 6.5f, t.ButtonText.C(), Weight.Medium);
            }
        }

        void DrawShaded(Theme t)
        {
            var b = IsActive ? t.TitleActive : t.TitleInactive;
            Gradient(R(0, 0, W, 14), b.Mixed(t.BodyLight, 0.25).C(), b.Mixed(t.BodyDark, 0.2).C());
            string time = Controller.Engine.HasSource ? TimeFormat.Clock(Controller.CurrentTime) : "";
            Text(Controller.MarqueeText, R(6, 2, W - 70, 10), 7, t.TitleText.C(), Weight.Medium);
            Text(time, R(W - 62, 2, 36, 10), 7, t.TitleText.C(), Weight.Regular, Align.Right, true);
            TitleButton(R(W - 21, 3, 9, 9), TitleButtonKind.Shade, t, IsPressed("shade"));
            TitleButton(R(W - 11, 3, 9, 9), TitleButtonKind.Close, t, IsPressed("close"));
        }

        // MARK: 마우스

        Row? RowAt(PointF p)
        {
            var r = ListRect;
            if (!r.Contains(p)) return null;
            int k = (int)scrollRow + (int)((p.Y - r.Top - 1) / RowH);
            var all = Rows;
            return k >= 0 && k < all.Count ? all[k] : (Row?)null;
        }

        /// 화면 줄 위치(y)에 해당하는 곡 번호. 끌어서 옮길 때 씀
        int TrackIndexAtY(float y)
        {
            var all = Rows;
            int k = (int)scrollRow + (int)Math.Floor((y - ListRect.Top - 1) / RowH);
            if (all.Count == 0) return 0;
            if (k < 0) return all[0].FirstTrack - 1;
            if (k >= all.Count) return Playlist.Count;
            return all[k].FirstTrack;
        }

        List<(string Id, RectangleF Rect)> TitleButtons => IsShaded
            ? new List<(string, RectangleF)> { ("shade", R(W - 21, 3, 9, 9)), ("close", R(W - 11, 3, 9, 9)) }
            : new List<(string, RectangleF)> { ("shade", ShadeRect), ("close", CloseRect) };

        List<(string Id, RectangleF Rect)> PressableButtons => TitleButtons.Concat(MiniTransport.Select(m => (m.Id, m.Rect))).ToList();

        static bool Ctrl => (ModifierKeys & Keys.Control) != 0;
        static bool Shift => (ModifierKeys & Keys.Shift) != 0;

        protected override bool ControlDown(PointF p, MouseEventArgs e)
        {
            if (openMenu != null)
            {
                // 메뉴가 열려 있으면 항목을 실행하거나 닫음
                int i = MenuRects(openMenu).FindIndex(r => r.Contains(p));
                var items = Items(openMenu);
                openMenu = null;
                Invalidate();
                if (i >= 0)
                {
                    items[i].Action();
                    Controller.OnChanged();
                }
                return true;
            }
            var tb = TitleButtons.FirstOrDefault(b => b.Rect.Contains(p));
            if (tb.Id != null)
            {
                pressedID = tb.Id;
                pressedInside = true;
                Invalidate();
                return true;
            }
            if (IsShaded) return false;
            var bb = BottomButtons.FirstOrDefault(b => b.Rect.Contains(p));
            if (bb.Id != null)
            {
                openMenu = bb.Id;
                hoverItem = null;
                Invalidate();
                return true;
            }
            var mt = MiniTransport.FirstOrDefault(m => m.Rect.Contains(p));
            if (mt.Id != null)
            {
                pressedID = mt.Id;
                pressedInside = true;
                Invalidate();
                return true;
            }
            if (ScrollTrack.Contains(p))
            {
                scrollDrag = p.Y;
                ScrollTo(p);
                return true;
            }
            if (!ListRect.Contains(p)) return false;
            if (!(RowAt(p) is Row hit))
            {
                Playlist.SelectNone();
                Controller.OnChanged();
                return true;
            }
            if (hit.IsAlbum)
            {
                // 왼쪽 ▾·▸ 자리를 누르면 접거나 펼침
                if (p.X < ListRect.Left + 1 + DisclosureW)
                {
                    ToggleCollapse(hit.Start);
                    Controller.OnChanged();
                    return true;
                }
                // 앨범 줄: 누르면 앨범 곡을 모두 고르고(끌어서 앨범째 옮길 수 있음), 두 번 누르면 앨범을 처음부터 재생
                if (e.Clicks == 2)
                {
                    Controller.PlayIndex(Playlist.FirstOfAlbum((hit.Start, hit.End), Controller.Shuffle));
                    return true;
                }
                var ids = new HashSet<Guid>(Enumerable.Range(hit.Start, hit.End - hit.Start).Select(i => Playlist.Tracks[i].Id));
                if (Ctrl)
                {
                    if (ids.IsSubsetOf(Playlist.Selection)) Playlist.Selection.ExceptWith(ids); else Playlist.Selection.UnionWith(ids);
                }
                else
                {
                    Playlist.Selection = ids;
                    dragRow = hit.Start;
                    dragMoved = 0;
                }
                anchorID = Playlist.Tracks[hit.Start].Id;
                Controller.OnChanged();
                return true;
            }
            int ti = hit.Track;
            var id = Playlist.Tracks[ti].Id;
            if (e.Clicks == 2)
            {
                Controller.PlayIndex(ti);
                return true;
            }
            if (Shift && anchorID is Guid from && Playlist.IndexOf(from) is int a)
            {
                Playlist.Selection = new HashSet<Guid>(Enumerable.Range(Math.Min(a, ti), Math.Abs(a - ti) + 1)
                    .Where(i => i < Playlist.Count).Select(i => Playlist.Tracks[i].Id));
            }
            else if (Ctrl)
            {
                if (!Playlist.Selection.Remove(id)) Playlist.Selection.Add(id);
                anchorID = id;
            }
            else
            {
                if (Playlist.Selection.Contains(id)) clickedID = id;
                else Playlist.Selection = new HashSet<Guid> { id };
                anchorID = id;
                dragRow = ti;
                dragMoved = 0;
            }
            Controller.HintTrack(ti, 0);
            Controller.OnChanged();
            return true;
        }

        protected override void ControlDragged(PointF p, MouseEventArgs e)
        {
            if (scrollDrag != null)
            {
                ScrollTo(p);
                return;
            }
            if (dragRow is int start)
            {
                // 선택한 곡들을 끌어서 순서 바꾸기
                int target = TrackIndexAtY(p.Y);
                int want = target - start - dragMoved;
                if (want != 0)
                {
                    clickedID = null;
                    dragMoved += Playlist.MoveSelected(want);
                    Controller.OnChanged();
                }
                if (p.Y < ListRect.Top) scrollRow -= 0.5f;
                else if (p.Y > ListRect.Bottom) scrollRow += 0.5f;
                return;
            }
            if (pressedID != null)
            {
                var b = PressableButtons.FirstOrDefault(x => x.Id == pressedID);
                pressedInside = b.Id != null && b.Rect.Contains(p);
                Invalidate();
            }
        }

        protected override void ControlUp(PointF p, MouseEventArgs e)
        {
            string id = pressedID;
            bool inside = pressedInside;
            pressedID = null;
            dragRow = null;
            scrollDrag = null;
            if (clickedID is Guid only && Playlist.IndexOf(only) != null)
            {
                Playlist.Selection = new HashSet<Guid> { only };
                Controller.OnChanged();
            }
            clickedID = null;
            Invalidate();
            if (id == null || !inside) return;
            var b = PressableButtons.FirstOrDefault(x => x.Id == id);
            if (b.Id == null || !b.Rect.Contains(p)) return;
            switch (id)
            {
                case "shade": WindowManager.Shared.ToggleShade(WindowKind.Playlist); break;
                case "close": WindowManager.Shared.SetVisible(WindowKind.Playlist, false); break;
                case "prev":
                case "next": Controller.TransportButton(id); break;
                case "play": Controller.Play(); break;
                case "pause": Controller.Pause(); break;
                case "stop": Controller.Stop(); break;
                case "eject": Menus.OpenFiles(true); break;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var p = BasePoint(e.Location);
            if (openMenu == null)
            {
                if (!IsShaded && RowAt(p) is Row row && !row.IsAlbum) Controller.HintTrack(row.Track, 0.3);
                else Controller.HintTrack(null, 0);
                return;
            }
            int i = MenuRects(openMenu).FindIndex(r => r.Contains(p));
            int? next = i >= 0 ? i : (int?)null;
            if (next != hoverItem)
            {
                hoverItem = next;
                Invalidate();
            }
        }

        protected override void OnDeactivate(EventArgs e)
        {
            // 다른 곳을 누르면 열린 메뉴를 닫음
            openMenu = null;
            base.OnDeactivate(e);
        }

        void ScrollTo(PointF p)
        {
            var tr = ScrollTrack;
            float f = (p.Y - tr.Top - 9) / Math.Max(1, tr.Height - 18);
            scrollRow = (float)Math.Round(Math.Max(0, Math.Min(1, f)) * MaxScroll);
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (!ListRect.Contains(BasePoint(e.Location)))
            {
                base.OnMouseWheel(e);
                return;
            }
            scrollRow -= e.Delta / 120f * 3;
            ClampScroll();
            Invalidate();
        }

        protected override void Dropped(List<string> items, PointF p)
        {
            int? idx = RowAt(p)?.FirstTrack ?? (ListRect.Contains(p) ? Playlist.Count : (int?)null);
            if (idx is int at && items.All(u => !YouTube.IsYouTubeURL(u))) Controller.Add(items, false, at);
            else Controller.Add(items, false);
        }

        // MARK: 키보드

        public override bool HandleKey(KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Delete:
                case Keys.Back:
                    Playlist.RemoveSelected();
                    break;
                case Keys.Enter:
                    var sel = Playlist.SelectedIndices;
                    if (sel.Count > 0) Controller.PlayIndex(sel[0]);
                    break;
                case Keys.Down:
                case Keys.Up:
                    int dir = e.KeyCode == Keys.Down ? 1 : -1;
                    if (e.Alt) Playlist.MoveSelected(dir);
                    else
                    {
                        // 보이는 곡 사이에서만 움직임(접은 앨범의 곡은 건너뜀)
                        var visible = Rows.Where(r => !r.IsAlbum).Select(r => r.Track).ToList();
                        if (visible.Count == 0) return true;
                        var selected = Playlist.SelectedIndices;
                        int cur = selected.Count > 0 ? selected[selected.Count - 1] : Playlist.CurrentIndex ?? -1;
                        int pos = visible.IndexOf(cur);
                        if (pos < 0) pos = dir > 0 ? -1 : visible.Count;
                        int n = visible[Math.Max(0, Math.Min(visible.Count - 1, pos + dir))];
                        Playlist.Selection = new HashSet<Guid> { Playlist.Tracks[n].Id };
                        anchorID = Playlist.Tracks[n].Id;
                        Controller.HintTrack(n, 0.3);
                        int k = DisplayRow(n);
                        if (k < scrollRow) scrollRow = k;
                        if (k >= scrollRow + VisibleRows) scrollRow = k - VisibleRows + 1;
                    }
                    break;
                case Keys.A when e.Control:
                    Playlist.SelectAll();
                    break;
                default:
                    return false;
            }
            Controller.OnChanged();
            return true;
        }

        /// 현재 곡이 보이게 스크롤
        void RevealCurrent()
        {
            if (!(Playlist.CurrentIndex is int c)) return;
            int i = DisplayRow(c);
            if (i < scrollRow || i >= scrollRow + VisibleRows)
            {
                scrollRow = i - VisibleRows / 2;
                ClampScroll();
            }
        }
    }
}
