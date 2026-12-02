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
    /// 存档 · 城市（设计稿 save-cities.html）：
    /// 城市记录表（名称/归属/坐标/+2C/8 建筑槽/子记录/附加标记/偏移）+ 检查器（归属、建筑等级、游戏内预览）。
    /// </summary>
    public partial class SaveCitiesPage : PageBase, Infrastructure.IConfirmLeave
    {
        private static readonly string[] BuildingNames =
        {
            "雷达站", "生活区", "军营", "机械厂", "机场", "港口", "防空设施", "地面工事"
        };

        private static readonly string[] BuildingIcons =
        {
            "radar", "home", "barracks", "factory", "plane", "anchor", "shield", "bunker"
        };

        private static readonly string[] ChineseLevels =
        {
            "一", "二", "三", "四", "五", "六", "七", "八", "九", "十"
        };

        private static readonly double[] Columns = { 40, 92, 64, 48, 48, 52, 138, 72, 56, 84 };

        private TgsFile _tgs;
        private List<TgsSaveInfo> _saves = new List<TgsSaveInfo>();
        private TgsSaveInfo _current;
        private MisFile _refMis;
        private int _selected = -1;

        private readonly List<Grid> _rowGrids = new List<Grid>();
        private readonly List<int> _rowCities = new List<int>();
        private uint[] _baselineBuildings;
        private uint _baselineOwner;

        public bool ConfirmLeave(string action)
        {
            return SaveWrite.ConfirmDiscard(Window.GetWindow(this), _tgs, action);
        }

        public SaveCitiesPage()
        {
            InitializeComponent();
            Chrome.SaveSelected += Chrome_SaveSelected;
            Chrome.WriteRequested += Chrome_WriteRequested;
            Chrome.RevertRequested += Chrome_RevertRequested;
            Chrome.ReloadRequested += Chrome_ReloadRequested;
            Chrome.RestoreRequested += Chrome_RestoreRequested;
            Chrome.TabRequested += Chrome_TabRequested;
        }

        // ================= 状态栏 =================

        public override string TitleBarFile
        {
            get { return _tgs != null ? "Save\\" + Path.GetFileName(_tgs.FilePath) : base.TitleBarFile; }
        }

        public override bool TitleFileEdited
        {
            get { return _tgs != null && _tgs.IsDirty; }
        }

        public override string StatusLeft
        {
            get { return _tgs != null ? _tgs.FilePath : "未打开文件"; }
        }

        public override string StatusMid
        {
            get
            {
                if (_tgs == null) return string.Empty;
                return string.Format("城市表 {0} 条 × 0x168 B = {1} B", _tgs.CityCount, _tgs.CityCount * 0x168);
            }
        }

        public override string StatusExtra
        {
            get
            {
                if (_tgs == null) return string.Empty;
                int extras = 0;
                for (int i = 0; i < _tgs.CityCount; i++) if (_tgs.HasCityExtra(i)) extras++;
                return "每条后带 0x34C 扩展 " + extras + " 条";
            }
        }

        public override string StatusDotText
        {
            get { return _tgs == null ? "未载入" : "已载入"; }
        }

        public override bool StatusDotVisible
        {
            get { return _tgs != null; }
        }

        public override string StatusRight
        {
            get
            {
                if (_tgs == null) return string.Empty;
                int n = _tgs.ChangeCount;
                return n > 0 ? n + " 处改动待写入" : "未修改";
            }
        }

        public override void OnActivated()
        {
            base.OnActivated();
            if (_tgs == null) LoadSaveList();
            else RefreshAll();
        }

        private void RefreshAll()
        {
            if (_tgs != null) BuildTable();
            UpdateInspector();
            Chrome.UpdateAll();
            if (Shell != null) Shell.RefreshStatus();
        }

        // ================= 载入 =================

        private void LoadSaveList()
        {
            if (Shell == null || Shell.Game == null)
            {
                Chrome.Bind(null, null, null, "save-cities");
                return;
            }
            string error;
            _saves = TgsFile.ListSaves(Shell.Game.SaveDir, out error);
            if (_saves.Count == 0)
            {
                Chrome.Bind(null, null, null, "save-cities");
                return;
            }
            TgsSaveInfo pick = null;
            if (!string.IsNullOrEmpty(LevelState.LastSavePath))
            {
                foreach (TgsSaveInfo s in _saves)
                {
                    if (string.Equals(s.FilePath, LevelState.LastSavePath, StringComparison.OrdinalIgnoreCase)) { pick = s; break; }
                }
            }
            if (pick == null) pick = _saves[0];
            LoadSave(pick);
        }

        private void LoadSave(TgsSaveInfo info)
        {
            if (info == null) return;
            string error;
            TgsFile t = TgsFile.Load(info.FilePath, out error);
            if (t == null)
            {
                MessageBox.Show(Window.GetWindow(this), "存档解析失败：" + error, "存档城市",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            _tgs = t;
            _current = info;
            LevelState.LastSavePath = info.FilePath;

            _refMis = null;
            if (Shell != null && Shell.Game != null)
            {
                string misPath = TgsFile.MatchMission(Shell.Game, t.Title);
                if (misPath != null)
                {
                    string e;
                    _refMis = MisFile.Load(misPath, out e);
                }
            }

            Chrome.Bind(t, info, _saves, "save-cities");
            _selected = t.CityCount > 0 ? 0 : -1;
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

        private void BuildTable()
        {
            TableHeader.Children.Clear();
            RowsPanel.Children.Clear();
            _rowGrids.Clear();
            _rowCities.Clear();
            if (_tgs == null) return;

            var head = MakeRowGrid();
            head.Height = 32;
            head.Background = Ui.Brush("Brush.Surface2");
            string[] titles = { "#", "名称", "归属", "X", "Y", "+2C", "建筑 8 槽", "子记录", "附加", "偏移" };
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
                if (i == 3 || i == 4 || i == 5 || i == 6) tb.TextAlignment = TextAlignment.Right;
                Grid.SetColumn(tb, i);
                head.Children.Add(tb);
            }
            TableHeader.Children.Add(head);

            for (int i = 0; i < _tgs.CityCount; i++)
            {
                int index = i;
                var row = MakeRowGrid();
                row.Height = 30;
                row.Background = Brushes.Transparent;

                string name = _tgs.GetCityName(index);
                row.Children.Add(Place(Cell(index.ToString(), false, true, false, true), 0));
                row.Children.Add(Place(Cell(string.IsNullOrEmpty(name) ? "（空名）" : name, false,
                    string.IsNullOrEmpty(name), false, false), 1));
                row.Children.Add(Place(TeamCell((int)_tgs.GetCityOwner(index)), 2));
                row.Children.Add(Place(Cell(_tgs.GetCityX(index).ToString(), true, false, false, false), 3));
                row.Children.Add(Place(Cell(_tgs.GetCityY(index).ToString(), true, false, false, false), 4));
                row.Children.Add(Place(Cell(_tgs.GetCityField2C(index).ToString(), true, false, false, false), 5));
                row.Children.Add(Place(Cell(BuildingText(index), true, true, true, false), 6));
                row.Children.Add(Place(Cell("4 × 0x44", false, true, true, false), 7));
                row.Children.Add(Place(ExtraCell(index), 8));
                row.Children.Add(Place(Cell("0x" + _tgs.CityOffset(index).ToString("X"), false, true, true, false), 9));

                row.MouseEnter += delegate { if (_selected != index) row.Background = Ui.Brush("Brush.RowHover"); };
                row.MouseLeave += delegate { if (_selected != index) row.Background = Brushes.Transparent; };
                row.MouseLeftButtonDown += delegate
                {
                    if (_tgs == null) return;
                    SelectCity(index);
                };

                _rowGrids.Add(row);
                _rowCities.Add(index);
                RowsPanel.Children.Add(row);
                RowsPanel.Children.Add(new Border { Height = 1, Background = Ui.Brush("Brush.LineSoft") });
            }

            CityMeta.Text = string.Format("CITY · 0x168 × {0}", _tgs.CityCount);
            UpdateRowStyles();
        }

        private string BuildingText(int index)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < 8; i++)
            {
                if (i == 4) sb.Append(" · ");
                else if (i > 0) sb.Append(' ');
                sb.Append(_tgs.GetCityBuilding(index, i));
            }
            return sb.ToString();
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

        private UIElement ExtraCell(int index)
        {
            bool has = _tgs.HasCityExtra(index);
            var border = new Border
            {
                Style = Ui.Style(has ? "Chip" : "Chip.Plain"),
                Height = 17,
                Padding = new Thickness(6, 0, 6, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
                Child = new TextBlock
                {
                    Text = has ? "有" : "无",
                    FontSize = 11,
                    Foreground = Ui.Brush(has ? "Brush.Text2" : "Brush.Text3"),
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            return border;
        }

        private void UpdateRowStyles()
        {
            for (int i = 0; i < _rowGrids.Count; i++)
            {
                bool sel = _rowCities[i] == _selected;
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

        private void SelectCity(int index)
        {
            if (_tgs == null || index < 0 || index >= _tgs.CityCount) return;
            _selected = index;
            UpdateRowStyles();
            UpdateInspector();
        }

        // ================= 检查器 =================

        private void UpdateInspector()
        {
            if (_tgs == null || _selected < 0 || _selected >= _tgs.CityCount)
            {
                CityTitle.Text = "城市";
                CitySub.Text = "记录 —";
                BuildGrid.Children.Clear();
                PreviewGrid.Children.Clear();
                return;
            }

            int index = _selected;
            string name = _tgs.GetCityName(index);
            uint owner = _tgs.GetCityOwner(index);
            CityTitle.Text = string.IsNullOrEmpty(name) ? "（空名城市）" : name;
            CitySub.Text = string.Format("记录 {0} / {1}　0x{2:X}", index, _tgs.CityCount, _tgs.CityOffset(index));

            _baselineOwner = owner;
            _baselineBuildings = new uint[8];
            for (int i = 0; i < 8; i++) _baselineBuildings[i] = _tgs.GetCityBuilding(index, i);

            OwnerSwatch.Background = TeamBrush((int)owner);
            OwnerText.Text = owner <= 6 ? "t" + owner + "  " + TeamName((int)owner) : "—（" + owner + "）";

            if (_refMis != null && index < _refMis.CityCount)
            {
                int refOwner = (int)_refMis.GetCityOwner(index);
                RefOwnerSwatch.Background = TeamBrush(refOwner);
                RefOwnerText.Text = refOwner >= 0 && refOwner <= 6 ? "t" + refOwner + "  " + TeamName(refOwner) : "—";
            }
            else
            {
                RefOwnerSwatch.Background = Ui.Brush("Brush.TeamNeutral");
                RefOwnerText.Text = "—（未匹配同名 .mis）";
            }

            BuildBuildingCells();
            BuildPreview();
            Chrome.UpdateDirty();
            if (Shell != null) Shell.RefreshStatus();
        }

        private void BuildBuildingCells()
        {
            BuildGrid.Children.Clear();
            // 存档城市记录的建筑数组按对象顺序存放：槽 i = 建筑类型 (i+2)%8（已用 6 个样本逐城验证）。
            // 这里按「类型顺序」展示（雷达站…地面工事），读写时映射回槽位。
            for (int type = 0; type < 8; type++)
            {
                int slot = (type + 6) % 8;
                int s = slot;
                uint level = _tgs.GetCityBuilding(_selected, slot);
                bool changed = _baselineBuildings != null && level != _baselineBuildings[slot];

                var cell = new Border
                {
                    Style = Ui.Style("BuildCell"),
                    Margin = new Thickness(0, 0, 8, 8),
                    Cursor = Cursors.Hand,
                    ToolTip = Infrastructure.CityBuildingInfo.Tooltip(type, level, "存档槽 " + slot)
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
                nm.Children.Add(new IconPresenter
                {
                    Data = Ui.Res<Geometry>("Icon.i-" + BuildingIcons[type]),
                    Stroke = Ui.Brush("Brush.Text2"),
                    Width = 13,
                    Height = 13,
                    VerticalAlignment = VerticalAlignment.Center
                });
                nm.Children.Add(new TextBlock
                {
                    Text = BuildingNames[type],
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
            if (_tgs == null || _selected < 0) return;
            int level = (int)_tgs.GetCityBuilding(_selected, slot);
            level += delta;
            if (level < 0) level = 10;
            if (level > 10) level = 0;
            _tgs.SetCityBuilding(_selected, slot, (uint)level);
            BuildTable();
            UpdateInspector();
        }

        private void BuildPreview()
        {
            PreviewGrid.Children.Clear();
            if (_tgs == null || _selected < 0) return;
            string name = _tgs.GetCityName(_selected);
            PreviewTitle.Text = (string.IsNullOrEmpty(name) ? "（空名城市）" : name) + " · 城市面板";
            PreviewFund.Text = "$ " + _tgs.GetFund((int)_tgs.PlayerTeam).ToString("N0", CultureInfo.CurrentCulture);

            for (int type = 0; type < 8; type++)
            {
                int slot = (type + 6) % 8;
                uint level = _tgs.GetCityBuilding(_selected, slot);
                bool changed = _baselineBuildings != null && level != _baselineBuildings[slot];
                bool on = level > 0;
                var slotBorder = new Border
                {
                    Background = Ui.Brush(on ? "Brush.GpSlotOn" : "Brush.GpSlot"),
                    BorderBrush = Ui.Brush(changed ? "Brush.GpSlotOnBorder" : "Brush.GpSlotBorder"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(7, 5, 7, 5),
                    Margin = new Thickness(0, 0, 6, 6)
                };
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.Children.Add(new TextBlock
                {
                    Text = BuildingNames[type],
                    FontSize = 11,
                    Foreground = Ui.Brush(on ? "Brush.GpSlotOnInk" : "Brush.Text3"),
                    VerticalAlignment = VerticalAlignment.Center
                });
                var lv = new TextBlock
                {
                    Text = level > 0 ? ChineseLevels[Math.Min(ChineseLevels.Length - 1, (int)level - 1)] : "—",
                    FontSize = 11,
                    FontFamily = Ui.Font("Font.Mono"),
                    Foreground = Ui.Brush(on ? "Brush.GpSlotOnInk" : "Brush.Text3"),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(lv, 1);
                grid.Children.Add(lv);
                slotBorder.Child = grid;
                PreviewGrid.Children.Add(slotBorder);
            }
        }

        // ================= 编辑 =================

        private void OwnerButton_Click(object sender, RoutedEventArgs e)
        {
            if (_tgs == null || _selected < 0) return;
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
                    if (_tgs == null || _selected < 0) return;
                    _tgs.SetCityOwner(_selected, (uint)team);
                    BuildTable();
                    UpdateInspector();
                };
                OptionList.Children.Add(button);
            }
            OptionPopup.PlacementTarget = OwnerButton;
            OptionPopup.IsOpen = true;
        }

        // ================= Chrome 事件 =================

        private void Chrome_SaveSelected(object sender, SaveEventArgs e)
        {
            if (!SaveWrite.ConfirmDiscard(Window.GetWindow(this), _tgs, "切换存档")) return;
            LoadSave(e.Save);
        }

        private void Chrome_WriteRequested(object sender, EventArgs e)
        {
            if (_tgs == null) return;
            if (SaveWrite.ConfirmAndWrite(Window.GetWindow(this), _tgs, Shell != null ? Shell.Game : null))
            {
                RefreshAll();
            }
        }

        private void Chrome_RevertRequested(object sender, EventArgs e)
        {
            if (SaveWrite.ConfirmRevert(Window.GetWindow(this), _tgs))
            {
                _selected = _tgs.CityCount > 0 ? 0 : -1;
                RefreshAll();
            }
        }

        private void Chrome_ReloadRequested(object sender, EventArgs e)
        {
            if (SaveWrite.ConfirmReload(Window.GetWindow(this), _tgs))
            {
                _selected = _tgs.CityCount > 0 ? 0 : -1;
                RefreshAll();
            }
        }

        private void Chrome_RestoreRequested(object sender, EventArgs e)
        {
            if (_tgs == null || Shell == null || Shell.Game == null) return;
            BackupRestore.ShowPicker(Chrome.RestoreAnchor, Shell.Game.RootPath, _tgs.FilePath,
                delegate(string path)
                {
                    if (SaveWrite.ConfirmRestoreBackup(Window.GetWindow(this), _tgs, Shell.Game, path))
                    {
                        _selected = _tgs.CityCount > 0 ? 0 : -1;
                        RefreshAll();
                    }
                });
        }

        private void Chrome_TabRequested(object sender, TabEventArgs e)
        {
            if (!SaveWrite.ConfirmDiscard(Window.GetWindow(this), _tgs, "切换页面"))
            {
                Chrome.SetSelectedTab("save-cities");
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