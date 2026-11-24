using System;
using CalibOperatorCLI_Example;
using CalibOperatorPInvoke;

namespace FlowSmokeTests
{
    /// <summary>
    /// 开放轨迹起点/终点内缩：TrimEnds 与 polyline offset 在 closed=true 误标时不得伪造闭合边。
    /// dotnet run --project XVCalibrate/FlowSmokeTests -- --open-tip-inset
    /// </summary>
    internal static class OpenTipInsetSmokeTest
    {
        public static int Run()
        {
            // 开放 U：开口远大于边长，勾选「闭合」也必须按开折线裁两端
            var u = new[]
            {
                new Point2D(0, 0),
                new Point2D(0, 100),
                new Point2D(80, 100),
                new Point2D(80, 0)
            };
            const double trim = 10;

            var trimmedClosedFlag = HalconXldContourTrimmer.TrimEnds(u, trim, closed: true);
            if (trimmedClosedFlag.Length < 2)
            {
                Console.Error.WriteLine("FAIL: TrimEnds open-U collapsed");
                return 1;
            }

            if (Dist(trimmedClosedFlag[0], trimmedClosedFlag[^1]) < 50)
            {
                Console.Error.WriteLine(
                    $"FAIL: TrimEnds closed=true on open-U force-closed gap={Dist(trimmedClosedFlag[0], trimmedClosedFlag[^1]):G4}");
                return 1;
            }

            if (Dist(trimmedClosedFlag[0], new Point2D(0, 10)) > 1e-6
                || Dist(trimmedClosedFlag[^1], new Point2D(80, 10)) > 1e-6)
            {
                Console.Error.WriteLine(
                    $"FAIL: TrimEnds tips expected (0,10)/(80,10) got ({trimmedClosedFlag[0].X},{trimmedClosedFlag[0].Y})/({trimmedClosedFlag[^1].X},{trimmedClosedFlag[^1].Y})");
                return 1;
            }

            var trimmedOpen = HalconXldContourTrimmer.TrimEnds(u, trim, closed: false);
            if (trimmedOpen.Length != trimmedClosedFlag.Length
                || Dist(trimmedOpen[0], trimmedClosedFlag[0]) > 1e-9
                || Dist(trimmedOpen[^1], trimmedClosedFlag[^1]) > 1e-9)
            {
                Console.Error.WriteLine("FAIL: TrimEnds closed=true should match closed=false on open-U");
                return 1;
            }

            // 真正闭合矩形（首尾重合）：缝处各裁 trim，再闭合
            var rect = new[]
            {
                new Point2D(0, 0),
                new Point2D(100, 0),
                new Point2D(100, 40),
                new Point2D(0, 40),
                new Point2D(0, 0)
            };
            var rectTrim = HalconXldContourTrimmer.TrimEnds(rect, trim, closed: true);
            if (rectTrim.Length < 3 || Dist(rectTrim[0], rectTrim[^1]) > 0.5)
            {
                Console.Error.WriteLine("FAIL: TrimEnds closed rect should remain closed");
                return 1;
            }

            // 闭合矩形偏移：首尾重合时应外扩（包围盒变大），证明走了 OffsetClosed
            var rectOff = PolylineUniformOffset.Offset(rect, 2, closed: true);
            double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
            double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
            foreach (var p in rectOff)
            {
                if (p.X < minX) minX = p.X;
                if (p.X > maxX) maxX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.Y > maxY) maxY = p.Y;
            }

            if (minX > -1.5 || maxX < 101.5 || minY > -1.5 || maxY < 41.5)
            {
                Console.Error.WriteLine(
                    $"FAIL: closed rect +d should expand bbox, got X=[{minX:G4},{maxX:G4}] Y=[{minY:G4},{maxY:G4}]");
                return 1;
            }

            // closed=false 但几何围合：仍须外扩（现场 dumpDiag closedParam=false）
            var rectOffGeom = PolylineUniformOffset.Offset(rect, 2, closed: false);
            double gminX = double.PositiveInfinity, gmaxX = double.NegativeInfinity;
            foreach (var p in rectOffGeom)
            {
                if (p.X < gminX) gminX = p.X;
                if (p.X > gmaxX) gmaxX = p.X;
            }

            if (gminX > -1.5 || gmaxX < 101.5)
            {
                Console.Error.WriteLine(
                    $"FAIL: LooksClosed + closed=false should still expand, X=[{gminX:G4},{gmaxX:G4}]");
                return 1;
            }

            // 开放折线 + closed=true：端点只应侧移，不得与对端做环绕尖角
            var line = new[]
            {
                new Point2D(0, 0),
                new Point2D(50, 0),
                new Point2D(100, 0)
            };
            var offClosedFlag = PolylineUniformOffset.Offset(line, 5, closed: true);
            var offOpen = PolylineUniformOffset.Offset(line, 5, closed: false);
            if (offClosedFlag.Length != 3 || offOpen.Length != 3)
            {
                Console.Error.WriteLine("FAIL: open offset length");
                return 1;
            }

            for (int i = 0; i < 3; i++)
            {
                if (Dist(offClosedFlag[i], offOpen[i]) > 1e-9)
                {
                    Console.Error.WriteLine(
                        $"FAIL: Offset closed=true on open line tip[{i}] diverged from OffsetOpen");
                    return 1;
                }
            }

            // 左法向 +d：水平向右折线 → 向上（图像 Y 增大）
            if (Math.Abs(offOpen[0].X) > 1e-9 || Math.Abs(offOpen[0].Y - 5) > 1e-9
                || Math.Abs(offOpen[2].X - 100) > 1e-9 || Math.Abs(offOpen[2].Y - 5) > 1e-9)
            {
                Console.Error.WriteLine(
                    $"FAIL: open offset tips expected y=5, got ({offOpen[0].X},{offOpen[0].Y}) ({offOpen[2].X},{offOpen[2].Y})");
                return 1;
            }

            // 胶囊闭合环：起点在顶边中段，首尾留 0.4 采样缺口 —— 旧逻辑会留退化边，内缩后接缝出台阶
            if (!TryStadiumSeamInset(out string? stadiumErr))
            {
                Console.Error.WriteLine(stadiumErr);
                return 1;
            }

            Console.WriteLine("PASS: OpenTipInsetSmokeTest");
            return 0;
        }

        static bool TryStadiumSeamInset(out string? error)
        {
            error = null;
            var pts = new System.Collections.Generic.List<Point2D>();
            const double cx = 445, cy = 77.5, halfLen = 20, r = 5;
            for (int i = 0; i <= 20; i++)
            {
                double t = i / 20.0;
                pts.Add(new Point2D(cx - halfLen + t * (2 * halfLen), cy + r));
            }

            for (int i = 1; i <= 12; i++)
            {
                double a = Math.PI / 2 - i * Math.PI / 12.0;
                pts.Add(new Point2D(cx + halfLen + r * Math.Cos(a), cy + r * Math.Sin(a)));
            }

            for (int i = 1; i <= 20; i++)
            {
                double t = i / 20.0;
                pts.Add(new Point2D(cx + halfLen - t * (2 * halfLen), cy - r));
            }

            // 左帽停在 i=11，避免 i=12 精确回到起点；否则「容差内取最近」会把真闭合认在帽顶，
            // 后面的 0.4 采样缺口被当成短超程，接缝无法再闭合。
            for (int i = 1; i <= 11; i++)
            {
                double a = -Math.PI / 2 - i * Math.PI / 12.0;
                pts.Add(new Point2D(cx - halfLen + r * Math.Cos(a), cy + r * Math.Sin(a)));
            }

            // 采样闭合缺口（非精确重合）—— 与现场 diag 一致：closed=false 也必须走闭合偏移
            pts.Add(new Point2D(pts[0].X + 0.4, pts[0].Y));
            var arr = pts.ToArray();
            var off = PolylineUniformOffset.Offset(arr, -1.0, closed: false);
            if (off.Length < 8)
            {
                error = $"FAIL: stadium inset collapsed n={off.Length}";
                return false;
            }

            if (Dist(off[0], off[^1]) > 1e-6)
            {
                error = $"FAIL: stadium inset should re-close seam gap={Dist(off[0], off[^1]):G4}";
                return false;
            }

            double maxJump = 0;
            for (int i = 0; i < off.Length - 1; i++)
                maxJump = Math.Max(maxJump, Dist(off[i], off[i + 1]));

            // 顶边步长约 2，圆弧弦约 1.3；接缝退化边会造出远大于此的尖刺
            if (maxJump > 6.0)
            {
                error = $"FAIL: stadium inset seam spike maxSeg={maxJump:G4}";
                return false;
            }

            // 与 _offset_diag 同类：开折线误用时圆弧点 dist≪|d|；闭合偏移后顶点应贴近 |d|
            int near = 0;
            for (int i = 0; i < off.Length; i++)
            {
                if (PointToPolylineDist(off[i], arr) < 0.5)
                    near++;
            }

            if (near > off.Length / 5)
            {
                error = $"FAIL: stadium closed=false still under-offset near={near}/{off.Length}";
                return false;
            }

            // 超程拉大首尾缺口 → 不再算「围起来」；超程/收尾应在外扩之后由世界轨迹偏置做
            var withOverrun = new System.Collections.Generic.List<Point2D>(arr)
            {
                new Point2D(arr[0].X + 8, arr[0].Y),
                new Point2D(arr[0].X + 15, arr[0].Y)
            };
            var overrunInfo = PolylineUniformOffset.InspectRoute(withOverrun.ToArray(), closedFlag: false);
            if (overrunInfo.UseClosedOffset)
            {
                error =
                    $"FAIL: large-seam overrun should not LooksClosed, seam={overrunInfo.SeamGap:G4} peri={overrunInfo.Perimeter:G4}";
                return false;
            }

            // mid-edge：边中点到偏移环距离应贴近 |d|
            var ringOnly = PolylineUniformOffset.TrimToClosedRingForDiag(arr);
            var dstRing = PolylineUniformOffset.TrimToClosedRingForDiag(off);
            double midMean = MidEdgeMeanDist(ringOnly, dstRing);
            if (midMean < 0.5)
            {
                error = $"FAIL: stadium mid_edge mean too low mean={midMean:G4} expect~1";
                return false;
            }

            // 诊断环可剥零长点；偏移本体不塌点
            var withDup = new System.Collections.Generic.List<Point2D>(ringOnly);
            int mid = withDup.Count / 2;
            withDup.Insert(mid, withDup[mid]);
            var trimmedDup = PolylineUniformOffset.TrimToClosedRingForDiag(withDup.ToArray());
            for (int i = 0; i < trimmedDup.Length; i++)
            {
                var a = trimmedDup[i];
                var b = trimmedDup[(i + 1) % trimmedDup.Length];
                if (Dist(a, b) < 1e-12)
                {
                    error = $"FAIL: diag TrimToClosedRing left zero-length edge at {i}";
                    return false;
                }
            }

            var offDup = PolylineUniformOffset.Offset(withDup.ToArray(), -1.0, closed: true);
            if (offDup.Length < withDup.Count - 1)
            {
                error = $"FAIL: offset collapsed points src={withDup.Count} dst={offDup.Length}";
                return false;
            }

            // 浮点级近闭合：整环外扩后起点必须真正移动
            var nearClosed = new System.Collections.Generic.List<Point2D>(ringOnly)
            {
                new Point2D(ringOnly[0].X + 1e-5, ringOnly[0].Y - 1e-5)
            };
            var offNear = PolylineUniformOffset.Offset(nearClosed.ToArray(), 5.0, closed: false);
            if (offNear.Length < 3)
            {
                error = $"FAIL: near-close offset collapsed n={offNear.Length}";
                return false;
            }

            double startMove = Dist(nearClosed[0], offNear[0]);
            if (startMove < 2.0)
            {
                error = $"FAIL: near-close start not offset, move={startMove:G4} expect~5";
                return false;
            }

            return true;
        }

        static double MidEdgeMeanDist(Point2D[] src, Point2D[] dst)
        {
            if (src == null || src.Length < 3 || dst == null || dst.Length < 2)
                return -1;
            double sum = 0;
            int n = 0;
            for (int e = 0; e < src.Length; e++)
            {
                var a = src[e];
                var b = src[(e + 1) % src.Length];
                if (Dist(a, b) < 1e-9)
                    continue;
                var mid = new Point2D((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);
                sum += PointToPolylineDistClosed(mid, dst);
                n++;
            }

            return n > 0 ? sum / n : -1;
        }

        static double PointToPolylineDistClosed(Point2D p, Point2D[] poly)
        {
            double best = double.PositiveInfinity;
            for (int i = 0; i < poly.Length; i++)
            {
                double d = PointToSegDist(p, poly[i], poly[(i + 1) % poly.Length]);
                if (d < best)
                    best = d;
            }

            return best;
        }

        static double PointToPolylineDist(Point2D p, Point2D[] poly)
        {
            double best = double.PositiveInfinity;
            for (int i = 0; i < poly.Length - 1; i++)
            {
                double d = PointToSegDist(p, poly[i], poly[i + 1]);
                if (d < best)
                    best = d;
            }

            return best;
        }

        static double PointToSegDist(Point2D p, Point2D a, Point2D b)
        {
            double vx = b.X - a.X;
            double vy = b.Y - a.Y;
            double len2 = vx * vx + vy * vy;
            if (len2 < 1e-18)
                return Dist(p, a);
            double t = ((p.X - a.X) * vx + (p.Y - a.Y) * vy) / len2;
            if (t < 0)
                t = 0;
            else if (t > 1)
                t = 1;
            return Dist(p, new Point2D(a.X + t * vx, a.Y + t * vy));
        }

        static double Dist(Point2D a, Point2D b)
        {
            double dx = a.X - b.X;
            double dy = a.Y - b.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }
    }
}
