using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using SoriAmp.Core;
using SoriAmp.Download;

namespace SoriAmp.UI.Tube
{
    /// 받기 목록 표. 두 줄 제목·상태 점·진행 막대를 직접 그림
    /// 칸: 체크 · 제목(두 줄) · 길이 · 형식 · 챕터 · 상태(받는 중이면 진행 막대)
    sealed class ItemTable : TControl
    {
        List<DownloadItem> items = new List<DownloadItem>();
        readonly HashSet<DownloadItem> sel = new HashSet<DownloadItem>();
        readonly ToolTip tip = new ToolTip { InitialDelay = 600, ReshowDelay = 200 };
        int anchor = -1, cursor = -1, hotRow = -1, offset;
        bool dragging;
        int dragY, dragOffset;

        public event Action SelectionChanged;
        public event Action<DownloadItem> CheckToggled;
        public event Action<Point> RowMenu;
        public event Action DeletePressed;
        public event Action PastePressed;

        public ItemTable()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            BackColor = TK.P.Surface;
        }

        int RowH => TK.Px(54);
        int HeadH => TK.Px(36);
        int BarW => TK.Px(10);
        int Max => Math.Max(0, items.Count * RowH - (Height - HeadH));

        /// 칸 너비: 체크 36 · 제목(나머지) · 길이 70 · 형식 58 · 챕터 104 · 상태 220
        /// 좁으면 제목 칸을 220만큼 남기고 상태 칸을 먼저 줄임. 그래도 모자라면 챕터 칸을 뺌(고르면 오른쪽에 나옴)
        int[] Widths()
        {
            var w = new[] { 36, 0, 70, 58, 104, 220 }.Select(v => TK.Px(v)).ToArray();
            int rest = Width - BarW - w[0] - w[2] - w[3] - TK.Px(220), least = TK.Px(130);
            if (rest < w[4] + least) w[4] = 0;
            w[5] = Math.Max(least, Math.Min(w[5], rest - w[4]));
            w[1] = Math.Max(TK.Px(120), Width - BarW - w.Sum());
            return w;
        }

        Rectangle Col(int c, int y, int h)
        {
            var w = Widths();
            return new Rectangle(w.Take(c).Sum(), y, w[c], h);
        }

        public IReadOnlyList<DownloadItem> Items => items;

        public List<DownloadItem> Selected => items.Where(sel.Contains).ToList();

        /// 목록을 바꿈. 남아 있는 항목의 선택은 그대로 둠
        public void SetItems(List<DownloadItem> list)
        {
            items = list.ToList();
            bool changed = sel.RemoveWhere(i => !items.Contains(i)) > 0;
            cursor = Math.Min(cursor, items.Count - 1);
            anchor = Math.Min(anchor, items.Count - 1);
            offset = Math.Min(offset, Max);
            Invalidate();
            if (changed) SelectionChanged?.Invoke();
        }

        public void SelectOnly(DownloadItem it)
        {
            sel.Clear();
            if (it != null) sel.Add(it);
            cursor = anchor = items.IndexOf(it);
            EnsureVisible(cursor);
            Invalidate();
            SelectionChanged?.Invoke();
        }

        void EnsureVisible(int row)
        {
            if (row < 0) return;
            int top = row * RowH, view = Height - HeadH;
            if (top < offset) offset = top;
            else if (top + RowH > offset + view) offset = top + RowH - view;
            offset = Math.Max(0, Math.Min(offset, Max));
        }

        int RowAt(Point p)
        {
            if (p.Y < HeadH) return -1;
            int r = (p.Y - HeadH + offset) / RowH;
            return r >= 0 && r < items.Count ? r : -1;
        }

        Rectangle Thumb
        {
            get
            {
                int max = Max, view = Height - HeadH;
                if (max <= 0) return Rectangle.Empty;
                int th = Math.Max(TK.Px(30), view * view / (view + max));
                int ty = HeadH + (int)((view - th) * (offset / (double)max));
                return new Rectangle(Width - BarW + TK.Px(2), ty + TK.Px(2), BarW - TK.Px(4), th - TK.Px(4));
            }
        }

        // MARK: 그리기

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var b = new SolidBrush(P.Surface)) g.FillRectangle(b, ClientRectangle);
            if (items.Count == 0)
            {
                PaintEmpty(g);
                return;
            }
            var head = TK.F(12, true);
            string[] names = { "", "제목", "길이", "형식", "챕터", "상태" };
            for (int c = 1; c < names.Length; c++)
            {
                var r = Col(c, 0, HeadH);
                if (r.Width == 0) continue;
                r.X += TK.Px(c == 1 ? 8 : 6);
                TK.Text(g, names[c], head, r, P.Sub, TK.Line);
            }
            using (var pen = new Pen(P.Border)) g.DrawLine(pen, 0, HeadH - 1, Width - BarW, HeadH - 1);

            g.SetClip(new Rectangle(0, HeadH, Width, Height - HeadH));
            int first = offset / RowH;
            for (int i = first; i < items.Count; i++)
            {
                int y = HeadH + i * RowH - offset;
                if (y > Height) break;
                PaintRow(g, items[i], y, i);
            }
            g.ResetClip();
            var t = Thumb;
            if (!t.IsEmpty) TK.Box(g, t, 4, P.Border);
        }

        void PaintEmpty(Graphics g)
        {
            int cy = Height / 2;
            var big = TK.F(44);
            int bh = TK.LineHeight(big), h2 = TK.LineHeight(TK.F(15, true));
            string sub = "위 칸에 주소를 붙여 넣거나, 브라우저 주소를 이 창으로 끌어다 놓으세요.\n재생목록 주소를 넣으면 안의 영상이 모두 들어옵니다.";
            int sh = TK.Measure(sub, TK.Body, Width - TK.Px(40)).Height;
            int top = cy - (bh + h2 + sh + TK.Px(8)) / 2;
            TK.Text(g, "⇣", big, new Rectangle(0, top, Width, bh), P.Faint, TextFormatFlags.HorizontalCenter | TK.Line);
            TK.Text(g, "받을 영상이 아직 없습니다", TK.F(15, true), new Rectangle(0, top + bh, Width, h2), P.Text, TextFormatFlags.HorizontalCenter | TK.Line);
            TK.Text(g, sub, TK.Body, new Rectangle(TK.Px(20), top + bh + h2 + TK.Px(8), Width - TK.Px(40), sh), P.Sub,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
        }

        static int ChapterCount(DownloadItem it) =>
            string.IsNullOrWhiteSpace(it.ChapterText) ? 0 : it.ChapterText.Split('\n').Count(l => l.Trim().Length > 0);

        void PaintRow(Graphics g, DownloadItem it, int y, int index)
        {
            var row = new Rectangle(0, y, Width - BarW, RowH);
            if (sel.Contains(it)) using (var b = new SolidBrush(P.Sel)) g.FillRectangle(b, row);
            using (var pen = new Pen(P.Border)) g.DrawLine(pen, 0, row.Bottom - 1, row.Right, row.Bottom - 1);

            // 체크
            int s = TK.Px(18);
            var cc = Col(0, y, RowH);
            bool blocked = it.State == ItemState.Blocked;
            TK.Check(g, new Rectangle(cc.X + (cc.Width - s) / 2 + TK.Px(4), y + (RowH - s) / 2, s, s), it.Checked && !blocked, !blocked, index == hotRow);

            // 제목 두 줄
            var tc = Col(1, y, RowH);
            var tr = new Rectangle(tc.X + TK.Px(8), y + TK.Px(7), tc.Width - TK.Px(16), RowH - TK.Px(14));
            var bold = TK.F(13, true);
            int lh = TK.LineHeight(bold);
            string title = it.CustomTitle.Trim().Length > 0 ? it.CustomTitle.Trim() : it.Title;
            TK.Text(g, title, bold, new Rectangle(tr.X, tr.Y, tr.Width, lh), blocked ? P.Faint : P.Text, TK.Line);
            var small = TK.F(11);
            int sh = TK.LineHeight(small);
            var (note, tone) = Note(it);
            string uploader = DownloadText.ChannelName(it.Info?.Uploader) ?? "";
            int x = tr.X;
            var sr = new Rectangle(x, tr.Bottom - sh, tr.Width, sh);
            if (uploader.Length > 0)
            {
                int w = note.Length > 0 ? Math.Min(TK.Measure(uploader, small).Width, tr.Width / 2) : tr.Width;
                TK.Text(g, uploader, small, new Rectangle(x, sr.Y, w, sh), P.Sub, TK.Line);
                x += w + TK.Px(8);
            }
            if (note.Length > 0)
                TK.Text(g, (uploader.Length > 0 ? "· " : "") + note, small, new Rectangle(x, sr.Y, tr.Right - x, sh), P.Tone(tone), TK.Line);

            // 길이 · 형식 · 챕터
            var body = TK.Body;
            void cell(int c, string text)
            {
                var r = Col(c, y, RowH);
                if (r.Width == 0) return;
                r.X += TK.Px(6);
                r.Width -= TK.Px(8);
                TK.Text(g, text, body, r, P.Text, TK.Line);
            }
            double dur = it.Info?.Duration ?? 0;
            cell(2, dur > 0 ? DownloadText.FormatTime(dur) : "-");
            cell(3, it.State == ItemState.Loading ? "" : it.Fmt);
            int n = ChapterCount(it);
            string mode = new[] { "안 씀", "표시", "분할" }[Math.Max(0, Math.Min(2, it.ChapterMode))];
            cell(4, it.State == ItemState.Loading || blocked ? "" : n > 0 ? $"{n}개 · {mode}" : "없음");

            // 상태
            var st = Col(5, y, RowH);
            var r5 = new Rectangle(st.X + TK.Px(8), y, st.Width - TK.Px(20), RowH);
            string label = it.Label.Length > 0 ? it.Label
                : it.State == ItemState.Ready ? "대기" : it.State == ItemState.Loading ? "정보 가져오는 중…" : Downloads.StateName(it.State);
            if (it.State == ItemState.Running)
            {
                int cy = y + RowH / 2;
                int bh = TK.LineHeight(body);
                TK.Text(g, label, body, new Rectangle(r5.X, cy - TK.Px(4) - bh + TK.Px(4), r5.Width - TK.Px(44), bh), P.Sub, TK.Line);
                TK.Text(g, $"{it.Pct:0}%", body, new Rectangle(r5.Right - TK.Px(44), cy - TK.Px(4) - bh + TK.Px(4), TK.Px(44), bh), P.Text, TK.Line | TextFormatFlags.Right);
                var bar = new Rectangle(r5.X, cy + TK.Px(6), r5.Width, TK.Px(6));
                TK.Box(g, bar, 3, P.Track);
                if (it.Pct > 0) TK.Box(g, new Rectangle(bar.X, bar.Y, Math.Max(bar.Height, (int)(bar.Width * Math.Min(it.Pct, 100) / 100)), bar.Height), 3, P.Accent);
            }
            else
            {
                string color, dot;
                switch (it.State)
                {
                    case ItemState.Done: color = "ok"; dot = "●"; break;
                    case ItemState.Failed: case ItemState.Blocked: color = "err"; dot = "●"; break;
                    case ItemState.Stopped: color = "warn"; dot = "●"; break;
                    case ItemState.Queued: color = "info"; dot = "○"; break;
                    case ItemState.Loading: color = "sub"; dot = "◌"; break;
                    default: color = "sub"; dot = "○"; break;
                }
                TK.Text(g, dot + " " + label, body, r5, P.Tone(color), TK.Line);
            }
        }

        /// 제목 아래 줄에 덧붙이는 알림과 그 색
        static (string, string) Note(DownloadItem it)
        {
            if ((it.State == ItemState.Blocked || it.State == ItemState.Failed) && it.Error.Length > 0) return (it.Error, "err");
            var notes = new List<string>();
            string tone = "sub";
            if (it.CustomTitle.Trim().Length > 0) notes.Add("저장 이름: " + it.CustomTitle.Trim());
            if ((it.Info?.Duration ?? 0) > 3 * 3600 && ChapterCount(it) == 0)
            {
                notes.Add($"{(int)((it.Info?.Duration ?? 0) / 3600)}시간 넘는 영상 · 챕터 없음");
                tone = "warn";
            }
            return (string.Join(" · ", notes), tone);
        }

        // MARK: 마우스·키보드

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            var t = Thumb;
            if (!t.IsEmpty && e.X >= Width - BarW && e.Y >= HeadH)
            {
                if (t.Contains(e.Location))
                {
                    dragging = true;
                    dragY = e.Y;
                    dragOffset = offset;
                }
                else ScrollTo(offset + (e.Y < t.Y ? -(Height - HeadH) : Height - HeadH));
                return;
            }
            int row = RowAt(e.Location);
            if (e.Button == MouseButtons.Right)
            {
                if (row >= 0 && !sel.Contains(items[row])) SelectOnly(items[row]);
                if (row >= 0) RowMenu?.Invoke(e.Location);
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            if (row < 0)
            {
                if (e.Y >= HeadH && sel.Count > 0)
                {
                    sel.Clear();
                    Invalidate();
                    SelectionChanged?.Invoke();
                }
                return;
            }
            var it = items[row];
            if (Col(0, 0, 1).Contains(e.X, 0) && it.State != ItemState.Blocked)
            {
                it.Checked = !it.Checked;
                Invalidate();
                CheckToggled?.Invoke(it);
                return;
            }
            if ((ModifierKeys & Keys.Shift) != 0 && anchor >= 0) SelectRange(anchor, row, (ModifierKeys & Keys.Control) != 0);
            else if ((ModifierKeys & Keys.Control) != 0)
            {
                if (!sel.Remove(it)) sel.Add(it);
                anchor = row;
            }
            else
            {
                sel.Clear();
                sel.Add(it);
                anchor = row;
            }
            cursor = row;
            Invalidate();
            SelectionChanged?.Invoke();
        }

        void SelectRange(int a, int b, bool keep)
        {
            if (!keep) sel.Clear();
            for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++) sel.Add(items[i]);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging)
            {
                var t = Thumb;
                int track = Height - HeadH - t.Height - TK.Px(4);
                if (track > 0) ScrollTo(dragOffset + (int)((e.Y - dragY) * (Max / (double)track)));
                return;
            }
            int row = RowAt(e.Location);
            if (row != hotRow)
            {
                hotRow = row;
                Invalidate();
                if (row >= 0)
                {
                    var it = items[row];
                    tip.SetToolTip(this, it.Title + "\n" + it.Url + (it.Hint.Length > 0 ? "\n\n" + it.Hint : ""));
                }
                else tip.SetToolTip(this, null);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            dragging = false;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hotRow = -1;
            base.OnMouseLeave(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ScrollTo(offset - e.Delta * RowH / 120);
        }

        void ScrollTo(int y)
        {
            offset = Math.Max(0, Math.Min(y, Max));
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            offset = Math.Min(offset, Max);
        }

        protected override bool IsInputKey(Keys k)
        {
            var key = k & Keys.KeyCode;
            return key == Keys.Up || key == Keys.Down || key == Keys.Home || key == Keys.End || key == Keys.PageUp || key == Keys.PageDown || base.IsInputKey(k);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Delete || e.KeyCode == Keys.Back) { DeletePressed?.Invoke(); return; }
            if (e.Control && e.KeyCode == Keys.V) { PastePressed?.Invoke(); return; }
            if (items.Count == 0) return;
            if (e.Control && e.KeyCode == Keys.A)
            {
                foreach (var it in items) sel.Add(it);
                Invalidate();
                SelectionChanged?.Invoke();
                return;
            }
            if (e.KeyCode == Keys.Space)
            {
                var targets = Selected.Where(i => i.State != ItemState.Blocked).ToList();
                bool all = targets.All(i => i.Checked);
                foreach (var it in targets)
                {
                    it.Checked = !all;
                    CheckToggled?.Invoke(it);
                }
                Invalidate();
                return;
            }
            int page = Math.Max(1, (Height - HeadH) / RowH);
            int next = cursor;
            switch (e.KeyCode)
            {
                case Keys.Up: next = cursor - 1; break;
                case Keys.Down: next = cursor + 1; break;
                case Keys.Home: next = 0; break;
                case Keys.End: next = items.Count - 1; break;
                case Keys.PageUp: next = cursor - page; break;
                case Keys.PageDown: next = cursor + page; break;
                default: return;
            }
            next = Math.Max(0, Math.Min(items.Count - 1, next));
            if (e.Shift && anchor >= 0) SelectRange(anchor, next, false);
            else
            {
                sel.Clear();
                sel.Add(items[next]);
                anchor = next;
            }
            cursor = next;
            EnsureVisible(next);
            Invalidate();
            SelectionChanged?.Invoke();
            e.Handled = true;
        }
    }
}
