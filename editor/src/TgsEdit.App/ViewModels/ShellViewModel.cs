using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using TgsEdit.App.Infrastructure;
using TgsEdit.App.Services;
using TgsEdit.App.Views;
using TgsEdit.Core;

namespace TgsEdit.App.ViewModels
{
    /// <summary>外壳 ViewModel：导航、当前页面、游戏目录、标题栏/状态栏文字。</summary>
    public sealed class ShellViewModel : ObservableObject
    {
        public AppSettings Settings { get; private set; }

        public ObservableCollection<NavEntry> TopNav { get; private set; }
        public ObservableCollection<NavEntry> BottomNav { get; private set; }

        private readonly Dictionary<string, NavEntry> _navByKey = new Dictionary<string, NavEntry>(StringComparer.Ordinal);

        private GameDirectoryInfo _game;
        public GameDirectoryInfo Game
        {
            get { return _game; }
            private set
            {
                if (Set(ref _game, value))
                {
                    Raise("HasGame");
                    Raise("DataMfmCountText");
                    Raise("StatusVersion");
                }
            }
        }

        public bool HasGame { get { return _game != null; } }

        private PageBase _currentPage;
        public PageBase CurrentPage
        {
            get { return _currentPage; }
            private set
            {
                if (Set(ref _currentPage, value))
                {
                    Raise("TitleBarFile");
                    Raise("TitleFileEdited");
                    Raise("TitleBarSeparatorVisible");
                    Raise("StatusLeft");
                    Raise("StatusMid");
                    Raise("StatusExtra");
                    Raise("StatusDotText");
                    Raise("StatusRight");
                    Raise("StatusDotVisible");
                }
            }
        }

        public string AppName { get { return "世纪战略 · 数据编辑器"; } }
        public string VersionText { get { return "v" + App.AppVersion; } }

        public string TitleBarFile
        {
            get
            {
                if (_currentPage == null) return string.Empty;
                string f = _currentPage.TitleBarFile;
                return f ?? string.Empty;
            }
        }

        public bool TitleBarSeparatorVisible { get { return TitleBarFile.Length > 0; } }

        public bool TitleFileEdited
        {
            get { return _currentPage != null && _currentPage.TitleFileEdited; }
        }

        /// <summary>页面内数据变化后，让标题栏/状态栏重新取值。</summary>
        public void RefreshStatus()
        {
            Raise("TitleBarFile");
            Raise("TitleFileEdited");
            Raise("StatusLeft");
            Raise("StatusMid");
            Raise("StatusExtra");
            Raise("StatusDotText");
            Raise("StatusRight");
            Raise("StatusDotVisible");
        }

        public string StatusLeft
        {
            get { return _currentPage != null ? _currentPage.StatusLeft : "未打开文件"; }
        }

        public string StatusMid
        {
            get { return _currentPage != null ? _currentPage.StatusMid : string.Empty; }
        }

        public string StatusExtra
        {
            get { return _currentPage != null ? _currentPage.StatusExtra : string.Empty; }
        }

        public string StatusDotText
        {
            get { return _currentPage != null ? _currentPage.StatusDotText : string.Empty; }
        }

        public bool StatusDotVisible
        {
            get { return _currentPage != null && _currentPage.StatusDotVisible; }
        }

        public string StatusRight
        {
            get { return _currentPage != null ? _currentPage.StatusRight : VersionText; }
        }

        public string DataMfmCountText
        {
            get { return _game != null && _game.MfmFileCount > 0 ? _game.MfmFileCount.ToString() : string.Empty; }
        }

        public ICommand NavigateCommand { get; private set; }
        public ICommand OpenGameFolderCommand { get; private set; }
        public ICommand RefreshCommand { get; private set; }

        public ShellViewModel(AppSettings settings)
        {
            Settings = settings ?? new AppSettings();
            BuildNav();

            NavigateCommand = new RelayCommand(delegate(object parameter)
            {
                var entry = parameter as NavEntry;
                if (entry != null && !entry.IsGroup) NavigateTo(entry.Key);
            });

            OpenGameFolderCommand = new RelayCommand(delegate(object parameter) { OpenGameFolder(); });

            RefreshCommand = new RelayCommand(delegate(object parameter)
            {
                if (_game != null) LoadGameDirectory(_game.RootPath, true);
            });

            if (!string.IsNullOrWhiteSpace(Settings.LastGameDir))
            {
                string probeError;
                Game = GameLocator.Probe(Settings.LastGameDir, out probeError);
            }

            NavigateTo("start");
        }

        private void BuildNav()
        {
            TopNav = new ObservableCollection<NavEntry>();
            BottomNav = new ObservableCollection<NavEntry>();

            AddTop(new NavEntry("group-game", "游戏数据（只读源）", null, null, true));
            AddTop(new NavEntry("game-folder", "游戏目录", "folder"));
            AddTop(new NavEntry("units", "单位数值", "units", ".ren"));
            AddTop(new NavEntry("image-assets", "图像资源", "pak", ".pak"));

            AddTop(new NavEntry("group-task", "任务与存档", null, null, true));
            AddTop(new NavEntry("level-terrain", "任务关卡", "map", ".mis"));
            AddTop(new NavEntry("save", "存档", "save", ".Tgs"));

            AddTop(new NavEntry("group-container", "容器浏览", null, null, true));
            AddTop(new NavEntry("data1-mfm", "data1.mfm", "grid", string.Empty));

            BottomNav.Add(new NavEntry("settings", "偏好设置", "sliders"));
            BottomNav.Add(new NavEntry("start", "关于", "info"));
            RegisterBottomUsingTop();

            // 底部两项也要进导航索引（否则「关于/偏好设置」无法高亮）
            foreach (NavEntry e in BottomNav) _navByKey[e.Key] = e;
        }

        private void RegisterBottomUsingTop()
        {
        }

        private void AddTop(NavEntry entry)
        {
            TopNav.Add(entry);
            if (!entry.IsGroup) _navByKey[entry.Key] = entry;
        }

        private void RegisterBottom(NavEntry entry)
        {
            BottomNav.Add(entry);
            if (!entry.IsGroup) _navByKey[entry.Key] = entry;
        }

        /// <summary>按导航键切页；同组子页（地形/城市/单位/摘要、存档/城市）也走这里。</summary>
        public void NavigateTo(string key)
        {
            if (string.IsNullOrEmpty(key)) key = "start";

            Infrastructure.IConfirmLeave confirm = _currentPage as Infrastructure.IConfirmLeave;
            if (confirm != null && !confirm.ConfirmLeave("切换页面")) return;

            NavEntry highlight = ResolveHighlight(key);
            foreach (NavEntry e in _navByKey.Values) e.IsCurrent = false;
            if (highlight != null) highlight.IsCurrent = true;

            if (_currentPage != null) _currentPage.OnDeactivated();

            PageBase page = CreatePage(key);
            page.Shell = this;
            CurrentPage = page;
            page.OnActivated();
        }

        private NavEntry ResolveHighlight(string key)
        {
            // 关卡组：地形/城市/单位/摘要 都高亮「任务关卡」
            if (key == "level-terrain" || key == "level-cities" || key == "level-units" || key == "level-brief")
                key = "level-terrain";
            // 存档组：头部/城市 都高亮「存档」
            if (key == "save" || key == "save-cities") key = "save";

            NavEntry e;
            return _navByKey.TryGetValue(key, out e) ? e : null;
        }

        private PageBase CreatePage(string key)
        {
            switch (key)
            {
                case "start":
                    return new StartPage();
                case "game-folder":
                    return new GameFolderPage();
                case "level-terrain":
                    return new LevelTerrainPage();
                case "level-cities":
                    return new LevelCitiesPage();
                case "level-brief":
                    return new LevelBriefPage();
                case "level-units":
                    return new LevelUnitsPage();
                case "save":
                    return new SavePage();
                case "save-cities":
                    return new SaveCitiesPage();
                case "units":
                    return new UnitsPage();
                case "image-assets":
                    return new ImageAssetsPage();
                case "data1-mfm":
                    return new Data1MfmPage();
                case "settings":
                    return new SettingsPage();
                case "about":
                    return new AboutPage();
                default:
                    NavEntry nav;
                    _navByKey.TryGetValue(key, out nav);
                    return new PlaceholderPage(key, nav != null ? nav.Title : key);
            }
        }

        /// <summary>弹系统文件夹选择器；识别成功后记住目录并刷新。</summary>
        public bool OpenGameFolder()
        {
            string initial = null;
            if (!string.IsNullOrWhiteSpace(Settings.LastBrowseDir) && Directory.Exists(Settings.LastBrowseDir))
                initial = Settings.LastBrowseDir;
            else if (!string.IsNullOrWhiteSpace(Settings.LastGameDir))
                initial = Path.GetDirectoryName(Settings.LastGameDir);

            string selected;
            if (!FolderPicker.PickFolder(Application.Current.MainWindow,
                    "选择《世纪战略》游戏目录（含 Tgs.exe）", initial, out selected))
            {
                return false;
            }

            // 记住本次浏览位置：下次从所选目录的上一级开始，方便在同级目录里切换。
            Settings.LastBrowseDir = Path.GetDirectoryName(selected) ?? selected;
            Settings.Save();
            return LoadGameDirectory(selected, false);
        }

        /// <summary>探测并记住游戏目录；失败弹提示，不影响当前页面。</summary>
        public bool LoadGameDirectory(string path, bool forceNavigate)
        {
            string error;
            GameDirectoryInfo info = GameLocator.Probe(path, out error);
            if (info == null)
            {
                MessageBox.Show(error ?? "无法识别该目录。", "不能打开游戏目录",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            Game = info;
            Settings.LastGameDir = info.RootPath;
            Settings.Save();

            if (forceNavigate || _currentPage is StartPage || _currentPage is GameFolderPage)
                NavigateTo("game-folder");

            return true;
        }

        public void GoToStart()
        {
            NavigateTo("start");
        }
    }
}