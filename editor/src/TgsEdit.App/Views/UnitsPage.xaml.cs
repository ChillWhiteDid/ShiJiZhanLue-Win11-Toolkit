using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TgsEdit.App.Controls;
using TgsEdit.App.Infrastructure;
using TgsEdit.App.Services;
using TgsEdit.Core;

namespace TgsEdit.App.Views
{
    /// <summary>
    /// 单位数值页（设计稿 units.html）：单位目录 + 等级/变体槽选择 + 基础属性/攻防/地形移动消耗 + 外观预览。
    /// 数据全部来自 TgsEdit.Core.RenFile；预览从 data1.mfm 读 PAKB(.pa1) 解码，不伪造示意图。
    /// </summary>
    public partial class UnitsPage : PageBase, Infrastructure.IConfirmLeave
    {
        private static readonly string[] ChineseLevelNumerals =
        {
            "一", "二", "三", "四", "五", "六", "七", "八", "九", "十"
        };

        private static readonly string[] DomainNames = { "步兵", "车辆", "飞机", "舰船", "潜艇" };
        private static readonly string[] DomainIcons = { "units", "grid", "plane", "anchor", "units" };
        private static readonly string[] TerrainNames =
        {
            "农田", "旱地", "沙地", "雪地", "水面", "海岸",
            "灌木", "森林", "河流", "道路", "铁路", "桥梁"
        };
        private static readonly string[] SubtypeNames = { "常规", "", "后勤/补给" };

        private sealed class FieldSpec
        {
            public string Label;
            public int Offset;
            public string BrushKey;
            public double BarMax;
        }

        private static readonly FieldSpec[] StatFields =
        {
            new FieldSpec { Label = "兵力上限", Offset = 0x20, BrushKey = "Brush.Primary", BarMax = 300 },
            new FieldSpec { Label = "机动力", Offset = 0x58, BrushKey = "Brush.StatBar", BarMax = 30 },
            new FieldSpec { Label = "载油量", Offset = 0x5C, BrushKey = "Brush.StatBarWarn", BarMax = 30 },
            new FieldSpec { Label = "载弹量", Offset = 0x60, BrushKey = "Brush.StatBarOk", BarMax = 30 },
            new FieldSpec { Label = "总射程", Offset = 0x64, BrushKey = "Brush.StatBar", BarMax = 20 }
        };

        private RenFile _ren;
        private GameDirectoryInfo _game;
        private RenUnitInfo _unit;
        private int _level = 1;
        private int _variant;

        private MfmFile _mfm;
        private bool _mfmTried;
        private readonly Dictionary<string, Pa1File> _pa1Cache = new Dictionary<string, Pa1File>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, BitmapSource> _variantThumbs = new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);
        private Pa1File _currentPa1;
        private string _currentPa1Path = string.Empty;
        private int _frame;

        public bool ConfirmLeave(string action)
        {
            return RenWrite.ConfirmDiscard(Window.GetWindow(this), _ren, action);
        }

        public UnitsPage()
        {
            InitializeComponent();
        }

        // ================= 状态栏 =================

        public override string TitleBarFile
        {
            get { return _ren != null ? "TgsUnit.ren" : base.TitleBarFile; }
        }

        public override bool TitleFileEdited
        {
            get { return _ren != null && _ren.IsDirty; }
        }

        public override string StatusLeft
        {
            get { return TitleBarFile ?? "未打开文件"; }
        }

        public override string StatusMid
        {
            get
            {
                if (_ren == null) return string.Empty;
                int filled = 0;
                foreach (RenUnitInfo u in _ren.Units) filled += u.FilledSlots;
                return string.Format("{0} 单位 · {1} 槽 · {2:N0} B", _ren.Units.Count, filled, _ren.Bytes.Length);
            }
        }

        public override string StatusExtra
        {
            get
            {
                if (_ren == null) return string.Empty;
                return string.Format("槽 +0x{0:X} · 当前 {1} 级 · 变体 {2}",
                    _ren.SlotOffset(_unit != null ? _unit.Index : 0, _level, _variant), _level, _variant);
            }
        }

        public override string StatusDotText
        {
            get { return _ren == null ? "未载入" : "已载入"; }
        }

        public override bool StatusDotVisible
        {
            get { return _ren != null; }
        }

        public override string StatusRight
        {
            get
            {
                if (_ren == null) return string.Empty;
                int n = _ren.ChangeCount;
                return n > 0 ? n + " 处改动待写入" : "未修改";
            }
        }

        public override void OnActivated()
        {
            base.OnActivated();
            if (_ren == null) LoadRen();
            else RefreshUnitList();
        }

        // ================= 载入 =================

        private void LoadRen()
        {
            if (Shell == null || Shell.Game == null)
            {
                PickSub.Text = "未打开游戏目录";
                UnitSub.Text = "请先在「游戏目录」页打开游戏目录。";
                return;
            }
            _game = Shell.Game;
            string error;
            RenFile ren = RenFile.Load(_game.UnitRenPath, out error);
            if (ren == null)
            {
                MessageBox.Show(Window.GetWindow(this), "TgsUnit.ren 解析失败：" + error, "单位数值",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                PickSub.Text = "TgsUnit.ren 解析失败";
                return;
            }
            _ren = ren;
            RefreshUnitList();

            RenUnitInfo pick = null;
            if (!string.IsNullOrEmpty(LevelState.LastRenUnitKey))
            {
                foreach (RenUnitInfo u in _ren.Units)
                {
                    if (string.Equals(u.Key, LevelState.LastRenUnitKey, StringComparison.Ordinal)) { pick = u; break; }
                }
            }
            if (pick == null) pick = _ren.Units.Count > 0 ? _ren.Units[0] : null;
            if (pick != null)
            {
                _level = Math.Min(10, Math.Max(1, LevelState.LastRenLevel));
                _variant = Math.Min(7, Math.Max(0, LevelState.LastRenVariant));
                SelectUnit(pick, true);
            }
        }

        private int DomainOf(RenUnitInfo unit)
        {
            string g = unit.Group ?? string.Empty;
            if (g.Contains("步兵")) return 0;
            if (g.Contains("车辆")) return 1;
            if (g.Contains("飞机")) return 2;
            if (g.Contains("舰船")) return 3;
            if (g.Contains("运输")) return 4;
            return -1;
        }

        private void RefreshUnitList()
        {
            if (_ren == null) return;
            PickSub.Text = string.Format("TgsUnit.ren · {0} 单位 · {1} 槽 · {2:N0} B",
                _ren.Units.Count, TotalFilled(), _ren.Bytes.Length);
            BuildPickList();
        }

        private int TotalFilled()
        {
            int n = 0;
            foreach (RenUnitInfo u in _ren.Units) n += u.FilledSlots;
            return n;
        }

        private void BuildPickList()
        {
            PickList.Children.Clear();
            if (_ren == null) return;
            string search = SearchBox != null ? (SearchBox.Text ?? string.Empty).Trim() : string.Empty;
            string lastGroup = null;

            foreach (RenUnitInfo unit in _ren.Units)
            {
                if (search.Length > 0 && unit.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0 &&
                    unit.Group.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }
                if (unit.Group != lastGroup)
                {
                    lastGroup = unit.Group;
                    PickList.Children.Add(new TextBlock
                    {
                        Text = unit.Group,
                        FontSize = 11,
                        Foreground = Ui.Brush("Brush.Text3"),
                        Margin = new Thickness(8, 8, 8, 4)
                    });
                }

                RenUnitInfo captured = unit;
                bool selected = _unit != null && _unit.Index == unit.Index;
                var button = new Button
                {
                    Style = Ui.Style("MenuItemButton"),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Height = 28
                };
                if (selected) button.Background = Ui.Brush("Brush.Surface3");
                var content = new Grid();
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(9) });
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var icon = new IconPresenter
                {
                    Data = Ui.Res<Geometry>("Icon.i-" + DomainIcons[Math.Max(0, Math.Min(4, DomainOf(unit)))]),
                    Stroke = Ui.Brush(selected ? "Brush.Text" : "Brush.Text2"),
                    Width = 14,
                    Height = 14,
                    VerticalAlignment = VerticalAlignment.Center
                };
                content.Children.Add(icon);
                var name = new TextBlock
                {
                    Text = unit.Name,
                    FontSize = 13,
                    Foreground = Ui.Brush(selected ? "Brush.Text" : "Brush.Text2"),
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(name, 2);
                content.Children.Add(name);
                var count = new TextBlock
                {
                    Text = unit.FilledSlots.ToString(),
                    FontSize = 11,
                    FontFamily = Ui.Font("Font.Mono"),
                    Foreground = Ui.Brush("Brush.Text3"),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(count, 3);
                content.Children.Add(count);
                button.Content = content;
                button.ToolTip = unit.Group + " / " + unit.Name + "：已填充 " + unit.FilledSlots + " / " + unit.TotalSlots + " 槽";
                button.Click += delegate { SelectUnit(captured, false); };
                PickList.Children.Add(button);
            }
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (SearchPlaceholder != null)
            {
                SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text)
                    ? Visibility.Visible : Visibility.Collapsed;
            }
            BuildPickList();
        }

        // ================= 选择单位 / 槽 =================

        private void SelectUnit(RenUnitInfo unit, bool keepSlot)
        {
            if (_ren == null || unit == null) return;
            _unit = unit;
            if (!keepSlot || !_ren.IsSlotFilled(unit.Index, _level, _variant))
            {
                bool found = false;
                for (int lv = 1; lv <= 10 && !found; lv++)
                {
                    for (int v = 0; v < 5 && !found; v++)
                    {
                        if (_ren.IsSlotFilled(unit.Index, lv, v)) { _level = lv; _variant = v; found = true; }
                    }
                }
            }
            LevelState.LastRenUnitKey = unit.Key;
            LevelState.LastRenLevel = _level;
            LevelState.LastRenVariant = _variant;
            BuildLevelSeg();
            BuildPickList();
            RefreshSlotUi();
        }

        private void PrevUnit_Click(object sender, RoutedEventArgs e)
        {
            ChangeUnit(-1);
        }

        private void NextUnit_Click(object sender, RoutedEventArgs e)
        {
            ChangeUnit(1);
        }

        private void ChangeUnit(int delta)
        {
            if (_ren == null || _unit == null || _ren.Units.Count == 0) return;
            int index = (_unit.Index + delta + _ren.Units.Count) % _ren.Units.Count;
            SelectUnit(_ren.Units[index], false);
        }

        private void BuildLevelSeg()
        {
            LevelSeg.Children.Clear();
            for (int lv = 1; lv <= 10; lv++)
            {
                int level = lv;
                var rb = new RadioButton
                {
                    GroupName = "RenLevel",
                    Style = Ui.Style("SegItem"),
                    Content = ChineseLevelNumerals[lv - 1],
                    IsChecked = lv == _level,
                    Tag = lv,
                    ToolTip = lv + " 级（游戏面板显示为中文数字）"
                };
                rb.Click += delegate { _level = level; LevelState.LastRenLevel = level; RefreshSlotUi(); };
                LevelSeg.Children.Add(rb);
            }
        }

        private void BuildVariantSlots()
        {
            VariantSlots.Children.Clear();
            if (_ren == null || _unit == null) return;

            // 列 5–7 是游戏不读取的备用列；标准数据里全空，此时不显示“编辑 5–7 列”入口，
            // 只有改过的 .ren 在这些列里确实有数据时才暴露入口。
            bool hasHidden = false;
            for (int v = 5; v < 8 && !hasHidden; v++)
            {
                for (int lv = 1; lv <= 10 && !hasHidden; lv++)
                {
                    if (_ren.IsSlotFilled(_unit.Index, lv, v)) hasHidden = true;
                }
            }
            if (!hasHidden && _variant >= 5)
            {
                _variant = 0;
                LevelState.LastRenVariant = 0;
            }
            if (AdvancedVariantsButton != null)
                AdvancedVariantsButton.Visibility = hasHidden ? Visibility.Visible : Visibility.Collapsed;

            const int visibleVariants = 5; // 游戏只读前 5 列（图 3 的 5 个槽）
            for (int v = 0; v < visibleVariants; v++)
            {
                int variant = v;
                bool filled = _ren.IsSlotFilled(_unit.Index, _level, v);
                bool selected = v == _variant;
                var slot = new Border
                {
                    Width = 56,
                    Height = 44,
                    Margin = new Thickness(0, 0, 6, 0),
                    CornerRadius = new CornerRadius(4),
                    Background = Ui.Brush("Brush.ShotBg"),
                    BorderBrush = Ui.Brush(selected ? "Brush.Primary" : "Brush.LineSoft"),
                    BorderThickness = new Thickness(selected ? 2 : 1),
                    ClipToBounds = true,
                    Cursor = Cursors.Hand,
                    ToolTip = filled
                        ? "变体列 " + v + "（" + _ren.GetSlotName(_unit.Index, _level, v) + "）"
                        : "变体列 " + v + "：空槽（该等级未解锁）"
                };
                if (filled)
                {
                    BitmapSource thumb = GetVariantThumb(v);
                    if (thumb != null)
                    {
                        var image = new Image
                        {
                            Source = thumb,
                            Stretch = Stretch.Uniform,
                            Margin = new Thickness(3)
                        };
                        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
                        slot.Child = image;
                    }
                    else
                    {
                        slot.Child = new TextBlock
                        {
                            Text = "变体 " + v,
                            FontSize = 10,
                            Foreground = Ui.Brush("Brush.Text3"),
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center
                        };
                    }
                }
                else
                {
                    slot.Child = new TextBlock
                    {
                        Text = "空",
                        FontSize = 11,
                        Foreground = Ui.Brush("Brush.Text3"),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                }
                slot.MouseLeftButtonUp += delegate
                {
                    _variant = variant;
                    LevelState.LastRenVariant = variant;
                    RefreshSlotUi();
                };
                VariantSlots.Children.Add(slot);
            }

            if (AdvancedVariantsText != null)
            {
                AdvancedVariantsText.Text = _variant >= 5
                    ? "当前变体 " + _variant + "（游戏不读）"
                    : "编辑 5–7 列…";
            }
        }

        private void AdvancedVariants_Click(object sender, RoutedEventArgs e)
        {
            if (_ren == null || _unit == null) return;
            _variant = _variant >= 7 ? 5 : (_variant < 5 ? 5 : _variant + 1);
            LevelState.LastRenVariant = _variant;
            RefreshSlotUi();
        }

        private BitmapSource GetVariantThumb(int variant)
        {
            string key = _unit.Index + "|" + _level + "|" + variant;
            BitmapSource cached;
            if (_variantThumbs.TryGetValue(key, out cached)) return cached;

            string anim = _ren.GetSlotAnimPath(_unit.Index, _level, variant);
            string pic = _ren.GetSlotPicPath(_unit.Index, _level, variant);
            // 游戏面板/建造栏显示的是槽 +0x174 的 _PIC 立绘（100×70）；动画包是地图上的单位帧，
            // 两者观感差别很大（动画帧 0 常是背面/很小的像素块），缩略图必须优先用 _PIC。
            string assetName = FileNameOf(string.IsNullOrEmpty(pic) ? anim : pic, ".pa1");
            EnsureMfm();
            MfmEntry entry = FindEntry(assetName);
            if (entry == null) return null;

            Pa1File pa1;
            if (!_pa1Cache.TryGetValue(entry.Path, out pa1))
            {
                string error;
                pa1 = Pa1File.Load(_mfm.ReadEntry(entry), out error);
                if (pa1 == null) return null;
                _pa1Cache[entry.Path] = pa1;
            }
            Pa1Frame frame = pa1.DecodeFrame(0, 1);
            if (frame == null) return null;
            BitmapSource bmp = ImageAssetService.BitmapFromArgb(frame.Argb, frame.Width, frame.Height);
            _variantThumbs[key] = bmp;
            return bmp;
        }

        private void RefreshSlotUi()
        {
            if (_ren == null || _unit == null) return;
            BuildVariantSlots();
            SlotOffsetRun.Text = "+0x" + _ren.SlotOffset(_unit.Index, _level, _variant).ToString("X");
            bool filled = _ren.IsSlotFilled(_unit.Index, _level, _variant);
            string slotName = _ren.GetSlotName(_unit.Index, _level, _variant);

            int domain = DomainOf(_unit);
            UnitName.Text = _unit.Name;
            UnitChip.Visibility = Visibility.Visible;
            UnitChipText.Text = _unit.Group + (domain >= 0 ? " · 域 " + domain : string.Empty);
            UnitSub.Text = string.Format("组 {0} · 组内 {1} · {2} 槽 · 当前 {3} 级 · 变体 {4}",
                _unit.GroupIndex, _unit.UnitIndexInGroup, _unit.FilledSlots, _level, _variant);
            InspSub.Text = string.Format("{0} · 等级 {1} · 变体 {2}", _unit.Name, _level, _variant);
            SlotInfoText.Text = string.Format("槽偏移 +0x{0:X} · {1} · {2}",
                _ren.SlotOffset(_unit.Index, _level, _variant),
                filled ? "已填充：" + (string.IsNullOrEmpty(slotName) ? "（无显示名）" : slotName) : "空槽（未解锁组合）",
                _ren.GetSlotPicPath(_unit.Index, _level, _variant));

            BuildStats(filled);
            BuildDamage(filled);
            BuildTerrain(filled);
            BuildFlags(filled);
            UpdateDirty();
            LoadPreview(filled);
            UpdateRadars();
            if (Shell != null) Shell.RefreshStatus();
        }

        // ================= 基础属性 =================

        private void BuildStats(bool enabled)
        {
            StatsPanel.Children.Clear();
            foreach (FieldSpec spec in StatFields)
            {
                FieldSpec field = spec;
                int value = _ren.GetSlotField(_unit.Index, _level, _variant, field.Offset);
                var card = new Border { Style = Ui.Style("OvCard"), Margin = new Thickness(0, 0, 10, 0) };
                var stack = new StackPanel();
                var head = new Grid();
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                head.Children.Add(new TextBlock { Text = field.Label, FontSize = 11, Foreground = Ui.Brush("Brush.Text2") });
                var meta = new TextBlock
                {
                    Text = "+0x" + field.Offset.ToString("X"),
                    FontSize = 10,
                    FontFamily = Ui.Font("Font.Mono"),
                    Foreground = Ui.Brush("Brush.Text3")
                };
                Grid.SetColumn(meta, 1);
                head.Children.Add(meta);
                stack.Children.Add(head);

                var row = new Grid { Margin = new Thickness(0, 4, 0, 0) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var box = new TextBox
                {
                    Style = Ui.Style("Input.Text"),
                    Text = value.ToString(),
                    TextAlignment = TextAlignment.Right,
                    Height = 24,
                    IsEnabled = enabled
                };
                box.LostFocus += delegate { ApplyField(field.Offset, box); };
                box.KeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.Key == Key.Enter) { ApplyField(field.Offset, box); Keyboard.ClearFocus(); }
                };
                row.Children.Add(box);

                var bar = BuildBar(value, field.BarMax, field.BrushKey);
                bar.Margin = new Thickness(8, 0, 0, 0);
                Grid.SetColumn(bar, 1);
                row.Children.Add(bar);
                stack.Children.Add(row);
                card.Child = stack;
                StatsPanel.Children.Add(card);
            }

            // 兵种域：下拉选择
            int domainValue = _ren.GetSlotField(_unit.Index, _level, _variant, 0x34);
            var domainCard = new Border { Style = Ui.Style("OvCard"), Margin = new Thickness(0, 10, 10, 0) };
            var domainStack = new StackPanel();
            var dh = new Grid();
            dh.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            dh.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            dh.Children.Add(new TextBlock { Text = "兵种域", FontSize = 11, Foreground = Ui.Brush("Brush.Text2") });
            var dm = new TextBlock
            {
                Text = "+0x34", FontSize = 10, FontFamily = Ui.Font("Font.Mono"), Foreground = Ui.Brush("Brush.Text3")
            };
            Grid.SetColumn(dm, 1);
            dh.Children.Add(dm);
            domainStack.Children.Add(dh);
            var domainButton = new Button
            {
                Style = Ui.Style("SelectButton"),
                Height = 24,
                Margin = new Thickness(0, 4, 0, 0),
                IsEnabled = enabled,
                Content = DomainLabel(domainValue)
            };
            domainButton.Click += delegate { ShowDomainOptions(domainButton); };
            domainStack.Children.Add(domainButton);
            domainCard.Child = domainStack;
            StatsPanel.Children.Add(domainCard);
        }

        private static string DomainLabel(int value)
        {
            string name = value >= 0 && value < DomainNames.Length ? DomainNames[value] : "未知";
            return value + "  " + name;
        }

        private FrameworkElement BuildBar(int value, double max, string brushKey)
        {
            var track = new Grid { Height = 6, VerticalAlignment = VerticalAlignment.Center };
            var bg = new Border { Background = Ui.Brush("Brush.HistTrack"), CornerRadius = new CornerRadius(2) };
            Grid.SetColumnSpan(bg, 2);
            track.Children.Add(bg);
            double ratio = max <= 0 ? 0 : Math.Min(1.0, Math.Max(0.0, value / max));
            if (ratio > 0)
            {
                track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio, GridUnitType.Star) });
                track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - ratio, GridUnitType.Star) });
                var fill = new Border { Background = Ui.Brush(brushKey), CornerRadius = new CornerRadius(2) };
                Grid.SetColumn(fill, 0);
                track.Children.Add(fill);
            }
            else
            {
                track.ColumnDefinitions.Add(new ColumnDefinition());
            }
            return track;
        }

        private void ApplyField(int offset, TextBox box)
        {
            if (_ren == null || _unit == null) return;
            int v;
            if (!int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
            {
                v = _ren.GetSlotField(_unit.Index, _level, _variant, offset);
                box.Text = v.ToString();
                return;
            }
            _ren.SetSlotField(_unit.Index, _level, _variant, offset, v);
            RefreshSlotValues();
        }

        private void RefreshSlotValues()
        {
            BuildStats(_ren.IsSlotFilled(_unit.Index, _level, _variant));
            BuildDamage(_ren.IsSlotFilled(_unit.Index, _level, _variant));
            BuildTerrain(_ren.IsSlotFilled(_unit.Index, _level, _variant));
            BuildFlags(_ren.IsSlotFilled(_unit.Index, _level, _variant));
            UpdateDirty();
            if (Shell != null) Shell.RefreshStatus();
        }

        private void ShowDomainOptions(FrameworkElement target)
        {
            if (_unit == null) return;
            var menu = new ContextMenu();
            menu.Style = null;
            for (int d = 0; d < DomainNames.Length; d++)
            {
                int domain = d;
                var item = new MenuItem { Header = domain + "  " + DomainNames[domain] };
                item.Click += delegate
                {
                    _ren.SetSlotField(_unit.Index, _level, _variant, 0x34, domain);
                    RefreshSlotValues();
                };
                menu.Items.Add(item);
            }
            menu.PlacementTarget = target;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        // ================= 攻防 =================

        private void BuildDamage(bool enabled)
        {
            DamageGrid.Children.Clear();
            DamageGrid.Children.Add(CellText("目标域 →", true));
            for (int d = 0; d < 5; d++) DamageGrid.Children.Add(CellText(DomainNames[d], true));
            DamageGrid.Children.Add(CellText("袭", true));
            for (int d = 0; d < 5; d++) DamageGrid.Children.Add(FieldBox(enabled, 0x80 + d * 4));
            DamageGrid.Children.Add(CellText("防", true));
            for (int d = 0; d < 5; d++) DamageGrid.Children.Add(FieldBox(enabled, 0x94 + d * 4));
        }

        private static TextBlock CellText(string text, bool header)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 11,
                Foreground = Ui.Brush(header ? "Brush.Text2" : "Brush.Text"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 4, 2, 4)
            };
        }

        private FrameworkElement FieldBox(bool enabled, int offset)
        {
            int value = _ren.GetSlotField(_unit.Index, _level, _variant, offset);
            var box = new TextBox
            {
                Style = Ui.Style("Input.Text"),
                Text = value.ToString(),
                TextAlignment = TextAlignment.Center,
                Height = 24,
                Margin = new Thickness(2, 2, 2, 2),
                IsEnabled = enabled
            };
            box.LostFocus += delegate { ApplyField(offset, box); };
            box.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { ApplyField(offset, box); Keyboard.ClearFocus(); }
            };
            return box;
        }

        // ================= 地形移动消耗 =================

        private void BuildTerrain(bool enabled)
        {
            TerrainPanel.Children.Clear();
            int max = 30;
            for (int i = 0; i < 12; i++)
            {
                int index = i;
                int value = _ren.GetSlotField(_unit.Index, _level, _variant, 0xA8 + i * 4);
                var row = new Grid { Margin = new Thickness(0, 0, 0, 4), Height = 26 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });

                var nm = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                nm.Children.Add(new Border
                {
                    Width = 10,
                    Height = 10,
                    CornerRadius = new CornerRadius(2),
                    Background = Ui.Brush("Brush.Terrain" + i),
                    VerticalAlignment = VerticalAlignment.Center
                });
                nm.Children.Add(new TextBlock
                {
                    Text = TerrainNames[i],
                    FontSize = 11,
                    Foreground = Ui.Brush("Brush.Text2"),
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                Grid.SetColumn(nm, 0);
                row.Children.Add(nm);

                var track = new Grid { Height = 8, VerticalAlignment = VerticalAlignment.Center };
                var bg = new Border { Background = Ui.Brush("Brush.HistTrack"), CornerRadius = new CornerRadius(2) };
                Grid.SetColumnSpan(bg, 2);
                track.Children.Add(bg);
                if (value < 0)
                {
                    var blocked = new Border { Background = Ui.Brush("Brush.BlockedBar"), CornerRadius = new CornerRadius(2) };
                    Grid.SetColumn(blocked, 0);
                    track.Children.Add(blocked);
                }
                else
                {
                    double ratio = Math.Min(1.0, Math.Max(0.0, value / (double)max));
                    track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, ratio), GridUnitType.Star) });
                    track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, 1 - ratio), GridUnitType.Star) });
                    var fill = new Border { Background = Ui.Brush("Brush.StatBar"), CornerRadius = new CornerRadius(2) };
                    Grid.SetColumn(fill, 0);
                    track.Children.Add(fill);
                }
                Grid.SetColumn(track, 1);
                row.Children.Add(track);

                var box = new TextBox
                {
                    Style = Ui.Style("Input.Text"),
                    Text = value.ToString(),
                    TextAlignment = TextAlignment.Right,
                    Height = 24,
                    Width = 54,
                    Padding = new Thickness(2, 0, 4, 0),
                    IsEnabled = enabled
                };
                box.LostFocus += delegate { ApplyField(0xA8 + index * 4, box); };
                box.KeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.Key == Key.Enter) { ApplyField(0xA8 + index * 4, box); Keyboard.ClearFocus(); }
                };
                Grid.SetColumn(box, 2);
                row.Children.Add(box);
                TerrainPanel.Children.Add(row);
            }
        }

        // ================= 子类型与范围值 =================

        private void BuildFlags(bool enabled)
        {
            FlagsPanel.Children.Clear();
            FlagsPanel.Children.Add(KvRow("子类型", SubtypeChip(_ren.GetSlotField(_unit.Index, _level, _variant, 0x2C)), "+0x2C"));
            FlagsPanel.Children.Add(KvRow("隐蔽力", FieldBox(enabled, 0x68), "+0x68"));
            FlagsPanel.Children.Add(KvRow("侦察力", FieldBox(enabled, 0x6C), "+0x6C"));
            FlagsPanel.Children.Add(KvRow("探空力", FieldBox(enabled, 0x70), "+0x70"));
            FlagsPanel.Children.Add(KvRow("反潜力", FieldBox(enabled, 0x74), "+0x74"));
            FlagsPanel.Children.Add(KvRow("生存力", FieldBox(enabled, 0x78), "+0x78"));
            FlagsPanel.Children.Add(KvRow("杀伤力", FieldBox(enabled, 0x7C), "+0x7C"));
        }

        private static FrameworkElement SubtypeChip(int value)
        {
            string name = value >= 0 && value < SubtypeNames.Length && SubtypeNames[value].Length > 0
                ? SubtypeNames[value] : "值 " + value;
            var border = new Border { Style = Ui.Style("Chip"), HorizontalAlignment = HorizontalAlignment.Left };
            border.Child = new TextBlock { Text = value + " " + name, FontSize = 11, Foreground = Ui.Brush("Brush.Text2") };
            return border;
        }

        private FrameworkElement KvRow(string label, FrameworkElement value, string offset)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var lab = new TextBlock
            {
                Text = label,
                FontSize = 11,
                Foreground = Ui.Brush("Brush.Text2"),
                VerticalAlignment = VerticalAlignment.Center
            };
            row.Children.Add(lab);
            Grid.SetColumn(value, 1);
            value.HorizontalAlignment = HorizontalAlignment.Left;
            value.VerticalAlignment = VerticalAlignment.Center;
            value.Margin = new Thickness(0, 0, 0, 0);
            row.Children.Add(value);
            var meta = new TextBlock
            {
                Text = offset,
                FontSize = 10,
                FontFamily = Ui.Font("Font.Mono"),
                Foreground = Ui.Brush("Brush.Text3"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            Grid.SetColumn(meta, 2);
            row.Children.Add(meta);
            return row;
        }

        // ================= 图像预览 =================

        private void UpdateShotTag()
        {
            int domain = _unit != null ? DomainOf(_unit) : -1;
            ShotTag.Text = (domain >= 0 ? DomainNames[domain] : "单位") + " · 面板 1:1";
        }

        /// <summary>
        /// 检查器里的两张雷达图：能力 = 游戏面板 20 项（各轴独立归一化）；地形 = 12 种移动消耗。
        /// 数值直接来自当前槽，和上方字段同源；-1 地形按不可通行画在中心并用 × 标注。
        /// </summary>
        private void UpdateRadars()
        {
            if (GameRadar == null || TerrainRadar == null) return;
            bool filled = _ren != null && _unit != null && _ren.IsSlotFilled(_unit.Index, _level, _variant);
            if (!filled)
            {
                GameRadar.Axes = null;
                GameRadar.EmptyText = "空槽（未解锁组合）";
                GameRadar.ToolTip = null;
                TerrainRadar.Axes = null;
                TerrainRadar.EmptyText = "空槽（未解锁组合）";
                TerrainRadar.ToolTip = null;
                return;
            }

            string[] domainShort = { "步", "车", "飞", "舰", "潜" };
            var game = new List<RadarAxis>();
            var gameTip = new List<string>();
            Action<string, int, double> addGame = delegate(string label, int offset, double max)
            {
                int v = _ren.GetSlotField(_unit.Index, _level, _variant, offset);
                game.Add(new RadarAxis(label, v, max));
                gameTip.Add(label + "：" + v);
            };
            addGame("机动", 0x58, 100);
            addGame("油量", 0x5C, 100);
            addGame("弹药", 0x60, 100);
            addGame("射程", 0x64, 20);
            addGame("隐蔽", 0x68, 10);
            addGame("侦察", 0x6C, 10);
            addGame("探空", 0x70, 10);
            addGame("反潜", 0x74, 10);
            addGame("生存", 0x78, 10);
            addGame("杀伤", 0x7C, 100);
            for (int d = 0; d < 5; d++) addGame("装" + domainShort[d], 0x80 + d * 4, 100);
            for (int d = 0; d < 5; d++) addGame("防" + domainShort[d], 0x94 + d * 4, 100);
            GameRadar.ShowValues = false;
            GameRadar.Axes = game;
            GameRadar.ToolTip = string.Join("\n", gameTip);

            var terrain = new List<RadarAxis>();
            var terrainTip = new List<string>();
            for (int i = 0; i < 12; i++)
            {
                int v = _ren.GetSlotField(_unit.Index, _level, _variant, 0xA8 + i * 4);
                bool impassable = v < 0;
                terrain.Add(new RadarAxis(TerrainNames[i], impassable ? 0 : v, 30) { Impassable = impassable });
                terrainTip.Add(TerrainNames[i] + "：" + (impassable ? "不可通行" : v.ToString()));
            }
            TerrainRadar.ShowValues = true;
            TerrainRadar.Axes = terrain;
            TerrainRadar.ToolTip = string.Join("\n", terrainTip);
        }

        private void LoadPreview(bool filled)
        {
            PreviewImage.Source = null;
            EmptyShot.Visibility = Visibility.Collapsed;
            AssetText.Text = "—";
            FrameRun.Text = "—";
            if (!filled || _unit == null)
            {
                EmptyShot.Text = "空槽（未解锁组合）";
                EmptyShot.Visibility = Visibility.Visible;
                PicPathRun.Text = "—";
                UpdateShotTag();
                return;
            }

            string picPath = _ren.GetSlotPicPath(_unit.Index, _level, _variant);
            string animPath = _ren.GetSlotAnimPath(_unit.Index, _level, _variant);
            PicPathRun.Text = string.IsNullOrEmpty(picPath) ? "（空）" : picPath;
            UpdateShotTag();

            EnsureMfm();
            // 面板立绘（槽 +0x174 的 _PIC）与游戏单位面板同源；动画包（+0x278）才是地图上的单位帧。
            string assetName = FileNameOf(string.IsNullOrEmpty(picPath) ? animPath : picPath, ".pa1");
            MfmEntry entry = FindEntry(assetName);
            if (entry == null && !string.IsNullOrEmpty(animPath))
            {
                assetName = FileNameOf(animPath, ".pa1");
                entry = FindEntry(assetName);
            }
            if (entry == null)
            {
                EmptyShot.Text = "资源未找到：" + assetName;
                EmptyShot.Visibility = Visibility.Visible;
                AssetText.Text = assetName + "（data1.mfm 未找到）";
                return;
            }

            Pa1File pa1;
            if (!_pa1Cache.TryGetValue(entry.Path, out pa1))
            {
                string error;
                pa1 = Pa1File.Load(_mfm.ReadEntry(entry), out error);
                if (pa1 == null)
                {
                    EmptyShot.Text = "解码失败：" + error;
                    EmptyShot.Visibility = Visibility.Visible;
                    AssetText.Text = entry.Path + "（解码失败）";
                    return;
                }
                _pa1Cache[entry.Path] = pa1;
            }
            _currentPa1 = pa1;
            _currentPa1Path = entry.Path;
            if (_frame < 0 || _frame >= pa1.FrameCount) _frame = 0;
            ShowFrame(_frame);
        }

        private void EnsureMfm()
        {
            if (_mfmTried) return;
            _mfmTried = true;
            if (_game == null) return;
            string error;
            _mfm = MfmFile.Open(_game.MfmPath, out error);
        }

        private MfmEntry FindEntry(string name)
        {
            if (_mfm == null || string.IsNullOrEmpty(name)) return null;
            foreach (MfmEntry e in _mfm.Entries)
            {
                if (e.Path.EndsWith("/" + name, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return e;
                }
            }
            return null;
        }

        private static string FileNameOf(string pakPath, string newExt)
        {
            if (string.IsNullOrEmpty(pakPath)) return null;
            string name = pakPath.Replace('\\', '/');
            int slash = name.LastIndexOf('/');
            if (slash >= 0) name = name.Substring(slash + 1);
            int dot = name.LastIndexOf('.');
            if (dot > 0) name = name.Substring(0, dot);
            return name + newExt;
        }

        private void ShowFrame(int frame)
        {
            if (_currentPa1 == null) return;
            _frame = frame;
            Pa1Frame frameData = _currentPa1.DecodeFrame(frame, 1);
            if (frameData == null) return;
            int opaque = CountOpaque(frameData);
            if (opaque == 0 && _currentPa1.Bpp == 16)
            {
                frameData = _currentPa1.DecodeFrame(frame, 0);
                opaque = frameData != null ? CountOpaque(frameData) : 0;
            }
            if (frameData == null) return;

            int stride = frameData.Width * 4;
            var pixels = new byte[stride * frameData.Height];
            for (int i = 0; i < frameData.Argb.Length; i++)
            {
                int c = frameData.Argb[i];
                pixels[i * 4] = (byte)(c & 0xFF);
                pixels[i * 4 + 1] = (byte)((c >> 8) & 0xFF);
                pixels[i * 4 + 2] = (byte)((c >> 16) & 0xFF);
                pixels[i * 4 + 3] = (byte)((c >> 24) & 0xFF);
            }
            BitmapSource bmp = BitmapSource.Create(frameData.Width, frameData.Height, 96, 96,
                PixelFormats.Bgra32, null, pixels, stride);
            bmp.Freeze();
            // 裁到不透明像素的包围盒，让 63×70 帧里的小单位在 112×112 预览里尽量大
            int minX = frameData.Width, minY = frameData.Height, maxX = -1, maxY = -1;
            for (int y = 0; y < frameData.Height; y++)
            {
                for (int x = 0; x < frameData.Width; x++)
                {
                    if ((frameData.Argb[y * frameData.Width + x] & unchecked((int)0xFF000000)) == 0) continue;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
            if (maxX >= minX && maxY >= minY)
            {
                minX = Math.Max(0, minX - 2);
                minY = Math.Max(0, minY - 2);
                maxX = Math.Min(frameData.Width - 1, maxX + 2);
                maxY = Math.Min(frameData.Height - 1, maxY + 2);
                bmp = new CroppedBitmap(bmp, new Int32Rect(minX, minY, maxX - minX + 1, maxY - minY + 1));
                bmp.Freeze();
            }
            PreviewImage.Source = bmp;
            PreviewImage.Visibility = Visibility.Visible;
            EmptyShot.Visibility = opaque == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (opaque == 0) EmptyShot.Text = "该帧为空";

            FrameRun.Text = _currentPa1.FrameCount <= 1
                ? "单帧（面板立绘）"
                : (frame + 1) + " / " + _currentPa1.FrameCount;
            AssetText.Text = _currentPa1Path + (_currentPa1.FrameCount <= 1 ? " · 面板 _PIC" : " · 帧 " + (frame + 1));
        }

        private static int CountOpaque(Pa1Frame frame)
        {
            int n = 0;
            foreach (int c in frame.Argb) if ((c & unchecked((int)0xFF000000)) != 0) n++;
            return n;
        }

        // ================= 写盘 / 恢复 =================

        private void UpdateDirty()
        {
            int n = _ren != null ? _ren.ChangeCount : 0;
            DirtyText.Text = n > 0 ? "未保存 " + n + " 处" : string.Empty;
            bool has = _ren != null;
            WriteButton.IsEnabled = has && _ren.IsDirty;
            RevertButton.IsEnabled = has && _ren.IsDirty;
            ReloadButton.IsEnabled = has;
        }

        private void Write_Click(object sender, RoutedEventArgs e)
        {
            if (_ren == null) return;
            if (RenWrite.ConfirmAndWrite(Window.GetWindow(this), _ren, _game))
            {
                RefreshUnitList();
                if (_unit != null) RefreshSlotUi();
            }
        }

        private void Revert_Click(object sender, RoutedEventArgs e)
        {
            if (RenWrite.ConfirmRevert(Window.GetWindow(this), _ren))
            {
                RefreshUnitList();
                if (_unit != null) RefreshSlotUi();
            }
        }

        private void RestoreBackup_Click(object sender, RoutedEventArgs e)
        {
            if (_ren == null || _game == null) return;
            BackupRestore.ShowPicker(RestoreBackupButton, _game.RootPath, _ren.FilePath,
                delegate(string path) { RestoreRenBackup(path); });
        }

        private void RestoreRenBackup(string backupPath)
        {
            if (_ren == null || _game == null) return;
            string extra = _ren.IsDirty ? "\n当前未保存的改动会丢失。" : string.Empty;
            MessageBoxResult r = MessageBox.Show(Window.GetWindow(this),
                "从备份恢复 " + Path.GetFileName(_ren.FilePath) + "？\n\n备份：" + Path.GetFileName(backupPath) +
                "\n当前文件会先被备份，再整体替换为所选备份内容。" + extra,
                "备份恢复", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (r != MessageBoxResult.Yes) return;
            byte[] bytes;
            try { bytes = File.ReadAllBytes(backupPath); }
            catch (Exception ex)
            {
                MessageBox.Show(Window.GetWindow(this), "读取备份失败：" + ex.Message, "备份恢复",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            WriteOutcome outcome = FileIo.WriteAtomic(_game.RootPath, _ren.FilePath, bytes,
                delegate(string tmp) { return File.ReadAllBytes(tmp).SequenceEqual(bytes); });
            if (!outcome.Ok)
            {
                MessageBox.Show(Window.GetWindow(this), "恢复失败：" + outcome.Message + "\n\n原文件未被改动。", "备份恢复",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            string error;
            _ren.Reload(out error);
            _unit = null;
            RefreshUnitList();
            if (_ren.Units.Count > 0) SelectUnit(_ren.Units[0], true);
            MessageBox.Show(Window.GetWindow(this),
                "已从备份恢复。\n\n恢复前文件备份：" + (outcome.BackupPath ?? "(未生成)") +
                "\n已重读并重新载入。", "备份恢复", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void Reload_Click(object sender, RoutedEventArgs e)
        {
            if (RenWrite.ConfirmReload(Window.GetWindow(this), _ren))
            {
                RefreshUnitList();
                if (_unit != null) RefreshSlotUi();
            }
        }
    }
}