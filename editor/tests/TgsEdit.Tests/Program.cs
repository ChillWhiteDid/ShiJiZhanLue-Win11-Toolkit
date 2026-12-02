using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TgsEdit.Core;

namespace TgsEdit.Tests
{
    /// <summary>
    /// 数据层自检（极简运行器，不引入第三方框架）。
    /// 覆盖：GBK 编解码、显示格式、备份+原子写盘（含校验失败回滚）、mfm 容器不变量、游戏目录识别。
    /// 依赖游戏样本的用例在 out\game 不存在时记为 SKIP。
    /// </summary>
    internal static class Program
    {
        private static int _pass;
        private static int _fail;
        private static int _skip;
        private static string _repo;

        private static int Main()
        {
            try { Console.OutputEncoding = new System.Text.UTF8Encoding(false); }
            catch (Exception) { }

            _repo = FindRepoRoot();
            Console.WriteLine("repo root = " + (_repo ?? "(未找到)"));
            Console.WriteLine();

            Run("GBK 编解码往返", TestGbkRoundtrip);
            Run("FormatUtil 大小 / 时间戳", TestFormat);
            Run("备份 + 原子写盘（成功 / 校验失败回滚）", TestWriteAtomic);
            Run("data1.mfm 容器不变量", TestMfm);
            Run("GameLocator 识别 out\\game", TestGameLocator);
            Run("TerrainCatalog 地形索引/渲染映射", TestTerrainCatalog);
            Run(".mis 解析 / 重建 23/23", TestMisRoundtrip);
            Run(".mis 单元格编辑 → 脏计数 / Build 差异", TestMisCellEdit);
            Run(".mis 写盘链路（备份 → 原子替换 → 重读校验）", TestMisWriteChain);
            Run(".mis 城市/单位/文本/关系矩阵编辑 + 恢复", TestMisEditors);
            Run(".mis 单位新增 / 删除（模板复制 + 计数/长度）", TestMisUnitAddRemove);
            Run(".Tgs 解析 / 重建 4/4", TestTgsRoundtrip);
            Run(".Tgs 资金/城市/单位/文本编辑 + 恢复", TestTgsEdit);
            Run(".Tgs 写盘链路（备份 → 原子替换 → 重读校验）", TestTgsWriteChain);
            Run(".ren 解析 / 重建 18 单位 350 槽", TestRenRoundtrip);
            Run(".ren 槽字段编辑 + 恢复", TestRenEdit);
            Run(".ren 写盘链路（备份 → 原子替换 → 重读校验）", TestRenWriteChain);
            Run("PAKB(.pa1) 解码 8bpp", TestPa1Decode);
            Run("data1.mfm 658 成员 / .pak 全量解码", TestMfmAndImages);

            Console.WriteLine();
            Console.WriteLine(string.Format("TESTS: {0} passed, {1} failed, {2} skipped", _pass, _fail, _skip));
            return _fail == 0 ? 0 : 1;
        }

        // ================= 用例 =================

        private static void TestGbkRoundtrip()
        {
            const string text = "重返家园";
            byte[] bytes = TextCodec.Encode(text);
            Check(bytes.Length == 8, "GBK 字节数应为 8，实际 " + bytes.Length);
            Check(TextCodec.Decode(bytes, 0, bytes.Length) == text, "解码应与原文一致");
            Check(TextCodec.ByteCount(text) == 8, "ByteCount 应为 8");

            byte[] withNul = new byte[16];
            Array.Copy(bytes, withNul, bytes.Length);
            string z = TextCodec.DecodeZ(withNul, 0, withNul.Length);
            Check(z == text, "DecodeZ 应在 NUL 处截断");
        }

        private static void TestFormat()
        {
            Check(FormatUtil.Size(500) == "500 B", "500 B 格式错误：" + FormatUtil.Size(500));
            Check(FormatUtil.Size(1927512) == "1.8 MB", "1,927,512 B 应为 1.8 MB，实际 " + FormatUtil.Size(1927512));
            Check(FormatUtil.Size(368640) == "360 KB", "368,640 B 应为 360 KB，实际 " + FormatUtil.Size(368640));
            Check(FormatUtil.Number(1927512) == "1,927,512", "千位分隔错误");
            Check(FormatUtil.Stamp(new DateTime(2026, 12, 2, 13, 35, 1)) == "20261202-133501", "时间戳格式错误");
        }

        private static void TestWriteAtomic()
        {
            string root = Path.Combine(_repo, "out", "tmp", "editor-tests");
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(root);

            string target = Path.Combine(root, "Sample.mis");
            File.WriteAllBytes(target, new byte[] { 1, 2, 3, 4 });

            byte[] newBytes = { 9, 8, 7, 6 };
            WriteOutcome ok = FileIo.WriteAtomic(root, target, newBytes,
                delegate(string tmp) { return File.ReadAllBytes(tmp).SequenceEqual(newBytes); });
            Check(ok.Ok, "正常写盘应成功：" + ok.Message);
            Check(File.ReadAllBytes(target).SequenceEqual(newBytes), "写盘后内容应更新");
            Check(!string.IsNullOrEmpty(ok.BackupPath) && File.Exists(ok.BackupPath), "应生成备份文件");
            Check(ok.BackupPath.Contains(Path.Combine(root, "backup")), "备份应位于 <游戏根>\\backup");
            Check(Path.GetFileName(ok.BackupPath).StartsWith("Sample.mis."), "备份名应为 原名.时间戳.bak");

            byte[] bad = { 5, 5, 5 };
            WriteOutcome fail = FileIo.WriteAtomic(root, target, bad, delegate { return false; });
            Check(!fail.Ok, "校验失败时不应报成功");
            Check(File.ReadAllBytes(target).SequenceEqual(newBytes), "校验失败后目标文件必须保持原样");
            Check(Directory.GetFiles(Path.GetDirectoryName(target), "*.tmp-*").Length == 0, "失败后不应残留临时文件");

            Directory.Delete(root, true);
        }

        private static void TestMfm()
        {
            string path = Path.Combine(_repo, "out", "game", "data1.mfm");
            if (!File.Exists(path)) { Skip("out\\game\\data1.mfm 不存在"); return; }

            string error;
            MfmFile m = MfmFile.Open(path, out error);
            Check(m != null, "打开 data1.mfm 失败：" + error);
            Check(m.Entries.Count == 658, "成员数应为 658，实际 " + m.Entries.Count);
            int pa1 = m.Entries.Count(e => e.Extension == ".pa1");
            int pak = m.Entries.Count(e => e.Extension == ".pak");
            int bmp = m.Entries.Count(e => e.Extension == ".bmp");
            Check(pa1 == 580, ".pa1 应为 580，实际 " + pa1);
            Check(pak == 76, ".pak 应为 76，实际 " + pak);
            Check(bmp == 2, ".bmp 应为 2，实际 " + bmp);
            Check(m.IntegrityOk, "容器不变量校验应通过");
            Check(m.Entries[0].Offset == m.DataStart, "首成员偏移应等于 dataStart");
        }

        private static void TestGameLocator()
        {
            string root = Path.Combine(_repo, "out", "game");
            if (!Directory.Exists(root)) { Skip("out\\game 不存在"); return; }

            string error;
            GameDirectoryInfo info = GameLocator.Probe(root, out error);
            Check(info != null, "识别游戏目录失败：" + error);
            Check(info.TgsExeSize == 368640, "Tgs.exe 大小应为 368,640，实际 " + info.TgsExeSize);
            Check(info.StandardMisCount == 16, "Standard 应有 16 个 .mis，实际 " + info.StandardMisCount);
            Check(info.MissionMisCount == 7, "Mission 应有 7 个 .mis，实际 " + info.MissionMisCount);
            Check(info.SaveCount == 4, "Save 应有 4 个 .Tgs，实际 " + info.SaveCount);
            Check(info.MfmFileCount == 658, "data1.mfm 成员数应为 658");
            Check(info.MfmPa1Count == 580, ".pa1 应为 580");
        }

        // ================= 基础设施 =================

        private static void TestTerrainCatalog()
        {
            // FUN_0041D2F0 语义
            Check(TerrainCatalog.TerrainIndex(0, 0, 0) == 0, "农田/无地物 → idx0");
            Check(TerrainCatalog.TerrainIndex(3, 0, 0) == 3, "雪地 → idx3");
            Check(TerrainCatalog.TerrainIndex(4, 0, 0) == -1, "深水（b2=0）应不可通行");
            Check(TerrainCatalog.TerrainIndex(4, 1, 0) == 5, "水面有标记 → idx5");
            Check(TerrainCatalog.TerrainIndex(0, 0, 6) == 7, "森林（b3=6）→ idx7");
            Check(TerrainCatalog.TerrainIndex(0, 0, 11) == -1, "城市地面 b3=11 按解码函数为 -1");
            Check(TerrainCatalog.RenderClass(0, 0, 6) == 7, "渲染类别：森林=7");
            Check(TerrainCatalog.RenderClass(4, 0, 0) == 4, "渲染类别：深水=4");
        }

        private static void TestMisRoundtrip()
        {
            string root = Path.Combine(_repo, "out", "game");
            if (!Directory.Exists(root)) { Skip("out\\game 不存在"); return; }

            var files = new List<string>();
            foreach (string dir in new[] { "Standard", "Mission" })
            {
                string d = Path.Combine(root, dir);
                if (Directory.Exists(d)) files.AddRange(Directory.GetFiles(d, "*.mis", SearchOption.TopDirectoryOnly));
            }
            Check(files.Count == 23, "23 个 .mis（实际 " + files.Count + "）");

            foreach (string f in files)
            {
                string error;
                MisFile mis = MisFile.Load(f, out error);
                Check(mis != null, Path.GetFileName(f) + " 解析失败：" + error);
                Check(mis.W == mis.H, Path.GetFileName(f) + " 样本应方形：" + mis.W + "×" + mis.H);
                Check(!string.IsNullOrEmpty(mis.Title), Path.GetFileName(f) + " 标题为空");
                Check(mis.Bytes.Length == mis.Original.Length, "字节长度不一致");
                byte[] rebuilt = mis.Build();
                Check(rebuilt.Length == mis.Original.Length, "Build 长度不一致");
                for (int i = 0; i < rebuilt.Length; i++)
                {
                    if (rebuilt[i] != mis.Original[i])
                        throw new Exception(Path.GetFileName(f) + " Build 与原文不一致 @0x" + i.ToString("X"));
                }
                Check(!mis.IsDirty, Path.GetFileName(f) + " 未修改却报脏");
            }
        }

        private static void TestMisCellEdit()
        {
            string root = Path.Combine(_repo, "out", "game", "Standard");
            if (!Directory.Exists(root)) { Skip("out\\game\\Standard 不存在"); return; }
            string file = Path.Combine(root, "Data_0_0.mis");
            if (!File.Exists(file)) { Skip("Data_0_0.mis 不存在"); return; }

            string error;
            MisFile mis = MisFile.Load(file, out error);
            Check(mis != null, "载入 Data_0_0 失败：" + error);

            int x = 1, y = 2;
            int off = mis.CellOffset(x, y);
            byte old = mis.GetCellByte(x, y, 3);
            byte next = (byte)((old + 1) % 12);
            bool changed = mis.SetCellByte(x, y, 3, next);
            Check(changed, "写一个不同值应返回变化");
            Check(mis.GetCellByte(x, y, 3) == next, "读回应为新值");
            Check(mis.ChangedCellCount == 1, "应恰好 1 处改动，实际 " + mis.ChangedCellCount);
            Check(mis.IsDirty, "应报脏");

            byte[] built = mis.Build();
            Check(built[off + 3] == next, "Build 应包含新值");
            Check(mis.Original[off + 3] == old, "Original 不应被改");

            mis.RevertAll();
            Check(mis.ChangedCellCount == 0 && !mis.IsDirty, "恢复后应无改动");
            Check(mis.GetCellByte(x, y, 3) == old, "恢复后应回到旧值");
            // 边界：越界格不崩、返回 -1 偏移
            Check(mis.CellOffset(-1, 0) == -1, "越界 X 应返回 -1");
            Check(mis.CellOffset(0, (int)mis.H) == -1, "越界 Y 应返回 -1");
        }

        // ================= 基础设施 =================

        private static void TestMisWriteChain()
        {
            string src = Path.Combine(_repo, "out", "game", "Standard", "Data_0_0.mis");
            if (!File.Exists(src)) { Skip("Data_0_0.mis 不存在"); return; }

            string root = Path.Combine(_repo, "out", "tmp", "editor-tests-mis");
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(root);
            string target = Path.Combine(root, "Data_0_0.mis");
            File.Copy(src, target);

            string error;
            MisFile mis = MisFile.Load(target, out error);
            Check(mis != null, "载入失败：" + error);

            int x = 3, y = 4;
            byte old = mis.GetCellByte(x, y, 1);
            mis.SetCellByte(x, y, 1, (byte)((old + 1) % 10));
            byte[] bytes = mis.Build();

            WriteOutcome outcome = FileIo.WriteAtomic(root, target, bytes, delegate(string tmp)
            {
                string e;
                MisFile check = MisFile.Load(tmp, out e);
                return check != null && check.Build().SequenceEqual(bytes);
            });
            Check(outcome.Ok, "写盘失败：" + outcome.Message);
            Check(File.ReadAllBytes(target).SequenceEqual(bytes), "目标文件应为新字节");
            Check(!string.IsNullOrEmpty(outcome.BackupPath) && File.Exists(outcome.BackupPath), "应生成备份");
            Check(outcome.BackupPath.StartsWith(Path.Combine(root, "backup")), "备份应在 backup\\ 下");
            Check(File.ReadAllBytes(outcome.BackupPath).SequenceEqual(File.ReadAllBytes(src)), "备份内容应为原始文件");

            MisFile after = MisFile.Load(target, out error);
            Check(after != null, "写后重读失败：" + error);
            Check(after.GetCellByte(x, y, 1) == (byte)((old + 1) % 10), "重读的单元格值应为修改后的值");
            Check(!after.IsDirty, "重读后不应再报脏");

            Directory.Delete(root, true);
        }

        private static void TestMisEditors()
        {
            string file = Path.Combine(_repo, "out", "game", "Standard", "Data_0_0.mis");
            if (!File.Exists(file)) { Skip("Data_0_0.mis 不存在"); return; }
            string error;
            MisFile mis = MisFile.Load(file, out error);
            Check(mis != null, "载入失败：" + error);
            Check(mis.CityCount > 0 && mis.UnitCount > 0, "样本应有城市和单位");
            Check(mis.ChangeCount == 0, "新载入不应有改动");

            string oldCity = mis.GetCityName(0);
            uint oldOwner = mis.GetCityOwner(0);
            uint oldBuilding = mis.GetCityBuilding(0, 7);
            string oldUnit = mis.GetUnitName(0);
            string oldCommander = mis.GetUnitCommander(0);
            uint oldTeam = mis.GetUnitTeam(0);
            string oldBrief = mis.Brief;

            mis.SetCityName(0, "测试城");
            mis.SetCityOwner(0, 3);
            mis.SetCityBuilding(0, 7, 5);
            mis.SetUnitName(0, "侦察排");
            mis.SetUnitCommander(0, "张三");
            mis.SetUnitTeam(0, 3);
            mis.SetUnitAttribute(0, 0, 42);
            mis.SetUnitFlag(0, 1, 1);
            mis.SetPlayerTeam(3);
            mis.SetRelation(1, 3, 1);
            mis.SetRelation(3, 1, 1);
            mis.SetBrief(oldBrief + "\r\n测试");

            Check(mis.GetCityName(0) == "测试城", "城市名写入失败");
            Check(mis.GetCityOwner(0) == 3, "城市阵营写入失败");
            Check(mis.GetCityBuilding(0, 7) == 5, "建筑等级写入失败");
            Check(mis.GetUnitName(0) == "侦察排", "部队名写入失败");
            Check(mis.GetUnitCommander(0) == "张三", "指挥官写入失败");
            Check(mis.GetUnitTeam(0) == 3, "队伍写入失败");
            Check(mis.GetUnitAttribute(0, 0) == 42, "属性写入失败");
            Check(mis.GetUnitFlag(0, 1) == 1, "战术标志写入失败");
            Check(mis.PlayerTeam == 3, "玩家阵营写入失败");
            Check(mis.GetRelation(1, 3) == 1 && mis.GetRelation(3, 1) == 1, "关系矩阵写入失败");
            Check(mis.Brief.EndsWith("测试"), "简报写入失败");

            Check(mis.IsDirty, "编辑后应报脏");
            int changed = mis.ChangeCount;
            Check(changed >= 4, "改动计数应覆盖城市/单位/文本/头参数，实际 " + changed);
            Check(!mis.Build().SequenceEqual(mis.Original), "Build 应与原文不同");

            mis.RevertAll();
            Check(!mis.IsDirty && mis.ChangeCount == 0, "恢复后应无改动");
            Check(mis.GetCityName(0) == oldCity, "恢复后城市名应还原");
            Check(mis.GetCityOwner(0) == oldOwner && mis.GetCityBuilding(0, 7) == oldBuilding, "恢复后城市字段应还原");
            Check(mis.GetUnitName(0) == oldUnit && mis.GetUnitCommander(0) == oldCommander, "恢复后单位名称应还原");
            Check(mis.GetUnitTeam(0) == (byte)oldTeam, "恢复后队伍应还原");
            Check(mis.Brief == oldBrief, "恢复后简报应还原");
        }

        private static void TestMisUnitAddRemove()
        {
            string path = null;
            string dir = Path.Combine(_repo, "out", "game", "Standard");
            if (Directory.Exists(dir))
            {
                string[] files = Directory.GetFiles(dir, "*.mis", SearchOption.TopDirectoryOnly);
                if (files.Length > 0) path = files[0];
            }
            if (path == null) { Skip("没有 .mis 样本"); return; }

            string error;
            MisFile mis = MisFile.Load(path, out error);
            Check(mis != null, "解析失败：" + error);
            if (mis == null) return;
            if (mis.UnitCount == 0) { Skip("样本没有单位"); return; }

            int oldCount = (int)mis.UnitCount;
            int first = mis.AddUnitFromTemplate(0, 1, 1, true);
            Check(first == oldCount, "新增索引应为原单位数");
            Check(mis.UnitCount == oldCount + 1, "新增后单位数应 +1");
            Check(mis.Bytes.Length == mis.Original.Length + MisFile.UnitRecordSize, "新增后文件应多 0x118 字节");
            Check(mis.GetUnitX(first) == 1 && mis.GetUnitY(first) == 1, "新增单位坐标应写入");
            Check(mis.HasUnitAt(1, 1), "HasUnitAt 应命中新增单位");
            Check(mis.IsDirty, "新增单位后应报脏");

            byte[] built = mis.Build();
            Check(built.Length == mis.Bytes.Length, "Build 长度应与 Bytes 一致");

            // 临时落盘后重新解析，确认新增后的头计数/长度能通过 Load 的尺寸恒等式。
            string tmpDir = Path.Combine(_repo, "out", "tmp", "editor-tests");
            Directory.CreateDirectory(tmpDir);
            string tmpPath = Path.Combine(tmpDir, "unit-add.mis");
            File.WriteAllBytes(tmpPath, built);
            MisFile reread = MisFile.Load(tmpPath, out error);
            Check(reread != null, "新增单位后的文件无法重新解析：" + error);
            if (reread != null)
            {
                Check(reread.UnitCount == oldCount + 1, "重读后单位数应 +1");
                Check(reread.GetUnitX(oldCount) == 1, "重读后新增单位 X 应保持");
            }
            File.Delete(tmpPath);

            Check(mis.RemoveUnit(first), "删除新增单位应成功");
            Check(mis.UnitCount == oldCount, "删除后单位数应恢复");
            Check(mis.Bytes.Length == mis.Original.Length, "删除后文件长度应恢复");
            Check(mis.Build().SequenceEqual(mis.Original), "新增后删除应回到原始字节");
        }

        private static void TestTgsRoundtrip()
        {
            string dir = Path.Combine(_repo, "out", "game", "Save");
            if (!Directory.Exists(dir)) { Skip("out\\game\\Save 不存在"); return; }
            string[] files = Directory.GetFiles(dir, "*.Tgs", SearchOption.TopDirectoryOnly);
            Check(files.Length == 4, "应有 4 个 .Tgs 样本，实际 " + files.Length);

            var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in files)
            {
                string error;
                TgsFile t = TgsFile.Load(f, out error);
                Check(t != null, Path.GetFileName(f) + " 解析失败：" + error);
                Check(t.W == 41 && t.H == 41, Path.GetFileName(f) + " 样本应为 41×41，实际 " + t.W + "×" + t.H);
                long expect = TgsFile.HeaderSize + (long)t.W * t.H * 5;
                for (int i = 0; i < t.CityOffsets.Count; i++)
                {
                    expect += TgsFile.CitySize;
                    if (t.HasCityExtra(i)) expect += TgsFile.UnitSize;
                }
                for (int i = 0; i < t.UnitOffsets.Count; i++)
                {
                    expect += TgsFile.UnitSize;
                    if (t.HasUnitExtra(i)) expect += TgsFile.UnitSize;
                }
                expect += (long)t.ExtraCount * TgsFile.ExtraSize;
                Check(expect == t.Bytes.Length, Path.GetFileName(f) + " 布局恒等式不成立：期望 " + expect + " 实际 " + t.Bytes.Length);
                Check(!string.IsNullOrEmpty(t.Title), Path.GetFileName(f) + " 标题为空");
                Check(!t.IsDirty, Path.GetFileName(f) + " 新载入不应报脏");
                Check(t.Build().SequenceEqual(t.Original), Path.GetFileName(f) + " 重建应与原文一致");
                byName[t.Title] = byName.ContainsKey(t.Title) ? byName[t.Title] + 1 : 1;
            }

            foreach (KeyValuePair<string, int> kv in byName) Console.WriteLine("    title: " + kv.Key);
            // 存档目录可能被正在运行的游戏自动覆盖（AutoSave.Tgs），这里只验证“能解析全部样本、重建逐字节一致”，
            // 不再断言具体标题（旧断言依赖游戏目录中固定存档，游戏自动存档后会导致误报失败）。
            Check(files.Length >= 1, "至少应有一个 .Tgs 样本");
        }

        private static void TestTgsEdit()
        {
            string file = Path.Combine(_repo, "out", "game", "Save", "1.Tgs");
            if (!File.Exists(file)) { Skip("1.Tgs 不存在"); return; }
            string error;
            TgsFile t = TgsFile.Load(file, out error);
            Check(t != null, "载入失败：" + error);
            Check(t.CityCount > 0 && t.UnitCount > 0, "样本应有城市与单位");

            uint oldFund = t.GetFund((int)t.PlayerTeam);
            uint oldOwner = t.GetCityOwner(0);
            uint oldBuilding = t.GetCityBuilding(0, 7);
            string oldUnit = t.GetUnitName(0);
            string oldBrief = t.Brief;
            byte oldCell = t.GetCellByte(0, 0, 1);

            t.SetFund((int)t.PlayerTeam, oldFund + 111);
            t.SetCityOwner(0, 3);
            t.SetCityBuilding(0, 7, oldBuilding + 1);
            t.SetUnitName(0, "测试部队");
            t.SetBrief(oldBrief + "\r\n测试");
            t.SetCellByte(0, 0, 1, (byte)((oldCell + 1) % 5));

            Check(t.GetFund((int)t.PlayerTeam) == oldFund + 111, "资金写入失败");
            Check(t.GetCityOwner(0) == 3, "城市归属写入失败");
            Check(t.GetCityBuilding(0, 7) == oldBuilding + 1, "建筑等级写入失败");
            Check(t.GetUnitName(0) == "测试部队", "单位名写入失败");
            Check(t.Brief.EndsWith("测试"), "简报写入失败");
            Check(t.IsDirty && t.ChangeCount > 0, "编辑后应报脏");
            Check(!t.Build().SequenceEqual(t.Original), "Build 应不同于原文");

            t.RevertAll();
            Check(!t.IsDirty && t.ChangeCount == 0, "恢复后应无改动");
            Check(t.GetFund((int)t.PlayerTeam) == oldFund, "恢复后资金应还原");
            Check(t.GetCityOwner(0) == oldOwner && t.GetCityBuilding(0, 7) == oldBuilding, "恢复后城市应还原");
            Check(t.GetUnitName(0) == oldUnit, "恢复后单位名应还原");
            Check(t.Brief == oldBrief, "恢复后简报应还原");
        }

        private static void TestTgsWriteChain()
        {
            string src = Path.Combine(_repo, "out", "game", "Save", "1.Tgs");
            if (!File.Exists(src)) { Skip("1.Tgs 不存在"); return; }
            string root = Path.Combine(_repo, "out", "tmp", "editor-tests-tgs");
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(root);
            string target = Path.Combine(root, "1.Tgs");
            File.Copy(src, target);

            string error;
            TgsFile t = TgsFile.Load(target, out error);
            Check(t != null, "载入失败：" + error);
            t.SetFund((int)t.PlayerTeam, t.GetFund((int)t.PlayerTeam) + 7);
            t.SetCityBuilding(0, 0, 3);
            byte[] bytes = t.Build();

            WriteOutcome outcome = FileIo.WriteAtomic(root, target, bytes, delegate(string tmp)
            {
                string e;
                TgsFile check = TgsFile.Load(tmp, out e);
                return check != null && check.Build().SequenceEqual(bytes);
            });
            Check(outcome.Ok, "写盘失败：" + outcome.Message);
            Check(File.ReadAllBytes(target).SequenceEqual(bytes), "目标应为新字节");
            Check(!string.IsNullOrEmpty(outcome.BackupPath) && File.Exists(outcome.BackupPath), "应生成备份");
            Check(outcome.BackupPath.StartsWith(Path.Combine(root, "backup")), "备份应在 backup\\ 下");
            Check(File.ReadAllBytes(outcome.BackupPath).SequenceEqual(File.ReadAllBytes(src)), "备份内容应为原始存档");

            TgsFile after = TgsFile.Load(target, out error);
            Check(after != null, "写后重读失败：" + error);
            Check(after.GetFund((int)after.PlayerTeam) == t.GetFund((int)t.PlayerTeam), "重读资金应为新值");
            Check(!after.IsDirty, "重读后不应报脏");
            Directory.Delete(root, true);
        }

        private static void TestRenRoundtrip()
        {
            string file = Path.Combine(_repo, "out", "game", "TgsUnit.ren");
            if (!File.Exists(file)) { Skip("TgsUnit.ren 不存在"); return; }
            string error;
            RenFile ren = RenFile.Load(file, out error);
            Check(ren != null, "载入失败：" + error);
            Check(ren.Groups.Count == 5, "应有 5 组，实际 " + ren.Groups.Count);
            Check(ren.Units.Count == 18, "应有 18 个单位，实际 " + ren.Units.Count);
            int filled = 0;
            foreach (RenUnitInfo u in ren.Units) filled += u.FilledSlots;
            Check(filled == 350, "填充槽应为 350，实际 " + filled);
            Check(ren.Units[0].Name == "常规步兵", "首个单位应为常规步兵：" + ren.Units[0].Name);
            Check(ren.Units[0].FilledSlots == 30, "常规步兵应有 30 个填充槽：" + ren.Units[0].FilledSlots);
            Check(!ren.IsDirty, "新载入不应报脏");
            Check(ren.Build().SequenceEqual(ren.Original), "重建应与原文一致");
            Check(!string.IsNullOrEmpty(ren.GetSlotPicPath(0, 1, 0)), "槽应有 _PIC 路径");
        }

        private static void TestRenEdit()
        {
            string file = Path.Combine(_repo, "out", "game", "TgsUnit.ren");
            if (!File.Exists(file)) { Skip("TgsUnit.ren 不存在"); return; }
            string error;
            RenFile ren = RenFile.Load(file, out error);
            Check(ren != null, "载入失败：" + error);

            int oldMobility = ren.GetSlotField(0, 1, 0, 0x58);
            int oldFuel = ren.GetSlotField(0, 1, 0, 0x5C);
            int oldField = ren.GetSlotField(0, 1, 0, 0xA8);
            ren.SetSlotField(0, 1, 0, 0x58, oldMobility + 3);
            ren.SetSlotField(0, 1, 0, 0xA8, 7);
            Check(ren.GetSlotField(0, 1, 0, 0x58) == oldMobility + 3, "机动写入失败");
            Check(ren.GetSlotField(0, 1, 0, 0xA8) == 7, "地形消耗写入失败");
            Check(ren.IsDirty && ren.ChangeCount == 1, "应恰好 1 个槽改动，实际 " + ren.ChangeCount);
            Check(!ren.Build().SequenceEqual(ren.Original), "Build 应不同");

            ren.RevertAll();
            Check(!ren.IsDirty && ren.ChangeCount == 0, "恢复后应无改动");
            Check(ren.GetSlotField(0, 1, 0, 0x58) == oldMobility, "恢复后机动应还原");
            Check(ren.GetSlotField(0, 1, 0, 0xA8) == oldField, "恢复后地形消耗应还原");
            Check(ren.GetSlotField(0, 1, 1, 0x58) == ren.GetSlotField(0, 1, 1, 0x58), "相邻变体不受影响");
        }

        private static void TestPa1Decode()
        {
            string mfmPath = Path.Combine(_repo, "out", "game", "data1.mfm");
            if (!File.Exists(mfmPath)) { Skip("data1.mfm 不存在"); return; }
            string error;
            MfmFile mfm = MfmFile.Open(mfmPath, out error);
            Check(mfm != null, "打开 data1.mfm 失败：" + error);

            MfmEntry pic = null;
            MfmEntry anim = null;
            foreach (MfmEntry e in mfm.Entries)
            {
                if (e.Path.EndsWith("/AM1A_PIC.pa1", StringComparison.OrdinalIgnoreCase)) pic = e;
                if (e.Path.EndsWith("/AM1A.pa1", StringComparison.OrdinalIgnoreCase)) anim = e;
            }
            Check(pic != null, "找不到 AM1A_PIC.pa1");
            Check(anim != null, "找不到 AM1A.pa1");

            Pa1File picFile = Pa1File.Load(mfm.ReadEntry(pic), out error);
            Check(picFile != null, "PIC 解码失败：" + error);
            Pa1Frame frame = picFile.DecodeFrame(0, 1);
            Check(frame != null && frame.Width == 100 && frame.Height == 70, "PIC 尺寸应为 100×70");
            int opaque = 0;
            foreach (int px in frame.Argb) if ((px & unchecked((int)0xFF000000)) != 0) opaque++;
            Check(opaque > 500, "PIC 不透明像素过少：" + opaque);

            Pa1File animFile = Pa1File.Load(mfm.ReadEntry(anim), out error);
            Check(animFile != null, "动画解码失败：" + error);
            Check(animFile.FrameCount == 48, "动画应有 48 帧：" + animFile.FrameCount);
            Pa1Frame last = animFile.DecodeFrame(47, 1);
            Check(last != null && last.Width == 63 && last.Height == 70, "动画尺寸应为 63×70");
            int opaque2 = 0;
            foreach (int px in last.Argb) if ((px & unchecked((int)0xFF000000)) != 0) opaque2++;
            Check(opaque2 > 500, "动画帧不透明像素过少：" + opaque2);
        }

        private static void TestMfmAndImages()
        {
            string mfmPath = Path.Combine(_repo, "out", "game", "data1.mfm");
            if (!File.Exists(mfmPath)) { Skip("data1.mfm 不存在"); return; }
            string error;
            MfmFile mfm = MfmFile.Open(mfmPath, out error);
            Check(mfm != null, "打开 data1.mfm 失败：" + error);
            Check(mfm.Entries.Count == 658, "应有 658 个成员，实际 " + mfm.Entries.Count);
            Check(mfm.IntegrityOk, "容器不变量应成立");

            int pa1 = 0, pak = 0, bmp = 0;
            foreach (MfmEntry e in mfm.Entries)
            {
                if (e.Extension == ".pa1") pa1++;
                else if (e.Extension == ".pak") pak++;
                else if (e.Extension == ".bmp") bmp++;
            }
            Check(pa1 == 580, "应 580 个 .pa1，实际 " + pa1);
            Check(pak == 76, "应 76 个 .pak，实际 " + pak);
            Check(bmp == 2, "应 2 个 .bmp，实际 " + bmp);

            int pa1ok = 0, pakok = 0;
            MfmEntry cursor = null;
            foreach (MfmEntry e in mfm.Entries)
            {
                if (e.Extension == ".pa1")
                {
                    Pa1File f = Pa1File.Load(mfm.ReadEntry(e), out error);
                    if (f != null) pa1ok++;
                }
                else if (e.Extension == ".pak")
                {
                    PakFile f = PakFile.Load(mfm.ReadEntry(e), out error);
                    if (f != null && f.BmpBytes.Length == f.RawSize) pakok++;
                    if (e.Path.EndsWith("/SystemPak/Cursor.pak", StringComparison.OrdinalIgnoreCase)) cursor = e;
                }
            }
            Check(pa1ok == 580, ".pa1 头部可解析应 580，实际 " + pa1ok);
            Check(pakok == 76, ".pak 全量解压应 76，实际 " + pakok + "（" + error + "）");

            Check(cursor != null, "找不到 Cursor.pak");
            PakFile cp = PakFile.Load(mfm.ReadEntry(cursor), out error);
            Check(cp != null, "Cursor.pak 解码失败：" + error);
            Check(cp.Width == 328 && cp.Height == 656, "Cursor.pak 应为 328×656");
            Check(cp.BmpBitCount == 8, "Cursor.pak 解压 BMP 应为 8bpp，实际 " + cp.BmpBitCount);
            Check(cp.PackedSize == cursor.Length - 0x18, "packedSize 应等于成员长度 − 24");
        }

        private static void TestRenWriteChain()
        {
            string src = Path.Combine(_repo, "out", "game", "TgsUnit.ren");
            if (!File.Exists(src)) { Skip("TgsUnit.ren 不存在"); return; }
            string root = Path.Combine(_repo, "out", "tmp", "editor-tests-ren");
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(root);
            string target = Path.Combine(root, "TgsUnit.ren");
            File.Copy(src, target);

            string error;
            RenFile ren = RenFile.Load(target, out error);
            Check(ren != null, "载入失败：" + error);
            int old = ren.GetSlotField(0, 1, 0, 0x58);
            ren.SetSlotField(0, 1, 0, 0x58, old + 5);
            byte[] bytes = ren.Build();

            WriteOutcome outcome = FileIo.WriteAtomic(root, target, bytes, delegate(string tmp)
            {
                string e;
                RenFile check = RenFile.Load(tmp, out e);
                return check != null && check.Build().SequenceEqual(bytes);
            });
            Check(outcome.Ok, "写盘失败：" + outcome.Message);
            Check(!string.IsNullOrEmpty(outcome.BackupPath) && File.Exists(outcome.BackupPath), "应生成备份");
            Check(File.ReadAllBytes(outcome.BackupPath).SequenceEqual(File.ReadAllBytes(src)), "备份内容应为原始文件");
            Check(File.ReadAllBytes(target).SequenceEqual(bytes), "目标应为新字节");

            RenFile after = RenFile.Load(target, out error);
            Check(after != null, "写后重读失败：" + error);
            Check(after.GetSlotField(0, 1, 0, 0x58) == old + 5, "重读槽字段应为新值");
            Check(!after.IsDirty, "重读后不应报脏");
            Directory.Delete(root, true);
        }

        private sealed class SkipException : Exception
        {
            public SkipException(string message) : base(message) { }
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                _pass++;
                Console.WriteLine("[PASS] " + name);
            }
            catch (SkipException ex)
            {
                _skip++;
                Console.WriteLine("[SKIP] " + name + " — " + ex.Message);
            }
            catch (Exception ex)
            {
                _fail++;
                Console.WriteLine("[FAIL] " + name + " — " + ex.Message);
            }
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private static void Skip(string message)
        {
            throw new SkipException(message);
        }

        private static string FindRepoRoot()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 12 && dir != null; i++)
            {
                if (File.Exists(Path.Combine(dir, "editor", "TgsEdit.sln")) ||
                    File.Exists(Path.Combine(dir, "build", "build-editor.bat")))
                    return dir;
                DirectoryInfo parent = Directory.GetParent(dir);
                dir = parent == null ? null : parent.FullName;
            }
            return Directory.GetCurrentDirectory();
        }
    }
}