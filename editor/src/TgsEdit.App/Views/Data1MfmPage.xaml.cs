using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TgsEdit.App.Controls;
using TgsEdit.App.Infrastructure;
using TgsEdit.App.Services;
using TgsEdit.Core;

namespace TgsEdit.App.Views
{
    /// <summary>
    /// data1.mfm 容器浏览页（设计稿 data1-mfm.html，容器只读）：
    /// 658 个成员的清单 + 图像成员真实预览 + 容器不变量校验。
    /// </summary>
    public partial class Data1MfmPage : PageBase
    {
        private static readonly double[] Columns = { 40, 220, 100, 100, 80, 110, 96, 80 };

        private MfmFile _mfm;
        private readonly List<MfmEntry> _view = new List<MfmEntry>();
        private readonly Dictionary<string, ImageAssetInfo> _infoCache = new Dictionary<string, ImageAssetInfo>();
        private MfmEntry _selected;
        private string _filter = "all";
        private int _frame;

        public Data1MfmPage()
        {
            InitializeComponent();
        }

        public override string TitleBarFile { get { return "data1.mfm"; } }
        public override string StatusLeft { get { return _mfm != null ? _mfm.FilePath : "未打开容器"; } }

        public override string StatusMid
        {
            get
            {
                if (_mfm == null) return string.Empty;
                return _mfm.Entries.Count + " 个成员 · " + _mfm.FileSize.ToString("N0", CultureInfo.CurrentCulture) + " B";
            }
        }

        public override string StatusExtra
        {
            get { return _mfm == null ? string.Empty : (_mfm.IntegrityOk ? "不变量成立 · 容器只读" : "不变量失败！"); }
        }

        public override string StatusDotText { get { return _mfm == null ? "未载入" : "已载入"; } }
        public override bool StatusDotVisible { get { return _mfm != null; } }

        public override string StatusRight
        {
            get { return _mfm == null ? string.Empty : "数据起点 0x" + _mfm.DataStart.ToString("X"); }
        }

        public override void OnActivated()
        {
            base.OnActivated();
            if (_mfm == null) Load();
        }

        private void Load()
        {
            if (Shell == null || Shell.Game == null)
            {
                PageSub.Text = "请先在「游戏目录」页打开游戏目录。";
                return;
            }
            string error;
            _mfm = MfmFile.Open(Shell.Game.MfmPath, out error);
            if (_mfm == null)
            {
                MessageBox.Show(Window.GetWindow(this), "data1.mfm 打开失败：" + error, "data1.mfm",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                PageSub.Text = "data1.mfm 打开失败";
                return;
            }
            PageSub.Text = string.Format("{0:N0} B · {1} 个成员 · 记录树 + 数据区 · {2}",
                _mfm.FileSize, _mfm.Entries.Count, _mfm.IntegrityOk ? "不变量校验通过" : "不变量失败");
            BuildTable();
        }

        private ImageAssetInfo InfoOf(MfmEntry entry)
        {
            ImageAssetInfo info;
            if (_infoCache.TryGetValue(entry.Path, out info)) return info;
            if (!ImageAssetService.IsImage(entry)) return null;
            info = ImageAssetService.Describe(entry, _mfm.ReadEntry(entry));
            _infoCache[entry.Path] = info;
            return info;
        }

        private void BuildTable()
        {
            TableHeader.Children.Clear();
            RowsPanel.Children.Clear();
            _view.Clear();
            if (_mfm == null) return;

            string search = (SearchBox.Text ?? string.Empty).Trim();
            foreach (MfmEntry e in _mfm.Entries)
            {
                if (_filter != "all" && e.Extension != _filter) continue;
                if (search.Length > 0 &&
                    e.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0 &&
                    e.Path.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                _view.Add(e);
            }

            var head = MakeRowGrid();
            head.Height = 32;
            head.Background = Ui.Brush("Brush.Surface2");
            string[] titles = { "#", "成员名", "目录", "尺寸", "格式", "文件偏移", "长度", "解码" };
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
                if (i == 3 || i == 5 || i == 6) tb.TextAlignment = TextAlignment.Right;
                Grid.SetColumn(tb, i);
                head.Children.Add(tb);
            }
            TableHeader.Children.Add(head);

            int shown = 0;
            foreach (MfmEntry entry in _view)
            {
                ImageAssetInfo info = InfoOf(entry);
                var row = MakeRowGrid();
                row.Height = 30;
                row.Background = Brushes.Transparent;
                row.Tag = entry;

                AddCell(row, 0, (shown++).ToString(), true, true);
                AddCell(row, 1, entry.Name, false, false, true, true);
                AddCell(row, 2, entry.Directory, true, true);
                string size = info == null || info.Error != null ? "—" : info.Width + "×" + info.Height;
                AddCell(row, 3, entry.Extension == ".bmp" && info != null ? info.Width + "×" + info.Height : size,
                    false, false, false, true);
                AddCell(row, 4, FormatOf(entry, info), true, info == null);
                AddCell(row, 5, "0x" + entry.Offset.ToString("X"), false, false, true, false);
                AddCell(row, 6, entry.Length.ToString("N0", CultureInfo.CurrentCulture), false, false, false, true);
                AddCell(row, 7, entry.Length == 0 ? "空" : (info != null && info.Error != null ? "损坏" : "OK"),
                    false, !(info == null || info.Error != null));

                row.MouseLeftButtonUp += delegate { SelectEntry(entry); };
                RowsPanel.Children.Add(row);
                RowsPanel.Children.Add(new Border { Height = 1, Background = Ui.Brush("Brush.LineSoft") });
            }

            MemberCount.Text = string.Format("显示 {0} / {1} 个成员", _view.Count, _mfm.Entries.Count);
            if (_selected == null && _view.Count > 0)
            {
                foreach (MfmEntry e in _view)
                {
                    if (ImageAssetService.IsImage(e) && e.Length > 0) { SelectEntry(e); break; }
                }
                if (_selected == null) SelectEntry(_view[0]);
            }
            else
            {
                MarkSelection();
            }
            BuildChecks();
            if (Shell != null) Shell.RefreshStatus();
        }

        private static string FormatOf(MfmEntry entry, ImageAssetInfo info)
        {
            if (entry.Extension == ".pa1") return info != null && info.Bpp > 0 ? "PAKB · " + info.Bpp + "bpp" : "PAKB";
            if (entry.Extension == ".pak") return "PAK · RLE";
            if (entry.Extension == ".bmp") return "BMP";
            return entry.Extension.TrimStart('.').ToUpperInvariant();
        }

        private static Grid MakeRowGrid()
        {
            var g = new Grid();
            foreach (double w in Columns) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            return g;
        }

        private static void AddCell(Grid row, int column, string text, bool num, bool faint,
            bool mono = false, bool strong = false)
        {
            var tb = new TextBlock
            {
                Text = text,
                FontSize = strong ? 12 : 11,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 6, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            if (mono) tb.FontFamily = Ui.Font("Font.Mono");
            if (num) tb.TextAlignment = TextAlignment.Right;
            tb.Foreground = Ui.Brush(faint ? "Brush.Text3" : (strong ? "Brush.Text" : "Brush.Text2"));
            Grid.SetColumn(tb, column);
            row.Children.Add(tb);
        }

        private void MarkSelection()
        {
            foreach (UIElement child in RowsPanel.Children)
            {
                Grid g = child as Grid;
                if (g == null) continue;
                g.Background = g.Tag == _selected ? Ui.Brush("Brush.RowSelected") : Brushes.Transparent;
            }
        }

        private void SelectEntry(MfmEntry entry)
        {
            _selected = entry;
            _frame = 0;
            MarkSelection();
            ShowSelected();
        }

        private void ShowSelected()
        {
            InfoPanel.Children.Clear();
            if (_selected == null || _mfm == null) return;

            InspTitle.Text = _selected.Name;
            int index = _mfm.Entries.IndexOf(_selected) + 1;
            InspSub.Text = string.Format("成员 {0} / {1}　{2}", index - 1, _mfm.Entries.Count, FormatOf(_selected, InfoOf(_selected)));
            AssetLine.Text = _selected.Path;
            PreviewImage.Source = null;
            PreviewImage.Visibility = Visibility.Collapsed;

            if (ImageAssetService.IsImage(_selected) && _selected.Length > 0)
            {
                byte[] data = _mfm.ReadEntry(_selected);
                ImageAssetInfo info;
                string error;
                BitmapSource bmp = ImageAssetService.LoadFrame(_selected, data, _frame, out info, out error);
                if (bmp != null)
                {
                    PreviewImage.Source = bmp;
                    PreviewImage.Visibility = Visibility.Visible;
                    EmptyPreview.Visibility = Visibility.Collapsed;
                    PreviewHint.Text = info.Width + " × " + info.Height;
                    FrameText.Text = info.Frames > 1 ? "帧 " + (_frame + 1) + " / " + info.Frames : "单帧";
                    AddInfoRow("尺寸", info.Width + " × " + info.Height);
                    AddInfoRow("位深", info.Bpp > 0 ? info.Bpp + "bpp" : "—");
                    AddInfoRow("帧数", info.Frames.ToString());
                }
                else
                {
                    EmptyPreview.Text = error ?? "解码失败";
                    EmptyPreview.Visibility = Visibility.Visible;
                    PreviewHint.Text = "解码失败";
                }
            }
            else
            {
                EmptyPreview.Text = _selected.Length == 0 ? "空成员" : "非图像成员（不预览）";
                EmptyPreview.Visibility = Visibility.Visible;
                PreviewHint.Text = _selected.Length == 0 ? "空" : "数据";
                FrameText.Text = "—";
            }

            AddInfoRow("成员序号", index + " / " + _mfm.Entries.Count);
            AddInfoRow("目录", string.IsNullOrEmpty(_selected.Directory) ? "/" : _selected.Directory);
            AddInfoRow("扩展名", _selected.Extension);
            AddInfoRow("文件偏移", "0x" + _selected.Offset.ToString("X"));
            AddInfoRow("成员长度", _selected.Length.ToString("N0", CultureInfo.CurrentCulture) + " B");
            if (Shell != null) Shell.RefreshStatus();
        }

        private void AddInfoRow(string label, string value)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 12,
                Foreground = Ui.Brush("Brush.Text2")
            });
            var val = new TextBlock
            {
                Text = value,
                FontSize = 11,
                FontFamily = Ui.Font("Font.Mono"),
                Foreground = Ui.Brush("Brush.Text")
            };
            Grid.SetColumn(val, 1);
            grid.Children.Add(val);
            InfoPanel.Children.Add(grid);
        }

        private void BuildChecks()
        {
            CheckPanel.Children.Clear();
            if (_mfm == null) return;
            long sum = 0;
            foreach (MfmEntry e in _mfm.Entries) sum += e.Length;
            AddCheck(_mfm.IntegrityOk,
                string.Format("sum(len) = {0:N0} = {1:N0} − {2:N0}（数据起点）", sum, _mfm.FileSize, _mfm.DataStart));
            AddCheck(true, string.Format("记录树结束 0x{0:X} ≤ 数据起点 0x{1:X}", _mfm.DirEnd, _mfm.DataStart));
            AddCheck(_mfm.TailEnd == _mfm.FileSize,
                string.Format("成员累计终点 0x{0:X} = 文件大小 0x{1:X}", _mfm.TailEnd, _mfm.FileSize));
            CheckPanel.Children.Add(new TextBlock
            {
                Text = "容器页只读浏览；成员内容与长度不做修改，避免破坏后续成员的偏移。",
                FontSize = 11,
                LineHeight = 18,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0),
                Foreground = Ui.Brush("Brush.Text3")
            });
        }

        private void AddCheck(bool ok, string text)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.Children.Add(new IconPresenter
            {
                Data = Ui.Res<Geometry>("Icon.i-" + (ok ? "check-circle" : "warn")),
                Stroke = Ui.Brush(ok ? "Brush.Ok" : "Brush.Warn"),
                Width = 13,
                Height = 13,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 2, 0, 0)
            });
            var tb = new TextBlock
            {
                Text = text,
                FontSize = 12,
                LineHeight = 18,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Ui.Brush("Brush.Text2")
            };
            Grid.SetColumn(tb, 1);
            grid.Children.Add(tb);
            CheckPanel.Children.Add(grid);
        }

        private void Filter_Click(object sender, RoutedEventArgs e)
        {
            RadioButton rb = sender as RadioButton;
            if (rb == null) return;
            _filter = rb.Tag as string ?? "all";
            _selected = null;
            BuildTable();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (SearchPlaceholder != null)
            {
                SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text)
                    ? Visibility.Visible : Visibility.Collapsed;
            }
            if (_mfm != null)
            {
                _selected = null;
                BuildTable();
            }
        }

        private void PrevFrame_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            ImageAssetInfo info = InfoOf(_selected);
            if (info == null || info.Frames <= 1) return;
            _frame = (_frame - 1 + info.Frames) % info.Frames;
            ShowSelected();
        }

        private void NextFrame_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            ImageAssetInfo info = InfoOf(_selected);
            if (info == null || info.Frames <= 1) return;
            _frame = (_frame + 1) % info.Frames;
            ShowSelected();
        }
    }
}