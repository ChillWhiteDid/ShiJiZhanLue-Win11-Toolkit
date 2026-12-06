using System;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using TgsEdit.App.Services;

namespace TgsEdit.App
{
    /// <summary>
    /// 应用入口：全局异常兜底、设置加载、窗口创建、--smoke 自检。
    /// 本工程只做「显示 + 交互」，所有数据读写都走 TgsEdit.Core。
    /// </summary>
    public partial class App : Application
    {
        /// <summary>应用版本（展示/发布用，与 tag 保持一致）。</summary>
        public const string AppVersion = "3.0";

        /// <summary>用户设置（%APPDATA%\TgsEdit\settings.json）。</summary>
        public static AppSettings Settings { get; private set; }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            try { Console.OutputEncoding = new UTF8Encoding(false); }
            catch (Exception) { }

            Settings = AppSettings.Load();

            // 诊断模式：整图渲染成 PNG（随机地图 / 地形贴图核对用），不弹窗
            if (RenderMapRunner.IsRenderMap(e.Args))
            {
                int renderCode;
                try
                {
                    renderCode = RenderMapRunner.Run(e.Args);
                }
                catch (Exception ex)
                {
                    try
                    {
                        System.IO.File.WriteAllText(
                            System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "render-crash.log"),
                            ex.ToString(), new UTF8Encoding(false));
                    }
                    catch (Exception) { }
                    renderCode = 3;
                }
                Shutdown(renderCode);
                return;
            }

            // 自检模式：不弹窗、逐页离屏渲染，按结果返回退出码
            if (SmokeRunner.IsSmoke(e.Args))
            {
                int code;
                try
                {
                    code = SmokeRunner.Run(e.Args);
                }
                catch (Exception ex)
                {
                    // 自检崩溃时写诊断文件（不弹窗），方便无人值守定位
                    try
                    {
                        System.IO.File.WriteAllText(
                            System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "smoke-crash.log"),
                            ex.ToString(), new UTF8Encoding(false));
                    }
                    catch (Exception) { }
                    code = 3;
                }
                Shutdown(code);
                return;
            }

            string gameArg = GetArg(e.Args, "--game");
            if (!string.IsNullOrEmpty(gameArg))
            {
                Settings.LastGameDir = gameArg;
                Settings.Save();
            }

            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

            var window = new Views.ShellWindow();
            MainWindow = window;
            window.Show();
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            ShowFatal(e.Exception, "界面线程未处理异常");
            e.Handled = true;
        }

        private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            ShowFatal(e.ExceptionObject as Exception, "后台线程未处理异常");
        }

        private static void ShowFatal(Exception ex, string title)
        {
            string msg = ex == null ? "（未知错误）" : (ex.GetType().Name + ": " + ex.Message);
            try
            {
                MessageBox.Show(msg, "世纪战略数据编辑器 — " + title,
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (Exception) { }
        }

        private static string GetArg(string[] args, string name)
        {
            if (args == null) return null;
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            }
            return null;
        }
    }
}