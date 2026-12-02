using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TgsEdit.App.Controls;
using TgsEdit.App.Infrastructure;
using TgsEdit.App.Services;
using TgsEdit.Core;

namespace TgsEdit.App.Views
{
    /// <summary>
    /// 关卡 · 摘要与文本页（设计稿 level-brief.html）：
    /// 本关概览 + 7×7 阵营关系矩阵（可点选结盟）+ 玩家阵营 + 四段文本（标题/简报/胜利/失败）。
    /// </summary>
    public partial class LevelBriefPage : PageBase, Infrastructure.IConfirmLeave
    {
        private const int TextCapacity = 0x400 - 1;   // 每段文本区块 1,024 B，留一个 NUL
        private const int TitleCapacity = 32;

        private MisFile _mis;
        private List<MisMissionInfo> _missions = new List<MisMissionInfo>();
        private MisMissionInfo _current;
        private int _activeTab;            // 0 简报 / 1 胜利 / 2 失败
        private string _loadedText = string.Empty;
        private bool _suppressText;
        private CheckBox _liveCheck;

        public bool ConfirmLeave(string action)
        {
            return LevelWrite.ConfirmDiscard(Window.GetWindow(this), _mis, action);
        }

        public LevelBriefPage()
        {
            InitializeComponent();
            Chrome.MissionSelected += Chrome_MissionSelected;
            Chrome.WriteRequested += Chrome_WriteRequested;
            Chrome.RevertRequested += Chrome_RevertRequested;
            Chrome.ReloadRequested += Chrome_ReloadRequested;
            Chrome.TabRequested += Chrome_TabRequested;

            _liveCheck = new CheckBox
            {
                Style = Ui.Style("Check"),
                Content = "实时字数校验",
                IsChecked = true,
                VerticalAlignment = VerticalAlignment.Center
            };
            _liveCheck.Click += delegate { UpdateCounters(); };
            Chrome.RightContent = _liveCheck;
        }

        // ================= 状态栏 / 标题栏 =================

        public override string TitleBarFile
        {
            get { return _mis != null ? _mis.FilePath : base.TitleBarFile; }
        }

        public override bool TitleFileEdited
        {
            get { return _mis != null && _mis.IsDirty; }
        }

        public override string StatusLeft
        {
            get { return TitleBarFile ?? "未打开文件"; }
        }

        public override string StatusMid
        {
            get { return _mis == null ? string.Empty : "头部 0x10DC B · 文本 GBK · 换行 CRLF · 单区块 1,024 B"; }
        }

        public override string StatusExtra
        {
            get
            {
                if (_mis == null) return string.Empty;
                return string.Format("标题 {0} B · 简报 {1} B · 胜利 {2} B · 失败 {3} B",
                    TextCodec.ByteCount(_mis.Title), TextCodec.ByteCount(_mis.Brief),
                    TextCodec.ByteCount(_mis.Victory), TextCodec.ByteCount(_mis.Defeat));
            }
        }

        public override string StatusDotText
        {
            get { return _mis == null ? "未载入" : "已载入"; }
        }

        public override bool StatusDotVisible
        {
            get { return _mis != null; }
        }

        public override string StatusRight
        {
            get
            {
                if (_mis == null) return string.Empty;
                int n = _mis.ChangeCount;
                return n > 0 ? n + " 处改动待写入" : "未修改";
            }
        }

        public override void OnActivated()
        {
            base.OnActivated();
            if (_mis == null) LoadMissionList();
            else RefreshAll();
        }

        private void RefreshAll()
        {
            if (_mis != null)
            {
                BuildOverview();
                BuildMatrix();
            }
            ApplyUiFromMis();
            Chrome.UpdateAll();
            if (Shell != null) Shell.RefreshStatus();
        }

        // ================= 载入 =================

        private void LoadMissionList()
        {
            if (Shell == null || Shell.Game == null)
            {
                Chrome.Bind(null, null, null, "level-brief");
                return;
            }
            string error;
            _missions = MisFile.ListMissions(Shell.Game, out error);
            if (_missions.Count == 0)
            {
                Chrome.Bind(null, null, null, "level-brief");
                return;
            }
            MisMissionInfo pick = null;
            if (!string.IsNullOrEmpty(LevelState.LastMissionPath))
            {
                foreach (MisMissionInfo m in _missions)
                {
                    if (string.Equals(m.FilePath, LevelState.LastMissionPath, StringComparison.OrdinalIgnoreCase)) { pick = m; break; }
                }
            }
            if (pick == null) pick = _missions[0];
            LoadMission(pick);
        }

        private void LoadMission(MisMissionInfo info)
        {
            if (info == null) return;
            string error;
            MisFile mis = MisFile.Load(info.FilePath, out error);
            if (mis == null)
            {
                MessageBox.Show(Window.GetWindow(this), "任务解析失败：" + error, "摘要与文本",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            _mis = mis;
            _current = info;
            LevelState.LastMissionPath = info.FilePath;
            _activeTab = 0;
            TabBrief.IsChecked = true;
            Chrome.Bind(mis, info, _missions, "level-brief");
            RefreshAll();
        }

        private void ApplyUiFromMis()
        {
            if (_mis == null)
            {
                TitleBox.Text = string.Empty;
                LoadTextToArea(string.Empty);
                return;
            }
            _suppressText = true;
            TitleBox.Text = _mis.Title;
            _suppressText = false;
            LoadTextToArea(TextForTab(_activeTab));

            PlayerTeamText.Text = "t" + _mis.PlayerTeam + "  " + TeamName((int)_mis.PlayerTeam);
            PlayerTeamSwatch.Background = TeamBrush((int)_mis.PlayerTeam);
        }

        private string TextForTab(int tab)
        {
            if (_mis == null) return string.Empty;
            switch (tab)
            {
                case 1: return _mis.Victory;
                case 2: return _mis.Defeat;
                default: return _mis.Brief;
            }
        }

        private void LoadTextToArea(string text)
        {
            _suppressText = true;
            TextArea.Text = text ?? string.Empty;
            _loadedText = _suppressText ? (text ?? string.Empty) : string.Empty;
            _suppressText = false;
            UpdateCounters();
        }

        // ================= 概览 =================

        private void BuildOverview()
        {
            OverviewGrid.Children.Clear();
            if (_mis == null) return;

            int built = 0;
            for (int c = 0; c < _mis.CityCount; c++)
            {
                for (int s = 0; s < 8; s++) if (_mis.GetCityBuilding(c, s) > 0) built++;
            }
            var teamCounts = new SortedDictionary<int, int>();
            for (int i = 0; i < _mis.UnitCount; i++)
            {
                int t = _mis.GetUnitTeam(i);
                if (t >= 0 && t <= 6)
                {
                    int n;
                    teamCounts.TryGetValue(t, out n);
                    teamCounts[t] = n + 1;
                }
            }
            string unitSub = string.Empty;
            foreach (KeyValuePair<int, int> kv in teamCounts)
            {
                if (unitSub.Length > 0) unitSub += " · ";
                unitSub += "t" + kv.Key + " " + kv.Value;
            }

            int allyPairs = 0;
            string allySub = string.Empty;
            for (int i = 0; i < 7; i++)
            {
                for (int j = i + 1; j < 7; j++)
                {
                    if (_mis.GetRelation(i, j) != 0)
                    {
                        allyPairs++;
                        if (allySub.Length < 18) allySub += (allySub.Length > 0 ? " · " : "") + "t" + i + "–t" + j;
                    }
                }
            }
            if (allyPairs == 0) allySub = "无";

            OverviewGrid.Children.Add(OverviewCard("地图", _mis.W + "×" + _mis.H,
                _mis.CellCount.ToString("N0", CultureInfo.CurrentCulture) + " 格"));
            OverviewGrid.Children.Add(OverviewCard("城市", _mis.CityCount.ToString(),
                string.Format("建筑 {0}/{1}", built, _mis.CityCount * 8)));
            OverviewGrid.Children.Add(OverviewCard("单位", _mis.UnitCount.ToString(), unitSub));
            OverviewGrid.Children.Add(OverviewCard("结盟", allyPairs + " 对", allySub));
        }

        private FrameworkElement OverviewCard(string key, string value, string sub)
        {
            var card = new Border { Style = Ui.Style("OvCard"), Margin = new Thickness(0, 0, 8, 0) };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = key,
                FontSize = 11,
                Foreground = Ui.Brush("Brush.Text2"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            stack.Children.Add(new TextBlock
            {
                Text = value,
                FontSize = 20,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 2, 0, 0),
                Foreground = Ui.Brush("Brush.Text")
            });
            stack.Children.Add(new TextBlock
            {
                Text = sub,
                FontSize = 11,
                Margin = new Thickness(0, 1, 0, 0),
                Foreground = Ui.Brush("Brush.Text2"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            card.Child = stack;
            return card;
        }

        // ================= 阵营关系矩阵 =================

        private void BuildMatrix()
        {
            MatrixHost.Children.Clear();
            if (_mis == null) return;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(98) });
            for (int i = 0; i < 7; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(31) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
            for (int i = 0; i < 7; i++) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(25) });

            // 表头：t0..t6
            for (int j = 0; j < 7; j++)
            {
                var tb = new TextBlock
                {
                    Text = "t" + j,
                    FontSize = 11,
                    Foreground = Ui.Brush("Brush.Text3"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetRow(tb, 0);
                Grid.SetColumn(tb, j + 1);
                grid.Children.Add(tb);
            }

            for (int i = 0; i < 7; i++)
            {
                var head = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                head.Children.Add(new Border
                {
                    Width = 8,
                    Height = 8,
                    CornerRadius = new CornerRadius(2),
                    Background = TeamBrush(i),
                    VerticalAlignment = VerticalAlignment.Center
                });
                head.Children.Add(new TextBlock
                {
                    Text = "t" + i,
                    FontSize = 12,
                    Foreground = Ui.Brush("Brush.Text2"),
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                if (i == (int)_mis.PlayerTeam)
                {
                    head.Children.Add(new Border
                    {
                        Style = Ui.Style("Chip.Blue"),
                        Height = 15,
                        Padding = new Thickness(4, 0, 4, 0),
                        Margin = new Thickness(5, 0, 0, 0),
                        Child = new TextBlock
                        {
                            Text = "玩家",
                            FontSize = 10,
                            Foreground = Ui.Brush("Brush.InspBlueInk"),
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    });
                }
                Grid.SetRow(head, i + 1);
                Grid.SetColumn(head, 0);
                grid.Children.Add(head);

                for (int j = 0; j < 7; j++)
                {
                    bool self = i == j;
                    bool allied = !self && _mis.GetRelation(i, j) != 0;
                    bool playerCol = j == (int)_mis.PlayerTeam;

                    var cell = new Border
                    {
                        Height = 22,
                        Margin = new Thickness(1),
                        CornerRadius = new CornerRadius(2),
                        Background = allied ? Ui.Brush("Brush.AlliedBg") : Ui.Brush("Brush.Surface3"),
                        BorderBrush = playerCol ? Ui.Brush("Brush.PlayerOutline") : Brushes.Transparent,
                        BorderThickness = new Thickness(playerCol ? 1.5 : 0),
                        Cursor = self ? Cursors.Arrow : Cursors.Hand,
                        Child = new TextBlock
                        {
                            Text = self ? "·" : (allied ? "1" : "0"),
                            FontSize = 11,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center,
                            Foreground = allied ? Ui.Brush("Brush.AlliedInk") : Ui.Brush("Brush.Text3")
                        }
                    };
                    if (!self)
                    {
                        int row = i, col = j;
                        cell.MouseLeftButtonUp += delegate { ToggleRelation(row, col); };
                    }
                    Grid.SetRow(cell, i + 1);
                    Grid.SetColumn(cell, j + 1);
                    grid.Children.Add(cell);
                }
            }

            MatrixHost.Children.Add(grid);
        }

        private void ToggleRelation(int i, int j)
        {
            if (_mis == null) return;
            uint next = _mis.GetRelation(i, j) != 0 ? 0u : 1u;
            _mis.SetRelation(i, j, next);
            _mis.SetRelation(j, i, next);
            BuildMatrix();
            BuildOverview();
            Chrome.UpdateDirty();
            if (Shell != null) Shell.RefreshStatus();
        }

        private void PlayerTeamButton_Click(object sender, RoutedEventArgs e)
        {
            if (_mis == null) return;
            OptionList.Children.Clear();
            for (int t = 0; t <= 6; t++)
            {
                int team = t;
                var button = new Button
                {
                    Style = Ui.Style("MenuItemButton"),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                var content = new StackPanel { Orientation = Orientation.Horizontal };
                content.Children.Add(new Border
                {
                    Width = 8,
                    Height = 8,
                    CornerRadius = new CornerRadius(2),
                    Background = TeamBrush(team),
                    VerticalAlignment = VerticalAlignment.Center
                });
                content.Children.Add(new TextBlock
                {
                    Text = "t" + team + "  " + TeamName(team),
                    Margin = new Thickness(7, 0, 0, 0),
                    FontSize = 13,
                    VerticalAlignment = VerticalAlignment.Center
                });
                button.Content = content;
                button.Click += delegate
                {
                    OptionPopup.IsOpen = false;
                    if (_mis == null) return;
                    _mis.SetPlayerTeam((uint)team);
                    ApplyUiFromMis();
                    BuildMatrix();
                    BuildOverview();
                    Chrome.UpdateAll();
                    if (Shell != null) Shell.RefreshStatus();
                };
                OptionList.Children.Add(button);
            }
            OptionPopup.PlacementTarget = PlayerTeamButton;
            OptionPopup.IsOpen = true;
        }

        // ================= 文本编辑 =================

        private void TextTab_Click(object sender, RoutedEventArgs e)
        {
            if (_suppressText || _mis == null) return;
            RadioButton rb = sender as RadioButton;
            if (rb == null) return;
            int target = int.Parse((string)rb.Tag, CultureInfo.InvariantCulture);
            if (target == _activeTab) return;

            if (!FlushText(false))
            {
                // 当前文本超容量：停在原页签
                RadioButton current = _activeTab == 1 ? TabVictory : (_activeTab == 2 ? TabDefeat : TabBrief);
                _suppressText = true;
                current.IsChecked = true;
                _suppressText = false;
                MessageBox.Show(Window.GetWindow(this), "当前文本超过 1,024 字节，请先缩短再切换页签。",
                    "任务文本", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _activeTab = target;
            LoadTextToArea(TextForTab(target));
        }

        private void TextArea_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressText) return;
            if (_liveCheck != null && _liveCheck.IsChecked == true) UpdateCounters();
        }

        private void TextArea_LostFocus(object sender, RoutedEventArgs e)
        {
            FlushText(false);
        }

        /// <summary>把当前页签的文本写回 MisFile；超容量时按参数决定是否弹窗/回退。</summary>
        private bool FlushText(bool quiet)
        {
            if (_mis == null || _suppressText) return true;
            string text = TextArea.Text ?? string.Empty;
            int bytes = TextCodec.ByteCount(text);
            if (bytes > TextCapacity)
            {
                if (!quiet)
                {
                    MessageBox.Show(Window.GetWindow(this),
                        string.Format("这段文本 {0} 字节，超过单区块容量 1,024 字节（GBK）。请缩短后再写回。", bytes),
                        "任务文本", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                _suppressText = true;
                TextArea.Text = _loadedText;
                _suppressText = false;
                UpdateCounters();
                return false;
            }

            switch (_activeTab)
            {
                case 1: _mis.SetVictory(text); break;
                case 2: _mis.SetDefeat(text); break;
                default: _mis.SetBrief(text); break;
            }
            _loadedText = text;
            UpdateCounters();
            Chrome.UpdateDirty();
            if (Shell != null) Shell.RefreshStatus();
            return true;
        }

        private void UpdateCounters()
        {
            if (TextArea == null) return;
            string text = TextArea.Text ?? string.Empty;
            int bytes = TextCodec.ByteCount(text);
            int chars = text.Length;
            CharCountRun.Text = chars.ToString("N0", CultureInfo.CurrentCulture);
            ByteCountRun.Text = bytes.ToString("N0", CultureInfo.CurrentCulture);

            bool ok = bytes <= TextCapacity;
            ValidChip.Style = Ui.Style(ok ? "Chip.Ok" : "Chip.Danger");
            ValidText.Text = ok ? "可写回" : "超出容量";
            ValidText.Foreground = Ui.Brush(ok ? "Brush.OkInk" : "Brush.Danger");
            if (ValidChip.Child is StackPanel)
            {
                foreach (object child in ((StackPanel)ValidChip.Child).Children)
                {
                    IconPresenter icon = child as IconPresenter;
                    if (icon != null) icon.Stroke = Ui.Brush(ok ? "Brush.OkInk" : "Brush.Danger");
                }
            }
        }

        private void TitleBox_LostFocus(object sender, RoutedEventArgs e) { ApplyTitle(); }

        private void TitleBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { ApplyTitle(); Keyboard.ClearFocus(); }
        }

        private void ApplyTitle()
        {
            if (_mis == null || _suppressText) return;
            string value = TitleBox.Text ?? string.Empty;
            if (TextCodec.ByteCount(value) > TitleCapacity)
            {
                MessageBox.Show(Window.GetWindow(this), "任务标题最多 32 字节（GBK）。", "任务标题",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                _suppressText = true;
                TitleBox.Text = _mis.Title;
                _suppressText = false;
                return;
            }
            if (value == _mis.Title) return;
            _mis.SetTitle(value);
            Chrome.UpdateHeader();
            Chrome.UpdateDirty();
            if (Shell != null) Shell.RefreshStatus();
        }

        // ================= Chrome 事件 =================

        private void Chrome_MissionSelected(object sender, MissionEventArgs e)
        {
            if (!FlushText(false)) return;
            if (!LevelWrite.ConfirmDiscard(Window.GetWindow(this), _mis, "切换任务")) return;
            LoadMission(e.Mission);
        }

        private void Chrome_WriteRequested(object sender, EventArgs e)
        {
            if (_mis == null) return;
            if (!FlushText(false)) return;
            ApplyTitle();
            if (LevelWrite.ConfirmAndWrite(Window.GetWindow(this), _mis, Shell != null ? Shell.Game : null))
            {
                RefreshAll();
            }
        }

        private void Chrome_RevertRequested(object sender, EventArgs e)
        {
            if (LevelWrite.ConfirmRevert(Window.GetWindow(this), _mis))
            {
                RefreshAll();
            }
        }

        private void Chrome_ReloadRequested(object sender, EventArgs e)
        {
            if (LevelWrite.ConfirmReload(Window.GetWindow(this), _mis))
            {
                RefreshAll();
            }
        }

        private void Chrome_TabRequested(object sender, TabEventArgs e)
        {
            if (!FlushText(false))
            {
                Chrome.SetSelectedTab("level-brief");
                return;
            }
            if (!LevelWrite.ConfirmDiscard(Window.GetWindow(this), _mis, "切换页面"))
            {
                Chrome.SetSelectedTab("level-brief");
                return;
            }
            if (Shell != null) Shell.NavigateTo(e.PageKey);
        }

        // ================= 颜色 =================

        private static readonly string[] TeamNames = { "红", "蓝", "绿", "黄", "紫", "青", "棕" };

        private static string TeamName(int team)
        {
            return team >= 0 && team < TeamNames.Length ? TeamNames[team] : "";
        }

        private static Brush TeamBrush(int team)
        {
            if (team >= 0 && team <= 6) return Ui.Brush("Brush.Team" + team);
            return Ui.Brush("Brush.TeamNeutral");
        }
    }
}