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
    /// 关卡 · 城市页（设计稿 level-cities.html）：城市表 + 检查器（名称/阵营/坐标/8 建筑槽/位置小地图）。
    /// 数据来自 TgsEdit.Core.MisFile；写盘走 LevelWrite 共用流程。
    /// </summary>
    public partial class LevelCitiesPage : PageBase, Infrastructure.IConfirmLeave
    {
        private static readonly string[] BuildingNames =
        {
            "雷达站", "生活区", "军营", "机械厂", "机场", "港口", "防空设施", "地面工事"
        };

        private static readonly string[] BuildingIcons =
        {
            "radar", "home", "barracks", "factory", "plane", "anchor", "shield", "bunker"
        };

        // 表格列宽（与设计稿一致）：# / 城市名 / 归属 / X / Y / 名字偏移 / 建筑A / 建筑B / 总等级 / 记录偏移
        private static readonly double[] Columns = { 40, 96, 90, 48, 48, 80, 100, 100, 56, 84 };

        private MisFile _mis;
        private List<MisMissionInfo> _missions = new List<MisMissionInfo>();
        private MisMissionInfo _current;
        private int _selected = -1;
        private bool _loadingUi;

        private readonly List<Grid> _rowGrids = new List<Grid>();
        private uint[] _baselineBuildings;
        private string _baselineName;
        private uint _baselineOwner, _baselineX, _baselineY;

        public bool ConfirmLeave(string action)
        {
            return LevelWrite.ConfirmDiscard(Window.GetWindow(this), _mis, action);
        }

        public LevelCitiesPage()
        {
            InitializeComponent();
            Chrome.MissionSelected += Chrome_MissionSelected;
            Chrome.WriteRequested += Chrome_WriteRequested;
            Chrome.RevertRequested += Chrome_RevertRequested;
            Chrome.ReloadRequested += Chrome_ReloadRequested;
            Chrome.TabRequested += Chrome_TabRequested;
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
            get
            {
                if (_mis == null) return string.Empty;
                return string.Format("城市表 {0} 条 × 0x64 B = {1} B", _mis.CityCount, _mis.CityCount * 100);
            }
        }

        public override string StatusExtra
        {
            get
            {
                if (_mis == null) return string.Empty;
                return string.Format("单位表 {0} 条 × 0x118 B", _mis.UnitCount);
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
            if (_mis != null) BuildTable();
            UpdateInspector();
            Chrome.UpdateAll();
            if (Shell != null) Shell.RefreshStatus();
        }

        // ================= 载入 =================

        private void LoadMissionList()
        {
            if (Shell == null || Shell.Game == null)
            {
                Chrome.Bind(null, null, null, "level-cities");
                return;
            }
            string error;
            _missions = MisFile.ListMissions(Shell.Game, out error);
            if (_missions.Count == 0)
            {
                Chrome.Bind(null, null, null, "level-cities");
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
                MessageBox.Show(Window.GetWindow(this), "任务解析失败：" + error, "城市",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            _mis = mis;
            _current = info;
            LevelState.LastMissionPath = info.FilePath;
            Chrome.Bind(mis, info, _missions, "level-cities");
            _selected = mis.CityCount > 0 ? 0 : -1;
            RefreshAll();
        }

        private bool EnsureMission()
        {
            if (_mis != null) return true;
            LoadMissionList();
            if (_mis != null) return true;
            MessageBox.Show(Window.GetWindow(this), "没有可编辑的任务。请先在「游戏目录」页打开游戏目录。",
                "城市", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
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
            if (faint) tb.Foreground = Ui.Brush("Brush.Text3");
            else tb.Foreground = Ui.Brush(index ? "Brush.Text3" : "Brush.Text");
            tb.Tag = tb.Foreground;
            return tb;
        }

        private void BuildTable()
        {
            TableHeader.Children.Clear();
            RowsPanel.Children.Clear();
            _rowGrids.Clear();
            if (_mis == null) return;

            // 表头
            var head = MakeRowGrid();
            head.Height = 32;
            head.Background = Ui.Brush("Brush.Surface2");
            string[] titles = { "#", "城市名", "归属", "X", "Y", "偏移", "建筑 A", "建筑 B", "总等级", "偏移" };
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
                if (i == 3 || i == 4 || i == 8) tb.TextAlignment = TextAlignment.Right;
                Grid.SetColumn(tb, i);
                head.Children.Add(tb);
            }
            TableHeader.Children.Add(head);

            for (int i = 0; i < _mis.CityCount; i++)
            {
                int index = i;
                var row = MakeRowGrid();
                row.Height = 30;
                row.Background = Brushes.Transparent;
                row.Cursor = Cursors.Arrow;

                row.Children.Add(Place(Cell(index.ToString(), false, true, false, true), 0));

                string name = _mis.GetCityName(index);
                var nameCell = Cell(string.IsNullOrEmpty(name) ? "（空名）" : name, false, string.IsNullOrEmpty(name), false, false);
                if (string.IsNullOrEmpty(name)) nameCell.FontWeight = FontWeights.Normal;
                else nameCell.FontWeight = FontWeights.Medium;
                row.Children.Add(Place(nameCell, 1));

                row.Children.Add(Place(TeamCell((int)_mis.GetCityOwner(index)), 2));
                row.Children.Add(Place(Cell(_mis.GetCityX(index).ToString(), true, false, false, false), 3));
                row.Children.Add(Place(Cell(_mis.GetCityY(index).ToString(), true, false, false, false), 4));
                row.Children.Add(Place(Cell("+0x00", true, true, true, false), 5));
                row.Children.Add(Place(BuildingPips(index, 0), 6));
                row.Children.Add(Place(BuildingPips(index, 4), 7));
                row.Children.Add(Place(Cell(_mis.GetCityTotalLevel(index).ToString(), true, false, false, false), 8));
                row.Children.Add(Place(Cell(_mis.CityOffset(index) >= 0 ? "0x" + _mis.CityOffset(index).ToString("X") : "—", false, true, true, false), 9));

                row.MouseEnter += delegate { if (_selected != index) row.Background = Ui.Brush("Brush.RowHover"); };
                row.MouseLeave += delegate { if (_selected != index) row.Background = Brushes.Transparent; };
                row.MouseLeftButtonDown += delegate
                {
                    if (_mis == null) return;
                    SelectCity(index);
                };

                _rowGrids.Add(row);
                RowsPanel.Children.Add(row);
                RowsPanel.Children.Add(new Border { Height = 1, Background = Ui.Brush("Brush.LineSoft") });
            }

            CityTableMeta.Text = string.Format("CITY · 0x64 × {0}", _mis.CityCount);
            int built = 0;
            for (int i = 0; i < _mis.CityCount; i++)
            {
                for (int s = 0; s < 8; s++) if (_mis.GetCityBuilding(i, s) > 0) built++;
            }
            TotalsText.Text = string.Format("建筑总等级 {0}　已修建 {1}/{2} 槽",
                _mis.TotalBuildingLevel(), built, _mis.CityCount * 8);

            UpdateRowStyles();
        }

        private static UIElement Place(UIElement element, int column)
        {
            Grid.SetColumn(element, column);
            return element;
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

        private UIElement BuildingPips(int cityIndex, int startSlot)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 6, 0) };
            for (int s = 0; s < 4; s++)
            {
                bool on = _mis.GetCityBuilding(cityIndex, startSlot + s) > 0;
                sp.Children.Add(new Border
                {
                    Width = 7,
                    Height = 12,
                    CornerRadius = new CornerRadius(1),
                    Margin = new Thickness(0, 0, 2, 0),
                    Background = Ui.Brush(on ? "Brush.LvPipOn" : "Brush.PipOff")
                });
            }
            return sp;
        }

        private void UpdateRowStyles()
        {
            for (int i = 0; i < _rowGrids.Count; i++)
            {
                Grid row = _rowGrids[i];
                bool sel = i == _selected;
                row.Background = sel ? Ui.Brush("Brush.RowSelected") : Brushes.Transparent;
                foreach (TextBlock tb in FindTextBlocks(row))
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

        private void SelectCity(int index)
        {
            if (_mis == null || index < 0 || index >= _mis.CityCount) return;
            _selected = index;
            UpdateRowStyles();
            UpdateInspector();
        }

        private bool ConfirmDiscard()
        {
            return LevelWrite.ConfirmDiscard(Window.GetWindow(this), _mis, "切换城市");
        }

        // ================= 检查器 =================

        // ================= 检查器 =================

        private void UpdateInspector()
        {
            if (_mis == null || _selected < 0 || _selected >= _mis.CityCount)
            {
                CityTitle.Text = "城市";
                CitySubIndex.Text = "城市 — / —";
                CityOffsetText.Text = "—";
                BuildGrid.Children.Clear();
                return;
            }

            _loadingUi = true;
            try
            {
                int off = _mis.CityOffset(_selected);
                string name = _mis.GetCityName(_selected);
                uint owner = _mis.GetCityOwner(_selected);
                uint x = _mis.GetCityX(_selected);
                uint y = _mis.GetCityY(_selected);

                _baselineName = name;
                _baselineOwner = owner;
                _baselineX = x;
                _baselineY = y;
                _baselineBuildings = new uint[8];
                for (int i = 0; i < 8; i++) _baselineBuildings[i] = _mis.GetCityBuilding(_selected, i);

                CityTitle.Text = string.IsNullOrEmpty(name) ? "（空名城市）" : name;
                CitySubIndex.Text = string.Format("城市 {0} / {1}", _selected, _mis.CityCount);
                CityOffsetText.Text = "0x" + off.ToString("X");

                CityNameBox.Text = name;
                CityNameBytes.Text = TextCodec.ByteCount(name) + "/16 B";
                OwnerSwatch.Background = TeamBrush((int)owner);
                OwnerText.Text = owner <= 6 ? "t" + owner + "  " + TeamName((int)owner) : "—（" + owner + "）";
                CityXBox.Text = x.ToString(CultureInfo.InvariantCulture);
                CityYBox.Text = y.ToString(CultureInfo.InvariantCulture);
                LocationHint.Text = string.Format("X {0} · Y {1}", x, y);

                MiniMap.Mis = _mis;
                MiniMap.ShowUnits = false;
                MiniMap.ShowCities = true;
                MiniMap.SelectedX = (int)x;
                MiniMap.SelectedY = (int)y;
                MiniMap.InvalidateVisual();

                BuildBuildingCells();
                Chrome.UpdateDirty();
            }
            finally
            {
                _loadingUi = false;
            }
            if (Shell != null) Shell.RefreshStatus();
        }

        private static readonly string[] TeamNames = { "红", "蓝", "绿", "黄", "紫", "青", "棕" };

        private static string TeamName(int team)
        {
            return team >= 0 && team < TeamNames.Length ? TeamNames[team] : "";
        }

        private void BuildBuildingCells()
        {
            BuildGrid.Children.Clear();
            for (int slot = 0; slot < 8; slot++)
            {
                int s = slot;
                uint level = _mis.GetCityBuilding(_selected, slot);
                bool changed = _baselineBuildings != null && level != _baselineBuildings[slot];

                var cell = new Border
                {
                    Style = Ui.Style("BuildCell"),
                    Margin = new Thickness(0, 0, 8, 8),
                    Cursor = Cursors.Hand,
                    ToolTip = Infrastructure.CityBuildingInfo.Tooltip(slot, level)
                };
                if (changed)
                {
                    cell.BorderBrush = Ui.Brush("Brush.ChangedBorder");
                    cell.Background = Ui.Brush("Brush.ChangedBg");
                }

                var stack = new StackPanel();
                var top = new Grid();
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var nm = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var icon = new IconPresenter
                {
                    Data = Ui.Res<Geometry>("Icon.i-" + BuildingIcons[slot]),
                    Stroke = Ui.Brush("Brush.Text2"),
                    Width = 13,
                    Height = 13,
                    VerticalAlignment = VerticalAlignment.Center
                };
                nm.Children.Add(icon);
                nm.Children.Add(new TextBlock
                {
                    Text = BuildingNames[slot],
                    FontSize = 13,
                    Margin = new Thickness(6, 0, 0, 0),
                    Foreground = Ui.Brush("Brush.Text"),
                    VerticalAlignment = VerticalAlignment.Center
                });
                top.Children.Add(nm);

                var lv = new TextBlock
                {
                    Text = level + "/10",
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Ui.Brush(changed ? "Brush.ChangedInk" : (level == 0 ? "Brush.Text3" : "Brush.Text2")),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(lv, 1);
                top.Children.Add(lv);
                stack.Children.Add(top);

                var pips = new UniformGrid { Rows = 1, Columns = 8, Margin = new Thickness(0, 7, 0, 0) };
                for (int p = 0; p < 8; p++)
                {
                    pips.Children.Add(new Border
                    {
                        Height = 5,
                        Margin = new Thickness(0, 0, 2, 0),
                        CornerRadius = new CornerRadius(1),
                        Background = Ui.Brush(p < level ? "Brush.LvPipOn" : "Brush.PipOff")
                    });
                }
                stack.Children.Add(pips);
                cell.Child = stack;

                cell.MouseLeftButtonUp += delegate { ChangeBuilding(s, 1); };
                cell.MouseRightButtonUp += delegate { ChangeBuilding(s, -1); };
                BuildGrid.Children.Add(cell);
            }
        }

        private void ChangeBuilding(int slot, int delta)
        {
            if (_mis == null || _selected < 0) return;
            int level = (int)_mis.GetCityBuilding(_selected, slot);
            level += delta;
            if (level < 0) level = 10;
            if (level > 10) level = 0;
            _mis.SetCityBuilding(_selected, slot, (uint)level);
            BuildBuildingCells();
            BuildTable();
            Chrome.UpdateDirty();
            if (Shell != null) Shell.RefreshStatus();
        }

        // ================= 编辑 =================

        private void CityNameBox_LostFocus(object sender, RoutedEventArgs e) { ApplyCityName(); }

        private void CityNameBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { ApplyCityName(); Keyboard.ClearFocus(); }
        }

        private void ApplyCityName()
        {
            if (_loadingUi || _mis == null || _selected < 0) return;
            string value = CityNameBox.Text ?? string.Empty;
            if (TextCodec.ByteCount(value) > 16)
            {
                MessageBox.Show(Window.GetWindow(this), "城市名最多 16 字节（GBK，一个汉字 2 字节）。",
                    "城市名", MessageBoxButton.OK, MessageBoxImage.Warning);
                CityNameBox.Text = _mis.GetCityName(_selected);
                return;
            }
            if (value == _mis.GetCityName(_selected)) { CityNameBytes.Text = TextCodec.ByteCount(value) + "/16 B"; return; }
            _mis.SetCityName(_selected, value);
            CityNameBytes.Text = TextCodec.ByteCount(value) + "/16 B";
            BuildTable();
            Chrome.UpdateDirty();
            if (Shell != null) Shell.RefreshStatus();
        }

        private void CityCoord_LostFocus(object sender, RoutedEventArgs e) { ApplyCoords(); }

        private void CityCoord_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { ApplyCoords(); Keyboard.ClearFocus(); }
        }

        private void ApplyCoords()
        {
            if (_loadingUi || _mis == null || _selected < 0) return;
            uint x, y;
            if (!uint.TryParse(CityXBox.Text.Trim(), out x) || !uint.TryParse(CityYBox.Text.Trim(), out y) ||
                x >= _mis.W || y >= _mis.H)
            {
                CityXBox.Text = _mis.GetCityX(_selected).ToString();
                CityYBox.Text = _mis.GetCityY(_selected).ToString();
                return;
            }
            if (x == _mis.GetCityX(_selected) && y == _mis.GetCityY(_selected)) return;
            _mis.SetCityX(_selected, x);
            _mis.SetCityY(_selected, y);
            BuildTable();
            MiniMap.SelectedX = (int)x;
            MiniMap.SelectedY = (int)y;
            MiniMap.InvalidateVisual();
            LocationHint.Text = string.Format("X {0} · Y {1}", x, y);
            Chrome.UpdateDirty();
            if (Shell != null) Shell.RefreshStatus();
        }

        private void OwnerButton_Click(object sender, RoutedEventArgs e)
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
                    _mis.SetCityOwner(_selected, (uint)team);
                    BuildTable();
                    UpdateInspector();
                    Chrome.UpdateDirty();
                    if (Shell != null) Shell.RefreshStatus();
                };
                OptionList.Children.Add(button);
            }
            OptionPopup.PlacementTarget = OwnerButton;
            OptionPopup.IsOpen = true;
        }

        private void Locate_Click(object sender, RoutedEventArgs e)
        {
            if (_mis == null || _selected < 0) return;
            if (!LevelWrite.ConfirmDiscard(Window.GetWindow(this), _mis, "跳到地形图"))
            {
                return;
            }
            LevelState.HasPendingCity = true;
            LevelState.PendingCityMissionPath = _mis.FilePath;
            LevelState.PendingCityX = (int)_mis.GetCityX(_selected);
            LevelState.PendingCityY = (int)_mis.GetCityY(_selected);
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
                _selected = _mis.CityCount > 0 ? 0 : -1;
                RefreshAll();
            }
        }

        private void Chrome_ReloadRequested(object sender, EventArgs e)
        {
            if (LevelWrite.ConfirmReload(Window.GetWindow(this), _mis))
            {
                _selected = _mis.CityCount > 0 ? 0 : -1;
                RefreshAll();
            }
        }

        private void Chrome_TabRequested(object sender, TabEventArgs e)
        {
            if (!LevelWrite.ConfirmDiscard(Window.GetWindow(this), _mis, "切换页面"))
            {
                Chrome.SetSelectedTab("level-cities");
                return;
            }
            if (Shell != null) Shell.NavigateTo(e.PageKey);
        }

        // ================= 颜色 =================

        private static Brush TeamBrush(int team)
        {
            if (team >= 0 && team <= 6) return Ui.Brush("Brush.Team" + team);
            return Ui.Brush("Brush.TeamNeutral");
        }
    }
}