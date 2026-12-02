using System;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace TgsEdit.App.Services
{
    /// <summary>
    /// 打开资源管理器。优先交给 Windows Shell 打开文件夹（复用现有 explorer 实例），
    /// 避免直接从进程里 CreateProcess("explorer.exe") 在部分环境下触发
    /// “explorer.exe - 应用程序无法正常启动 (0xc0000142)”。
    /// </summary>
    public static class ShellOpen
    {
        public static void OpenFolder(Window owner, string path)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
            {
                MessageBox.Show(owner, "目录不存在：" + (path ?? string.Empty), "打开目录",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string firstError = null;
            try
            {
                // UseShellExecute=true → ShellExecuteEx("open")，由 shell 复用现有资源管理器打开。
                // 不要直接用 CreateProcess 启动 explorer.exe：本机实测该方式会触发
                // “explorer.exe - 应用程序无法正常启动 (0xc0000142)”。
                Process.Start(new ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true
                });
                return;
            }
            catch (Exception ex)
            {
                firstError = ex.Message;
            }

            MessageBox.Show(owner,
                "无法打开资源管理器。\n\n" + path + "\n\n" + (firstError ?? "未知错误"),
                "打开目录", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}