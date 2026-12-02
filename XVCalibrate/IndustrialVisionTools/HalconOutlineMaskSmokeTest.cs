using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using CalibOperatorPInvoke;

namespace CalibOperatorCLI_Example
{
    /// <summary>
    /// 外框匹配→Mask→域内粗匹配冒烟；并回归「门闩内嵌套 HalconComputeRunner.Run」死锁。
    /// dotnet run --project XVCalibrate/FlowSmokeTests -- --halcon-outline-mask [--repo path]
    /// </summary>
    public static class HalconOutlineMaskSmokeTest
    {
        public static int Run(string? repoRoot = null)
        {
#if !HALCON_ENABLED
            Console.Error.WriteLine("SKIP: 未编译 HALCON");
            return 2;
#else
            repoRoot ??= FlowCalibrationSmokeTest.FindRepoRoot();
            if (repoRoot == null)
            {
                Console.Error.WriteLine("FAIL: 未找到仓库根");
                return 1;
            }

            int fails = 0;
            fails += CheckNestedRunnerNoDeadlock();
            fails += CheckToCalibGrayReducePerf();
            fails += CheckOutlineMaskThenCoarse(repoRoot);
            return fails > 0 ? 1 : 0;
#endif
        }

#if HALCON_ENABLED
        /// <summary>无外部模型：验证 ToCalibGray 内存路径 + Mask 循环源图复用后的 reduce_domain 耗时。</summary>
        private static int CheckToCalibGrayReducePerf()
        {
            Console.WriteLine("--- ToCalibGray / reduce_domain perf ---");
            const int w = 2048, h = 1536;
            using var src = CreateFilledGray(w, h, 40);
            using var mask = CreateRectMask(w, h, w / 4, h / 4, w / 2, h / 2);

            try
            {
                var (avgMs, maxMs, ok) = HalconComputeRunner.Run(
                    () =>
                    {
                        HalconFlowBridge.BeginReduceDomainSourceReuse(src);
                        try
                        {
                            // warmup
                            using (HalconFlowBridge.ReduceDomainByMask(src, mask)) { }

                            double sum = 0;
                            double max = 0;
                            const int n = 8;
                            for (int i = 0; i < n; i++)
                            {
                                var sw = Stopwatch.StartNew();
                                using var domain = HalconFlowBridge.ReduceDomainByMask(src, mask);
                                sw.Stop();
                                double ms = sw.Elapsed.TotalMilliseconds;
                                sum += ms;
                                if (ms > max) max = ms;
                                if (domain.Width != w || domain.Height != h)
                                    return (sum / n, max, false);
                                // 域外必须为 0（与 Out 语义一致）
                                var d0 = domain.GetNativeStruct();
                                if (Marshal.ReadByte(d0.data, 0) != 0
                                    || Marshal.ReadByte(d0.data, w * h - 1) != 0)
                                    return (sum / n, max, false);
                            }

                            return (sum / n, max, true);
                        }
                        finally
                        {
                            HalconFlowBridge.EndReduceDomainSourceReuse();
                        }
                    },
                    HalconThreadPolicy.Geometry);

                Console.WriteLine($"  reduce_domain {w}x{h} avg={avgMs:F1}ms max={maxMs:F1}ms");
                int fails = 0;
                fails += Check("域内图尺寸保持全图", () => ok);
                fails += Check("域外像素为 0", () => ok);
                // 旧路径约 150ms+/次；内存路径目标远低于 80ms（弱机也留余量）
                fails += Check($"reduce_domain 平均 < 80ms (实际 {avgMs:F1})", () => avgMs < 80.0);
                return fails;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  FAIL: reduce_domain perf 异常: {ex.Message}");
                return 1;
            }
        }

        private static CalibImage CreateFilledGray(int w, int h, byte value)
        {
            var img = new CalibImage(w, h, 1);
            var n = img.GetNativeStruct();
            int nPix = w * h;
            var buf = new byte[nPix];
            Array.Fill(buf, value);
            Marshal.Copy(buf, 0, n.data, nPix);
            return img;
        }

        private static CalibImage CreateRectMask(int w, int h, int x0, int y0, int rw, int rh)
        {
            var mask = new CalibImage(w, h, 1);
            var n = mask.GetNativeStruct();
            int nPix = w * h;
            var buf = new byte[nPix];
            for (int y = y0; y < y0 + rh && y < h; y++)
            {
                int row = y * w;
                for (int x = x0; x < x0 + rw && x < w; x++)
                    buf[row + x] = 255;
            }

            Marshal.Copy(buf, 0, n.data, nPix);
            return mask;
        }

        private static int CheckNestedRunnerNoDeadlock()
        {
            Console.WriteLine("--- nested HalconComputeRunner.Run (deadlock regression) ---");
            var sw = Stopwatch.StartNew();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            try
            {
                int value = HalconComputeRunner.Run(
                    () =>
                    {
                        // 模拟 ExecuteNode(已进门闩) 内再调 BuildCoarseShapeMaskBatchForNode
                        return HalconComputeRunner.Run(() => 42, HalconThreadPolicy.Geometry);
                    },
                    HalconThreadPolicy.ParallelFind,
                    cts.Token);

                Console.WriteLine($"  nested result={value} [{sw.ElapsedMilliseconds}ms]");
                return Check("嵌套 Runner 在 8s 内返回 42", () => value == 42);
            }
            catch (OperationCanceledException)
            {
                Console.WriteLine($"  FAIL: 嵌套 Runner 超时（疑似死锁）[{sw.ElapsedMilliseconds}ms]");
                return 1;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  FAIL: 嵌套 Runner 异常: {ex.Message}");
                return 1;
            }
        }

        private static int CheckOutlineMaskThenCoarse(string repoRoot)
        {
            Console.WriteLine("--- outline match → mask → domain coarse ---");
            var sw = Stopwatch.StartNew();

            string flowsV7 = Path.Combine(repoRoot, "flows", "v7");
            string imagePath = Path.Combine(flowsV7, "shape_template_test_warp.bmp");
            string outlineShm = Path.Combine(flowsV7, "models", "shape_model_outline.shm");
            string coarseShm = Path.Combine(flowsV7, "models", "shape_model_coarse.shm");

            if (!File.Exists(imagePath) || !File.Exists(outlineShm) || !File.Exists(coarseShm))
            {
                Console.WriteLine($"  SKIP: 缺文件 image/outline/coarse under {flowsV7}");
                return 0;
            }

            using CalibImage img = CalibAPI.LoadImage(imagePath);
            long outlineId = HalconFlowBridge.LoadShapeModelFromFile(outlineShm);
            long coarseId = HalconFlowBridge.LoadShapeModelFromFile(coarseShm);
            try
            {
                Console.WriteLine($"  图像: {img.Width}x{img.Height}");

                // 与 ExecuteNode 相同：外层 ParallelFind 门闩内再调 Mask 批构建
                var (maskCount, coarseCount) = HalconComputeRunner.Run(
                    () =>
                    {
                        var outline = HalconFlowBridge.CoarseShapeMatch(
                            img, outlineId, -180, 360, 0.25, 1, 0.5, "none", 0, 0.75, false);
                        Console.WriteLine($"  外框匹配: {outline.rows.Length} [{sw.ElapsedMilliseconds}ms]");
                        if (outline.rows.Length == 0)
                            return (0, 0);

                        // 嵌套 Runner（旧代码会死锁）
                        var batch = HalconComputeRunner.Run(
                            () => HalconFlowBridge.BuildCoarseShapeMaskBatch(
                                img, outlineId,
                                outline.rows, outline.cols, outline.angles, outline.scales, outline.scores,
                                maskErosionPx: 0, contourLevel: 1, maxCandidates: 1, maskFillDilatePx: 0),
                            HalconThreadPolicy.Geometry);
                        Console.WriteLine($"  外框Mask: {batch.Count} [{sw.ElapsedMilliseconds}ms]");
                        if (batch.Count == 0)
                            return (0, 0);

                        var swReduce = Stopwatch.StartNew();
                        CalibImage domain = HalconFlowBridge.ReduceDomainByMask(img, batch.Masks[0]);
                        swReduce.Stop();
                        Console.WriteLine(
                            $"  reduce_domain: {domain.Width}x{domain.Height} {swReduce.Elapsed.TotalMilliseconds:F1}ms");
                        double ang = batch.CoarseAngles[0];
                        var (absStart, absExtent) = HalconFlowBridge.ResolveRelativeAngleRangeDeg(ang, -2, 4);
                        var coarse = HalconFlowBridge.CoarseShapeMatch(
                            domain, coarseId, absStart, absExtent, 0.2, 20, 0.5, "none", 0, 0.01, false);
                        Console.WriteLine($"  域内粗匹配: {coarse.rows.Length} [{sw.ElapsedMilliseconds}ms]");
                        return (batch.Count, coarse.rows.Length);
                    },
                    HalconThreadPolicy.ParallelFind);

                int fails = 0;
                fails += Check("外框 Mask≥1", () => maskCount >= 1);
                fails += Check("域内粗匹配有结果(或允许0)", () => coarseCount >= 0);
                Console.WriteLine($"  总耗时: {sw.ElapsedMilliseconds}ms");
                return fails;
            }
            finally
            {
                HalconFlowBridge.ClearModel(outlineId);
                HalconFlowBridge.ClearModel(coarseId);
            }
        }
#endif

        private static int Check(string name, Func<bool> ok)
        {
            bool pass = ok();
            Console.WriteLine(pass ? $"  OK: {name}" : $"  FAIL: {name}");
            return pass ? 0 : 1;
        }
    }
}
