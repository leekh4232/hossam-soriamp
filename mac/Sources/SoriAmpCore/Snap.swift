import CoreGraphics

/// 창 붙이기 계산. 좌표계는 상관없고 사각형끼리의 관계만 봄
public enum Snap {
    /// moving을 targets의 가장자리나 bounds(화면) 안쪽 가장자리에 맞추려면 얼마나 옮겨야 하는지
    public static func offset(for moving: CGRect, targets: [CGRect], bounds: [CGRect], threshold: CGFloat) -> CGSize {
        var bestX: CGFloat?
        var bestY: CGFloat?
        func consider(_ d: CGFloat, _ best: inout CGFloat?) {
            guard abs(d) <= threshold else { return }
            if best == nil || abs(d) < abs(best!) { best = d }
        }
        for t in targets {
            let vertical = moving.minY <= t.maxY + threshold && moving.maxY >= t.minY - threshold
            let horizontal = moving.minX <= t.maxX + threshold && moving.maxX >= t.minX - threshold
            if vertical {
                consider(t.maxX - moving.minX, &bestX)
                consider(t.minX - moving.maxX, &bestX)
                consider(t.minX - moving.minX, &bestX)
                consider(t.maxX - moving.maxX, &bestX)
            }
            if horizontal {
                consider(t.maxY - moving.minY, &bestY)
                consider(t.minY - moving.maxY, &bestY)
                consider(t.minY - moving.minY, &bestY)
                consider(t.maxY - moving.maxY, &bestY)
            }
        }
        for b in bounds {
            consider(b.minX - moving.minX, &bestX)
            consider(b.maxX - moving.maxX, &bestX)
            consider(b.minY - moving.minY, &bestY)
            consider(b.maxY - moving.maxY, &bestY)
        }
        return CGSize(width: bestX ?? 0, height: bestY ?? 0)
    }

    /// 두 사각형이 가장자리를 맞대고 있는지
    public static func touching(_ a: CGRect, _ b: CGRect, tolerance: CGFloat = 1) -> Bool {
        let overlapX = a.minX < b.maxX - tolerance && a.maxX > b.minX + tolerance
        let overlapY = a.minY < b.maxY - tolerance && a.maxY > b.minY + tolerance
        let sideBySide = (abs(a.maxX - b.minX) <= tolerance || abs(b.maxX - a.minX) <= tolerance) && overlapY
        let stacked = (abs(a.maxY - b.minY) <= tolerance || abs(b.maxY - a.minY) <= tolerance) && overlapX
        return sideBySide || stacked
    }

    /// start와 직접 또는 다른 창을 거쳐 붙어 있는 창들의 번호
    public static func connected(from start: Int, rects: [CGRect], hidden: Set<Int> = [], tolerance: CGFloat = 1) -> Set<Int> {
        attached(from: start, rects: rects, hidden: hidden) { touching($0, $1, tolerance: tolerance) }
    }

    /// start에서 joins 관계로 이어지는 창들의 번호
    /// 숨긴 창(hidden)도 따라오지만, 숨긴 창을 거쳐서 보이는 창을 잇지는 않음
    public static func attached(from start: Int, rects: [CGRect], hidden: Set<Int>,
                                by joins: (CGRect, CGRect) -> Bool) -> Set<Int> {
        var found: Set<Int> = [start]
        for pickHidden in [false, true] {
            var queue = Array(found)
            while let i = queue.popLast() {
                for j in rects.indices where hidden.contains(j) == pickHidden && !found.contains(j) && joins(rects[i], rects[j]) {
                    found.insert(j)
                    queue.append(j)
                }
            }
        }
        return found
    }

    /// 배율을 바꾼 뒤의 창 자리. anchor의 왼쪽 위는 그대로 두고 서로의 거리를 ratio만큼 늘림
    /// 맞닿아 있던 창은 다시 정확히 맞댐. 반올림으로 1px씩 벌어진 것이 쌓이면 떨어진 창이 되어 함께 움직이지 않음
    /// macOS 좌표(y가 위로 갈수록 커짐) 기준임
    public static func scaled(_ rects: [CGRect], to sizes: [CGSize], anchor: Int, ratio: CGFloat) -> [CGRect] {
        // 끌어 놓을 때 10 안쪽은 달라붙으므로 이만큼 벌어진 것은 일부러 띄운 것이 아님
        let tolerance: CGFloat = 5
        func near(_ a: CGFloat, _ b: CGFloat) -> Bool { abs(a - b) <= tolerance }
        func place(_ j: Int, beside i: Int, _ base: CGRect) -> CGRect {
            let a = rects[i], b = rects[j], size = sizes[j]
            let x = near(b.minX, a.minX) ? base.minX
                : near(b.minX, a.maxX) ? base.maxX
                : near(b.maxX, a.minX) ? base.minX - size.width
                : near(b.maxX, a.maxX) ? base.maxX - size.width
                : (base.minX + (b.minX - a.minX) * ratio).rounded()
            let top = near(b.maxY, a.minY) ? base.minY
                : near(b.maxY, a.maxY) ? base.maxY
                : near(b.minY, a.maxY) ? base.maxY + size.height
                : near(b.minY, a.minY) ? base.minY + size.height
                : (base.maxY + (b.maxY - a.maxY) * ratio).rounded()
            return CGRect(x: x, y: top - size.height, width: size.width, height: size.height)
        }
        var placed = [anchor: place(anchor, beside: anchor, rects[anchor])]
        var queue = [anchor]
        while placed.count < rects.count {
            let i = queue.popLast()
            let next = rects.indices.filter { placed[$0] == nil && (i == nil || touching(rects[i!], rects[$0], tolerance: tolerance)) }
            // 이어진 창이 더 없으면 떨어져 있는 창 하나를 anchor에서 잰 자리에 놓고 거기서부터 다시 이음
            for j in i == nil ? Array(next.prefix(1)) : next {
                placed[j] = place(j, beside: i ?? anchor, placed[i ?? anchor]!)
                queue.append(j)
            }
        }
        return rects.indices.map { placed[$0]! }
    }

    /// 창의 제목줄(위쪽 grip 높이)을 마우스로 잡을 수 있을 만큼 화면 안에 있는지
    public static func reachable(_ frame: CGRect, grip: CGFloat, screens: [CGRect]) -> Bool {
        let bar = CGRect(x: frame.minX, y: frame.maxY - grip, width: frame.width, height: grip)
        return screens.contains {
            let seen = $0.intersection(bar)
            return seen.width >= min(40, frame.width) && seen.height >= grip / 2
        }
    }

    /// 사각형을 가장 가까운 화면 안으로 옮기는 거리. 화면보다 크면 왼쪽 위를 맞춤
    public static func pullIn(_ frame: CGRect, screens: [CGRect]) -> CGSize {
        let moves = screens.map { s in
            CGSize(width: max(s.minX, min(frame.minX, s.maxX - frame.width)) - frame.minX,
                   height: min(s.maxY, max(frame.maxY, s.minY + frame.height)) - frame.maxY)
        }
        return moves.min { hypot($0.width, $0.height) < hypot($1.width, $1.height) } ?? .zero
    }

    /// 이미 놓인 창들(others)의 아래·위·오른쪽·왼쪽 가운데, 화면 안이면서 아무 창과도 겹치지 않는 첫 자리. 없으면 nil
    /// macOS 좌표(y가 위로 갈수록 커짐) 기준임
    public static func freeSpot(for size: CGSize, beside others: [CGRect], screens: [CGRect]) -> CGRect? {
        for r in others {
            let origins = [CGPoint(x: r.minX, y: r.minY - size.height), CGPoint(x: r.minX, y: r.maxY),
                           CGPoint(x: r.maxX, y: r.maxY - size.height),
                           CGPoint(x: r.minX - size.width, y: r.maxY - size.height)]
            for o in origins {
                let spot = CGRect(origin: o, size: size)
                if screens.contains(where: { $0.contains(spot) }) && !others.contains(where: { $0.intersects(spot) }) { return spot }
            }
        }
        return nil
    }
}
