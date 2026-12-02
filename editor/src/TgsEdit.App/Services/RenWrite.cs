using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using TgsEdit.App.Dialogs;
using TgsEdit.Core;

namespace TgsEdit.App.Services
{
    /// <summary>单位数值页写盘流程：备份到 &lt;游戏根&gt;\backup\ → 临时文件 → 原子替换 → 重读校验。</summary>
    public static class RenWrite
    {
        public static bool ConfirmAndWrite(Window owner, RenFile ren, GameDirectoryInfo game)
        {
            if (ren == null || !ren.IsDirty) return false;
            if (game == null)
            {
                MessageBox.Show(owner, "没有打开游戏目录，无法确定备份位置。", "写入单位数值",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            string name = Path.GetFileName(ren.FilePath);
            var summary = new List<KeyValuePair<string, int>>
            {
                new KeyValuePair<string, int>("改动槽", ren.ChangeCount),
                new KeyValuePair<string, int>("单位", ren.Units.Count),
                new KeyValuePair<string, int>("填充槽", CountFilled(ren))
            };
            var changes = new List<string[]>
            {
                new[] { "槽", "单位槽字段（机动/燃油/弹药/攻防/地形消耗等）", ren.ChangeCount + " 个槽" }
            };

            var dialog = new WriteConfirmDialog(owner, "写入单位数值 " + name, ren.FilePath, ren.Bytes.Length,
                summary, changes, "写入后文件大小不变（" + ren.Bytes.Length.ToString("N0") + " B）");
            if (dialog.ShowDialog() != true) return false;

            byte[] bytes = ren.Build();
            WriteOutcome outcome = FileIo.WriteAtomic(game.RootPath, ren.FilePath, bytes,
                delegate(string tmp) { return VerifyWritten(tmp, bytes); });

            if (!outcome.Ok)
            {
                MessageBox.Show(owner, "写入失败：" + outcome.Message + "\n\n原文件未被改动。",
                    "写入单位数值", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            string reloadError;
            ren.Reload(out reloadError);
            MessageBox.Show(owner,
                "写入成功。\n\n备份：" + (outcome.BackupPath ?? "(未生成)") + "\n已重读校验并重新载入。",
                "写入单位数值", MessageBoxButton.OK, MessageBoxImage.Information);
            return true;
        }

        public static bool ConfirmRevert(Window owner, RenFile ren)
        {
            if (ren == null || !ren.IsDirty) return false;
            MessageBoxResult r = MessageBox.Show(owner,
                "放弃本会话对 " + Path.GetFileName(ren.FilePath) + " 的 " + ren.ChangeCount + " 处改动，回到上次读入的内容？",
                "恢复", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return false;
            ren.RevertAll();
            return true;
        }

        public static bool ConfirmReload(Window owner, RenFile ren)
        {
            if (ren == null) return false;
            if (ren.IsDirty)
            {
                MessageBoxResult r = MessageBox.Show(owner,
                    "从磁盘重新读取 " + Path.GetFileName(ren.FilePath) + "，丢弃 " + ren.ChangeCount + " 处未保存的改动？",
                    "重载", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (r != MessageBoxResult.Yes) return false;
            }
            string error;
            if (!ren.Reload(out error))
            {
                MessageBox.Show(owner, "重载失败：" + error, "重载", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            return true;
        }

        public static bool ConfirmDiscard(Window owner, RenFile ren, string action)
        {
            if (ren == null || !ren.IsDirty) return true;
            MessageBoxResult r = MessageBox.Show(owner,
                "当前单位数值有 " + ren.ChangeCount + " 处未保存的改动。\n\n" + action + "会丢弃这些改动，继续吗？",
                "未保存的改动", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            return r == MessageBoxResult.Yes;
        }

        public static bool VerifyWritten(string tmpPath, byte[] expected)
        {
            try
            {
                string error;
                RenFile check = RenFile.Load(tmpPath, out error);
                if (check == null) return false;
                byte[] built = check.Build();
                if (built.Length != expected.Length) return false;
                for (int i = 0; i < built.Length; i++) if (built[i] != expected[i]) return false;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static int CountFilled(RenFile ren)
        {
            int n = 0;
            foreach (RenUnitInfo u in ren.Units) n += u.FilledSlots;
            return n;
        }
    }
}