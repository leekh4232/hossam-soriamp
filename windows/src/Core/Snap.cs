using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace SoriAmp.Core
{
    // 창 붙이기 계산. 좌표계는 상관없고 사각형끼리의 관계만 봄
    // Swift의 minY/maxY는 RectangleF의 Top/Bottom에 해당함
    public static class Snap
    {
        // moving을 targets의 가장자리나 bounds(화면) 안쪽 가장자리에 맞추려면 얼마나 옮겨야 하는지
        public static SizeF Offset(RectangleF moving, IEnumerable<RectangleF> targets, IEnumerable<RectangleF> bounds, float threshold)
        {
            float? bestX = null;
            float? bestY = null;
            void Consider(float d, ref float? best)
            {
                if (!(Math.Abs(d) <= threshold)) return;
                if (best == null || Math.Abs(d) < Math.Abs(best.Value)) best = d;
            }
            foreach (var t in targets)
            {
                bool vertical = moving.Top <= t.Bottom + threshold && moving.Bottom >= t.Top - threshold;
                bool horizontal = moving.Left <= t.Right + threshold && moving.Right >= t.Left - threshold;
                if (vertical)
                {
                    Consider(t.Right - moving.Left, ref bestX);
                    Consider(t.Left - moving.Right, ref bestX);
                    Consider(t.Left - moving.Left, ref bestX);
                    Consider(t.Right - moving.Right, ref bestX);
                }
                if (horizontal)
                {
                    Consider(t.Bottom - moving.Top, ref bestY);
                    Consider(t.Top - moving.Bottom, ref bestY);
                    Consider(t.Top - moving.Top, ref bestY);
                    Consider(t.Bottom - moving.Bottom, ref bestY);
                }
            }
            foreach (var b in bounds)
            {
                Consider(b.Left - moving.Left, ref bestX);
                Consider(b.Right - moving.Right, ref bestX);
                Consider(b.Top - moving.Top, ref bestY);
                Consider(b.Bottom - moving.Bottom, ref bestY);
            }
            return new SizeF(bestX ?? 0, bestY ?? 0);
        }

        // 두 사각형이 가장자리를 맞대고 있는지
        public static bool Touching(RectangleF a, RectangleF b, float tolerance = 1)
        {
            bool overlapX = a.Left < b.Right - tolerance && a.Right > b.Left + tolerance;
            bool overlapY = a.Top < b.Bottom - tolerance && a.Bottom > b.Top + tolerance;
            bool sideBySide = (Math.Abs(a.Right - b.Left) <= tolerance || Math.Abs(b.Right - a.Left) <= tolerance) && overlapY;
            bool stacked = (Math.Abs(a.Bottom - b.Top) <= tolerance || Math.Abs(b.Bottom - a.Top) <= tolerance) && overlapX;
            return sideBySide || stacked;
        }

        // start와 직접 또는 다른 창을 거쳐 붙어 있는 창들의 번호
        public static HashSet<int> Connected(int start, IList<RectangleF> rects, ICollection<int> hidden, float tolerance = 1) =>
            Attached(start, rects, hidden, (a, b) => Touching(a, b, tolerance));

        // start에서 joins 관계로 이어지는 창들의 번호
        // 숨긴 창(hidden)도 따라오지만, 숨긴 창을 거쳐서 보이는 창을 잇지는 않음
        public static HashSet<int> Attached(int start, IList<RectangleF> rects, ICollection<int> hidden, Func<RectangleF, RectangleF, bool> joins)
        {
            var found = new HashSet<int> { start };
            foreach (bool pickHidden in new[] { false, true })
            {
                var queue = new Stack<int>(found);
                while (queue.Count > 0)
                {
                    int i = queue.Pop();
                    for (int j = 0; j < rects.Count; j++)
                    {
                        if (hidden.Contains(j) != pickHidden || found.Contains(j) || !joins(rects[i], rects[j])) continue;
                        found.Add(j);
                        queue.Push(j);
                    }
                }
            }
            return found;
        }

        // 배율을 바꾼 뒤의 창 자리. anchor의 왼쪽 위는 그대로 두고 서로의 거리를 ratio만큼 늘림
        // 맞닿아 있던 창은 다시 정확히 맞댐. 반올림으로 1px씩 벌어진 것이 쌓이면 떨어진 창이 되어 함께 움직이지 않음
        public static List<Rectangle> Scaled(IList<Rectangle> rects, IList<Size> sizes, int anchor, float ratio)
        {
            // 끌어 놓을 때 10 안쪽은 달라붙으므로 이만큼 벌어진 것은 일부러 띄운 것이 아님
            const int tolerance = 5;
            bool Near(int a, int b) => Math.Abs(a - b) <= tolerance;
            Rectangle Place(int j, int beside, Rectangle at)
            {
                Rectangle a = rects[beside], b = rects[j];
                var size = sizes[j];
                int x = Near(b.Left, a.Left) ? at.Left
                    : Near(b.Left, a.Right) ? at.Right
                    : Near(b.Right, a.Left) ? at.Left - size.Width
                    : Near(b.Right, a.Right) ? at.Right - size.Width
                    : (int)Math.Round(at.Left + (b.Left - a.Left) * ratio);
                int y = Near(b.Top, a.Bottom) ? at.Bottom
                    : Near(b.Top, a.Top) ? at.Top
                    : Near(b.Bottom, a.Top) ? at.Top - size.Height
                    : Near(b.Bottom, a.Bottom) ? at.Bottom - size.Height
                    : (int)Math.Round(at.Top + (b.Top - a.Top) * ratio);
                return new Rectangle(new Point(x, y), size);
            }
            var placed = new Dictionary<int, Rectangle> { [anchor] = new Rectangle(rects[anchor].Location, sizes[anchor]) };
            var queue = new Stack<int>(placed.Keys);
            while (placed.Count < rects.Count)
            {
                bool joined = queue.Count > 0;
                int i = joined ? queue.Pop() : anchor;
                var next = Enumerable.Range(0, rects.Count).Where(j => !placed.ContainsKey(j) && (!joined || Touching(rects[i], rects[j], tolerance)));
                // 이어진 창이 더 없으면 떨어져 있는 창 하나를 anchor에서 잰 자리에 놓고 거기서부터 다시 이음
                foreach (int j in (joined ? next : next.Take(1)).ToList())
                {
                    placed[j] = Place(j, i, placed[i]);
                    queue.Push(j);
                }
            }
            return Enumerable.Range(0, rects.Count).Select(j => placed[j]).ToList();
        }

        // 제목줄(위쪽 grip 높이)을 마우스로 잡을 수 있을 만큼 화면에 걸쳐 있는지
        public static bool Reachable(RectangleF frame, float grip, IEnumerable<RectangleF> screens)
        {
            var bar = new RectangleF(frame.X, frame.Y, frame.Width, grip);
            return screens.Any(s =>
            {
                var seen = RectangleF.Intersect(s, bar);
                return seen.Width >= Math.Min(40, frame.Width) && seen.Height >= grip / 2;
            });
        }

        // 사각형을 가장 가까운 화면 안으로 옮기는 거리. 화면보다 크면 왼쪽 위를 맞춤
        public static SizeF PullIn(RectangleF frame, IEnumerable<RectangleF> screens) => screens
            .Select(s => new SizeF(
                Math.Max(s.Left, Math.Min(frame.Left, s.Right - frame.Width)) - frame.Left,
                Math.Max(s.Top, Math.Min(frame.Top, s.Bottom - frame.Height)) - frame.Top))
            .OrderBy(d => d.Width * d.Width + d.Height * d.Height).FirstOrDefault();

        // 이미 놓인 창들(others)의 아래·위·오른쪽·왼쪽 가운데, 화면 안이면서 아무 창과도 겹치지 않는 첫 자리. 없으면 null
        public static RectangleF? FreeSpot(SizeF size, IList<RectangleF> others, IList<RectangleF> screens)
        {
            foreach (var r in others)
            {
                var origins = new[]
                {
                    new PointF(r.Left, r.Bottom), new PointF(r.Left, r.Top - size.Height),
                    new PointF(r.Right, r.Top), new PointF(r.Left - size.Width, r.Top),
                };
                foreach (var o in origins)
                {
                    var spot = new RectangleF(o, size);
                    if (screens.Any(s => s.Contains(spot)) && !others.Any(x => x.IntersectsWith(spot))) return spot;
                }
            }
            return null;
        }
    }
}
