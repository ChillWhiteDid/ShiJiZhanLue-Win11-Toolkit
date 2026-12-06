using System.Collections.Generic;

namespace TgsEdit.Core.RandomMap
{
    /// <summary>
    /// .mis 地图格的“渲染过渡帧”规则（随机地图生成器与编辑器的「地形过渡处理」共用同一份实现）：
    ///   +2 边掩码：水面 = 邻接陆地掩码；陆地 = 与自身基础地表不同的邻格掩码（用 HexGrid.SideBit 换位）；
    ///   +4 地物帧：丘陵/森林按基础地表的季节组取帧，河流/道路按方向掩码取帧，桥按道路+河流轴向取帧。
    /// 这里只算“应该写成什么”，不负责写文件；调用方决定写哪些格。
    /// </summary>
    public static class TerrainFrames
    {
        public const byte CoverHill = 5;
        public const byte CoverForest = 6;
        public const byte CoverRiver = 7;
        public const byte CoverRoad = 8;
        public const byte CoverRaily = 9;
        public const byte CoverBridge = 10;
        public const byte CoverCity = 11;

        /// <summary>道路/河流的规范方向掩码（与帧表索引对齐）；bit 顺序 W=1,E=2,NW=4,NE=8,SW=16,SE=32。</summary>
        private static readonly int[] CanonicalMasks = { 3, 36, 24, 9, 6, 40, 33, 18, 20, 41, 22 };
        private static readonly int[] CanonicalFrames = { 0, 1, 2, 4, 5, 6, 8, 9, 10, 12, 13 };

        private static readonly Dictionary<int, int> SingleMaskFrames = new Dictionary<int, int>
        {
            { 1, 0 }, { 2, 0 }, { 4, 1 }, { 8, 2 }, { 16, 2 }, { 32, 1 }
        };

        private static readonly Dictionary<int, int> SingleMaskRiverFrames = new Dictionary<int, int>
        {
            { 1, 0 }, { 2, 0 }, { 4, 7 }, { 8, 2 }, { 16, 2 }, { 32, 14 }
        };

        /// <summary>河流源头端点帧（方向顺序 W,E,NW,NE,SW,SE）：原版统计的收尖泉眼帧。</summary>
        private static readonly int[] SpringSingleRiverFrames = { 3, 15, 7, 11, 16, 14 };

        /// <summary>河流入海口端点帧：沿轴向延续到水边（直行帧）。</summary>
        private static readonly int[] MouthSingleRiverFrames = { 0, 0, 1, 2, 2, 1 };

        // ================= 格字节访问（cells 布局：(x*h+y)*5，5 字节/格） =================

        private static int Offset(int h, int x, int y) { return (x * h + y) * 5; }

        private static byte Get(byte[] cells, int h, int x, int y, int channel)
        {
            return cells[Offset(h, x, y) + channel];
        }

        private static bool In(int w, int h, int x, int y)
        {
            return x >= 0 && y >= 0 && x < w && y < h;
        }

        // ================= +2 边掩码 =================

        /// <summary>
        /// +2 边掩码：水面 = 陆地邻格掩码（0=深水，非 0=海岸）；陆地 = 与自身基础地表不同的邻格掩码。
        /// 跨海桥格按深水（0）处理：桥的美术帧自带河流画片，若沿用海岸帧会画成“海里的沙滩/河”。
        /// </summary>
        public static int EdgeMask(byte[] cells, int w, int h, int x, int y)
        {
            byte b1 = Get(cells, h, x, y, 1);
            byte b3 = Get(cells, h, x, y, 3);
            if (b1 == 4 && b3 == CoverBridge) return 0;

            int mask = 0;
            for (int k = 0; k < HexGrid.NeighborCount; k++)
            {
                HexCoord nb = HexGrid.Neighbor(x, y, k);
                if (!In(w, h, nb.X, nb.Y)) continue;
                byte nb1 = Get(cells, h, nb.X, nb.Y, 1);
                if (b1 == 4)
                {
                    if (nb1 != 4) mask |= 1 << HexGrid.SideBit(k);
                }
                else if (nb1 != b1)
                {
                    mask |= 1 << HexGrid.SideBit(k);
                }
            }
            return mask;
        }

        // ================= 方向掩码 =================

        /// <summary>
        /// 邻接方向掩码：bit k 对应 HexGrid.Neighbors 的顺序（W,E,NW,NE,SW,SE）。
        /// 河流模式把桥算作河道延续；道路模式把桥算作路网延续；城市不算方向连接
        /// （原版道路到城边用端点帧收口，帧表里没有“朝城市”的掩码）。
        /// </summary>
        public static int ConnectionMask(byte[] cells, int w, int h, int x, int y, bool riverMode)
        {
            int mask = 0;
            for (int k = 0; k < HexGrid.NeighborCount; k++)
            {
                HexCoord nb = HexGrid.Neighbor(x, y, k);
                if (!In(w, h, nb.X, nb.Y)) continue;
                byte b3 = Get(cells, h, nb.X, nb.Y, 3);
                bool connect = riverMode
                    ? (b3 == CoverRiver || b3 == CoverBridge)
                    : (b3 == CoverRoad || b3 == CoverBridge);
                if (connect) mask |= 1 << k;
            }
            return mask;
        }

        // ================= +4 地物帧 =================

        /// <summary>丘陵 b4 = 季节组×4 + 变体；季节组取该片山体的多数基础地表（0..3）。</summary>
        public static int HillFrame(int group, int variant)
        {
            if (group < 0) group = 0;
            if (group > 3) group = 3;
            return group * 4 + (variant & 3);
        }

        /// <summary>森林 b4：雪地 4..7、沙地 8..11、农田/旱地 0..3。</summary>
        public static int ForestFrame(byte b1, int variant)
        {
            int group = b1 == 3 ? 1 : (b1 == 2 ? 2 : 0);
            return group * 4 + (variant & 3);
        }

        public static int RoadFrame(int mask)
        {
            return FrameForMask(mask, SingleMaskFrames);
        }

        public static int RiverFrame(int mask, bool isMouth)
        {
            // 单方向端点：原版区分「源头」（收尖的泉眼）与「入海口」（延续到水边）两套帧。
            if (mask != 0 && (mask & (mask - 1)) == 0)
            {
                int d = 0;
                while (((mask >> d) & 1) == 0) d++;
                return isMouth ? MouthSingleRiverFrames[d] : SpringSingleRiverFrames[d];
            }
            return FrameForMask(mask, SingleMaskRiverFrames);
        }

        /// <summary>河/桥邻格之外还有水或地图边缘 → 视为入海口。</summary>
        public static bool IsRiverMouth(byte[] cells, int w, int h, int x, int y)
        {
            for (int k = 0; k < HexGrid.NeighborCount; k++)
            {
                HexCoord nb = HexGrid.Neighbor(x, y, k);
                if (!In(w, h, nb.X, nb.Y)) return true;
                if (Get(cells, h, nb.X, nb.Y, 1) == 4) return true;
            }
            return false;
        }

        /// <summary>
        /// 桥梁帧：从原版 96 个桥统计出 (道路轴向, 河流轴向) → b4 的对应表。
        /// 桥的美术帧里自带一条河，河的方向必须与桥格两侧河流一致，否则桥面会与道路错位。
        ///   道路 W–E：河 NW–SE→2，其它→1
        ///   道路 NE–SW：河 W–E→3，其它→4
        ///   道路 NW–SE：河 NE–SW→5，其它→0
        /// </summary>
        public static int BridgeFrame(int roadMask, int riverMask)
        {
            if ((roadMask & 3) == 3) return riverMask == 24 ? 2 : 1;
            if ((roadMask & 24) == 24) return riverMask == 3 ? 3 : 4;
            if ((roadMask & 36) == 36) return riverMask == 24 ? 5 : 0;
            // 端点/转弯等非常规桥（原版仅 10 例）：按道路主要方向退化选择
            if ((roadMask & 3) != 0) return 1;
            if ((roadMask & 36) != 0) return 0;
            if ((roadMask & 24) != 0) return 3;
            return 0;
        }

        // ================= 内部 =================

        private static int FrameForMask(int mask, Dictionary<int, int> singleFrames)
        {
            if (mask == 0) return 0;
            int single;
            if (singleFrames.TryGetValue(mask, out single)) return single;
            for (int i = 0; i < CanonicalMasks.Length; i++)
            {
                if (CanonicalMasks[i] == mask) return CanonicalFrames[i];
            }
            // 兜底：找重叠最多、多余连接最少的规范帧
            int bestFrame = 0;
            int bestScore = int.MinValue;
            for (int i = 0; i < CanonicalMasks.Length; i++)
            {
                int overlap = PopCount(mask & CanonicalMasks[i]) * 2 - PopCount(CanonicalMasks[i]);
                if (overlap > bestScore || (overlap == bestScore && CanonicalFrames[i] < bestFrame))
                {
                    bestScore = overlap;
                    bestFrame = CanonicalFrames[i];
                }
            }
            return bestFrame;
        }

        private static int PopCount(int v)
        {
            int n = 0;
            while (v != 0) { n += v & 1; v >>= 1; }
            return n;
        }
    }
}