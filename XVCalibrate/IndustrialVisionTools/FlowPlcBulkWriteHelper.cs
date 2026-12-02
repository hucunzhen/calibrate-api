using System;
using System.Collections.Generic;
using System.Globalization;
using HslCommunication.Profinet.XINJE;

namespace CalibOperatorCLI_Example
{
    internal enum FlowPlcWriteValueKind
    {
        Auto,
        Bit,
        Int16,
        UInt16,
        Int32,
        Float32
    }

    internal readonly struct FlowPlcWriteEntry
    {
        public string Address { get; init; }
        public FlowPlcWriteValueKind Kind { get; init; }
        public double NumericValue { get; init; }

        public bool BitValue => NumericValue >= 0.5;
    }

    /// <summary>解析流程算子「PLC 批量写寄存器」的 writes 表，并执行写入。</summary>
    internal static class FlowPlcBulkWriteHelper
    {
        public static List<FlowPlcWriteEntry> ParseWritesTable(string? raw)
        {
            var list = new List<FlowPlcWriteEntry>();
            if (string.IsNullOrWhiteSpace(raw))
                return list;

            string[] lines = raw.Split(new[] { '\r', '\n', ';', '|' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string lineRaw in lines)
            {
                string line = lineRaw.Trim();
                if (line.Length == 0)
                    continue;
                if (line.StartsWith("#", StringComparison.Ordinal)
                    || line.StartsWith("//", StringComparison.Ordinal))
                    continue;

                FlowPlcWriteEntry entry = ParseOneLine(line);
                list.Add(entry);
            }

            if (list.Count == 0)
                throw new InvalidOperationException("PLC 批量写: writes 为空或未解析到有效行");
            return list;
        }

        private static FlowPlcWriteEntry ParseOneLine(string line)
        {
            FlowPlcWriteValueKind kind = FlowPlcWriteValueKind.Auto;
            string addrPart;
            string valPart;

            int colon = line.IndexOf(':');
            if (colon > 0)
            {
                string head = line[..colon].Trim();
                if (TryParseKindPrefix(head, out FlowPlcWriteValueKind k))
                {
                    kind = k;
                    string rest = line[(colon + 1)..].Trim();
                    SplitAddressValue(rest, out addrPart, out valPart);
                }
                else
                    SplitAddressValue(line, out addrPart, out valPart);
            }
            else
                SplitAddressValue(line, out addrPart, out valPart);

            if (string.IsNullOrWhiteSpace(addrPart))
                throw new InvalidOperationException($"PLC 批量写: 缺少地址 — «{line}»");
            if (string.IsNullOrWhiteSpace(valPart))
                throw new InvalidOperationException($"PLC 批量写: 缺少值 — «{line}»");

            if (!TryParseDouble(valPart, out double num))
                throw new InvalidOperationException($"PLC 批量写: 无法解析数值 «{valPart}» — «{line}»");

            string addr = addrPart.Trim();
            if (kind == FlowPlcWriteValueKind.Auto)
                kind = InferKind(addr, num);

            return new FlowPlcWriteEntry { Address = addr, Kind = kind, NumericValue = num };
        }

        private static void SplitAddressValue(string line, out string addr, out string val)
        {
            int eq = line.IndexOf('=');
            if (eq < 0)
                eq = line.IndexOf(':');
            if (eq < 0)
                throw new InvalidOperationException($"PLC 批量写: 须为 地址=值 或 地址:值 — «{line}»");
            addr = line[..eq].Trim();
            val = line[(eq + 1)..].Trim();
        }

        private static bool TryParseKindPrefix(string head, out FlowPlcWriteValueKind kind)
        {
            kind = FlowPlcWriteValueKind.Auto;
            string h = head.Trim().ToLowerInvariant();
            return h switch
            {
                "bit" or "bool" or "b" => Assign(FlowPlcWriteValueKind.Bit, out kind),
                "int16" or "i16" or "short" => Assign(FlowPlcWriteValueKind.Int16, out kind),
                "uint16" or "u16" or "word" => Assign(FlowPlcWriteValueKind.UInt16, out kind),
                "int32" or "i32" or "int" or "dint" => Assign(FlowPlcWriteValueKind.Int32, out kind),
                "float" or "f32" or "real" => Assign(FlowPlcWriteValueKind.Float32, out kind),
                _ => false
            };
        }

        private static bool Assign(FlowPlcWriteValueKind k, out FlowPlcWriteValueKind kind)
        {
            kind = k;
            return true;
        }

        private static FlowPlcWriteValueKind InferKind(string address, double num)
        {
            string a = address.Trim().ToUpperInvariant();
            if (a.EndsWith("L", StringComparison.Ordinal) || a.EndsWith("H", StringComparison.Ordinal))
                return FlowPlcWriteValueKind.Bit;
            if (Math.Abs(num - Math.Round(num)) > 1e-9)
                return FlowPlcWriteValueKind.Float32;
            if (num < short.MinValue || num > short.MaxValue)
                return FlowPlcWriteValueKind.Int32;
            if (num < 0)
                return FlowPlcWriteValueKind.Int16;
            if (num > ushort.MaxValue)
                return FlowPlcWriteValueKind.Int32;
            return FlowPlcWriteValueKind.Int16;
        }

        public static void WriteAll(XinJETcpNet plc, IReadOnlyList<FlowPlcWriteEntry> entries)
        {
            if (plc == null)
                throw new ArgumentNullException(nameof(plc));
            foreach (var e in entries)
                WriteOne(plc, e);
        }

        public static void WriteOne(XinJETcpNet plc, FlowPlcWriteEntry entry)
        {
            switch (entry.Kind)
            {
                case FlowPlcWriteValueKind.Bit:
                    WritePlcBit(plc, entry.Address, 0, entry.BitValue);
                    return;
                case FlowPlcWriteValueKind.Float32:
                {
                    string word = NormalizeFlowDWordAddress(entry.Address);
                    var wr = plc.Write(word, (float)entry.NumericValue);
                    if (!wr.IsSuccess)
                        throw new InvalidOperationException($"PLC 写浮点失败({entry.Address}): {wr.Message}");
                    return;
                }
                case FlowPlcWriteValueKind.Int32:
                {
                    string word = NormalizeFlowDWordAddress(entry.Address);
                    var wr = plc.Write(word, (int)Math.Round(entry.NumericValue));
                    if (!wr.IsSuccess)
                        throw new InvalidOperationException($"PLC 写 Int32 失败({entry.Address}): {wr.Message}");
                    return;
                }
                case FlowPlcWriteValueKind.UInt16:
                {
                    string word = NormalizeFlowDWordAddress(entry.Address);
                    int u = (int)Math.Round(entry.NumericValue);
                    if (u < 0 || u > ushort.MaxValue)
                        throw new InvalidOperationException($"PLC 写 UInt16 越界({entry.Address}): {u}");
                    var wr = plc.Write(word, (ushort)u);
                    if (!wr.IsSuccess)
                        throw new InvalidOperationException($"PLC 写 UInt16 失败({entry.Address}): {wr.Message}");
                    return;
                }
                case FlowPlcWriteValueKind.Int16:
                default:
                {
                    string word = NormalizeFlowDWordAddress(entry.Address);
                    int v = (int)Math.Round(entry.NumericValue);
                    if (v < short.MinValue || v > short.MaxValue)
                        throw new InvalidOperationException($"PLC 写 Int16 越界({entry.Address}): {v}");
                    var wr = plc.Write(word, (short)v);
                    if (!wr.IsSuccess)
                        throw new InvalidOperationException($"PLC 写 Int16 失败({entry.Address}): {wr.Message}");
                    return;
                }
            }
        }

        public static string FormatSummaryLine(FlowPlcWriteEntry e)
        {
            string kind = e.Kind switch
            {
                FlowPlcWriteValueKind.Bit => e.BitValue ? "1" : "0",
                FlowPlcWriteValueKind.Float32 => e.NumericValue.ToString("G", CultureInfo.InvariantCulture),
                _ => Math.Round(e.NumericValue).ToString(CultureInfo.InvariantCulture)
            };
            return $"{e.Address}={kind}";
        }

        private static void WritePlcBit(XinJETcpNet plc, string xinjeAddr, int bitIndex, bool set)
        {
            string word = PlcXinjeHelper.NormalizeWordAddress(xinjeAddr, out int wordBitOffset);
            int finalBit = bitIndex + wordBitOffset;

            var readResult = plc.ReadUInt16(word);
            if (!readResult.IsSuccess)
                throw new InvalidOperationException($"PLC 读位失败({xinjeAddr}): {readResult.Message}");

            ushort val = readResult.Content;
            if (set)
                val |= (ushort)(1 << finalBit);
            else
                val &= (ushort)~(1 << finalBit);

            var writeResult = plc.Write(word, val);
            if (!writeResult.IsSuccess)
                throw new InvalidOperationException($"PLC 写位失败({xinjeAddr}): {writeResult.Message}");
        }

        internal static string NormalizeFlowDWordAddress(string raw)
        {
            string s = (raw ?? "").Trim();
            if (string.IsNullOrEmpty(s))
                throw new InvalidOperationException("无效的 PLC 寄存器地址");
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
                s = "D" + n;
            if (XinjePlcAddress.IsHdAddress(s))
                throw new InvalidOperationException($"流程 PLC 仅支持 D 区信捷地址，不支持 HD: {raw}");
            return PlcXinjeHelper.NormalizeWordAddress(s, out _);
        }

        private static bool TryParseDouble(string text, out double value)
        {
            return double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                || double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out value);
        }
    }
}