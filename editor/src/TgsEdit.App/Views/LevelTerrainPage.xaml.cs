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
using System.Windows.Threading;
using TgsEdit.App.Controls;
using TgsEdit.App.Dialogs;
using TgsEdit.App.Services;
using TgsEdit.Core;
using TgsEdit.Core.RandomMap;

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

        // 游戏战术面板只显示/读取前 8 个战术开关；9–15 是同一 15-dword 区的保留项，界面不展示。
        private static readonly string[] TacticFlagNames =
        {
            "阵地", "突击", "推进", "诱敌", "牵制", "迂回", "骚扰", "心理"
        };

        // 效果说明：REA 只确认这些 dword 是 FUN_00402C60 的战术评分开关；具体行为按名称与评分表 [推断]。
        private static readonly string[] TacticFlagEffects =
        {
            "阵地：AI 评分偏向驻守、利用防御地形保持战线（[推断]）。",
            "突击：AI 评分偏向主动攻击当前可打击目标（[推断]）。",
            "推进：AI 评分偏向向敌方/目标方向推进（[推断]）。",
            "诱敌：AI 评分偏向把敌方引向不利位置（[推断]）。",
            "牵制：AI 评分偏向黏住敌军、限制其行动（[推断]）。",
            "迂回：AI 评分偏向绕行/侧翼接近目标（[推断]）。",
            "骚扰：AI 评分偏向低风险远程骚扰与消耗（[推断]）。",
            "心理：第 8 战术开关；REA FUN_00402C60 公式为「得分 = 随机基准 + 0x19B − 4 × 目标+0x128」，再按目标动作码查表修正；最高分且 >0 时选中战术 8。目标 +0x128 越低越容易被心理战术选中（[观察]；属性名称仍为推测）。"
        };

        // 7 个属性没有全部定名：确定/高置信的候选加「（推测）」，其余按顺序保留属性N。
        private static readonly string[] UnitAttrNames =
        {
            "属性1",
            "属性2",
            "当前兵力（推测）",
            "士气（推测）",
            "训练（推测）",
            "属性6",
            "属性7"
        };

        private static readonly string[] UnitPanelLabels =
        {
            "机动力", "侦察力", "袭步兵", "防步兵",
            "载油量", "探空力", "袭车辆", "防车辆",
            "载弹量", "反潜力", "袭飞机", "防飞机",
            "总射程", "生存力", "袭舰船", "防舰船",
            "隐蔽力", "杀伤力", "袭潜艇", "防潜艇"
        };

        private static readonly int[] UnitPanelOffsets =
        {
            0x58, 0x6C, 0x80, 0x94,
            0x5C, 0x70, 0x84, 0x98,
            0x60, 0x74, 0x88, 0x9C,
            0x64, 0x78, 0x8C, 0xA0,
            0x68, 0x7C, 0x90, 0xA4
        };

        private sealed class OptionItem
        {
            public string Title;
            public string Sub;
            public Brush Swatch;
            public BitmapSource Image;
            public Action Action;
        }

        private sealed class CellEdit
        {
            public int X;
            public int Y;
            public byte[] Old;
            public byte[] New;
        }

        private sealed class EditGroup
        {
            public readonly List<CellEdit> Edits = new List<CellEdit>();

            /// <summary>单位结构/字段编辑的整文件快照（Before/After 同时非空）。</summary>
            public byte[] BeforeAll;
            public byte[] AfterAll;
        }

        private MisFile _mis;
        private List<MisMissionInfo> _missions = new List<MisMissionInfo>();
        private MisMissionInfo _current;
        private MapTool _tool = MapTool.Select;
        private int _brushClass = 7;    // 森林
        private int _brushSize = 1;
        private int _selX = -1;
        private int _selY = -1;
        private double _zoom = 0.75;
        private GameMapAssets _gameAssets;
        private bool _gameView;

        private readonly Stack<EditGroup> _undo = new Stack<EditGroup>();
        private readonly Stack<EditGroup> _redo = new Stack<EditGroup>();
        private EditGroup _stroke;
        private bool _strokeTouchedHill;
        private int _lastTerrainAdjusted;
        private byte[] _brushBytes;
        private bool _brushFromSelection;
        private readonly DispatcherTimer _edgePanTimer;
        private Point _mapMouse;
        private bool _mapMouseInside;

        private int _selUnit = -1;
        private int _unitBrushTemplate = -1;
        private bool _unitBrushActive;
        private bool _unitDragging;
        private byte[] _unitDragBefore;
        private bool _unitDragMoved;
        private bool _suppressUnitUi;
        private readonly List<TextBox> _unitAttrBoxes = new List<TextBox>();
        private RenFile _ren;
        private MfmFile _mfm;
        private bool _mfmTried;
        private readonly Dictionary<string, Pa1File> _pa1Cache = new Dictionary<string, Pa1File>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, BitmapSource> _variantThumbs = new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);
        private ToolTip _unitTip;
        private int _unitTipUnit = -1;


        public bool ConfirmLeave(string action)
        {
            return LevelWrite.ConfirmDiscard(Window.GetWindow(this), _mis, action);
        }

        public LevelTerrainPage()
        {
            InitializeComponent();
            _edgePanTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(28) };
            _edgePanTimer.Tick += EdgePanTimer_Tick;
            Unloaded += delegate { _edgePanTimer.Stop(); };
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            bool control = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
            if (control && !(Keyboard.FocusedElement is TextBox))
            {
                if (e.Key == Key.Z)
                {
                    Undo();
                    e.Handled = true;
                    return;
                }
                if (e.Key == Key.Y)
                {
                    Redo();
                    e.Handled = true;
                    return;
                }
            }
            base.OnPreviewKeyDown(e);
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
            _selUnit = -1;
            _unitBrushActive = false;
            _ren = null;
            _mfm = null;
            _mfmTried = false;
            _pa1Cache.Clear();
            _variantThumbs.Clear();
            if (Shell != null && Shell.Game != null)
            {
                string renError;
                _ren = RenFile.Load(Shell.Game.UnitRenPath, out renError);
            }
            ResetHistory();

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
            SelectUnitAtCell(_selX, _selY);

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
            if (RandomMapButton != null) RandomMapButton.IsEnabled = true;
            if (TransitionButton != null) TransitionButton.IsEnabled = true;
            if (AutoTransitionCheck != null) AutoTransitionCheck.IsEnabled = true;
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
            if (RandomMapButton != null) RandomMapButton.IsEnabled = false;
            if (TransitionButton != null) TransitionButton.IsEnabled = false;
            if (AutoTransitionCheck != null) AutoTransitionCheck.IsEnabled = false;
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
            if (_mis == null) _selUnit = -1;
            else if (_selUnit >= _mis.UnitCount) _selUnit = (int)_mis.UnitCount - 1;
            UpdateDirty();
            UpdateInspector();
            UpdateHistogram();
            UpdateUnitEditor();
            if (Map != null) Map.InvalidateVisual();
            if (MiniMap != null) MiniMap.InvalidateVisual();
            if (Shell != null) Shell.RefreshStatus();
        }

        private void UpdateDirty()
        {
            int n = _mis != null
                ? (_mis.Bytes.Length != _mis.Original.Length ? _mis.ChangeCount : _mis.ChangedCellCount)
                : 0;
            DirtyText.Text = n > 0 ? "未保存 " + n + " 处" : string.Empty;
            bool has = _mis != null;
            // 勾选「写盘前自动过渡」时，即使当前没有改动也允许点写入：写盘前会自动跑过渡，
            // 过渡本身产生的改动再按正常流程确认/写盘。
            bool autoTransition = AutoTransitionCheck != null && AutoTransitionCheck.IsChecked == true;
            WriteButton.IsEnabled = has && (_mis.IsDirty || autoTransition);
            RevertButton.IsEnabled = has && _mis.IsDirty;
            ReloadButton.IsEnabled = has;
            if (UndoButton != null) UndoButton.IsEnabled = has && _undo.Count > 0;
            if (RedoButton != null) RedoButton.IsEnabled = has && _redo.Count > 0;
        }

        // ================= 地图交互 =================

        private void Map_CellClicked(object sender, CellEventArgs e)
        {
            if (_mis == null) return;
            CloseUnitHoverTip();

            if (_unitBrushActive)
            {
                AddUnitFromBrush(e.X, e.Y);
                SelectCell(e.X, e.Y);
                return;
            }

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
                _stroke = new EditGroup();
                PaintAt(e.X, e.Y);
                SelectCell(e.X, e.Y);
                return;
            }

            // 默认：只选中单元格，不刷写
            SelectCell(e.X, e.Y);
            SelectUnitAtCell(e.X, e.Y);
            if (_selUnit >= 0)
            {
                _unitDragging = true;
                _unitDragMoved = false;
                _unitDragBefore = _mis.Build();
                CloseUnitHoverTip();
            }
        }

        private void Map_CellDragged(object sender, CellEventArgs e)
        {
            if (_mis == null) return;
            if (_unitDragging)
            {
                if (_unitDragBefore == null || _selUnit < 0 || _selUnit >= _mis.UnitCount) return;
                if (_mis.HasUnitAt((uint)e.X, (uint)e.Y)) return;
                if (_mis.GetUnitX(_selUnit) == (uint)e.X && _mis.GetUnitY(_selUnit) == (uint)e.Y) return;
                _mis.SetUnitX(_selUnit, (uint)e.X);
                _mis.SetUnitY(_selUnit, (uint)e.Y);
                _unitDragMoved = true;
                SelectCell(e.X, e.Y);
                CloseUnitHoverTip();
                UpdateDirty();
                Map.InvalidateVisual();
                MiniMap.InvalidateVisual();
                return;
            }
            if (_unitBrushActive)
            {
                AddUnitFromBrush(e.X, e.Y);
                SelectCell(e.X, e.Y);
                return;
            }
            if (_tool != MapTool.Brush) return;
            if (_stroke == null) _stroke = new EditGroup();
            PaintAt(e.X, e.Y);
            SelectCell(e.X, e.Y);
        }

        private void Map_CellDragEnded(object sender, CellEventArgs e)
        {
            if (_unitDragging)
            {
                bool moved = _unitDragMoved;
                byte[] before = _unitDragBefore;
                _unitDragging = false;
                _unitDragMoved = false;
                _unitDragBefore = null;
                if (moved && before != null)
                {
                    PushUnitSnapshot(before);
                    AfterUnitEdit();
                }
                return;
            }
            if (_unitBrushActive) return;
            CommitStroke();
        }

        /// <summary>在当前格应用一次刷写（单格或 N×N），并把差异记入本次拖动组。</summary>
        private void PaintAt(int x, int y)
        {
            for (int dx = 0; dx < _brushSize; dx++)
            {
                for (int dy = 0; dy < _brushSize; dy++)
                {
                    int tx = x + dx;
                    int ty = y + dy;
                    if (tx < 0 || ty < 0 || tx >= _mis.W || ty >= _mis.H) continue;
                    byte[] before = ReadCell5(tx, ty);
                    bool changed = _brushBytes != null ? WriteCell5(tx, ty, _brushBytes) : ApplyBrush(tx, ty);
                    if (changed)
                    {
                        byte[] after = ReadCell5(tx, ty);
                        // 画上/擦掉丘陵后，山脚周围 2 格的地表需要跟着调整（提交拖动时统一做）
                        if (before[3] == TerrainFrames.CoverHill || after[3] == TerrainFrames.CoverHill)
                            _strokeTouchedHill = true;
                        if (_stroke != null)
                            _stroke.Edits.Add(new CellEdit { X = tx, Y = ty, Old = before, New = after });
                    }
                }
            }
            UpdateDirty();
            UpdateHistogram();
            if (Map != null) Map.InvalidateVisual();
            if (MiniMap != null) MiniMap.InvalidateVisual();
        }

        private void CommitStroke()
        {
            EditGroup group = _stroke;
            bool touchedHill = _strokeTouchedHill;
            _stroke = null;
            _strokeTouchedHill = false;

            // 刚画/擦过丘陵：把山脚周围 2 格（18 格范围）里的裸地/林地地表调成山体所在组，
            // 让山体画片落在同色地表上（并入同一次撤销，避免两段撤销）。
            if (touchedHill && _mis != null)
            {
                if (group == null) group = new EditGroup();
                int adjusted;
                TerrainTransition.Apply(_mis, out adjusted, delegate(int ex, int ey, byte[] b, byte[] a)
                {
                    group.Edits.Add(new CellEdit { X = ex, Y = ey, Old = b, New = a });
                });
                _lastTerrainAdjusted = adjusted;
            }

            if (group == null || group.Edits.Count == 0) return;
            _undo.Push(MergeCellEdits(group));
            _redo.Clear();
            UpdateDirty();
            UpdateHistogram();
            if (Map != null) Map.InvalidateVisual();
            if (MiniMap != null) MiniMap.InvalidateVisual();
        }

        /// <summary>
        /// 同一格可能在一笔里被记录两次（先刷写、后过渡调整）：合并成一条，
        /// Old 取第一次的旧值、New 取最后一次的新值；改回原样的条目丢弃，保证撤销语义正确。
        /// </summary>
        private EditGroup MergeCellEdits(EditGroup group)
        {
            if (group == null || group.Edits.Count < 2 || _mis == null) return group;
            int h = (int)_mis.H;
            var merged = new EditGroup { BeforeAll = group.BeforeAll, AfterAll = group.AfterAll };
            var index = new Dictionary<int, int>();
            foreach (CellEdit edit in group.Edits)
            {
                int key = edit.X * h + edit.Y;
                int pos;
                if (index.TryGetValue(key, out pos))
                {
                    merged.Edits[pos].New = edit.New;
                }
                else
                {
                    index[key] = merged.Edits.Count;
                    merged.Edits.Add(edit);
                }
            }
            var kept = new List<CellEdit>();
            foreach (CellEdit edit in merged.Edits)
            {
                if (!BytesEqual(edit.Old, edit.New)) kept.Add(edit);
            }
            merged.Edits.Clear();
            merged.Edits.AddRange(kept);
            return merged;
        }

        private static bool BytesEqual(byte[] a, byte[] b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>把一次单位结构/字段编辑记进同一套撤销栈（整文件快照）。</summary>
        private void PushUnitSnapshot(byte[] before)
        {
            if (_mis == null || before == null) return;
            byte[] after = _mis.Build();
            if (BytesEqual(before, after)) return;
            _undo.Push(new EditGroup { BeforeAll = before, AfterAll = after });
            _redo.Clear();
            UpdateDirty();
        }

        private byte[] ReadCell5(int x, int y)
        {
            var bytes = new byte[5];
            for (int i = 0; i < 5; i++) bytes[i] = _mis.GetCellByte(x, y, i);
            return bytes;
        }

        private bool WriteCell5(int x, int y, byte[] bytes)
        {
            bool changed = false;
            for (int i = 0; i < 5; i++) changed |= _mis.SetCellByte(x, y, i, bytes[i]);
            return changed;
        }

        private void PushSingleEdit(int x, int y, byte[] before)
        {
            if (_mis == null || x < 0 || y < 0) return;
            byte[] after = ReadCell5(x, y);
            bool differs = false;
            for (int i = 0; i < 5; i++) if (before[i] != after[i]) { differs = true; break; }
            if (!differs) return;
            var group = new EditGroup();
            group.Edits.Add(new CellEdit { X = x, Y = y, Old = before, New = after });
            _undo.Push(group);
            _redo.Clear();
            UpdateDirty();
        }

        private void ResetHistory()
        {
            _undo.Clear();
            _redo.Clear();
            _stroke = null;
            _strokeTouchedHill = false;
            UpdateDirty();
        }

        private void Undo_Click(object sender, RoutedEventArgs e) { Undo(); }
        private void Redo_Click(object sender, RoutedEventArgs e) { Redo(); }

        private void Undo()
        {
            if (_mis == null || _undo.Count == 0) return;
            EditGroup group = _undo.Pop();
            if (group.BeforeAll != null)
            {
                _mis.RestoreBytes(group.BeforeAll);
                _redo.Push(group);
                AfterHistoryApply();
                return;
            }
            for (int i = group.Edits.Count - 1; i >= 0; i--)
            {
                CellEdit edit = group.Edits[i];
                WriteCell5(edit.X, edit.Y, edit.Old);
            }
            _redo.Push(group);
            AfterHistoryApply();
        }

        private void Redo()
        {
            if (_mis == null || _redo.Count == 0) return;
            EditGroup group = _redo.Pop();
            if (group.AfterAll != null)
            {
                _mis.RestoreBytes(group.AfterAll);
                _undo.Push(group);
                AfterHistoryApply();
                return;
            }
            foreach (CellEdit edit in group.Edits) WriteCell5(edit.X, edit.Y, edit.New);
            _undo.Push(group);
            AfterHistoryApply();
        }

        private void AfterHistoryApply()
        {
            if (_mis == null)
            {
                _selUnit = -1;
                _unitBrushTemplate = -1;
            }
            else
            {
                if (_selUnit >= _mis.UnitCount) _selUnit = (int)_mis.UnitCount - 1;
                if (_unitBrushTemplate >= _mis.UnitCount) _unitBrushTemplate = _mis.UnitCount > 0 ? 0 : -1;
            }
            CloseUnitHoverTip();
            UpdateDirty();
            UpdateInspector();
            UpdateHistogram();
            UpdateUnitEditor();
            if (Map != null) Map.InvalidateVisual();
            if (MiniMap != null) MiniMap.InvalidateVisual();
            if (Shell != null) Shell.RefreshStatus();
        }

        private void Map_CellHovered(object sender, CellEventArgs e)
        {
            if (_mis == null) return;
            byte b1 = _mis.GetCellByte(e.X, e.Y, 1);
            byte b2 = _mis.GetCellByte(e.X, e.Y, 2);
            byte b3 = _mis.GetCellByte(e.X, e.Y, 3);
            CoordText.Text = string.Format("X {0} · Y {1}　{2}", e.X, e.Y, TerrainCatalog.RenderName(b1, b2, b3));
            ShowUnitHoverTip(e.X, e.Y);
        }

        private void ShowUnitHoverTip(int x, int y)
        {
            if (_mis == null || _unitDragging)
            {
                CloseUnitHoverTip();
                return;
            }
            int index = FindUnitAt(x, y);
            if (index < 0)
            {
                CloseUnitHoverTip();
                return;
            }
            if (index == _unitTipUnit && _unitTip != null && _unitTip.IsOpen) return;
            if (_unitTip == null)
            {
                _unitTip = new ToolTip
                {
                    Placement = PlacementMode.MousePoint,
                    StaysOpen = true,
                    HasDropShadow = false,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(0),
                    IsHitTestVisible = false,
                    HorizontalOffset = 18,
                    VerticalOffset = 18
                };
            }
            _unitTipUnit = index;
            _unitTip.Content = BuildUnitHoverContent(index);
            _unitTip.PlacementTarget = Map;
            _unitTip.IsOpen = true;
        }

        private void CloseUnitHoverTip()
        {
            _unitTipUnit = -1;
            if (_unitTip != null) _unitTip.IsOpen = false;
        }

        private FrameworkElement BuildUnitHoverContent(int index)
        {
            var border = new Border
            {
                Background = Ui.Brush("Brush.Surface2"),
                BorderBrush = Ui.Brush("Brush.LineStrong"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 8, 10, 9),
                MaxWidth = 430
            };
            var root = new StackPanel();
            int team = _mis.GetUnitTeam(index);
            string name = _mis.GetUnitName(index);
            if (string.IsNullOrEmpty(name)) name = "（自动命名）";
            int group = (int)_mis.GetUnitGroup(index);
            int type = (int)_mis.GetUnitType(index);
            int level = (int)_mis.GetUnitLevel(index);
            int variant = (int)_mis.GetUnitVariant(index);
            RenUnitInfo renUnit = FindRenUnit(group, type);
            var title = new TextBlock
            {
                Text = name + "　t" + team + " · " + TeamRoleLabel(team),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Ui.Brush("Brush.Text")
            };
            root.Children.Add(title);
            root.Children.Add(new TextBlock
            {
                Text = (renUnit != null ? renUnit.Group + " · " + renUnit.Name : "组 " + group + " / 编号 " + type + "（.ren 未匹配）") +
                       "　等级 " + level + " · 变体 " + variant,
                FontSize = 11,
                Foreground = Ui.Brush("Brush.Text3"),
                Margin = new Thickness(0, 3, 0, 7)
            });
            root.Children.Add(new Border
            {
                Height = 1,
                Background = Ui.Brush("Brush.LineSoft"),
                Margin = new Thickness(0, 0, 0, 7)
            });

            bool filled = renUnit != null && _ren != null && _ren.IsSlotFilled(renUnit.Index, level, variant);
            if (!filled)
            {
                root.Children.Add(new TextBlock
                {
                    Text = "该等级/变体没有有效 .ren 槽，暂无法显示 20 项数值。",
                    FontSize = 11,
                    Foreground = Ui.Brush("Brush.Text3"),
                    TextWrapping = TextWrapping.Wrap
                });
            }
            else
            {
                var grid = new Grid();
                for (int c = 0; c < 8; c++)
                {
                    grid.ColumnDefinitions.Add(new ColumnDefinition
                    {
                        Width = new GridLength(c % 2 == 0 ? 56 : 34)
                    });
                }
                for (int r = 0; r < 5; r++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                for (int i = 0; i < UnitPanelLabels.Length; i++)
                {
                    int row = i / 4;
                    int col = (i % 4) * 2;
                    int value = _ren.GetSlotField(renUnit.Index, level, variant, UnitPanelOffsets[i]);
                    var label = new TextBlock
                    {
                        Text = UnitPanelLabels[i],
                        FontSize = 11,
                        Foreground = Ui.Brush("Brush.Text3"),
                        Margin = new Thickness(0, 1, 4, 1)
                    };
                    var val = new TextBlock
                    {
                        Text = value.ToString(CultureInfo.InvariantCulture),
                        FontSize = 12,
                        FontFamily = Ui.Font("Font.Mono"),
                        Foreground = value < 0 ? Ui.Brush("Brush.WarnInk") : Ui.Brush("Brush.Text"),
                        TextAlignment = TextAlignment.Right,
                        Margin = new Thickness(0, 1, 8, 1)
                    };
                    Grid.SetRow(label, row);
                    Grid.SetColumn(label, col);
                    Grid.SetRow(val, row);
                    Grid.SetColumn(val, col + 1);
                    grid.Children.Add(label);
                    grid.Children.Add(val);
                }
                root.Children.Add(grid);
                root.Children.Add(new TextBlock
                {
                    Text = "REA：面板 20 项 ↔ .ren 槽 +0x58..+0xA4；袭/防目标域顺序 步兵/车辆/飞机/舰船/潜艇。",
                    FontSize = 10,
                    Foreground = Ui.Brush("Brush.Text3"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 6, 0, 0)
                });
            }
            border.Child = root;
            return border;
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
            _brushBytes = null;
            _brushFromSelection = false;
            if (Map != null) Map.Cursor = Cursors.Cross;
            UpdateTerrainBrushButton();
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

        private void ToolBrush_Click(object sender, RoutedEventArgs e) { SetTool(MapTool.Brush); }
        private void ToolPick_Click(object sender, RoutedEventArgs e) { SetTool(MapTool.Pick); }
        private void ToolSelect_Click(object sender, RoutedEventArgs e) { SetTool(MapTool.Select); }

        private void SetTool(MapTool tool)
        {
            _tool = tool;
            if (tool != MapTool.Brush)
            {
                _brushBytes = null;
                _brushFromSelection = false;
            }
            if (_unitBrushActive && tool != MapTool.Select)
            {
                _unitBrushActive = false;
                UpdateUnitEditor();
            }
            if (Map != null) Map.Cursor = (_unitBrushActive || tool == MapTool.Brush) ? Cursors.Cross : Cursors.Arrow;
            UpdateTerrainBrushButton();
        }

        private void TerrainBrushButton_Click(object sender, RoutedEventArgs e)
        {
            if (_tool == MapTool.Brush && _brushFromSelection)
            {
                SetTool(MapTool.Select);
                if (ToolSelect != null) ToolSelect.IsChecked = true;
                return;
            }
            if (_mis == null || _selX < 0 || _selY < 0)
            {
                TerrainBrushButtonText.Text = "地形刷：先点选一个单元格";
                return;
            }
            _brushBytes = ReadCell5(_selX, _selY);
            _brushFromSelection = true;
            _tool = MapTool.Brush;
            if (ToolBrush != null) ToolBrush.IsChecked = true;
            if (Map != null) Map.Cursor = Cursors.Cross;
            UpdateTerrainBrushButton();
        }

        private void UpdateTerrainBrushButton()
        {
            if (TerrainBrushButtonText == null) return;
            bool on = _tool == MapTool.Brush && _brushFromSelection;
            if (on)
                TerrainBrushButtonText.Text = "地形刷：开（点击/拖动刷写）";
            else if (_tool == MapTool.Brush)
                TerrainBrushButtonText.Text = "地形刷：关（工具栏笔刷已开）";
            else
                TerrainBrushButtonText.Text = "地形刷：关";
            TerrainBrushButtonText.Foreground = on ? Ui.Brush("Brush.PrimarySoftInk") : Ui.Brush("Brush.Text");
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
            if (zoom < 0.10) zoom = 0.10;
            if (zoom > 1.2) zoom = 1.2;
            double old = _zoom;
            _zoom = zoom;
            MapScale.ScaleX = _zoom;
            MapScale.ScaleY = _zoom;
            ZoomLabel.Content = (int)Math.Round(_zoom * 100) + "%";
            ZoomLabel.IsChecked = true;

            // 保持视口中心大致不跳：滚轮缩放时以当前可见区域中心为锚点。
            if (MapScroll != null && Math.Abs(old - zoom) > 0.0001)
            {
                MapScroll.UpdateLayout();
                double ratio = zoom / old;
                MapScroll.ScrollToHorizontalOffset(
                    (MapScroll.HorizontalOffset + MapScroll.ViewportWidth / 2) * ratio - MapScroll.ViewportWidth / 2);
                MapScroll.ScrollToVerticalOffset(
                    (MapScroll.VerticalOffset + MapScroll.ViewportHeight / 2) * ratio - MapScroll.ViewportHeight / 2);
            }
        }

        private void Map_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (_mis == null) return;
            SetZoom(_zoom + (e.Delta > 0 ? 0.1 : -0.1));
            e.Handled = true;
        }

        private void MapHost_MouseMove(object sender, MouseEventArgs e)
        {
            if (_mis == null || MapHost == null) return;
            _mapMouse = e.GetPosition(MapHost);
            _mapMouseInside = true;
            if (EdgeDirection().X == 0 && EdgeDirection().Y == 0)
            {
                _edgePanTimer.Stop();
                return;
            }
            if (!_edgePanTimer.IsEnabled) _edgePanTimer.Start();
        }

        private void MapHost_MouseLeave(object sender, MouseEventArgs e)
        {
            _mapMouseInside = false;
            _edgePanTimer.Stop();
            CloseUnitHoverTip();
        }

        private Point EdgeDirection()
        {
            if (!_mapMouseInside || MapHost == null) return new Point(0, 0);
            const double edge = 28;
            double x = 0, y = 0;
            if (_mapMouse.X < edge) x = -1;
            else if (_mapMouse.X > MapHost.ActualWidth - edge) x = 1;
            if (_mapMouse.Y < edge) y = -1;
            else if (_mapMouse.Y > MapHost.ActualHeight - edge) y = 1;
            return new Point(x, y);
        }

        private void EdgePanTimer_Tick(object sender, EventArgs e)
        {
            if (!_mapMouseInside || MapScroll == null) { _edgePanTimer.Stop(); return; }
            Point direction = EdgeDirection();
            if (direction.X == 0 && direction.Y == 0) { _edgePanTimer.Stop(); return; }
            const double step = 18;
            MapScroll.ScrollToHorizontalOffset(MapScroll.HorizontalOffset + direction.X * step);
            MapScroll.ScrollToVerticalOffset(MapScroll.VerticalOffset + direction.Y * step);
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

        // ================= 地形过渡处理 =================

        /// <summary>
        /// 「地形过渡」按钮：只重算整张图的 +2 边掩码与 +4 地物方向/季节帧（与随机地图生成器共用
        /// TerrainFrames/TerrainTransition），不重新生成地图、不改地形类型/城市/单位；
        /// 改动计入撤销栈与「未保存」。
        /// </summary>
        private void TransitionButton_Click(object sender, RoutedEventArgs e)
        {
            if (_mis == null) return;
            int changed = ApplyTerrainTransition();
            if (changed <= 0)
            {
                MessageBox.Show(Window.GetWindow(this),
                    "整张图已经处于自然过渡状态，没有需要更新的格。", "地形过渡",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            RefreshAll();
            MessageBox.Show(Window.GetWindow(this),
                string.Format("地形过渡完成：更新了 {0} 格。\n\n" +
                              "· 山脚地表调整：{1} 格（山脚周围 2 格内为裸地/林地的格子，改成山体所在组）；\n" +
                              "· 重算 +2 边掩码（海岸线、沙/雪/旱地接壤）与 +4 地物帧（河流/道路/桥朝向、森林季节组）；\n" +
                              "· 山体保留原有季节组；地物类型、道路/河流、城市、单位均未改动；\n" +
                              "· 已计入「未保存」改动，可用撤销 Ctrl+Z 回退。", changed, _lastTerrainAdjusted),
                "地形过渡", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void AutoTransitionCheck_Changed(object sender, RoutedEventArgs e)
        {
            // XAML 里 IsChecked="True" 会在 InitializeComponent 期间就触发 Checked，
            // 此时写盘条的控件还没创建，不能直接更新按钮状态。
            if (WriteButton == null || DirtyText == null) return;
            UpdateDirty();
        }

        /// <summary>执行地形过渡并把改动记入撤销栈；返回改动格数（0 = 已是自然过渡状态）。</summary>
        private int ApplyTerrainTransition()
        {
            if (_mis == null) return 0;
            var group = new EditGroup();
            int adjusted;
            int changed = TerrainTransition.Apply(_mis, out adjusted, delegate(int x, int y, byte[] before, byte[] after)
            {
                group.Edits.Add(new CellEdit { X = x, Y = y, Old = before, New = after });
            });
            _lastTerrainAdjusted = adjusted;
            if (group.Edits.Count > 0)
            {
                _undo.Push(group);
                _redo.Clear();
            }
            if (changed > 0)
            {
                UpdateDirty();
                UpdateHistogram();
                if (Map != null) Map.InvalidateVisual();
                if (MiniMap != null) MiniMap.InvalidateVisual();
                if (Shell != null) Shell.RefreshStatus();
            }
            return changed;
        }

        // ================= 随机地图（新建独立任务） =================

        /// <summary>
        /// 以当前任务为模板生成新的 Mission\&lt;名&gt;.mis：
        /// 只读当前任务；写盘只允许新建（已存在则拒绝）；成功后刷新任务列表并打开新任务。
        /// 当前任务的未保存改动在切换前按现有 IConfirmLeave 规则确认（不静默丢弃）。
        /// </summary>
        private void RandomMapButton_Click(object sender, RoutedEventArgs e)
        {
            if (_mis == null) return;
            if (Shell == null || Shell.Game == null)
            {
                MessageBox.Show(Window.GetWindow(this), "没有打开游戏目录，无法确定 Mission\\ 写盘位置。", "随机地图",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!ConfirmDiscardDirty("随机地图")) return;

            var dialog = new RandomMapDialog(_mis, Shell.Game, _current != null ? _current.FilePath : null)
            {
                Owner = Window.GetWindow(this)
            };
            if (dialog.ShowDialog() != true) return;

            // 覆盖当前关卡：文件路径不变，重新载入同一任务即可（写盘前已备份、已重读校验）。
            if (!string.IsNullOrEmpty(dialog.OverwrittenPath))
            {
                string reloadError;
                _missions = MisFile.ListMissions(Shell.Game, out reloadError);
                MisMissionInfo current = null;
                foreach (MisMissionInfo m in _missions)
                {
                    if (string.Equals(m.FilePath, dialog.OverwrittenPath, StringComparison.OrdinalIgnoreCase))
                    {
                        current = m;
                        break;
                    }
                }
                if (current != null) LoadMission(current);
                else _mis.Reload(out reloadError);

                MessageBox.Show(Window.GetWindow(this),
                    "已用随机地图覆盖当前关卡：\n\n" +
                    dialog.GeneratedTitle + "\n" + dialog.OverwrittenPath + "\n\n" +
                    (string.IsNullOrEmpty(dialog.OverwriteBackupPath)
                        ? "（原文件此前不存在，未生成备份）"
                        : "原文件已备份到：\n" + dialog.OverwriteBackupPath) + "\n\n" +
                    "城市/单位/摘要页签若还显示旧内容，请重新进入该页或点「重载」。\n" +
                    "胜负规则（引擎固定，本工具未修改）：所有敌对阵营“存活单位 0 且城市 0”才胜利；我方单位/城市都为 0 会判负。",
                    "随机地图", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string error;
            _missions = MisFile.ListMissions(Shell.Game, out error);
            MisMissionInfo info = null;
            foreach (MisMissionInfo m in _missions)
            {
                if (string.Equals(m.FilePath, dialog.GeneratedPath, StringComparison.OrdinalIgnoreCase))
                {
                    info = m;
                    break;
                }
            }
            if (info == null)
            {
                MessageBox.Show(Window.GetWindow(this),
                    "新任务已写入：" + dialog.GeneratedPath + "\n\n但任务列表刷新失败，请用「重载」或重新进入本页。",
                    "随机地图", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            LoadMission(info);
            MessageBox.Show(Window.GetWindow(this),
                "已生成并打开新任务：\n\n" +
                info.DisplayName + "\n" + dialog.GeneratedPath + "\n\n" +
                "当前旧任务没有被修改；新任务已出现在游戏「独立战场」列表中。\n\n" +
                "胜负规则（引擎固定，本工具未修改）：\n" +
                "· 所有敌对阵营“存活单位 0 且城市 0”才胜利；敌城必须处理；\n" +
                "· 我方单位/城市都为 0 会判负。",
                "随机地图", MessageBoxButton.OK, MessageBoxImage.Information);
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
            // +4 仅在 b3≥5 时参与渲染，但允许用户先填值（例如先设方向再选地物），因此不禁用输入。
            CoverFrameBox.IsEnabled = true;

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
            if (_mis == null || _selX < 0) return;
            byte[] before = ReadCell5(_selX, _selY);
            bool changed = false;
            changed |= _mis.SetCellByte(_selX, _selY, 1, (byte)value);
            if (value != 4)
            {
                changed |= _mis.SetCellByte(_selX, _selY, 2, 0);
            }
            if (changed) PushSingleEdit(_selX, _selY, before);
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
            if (_mis == null || _selX < 0) return;
            byte[] before = ReadCell5(_selX, _selY);
            bool changed = _mis.SetCellByte(_selX, _selY, 3, (byte)value);
            if (changed) PushSingleEdit(_selX, _selY, before);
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

        private void FrameBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (_mis == null || _selX < 0) return;
            int value;
            if (!int.TryParse(FrameBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) value = 0;
            int step = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift ? 5 : 1;
            value = Math.Max(0, Math.Min(63, value + (e.Delta > 0 ? step : -step)));
            FrameBox.Text = value.ToString(CultureInfo.InvariantCulture);
            ApplyFrame();
            e.Handled = true;
        }

        private void CoverFrameBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (_mis == null || _selX < 0) return;
            int value;
            if (!int.TryParse(CoverFrameBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) value = 0;
            int step = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift ? 5 : 1;
            value = Math.Max(0, Math.Min(15, value + (e.Delta > 0 ? step : -step)));
            CoverFrameBox.Text = value.ToString(CultureInfo.InvariantCulture);
            ApplyCoverFrame();
            e.Handled = true;
        }

        private void ApplyFrame()
        {
            if (_mis == null || _selX < 0) return;
            int v;
            if (!int.TryParse(FrameBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || v < 0 || v > 63)
            {
                UpdateInspector();
                return;
            }
            byte[] before = ReadCell5(_selX, _selY);
            bool changed = _mis.SetCellByte(_selX, _selY, 2, (byte)v);
            if (changed) PushSingleEdit(_selX, _selY, before);
            AfterCellEdit(changed);
        }

        private void ApplyCoverFrame()
        {
            if (_mis == null || _selX < 0) return;
            int v;
            if (!int.TryParse(CoverFrameBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || v < 0 || v > 15)
            {
                UpdateInspector();
                return;
            }
            byte[] before = ReadCell5(_selX, _selY);
            bool changed = _mis.SetCellByte(_selX, _selY, 4, (byte)v);
            if (changed) PushSingleEdit(_selX, _selY, before);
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

        // ================= 地图上的单位编辑 =================

        private int FindUnitAt(int x, int y)
        {
            if (_mis == null) return -1;
            for (int i = 0; i < _mis.UnitCount; i++)
            {
                if (_mis.GetUnitX(i) == (uint)x && _mis.GetUnitY(i) == (uint)y) return i;
            }
            return -1;
        }

        private void SelectUnitAtCell(int x, int y)
        {
            _selUnit = FindUnitAt(x, y);
            UpdateUnitEditor();
        }

        private void UpdateUnitEditor()
        {
            if (UnitBody == null) return;
            bool has = _mis != null && _selUnit >= 0 && _selUnit < _mis.UnitCount;
            bool canAdd = _mis != null && _mis.UnitCount > 0 && _selX >= 0 && _selY >= 0;
            UnitAddButton.IsEnabled = canAdd;
            UnitDeleteButton.IsEnabled = has;
            UnitBrushButton.IsEnabled = _mis != null && _mis.UnitCount > 0;
            UnitTypeButton.IsEnabled = has && _ren != null;
            UnitLevelButton.IsEnabled = has;
            UnitVariantButton.IsEnabled = has && _ren != null;
            UnitTeamButton.IsEnabled = has;
            if (!has)
            {
                UnitTypeText.Text = "—";
                UnitLevelText.Text = "—";
                UnitVariantText.Text = "—";
                UnitVariantImage.Source = null;
                UnitTeamText.Text = "—";
                UnitTeamHint.Text = _mis != null ? "我方 = 玩家阵营 t" + _mis.PlayerTeam + "（.mis +0x10C4）" : string.Empty;
            }

            if (!has)
            {
                UnitBody.Visibility = Visibility.Collapsed;
                UnitFlagsAllButton.IsEnabled = false;
                UnitFlagCountText.Text = "— / 8";
                if (_unitBrushActive)
                    UnitHint.Text = "单位刷已开启：点击/拖动地图格子新增；再点一次网格按钮退出。";
                else
                    UnitHint.Text = "先在地图上点选单位标记；选中空格可新增。";
                return;
            }

            _suppressUnitUi = true;
            try
            {
                UnitBody.Visibility = Visibility.Visible;
                UnitXBox.Text = _mis.GetUnitX(_selUnit).ToString(CultureInfo.InvariantCulture);
                UnitYBox.Text = _mis.GetUnitY(_selUnit).ToString(CultureInfo.InvariantCulture);
                int group = (int)_mis.GetUnitGroup(_selUnit);
                int type = (int)_mis.GetUnitType(_selUnit);
                RenUnitInfo renUnit = FindRenUnit(group, type);
                UnitTypeText.Text = renUnit != null
                    ? renUnit.Group + " · " + renUnit.Name
                    : "组 " + group + " / 编号 " + type + "（.ren 未匹配）";
                UnitTypeButton.IsEnabled = _ren != null;
                int level = (int)_mis.GetUnitLevel(_selUnit);
                int variant = (int)_mis.GetUnitVariant(_selUnit);
                UnitLevelText.Text = "等级 " + level;
                UnitLevelButton.IsEnabled = true;
                UnitVariantText.Text = "变体 " + variant;
                UnitVariantButton.IsEnabled = _ren != null;
                UnitVariantImage.Source = null;
                if (renUnit != null)
                {
                    bool filled = _ren.IsSlotFilled(renUnit.Index, level, variant);
                    string slotName = _ren.GetSlotName(renUnit.Index, level, variant);
                    UnitVariantText.Text = "变体 " + variant + (filled ? string.Empty : "（空）");
                    UnitVariantButton.ToolTip = filled && !string.IsNullOrEmpty(slotName) ? slotName : null;
                    if (filled) UnitVariantImage.Source = GetVariantThumb(renUnit.Index, level, variant);
                }
                int team = _mis.GetUnitTeam(_selUnit);
                UnitTeamText.Text = "t" + team + " · " + TeamRoleLabel(team);
                UnitTeamSwatch.Background = TeamBrush(team);
                UnitTeamHint.Text = "我方 = 玩家阵营 t" + _mis.PlayerTeam + "（.mis +0x10C4）";
                UnitNameBox.Text = _mis.GetUnitName(_selUnit);
                UnitCommanderBox.Text = _mis.GetUnitCommander(_selUnit);
                UnitHint.Text = string.Format("记录 {0} / {1}　0x{2:X}；修改后点「写入关卡」保存。",
                    _selUnit, _mis.UnitCount, _mis.UnitOffset(_selUnit));
                if (_unitBrushActive)
                    UnitHint.Text += "　单位刷开启中（再次点网格按钮关闭）。";

                EnsureUnitExtraControls();
                for (int i = 0; i < _unitAttrBoxes.Count; i++)
                    _unitAttrBoxes[i].Text = _mis.GetUnitAttribute(_selUnit, i).ToString(CultureInfo.InvariantCulture);
                for (int i = 0; i < 8; i++)
                {
                    CheckBox cb = UnitFlagGrid.Children[i] as CheckBox;
                    if (cb != null) cb.IsChecked = _mis.GetUnitFlag(_selUnit, i) != 0;
                }
                int flagCount = CountTacticFlags(_selUnit);
                UnitFlagCountText.Text = flagCount + " / 8";
                UnitFlagsAllText.Text = flagCount == 8 ? "全部清空" : "一键全选";
                UnitFlagsAllButton.IsEnabled = true;
            }
            finally
            {
                _suppressUnitUi = false;
            }
        }

        private void EnsureUnitExtraControls()
        {
            if (_unitAttrBoxes.Count == 0)
            {
                for (int slot = 0; slot < 7; slot++)
                {
                    int s = slot;
                    var cell = new StackPanel { Margin = new Thickness(0, 0, 6, 6) };
                    cell.Children.Add(new TextBlock
                    {
                        Text = UnitAttrNames[slot],
                        FontSize = 10,
                        Foreground = Ui.Brush("Brush.Text3"),
                        Margin = new Thickness(0, 0, 0, 3),
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    var box = new TextBox
                    {
                        Style = Ui.Style("Input.Text"),
                        TextAlignment = TextAlignment.Right,
                        ToolTip = UnitAttributeTooltip(slot)
                    };
                    box.LostFocus += delegate { ApplyUnitAttribute(s, box); };
                    box.KeyDown += delegate(object sender, KeyEventArgs e)
                    {
                        if (e.Key == Key.Enter) { ApplyUnitAttribute(s, box); Keyboard.ClearFocus(); }
                    };
                    cell.Children.Add(box);
                    _unitAttrBoxes.Add(box);
                    UnitAttrGrid.Children.Add(cell);
                }
            }
            if (UnitFlagGrid.Children.Count == 0)
            {
                for (int slot = 0; slot < 8; slot++)
                {
                    int s = slot;
                    var cb = new CheckBox
                    {
                        Style = Ui.Style("Check"),
                        Content = TacticFlagNames[slot],
                        Margin = new Thickness(0, 0, 2, 2),
                        ToolTip = "战术 " + TacticFlagNames[slot] + "（标志 " + (slot + 1) + "，对象 +0x" +
                                  (0x138 + slot * 4).ToString("X") + "）\n" + TacticFlagEffects[slot]
                    };
                    cb.Checked += delegate { ApplyUnitFlag(s, true); };
                    cb.Unchecked += delegate { ApplyUnitFlag(s, false); };
                    UnitFlagGrid.Children.Add(cb);
                }
            }
        }

        private static string UnitAttributeTooltip(int slot)
        {
            string candidate = string.Empty;
            if (slot == 2 || slot == 3 || slot == 4)
                candidate = "；处于对象 +0x124/+0x128/+0x12C 的 99 值段，图2 对应「当前兵力/士气/训练」候选（[推断]，逐项顺序待验证）";
            if (slot == 3) candidate += "；FUN_00402C60 心理战术评分读取此值：目标 +0x128 越低越容易被选为心理战术目标";
            if (slot == 4) candidate += "；FUN_00402C60 的战术 7 评分会减去此值（目标 +0x12C）";
            return UnitAttrNames[slot] + "（对象 +0x" + (0x11C + slot * 4).ToString("X") +
                   "，关卡记录 +0x" + (0x5C + slot * 4).ToString("X") + "）" + candidate +
                   "；未定名项保持原值（R8）";
        }

        private void UnitField_LostFocus(object sender, RoutedEventArgs e) { ApplyUnitField(sender as TextBox); }

        private void UnitField_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                ApplyUnitField(sender as TextBox);
                Keyboard.ClearFocus();
            }
        }

        private void ApplyUnitField(TextBox box)
        {
            if (_suppressUnitUi || _mis == null || _selUnit < 0 || _selUnit >= _mis.UnitCount || box == null) return;
            string tag = box.Tag as string ?? string.Empty;
            byte[] before = _mis.Build();
            bool changed = false;
            switch (tag)
            {
                case "x":
                case "y":
                {
                    uint v;
                    if (!uint.TryParse(box.Text.Trim(), out v) || v >= _mis.W) break;
                    if (tag == "x") { _mis.SetUnitX(_selUnit, v); changed = true; }
                    else { _mis.SetUnitY(_selUnit, v); changed = true; }
                    break;
                }
                case "group": changed = SetUnitNumber(box, _mis.SetUnitGroup, _mis.GetUnitGroup); break;
                case "name": _mis.SetUnitName(_selUnit, box.Text); changed = true; break;
                case "commander": _mis.SetUnitCommander(_selUnit, box.Text); changed = true; break;
            }
            if (changed)
            {
                PushUnitSnapshot(before);
                AfterUnitEdit();
            }
            else UpdateUnitEditor();
        }

        private bool SetUnitNumber(TextBox box, Action<int, uint> setter, Func<int, uint> getter)
        {
            uint v;
            if (!uint.TryParse(box.Text.Trim(), out v)) return false;
            setter(_selUnit, v);
            return getter(_selUnit) == v;
        }

        private void ApplyUnitAttribute(int slot, TextBox box)
        {
            if (_suppressUnitUi || _mis == null || _selUnit < 0) return;
            uint v;
            if (!uint.TryParse(box.Text.Trim(), out v)) return;
            byte[] before = _mis.Build();
            _mis.SetUnitAttribute(_selUnit, slot, v);
            PushUnitSnapshot(before);
            AfterUnitEdit();
        }

        private void ApplyUnitFlag(int slot, bool on)
        {
            if (_suppressUnitUi || _mis == null || _selUnit < 0) return;
            byte[] before = _mis.Build();
            _mis.SetUnitFlag(_selUnit, slot, on ? 1u : 0u);
            PushUnitSnapshot(before);
            AfterUnitEdit();
        }

        private void AfterUnitEdit()
        {
            CloseUnitHoverTip();
            if (Map != null) Map.InvalidateVisual();
            if (MiniMap != null) MiniMap.InvalidateVisual();
            UpdateDirty();
            UpdateUnitEditor();
            if (Shell != null) Shell.RefreshStatus();
        }

        private RenUnitInfo FindRenUnit(int group, int type)
        {
            if (_ren == null) return null;
            foreach (RenUnitInfo unit in _ren.Units)
            {
                if (unit.GroupIndex == group && unit.UnitIndexInGroup == type) return unit;
            }
            return null;
        }

        private void UnitType_Click(object sender, RoutedEventArgs e)
        {
            if (_mis == null || _selUnit < 0 || _selUnit >= _mis.UnitCount || _ren == null) return;
            int index = _selUnit;
            var items = new List<OptionItem>();
            foreach (RenUnitInfo unit in _ren.Units)
            {
                RenUnitInfo target = unit;
                items.Add(new OptionItem
                {
                    Title = target.Group + " · " + target.Name,
                    Sub = "组 " + target.GroupIndex + " / 编号 " + target.UnitIndexInGroup,
                    Swatch = Ui.Brush("Brush.Text3"),
                    Action = delegate
                    {
                        if (_mis == null || index < 0 || index >= _mis.UnitCount) return;
                        byte[] before = _mis.Build();
                        _mis.SetUnitGroup(index, (uint)target.GroupIndex);
                        _mis.SetUnitType(index, (uint)target.UnitIndexInGroup);
                        NormalizeSlotForUnit(index);
                        PushUnitSnapshot(before);
                        if (_selUnit == index) AfterUnitEdit();
                    }
                });
            }
            ShowOptions(UnitTypeButton, items, 280);
        }

        private List<int> ValidVariants(int unitIndex, int level)
        {
            var list = new List<int>();
            if (_ren == null) return list;
            // 游戏只读取变体列 0..4；5..7 是 .ren 备用列，不作为可选变体。
            for (int v = 0; v < 5; v++)
            {
                if (_ren.IsSlotFilled(unitIndex, level, v)) list.Add(v);
            }
            return list;
        }

        private void NormalizeSlotForUnit(int index)
        {
            if (_mis == null || _ren == null || index < 0 || index >= _mis.UnitCount) return;
            RenUnitInfo unit = FindRenUnit((int)_mis.GetUnitGroup(index), (int)_mis.GetUnitType(index));
            if (unit == null) return;
            int level = (int)_mis.GetUnitLevel(index);
            int variant = (int)_mis.GetUnitVariant(index);
            List<int> variants = ValidVariants(unit.Index, level);
            if (variants.Count > 0)
            {
                if (!variants.Contains(variant)) _mis.SetUnitVariant(index, (uint)variants[0]);
                return;
            }
            for (int lv = 1; lv <= RenFile.LevelCount; lv++)
            {
                variants = ValidVariants(unit.Index, lv);
                if (variants.Count == 0) continue;
                _mis.SetUnitLevel(index, (uint)lv);
                _mis.SetUnitVariant(index, (uint)variants[0]);
                return;
            }
        }

        private void UnitLevel_Click(object sender, RoutedEventArgs e)
        {
            if (_mis == null || _selUnit < 0 || _selUnit >= _mis.UnitCount) return;
            int index = _selUnit;
            RenUnitInfo unit = FindRenUnit((int)_mis.GetUnitGroup(index), (int)_mis.GetUnitType(index));
            var items = new List<OptionItem>();
            int current = (int)_mis.GetUnitLevel(index);
            for (int lv = 1; lv <= RenFile.LevelCount; lv++)
            {
                int level = lv;
                int filled = unit != null ? ValidVariants(unit.Index, level).Count : 0;
                items.Add(new OptionItem
                {
                    Title = "等级 " + level + (level == current ? "　✓" : string.Empty),
                    Sub = unit == null ? null : (filled > 0 ? "有效变体 " + filled + " 个" : "无有效变体"),
                    Swatch = level == current ? Ui.Brush("Brush.Primary") : Ui.Brush("Brush.Text3"),
                    Action = delegate
                    {
                        if (_mis == null || index < 0 || index >= _mis.UnitCount) return;
                        byte[] before = _mis.Build();
                        _mis.SetUnitLevel(index, (uint)level);
                        RenUnitInfo target = FindRenUnit((int)_mis.GetUnitGroup(index), (int)_mis.GetUnitType(index));
                        if (target != null)
                        {
                            List<int> variants = ValidVariants(target.Index, level);
                            if (variants.Count > 0 && !variants.Contains((int)_mis.GetUnitVariant(index)))
                                _mis.SetUnitVariant(index, (uint)variants[0]);
                        }
                        PushUnitSnapshot(before);
                        if (_selUnit == index) AfterUnitEdit();
                    }
                });
            }
            ShowOptions(UnitLevelButton, items, 280);
        }

        private void UnitVariant_Click(object sender, RoutedEventArgs e)
        {
            if (_mis == null || _selUnit < 0 || _selUnit >= _mis.UnitCount || _ren == null) return;
            int index = _selUnit;
            RenUnitInfo unit = FindRenUnit((int)_mis.GetUnitGroup(index), (int)_mis.GetUnitType(index));
            if (unit == null) return;
            int level = (int)_mis.GetUnitLevel(index);
            List<int> variants = ValidVariants(unit.Index, level);
            if (variants.Count == 0)
            {
                MessageBox.Show(Window.GetWindow(this), "该单位在等级 " + level + " 没有有效变体（空槽）。", "变体",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            int current = (int)_mis.GetUnitVariant(index);
            var items = new List<OptionItem>();
            foreach (int v in variants)
            {
                int variant = v;
                string slotName = _ren.GetSlotName(unit.Index, level, variant);
                items.Add(new OptionItem
                {
                    Title = "变体 " + variant + (variant == current ? "　✓" : string.Empty) +
                            (string.IsNullOrEmpty(slotName) ? string.Empty : " · " + slotName),
                    Sub = "槽 +0x" + _ren.SlotOffset(unit.Index, level, variant).ToString("X"),
                    Image = GetVariantThumb(unit.Index, level, variant),
                    Action = delegate
                    {
                        if (_mis == null || index < 0 || index >= _mis.UnitCount) return;
                        byte[] before = _mis.Build();
                        _mis.SetUnitVariant(index, (uint)variant);
                        PushUnitSnapshot(before);
                        if (_selUnit == index) AfterUnitEdit();
                    }
                });
            }
            ShowOptions(UnitVariantButton, items, 360);
        }

        private void EnsureMfm()
        {
            if (_mfmTried) return;
            _mfmTried = true;
            if (Shell == null || Shell.Game == null) return;
            string error;
            _mfm = MfmFile.Open(Shell.Game.MfmPath, out error);
        }

        private MfmEntry FindMfmEntry(string name)
        {
            if (_mfm == null || string.IsNullOrEmpty(name)) return null;
            foreach (MfmEntry entry in _mfm.Entries)
            {
                if (entry.Path.EndsWith("/" + name, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase))
                    return entry;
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

        private BitmapSource GetVariantThumb(int unitIndex, int level, int variant)
        {
            string key = unitIndex + "|" + level + "|" + variant;
            BitmapSource cached;
            if (_variantThumbs.TryGetValue(key, out cached)) return cached;
            if (_ren == null || !_ren.IsSlotFilled(unitIndex, level, variant)) return null;
            string pic = _ren.GetSlotPicPath(unitIndex, level, variant);
            string anim = _ren.GetSlotAnimPath(unitIndex, level, variant);
            string assetName = FileNameOf(string.IsNullOrEmpty(pic) ? anim : pic, ".pa1");
            EnsureMfm();
            MfmEntry entry = FindMfmEntry(assetName);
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
            if (bmp != null) bmp.Freeze();
            _variantThumbs[key] = bmp;
            return bmp;
        }

        private void UnitTeam_Click(object sender, RoutedEventArgs e)
        {
            if (_mis == null || _selUnit < 0 || _selUnit >= _mis.UnitCount) return;
            int index = _selUnit;
            int player = (int)_mis.PlayerTeam;
            int current = _mis.GetUnitTeam(index);
            var items = new List<OptionItem>();
            for (int t = 0; t <= 6; t++)
            {
                int team = t;
                uint rel = _mis.GetRelation(team, player);
                string role = team == player ? "我方" : (rel != 0 ? "友军" : "敌军");
                items.Add(new OptionItem
                {
                    Title = "t" + team + " · " + role + (team == current ? "　✓" : string.Empty),
                    Sub = "与玩家 t" + player + " 的关系 rel[" + team + "][" + player + "] = " + rel,
                    Swatch = TeamBrush(team),
                    Action = delegate
                    {
                        if (_mis == null || index < 0 || index >= _mis.UnitCount) return;
                        if (_mis.GetUnitTeam(index) == (byte)team) return;
                        byte[] before = _mis.Build();
                        _mis.SetUnitTeam(index, (byte)team);
                        PushUnitSnapshot(before);
                        if (_selUnit == index) AfterUnitEdit();
                    }
                });
            }
            ShowOptions(UnitTeamButton, items, 320);
        }

        private string TeamRoleLabel(int team)
        {
            if (_mis == null) return string.Empty;
            int player = (int)_mis.PlayerTeam;
            if (team == player) return "我方";
            return _mis.GetRelation(team, player) != 0 ? "友军" : "敌军";
        }

        private int CountTacticFlags(int index)
        {
            int n = 0;
            for (int i = 0; i < 8; i++) if (_mis.GetUnitFlag(index, i) != 0) n++;
            return n;
        }

        private void UnitFlagsAll_Click(object sender, RoutedEventArgs e)
        {
            if (_mis == null || _selUnit < 0 || _selUnit >= _mis.UnitCount) return;
            byte[] before = _mis.Build();
            bool clear = CountTacticFlags(_selUnit) == 8;
            for (int i = 0; i < 8; i++) _mis.SetUnitFlag(_selUnit, i, clear ? 0u : 1u);
            PushUnitSnapshot(before);
            AfterUnitEdit();
        }

        private void UnitAdd_Click(object sender, RoutedEventArgs e)
        {
            if (_mis == null || _mis.UnitCount == 0 || _selX < 0) return;
            int template = _selUnit >= 0 ? _selUnit : 0;
            int x = _selX, y = _selY;
            if (_mis.HasUnitAt((uint)x, (uint)y) && !UnitFindFreeCell(x, y, out x, out y)) return;
            byte[] before = _mis.Build();
            int index = _mis.AddUnitFromTemplate(template, (uint)x, (uint)y, true);
            if (index < 0) return;
            PushUnitSnapshot(before);
            _selUnit = index;
            SelectCell(x, y);
            AfterUnitEdit();
        }

        private void UnitDelete_Click(object sender, RoutedEventArgs e)
        {
            if (_mis == null || _selUnit < 0 || _selUnit >= _mis.UnitCount) return;
            string name = _mis.GetUnitName(_selUnit);
            if (string.IsNullOrEmpty(name)) name = "记录 " + _selUnit;
            MessageBoxResult r = MessageBox.Show(Window.GetWindow(this),
                "删除单位「" + name + "」？\n\n单位表会缩短 0x118 字节；写入前会备份原文件。",
                "删除单位", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (r != MessageBoxResult.Yes) return;
            byte[] before = _mis.Build();
            if (!_mis.RemoveUnit(_selUnit)) return;
            PushUnitSnapshot(before);
            _selUnit = -1;
            AfterUnitEdit();
        }

        private void UnitBrushToggle_Click(object sender, RoutedEventArgs e)
        {
            if (_mis == null || _mis.UnitCount == 0) return;
            if (_unitBrushActive)
            {
                _unitBrushActive = false;
                if (Map != null) Map.Cursor = Cursors.Arrow;
                UpdateUnitEditor();
                return;
            }
            _unitBrushTemplate = _selUnit >= 0 ? _selUnit : 0;
            _unitBrushActive = true;
            _tool = MapTool.Select;
            if (ToolSelect != null) ToolSelect.IsChecked = true;
            if (Map != null) Map.Cursor = Cursors.Cross;
            UpdateUnitEditor();
        }

        private void AddUnitFromBrush(int x, int y)
        {
            if (_mis == null || !_unitBrushActive || _unitBrushTemplate < 0) return;
            if (x < 0 || y < 0 || x >= _mis.W || y >= _mis.H) return;
            if (_mis.HasUnitAt((uint)x, (uint)y)) return;
            byte[] before = _mis.Build();
            int index = _mis.AddUnitFromTemplate(_unitBrushTemplate, (uint)x, (uint)y, true);
            if (index < 0) return;
            PushUnitSnapshot(before);
            AfterUnitEdit();
        }

        private bool UnitFindFreeCell(int sx, int sy, out int fx, out int fy)
        {
            fx = 0;
            fy = 0;
            if (_mis == null) return false;
            int w = (int)_mis.W, h = (int)_mis.H;
            int max = Math.Max(w, h);
            for (int r = 0; r <= max; r++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                        int x = sx + dx, y = sy + dy;
                        if (x < 0 || y < 0 || x >= w || y >= h) continue;
                        if (_mis.HasUnitAt((uint)x, (uint)y)) continue;
                        fx = x;
                        fy = y;
                        return true;
                    }
                }
            }
            return false;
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
            ResetHistory();
            SelectCell(_selX, _selY);
            RefreshAll();
        }

        private void RestoreBackup_Click(object sender, RoutedEventArgs e)
        {
            if (_mis == null || Shell == null || Shell.Game == null) return;
            string backupDir = Path.Combine(Shell.Game.RootPath, "backup");
            if (!Directory.Exists(backupDir))
            {
                MessageBox.Show(Window.GetWindow(this), "游戏根目录的 backup\\ 文件夹不存在。", "备份恢复",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string name = Path.GetFileName(_mis.FilePath);
            string[] files = Directory.GetFiles(backupDir, name + ".*.bak", SearchOption.TopDirectoryOnly);
            if (files.Length == 0)
            {
                MessageBox.Show(Window.GetWindow(this), "backup\\ 中没有 " + name + " 的备份。", "备份恢复",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            Array.Sort(files, delegate(string a, string b)
            {
                return File.GetLastWriteTime(b).CompareTo(File.GetLastWriteTime(a));
            });
            var items = new List<OptionItem>();
            foreach (string file in files)
            {
                string captured = file;
                items.Add(new OptionItem
                {
                    Title = Path.GetFileName(captured),
                    Sub = FormatUtil.Size(new FileInfo(captured).Length) + " · " +
                          File.GetLastWriteTime(captured).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture),
                    Swatch = Ui.Brush("Brush.Text3"),
                    Action = delegate { RestoreBackupFile(captured); }
                });
            }
            ShowOptions(RestoreBackupButton, items, 380);
        }

        private void RestoreBackupFile(string backupPath)
        {
            if (_mis == null || Shell == null || Shell.Game == null) return;
            MessageBoxResult r = MessageBox.Show(Window.GetWindow(this),
                "从备份恢复 " + Path.GetFileName(_mis.FilePath) + "？\n\n备份：" + Path.GetFileName(backupPath) +
                "\n当前文件会先被备份，再整体替换为所选备份内容；恢复后自动重读。",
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
            WriteOutcome outcome = FileIo.WriteAtomic(Shell.Game.RootPath, _mis.FilePath, bytes,
                delegate(string tmp) { return File.ReadAllBytes(tmp).SequenceEqual(bytes); });
            if (!outcome.Ok)
            {
                MessageBox.Show(Window.GetWindow(this), "恢复失败：" + outcome.Message + "\n\n原文件未被改动。", "备份恢复",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            string reloadError;
            _mis.Reload(out reloadError);
            _selUnit = -1;
            ResetHistory();
            RefreshAll();
            MessageBox.Show(Window.GetWindow(this),
                "已从备份恢复。\n\n恢复前文件备份：" + (outcome.BackupPath ?? "(未生成)") +
                "\n已重读并重新载入。", "备份恢复", MessageBoxButton.OK, MessageBoxImage.Information);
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
            ResetHistory();
            SelectCell(_selX, _selY);
            RefreshAll();
        }

        private void Write_Click(object sender, RoutedEventArgs e)
        {
            if (_mis == null) return;
            if (Shell == null || Shell.Game == null)
            {
                MessageBox.Show(Window.GetWindow(this), "没有打开游戏目录，无法确定备份位置。", "写入关卡",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 勾选「写盘前自动过渡」：先按当前地图内容重算接壤过渡帧，再走正常写盘流程。
            int autoTransitioned = 0;
            if (AutoTransitionCheck != null && AutoTransitionCheck.IsChecked == true)
            {
                autoTransitioned = ApplyTerrainTransition();
                if (autoTransitioned > 0) RefreshAll();
            }
            if (!_mis.IsDirty)
            {
                MessageBox.Show(Window.GetWindow(this),
                    autoTransitioned > 0
                        ? "已自动执行地形过渡（更新 " + autoTransitioned + " 格），但当前没有需要写入的改动。"
                        : "当前没有需要写入的改动。",
                    "写入关卡", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string gameRoot = Shell.Game.RootPath;
            int changed = _mis.ChangedCellCount;
            string name = Path.GetFileName(_mis.FilePath);
            string transitionLine = autoTransitioned > 0
                ? "写盘前自动地形过渡：更新 " + autoTransitioned + " 格（山脚地表调整 " + _lastTerrainAdjusted + " 格）\n"
                : string.Empty;
            string message = string.Format(
                "即将写入 {0}\n\n" +
                "改动：{1} 处（按格计，共 {2} 格）\n" +
                "{3}" +
                "备份：{4}\\backup\\{0}.<时间戳>.bak\n" +
                "流程：干跑统计 → 备份 → 写临时文件 → 原子替换 → 重读校验；\n" +
                "任何一步失败都不会改动原文件。\n\n继续写入？",
                name, changed, _mis.CellCount, transitionLine, gameRoot);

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
            ResetHistory();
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
                if (captured.Image != null)
                {
                    content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
                    var thumbBox = new Border
                    {
                        Width = 38,
                        Height = 28,
                        CornerRadius = new CornerRadius(3),
                        Background = Ui.Brush("Brush.ShotBg"),
                        ClipToBounds = true,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    var image = new Image { Source = captured.Image, Stretch = Stretch.Uniform };
                    RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
                    thumbBox.Child = image;
                    content.Children.Add(thumbBox);
                }
                else
                {
                    content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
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
                }
                content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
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

        private Brush TeamBrush(int team)
        {
            if (_mis != null)
            {
                int player = (int)_mis.PlayerTeam;
                if (player >= 0 && player <= 6 && team == player) return Ui.Brush("Brush.Team0");
                if (player >= 0 && player <= 6 && team >= 0 && team <= 6 &&
                    _mis.GetRelation(team, player) == 0)
                    return Ui.Brush("Brush.Team1");
            }
            if (team >= 0 && team <= 6) return Ui.Brush("Brush.Team" + team);
            return Ui.Brush("Brush.TeamNeutral");
        }
    }
}