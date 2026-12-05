using System;
using System.Collections.Generic;

namespace TgsEdit.Core.RandomMap
{
    /// <summary>odd-r 偏移坐标（奇数行右移半格）的一个格。</summary>
    public struct HexCoord
    {
        public int X;
        public int Y;

        public HexCoord(int x, int y)
        {
            X = x;
            Y = y;
        }

        public override string ToString()
        {
            return "(" + X + "," + Y + ")";
        }
    }

    /// <summary>
    /// 六角网格几何（唯一实现，随机地图生成与测试共用）。
    /// 依据 doc\editor\随机地图生成方案.md §3.4 与 App\Controls\HexMapView.cs 的投影：
    /// screenX = x * cellW + (y &amp; 1 ? cellW / 2 : 0)；screenY = y * rowStep。
    ///
    /// 邻格顺序固定为：W、E、NW、NE、SW、SE（bit0..bit5）。
    /// 这个顺序同时用于「道路/河流 b4 方向帧」的邻接掩码——b4 的经验映射表
    /// 就是按这个顺序从 23 个原版 .mis 统计出来的（见 RandomMapGenerator 注释）。
    /// </summary>
    public static class HexGrid
    {
        public const int NeighborCount = 6;

        /// <summary>邻格方向常量（与 <see cref="Neighbors"/> 的返回顺序一致）。</summary>
        public const int West = 0;
        public const int East = 1;
        public const int NorthWest = 2;
        public const int NorthEast = 3;
        public const int SouthWest = 4;
        public const int SouthEast = 5;

        /// <summary>方向名（调试/日志）。</summary>
        public static readonly string[] DirectionNames = { "W", "E", "NW", "NE", "SW", "SE" };

        /// <summary>
        /// 基础层 b2「边掩码」的侧位（原版语义）：bit0=W、bit1=SW、bit2=SE、bit3=E、bit4=NE、bit5=NW。
        /// 依据：Terrain_Sea/Earth/Desert/Snow 帧 1/2/4/8/16/32 的边朝向（导出核对），
        /// 以及原版 23 个 .mis 的统计——水面 b2 = 陆地邻格掩码（99.11% 精确），
        /// 陆地 b2 = 与自身 b1 不同的邻格掩码（98.4–99.5% 精确）。
        /// 注意这个位序与 <see cref="Neighbors"/> 的数组顺序不同，别混用。
        /// </summary>
        public static readonly int[] SideBits = { 0, 3, 5, 4, 1, 2 };

        /// <summary>第 d 个邻格方向（<see cref="Neighbors"/> 顺序）在 b2 边掩码里的位（0..5）。</summary>
        public static int SideBit(int direction)
        {
            return SideBits[direction];
        }

        /// <summary>返回 6 个邻格（不检查边界；调用方自行过滤）。奇数行/偶数行规则不同。</summary>
        public static HexCoord[] Neighbors(int x, int y)
        {
            if ((y & 1) == 0)
            {
                return new[]
                {
                    new HexCoord(x - 1, y),
                    new HexCoord(x + 1, y),
                    new HexCoord(x - 1, y - 1),
                    new HexCoord(x, y - 1),
                    new HexCoord(x - 1, y + 1),
                    new HexCoord(x, y + 1)
                };
            }
            return new[]
            {
                new HexCoord(x - 1, y),
                new HexCoord(x + 1, y),
                new HexCoord(x, y - 1),
                new HexCoord(x + 1, y - 1),
                new HexCoord(x, y + 1),
                new HexCoord(x + 1, y + 1)
            };
        }

        /// <summary>第 d 个方向的邻格（d = 0..5）。</summary>
        public static HexCoord Neighbor(int x, int y, int direction)
        {
            switch (direction)
            {
                case 0: return new HexCoord(x - 1, y);
                case 1: return new HexCoord(x + 1, y);
                case 2: return (y & 1) == 0 ? new HexCoord(x - 1, y - 1) : new HexCoord(x, y - 1);
                case 3: return (y & 1) == 0 ? new HexCoord(x, y - 1) : new HexCoord(x + 1, y - 1);
                case 4: return (y & 1) == 0 ? new HexCoord(x - 1, y + 1) : new HexCoord(x, y + 1);
                case 5: return (y & 1) == 0 ? new HexCoord(x, y + 1) : new HexCoord(x + 1, y + 1);
                default: throw new ArgumentOutOfRangeException("direction");
            }
        }

        /// <summary>odd-r 偏移坐标 → 立方体坐标（用于六角距离）。</summary>
        public static void ToCube(int x, int y, out int cq, out int cr, out int cs)
        {
            int q = x - ((y - (y & 1)) >> 1);
            int r = y;
            cq = q;
            cr = r;
            cs = -q - r;
        }

        /// <summary>六角距离（格数）。</summary>
        public static int Distance(int x1, int y1, int x2, int y2)
        {
            int aq, ar, as_, bq, br, bs;
            ToCube(x1, y1, out aq, out ar, out as_);
            ToCube(x2, y2, out bq, out br, out bs);
            return (Math.Abs(aq - bq) + Math.Abs(ar - br) + Math.Abs(as_ - bs)) / 2;
        }

        /// <summary>六角环上的全部格（radius=0 返回自身；radius=1 返回 6 邻格）。</summary>
        public static List<HexCoord> Ring(int cx, int cy, int radius)
        {
            var list = new List<HexCoord>();
            if (radius <= 0)
            {
                list.Add(new HexCoord(cx, cy));
                return list;
            }
            // 环半径很小（≤ 10），用包围盒 + 距离过滤最稳；offset 坐标没有简单的绕环公式。
            int span = radius * 2 + 1;
            for (int dy = -span; dy <= span; dy++)
            {
                for (int dx = -span; dx <= span; dx++)
                {
                    int x = cx + dx;
                    int y = cy + dy;
                    if (Distance(cx, cy, x, y) == radius) list.Add(new HexCoord(x, y));
                }
            }
            return list;
        }

        /// <summary>环内的全部格（距离 ≤ radius），按距离从近到远。</summary>
        public static List<HexCoord> WithinRadius(int cx, int cy, int radius)
        {
            var list = new List<HexCoord>();
            for (int r = 0; r <= radius; r++)
            {
                if (r == 0) { list.Add(new HexCoord(cx, cy)); continue; }
                list.AddRange(Ring(cx, cy, r));
            }
            return list;
        }
    }
}