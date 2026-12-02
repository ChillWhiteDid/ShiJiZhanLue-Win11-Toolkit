using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using TgsEdit.Core;

namespace TgsEdit.App.Views
{
    public sealed class SaveEventArgs : EventArgs
    {
        public TgsSaveInfo Save { get; private set; }
        public SaveEventArgs(TgsSaveInfo save) { Save = save; }
    }

    /// <summary>存档两页共用的页头 + 写盘条 + 页签（头部与资金 / 城市 / 单位·网格未设计）。</summary>
    public partial class SaveChrome : UserControl
    {
        public static readonly DependencyProperty RightContentProperty = DependencyProperty.Register(
            "RightContent", typeof(object), typeof(SaveChrome), new PropertyMetadata(null));

        private TgsFile _tgs;
        private List<TgsSaveInfo> _saves = new List<TgsSaveInfo>();
        private TgsSaveInfo _current;
        private string _pageKey = "save";

        public object RightContent
        {
            get { return GetValue(RightContentProperty); }
            set { SetValue(RightContentProperty, value); }
        }

        public TgsFile Tgs { get { return _tgs; } }
        public TgsSaveInfo Current { get { return _current; } }

        public event EventHandler<SaveEventArgs> SaveSelected;
        public event EventHandler WriteRequested;
        public event EventHandler RevertRequested;
        public event EventHandler ReloadRequested;
        public event EventHandler RestoreRequested;
        public event EventHandler<TabEventArgs> TabRequested;

        public FrameworkElement RestoreAnchor { get { return RestoreBackupButton; } }

        public SaveChrome()
        {
            InitializeComponent();
        }

        public void Bind(TgsFile tgs, TgsSaveInfo current, List<TgsSaveInfo> saves, string pageKey)
        {
            _tgs = tgs;
            _current = current;
            if (saves != null) _saves = saves;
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
            if (_tgs == null)
            {
                SaveName.Text = "未打开存档";
                SaveChip.Visibility = Visibility.Collapsed;
                SaveSub.Text = string.Empty;
                TabCitiesCount.Text = string.Empty;
                return;
            }
            SaveName.Text = Path.GetFileName(_tgs.FilePath);
            SaveChip.Visibility = string.IsNullOrEmpty(_tgs.Title) ? Visibility.Collapsed : Visibility.Visible;
            SaveTitle.Text = _tgs.Title;
            SaveSub.Text = string.Format("头部 0x1508 B · 网格 {0} × {1} × 5 B · 城市 {2} · 单位 {3} · 附加 {4} 条",
                _tgs.W, _tgs.H, _tgs.CityCount, _tgs.UnitCount, _tgs.ExtraCount);
            TabCitiesCount.Text = _tgs.CityCount.ToString();
        }

        public void UpdateDirty()
        {
            int n = _tgs != null ? _tgs.ChangeCount : 0;
            DirtyText.Text = n > 0 ? "未保存 " + n + " 处" : string.Empty;
            bool has = _tgs != null;
            WriteButton.IsEnabled = has && _tgs.IsDirty;
            RevertButton.IsEnabled = has && _tgs.IsDirty;
            ReloadButton.IsEnabled = has;
            RestoreBackupButton.IsEnabled = has;
        }

        public void SetSelectedTab(string pageKey)
        {
            _pageKey = pageKey;
            TabHeader.IsChecked = pageKey == "save";
            TabCities.IsChecked = pageKey == "save-cities";
        }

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

        private void RestoreBackup_Click(object sender, RoutedEventArgs e)
        {
            EventHandler h = RestoreRequested;
            if (h != null) h(this, EventArgs.Empty);
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (_saves.Count == 0) return;
            OptionList.Children.Clear();
            foreach (TgsSaveInfo info in _saves)
            {
                TgsSaveInfo captured = info;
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
                    Background = Ui.Brush("Brush.Ok"),
                    VerticalAlignment = VerticalAlignment.Center
                });
                var texts = new StackPanel { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                texts.Children.Add(new TextBlock
                {
                    Text = captured.FileName + "　" + captured.DisplayName,
                    FontSize = 13,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                texts.Children.Add(new TextBlock
                {
                    Text = string.Format("{0} · {1}×{2} · 城市 {3} · 单位 {4} · {5}",
                        captured.Modified.ToString("MM-dd HH:mm"), captured.W, captured.H,
                        captured.CityCount, captured.UnitCount,
                        string.IsNullOrEmpty(captured.Description) ? "无说明" : captured.Description),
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
                    EventHandler<SaveEventArgs> h = SaveSelected;
                    if (h != null) h(this, new SaveEventArgs(captured));
                };
                OptionList.Children.Add(button);
            }
            OptionPopup.PlacementTarget = SaveButton;
            OptionPopup.IsOpen = true;
        }
    }
}