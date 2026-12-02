using System;
using System.Collections.Generic;
using System.Linq;

namespace CalibOperatorCLI_Example
{
    /// <summary>流程运行期 PLC 握手状态（由 PLC 算子推进，节点可门控）。</summary>
    public enum PlcFlowState
    {
        Disconnected = 0,
        Connected = 1,
        TrajectorySent = 2,
        WaitingWeld = 3,
        WeldDone = 4,
        HostNotified = 5,
        Fault = 6
    }

    /// <summary>
    /// 单次 Run 作用域内的 PLC 状态上下文。默认 <see cref="PlcFlowState.Disconnected"/>。
    /// </summary>
    public sealed class FlowPlcStateContext
    {
        public const string AcceptedStatesParamName = "acceptedPlcStates";

        public PlcFlowState State { get; private set; } = PlcFlowState.Disconnected;
        public string? Detail { get; private set; }

        public void ResetToDefault()
        {
            State = PlcFlowState.Disconnected;
            Detail = null;
        }

        public FlowPlcStateContext Clone() => new()
        {
            State = State,
            Detail = Detail
        };

        public void Set(PlcFlowState state, string? detail = null)
        {
            State = state;
            Detail = detail;
        }

        /// <summary>由 PLC 读回的握手量推导流程状态。不在算子里直接改写。</summary>
        public readonly struct HandshakeSnapshot
        {
            public bool Connected { get; init; }
            public int SegmentCount { get; init; }
            public bool PouEnable { get; init; }
            public bool WeldDone { get; init; }
            public bool HostNotified { get; init; }
        }

        /// <summary>
        /// 优先级：未连接 → 焊完 D803 → 已通知 D804 → POU D801 → 段数 D800&gt;0 → 已连接。
        /// 通信失败由调用方记为 Fault，不在此推导。
        /// </summary>
        public static PlcFlowState Derive(HandshakeSnapshot snap)
        {
            if (!snap.Connected)
                return PlcFlowState.Disconnected;
            if (snap.WeldDone)
                return PlcFlowState.WeldDone;
            if (snap.HostNotified)
                return PlcFlowState.HostNotified;
            if (snap.PouEnable)
                return PlcFlowState.WaitingWeld;
            if (snap.SegmentCount > 0)
                return PlcFlowState.TrajectorySent;
            return PlcFlowState.Connected;
        }

        public static string FormatAcceptedSummary(IReadOnlyCollection<PlcFlowState>? accepted)
        {
            if (accepted == null || accepted.Count == 0)
                return "（不限制）";
            return string.Join(", ", accepted.Select(s => s.ToString()));
        }

        /// <summary>空 / 空白 = 不限制。逗号或分号分隔枚举名。</summary>
        public static HashSet<PlcFlowState> ParseAcceptedStates(string? raw)
        {
            var set = new HashSet<PlcFlowState>();
            if (string.IsNullOrWhiteSpace(raw))
                return set;

            foreach (string part in raw.Split(new[] { ',', ';', '|', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string token = part.Trim();
                if (token.Length == 0)
                    continue;
                if (Enum.TryParse(token, ignoreCase: true, out PlcFlowState st))
                    set.Add(st);
            }

            return set;
        }

        public static string SerializeAcceptedStates(IEnumerable<PlcFlowState>? states)
        {
            if (states == null)
                return "";
            return string.Join(",", states.Distinct().OrderBy(s => (int)s));
        }

        /// <summary>空集合表示不门控，恒为 true。</summary>
        public static bool IsAccepted(PlcFlowState current, IReadOnlyCollection<PlcFlowState> accepted)
        {
            if (accepted == null || accepted.Count == 0)
                return true;
            return accepted.Contains(current);
        }

        public static IReadOnlyList<(PlcFlowState From, PlcFlowState To)> CanonicalTransitions { get; } =
            new (PlcFlowState, PlcFlowState)[]
            {
                (PlcFlowState.Disconnected, PlcFlowState.Connected),
                (PlcFlowState.Connected, PlcFlowState.TrajectorySent),
                (PlcFlowState.TrajectorySent, PlcFlowState.WaitingWeld),
                (PlcFlowState.WaitingWeld, PlcFlowState.WeldDone),
                (PlcFlowState.WeldDone, PlcFlowState.HostNotified),
                (PlcFlowState.HostNotified, PlcFlowState.Connected),
            };

        public static string DisplayName(PlcFlowState state) => state switch
        {
            PlcFlowState.Disconnected => "未连接",
            PlcFlowState.Connected => "已连接",
            PlcFlowState.TrajectorySent => "轨迹已下发",
            PlcFlowState.WaitingWeld => "等待焊接",
            PlcFlowState.WeldDone => "焊接完成",
            PlcFlowState.HostNotified => "已通知PLC",
            PlcFlowState.Fault => "故障",
            _ => state.ToString()
        };

        public static IReadOnlyList<string> AllStateNames { get; } =
            Enum.GetNames(typeof(PlcFlowState)).ToList();

        /// <summary>
        /// 算子「PLC重置流程状态」：whenStates 为空则总是写入 toState；
        /// 否则仅当 current ∈ whenStates 时写入。不匹配时 skip=true 表示跳过，否则应拒绝。
        /// </summary>
        public static bool TryResolveReset(
            PlcFlowState current,
            string? whenStatesRaw,
            string? toStateRaw,
            out PlcFlowState toState,
            out bool matched,
            out string error)
        {
            toState = PlcFlowState.Disconnected;
            matched = false;
            error = "";

            string toRaw = (toStateRaw ?? "").Trim();
            if (string.IsNullOrEmpty(toRaw))
                toRaw = nameof(PlcFlowState.Disconnected);
            if (!Enum.TryParse(toRaw, ignoreCase: true, out toState))
            {
                error = $"无效目标状态 toState={toStateRaw}";
                return false;
            }

            var when = ParseAcceptedStates(whenStatesRaw);
            if (when.Count == 0)
            {
                matched = true;
                return true;
            }

            matched = when.Contains(current);
            return true;
        }
    }
}
