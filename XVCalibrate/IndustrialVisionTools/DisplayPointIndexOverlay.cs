using System;
using System.Drawing;
using System.Globalization;
using CalibOperatorPInvoke;

namespace CalibOperatorCLI_Example
{
    /// <summary>在每个轨迹点旁绘制点列下标（从 0）。</summary>
    internal static class DisplayPointIndexOverlay
    {
        public static void Draw(
            Graphics g,
            Point2D[] points,
            int canvasW,
            int canvasH,
            Func<double, double, PointF>? toPixel = null,
            int[]? seriesIds = null,
            Func<int, Color>? seriesColor = null,
            int[]? barIds = null)
        {
            if (g == null || points == null || points.Length == 0 || canvasW < 8 || canvasH < 8)
                return;

            // 点密时略缩小字号，避免整屏糊成一片
            float basePx = Math.Clamp(Math.Min(canvasW, canvasH) / 72f, 8f, 18f);
            if (points.Length > 120)
                basePx = Math.Max(7f, basePx * 0.75f);
            else if (points.Length > 60)
                basePx = Math.Max(7.5f, basePx * 0.85f);

            using var font = new Font("Segoe UI", basePx, FontStyle.Bold, GraphicsUnit.Pixel);
            using var back = new SolidBrush(Color.FromArgb(160, 0, 0, 0));
            using var defaultText = new SolidBrush(Color.FromArgb(255, 180, 255, 120));
            using var startText = new SolidBrush(Color.FromArgb(255, 80, 255, 160));
            using var endText = new SolidBrush(Color.FromArgb(255, 255, 180, 80));
            bool colorBySeries = seriesIds != null
                                 && seriesColor != null
                                 && seriesIds.Length == points.Length;

            var endpointFlags = BuildEndpointFlags(points, barIds);

            for (int i = 0; i < points.Length; i++)
            {
                double x = points[i].X;
                double y = points[i].Y;
                if (!double.IsFinite(x) || !double.IsFinite(y))
                    continue;

                PointF pix = toPixel != null ? toPixel(x, y) : new PointF((float)x, (float)y);
                bool isStart = endpointFlags[i] == 1 || endpointFlags[i] == 3;
                bool isEnd = endpointFlags[i] == 2 || endpointFlags[i] == 3;
                string label = endpointFlags[i] switch
                {
                    1 => i.ToString(CultureInfo.InvariantCulture) + "·起",
                    2 => i.ToString(CultureInfo.InvariantCulture) + "·终",
                    3 => i.ToString(CultureInfo.InvariantCulture) + "·起终",
                    _ => i.ToString(CultureInfo.InvariantCulture)
                };
                SizeF size = g.MeasureString(label, font);
                float w = size.Width + 4f;
                float h = size.Height;
                // 标在点右上方，避免盖住十字中心
                float x0 = pix.X + 4f;
                float y0 = pix.Y - h - 1f;
                x0 = Math.Clamp(x0, 1f, Math.Max(1f, canvasW - w - 1f));
                y0 = Math.Clamp(y0, 1f, Math.Max(1f, canvasH - h - 1f));

                g.FillRectangle(back, x0, y0, w, h);
                Brush text = isStart && isEnd
                    ? startText
                    : isStart
                        ? startText
                        : isEnd
                            ? endText
                            : defaultText;
                SolidBrush? owned = null;
                if (!isStart && !isEnd && colorBySeries)
                {
                    var c = seriesColor!(seriesIds![i]);
                    owned = new SolidBrush(Color.FromArgb(255, c.R, c.G, c.B));
                    text = owned;
                }

                try
                {
                    g.DrawString(label, font, text, x0 + 1f, y0);
                }
                finally
                {
                    owned?.Dispose();
                }
            }
        }

        /// <summary>0=普通，1=起点，2=终点，3=起终重合。</summary>
        private static byte[] BuildEndpointFlags(Point2D[] points, int[]? barIds)
        {
            var flags = new byte[points.Length];
            if (barIds != null && barIds.Length == points.Length)
            {
                int start = 0;
                for (int i = 1; i <= points.Length; i++)
                {
                    if (i < points.Length && barIds[i] == barIds[start])
                        continue;
                    int end = i - 1;
                    if (end == start || Dist2(points[start], points[end]) <= 1e-12)
                        flags[start] = 3;
                    else
                    {
                        flags[start] = 1;
                        flags[end] = 2;
                    }

                    start = i;
                }

                return flags;
            }

            if (points.Length == 1 || Dist2(points[0], points[^1]) <= 1e-12)
                flags[0] = 3;
            else
            {
                flags[0] = 1;
                flags[^1] = 2;
            }

            return flags;
        }

        private static double Dist2(Point2D a, Point2D b)
        {
            double dx = a.X - b.X;
            double dy = a.Y - b.Y;
            return dx * dx + dy * dy;
        }
    }
}
