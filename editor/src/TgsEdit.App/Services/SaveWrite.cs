using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using TgsEdit.App.Dialogs;
using TgsEdit.Core;

namespace TgsEdit.App.Services
{
    /// <summary>
    /// 存档页共用写盘流程：干跑统计 → 备份到 &lt;游戏根&gt;\backup\ → 临时文件 → 原子替换 → 重读校验。
    /// 与关卡页 LevelWrite 同构，只是目标是 TgsFile。
    /// </summary>
    public static class SaveWrite
    {
        public static bool ConfirmAndWrite(Window owner, TgsFile tgs, GameDirectoryInfo game)
        {
            if (tgs == null || !tgs.IsDirty) return false;
            if (game == null)
            {
                MessageBox.Show(owner, "没有打开游戏目录，无法确定备份位置。", "写入存档",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            string gameRoot = game.RootPath;
            string name = Path.GetFileName(tgs.FilePath);
            var summary = new List<KeyValuePair<string, int>>
            {
                new KeyValuePair<string, int>("城市", tgs.ChangedCityCount),
                new KeyValuePair<string, int>("单位", tgs.ChangedUnitCount),
                new KeyValuePair<string, int>("网格格", tgs.ChangedCellCount),
                new KeyValuePair<string, int>("改动总数", tgs.ChangeCount)
            };
            var changes = new List<string[]>();
            if (tgs.ChangedCityCount > 0) changes.Add(new[] { "城市", "城市记录 / 建筑槽", tgs.ChangedCityCount + " 条" });
            if (tgs.ChangedUnitCount > 0) changes.Add(new[] { "单位", "存档单位记录", tgs.ChangedUnitCount + " 条" });
            if (tgs.ChangedCellCount > 0) changes.Add(new[] { "网格", "存档地图格", tgs.ChangedCellCount + " 格" });
            changes.Add(new[] { "其他", "资金 / 文本 / 关系 / 头字段", "按会话改动写回" });

            var dialog = new WriteConfirmDialog(owner, "写入存档 " + name, tgs.FilePath, tgs.Bytes.Length,
                summary, changes, "存档无校验和；写入后文件大小不变（" + tgs.Bytes.Length.ToString("N0") + " B）");
            if (dialog.ShowDialog() != true) return false;

            byte[] bytes = tgs.Build();
            WriteOutcome outcome = FileIo.WriteAtomic(gameRoot, tgs.FilePath, bytes,
                delegate(string tmp) { return VerifyWritten(tmp, bytes); });

            if (!outcome.Ok)
            {
                MessageBox.Show(owner, "写入失败：" + outcome.Message + "\n\n原文件未被改动。",
                    "写入存档", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            string reloadError;
            tgs.Reload(out reloadError);
            MessageBox.Show(owner,
                "写入成功。\n\n备份：" + (outcome.BackupPath ?? "(未生成)") + "\n已重读校验并重新载入。",
                "写入存档", MessageBoxButton.OK, MessageBoxImage.Information);
            return true;
        }

        public static bool ConfirmRestoreBackup(Window owner, TgsFile tgs, GameDirectoryInfo game, string backupPath)
        {
            if (tgs == null || game == null || string.IsNullOrEmpty(backupPath)) return false;
            string extra = tgs.IsDirty ? "\n当前未保存的改动会丢失。" : string.Empty;
            MessageBoxResult r = MessageBox.Show(owner,
                "从备份恢复 " + Path.GetFileName(tgs.FilePath) + "？\n\n备份：" + Path.GetFileName(backupPath) +
                "\n当前文件会先被备份，再整体替换为所选备份内容。" + extra,
                "备份恢复", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (r != MessageBoxResult.Yes) return false;
            byte[] bytes;
            try { bytes = File.ReadAllBytes(backupPath); }
            catch (Exception ex)
            {
                MessageBox.Show(owner, "读取备份失败：" + ex.Message, "备份恢复",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            WriteOutcome outcome = FileIo.WriteAtomic(game.RootPath, tgs.FilePath, bytes,
                delegate(string tmp) { return VerifyWritten(tmp, bytes); });
            if (!outcome.Ok)
            {
                MessageBox.Show(owner, "恢复失败：" + outcome.Message + "\n\n原文件未被改动。", "备份恢复",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            string reloadError;
            tgs.Reload(out reloadError);
            MessageBox.Show(owner,
                "已从备份恢复。\n\n恢复前文件备份：" + (outcome.BackupPath ?? "(未生成)") +
                "\n已重读并重新载入。", "备份恢复", MessageBoxButton.OK, MessageBoxImage.Information);
            return true;
        }

        public static bool ConfirmRevert(Window owner, TgsFile tgs)
        {
            if (tgs == null || !tgs.IsDirty) return false;
            MessageBoxResult r = MessageBox.Show(owner,
                "放弃本会话对 " + Path.GetFileName(tgs.FilePath) + " 的 " + tgs.ChangeCount + " 处改动，回到上次读入的内容？",
                "恢复", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return false;
            tgs.RevertAll();
            return true;
        }

        public static bool ConfirmReload(Window owner, TgsFile tgs)
        {
            if (tgs == null) return false;
            if (tgs.IsDirty)
            {
                MessageBoxResult r = MessageBox.Show(owner,
                    "从磁盘重新读取 " + Path.GetFileName(tgs.FilePath) + "，丢弃 " + tgs.ChangeCount + " 处未保存的改动？",
                    "重载", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (r != MessageBoxResult.Yes) return false;
            }
            string error;
            if (!tgs.Reload(out error))
            {
                MessageBox.Show(owner, "重载失败：" + error, "重载", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            return true;
        }

        public static bool ConfirmDiscard(Window owner, TgsFile tgs, string action)
        {
            if (tgs == null || !tgs.IsDirty) return true;
            MessageBoxResult r = MessageBox.Show(owner,
                "当前存档有 " + tgs.ChangeCount + " 处未保存的改动。\n\n" + action + "会丢弃这些改动，继续吗？",
                "未保存的改动", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            return r == MessageBoxResult.Yes;
        }

        public static bool VerifyWritten(string tmpPath, byte[] expected)
        {
            try
            {
                string error;
                TgsFile check = TgsFile.Load(tmpPath, out error);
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