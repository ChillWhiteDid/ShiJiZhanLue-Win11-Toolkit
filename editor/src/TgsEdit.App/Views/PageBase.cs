using System.Windows.Controls;
using TgsEdit.App.ViewModels;

namespace TgsEdit.App.Views
{
    /// <summary>
    /// 页面基类。每屏自己决定标题栏当前文件、状态栏四段文字与是否显示绿点；
    /// Shell 在切页时读取这些属性（设计稿 §4 外壳 / §7 状态与反馈）。
    /// </summary>
    public class PageBase : UserControl
    {
        /// <summary>由 ShellViewModel 在切页时注入。</summary>
        public ShellViewModel Shell { get; internal set; }

        /// <summary>标题栏右侧「/ 当前文件」；null 表示不显示。</summary>
        public virtual string TitleBarFile
        {
            get { return Shell != null && Shell.Game != null ? Shell.Game.RootPath : null; }
        }

        /// <summary>标题栏文件名前是否显示「有未保存改动」小圆点。</summary>
        public virtual bool TitleFileEdited
        {
            get { return false; }
        }

        public virtual string StatusLeft
        {
            get { return TitleBarFile ?? "未打开文件"; }
        }

        public virtual string StatusMid
        {
            get { return string.Empty; }
        }

        /// <summary>状态栏右侧的补充信息（如「解析 23/23 无损往返」），空则不显示。</summary>
        public virtual string StatusExtra
        {
            get { return string.Empty; }
        }

        public virtual string StatusDotText
        {
            get { return string.Empty; }
        }

        public virtual bool StatusDotVisible
        {
            get { return false; }
        }

        public virtual string StatusRight
        {
            get { return Shell != null ? Shell.VersionText : "v2.0"; }
        }

        public virtual void OnActivated()
        {
        }

        public virtual void OnDeactivated()
        {
        }
    }
}