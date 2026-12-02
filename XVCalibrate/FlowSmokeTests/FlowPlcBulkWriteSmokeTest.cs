using System;
using CalibOperatorCLI_Example;

namespace FlowSmokeTests
{
  internal static class FlowPlcBulkWriteSmokeTest
    {
        public static int Run()
        {
            int fails = 0;
            fails += Check("多行解析", () =>
            {
                var rows = FlowPlcBulkWriteHelper.ParseWritesTable(
                    "D800=3\nint32:D900=50000\nfloat:D100=1.5\nD801L=1\n#注释\nD802=0");
                return rows.Count == 5
                    && rows[0].Address == "D800"
                    && rows[0].Kind == FlowPlcWriteValueKind.Int16
                    && rows[1].Kind == FlowPlcWriteValueKind.Int32
                    && rows[2].Kind == FlowPlcWriteValueKind.Float32
                    && rows[3].Kind == FlowPlcWriteValueKind.Bit
                    && rows[4].BitValue == false;
            });
            fails += Check("分号分隔", () =>
            {
                var rows = FlowPlcBulkWriteHelper.ParseWritesTable("D10=1;D11:2");
                return rows.Count == 2;
            });
            fails += Check("空表失败", () =>
            {
                try
                {
                    FlowPlcBulkWriteHelper.ParseWritesTable("   ");
                    return false;
                }
                catch (InvalidOperationException)
                {
                    return true;
                }
            });
            return fails;
        }

        private static int Check(string name, Func<bool> pred)
        {
            try
            {
                if (pred())
                    return 0;
                Console.Error.WriteLine($"FAIL: {name}");
                return 1;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"FAIL: {name} — {ex.Message}");
                return 1;
            }
        }
    }
}