using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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
    /// 图像资源页（设计稿 image-assets.html，只读）：
    /// data1.mfm 的 76 个 .pak（RLE→BMP）与 580 个 .pa1（PAKB）列表 + 真实帧预览 + .ren 引用检测。
    /// 导出/替换未开放（只读边界）。
    /// </summary>
    public partial class ImageAssetsPage : PageBase
    {
        private static readonly double[] Columns = { 40, 210, 120, 80, 70, 92, 72, 100, 60 };

        private GameDirectoryInfo _game;
        private MfmFile _mfm;
        private readonly List<MfmEntry> _all = new List<MfmEntry>();
        private readonly List<MfmEntry> _view = new List<MfmEntry>();
        private readonly Dictionary<string, ImageAssetInfo> _infoCache = new Dictionary<string, ImageAssetInfo>();
        private readonly Dictionary<string, List<string>> _refMap = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        private MfmEntry _selected;
        private string _tab = "pak";
        private string _bpp = "all";
        private bool _sortBySize;
        private int _frame;

        public ImageAssetsPage()
        {
            InitializeComponent();
        }

        // ================= 状态栏 =================

        public override string TitleBarFile { get { return "data1.mfm"; } }

        public override string StatusLeft
        {
            get { return _mfm != null ? _mfm.FilePath : "未打开容器"; }
        }

        public override string StatusMid
        {
            get
            {
                if (_mfm == null) return string.Empty;
                return _all.Count + " 张 · " + DecodeSummary();
            }
        }

        public override string StatusExtra
        {
            get { return "只读 · 不写 data1.mfm"; }
        }

        public override string StatusDotText { get { return _mfm == null ? "未载入" : "已载入"; } }
        public override bool StatusDotVisible { get { return _mfm != null; } }

        public override string StatusRight
        {
            get
            {
                int unused = 0;
                foreach (MfmEntry e in _all)
                {
                    if (e.Extension == ".pa1" && !_refMap.ContainsKey(e.Name)) unused++;
                }
                return unused + " 个未检出引用";
            }
        }

        // ================= 载入 =================

        public override void OnActivated()
        {
            base.OnActivated();
            if (_mfm == null) LoadAssets();
        }

        private void LoadAssets()
        {
            if (Shell == null || Shell.Game == null)
            {
                PageSub.Text = "请先在「游戏目录」页打开游戏目录。";
                return;
            }
            _game = Shell.Game;
            string error;
            _mfm = MfmFile.Open(_game.MfmPath, out error);
            if (_mfm == null)
            {
                PageSub.Text = "data1.mfm 打开失败：" + error;
                MessageBox.Show(Window.GetWindow(this), "data1.mfm 打开失败：" + error, "图像资源",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            _all.Clear();
            foreach (MfmEntry e in _mfm.Entries)
            {
                if (ImageAssetService.IsImage(e)) _all.Add(e);
            }
            BuildReferenceMap();
            PageSub.Text = string.Format("data1.mfm · {0} 个成员 · 76 个 .pak / 580 个 .pa1 / 2 个 .bmp · RLE + PAKB",
                _mfm.Entries.Count);
            BuildTable();
        }

        private void BuildReferenceMap()
        {
            _refMap.Clear();
            if (_game == null) return;
            string error;
            RenFile ren = RenFile.Load(_game.UnitRenPath, out error);
            if (ren == null) return;
            foreach (RenUnitInfo unit in ren.Units)
            {
                for (int lv = 1; lv <= RenFile.LevelCount; lv++)
                {
                    for (int v = 0; v < RenFile.VariantCount; v++)
                    {
                        if (!ren.IsSlotFilled(unit.Index, lv, v)) continue;
                        AddRef(ren.GetSlotPicPath(unit.Index, lv, v), unit.Name);
                        AddRef(ren.GetSlotAnimPath(unit.Index, lv, v), unit.Name);
                    }
                }
            }
        }

        private void AddRef(string pakPath, string unitName)
        {
            if (string.IsNullOrEmpty(pakPath)) return;
            string name = pakPath.Replace('\\', '/');
            int slash = name.LastIndexOf('/');
            if (slash >= 0) name = name.Substring(slash + 1);
            int dot = name.LastIndexOf('.');
            if (dot > 0) name = name.Substring(0, dot);
            name += ".pa1";
            List<string> list;
            if (!_refMap.TryGetValue(name, out list))
            {
                list = new List<string>();
                _refMap[name] = list;
            }
            if (!list.Contains(unitName) && list.Count < 3) list.Add(unitName);
        }

        private ImageAssetInfo InfoOf(MfmEntry entry)
        {
            ImageAssetInfo info;
            if (_infoCache.TryGetValue(entry.Path, out info)) return info;
            info = ImageAssetService.Describe(entry, _mfm.ReadEntry(entry));
            _infoCache[entry.Path] = info;
            return info;
        }

        private string DecodeSummary()
        {
            int ok = 0, bad = 0;
            foreach (MfmEntry e in _all)
            {
                if (e.Extension == ".bmp") continue;
                ImageAssetInfo info = InfoOf(e);
                if (string.IsNullOrEmpty(info.Error)) ok++; else bad++;
            }
            return "解码 " + ok + " / " + (ok + bad) + (bad > 0 ? "（" + bad + " 个损坏）" : " · 0 个损坏");
        }

        // ================= 表格 =================

        private void BuildTable()
        {
            TableHeader.Children.Clear();
            RowsPanel.Children.Clear();
            _view.Clear();
            if (_mfm == null) return;

            string search = (SearchBox.Text ?? string.Empty).Trim();
            foreach (MfmEntry e in _all)
            {
                if (_tab == "pa1" && e.Extension != ".pa1") continue;
                if (_tab == "pak" && e.Extension != ".pak") continue;
                if (search.Length > 0 &&
                    e.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0 &&
                    e.Path.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (_bpp != "all" && e.Extension == ".pa1")
                {
                    ImageAssetInfo info = InfoOf(e);
                    if (info.Bpp.ToString() != _bpp) continue;
                }
                _view.Add(e);
            }
            if (_sortBySize)
            {
                _view.Sort(delegate(MfmEntry a, MfmEntry b) { return b.Length.CompareTo(a.Length); });
            }

            var head = MakeRowGrid();
            head.Height = 32;
            head.Background = Ui.Brush("Brush.Surface2");
            string[] titles = { "#", "文件 / 成员", "位置", "尺寸", "位深", "压缩后", "帧数", "引用", "操作" };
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

            for (int i = 0; i < _view.Count; i++)
            {
                MfmEntry entry = _view[i];
                int index = i;
                ImageAssetInfo info = InfoOf(entry);
                bool isPa1 = entry.Extension == ".pa1";
                var row = MakeRowGrid();
                row.Height = 30;
                row.Background = Brushes.Transparent;

                AddCell(row, 0, index.ToString(), true, false);
                AddCell(row, 1, entry.Name, false, false, true);
                AddCell(row, 2, entry.Directory, true, true);
                AddCell(row, 3, info.Error != null ? "—" : (info.Width + "×" + info.Height), false, false, false, true);
                AddCell(row, 4, info.Error != null ? "损坏" : info.FormatText, true, info.Error == null);
                AddCell(row, 5, entry.Length.ToString("N0", CultureInfo.CurrentCulture), false, false, false, true);
                AddCell(row, 6, isPa1 ? info.Frames.ToString() : "1", false, false, false, true);

                bool referenced = isPa1 && _refMap.ContainsKey(entry.Name);
                var chip = new Border
                {
                    Style = Ui.Style(referenced ? "Chip.Blue" : "Chip.Plain"),
                    Height = 17,
                    Padding = new Thickness(6, 0, 6, 0),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(10, 0, 0, 0),
                    Child = new TextBlock
                    {
                        Text = referenced ? "单位槽引用" : "未检出",
                        FontSize = 11,
                        Foreground = Ui.Brush(referenced ? "Brush.InspBlueInk" : "Brush.Text3"),
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                Grid.SetColumn(chip, 7);
                row.Children.Add(chip);

                var act = new TextBlock
                {
                    Text = "预览",
                    FontSize = 12,
                    Foreground = Ui.Brush("Brush.PrimarySoftInk"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(10, 0, 0, 0),
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                act.MouseLeftButtonUp += delegate { SelectEntry(entry); };
                Grid.SetColumn(act, 8);
                row.Children.Add(act);

                row.MouseLeftButtonUp += delegate { SelectEntry(entry); };
                row.Tag = entry;
                RowsPanel.Children.Add(row);
                RowsPanel.Children.Add(new Border { Height = 1, Background = Ui.Brush("Brush.LineSoft") });
                if (_selected == null && index == 0) SelectEntry(entry);
            }

            // 选中标记
            foreach (UIElement child in RowsPanel.Children)
            {
                Grid g = child as Grid;
                if (g == null) continue;
                g.Background = g.Tag == _selected ? Ui.Brush("Brush.RowSelected") : Brushes.Transparent;
            }

            DecodeLabel.Text = DecodeSummary();
            if (Shell != null) Shell.RefreshStatus();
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

        // ================= 选择 / 预览 =================

        private void SelectEntry(MfmEntry entry)
        {
            _selected = entry;
            _frame = 0;
            foreach (UIElement child in RowsPanel.Children)
            {
                Grid g = child as Grid;
                if (g == null) continue;
                g.Background = g.Tag == entry ? Ui.Brush("Brush.RowSelected") : Brushes.Transparent;
            }
            ShowSelected();
        }

        private void ShowSelected()
        {
            InfoPanel.Children.Clear();
            RefPanel.Children.Clear();
            if (_selected == null || _mfm == null) return;

            byte[] data = _mfm.ReadEntry(_selected);
            ImageAssetInfo info;
            string error;
            BitmapSource bmp = ImageAssetService.LoadFrame(_selected, data, _frame, out info, out error);

            InspTitle.Text = _selected.Name;
            InspSub.Text = string.Format("{0} · {1} · 成员 {2} / {3}",
                info.Kind, info.FormatText, _mfm.Entries.IndexOf(_selected), _mfm.Entries.Count);
            AssetLine.Text = _selected.Path;
            PreviewHint.Text = info.Width + " × " + info.Height;

            if (bmp != null)
            {
                PreviewImage.Source = bmp;
                PreviewImage.Visibility = Visibility.Visible;
                EmptyPreview.Visibility = Visibility.Collapsed;
            }
            else
            {
                PreviewImage.Source = null;
                PreviewImage.Visibility = Visibility.Collapsed;
                EmptyPreview.Text = error ?? "无预览";
                EmptyPreview.Visibility = Visibility.Visible;
            }

            FrameText.Text = info.Frames > 1 ? "帧 " + (_frame + 1) + " / " + info.Frames : "单帧";
            AddInfoRow("类型", info.Kind);
            AddInfoRow("尺寸", info.Width > 0 ? info.Width + " × " + info.Height : "—");
            AddInfoRow("位深", info.Bpp > 0 ? info.Bpp + "bpp" : "—");
            AddInfoRow("帧数", info.Frames.ToString());
            AddInfoRow("成员长度", _selected.Length.ToString("N0", CultureInfo.CurrentCulture) + " B");
            AddInfoRow("文件偏移", "0x" + _selected.Offset.ToString("X"));
            if (info.PackedSize > 0)
            {
                AddInfoRow("压缩后", info.PackedSize.ToString("N0", CultureInfo.CurrentCulture) + " B");
                AddInfoRow("原始 BMP", info.RawSize.ToString("N0", CultureInfo.CurrentCulture) + " B");
            }

            List<string> refs;
            if (_refMap.TryGetValue(_selected.Name, out refs) && refs.Count > 0)
            {
                var wrap = new WrapPanel();
                foreach (string unit in refs)
                {
                    wrap.Children.Add(new Border
                    {
                        Style = Ui.Style("Chip.Blue"),
                        Height = 20,
                        Padding = new Thickness(7, 0, 7, 0),
                        Margin = new Thickness(0, 0, 6, 6),
                        Child = new TextBlock
                        {
                            Text = unit,
                            FontSize = 11,
                            Foreground = Ui.Brush("Brush.InspBlueInk"),
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    });
                }
                RefPanel.Children.Add(wrap);
                RefPanel.Children.Add(Hint("由 TgsUnit.ren 槽的 _PIC / 动画路径引用（同名 .pa1）。"));
            }
            else
            {
                RefPanel.Children.Add(Hint(_selected.Extension == ".pa1"
                    ? "未在 TgsUnit.ren 的槽路径中找到同名引用（可能由代码/界面直接引用）。"
                    : "界面图集由代码加载，文件内没有静态路径表可核对。"));
            }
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

        private static TextBlock Hint(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 11,
                LineHeight = 18,
                Foreground = Ui.Brush("Brush.Text3"),
                TextWrapping = TextWrapping.Wrap
            };
        }

        // ================= 交互 =================

        private void Tab_Click(object sender, RoutedEventArgs e)
        {
            RadioButton rb = sender as RadioButton;
            if (rb == null) return;
            _tab = rb.Tag as string == "pa1" ? "pa1" : "pak";
            _selected = null;
            BuildTable();
            if (_view.Count > 0) SelectEntry(_view[0]);
        }

        private void Bpp_Click(object sender, RoutedEventArgs e)
        {
            RadioButton rb = sender as RadioButton;
            if (rb == null) return;
            _bpp = rb.Tag as string ?? "all";
            _selected = null;
            BuildTable();
            if (_view.Count > 0) SelectEntry(_view[0]);
        }

        private void Sort_Click(object sender, RoutedEventArgs e)
        {
            _sortBySize = !_sortBySize;
            SortText.Text = _sortBySize ? "按大小排序 ↓" : "按路径排序";
            BuildTable();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (SearchPlaceholder != null)
            {
                SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text)
                    ? Visibility.Visible : Visibility.Collapsed;
            }
            if (_mfm != null) BuildTable();
        }

        private void PrevFrame_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            ImageAssetInfo info = InfoOf(_selected);
            if (info.Frames <= 1) return;
            _frame = (_frame - 1 + info.Frames) % info.Frames;
            ShowSelected();
        }

        private void NextFrame_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null) return;
            ImageAssetInfo info = InfoOf(_selected);
            if (info.Frames <= 1) return;
            _frame = (_frame + 1) % info.Frames;
            ShowSelected();
        }

        private void FindUnreferenced_Click(object sender, RoutedEventArgs e)
        {
            if (_mfm == null) return;
            var unused = new List<MfmEntry>();
            foreach (MfmEntry entry in _all)
            {
                if (entry.Extension == ".pa1" && !_refMap.ContainsKey(entry.Name)) unused.Add(entry);
            }
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("TgsUnit.ren 槽路径未引用的 .pa1：" + unused.Count + " 个");
            sb.AppendLine();
            for (int i = 0; i < unused.Count && i < 10; i++) sb.AppendLine("· " + unused[i].Name);
            if (unused.Count > 10) sb.AppendLine("…");
            sb.AppendLine();
            sb.Append("说明：没有静态引用不等于废弃——界面/代码也可能直接按名字加载。");
            MessageBox.Show(Window.GetWindow(this), sb.ToString(), "查找未检出引用",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}