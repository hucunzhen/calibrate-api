using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CalibOperatorCLI_Example;
using CalibOperatorPInvoke;

namespace FlowSmokeTests
{
    /// <summary>
    /// 形状模板页「读图 + 内参/透视矫正」分段计时（对应当前用户会话图）。
    /// dotnet exec FlowSmokeTests.dll --shape-load-correct-timing
    /// </summary>
    internal static class ShapePageLoadCorrectTimingSmokeTest
    {
        public static int Run(string? repoRoot = null)
        {
            repoRoot ??= FlowCalibrationSmokeTest.FindRepoRoot() ?? @"d:\work\calibrate-api";
            string img = Path.Combine(repoRoot, "flows", "20261028", "flow_output.bmp");
            string calPath = Path.Combine(repoRoot, "flows", "20261028", "models", "calibration_result.json");

            string? sessionImg = TryReadSessionImagePath();
            if (!string.IsNullOrWhiteSpace(sessionImg) && File.Exists(sessionImg))
                img = sessionImg;

            if (!File.Exists(img))
            {
                Console.Error.WriteLine($"FAIL: image missing: {img}");
                return 1;
            }

            if (!File.Exists(calPath))
            {
                Console.Error.WriteLine($"FAIL: calib missing: {calPath}");
                return 1;
            }

            Console.WriteLine($"image: {img}");
            Console.WriteLine($"calib: {calPath}");
            var fi = new FileInfo(img);
            Console.WriteLine($"file: {fi.Length / 1024.0:F0} KB");

            string calJson = CalibAPI.NormalizeChessboardCalibrationJson(calPath);

            // 与 HalconShapeModelPage.LoadImage 相同的 WPF 解码路径
            var sw = Stopwatch.StartNew();
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(Path.GetFullPath(img), UriKind.Absolute);
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
            bitmap.Freeze();
            int w = bitmap.PixelWidth;
            int h = bitmap.PixelHeight;
            int stride = (w * bitmap.Format.BitsPerPixel + 7) / 8;
            var rawPixels = new byte[stride * h];
            bitmap.CopyPixels(rawPixels, stride, 0);
            var grayPixels = new byte[w * h];
            if (bitmap.Format == PixelFormats.Gray8)
            {
                Array.Copy(rawPixels, grayPixels, w * h);
            }
            else if (bitmap.Format == PixelFormats.Bgr24 || bitmap.Format == PixelFormats.Rgb24)
            {
                bool bgr = bitmap.Format == PixelFormats.Bgr24;
                for (int i = 0; i < w * h; i++)
                {
                    int r, g, b;
                    if (bgr)
                    {
                        b = rawPixels[i * 3];
                        g = rawPixels[i * 3 + 1];
                        r = rawPixels[i * 3 + 2];
                    }
                    else
                    {
                        r = rawPixels[i * 3];
                        g = rawPixels[i * 3 + 1];
                        b = rawPixels[i * 3 + 2];
                    }

                    grayPixels[i] = (byte)(0.299 * r + 0.587 * g + 0.114 * b);
                }
            }
            else
            {
                var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Gray8, null, 0);
                stride = (w * 8 + 7) / 8;
                var grayRaw = new byte[stride * h];
                converted.CopyPixels(grayRaw, stride, 0);
                Array.Copy(grayRaw, grayPixels, w * h);
            }

            using var gray = new CalibImage(w, h, 1);
            var gn = gray.GetNativeStruct();
            System.Runtime.InteropServices.Marshal.Copy(grayPixels, 0, gn.data, w * h);
            sw.Stop();
            double loadDecodeMs = sw.Elapsed.TotalMilliseconds;
            Console.WriteLine($"1) WPF读图+转灰(同形状页LoadImage前半): {loadDecodeMs:F0} ms  → {w}x{h}");

            sw.Restart();
            using CalibImage und = CalibAPI.UndistortImage(gray, calJson, -1.0);
            sw.Stop();
            double undMs = sw.Elapsed.TotalMilliseconds;
            Console.WriteLine($"2) UndistortImage α=-1: {undMs:F0} ms  → {und.Width}x{und.Height}");

            // camera_correction.json: viewIndex=4, 11x8, 5mm, 32 px/mm, plane
            sw.Restart();
            using CalibImage warped = CalibAPI.WarpToChessboardPlane(
                und, calJson,
                viewIndex: 4,
                boardCols: 11,
                boardRows: 8,
                squareSizeMm: 5,
                pxPerMm: 32,
                perspectiveOutputMode: 2,
                assumeUndistortedInput: true,
                outputSizeMode: 1);
            sw.Stop();
            double warpMs = sw.Elapsed.TotalMilliseconds;
            Console.WriteLine($"3) WarpToChessboardPlane(view=4,plane): {warpMs:F0} ms  → {warped.Width}x{warped.Height}");

            double sum = loadDecodeMs + undMs + warpMs;
            Console.WriteLine("---");
            Console.WriteLine($"读图+矫正合计: {sum:F0} ms  (UI刷图/ROI 另加数十毫秒级)");
            return 0;
        }

        private static string? TryReadSessionImagePath()
        {
            try
            {
                string path = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "IndustrialVisionTools",
                    "halcon_shape_model_ui.json");
                if (!File.Exists(path))
                    return null;
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.TryGetProperty("ImagePath", out var p))
                    return p.GetString();
                if (doc.RootElement.TryGetProperty("imagePath", out var p2))
                    return p2.GetString();
            }
            catch
            {
                // ignored
            }

            return null;
        }
    }
}
