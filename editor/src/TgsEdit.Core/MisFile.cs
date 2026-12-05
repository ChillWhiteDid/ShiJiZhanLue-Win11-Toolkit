using System;
using System.Collections.Generic;
using System.IO;

namespace TgsEdit.Core
{
    /// <summary>任务选择列表的一项（只读头信息，供关卡页切换任务）。</summary>
    public sealed class MisMissionInfo
    {
        public string FilePath;
        public string Group;          // Standard / Mission
        public string Slot;           // 文件名（不含扩展名）
        public string Title;
        public uint W, H, CityCount, UnitCount, PlayerTeam;
        public int FileSize;

        public string DisplayName
        {
            get { return string.IsNullOrEmpty(Title) ? Slot : Title; }
        }

        public override string ToString()
        {
            return (string.IsNullOrEmpty(Title) ? Slot : Title) + "  (" + Group + "\\" + Slot + ".mis)";
        }
    }

    /// <summary>
    /// `.mis` 任务/关卡（唯一权威解析实现）。
    /// 布局：0x10DC 头 + W×H×5 网格 + N100×100 城市 + N118×0x118 单位。
    /// 依据：doc\editor\mis-任务关卡格式.md（v0.8）；索引恒等式 23/23。
    ///
    /// 设计：解析后保留原始字节 <see cref="Bytes"/>，所有 setter 直接改字节，
    /// <see cref="Build"/> 返回当前字节；未改动时与磁盘文件逐字节相同。
    /// </summary>
    public sealed class MisFile
    {
        public const int HeaderSize = 0x10DC;
        public const int CityRecordSize = 100;
        public const int UnitRecordSize = 0x118;

        private const int TitleOffset = 0x0000;
        private const int BriefOffset = 0x0400;
        private const int VictoryOffset = 0x0800;
        private const int DefeatOffset = 0x0C00;
        private const int RelationsOffset = 0x1000;
        private const int PlayerTeamOffset = 0x10C4;
        private const int ReservedOffset = 0x10C8;
        private const int CityCountOffset = 0x10CC;
        private const int UnitCountOffset = 0x10D0;
        private const int WidthOffset = 0x10D4;
        private const int HeightOffset = 0x10D8;
        private const int TextBlockSize = 0x400;

        public string FilePath { get; private set; }
        public string Group { get; private set; }
        public string Slot { get; private set; }

        /// <summary>当前字节（setter 直接修改；Build 返回它的副本）。</summary>
        public byte[] Bytes { get; private set; }

        /// <summary>读入时的原始字节（用于脏检查/恢复/重载）。</summary>
        public byte[] Original { get; private set; }

        public string Title { get; private set; }
        public string Brief { get; private set; }
        public string Victory { get; private set; }
        public string Defeat { get; private set; }

        public uint PlayerTeam { get; private set; }
        public uint Reserved { get; private set; }

        /// <summary>修改玩家阵营（+0x10C4）。</summary>
        public void SetPlayerTeam(uint value)
        {
            PlayerTeam = value;
            byte[] buf = BitConverter.GetBytes(value);
            Array.Copy(buf, 0, Bytes, PlayerTeamOffset, 4);
        }
        public uint CityCount { get; private set; }
        public uint UnitCount { get; private set; }
        public uint W { get; private set; }
        public uint H { get; private set; }

        public int CellCount { get { return (int)(W * H); } }
        public int GridOffset { get { return HeaderSize; } }
        public int CitiesOffset { get { return HeaderSize + (int)(W * H * 5); } }
        public int UnitsOffset { get { return CitiesOffset + (int)CityCount * CityRecordSize; } }

        private MisFile()
        {
        }

        // ================= 载入 / 列表 =================

        /// <summary>读取并校验一个 .mis；失败返回 null，error 说明原因。</summary>
        public static MisFile Load(string path, out string error)
        {
            error = null;
            try
            {
                if (!File.Exists(path)) { error = "文件不存在：" + path; return null; }
                byte[] bytes = File.ReadAllBytes(path);
                var mis = new MisFile
                {
                    FilePath = path,
                    Bytes = bytes,
                    Original = (byte[])bytes.Clone(),
                    Group = Path.GetFileName(Path.GetDirectoryName(path) ?? string.Empty),
                    Slot = Path.GetFileNameWithoutExtension(path)
                };
                if (!mis.Parse(out error))
                {
                    return null;
                }
                return mis;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + "：" + ex.Message;
                return null;
            }
        }

        /// <summary>
        /// 从内存字节构造（不落盘）。用于随机地图生成后的自检与测试；
        /// 返回的对象 FilePath 为空，其余字段与 <see cref="Load"/> 相同。
        /// </summary>
        public static MisFile LoadBytes(byte[] bytes, out string error)
        {
            error = null;
            if (bytes == null) { error = "字节为空"; return null; }
            var mis = new MisFile
            {
                FilePath = null,
                Group = string.Empty,
                Slot = string.Empty,
                Bytes = (byte[])bytes.Clone(),
                Original = (byte[])bytes.Clone()
            };
            if (!mis.Parse(out error)) return null;
            return mis;
        }

        /// <summary>只读头信息（用于任务列表，不建网格对象）。字段不合法时返回 null。</summary>
        public static MisMissionInfo PeekHeader(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (fs.Length < HeaderSize) return null;
                    var header = new byte[HeaderSize];
                    int read = 0;
                    while (read < header.Length)
                    {
                        int n = fs.Read(header, read, header.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    if (read < header.Length) return null;

                    var info = new MisMissionInfo
                    {
                        FilePath = path,
                        Group = Path.GetFileName(Path.GetDirectoryName(path) ?? string.Empty),
                        Slot = Path.GetFileNameWithoutExtension(path),
                        FileSize = (int)fs.Length,
                        Title = TextCodec.DecodeZ(header, TitleOffset, 0x400),
                        PlayerTeam = BitConverter.ToUInt32(header, PlayerTeamOffset),
                        CityCount = BitConverter.ToUInt32(header, CityCountOffset),
                        UnitCount = BitConverter.ToUInt32(header, UnitCountOffset),
                        W = BitConverter.ToUInt32(header, WidthOffset),
                        H = BitConverter.ToUInt32(header, HeightOffset)
                    };
                    return info;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>列出游戏目录下 Standard + Mission 的 .mis（Standard 按槽序，Mission 按文件名）。</summary>
        public static List<MisMissionInfo> ListMissions(GameDirectoryInfo game, out string error)
        {
            error = null;
            var list = new List<MisMissionInfo>();
            if (game == null) { error = "未打开游戏目录"; return list; }

            AddMissionDir(list, game.StandardDir, "Standard");
            AddMissionDir(list, game.MissionDir, "Mission");
            list.Sort(CompareMission);
            return list;
        }

        private static void AddMissionDir(List<MisMissionInfo> list, string dir, string group)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            string[] files;
            try { files = Directory.GetFiles(dir, "*.mis", SearchOption.TopDirectoryOnly); }
            catch (Exception) { return; }
            foreach (string f in files)
            {
                MisMissionInfo info = PeekHeader(f);
                if (info != null)
                {
                    info.Group = group;
                    list.Add(info);
                }
            }
        }

        private static int CompareMission(MisMissionInfo a, MisMissionInfo b)
        {
            if (a.Group != b.Group)
            {
                if (a.Group == "Standard") return -1;
                if (b.Group == "Standard") return 1;
                return string.CompareOrdinal(a.Group, b.Group);
            }
            return NaturalCompare(a.Slot, b.Slot);
        }

        /// <summary>Data_0_2 这类名字按数字自然排序。</summary>
        private static int NaturalCompare(string a, string b)
        {
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                char ca = a[i], cb = b[j];
                if (char.IsDigit(ca) && char.IsDigit(cb))
                {
                    int si = i, sj = j;
                    while (i < a.Length && char.IsDigit(a[i])) i++;
                    while (j < b.Length && char.IsDigit(b[j])) j++;
                    long na = long.Parse(a.Substring(si, i - si));
                    long nb = long.Parse(b.Substring(sj, j - sj));
                    if (na != nb) return na.CompareTo(nb);
                }
                else
                {
                    if (ca != cb) return char.ToLowerInvariant(ca).CompareTo(char.ToLowerInvariant(cb));
                    i++;
                    j++;
                }
            }
            return (a.Length - i).CompareTo(b.Length - j);
        }

        private bool Parse(out string error)
        {
            error = null;
            if (Bytes.Length < HeaderSize) { error = "文件小于 0x10DC：" + Bytes.Length; return false; }

            W = BitConverter.ToUInt32(Bytes, WidthOffset);
            H = BitConverter.ToUInt32(Bytes, HeightOffset);
            CityCount = BitConverter.ToUInt32(Bytes, CityCountOffset);
            UnitCount = BitConverter.ToUInt32(Bytes, UnitCountOffset);
            PlayerTeam = BitConverter.ToUInt32(Bytes, PlayerTeamOffset);
            Reserved = BitConverter.ToUInt32(Bytes, ReservedOffset);

            if (W == 0 || H == 0 || W > 200 || H > 200) { error = "地图尺寸非法：" + W + "×" + H; return false; }
            long expected = HeaderSize + (long)W * H * 5 + (long)CityCount * CityRecordSize + (long)UnitCount * UnitRecordSize;
            if (expected != Bytes.Length)
            {
                error = string.Format("尺寸恒等式不成立：期望 {0}，文件 {1}（W={2} H={3} 城市={4} 单位={5}）",
                    expected, Bytes.Length, W, H, CityCount, UnitCount);
                return false;
            }

            Title = TextCodec.DecodeZ(Bytes, TitleOffset, TextBlockSize);
            Brief = TextCodec.DecodeZ(Bytes, BriefOffset, TextBlockSize);
            Victory = TextCodec.DecodeZ(Bytes, VictoryOffset, TextBlockSize);
            Defeat = TextCodec.DecodeZ(Bytes, DefeatOffset, TextBlockSize);
            return true;
        }

        /// <summary>丢弃未保存改动，恢复为读入时的字节。</summary>
        public void RevertAll()
        {
            Bytes = (byte[])Original.Clone();
            string ignored;
            Parse(out ignored);
        }

        /// <summary>从磁盘重新读取（丢弃未保存改动）。</summary>
        public bool Reload(out string error)
        {
            error = null;
            try
            {
                Bytes = File.ReadAllBytes(FilePath);
                Original = (byte[])Bytes.Clone();
                return Parse(out error);
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + "：" + ex.Message;
                return false;
            }
        }

        // ================= 脏检查 =================

        /// <summary>当前与读入时的字段差异数（按「格」计：一个格内任意字节变了算 1 处）。</summary>
        public int ChangedCellCount
        {
            get
            {
                if (Bytes.Length != Original.Length) return CellCount;
                int count = 0;
                int cells = (int)(W * H);
                for (int i = 0; i < cells; i++)
                {
                    int off = GridOffset + i * 5;
                    if (Bytes[off] != Original[off] || Bytes[off + 1] != Original[off + 1] ||
                        Bytes[off + 2] != Original[off + 2] || Bytes[off + 3] != Original[off + 3] ||
                        Bytes[off + 4] != Original[off + 4])
                    {
                        count++;
                    }
                }
                return count;
            }
        }

        /// <summary>用一份完整字节快照恢复（撤销/重做单位结构编辑用）；原读入副本不变。</summary>
        public void RestoreBytes(byte[] bytes)
        {
            if (bytes == null) return;
            Bytes = (byte[])bytes.Clone();
            UnitCount = BitConverter.ToUInt32(Bytes, UnitCountOffset);
        }

        /// <summary>是否与读入时完全一致。</summary>
        public bool IsDirty
        {
            get
            {
                if (Bytes.Length != Original.Length) return true;
                for (int i = 0; i < Bytes.Length; i++)
                {
                    if (Bytes[i] != Original[i]) return true;
                }
                return false;
            }
        }

        /// <summary>
        /// 改动计数（按「处」近似）：文本块 1 处/块、头参数 1 处、每个改过的格/城市/单位各 1 处。
        /// 用于标题栏「未保存 N 处」与写盘预览，不参与写盘结果。
        /// </summary>
        public int ChangeCount
        {
            get
            {
                if (!IsDirty) return 0;
                int count = 0;
                if (RangeChanged(0x0000, TextBlockSize)) count++;
                if (RangeChanged(BriefOffset, TextBlockSize)) count++;
                if (RangeChanged(VictoryOffset, TextBlockSize)) count++;
                if (RangeChanged(DefeatOffset, TextBlockSize)) count++;
                if (RangeChanged(RelationsOffset, 0x10DC - RelationsOffset)) count++;

                int cells = (int)(W * H);
                for (int i = 0; i < cells; i++)
                {
                    if (RangeChanged(GridOffset + i * 5, 5)) count++;
                }
                for (int i = 0; i < CityCount; i++)
                {
                    if (RangeChanged(CitiesOffset + i * CityRecordSize, CityRecordSize)) count++;
                }
                for (int i = 0; i < UnitCount; i++)
                {
                    if (RangeChanged(UnitsOffset + i * UnitRecordSize, UnitRecordSize)) count++;
                }
                return count;
            }
        }

        /// <summary>某段字节是否与读入时不同。</summary>
        public bool RangeChanged(int offset, int length)
        {
            if (offset < 0 || length < 0 || offset + length > Bytes.Length || offset + length > Original.Length) return false;
            for (int i = 0; i < length; i++)
            {
                if (Bytes[offset + i] != Original[offset + i]) return true;
            }
            return false;
        }

        /// <summary>当前字节（写盘用；调用方负责备份/原子替换/重读校验）。</summary>
        public byte[] Build()
        {
            return (byte[])Bytes.Clone();
        }

        /// <summary>
        /// 以当前文件头为模板，生成一份**全新的** .mis 字节（随机地图生成用，不修改当前对象）：
        /// - 头 0x10DC 原样复制（保留 7×7 关系矩阵等未知字段）；
        /// - 写入新标题、玩家阵营、三段文本、城市数/单位数、W/H；
        /// - 替换网格、城市表、单位表；返回新数组，<see cref="Bytes"/> 不变。
        /// 尺寸恒等式：0x10DC + grid.Length + cityRecords×100 + unitRecords×0x118。
        /// </summary>
        public byte[] BuildNewMission(byte[] grid,
                                      IList<byte[]> cityRecords,
                                      IList<byte[]> unitRecords,
                                      string title,
                                      string brief, string victory, string defeat,
                                      uint playerTeam)
        {
            if (grid == null) throw new ArgumentNullException("grid");
            if (W == 0 || H == 0) throw new InvalidOperationException("当前任务没有有效的 W/H");
            int expectedGrid = (int)(W * H * 5);
            if (grid.Length != expectedGrid)
            {
                throw new ArgumentException("网格长度应为 " + expectedGrid + " 字节（" + W + "×" + H + "×5），实际 " + grid.Length);
            }
            if (cityRecords == null) cityRecords = new List<byte[]>();
            if (unitRecords == null) unitRecords = new List<byte[]>();
            foreach (byte[] rec in cityRecords)
            {
                if (rec == null || rec.Length != CityRecordSize)
                    throw new ArgumentException("城市记录必须是 " + CityRecordSize + " 字节");
            }
            foreach (byte[] rec in unitRecords)
            {
                if (rec == null || rec.Length != UnitRecordSize)
                    throw new ArgumentException("单位记录必须是 0x" + UnitRecordSize.ToString("X") + " 字节");
            }
            CheckTextCapacity(title, "任务标题");
            CheckTextCapacity(brief, "开场介绍");
            CheckTextCapacity(victory, "胜利介绍");
            CheckTextCapacity(defeat, "失败介绍");

            int newLength = HeaderSize + grid.Length + cityRecords.Count * CityRecordSize + unitRecords.Count * UnitRecordSize;
            var next = new byte[newLength];
            int headerCopy = Math.Min(HeaderSize, Bytes.Length);
            Array.Copy(Bytes, 0, next, 0, headerCopy);

            WriteTextBlockTo(next, TitleOffset, title);
            WriteTextBlockTo(next, BriefOffset, brief);
            WriteTextBlockTo(next, VictoryOffset, victory);
            WriteTextBlockTo(next, DefeatOffset, defeat);
            WriteUInt32To(next, PlayerTeamOffset, playerTeam);
            WriteUInt32To(next, CityCountOffset, (uint)cityRecords.Count);
            WriteUInt32To(next, UnitCountOffset, (uint)unitRecords.Count);
            WriteUInt32To(next, WidthOffset, W);
            WriteUInt32To(next, HeightOffset, H);

            Array.Copy(grid, 0, next, HeaderSize, grid.Length);

            int offset = HeaderSize + grid.Length;
            foreach (byte[] rec in cityRecords)
            {
                Array.Copy(rec, 0, next, offset, CityRecordSize);
                offset += CityRecordSize;
            }
            foreach (byte[] rec in unitRecords)
            {
                Array.Copy(rec, 0, next, offset, UnitRecordSize);
                offset += UnitRecordSize;
            }
            return next;
        }

        private static void CheckTextCapacity(string value, string label)
        {
            int bytes = TextCodec.ByteCount(value);
            if (bytes > TextBlockSize - 1)
            {
                throw new ArgumentException(label + "超过 1023 字节（GBK）：" + bytes + " B");
            }
        }

        private static void WriteTextBlockTo(byte[] target, int offset, string value)
        {
            Array.Clear(target, offset, TextBlockSize);
            if (string.IsNullOrEmpty(value)) return;
            byte[] encoded = TextCodec.Encode(value);
            int n = Math.Min(encoded.Length, TextBlockSize - 1);
            Array.Copy(encoded, 0, target, offset, n);
            target[offset + n] = 0;
        }

        private static void WriteUInt32To(byte[] target, int offset, uint value)
        {
            target[offset] = (byte)value;
            target[offset + 1] = (byte)(value >> 8);
            target[offset + 2] = (byte)(value >> 16);
            target[offset + 3] = (byte)(value >> 24);
        }

        // ================= 单元格（5 字节） =================

        public int CellOffset(int x, int y)
        {
            if (x < 0 || y < 0 || x >= W || y >= H) return -1;
            // 线性下标 = (x * H + y) * 5（行优先：X 外层、Y 内层）
            return GridOffset + (x * (int)H + y) * 5;
        }

        public byte GetCellByte(int x, int y, int index)
        {
            int off = CellOffset(x, y);
            if (off < 0 || index < 0 || index > 4) return 0;
            return Bytes[off + index];
        }

        /// <summary>写一个格字节；返回是否真的发生了变化。</summary>
        public bool SetCellByte(int x, int y, int index, byte value)
        {
            int off = CellOffset(x, y);
            if (off < 0 || index < 0 || index > 4) return false;
            if (Bytes[off + index] == value) return false;
            Bytes[off + index] = value;
            return true;
        }

        public byte[] GetCell(int x, int y)
        {
            int off = CellOffset(x, y);
            if (off < 0) return null;
            return new[] { Bytes[off], Bytes[off + 1], Bytes[off + 2], Bytes[off + 3], Bytes[off + 4] };
        }

        // ================= 文本 =================

        public void SetTitle(string value)
        {
            if (value == Title) return;
            WriteTextBlock(TitleOffset, value);
            Title = value;
        }

        public void SetBrief(string value)
        {
            if (value == Brief) return;
            WriteTextBlock(BriefOffset, value);
            Brief = value;
        }

        public void SetVictory(string value)
        {
            if (value == Victory) return;
            WriteTextBlock(VictoryOffset, value);
            Victory = value;
        }

        public void SetDefeat(string value)
        {
            if (value == Defeat) return;
            WriteTextBlock(DefeatOffset, value);
            Defeat = value;
        }

        private void WriteTextBlock(int offset, string value)
        {
            byte[] encoded = TextCodec.Encode(value ?? string.Empty);
            int max = TextBlockSize - 1;
            int n = Math.Min(encoded.Length, max);
            Array.Clear(Bytes, offset, TextBlockSize);
            Array.Copy(encoded, 0, Bytes, offset, n);
            Bytes[offset + n] = 0;
        }

        // ================= 阵营关系 =================

        public uint GetRelation(int i, int j)
        {
            if (i < 0 || i > 6 || j < 0 || j > 6) return 0;
            return BitConverter.ToUInt32(Bytes, RelationsOffset + (i * 7 + j) * 4);
        }

        public void SetRelation(int i, int j, uint value)
        {
            if (i < 0 || i > 6 || j < 0 || j > 6) return;
            byte[] buf = BitConverter.GetBytes(value);
            Array.Copy(buf, 0, Bytes, RelationsOffset + (i * 7 + j) * 4, 4);
        }

        // ================= 城市表 =================

        public int CityOffset(int index)
        {
            if (index < 0 || index >= CityCount) return -1;
            return CitiesOffset + index * CityRecordSize;
        }

        public string GetCityName(int index)
        {
            int off = CityOffset(index);
            return off < 0 ? string.Empty : TextCodec.DecodeZ(Bytes, off, 0x20);
        }

        public void SetCityName(int index, string value)
        {
            int off = CityOffset(index);
            if (off < 0) return;
            byte[] encoded = TextCodec.Encode(value ?? string.Empty);
            int n = Math.Min(encoded.Length, 0x1F);
            Array.Clear(Bytes, off, 0x20);
            Array.Copy(encoded, 0, Bytes, off, n);
        }

        public uint GetCityField(int index, int offset)
        {
            int off = CityOffset(index);
            return off < 0 ? 0 : BitConverter.ToUInt32(Bytes, off + offset);
        }

        public void SetCityField(int index, int offset, uint value)
        {
            int off = CityOffset(index);
            if (off < 0) return;
            byte[] buf = BitConverter.GetBytes(value);
            Array.Copy(buf, 0, Bytes, off + offset, 4);
        }

        public uint GetCityOwner(int index) { return GetCityField(index, 0x20); }
        public uint GetCityX(int index) { return GetCityField(index, 0x24); }
        public uint GetCityY(int index) { return GetCityField(index, 0x28); }
        public uint GetCityBuilding(int index, int slot) { return GetCityField(index, 0x44 + slot * 4); }

        /// <summary>复制一条城市记录（100 B），随机地图生成时作模板用。</summary>
        public byte[] GetCityRecord(int index)
        {
            int off = CityOffset(index);
            if (off < 0) return null;
            var record = new byte[CityRecordSize];
            Array.Copy(Bytes, off, record, 0, CityRecordSize);
            return record;
        }

        public void SetCityOwner(int index, uint value) { SetCityField(index, 0x20, value); }
        public void SetCityX(int index, uint value) { SetCityField(index, 0x24, value); }
        public void SetCityY(int index, uint value) { SetCityField(index, 0x28, value); }
        public void SetCityBuilding(int index, int slot, uint value) { SetCityField(index, 0x44 + slot * 4, value); }

        /// <summary>8 个建筑等级合计。</summary>
        public int GetCityTotalLevel(int index)
        {
            int n = 0;
            for (int i = 0; i < 8; i++) n += (int)GetCityBuilding(index, i);
            return n;
        }

        /// <summary>所有城市的建筑等级合计（用于面板统计）。</summary>
        public int TotalBuildingLevel()
        {
            int n = 0;
            for (int i = 0; i < CityCount; i++) n += GetCityTotalLevel(i);
            return n;
        }

        // ================= 单位表 =================

        public int UnitOffset(int index)
        {
            if (index < 0 || index >= UnitCount) return -1;
            return UnitsOffset + index * UnitRecordSize;
        }

        public uint GetUnitField(int index, int offset)
        {
            int off = UnitOffset(index);
            return off < 0 ? 0 : BitConverter.ToUInt32(Bytes, off + offset);
        }

        public uint GetUnitX(int index) { return GetUnitField(index, 0x10); }  // dword[4]
        public uint GetUnitY(int index) { return GetUnitField(index, 0x14); }  // dword[5]
        public byte GetUnitTeam(int index)
        {
            int off = UnitOffset(index);
            return off < 0 ? (byte)0xFF : Bytes[off + 0x58];
        }

        public uint GetUnitGroup(int index) { return GetUnitField(index, 0x00); }
        public uint GetUnitType(int index) { return GetUnitField(index, 0x04); }

        /// <summary>等级（记录里存的是等级-1，返回 1 基）。</summary>
        public uint GetUnitLevel(int index) { return GetUnitField(index, 0x08) + 1; }
        public uint GetUnitVariant(int index) { return GetUnitField(index, 0x0C); }

        public void SetUnitField(int index, int offset, uint value)
        {
            int off = UnitOffset(index);
            if (off < 0) return;
            byte[] buf = BitConverter.GetBytes(value);
            Array.Copy(buf, 0, Bytes, off + offset, 4);
        }

        public void SetUnitX(int index, uint value) { SetUnitField(index, 0x10, value); }
        public void SetUnitY(int index, uint value) { SetUnitField(index, 0x14, value); }
        public void SetUnitGroup(int index, uint value) { SetUnitField(index, 0x00, value); }
        public void SetUnitType(int index, uint value) { SetUnitField(index, 0x04, value); }
        public void SetUnitLevel(int index, uint level1Based) { SetUnitField(index, 0x08, level1Based > 0 ? level1Based - 1 : 0); }
        public void SetUnitVariant(int index, uint value) { SetUnitField(index, 0x0C, value); }

        public void SetUnitTeam(int index, byte value)
        {
            int off = UnitOffset(index);
            if (off >= 0) Bytes[off + 0x58] = value;
        }

        /// <summary>复制一条单位记录（0x118 B）。</summary>
        public byte[] GetUnitRecord(int index)
        {
            int off = UnitOffset(index);
            if (off < 0) return null;
            var record = new byte[UnitRecordSize];
            Array.Copy(Bytes, off, record, 0, UnitRecordSize);
            return record;
        }

        /// <summary>在单位表末尾追加一条记录，并同步头 +0x10D0 的单位数。</summary>
        public int AddUnitRecord(byte[] record)
        {
            if (record == null || record.Length != UnitRecordSize) return -1;
            int oldCount = (int)UnitCount;
            int oldLength = Bytes.Length;
            var next = new byte[oldLength + UnitRecordSize];
            Array.Copy(Bytes, 0, next, 0, oldLength);
            Array.Copy(record, 0, next, oldLength, UnitRecordSize);
            Bytes = next;
            WriteUnitCount((uint)(oldCount + 1));
            return oldCount;
        }

        /// <summary>复制指定单位作为模板新增；可清空名称/指挥官让游戏自动生成。</summary>
        public int AddUnitFromTemplate(int templateIndex, uint x, uint y, bool clearNames)
        {
            byte[] record = GetUnitRecord(templateIndex);
            if (record == null) return -1;
            if (clearNames)
            {
                Array.Clear(record, 0x18, 0x20);
                Array.Clear(record, 0x38, 0x20);
            }
            Array.Copy(BitConverter.GetBytes(x), 0, record, 0x10, 4);
            Array.Copy(BitConverter.GetBytes(y), 0, record, 0x14, 4);
            return AddUnitRecord(record);
        }

        /// <summary>删除一条单位记录；后面的记录前移，并同步单位数。</summary>
        public bool RemoveUnit(int index)
        {
            int off = UnitOffset(index);
            if (off < 0 || UnitCount == 0) return false;
            var next = new byte[Bytes.Length - UnitRecordSize];
            Array.Copy(Bytes, 0, next, 0, off);
            Array.Copy(Bytes, off + UnitRecordSize, next, off, Bytes.Length - off - UnitRecordSize);
            Bytes = next;
            WriteUnitCount(UnitCount - 1);
            return true;
        }

        public bool HasUnitAt(uint x, uint y)
        {
            for (int i = 0; i < UnitCount; i++)
            {
                if (GetUnitX(i) == x && GetUnitY(i) == y) return true;
            }
            return false;
        }

        private void WriteUnitCount(uint value)
        {
            UnitCount = value;
            Array.Copy(BitConverter.GetBytes(value), 0, Bytes, UnitCountOffset, 4);
        }

        /// <summary>部队名（+0x18，32 B，空=游戏自动生成）。</summary>
        public string GetUnitName(int index)
        {
            int off = UnitOffset(index);
            return off < 0 ? string.Empty : TextCodec.DecodeZ(Bytes, off + 0x18, 0x20);
        }

        public void SetUnitName(int index, string value)
        {
            int off = UnitOffset(index);
            if (off < 0) return;
            WriteFixedString(off + 0x18, 0x20, value);
        }

        /// <summary>指挥官名（+0x38，32 B，空=游戏随机生成）。</summary>
        public string GetUnitCommander(int index)
        {
            int off = UnitOffset(index);
            return off < 0 ? string.Empty : TextCodec.DecodeZ(Bytes, off + 0x38, 0x20);
        }

        public void SetUnitCommander(int index, string value)
        {
            int off = UnitOffset(index);
            if (off < 0) return;
            WriteFixedString(off + 0x38, 0x20, value);
        }

        /// <summary>7 个属性（+0x5C..+0x74）。</summary>
        public uint GetUnitAttribute(int index, int slot) { return GetUnitField(index, 0x5C + slot * 4); }
        public void SetUnitAttribute(int index, int slot, uint value) { SetUnitField(index, 0x5C + slot * 4, value); }

        /// <summary>15 个战术/技能标志（+0xB4..+0xEC）。</summary>
        public uint GetUnitFlag(int index, int slot) { return GetUnitField(index, 0xB4 + slot * 4); }
        public void SetUnitFlag(int index, int slot, uint value) { SetUnitField(index, 0xB4 + slot * 4, value); }

        /// <summary>非零战术标志数量（表格「战术标志」列）。</summary>
        public int CountUnitFlags(int index)
        {
            int n = 0;
            for (int i = 0; i < 15; i++) if (GetUnitFlag(index, i) != 0) n++;
            return n;
        }

        private void WriteFixedString(int offset, int capacity, string value)
        {
            byte[] encoded = TextCodec.Encode(value ?? string.Empty);
            int n = Math.Min(encoded.Length, capacity - 1);
            Array.Clear(Bytes, offset, capacity);
            Array.Copy(encoded, 0, Bytes, offset, n);
            Bytes[offset + n] = 0;
        }
    }
}