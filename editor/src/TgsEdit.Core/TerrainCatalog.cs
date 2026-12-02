using System;
using System.Collections.Generic;
using System.IO;

namespace TgsEdit.Core
{
    /// <summary>
    /// 地形分类 / 贴图名 / 通行索引。依据：doc\editor\mis-任务关卡格式.md
    /// §4.2（单元格 5 字节）、§4.2.1（渲染取库/取帧）、§4.1（FUN_0041D2F0 地形索引）。
    /// 这里只做「字节 → 语义」的查表，不含任何 UI 逻辑。
    /// </summary>
    public static class TerrainCatalog
    {
        /// <summary>渲染类别 0..11 的显示名（与 tokens.css --terrain-0..11 顺序一致）。</summary>
        public static readonly string[] RenderNames =
        {
            "农田", "旱地", "沙地", "雪地", "水面", "海岸",
            "灌木", "森林", "河流", "道路", "铁路", "桥梁"
        };

        /// <summary>渲染类别 0..11 对应的 .pa1 贴图名。</summary>
        public static readonly string[] RenderPaks =
        {
            "Terrain_Full", "Terrain_Earth", "Terrain_Desert", "Terrain_Snow",
            "Terrain_Sea", "Terrain_Hill", "Terrain_Tree", "Terrain_River",
            "Terrain_Road", "Terrain_Rail", "Terrain_Bridge", "Terrain_City"
        };

        public static readonly string[] BaseNames = { "农田", "旱地", "沙地", "雪地", "水面" };
        public static readonly string[] BasePaks = { "Terrain_Full", "Terrain_Earth", "Terrain_Desert", "Terrain_Snow", "Terrain_Sea" };

        /// <summary>地物覆盖 b3 的显示名（0 / 5..11 有定义，其余保留显示数值）。</summary>
        public static string CoverName(byte b3)
        {
            switch (b3)
            {
                case 0: return "无";
                case 5: return "灌木";
                case 6: return "森林";
                case 7: return "河流";
                case 8: return "道路";
                case 9: return "铁路";
                case 10: return "桥梁";
                case 11: return "城市地面";
                default: return "未知(" + b3 + ")";
            }
        }

        /// <summary>渲染类别：综合基础地表/水面标记/地物覆盖，返回 0..11（城市地面按桥梁色之前的 11 处理）。</summary>
        public static int RenderClass(byte b1, byte b2, byte b3)
        {
            if (b3 >= 5)
            {
                if (b3 <= 10) return b3 + 1;     // 5..10 → 6..11
                return 11;                       // 城市地面：用桥梁库里同位置的 City.pa1
            }
            if (b1 <= 3) return b1;
            if (b1 == 4) return b2 != 0 ? 5 : 4; // 水面：有附属标记=海岸/可通航
            return -1;
        }

        public static string RenderName(byte b1, byte b2, byte b3)
        {
            if (b3 == 11) return "城市地面";   // City 贴图，但地形索引为 -1（不可通行）
            int c = RenderClass(b1, b2, b3);
            return c >= 0 && c < RenderNames.Length ? RenderNames[c] : "未知";
        }

        /// <summary>基础层贴图名（按 §4.2.1 取库规则）。</summary>
        public static string BasePak(byte b1, byte b2, byte b3)
        {
            if (b1 == 0 && b2 == 0) return "Terrain_Full";
            if (b1 == 4) return "Terrain_Sea";
            if (b1 >= 1 && b1 <= 3 && b2 == 0) return "Terrain_Full";
            if (b1 >= 1 && b1 <= 3) return BasePaks[b1];
            return "Terrain_Full";
        }

        /// <summary>基础层帧号（按 §4.2.1）。</summary>
        public static int BaseFrame(byte b0, byte b1, byte b2, byte b3)
        {
            if (b1 == 0 || b2 == 0) return b1 * 4 + (b0 % 4);
            return b2;
        }

        /// <summary>水面动画相位（b0 % 4 选择 Sea / Sea_1..3）。</summary>
        public static int WaterPhase(byte b0)
        {
            return b0 % 4;
        }

        /// <summary>地物层贴图名；b3 &lt; 5 时返回 null（无地物层）。</summary>
        public static string CoverPak(byte b3)
        {
            switch (b3)
            {
                case 5: return "Terrain_Hill";
                case 6: return "Terrain_Tree";
                case 7: return "Terrain_River";
                case 8: return "Terrain_Road";
                case 9: return "Terrain_Rail";
                case 10: return "Terrain_Bridge";
                case 11: return "Terrain_City";
                default: return null;
            }
        }

        /// <summary>
        /// 地形索引 0..11（-1=不可通行），复刻 FUN_0041D2F0：
        /// b3==1→6；b3&gt;4→(5..10 内 b3+1，否则 -1)；b1&lt;=3→b1；b1==4→(b2!=0?5:-1)。
        /// </summary>
        public static int TerrainIndex(byte b1, byte b2, byte b3)
        {
            if (b3 == 1) return 6;
            if (b3 > 4)
            {
                if (b3 >= 5 && b3 <= 10) return b3 + 1;
                return -1;
            }
            if (b1 <= 3) return b1;
            if (b1 == 4) return b2 != 0 ? 5 : -1;
            return -1;
        }

        /// <summary>地面是否可通行（地形索引 &gt;= 0）。</summary>
        public static bool IsPassable(byte b1, byte b2, byte b3)
        {
            return TerrainIndex(b1, b2, b3) >= 0;
        }

        /// <summary>地形索引 0..11 的显示名（与渲染类别名一致；-1 返回「不可行」）。</summary>
        public static string IndexName(int index)
        {
            if (index < 0) return "不可行";
            return index < RenderNames.Length ? RenderNames[index] : "未知";
        }
    }
}