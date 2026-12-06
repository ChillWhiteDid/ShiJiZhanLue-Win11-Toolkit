using System.Windows;
using TgsEdit.App.Infrastructure;

namespace TgsEdit.App.Views
{
    /// <summary>关于页（设计稿未提供独立页，按开发说明 §11 拆出的简单介绍）。</summary>
    public partial class AboutPage : PageBase
    {
        public AboutPage()
        {
            InitializeComponent();
        }

        public override string TitleBarFile { get { return "关于"; } }
        public override string StatusLeft { get { return "世纪战略 · 数据编辑器"; } }
        public override string StatusMid { get { return "版本 3.0 · WPF / net48"; } }
        public override string StatusExtra { get { return "只读介绍页"; } }
        public override string StatusDotText { get { return "就绪"; } }
        public override bool StatusDotVisible { get { return true; } }
        public override string StatusRight { get { return string.Empty; } }

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            if (Shell != null) Shell.NavigateTo("settings");
        }

        private void Start_Click(object sender, RoutedEventArgs e)
        {
            if (Shell != null) Shell.NavigateTo("start");
        }
    }
}