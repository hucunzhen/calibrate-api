using System;
using CalibOperatorCLI_Example;

namespace FlowSmokeTests
{
    internal static class Program
    {
        public static int Main(string[] args)
        {
            string? root = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--repo" && i + 1 < args.Length)
                    root = args[++i];
            }

            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--halcon-coarse-fine")
                {
                    Console.WriteLine("=== HalconCoarseFineSmokeTest ===");
                    return HalconCoarseFineSmokeTest.Run(root);
                }

                if (args[i] == "--halcon-outline-mask")
                {
                    Console.WriteLine("=== HalconOutlineMaskSmokeTest ===");
                    return HalconOutlineMaskSmokeTest.Run(root);
                }

                if (args[i] == "--nested-flow-loop")
                {
                    Console.WriteLine("=== FlowNestedLoopSmokeTest ===");
                    return FlowNestedLoopSmokeTest.Run(root);
                }

                if (args[i] == "--image-transform")
                {
                    Console.WriteLine("=== CalibImageTransformSmokeTest ===");
                    return CalibImageTransformSmokeTest.Run();
                }

                if (args[i] == "--nine-point-sort")
                {
                    Console.WriteLine("=== NinePointPixelGridSortSmokeTest ===");
                    return NinePointPixelGridSortSmokeTest.Run();
                }

                if (args[i] == "--nine-point-match")
                {
                    Console.WriteLine("=== NinePointGridCorrespondenceMatcherSmokeTest ===");
                    return NinePointGridCorrespondenceMatcherSmokeTest.Run();
                }

                if (args[i] == "--offset-diag")
                {
                    Console.WriteLine("=== PolylineOffsetDiagSmokeTest ===");
                    return PolylineOffsetDiagSmokeTest.Run(root);
                }

                if (args[i] == "--offset-bar18")
                {
                    Console.WriteLine("=== OffsetBar18DiagSmokeTest ===");
                    return OffsetBar18DiagSmokeTest.Run(root);
                }

                if (args[i] == "--world-traj-offset")
                {
                    Console.WriteLine("=== WorldTrajectoryOffsetSmokeTest ===");
                    return WorldTrajectoryOffsetSmokeTest.Run();
                }

                if (args[i] == "--open-tip-inset")
                {
                    Console.WriteLine("=== OpenTipInsetSmokeTest ===");
                    return OpenTipInsetSmokeTest.Run();
                }

                if (args[i] == "--points-canvas")
                {
                    Console.WriteLine("=== PointsCanvasRendererSmokeTest ===");
                    return PointsCanvasRendererSmokeTest.Run();
                }

                if (args[i] == "--shape-load-correct-timing")
                {
                    Console.WriteLine("=== ShapePageLoadCorrectTimingSmokeTest ===");
                    return ShapePageLoadCorrectTimingSmokeTest.Run(root);
                }

                if (args[i] == "--round-pick-empty-flush")
                {
                    Console.WriteLine("=== RoundPickEmptyFlushSmokeTest ===");
                    return RoundPickEmptyFlushSmokeTest.Run(root);
                }

                if (args[i] == "--plc-state-context")
                {
                    Console.WriteLine("=== FlowPlcStateContextSmokeTest ===");
                    return FlowPlcStateContextSmokeTest.Run();
                }

                if (args[i] == "--plc-bulk-write")
                {
                    Console.WriteLine("=== FlowPlcBulkWriteSmokeTest ===");
                    return FlowPlcBulkWriteSmokeTest.Run();
                }
            }

            Console.WriteLine("=== FlowCalibrationSmokeTest ===");
            return FlowCalibrationSmokeTest.Run(root);
        }
    }
}
