using System;

namespace TgsEdit.Core.RandomMap
{
    /// <summary>
    /// 一次随机地图生成的结果（随机地图生成方案 §9.1）。
    /// 生成只返回新 .mis 字节，绝不修改源任务；写盘由调用方（App）完成。
    /// </summary>
    public sealed class RandomMapResult
    {
        public bool Success;
        public string Error;

        /// <summary>非致命提示（模板回退、无敌方城市、我方无城市等）。</summary>
        public string[] Warnings = new string[0];

        /// <summary>实际使用的种子（内部重试时会递进；同输入仍可复现）。</summary>
        public int Seed;

        /// <summary>城市名示例（最多 6 个）。</summary>
        public string[] SampleCityNames = new string[0];

        public int GeneratedUnitCount;
        public int CityCount;
        public int LandCellCount;
        public int WaterCellCount;

        public uint PlayerTeam;
        public uint EnemyTeam;

        /// <summary>单位模板来源说明，例如「我方 t2（源任务单位 7）· 敌方 t1（源任务单位 3）」。</summary>
        public string TemplateNote = string.Empty;

        /// <summary>本次地形/间距条件下最多能放多少城市（供 UI 提示）。</summary>
        public int MaxCityEstimate;

        /// <summary>全新的 .mis 字节（不修改 source）。</summary>
        public byte[] NewMisBytes;

        /// <summary>目标文件名（不含扩展名）。</summary>
        public string FileName = string.Empty;

        /// <summary>地图宽高（沿用源任务）。</summary>
        public uint W;
        public uint H;

        /// <summary>陆地/水域占比（0..1），供摘要显示。</summary>
        public double LandRatio
        {
            get
            {
                int total = LandCellCount + WaterCellCount;
                return total <= 0 ? 0.0 : (double)LandCellCount / total;
            }
        }
    }
}