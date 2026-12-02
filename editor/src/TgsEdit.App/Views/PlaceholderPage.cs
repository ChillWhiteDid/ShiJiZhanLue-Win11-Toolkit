using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TgsEdit.App.Views
{
    /// <summary>
    /// 尚未实现的页面占位：保证导航 8 项目标都能落在一个真实页面上（不跳错页）。
    /// 后续每实现一屏就替换一条 CreatePage 分支。
    /// </summary>
    public sealed class PlaceholderPage : PageBase
    {
        public PlaceholderPage(string key, string title)
        {
            _key = key;
            _title = title ?? key;
            Build();
        }

        private readonly string _key;
        private readonly string _title;

        public override string TitleBarFile
        {
            get { return Shell != null && Shell.Game != null ? Shell.Game.RootPath : null; }
        }

        public override string StatusMid
        {
            get { return "页面实现中（" + _key + "）"; }
        }

        private void Build()
        {
            var root = new Grid();
            var panel = new Border
            {
                Style = (Style)Application.Current.FindResource("Panel"),
                Margin = new Thickness(12, 12, 12, 12)
            };
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            var t = new TextBlock
            {
                Text = _title,
                FontSize = 20,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            var sub = new TextBlock
            {
                Text = "这一屏将在后续阶段按设计稿实现（" + _key + "）。",
                Margin = new Thickness(0, 8, 0, 0),
                Foreground = (Brush)Application.Current.FindResource("Brush.Text3"),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            var code = new TextBlock
            {
                Text = "设计稿：" + _key + ".html",
                Margin = new Thickness(0, 4, 0, 0),
                FontFamily = (FontFamily)Application.Current.FindResource("Font.Mono"),
                FontSize = 12,
                Foreground = (Brush)Application.Current.FindResource("Brush.Text3"),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            stack.Children.Add(t);
            stack.Children.Add(sub);
            stack.Children.Add(code);
            panel.Child = stack;
            root.Children.Add(panel);
            Content = root;
        }
    }
}