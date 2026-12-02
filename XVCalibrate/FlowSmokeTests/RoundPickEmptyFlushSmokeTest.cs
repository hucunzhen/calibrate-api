using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FlowSmokeTests
{
    /// <summary>
    /// Round-pick 0 轮仍走 LOOP-POST / PLC 通知：源码路径 + 配方连线冒烟。
    /// dotnet run --project XVCalibrate/FlowSmokeTests -- --round-pick-empty-flush
    /// </summary>
    internal static class RoundPickEmptyFlushSmokeTest
    {
        public static int Run(string? repoRoot = null)
        {
            repoRoot ??= FindRepoRoot();
            if (repoRoot == null)
            {
                Console.Error.WriteLine("FAIL: 未找到仓库根");
                return 1;
            }

            int fails = 0;
            string flowPage = Path.Combine(repoRoot, "XVCalibrate", "IndustrialVisionTools", "FlowPage.xaml.cs");
            string dialogCs = Path.Combine(repoRoot, "XVCalibrate", "IndustrialVisionTools", "FlowLoopRoundPickDialog.xaml.cs");
            string dialogXaml = Path.Combine(repoRoot, "XVCalibrate", "IndustrialVisionTools", "FlowLoopRoundPickDialog.xaml");
            string flowJson = Path.Combine(repoRoot, "flows", "20261123_2X8", "main.flow.json");

            fails += Check("FlowPage.xaml.cs 存在", () => File.Exists(flowPage));
            fails += Check("FlowLoopRoundPickDialog 存在", () => File.Exists(dialogCs) && File.Exists(dialogXaml));
            fails += Check("main.flow.json 存在", () => File.Exists(flowJson));
            if (fails > 0)
                return 1;

            string src = File.ReadAllText(flowPage);
            fails += Check(
                "含 FlushRoundPickEmptyLoopSinksAsync",
                () => src.Contains("FlushRoundPickEmptyLoopSinksAsync", StringComparison.Ordinal));
            fails += Check(
                "completedRounds==0 调用收尾 sink",
                () => Regex.IsMatch(
                    src,
                    @"if\s*\(\s*completedRounds\s*==\s*0\s*\)[\s\S]{0,800}?FlushRoundPickEmptyLoopSinksAsync",
                    RegexOptions.CultureInvariant));
            fails += Check(
                "收尾写 Out/Index/Count",
                () => src.Contains("loopNode.Outputs[\"Out\"] = true", StringComparison.Ordinal)
                      && src.Contains("loopNode.Outputs[\"Index\"] = 0", StringComparison.Ordinal)
                      && src.Contains("loopNode.Outputs[\"Count\"] = repeatCount", StringComparison.Ordinal));
            fails += Check(
                "收尾执行 flow_sink/points_sink",
                () => src.Contains("flow_sink\" or \"points_sink", StringComparison.Ordinal)
                      || src.Contains("\"flow_sink\" or \"points_sink\"", StringComparison.Ordinal));

            string hintCs = File.ReadAllText(dialogCs);
            string hintXaml = File.ReadAllText(dialogXaml);
            fails += Check(
                "弹窗文案提及循环后/PLC 通知",
                () => (hintCs.Contains("循环后", StringComparison.Ordinal)
                       || hintXaml.Contains("循环后", StringComparison.Ordinal))
                      && (hintCs.Contains("PLC", StringComparison.OrdinalIgnoreCase)
                          || hintXaml.Contains("PLC", StringComparison.OrdinalIgnoreCase)));

            using var doc = JsonDocument.Parse(File.ReadAllText(flowJson));
            var root = doc.RootElement;
            var nodes = root.GetProperty("Nodes").EnumerateArray()
                .Select(n => (
                    Id: n.GetProperty("Id").GetString()!,
                    TypeId: n.GetProperty("TypeId").GetString()!))
                .ToList();
            var conns = root.GetProperty("Connections").EnumerateArray()
                .Select(c => (
                    From: c.GetProperty("FromNodeId").GetString()!,
                    FromPort: c.GetProperty("FromPort").GetString()!,
                    To: c.GetProperty("ToNodeId").GetString()!,
                    ToPort: c.GetProperty("ToPort").GetString()!))
                .ToList();

            string? loopId = nodes.FirstOrDefault(n => n.TypeId == "flow_loop"
                && conns.Any(c => c.From == n.Id && c.FromPort == "Out"
                                  && nodes.Any(s => s.Id == c.To && s.TypeId == "flow_sink"))).Id;
            fails += Check("存在 Out→flow_sink 的 flow_loop", () => !string.IsNullOrEmpty(loopId));

            string? sinkId = conns
                .Where(c => c.From == loopId && c.FromPort == "Out" && c.ToPort == "In")
                .Select(c => c.To)
                .FirstOrDefault(id => nodes.Any(n => n.Id == id && n.TypeId == "flow_sink"));
            fails += Check("loop.Out → flow_sink.In", () => !string.IsNullOrEmpty(sinkId));

            bool sinkToPlc = conns.Any(c =>
                c.From == sinkId
                && c.FromPort == "Out"
                && c.ToPort == "After"
                && nodes.Any(n => n.Id == c.To && n.TypeId == "plc_set_weld_done_to_plc"));
            fails += Check("flow_sink.Out → plc_set_weld_done_to_plc.After", () => sinkToPlc);

            // 与 ComputePostLoopDeferredNodesCore 同规则：仅由 sink 供数的下游延后
            var postTypeById = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var n in nodes)
            {
                if (n.TypeId is "flow_sink" or "plc_set_weld_done_to_plc")
                    postTypeById[n.Id] = n.TypeId;
            }
            var deferred = new HashSet<string>(StringComparer.Ordinal);
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (var id in postTypeById.Keys)
                {
                    if (deferred.Contains(id))
                        continue;
                    var sources = conns
                        .Where(c => c.To == id && postTypeById.ContainsKey(c.From))
                        .Select(c => c.From)
                        .ToList();
                    if (sources.Count == 0)
                        continue;
                    if (sources.All(s =>
                            deferred.Contains(s)
                            || postTypeById[s] is "flow_sink" or "points_sink"))
                    {
                        deferred.Add(id);
                        changed = true;
                    }
                }
            }

            string? plcId = nodes.FirstOrDefault(n => n.TypeId == "plc_set_weld_done_to_plc").Id;
            fails += Check(
                "plc_set 归入循环延后（LOOP-POST）",
                () => plcId != null && deferred.Contains(plcId));

            if (fails == 0)
                Console.WriteLine("PASS: RoundPick 0 轮收尾 → sink → LOOP-POST(plc_set) 路径已就位");
            else
                Console.Error.WriteLine($"FAIL: RoundPickEmptyFlushSmokeTest {fails} 项未通过");
            return fails == 0 ? 0 : 1;
        }

        private static int Check(string name, Func<bool> pred)
        {
            try
            {
                if (pred())
                {
                    Console.WriteLine($"  OK  {name}");
                    return 0;
                }

                Console.Error.WriteLine($"  FAIL {name}");
                return 1;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"  FAIL {name}: {ex.Message}");
                return 1;
            }
        }

        private static string? FindRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10; i++)
            {
                if (File.Exists(Path.Combine(dir, "XVCalibrate", "IndustrialVisionTools", "IndustrialVisionTools.csproj")))
                    return dir;
                string? parent = Directory.GetParent(dir)?.FullName;
                if (parent == null)
                    break;
                dir = parent;
            }

            dir = Directory.GetCurrentDirectory();
            for (int i = 0; i < 8; i++)
            {
                if (File.Exists(Path.Combine(dir, "XVCalibrate", "IndustrialVisionTools", "IndustrialVisionTools.csproj")))
                    return dir;
                string? parent = Directory.GetParent(dir)?.FullName;
                if (parent == null)
                    break;
                dir = parent;
            }

            return null;
        }
    }
}
