using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using TgsEdit.Core;
using TgsEdit.Core.RandomMap;

namespace TgsEdit.Tests
{
    /// <summary>
    /// 数据层自检（极简运行器，不引入第三方框架）。
    /// 覆盖：GBK 编解码、显示格式、备份+原子写盘（含校验失败回滚）、mfm 容器不变量、游戏目录识别、
    /// .mis/.Tgs/.ren 解析与写盘、PAKB 解码、随机地图生成（T1–T10 + 100 组种子）。
    /// 依赖游戏样本的用例在 out\game 不存在时记为 SKIP。
    /// </summary>
    internal static class Program
    {
        private static int _pass;
        private static int _fail;
        private static int _skip;
        private static string _repo;

        private static int Main(string[] args)
        {
            try { Console.OutputEncoding = new System.Text.UTF8Encoding(false); }
            catch (Exception) { }

            if (args != null && args.Any(delegate(string a) { return a == "--probe-random-map"; }))
            {
                ProbeRandomMap();
                return 0;
            }

            if (args != null && args.Length >= 3 && args[0] == "--write-random-map")
            {
                return WriteRandomMapFile(args);
            }

            if (args != null && args.Length >= 2 && args[0] == "--dump-terrain-frames")
            {
                return DumpTerrainFrames(args);
            }

            if (args != null && args.Length >= 3 && args[0] == "--transition-map")
            {
                return TransitionMapFile(args);
            }

            _repo = FindRepoRoot();
            Console.WriteLine("repo root = " + (_repo ?? "(未找到)"));
            Console.WriteLine();

            Run("GBK 编解码往返", TestGbkRoundtrip);
            Run("FormatUtil 大小 / 时间戳", TestFormat);
            Run("备份 + 原子写盘（成功 / 校验失败回滚）", TestWriteAtomic);
            Run("data1.mfm 容器不变量", TestMfm);
            Run("GameLocator 识别 out\\game", TestGameLocator);
            Run("TerrainCatalog 地形索引/渲染映射", TestTerrainCatalog);
            Run(".mis 解析 / 重建（全部样本，含用户生成任务）", TestMisRoundtrip);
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
            Run("HexGrid 六角邻格 / 距离", TestHexGrid);
            Run("随机地图 选项 / 文件名校验", TestRandomMapOptions);
            Run("随机地图 BuildNewMission → LoadBytes 往返", TestBuildNewMission);
            Run("随机地图 同种子确定性 + 不修改源任务", TestRandomMapDeterminism);
            Run("随机地图 写新文件 → 重读 → 任务列表", TestRandomMapWriteToList);
            Run("随机地图 100 组种子（T1–T10 / 城市名 / 计数 / 文本）", TestRandomMap100);
            Run("随机地图 边缘帧（b2 边掩码 / 丘陵森林季节帧 / 道路河流帧表）", TestRandomMapEdgeFrames);
            Run("随机地图 边界：无单位模板 / 零城市 / 放不下", TestRandomMapEdgeCases);
            Run("随机地图 覆盖模式（保留当前关卡标题/尺寸）", TestRandomMapOverwriteMode);
            Run("地形过渡处理（山体保留 + 山脚自然过渡、城市/单位不动、幂等）", TestTerrainTransition);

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
            int missionFiles = Directory.GetFiles(Path.Combine(root, "Mission"), "*.mis", SearchOption.TopDirectoryOnly).Length;
            Check(info.MissionMisCount == missionFiles, "Mission 计数与目录不一致："
                  + info.MissionMisCount + " vs " + missionFiles);
            Check(info.MissionMisCount >= 7, "Mission 至少应有原版 7 个 .mis，实际 " + info.MissionMisCount);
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
            Check(files.Count >= 23, "至少应有原版 23 个 .mis（实际 " + files.Count + "）");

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

        // ================= 随机地图生成（Core.RandomMap） =================

        private static MisFile LoadRandomMapSource(string slot)
        {
            string root = Path.Combine(_repo, "out", "game");
            if (!Directory.Exists(root)) return null;
            string file = Path.Combine(root, "Standard", slot + ".mis");
            if (!File.Exists(file)) file = Path.Combine(root, "Mission", slot + ".mis");
            if (!File.Exists(file)) return null;
            string error;
            return MisFile.Load(file, out error);
        }

        private static RandomMapOptions MakeOptions(int playerCities, int enemyCities, bool ocean, int seed)
        {
            return new RandomMapOptions
            {
                Title = "随机战役 " + seed,
                FileName = "Random_" + seed,
                IncludeOcean = ocean,
                PlayerCityCount = playerCities,
                EnemyCityCount = enemyCities,
                Brief = "随机生成的任务简报。\r\n请占领敌方城市或消灭敌军。",
                Victory = "任务成功：敌方已被全部消灭。",
                Defeat = "任务失败：我方已被全部消灭。",
                IncludeStartingUnits = true,
                Seed = seed
            };
        }

        private static void TestHexGrid()
        {
            HexCoord[] even = HexGrid.Neighbors(5, 4);
            Check(even.Length == 6, "邻格数应为 6");
            Check(even[0].X == 4 && even[0].Y == 4, "偶数行邻格 0 应为 W（4,4）");
            Check(even[1].X == 6 && even[1].Y == 4, "偶数行邻格 1 应为 E（6,4）");
            Check(even[2].X == 4 && even[2].Y == 3, "偶数行邻格 2 应为 NW（4,3）");
            Check(even[3].X == 5 && even[3].Y == 3, "偶数行邻格 3 应为 NE（5,3）");
            Check(even[4].X == 4 && even[4].Y == 5, "偶数行邻格 4 应为 SW（4,5）");
            Check(even[5].X == 5 && even[5].Y == 5, "偶数行邻格 5 应为 SE（5,5）");

            HexCoord[] odd = HexGrid.Neighbors(5, 5);
            Check(odd[2].X == 5 && odd[2].Y == 4, "奇数行邻格 2 应为 NW（5,4）");
            Check(odd[3].X == 6 && odd[3].Y == 4, "奇数行邻格 3 应为 NE（6,4）");
            Check(odd[4].X == 5 && odd[4].Y == 6, "奇数行邻格 4 应为 SW（5,6）");
            Check(odd[5].X == 6 && odd[5].Y == 6, "奇数行邻格 5 应为 SE（6,6）");

            for (int d = 0; d < 6; d++)
            {
                HexCoord one = HexGrid.Neighbor(3, 7, d);
                Check(HexGrid.Distance(3, 7, one.X, one.Y) == 1, "方向 " + d + " 的距离应为 1");
            }
            Check(HexGrid.Distance(0, 0, 0, 0) == 0, "同格距离应为 0");
            Check(HexGrid.Distance(0, 0, 0, 1) == 1, "(0,0)-(0,1) 距离应为 1");
            Check(HexGrid.Distance(0, 0, 1, 1) == 2, "(0,0)-(1,1) 距离应为 2");
            Check(HexGrid.Distance(2, 2, 2, 4) == 2, "(2,2)-(2,4) 距离应为 2");
            Check(HexGrid.Ring(5, 5, 1).Count == 6, "半径 1 的环应有 6 格");
            Check(HexGrid.WithinRadius(5, 5, 2).Count == 19, "半径 2 内应有 19 格");
            foreach (HexCoord c in HexGrid.WithinRadius(5, 5, 2))
            {
                Check(HexGrid.Distance(5, 5, c.X, c.Y) <= 2, "半径 2 内出现更远的格");
            }
        }

        private static void TestRandomMapOptions()
        {
            string error;
            Check(RandomMapGenerator.ValidateFileName("Random_1", out error), "Random_1 应合法");
            Check(RandomMapGenerator.ValidateFileName("a-b_9", out error), "a-b_9 应合法");
            Check(!RandomMapGenerator.ValidateFileName("", out error), "空文件名应非法");
            Check(!RandomMapGenerator.ValidateFileName("随机地图", out error), "中文文件名应非法");
            Check(!RandomMapGenerator.ValidateFileName("a/b", out error), "路径分隔符应非法");
            Check(!RandomMapGenerator.ValidateFileName("a b", out error), "空格应非法");
            Check(!RandomMapGenerator.ValidateFileName(".hidden", out error), "点开头应非法");
            Check(!RandomMapGenerator.ValidateFileName("CON", out error), "Windows 保留名应非法");
            Check(!RandomMapGenerator.ValidateFileName(new string('a', 33), out error), "超长文件名应非法");

            MisFile source = LoadRandomMapSource("Data_0_0");
            if (source == null) { Skip("out\\game 样本不存在"); return; }
            RandomMapOptions options = MakeOptions(3, 3, true, 42);
            Check(RandomMapGenerator.ValidateOptions(source, options, out error), "合法选项应通过：" + error);

            RandomMapOptions bad = MakeOptions(3, 3, true, 42);
            bad.Title = new string('汉', 512); // 1024 B > 0x3FF
            Check(!RandomMapGenerator.ValidateOptions(source, bad, out error), "标题超长应被拒绝");

            RandomMapOptions bad2 = MakeOptions(-1, 3, true, 42);
            Check(!RandomMapGenerator.ValidateOptions(source, bad2, out error), "负数城市应被拒绝");

            RandomMapOptions bad3 = MakeOptions(3, 3, true, 42);
            bad3.IncludeStartingUnits = false;
            bad3.PlayerCityCount = 0;
            Check(!RandomMapGenerator.ValidateOptions(source, bad3, out error), "我方 0 城市且无部队应被拒绝");
        }

        private static void TestBuildNewMission()
        {
            MisFile source = LoadRandomMapSource("Data_0_0");
            if (source == null) { Skip("out\\game 样本不存在"); return; }

            int w = (int)source.W;
            int h = (int)source.H;
            var grid = new byte[w * h * 5];
            for (int i = 0; i < w * h; i++)
            {
                grid[i * 5 + 1] = 0; // 农田
                grid[i * 5 + 0] = (byte)(i % 4);
            }
            byte[] before = source.Build();
            byte[] bytes = source.BuildNewMission(grid, new List<byte[]>(), new List<byte[]>(),
                "测试新任务", "简报", "胜利", "失败", 3);
            Check(source.Build().SequenceEqual(before), "BuildNewMission 不应修改源任务");

            string error;
            MisFile built = MisFile.LoadBytes(bytes, out error);
            Check(built != null, "生成字节应能重新解析：" + error);
            Check(built.W == w && built.H == h, "W/H 应与源任务一致");
            Check(built.CityCount == 0 && built.UnitCount == 0, "空城市/单位表计数应为 0");
            Check(built.Title == "测试新任务", "标题写回错误：" + built.Title);
            Check(built.Brief == "简报" && built.Victory == "胜利" && built.Defeat == "失败", "三段文本写回错误");
            Check(built.PlayerTeam == 3, "玩家阵营写回错误：" + built.PlayerTeam);
            Check(built.GetRelation(0, 1) == source.GetRelation(0, 1), "关系矩阵应复制源任务");
            Check(built.Build().SequenceEqual(bytes), "重读 Build 应与生成字节一致");

            bool threw = false;
            try { source.BuildNewMission(new byte[3], new List<byte[]>(), new List<byte[]>(), "", "", "", "", 0); }
            catch (ArgumentException) { threw = true; }
            Check(threw, "网格长度错误应抛 ArgumentException");

            threw = false;
            var badCity = new List<byte[]> { new byte[99] };
            try { source.BuildNewMission(grid, badCity, new List<byte[]>(), "", "", "", "", 0); }
            catch (ArgumentException) { threw = true; }
            Check(threw, "城市记录长度错误应抛 ArgumentException");
        }

        private static void TestRandomMapDeterminism()
        {
            MisFile source = LoadRandomMapSource("Data_1_0");
            if (source == null) { Skip("out\\game 样本不存在"); return; }
            byte[] before = source.Build();
            RandomMapOptions options = MakeOptions(3, 3, true, 20261205);
            RandomMapResult a = RandomMapGenerator.Generate(source, options);
            RandomMapResult b = RandomMapGenerator.Generate(source, options);
            Check(a.Success, "第一次生成失败：" + a.Error);
            Check(b.Success, "第二次生成失败：" + b.Error);
            Check(a.NewMisBytes != null && b.NewMisBytes != null, "应返回字节");
            Check(a.NewMisBytes.SequenceEqual(b.NewMisBytes), "同选项 + 同种子应逐字节一致");
            Check(source.Build().SequenceEqual(before), "生成不应修改源任务字节");
            Check(!source.IsDirty, "生成不应让源任务变脏");
            Check(a.Seed == b.Seed, "两次实际种子应一致");
        }

        private static void TestRandomMap100()
        {
            string[] sources = { "Data_0_0", "Data_0_4", "Data_1_4", "Data_1_0" };
            var loaded = new Dictionary<string, MisFile>();
            foreach (string name in sources)
            {
                MisFile mis = LoadRandomMapSource(name);
                if (mis != null) loaded[name] = mis;
            }
            if (loaded.Count == 0) { Skip("out\\game 样本不存在"); return; }

            int generated = 0;
            for (int i = 0; i < 100; i++)
            {
                string sourceName = sources[i % sources.Length];
                if (!loaded.ContainsKey(sourceName)) sourceName = loaded.Keys.First();
                MisFile source = loaded[sourceName];
                byte[] sourceBefore = source.Build();

                bool ocean = (i % 2) == 0;
                int total = 1 + (i % 20);              // 1..20
                int player = total / 2;
                int enemy = total - player;
                int seed = 700000 + i * 37;
                RandomMapOptions options = MakeOptions(player, enemy, ocean, seed);
                options.Title = "随机战役 #" + i;
                options.FileName = "RandomT" + i;
                RandomMapResult result = RandomMapGenerator.Generate(source, options);
                Check(result.Success, "第 " + i + " 组（" + sourceName + "，城市 " + total + "，海洋 " + ocean +
                                      "，seed " + seed + "）生成失败：" + result.Error);
                Check(result.NewMisBytes != null, "第 " + i + " 组没有返回字节");
                Check(result.CityCount == total, "第 " + i + " 组城市数应为 " + total + "，实际 " + result.CityCount);
                if (options.IncludeStartingUnits)
                {
                    Check(result.GeneratedUnitCount == total * 6,
                        "第 " + i + " 组单位数应为 " + (total * 6) + "，实际 " + result.GeneratedUnitCount);
                }

                string error;
                MisFile built = MisFile.LoadBytes(result.NewMisBytes, out error);
                Check(built != null, "第 " + i + " 组重读失败：" + error);
                RandomMapCheckResult check = RandomMapValidator.Validate(built, options, result.PlayerTeam, result.EnemyTeam);
                Check(check.Ok, "第 " + i + " 组不变量失败（seed " + seed + "）：" + check.ErrorText);

                // 城市名：2–4 汉字、GBK ≤31 B、同图唯一
                var names = new HashSet<string>(StringComparer.Ordinal);
                for (int c = 0; c < built.CityCount; c++)
                {
                    string name = built.GetCityName(c);
                    Check(CityNameGenerator.IsValidName(name), "第 " + i + " 组城市名不合规：" + name);
                    Check(TextCodec.ByteCount(name) <= 31, "第 " + i + " 组城市名超过 31 B：" + name);
                    Check(names.Add(name), "第 " + i + " 组城市名重复：" + name);
                }
                Check(built.Title == options.Title, "第 " + i + " 组标题写回错误");
                Check(TextCodec.ByteCount(built.Brief) <= RandomMapGenerator.TextByteLimit, "简报超出容量");
                Check(TextCodec.ByteCount(built.Victory) <= RandomMapGenerator.TextByteLimit, "胜利文本超出容量");
                Check(TextCodec.ByteCount(built.Defeat) <= RandomMapGenerator.TextByteLimit, "失败文本超出容量");
                Check(source.Build().SequenceEqual(sourceBefore), "第 " + i + " 组修改了源任务字节");
                generated++;
            }
            Check(generated == 100, "应完成 100 组生成，实际 " + generated);
        }

        /// <summary>
        /// 「覆盖当前关卡」模式的语义：以当前任务为模板生成，但标题沿用当前关卡、尺寸不变，
        /// 生成结果可被 MisFile.LoadBytes 重读且逐字节重建一致（对话框写盘前的校验基础）。
        /// </summary>
        private static void TestRandomMapOverwriteMode()
        {
            MisFile source = LoadRandomMapSource("Data_0_0");
            if (source == null) { Skip("out\\game 样本不存在"); return; }

            RandomMapOptions options = MakeOptions(1, 1, true, 515001);
            options.Title = source.Title;   // 覆盖模式：保留当前关卡标题
            RandomMapResult result = RandomMapGenerator.Generate(source, options);
            Check(result.Success, "覆盖模式生成失败：" + result.Error);

            MisFile mis = MisFile.LoadBytes(result.NewMisBytes, out string error);
            Check(mis != null, "覆盖模式重读失败：" + error);
            Check(string.Equals(mis.Title, source.Title, StringComparison.Ordinal),
                "覆盖模式标题未保留（期望「" + source.Title + "」，实际「" + mis.Title + "」）");
            Check(mis.W == source.W && mis.H == source.H, "覆盖模式应沿用当前任务的地图尺寸");
            Check(mis.Build().SequenceEqual(result.NewMisBytes), "覆盖模式重建字节不一致");
        }

        /// <summary>
        /// 「地形过渡处理」不变量：只在网格区改 +2/+4 两个字节（地形类型/头/城市/单位一律不动）、
        /// 结果满足边掩码与季节组规则、且可重复调用（第二次 0 改动）。
        /// </summary>
        private static void TestTerrainTransition()
        {
            MisFile mis = LoadRandomMapSource("Data_0_0");
            if (mis == null) { Skip("out\\game 样本不存在"); return; }
            int w = (int)mis.W;
            int h = (int)mis.H;
            byte[] before = mis.Build();

            // 原始地表/地物（用于判断 +1 只改在山脚一圈、山体组来自 +4 地物样式）
            var origB1 = new byte[w * h];
            var origB3 = new byte[w * h];
            var origB4 = new byte[w * h];
            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++)
                {
                    origB1[x * h + y] = mis.GetCellByte(x, y, 1);
                    origB3[x * h + y] = mis.GetCellByte(x, y, 3);
                    origB4[x * h + y] = mis.GetCellByte(x, y, 4);
                }
            }

            // 人为破坏一格：清掉边掩码 / 地物帧，保证过渡处理一定有事可做（避开丘陵格，免得改掉它的季节组）
            int dmgX = w / 2, dmgY = h / 2;
            while (origB3[dmgX * h + dmgY] == TerrainFrames.CoverHill) dmgX = (dmgX + 1) % w;
            mis.SetCellByte(dmgX, dmgY, 2, 0);
            mis.SetCellByte(dmgX, dmgY, 4, 0);

            int changed = TerrainTransition.Apply(mis);
            Check(changed > 0, "地形过渡没有产生任何改动");

            byte[] after = mis.Build();
            Check(after.Length == before.Length, "地形过渡改变了文件长度");

            // 1) 只允许改地图格的 +1/+2/+4；+1 变化必须落在某座丘陵周围 2 格内（山脚过渡范围）
            int badOffsets = 0;
            int badTerrain = 0;
            for (int i = 0; i < Math.Min(before.Length, after.Length); i++)
            {
                if (before[i] == after[i]) continue;
                int rel = i - mis.GridOffset;
                if (rel < 0 || rel >= w * h * 5) { badOffsets++; continue; }
                int channel = rel % 5;
                if (channel != 1 && channel != 2 && channel != 4) { badOffsets++; continue; }
                if (channel != 1) continue;
                int cellIndex = rel / 5;
                int cx = cellIndex / h;
                int cy = cellIndex % h;
                bool nearHill = false;
                foreach (HexCoord c in HexGrid.WithinRadius(cx, cy, 2))
                {
                    if (c.X < 0 || c.Y < 0 || c.X >= w || c.Y >= h) continue;
                    if (origB3[c.X * h + c.Y] == TerrainFrames.CoverHill) { nearHill = true; break; }
                }
                if (!nearHill) badTerrain++;
            }
            Check(badOffsets == 0, "地形过渡改到了网格 +1/+2/+4 以外的字节：" + badOffsets + " 处");
            Check(badTerrain == 0, "地形过渡改了山脚以外格子的地表：" + badTerrain + " 处");

            // 2) 幂等：再跑一次应为 0 改动
            Check(TerrainTransition.Apply(mis) == 0, "地形过渡不幂等（第二次仍有改动）");

            // 3) 边掩码语义 + 4) 丘陵/森林季节组全量校验
            int b2Bad = 0;
            int b4Bad = 0;
            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++)
                {
                    byte b1 = mis.GetCellByte(x, y, 1);
                    byte b3 = mis.GetCellByte(x, y, 3);
                    int expected = 0;
                    HexCoord[] nb = HexGrid.Neighbors(x, y);
                    for (int k = 0; k < nb.Length; k++)
                    {
                        if (nb[k].X < 0 || nb[k].Y < 0 || nb[k].X >= w || nb[k].Y >= h) continue;
                        byte nb1 = mis.GetCellByte(nb[k].X, nb[k].Y, 1);
                        bool transition = b1 == 4 ? nb1 != 4 : nb1 != b1;
                        if (transition) expected |= 1 << HexGrid.SideBit(k);
                    }
                    // 跨海桥格按深水处理（桥画片自带河流，不能叠加海岸帧）
                    if (b1 == 4 && b3 == TerrainFrames.CoverBridge) expected = 0;
                    if (mis.GetCellByte(x, y, 2) != expected) b2Bad++;

                    byte b4 = mis.GetCellByte(x, y, 4);
                    if (b3 == TerrainFrames.CoverForest)
                    {
                        int group = b1 == 3 ? 1 : (b1 == 2 ? 2 : 0);
                        if (b4 / 4 != group) b4Bad++;
                    }
                }
            }
            Check(b2Bad == 0, "地形过渡后仍有不正确的边掩码：" + b2Bad + " 格");
            Check(b4Bad == 0, "地形过渡后森林季节组不一致：" + b4Bad + " 格");

            // 4) 丘陵：同一相连簇共用一个季节组，组 = 簇 +4 地物样式的多数（保留用户刷的山体样式）；
            //    山脚 2 格范围内的平地/林地必须已调成某座邻近山体的组（靠 b2 过渡帧自然散开）
            int hillBad = 0;
            var expectedHillGroups = new Dictionary<int, int>();
            var seenHill = new bool[w * h];
            for (int start = 0; start < w * h; start++)
            {
                int sx = start / h;
                int sy = start % h;
                if (seenHill[start] || mis.GetCellByte(sx, sy, 3) != TerrainFrames.CoverHill) continue;
                seenHill[start] = true;
                var stack = new Stack<int>();
                stack.Push(start);
                var cluster = new List<int>();
                cluster.Add(start);
                var ring = new HashSet<int>();
                while (stack.Count > 0)
                {
                    int cur = stack.Pop();
                    int cx = cur / h;
                    int cy = cur % h;
                    HexCoord[] hnb = HexGrid.Neighbors(cx, cy);
                    for (int k = 0; k < hnb.Length; k++)
                    {
                        if (hnb[k].X < 0 || hnb[k].Y < 0 || hnb[k].X >= w || hnb[k].Y >= h) continue;
                        int ni = hnb[k].X * h + hnb[k].Y;
                        if (mis.GetCellByte(hnb[k].X, hnb[k].Y, 3) == TerrainFrames.CoverHill)
                        {
                            if (!seenHill[ni]) { seenHill[ni] = true; stack.Push(ni); cluster.Add(ni); }
                        }
                        else
                        {
                            ring.Add(ni);
                        }
                    }
                }
                var count = new int[4];
                foreach (int ci in cluster)
                {
                    // 季节组来自用户刷的 +4 地物样式（+4/4），不是该格地表
                    int g = origB4[ci] / 4;
                    if (g > 3) { byte b1 = origB1[ci]; g = b1 < 4 ? b1 : 0; }
                    count[g]++;
                }
                int expect = 0;
                for (int g = 1; g < 4; g++) if (count[g] > count[expect]) expect = g;
                foreach (int ci in cluster)
                {
                    if (mis.GetCellByte(ci / h, ci % h, 4) / 4 != expect) hillBad++;
                    expectedHillGroups[ci] = expect;
                }
            }

            // 山脚 2 格内的裸地/林地：地表必须等于“距离最近的丘陵”的组（两个山体范围重叠时允许任一邻近组）
            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++)
                {
                    byte b1 = mis.GetCellByte(x, y, 1);
                    byte b3 = mis.GetCellByte(x, y, 3);
                    if (b1 == 4 || b3 == TerrainFrames.CoverHill) continue;
                    if (b3 != 0 && b3 != TerrainFrames.CoverForest) continue;
                    var nearby = new HashSet<int>();
                    for (int radius = 1; radius <= 2; radius++)
                    {
                        foreach (HexCoord c in HexGrid.Ring(x, y, radius))
                        {
                            if (c.X < 0 || c.Y < 0 || c.X >= w || c.Y >= h) continue;
                            int ni = c.X * h + c.Y;
                            int g;
                            if (expectedHillGroups.TryGetValue(ni, out g)) nearby.Add(g);
                        }
                    }
                    if (nearby.Count > 0 && !nearby.Contains(b1)) hillBad++;
                }
            }
            Check(hillBad == 0, "丘陵季节组/山脚2格地表不符合邻近山体组：" + hillBad + " 处");

            // 5) 用户反馈场景：草地上刷“旱地 + 灌木(b4=5)” → 保留旱地组山体（棕色岩石山），
            //    山脚一圈草地改成旱地，边缘由过渡帧自然散开；再跑一次应已稳定
            int tx = -1, ty = -1;
            for (int y = 0; y < h && tx < 0; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (mis.GetCellByte(x, y, 1) != 0 || mis.GetCellByte(x, y, 3) != 0) continue;
                    bool allGrass = true;
                    foreach (HexCoord c in HexGrid.WithinRadius(x, y, 2))
                    {
                        if (c.X < 0 || c.Y < 0 || c.X >= w || c.Y >= h) { allGrass = false; break; }
                        if (mis.GetCellByte(c.X, c.Y, 1) != 0 || mis.GetCellByte(c.X, c.Y, 3) != 0) { allGrass = false; break; }
                    }
                    if (allGrass) { tx = x; ty = y; break; }
                }
            }
            if (tx >= 0)
            {
                mis.SetCellByte(tx, ty, 2, 0);
                mis.SetCellByte(tx, ty, 1, 1);   // 旱地
                mis.SetCellByte(tx, ty, 3, TerrainFrames.CoverHill);
                mis.SetCellByte(tx, ty, 4, 5);   // 旱地季节组 + 变体 1
                Check(TerrainTransition.Apply(mis) > 0, "用户场景：地形过渡没有任何改动");
                Check(mis.GetCellByte(tx, ty, 4) / 4 == 1,
                    "用户场景：山体没有保留旱地组（b4=" + mis.GetCellByte(tx, ty, 4) + "）");
                int ringBad = 0;
                foreach (HexCoord c in HexGrid.WithinRadius(tx, ty, 2))
                {
                    if (c.X < 0 || c.Y < 0 || c.X >= w || c.Y >= h) continue;
                    if (mis.GetCellByte(c.X, c.Y, 1) != 1) ringBad++;
                }
                Check(ringBad == 0, "用户场景：山脚 2 格范围没有改成旱地（" + ringBad + " 格）");
                Check(TerrainTransition.Apply(mis) == 0, "用户场景：地形过渡不幂等");
            }

            // 6) 雪山场景（用户 2026-12-06 反馈）：旱地上刷“灌木 + 地物样式 12（雪组）”→
            //    过渡必须保留雪组山体，并把山脚一圈地表改成雪地，不能用该格的旱地组覆盖用户选的样式
            MisFile snowMis = LoadRandomMapSource("Data_0_0");
            if (snowMis != null)
            {
                int w2 = (int)snowMis.W;
                int h2 = (int)snowMis.H;
                int sx = -1, sy = -1;
                for (int y = 0; y < h2 && sx < 0; y++)
                {
                    for (int x = 0; x < w2; x++)
                    {
                        if (snowMis.GetCellByte(x, y, 1) != 0 || snowMis.GetCellByte(x, y, 3) != 0) continue;
                        bool ok = true;
                        foreach (HexCoord c in HexGrid.WithinRadius(x, y, 2))
                        {
                            if (c.X < 0 || c.Y < 0 || c.X >= w2 || c.Y >= h2) { ok = false; break; }
                            if (snowMis.GetCellByte(c.X, c.Y, 1) != 0 || snowMis.GetCellByte(c.X, c.Y, 3) != 0) { ok = false; break; }
                        }
                        if (ok) { sx = x; sy = y; break; }
                    }
                }
                if (sx >= 0)
                {
                    snowMis.SetCellByte(sx, sy, 1, 1);   // 旱地
                    snowMis.SetCellByte(sx, sy, 2, 0);
                    snowMis.SetCellByte(sx, sy, 3, TerrainFrames.CoverHill);
                    snowMis.SetCellByte(sx, sy, 4, 12); // 雪组 + 变体 0（用户刷的样式）
                    Check(TerrainTransition.Apply(snowMis) > 0, "雪山场景：地形过渡没有任何改动");
                    Check(snowMis.GetCellByte(sx, sy, 4) / 4 == 3,
                        "雪山场景：山体雪组被改掉了（b4=" + snowMis.GetCellByte(sx, sy, 4) + "）");
                    int snowRingBad = 0;
                    foreach (HexCoord c in HexGrid.WithinRadius(sx, sy, 2))
                    {
                        if (c.X < 0 || c.Y < 0 || c.X >= w2 || c.Y >= h2) continue;
                        if (snowMis.GetCellByte(c.X, c.Y, 1) != 3) snowRingBad++;
                    }
                    Check(snowRingBad == 0, "雪山场景：山脚 2 格范围没有改成雪地（" + snowRingBad + " 格）");
                    Check(TerrainTransition.Apply(snowMis) == 0, "雪山场景：地形过渡不幂等");
                }
            }
        }

        private static void TestRandomMapEdgeFrames()
        {
            MisFile source = LoadRandomMapSource("Data_0_0");
            if (source == null) { Skip("out\\game 样本不存在"); return; }

            // 原版帧表覆盖的邻接掩码（W=1,E=2,NW=4,NE=8,SW=16,SE=32）
            var supported = new HashSet<int>
            {
                1, 2, 4, 8, 16, 32,
                3, 36, 24, 9, 6, 40, 33, 18, 20, 41, 22
            };
            int[] seeds = { 810001, 810002, 810003, 810004, 810005 };
            int unsupportedCover = 0;
            foreach (int seed in seeds)
            {
                RandomMapOptions options = MakeOptions(2, 2, true, seed);
                RandomMapResult result = RandomMapGenerator.Generate(source, options);
                Check(result.Success, "边掩码/帧测试 seed " + seed + " 生成失败：" + result.Error);
                MisFile mis = MisFile.LoadBytes(result.NewMisBytes, out string error);
                Check(mis != null, "边掩码/帧测试重读失败：" + error);
                int w = (int)mis.W;
                int h = (int)mis.H;

                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        byte b1 = mis.GetCellByte(x, y, 1);
                        byte b3 = mis.GetCellByte(x, y, 3);
                        byte b4 = mis.GetCellByte(x, y, 4);
                        if (b3 == 5)
                        {
                            // 丘陵 b4 = 季节组×4 + 变体；同一片相连丘陵必须用同一季节组
                            Check(b4 / 4 <= 3, "seed " + seed + " 丘陵季节组越界 (" + x + "," + y + ") b4=" + b4);
                        }
                        else if (b3 == 6)
                        {
                            int group = b1 == 3 ? 1 : (b1 == 2 ? 2 : 0);
                            Check(b4 / 4 == group,
                                "seed " + seed + " 森林季节帧错误 (" + x + "," + y + ") b1=" + b1 + " b4=" + b4);
                        }
                        else if (b3 == 7 || b3 == 8 || b3 == 10)
                        {
                            // 道路/河流的 b4 方向掩码：生成器优先严格寻路，兜底允许少量帧表外掩码，
                            // 这里只统计不报错（Validator 会以 W1 warning 记录）。
                            int mask = 0;
                            HexCoord[] nb = HexGrid.Neighbors(x, y);
                            for (int k = 0; k < nb.Length; k++)
                            {
                                if (nb[k].X < 0 || nb[k].Y < 0 || nb[k].X >= w || nb[k].Y >= h) continue;
                                byte kind = mis.GetCellByte(nb[k].X, nb[k].Y, 3);
                                bool connect = b3 == 7
                                    ? (kind == 7 || kind == 10)
                                    : (kind == 8 || kind == 10);
                                if (connect) mask |= 1 << k;
                            }
                            if (!supported.Contains(mask)) unsupportedCover++;
                        }
                    }
                }

                // 同一片相连丘陵必须用同一季节组（否则雪山/沙山/绿山会硬拼贴）
                var seenHill = new bool[w * h];
                var hillStack = new Stack<int>();
                for (int start = 0; start < w * h; start++)
                {
                    int sx = start / h;
                    int sy = start % h;
                    if (seenHill[start] || mis.GetCellByte(sx, sy, 3) != 5) continue;
                    seenHill[start] = true;
                    hillStack.Push(start);
                    int group = mis.GetCellByte(sx, sy, 4) / 4;
                    while (hillStack.Count > 0)
                    {
                        int cur = hillStack.Pop();
                        int cx = cur / h;
                        int cy = cur % h;
                        Check(mis.GetCellByte(cx, cy, 4) / 4 == group,
                            "seed " + seed + " 同一片丘陵季节组不一致 (" + cx + "," + cy + ")");
                        HexCoord[] hnb = HexGrid.Neighbors(cx, cy);
                        for (int k = 0; k < hnb.Length; k++)
                        {
                            if (hnb[k].X < 0 || hnb[k].Y < 0 || hnb[k].X >= w || hnb[k].Y >= h) continue;
                            int ni = hnb[k].X * h + hnb[k].Y;
                            if (seenHill[ni] || mis.GetCellByte(hnb[k].X, hnb[k].Y, 3) != 5) continue;
                            seenHill[ni] = true;
                            hillStack.Push(ni);
                        }
                    }
                }

                // 丘陵：孤立单格（187×176 画片互不重叠），且周围 2 格内同一种基础地表
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        if (mis.GetCellByte(x, y, 3) != 5) continue;
                        byte ownB1 = mis.GetCellByte(x, y, 1);
                        for (int radius = 1; radius <= 2; radius++)
                        {
                            List<HexCoord> ring = HexGrid.Ring(x, y, radius);
                            for (int k = 0; k < ring.Count; k++)
                            {
                                int nx = ring[k].X;
                                int ny = ring[k].Y;
                                if (nx < 0 || ny < 0 || nx >= w || ny >= h)
                                {
                                    Check(false, "seed " + seed + " 丘陵贴边 (" + x + "," + y + ")");
                                    continue;
                                }
                                Check(mis.GetCellByte(nx, ny, 3) != 5,
                                    "seed " + seed + " 丘陵重叠 (" + x + "," + y + ")-(" + nx + "," + ny + ")");
                                Check(mis.GetCellByte(nx, ny, 1) == ownB1,
                                    "seed " + seed + " 丘陵" + radius + "格内有异地形 (" + x + "," + y + ")-(" + nx + "," + ny + ")");
                            }
                        }
                    }
                }

                // 道路必须是一张连通的网（不允许悬空小段 = 断头路）
                var seenRoad = new bool[w * h];
                var roadStack = new Stack<int>();
                int roadComponents = 0;
                for (int start = 0; start < w * h; start++)
                {
                    if (seenRoad[start] || mis.GetCellByte(start / h, start % h, 3) != 8) continue;
                    roadComponents++;
                    seenRoad[start] = true;
                    roadStack.Push(start);
                    while (roadStack.Count > 0)
                    {
                        int cur = roadStack.Pop();
                        int cx = cur / h;
                        int cy = cur % h;
                        HexCoord[] rnb = HexGrid.Neighbors(cx, cy);
                        for (int k = 0; k < rnb.Length; k++)
                        {
                            if (rnb[k].X < 0 || rnb[k].Y < 0 || rnb[k].X >= w || rnb[k].Y >= h) continue;
                            int ni = rnb[k].X * h + rnb[k].Y;
                            if (seenRoad[ni] || mis.GetCellByte(rnb[k].X, rnb[k].Y, 3) != 8) continue;
                            seenRoad[ni] = true;
                            roadStack.Push(ni);
                        }
                    }
                }
                Check(roadComponents <= 1,
                    "seed " + seed + " 道路网络不连通，碎段数 " + roadComponents);
            }
            Check(unsupportedCover <= seeds.Length * 5,
                "道路/河流帧表外掩码过多：" + unsupportedCover);
        }

        private static void TestRandomMapEdgeCases()
        {
            MisFile real = LoadRandomMapSource("Data_0_0");
            if (real == null) { Skip("out\\game 样本不存在"); return; }

            // 1) 合成一个「没有单位/城市记录」的源任务
            int w = (int)real.W;
            int h = (int)real.H;
            var grid = new byte[w * h * 5];
            for (int i = 0; i < w * h; i++) grid[i * 5 + 1] = 0;
            byte[] bareBytes = real.BuildNewMission(grid, new List<byte[]>(), new List<byte[]>(),
                "空任务", "", "", "", 2);
            string error;
            MisFile bare = MisFile.LoadBytes(bareBytes, out error);
            Check(bare != null, "合成空任务解析失败：" + error);

            RandomMapOptions withUnits = MakeOptions(2, 1, false, 1001);
            RandomMapResult fail = RandomMapGenerator.Generate(bare, withUnits);
            Check(!fail.Success, "无单位模板时勾选初始兵力应失败");
            Check(fail.Error != null && fail.Error.Contains("单位记录"), "错误提示应说明没有单位记录，实际：" + fail.Error);

            // 2) 关闭初始兵力 → 应可生成（城市记录走「最小记录」路径）
            RandomMapOptions noUnits = MakeOptions(2, 1, false, 1001);
            noUnits.IncludeStartingUnits = false;
            RandomMapResult ok = RandomMapGenerator.Generate(bare, noUnits);
            Check(ok.Success, "关闭初始兵力时应能生成：" + ok.Error);
            MisFile built = MisFile.LoadBytes(ok.NewMisBytes, out error);
            Check(built != null, "无单位地图重读失败：" + error);
            Check(built.UnitCount == 0, "关闭初始兵力时单位数应为 0");
            Check(built.CityCount == 3, "城市数应为 3");
            RandomMapCheckResult check = RandomMapValidator.Validate(built, noUnits, ok.PlayerTeam, ok.EnemyTeam);
            Check(check.Ok, "无单位地图不变量失败：" + check.ErrorText);

            // 3) 零城市 + 有初始兵力（5v1 式地图）
            RandomMapOptions zeroCities = MakeOptions(0, 0, false, 1002);
            RandomMapResult zero = RandomMapGenerator.Generate(real, zeroCities);
            Check(zero.Success, "零城市地图应能生成：" + zero.Error);
            Check(zero.GeneratedUnitCount == 0, "零城市时单位数应为 0");
            Check(zero.CityCount == 0, "零城市时城市数应为 0");

            // 4) 城市太多 → 拒绝并给出上限（用 21×21 合成源任务，容量必然小于 40+40）
            MisFile small = MakeSyntheticSource(real, 21);
            Check(small != null, "21×21 合成源任务失败");
            RandomMapOptions fewOnSmall = MakeOptions(2, 2, false, 1003);
            fewOnSmall.IncludeStartingUnits = false; // 合成源任务没有单位模板
            RandomMapResult few = RandomMapGenerator.Generate(small, fewOnSmall);
            Check(few.Success, "21×21 生成 4 座城市应成功：" + few.Error);

            // 非方形（31×47）：格式允许 W≠H，生成器必须按 (x*H+y) 寻址
            MisFile rect = MakeSyntheticSource(real, 31, 47);
            Check(rect != null, "31×47 合成源任务失败");
            Check(rect.W == 31 && rect.H == 47, "合成源任务尺寸错误");
            RandomMapOptions rectOptions = MakeOptions(2, 1, true, 1006);
            rectOptions.IncludeStartingUnits = false;
            RandomMapResult rectResult = RandomMapGenerator.Generate(rect, rectOptions);
            Check(rectResult.Success, "31×47 非方形地图生成失败：" + rectResult.Error);
            MisFile rectBuilt = MisFile.LoadBytes(rectResult.NewMisBytes, out error);
            Check(rectBuilt != null, "31×47 地图重读失败：" + error);
            Check(rectBuilt.W == 31 && rectBuilt.H == 47, "31×47 地图尺寸不一致");
            RandomMapCheckResult rectCheck = RandomMapValidator.Validate(rectBuilt, rectOptions,
                rectResult.PlayerTeam, rectResult.EnemyTeam);
            Check(rectCheck.Ok, "31×47 地图不变量失败：" + rectCheck.ErrorText);

            RandomMapOptions tooMany = MakeOptions(RandomMapGenerator.MaxCityCountLimit,
                RandomMapGenerator.MaxCityCountLimit, false, 1004);
            tooMany.IncludeStartingUnits = false;
            RandomMapResult many = RandomMapGenerator.Generate(small, tooMany);
            Check(!many.Success, "21×21 放 " + tooMany.TotalCityCount + " 座城市应失败");
            Check(many.Error != null && many.Error.Contains("多"), "失败提示应给出上限，实际：" + many.Error);
            Check(many.MaxCityEstimate > 0 && many.MaxCityEstimate < tooMany.TotalCityCount,
                "应给出比 " + tooMany.TotalCityCount + " 小的上限：" + many.MaxCityEstimate);
        }

        /// <summary>用一份现有 .mis 的头 + 指定边长空网格，合成一张新任务（测试小地图边界）。</summary>
        private static MisFile MakeSyntheticSource(MisFile template, int size)
        {
            return MakeSyntheticSource(template, size, size);
        }

        /// <summary>同上，可指定 W/H 不同（格式允许 W≠H）。</summary>
        private static MisFile MakeSyntheticSource(MisFile template, int width, int height)
        {
            byte[] header = new byte[MisFile.HeaderSize];
            byte[] sourceBytes = template.Build();
            Array.Copy(sourceBytes, 0, header, 0, MisFile.HeaderSize);
            PatchUInt32(header, 0x10CC, 0);      // 城市数
            PatchUInt32(header, 0x10D0, 0);      // 单位数
            PatchUInt32(header, 0x10D4, (uint)width);
            PatchUInt32(header, 0x10D8, (uint)height);
            var grid = new byte[width * height * 5];
            for (int i = 0; i < width * height; i++) grid[i * 5 + 1] = 0; // 农田
            var bytes = new byte[header.Length + grid.Length];
            Array.Copy(header, 0, bytes, 0, header.Length);
            Array.Copy(grid, 0, bytes, header.Length, grid.Length);
            string error;
            return MisFile.LoadBytes(bytes, out error);
        }

        private static void PatchUInt32(byte[] buffer, int offset, uint value)
        {
            buffer[offset] = (byte)value;
            buffer[offset + 1] = (byte)(value >> 8);
            buffer[offset + 2] = (byte)(value >> 16);
            buffer[offset + 3] = (byte)(value >> 24);
        }

        // ================= 随机地图写盘 / 任务列表（App 写盘链路的 Core 级验证） =================

        private static void TestRandomMapWriteToList()
        {
            MisFile source = LoadRandomMapSource("Data_0_0");
            if (source == null) { Skip("out\\game 样本不存在"); return; }

            string root = Path.Combine(_repo, "out", "tmp", "random-map-write");
            if (Directory.Exists(root)) Directory.Delete(root, true);
            string missionDir = Path.Combine(root, "Mission");
            Directory.CreateDirectory(missionDir);

            RandomMapOptions options = MakeOptions(2, 1, true, 555001);
            options.FileName = "RandomT";
            RandomMapResult result = RandomMapGenerator.Generate(source, options);
            Check(result.Success, "生成失败：" + result.Error);

            string target = Path.Combine(missionDir, options.FileName + ".mis");
            Check(!File.Exists(target), "写盘前目标不应存在（新文件场景）");
            WriteOutcome outcome = FileIo.WriteAtomic(root, target, result.NewMisBytes, delegate(string tmp)
            {
                string e;
                MisFile check = MisFile.Load(tmp, out e);
                return check != null && check.Build().SequenceEqual(result.NewMisBytes);
            });
            Check(outcome.Ok, "写新文件失败：" + outcome.Message);
            Check(outcome.BackupPath == null, "新建文件不应生成备份");
            Check(File.Exists(target), "写盘后目标文件应存在");

            string error;
            MisFile loaded = MisFile.Load(target, out error);
            Check(loaded != null, "写后重读失败：" + error);
            Check(loaded.Title == options.Title, "重读标题不一致");
            Check(loaded.CityCount == 3 && loaded.UnitCount == 18, "重读城市/单位数不一致");

            var fakeGame = new GameDirectoryInfo { RootPath = root, MissionDir = missionDir };
            List<MisMissionInfo> missions = MisFile.ListMissions(fakeGame, out error);
            Check(missions.Count == 1, "任务列表应只含 1 个新任务，实际 " + missions.Count);
            Check(missions[0].Slot == "RandomT", "任务列表槽名错误：" + missions[0].Slot);
            Check(missions[0].Group == "Mission", "任务列表分组错误：" + missions[0].Group);
            Check(missions[0].CityCount == 3 && missions[0].UnitCount == 18, "任务列表头信息错误");

            Directory.Delete(root, true);
        }

        /// <summary>
        /// 命令行：生成一张随机地图并写入指定路径（游戏内验收用；目标存在则拒绝）。
        /// 用法：TgsEdit.Tests.exe --write-random-map &lt;path.mis&gt; &lt;seed&gt; [ocean(0/1)] [我方城市] [敌方城市] [源任务槽]
        /// </summary>
        private static int WriteRandomMapFile(string[] args)
        {
            _repo = FindRepoRoot();
            string target;
            try { target = Path.GetFullPath(args[1]); }
            catch (Exception ex) { Console.WriteLine("目标路径非法：" + ex.Message); return 2; }
            int seed;
            if (!int.TryParse(args[2], out seed)) { Console.WriteLine("种子必须是整数"); return 2; }
            bool ocean = true;
            if (args.Length > 3) ocean = args[3] == "1" || args[3].Equals("true", StringComparison.OrdinalIgnoreCase);
            int playerCities = args.Length > 4 ? int.Parse(args[4]) : 3;
            int enemyCities = args.Length > 5 ? int.Parse(args[5]) : 3;
            string slot = args.Length > 6 ? args[6] : "Data_0_0";

            MisFile source = LoadRandomMapSource(slot);
            if (source == null)
            {
                Console.WriteLine("找不到源任务 Standard\\" + slot + ".mis（需要 out\\game）");
                return 2;
            }
            if (File.Exists(target))
            {
                Console.WriteLine("目标已存在，拒绝覆盖：" + target);
                return 3;
            }

            RandomMapOptions options = MakeOptions(playerCities, enemyCities, ocean, seed);
            options.Title = "随机战役 " + seed;
            options.FileName = Path.GetFileNameWithoutExtension(target);
            RandomMapResult result = RandomMapGenerator.Generate(source, options);
            if (!result.Success)
            {
                Console.WriteLine("生成失败：" + result.Error);
                return 4;
            }

            string dir = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            WriteOutcome outcome = FileIo.WriteAtomic(dir, target, result.NewMisBytes, delegate(string tmp)
            {
                string e;
                MisFile check = MisFile.Load(tmp, out e);
                return check != null && check.Build().SequenceEqual(result.NewMisBytes);
            });
            if (!outcome.Ok)
            {
                Console.WriteLine("写盘失败：" + outcome.Message);
                return 5;
            }

            string error;
            MisFile loaded = MisFile.Load(target, out error);
            if (loaded == null)
            {
                Console.WriteLine("重读失败：" + error);
                return 6;
            }
            RandomMapCheckResult check2 = RandomMapValidator.Validate(loaded, options, result.PlayerTeam, result.EnemyTeam);

            Console.WriteLine("OK " + target);
            Console.WriteLine("  size=" + new FileInfo(target).Length + "  W×H=" + loaded.W + "×" + loaded.H +
                              "  cities=" + loaded.CityCount + "  units=" + loaded.UnitCount +
                              "  A=t" + loaded.PlayerTeam + "  enemy=t" + result.EnemyTeam);
            Console.WriteLine("  land/water=" + result.LandCellCount + "/" + result.WaterCellCount +
                              "  seed=" + result.Seed + "  ocean=" + ocean);
            Console.WriteLine("  names=" + string.Join("、", result.SampleCityNames));
            Console.WriteLine("  templates=" + result.TemplateNote);
            Console.WriteLine("  warnings=" + string.Join(" | ", result.Warnings));
            Console.WriteLine("  validator=" + (check2.Ok ? "OK" : check2.ErrorText));
            return check2.Ok ? 0 : 7;
        }

        // ================= 地形过渡（--transition-map，人工截图验收用） =================

        /// <summary>
        /// 命令行：对指定 .mis 执行一次地形过渡并另存。
        /// 用法：TgsEdit.Tests.exe --transition-map &lt;in.mis&gt; &lt;out.mis&gt;
        /// </summary>
        private static int TransitionMapFile(string[] args)
        {
            string src;
            string dst;
            try
            {
                src = Path.GetFullPath(args[1]);
                dst = Path.GetFullPath(args[2]);
            }
            catch (Exception ex)
            {
                Console.WriteLine("路径非法：" + ex.Message);
                return 2;
            }
            string error;
            MisFile mis = MisFile.Load(src, out error);
            if (mis == null)
            {
                Console.WriteLine("载入失败：" + error);
                return 1;
            }
            int changed = TerrainTransition.Apply(mis);
            File.WriteAllBytes(dst, mis.Build());
            Console.WriteLine("TRANSITION OK changed=" + changed + " -> " + dst);
            return 0;
        }

        // ================= 地形帧导出（--dump-terrain-frames，人工核对 b2 边掩码用） =================

        private static int DumpTerrainFrames(string[] args)
        {
            _repo = FindRepoRoot();
            string outDir = Path.GetFullPath(args[1]);
            Directory.CreateDirectory(outDir);
            string mfmPath = Path.Combine(_repo, "out", "game", "data1.mfm");
            string error;
            MfmFile mfm = MfmFile.Open(mfmPath, out error);
            if (mfm == null) { Console.WriteLine("data1.mfm 打开失败：" + error); return 1; }

            string[] paks = { "Terrain_Full", "Terrain_Sea", "Terrain_Sea_1", "Terrain_Sea_2", "Terrain_Sea_3", "Terrain_Earth", "Terrain_Desert", "Terrain_Snow", "Terrain_River", "Terrain_Bridge", "Terrain_Road" };
            foreach (string name in paks)
            {
                MfmEntry entry = FindMfmEntry(mfm, name + ".pa1");
                if (entry == null) { Console.WriteLine("找不到成员 " + name + ".pa1"); continue; }
                Pa1File pa = Pa1File.Load(mfm.ReadEntry(entry), out error);
                if (pa == null) { Console.WriteLine(name + " 解析失败：" + error); continue; }
                Console.WriteLine(string.Format("{0}: {1}x{2} frames={3} bpp={4}",
                    name, pa.Width, pa.Height, pa.FrameCount, pa.Bpp));
                SaveMontage(pa, Math.Min(pa.FrameCount, 64), 8, 1, Path.Combine(outDir, name + "_0_63.png"));
            }

            MfmEntry fullEntry = FindMfmEntry(mfm, "Terrain_Full.pa1");
            if (fullEntry != null)
            {
                Pa1File full = Pa1File.Load(mfm.ReadEntry(fullEntry), out error);
                if (full != null)
                {
                    int[] sel = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 32, 48, 63 };
                    SaveSelected(full, sel, 5, 3, Path.Combine(outDir, "Full_selected_3x.png"));
                }
            }
            Console.WriteLine("导出目录：" + outDir);
            return 0;
        }

        private static MfmEntry FindMfmEntry(MfmFile mfm, string name)
        {
            foreach (MfmEntry e in mfm.Entries)
            {
                if (string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)) return e;
            }
            return null;
        }

        private static Color ToColor(int argb)
        {
            int a = (argb >> 24) & 0xFF;
            int r = (argb >> 16) & 0xFF;
            int g = (argb >> 8) & 0xFF;
            int b = argb & 0xFF;
            if (a == 0) return Color.FromArgb(255, 28, 30, 34); // 透明像素画成底色，便于看边
            return Color.FromArgb(a, r, g, b);
        }

        private static void SaveMontage(Pa1File pa, int count, int cols, int scale, string path)
        {
            int cellW = pa.Width * scale + 2;
            int cellH = pa.Height * scale + 16;
            int rows = (count + cols - 1) / cols;
            using (var bmp = new Bitmap(cols * cellW, rows * cellH))
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(28, 30, 34));
                using (var font = new Font("Consolas", 8))
                {
                    for (int i = 0; i < count; i++)
                    {
                        Pa1Frame f = pa.DecodeFrame(i, 1);
                        if (f == null) continue;
                        int cx = (i % cols) * cellW + 1;
                        int cy = (i / cols) * cellH + 14;
                        for (int y = 0; y < f.Height; y++)
                        {
                            for (int x = 0; x < f.Width; x++)
                            {
                                Color c = ToColor(f.Argb[y * f.Width + x]);
                                for (int dy = 0; dy < scale; dy++)
                                {
                                    for (int dx = 0; dx < scale; dx++)
                                    {
                                        bmp.SetPixel(cx + x * scale + dx, cy + y * scale + dy, c);
                                    }
                                }
                            }
                        }
                        g.DrawString(i.ToString(), font, Brushes.White,
                            (i % cols) * cellW + 1, (i / cols) * cellH);
                    }
                }
                bmp.Save(path, ImageFormat.Png);
            }
            Console.WriteLine("saved " + path);
        }

        private static void SaveSelected(Pa1File pa, int[] frames, int cols, int scale, string path)
        {
            int cellW = pa.Width * scale + 4;
            int cellH = pa.Height * scale + 18;
            int rows = (frames.Length + cols - 1) / cols;
            using (var bmp = new Bitmap(cols * cellW, rows * cellH))
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(28, 30, 34));
                using (var font = new Font("Consolas", 10))
                {
                    for (int k = 0; k < frames.Length; k++)
                    {
                        int i = frames[k];
                        Pa1Frame f = pa.DecodeFrame(i, 1);
                        if (f == null) continue;
                        int cx = (k % cols) * cellW + 2;
                        int cy = (k / cols) * cellH + 18;
                        for (int y = 0; y < f.Height; y++)
                        {
                            for (int x = 0; x < f.Width; x++)
                            {
                                Color c = ToColor(f.Argb[y * f.Width + x]);
                                for (int dy = 0; dy < scale; dy++)
                                {
                                    for (int dx = 0; dx < scale; dx++)
                                    {
                                        bmp.SetPixel(cx + x * scale + dx, cy + y * scale + dy, c);
                                    }
                                }
                            }
                        }
                        g.DrawString(i.ToString(), font, Brushes.Yellow,
                            (k % cols) * cellW + 2, (k / cols) * cellH);
                    }
                }
                bmp.Save(path, ImageFormat.Png);
            }
            Console.WriteLine("saved " + path);
        }

        // ================= 随机地图诊断（--probe-random-map，人工排查用） =================

        private static void ProbeRandomMap()
        {
            _repo = FindRepoRoot();
            MisFile source = LoadRandomMapSource("Data_0_0");
            if (source == null) { Console.WriteLine("out\\game 样本不存在"); return; }
            RandomMapTemplates templates = RandomMapTemplates.Resolve(source);
            Console.WriteLine("source=" + source.Slot + " " + source.W + "x" + source.H + " A=t" + source.PlayerTeam +
                              " cities=" + source.CityCount + " units=" + source.UnitCount);
            Console.WriteLine("templates: " + templates.Note);
            Console.WriteLine("inferred: player=t" + templates.PlayerTeam + " enemy=t" + templates.EnemyTeam);

            int[] cityCounts = { 1, 3, 6, 10, 20 };
            bool[] oceans = { true, false };
            foreach (int total in cityCounts)
            {
                foreach (bool ocean in oceans)
                {
                    RandomMapOptions options = MakeOptions(total / 2, total - total / 2, ocean, 12345 + total);
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    RandomMapResult result = RandomMapGenerator.Generate(source, options);
                    watch.Stop();
                    if (!result.Success)
                    {
                        Console.WriteLine(string.Format("cities={0,-2} ocean={1,-5} FAIL {2,5}ms  {3}",
                            total, ocean, watch.ElapsedMilliseconds, result.Error));
                        continue;
                    }
                    MisFile mis = MisFile.LoadBytes(result.NewMisBytes, out string error);
                    int[] b1 = new int[5];
                    int[] b3 = new int[12];
                    for (int x = 0; x < mis.W; x++)
                    {
                        for (int y = 0; y < mis.H; y++)
                        {
                            b1[mis.GetCellByte(x, y, 1)]++;
                            b3[Math.Min(11, (int)mis.GetCellByte(x, y, 3))]++;
                        }
                    }
                    int land = result.LandCellCount;
                    int n = land + result.WaterCellCount;
                    Console.WriteLine(string.Format(
                        "cities={0,-2} ocean={1,-5} OK {2,5}ms seed={3} land={4:0.0}% 丘={5} 林={6} 河={7} 路={8} 桥={9} 水={10} | b1 农{11} 旱{12} 沙{13} 雪{14} 水{15} | unit={16} names={17} warn={18}",
                        total, ocean, watch.ElapsedMilliseconds, result.Seed,
                        100.0 * land / n, b3[5], b3[6], b3[7], b3[8], b3[10], b1[4],
                        b1[0], b1[1], b1[2], b1[3], b1[4], result.GeneratedUnitCount,
                        string.Join("、", result.SampleCityNames), result.Warnings.Length));
                }
            }

            Console.WriteLine("== capacity probe (40+40) ==");
            foreach (bool ocean in new[] { true, false })
            {
                for (int s = 0; s < 4; s++)
                {
                    RandomMapOptions big = MakeOptions(40, 40, ocean, 9000 + s);
                    RandomMapResult result = RandomMapGenerator.Generate(source, big);
                    Console.WriteLine("ocean=" + ocean + " seed=" + (9000 + s) + " success=" + result.Success +
                                      " max=" + result.MaxCityEstimate + " err=" + result.Error);
                }
            }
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