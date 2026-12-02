using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TgsEdit.App.Controls;
using TgsEdit.App.Services;
using TgsEdit.Core;

namespace TgsEdit.App.Views
{
    /// <summary>
    /// 关卡 · 地形页（设计稿 level-terrain.html）。
    /// 职责：载入 .mis → 六角地图渲染（地形/城市/单位）→ 单格 5 字节编辑 → 脏计数 → 按约定写盘。
    /// 解析全部在 TgsEdit.Core.MisFile；本页只做展示/交互/组装写盘请求。
    /// </summary>
    public partial class LevelTerrainPage : PageBase, Infrastructure.IConfirmLeave
    {
        private enum MapTool
        {
            Brush,
            Pick,
            Select
        }

        private sealed class OptionItem
        {
            public string Title;
            public string Sub;
            public Brush Swatch;
            public Action Action;
        }

        private MisFile _mis;
        private List<MisMissionInfo> _missions = new List<MisMissionInfo>();
        private MisMissionInfo _current;
        private MapTool _tool = MapTool.Brush;
        private int _brushClass = 7;    // 森林
        private int _brushSize = 1;
        private int _selX = -1;
        private int _selY = -1;
        private double _zoom = 0.75;
        private GameMapAssets _gameAssets;
        private bool _gameView;


        public bool ConfirmLeave(string action)
        {
            return LevelWrite.ConfirmDiscard(Window.GetWindow(this), _mis, action);
        }

        public LevelTerrainPage()
        {
            InitializeComponent();
        }

        // ================= 页面生命周期 / 状态栏 =================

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
                return string.Format("{0} × {1} 格 · {2} 格", _mis.W, _mis.H, _mis.CellCount.ToString("N0", CultureInfo.CurrentCulture));
            }
        }

        public override string StatusExtra
        {
            get { return _mis == null ? string.Empty : "MIS 无损重建"; }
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
                int n = _mis.ChangedCellCount;
                return n > 0 ? n + " 处改动待写入" : "未修改";
            }
        }

        public override void OnActivated()
        {
            base.OnActivated();
            if (_mis == null) LoadMissionList();
            else RefreshAll();
        }

        private void LoadMissionList()
        {
            if (Shell == null || Shell.Game == null)
            {
                ShowEmpty("没有可编辑的任务。请先在「游戏目录」页打开游戏目录。");
                return;
            }

            string error;
            _missions = MisFile.ListMissions(Shell.Game, out error);
            if (_missions.Count == 0)
            {
                ShowEmpty(error ?? "目录里没有找到 .mis 任务文件。");
                return;
            }

            MisMissionInfo pick = null;
            if (!string.IsNullOrEmpty(Infrastructure.LevelState.LastMissionPath))
            {
                foreach (MisMissionInfo m in _missions)
                {
                    if (string.Equals(m.FilePath, Infrastructure.LevelState.LastMissionPath, StringComparison.OrdinalIgnoreCase)) { pick = m; break; }
                }
            }
            if (pick == null) pick = _missions[0];
            LoadMission(pick);
        }

        // ================= 载入任务 =================

        private bool ConfirmDiscardDirty(string action)
        {
            if (_mis == null || !_mis.IsDirty) return true;
            MessageBoxResult r = MessageBox.Show(Window.GetWindow(this),
                "当前任务有 " + _mis.ChangedCellCount + " 处未保存的改动。\n\n" + action + "会丢弃这些改动，继续吗？",
                "未保存的改动", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            return r == MessageBoxResult.Yes;
        }

        private void LoadMission(MisMissionInfo info)
        {
            if (info == null) return;

            string error;
            MisFile mis = MisFile.Load(info.FilePath, out error);
            if (mis == null)
            {
                ShowEmpty("任务解析失败：" + error);
                return;
            }

            _mis = mis;
            _current = info;
            Infrastructure.LevelState.LastMissionPath = info.FilePath;

            Map.Mis = mis;
            MiniMap.Mis = mis;
            EmptyText.Visibility = Visibility.Collapsed;

            if (mis.CityCount > 0)
            {
                _selX = (int)mis.GetCityX(0);
                _selY = (int)mis.GetCityY(0);
            }
            else
            {
                _selX = (int)(mis.W / 2);
                _selY = (int)(mis.H / 2);
            }
            SelectCell(_selX, _selY);

            // 从城市页「在地图上定位」跳过来：选中对应格
            if (Infrastructure.LevelState.HasPendingCity &&
                string.Equals(Infrastructure.LevelState.PendingCityMissionPath, mis.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                SelectCell(Infrastructure.LevelState.PendingCityX, Infrastructure.LevelState.PendingCityY);
                Infrastructure.LevelState.HasPendingCity = false;
            }

            UpdateMissionHeader();
            UpdateLegend();
            RefreshAll();
        }

        private void UpdateMissionHeader()
        {
            if (_mis == null) return;
            MissionName.Text = Path.GetFileName(_mis.FilePath);
            MissionChip.Visibility = string.IsNullOrEmpty(_mis.Title) ? Visibility.Collapsed : Visibility.Visible;
            MissionTitle.Text = _mis.Title;
            MissionSub.Text = string.Format("{0} × {1} 格 · 城市 {2} · 单位 {3} · 玩家阵营 t{4}",
                _mis.W, _mis.H, _mis.CityCount, _mis.UnitCount, _mis.PlayerTeam);
            TabTerrainCount.Text = _mis.CellCount.ToString("N0", CultureInfo.CurrentCulture);
            TabCitiesCount.Text = _mis.CityCount.ToString();
            TabUnitsCount.Text = _mis.UnitCount.ToString();
        }

        private void ShowEmpty(string message)
        {
            _mis = null;
            Map.Mis = null;
            MiniMap.Mis = null;
            EmptyText.Text = message;
            EmptyText.Visibility = Visibility.Visible;
            MissionName.Text = "未打开任务";
            MissionTitle.Text = string.Empty;
            MissionChip.Visibility = Visibility.Collapsed;
            MissionSub.Text = string.Empty;
            TabTerrainCount.Text = string.Empty;
            TabCitiesCount.Text = string.Empty;
            TabUnitsCount.Text = string.Empty;
            DirtyText.Text = string.Empty;
            WriteButton.IsEnabled = false;
            RevertButton.IsEnabled = false;
            ReloadButton.IsEnabled = false;
            CellTitle.Text = "格 — · —";
            CellOffsetText.Text = "—";
            HistPanel.Children.Clear();
            HistHint.Text = string.Empty;
            LegendPanel.Children.Clear();
            if (Shell != null) Shell.RefreshStatus();
        }

        private void RefreshAll()
        {
            UpdateDirty();
            UpdateInspector();
            UpdateHistogram();
            if (Map != null) Map.InvalidateVisual();
            if (MiniMap != null) MiniMap.InvalidateVisual();
            if (Shell != null) Shell.RefreshStatus();
        }

        private void UpdateDirty()
        {
            int n = _mis != null ? _mis.ChangedCellCount : 0;
            DirtyText.Text = n > 0 ? "未保存 " + n + " 处" : string.Empty;
            bool has = _mis != null;
            WriteButton.IsEnabled = has && _mis.IsDirty;
            RevertButton.IsEnabled = has && _mis.IsDirty;
            ReloadButton.IsEnabled = has;
        }

        // ================= 地图交互 =================

        private void Map_CellClicked(object sender, CellEventArgs e)
        {
            if (_mis == null) return;

            if (_tool == MapTool.Pick)
            {
                byte b1 = _mis.GetCellByte(e.X, e.Y, 1);
                byte b3 = _mis.GetCellByte(e.X, e.Y, 3);
                _brushClass = PickBrushClass(b1, b3);
                UpdateBrushButton();
                SelectCell(e.X, e.Y);
                return;
            }

            if (_tool == MapTool.Brush)
            {
                bool changed = false;
                for (int dx = 0; dx < _brushSize; dx++)
                {
                    for (int dy = 0; dy < _brushSize; dy++)
                    {
                        changed |= ApplyBrush(e.X + dx, e.Y + dy);
                    }
                }
                if (changed)
                {
                    UpdateDirty();
                    UpdateHistogram();
                    if (Map != null) Map.InvalidateVisual();
                }
            }

            SelectCell(e.X, e.Y);
        }

        private void Map_CellHovered(object sender, CellEventArgs e)
        {
            if (_mis == null) return;
            byte b1 = _mis.GetCellByte(e.X, e.Y, 1);
            byte b2 = _mis.GetCellByte(e.X, e.Y, 2);
            byte b3 = _mis.GetCellByte(e.X, e.Y, 3);
            CoordText.Text = string.Format("X {0} · Y {1}　{2}", e.X, e.Y, TerrainCatalog.RenderName(b1, b2, b3));
        }

        private bool ApplyBrush(int x, int y)
        {
            if (_mis == null || x < 0 || y < 0 || x >= _mis.W || y >= _mis.H) return false;

            bool changed = false;
            if (_brushClass <= 3)
            {
                changed |= _mis.SetCellByte(x, y, 1, (byte)_brushClass);
                changed |= _mis.SetCellByte(x, y, 2, 0);
                changed |= _mis.SetCellByte(x, y, 3, 0);
            }
            else if (_brushClass == 4)
            {
                changed |= _mis.SetCellByte(x, y, 1, 4);
                changed |= _mis.SetCellByte(x, y, 2, 0);
                changed |= _mis.SetCellByte(x, y, 3, 0);
            }
            else if (_brushClass == 5)
            {
                changed |= _mis.SetCellByte(x, y, 1, 4);
                changed |= _mis.SetCellByte(x, y, 2, 1);
                changed |= _mis.SetCellByte(x, y, 3, 0);
            }
            else
            {
                // 6..11 → b3 = 5..10（灌木/森林/河流/道路/铁路/桥梁）
                changed |= _mis.SetCellByte(x, y, 3, (byte)(_brushClass - 1));
            }
            return changed;
        }

        private static int PickBrushClass(byte b1, byte b3)
        {
            if (b3 >= 5 && b3 <= 10) return b3 + 1;
            if (b1 == 4) return 4;
            if (b1 <= 3) return b1;
            return 7;
        }

        private void SelectCell(int x, int y)
        {
            if (_mis == null || x < 0 || y < 0 || x >= _mis.W || y >= _mis.H) return;
            _selX = x;
            _selY = y;
            Map.SelectedX = x;
            Map.SelectedY = y;
            UpdateInspector();
            UpdateHistogram();
            CoordText.Text = string.Format("X {0} · Y {1}　{2}", x, y, TerrainCatalog.RenderName(
                _mis.GetCellByte(x, y, 1), _mis.GetCellByte(x, y, 2), _mis.GetCellByte(x, y, 3)));
        }

        // ================= 工具 / 笔刷 / 缩放 =================

        private void UpdateBrushButton()
        {
            if (_brushClass < 0 || _brushClass >= TerrainCatalog.RenderNames.Length) _brushClass = 7;
            BrushName.Text = TerrainCatalog.RenderNames[_brushClass];
            BrushSwatch.Background = TerrainBrush(_brushClass);
            ToolBrush.IsChecked = true;
            _tool = MapTool.Brush;
        }

        private void BrushButton_Click(object sender, RoutedEventArgs e)
        {
            var items = new List<OptionItem>();
            for (int i = 0; i < TerrainCatalog.RenderNames.Length; i++)
            {
                int cls = i;
                byte b1, b3;
                if (cls <= 3) { b1 = (byte)cls; b3 = 0; }
                else if (cls == 4) { b1 = 4; b3 = 0; }
                else if (cls == 5) { b1 = 4; b3 = 0; }
                else { b1 = 0; b3 = (byte)(cls - 1); }
                items.Add(new OptionItem
                {
                    Title = TerrainCatalog.RenderNames[i],
                    Sub = string.Format("+1={0} +3={1}", b1, cls >= 6 ? b3 : 0),
                    Swatch = TerrainBrush(i),
                    Action = delegate { _brushClass = cls; UpdateBrushButton(); }
                });
            }
            ShowOptions(BrushButton, items, 220);
        }

        private void BrushSize_Click(object sender, RoutedEventArgs e)
        {
            RadioButton rb = sender as RadioButton;
            if (rb != null) _brushSize = int.Parse((string)rb.Tag, CultureInfo.InvariantCulture);
        }

        private void ZoomOut_Click(object sender, RoutedEventArgs e) { SetZoom(_zoom - 0.1); }
        private void ZoomIn_Click(object sender, RoutedEventArgs e) { SetZoom(_zoom + 0.1); }

        private void GamePreview_Click(object sender, RoutedEventArgs e)
        {
            if (_mis == null || Shell == null) return;
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                if (!_gameView)
                {
                    if (_gameAssets == null)
                    {
                        string error;
                        _gameAssets = GameMapAssets.Create(Shell.Game, _mis, out error);
                        if (_gameAssets == null)
                        {
                            MessageBox.Show(Window.GetWindow(this), "加载游戏贴图失败：" + error, "游戏渲染",
                                MessageBoxButton.OK, MessageBoxImage.Warning);
                            return;
                        }
                    }
                    Map.GameAssets = _gameAssets;
                    Map.GameMode = true;
                    _gameView = true;
                    GamePreviewText.Text = "示意图";
                }
                else
                {
                    Map.GameMode = false;
                    _gameView = false;
                    GamePreviewText.Text = "游戏渲染";
                }
                Map.InvalidateMeasure();
                Map.InvalidateVisual();
                Map.UpdateLayout();
                if (_gameView) FitGameView();
                else SetZoom(0.75);
                if (Shell != null) Shell.RefreshStatus();
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
        }

        private void FitGameView()
        {
            if (_mis == null || MapHost == null) return;
            double nativeW = _mis.W * 62 + 31;
            double nativeH = (_mis.H - 1) * 53 + 70 + 12;
            double availW = Math.Max(160, MapHost.ActualWidth - 24);
            double availH = Math.Max(120, MapHost.ActualHeight - 24);
            double fit = Math.Min(availW / nativeW, availH / nativeH);
            SetZoom(Math.Max(0.10, Math.Min(1.0, fit)));
        }
        private void ZoomLabel_Click(object sender, RoutedEventArgs e) { ZoomLabel.IsChecked = true; }

        private void SetZoom(double zoom)
        {
            if (zoom < 0.35) zoom = 0.35;
            if (zoom > 1.2) zoom = 1.2;
            _zoom = zoom;
            MapScale.ScaleX = _zoom;
            MapScale.ScaleY = _zoom;
            ZoomLabel.Content = (int)Math.Round(_zoom * 100) + "%";
            ZoomLabel.IsChecked = true;
        }

        private void Overlay_Changed(object sender, RoutedEventArgs e)
        {
            if (Map == null) return;
            Map.ShowUnits = ShowUnitsCheck.IsChecked == true;
            Map.ShowCities = ShowCitiesCheck.IsChecked == true;
            Map.InvalidateVisual();
        }

        // ================= 页签 / 任务切换 =================

        private void NavigateAway(string pageKey)
        {
            if (!ConfirmDiscardDirty("切换页面"))
            {
                TabTerrain.IsChecked = true;
                return;
            }
            if (Shell != null) Shell.NavigateTo(pageKey);
        }

        private void TabCities_Click(object sender, RoutedEventArgs e) { NavigateAway("level-cities"); }
        private void TabUnits_Click(object sender, RoutedEventArgs e) { NavigateAway("level-units"); }
        private void TabBrief_Click(object sender, RoutedEventArgs e) { NavigateAway("level-brief"); }

        private void MissionButton_Click(object sender, RoutedEventArgs e)
        {
            if (_missions.Count == 0) return;
            var items = new List<OptionItem>();
            foreach (MisMissionInfo m in _missions)
            {
                MisMissionInfo info = m;
                items.Add(new OptionItem
                {
                    Title = info.DisplayName,
                    Sub = string.Format("{0}\\{1}.mis · {2}×{3} · 城市 {4} · 单位 {5}",
                        info.Group, info.Slot, info.W, info.H, info.CityCount, info.UnitCount),
                    Swatch = info.Group == "Standard" ? Ui.Brush("Brush.Trace") : Ui.Brush("Brush.Primary"),
                    Action = delegate
                    {
                        if (!ConfirmDiscardDirty("切换任务")) return;
                        LoadMission(info);
                    }
                });
            }
            ShowOptions(MissionButton, items, 420, true);
        }

        // ================= 检查器 =================

        private void UpdateInspector()
        {
            if (_mis == null || _selX < 0 || _selY < 0)
            {
                CellTitle.Text = "格 — · —";
                CellOffsetText.Text = "—";
                return;
            }

            int off = _mis.CellOffset(_selX, _selY);
            byte b0 = _mis.GetCellByte(_selX, _selY, 0);
            byte b1 = _mis.GetCellByte(_selX, _selY, 1);
            byte b2 = _mis.GetCellByte(_selX, _selY, 2);
            byte b3 = _mis.GetCellByte(_selX, _selY, 3);
            byte b4 = _mis.GetCellByte(_selX, _selY, 4);

            CellTitle.Text = string.Format("格 {0} · {1}", _selX, _selY);
            CellOffsetText.Text = "+0x" + off.ToString("X");

            PhaseText.Text = b1 == 4
                ? string.Format("水面动画 {0} / 4（{1}）", (b0 % 4) + 1, b0 % 4 == 0 ? "Sea" : "Sea_" + (b0 % 4))
                : "0x" + b0.ToString("X2") + "（不参与渲染）";

            BaseSelectText.Text = b1 <= 4
                ? b1 + "  " + TerrainCatalog.BaseNames[b1]
                : b1 + "  （未知）";
            BaseSwatch.Background = b1 <= 3 ? Ui.Brush("Brush.Terrain" + b1) : Ui.Brush("Brush.Terrain4");

            FrameBox.Text = b2.ToString(CultureInfo.InvariantCulture);

            CoverSelectText.Text = b3 + "  " + TerrainCatalog.CoverName(b3);
            CoverSwatch.Background = CoverBrush(b3);
            CoverFrameBox.Text = b4.ToString(CultureInfo.InvariantCulture);
            CoverFrameBox.IsEnabled = b3 >= 5;

            int index = TerrainCatalog.TerrainIndex(b1, b2, b3);
            TerrainIndexText.Text = index + " · " + TerrainCatalog.IndexName(index);

            BasePakText.Text = TerrainCatalog.BasePak(b1, b2, b3);
            BaseFrameText.Text = "帧 " + TerrainCatalog.BaseFrame(b0, b1, b2, b3);
            string coverPak = TerrainCatalog.CoverPak(b3);
            CoverPakText.Text = coverPak ?? "—";
            CoverFrameText.Text = coverPak == null ? "无地物层" : "帧 " + b4;
        }

        private void UpdateHistogram()
        {
            HistPanel.Children.Clear();
            HistHint.Text = string.Empty;
            if (_mis == null) return;

            var names = new List<string>();
            var colors = new List<Brush>();
            var counts = new List<int>();
            for (int i = 0; i < 12; i++)
            {
                names.Add(TerrainCatalog.RenderNames[i]);
                colors.Add(TerrainBrush(i));
                counts.Add(0);
            }
            int blocked = 0;

            int curIndex = TerrainCatalog.TerrainIndex(
                _mis.GetCellByte(_selX, _selY, 1), _mis.GetCellByte(_selX, _selY, 2), _mis.GetCellByte(_selX, _selY, 3));

            for (int y = 0; y < _mis.H; y++)
            {
                for (int x = 0; x < _mis.W; x++)
                {
                    int idx = TerrainCatalog.TerrainIndex(
                        _mis.GetCellByte(x, y, 1), _mis.GetCellByte(x, y, 2), _mis.GetCellByte(x, y, 3));
                    if (idx < 0 || idx > 11) blocked++;
                    else counts[Math.Min(11, idx)]++;
                }
            }

            var rows = new List<int>();
            for (int i = 0; i < 12; i++) if (counts[i] > 0) rows.Add(i);
            rows.Sort(delegate (int a, int b) { return counts[b].CompareTo(counts[a]); });
            while (rows.Count > 5) rows.RemoveAt(rows.Count - 1);

            HistHint.Text = _mis.CellCount.ToString("N0", CultureInfo.CurrentCulture) + " 格";
            int max = 1;
            foreach (int i in rows) max = Math.Max(max, counts[i]);
            max = Math.Max(max, blocked);

            foreach (int i in rows)
            {
                HistPanel.Children.Add(BuildHistRow(names[i], colors[i], counts[i], max, i == curIndex));
            }
            if (blocked > 0)
            {
                HistPanel.Children.Add(BuildHistRow("不可行", Ui.Brush("Brush.Blocked"), blocked, max, curIndex < 0));
            }
        }

        private FrameworkElement BuildHistRow(string name, Brush color, int count, int max, bool current)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 6), Height = 18 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });

            var nm = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            nm.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = color, VerticalAlignment = VerticalAlignment.Center });
            nm.Children.Add(new TextBlock
            {
                Text = name,
                FontSize = 11,
                Margin = new Thickness(5, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = current ? Ui.Brush("Brush.Text") : Ui.Brush("Brush.Text2"),
                FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal
            });
            Grid.SetColumn(nm, 0);
            row.Children.Add(nm);

            var track = new Grid { VerticalAlignment = VerticalAlignment.Center, Height = 8 };
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(count, 0.001), GridUnitType.Star) });
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(max - count, 0.001), GridUnitType.Star) });
            var trackBg = new Border { Background = Ui.Brush("Brush.HistTrack"), CornerRadius = new CornerRadius(2) };
            Grid.SetColumnSpan(trackBg, 2);
            track.Children.Add(trackBg);
            var fill = new Border { Background = color, CornerRadius = new CornerRadius(2) };
            Grid.SetColumn(fill, 0);
            track.Children.Add(fill);
            Grid.SetColumn(track, 1);
            row.Children.Add(track);

            var ct = new TextBlock
            {
                Text = count.ToString("N0", CultureInfo.CurrentCulture),
                FontSize = 11,
                TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = current ? Ui.Brush("Brush.Text") : Ui.Brush("Brush.Text3")
            };
            Grid.SetColumn(ct, 2);
            row.Children.Add(ct);
            return row;
        }

        private void UpdateLegend()
        {
            LegendPanel.Children.Clear();
            if (_mis == null) return;

            var teams = new SortedSet<int>();
            for (int i = 0; i < _mis.CityCount; i++) teams.Add((int)_mis.GetCityOwner(i));
            for (int i = 0; i < _mis.UnitCount; i++)
            {
                int t = _mis.GetUnitTeam(i);
                if (t >= 0 && t <= 6) teams.Add(t);
            }

            foreach (int t in teams)
            {
                var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
                item.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = TeamBrush(t), VerticalAlignment = VerticalAlignment.Center });
                item.Children.Add(new TextBlock { Text = "t" + t, Margin = new Thickness(6, 0, 0, 0), FontSize = 12, Foreground = Ui.Brush("Brush.Text2") });
                LegendPanel.Children.Add(item);
            }

            var cityItem = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            var citySample = new Grid { Width = 14, Height = 12, VerticalAlignment = VerticalAlignment.Center };
            citySample.Children.Add(new Border
            {
                Background = Ui.Brush("Brush.TeamNeutral"),
                BorderBrush = Ui.Brush("Brush.CityInk"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2)
            });
            citySample.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 4,
                Height = 4,
                Fill = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            });
            cityItem.Children.Add(citySample);
            cityItem.Children.Add(new TextBlock
            {
                Text = "城市（归属色 + 白点）",
                Margin = new Thickness(6, 0, 0, 0),
                FontSize = 12,
                Foreground = Ui.Brush("Brush.Text2")
            });
            LegendPanel.Children.Add(cityItem);

            var unitItem = new StackPanel { Orientation = Orientation.Horizontal };
            unitItem.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 10,
                Height = 10,
                Fill = Ui.Brush("Brush.TeamNeutral"),
                Stroke = Ui.Brush("Brush.CityInk"),
                StrokeThickness = 1,
                VerticalAlignment = VerticalAlignment.Center
            });
            unitItem.Children.Add(new TextBlock
            {
                Text = "单位（圆形）",
                Margin = new Thickness(6, 0, 0, 0),
                FontSize = 12,
                Foreground = Ui.Brush("Brush.Text2")
            });
            LegendPanel.Children.Add(unitItem);
        }

        // ================= 单元格编辑 =================

        private void BaseSelect_Click(object sender, RoutedEventArgs e)
        {
            if (_mis == null) return;
            var items = new List<OptionItem>();
            for (int i = 0; i <= 4; i++)
            {
                int value = i;
                items.Add(new OptionItem
                {
                    Title = value + "  " + TerrainCatalog.BaseNames[value],
                    Sub = "b1 = " + value + (value == 4 ? "（水面）" : ""),
                    Swatch = TerrainBrush(value),
                    Action = delegate { ApplyBase(value); }
                });
            }
            ShowOptions(BaseSelect, items, 240);
        }

        private void ApplyBase(int value)
        {
            if (_mis == null) return;
            bool changed = false;
            changed |= _mis.SetCellByte(_selX, _selY, 1, (byte)value);
            if (value != 4)
            {
                changed |= _mis.SetCellByte(_selX, _selY, 2, 0);
            }
            AfterCellEdit(changed);
        }

        private void CoverSelect_Click(object sender, RoutedEventArgs e)
        {
            if (_mis == null) return;
            var values = new[] { 0, 5, 6, 7, 8, 9, 10, 11 };
            var items = new List<OptionItem>();
            foreach (int v in values)
            {
                int value = v;
                items.Add(new OptionItem
                {
                    Title = value + "  " + TerrainCatalog.CoverName((byte)value),
                    Sub = value == 0 ? "b3 = 0（无地物层）" : "b3 = " + value + " → " + (TerrainCatalog.CoverPak((byte)value) ?? "—"),
                    Swatch = CoverBrush((byte)value),
                    Action = delegate { ApplyCover(value); }
                });
            }
            ShowOptions(CoverSelect, items, 260);
        }

        private void ApplyCover(int value)
        {
            if (_mis == null) return;
            bool changed = _mis.SetCellByte(_selX, _selY, 3, (byte)value);
            AfterCellEdit(changed);
        }

        private void FrameBox_LostFocus(object sender, RoutedEventArgs e) { ApplyFrame(); }
        private void CoverFrameBox_LostFocus(object sender, RoutedEventArgs e) { ApplyCoverFrame(); }

        private void FrameBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { ApplyFrame(); Keyboard.ClearFocus(); }
        }

        private void CoverFrameBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { ApplyCoverFrame(); Keyboard.ClearFocus(); }
        }

        private void ApplyFrame()
        {
            if (_mis == null) return;
            int v;
            if (!int.TryParse(FrameBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || v < 0 || v > 63)
            {
                UpdateInspector();
                return;
            }
            bool changed = _mis.SetCellByte(_selX, _selY, 2, (byte)v);
            AfterCellEdit(changed);
        }

        private void ApplyCoverFrame()
        {
            if (_mis == null) return;
            int v;
            if (!int.TryParse(CoverFrameBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || v < 0 || v > 15)
            {
                UpdateInspector();
                return;
            }
            bool changed = _mis.SetCellByte(_selX, _selY, 4, (byte)v);
            AfterCellEdit(changed);
        }

        private void AfterCellEdit(bool changed)
        {
            if (_mis == null) return;
            if (changed)
            {
                if (Map != null) Map.InvalidateVisual();
                UpdateDirty();
            }
            UpdateInspector();
            UpdateHistogram();
        }

        // ================= 恢复 / 重载 / 写盘 =================

        private void Revert_Click(object sender, RoutedEventArgs e)
        {
            if (_mis == null || !_mis.IsDirty) return;
            MessageBoxResult r = MessageBox.Show(Window.GetWindow(this),
                "放弃本会话对 " + Path.GetFileName(_mis.FilePath) + " 的 " + _mis.ChangedCellCount + " 处改动，回到上次读入的内容？",
                "恢复", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return;
            _mis.RevertAll();
            SelectCell(_selX, _selY);
            RefreshAll();
        }

        private void Reload_Click(object sender, RoutedEventArgs e)
        {
            if (_mis == null) return;
            if (_mis.IsDirty)
            {
                MessageBoxResult r = MessageBox.Show(Window.GetWindow(this),
                    "从磁盘重新读取 " + Path.GetFileName(_mis.FilePath) + "，丢弃 " + _mis.ChangedCellCount + " 处未保存的改动？",
                    "重载", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (r != MessageBoxResult.Yes) return;
            }
            string error;
            if (!_mis.Reload(out error))
            {
                MessageBox.Show(Window.GetWindow(this), "重载失败：" + error, "重载", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            SelectCell(_selX, _selY);
            RefreshAll();
        }

        private void Write_Click(object sender, RoutedEventArgs e)
        {
            if (_mis == null || !_mis.IsDirty) return;
            if (Shell == null || Shell.Game == null)
            {
                MessageBox.Show(Window.GetWindow(this), "没有打开游戏目录，无法确定备份位置。", "写入关卡",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string gameRoot = Shell.Game.RootPath;
            int changed = _mis.ChangedCellCount;
            string name = Path.GetFileName(_mis.FilePath);
            string message = string.Format(
                "即将写入 {0}\n\n" +
                "改动：{1} 处（按格计，共 {2} 格）\n" +
                "备份：{3}\\backup\\{0}.<时间戳>.bak\n" +
                "流程：干跑统计 → 备份 → 写临时文件 → 原子替换 → 重读校验；\n" +
                "任何一步失败都不会改动原文件。\n\n继续写入？",
                name, changed, _mis.CellCount, gameRoot);

            MessageBoxResult answer = MessageBox.Show(Window.GetWindow(this), message, "写入确认",
                MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes) return;

            byte[] bytes = _mis.Build();
            WriteOutcome outcome = FileIo.WriteAtomic(gameRoot, _mis.FilePath, bytes,
                delegate(string tmp) { return VerifyMisWritten(tmp, bytes); });

            if (!outcome.Ok)
            {
                MessageBox.Show(Window.GetWindow(this), "写入失败：" + outcome.Message + "\n\n原文件未被改动。",
                    "写入关卡", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            string reloadError;
            _mis.Reload(out reloadError);
            RefreshAll();
            MessageBox.Show(Window.GetWindow(this),
                "写入成功。\n\n备份：" + (outcome.BackupPath ?? "(未生成)") + "\n已重读校验并重新载入。",
                "写入关卡", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        /// <summary>重读临时文件：重新解析 + 与期望字节逐字节比较。</summary>
        private static bool VerifyMisWritten(string tmpPath, byte[] expected)
        {
            try
            {
                string error;
                MisFile check = MisFile.Load(tmpPath, out error);
                if (check == null) return false;
                byte[] built = check.Build();
                if (built.Length != expected.Length) return false;
                for (int i = 0; i < built.Length; i++)
                {
                    if (built[i] != expected[i]) return false;
                }
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        // ================= 通用下拉 =================

        private void ShowOptions(FrameworkElement target, List<OptionItem> items, double width, bool withGroupHeaders = false)
        {
            if (OptionList == null) return;
            OptionList.Children.Clear();
            OptionList.Width = width;

            string lastGroup = null;
            foreach (OptionItem item in items)
            {
                if (withGroupHeaders && item.Sub != null && item.Sub.IndexOf('\\') > 0)
                {
                    string group = item.Sub.Substring(0, item.Sub.IndexOf('\\'));
                    if (group != lastGroup)
                    {
                        lastGroup = group;
                        var header = new TextBlock
                        {
                            Text = group == "Standard" ? "战役 · Standard" : "独立任务 · Mission",
                            FontSize = 11,
                            Foreground = Ui.Brush("Brush.Text3"),
                            Margin = new Thickness(8, 8, 8, 4)
                        };
                        OptionList.Children.Add(header);
                    }
                }

                OptionItem captured = item;
                var button = new Button { Style = Ui.Style("MenuItemButton"), HorizontalContentAlignment = HorizontalAlignment.Stretch };
                var content = new Grid();
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                if (captured.Swatch != null)
                {
                    content.Children.Add(new Border
                    {
                        Width = 10,
                        Height = 10,
                        CornerRadius = new CornerRadius(2),
                        Background = captured.Swatch,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
                var texts = new StackPanel { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                texts.Children.Add(new TextBlock { Text = captured.Title, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
                if (!string.IsNullOrEmpty(captured.Sub))
                {
                    texts.Children.Add(new TextBlock { Text = captured.Sub, FontSize = 11, Foreground = Ui.Brush("Brush.Text3"), TextTrimming = TextTrimming.CharacterEllipsis });
                }
                Grid.SetColumn(texts, 1);
                content.Children.Add(texts);
                button.Content = content;
                button.Click += delegate
                {
                    OptionPopup.IsOpen = false;
                    if (captured.Action != null) captured.Action();
                };
                OptionList.Children.Add(button);
            }

            OptionPopup.PlacementTarget = target;
            OptionPopup.HorizontalOffset = 0;
            OptionPopup.VerticalOffset = 0;
            OptionPopup.IsOpen = true;
        }

        // ================= 颜色 =================

        private static Brush TerrainBrush(int cls)
        {
            if (cls == 11) return Ui.Brush("Brush.TerrainCity");
            if (cls < 0) return Ui.Brush("Brush.Blocked");
            return Ui.Brush("Brush.Terrain" + cls);
        }

        private static Brush CoverBrush(byte b3)
        {
            if (b3 == 0) return Ui.Brush("Brush.Surface4");
            if (b3 == 11) return Ui.Brush("Brush.TerrainCity");
            return TerrainBrush(PickBrushClass(0, b3));
        }

        private static Brush TeamBrush(int team)
        {
            if (team >= 0 && team <= 6) return Ui.Brush("Brush.Team" + team);
            return Ui.Brush("Brush.TeamNeutral");
        }
    }
}