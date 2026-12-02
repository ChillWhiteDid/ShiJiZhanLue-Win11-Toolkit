using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TgsEdit.App.Infrastructure;

namespace TgsEdit.App.Dialogs
{
    /// <summary>
    /// 写入确认对话框（设计稿 write-dialog.html）：摘要 + 改动清单 + 写盘管线 + 预演结果。
    /// 只做确认，不执行写盘；Enter=写入，Esc=取消。
    /// </summary>
    public partial class WriteConfirmDialog : Window
    {
        public WriteConfirmDialog(Window owner, string title, string filePath, long sizeBytes,
            List<KeyValuePair<string, int>> summary, List<string[]> changes, string dryRunNote)
        {
            InitializeComponent();
            if (owner != null) Owner = owner;
            TitleText.Text = title;
            SubText.Text = "按字段写回原文件；写入前自动备份，失败不会替换目标文件。";
            PathText.Text = filePath + "　·　" + sizeBytes.ToString("N0") + " B";

            SummaryGrid.Children.Clear();
            if (summary != null)
            {
                foreach (KeyValuePair<string, int> pair in summary)
                {
                    SummaryGrid.Children.Add(SummaryBox(pair.Key, pair.Value.ToString("N0"), false));
                }
            }

            ChangesPanel.Children.Clear();
            bool hasChanges = changes != null && changes.Count > 0;
            ChangesHost.Visibility = hasChanges ? Visibility.Visible : Visibility.Collapsed;
            if (hasChanges)
            {
                foreach (string[] row in changes)
                {
                    if (row == null || row.Length < 2) continue;
                    var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var kind = new TextBlock
                    {
                        Text = row[0],
                        FontSize = 11,
                        Foreground = Ui.Brush("Brush.Text3"),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    grid.Children.Add(kind);
                    var text = new TextBlock
                    {
                        Text = row[1],
                        FontSize = 12,
                        Foreground = Ui.Brush("Brush.Text2"),
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        Margin = new Thickness(0, 0, 10, 0)
                    };
                    Grid.SetColumn(text, 1);
                    grid.Children.Add(text);
                    var detail = new TextBlock
                    {
                        Text = row.Length > 2 ? row[2] : string.Empty,
                        FontSize = 11,
                        FontFamily = Ui.Font("Font.Mono"),
                        Foreground = Ui.Brush("Brush.Trace"),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(detail, 2);
                    grid.Children.Add(detail);
                    ChangesPanel.Children.Add(grid);
                }
            }

            DryRunText.Text = dryRunNote ?? string.Empty;
        }

        private static FrameworkElement SummaryBox(string key, string value, bool warn)
        {
            var border = new Border
            {
                Background = Ui.Brush("Brush.Surface2"),
                BorderBrush = Ui.Brush("Brush.LineSoft"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(10, 6, 10, 7),
                Margin = new Thickness(0, 0, 6, 0)
            };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = key,
                FontSize = 11,
                Foreground = Ui.Brush(warn ? "Brush.Warn" : "Brush.Text2")
            });
            stack.Children.Add(new TextBlock
            {
                Text = value,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Foreground = Ui.Brush("Brush.Text"),
                Margin = new Thickness(0, 2, 0, 0)
            });
            border.Child = stack;
            return border;
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { DialogResult = true; e.Handled = true; }
            else if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; }
        }
    }
}