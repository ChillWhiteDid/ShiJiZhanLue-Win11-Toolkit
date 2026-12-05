using System;

namespace TgsEdit.Core.RandomMap
{
    /// <summary>
    /// 随机地图生成选项（随机地图生成方案 §2.1 / §9.1）。
    /// 只描述「用户想要什么」；地形/城市/道路/部队算法全部在 <see cref="RandomMapGenerator"/>。
    /// 不包含胜利条件（本版不改胜利条件）。
    /// </summary>
    public sealed class RandomMapOptions
    {
        /// <summary>任务标题，写入 .mis +0x0000（GBK，≤ 0x3FF B）。</summary>
        public string Title = string.Empty;

        /// <summary>任务文件名（不含扩展名，只允许 ASCII 字母/数字/下划线/短横线）。</summary>
        public string FileName = string.Empty;

        /// <summary>是否生成海洋（false = 全陆地，不出现 b1=4）。</summary>
        public bool IncludeOcean = true;

        /// <summary>我方城市数量（玩家阵营 = 源任务 +0x10C4）。</summary>
        public int PlayerCityCount;

        /// <summary>敌方城市数量（敌方阵营由源任务推断）。</summary>
        public int EnemyCityCount;

        /// <summary>开场介绍（.mis +0x0400，GBK，≤ 0x3FF B）。</summary>
        public string Brief = string.Empty;

        /// <summary>胜利介绍（.mis +0x0800，只是文案）。</summary>
        public string Victory = string.Empty;

        /// <summary>失败介绍（.mis +0x0C00，只是文案）。</summary>
        public string Defeat = string.Empty;

        /// <summary>是否包含初始兵力（每个城市周围 6 格；源任务没有单位记录时禁用）。</summary>
        public bool IncludeStartingUnits = true;

        /// <summary>随机种子；同选项 + 同种子 → 逐字节一致。</summary>
        public int Seed;

        /// <summary>城市总数（我方 + 敌方）。</summary>
        public int TotalCityCount
        {
            get { return PlayerCityCount + EnemyCityCount; }
        }
    }
}