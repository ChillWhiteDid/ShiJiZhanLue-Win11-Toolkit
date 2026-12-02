using System;
using System.Windows;
using System.Windows.Media;

namespace TgsEdit.App.Controls
{
    /// <summary>
    /// 线性图标：把 Theme\Icons.xaml 里的 24×24 Geometry 缩放到控件尺寸并用描边画出来。
    /// 用法：&lt;c:IconPresenter Data="{StaticResource Icon.i-folder}" Width="16" Height="16"
    /// Stroke="{StaticResource Brush.Text2}" /&gt;
    /// </summary>
    public sealed class IconPresenter : FrameworkElement
    {
        public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
            "Data", typeof(Geometry), typeof(IconPresenter),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
            "Stroke", typeof(Brush), typeof(IconPresenter),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
            "StrokeThickness", typeof(double), typeof(IconPresenter),
            new FrameworkPropertyMetadata(1.75, FrameworkPropertyMetadataOptions.AffectsRender));

        public Geometry Data
        {
            get { return (Geometry)GetValue(DataProperty); }
            set { SetValue(DataProperty, value); }
        }

        public Brush Stroke
        {
            get { return (Brush)GetValue(StrokeProperty); }
            set { SetValue(StrokeProperty, value); }
        }

        public double StrokeThickness
        {
            get { return (double)GetValue(StrokeThicknessProperty); }
            set { SetValue(StrokeThicknessProperty, value); }
        }

        protected override void OnRender(DrawingContext dc)
        {
            Geometry geo = Data;
            if (geo == null) return;

            double w = ActualWidth;
            double h = ActualHeight;
            if (w <= 0 || h <= 0) return;

            // 设计稿图标是 24×24 网格；等比缩放到控件尺寸并居中
            double scale = Math.Min(w / 24.0, h / 24.0);
            double dx = (w - 24.0 * scale) / 2.0;
            double dy = (h - 24.0 * scale) / 2.0;

            Brush brush = Stroke ?? Brushes.Gray;
            var pen = new Pen(brush, StrokeThickness)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };

            dc.PushTransform(new TranslateTransform(dx, dy));
            dc.PushTransform(new ScaleTransform(scale, scale));
            dc.DrawGeometry(null, pen, geo);
            dc.Pop();
            dc.Pop();
        }
    }
}