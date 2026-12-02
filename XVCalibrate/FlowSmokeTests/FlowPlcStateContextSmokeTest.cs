using System;
using System.Linq;
using CalibOperatorCLI_Example;

namespace FlowSmokeTests
{
    /// <summary>
    /// PLC 状态上下文：空=不限、解析、门控、转移表。
    /// dotnet run --project XVCalibrate/FlowSmokeTests -- --plc-state-context
    /// </summary>
    internal static class FlowPlcStateContextSmokeTest
    {
        public static int Run()
        {
            int fails = 0;

            var ctx = new FlowPlcStateContext();
            fails += Check("默认初态 Disconnected", () => ctx.State == PlcFlowState.Disconnected);

            ctx.Set(PlcFlowState.Connected, "t");
            fails += Check("Set Connected", () => ctx.State == PlcFlowState.Connected && ctx.Detail == "t");
            ctx.ResetToDefault();
            fails += Check("ResetToDefault", () => ctx.State == PlcFlowState.Disconnected && ctx.Detail == null);

            ctx.Set(PlcFlowState.HostNotified);
            fails += Check(
                "Derive 焊完优先于已通知",
                () => FlowPlcStateContext.Derive(new FlowPlcStateContext.HandshakeSnapshot
                {
                    Connected = true,
                    SegmentCount = 3,
                    PouEnable = true,
                    WeldDone = true,
                    HostNotified = true
                }) == PlcFlowState.WeldDone);
            fails += Check(
                "Derive D804→HostNotified",
                () => FlowPlcStateContext.Derive(new FlowPlcStateContext.HandshakeSnapshot
                {
                    Connected = true,
                    HostNotified = true
                }) == PlcFlowState.HostNotified);
            fails += Check(
                "Derive D801→WaitingWeld",
                () => FlowPlcStateContext.Derive(new FlowPlcStateContext.HandshakeSnapshot
                {
                    Connected = true,
                    SegmentCount = 2,
                    PouEnable = true
                }) == PlcFlowState.WaitingWeld);
            fails += Check(
                "Derive D800→TrajectorySent",
                () => FlowPlcStateContext.Derive(new FlowPlcStateContext.HandshakeSnapshot
                {
                    Connected = true,
                    SegmentCount = 4
                }) == PlcFlowState.TrajectorySent);
            fails += Check(
                "Derive 已连接空闲",
                () => FlowPlcStateContext.Derive(new FlowPlcStateContext.HandshakeSnapshot
                {
                    Connected = true
                }) == PlcFlowState.Connected);
            fails += Check(
                "Derive 未连接",
                () => FlowPlcStateContext.Derive(default) == PlcFlowState.Disconnected);

            var empty = FlowPlcStateContext.ParseAcceptedStates("");
            fails += Check("空串解析为空集", () => empty.Count == 0);
            fails += Check("空集不门控", () => FlowPlcStateContext.IsAccepted(PlcFlowState.Fault, empty));

            var parsed = FlowPlcStateContext.ParseAcceptedStates("Connected, HostNotified;weldDone");
            fails += Check(
                "解析多选",
                () => parsed.SetEquals(new[]
                {
                    PlcFlowState.Connected,
                    PlcFlowState.HostNotified,
                    PlcFlowState.WeldDone
                }));

            fails += Check(
                "门控拒绝",
                () => !FlowPlcStateContext.IsAccepted(PlcFlowState.Disconnected, parsed));
            fails += Check(
                "门控通过",
                () => FlowPlcStateContext.IsAccepted(PlcFlowState.Connected, parsed));

            string ser = FlowPlcStateContext.SerializeAcceptedStates(parsed);
            var roundTrip = FlowPlcStateContext.ParseAcceptedStates(ser);
            fails += Check("序列化往返", () => roundTrip.SetEquals(parsed));

            fails += Check(
                "摘要不限制",
                () => FlowPlcStateContext.FormatAcceptedSummary(Array.Empty<PlcFlowState>()) == "（不限制）");

            var edges = FlowPlcStateContext.CanonicalTransitions;
            fails += Check("转移表含主链", () =>
                edges.Any(e => e.From == PlcFlowState.Disconnected && e.To == PlcFlowState.Connected)
                && edges.Any(e => e.From == PlcFlowState.Connected && e.To == PlcFlowState.TrajectorySent)
                && edges.Any(e => e.From == PlcFlowState.TrajectorySent && e.To == PlcFlowState.WaitingWeld)
                && edges.Any(e => e.From == PlcFlowState.WaitingWeld && e.To == PlcFlowState.WeldDone)
                && edges.Any(e => e.From == PlcFlowState.WeldDone && e.To == PlcFlowState.HostNotified)
                && edges.Any(e => e.From == PlcFlowState.HostNotified && e.To == PlcFlowState.Connected));

            fails += Check(
                "常量名 acceptedPlcStates",
                () => FlowPlcStateContext.AcceptedStatesParamName == "acceptedPlcStates");

            fails += Check("TryResolveReset 空 when 总是匹配", () =>
            {
                bool ok = FlowPlcStateContext.TryResolveReset(
                    PlcFlowState.Fault, "", "Connected",
                    out var to, out bool matched, out _);
                return ok && matched && to == PlcFlowState.Connected;
            });
            fails += Check("TryResolveReset when 命中", () =>
            {
                bool ok = FlowPlcStateContext.TryResolveReset(
                    PlcFlowState.HostNotified, "HostNotified,WeldDone", "Disconnected",
                    out var to, out bool matched, out _);
                return ok && matched && to == PlcFlowState.Disconnected;
            });
            fails += Check("TryResolveReset when 未命中", () =>
            {
                bool ok = FlowPlcStateContext.TryResolveReset(
                    PlcFlowState.Connected, "HostNotified", "Disconnected",
                    out _, out bool matched, out _);
                return ok && !matched;
            });
            fails += Check("TryResolveReset 非法 toState", () =>
                !FlowPlcStateContext.TryResolveReset(
                    PlcFlowState.Connected, "", "NotAState",
                    out _, out _, out string err) && err.Length > 0);

            if (fails == 0)
                Console.WriteLine("PASS: FlowPlcStateContextSmokeTest");
            else
                Console.Error.WriteLine($"FAIL: FlowPlcStateContextSmokeTest {fails} 项");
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
    }
}
