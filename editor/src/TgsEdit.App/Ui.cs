using System.Windows;
using System.Windows.Media;

namespace TgsEdit.App
{
    /// <summary>访问主题资源的短路径（代码构建 UI 时用，避免每处 Application.Current.FindResource）。</summary>
    public static class Ui
    {
        public static T Res<T>(string key)
        {
            object value = Application.Current != null ? Application.Current.TryFindResource(key) : null;
            return value is T ? (T)value : default(T);
        }

        public static Brush Brush(string key)
        {
            return Res<Brush>(key) ?? Brushes.Gray;
        }

        public static Style Style(string key)
        {
            return Res<Style>(key);
        }

        public static FontFamily Font(string key)
        {
            return Res<FontFamily>(key) ?? new FontFamily("Segoe UI");
        }

        public static double Size(string key)
        {
            return Res<double>(key);
        }
    }
}