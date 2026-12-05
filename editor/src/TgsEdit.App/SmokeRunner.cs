using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TgsEdit.App.Views;
using TgsEdit.Core;

namespace TgsEdit.App
{
    /// <summary>
    /// 无人值守自检（每阶段都要能跑）：
    /// <code>
    /// TgsEdit.exe --smoke [--game &lt;游戏目录&gt;] [--out &lt;输出目录&gt;]
    /// </code>
    /// 做的事：建 1440×900 外壳 → 逐页导航并离屏渲染 PNG（RenderTargetBitmap，不抓屏）
    /// → 校验整窗高度/状态栏贴底/主题对比度/最小点击区 → 写 smoke.log → 退出码 0/1。
    /// </summary>
    public static class SmokeRunner
    {
        /// <summary>导航顺序与编辑器UI开发说明.md §2 的 12 个可导航页面一致（写入确认是模态框，单独自检）。</summary>
        private static readonly string[][] Pages =
        {
            new[] { "start", "开始" },
            new[] { "game-folder", "游戏目录" },
            new[] { "units", "单位数值" },
            new[] { "image-assets", "图像资源" },
            new[] { "level-terrain", "关卡 · 地形" },
            new[] { "level-cities", "关卡 · 城市" },
            new[] { "level-units", "关卡 · 单位" },
            new[] { "level-brief", "摘要与文本" },
            new[] { "save", "存档 · 头部与资金" },
            new[] { "save-cities", "存档 · 城市" },
            new[] { "data1-mfm", "data1.mfm" },
            new[] { "settings", "偏好设置" },
            new[] { "about", "关于" }
        };

        public static bool IsSmoke(string[] args)
        {
            if (args == null) return false;
            foreach (string a in args)
            {
                if (string.Equals(a, "--smoke", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public static int Run(string[] args)
        {
            string gameDir = GetArg(args, "--game");
            string outArg = GetArg(args, "--out");
            string outDir = string.IsNullOrEmpty(outArg) ? DefaultOutputDir() : Path.GetFullPath(outArg);
            string logPath = Path.Combine(outDir, "smoke.log");

            var sb = new StringBuilder();
            var errors = new List<string>();
            ShellWindow window = null;

            try
            {
                if (!string.IsNullOrEmpty(gameDir))
                {
                    App.Settings.LastGameDir = gameDir;
                    string probeError;
                    if (TgsEdit.Core.GameLocator.Probe(gameDir, out probeError) == null)
                        errors.Add("--game 目录无法识别：" + (probeError ?? gameDir));
                }

                window = new ShellWindow
                {
                    Width = 1440,
                    Height = 900,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000,
                    ShowInTaskbar = false
                };
                window.Show();
                Pump();

                double w = window.ActualWidth;
                double h = window.ActualHeight;
                sb.AppendLine("window = " + w + "x" + h + " (design 1440x900)");
                if (Math.Abs(w - 1440) > 0.5) errors.Add("窗口宽不是 1440：" + w);
                if (Math.Abs(h - 900) > 0.5) errors.Add("窗口高不是 900：" + h);

                CheckStatusBar(window, sb, errors);
                CheckTheme(sb, errors);
                if (window.Icon == null)
                    errors.Add("窗口图标未加载（Assets/TgsEdit.ico）");
                else
                    sb.AppendLine("window icon OK : " + window.Icon.Width + "x" + window.Icon.Height);

                string pickerError;
                if (!Services.FolderPicker.SelfTest(out pickerError))
                    errors.Add("现代文件夹选择器自检失败：" + pickerError);
                else
                    sb.AppendLine("folder picker OK : IFileOpenDialog");

                Directory.CreateDirectory(outDir);

                foreach (string[] page in Pages)
                {
                    string key = page[0];
                    string title = page[1];
                    try
                    {
                        window.ViewModel.NavigateTo(key);
                        Pump();
                        window.UpdateLayout();

                        int pw = (int)Math.Round(window.ActualWidth);
                        int ph = (int)Math.Round(window.ActualHeight);
                        if (pw <= 0 || ph <= 0) throw new InvalidOperationException("尺寸非法：" + pw + "x" + ph);

                        var rtb = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);
                        rtb.Render(window);
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(rtb));

                        string png = Path.Combine(outDir, "smoke-" + key + ".png");
                        using (var fs = new FileStream(png, FileMode.Create, FileAccess.Write))
                        {
                            encoder.Save(fs);
                        }

                        // 状态栏在切页后必须仍贴底（设计验收 §9：状态栏贴底）
                        var status = window.FindName("StatusBar") as FrameworkElement;
                        if (status != null)
                        {
                            Point bottom = status.TranslatePoint(new Point(0, status.ActualHeight), window);
                            if (Math.Abs(bottom.Y - h) > 0.5)
                                errors.Add("页面 " + key + " 状态栏未贴底：bottom=" + bottom.Y + " / window=" + h);
                        }

                        sb.AppendLine("page OK : " + key + "  " + title + "  → " + Path.GetFileName(png));
                    }
                    catch (Exception ex)
                    {
                        errors.Add("页面 " + key + " 失败：" + Describe(ex));
                    }
                }

                // 单位检查器雷达图：滚到检查器底部，确认两张雷达图能真实渲染并留档。
                try
                {
                    window.ViewModel.NavigateTo("units");
                    Pump();
                    window.UpdateLayout();
                    var radar = FindByName(window, "GameRadar");
                    var scroller = radar != null ? FindAncestor<System.Windows.Controls.ScrollViewer>(radar) : null;
                    if (radar == null)
                    {
                        errors.Add("单位页未找到雷达图 GameRadar");
                    }
                    else
                    {
                        if (scroller != null) scroller.ScrollToEnd();
                        Pump();
                        window.UpdateLayout();
                        var rtb = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight,
                            96, 96, PixelFormats.Pbgra32);
                        rtb.Render(window);
                        var enc = new PngBitmapEncoder();
                        enc.Frames.Add(BitmapFrame.Create(rtb));
                        string rp = Path.Combine(outDir, "smoke-units-radar.png");
                        using (var fs = new FileStream(rp, FileMode.Create, FileAccess.Write)) enc.Save(fs);
                        sb.AppendLine("page OK : units-radar  单位能力/地形雷达  → " + Path.GetFileName(rp));
                    }
                }
                catch (Exception ex)
                {
                    errors.Add("单位雷达图渲染失败：" + Describe(ex));
                }

                // 地形页交互：默认点击只选中、地形刷/撤销/重做、滚轮缩放后的滚动范围。
                try
                {
                    window.ViewModel.NavigateTo("level-terrain");
                    Pump();
                    window.UpdateLayout();
                    var page = window.ViewModel.CurrentPage as LevelTerrainPage;
                    var map = FindByName(window, "Map") as Controls.HexMapView;
                    var toolSelect = FindByName(window, "ToolSelect") as RadioButton;
                    var brushButton = FindByName(window, "TerrainBrushButton") as Button;
                    var undoButton = FindByName(window, "UndoButton") as Button;
                    var redoButton = FindByName(window, "RedoButton") as Button;
                    var mapScroll = FindByName(window, "MapScroll") as ScrollViewer;
                    var zoomLabel = FindByName(window, "ZoomLabel") as RadioButton;
                    if (page == null || map == null || brushButton == null || undoButton == null || redoButton == null || mapScroll == null)
                    {
                        errors.Add("地形页交互检查缺少控件");
                    }
                    else
                    {
                        MethodInfo click = typeof(LevelTerrainPage).GetMethod("Map_CellClicked", BindingFlags.Instance | BindingFlags.NonPublic);
                        MethodInfo dragEnd = typeof(LevelTerrainPage).GetMethod("Map_CellDragEnded", BindingFlags.Instance | BindingFlags.NonPublic);
                        MethodInfo undo = typeof(LevelTerrainPage).GetMethod("Undo_Click", BindingFlags.Instance | BindingFlags.NonPublic);
                        MethodInfo redo = typeof(LevelTerrainPage).GetMethod("Redo_Click", BindingFlags.Instance | BindingFlags.NonPublic);
                        MethodInfo brush = typeof(LevelTerrainPage).GetMethod("TerrainBrushButton_Click", BindingFlags.Instance | BindingFlags.NonPublic);
                        MethodInfo zoom = typeof(LevelTerrainPage).GetMethod("SetZoom", BindingFlags.Instance | BindingFlags.NonPublic);

                        if (toolSelect == null || toolSelect.IsChecked != true)
                            errors.Add("地形页默认工具不是「选择」");
                        click.Invoke(page, new object[] { map, new Controls.CellEventArgs(6, 6) });
                        if (undoButton.IsEnabled || page.StatusRight != "未修改")
                            errors.Add("默认点击地图不应产生刷写/撤销记录");

                        brush.Invoke(page, new object[] { brushButton, new RoutedEventArgs() });
                        click.Invoke(page, new object[] { map, new Controls.CellEventArgs(0, 0) });
                        dragEnd.Invoke(page, new object[] { map, new Controls.CellEventArgs(0, 0) });
                        if (!undoButton.IsEnabled)
                            errors.Add("地形刷点击后应可撤销");
                        undo.Invoke(page, new object[] { undoButton, new RoutedEventArgs() });
                        if (page.StatusRight != "未修改" || !redoButton.IsEnabled)
                            errors.Add("撤销后应回到未修改且可重做");
                        redo.Invoke(page, new object[] { redoButton, new RoutedEventArgs() });
                        undo.Invoke(page, new object[] { undoButton, new RoutedEventArgs() });

                        zoom.Invoke(page, new object[] { 1.1 });
                        Pump();
                        window.UpdateLayout();
                        if (zoomLabel == null || !(zoomLabel.Content.ToString().Contains("110")))
                            errors.Add("滚轮/按钮缩放未更新缩放标签");
                        if (mapScroll.ScrollableWidth <= 0 && mapScroll.ScrollableHeight <= 0)
                            errors.Add("放大后地图没有可滚动范围");
                        zoom.Invoke(page, new object[] { 0.75 });
                        Pump();
                        window.UpdateLayout();
                        sb.AppendLine("map interaction OK : 默认选中 / 地形刷 / 撤销重做 / 缩放滚动");

                        // 地图上点单位 → 右侧「单位编辑」应展开并填入记录。
                        FieldInfo misField = typeof(LevelTerrainPage).GetField("_mis", BindingFlags.Instance | BindingFlags.NonPublic);
                        MisFile pageMis = misField != null ? misField.GetValue(page) as MisFile : null;
                        if (pageMis != null && pageMis.UnitCount > 0)
                        {
                            MethodInfo selectTool = typeof(LevelTerrainPage).GetMethod("ToolSelect_Click", BindingFlags.Instance | BindingFlags.NonPublic);
                            var toolSelectButton = FindByName(window, "ToolSelect") as RadioButton;
                            if (selectTool != null) selectTool.Invoke(page, new object[] { toolSelectButton, new RoutedEventArgs() });
                            int ux = (int)pageMis.GetUnitX(0);
                            int uy = (int)pageMis.GetUnitY(0);
                            click.Invoke(page, new object[] { map, new Controls.CellEventArgs(ux, uy) });
                            if (dragEnd != null) dragEnd.Invoke(page, new object[] { map, new Controls.CellEventArgs(ux, uy) });
                            Pump();
                            window.UpdateLayout();
                            var unitBody = FindByName(window, "UnitBody") as FrameworkElement;
                            var unitXBox = FindByName(window, "UnitXBox") as TextBox;
                            var unitTypeText = FindByName(window, "UnitTypeText") as TextBlock;
                            if (unitBody == null || unitBody.Visibility != Visibility.Visible ||
                                unitXBox == null || unitXBox.Text != ux.ToString())
                                errors.Add("地图点选单位后单位编辑面板未展开/未填值");
                            else if (unitTypeText == null || unitTypeText.Text == "—" || unitTypeText.Text.Contains("未匹配"))
                                errors.Add("单位类型下拉未从 TgsUnit.ren 匹配到名称");
                            else
                            {
                                var unitScroll = FindAncestor<ScrollViewer>(unitBody);
                                if (unitScroll != null) unitScroll.ScrollToEnd();
                                Pump();
                                window.UpdateLayout();
                                var urtb = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight,
                                    96, 96, PixelFormats.Pbgra32);
                                urtb.Render(window);
                                var uenc = new PngBitmapEncoder();
                                uenc.Frames.Add(BitmapFrame.Create(urtb));
                                string up = Path.Combine(outDir, "smoke-level-terrain-unit.png");
                                using (var ufs = new FileStream(up, FileMode.Create, FileAccess.Write)) uenc.Save(ufs);
                                sb.AppendLine("page OK : level-terrain-unit  地图单位编辑  → " + Path.GetFileName(up));
                            }

                            // 变体下拉：应只列出有效槽（带缩略图）。
                            MethodInfo variantClick = typeof(LevelTerrainPage).GetMethod("UnitVariant_Click", BindingFlags.Instance | BindingFlags.NonPublic);
                            var variantButton = FindByName(window, "UnitVariantButton") as Button;
                            if (variantClick != null && variantButton != null)
                            {
                                variantClick.Invoke(page, new object[] { variantButton, new RoutedEventArgs() });
                                Pump();
                                FieldInfo popupField = typeof(LevelTerrainPage).GetField("OptionPopup", BindingFlags.Instance | BindingFlags.NonPublic);
                                FieldInfo optionListField = typeof(LevelTerrainPage).GetField("OptionList", BindingFlags.Instance | BindingFlags.NonPublic);
                                var popup = popupField != null ? popupField.GetValue(page) as Popup : null;
                                var optionList = optionListField != null ? optionListField.GetValue(page) as Panel : null;
                                if (popup == null || !popup.IsOpen || optionList == null || optionList.Children.Count == 0)
                                    errors.Add("变体下拉未列出有效变体");
                                if (popup != null) popup.IsOpen = false;
                            }

                            // 队伍下拉：0–6 共 7 项，其中应有「我方」标记。
                            MethodInfo teamClick = typeof(LevelTerrainPage).GetMethod("UnitTeam_Click", BindingFlags.Instance | BindingFlags.NonPublic);
                            var teamButton = FindByName(window, "UnitTeamButton") as Button;
                            if (teamClick != null && teamButton != null)
                            {
                                teamClick.Invoke(page, new object[] { teamButton, new RoutedEventArgs() });
                                Pump();
                                FieldInfo popupField = typeof(LevelTerrainPage).GetField("OptionPopup", BindingFlags.Instance | BindingFlags.NonPublic);
                                FieldInfo optionListField = typeof(LevelTerrainPage).GetField("OptionList", BindingFlags.Instance | BindingFlags.NonPublic);
                                var popup = popupField != null ? popupField.GetValue(page) as Popup : null;
                                var optionList = optionListField != null ? optionListField.GetValue(page) as Panel : null;
                                if (popup == null || !popup.IsOpen || optionList == null || optionList.Children.Count != 7)
                                    errors.Add("队伍下拉未列出 7 个阵营");
                                if (popup != null) popup.IsOpen = false;
                            }

                            MethodInfo undoUnit = typeof(LevelTerrainPage).GetMethod("Undo", BindingFlags.Instance | BindingFlags.NonPublic);
                            MethodInfo redoUnit = typeof(LevelTerrainPage).GetMethod("Redo", BindingFlags.Instance | BindingFlags.NonPublic);
                            FieldInfo selUnitField = typeof(LevelTerrainPage).GetField("_selUnit", BindingFlags.Instance | BindingFlags.NonPublic);
                            int selUnit = selUnitField != null ? (int)selUnitField.GetValue(page) : -1;

                            // 一键全选：设置后单位标志应全开/全关，且能被撤销/重做。
                            MethodInfo flagsAll = typeof(LevelTerrainPage).GetMethod("UnitFlagsAll_Click", BindingFlags.Instance | BindingFlags.NonPublic);
                            var flagsButton = FindByName(window, "UnitFlagsAllButton") as Button;
                            if (flagsAll != null && flagsButton != null && selUnit >= 0 && undoUnit != null && redoUnit != null)
                            {
                                var flagGrid = FindByName(window, "UnitFlagGrid") as Panel;
                                if (flagGrid == null || flagGrid.Children.Count != 8)
                                    errors.Add("战术标志区应只显示游戏读取的 8 个战术");
                                int oldCount = 0;
                                for (int i = 0; i < 8; i++) if (pageMis.GetUnitFlag(selUnit, i) != 0) oldCount++;
                                flagsAll.Invoke(page, new object[] { flagsButton, new RoutedEventArgs() });
                                int newCount = 0;
                                for (int i = 0; i < 8; i++) if (pageMis.GetUnitFlag(selUnit, i) != 0) newCount++;
                                if (newCount == oldCount) errors.Add("战术标志一键全选没有改变标志");
                                undoUnit.Invoke(page, null);
                                int undoCount = 0;
                                for (int i = 0; i < 8; i++) if (pageMis.GetUnitFlag(selUnit, i) != 0) undoCount++;
                                if (undoCount != oldCount) errors.Add("战术标志全选无法撤销");
                                redoUnit.Invoke(page, null);
                                undoUnit.Invoke(page, null);
                                Pump();
                            }

                            // 悬停单位：按游戏面板 20 项生成 tooltip。
                            MethodInfo hover = typeof(LevelTerrainPage).GetMethod("Map_CellHovered", BindingFlags.Instance | BindingFlags.NonPublic);
                            if (hover != null)
                            {
                                hover.Invoke(page, new object[] { map, new Controls.CellEventArgs(ux, uy) });
                                Pump();
                                FieldInfo tipField = typeof(LevelTerrainPage).GetField("_unitTip", BindingFlags.Instance | BindingFlags.NonPublic);
                                var tip = tipField != null ? tipField.GetValue(page) as ToolTip : null;
                                if (tip == null || !tip.IsOpen || tip.Content == null)
                                    errors.Add("鼠标悬停单位没有显示 20 项数据 tooltip");
                                else
                                {
                                    var tipRoot = tip.Content as FrameworkElement;
                                    if (tipRoot != null)
                                    {
                                        tipRoot.Measure(new Size(500, 400));
                                        tipRoot.Arrange(new Rect(tipRoot.DesiredSize));
                                        tipRoot.UpdateLayout();
                                        var trtb = new RenderTargetBitmap((int)Math.Ceiling(tipRoot.ActualWidth),
                                            (int)Math.Ceiling(tipRoot.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                                        trtb.Render(tipRoot);
                                        var tenc = new PngBitmapEncoder();
                                        tenc.Frames.Add(BitmapFrame.Create(trtb));
                                        string tp = Path.Combine(outDir, "smoke-level-terrain-unit-tip.png");
                                        using (var tfs = new FileStream(tp, FileMode.Create, FileAccess.Write)) tenc.Save(tfs);
                                        sb.AppendLine("page OK : level-terrain-unit-tip  悬停单位数据  → " + Path.GetFileName(tp));
                                    }
                                    tip.IsOpen = false;
                                }
                            }

                            // 拖动单位：按下单位后拖到空格，坐标应变化；撤销恢复。
                            MethodInfo unitDrag = typeof(LevelTerrainPage).GetMethod("Map_CellDragged", BindingFlags.Instance | BindingFlags.NonPublic);
                            MethodInfo unitDragEnd = typeof(LevelTerrainPage).GetMethod("Map_CellDragEnded", BindingFlags.Instance | BindingFlags.NonPublic);
                            if (unitDrag != null && unitDragEnd != null && undoUnit != null)
                            {
                                int tx = -1, ty = -1;
                                for (int y = 0; y < pageMis.H && tx < 0; y++)
                                    for (int x = 0; x < pageMis.W; x++)
                                        if (!pageMis.HasUnitAt((uint)x, (uint)y)) { tx = x; ty = y; break; }
                                if (tx >= 0)
                                {
                                    int dragUnit = selUnit >= 0 ? selUnit : 0;
                                    uint oldX = pageMis.GetUnitX(dragUnit);
                                    uint oldY = pageMis.GetUnitY(dragUnit);
                                    click.Invoke(page, new object[] { map, new Controls.CellEventArgs(ux, uy) });
                                    unitDrag.Invoke(page, new object[] { map, new Controls.CellEventArgs(tx, ty) });
                                    unitDragEnd.Invoke(page, new object[] { map, new Controls.CellEventArgs(tx, ty) });
                                    Pump();
                                    if (pageMis.GetUnitX(dragUnit) != (uint)tx || pageMis.GetUnitY(dragUnit) != (uint)ty)
                                        errors.Add("拖动单位没有写到新坐标");
                                    undoUnit.Invoke(page, null);
                                    Pump();
                                    if (pageMis.GetUnitX(dragUnit) != oldX || pageMis.GetUnitY(dragUnit) != oldY)
                                        errors.Add("拖动单位无法撤销");
                                    sb.AppendLine("unit drag OK : 选中单位拖动到空格 / 撤销");
                                }
                            }

                            // 单位刷：开启 → 点空格 → 单位数 +1 → 关闭并回滚，确认不是只画了按钮。
                            var unitBrushButton = FindByName(window, "UnitBrushButton") as Button;
                            MethodInfo brushToggle = typeof(LevelTerrainPage).GetMethod("UnitBrushToggle_Click", BindingFlags.Instance | BindingFlags.NonPublic);
                            MethodInfo refreshAll = typeof(LevelTerrainPage).GetMethod("RefreshAll", BindingFlags.Instance | BindingFlags.NonPublic);
                            if (unitBrushButton != null && brushToggle != null)
                            {
                                int oldUnits = (int)pageMis.UnitCount;
                                int emptyX = -1, emptyY = -1;
                                for (int y = 0; y < pageMis.H && emptyX < 0; y++)
                                    for (int x = 0; x < pageMis.W; x++)
                                        if (!pageMis.HasUnitAt((uint)x, (uint)y)) { emptyX = x; emptyY = y; break; }
                                if (emptyX >= 0)
                                {
                                    brushToggle.Invoke(page, new object[] { unitBrushButton, new RoutedEventArgs() });
                                    click.Invoke(page, new object[] { map, new Controls.CellEventArgs(emptyX, emptyY) });
                                    if ((int)pageMis.UnitCount != oldUnits + 1)
                                        errors.Add("单位刷点击空格后单位数未 +1");
                                    brushToggle.Invoke(page, new object[] { unitBrushButton, new RoutedEventArgs() });
                                    pageMis.RemoveUnit(oldUnits);
                                    Pump();
                                    if (refreshAll != null) refreshAll.Invoke(page, null);
                                    Pump();
                                    sb.AppendLine("unit brush OK : 地图批量新增 / 回滚");
                                }
                            }

                            // 单位「新增」按钮：在选中单位附近找空格加一条，再回滚。
                            var unitAddButton = FindByName(window, "UnitAddButton") as Button;
                            MethodInfo addUnitClick = typeof(LevelTerrainPage).GetMethod("UnitAdd_Click", BindingFlags.Instance | BindingFlags.NonPublic);
                            if (unitAddButton != null && addUnitClick != null)
                            {
                                int before = (int)pageMis.UnitCount;
                                addUnitClick.Invoke(page, new object[] { unitAddButton, new RoutedEventArgs() });
                                if ((int)pageMis.UnitCount != before + 1)
                                    errors.Add("地图单位「新增」按钮未增加单位");
                                if (undoUnit != null && redoUnit != null)
                                {
                                    undoUnit.Invoke(page, null);
                                    if ((int)pageMis.UnitCount != before) errors.Add("单位新增无法撤销");
                                    redoUnit.Invoke(page, null);
                                    if ((int)pageMis.UnitCount != before + 1) errors.Add("单位新增无法重做");
                                    undoUnit.Invoke(page, null);
                                }
                                else pageMis.RemoveUnit(before);
                                if (refreshAll != null) refreshAll.Invoke(page, null);
                                Pump();
                                sb.AppendLine("unit edit OK : 队伍下拉 / 战术全选 / 悬停 / 撤销重做");
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    errors.Add("地形页交互检查失败：" + Describe(ex));
                }

                // 游戏贴图视图：在地形页点一次「游戏渲染」，确认真实贴图路径可用并留档截图。
                try
                {
                    window.ViewModel.NavigateTo("level-terrain");
                    Pump();
                    window.UpdateLayout();
                    var gameButton = FindByName(window, "GamePreviewButton") as System.Windows.Controls.Button;
                    if (gameButton != null)
                    {
                        gameButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                        Pump();
                        window.UpdateLayout();
                        var grtb = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight,
                            96, 96, PixelFormats.Pbgra32);
                        grtb.Render(window);
                        var genc = new PngBitmapEncoder();
                        genc.Frames.Add(BitmapFrame.Create(grtb));
                        string gp = Path.Combine(outDir, "smoke-level-terrain-game.png");
                        using (var fs = new FileStream(gp, FileMode.Create, FileAccess.Write)) genc.Save(fs);
                        sb.AppendLine("page OK : level-terrain-game  游戏渲染视图  → " + Path.GetFileName(gp));
                        var mapView = FindByName(window, "Map") as Controls.HexMapView;
                        if (mapView != null && !string.IsNullOrEmpty(Controls.HexMapView.LastRenderError))
                            errors.Add("游戏渲染视图异常：" + Controls.HexMapView.LastRenderError);

                        // 100% 缩放再截一张，检查道路/河流拼接（fit 视图太小，看不出接缝）。
                        var terrainPage = window.ViewModel.CurrentPage as LevelTerrainPage;
                        var mapScroll = FindByName(window, "MapScroll") as System.Windows.Controls.ScrollViewer;
                        if (terrainPage != null && mapScroll != null)
                        {
                            MethodInfo setZoom = typeof(LevelTerrainPage).GetMethod("SetZoom", BindingFlags.Instance | BindingFlags.NonPublic);
                            setZoom.Invoke(terrainPage, new object[] { 1.0 });
                            Pump();
                            window.UpdateLayout();
                            mapScroll.ScrollToHorizontalOffset(520);
                            mapScroll.ScrollToVerticalOffset(300);
                            Pump();
                            window.UpdateLayout();
                            var zrtb = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight,
                                96, 96, PixelFormats.Pbgra32);
                            zrtb.Render(window);
                            var zenc = new PngBitmapEncoder();
                            zenc.Frames.Add(BitmapFrame.Create(zrtb));
                            string zp = Path.Combine(outDir, "smoke-level-terrain-game-100.png");
                            using (var zfs = new FileStream(zp, FileMode.Create, FileAccess.Write)) zenc.Save(zfs);
                            sb.AppendLine("page OK : level-terrain-game-100  游戏渲染 100%  → " + Path.GetFileName(zp));
                            setZoom.Invoke(terrainPage, new object[] { 0.75 });
                        }
                    }
                }
                catch (Exception ex)
                {
                    errors.Add("游戏渲染视图失败：" + Describe(ex));
                }

                // 写入确认对话框（设计稿 write-dialog.html）：用样例数据渲染一次，确认资源/布局可用。
                try
                {
                    var summary = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, int>>
                    {
                        new System.Collections.Generic.KeyValuePair<string, int>("地形格", 2),
                        new System.Collections.Generic.KeyValuePair<string, int>("城市 / 建筑", 1),
                        new System.Collections.Generic.KeyValuePair<string, int>("单位字段", 1),
                        new System.Collections.Generic.KeyValuePair<string, int>("文本", 2)
                    };
                    var changes = new System.Collections.Generic.List<string[]>
                    {
                        new[] { "地形", "(12, 31) 地物覆盖", "6 森林 → 7 河流" },
                        new[] { "城市", "白马镇 · 地面工事", "4 → 5" },
                        new[] { "单位", "记录 #5 · 弹药", "5 → 6" },
                        new[] { "文本", "失败", "132 B → 158 B" }
                    };
                    var dialog = new Dialogs.WriteConfirmDialog(window, "写入关卡 BackHome.mis",
                        @"C:\TgsFinal\Standard\Mission\BackHome.mis", 41285, summary, changes,
                        "写入后文件大小不变（41,285 B）· 0 处越界 · 文本容量足够");
                    dialog.Show();
                    Pump();
                    dialog.UpdateLayout();
                    int dw = (int)Math.Ceiling(dialog.ActualWidth);
                    int dh = (int)Math.Ceiling(dialog.ActualHeight);
                    if (dw <= 0 || dh <= 0) throw new InvalidOperationException("对话框尺寸非法");
                    var drtb = new RenderTargetBitmap(dw, dh, 96, 96, PixelFormats.Pbgra32);
                    drtb.Render(dialog);
                    var denc = new PngBitmapEncoder();
                    denc.Frames.Add(BitmapFrame.Create(drtb));
                    string dpng = Path.Combine(outDir, "smoke-write-dialog.png");
                    using (var fs = new FileStream(dpng, FileMode.Create, FileAccess.Write)) denc.Save(fs);
                    dialog.Close();
                    sb.AppendLine("dialog OK : write-dialog  " + dw + "x" + dh + "  → " + Path.GetFileName(dpng));
                }
                catch (Exception ex)
                {
                    errors.Add("写入确认对话框失败：" + Describe(ex));
                }

                // 随机地图对话框（新建独立任务）：渲染一次，确认表单/摘要可用（只预览，不写盘）。
                try
                {
                    if (window.ViewModel.Game == null)
                    {
                        sb.AppendLine("dialog SKIP : random-map-dialog（未打开游戏目录）");
                    }
                    else
                    {
                        string listError;
                        var missionList = MisFile.ListMissions(window.ViewModel.Game, out listError);
                        if (missionList.Count == 0)
                            throw new InvalidOperationException("游戏目录里没有可载入的 .mis：" + (listError ?? ""));
                        // 优先挑 Mission\ 目录里的样例，顺便验证「覆盖当前关卡」按钮可用
                        MisMissionInfo sample = missionList[0];
                        bool sampleUnderMission = false;
                        string smokeMissionDir = window.ViewModel.Game.MissionDir;
                        if (!string.IsNullOrEmpty(smokeMissionDir))
                        {
                            string missionFull = Path.GetFullPath(smokeMissionDir)
                                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                                + Path.DirectorySeparatorChar;
                            foreach (MisMissionInfo m in missionList)
                            {
                                if (Path.GetFullPath(m.FilePath).StartsWith(missionFull, StringComparison.OrdinalIgnoreCase))
                                {
                                    sample = m;
                                    sampleUnderMission = true;
                                    break;
                                }
                            }
                        }
                        string loadError;
                        MisFile src = MisFile.Load(sample.FilePath, out loadError);
                        if (src == null) throw new InvalidOperationException("载入样例任务失败：" + loadError);
                        var rmDialog = new Dialogs.RandomMapDialog(src, window.ViewModel.Game, sample.FilePath) { Owner = window };
                        rmDialog.Show();
                        Pump();
                        rmDialog.UpdateLayout();
                        var genButton = FindByName(rmDialog, "GenerateButton") as Button;
                        if (genButton == null) throw new InvalidOperationException("找不到「生成并保存新任务」按钮");
                        if (!genButton.IsEnabled) errors.Add("随机地图对话框：默认参数下「生成并保存新任务」不可用");
                        var overwriteButton = FindByName(rmDialog, "OverwriteButton") as Button;
                        if (overwriteButton == null) throw new InvalidOperationException("找不到「覆盖当前关卡」按钮");
                        if (sampleUnderMission && !overwriteButton.IsEnabled)
                            errors.Add("随机地图对话框：Mission 目录样例下「覆盖当前关卡」不可用");
                        if (!sampleUnderMission && overwriteButton.IsEnabled)
                            errors.Add("随机地图对话框：非 Mission 目录样例下「覆盖当前关卡」不应可用");
                        var summary = FindByName(rmDialog, "SummaryText") as TextBlock;
                        if (summary == null || string.IsNullOrEmpty(summary.Text) || summary.Text.Contains("生成失败"))
                            errors.Add("随机地图对话框：摘要为空或生成预览失败");
                        int rw = (int)Math.Ceiling(rmDialog.ActualWidth);
                        int rh = (int)Math.Ceiling(rmDialog.ActualHeight);
                        if (rw <= 0 || rh <= 0) throw new InvalidOperationException("随机地图对话框尺寸非法");
                        var rrtb = new RenderTargetBitmap(rw, rh, 96, 96, PixelFormats.Pbgra32);
                        rrtb.Render(rmDialog);
                        var renc = new PngBitmapEncoder();
                        renc.Frames.Add(BitmapFrame.Create(rrtb));
                        string rpng = Path.Combine(outDir, "smoke-random-map-dialog.png");
                        using (var fs = new FileStream(rpng, FileMode.Create, FileAccess.Write)) renc.Save(fs);
                        rmDialog.Close();
                        sb.AppendLine("dialog OK : random-map-dialog  " + rw + "x" + rh + "  → " + Path.GetFileName(rpng));
                    }
                }
                catch (Exception ex)
                {
                    errors.Add("随机地图对话框失败：" + Describe(ex));
                }
            }
            catch (Exception ex)
            {
                errors.Add("自检异常：" + ex);
            }
            finally
            {
                try { if (window != null) window.Close(); }
                catch (Exception) { }
            }

            sb.AppendLine(errors.Count == 0 ? "SMOKE: PASS" : "SMOKE: FAIL");
            foreach (string e in errors) sb.AppendLine("  - " + e);

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(logPath) ?? ".");
                File.WriteAllText(logPath, sb.ToString(), new UTF8Encoding(false));
                Console.WriteLine(sb.ToString());
            }
            catch (Exception) { }

            return errors.Count == 0 ? 0 : 1;
        }

        private static FrameworkElement FindByName(DependencyObject root, string name)
        {
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                FrameworkElement fe = child as FrameworkElement;
                if (fe != null && fe.Name == name) return fe;
                FrameworkElement nested = FindByName(child, name);
                if (nested != null) return nested;
            }
            return null;
        }

        private static T FindAncestor<T>(DependencyObject child) where T : DependencyObject
        {
            DependencyObject current = child;
            while (current != null)
            {
                T typed = current as T;
                if (typed != null) return typed;
                current = VisualTreeHelper.GetParent(current);
            }
            return null;
        }

        private static void CheckStatusBar(ShellWindow window, StringBuilder sb, List<string> errors)
        {
            var status = window.FindName("StatusBar") as FrameworkElement;
            if (status == null)
            {
                errors.Add("找不到状态栏 StatusBar");
                return;
            }
            double top = status.TranslatePoint(new Point(0, 0), window).Y;
            sb.AppendLine(string.Format("statusbar = top {0:0.##} + height {1:0.##} = {2:0.##} (window {3:0.##})",
                top, status.ActualHeight, top + status.ActualHeight, window.ActualHeight));
            if (Math.Abs(status.ActualHeight - 28) > 0.5) errors.Add("状态栏高不是 28：" + status.ActualHeight);
            if (Math.Abs(top + status.ActualHeight - window.ActualHeight) > 0.5)
                errors.Add("状态栏未贴底");
        }

        /// <summary>对比度（WCAG AA ≥4.5:1）与最小点击区（≥24×24）检查，直接读主题资源。</summary>
        private static void CheckTheme(StringBuilder sb, List<string> errors)
        {
            var pairs = new[]
            {
                new[] { "Color.Text", "Color.Bg", "4.5" },
                new[] { "Color.Text", "Color.Surface", "4.5" },
                new[] { "Color.Text2", "Color.Surface", "4.5" },
                new[] { "Color.Text2", "Color.Surface2", "4.5" },
                new[] { "Color.Text3", "Color.Surface", "4.5" },
                new[] { "Color.Text3", "Color.Surface2", "4.5" },
                new[] { "Color.Text3", "Color.Sidebar", "4.5" },
                new[] { "Color.PrimaryInk", "Color.Primary", "4.5" }
            };

            foreach (string[] pair in pairs)
            {
                Color fg = GetColor(pair[0]);
                Color bg = GetColor(pair[1]);
                double ratio = Contrast(fg, bg);
                bool ok = ratio >= 4.5;
                sb.AppendLine(string.Format("contrast {0} on {1} = {2:0.00}:1 {3}",
                    pair[0].Replace("Color.", ""), pair[1].Replace("Color.", ""), ratio, ok ? "OK" : "FAIL"));
                if (!ok) errors.Add("对比度不足：" + pair[0] + " on " + pair[1] + " = " + ratio.ToString("0.00"));
            }

            foreach (string key in new[] { "Size.Ctl", "Size.CtlSm" })
            {
                double v = GetDouble(key);
                sb.AppendLine("hit " + key + " = " + v + (v >= 24 ? " OK" : " FAIL"));
                if (v < 24) errors.Add("点击区不足 24：" + key + " = " + v);
            }
        }

        private static Color GetColor(string key)
        {
            object v = Application.Current != null ? Application.Current.TryFindResource(key) : null;
            return v is Color ? (Color)v : Colors.Magenta;
        }

        private static double GetDouble(string key)
        {
            object v = Application.Current != null ? Application.Current.TryFindResource(key) : null;
            return v is double ? (double)v : 0;
        }

        private static double Contrast(Color a, Color b)
        {
            double la = Luminance(a);
            double lb = Luminance(b);
            double hi = Math.Max(la, lb);
            double lo = Math.Min(la, lb);
            return (hi + 0.05) / (lo + 0.05);
        }

        private static double Luminance(Color c)
        {
            return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
        }

        private static double Channel(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        private static void Pump()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
                new Action(delegate { frame.Continue = false; }));
            Dispatcher.PushFrame(frame);
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
        }

        private static string Describe(Exception ex)
        {
            var sb = new StringBuilder();
            Exception e = ex;
            int depth = 0;
            while (e != null && depth < 5)
            {
                if (depth > 0) sb.Append(" <- ");
                sb.Append(e.GetType().Name).Append(": ").Append(e.Message);
                e = e.InnerException;
                depth++;
            }
            return sb.ToString();
        }

        private static string GetArg(string[] args, string name)
        {
            if (args == null) return null;
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            }
            return null;
        }

        /// <summary>默认输出：&lt;repo&gt;\out\tmp\app-smoke（从 exe 位置向上找 editor\TgsEdit.sln）。</summary>
        private static string DefaultOutputDir()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 10 && dir != null; i++)
            {
                string marker = Path.Combine(dir, "editor", "TgsEdit.sln");
                if (File.Exists(marker)) return Path.Combine(dir, "out", "tmp", "app-smoke");
                DirectoryInfo parent = Directory.GetParent(dir);
                dir = parent == null ? null : parent.FullName;
            }
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app-smoke");
        }
    }
}