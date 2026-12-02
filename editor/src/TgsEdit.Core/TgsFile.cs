using System;
using System.Collections.Generic;
using System.IO;

namespace TgsEdit.Core
{
    /// <summary>存档列表项（只读头信息，供存档页切换）。</summary>
    public sealed class TgsSaveInfo
    {
        public string FilePath;
        public string FileName;
        public string Title;
        public string Description;
        public uint PlayerTeam;
        public uint W, H, CityCount, UnitCount;
        public int ExtraCount;
        public int FileSize;
        public DateTime Modified;

        public string DisplayName
        {
            get { return string.IsNullOrEmpty(Title) ? FileName : Title; }
        }

        public override string ToString()
        {
            return FileName + "  " + Title;
        }
    }

    /// <summary>
    /// `.Tgs` 存档（唯一权威解析实现）。布局（doc\editor\Tgs-存档格式.md v0.3）：
    /// 0x1508 头 + W×H×5 网格 + C×0x168（可选 0x34C）+ U×0x34C（可选 0x34C）+ N×0xFC 附加记录。
    /// 头内自带宽高与数量（loader 使用），本实现按头字段定位并在 Load 时校验完整铺满文件。
    /// 无校验和/无压缩；解析后保留原始字节，setter 直接改字节，Build 返回当前字节。
    /// </summary>
    public sealed class TgsFile
    {
        public const int HeaderSize = 0x1508;
        public const int CitySize = 0x168;
        public const int UnitSize = 0x34C;
        public const int ExtraSize = 0xFC;

        public const int TitleOffset = 0x0000;
        public const int BriefOffset = 0x0400;
        public const int VictoryOffset = 0x0800;
        public const int DefeatOffset = 0x0C00;
        public const int RelationsOffset = 0x1000;
        public const int PlayerTeamOffset = 0x10C4;
        public const int ReservedOffset = 0x10C8;
        public const int CityCountOffset = 0x10CC;
        public const int UnitCountOffset = 0x10D0;
        public const int Reserved2Offset = 0x10D4;
        public const int HeightOffset = 0x10D8;
        public const int WidthOffset = 0x10DC;
        public const int DescriptionOffset = 0x10E0;
        public const int FundsOffset = 0x11E4;
        public const int GlobalBlockOffset = 0x1214;
        public const int GlobalBlockBytes = 0x2F4;

        private const int TextBlockSize = 0x400;

        public string FilePath { get; private set; }
        public byte[] Bytes { get; private set; }
        public byte[] Original { get; private set; }

        public string Title { get; private set; }
        public string Brief { get; private set; }
        public string Victory { get; private set; }
        public string Defeat { get; private set; }
        public string Description { get; private set; }

        public uint PlayerTeam { get; private set; }
        public uint Reserved { get; private set; }
        public uint CityCount { get; private set; }
        public uint UnitCount { get; private set; }
        public uint Reserved2 { get; private set; }
        public uint H { get; private set; }
        public uint W { get; private set; }

        public List<int> CityOffsets { get; private set; }
        public List<int> UnitOffsets { get; private set; }
        public List<int> ExtraOffsets { get; private set; }
        public List<bool> CityHasExtra { get; private set; }
        public List<bool> UnitHasExtra { get; private set; }

        public int GridOffset { get { return HeaderSize; } }
        public int GridBytes { get { return (int)(W * H * 5); } }
        public int CitiesOffset { get { return HeaderSize + GridBytes; } }
        public int TailOffset { get; private set; }
        public int ExtraCount { get { return ExtraOffsets.Count; } }
        public int CellCount { get { return (int)(W * H); } }

        private TgsFile() { }

        // ================= 载入 =================

        public static TgsFile Load(string path, out string error)
        {
            error = null;
            try
            {
                if (!File.Exists(path)) { error = "文件不存在：" + path; return null; }
                byte[] bytes = File.ReadAllBytes(path);
                var tgs = new TgsFile
                {
                    FilePath = path,
                    Bytes = bytes,
                    Original = (byte[])bytes.Clone()
                };
                if (!tgs.Parse(out error)) return null;
                return tgs;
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
            if (Bytes.Length < HeaderSize) { error = "文件小于 0x1508：" + Bytes.Length; return false; }

            H = BitConverter.ToUInt32(Bytes, HeightOffset);
            W = BitConverter.ToUInt32(Bytes, WidthOffset);
            CityCount = BitConverter.ToUInt32(Bytes, CityCountOffset);
            UnitCount = BitConverter.ToUInt32(Bytes, UnitCountOffset);
            PlayerTeam = BitConverter.ToUInt32(Bytes, PlayerTeamOffset);
            Reserved = BitConverter.ToUInt32(Bytes, ReservedOffset);
            Reserved2 = BitConverter.ToUInt32(Bytes, Reserved2Offset);

            if (W == 0 || H == 0 || W > 300 || H > 300)
            {
                error = string.Format("头内尺寸非法：W={0} H={1}", W, H);
                return false;
            }

            Title = TextCodec.DecodeZ(Bytes, TitleOffset, TextBlockSize);
            Brief = TextCodec.DecodeZ(Bytes, BriefOffset, TextBlockSize);
            Victory = TextCodec.DecodeZ(Bytes, VictoryOffset, TextBlockSize);
            Defeat = TextCodec.DecodeZ(Bytes, DefeatOffset, TextBlockSize);
            Description = TextCodec.DecodeZ(Bytes, DescriptionOffset, 0x104);

            CityOffsets = new List<int>();
            CityHasExtra = new List<bool>();
            UnitOffsets = new List<int>();
            UnitHasExtra = new List<bool>();
            ExtraOffsets = new List<int>();

            int off = HeaderSize;
            int grid = (int)(W * H * 5);
            if (off + grid > Bytes.Length) { error = "网格越界"; return false; }
            off += grid;

            for (int i = 0; i < CityCount; i++)
            {
                if (off + CitySize > Bytes.Length) { error = "城市 " + i + " 越界"; return false; }
                CityOffsets.Add(off);
                bool extra = Bytes[off + 0x164] != 0;
                CityHasExtra.Add(extra);
                off += CitySize;
                if (extra)
                {
                    if (off + UnitSize > Bytes.Length) { error = "城市 " + i + " 的扩展记录越界"; return false; }
                    off += UnitSize;
                }
            }

            for (int i = 0; i < UnitCount; i++)
            {
                if (off + UnitSize > Bytes.Length) { error = "单位 " + i + " 越界"; return false; }
                UnitOffsets.Add(off);
                bool extra = BitConverter.ToUInt32(Bytes, off + 0x348) != 0;
                UnitHasExtra.Add(extra);
                off += UnitSize;
                if (extra)
                {
                    if (off + UnitSize > Bytes.Length) { error = "单位 " + i + " 的扩展记录越界"; return false; }
                    off += UnitSize;
                }
            }

            int rest = Bytes.Length - off;
            if (rest < 0) { error = "记录越出文件尾部"; return false; }
            if (rest % ExtraSize != 0) { error = "尾部剩余 " + rest + " B 不是 0xFC 的整数倍"; return false; }
            TailOffset = off;
            for (int i = 0; i < rest / ExtraSize; i++) ExtraOffsets.Add(off + i * ExtraSize);
            return true;
        }

        /// <summary>枚举 Save 目录下的 .Tgs（按修改时间倒序）。</summary>
        public static List<TgsSaveInfo> ListSaves(string saveDir, out string error)
        {
            error = null;
            var list = new List<TgsSaveInfo>();
            if (string.IsNullOrEmpty(saveDir) || !Directory.Exists(saveDir))
            {
                error = "存档目录不存在";
                return list;
            }

            string[] files;
            try { files = Directory.GetFiles(saveDir, "*.Tgs", SearchOption.TopDirectoryOnly); }
            catch (Exception ex) { error = ex.Message; return list; }

            foreach (string f in files)
            {
                string e;
                TgsFile t = Load(f, out e);
                if (t == null) continue;
                list.Add(new TgsSaveInfo
                {
                    FilePath = f,
                    FileName = Path.GetFileName(f),
                    Title = t.Title,
                    Description = t.Description,
                    PlayerTeam = t.PlayerTeam,
                    W = t.W,
                    H = t.H,
                    CityCount = t.CityCount,
                    UnitCount = t.UnitCount,
                    ExtraCount = t.ExtraCount,
                    FileSize = t.Bytes.Length,
                    Modified = File.GetLastWriteTime(f)
                });
            }
            list.Sort(delegate(TgsSaveInfo a, TgsSaveInfo b) { return b.Modified.CompareTo(a.Modified); });
            return list;
        }

        /// <summary>按标题找同名 .mis（用于尺寸对照/关卡归属参考）。</summary>
        public static string MatchMission(GameDirectoryInfo game, string title)
        {
            if (game == null || string.IsNullOrEmpty(title)) return null;
            foreach (string dir in new[] { game.StandardDir, game.MissionDir })
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                string[] files;
                try { files = Directory.GetFiles(dir, "*.mis", SearchOption.TopDirectoryOnly); }
                catch (Exception) { continue; }
                foreach (string f in files)
                {
                    MisMissionInfo info = MisFile.PeekHeader(f);
                    if (info != null && string.Equals(info.Title, title, StringComparison.Ordinal)) return f;
                }
            }
            return null;
        }

        public void RevertAll()
        {
            Bytes = (byte[])Original.Clone();
            string ignored;
            Parse(out ignored);
        }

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

        /// <summary>改动计数：文本块/头参数/每个改过的格/城市/单位/附加记录各 1 处。</summary>
        public int ChangeCount
        {
            get
            {
                if (!IsDirty) return 0;
                int n = 0;
                if (RangeChanged(TitleOffset, TextBlockSize)) n++;
                if (RangeChanged(BriefOffset, TextBlockSize)) n++;
                if (RangeChanged(VictoryOffset, TextBlockSize)) n++;
                if (RangeChanged(DefeatOffset, TextBlockSize)) n++;
                if (RangeChanged(DescriptionOffset, 0x104)) n++;
                if (RangeChanged(RelationsOffset, 0x10DC - RelationsOffset)) n++;
                if (RangeChanged(FundsOffset, 7 * 4)) n++;
                if (RangeChanged(GlobalBlockOffset, GlobalBlockBytes)) n++;

                for (int i = 0; i < CellCount; i++)
                {
                    if (RangeChanged(GridOffset + i * 5, 5)) n++;
                }
                foreach (int off in CityOffsets)
                {
                    if (RangeChanged(off, CitySize)) n++;
                }
                foreach (int off in UnitOffsets)
                {
                    if (RangeChanged(off, UnitSize)) n++;
                }
                foreach (int off in ExtraOffsets)
                {
                    if (RangeChanged(off, ExtraSize)) n++;
                }
                return n;
            }
        }

        public int ChangedCityCount
        {
            get
            {
                int n = 0;
                foreach (int off in CityOffsets) if (RangeChanged(off, CitySize)) n++;
                return n;
            }
        }

        public int ChangedUnitCount
        {
            get
            {
                int n = 0;
                foreach (int off in UnitOffsets) if (RangeChanged(off, UnitSize)) n++;
                return n;
            }
        }

        public int ChangedCellCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < CellCount; i++) if (RangeChanged(GridOffset + i * 5, 5)) n++;
                return n;
            }
        }

        public byte[] Build()
        {
            return (byte[])Bytes.Clone();
        }

        // ================= 文本 / 头参数 =================

        public void SetTitle(string value) { if (value == Title) return; WriteBlock(TitleOffset, TextBlockSize, value); Title = value; }
        public void SetBrief(string value) { if (value == Brief) return; WriteBlock(BriefOffset, TextBlockSize, value); Brief = value; }
        public void SetVictory(string value) { if (value == Victory) return; WriteBlock(VictoryOffset, TextBlockSize, value); Victory = value; }
        public void SetDefeat(string value) { if (value == Defeat) return; WriteBlock(DefeatOffset, TextBlockSize, value); Defeat = value; }
        public void SetDescription(string value) { if (value == Description) return; WriteBlock(DescriptionOffset, 0x104, value); Description = value; }

        private void WriteBlock(int offset, int size, string value)
        {
            byte[] encoded = TextCodec.Encode(value ?? string.Empty);
            int n = Math.Min(encoded.Length, size - 1);
            Array.Clear(Bytes, offset, size);
            Array.Copy(encoded, 0, Bytes, offset, n);
            Bytes[offset + n] = 0;
        }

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

        public uint GetFund(int team)
        {
            if (team < 0 || team > 6) return 0;
            return BitConverter.ToUInt32(Bytes, FundsOffset + team * 4);
        }

        public void SetFund(int team, uint value)
        {
            if (team < 0 || team > 6) return;
            byte[] buf = BitConverter.GetBytes(value);
            Array.Copy(buf, 0, Bytes, FundsOffset + team * 4, 4);
        }

        /// <summary>读入时的资金值（用于改动对比）。</summary>
        public uint GetOriginalFund(int team)
        {
            if (team < 0 || team > 6) return 0;
            return BitConverter.ToUInt32(Original, FundsOffset + team * 4);
        }

        // ================= 网格（W×H×5，行优先 x 外层 y 内层） =================

        public int CellOffset(int x, int y)
        {
            if (x < 0 || y < 0 || x >= W || y >= H) return -1;
            return GridOffset + (x * (int)H + y) * 5;
        }

        public byte GetCellByte(int x, int y, int index)
        {
            int off = CellOffset(x, y);
            return off < 0 || index < 0 || index > 4 ? (byte)0 : Bytes[off + index];
        }

        public bool SetCellByte(int x, int y, int index, byte value)
        {
            int off = CellOffset(x, y);
            if (off < 0 || index < 0 || index > 4) return false;
            if (Bytes[off + index] == value) return false;
            Bytes[off + index] = value;
            return true;
        }

        // ================= 城市（0x168；城市索引与 .mis 一一对应） =================

        public int CityOffset(int index)
        {
            return index < 0 || index >= CityOffsets.Count ? -1 : CityOffsets[index];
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
            WriteBlock(off, 0x20, value);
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
        public uint GetCityField2C(int index) { return GetCityField(index, 0x2C); }
        public uint GetCityBuilding(int index, int slot)
        {
            return slot < 0 || slot > 7 ? 0 : GetCityField(index, 0x34 + slot * 4);
        }

        public void SetCityOwner(int index, uint value) { SetCityField(index, 0x20, value); }
        public void SetCityX(int index, uint value) { SetCityField(index, 0x24, value); }
        public void SetCityY(int index, uint value) { SetCityField(index, 0x28, value); }
        public void SetCityBuilding(int index, int slot, uint value)
        {
            if (slot >= 0 && slot <= 7) SetCityField(index, 0x34 + slot * 4, value);
        }

        public int GetCityTotalLevel(int index)
        {
            int n = 0;
            for (int i = 0; i < 8; i++) n += (int)GetCityBuilding(index, i);
            return n;
        }

        public bool HasCityExtra(int index)
        {
            return index >= 0 && index < CityHasExtra.Count && CityHasExtra[index];
        }

        /// <summary>城市后可选 0x34C 记录的偏移；没有返回 -1。</summary>
        public int CityExtraOffset(int index)
        {
            int off = CityOffset(index);
            if (off < 0 || !HasCityExtra(index)) return -1;
            return off + CitySize;
        }

        // ================= 单位（0x34C） =================

        public int UnitOffset(int index)
        {
            return index < 0 || index >= UnitOffsets.Count ? -1 : UnitOffsets[index];
        }

        public string GetUnitName(int index)
        {
            int off = UnitOffset(index);
            return off < 0 ? string.Empty : TextCodec.DecodeZ(Bytes, off + 0x24, 0x20);
        }

        public void SetUnitName(int index, string value)
        {
            int off = UnitOffset(index);
            if (off >= 0) WriteBlock(off + 0x24, 0x20, value);
        }

        public string GetUnitCommander(int index)
        {
            int off = UnitOffset(index);
            return off < 0 ? string.Empty : TextCodec.DecodeZ(Bytes, off + 0x44, 0x20);
        }

        public void SetUnitCommander(int index, string value)
        {
            int off = UnitOffset(index);
            if (off >= 0) WriteBlock(off + 0x44, 0x20, value);
        }

        public uint GetUnitField(int index, int offset)
        {
            int off = UnitOffset(index);
            return off < 0 ? 0 : BitConverter.ToUInt32(Bytes, off + offset);
        }

        public void SetUnitField(int index, int offset, uint value)
        {
            int off = UnitOffset(index);
            if (off < 0) return;
            byte[] buf = BitConverter.GetBytes(value);
            Array.Copy(buf, 0, Bytes, off + offset, 4);
        }

        public bool HasUnitExtra(int index)
        {
            return index >= 0 && index < UnitHasExtra.Count && UnitHasExtra[index];
        }

        public int UnitExtraOffset(int index)
        {
            int off = UnitOffset(index);
            if (off < 0 || !HasUnitExtra(index)) return -1;
            return off + UnitSize;
        }

        // ================= 附加 0xFC =================

        public int ExtraOffset(int index)
        {
            return index < 0 || index >= ExtraOffsets.Count ? -1 : ExtraOffsets[index];
        }

        public string GetExtraName(int index)
        {
            int off = ExtraOffset(index);
            return off < 0 ? string.Empty : TextCodec.DecodeZ(Bytes, off, 0x20);
        }

        public uint GetExtraField(int index, int offset)
        {
            int off = ExtraOffset(index);
            return off < 0 ? 0 : BitConverter.ToUInt32(Bytes, off + offset);
        }
    }
}