using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using TgsEdit.Core;

namespace TgsEdit.App.Services
{
    /// <summary>从游戏根目录 backup\ 选择某个文件的 .bak 备份；选择后回调完整路径。</summary>
    public static class BackupRestore
    {
        public static void ShowPicker(FrameworkElement anchor, string gameRoot, string targetPath, Action<string> onPick)
        {
            if (anchor == null || string.IsNullOrEmpty(gameRoot) || string.IsNullOrEmpty(targetPath)) return;
            Window owner = Window.GetWindow(anchor);
            string dir = Path.Combine(gameRoot, "backup");
            if (!Directory.Exists(dir))
            {
                MessageBox.Show(owner, "游戏根目录的 backup\\ 文件夹不存在。", "备份恢复",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string name = Path.GetFileName(targetPath);
            string[] files = Directory.GetFiles(dir, name + ".*.bak", SearchOption.TopDirectoryOnly);
            if (files.Length == 0)
            {
                MessageBox.Show(owner, "backup\\ 中没有 " + name + " 的备份。", "备份恢复",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            Array.Sort(files, delegate(string a, string b)
            {
                return File.GetLastWriteTime(b).CompareTo(File.GetLastWriteTime(a));
            });

            var popup = new Popup
            {
                PlacementTarget = anchor,
                Placement = PlacementMode.Bottom,
                StaysOpen = false,
                AllowsTransparency = true,
                PopupAnimation = PopupAnimation.Fade
            };
            var border = new Border
            {
                Background = Ui.Brush("Brush.Surface2"),
                BorderBrush = Ui.Brush("Brush.LineStrong"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(4),
                Margin = new Thickness(0, 4, 0, 0)
            };
            var panel = new StackPanel { Width = 420 };
            foreach (string file in files)
            {
                string captured = file;
                var button = new Button
                {
                    Style = Ui.Style("MenuItemButton"),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                var content = new StackPanel();
                content.Children.Add(new TextBlock
                {
                    Text = Path.GetFileName(captured),
                    FontSize = 13,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                content.Children.Add(new TextBlock
                {
                    Text = FormatUtil.Size(new FileInfo(captured).Length) + " · " +
                           File.GetLastWriteTime(captured).ToString("yyyy-MM-dd HH:mm:ss"),
                    FontSize = 11,
                    Foreground = Ui.Brush("Brush.Text3")
                });
                button.Content = content;
                button.Click += delegate
                {
                    popup.IsOpen = false;
                    if (onPick != null) onPick(captured);
                };
                panel.Children.Add(button);
            }
            border.Child = panel;
            popup.Child = border;
            popup.IsOpen = true;
        }
    }
}