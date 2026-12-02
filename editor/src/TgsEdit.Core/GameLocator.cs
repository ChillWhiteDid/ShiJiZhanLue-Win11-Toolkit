using System;
using System.Diagnostics;
using System.IO;

namespace TgsEdit.Core
{
    /// <summary>
    /// 游戏目录识别（只读）：按设计稿 §6.1 与格式规格列出编辑器关心的文件。
    /// 不做任何写入；损坏的 data1.mfm 只记为问题，不影响 .mis/.Tgs/.ren 编辑。
    /// </summary>
    public static class GameLocator
    {
        /// <summary>探测一个目录；目录不存在或不是游戏目录时返回 null，并在 error 里说明。</summary>
        public static GameDirectoryInfo Probe(string rootPath, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(rootPath))
            {
                error = "未指定游戏目录";
                return null;
            }

            string root;
            try { root = Path.GetFullPath(rootPath); }
            catch (Exception ex) { error = "路径非法：" + ex.Message; return null; }

            if (!Directory.Exists(root))
            {
                error = "目录不存在：" + root;
                return null;
            }

            var info = new GameDirectoryInfo { RootPath = root };

            string exe = Path.Combine(root, "Tgs.exe");
            if (File.Exists(exe))
            {
                info.TgsExePath = exe;
                try
                {
                    var fi = new FileInfo(exe);
                    info.TgsExeSize = fi.Length;
                    var vi = FileVersionInfo.GetVersionInfo(exe);
                    info.TgsVersion = string.IsNullOrWhiteSpace(vi.FileVersion) ? null : vi.FileVersion.Trim();
                }
                catch (Exception ex) { info.Problems.Add("读取 Tgs.exe 信息失败：" + ex.Message); }
            }
            else
            {
                info.Problems.Add("缺少 Tgs.exe");
            }

            info.HasDdrawDll = File.Exists(Path.Combine(root, "ddraw.dll"));

            string ren = Path.Combine(root, "TgsUnit.ren");
            if (File.Exists(ren))
            {
                info.UnitRenPath = ren;
                try { info.UnitRenSize = new FileInfo(ren).Length; }
                catch (Exception ex) { info.Problems.Add("读取 TgsUnit.ren 大小失败：" + ex.Message); }
            }

            string mfm = Path.Combine(root, "data1.mfm");
            if (File.Exists(mfm))
            {
                info.MfmPath = mfm;
                try
                {
                    info.MfmSize = new FileInfo(mfm).Length;
                    string mfmError;
                    MfmFile container = MfmFile.Open(mfm, out mfmError);
                    if (container == null)
                    {
                        info.Problems.Add("data1.mfm 解析失败：" + (mfmError ?? "未知错误"));
                    }
                    else
                    {
                        info.MfmFileCount = container.Entries.Count;
                        info.MfmIntegrityOk = container.IntegrityOk;
                        foreach (MfmEntry e in container.Entries)
                        {
                            if (e.Extension == ".pa1") info.MfmPa1Count++;
                            else if (e.Extension == ".pak") info.MfmPakCount++;
                            else if (e.Extension == ".bmp") info.MfmBmpCount++;
                        }
                        if (!container.IntegrityOk) info.Problems.Add("data1.mfm 不变量校验未通过");
                    }
                }
                catch (Exception ex) { info.Problems.Add("读取 data1.mfm 失败：" + ex.Message); }
            }
            else
            {
                info.Problems.Add("缺少 data1.mfm");
            }

            info.StandardDir = Path.Combine(root, "Standard");
            info.MissionDir = Path.Combine(root, "Mission");
            info.SaveDir = Path.Combine(root, "Save");
            info.StandardMisCount = CountFiles(info.StandardDir, "*.mis", info, "Standard");
            info.MissionMisCount = CountFiles(info.MissionDir, "*.mis", info, "Mission");
            info.SaveCount = CountFiles(info.SaveDir, "*.Tgs", info, "Save");

            info.IsValid = info.TgsExePath != null;
            if (!info.IsValid) error = "不是游戏目录：缺少 Tgs.exe";
            return info.IsValid ? info : null;
        }

        private static int CountFiles(string dir, string pattern, GameDirectoryInfo info, string label)
        {
            if (!Directory.Exists(dir)) return 0;
            try
            {
                return Directory.GetFiles(dir, pattern, SearchOption.TopDirectoryOnly).Length;
            }
            catch (Exception ex)
            {
                info.Problems.Add("扫描 " + label + " 失败：" + ex.Message);
                return 0;
            }
        }
    }
}