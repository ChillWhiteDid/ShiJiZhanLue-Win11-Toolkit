using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using TgsEdit.App.Dialogs;
using TgsEdit.Core;

namespace TgsEdit.App.Services
{
    /// <summary>
    /// 各关卡页共用的写盘流程（后续第 8 步会替换成设计稿的写入确认模态框，流程本身不变）：
    /// 干跑统计 → 备份到 &lt;游戏根&gt;\backup\ → 临时文件 → 原子替换 → 重读校验；失败不改原文件。
    /// </summary>
    public static class LevelWrite
    {
        /// <summary>展示改动摘要并写盘；返回是否成功写入。</summary>
        public static bool ConfirmAndWrite(Window owner, MisFile mis, GameDirectoryInfo game)
        {
            if (mis == null || !mis.IsDirty) return false;
            if (game == null)
            {
                MessageBox.Show(owner, "没有打开游戏目录，无法确定备份位置。", "写入关卡",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            string gameRoot = game.RootPath;
            string name = Path.GetFileName(mis.FilePath);
            int changedCities = 0, changedUnits = 0, changedText = 0;
            for (int i = 0; i < mis.CityCount; i++) if (mis.RangeChanged(mis.CityOffset(i), 100)) changedCities++;
            for (int i = 0; i < mis.UnitCount; i++) if (mis.RangeChanged(mis.UnitOffset(i), 0x118)) changedUnits++;
            foreach (int off in new[] { 0, 0x400, 0x800, 0xC00 }) if (mis.RangeChanged(off, 0x400)) changedText++;
            bool changedRelations = mis.RangeChanged(0x1000, 0x10DC - 0x1000);

            var summary = new List<KeyValuePair<string, int>>
            {
                new KeyValuePair<string, int>("地形格", mis.ChangedCellCount),
                new KeyValuePair<string, int>("城市 / 建筑", changedCities),
                new KeyValuePair<string, int>("单位字段", changedUnits),
                new KeyValuePair<string, int>("文本", changedText),
                new KeyValuePair<string, int>("关系 / 头", changedRelations ? 1 : 0)
            };
            var changes = new List<string[]>();
            if (mis.ChangedCellCount > 0) changes.Add(new[] { "地形", "网格格改动", mis.ChangedCellCount + " 格" });
            if (changedCities > 0) changes.Add(new[] { "城市", "城市记录 / 8 建筑槽", changedCities + " 条" });
            if (changedUnits > 0) changes.Add(new[] { "单位", "关卡单位记录", changedUnits + " 条" });
            if (changedText > 0) changes.Add(new[] { "文本", "标题 / 简报 / 胜利 / 失败", changedText + " 段" });
            if (changedRelations) changes.Add(new[] { "关系", "阵营矩阵 / 玩家阵营 / 头字段", "已改" });

            var dialog = new WriteConfirmDialog(owner, "写入关卡 " + name, mis.FilePath, mis.Build().Length,
                summary, changes,
                "写入后文件大小不变（" + mis.Build().Length.ToString("N0") + " B）· 编辑时已限制字段范围");
            if (dialog.ShowDialog() != true) return false;

            byte[] bytes = mis.Build();
            WriteOutcome outcome = FileIo.WriteAtomic(gameRoot, mis.FilePath, bytes,
                delegate(string tmp) { return VerifyWritten(tmp, bytes); });

            if (!outcome.Ok)
            {
                MessageBox.Show(owner, "写入失败：" + outcome.Message + "\n\n原文件未被改动。",
                    "写入关卡", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            string reloadError;
            mis.Reload(out reloadError);
            MessageBox.Show(owner,
                "写入成功。\n\n备份：" + (outcome.BackupPath ?? "(未生成)") + "\n已重读校验并重新载入。",
                "写入关卡", MessageBoxButton.OK, MessageBoxImage.Information);
            return true;
        }

        /// <summary>确认放弃未保存改动（恢复为读入时内容）。返回是否执行。</summary>
        public static bool ConfirmRevert(Window owner, MisFile mis)
        {
            if (mis == null || !mis.IsDirty) return false;
            MessageBoxResult r = MessageBox.Show(owner,
                "放弃本会话对 " + Path.GetFileName(mis.FilePath) + " 的 " + mis.ChangeCount + " 处改动，回到上次读入的内容？",
                "恢复", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return false;
            mis.RevertAll();
            return true;
        }

        /// <summary>确认后从磁盘重新读取。返回是否成功重载。</summary>
        public static bool ConfirmReload(Window owner, MisFile mis)
        {
            if (mis == null) return false;
            if (mis.IsDirty)
            {
                MessageBoxResult r = MessageBox.Show(owner,
                    "从磁盘重新读取 " + Path.GetFileName(mis.FilePath) + "，丢弃 " + mis.ChangeCount + " 处未保存的改动？",
                    "重载", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (r != MessageBoxResult.Yes) return false;
            }
            string error;
            if (!mis.Reload(out error))
            {
                MessageBox.Show(owner, "重载失败：" + error, "重载", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            return true;
        }

        /// <summary>页面切换/任务切换前确认丢弃改动。</summary>
        public static bool ConfirmDiscard(Window owner, MisFile mis, string action)
        {
            if (mis == null || !mis.IsDirty) return true;
            MessageBoxResult r = MessageBox.Show(owner,
                "当前任务有 " + mis.ChangeCount + " 处未保存的改动。\n\n" + action + "会丢弃这些改动，继续吗？",
                "未保存的改动", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            return r == MessageBoxResult.Yes;
        }

        /// <summary>重读临时文件：重新解析 + 与期望字节逐字节比较。</summary>
        public static bool VerifyWritten(string tmpPath, byte[] expected)
        {
            try
            {
                string error;
                MisFile check = MisFile.Load(tmpPath, out error);
                if (check == null) return false;
                byte[] built = check.Build();
                if (built.Length != expected.Length) return false;
                for (int i = 0; i < built.Length; i++)
                {
                    if (built[i] != expected[i]) return false;
                }
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}