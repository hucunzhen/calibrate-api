using System;
using System.Drawing;
using CalibOperatorPInvoke;

namespace CalibOperatorCLI_Example
{
    /// <summary>轨迹起点/终点特殊标记（按整条或按 BarId 分段）。</summary>
    internal static class DisplayTrajectoryEndpointMarkers
    {
        public static void DrawMarkers(
            Graphics g,
            Point2D[] points,
            float baseRadius,
            float stroke,
            int canvasW,
            int canvasH,
            Func<double, double, PointF>? toPixel = null,
            int[]? barIds = null)
        {
            if (g == null || points == null || points.Length == 0 || canvasW < 8 || canvasH < 8)
                return;

            float r = Math.Max(baseRadius >= 0.5f ? baseRadius : 3f, 4f) * 1.6f;
            float strokeW = Math.Max(stroke > 0.05f ? stroke : 1f, 1.2f);
            float fontPx = Math.Clamp(Math.Min(canvasW, canvasH) / 55f, 11f, 20f);

            using var startFill = new SolidBrush(Color.FromArgb(220, 0, 220, 120));
            using var startPen = new Pen(Color.FromArgb(255, 20, 80, 40), strokeW);
            using var endFill = new SolidBrush(Color.FromArgb(220, 255, 120, 40));
            using var endPen = new Pen(Color.FromArgb(255, 160, 60, 0), strokeW);
            using var bothFill = new SolidBrush(Color.FromArgb(220, 80, 180, 255));
            using var bothPen = new Pen(Color.FromArgb(255, 30, 90, 180), strokeW);
            using var font = new Font("Segoe UI", fontPx, FontStyle.Bold, GraphicsUnit.Pixel);
            using var text = new SolidBrush(Color.White);
            using var textBack = new SolidBrush(Color.FromArgb(170, 0, 0, 0));

            void Mark(int index, bool isStart, bool isEnd)
            {
                if (index < 0 || index >= points.Length)
                    return;
                double x = points[index].X;
                double y = points[index].Y;
                if (!double.IsFinite(x) || !double.IsFinite(y))
                    return;

                PointF pix = toPixel != null ? toPixel(x, y) : new PointF((float)x, (float)y);
                if (isStart && isEnd)
                {
                    DrawDiamond(g, pix, r, bothFill, bothPen);
                    DrawTag(g, pix, r, "起=终", font, text, textBack, canvasW, canvasH);
                }
                else if (isStart)
                {
                    DrawTriangleUp(g, pix, r, startFill, startPen);
                    DrawTag(g, pix, r, "起", font, text, textBack, canvasW, canvasH);
                }
                else if (isEnd)
                {
                    DrawSquare(g, pix, r, endFill, endPen);
                    DrawTag(g, pix, r, "终", font, text, textBack, canvasW, canvasH);
                }
            }

            if (barIds != null && barIds.Length == points.Length)
            {
                int start = 0;
                for (int i = 1; i <= points.Length; i++)
                {
                    if (i < points.Length && barIds[i] == barIds[start])
                        continue;
                    int end = i - 1;
                    bool same = end == start || Dist2(points[start], points[end]) <= 1e-12;
                    if (same)
                        Mark(start, isStart: true, isEnd: true);
                    else
                    {
                        Mark(start, isStart: true, isEnd: false);
                        Mark(end, isStart: false, isEnd: true);
                    }

                    start = i;
                }

                return;
            }

            if (points.Length == 1 || Dist2(points[0], points[^1]) <= 1e-12)
            {
                Mark(0, isStart: true, isEnd: true);
                return;
            }

            Mark(0, isStart: true, isEnd: false);
            Mark(points.Length - 1, isStart: false, isEnd: true);
        }

        private static double Dist2(Point2D a, Point2D b)
        {
            double dx = a.X - b.X;
            double dy = a.Y - b.Y;
            return dx * dx + dy * dy;
        }

        private static void DrawTriangleUp(Graphics g, PointF c, float r, Brush fill, Pen pen)
        {
            var pts = new[]
            {
                new PointF(c.X, c.Y - r),
                new PointF(c.X - r * 0.9f, c.Y + r * 0.7f),
                new PointF(c.X + r * 0.9f, c.Y + r * 0.7f)
            };
            g.FillPolygon(fill, pts);
            g.DrawPolygon(pen, pts);
        }

        private static void DrawSquare(Graphics g, PointF c, float r, Brush fill, Pen pen)
        {
            float s = r * 1.5f;
            g.FillRectangle(fill, c.X - s * 0.5f, c.Y - s * 0.5f, s, s);
            g.DrawRectangle(pen, c.X - s * 0.5f, c.Y - s * 0.5f, s, s);
        }

        private static void DrawDiamond(Graphics g, PointF c, float r, Brush fill, Pen pen)
        {
            var pts = new[]
            {
                new PointF(c.X, c.Y - r),
                new PointF(c.X + r, c.Y),
                new PointF(c.X, c.Y + r),
                new PointF(c.X - r, c.Y)
            };
            g.FillPolygon(fill, pts);
            g.DrawPolygon(pen, pts);
        }

        private static void DrawTag(
            Graphics g,
            PointF pix,
            float r,
            string label,
            Font font,
            Brush text,
            Brush back,
            int canvasW,
            int canvasH)
        {
            SizeF size = g.MeasureString(label, font);
            float w = size.Width + 6f;
            float h = size.Height + 2f;
            float x0 = pix.X - w * 0.5f;
            float y0 = pix.Y + r + 3f;
            x0 = Math.Clamp(x0, 1f, Math.Max(1f, canvasW - w - 1f));
            y0 = Math.Clamp(y0, 1f, Math.Max(1f, canvasH - h - 1f));
            g.FillRectangle(back, x0, y0, w, h);
            g.DrawString(label, font, text, x0 + 2f, y0);
        }
    }
}
