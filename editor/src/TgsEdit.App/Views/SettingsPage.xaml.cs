using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TgsEdit.App.Controls;
using TgsEdit.App.Infrastructure;
using TgsEdit.App.Services;

namespace TgsEdit.App.Views
{
    /// <summary>偏好设置页（设计稿 settings.html）：只改编辑器设置，写在 %APPDATA%\TgsEdit\settings.json。</summary>
    public partial class SettingsPage : PageBase
    {
        private static readonly string[][] Groups =
        {
            new[] { "folder", "游戏目录", "folder" },
            new[] { "save", "写盘与备份", "save" },
            new[] { "grid", "界面与显示", "sliders" },
            new[] { "info", "关于", "info" }
        };

        private string _group = "folder";

        public SettingsPage()
        {
            InitializeComponent();
        }

        public override string TitleBarFile { get { return "偏好设置"; } }
        public override string StatusLeft { get { return AppSettings.CurrentFile ?? AppSettings.SettingsFile; } }
        public override string StatusMid { get { return "只影响编辑器 · 不写游戏目录"; } }
        public override string StatusExtra { get { return "保存到 settings.json"; } }
        public override string StatusDotText { get { return "已保存"; } }
        public override bool StatusDotVisible { get { return true; } }
        public override string StatusRight { get { return "v3.0"; } }

        public override void OnActivated()
        {
            base.OnActivated();
            BuildNav();
            BuildPane();
        }

        private void BuildNav()
        {
            SetNav.Children.Clear();
            foreach (string[] g in Groups)
            {
                string key = g[0];
                bool current = key == _group;
                var button = new Button
                {
                    Style = Ui.Style("MenuItemButton"),
                    Height = 30,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Background = Ui.Brush(current ? "Brush.Surface3" : "Brush.Transparent"),
                    Padding = new Thickness(10, 0, 10, 0),
                    Margin = new Thickness(0, 0, 0, 2),
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                content.Children.Add(new IconPresenter
                {
                    Data = Ui.Res<Geometry>("Icon.i-" + g[2]),
                    Stroke = Ui.Brush(current ? "Brush.Text" : "Brush.Text2"),
                    Width = 15,
                    Height = 15,
                    VerticalAlignment = VerticalAlignment.Center
                });
                content.Children.Add(new TextBlock
                {
                    Text = g[1],
                    Margin = new Thickness(8, 0, 0, 0),
                    FontSize = 13,
                    FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = Ui.Brush(current ? "Brush.Text" : "Brush.Text2"),
                    VerticalAlignment = VerticalAlignment.Center
                });
                button.Content = content;
                button.Click += delegate
                {
                    _group = key;
                    BuildNav();
                    BuildPane();
                };
                SetNav.Children.Add(button);
            }
        }

        private void BuildPane()
        {
            Pane.Children.Clear();
            switch (_group)
            {
                case "save": BuildSavePane(); break;
                case "grid": BuildUiPane(); break;
                case "info": BuildAboutPane(); break;
                default: BuildFolderPane(); break;
            }
        }

        private void BuildFolderPane()
        {
            AddGroupTitle("游戏目录");
            AddPathRow("当前游戏目录",
                "编辑器读取 .mis / .Tgs / .ren 的位置；换目录会重新扫描。",
                Shell != null && Shell.Game != null ? Shell.Game.RootPath : "（未打开）",
                "更换…", delegate { if (Shell != null) Shell.NavigateTo("game-folder"); });
            AddToggleRow("启动时检查",
                "打开编辑器时确认 Tgs.exe 与数据目录仍在；缺失时提示重新选择（下次启动生效）。",
                App.Settings.CheckOnStart, delegate(bool v) { App.Settings.CheckOnStart = v; Save(); });

            AddGroupTitle("数据与编码");
            AddFixedRow("文本编码", "标题、简报、名称为 GBK 936；写回时原样编码。", "GBK 936 · 固定");
            AddToggleRow("显示未知字段",
                ".ren 中尚未定名的字段以原始数值显示；关闭后在界面中省略（当前为预留开关）。",
                App.Settings.ShowUnknownFields, delegate(bool v) { App.Settings.ShowUnknownFields = v; Save(); });
        }

        private void BuildSavePane()
        {
            AddGroupTitle("写盘与备份");
            AddFixedRow("自动备份", "每次写入前把原文件复制到游戏根目录的 backup\\，文件名带时间戳。", "已开启 · 固定");
            AddPathRow("备份目录", "备份与游戏数据分开存放；写盘失败时原文件不会被替换。",
                Shell != null && Shell.Game != null ? Shell.Game.RootPath + "\\backup\\" : "（打开游戏目录后显示）",
                null, null);
            AddFixedRow("保留份数", "当前策略：备份不自动清理，由用户自行管理。", "不自动清理");
            AddFixedRow("写入前确认", "干跑统计 → 确认对话框 → 备份 → 临时文件 → 原子替换 → 重读校验。", "已开启 · 固定");
            AddFixedRow("失败处理", "任何一步失败都不替换目标文件；重读校验不一致时回滚。", "回滚 · 固定");
        }

        private void BuildUiPane()
        {
            AddGroupTitle("界面与显示");
            AddFixedRow("主题", "设计稿只提供深色主题；颜色全部来自资源字典。", "深色 · 固定");
            AddFixedRow("缩放", "窗口固定 1440 × 900（设计稿验收尺寸），按 100% 显示。", "100% · 固定");
            AddFixedRow("语言", "界面与数据注释均为简体中文。", "简体中文 · 固定");

            AddGroupTitle("游戏运行中");
            bool running = IsGameRunning();
            AddToggleRow("检测游戏进程",
                "游戏运行时改数据可能被内存覆盖；当前检测：" + (running ? "检测到 Tgs.exe" : "未检测到 Tgs.exe") + "。",
                App.Settings.CheckGameProcess, delegate(bool v) { App.Settings.CheckGameProcess = v; Save(); });
            AddFixedRow("运行时提醒", "本版本在偏好设置里显示检测结果；状态栏提醒待后续接入。", running ? "运行中" : "未运行");
        }

        private void BuildAboutPane()
        {
            AddGroupTitle("关于编辑器");
            AddFixedRow("名称", "世纪战略 · 数据编辑器（TgsEdit）", "WPF · net48");
            AddFixedRow("版本", "正式版 3.0（随机地图生成/覆盖当前关卡 + 地形过渡与写盘前自动过渡 + 阶段 1–8 完成 + 单位编辑/拖动/悬停 + 战术与属性标注 + 备份恢复 + 雷达图）。", "3.0");
            AddFixedRow("设计来源", "doc\\editor\\design\\shijizhanlue-editor（13 屏 HTML + tokens.css）。", "只读");
            AddGroupTitle("数据格式");
            AddFixedRow("任务关卡", ".mis 解析/重建 23 / 23。", "OK");
            AddFixedRow("存档", ".Tgs 解析/重建 4 / 4。", "OK");
            AddFixedRow("单位数值", ".ren 18 单位 / 350 填充槽。", "OK");
            AddFixedRow("图像资源", ".pa1 580 / 580、.pak 76 / 76 可解码。", "OK");
            AddGroupTitle("边界");
            AddFixedRow("可写文件", "只写 .mis / .Tgs / .ren 与 backup\\；不动 Tgs.exe、ddraw.dll、启动脚本。", "只读边界");
            AddFixedRow("容器", "data1.mfm 与图像资源页只读，不替换成员。", "只读");
        }

        // ================= 行构造 =================

        private void AddGroupTitle(string text)
        {
            Pane.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = 11,
                Foreground = Ui.Brush("Brush.Text3"),
                Margin = new Thickness(0, Pane.Children.Count == 0 ? 0 : 16, 0, 2)
            });
        }

        private void AddRow(string title, string desc, FrameworkElement control)
        {
            var row = new Grid { Margin = new Thickness(0, 14, 0, 14) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
            var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 20, 0) };
            label.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold });
            label.Children.Add(new TextBlock
            {
                Text = desc,
                FontSize = 12,
                Foreground = Ui.Brush("Brush.Text2"),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 18,
                Margin = new Thickness(0, 4, 0, 0)
            });
            row.Children.Add(label);
            control.HorizontalAlignment = HorizontalAlignment.Right;
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            row.Children.Add(control);
            Pane.Children.Add(row);
            Pane.Children.Add(new Border { Height = 1, Background = Ui.Brush("Brush.LineSoft") });
        }

        private void AddFixedRow(string title, string desc, string value)
        {
            var chip = new Border { Style = Ui.Style("Chip.Plain"), Height = 24 };
            chip.Child = new TextBlock
            {
                Text = value,
                FontSize = 11,
                Foreground = Ui.Brush("Brush.Text2"),
                VerticalAlignment = VerticalAlignment.Center
            };
            AddRow(title, desc, chip);
        }

        private void AddPathRow(string title, string desc, string path, string buttonText, Action onClick)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            var field = new Border { Style = Ui.Style("ReadOnlyField"), Width = 210, Height = 28 };
            field.Child = new TextBlock
            {
                Text = path,
                FontFamily = Ui.Font("Font.Mono"),
                FontSize = 11,
                Foreground = Ui.Brush("Brush.Text2"),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            panel.Children.Add(field);
            if (buttonText != null)
            {
                var button = new Button
                {
                    Style = Ui.Style("Button.Ghost"),
                    Height = 28,
                    Padding = new Thickness(10, 0, 10, 0),
                    Margin = new Thickness(8, 0, 0, 0),
                    Content = buttonText
                };
                button.Click += delegate { if (onClick != null) onClick(); };
                panel.Children.Add(button);
            }
            AddRow(title, desc, panel);
        }

        private void AddToggleRow(string title, string desc, bool value, Action<bool> onChange)
        {
            var check = new CheckBox
            {
                Style = Ui.Style("Check"),
                IsChecked = value,
                VerticalAlignment = VerticalAlignment.Center
            };
            check.Checked += delegate { onChange(true); };
            check.Unchecked += delegate { onChange(false); };
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            var state = new TextBlock
            {
                Text = value ? "已开启" : "已关闭",
                FontSize = 12,
                Foreground = Ui.Brush("Brush.Text2"),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            check.Checked += delegate { state.Text = "已开启"; };
            check.Unchecked += delegate { state.Text = "已关闭"; };
            panel.Children.Add(state);
            panel.Children.Add(check);
            AddRow(title, desc, panel);
        }

        private void Save()
        {
            App.Settings.Save();
            if (Shell != null) Shell.RefreshStatus();
        }

        private static bool IsGameRunning()
        {
            try { return Process.GetProcessesByName("Tgs").Length > 0; }
            catch (Exception) { return false; }
        }

        private void Reset_Click(object sender, RoutedEventArgs e)
        {
            MessageBoxResult r = MessageBox.Show(Window.GetWindow(this),
                "恢复默认设置？\n\n会把「启动时检查」「显示未知字段」「检测游戏进程」恢复为默认，游戏目录保持不变。",
                "恢复默认", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return;
            App.Settings.CheckOnStart = true;
            App.Settings.ShowUnknownFields = true;
            App.Settings.CheckGameProcess = true;
            Save();
            BuildNav();
            BuildPane();
            FootHint.Text = "已恢复默认设置";
        }

        private void Done_Click(object sender, RoutedEventArgs e)
        {
            if (Shell != null) Shell.NavigateTo("level-terrain");
        }
    }
}