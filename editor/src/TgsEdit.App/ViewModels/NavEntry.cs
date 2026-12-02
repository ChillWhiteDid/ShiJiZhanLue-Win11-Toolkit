using System;
using TgsEdit.App.Infrastructure;

namespace TgsEdit.App.ViewModels
{
    /// <summary>
    /// 左侧导航的一项。IsGroup=true 时只渲染分组标题（不可点击）；
    /// 组内项目由 Key 决定跳转目标（见 编辑器UI开发说明.md §2 导航跳转表）。
    /// </summary>
    public sealed class NavEntry : ObservableObject
    {
        public NavEntry(string key, string title, string icon, string count = null, bool isGroup = false)
        {
            Key = key;
            Title = title;
            Icon = icon;
            Count = count;
            IsGroup = isGroup;
        }

        public string Key { get; private set; }
        public string Title { get; private set; }
        public string Icon { get; private set; }
        public string Count { get; private set; }
        public bool IsGroup { get; private set; }

        private bool _isCurrent;
        public bool IsCurrent
        {
            get { return _isCurrent; }
            set { Set(ref _isCurrent, value); }
        }

        public override string ToString()
        {
            return Title;
        }
    }
}