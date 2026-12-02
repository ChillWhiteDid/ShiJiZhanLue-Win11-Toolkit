using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using TgsEdit.App.Controls;
using TgsEdit.App.Infrastructure;
using TgsEdit.App.Services;
using TgsEdit.Core;

namespace TgsEdit.App.Views
{
    /// <summary>
    /// 关卡 · 单位页（设计稿 level-units.html）：
    /// 单位表（可搜索/按阵营筛选/只看有改动）+ 检查器（坐标/编组/等级/队伍/名称/7 属性/15 战术标志/分布）。
    /// 注意：.mis 单位记录不含「兵力/机动/燃油/弹药」——那是运行时/槽数据，本页不伪造；
    /// 显示的是记录真实字段（组/编号/名称/等级/变体/坐标/属性/战术标志）。
    /// </summary>
    public partial class LevelUnitsPage : PageBase, Infrastructure.IConfirmLeave
    {
        private static readonly double[] Columns = { 40, 60, 110, 90, 40, 40, 48, 48, 64, 80, 76 };

        private MisFile _mis;
        private List<MisMissionInfo> _missions = new List<MisMissionInfo>();
        private MisMissionInfo _current;
        private int _selected = -1;
        private int _teamFilter = -1;
        private bool _suppressUi;

        private readonly List<Grid> _rowGrids = new List<Grid>();
        private readonly List<int> _rowUnits = new List<int>();
        private readonly List<TextBox> _attrBoxes = new List<TextBox>();

        public bool ConfirmLeave(string action)
        {
            return LevelWrite.ConfirmDiscard(Window.GetWindow(this), _mis, action);
        }

        public LevelUnitsPage()
        {
            InitializeComponent();
            Chrome.MissionSelected += Chrome_MissionSelected;
            Chrome.WriteRequested += Chrome_WriteRequested;
            Chrome.RevertRequested += Chrome_RevertRequested;
            Chrome.ReloadRequested += Chrome_ReloadRequested;
            Chrome.TabRequested += Chrome_TabRequested;
        }

        // ================= 状态栏 =================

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
            get
            {
                if (_mis == null) return string.Empty;
                return string.Format("单位表 {0} 条 × 0x118 B = {1} B", _mis.UnitCount, _mis.UnitCount * 0x118);
            }
        }

        public override string StatusExtra
        {
            get
            {
                if (_mis == null) return string.Empty;
                var counts = TeamCounts();
                string s = string.Empty;
                foreach (KeyValuePair<int, int> kv in counts)
                {
                    if (s.Length > 0) s += " · ";
                    s += "t" + kv.Key + " " + kv.Value;
                }
                return s.Length == 0 ? "无单位" : "阵营分布 " + s;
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
                BuildTeamFilter();
                BuildTable();
            }
            UpdateInspector();
            Chrome.UpdateAll();
            if (Shell != null) Shell.RefreshStatus();
        }

        private SortedDictionary<int, int> TeamCounts()
        {
            var counts = new SortedDictionary<int, int>();
            if (_mis == null) return counts;
            for (int i = 0; i < _mis.UnitCount; i++)
            {
                int t = _mis.GetUnitTeam(i);
                if (t < 0 || t > 6) continue;
                int n;
                counts.TryGetValue(t, out n);
                counts[t] = n + 1;
            }
            return counts;
        }

        // ================= 载入 =================

        private void LoadMissionList()
        {
            if (Shell == null || Shell.Game == null)
            {
                Chrome.Bind(null, null, null, "level-units");
                return;
            }
            string error;
            _missions = MisFile.ListMissions(Shell.Game, out error);
            if (_missions.Count == 0)
            {
                Chrome.Bind(null, null, null, "level-units");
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
                MessageBox.Show(Window.GetWindow(this), "任务解析失败：" + error, "单位",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            _mis = mis;
            _current = info;
            LevelState.LastMissionPath = info.FilePath;
            _teamFilter = -1;
            _selected = mis.UnitCount > 0 ? 0 : -1;
            Chrome.Bind(mis, info, _missions, "level-units");
            MiniMap.Mis = mis;
            MiniMap.ShowCities = true;
            MiniMap.ShowUnits = true;
            RefreshAll();
        }

        // ================= 表格 =================

        private static Grid MakeRowGrid()
        {
            var g = new Grid();
            foreach (double w in Columns) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            return g;
        }

        private static TextBlock Cell(string text, bool num, bool faint, bool mono, bool index)
        {
            var tb = new TextBlock
            {
                Text = text,
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 6, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            if (num) { tb.TextAlignment = TextAlignment.Right; tb.FontFamily = Ui.Font("Font.Mono"); tb.FontSize = 12; }
            if (mono) { tb.FontFamily = Ui.Font("Font.Mono"); tb.FontSize = 11; }
            tb.Foreground = Ui.Brush(faint ? "Brush.Text3" : (index ? "Brush.Text3" : "Brush.Text"));
            tb.Tag = tb.Foreground;
            return tb;
        }

        private static UIElement Place(UIElement element, int column)
        {
            Grid.SetColumn(element, column);
            return element;
        }

        private void BuildTeamFilter()
        {
            TeamSeg.Children.Clear();
            var counts = TeamCounts();
            int total = _mis != null ? (int)_mis.UnitCount : 0;
            TeamSeg.Children.Add(TeamFilterButton("全部 " + total, -1));
            foreach (KeyValuePair<int, int> kv in counts)
            {
                int team = kv.Key;
                var rb = TeamFilterButton("t" + team + " " + kv.Value, team);
                TeamSeg.Children.Add(rb);
            }
        }

        private RadioButton TeamFilterButton(string text, int team)
        {
            var rb = new RadioButton
            {
                Style = Ui.Style("SegItem"),
                GroupName = "UnitTeamFilter",
                Content = text,
                Tag = team,
                IsChecked = _teamFilter == team
            };
            rb.Click += delegate
            {
                _teamFilter = (int)rb.Tag;
                BuildTable();
            };
            return rb;
        }

        private void BuildTable()
        {
            TableHeader.Children.Clear();
            RowsPanel.Children.Clear();
            _rowGrids.Clear();
            _rowUnits.Clear();
            if (_mis == null) return;

            var head = MakeRowGrid();
            head.Height = 32;
            head.Background = Ui.Brush("Brush.Surface2");
            string[] titles = { "#", "归属", "部队名", "指挥官", "组", "编号", "等级", "变体", "坐标", "战术标志", "偏移" };
            for (int i = 0; i < titles.Length; i++)
            {
                var tb = new TextBlock
                {
                    Text = titles[i],
                    FontSize = 11,
                    Foreground = Ui.Brush("Brush.Text2"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(10, 0, 6, 0)
                };
                if (i == 0 || i == 4 || i == 5 || i == 6 || i == 7 || i == 8 || i == 9) tb.TextAlignment = TextAlignment.Right;
                Grid.SetColumn(tb, i);
                head.Children.Add(tb);
            }
            TableHeader.Children.Add(head);

            string search = SearchBox != null ? (SearchBox.Text ?? string.Empty).Trim() : string.Empty;
            int shown = 0;
            for (int i = 0; i < _mis.UnitCount; i++)
            {
                int index = i;
                int team = _mis.GetUnitTeam(index);
                if (_teamFilter >= 0 && team != _teamFilter) continue;
                if (OnlyChangedCheck != null && OnlyChangedCheck.IsChecked == true &&
                    !_mis.RangeChanged(_mis.UnitOffset(index), 0x118)) continue;

                string name = _mis.GetUnitName(index);
                string commander = _mis.GetUnitCommander(index);
                if (search.Length > 0)
                {
                    string hay = (name + " " + commander + " " + _mis.GetUnitGroup(index) + " " + _mis.GetUnitType(index)).ToLowerInvariant();
                    if (hay.IndexOf(search.ToLowerInvariant(), StringComparison.Ordinal) < 0) continue;
                }

                var row = MakeRowGrid();
                row.Height = 30;
                row.Background = Brushes.Transparent;
                row.Children.Add(Place(Cell(index.ToString(), false, true, false, true), 0));
                row.Children.Add(Place(TeamCell(team), 1));
                row.Children.Add(Place(Cell(string.IsNullOrEmpty(name) ? "（自动）" : name, false, string.IsNullOrEmpty(name), false, false), 2));
                row.Children.Add(Place(Cell(string.IsNullOrEmpty(commander) ? "—" : commander, false, string.IsNullOrEmpty(commander), false, false), 3));
                row.Children.Add(Place(Cell(_mis.GetUnitGroup(index).ToString(), true, false, false, false), 4));
                row.Children.Add(Place(Cell(_mis.GetUnitType(index).ToString(), true, false, false, false), 5));
                row.Children.Add(Place(Cell(_mis.GetUnitLevel(index).ToString(), true, false, false, false), 6));
                row.Children.Add(Place(Cell(_mis.GetUnitVariant(index).ToString(), true, false, false, false), 7));
                row.Children.Add(Place(Cell(_mis.GetUnitX(index) + "," + _mis.GetUnitY(index), true, false, true, false), 8));
                row.Children.Add(Place(FlagsCell(index), 9));
                row.Children.Add(Place(Cell("0x" + _mis.UnitOffset(index).ToString("X"), false, true, true, false), 10));

                row.MouseEnter += delegate { if (_selected != index) row.Background = Ui.Brush("Brush.RowHover"); };
                row.MouseLeave += delegate { if (_selected != index) row.Background = Brushes.Transparent; };
                row.MouseLeftButtonDown += delegate
                {
                    if (_mis == null) return;
                    SelectUnit(index);
                };

                _rowGrids.Add(row);
                _rowUnits.Add(index);
                RowsPanel.Children.Add(row);
                RowsPanel.Children.Add(new Border { Height = 1, Background = Ui.Brush("Brush.LineSoft") });
                shown++;
            }

            UnitTableMeta.Text = string.Format("UNIT · 0x118 × {0}", _mis.UnitCount);
            UnitCountText.Text = string.Format("{0} / {1}", shown, _mis.UnitCount);
            UpdateRowStyles();
        }

        private static StackPanel TeamCell(int team)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 6, 0) };
            sp.Children.Add(new Border
            {
                Width = 8,
                Height = 8,
                CornerRadius = new CornerRadius(2),
                Background = TeamBrush(team),
                VerticalAlignment = VerticalAlignment.Center
            });
            sp.Children.Add(new TextBlock
            {
                Text = team >= 0 && team <= 6 ? "t" + team : "—",
                Margin = new Thickness(6, 0, 0, 0),
                FontSize = 13,
                Foreground = Ui.Brush("Brush.Text2"),
                VerticalAlignment = VerticalAlignment.Center
            });
            return sp;
        }

        private UIElement FlagsCell(int index)
        {
            int n = _mis.CountUnitFlags(index);
            var border = new Border
            {
                Style = Ui.Style(n > 0 ? "Chip" : "Chip.Plain"),
                Height = 17,
                Padding = new Thickness(6, 0, 6, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
                Child = new TextBlock
                {
                    Text = n + " 项",
                    FontSize = 11,
                    Foreground = Ui.Brush(n > 0 ? "Brush.Text2" : "Brush.Text3"),
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            return border;
        }

        private void UpdateRowStyles()
        {
            for (int i = 0; i < _rowGrids.Count; i++)
            {
                bool sel = _rowUnits[i] == _selected;
                _rowGrids[i].Background = sel ? Ui.Brush("Brush.RowSelected") : Brushes.Transparent;
                foreach (TextBlock tb in FindTextBlocks(_rowGrids[i]))
                {
                    if (tb.Tag is Brush) tb.Foreground = sel ? Ui.Brush("Brush.SelectedInk") : (Brush)tb.Tag;
                }
            }
        }

        private static IEnumerable<TextBlock> FindTextBlocks(DependencyObject root)
        {
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                TextBlock tb = child as TextBlock;
                if (tb != null) yield return tb;
                foreach (TextBlock nested in FindTextBlocks(child)) yield return nested;
            }
        }

        private void SelectUnit(int index)
        {
            if (_mis == null || index < 0 || index >= _mis.UnitCount) return;
            _selected = index;
            UpdateRowStyles();
            UpdateInspector();
        }

        // 单位增删 / 单位刷放在「任务关卡 · 地形」页的地图检查器中，单位表页只负责浏览与字段编辑。

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (SearchPlaceholder != null)
            {
                SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text)
                    ? Visibility.Visible : Visibility.Collapsed;
            }
            if (_mis != null) BuildTable();
        }

        private void Filter_Changed(object sender, RoutedEventArgs e)
        {
            if (_mis != null) BuildTable();
        }

        // ================= 检查器 =================

        private void UpdateInspector()
        {
            if (_mis == null || _selected < 0 || _selected >= _mis.UnitCount)
            {
                UnitTitle.Text = "单位";
                UnitSubTeam.Text = "—";
                UnitSubIndex.Text = "记录 —";
                AttrGrid.Children.Clear();
                FlagGrid.Children.Clear();
                return;
            }

            _suppressUi = true;
            try
            {
                int index = _selected;
                int team = _mis.GetUnitTeam(index);
                string name = _mis.GetUnitName(index);
                string commander = _mis.GetUnitCommander(index);

                UnitTitle.Text = string.IsNullOrEmpty(name) ? "（自动命名）" : name;
                UnitTeamSwatch.Background = TeamBrush(team);
                UnitSubTeam.Text = (team >= 0 && team <= 6 ? "t" + team + " " + TeamRole(team) : "—") +
                                   "　组 " + _mis.GetUnitGroup(index) + " · 变体 " + _mis.GetUnitVariant(index);
                UnitSubIndex.Text = string.Format("记录 {0} / {1}　0x{2:X}", index, _mis.UnitCount, _mis.UnitOffset(index));

                UnitXBox.Text = _mis.GetUnitX(index).ToString();
                UnitYBox.Text = _mis.GetUnitY(index).ToString();
                UnitGroupBox.Text = _mis.GetUnitGroup(index).ToString();
                UnitTypeBox.Text = _mis.GetUnitType(index).ToString();
                UnitLevelBox.Text = _mis.GetUnitLevel(index).ToString();
                UnitVariantBox.Text = _mis.GetUnitVariant(index).ToString();
                TeamSwatch.Background = TeamBrush(team);
                TeamText.Text = team >= 0 && team <= 6 ? "t" + team + "  " + TeamName(team) : "—";
                UnitNameBox.Text = name;
                UnitNameBytes.Text = TextCodec.ByteCount(name) + "/32 B";
                CommanderBox.Text = commander;
                CommanderBytes.Text = TextCodec.ByteCount(commander) + "/32 B";

                MiniMap.SelectedX = (int)_mis.GetUnitX(index);
                MiniMap.SelectedY = (int)_mis.GetUnitY(index);
                MiniMap.InvalidateVisual();

                BuildAttributes();
                BuildFlags();
                BuildDistribution();
                Chrome.UpdateDirty();
            }
            finally
            {
                _suppressUi = false;
            }
            if (Shell != null) Shell.RefreshStatus();
        }

        private static string TeamRole(int team)
        {
            if (team == 0) return "红";
            return TeamName(team);
        }

        private void BuildAttributes()
        {
            AttrGrid.Children.Clear();
            _attrBoxes.Clear();
            for (int slot = 0; slot < 7; slot++)
            {
                int s = slot;
                var stack = new StackPanel { Margin = new Thickness(0, 0, 8, 8) };
                stack.Children.Add(new TextBlock
                {
                    Text = "属性 " + (slot + 1),
                    FontSize = 11,
                    Foreground = Ui.Brush("Brush.Text2"),
                    Margin = new Thickness(0, 0, 0, 4)
                });
                var box = new TextBox
                {
                    Style = Ui.Style("Input.Text"),
                    Text = _mis.GetUnitAttribute(_selected, slot).ToString(),
                    TextAlignment = TextAlignment.Right
                };
                box.LostFocus += delegate { ApplyAttribute(s, box); };
                box.KeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.Key == Key.Enter) { ApplyAttribute(s, box); Keyboard.ClearFocus(); }
                };
                _attrBoxes.Add(box);
                stack.Children.Add(box);
                AttrGrid.Children.Add(stack);
            }
        }

        private void ApplyAttribute(int slot, TextBox box)
        {
            if (_suppressUi || _mis == null || _selected < 0) return;
            uint v;
            if (!uint.TryParse(box.Text.Trim(), out v)) v = _mis.GetUnitAttribute(_selected, slot);
            _mis.SetUnitAttribute(_selected, slot, v);
            box.Text = v.ToString();
            Chrome.UpdateDirty();
            if (Shell != null) Shell.RefreshStatus();
        }

        private void BuildFlags()
        {
            FlagGrid.Children.Clear();
            int count = _mis.CountUnitFlags(_selected);
            FlagsHint.Text = "战术标志 " + count + "/15";
            for (int slot = 0; slot < 15; slot++)
            {
                int s = slot;
                bool on = _mis.GetUnitFlag(_selected, slot) != 0;
                var cell = new Border
                {
                    Height = 16,
                    Margin = new Thickness(0, 0, 3, 0),
                    CornerRadius = new CornerRadius(2),
                    Background = Ui.Brush(on ? "Brush.Primary" : "Brush.Surface3"),
                    BorderBrush = Ui.Brush(on ? "Brush.Primary" : "Brush.LineSoft"),
                    BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand,
                    ToolTip = "标志 " + (slot + 1) + "：0/1"
                };
                cell.MouseLeftButtonUp += delegate
                {
                    if (_mis == null || _selected < 0) return;
                    _mis.SetUnitFlag(_selected, s, on ? 0u : 1u);
                    BuildFlags();
                    BuildTable();
                    Chrome.UpdateDirty();
                    if (Shell != null) Shell.RefreshStatus();
                };
                FlagGrid.Children.Add(cell);
            }
        }

        private void BuildDistribution()
        {
            DistPanel.Children.Clear();
            var counts = TeamCounts();
            int total = (int)_mis.UnitCount;
            if (total <= 0 || counts.Count == 0) return;
            DistHint.Text = total + " 条";
            int max = 1;
            foreach (KeyValuePair<int, int> kv in counts) if (kv.Value > max) max = kv.Value;

            foreach (KeyValuePair<int, int> kv in counts)
            {
                int team = kv.Key;
                int n = kv.Value;
                var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(74) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });

                var label = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                label.Children.Add(new Border
                {
                    Width = 8,
                    Height = 8,
                    CornerRadius = new CornerRadius(2),
                    Background = TeamBrush(team),
                    VerticalAlignment = VerticalAlignment.Center
                });
                label.Children.Add(new TextBlock
                {
                    Text = "t" + team + " " + TeamName(team),
                    FontSize = 11,
                    Foreground = Ui.Brush("Brush.Text2"),
                    Margin = new Thickness(5, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                Grid.SetColumn(label, 0);
                row.Children.Add(label);

                var track = new Border
                {
                    Height = 10,
                    Background = Ui.Brush("Brush.HistTrack"),
                    CornerRadius = new CornerRadius(1),
                    VerticalAlignment = VerticalAlignment.Center
                };
                var fillGrid = new Grid();
                fillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(n, GridUnitType.Star) });
                fillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(1, max - n), GridUnitType.Star) });
                var fill = new Border { Background = TeamBrush(team), CornerRadius = new CornerRadius(1) };
                Grid.SetColumn(fill, 0);
                fillGrid.Children.Add(fill);
                track.Child = fillGrid;
                Grid.SetColumn(track, 1);
                row.Children.Add(track);

                var ct = new TextBlock
                {
                    Text = n.ToString(),
                    FontSize = 11,
                    TextAlignment = TextAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Ui.Brush("Brush.Text2")
                };
                Grid.SetColumn(ct, 2);
                row.Children.Add(ct);
                DistPanel.Children.Add(row);
            }
        }

        // ================= 编辑 =================

        private void UnitCoord_LostFocus(object sender, RoutedEventArgs e) { ApplyCoords(); }
        private void UnitGroup_LostFocus(object sender, RoutedEventArgs e) { ApplyNumbers(); }
        private void UnitType_LostFocus(object sender, RoutedEventArgs e) { ApplyNumbers(); }
        private void UnitLevel_LostFocus(object sender, RoutedEventArgs e) { ApplyNumbers(); }
        private void UnitVariant_LostFocus(object sender, RoutedEventArgs e) { ApplyNumbers(); }
        private void UnitName_LostFocus(object sender, RoutedEventArgs e) { ApplyName(true); }
        private void Commander_LostFocus(object sender, RoutedEventArgs e) { ApplyName(false); }

        private void UnitCoord_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { ApplyCoords(); Keyboard.ClearFocus(); } }
        private void UnitGroup_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { ApplyNumbers(); Keyboard.ClearFocus(); } }
        private void UnitType_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { ApplyNumbers(); Keyboard.ClearFocus(); } }
        private void UnitLevel_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { ApplyNumbers(); Keyboard.ClearFocus(); } }
        private void UnitVariant_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { ApplyNumbers(); Keyboard.ClearFocus(); } }
        private void UnitName_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { ApplyName(true); Keyboard.ClearFocus(); } }
        private void Commander_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { ApplyName(false); Keyboard.ClearFocus(); } }

        private void ApplyCoords()
        {
            if (_suppressUi || _mis == null || _selected < 0) return;
            uint x, y;
            if (!uint.TryParse(UnitXBox.Text.Trim(), out x) || !uint.TryParse(UnitYBox.Text.Trim(), out y) ||
                x >= _mis.W || y >= _mis.H)
            {
                UnitXBox.Text = _mis.GetUnitX(_selected).ToString();
                UnitYBox.Text = _mis.GetUnitY(_selected).ToString();
                return;
            }
            _mis.SetUnitX(_selected, x);
            _mis.SetUnitY(_selected, y);
            MiniMap.SelectedX = (int)x;
            MiniMap.SelectedY = (int)y;
            MiniMap.InvalidateVisual();
            BuildTable();
            AfterEdit();
        }

        private void ApplyNumbers()
        {
            if (_suppressUi || _mis == null || _selected < 0) return;
            uint group, type, level, variant;
            if (!uint.TryParse(UnitGroupBox.Text.Trim(), out group)) group = _mis.GetUnitGroup(_selected);
            if (!uint.TryParse(UnitTypeBox.Text.Trim(), out type)) type = _mis.GetUnitType(_selected);
            if (!uint.TryParse(UnitLevelBox.Text.Trim(), out level) || level < 1) level = _mis.GetUnitLevel(_selected);
            if (!uint.TryParse(UnitVariantBox.Text.Trim(), out variant)) variant = _mis.GetUnitVariant(_selected);
            _mis.SetUnitGroup(_selected, group);
            _mis.SetUnitType(_selected, type);
            _mis.SetUnitLevel(_selected, level);
            _mis.SetUnitVariant(_selected, variant);
            BuildTable();
            UpdateInspector();
            AfterEdit();
        }

        private void ApplyName(bool unitName)
        {
            if (_suppressUi || _mis == null || _selected < 0) return;
            TextBox box = unitName ? UnitNameBox : CommanderBox;
            TextBlock counter = unitName ? UnitNameBytes : CommanderBytes;
            string value = box.Text ?? string.Empty;
            if (TextCodec.ByteCount(value) > 32)
            {
                MessageBox.Show(Window.GetWindow(this), "名称最多 32 字节（GBK，一个汉字 2 字节）。", "单位名称",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                box.Text = unitName ? _mis.GetUnitName(_selected) : _mis.GetUnitCommander(_selected);
                return;
            }
            if (unitName) _mis.SetUnitName(_selected, value);
            else _mis.SetUnitCommander(_selected, value);
            counter.Text = TextCodec.ByteCount(value) + "/32 B";
            BuildTable();
            if (Shell != null) Shell.RefreshStatus();
            Chrome.UpdateDirty();
        }

        private void AfterEdit()
        {
            Chrome.UpdateDirty();
            if (Shell != null) Shell.RefreshStatus();
        }

        private void TeamButton_Click(object sender, RoutedEventArgs e)
        {
            if (_mis == null || _selected < 0) return;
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
                    if (_mis == null || _selected < 0) return;
                    _mis.SetUnitTeam(_selected, (byte)team);
                    BuildTeamFilter();
                    BuildTable();
                    UpdateInspector();
                    AfterEdit();
                };
                OptionList.Children.Add(button);
            }
            OptionPopup.PlacementTarget = TeamButton;
            OptionPopup.IsOpen = true;
        }

        private void Locate_Click(object sender, RoutedEventArgs e)
        {
            if (_mis == null || _selected < 0) return;
            if (!LevelWrite.ConfirmDiscard(Window.GetWindow(this), _mis, "跳到地形图")) return;
            LevelState.HasPendingCity = true;
            LevelState.PendingCityMissionPath = _mis.FilePath;
            LevelState.PendingCityX = (int)_mis.GetUnitX(_selected);
            LevelState.PendingCityY = (int)_mis.GetUnitY(_selected);
            if (Shell != null) Shell.NavigateTo("level-terrain");
        }

        // ================= Chrome 事件 =================

        private void Chrome_MissionSelected(object sender, MissionEventArgs e)
        {
            if (!LevelWrite.ConfirmDiscard(Window.GetWindow(this), _mis, "切换任务")) return;
            LoadMission(e.Mission);
        }

        private void Chrome_WriteRequested(object sender, EventArgs e)
        {
            if (_mis == null) return;
            if (LevelWrite.ConfirmAndWrite(Window.GetWindow(this), _mis, Shell != null ? Shell.Game : null))
            {
                RefreshAll();
            }
        }

        private void Chrome_RevertRequested(object sender, EventArgs e)
        {
            if (LevelWrite.ConfirmRevert(Window.GetWindow(this), _mis))
            {
                _selected = _mis.UnitCount > 0 ? 0 : -1;
                RefreshAll();
            }
        }

        private void Chrome_ReloadRequested(object sender, EventArgs e)
        {
            if (LevelWrite.ConfirmReload(Window.GetWindow(this), _mis))
            {
                _selected = _mis.UnitCount > 0 ? 0 : -1;
                RefreshAll();
            }
        }

        private void Chrome_TabRequested(object sender, TabEventArgs e)
        {
            if (!LevelWrite.ConfirmDiscard(Window.GetWindow(this), _mis, "切换页面"))
            {
                Chrome.SetSelectedTab("level-units");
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