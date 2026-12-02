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
    /// 存档 · 头部与资金（设计稿 save.html）：
    /// 文件结构条 + 阵营资金 + 头部参数 + 四段文本 + 本会话改动清单。
    /// </summary>
    public partial class SavePage : PageBase, Infrastructure.IConfirmLeave
    {
        private static readonly string[] TeamNames = { "红", "蓝", "绿", "黄", "紫", "青", "棕" };

        private TgsFile _tgs;
        private List<TgsSaveInfo> _saves = new List<TgsSaveInfo>();
        private TgsSaveInfo _current;
        private MisMissionInfo _matchedMission;
        private string _matchedMissionPath;

        private sealed class Segment
        {
            public string Label;
            public long Bytes;
            public string BrushKey;
        }

        public bool ConfirmLeave(string action)
        {
            return SaveWrite.ConfirmDiscard(Window.GetWindow(this), _tgs, action);
        }

        public SavePage()
        {
            InitializeComponent();
            Chrome.SaveSelected += Chrome_SaveSelected;
            Chrome.WriteRequested += Chrome_WriteRequested;
            Chrome.RevertRequested += Chrome_RevertRequested;
            Chrome.ReloadRequested += Chrome_ReloadRequested;
            Chrome.RestoreRequested += Chrome_RestoreRequested;
            Chrome.TabRequested += Chrome_TabRequested;

            var compare = new Button { Style = Ui.Style("Button.Ghost"), Height = 28, Padding = new Thickness(10, 0, 10, 0) };
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new IconPresenter
            {
                Data = Ui.Res<Geometry>("Icon.i-copy"),
                Stroke = Ui.Brush("Brush.Text3"),
                Width = 14,
                Height = 14
            });
            content.Children.Add(new TextBlock
            {
                Text = "与关卡对照",
                Margin = new Thickness(6, 0, 0, 0),
                FontSize = 12,
                Foreground = Ui.Brush("Brush.Text3")
            });
            compare.Content = content;
            compare.Click += Compare_Click;
            Chrome.RightContent = compare;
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
                return string.Format(CultureInfo.CurrentCulture, "文件 {0:N0} B · 无校验和", _tgs.Bytes.Length);
            }
        }

        public override string StatusExtra
        {
            get
            {
                if (_tgs == null) return string.Empty;
                return _matchedMissionPath != null
                    ? "与关卡 " + Path.GetFileName(_matchedMissionPath) + " 尺寸一致"
                    : "未匹配到同名 .mis";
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
            if (_tgs != null)
            {
                BuildStructure();
                BuildFunds();
                BuildHeaderParams();
                BuildTexts();
                BuildChanges();
            }
            Chrome.UpdateAll();
            if (Shell != null) Shell.RefreshStatus();
        }

        // ================= 载入 =================

        private void LoadSaveList()
        {
            if (Shell == null || Shell.Game == null)
            {
                Chrome.Bind(null, null, null, "save");
                return;
            }
            string error;
            _saves = TgsFile.ListSaves(Shell.Game.SaveDir, out error);
            if (_saves.Count == 0)
            {
                Chrome.Bind(null, null, null, "save");
                FileSizeHint.Text = error ?? "Save 目录里没有 .Tgs 存档";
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
                MessageBox.Show(Window.GetWindow(this), "存档解析失败：" + error, "存档",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            _tgs = t;
            _current = info;
            LevelState.LastSavePath = info.FilePath;

            _matchedMissionPath = Shell != null && Shell.Game != null ? TgsFile.MatchMission(Shell.Game, t.Title) : null;
            _matchedMission = _matchedMissionPath != null ? MisFile.PeekHeader(_matchedMissionPath) : null;

            Chrome.Bind(t, info, _saves, "save");
            RefreshAll();
        }

        // ================= 文件结构 =================

        private void BuildStructure()
        {
            StructureGrid.Children.Clear();
            StructureGrid.ColumnDefinitions.Clear();
            StructureLegend.Children.Clear();
            StructureLegend.ColumnDefinitions.Clear();
            if (_tgs == null) return;

            long header = TgsFile.HeaderSize;
            long grid = (long)_tgs.W * _tgs.H * 5;
            long cities = 0;
            for (int i = 0; i < _tgs.CityOffsets.Count; i++)
            {
                cities += TgsFile.CitySize;
                if (_tgs.HasCityExtra(i)) cities += TgsFile.UnitSize;
            }
            long units = 0;
            for (int i = 0; i < _tgs.UnitOffsets.Count; i++)
            {
                units += TgsFile.UnitSize;
                if (_tgs.HasUnitExtra(i)) units += TgsFile.UnitSize;
            }
            long extras = (long)_tgs.ExtraCount * TgsFile.ExtraSize;
            long total = header + grid + cities + units + extras;

            var segments = new List<Segment>
            {
                new Segment { Label = "头部 0x1508", Bytes = header, BrushKey = "Brush.StructureHeader" },
                new Segment { Label = "网格 " + grid.ToString("N0", CultureInfo.CurrentCulture), Bytes = grid, BrushKey = "Brush.StructureGrid" },
                new Segment { Label = "城市 " + cities.ToString("N0", CultureInfo.CurrentCulture), Bytes = cities, BrushKey = "Brush.StructureCity" },
                new Segment { Label = "单位 " + units.ToString("N0", CultureInfo.CurrentCulture), Bytes = units, BrushKey = "Brush.StructureUnit" },
                new Segment { Label = "附加 " + extras.ToString("N0", CultureInfo.CurrentCulture), Bytes = extras, BrushKey = "Brush.StructureExtra" }
            };

            long next = 0;
            var offsets = new List<long>();
            foreach (Segment s in segments)
            {
                if (s.Bytes <= 0) { offsets.Add(-1); continue; }
                offsets.Add(next);
                StructureGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(s.Bytes, GridUnitType.Star) });
                var border = new Border { Background = Ui.Brush(s.BrushKey) };
                border.Child = new TextBlock
                {
                    Text = s.Label,
                    FontSize = 11,
                    Foreground = Ui.Brush("Brush.StructureInk"),
                    Margin = new Thickness(10, 0, 4, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                Grid.SetColumn(border, StructureGrid.ColumnDefinitions.Count - 1);
                StructureGrid.Children.Add(border);
                next += s.Bytes;
            }

            var parts = new List<string>();
            foreach (long o in offsets)
            {
                if (o >= 0) parts.Add("0x" + o.ToString("X"));
            }
            parts.Add("0x" + total.ToString("X"));
            StructureLegend.Children.Add(new TextBlock
            {
                Text = string.Join("   ·   ", parts.ToArray()),
                FontSize = 11,
                FontFamily = Ui.Font("Font.Mono"),
                Foreground = Ui.Brush("Brush.Text3"),
                VerticalAlignment = VerticalAlignment.Center
            });

            FileSizeHint.Text = total.ToString("N0", CultureInfo.CurrentCulture) + " B · 按偏移排列";
        }

        // ================= 阵营资金 =================

        private void BuildFunds()
        {
            FundsPanel.Children.Clear();
            if (_tgs == null) return;
            int player = (int)_tgs.PlayerTeam;

            for (int team = 0; team < 7; team++)
            {
                int t = team;
                var row = new Grid { Margin = new Thickness(0, 0, 0, 7) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });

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
                    Text = "t" + team,
                    FontSize = 13,
                    Foreground = Ui.Brush("Brush.Text2"),
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                if (team == player)
                {
                    label.Children.Add(new Border
                    {
                        Style = Ui.Style("Chip.Blue"),
                        Height = 16,
                        Padding = new Thickness(4, 0, 4, 0),
                        Margin = new Thickness(6, 0, 0, 0),
                        Child = new TextBlock
                        {
                            Text = "玩家",
                            FontSize = 10,
                            Foreground = Ui.Brush("Brush.InspBlueInk"),
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    });
                }
                Grid.SetColumn(label, 0);
                row.Children.Add(label);

                UIElement value;
                if (team == player)
                {
                    var box = new TextBox
                    {
                        Style = Ui.Style("Input.Text"),
                        Text = _tgs.GetFund(team).ToString(),
                        TextAlignment = TextAlignment.Right,
                        FontWeight = FontWeights.SemiBold
                    };
                    box.LostFocus += delegate { ApplyFund(t, box); };
                    box.KeyDown += delegate(object sender, KeyEventArgs e)
                    {
                        if (e.Key == Key.Enter) { ApplyFund(t, box); Keyboard.ClearFocus(); }
                    };
                    value = box;
                }
                else if (team == 4)
                {
                    var ro = new Border { Style = Ui.Style("ReadOnlyField") };
                    ro.Child = new TextBlock
                    {
                        Text = "AI 结算",
                        FontSize = 13,
                        Foreground = Ui.Brush("Brush.Text3"),
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    value = ro;
                }
                else
                {
                    var box = new TextBox
                    {
                        Style = Ui.Style("Input.Text"),
                        Text = _tgs.GetFund(team).ToString(),
                        TextAlignment = TextAlignment.Right,
                        IsEnabled = false
                    };
                    value = box;
                }
                Grid.SetColumn(value, 1);
                row.Children.Add(value);

                uint old = _tgs.GetOriginalFund(team);
                uint now = _tgs.GetFund(team);
                if (now != old)
                {
                    var chg = new TextBlock
                    {
                        Text = now.ToString(),
                        FontSize = 11,
                        Foreground = Ui.Brush("Brush.Trace"),
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(chg, 2);
                    row.Children.Add(chg);
                }
                FundsPanel.Children.Add(row);
            }
        }

        private void ApplyFund(int team, TextBox box)
        {
            if (_tgs == null) return;
            uint v;
            if (!uint.TryParse(box.Text.Trim(), out v)) v = _tgs.GetFund(team);
            _tgs.SetFund(team, v);
            box.Text = v.ToString();
            BuildFunds();
            BuildChanges();
            Chrome.UpdateDirty();
            if (Shell != null) Shell.RefreshStatus();
        }

        // ================= 头部参数 =================

        private void BuildHeaderParams()
        {
            HeaderParamsPanel.Children.Clear();
            if (_tgs == null) return;

            HeaderParamsPanel.Children.Add(HeaderParamCell("玩家阵营", "C4", TeamCell((int)_tgs.PlayerTeam)));
            HeaderParamsPanel.Children.Add(HeaderParamCell("城市数", "CC", TextValue(_tgs.CityCount.ToString())));
            HeaderParamsPanel.Children.Add(HeaderParamCell("单位数", "D0", TextValue(_tgs.UnitCount.ToString())));
            HeaderParamsPanel.Children.Add(HeaderParamCell("尺寸", "D8 DC", TextValue(_tgs.W + "×" + _tgs.H)));
        }

        private FrameworkElement HeaderParamCell(string key, string offset, FrameworkElement value)
        {
            var cell = new Border { Style = Ui.Style("OvCard"), Margin = new Thickness(0, 0, 8, 0) };
            var stack = new StackPanel();
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(new TextBlock
            {
                Text = key,
                FontSize = 11,
                Foreground = Ui.Brush("Brush.Text3")
            });
            var meta = new TextBlock
            {
                Text = offset,
                FontSize = 10,
                FontFamily = Ui.Font("Font.Mono"),
                Foreground = Ui.Brush("Brush.Text3")
            };
            Grid.SetColumn(meta, 1);
            head.Children.Add(meta);
            stack.Children.Add(head);
            value.Margin = new Thickness(0, 3, 0, 0);
            stack.Children.Add(value);
            cell.Child = stack;
            return cell;
        }

        private static FrameworkElement TextValue(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Foreground = Ui.Brush("Brush.Text")
            };
        }

        private FrameworkElement TeamCell(int team)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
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
                Text = "t" + team,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Foreground = Ui.Brush("Brush.Text"),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            return sp;
        }

        // ================= 存档文本 =================

        private void BuildTexts()
        {
            TextsPanel.Children.Clear();
            if (_tgs == null) return;
            AddTextRow("标题", _tgs.Title);
            AddTextRow("简报", _tgs.Brief);
            AddTextRow("胜利", _tgs.Victory);
            AddTextRow("失败", _tgs.Defeat);
        }

        private void AddTextRow(string tag, string value)
        {
            var row = new Grid { MinHeight = 64 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });

            var tagBlock = new TextBlock
            {
                Text = tag,
                FontSize = 11,
                Foreground = Ui.Brush("Brush.Text3"),
                Margin = new Thickness(12, 8, 0, 0),
                VerticalAlignment = VerticalAlignment.Top
            };
            Grid.SetColumn(tagBlock, 0);
            row.Children.Add(tagBlock);

            var val = new TextBlock
            {
                Text = ClampText(value, 56),
                FontSize = 13,
                Foreground = Ui.Brush("Brush.Text"),
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 38,
                Margin = new Thickness(10, 8, 10, 8),
                VerticalAlignment = VerticalAlignment.Top
            };
            Grid.SetColumn(val, 1);
            row.Children.Add(val);

            var meta = new TextBlock
            {
                Text = TextCodec.ByteCount(value ?? string.Empty).ToString("N0", CultureInfo.CurrentCulture) + " B",
                FontSize = 11,
                FontFamily = Ui.Font("Font.Mono"),
                Foreground = Ui.Brush("Brush.Text3"),
                Margin = new Thickness(0, 8, 12, 0),
                TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top
            };
            Grid.SetColumn(meta, 2);
            row.Children.Add(meta);

            TextsPanel.Children.Add(row);
            TextsPanel.Children.Add(new Border { Height = 1, Background = Ui.Brush("Brush.LineSoft") });
        }

        /// <summary>存档文本行只显示两行左右，过长截断并加省略号。</summary>
        private static string ClampText(string value, int max)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            string s = value.Replace("\r", string.Empty).Replace("\n", " ");
            return s.Length <= max ? s : s.Substring(0, max) + "…";
        }

        // ================= 本会话改动 =================

        private void BuildChanges()
        {
            ChangesPanel.Children.Clear();
            if (_tgs == null)
            {
                ChangesFileLabel.Text = "存档";
                ChangesCountHint.Text = "0 处";
                ChangesSub.Text = "存档与关卡分开写 · 共 0 处";
                return;
            }

            int player = (int)_tgs.PlayerTeam;
            uint oldFund = _tgs.GetOriginalFund(player);
            uint nowFund = _tgs.GetFund(player);
            if (nowFund != oldFund)
            {
                AddChangeRow("资金", "t" + player, oldFund.ToString(), nowFund.ToString());
            }
            if (_tgs.ChangedCityCount > 0)
            {
                AddChangeRow("城市", _tgs.ChangedCityCount + " 条记录", null, null);
            }
            if (_tgs.ChangedUnitCount > 0)
            {
                AddChangeRow("单位", _tgs.ChangedUnitCount + " 条记录", null, null);
            }
            if (_tgs.ChangedCellCount > 0)
            {
                AddChangeRow("网格", _tgs.ChangedCellCount + " 格", null, null);
            }
            if (_tgs.RangeChanged(TgsFile.DescriptionOffset, 0x104))
            {
                AddChangeRow("说明", "存档说明", null, null);
            }
            int textBlocks = 0;
            if (_tgs.RangeChanged(TgsFile.TitleOffset, 0x400)) textBlocks++;
            if (_tgs.RangeChanged(TgsFile.BriefOffset, 0x400)) textBlocks++;
            if (_tgs.RangeChanged(TgsFile.VictoryOffset, 0x400)) textBlocks++;
            if (_tgs.RangeChanged(TgsFile.DefeatOffset, 0x400)) textBlocks++;
            if (textBlocks > 0)
            {
                AddChangeRow("文本", textBlocks + " 段", null, null);
            }

            int n = _tgs.ChangeCount;
            if (ChangesPanel.Children.Count == 0)
            {
                ChangesPanel.Children.Add(new TextBlock
                {
                    Text = "尚未修改。资金、城市、单位、网格、文本的改动都会列在这里。",
                    FontSize = 12,
                    Foreground = Ui.Brush("Brush.Text3"),
                    TextWrapping = TextWrapping.Wrap
                });
            }
            ChangesFileLabel.Text = Path.GetFileName(_tgs.FilePath);
            ChangesCountHint.Text = n + " 处";
            ChangesSub.Text = "存档与关卡分开写 · 共 " + n + " 处";
            RevertAllButton.IsEnabled = _tgs.IsDirty;
        }

        private void AddChangeRow(string tag, string label, string oldValue, string newValue)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new TextBlock
            {
                Text = tag,
                FontSize = 11,
                Foreground = Ui.Brush("Brush.Text3"),
                VerticalAlignment = VerticalAlignment.Center
            });
            var lab = new TextBlock
            {
                Text = label,
                FontSize = 12,
                Foreground = Ui.Brush("Brush.Text2"),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(lab, 1);
            row.Children.Add(lab);

            if (oldValue != null)
            {
                var old = new TextBlock
                {
                    Text = oldValue,
                    FontSize = 11,
                    FontFamily = Ui.Font("Font.Mono"),
                    Foreground = Ui.Brush("Brush.Text3"),
                    TextDecorations = TextDecorations.Strikethrough,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(old, 2);
                row.Children.Add(old);
                var arrow = new TextBlock
                {
                    Text = "→",
                    FontSize = 11,
                    Foreground = Ui.Brush("Brush.Text3"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(arrow, 3);
                row.Children.Add(arrow);
                var now = new TextBlock
                {
                    Text = newValue,
                    FontSize = 11,
                    FontFamily = Ui.Font("Font.Mono"),
                    Foreground = Ui.Brush("Brush.Trace"),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(now, 4);
                row.Children.Add(now);
            }

            ChangesPanel.Children.Add(row);
        }

        // ================= 事件 =================

        private void Compare_Click(object sender, RoutedEventArgs e)
        {
            if (_tgs == null) return;
            if (_matchedMission == null)
            {
                MessageBox.Show(Window.GetWindow(this),
                    "没有找到标题为「" + _tgs.Title + "」的同名 .mis。\n\n存档尺寸来自同名关卡；找不到时请确认游戏目录里的 Standard/Mission 是否完整。",
                    "与关卡对照", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string msg = string.Format(
                "存档：{0}\n同名关卡：{1}\n\n尺寸：{2}×{3}  vs  {4}×{5}\n城市：{6}  vs  {7}\n单位：{8}  vs  {9}\n玩家阵营：t{10}  vs  t{11}",
                Path.GetFileName(_tgs.FilePath), Path.GetFileName(_matchedMissionPath),
                _tgs.W, _tgs.H, _matchedMission.W, _matchedMission.H,
                _tgs.CityCount, _matchedMission.CityCount,
                _tgs.UnitCount, _matchedMission.UnitCount,
                _tgs.PlayerTeam, _matchedMission.PlayerTeam);
            MessageBox.Show(Window.GetWindow(this), msg, "与关卡对照",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void RevertAll_Click(object sender, RoutedEventArgs e)
        {
            if (SaveWrite.ConfirmRevert(Window.GetWindow(this), _tgs)) RefreshAll();
        }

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
            if (SaveWrite.ConfirmRevert(Window.GetWindow(this), _tgs)) RefreshAll();
        }

        private void Chrome_ReloadRequested(object sender, EventArgs e)
        {
            if (SaveWrite.ConfirmReload(Window.GetWindow(this), _tgs)) RefreshAll();
        }

        private void Chrome_RestoreRequested(object sender, EventArgs e)
        {
            if (_tgs == null || Shell == null || Shell.Game == null) return;
            BackupRestore.ShowPicker(Chrome.RestoreAnchor, Shell.Game.RootPath, _tgs.FilePath,
                delegate(string path)
                {
                    if (SaveWrite.ConfirmRestoreBackup(Window.GetWindow(this), _tgs, Shell.Game, path))
                        RefreshAll();
                });
        }

        private void Chrome_TabRequested(object sender, TabEventArgs e)
        {
            if (!SaveWrite.ConfirmDiscard(Window.GetWindow(this), _tgs, "切换页面"))
            {
                Chrome.SetSelectedTab("save");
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