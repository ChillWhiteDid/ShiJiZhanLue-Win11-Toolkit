using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using TgsEdit.App.Controls;
using TgsEdit.Core;

namespace TgsEdit.App.Views
{
    /// <summary>游戏目录页（设计稿 game-folder.html）：只读浏览 + 识别结果，不做任何写入。</summary>
    public partial class GameFolderPage : PageBase
    {
        private Border _selectedRow;
        private string _scanTime;

        public GameFolderPage()
        {
            InitializeComponent();
        }

        public override string StatusLeft
        {
            get { return Shell != null && Shell.Game != null ? Shell.Game.RootPath : "未打开文件"; }
        }

        public override string StatusMid
        {
            get
            {
                GameDirectoryInfo g = Shell != null ? Shell.Game : null;
                if (g == null) return "未打开游戏目录";
                return "识别 1 个游戏程序 · " + g.EditableKindCount + " 类可编辑数据";
            }
        }

        public override string StatusDotText
        {
            get { return "目录可用"; }
        }

        public override bool StatusDotVisible
        {
            get { return Shell != null && Shell.Game != null; }
        }

        public override string StatusRight
        {
            get { return "未打开文件"; }
        }

        public override void OnActivated()
        {
            _scanTime = DateTime.Now.ToString("HH:mm");
            Build();
        }

        private void Build()
        {
            FileList.Children.Clear();
            InspectorStack.Children.Clear();
            _selectedRow = null;

            GameDirectoryInfo g = Shell != null ? Shell.Game : null;
            if (g == null)
            {
                PathTitle.Text = "未打开游戏目录";
                PathSub.Text = "打开一个含 Tgs.exe 的目录后，这里会列出可编辑的数据文件。";
                ValidChip.Visibility = Visibility.Collapsed;
                CrumbName.Text = string.Empty;
                FileList.Children.Add(EmptyHint("还没有打开游戏目录。点击右上角「更换目录…」选择游戏目录。"));
                BuildInspector(null);
                return;
            }

            ValidChip.Visibility = Visibility.Visible;
            PathTitle.Text = g.RootPath;
            CrumbName.Text = new DirectoryInfo(g.RootPath).Name;
            PathSub.Text = string.Format("Tgs.exe · 版本 {0} · {1} 个战役任务 · {2} 个存档 · {3} 个 .pa1",
                string.IsNullOrEmpty(g.TgsVersion) ? "未知" : g.TgsVersion,
                g.TaskCount, g.SaveCount, g.MfmPa1Count);

            BuildFileList(g);
            BuildInspector(g);
        }

        private void BuildFileList(GameDirectoryInfo g)
        {
            // —— 游戏程序 ——
            FileList.Children.Add(GroupLabel("游戏程序（2）"));
            bool exeOk = g.TgsExeSize == 368640;
            FileList.Children.Add(FileRow("units", "Tgs.exe",
                "— 世纪战略 主程序，" + FormatUtil.Size(g.TgsExeSize),
                string.IsNullOrEmpty(g.TgsVersion) ? "—" : g.TgsVersion,
                exeOk ? "校验通过" : "大小 " + FormatUtil.Number(g.TgsExeSize) + " B",
                exeOk ? RowStatus.Ok : RowStatus.Warn, null, null));
            FileList.Children.Add(FileRow("shield", "ddraw.dll", "— Win11 中间层（不改动）",
                g.HasDdrawDll ? "代理" : "—", g.HasDdrawDll ? "已就位" : "未部署",
                g.HasDdrawDll ? RowStatus.Ok : RowStatus.None, null, null));

            // —— 游戏数据 ——
            FileList.Children.Add(GroupLabel("游戏数据"));
            FileList.Children.Add(FileRow("units", "TgsUnit.ren", "— 单位数值",
                FormatUtil.Size(g.UnitRenSize), "待解析", RowStatus.None, "打开编辑器 →", "units"));
            FileList.Children.Add(FileRow("grid", "data1.mfm", "— 主数据容器",
                FormatUtil.Size(g.MfmSize),
                g.MfmFileCount > 0 ? g.MfmFileCount + " 个成员" : "未读取",
                g.MfmIntegrityOk ? RowStatus.Ok : RowStatus.Warn, "浏览容器 →", "data1-mfm"));
            FileList.Children.Add(FileRow("grid", "SystemPak\\", "— " + g.MfmPakCount + " 个 .pak（界面 / 光标 / 图像）",
                "—", g.MfmPakCount + " 个 .pak", RowStatus.None, "浏览容器 →", "data1-mfm"));
            FileList.Children.Add(FileRow("image", "*.pa1", "— 单位外观与地形贴图",
                "—", g.MfmPa1Count + " 个 .pa1", RowStatus.None, "浏览 →", "data1-mfm"));

            // —— 任务与存档 ——
            FileList.Children.Add(GroupLabel("任务与存档"));
            FileList.Children.Add(FileRow("map", "Standard\\", "— 战役任务",
                g.StandardMisCount + " 个 .mis",
                g.StandardMisCount > 0 ? "已列出" : "空", RowStatus.None, "打开编辑器 →", "level-terrain"));
            FileList.Children.Add(FileRow("map", "Mission\\", "— 独立战场",
                g.MissionMisCount + " 个 .mis",
                g.MissionMisCount > 0 ? "已列出" : "空", RowStatus.None, "打开编辑器 →", "level-terrain"));
            FileList.Children.Add(FileRow("save", "Save\\", "— 存档",
                g.SaveCount + " 个 .Tgs",
                g.SaveCount > 0 ? "已列出" : "空", RowStatus.None, "打开编辑器 →", "save"));
        }

        // ================= 行/分组构造 =================

        private enum RowStatus { None, Ok, Warn }

        private Border GroupLabel(string text)
        {
            return new Border
            {
                Padding = new Thickness(10, 15, 10, 5),
                Child = new TextBlock
                {
                    Text = text,
                    Style = Ui.Style("Text.GroupLabel")
                }
            };
        }

        private Border FileRow(string iconKey, string name, string desc, string meta,
                               string status, RowStatus statusKind, string actionText, string actionKey)
        {
            var grid = new Grid { Height = 38 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(132) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });

            var icon = new IconPresenter
            {
                Width = 15,
                Height = 15,
                Data = Ui.Res<Geometry>("Icon.i-" + iconKey),
                Stroke = Ui.Brush("Brush.Text3"),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(icon, 0);
            grid.Children.Add(icon);

            var namePanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            namePanel.Children.Add(new TextBlock { Text = name, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            namePanel.Children.Add(new TextBlock
            {
                Text = desc,
                FontSize = 12,
                Margin = new Thickness(8, 0, 0, 0),
                Foreground = Ui.Brush("Brush.Text3"),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(namePanel, 1);
            grid.Children.Add(namePanel);

            var metaText = new TextBlock
            {
                Text = meta,
                FontSize = 12,
                Foreground = Ui.Brush("Brush.Text2"),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(metaText, 2);
            grid.Children.Add(metaText);

            var statusPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (statusKind != RowStatus.None)
            {
                statusPanel.Children.Add(new Ellipse
                {
                    Width = 6,
                    Height = 6,
                    Margin = new Thickness(0, 0, 6, 0),
                    Fill = Ui.Brush(statusKind == RowStatus.Ok ? "Brush.Ok" : "Brush.Warn"),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            statusPanel.Children.Add(new TextBlock
            {
                Text = status,
                FontSize = 12,
                Foreground = Ui.Brush("Brush.Text2"),
                VerticalAlignment = VerticalAlignment.Center
            });
            Grid.SetColumn(statusPanel, 3);
            grid.Children.Add(statusPanel);

            UIElement action;
            if (!string.IsNullOrEmpty(actionText) && !string.IsNullOrEmpty(actionKey))
            {
                var button = new Button
                {
                    Content = actionText,
                    Style = Ui.Style("LinkAction"),
                    Tag = actionKey,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                };
                button.Click += Action_Click;
                action = button;
            }
            else
            {
                action = new TextBlock
                {
                    Text = "—",
                    FontSize = 12,
                    Foreground = Ui.Brush("Brush.Text3"),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }
            Grid.SetColumn(action, 4);
            grid.Children.Add(action);

            var row = new Border
            {
                Style = Ui.Style("FileRow"),
                Padding = new Thickness(10, 0, 10, 0),
                Child = grid,
                Tag = name
            };
            row.MouseLeftButtonDown += Row_MouseLeftButtonDown;
            return row;
        }

        private Border EmptyHint(string text)
        {
            return new Border
            {
                Padding = new Thickness(16, 20, 16, 20),
                Child = new TextBlock
                {
                    Text = text,
                    Style = Ui.Style("Text.Faint"),
                    TextWrapping = TextWrapping.Wrap
                }
            };
        }

        // ================= 检查器 =================

        private void BuildInspector(GameDirectoryInfo g)
        {
            InspectorStack.Children.Add(InspectorHead(g));
            if (g == null) return;

            // —— 识别结果 ——
            var body = new StackPanel { Margin = new Thickness(12) };
            body.Children.Add(DetectLine(g));
            body.Children.Add(new Border
            {
                Height = 1,
                Background = Ui.Brush("Brush.LineSoft"),
                Margin = new Thickness(0, 12, 0, 12)
            });

            var facts = new Grid();
            for (int i = 0; i < 4; i++) facts.ColumnDefinitions.Add(new ColumnDefinition());
            facts.Children.Add(Fact("任务", g.TaskCount.ToString(), ".mis", 0));
            facts.Children.Add(Fact("存档", g.SaveCount.ToString(), ".Tgs", 1));
            facts.Children.Add(Fact("贴图", g.MfmPa1Count.ToString(), ".pa1", 2));
            facts.Children.Add(Fact("打包", g.MfmPakCount.ToString(), ".pak", 3));
            body.Children.Add(facts);
            InspectorStack.Children.Add(Card("识别结果", body));

            // —— 只读规则 ——
            var rules = new StackPanel { Margin = new Thickness(12) };
            rules.Children.Add(HintRow("i-info",
                "编辑器只写 .mis / .Tgs / .ren 和游戏根的 backup\\ 备份；不动 .exe、ddraw.dll 和启动脚本。", false));
            rules.Children.Add(HintRow("i-warn",
                "游戏运行中改文件可能被内存数据覆盖，写完请重启游戏。", true));
            InspectorStack.Children.Add(Card("只读规则", rules));

            // —— 最近写入 ——
            var writes = new StackPanel { Margin = new Thickness(12) };
            writes.Children.Add(new TextBlock
            {
                Text = "尚无写入记录",
                Style = Ui.Style("Text.Faint"),
                FontSize = 12
            });
            InspectorStack.Children.Add(Card("最近写入", writes));
        }

        private UIElement InspectorHead(GameDirectoryInfo g)
        {
            var grid = new Grid { Margin = new Thickness(2, 2, 2, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var iconBox = new Border
            {
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(5),
                Background = Ui.Brush("Brush.PrimarySoft"),
                BorderBrush = Ui.Brush("Brush.PrimarySoftBorder"),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Top
            };
            iconBox.Child = new IconPresenter
            {
                Width = 16,
                Height = 16,
                Data = Ui.Res<Geometry>("Icon.i-folder"),
                Stroke = Ui.Brush("Brush.PrimarySoftInk"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(iconBox, 0);
            grid.Children.Add(iconBox);

            var texts = new StackPanel { Margin = new Thickness(10, 0, 0, 0) };
            texts.Children.Add(new TextBlock
            {
                Text = "目录信息",
                FontSize = 16,
                FontWeight = FontWeights.SemiBold
            });
            var sub = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            sub.Children.Add(new TextBlock
            {
                Text = g == null ? "（未打开）" : g.RootPath,
                FontSize = 12,
                Foreground = Ui.Brush("Brush.Text3"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            sub.Children.Add(new TextBlock
            {
                Text = "最后扫描 " + _scanTime,
                Style = Ui.Style("Text.Mono"),
                Margin = new Thickness(8, 0, 0, 0),
                Foreground = Ui.Brush("Brush.Text3")
            });
            texts.Children.Add(sub);
            Grid.SetColumn(texts, 1);
            grid.Children.Add(texts);
            return grid;
        }

        private UIElement DetectLine(GameDirectoryInfo g)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(15) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var icon = new IconPresenter
            {
                Width = 15,
                Height = 15,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 2, 0, 0),
                Data = Ui.Res<Geometry>(g.Problems.Count == 0 ? "Icon.i-check-circle" : "Icon.i-warn"),
                Stroke = Ui.Brush(g.Problems.Count == 0 ? "Brush.Ok" : "Brush.Warn")
            };
            Grid.SetColumn(icon, 0);
            grid.Children.Add(icon);

            string text = g.Problems.Count == 0
                ? "找到 Tgs.exe 与全部数据目录，可直接编辑。"
                : "识别到 " + g.Problems.Count + " 个问题：" + g.Problems[0];
            var t = new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                Foreground = Ui.Brush("Brush.Text2"),
                Margin = new Thickness(9, 0, 0, 0)
            };
            Grid.SetColumn(t, 1);
            grid.Children.Add(t);
            return grid;
        }

        private Border Fact(string label, string value, string sub, int column)
        {
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock { Text = label, Style = Ui.Style("Text.FactLabel") });
            stack.Children.Add(new TextBlock { Text = value, Style = Ui.Style("Text.FactValue") });
            stack.Children.Add(new TextBlock { Text = sub, Style = Ui.Style("Text.FactSub") });
            var border = new Border { Style = Ui.Style("Fact"), Child = stack };
            Grid.SetColumn(border, column);
            if (column > 0) border.Margin = new Thickness(8, 0, 0, 0);
            return border;
        }

        private Border HintRow(string iconKey, string text, bool topMargin)
        {
            var grid = new Grid { Margin = new Thickness(0, topMargin ? 10 : 0, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(13) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var icon = new IconPresenter
            {
                Width = 13,
                Height = 13,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 2, 0, 0),
                Data = Ui.Res<Geometry>("Icon.i-" + iconKey),
                Stroke = Ui.Brush("Brush.Text3")
            };
            Grid.SetColumn(icon, 0);
            grid.Children.Add(icon);
            var t = new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                LineHeight = 21,
                Foreground = Ui.Brush("Brush.Text2"),
                Margin = new Thickness(8, 0, 0, 0)
            };
            Grid.SetColumn(t, 1);
            grid.Children.Add(t);
            return new Border { Child = grid };
        }

        private Border Card(string title, UIElement body)
        {
            var stack = new StackPanel();
            var head = new Border { Style = Ui.Style("CardHead") };
            head.Child = new TextBlock { Text = title, Style = Ui.Style("Text.CardHead") };
            stack.Children.Add(head);
            stack.Children.Add(body);
            return new Border { Style = Ui.Style("Card"), Margin = new Thickness(0, 0, 0, 12), Child = stack };
        }

        // ================= 事件 =================

        private void Row_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var row = sender as Border;
            if (row == null) return;
            if (_selectedRow != null && _selectedRow != row)
                _selectedRow.Background = Brushes.Transparent;
            _selectedRow = row;
            row.Background = Ui.Brush("Brush.RowSelected");
        }

        private void Action_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            if (button == null || Shell == null) return;
            string key = button.Tag as string;
            if (!string.IsNullOrEmpty(key)) Shell.NavigateTo(key);
        }

        private void ChangeFolder_Click(object sender, RoutedEventArgs e)
        {
            if (Shell != null) Shell.OpenGameFolder();
        }

        private void Rescan_Click(object sender, RoutedEventArgs e)
        {
            if (Shell == null || Shell.Game == null) return;
            Shell.LoadGameDirectory(Shell.Game.RootPath, true);
        }

        private void Up_Click(object sender, RoutedEventArgs e)
        {
            if (Shell == null || Shell.Game == null) return;
            DirectoryInfo parent = Directory.GetParent(Shell.Game.RootPath);
            if (parent != null) OpenInExplorer(parent.FullName);
        }

        private void CrumbRoot_Click(object sender, RoutedEventArgs e)
        {
            if (Shell == null || Shell.Game == null) return;
            OpenInExplorer(Shell.Game.RootPath);
        }

        private static void OpenInExplorer(string path)
        {
            try { Process.Start("explorer.exe", "\"" + path + "\""); }
            catch (Exception) { }
        }
    }
}