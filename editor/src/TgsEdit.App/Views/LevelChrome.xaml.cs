using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using TgsEdit.Core;

namespace TgsEdit.App.Views
{
    public sealed class MissionEventArgs : EventArgs
    {
        public MisMissionInfo Mission { get; private set; }
        public MissionEventArgs(MisMissionInfo mission) { Mission = mission; }
    }

    public sealed class TabEventArgs : EventArgs
    {
        public string PageKey { get; private set; }
        public TabEventArgs(string pageKey) { PageKey = pageKey; }
    }

    /// <summary>
    /// 关卡类页面（地形 / 城市 / 单位 / 摘要）共用的页头 + 写盘条 + 分段页签。
    /// 只负责显示与转发事件；脏确认、载入、写盘由各页面处理。
    /// </summary>
    public partial class LevelChrome : UserControl
    {
        public static readonly DependencyProperty RightContentProperty = DependencyProperty.Register(
            "RightContent", typeof(object), typeof(LevelChrome), new PropertyMetadata(null));

        private MisFile _mis;
        private List<MisMissionInfo> _missions = new List<MisMissionInfo>();
        private MisMissionInfo _current;
        private string _pageKey = "level-terrain";

        public object RightContent
        {
            get { return GetValue(RightContentProperty); }
            set { SetValue(RightContentProperty, value); }
        }

        public MisFile Mis { get { return _mis; } }
        public MisMissionInfo Current { get { return _current; } }

        public event EventHandler<MissionEventArgs> MissionSelected;
        public event EventHandler WriteRequested;
        public event EventHandler RevertRequested;
        public event EventHandler ReloadRequested;
        public event EventHandler<TabEventArgs> TabRequested;

        public LevelChrome()
        {
            InitializeComponent();
        }

        /// <summary>绑定当前任务与任务列表，并刷新全部显示。</summary>
        public void Bind(MisFile mis, MisMissionInfo current, List<MisMissionInfo> missions, string pageKey)
        {
            _mis = mis;
            _current = current;
            if (missions != null) _missions = missions;
            _pageKey = pageKey;
            SetSelectedTab(pageKey);
            UpdateAll();
        }

        public void UpdateAll()
        {
            UpdateHeader();
            UpdateDirty();
        }

        public void UpdateHeader()
        {
            if (_mis == null)
            {
                MissionName.Text = "未打开任务";
                MissionTitle.Text = string.Empty;
                MissionChip.Visibility = Visibility.Collapsed;
                MissionSub.Text = string.Empty;
                TabTerrainCount.Text = string.Empty;
                TabCitiesCount.Text = string.Empty;
                TabUnitsCount.Text = string.Empty;
                return;
            }

            MissionName.Text = Path.GetFileName(_mis.FilePath);
            MissionChip.Visibility = string.IsNullOrEmpty(_mis.Title) ? Visibility.Collapsed : Visibility.Visible;
            MissionTitle.Text = _mis.Title;
            MissionSub.Text = string.Format("{0} × {1} 格 · 城市 {2} · 单位 {3} · 玩家阵营 t{4}",
                _mis.W, _mis.H, _mis.CityCount, _mis.UnitCount, _mis.PlayerTeam);
            TabTerrainCount.Text = _mis.CellCount.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
            TabCitiesCount.Text = _mis.CityCount.ToString();
            TabUnitsCount.Text = _mis.UnitCount.ToString();
        }

        public void UpdateDirty()
        {
            int n = _mis != null ? _mis.ChangeCount : 0;
            DirtyText.Text = n > 0 ? "未保存 " + n + " 处" : string.Empty;
            bool has = _mis != null;
            WriteButton.IsEnabled = has && _mis.IsDirty;
            RevertButton.IsEnabled = has && _mis.IsDirty;
            ReloadButton.IsEnabled = has;
        }

        public void SetSelectedTab(string pageKey)
        {
            _pageKey = pageKey;
            TabTerrain.IsChecked = pageKey == "level-terrain";
            TabCities.IsChecked = pageKey == "level-cities";
            TabUnits.IsChecked = pageKey == "level-units";
            TabBrief.IsChecked = pageKey == "level-brief";
        }

        // ================= 事件 =================

        private void Tab_Click(object sender, RoutedEventArgs e)
        {
            RadioButton rb = sender as RadioButton;
            if (rb == null) return;
            string key = rb.Tag as string;
            if (string.IsNullOrEmpty(key) || key == _pageKey) return;
            EventHandler<TabEventArgs> h = TabRequested;
            if (h != null) h(this, new TabEventArgs(key));
        }

        private void Write_Click(object sender, RoutedEventArgs e)
        {
            EventHandler h = WriteRequested;
            if (h != null) h(this, EventArgs.Empty);
        }

        private void Revert_Click(object sender, RoutedEventArgs e)
        {
            EventHandler h = RevertRequested;
            if (h != null) h(this, EventArgs.Empty);
        }

        private void Reload_Click(object sender, RoutedEventArgs e)
        {
            EventHandler h = ReloadRequested;
            if (h != null) h(this, EventArgs.Empty);
        }

        private void MissionButton_Click(object sender, RoutedEventArgs e)
        {
            if (_missions.Count == 0) return;
            OptionList.Children.Clear();
            OptionList.Width = 420;

            string lastGroup = null;
            foreach (MisMissionInfo m in _missions)
            {
                MisMissionInfo captured = m;
                if (captured.Group != lastGroup)
                {
                    lastGroup = captured.Group;
                    OptionList.Children.Add(new TextBlock
                    {
                        Text = lastGroup == "Standard" ? "战役 · Standard" : "独立任务 · Mission",
                        FontSize = 11,
                        Foreground = Ui.Brush("Brush.Text3"),
                        Margin = new Thickness(8, 8, 8, 4)
                    });
                }

                var button = new Button
                {
                    Style = Ui.Style("MenuItemButton"),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                var content = new Grid();
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                content.Children.Add(new Border
                {
                    Width = 10,
                    Height = 10,
                    CornerRadius = new CornerRadius(2),
                    Background = captured.Group == "Standard" ? Ui.Brush("Brush.Trace") : Ui.Brush("Brush.Primary"),
                    VerticalAlignment = VerticalAlignment.Center
                });
                var texts = new StackPanel { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                texts.Children.Add(new TextBlock
                {
                    Text = captured.DisplayName,
                    FontSize = 13,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                texts.Children.Add(new TextBlock
                {
                    Text = string.Format("{0}\\{1}.mis · {2}×{3} · 城市 {4} · 单位 {5}",
                        captured.Group, captured.Slot, captured.W, captured.H, captured.CityCount, captured.UnitCount),
                    FontSize = 11,
                    Foreground = Ui.Brush("Brush.Text3"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                Grid.SetColumn(texts, 1);
                content.Children.Add(texts);
                button.Content = content;
                button.Click += delegate
                {
                    OptionPopup.IsOpen = false;
                    EventHandler<MissionEventArgs> h = MissionSelected;
                    if (h != null) h(this, new MissionEventArgs(captured));
                };
                OptionList.Children.Add(button);
            }

            OptionPopup.PlacementTarget = MissionButton;
            OptionPopup.HorizontalOffset = 0;
            OptionPopup.VerticalOffset = 0;
            OptionPopup.IsOpen = true;
        }
    }
}