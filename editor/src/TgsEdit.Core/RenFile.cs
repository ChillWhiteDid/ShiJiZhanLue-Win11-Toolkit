using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace TgsEdit.Core
{
    public sealed class RenUnitInfo
    {
        public int Index;
        public int GroupIndex;
        public int UnitIndexInGroup;
        public string Group;
        public string Name;
        public int RecordOffset;
        public int FilledSlots;
        public int TotalSlots;

        public string Key { get { return Group + "/" + Name; } }
    }

    /// <summary>
    /// `TgsUnit.ren` 单位数值（唯一权威解析实现）。依据 doc\editor\TgsUnit.ren-格式.md v0.2：
    /// 0x24 头 + 5 组（36B 组头 + N × 0x1A240 单位记录）；
    /// 单位记录 = 32B 类名 + 10 级 × 8 变体 × 892B 槽网格 + 35,680B 常量填充。
    /// 槽 = 32B 显示名 + 85 × s32 + _PIC 路径 + 动画路径。游戏只读前 5 个变体。
    /// </summary>
    public sealed class RenFile
    {
        public const int HeaderSize = 0x24;
        public const int GroupHeaderSize = 0x24;
        public const int UnitRecordSize = 0x1A240;
        public const int SlotGridOffset = 0x20;
        public const int LevelRowSize = 0x1BE0;
        public const int SlotSize = 0x37C;
        public const int LevelCount = 10;
        public const int VariantCount = 8;

        public const int SlotNameSize = 0x20;
        public const int SlotFieldsOffset = 0x20;
        public const int SlotFieldsEnd = 0x174;
        public const int SlotPicOffset = 0x174;
        public const int SlotPicSize = 0x104;
        public const int SlotAnimOffset = 0x278;
        public const int SlotAnimSize = 0x104;

        public string FilePath { get; private set; }
        public byte[] Bytes { get; private set; }
        public byte[] Original { get; private set; }
        public List<string> Groups { get; private set; }
        public List<RenUnitInfo> Units { get; private set; }

        private RenFile() { }

        // ================= 载入 =================

        public static RenFile Load(string path, out string error)
        {
            error = null;
            try
            {
                if (!File.Exists(path)) { error = "文件不存在：" + path; return null; }
                byte[] bytes = File.ReadAllBytes(path);
                var ren = new RenFile { FilePath = path, Bytes = bytes, Original = (byte[])bytes.Clone() };
                if (!ren.Parse(out error)) return null;
                return ren;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + "：" + ex.Message;
                return null;
            }
        }

        private bool Parse(out string error)
        {
            error = null;
            if (Bytes.Length < HeaderSize + GroupHeaderSize) { error = "文件太小"; return false; }
            string magic = Encoding.ASCII.GetString(Bytes, 0, Math.Min(0x20, Bytes.Length)).TrimEnd('\0');
            if (!magic.StartsWith("Unit Editor", StringComparison.Ordinal))
            {
                error = "不是 TgsUnit.ren（magic 不符）";
                return false;
            }

            int groupCount = BitConverter.ToInt32(Bytes, 0x20);
            if (groupCount <= 0 || groupCount > 64) { error = "组数非法：" + groupCount; return false; }

            Groups = new List<string>();
            Units = new List<RenUnitInfo>();
            int off = HeaderSize;
            for (int g = 0; g < groupCount; g++)
            {
                if (off + GroupHeaderSize > Bytes.Length) { error = "组头越界"; return false; }
                string groupName = TextCodec.DecodeZ(Bytes, off, 0x20);
                int unitCount = BitConverter.ToInt32(Bytes, off + 0x20);
                if (unitCount < 0 || unitCount > 256) { error = "组 " + groupName + " 单位数非法：" + unitCount; return false; }
                Groups.Add(groupName);
                off += GroupHeaderSize;

                for (int u = 0; u < unitCount; u++)
                {
                    if (off + UnitRecordSize > Bytes.Length) { error = "单位记录越界"; return false; }
                    var info = new RenUnitInfo
                    {
                        Index = Units.Count,
                        GroupIndex = g,
                        UnitIndexInGroup = u,
                        Group = groupName,
                        Name = TextCodec.DecodeZ(Bytes, off, 0x20),
                        RecordOffset = off,
                        TotalSlots = LevelCount * VariantCount,
                        FilledSlots = CountFilled(off)
                    };
                    Units.Add(info);
                    off += UnitRecordSize;
                }
            }

            if (off != Bytes.Length)
            {
                error = string.Format("铺满校验失败：解析终点 0x{0:X}，文件 0x{1:X}", off, Bytes.Length);
                return false;
            }
            return true;
        }

        private int CountFilled(int recordOffset)
        {
            int n = 0;
            for (int lv = 1; lv <= LevelCount; lv++)
            {
                for (int v = 0; v < VariantCount; v++)
                {
                    if (IsSlotFilledAt(recordOffset, lv, v)) n++;
                }
            }
            return n;
        }

        public void RevertAll()
        {
            Bytes = (byte[])Original.Clone();
        }

        public bool Reload(out string error)
        {
            error = null;
            try
            {
                Bytes = File.ReadAllBytes(FilePath);
                Original = (byte[])Bytes.Clone();
                Units = null;
                Groups = null;
                return Parse(out error);
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + "：" + ex.Message;
                return false;
            }
        }

        // ================= 槽定位 / 读取 =================

        public static int ComputeSlotOffset(int recordOffset, int level1, int variant)
        {
            if (level1 < 1 || level1 > LevelCount || variant < 0 || variant >= VariantCount) return -1;
            return recordOffset + SlotGridOffset + (level1 - 1) * LevelRowSize + variant * SlotSize;
        }

        public int SlotOffset(int unitIndex, int level1, int variant)
        {
            if (unitIndex < 0 || unitIndex >= Units.Count) return -1;
            return ComputeSlotOffset(Units[unitIndex].RecordOffset, level1, variant);
        }

        public bool IsSlotFilled(int unitIndex, int level1, int variant)
        {
            if (unitIndex < 0 || unitIndex >= Units.Count) return false;
            return IsSlotFilledAt(Units[unitIndex].RecordOffset, level1, variant);
        }

        private bool IsSlotFilledAt(int recordOffset, int level1, int variant)
        {
            int off = ComputeSlotOffset(recordOffset, level1, variant);
            if (off < 0) return false;
            return Bytes[off] != 0;
        }

        public string GetSlotName(int unitIndex, int level1, int variant)
        {
            int off = SlotOffset(unitIndex, level1, variant);
            return off < 0 ? string.Empty : TextCodec.DecodeZ(Bytes, off, SlotNameSize);
        }

        /// <summary>读槽字段（s32）；offset 必须是槽内 0x20..0x173 的实际偏移。</summary>
        public int GetSlotField(int unitIndex, int level1, int variant, int offset)
        {
            int off = SlotOffset(unitIndex, level1, variant);
            if (off < 0 || offset < SlotFieldsOffset || offset + 4 > SlotFieldsEnd) return 0;
            return BitConverter.ToInt32(Bytes, off + offset);
        }

        public void SetSlotField(int unitIndex, int level1, int variant, int offset, int value)
        {
            int off = SlotOffset(unitIndex, level1, variant);
            if (off < 0 || offset < SlotFieldsOffset || offset + 4 > SlotFieldsEnd) return;
            byte[] buf = BitConverter.GetBytes(value);
            Array.Copy(buf, 0, Bytes, off + offset, 4);
        }

        public string GetSlotPicPath(int unitIndex, int level1, int variant)
        {
            int off = SlotOffset(unitIndex, level1, variant);
            return off < 0 ? string.Empty : ReadAscii(off + SlotPicOffset, SlotPicSize);
        }

        public string GetSlotAnimPath(int unitIndex, int level1, int variant)
        {
            int off = SlotOffset(unitIndex, level1, variant);
            return off < 0 ? string.Empty : ReadAscii(off + SlotAnimOffset, SlotAnimSize);
        }

        private string ReadAscii(int offset, int max)
        {
            int end = offset;
            while (end < offset + max && end < Bytes.Length && Bytes[end] != 0) end++;
            return Encoding.ASCII.GetString(Bytes, offset, end - offset).Trim();
        }

        // ================= 脏检查 / 输出 =================

        public bool IsDirty
        {
            get
            {
                if (Bytes.Length != Original.Length) return true;
                for (int i = 0; i < Bytes.Length; i++) if (Bytes[i] != Original[i]) return true;
                return false;
            }
        }

        public bool RangeChanged(int offset, int length)
        {
            if (offset < 0 || length < 0 || offset + length > Bytes.Length || offset + length > Original.Length) return false;
            for (int i = 0; i < length; i++) if (Bytes[offset + i] != Original[offset + i]) return true;
            return false;
        }

        /// <summary>改动的槽数（按 892B 槽计）。</summary>
        public int ChangedSlotCount
        {
            get
            {
                if (!IsDirty) return 0;
                int n = 0;
                foreach (RenUnitInfo unit in Units)
                {
                    for (int lv = 1; lv <= LevelCount; lv++)
                    {
                        for (int v = 0; v < VariantCount; v++)
                        {
                            int off = ComputeSlotOffset(unit.RecordOffset, lv, v);
                            if (off >= 0 && RangeChanged(off, SlotSize)) n++;
                        }
                    }
                }
                // 头/组名等非槽区域若被改也算 1 处
                if (n == 0) n = 1;
                return n;
            }
        }

        public int ChangeCount { get { return ChangedSlotCount; } }

        public byte[] Build()
        {
            return (byte[])Bytes.Clone();
        }
    }
}