#if HALCON_ENABLED
using System;
using System.Threading;
using HalconDotNet;

namespace CalibOperatorCLI_Example
{
    /// <summary>
    /// 进程级 HALCON 多线程与全局算子串行门闩。
    /// 所有 HalconDotNet 调用须经 <see cref="RunExclusive"/>（通常由 <see cref="HalconComputeRunner"/> 调用）。
    /// </summary>
    internal static class HalconRuntimeSettings
    {
        private static int _applyState;
        private static int _configuredThreadNum = 1;
        private static int _effectiveThreadNum = 1;
        private static bool _parallelizeOperators;
        private static bool _configuredParallelizeOperators;

        private static readonly object OperatorGate = new();

        [ThreadStatic]
        private static int _operatorGateDepth;

        /// <summary>
        /// 当前线程是否已在 <see cref="RunExclusive"/> 门闩内。
        /// <see cref="HalconComputeRunner"/> 据此避免再 <c>Task.Run</c>+同步等待造成跨线程死锁。
        /// </summary>
        public static bool IsInsideOperatorGate => _operatorGateDepth > 0;

        /// <summary>最近一次 ParallelFind 作用域内实际使用的 thread_num（便于日志核对）。</summary>
        public static int LastParallelFindThreadNum { get; private set; }

        public static bool LastParallelFindParallelize { get; private set; }

        public static int ConfiguredThreadNum => _configuredThreadNum;

        public static int EffectiveThreadNum => _effectiveThreadNum;

        public static bool ParallelizeOperators => _parallelizeOperators;

        public static bool IsApplied => Volatile.Read(ref _applyState) == 2;

        /// <summary>预检失败（版本错配等）后为 true；此时勿再调入原生 SetSystem。</summary>
        public static bool IsBlocked => Volatile.Read(ref _applyState) == 3;

        public static string? BlockReason { get; private set; }

        public static T RunExclusive<T>(Func<T> work, HalconThreadPolicy policy = HalconThreadPolicy.Geometry)
        {
            EnsureApplied();
            ArgumentNullException.ThrowIfNull(work);

            lock (OperatorGate)
            {
                _operatorGateDepth++;
                try
                {
                    return RunInPolicyScope(policy, work);
                }
                finally
                {
                    _operatorGateDepth--;
                }
            }
        }

        public static void RunExclusive(Action work, HalconThreadPolicy policy = HalconThreadPolicy.Geometry) =>
            RunExclusive(() =>
            {
                work();
                return 0;
            }, policy);

        public static T RunGeometrySafe<T>(Func<T> work)
        {
            EnsureApplied();
            if (_configuredThreadNum <= 1 && !_configuredParallelizeOperators)
                return work();

            if (_operatorGateDepth > 0)
                return RunInPolicyScope(HalconThreadPolicy.Geometry, work);

            return RunExclusive(work, HalconThreadPolicy.Geometry);
        }

        public static void RunGeometrySafe(Action work) =>
            RunGeometrySafe(() =>
            {
                work();
                return 0;
            });

        public static T RunSingleThreadedIfNeeded<T>(Func<T> work) => RunGeometrySafe(work);

        public static void RunSingleThreadedIfNeeded(Action work) => RunGeometrySafe(work);

        private static T RunInPolicyScope<T>(HalconThreadPolicy policy, Func<T> work)
        {
            int restoreThreads = _effectiveThreadNum;
            bool restoreParallel = _parallelizeOperators;

            int targetThreads = policy == HalconThreadPolicy.ParallelFind
                ? Math.Max(1, _configuredThreadNum)
                : 1;
            bool targetParallel = policy == HalconThreadPolicy.ParallelFind
                ? ResolveParallelFindParallelize()
                : false;

            try
            {
                ApplyExecutionContext(targetThreads, targetParallel, setTspThreadNum: policy == HalconThreadPolicy.ParallelFind);

                if (policy == HalconThreadPolicy.ParallelFind)
                {
                    LastParallelFindThreadNum = targetThreads;
                    LastParallelFindParallelize = targetParallel;
                    TracePolicyScope("ParallelFind", targetThreads, targetParallel);
                }

                return work();
            }
            finally
            {
                ApplyExecutionContext(restoreThreads, restoreParallel, setTspThreadNum: false);
                ResetTspThreadNum();
            }
        }

        /// <summary>
        /// ParallelFind 时默认开启 <c>parallelize_operators</c>（Find 类算子需要）；
        /// 可用 <c>XV_HALCON_PARALLELIZE=false</c> 全局关闭。
        /// </summary>
        private static bool ResolveParallelFindParallelize()
        {
            if (!_configuredParallelizeOperators)
            {
                string? raw = Environment.GetEnvironmentVariable("XV_HALCON_PARALLELIZE");
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    raw = raw.Trim();
                    return raw is not ("0" or "false" or "off" or "no");
                }

                return true;
            }

            return true;
        }

        private static void ApplyExecutionContext(int threadNum, bool parallelize, bool setTspThreadNum)
        {
            threadNum = Math.Max(1, threadNum);
            if (_effectiveThreadNum != threadNum)
            {
                HOperatorSet.SetSystem("thread_num", threadNum);
                _effectiveThreadNum = threadNum;
            }

            string parallelizeStr = parallelize ? "true" : "false";
            if (_parallelizeOperators != parallelize)
            {
                HOperatorSet.SetSystem("parallelize_operators", parallelizeStr);
                _parallelizeOperators = parallelize;
            }

            if (setTspThreadNum)
                HOperatorSet.SetSystem("tsp_thread_num", threadNum);
        }

        private static void ResetTspThreadNum()
        {
            try { HOperatorSet.SetSystem("tsp_thread_num", "default"); }
            catch { /* 旧版 HALCON 忽略 */ }
        }

        /// <summary>
        /// 应用 thread_num 等全局设置。预检失败时抛托管异常（避免再进原生导致 AccessViolation）。
        /// 启动阶段请用 <see cref="TryEnsureApplied"/>。
        /// </summary>
        public static void EnsureApplied()
        {
            if (!TryEnsureApplied(out string? error) && !string.IsNullOrEmpty(error))
                throw new InvalidOperationException(error);
        }

        public static bool TryEnsureApplied(out string? error)
        {
            error = null;
            int state = Volatile.Read(ref _applyState);
            if (state == 2)
                return true;
            if (state == 3)
            {
                error = BlockReason ?? "HALCON 运行时已禁用（预检失败）";
                return false;
            }

            if (Interlocked.CompareExchange(ref _applyState, 1, 0) != 0)
            {
                while (true)
                {
                    state = Volatile.Read(ref _applyState);
                    if (state == 1)
                    {
                        Thread.Sleep(0);
                        continue;
                    }

                    if (state == 2)
                        return true;
                    error = BlockReason ?? "HALCON 运行时已禁用（预检失败）";
                    return false;
                }
            }

            try
            {
                if (!HalconNativeBootstrap.EnsureReady(out string? bootErr))
                {
                    BlockReason = bootErr;
                    error = bootErr;
                    Volatile.Write(ref _applyState, 3);
                    return false;
                }

                int threads = ResolveThreadNum();
                bool parallelize = ResolveParallelizeOperators();

                // 先读 version 做一次轻量初始化；失败则不要继续 SetSystem
                try
                {
                    HOperatorSet.GetSystem("version", out HTuple version);
                    System.Diagnostics.Debug.WriteLine($"[HALCON] version={version}");
                }
                catch (Exception warmEx)
                {
                    BlockReason =
                        "HALCON 无法初始化（GetSystem version 失败）: " + warmEx.Message
                        + "。请检查 license、HALCONROOT 与 exe 目录下 halcon.dll 是否与 HalconDotNet 同版本。";
                    error = BlockReason;
                    Volatile.Write(ref _applyState, 3);
                    System.Diagnostics.Debug.WriteLine($"[HALCON] warm-up failed: {warmEx.Message}");
                    return false;
                }

                HOperatorSet.SetSystem("thread_num", threads);
                HOperatorSet.SetSystem("parallelize_operators", parallelize ? "true" : "false");

                _configuredThreadNum = threads;
                _effectiveThreadNum = threads;
                _parallelizeOperators = parallelize;
                _configuredParallelizeOperators = parallelize;
                Volatile.Write(ref _applyState, 2);
                TraceApplied(threads, parallelize);
                return true;
            }
            catch (Exception ex)
            {
                BlockReason = "HALCON SetSystem 失败: " + ex.Message;
                error = BlockReason;
                Volatile.Write(ref _applyState, 3);
                System.Diagnostics.Debug.WriteLine($"[HALCON] SetSystem(thread_num) failed: {ex.Message}");
                return false;
            }
        }

        private static int ResolveThreadNum()
        {
            string? raw = Environment.GetEnvironmentVariable("XV_HALCON_THREAD_NUM");
            if (!string.IsNullOrWhiteSpace(raw)
                && int.TryParse(raw.Trim(), out int n))
            {
                if (n <= 0)
                    return Math.Max(1, Environment.ProcessorCount);
                return n;
            }

            return Math.Max(1, Environment.ProcessorCount);
        }

        private static bool ResolveParallelizeOperators()
        {
            string? raw = Environment.GetEnvironmentVariable("XV_HALCON_PARALLELIZE");
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            raw = raw.Trim();
            return raw is not ("0" or "false" or "off" or "no");
        }

        private static void TraceApplied(int threads, bool parallelize)
        {
            string msg =
                $"[HALCON] 内部多线程: thread_num={threads}, parallelize_operators={parallelize} " +
                $"(ParallelFind 作用域内默认 parallelize=true+tsp_thread_num)";
            System.Diagnostics.Debug.WriteLine(msg);
            try { Console.WriteLine(msg); }
            catch { /* WinExe 无控制台时忽略 */ }
        }

        private static void TracePolicyScope(string scope, int threads, bool parallelize)
        {
            if (!IsTraceEnabled())
                return;

            string msg = $"[HALCON] {scope}: thread_num={threads}, parallelize_operators={parallelize}, tsp_thread_num={threads}";
            System.Diagnostics.Debug.WriteLine(msg);
            try { Console.WriteLine(msg); }
            catch { /* ignore */ }
        }

        public static bool IsTraceEnabled()
        {
            string? raw = Environment.GetEnvironmentVariable("XV_HALCON_TRACE");
            return !string.IsNullOrWhiteSpace(raw)
                && raw.Trim() is not ("0" or "false" or "off" or "no");
        }
    }
}
#else
namespace CalibOperatorCLI_Example
{
    internal static class HalconRuntimeSettings
    {
        public static int LastParallelFindThreadNum => 1;
        public static bool LastParallelFindParallelize => false;
        public static int ConfiguredThreadNum => 1;
        public static int EffectiveThreadNum => 1;
        public static bool ParallelizeOperators => false;
        public static bool IsApplied => false;
        public static bool IsBlocked => false;
        public static string? BlockReason => null;
        public static bool IsInsideOperatorGate => false;
        public static bool IsTraceEnabled() => false;
        public static void EnsureApplied() { }
        public static bool TryEnsureApplied(out string? error)
        {
            error = null;
            return true;
        }
        public static T RunExclusive<T>(Func<T> work, HalconThreadPolicy policy = HalconThreadPolicy.Geometry) => work();
        public static void RunExclusive(Action work, HalconThreadPolicy policy = HalconThreadPolicy.Geometry) => work();
        public static T RunGeometrySafe<T>(Func<T> work) => work();
        public static void RunGeometrySafe(Action work) => work();
        public static T RunSingleThreadedIfNeeded<T>(Func<T> work) => work();
        public static void RunSingleThreadedIfNeeded(Action work) => work();
    }
}
#endif
