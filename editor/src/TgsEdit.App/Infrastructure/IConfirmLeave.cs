using System.Windows;

namespace TgsEdit.App.Infrastructure
{
    /// <summary>有未保存改动、离开前需要确认的页面。</summary>
    public interface IConfirmLeave
    {
        /// <summary>返回 true 表示可以离开（无改动或用户确认丢弃）。</summary>
        bool ConfirmLeave(string action);
    }
}