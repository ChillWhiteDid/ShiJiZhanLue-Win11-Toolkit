using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using TgsEdit.App.Infrastructure;
using TgsEdit.App.ViewModels;

namespace TgsEdit.App.Views
{
    /// <summary>应用外壳：32 标题栏 + 212 导航 + 页面 + 28 状态栏（设计稿 §4）。</summary>
    public partial class ShellWindow : Window
    {
        public ShellViewModel ViewModel { get; private set; }

        public ShellWindow()
        {
            InitializeComponent();
            try
            {
                Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/TgsEdit.ico", UriKind.Absolute));
            }
            catch (Exception)
            {
                // 图标资源异常不应阻止编辑器启动
            }
            ViewModel = new ShellViewModel(App.Settings);
            DataContext = ViewModel;
            Closing += ShellWindow_Closing;
        }

        private void ShellWindow_Closing(object sender, CancelEventArgs e)
        {
            IConfirmLeave confirm = ViewModel.CurrentPage as IConfirmLeave;
            if (confirm != null && !confirm.ConfirmLeave("关闭窗口")) e.Cancel = true;
        }

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                ToggleMaximize();
                return;
            }
            if (e.ButtonState != MouseButtonState.Pressed) return;
            try { DragMove(); }
            catch (InvalidOperationException) { }
        }

        private void Minimize_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void Maximize_Click(object sender, RoutedEventArgs e)
        {
            ToggleMaximize();
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void ToggleMaximize()
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }
    }
}