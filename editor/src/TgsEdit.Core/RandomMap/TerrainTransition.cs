using System;
using System.Collections.Generic;

namespace TgsEdit.Core.RandomMap
{
    /// <summary>
    /// 「地形过渡处理」：不重新生成地图、不改地物类型/城市/单位，按 TerrainFrames 的规则
    /// 重算整张图的 +2 边掩码与 +4 地物方向/季节帧，让手动改过的格子与周围地形自然接壤。
    ///
    /// 丘陵（b3=5）特殊：贴图 187×176 自带一块“山脚地表”画片，季节组决定画片颜色。
    /// 为了**保留用户选中的那座山**（例如雪山/棕色岩石山），这里不改山体季节组，
    /// 而是把山脚**周围 2 格（相邻 6 格 + 再外一圈 12 格，共 18 格）**的平地/林地地表
    /// 调成山体所在组，于是山脚画片落在同色地表上，边缘由基础层的过渡帧自然散开
    /// （而不是把山改成不起眼的草地组）。只调裸地/林地，道路、河流、桥、城市、水面不动。
    /// 因此本工具可能改地图格的 +1（仅山脚 2 格范围）、+2、+4；+0、+3 与地图之后的记录不动。
    /// </summary>
    public static class TerrainTransition
    {
        /// <summary>
        /// 执行过渡处理，返回发生变化的格数（0 表示已经是最新状态，可重复调用且幂等）。
        /// onChanged 会收到每个改动格的 5 字节旧值/新值（供编辑器的撤销栈使用）。
        /// </summary>
        public static int Apply(MisFile mis, Action<int, int, byte[], byte[]> onChanged = null)
        {
            int terrainAdjusted;
            return Apply(mis, out terrainAdjusted, onChanged);
        }

        /// <summary>
        /// 同上，并返回为了山体自然过渡而调整了地表（+1）的格子数（0 表示山脚周围已经是同组地表，
        /// 或山体周围都是道路/水面等不允许改地表的格）。
        /// </summary>
        public static int Apply(MisFile mis, out int terrainAdjusted, Action<int, int, byte[], byte[]> onChanged = null)
        {
            terrainAdjusted = 0;
            if (mis == null) return 0;
            int w = (int)mis.W;
            int h = (int)mis.H;
            if (w <= 0 || h <= 0) return 0;

            int cells = w * h;
            var snapshot = new byte[cells * 5];
            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++)
                {
                    int off = (x * h + y) * 5;
                    for (int c = 0; c < 5; c++) snapshot[off + c] = mis.GetCellByte(x, y, c);
                }
            }

            // 丘陵季节组：按相连丘陵簇的 +4 地物样式（季节组）多数决定，尊重用户刷出来的山体样式
            // （例如雪山就用雪组，过渡不会把它改成旱地色）。
            int[] hillGroups = ResolveHillGroups(snapshot, w, h);

            // 工作副本：先把丘陵周围 2 格（18 格范围）的平地/林地地表调成山体所在组，再统一重算过渡帧。
            // 每格归属“最近的丘陵”（距离相同取编号小的），避免两座山过渡范围重叠时来回改、保证幂等。
            var work = (byte[])snapshot.Clone();
            var terrainChanged = new bool[cells];
            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++)
                {
                    int i = x * h + y;
                    if (snapshot[i * 5 + 3] == TerrainFrames.CoverHill)
                    {
                        // 山体自身的地表也统一成它的季节组（被贴图盖住不可见；以后擦掉山时不会留下“绿洞”）
                        byte hb1 = snapshot[i * 5 + 1];
                        int hg = hillGroups[i];
                        if (hb1 < 4 && hb1 != hg)
                        {
                            work[i * 5 + 1] = (byte)hg;
                            terrainChanged[i] = true;
                        }
                        continue;
                    }
                    byte b1 = snapshot[i * 5 + 1];
                    byte b3 = snapshot[i * 5 + 3];
                    if (b1 == 4) continue;
                    // 只调“裸地/林地”脚下：道路、河流、桥、城市的地表不动，避免改动它们的观感
                    if (b3 != 0 && b3 != TerrainFrames.CoverForest) continue;

                    int hillIndex = -1;
                    for (int radius = 1; radius <= 2 && hillIndex < 0; radius++)
                    {
                        List<HexCoord> ring = HexGrid.Ring(x, y, radius);
                        for (int k = 0; k < ring.Count; k++)
                        {
                            int nx = ring[k].X;
                            int ny = ring[k].Y;
                            if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                            if (snapshot[(nx * h + ny) * 5 + 3] != TerrainFrames.CoverHill) continue;
                            hillIndex = nx * h + ny;
                            break;
                        }
                    }
                    if (hillIndex < 0) continue;

                    int group = hillGroups[hillIndex];
                    if (b1 == group) continue;
                    work[i * 5 + 1] = (byte)group;
                    terrainChanged[i] = true;
                }
            }

            var newB2 = new byte[cells];
            var newB4 = new byte[cells];
            var hasB4 = new bool[cells];
            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++)
                {
                    int i = x * h + y;
                    int off = i * 5;
                    byte b1 = work[off + 1];
                    byte b3 = work[off + 3];
                    byte oldB4 = snapshot[off + 4];
                    int variant = oldB4 & 3;

                    newB2[i] = (byte)TerrainFrames.EdgeMask(work, w, h, x, y);
                    switch (b3)
                    {
                        case TerrainFrames.CoverHill:
                            newB4[i] = (byte)TerrainFrames.HillFrame(hillGroups[i], variant);
                            hasB4[i] = true;
                            break;
                        case TerrainFrames.CoverForest:
                            newB4[i] = (byte)TerrainFrames.ForestFrame(b1, variant);
                            hasB4[i] = true;
                            break;
                        case TerrainFrames.CoverRiver:
                            {
                                int mask = TerrainFrames.ConnectionMask(work, w, h, x, y, true);
                                bool mouth = TerrainFrames.IsRiverMouth(work, w, h, x, y);
                                newB4[i] = (byte)TerrainFrames.RiverFrame(mask, mouth);
                                hasB4[i] = true;
                                break;
                            }
                        case TerrainFrames.CoverRoad:
                            {
                                int mask = TerrainFrames.ConnectionMask(work, w, h, x, y, false);
                                newB4[i] = (byte)TerrainFrames.RoadFrame(mask);
                                hasB4[i] = true;
                                break;
                            }
                        case TerrainFrames.CoverBridge:
                            {
                                int roadMask = TerrainFrames.ConnectionMask(work, w, h, x, y, false);
                                int riverMask = TerrainFrames.ConnectionMask(work, w, h, x, y, true);
                                newB4[i] = (byte)TerrainFrames.BridgeFrame(roadMask, riverMask);
                                hasB4[i] = true;
                                break;
                            }
                        default:
                            // 城市地面/铁路/无地物：保留原 +4（城市外观、铁路帧不在本规则内）
                            break;
                    }
                }
            }

            int changed = 0;
            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++)
                {
                    int i = x * h + y;
                    int off = i * 5;
                    bool b1Differs = terrainChanged[i] && snapshot[off + 1] != work[off + 1];
                    bool b2Differs = snapshot[off + 2] != newB2[i];
                    bool b4Differs = hasB4[i] && snapshot[off + 4] != newB4[i];
                    if (!b1Differs && !b2Differs && !b4Differs) continue;

                    var before = new byte[5];
                    var after = new byte[5];
                    for (int c = 0; c < 5; c++) { before[c] = snapshot[off + c]; after[c] = before[c]; }
                    if (b1Differs) after[1] = work[off + 1];
                    if (b2Differs) after[2] = newB2[i];
                    if (b4Differs) after[4] = newB4[i];

                    if (b1Differs) mis.SetCellByte(x, y, 1, after[1]);
                    if (b2Differs) mis.SetCellByte(x, y, 2, after[2]);
                    if (b4Differs) mis.SetCellByte(x, y, 4, after[4]);

                    changed++;
                    if (b1Differs) terrainAdjusted++;
                    if (onChanged != null) onChanged(x, y, before, after);
                }
            }
            return changed;
        }

        /// <summary>
        /// 相连丘陵簇的季节组 = 该簇 **+4 地物样式 / 4** 的多数（尊重用户自己选的季节组，
        /// 例如把山刷成雪山后过渡处理不能把它改成旱地色）；+4 非法时退回该簇自身地表多数。
        /// 组只用于决定山体画片颜色；山脚一圈地表会改成这个组。
        /// </summary>
        private static int[] ResolveHillGroups(byte[] snapshot, int w, int h)
        {
            int cells = w * h;
            var groups = new int[cells];
            var visited = new bool[cells];
            var cluster = new List<int>();
            var count = new int[4];

            for (int start = 0; start < cells; start++)
            {
                if (visited[start]) continue;
                if (snapshot[start * 5 + 3] != TerrainFrames.CoverHill) { visited[start] = true; continue; }

                cluster.Clear();
                Array.Clear(count, 0, count.Length);
                visited[start] = true;
                cluster.Add(start);

                for (int ci = 0; ci < cluster.Count; ci++)
                {
                    int cur = cluster[ci];
                    int cx = cur / h;
                    int cy = cur % h;
                    HexCoord[] nb = HexGrid.Neighbors(cx, cy);
                    for (int k = 0; k < nb.Length; k++)
                    {
                        if (nb[k].X < 0 || nb[k].Y < 0 || nb[k].X >= w || nb[k].Y >= h) continue;
                        int ni = nb[k].X * h + nb[k].Y;
                        if (snapshot[ni * 5 + 3] != TerrainFrames.CoverHill) continue;
                        if (!visited[ni]) { visited[ni] = true; cluster.Add(ni); }
                    }
                }

                for (int ci = 0; ci < cluster.Count; ci++)
                {
                    int group = snapshot[cluster[ci] * 5 + 4] / 4;
                    if (group > 3)
                    {
                        // +4 不是合法季节样式：退回该格自身地表
                        byte b1 = snapshot[cluster[ci] * 5 + 1];
                        group = b1 < 4 ? b1 : 0;
                    }
                    count[group]++;
                }

                int best = 0;
                for (int g = 1; g < 4; g++)
                {
                    if (count[g] > count[best]) best = g;
                }
                for (int ci = 0; ci < cluster.Count; ci++) groups[cluster[ci]] = best;
            }
            return groups;
        }
    }
}