using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TgsEdit.App.Services;
using TgsEdit.Core;

namespace TgsEdit.App.Views
{
    /// <summary>开始页（设计稿 empty.html，v1 与「关于」共用）。</summary>
    public partial class StartPage : PageBase
    {
        public StartPage()
        {
            InitializeComponent();
        }

        public override string TitleBarFile
        {
            get { return null; }
        }

        public override string StatusLeft
        {
            get { return "未打开文件"; }
        }

        public override string StatusMid
        {
            get
            {
                GameDirectoryInfo g = Shell != null ? Shell.Game : null;
                if (g == null) return "解析引擎：.mis — · .Tgs — · .ren — · .pa1 —";
                return string.Format("数据：.mis {0} · .Tgs {1} · .ren 1 · .pa1 {2}",
                    g.TaskCount, g.SaveCount, g.MfmPa1Count);
            }
        }

        public override string StatusRight
        {
            get { return Shell != null ? Shell.VersionText : "v2.1"; }
        }

        public override void OnActivated()
        {
            RefreshUi();
        }

        private void RefreshUi()
        {
            GameDirectoryInfo game = Shell != null ? Shell.Game : null;

            DetectCard.Visibility = game != null ? Visibility.Visible : Visibility.Collapsed;
            if (game != null) DetectPath.Text = game.RootPath;

            ChipPanel.Children.Clear();
            if (game != null)
            {
                AddChip("Tgs.exe", "Chip.Ok", "Brush.Ok");
                AddChip("任务 " + game.TaskCount + " 关", "Chip", "Brush.Text2");
                AddChip("存档 " + game.SaveCount + " 档", "Chip", "Brush.Text2");
                AddChip("TgsUnit.ren", "Chip", "Brush.Text2");
            }

            var recent = Shell != null ? Shell.Settings.Recent : null;
            RecentList.ItemsSource = null;
            RecentList.ItemsSource = recent;
            bool hasRecent = recent != null && recent.Count > 0;
            RecentEmpty.Visibility = hasRecent ? Visibility.Collapsed : Visibility.Visible;
            ClearRecentButton.IsEnabled = hasRecent;
        }

        private void AddChip(string text, string borderStyle, string inkBrush)
        {
            var chip = new Border
            {
                Style = Ui.Style(borderStyle),
                Height = 18,
                Margin = new Thickness(0, 0, 6, 0)
            };
            chip.Child = new TextBlock
            {
                Text = text,
                Style = Ui.Style("Text.Chip"),
                Foreground = Ui.Brush(inkBrush)
            };
            ChipPanel.Children.Add(chip);
        }

        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            if (Shell != null) Shell.OpenGameFolder();
        }

        private void OpenMis_Click(object sender, RoutedEventArgs e)
        {
            if (Shell != null) Shell.NavigateTo("level-terrain");
        }

        private void OpenTgs_Click(object sender, RoutedEventArgs e)
        {
            if (Shell != null) Shell.NavigateTo("save");
        }

        private void UseDetected_Click(object sender, RoutedEventArgs e)
        {
            if (Shell != null) Shell.NavigateTo("game-folder");
        }

        private void ClearRecent_Click(object sender, RoutedEventArgs e)
        {
            if (Shell == null) return;
            Shell.Settings.Recent.Clear();
            Shell.Settings.Save();
            RefreshUi();
        }

        private void RecentItem_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            var entry = button != null ? button.Tag as RecentEntry : null;
            if (entry == null || Shell == null) return;

            switch ((entry.Kind ?? string.Empty).ToLowerInvariant())
            {
                case "tgs":
                    Shell.NavigateTo("save");
                    break;
                case "ren":
                    Shell.NavigateTo("units");
                    break;
                case "mfm":
                    Shell.NavigateTo("data1-mfm");
                    break;
                default:
                    Shell.NavigateTo("level-terrain");
                    break;
            }
        }
    }
}