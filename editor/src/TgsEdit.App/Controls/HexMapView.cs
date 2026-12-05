using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TgsEdit.App.Services;
using TgsEdit.Core;

namespace TgsEdit.App.Controls
{
    public sealed class CellEventArgs : EventArgs
    {
        public int X;
        public int Y;
        public CellEventArgs(int x, int y) { X = x; Y = y; }
    }

    /// <summary>
    /// 六角地图（设计稿 level-terrain.html）：点顶六角，偶数行偏移半格；
    /// 单元格 29×25、行距 18.75；绘制地形/城市/单位/选中格，提供点选与悬停事件。
    /// 只读数据来自 MisFile，本控件不做任何写盘。
    /// </summary>
    public sealed class HexMapView : FrameworkElement
    {
        public const double CellW = 29;
        public const double CellH = 25;
        public const double RowStep = CellH * 0.75;
        public const double TopPad = 6;

        public static readonly DependencyProperty MisProperty = DependencyProperty.Register(
            "Mis", typeof(MisFile), typeof(HexMapView),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty SelectedXProperty = DependencyProperty.Register(
            "SelectedX", typeof(int), typeof(HexMapView),
            new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty SelectedYProperty = DependencyProperty.Register(
            "SelectedY", typeof(int), typeof(HexMapView),
            new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty ShowUnitsProperty = DependencyProperty.Register(
            "ShowUnits", typeof(bool), typeof(HexMapView),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty ShowCitiesProperty = DependencyProperty.Register(
            "ShowCities", typeof(bool), typeof(HexMapView),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty GameModeProperty = DependencyProperty.Register(
            "GameMode", typeof(bool), typeof(HexMapView),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty GameAssetsProperty = DependencyProperty.Register(
            "GameAssets", typeof(GameMapAssets), typeof(HexMapView),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public bool GameMode
        {
            get { return (bool)GetValue(GameModeProperty); }
            set { SetValue(GameModeProperty, value); }
        }

        public GameMapAssets GameAssets
        {
            get { return (GameMapAssets)GetValue(GameAssetsProperty); }
            set { SetValue(GameAssetsProperty, value); }
        }

        public MisFile Mis
        {
            get { return (MisFile)GetValue(MisProperty); }
            set { SetValue(MisProperty, value); }
        }

        public int SelectedX
        {
            get { return (int)GetValue(SelectedXProperty); }
            set { SetValue(SelectedXProperty, value); }
        }

        public int SelectedY
        {
            get { return (int)GetValue(SelectedYProperty); }
            set { SetValue(SelectedYProperty, value); }
        }

        public bool ShowUnits
        {
            get { return (bool)GetValue(ShowUnitsProperty); }
            set { SetValue(ShowUnitsProperty, value); }
        }

        public bool ShowCities
        {
            get { return (bool)GetValue(ShowCitiesProperty); }
            set { SetValue(ShowCitiesProperty, value); }
        }

        public event EventHandler<CellEventArgs> CellClicked;
        public event EventHandler<CellEventArgs> CellHovered;
        /// <summary>按住左键拖到新格子时触发（批量刷写）；首个格子由 CellClicked 处理。</summary>
        public event EventHandler<CellEventArgs> CellDragged;
        /// <summary>左键拖动结束（提交一次撤销组）。</summary>
        public event EventHandler<CellEventArgs> CellDragEnded;

        /// <summary>游戏贴图视图最近一次渲染异常（供 app-smoke 诊断；正常为空）。</summary>
        public static string LastRenderError { get; private set; }

        private Geometry _hex;
        private DrawingBrush _stripes;
        private readonly Dictionary<int, Brush> _terrainBrushes = new Dictionary<int, Brush>();
        private readonly Dictionary<int, Brush> _teamBrushes = new Dictionary<int, Brush>();
        private int _teamCachePlayer = -1;
        private Brush _blockedBrush;
        private Brush _cityInk;
        private Brush _cursorFill;
        private Brush _cursorStroke;
        private bool _dragging;
        private int _lastDragX = -1;
        private int _lastDragY = -1;

        public HexMapView()
        {
            SnapsToDevicePixels = false;
            ClipToBounds = false;
        }

        // ================= 尺寸 / 命中 =================

        protected override Size MeasureOverride(Size availableSize)
        {
            MisFile m = Mis;
            if (m == null) return new Size(0, 0);
            if (GameMode)
                return new Size(m.W * 62 + 31, (m.H - 1) * 53 + 70 + 2 * TopPad);
            return new Size(m.W * CellW + CellW, (m.H - 1) * RowStep + CellH + 2 * TopPad);
        }

        public double GameCellLeft(int x, int y)
        {
            return x * 62 + (((y & 1) != 0) ? 31 : 0);
        }

        public double GameCellTop(int y)
        {
            return TopPad + y * 53;
        }

        public static double CellLeft(int x, int y)
        {
            return ((y & 1) != 0 ? CellW / 2 : 0) + x * CellW;
        }

        public static double CellTop(int y)
        {
            return TopPad + y * RowStep;
        }

        /// <summary>屏幕坐标（控件局部 DIP）→ 格子；未命中返回 false。</summary>
        public bool PointToCell(Point p, out int cx, out int cy)
        {
            cx = cy = -1;
            MisFile m = Mis;
            if (m == null) return false;

            if (GameMode)
            {
                double gx = p.X;
                double gy = p.Y - TopPad;
                int yEst = (int)Math.Floor(gy / 53.0);
                for (int y = yEst - 1; y <= yEst + 1; y++)
                {
                    if (y < 0 || y >= m.H) continue;
                    double ox = ((y & 1) != 0) ? 31 : 0;
                    int xEst = (int)Math.Floor((gx - ox) / 62.0);
                    for (int x = xEst - 1; x <= xEst + 1; x++)
                    {
                        if (x < 0 || x >= m.W) continue;
                        double ccx = GameCellLeft(x, y) + 31;
                        double ccy = GameCellTop(y) + 35;
                        if (Math.Abs(p.X - ccx) <= 31 && Math.Abs(p.Y - ccy) <= 31)
                        {
                            cx = x;
                            cy = y;
                            return true;
                        }
                    }
                }
                return false;
            }

            int yEst2 = (int)Math.Floor((p.Y - TopPad - CellH / 2.0) / RowStep);
            for (int y = yEst2 - 1; y <= yEst2 + 1; y++)
            {
                if (y < 0 || y >= m.H) continue;
                double ox = ((y & 1) != 0) ? CellW / 2 : 0;
                int xEst = (int)Math.Floor((p.X - ox - CellW / 2.0) / CellW);
                for (int x = xEst - 1; x <= xEst + 1; x++)
                {
                    if (x < 0 || x >= m.W) continue;
                    if (ContainsHex(p, x, y))
                    {
                        cx = x;
                        cy = y;
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool ContainsHex(Point p, int x, int y)
        {
            double cx = CellLeft(x, y) + CellW / 2;
            double cy = CellTop(y) + CellH / 2;
            double u = Math.Abs(p.X - cx) / (CellW / 2);
            double v = Math.Abs(p.Y - cy) / (CellH / 2);
            if (v > 1) return false;
            return u <= (v <= 0.5 ? 1.0 : 2.0 * (1.0 - v));
        }

        protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            int x, y;
            if (!PointToCell(e.GetPosition(this), out x, out y)) return;
            _dragging = true;
            _lastDragX = x;
            _lastDragY = y;
            CaptureMouse();
            EventHandler<CellEventArgs> h = CellClicked;
            if (h != null) h(this, new CellEventArgs(x, y));
            e.Handled = true;
        }

        protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int x, y;
            if (PointToCell(e.GetPosition(this), out x, out y))
            {
                EventHandler<CellEventArgs> hover = CellHovered;
                if (hover != null) hover(this, new CellEventArgs(x, y));

                if (_dragging && e.LeftButton == MouseButtonState.Pressed &&
                    (x != _lastDragX || y != _lastDragY))
                {
                    _lastDragX = x;
                    _lastDragY = y;
                    EventHandler<CellEventArgs> drag = CellDragged;
                    if (drag != null) drag(this, new CellEventArgs(x, y));
                }
            }
        }

        protected override void OnMouseLeftButtonUp(System.Windows.Input.MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (!_dragging) return;
            _dragging = false;
            if (IsMouseCaptured) ReleaseMouseCapture();
            EventHandler<CellEventArgs> h = CellDragEnded;
            if (h != null) h(this, new CellEventArgs(_lastDragX, _lastDragY));
            e.Handled = true;
        }

        // ================= 绘制 =================

        private void EnsureResources()
        {
            if (_hex != null) return;
            var geo = new StreamGeometry();
            using (StreamGeometryContext g = geo.Open())
            {
                g.BeginFigure(new Point(CellW / 2, 0), true, true);
                g.LineTo(new Point(CellW, CellH * 0.25), true, false);
                g.LineTo(new Point(CellW, CellH * 0.75), true, false);
                g.LineTo(new Point(CellW / 2, CellH), true, false);
                g.LineTo(new Point(0, CellH * 0.75), true, false);
                g.LineTo(new Point(0, CellH * 0.25), true, false);
            }
            geo.Freeze();
            _hex = geo;

            _blockedBrush = Ui.Brush("Brush.Blocked");
            _cityInk = Ui.Brush("Brush.CityInk");
            _cursorFill = Ui.Brush("Brush.CursorFill");
            _cursorStroke = Ui.Brush("Brush.CursorStroke");
        }

        private Brush TerrainBrush(int cls)
        {
            Brush b;
            if (_terrainBrushes.TryGetValue(cls, out b)) return b;
            b = cls == 11 ? Ui.Brush("Brush.TerrainCity") : Ui.Brush("Brush.Terrain" + cls);
            if (b == null) b = _blockedBrush;
            _terrainBrushes[cls] = b;
            return b;
        }

        private Brush TeamBrush(int team)
        {
            MisFile m = Mis;
            int player = m != null ? (int)m.PlayerTeam : -1;
            if (player != _teamCachePlayer)
            {
                _teamBrushes.Clear();
                _teamCachePlayer = player;
            }
            Brush b;
            if (_teamBrushes.TryGetValue(team, out b)) return b;

            // 游戏语义（用户实测 A=0 任务）：玩家阵营固定红色；与玩家关系为 0 的阵营是敌人，蓝色；
            // 其余阵营沿用主题色（中立/友军/第三方）。
            if (player >= 0 && player <= 6 && team == player)
                b = Ui.Brush("Brush.Team0");
            else if (player >= 0 && player <= 6 && team >= 0 && team <= 6 &&
                     m.GetRelation(team, player) == 0)
                b = Ui.Brush("Brush.Team1");
            else
                b = team >= 0 && team <= 6 ? Ui.Brush("Brush.Team" + team) : Ui.Brush("Brush.TeamNeutral");
            if (b == null) b = Brushes.Gray;
            _teamBrushes[team] = b;
            return b;
        }

        protected override void OnRender(DrawingContext dc)
        {
            MisFile m = Mis;
            if (m == null) return;
            EnsureResources();

            if (GameMode)
            {
                try
                {
                    RenderGame(dc, m);
                }
                catch (Exception ex)
                {
                    LastRenderError = ex.GetType().Name + "：" + ex.Message;
                }
                return;
            }

            var rect = new Rect(0, 0, ActualWidth, ActualHeight);
            dc.PushClip(new RectangleGeometry(rect, 6, 6));

            // 背景：设计稿是蓝底斜纹（被地形覆盖后只在边缘露出）
            if (_stripes == null) _stripes = BuildStripes();
            dc.DrawRectangle(_stripes, null, rect);

            var noPen = null as Pen;
            for (int y = 0; y < m.H; y++)
            {
                for (int x = 0; x < m.W; x++)
                {
                    byte b1 = m.GetCellByte(x, y, 1);
                    byte b2 = m.GetCellByte(x, y, 2);
                    byte b3 = m.GetCellByte(x, y, 3);
                    int cls = TerrainCatalog.RenderClass(b1, b2, b3);
                    Brush fill = cls >= 0 ? TerrainBrush(cls) : _blockedBrush;

                    dc.PushTransform(new TranslateTransform(CellLeft(x, y), CellTop(y)));
                    dc.DrawGeometry(fill, noPen, _hex);
                    DrawTexture(dc, cls);
                    dc.Pop();
                }
            }

            // 城市
            if (ShowCities)
            {
                for (int i = 0; i < m.CityCount; i++)
                {
                    int x = (int)m.GetCityX(i);
                    int y = (int)m.GetCityY(i);
                    if (x < 0 || y < 0 || x >= m.W || y >= m.H) continue;
                    double cx = CellLeft(x, y) + CellW / 2;
                    double cy = CellTop(y) + CellH / 2;
                    var own = (int)m.GetCityOwner(i);
                    Brush fill = TeamBrush(own);
                    // 城市：较大的方牌 + 白边 + 白点；单位用圆形，避免两种标记混淆（图例也用同一画法）
                    var body = new Rect(cx - 8, cy - 7, 16, 14);
                    dc.DrawRoundedRectangle(fill, new Pen(_cityInk, 1.2), body, 2, 2);
                    dc.DrawEllipse(Brushes.White, null, new Point(cx, cy), 2.2, 2.2);
                }
            }

            // 单位（每方第一个画成 lead）
            if (ShowUnits)
            {
                var leadSeen = new HashSet<int>();
                for (int i = 0; i < m.UnitCount; i++)
                {
                    int x = (int)m.GetUnitX(i);
                    int y = (int)m.GetUnitY(i);
                    if (x < 0 || y < 0 || x >= m.W || y >= m.H) continue;
                    int team = m.GetUnitTeam(i);
                    double cx = CellLeft(x, y) + CellW / 2;
                    double cy = CellTop(y) + CellH / 2;
                    bool lead = leadSeen.Add(team);
                    double size = lead ? 15 : 12;
                    Brush fill = TeamBrush(team);
                    Pen outline = lead
                        ? new Pen(_cursorStroke, 1.5)
                        : new Pen(_cityInk, 1.5);
                    dc.DrawEllipse(fill, outline, new Point(cx, cy), size / 2.0, size / 2.0);
                }
            }

            // 选中格
            int sx = SelectedX, sy = SelectedY;
            if (sx >= 0 && sy >= 0 && sx < m.W && sy < m.H)
            {
                dc.PushTransform(new TranslateTransform(CellLeft(sx, sy), CellTop(sy)));
                dc.DrawGeometry(_cursorFill, new Pen(_cursorStroke, 2), _hex);
                dc.Pop();
            }

            dc.Pop();
        }

        /// <summary>
        /// 游戏贴图视图：按 REA 定案的投影 x*62 + 31*(y&amp;1)、y*53 绘制 data1.mfm 的真实地形/地物贴图，
        /// 再画城市与单位立绘。单位动作/朝向帧未完全解，立绘取资源包第 0 帧（见 GameMapAssets 注释）。
        /// </summary>
        private void RenderGame(DrawingContext dc, MisFile m)
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)));
            dc.DrawRectangle(Ui.Brush("Brush.MapStage"), null, new Rect(0, 0, ActualWidth, ActualHeight));
            GameMapAssets assets = GameAssets;
            if (assets == null)
            {
                dc.Pop();
                return;
            }

            // 基础层与地物层必须分两遍画：贴图 63×70 高于格距 53，
            // 若逐格先底图后地物，下一行的底图会盖掉上一行伸出来的道路/河流。
            // REA FUN_0041b220：两层都按格左上角绘制；Hill(b3=5) 是 187×176 大图，
            // 游戏额外偏移 (-62,-53)，使其中心落在当前格中心。
            for (int y = 0; y < m.H; y++)
            {
                for (int x = 0; x < m.W; x++)
                {
                    BitmapSource baseBmp = assets.BaseTile(m.GetCellByte(x, y, 0), m.GetCellByte(x, y, 1), m.GetCellByte(x, y, 2));
                    if (baseBmp != null) DrawAt(dc, baseBmp, GameCellLeft(x, y), GameCellTop(y));
                }
            }
            for (int y = 0; y < m.H; y++)
            {
                for (int x = 0; x < m.W; x++)
                {
                    byte coverType = m.GetCellByte(x, y, 3);
                    BitmapSource cover = assets.CoverTile(coverType, m.GetCellByte(x, y, 4));
                    if (cover != null)
                    {
                        double left = GameCellLeft(x, y);
                        double top = GameCellTop(y);
                        if (coverType == 5)
                        {
                            left -= 62;
                            top -= 53;
                        }
                        DrawAt(dc, cover, left, top);
                    }
                }
            }

            if (ShowCities)
            {
                for (int i = 0; i < m.CityCount; i++)
                {
                    int x = (int)m.GetCityX(i);
                    int y = (int)m.GetCityY(i);
                    if (x < 0 || y < 0 || x >= m.W || y >= m.H) continue;
                    double cx = GameCellLeft(x, y) + 31;
                    double cy = GameCellTop(y) + 35;
                    Brush fill = TeamBrush((int)m.GetCityOwner(i));
                    dc.DrawRoundedRectangle(fill, new Pen(_cityInk, 1.4), new Rect(cx - 11, cy - 9, 22, 18), 3, 3);
                    dc.DrawEllipse(Brushes.White, null, new Point(cx, cy), 3, 3);
                }
            }

            if (ShowUnits)
            {
                for (int i = 0; i < m.UnitCount; i++)
                {
                    int x = (int)m.GetUnitX(i);
                    int y = (int)m.GetUnitY(i);
                    if (x < 0 || y < 0 || x >= m.W || y >= m.H) continue;
                    double cx = GameCellLeft(x, y) + 31;
                    double cy = GameCellTop(y) + 35;
                    BitmapSource sprite = assets.UnitSprite((int)m.GetUnitGroup(i), (int)m.GetUnitType(i),
                        (int)m.GetUnitLevel(i), (int)m.GetUnitVariant(i));
                    Brush team = TeamBrush(m.GetUnitTeam(i));
                    dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(90,
                        ((SolidColorBrush)team).Color.R, ((SolidColorBrush)team).Color.G, ((SolidColorBrush)team).Color.B)),
                        new Pen(_cityInk, 1.2), new Point(cx, cy + 13), 7, 3.2);
                    if (sprite != null) DrawCentered(dc, sprite, cx, cy - 4);
                }
            }

            int sx = SelectedX, sy = SelectedY;
            if (sx >= 0 && sy >= 0 && sx < m.W && sy < m.H)
            {
                double cx = GameCellLeft(sx, sy) + 31;
                double cy = GameCellTop(sy) + 35;
                var geo = new StreamGeometry();
                using (StreamGeometryContext g = geo.Open())
                {
                    g.BeginFigure(new Point(cx, cy - 26.5), true, true);
                    g.LineTo(new Point(cx + 31, cy - 13.25), true, false);
                    g.LineTo(new Point(cx + 31, cy + 13.25), true, false);
                    g.LineTo(new Point(cx, cy + 26.5), true, false);
                    g.LineTo(new Point(cx - 31, cy + 13.25), true, false);
                    g.LineTo(new Point(cx - 31, cy - 13.25), true, false);
                }
                geo.Freeze();
                dc.DrawGeometry(_cursorFill, new Pen(_cursorStroke, 2), geo);
            }
            dc.Pop();
        }

        private static void DrawAt(DrawingContext dc, BitmapSource bmp, double left, double top)
        {
            dc.DrawImage(bmp, new Rect(left, top, bmp.PixelWidth, bmp.PixelHeight));
        }

        private static void DrawCentered(DrawingContext dc, BitmapSource bmp, double cx, double cy)
        {
            double w = bmp.PixelWidth;
            double h = bmp.PixelHeight;
            dc.DrawImage(bmp, new Rect(cx - w / 2.0, cy - h / 2.0, w, h));
        }

        /// <summary>简化的地形纹理（设计稿用 CSS 渐变做质感，这里只画关键几类，避免 1681 格上重活）。</summary>
        private void DrawTexture(DrawingContext dc, int cls)
        {
            Pen p;
            switch (cls)
            {
                case 4:
                case 5:
                case 8:
                    p = new Pen(new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)), 0.7);
                    dc.PushClip(_hex);
                    for (double k = -CellH; k < CellW + CellH; k += 5)
                    {
                        dc.DrawLine(p, new Point(k, CellH), new Point(k + CellH, 0));
                    }
                    dc.Pop();
                    break;
                case 6:
                case 7:
                    p = new Pen(new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)), 1.2);
                    dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(30, 0, 0, 0)), null, new Point(CellW * 0.34, CellH * 0.42), 1.4, 1.4);
                    dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)), null, new Point(CellW * 0.66, CellH * 0.62), 1.1, 1.1);
                    break;
                case 3:
                    dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), null, new Point(CellW * 0.5, CellH * 0.4), 1.4, 1.4);
                    break;
                case 11:
                    p = new Pen(new SolidColorBrush(Color.FromArgb(70, 30, 25, 18)), 1.4);
                    dc.PushClip(_hex);
                    for (double yy = CellH * 0.3; yy < CellH * 0.8; yy += 3.2)
                    {
                        dc.DrawLine(p, new Point(3, yy), new Point(CellW - 3, yy));
                    }
                    dc.Pop();
                    break;
            }
        }

        private static DrawingBrush BuildStripes()
        {
            var brush = new DrawingBrush
            {
                TileMode = TileMode.Tile,
                Viewport = new Rect(0, 0, 26, 26),
                ViewportUnits = BrushMappingMode.Absolute,
                Stretch = Stretch.None
            };
            var group = new DrawingGroup();
            Brush a = Ui.Brush("Brush.MapBackA");
            Brush b = Ui.Brush("Brush.MapBackB");
            group.Children.Add(new GeometryDrawing(a, null, new RectangleGeometry(new Rect(0, 0, 26, 26))));
            var lines = new StreamGeometry();
            using (StreamGeometryContext g = lines.Open())
            {
                g.BeginFigure(new Point(-20, 26), false, false);
                g.LineTo(new Point(6, 0), false, false);
                g.BeginFigure(new Point(-6, 26), false, false);
                g.LineTo(new Point(20, 0), false, false);
            }
            lines.Freeze();
            group.Children.Add(new GeometryDrawing(null, new Pen(b, 13), lines));
            brush.Drawing = group;
            brush.Freeze();
            return brush;
        }
    }

    /// <summary>小地图：把 W×H 格压成 106px 高的色块网格，并画一个静态视口框。</summary>
    public sealed class MiniMapView : FrameworkElement
    {
        public static readonly DependencyProperty MisProperty = DependencyProperty.Register(
            "Mis", typeof(MisFile), typeof(MiniMapView),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

        public MisFile Mis
        {
            get { return (MisFile)GetValue(MisProperty); }
            set { SetValue(MisProperty, value); }
        }

        private readonly Dictionary<int, Brush> _brushes = new Dictionary<int, Brush>();
        private Brush _blocked;

        protected override Size MeasureOverride(Size availableSize)
        {
            return new Size(120, 106);
        }

        protected override void OnRender(DrawingContext dc)
        {
            MisFile m = Mis;
            if (m == null) return;
            if (_blocked == null) _blocked = Ui.Brush("Brush.Blocked");

            double pad = 1;
            double cw = (ActualWidth - pad * (m.W + 1)) / m.W;
            double ch = (ActualHeight - pad * (m.H + 1)) / m.H;
            double size = Math.Max(1, Math.Min(cw, ch));
            if (size < 1) size = 1;

            for (int y = 0; y < m.H; y++)
            {
                for (int x = 0; x < m.W; x++)
                {
                    int cls = TerrainCatalog.RenderClass(m.GetCellByte(x, y, 1), m.GetCellByte(x, y, 2), m.GetCellByte(x, y, 3));
                    Brush fill;
                    if (!_brushes.TryGetValue(cls, out fill))
                    {
                        fill = cls == 11 ? Ui.Brush("Brush.TerrainCity") : Ui.Brush("Brush.Terrain" + cls);
                        if (fill == null) fill = _blocked;
                        _brushes[cls] = fill;
                    }
                    dc.DrawRectangle(fill, null, new Rect(pad + x * (size + pad), pad + y * (size + pad), size, size));
                }
            }

            var vp = new Rect(ActualWidth * 0.20, ActualHeight * 0.16, ActualWidth * 0.58, ActualHeight * 0.64);
            dc.DrawRectangle(null, new Pen(Ui.Brush("Brush.CursorStroke"), 1.5), vp);
        }
    }
}