using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace TgsEdit.App.Infrastructure
{
    /// <summary>「i-folder」这类图标键 → Theme\Icons.xaml 里的 Geometry（Icon.*）。</summary>
    public sealed class IconKeyToGeometryConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string key = value as string;
            if (string.IsNullOrEmpty(key)) return null;
            string resourceKey;
            if (key.StartsWith("Icon.", StringComparison.Ordinal)) resourceKey = key;
            else if (key.StartsWith("i-", StringComparison.Ordinal)) resourceKey = "Icon." + key;
            else resourceKey = "Icon.i-" + key;
            return Application.Current != null ? Application.Current.TryFindResource(resourceKey) as Geometry : null;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    /// <summary>左侧导航：分组标题与可点击项用不同模板。</summary>
    public sealed class NavTemplateSelector : DataTemplateSelector
    {
        public DataTemplate GroupTemplate { get; set; }
        public DataTemplate ItemTemplate { get; set; }

        public override DataTemplate SelectTemplate(object item, DependencyObject container)
        {
            var entry = item as ViewModels.NavEntry;
            if (entry != null && entry.IsGroup) return GroupTemplate;
            return ItemTemplate;
        }
    }
}