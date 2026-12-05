using System;
using System.Collections.Generic;
using System.Text;

namespace TgsEdit.Core.RandomMap
{
    /// <summary>
    /// 随机中文城市名（随机地图生成方案 §5.3）。
    /// 规则：2–4 个汉字、GBK ≤ 31 B、同图唯一、不使用生僻字/控制字符。
    /// 所有随机都来自调用方传入的 <see cref="Random"/>（保证同种子可复现）。
    /// </summary>
    public static class CityNameGenerator
    {
        // 首字：方位/形容词/自然物/祥瑞字（方案 §5.3 字库）
        private static readonly string[] FirstChars =
        {
            "东", "西", "南", "北", "新", "大", "小", "长", "清", "白",
            "金", "银", "铁", "石", "林", "河", "海", "山", "云", "风",
            "龙", "凤", "鹰", "狼", "青", "红", "黑", "高", "平", "安",
            "宁", "永", "兴"
        };

        // 中字（可空）：地形/建筑/水系
        private static readonly string[] MiddleChars =
        {
            "家", "水", "口", "门", "原", "平", "安", "宁", "兴", "盛",
            "昌", "隆", "山", "河", "湖", "海", "林", "石", "桥", "关",
            "阳", "阴", "州", "城", "堡", "镇", "港", "湾", "谷", "岭",
            "川", "驿"
        };

        // 尾字：聚落类型
        private static readonly string[] TailChars =
        {
            "城", "镇", "堡", "关", "港", "湾", "村", "寨", "驿", "州",
            "原", "川", "岭", "谷", "口", "门", "桥", "台", "仓", "营"
        };

        /// <summary>一次生成最多尝试次数；超过说明字库/唯一性条件互相冲突。</summary>
        public const int MaxAttempts = 5000;

        /// <summary>
        /// 生成一个不在 <paramref name="used"/> 里的城市名，并把它加入集合。
        /// 2 字（首+尾）/ 3 字（首+中+尾）/ 4 字（首+中+中+尾）随机。
        /// </summary>
        public static string Next(Random random, ISet<string> used)
        {
            if (random == null) throw new ArgumentNullException("random");
            if (used == null) used = new HashSet<string>();

            for (int attempt = 0; attempt < MaxAttempts; attempt++)
            {
                int roll = random.Next(100);
                int length = roll < 45 ? 2 : (roll < 85 ? 3 : 4);

                var sb = new StringBuilder(length);
                sb.Append(FirstChars[random.Next(FirstChars.Length)]);
                for (int i = 1; i < length - 1; i++)
                {
                    sb.Append(MiddleChars[random.Next(MiddleChars.Length)]);
                }
                sb.Append(TailChars[random.Next(TailChars.Length)]);

                string name = sb.ToString();
                if (!used.Contains(name))
                {
                    used.Add(name);
                    return name;
                }
            }

            throw new InvalidOperationException("城市名生成达到重试上限（" + MaxAttempts + " 次），请减少城市数量");
        }

        /// <summary>名字是否满足生成规则：2–4 个汉字（不含全角标点/控制字符）。</summary>
        public static bool IsValidName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length < 2 || name.Length > 4) return false;
            foreach (char c in name)
            {
                if (c < 0x4E00 || c > 0x9FFF) return false;
            }
            return true;
        }
    }
}