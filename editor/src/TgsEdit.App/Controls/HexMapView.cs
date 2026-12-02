using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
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

        private Geometry _hex;
        private DrawingBrush _stripes;
        private readonly Dictionary<int, Brush> _terrainBrushes = new Dictionary<int, Brush>();
        private readonly Dictionary<int, Brush> _teamBrushes = new Dictionary<int, Brush>();
        private Brush _blockedBrush;
        private Brush _cityInk;
        private Brush _cursorFill;
        private Brush _cursorStroke;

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
            return new Size(m.W * CellW + CellW, (m.H - 1) * RowStep + CellH + 2 * TopPad);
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

            int yEst = (int)Math.Floor((p.Y - TopPad - CellH / 2.0) / RowStep);
            for (int y = yEst - 1; y <= yEst + 1; y++)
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
            EventHandler<CellEventArgs> h = CellClicked;
            if (h != null) h(this, new CellEventArgs(x, y));
            e.Handled = true;
        }

        protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int x, y;
            if (!PointToCell(e.GetPosition(this), out x, out y)) return;
            EventHandler<CellEventArgs> h = CellHovered;
            if (h != null) h(this, new CellEventArgs(x, y));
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
            Brush b;
            if (_teamBrushes.TryGetValue(team, out b)) return b;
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
                    var body = new Rect(cx - 7.5, cy - 6, 15, 12);
                    dc.DrawRoundedRectangle(fill, new Pen(_cityInk, 1.5), body, 2, 2);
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
                    var body = new Rect(cx - size / 2, cy - size / 2, size, size);
                    Pen outline = lead
                        ? new Pen(_cursorStroke, 1.5)
                        : new Pen(_cityInk, 1.5);
                    dc.DrawRoundedRectangle(fill, outline, body, 3, 3);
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