using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace TgsEdit.App.Controls
{
    /// <summary>雷达图的一个轴：标签、当前值、归一化上限。</summary>
    public sealed class RadarAxis
    {
        public string Label { get; set; }
        public double Value { get; set; }
        public double Max { get; set; }
        public bool Impassable { get; set; }

        public RadarAxis(string label, double value, double max)
        {
            Label = label;
            Value = value;
            Max = max <= 0 ? 1 : max;
        }
    }

    /// <summary>
    /// 轻量雷达图（无第三方依赖）：按 Axis.Max 归一化绘制多边形；
    /// 用于单位能力面板与 12 种地形移动消耗展示。
    /// </summary>
    public sealed class RadarChartView : FrameworkElement
    {
        private IList<RadarAxis> _axes;
        private bool _showValues;

        public string EmptyText { get; set; }
        public bool ShowValues
        {
            get { return _showValues; }
            set { _showValues = value; InvalidateVisual(); }
        }

        public IList<RadarAxis> Axes
        {
            get { return _axes; }
            set { _axes = value; InvalidateVisual(); }
        }

        public RadarChartView()
        {
            SnapsToDevicePixels = false;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            double width = double.IsInfinity(availableSize.Width) ? 360 : Math.Min(availableSize.Width, 420);
            double height = double.IsInfinity(availableSize.Height) ? 300 : Math.Max(180, availableSize.Height);
            return new Size(width, height);
        }

        protected override void OnRender(DrawingContext dc)
        {
            IList<RadarAxis> axes = Axes;
            if (axes == null || axes.Count < 3)
            {
                DrawEmpty(dc);
                return;
            }

            double width = ActualWidth;
            double height = ActualHeight;
            if (width < 80 || height < 80) return;

            double cx = width / 2.0;
            double cy = height / 2.0;
            // 20 轴时标签会在圆周外占 1~2 行，预留更大的边距；轴少时收紧。
            double labelPad = axes.Count > 14 ? 40 : 30;
            double radius = Math.Min((width - labelPad * 2) / 2.0, (height - labelPad * 2) / 2.0);
            if (radius < 30) return;

            Brush line = Ui.Brush("Brush.LineSoft") ?? Brushes.DimGray;
            Brush axisLine = Ui.Brush("Brush.Text3") ?? Brushes.Gray;
            Pen gridPen = new Pen(WithOpacity(line, 0.55), 1);
            Pen spokePen = new Pen(WithOpacity(axisLine, 0.35), 1);
            Brush primary = Ui.Brush("Brush.Primary") ?? Brushes.DodgerBlue;
            Pen outline = new Pen(primary, 1.6);
            Brush fill = new SolidColorBrush(Color.FromArgb(46,
                ((SolidColorBrush)primary).Color.R, ((SolidColorBrush)primary).Color.G, ((SolidColorBrush)primary).Color.B));

            int count = axes.Count;
            double start = -Math.PI / 2.0;
            double step = Math.PI * 2.0 / count;

            // 网格环
            for (int ring = 1; ring <= 4; ring++)
            {
                double r = radius * ring / 4.0;
                var geometry = new StreamGeometry();
                using (StreamGeometryContext g = geometry.Open())
                {
                    for (int i = 0; i < count; i++)
                    {
                        double angle = start + step * i;
                        Point p = new Point(cx + Math.Cos(angle) * r, cy + Math.Sin(angle) * r);
                        if (i == 0) g.BeginFigure(p, false, true);
                        else g.LineTo(p, true, false);
                    }
                }
                geometry.Freeze();
                dc.DrawGeometry(null, gridPen, geometry);
            }

            // 轴线
            for (int i = 0; i < count; i++)
            {
                double angle = start + step * i;
                dc.DrawLine(spokePen,
                    new Point(cx, cy),
                    new Point(cx + Math.Cos(angle) * radius, cy + Math.Sin(angle) * radius));
            }

            // 数据多边形
            var data = new StreamGeometry();
            using (StreamGeometryContext g = data.Open())
            {
                for (int i = 0; i < count; i++)
                {
                    RadarAxis axis = axes[i];
                    double ratio = Math.Max(0, Math.Min(1, axis.Value / axis.Max));
                    if (axis.Impassable) ratio = 0;
                    double angle = start + step * i;
                    Point p = new Point(cx + Math.Cos(angle) * radius * ratio, cy + Math.Sin(angle) * radius * ratio);
                    if (i == 0) g.BeginFigure(p, true, true);
                    else g.LineTo(p, true, false);
                }
            }
            data.Freeze();
            dc.DrawGeometry(fill, outline, data);

            // 轴标签（20 轴时交替两圈减少重叠）
            Brush labelBrush = Ui.Brush("Brush.Text2") ?? Brushes.Gainsboro;
            Brush warnBrush = Ui.Brush("Brush.Warn") ?? Brushes.OrangeRed;
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            for (int i = 0; i < count; i++)
            {
                RadarAxis axis = axes[i];
                double angle = start + step * i;
                double labelRadius = radius + (count > 14 && (i & 1) == 1 ? 24 : 10);
                string text = axis.Label;
                if (ShowValues)
                    text += axis.Impassable ? " ×" : " " + axis.Value.ToString("0", CultureInfo.InvariantCulture);

                var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface("Microsoft YaHei UI"), 10, axis.Impassable ? warnBrush : labelBrush, dpi);
                double lx = cx + Math.Cos(angle) * labelRadius;
                double ly = cy + Math.Sin(angle) * labelRadius;
                double cos = Math.Cos(angle);
                double sin = Math.Sin(angle);
                double ox = cos < -0.25 ? -ft.Width : (cos > 0.25 ? 0 : -ft.Width / 2);
                double oy = sin < -0.25 ? -ft.Height : (sin > 0.25 ? -ft.Height : -ft.Height / 2);
                dc.DrawText(ft, new Point(lx + ox, ly + oy));
            }

            dc.DrawEllipse(primary, null, new Point(cx, cy), 2.2, 2.2);
        }

        private void DrawEmpty(DrawingContext dc)
        {
            double width = ActualWidth > 0 ? ActualWidth : 320;
            double height = ActualHeight > 0 ? ActualHeight : 100;
            string text = string.IsNullOrEmpty(EmptyText) ? "无数据" : EmptyText;
            var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface("Microsoft YaHei UI"), 11, Ui.Brush("Brush.Text3") ?? Brushes.Gray,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(ft, new Point((width - ft.Width) / 2, (height - ft.Height) / 2));
        }

        private static Brush WithOpacity(Brush brush, double opacity)
        {
            if (brush == null) return Brushes.Gray;
            var solid = brush as SolidColorBrush;
            if (solid == null) return brush;
            return new SolidColorBrush(Color.FromArgb((byte)(solid.Color.A * opacity), solid.Color.R, solid.Color.G, solid.Color.B));
        }
    }
}