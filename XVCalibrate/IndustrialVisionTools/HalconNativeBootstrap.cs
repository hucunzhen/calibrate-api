#if HALCON_ENABLED
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace CalibOperatorCLI_Example
{
    /// <summary>
    /// HALCON 原生库与环境预检：避免 HalconDotNet 与 halcon.dll 版本错配或无效 HALCONROOT 导致 SetSystem AccessViolation。
    /// </summary>
    internal static class HalconNativeBootstrap
    {
        private static int _done;
        private static string? _blockReason;

        public static string? BlockReason => _blockReason;

        public static bool IsBlocked => !string.IsNullOrEmpty(_blockReason);

        /// <summary>进程级环境与 DLL 预检；可重复调用，只执行一次。</summary>
        public static bool EnsureReady(out string? error)
        {
            if (System.Threading.Interlocked.Exchange(ref _done, 1) == 1)
            {
                error = _blockReason;
                return _blockReason == null;
            }

            try
            {
                SanitizeHalconRoot();
                if (!TryValidateManagedNativePair(out string? mismatch))
                {
                    _blockReason = mismatch;
                    error = _blockReason;
                    Log("ERROR", _blockReason!);
                    return false;
                }

                error = null;
                return true;
            }
            catch (Exception ex)
            {
                _blockReason = "HALCON 预检失败: " + ex.Message;
                error = _blockReason;
                Log("ERROR", _blockReason);
                return false;
            }
        }

        /// <summary>
        /// User/Machine 的 HALCONROOT 若指向不存在的安装（缺 bin），会令原生库初始化读空指针。
        /// 仅清理当前进程环境变量，不改系统设置。
        /// </summary>
        public static void SanitizeHalconRoot()
        {
            string? root = Environment.GetEnvironmentVariable("HALCONROOT");
            if (string.IsNullOrWhiteSpace(root))
                return;

            root = root.Trim().TrimEnd('\\', '/');
            string bin = Path.Combine(root, "bin");
            if (Directory.Exists(bin))
            {
                Log("INFO", $"HALCONROOT OK: {root}");
                return;
            }

            Log("WARN", $"HALCONROOT 无效（无 bin）: {root} — 已从本进程清除，请改 User/系统环境变量到真实安装目录");
            Environment.SetEnvironmentVariable("HALCONROOT", null);
            Environment.SetEnvironmentVariable("HALCONEXAMPLES", null);
            Environment.SetEnvironmentVariable("HALCONIMAGES", null);
        }

        private static bool TryValidateManagedNativePair(out string? error)
        {
            error = null;
            string baseDir = AppContext.BaseDirectory;
            string nativePath = Path.Combine(baseDir, "halcon.dll");
            if (!File.Exists(nativePath))
            {
                // 可能仍能从 PATH 加载；无法比对则放行，让后续托管异常暴露
                Log("WARN", "exe 目录无 halcon.dll；若 PATH 中有匹配版本可继续，否则后续 HALCON 调用会失败");
                return true;
            }

            if (!TryGetNativeRelease(nativePath, out int nativeYy, out int nativeMm, out string nativeVerText))
            {
                error =
                    $"无法读取 {nativePath} 的文件版本。请删除输出目录中损坏的 HALCON DLL，并重新生成（需本机安装匹配的 HALCON）。";
                return false;
            }

            if (!TryGetManagedRelease(out int managedYy, out int managedMm, out string managedVerText))
            {
                Log("WARN", "无法解析 HalconDotNet 版本，跳过与 halcon.dll 的比对");
                return true;
            }

            if (nativeYy != managedYy || nativeMm != managedMm)
            {
                error =
                    $"HALCON 版本不匹配：托管 HalconDotNet={managedVerText}（{managedYy}.{managedMm}），" +
                    $"原生 halcon.dll={nativeVerText}（{nativeYy}.{nativeMm}）。" +
                    "这会导致 SetSystem 等调用 AccessViolation。" +
                    "请删除 exe 目录下旧的 halcon*.dll，安装与 HalconDotNet 同版本的 HALCON，" +
                    "修正 HALCONROOT 后重新生成；或暂时不要使用 HALCON 功能。";
                return false;
            }

            Log("INFO", $"HALCON 版本一致: managed={managedVerText}, native={nativeVerText}");
            return true;
        }

        private static bool TryGetNativeRelease(string path, out int yy, out int mm, out string text)
        {
            yy = mm = 0;
            text = "";
            try
            {
                var info = FileVersionInfo.GetVersionInfo(path);
                text = info.FileVersion ?? info.ProductVersion ?? "";
                return TryParseHalconYyMm(text, out yy, out mm)
                       || TryParseHalconYyMm(info.ProductVersion, out yy, out mm);
            }
            catch
            {
                return false;
            }
        }

        private static bool TryGetManagedRelease(out int yy, out int mm, out string text)
        {
            yy = mm = 0;
            text = "";
            try
            {
                Assembly? asm = null;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    string name = a.GetName().Name ?? "";
                    if (name.Equals("HalconDotNet", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("MVTec.HalconDotNet", StringComparison.OrdinalIgnoreCase))
                    {
                        asm = a;
                        break;
                    }
                }

                if (asm == null)
                {
                    string p1 = Path.Combine(AppContext.BaseDirectory, "MVTec.HalconDotNet.dll");
                    string p2 = Path.Combine(AppContext.BaseDirectory, "HalconDotNet.dll");
                    string path = File.Exists(p1) ? p1 : p2;
                    if (!File.Exists(path))
                        return false;
                    var info = FileVersionInfo.GetVersionInfo(path);
                    text = info.ProductVersion ?? info.FileVersion ?? "";
                    return TryParseHalconYyMm(text, out yy, out mm)
                           || TryParseHalconYyMm(info.FileVersion, out yy, out mm);
                }

                Version? v = asm.GetName().Version;
                text = v?.ToString() ?? "";
                if (v != null && TryParseHalconYyMm(v.ToString(), out yy, out mm))
                    return true;

                string loc = asm.Location;
                if (!string.IsNullOrEmpty(loc) && File.Exists(loc))
                {
                    var info = FileVersionInfo.GetVersionInfo(loc);
                    text = info.ProductVersion ?? info.FileVersion ?? text;
                    return TryParseHalconYyMm(text, out yy, out mm)
                           || TryParseHalconYyMm(info.FileVersion, out yy, out mm);
                }

                return false;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 支持 20.11.1.0、25.11.x 与 NuGet 式 25110.0.0。
        /// </summary>
        internal static bool TryParseHalconYyMm(string? raw, out int yy, out int mm)
        {
            yy = mm = 0;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            string s = raw.Trim();
            int cut = s.IndexOfAny([' ', '+', '-']);
            if (cut > 0)
                s = s[..cut];

            string[] parts = s.Split('.', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || !int.TryParse(parts[0], out int a))
                return false;

            if (a >= 10000)
            {
                // 25110 → 25.11
                yy = a / 1000;
                mm = (a % 1000) / 10;
                return yy > 0 && mm > 0;
            }

            if (parts.Length >= 2 && int.TryParse(parts[1], out int b))
            {
                yy = a;
                mm = b;
                return yy > 0;
            }

            return false;
        }

        private static void Log(string level, string message)
        {
            string line = $"[HALCON] {message}";
            Debug.WriteLine(line);
            try { Console.WriteLine(line); } catch { /* WinExe */ }
            try
            {
                if (level.Equals("ERROR", StringComparison.OrdinalIgnoreCase))
                    AppRunLog.Error(line);
                else
                    AppRunLog.Info(line);
            }
            catch { /* 日志尚未 BeginSession 时忽略 */ }
        }
    }
}
#else
namespace CalibOperatorCLI_Example
{
    internal static class HalconNativeBootstrap
    {
        public static string? BlockReason => null;
        public static bool IsBlocked => false;
        public static bool EnsureReady(out string? error)
        {
            error = null;
            return true;
        }

        public static void SanitizeHalconRoot() { }
    }
}
#endif
