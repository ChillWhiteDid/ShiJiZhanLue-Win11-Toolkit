using System;
using System.IO;

namespace TgsEdit.Core
{
    /// <summary>一次写盘尝试的结果（成功/失败、备份路径、可读说明）。</summary>
    public sealed class WriteOutcome
    {
        public bool Ok;
        public string BackupPath;
        public string Message;
        public string TargetPath;

        public static WriteOutcome Fail(string message)
        {
            return new WriteOutcome { Ok = false, Message = message };
        }
    }

    /// <summary>
    /// 写盘流程（产品约定，见 doc\editor\编辑器UI开发说明.md §8）：
    /// 干跑预览（由 UI 在调用前完成）→ 备份到 &lt;游戏根&gt;\backup\&lt;原名&gt;.&lt;时间戳&gt;.bak
    /// → 写同目录临时文件 → 原子替换 → 重读校验 → 失败不改目标文件。
    /// 本类只做「备份 + 临时文件 + 原子替换 + 重读校验」；预览/确认在 UI 层。
    /// </summary>
    public static class FileIo
    {
        /// <summary>备份文件放到 &lt;gameRoot&gt;\backup\，名字为 原名.时间戳.bak；返回备份路径。</summary>
        public static string Backup(string gameRoot, string targetPath, DateTime? now = null)
        {
            if (string.IsNullOrEmpty(gameRoot)) throw new ArgumentException("缺少游戏根目录，无法确定 backup\\ 位置");
            if (!File.Exists(targetPath)) return null;

            string backupDir = Path.Combine(gameRoot, "backup");
            Directory.CreateDirectory(backupDir);

            string stamp = FormatUtil.Stamp(now ?? DateTime.Now);
            string name = Path.GetFileName(targetPath);
            string backup = Path.Combine(backupDir, name + "." + stamp + ".bak");
            int n = 2;
            while (File.Exists(backup))
            {
                backup = Path.Combine(backupDir, name + "." + stamp + "-" + n + ".bak");
                n++;
            }
            File.Copy(targetPath, backup, false);
            return backup;
        }

        /// <summary>
        /// 原子写盘。verify 传入临时文件路径，返回 true 表示重读校验通过；
        /// 校验失败或任何异常都不会替换目标文件，原文件保持不变。
        /// </summary>
        public static WriteOutcome WriteAtomic(string gameRoot, string targetPath, byte[] bytes,
                                               Func<string, bool> verify)
        {
            if (string.IsNullOrEmpty(targetPath)) return WriteOutcome.Fail("目标路径为空");
            if (bytes == null) return WriteOutcome.Fail("没有可写入的数据");

            string tmp = null;
            string backupPath = null;
            try
            {
                string dir = Path.GetDirectoryName(targetPath);
                if (string.IsNullOrEmpty(dir)) return WriteOutcome.Fail("目标路径非法：" + targetPath);
                Directory.CreateDirectory(dir);

                if (File.Exists(targetPath))
                {
                    backupPath = Backup(gameRoot, targetPath);
                }

                tmp = Path.Combine(dir, Path.GetFileName(targetPath) + ".tmp-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                File.WriteAllBytes(tmp, bytes);

                if (verify != null && !verify(tmp))
                {
                    TryDelete(tmp);
                    return new WriteOutcome
                    {
                        Ok = false,
                        BackupPath = backupPath,
                        TargetPath = targetPath,
                        Message = "重读校验失败，已保留原文件（备份：" + (backupPath ?? "无") + "）"
                    };
                }

                if (File.Exists(targetPath))
                {
                    // File.Replace 是同卷原子替换；目标不变式由 verify 保证
                    File.Replace(tmp, targetPath, null, true);
                }
                else
                {
                    File.Move(tmp, targetPath);
                }

                return new WriteOutcome
                {
                    Ok = true,
                    BackupPath = backupPath,
                    TargetPath = targetPath,
                    Message = backupPath == null ? "已写入（新建）" : "已写入（备份：" + Path.GetFileName(backupPath) + "）"
                };
            }
            catch (Exception ex)
            {
                TryDelete(tmp);
                return new WriteOutcome
                {
                    Ok = false,
                    BackupPath = backupPath,
                    TargetPath = targetPath,
                    Message = "写入失败：" + ex.GetType().Name + "：" + ex.Message + "（原文件未替换）"
                };
            }
        }

        private static void TryDelete(string path)
        {
            try { if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path); }
            catch (Exception) { }
        }
    }
}