using System;
using System.Collections.Generic;
using CalibOperatorPInvoke;

namespace CalibOperatorCLI_Example
{
    /// <summary>
    /// 折线/轮廓法向等距偏移（平行曲线）。闭合轮廓在图像坐标（Y 向下）下：正距离=外扩、负距离=内缩。
    /// </summary>
    public static class PolylineUniformOffset
    {
        const double MiterLimit = 5.0;
        /// <summary>闭合环顶点过少时先沿周长加密，避免折线偏移在弧边/长边上「切角」导致相对原轮廓宽窄不一。</summary>
        const int ClosedDensifyMinPoints = 48;

        public static Point2D[] Offset(Point2D[] pts, double distance, bool closed)
        {
            if (pts == null || pts.Length < 2 || Math.Abs(distance) < 1e-12)
                return pts ?? Array.Empty<Point2D>();

            // 以几何「是否围成一圈」为准，不盲从 closed，也不靠找闭合点：
            // - 围合面积足够且首尾缺口相对周长不大 → 闭合外扩
            // - 开口 U / 开折线 → 开折线侧移
            if (WillUseClosedOffset(pts, closed))
                return OffsetClosed(pts, distance);

            return OffsetOpen(pts, distance);
        }

        /// <summary>实际走闭合环偏移（轨迹围起来时忽略 closed 参数）。</summary>
        public static bool WillUseClosedOffset(Point2D[]? pts, bool closedFlag)
        {
            _ = closedFlag;
            return pts != null && pts.Length >= 3 && LooksClosedRing(pts);
        }

        /// <summary>供 _offset_diag 使用：接缝、周长、有向面积、是否按闭合处理。</summary>
        public static OffsetRouteInfo InspectRoute(Point2D[]? pts, bool closedFlag)
        {
            var info = new OffsetRouteInfo
            {
                ClosedParam = closedFlag,
                PointCount = pts?.Length ?? 0
            };
            if (pts == null || pts.Length < 2)
            {
                info.Route = "empty";
                return info;
            }

            info.SeamGap = Dist(pts[0], pts[^1]);
            var ring = PrepareClosedRing(pts);
            info.Perimeter = PerimeterClosed(ring);
            info.CloseAtIndex = -1;
            info.OverrunTailCount = 0;
            info.LooksClosed = pts.Length >= 3 && LooksClosedRing(pts);
            info.UseClosedOffset = WillUseClosedOffset(pts, closedFlag);
            info.Route = info.UseClosedOffset ? "OffsetClosed" : "OffsetOpen";
            if (ring.Length >= 3)
                info.SignedArea = SignedArea(ring);
            info.BBox = ComputeBBox(pts);
            return info;
        }

        public sealed class OffsetRouteInfo
        {
            public string Route { get; set; } = "";
            public bool ClosedParam { get; set; }
            public bool LooksClosed { get; set; }
            public bool UseClosedOffset { get; set; }
            public int PointCount { get; set; }
            public double SeamGap { get; set; }
            public double Perimeter { get; set; }
            public double SignedArea { get; set; }
            /// <summary>已废弃：闭合不再靠找闭合点；恒为 -1。</summary>
            public int CloseAtIndex { get; set; } = -1;
            /// <summary>已废弃：超程/收尾不归外扩处理；恒为 0。</summary>
            public int OverrunTailCount { get; set; }
            public (double MinX, double MaxX, double MinY, double MaxY) BBox { get; set; }
        }

        static (double MinX, double MaxX, double MinY, double MaxY) ComputeBBox(Point2D[] pts)
        {
            double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
            double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
            foreach (var p in pts)
            {
                if (p.X < minX) minX = p.X;
                if (p.X > maxX) maxX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.Y > maxY) maxY = p.Y;
            }

            return (minX, maxX, minY, maxY);
        }

        /// <summary>
        /// 轨迹是否围成一圈：有明显围合面积，且首尾缺口相对周长不大。
        /// 不靠「找闭合点」；开口 U（缺口大）不算围起来。超程/收尾应在外扩之后由世界轨迹偏置做。
        /// </summary>
        public static bool LooksClosedRing(Point2D[] pts, double nearTol = 1.0)
        {
            if (pts == null || pts.Length < 3)
                return false;

            var ring = PrepareClosedRing(pts);
            if (ring.Length < 3)
                return false;

            double peri = PerimeterClosed(ring);
            if (peri < 1e-9)
                return false;

            double area = Math.Abs(SignedArea(ring));
            // 等周比过低 ≈ 细开折线/几乎共线
            if (area < peri * peri * 0.008)
                return false;

            double gap = Dist(pts[0], pts[^1]);
            // 首尾缺口过大（开口 U / 已挂超程）→ 开折线；采样缺口/浮点差仍算围起来
            double gapTol = Math.Max(Math.Max(nearTol, 1.0), peri * 0.08);
            if (gap > gapTol)
                return false;

            return true;
        }

        /// <summary>兼容旧调用：不再用于外扩路由；恒返回 -1。</summary>
        public static int FindLoopCloseIndex(Point2D[] pts)
        {
            _ = pts;
            return -1;
        }

        public static CalibPoint3D[] Offset3D(CalibPoint3D[] pts, double distance, bool closed)
        {
            if (pts == null || pts.Length < 2 || Math.Abs(distance) < 1e-12)
                return pts ?? Array.Empty<CalibPoint3D>();

            var xy = new Point2D[pts.Length];
            for (int i = 0; i < pts.Length; i++)
                xy[i] = new Point2D(pts[i].X, pts[i].Y);

            var off = Offset(xy, distance, closed);
            if (off.Length != pts.Length)
            {
                // 顶点数变化时 Z 用最近原顶点（闭合/开折线偏移后点数通常不变）
                var zOut = new CalibPoint3D[off.Length];
                for (int i = 0; i < off.Length; i++)
                {
                    int j = Math.Min(i, pts.Length - 1);
                    zOut[i] = new CalibPoint3D(off[i].X, off[i].Y, pts[j].Z);
                }
                return zOut;
            }

            var result = new CalibPoint3D[off.Length];
            for (int i = 0; i < off.Length; i++)
                result[i] = new CalibPoint3D(off[i].X, off[i].Y, pts[i].Z);
            return result;
        }

        static Point2D[] OffsetClosed(Point2D[] pts, double d)
        {
            var ring = PrepareClosedRing(pts);
            if (ring.Length < 3)
                return pts;

            if (ring.Length < ClosedDensifyMinPoints)
            {
                var dense = HalconFlowBridge.DensifyClosedPolyline(ring, ClosedDensifyMinPoints);
                ring = PrepareClosedRing(dense);
                if (ring.Length < 3)
                    return pts;
            }

            int n = ring.Length;
            var result = new Point2D[n];
            for (int i = 0; i < n; i++)
            {
                // 零长边不删点（避免 N→N-1），法向改取相邻非退化顶点；首尾环绕
                int im = FindPrevNonDegenerate(ring, i);
                int ip = FindNextNonDegenerate(ring, i);
                result[i] = OffsetVertex(ring[im], ring[i], ring[ip], d);
            }

            // 补回起点，保证外扩结果首尾重合（输入可有采样缺口）
            var outList = new List<Point2D>(n + 1);
            for (int i = 0; i < n; i++)
                outList.Add(result[i]);
            outList.Add(result[0]);
            return outList.ToArray();
        }

        /// <summary>诊断用：整环去零长重复点，避免 mid_edge 统计噪声。</summary>
        public static Point2D[] TrimToClosedRingForDiag(Point2D[] pts)
            => CollapseNearDuplicateVertices(PrepareClosedRing(pts), 1e-9);

        /// <summary>
        /// 整条轨迹当环：若首尾缺口小（闭合拷贝/采样缺口），去掉末点，由环绕边封口。
        /// 只看首尾，不找中途闭合点，不剥超程尾巴。
        /// </summary>
        static Point2D[] PrepareClosedRing(Point2D[] pts)
        {
            if (pts == null || pts.Length < 4)
                return pts ?? Array.Empty<Point2D>();

            double gap = Dist(pts[0], pts[^1]);
            double periOpen = 0;
            for (int i = 1; i < pts.Length; i++)
                periOpen += Dist(pts[i - 1], pts[i]);
            // 与 LooksClosedRing 首尾缺口同量级：0.4mm 采样缺口剥掉；超程拉大的 seam 不剥
            double stripTol = Math.Max(1e-3, Math.Max(1.0, periOpen * 0.08));
            if (gap > stripTol)
                return pts;

            var ring = new Point2D[pts.Length - 1];
            Array.Copy(pts, ring, ring.Length);
            return ring;
        }

        static double PerimeterClosed(Point2D[] ring)
        {
            if (ring == null || ring.Length < 2)
                return 0;
            double peri = 0;
            for (int i = 0; i < ring.Length; i++)
                peri += Dist(ring[i], ring[(i + 1) % ring.Length]);
            return peri;
        }

        /// <summary>去掉连续重合顶点（零长边）。仅诊断用；偏移本体不塌点。</summary>
        static Point2D[] CollapseNearDuplicateVertices(Point2D[] pts, double tol)
        {
            if (pts == null || pts.Length < 2)
                return pts ?? Array.Empty<Point2D>();

            var list = new List<Point2D>(pts.Length) { pts[0] };
            for (int i = 1; i < pts.Length; i++)
            {
                if (Dist(list[^1], pts[i]) > tol)
                    list.Add(pts[i]);
            }

            if (list.Count >= 3 && Dist(list[0], list[^1]) <= tol)
                list.RemoveAt(list.Count - 1);

            return list.Count >= 2 ? list.ToArray() : pts;
        }

        static int FindPrevNonDegenerate(Point2D[] ring, int i)
        {
            int n = ring.Length;
            for (int k = 1; k < n; k++)
            {
                int j = (i - k + n) % n;
                if (Dist(ring[j], ring[i]) > 1e-12)
                    return j;
            }

            return (i - 1 + n) % n;
        }

        static int FindNextNonDegenerate(Point2D[] ring, int i)
        {
            int n = ring.Length;
            for (int k = 1; k < n; k++)
            {
                int j = (i + k) % n;
                if (Dist(ring[i], ring[j]) > 1e-12)
                    return j;
            }

            return (i + 1) % n;
        }

        static Point2D[] OffsetOpen(Point2D[] pts, double d)
        {
            int n = pts.Length;
            var result = new Point2D[n];

            if (n == 2)
            {
                var n0 = LeftNormal(pts[0], pts[1]);
                result[0] = Shift(pts[0], n0, d);
                result[1] = Shift(pts[1], n0, d);
                return result;
            }

            var nFirst = LeftNormal(pts[0], pts[1]);
            result[0] = Shift(pts[0], nFirst, d);

            for (int i = 1; i < n - 1; i++)
                result[i] = OffsetVertexOpen(pts[i - 1], pts[i], pts[i + 1], d);

            var nLast = LeftNormal(pts[n - 2], pts[n - 1]);
            result[n - 1] = Shift(pts[n - 1], nLast, d);
            return result;
        }

        /// <summary>
        /// 图像坐标（Y 向下、列/行即 X/Y）：外法向统一为边方向的 -LeftNormal，
        /// 与 HALCON 外形顺逆混用时按边一致，避免上/下或左/右一侧动、一侧几乎不动。
        /// </summary>
        static Point2D OutwardNormal(Point2D a, Point2D b)
        {
            var left = LeftNormal(a, b);
            return new Point2D(-left.X, -left.Y);
        }

        static Point2D OffsetVertex(Point2D prev, Point2D cur, Point2D next, double d)
        {
            var n1 = OutwardNormal(prev, cur);
            var n2 = OutwardNormal(cur, next);
            return OffsetVertexMiter(prev, cur, next, d, n1, n2);
        }

        static Point2D OffsetVertexOpen(Point2D prev, Point2D cur, Point2D next, double d)
        {
            var n1 = LeftNormal(prev, cur);
            var n2 = LeftNormal(cur, next);
            return OffsetVertexMiter(prev, cur, next, d, n1, n2);
        }

        static Point2D OffsetVertexMiter(Point2D prev, Point2D cur, Point2D next, double d, Point2D n1, Point2D n2)
        {
            var a1 = Shift(prev, n1, d);
            var b1 = Shift(cur, n1, d);
            var b2 = Shift(cur, n2, d);
            var c2 = Shift(next, n2, d);

            if (LineLineIntersection(a1, b1, b2, c2, out var hit))
            {
                double miter = Dist(hit, cur);
                if (miter <= Math.Max(MiterLimit * Math.Abs(d), 1e-6))
                    return hit;
            }

            return new Point2D((b1.X + b2.X) * 0.5, (b1.Y + b2.Y) * 0.5);
        }

        static Point2D Shift(Point2D p, Point2D nUnit, double d)
            => new Point2D(p.X + nUnit.X * d, p.Y + nUnit.Y * d);

        static Point2D LeftNormal(Point2D a, Point2D b)
        {
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-12)
                return new Point2D(0, 0);
            return new Point2D(-dy / len, dx / len);
        }

        static double SignedArea(Point2D[] pts)
        {
            double a = 0;
            for (int i = 0; i < pts.Length; i++)
            {
                int j = (i + 1) % pts.Length;
                a += pts[i].X * pts[j].Y - pts[j].X * pts[i].Y;
            }
            return a * 0.5;
        }

        static bool LineLineIntersection(Point2D a1, Point2D a2, Point2D b1, Point2D b2, out Point2D hit)
        {
            hit = default;
            double dax = a2.X - a1.X;
            double day = a2.Y - a1.Y;
            double dbx = b2.X - b1.X;
            double dby = b2.Y - b1.Y;
            double denom = dax * dby - day * dbx;
            if (Math.Abs(denom) < 1e-12)
                return false;

            double t = ((b1.X - a1.X) * dby - (b1.Y - a1.Y) * dbx) / denom;
            hit = new Point2D(a1.X + t * dax, a1.Y + t * day);
            return true;
        }

        static double Dist(Point2D a, Point2D b)
        {
            double dx = a.X - b.X;
            double dy = a.Y - b.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }
    }
}
