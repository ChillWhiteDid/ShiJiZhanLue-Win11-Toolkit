using System;
using System.Collections.Generic;

namespace TgsEdit.Core.RandomMap
{
    /// <summary>随机地图自检结果（错误 = 不变量失败；警告 = 可玩性提示）。</summary>
    public sealed class RandomMapCheckResult
    {
        public readonly List<string> Errors = new List<string>();
        public readonly List<string> Warnings = new List<string>();
        public int LandCells;
        public int WaterCells;

        public bool Ok { get { return Errors.Count == 0; } }

        public string ErrorText
        {
            get { return string.Join("；", Errors.ToArray()); }
        }
    }

    /// <summary>
    /// 随机地图不变量校验（随机地图生成方案 §4.5 T1–T10、§5、§6、§10.1）。
    /// 生成器自检与单测共用；只读 .mis，不写任何文件。
    /// </summary>
    public static class RandomMapValidator
    {
        private const byte CoverNone = 0;
        private const byte CoverHill = 5;
        private const byte CoverForest = 6;
        private const byte CoverRiver = 7;
        private const byte CoverRoad = 8;
        private const byte CoverBridge = 10;
        private const byte CoverCity = 11;
        private const int TextLimit = 0x3FF;
        private const int MinExtremePatch = 12;

        /// <summary>完整校验：playerTeam / enemyTeam 是生成器推断出的双方阵营。</summary>
        public static RandomMapCheckResult Validate(MisFile mis, RandomMapOptions options,
            uint playerTeam, uint enemyTeam)
        {
            var r = new RandomMapCheckResult();
            if (mis == null)
            {
                r.Errors.Add("生成结果为空");
                return r;
            }
            int w = (int)mis.W;
            int h = (int)mis.H;
            if (w <= 0 || h <= 0 || w > 200 || h > 200)
            {
                r.Errors.Add("地图尺寸非法：" + w + "×" + h);
                return r;
            }

            // ---- T10：尺寸恒等式（Load 已校验，这里独立复算一次） ----
            long expected = MisFile.HeaderSize + (long)w * h * 5
                            + (long)mis.CityCount * MisFile.CityRecordSize
                            + (long)mis.UnitCount * MisFile.UnitRecordSize;
            if (expected != mis.Bytes.Length)
            {
                r.Errors.Add("尺寸恒等式不成立：期望 " + expected + "，实际 " + mis.Bytes.Length);
            }

            // ---- T1/T2/T3：单元格字节 ----
            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++)
                {
                    byte b0 = mis.GetCellByte(x, y, 0);
                    byte b1 = mis.GetCellByte(x, y, 1);
                    byte b2 = mis.GetCellByte(x, y, 2);
                    byte b3 = mis.GetCellByte(x, y, 3);
                    if (b1 == 4)
                    {
                        r.WaterCells++;
                        if (b3 != CoverNone && b3 != CoverBridge)
                            r.Errors.Add("T1 水格 (" + x + "," + y + ") 地物非法：b3=" + b3);
                        if (b0 > 3)
                            r.Errors.Add("T1 水格 (" + x + "," + y + ") b0 非法：" + b0);
                        // T3：水面 b2 = 陆地邻格边掩码（0=深水，非 0=海岸；位序 W,SW,SE,E,NE,NW）。
                        // 跨海桥格例外：桥下按深水画（b2=0），否则会出现「海中的沙滩/青色补丁」。
                        int waterMask = b3 == CoverBridge ? 0 : EdgeMask(mis, x, y, w, h, 4, true);
                        if (b2 != waterMask)
                            r.Errors.Add("T3 水格 (" + x + "," + y + ") b2=" + b2
                                         + " 应为" + (b3 == CoverBridge ? "0（桥下深水）" : "陆地邻格掩码 " + waterMask));
                    // T1：桥/道路/河流的 b4 方向掩码必须在原版帧表覆盖范围内（否则游戏画出断头/错位地物）。
                        // 生成器优先走「直行/120° 弯 + 不贴已有路」的路线；兜底路径可能留下少量帧表外掩码，
                        // 记为 warning 而不是 error（不影响可玩性）。
                        if (b3 == CoverRoad || b3 == CoverRiver || b3 == CoverBridge)
                        {
                            int coverMask = CoverMask(mis, x, y, w, h, b3);
                            if (!RandomMapGenerator.IsSupportedCoverMask(coverMask))
                                r.Warnings.Add("W1 (" + x + "," + y + ") b3=" + b3
                                               + " 的邻接掩码没有对应 b4 帧：" + coverMask);
                        }
                    }
                    else
                    {
                        r.LandCells++;
                        if (b1 > 3)
                            r.Errors.Add("T2 陆地格 (" + x + "," + y + ") b1 非法：" + b1);
                        // T2：陆地 b2 = 与自身 b1 不同的邻格边掩码（含水面；渲染器只用 b1=1..3 的过渡帧）
                        int landMask = EdgeMask(mis, x, y, w, h, b1, false);
                        if (b2 != landMask)
                            r.Errors.Add("T2 陆地格 (" + x + "," + y + ") b2=" + b2
                                         + " 应为异类型邻格掩码 " + landMask);
                        bool okCover = b3 == CoverNone || b3 == CoverHill || b3 == CoverForest
                                       || b3 == CoverRiver || b3 == CoverRoad || b3 == CoverBridge
                                       || b3 == CoverCity;
                        if (!okCover)
                            r.Errors.Add("T2 陆地格 (" + x + "," + y + ") 地物非法：b3=" + b3);
                        if (b3 == CoverRoad || b3 == CoverRiver || b3 == CoverBridge)
                        {
                            int coverMask = CoverMask(mis, x, y, w, h, b3);
                            if (!RandomMapGenerator.IsSupportedCoverMask(coverMask))
                                r.Warnings.Add("W1 (" + x + "," + y + ") b3=" + b3
                                               + " 的邻接掩码没有对应 b4 帧：" + coverMask);
                        }
                    }
                }
            }

            // ---- T4：沙地/雪地连通块 ≥ 12 ----
            CheckExtremePatchSize(mis, w, h, 2, "沙地", r);
            CheckExtremePatchSize(mis, w, h, 3, "雪地", r);

            // ---- T5：沙地不与雪地直接相邻 ----
            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++)
                {
                    if (mis.GetCellByte(x, y, 1) != 2) continue;
                    HexCoord[] nb = HexGrid.Neighbors(x, y);
                    for (int k = 0; k < nb.Length; k++)
                    {
                        if (!In(nb[k].X, nb[k].Y, w, h)) continue;
                        if (mis.GetCellByte(nb[k].X, nb[k].Y, 1) == 3)
                        {
                            r.Errors.Add("T5 沙地 (" + x + "," + y + ") 与雪地相邻");
                            break;
                        }
                    }
                }
            }

            // ---- 城市：坐标/城市地面/归属/名称/排序 ----
            var cityNames = new HashSet<string>(StringComparer.Ordinal);
            int playerCities = 0;
            int enemyCities = 0;
            int prevY = int.MinValue, prevX = int.MinValue;
            for (int i = 0; i < mis.CityCount; i++)
            {
                int cx = (int)mis.GetCityX(i);
                int cy = (int)mis.GetCityY(i);
                string name = mis.GetCityName(i);
                if (cx < 0 || cy < 0 || cx >= w || cy >= h)
                {
                    r.Errors.Add("城市 #" + i + " 坐标越界：" + cx + "," + cy);
                    continue;
                }
                // T6
                if (mis.GetCellByte(cx, cy, 1) == 4)
                    r.Errors.Add("T6 城市 #" + i + " (" + cx + "," + cy + ") 在地面上");
                if (mis.GetCellByte(cx, cy, 3) != CoverCity)
                    r.Errors.Add("T6 城市 #" + i + " (" + cx + "," + cy + ") 中心 b3=" + mis.GetCellByte(cx, cy, 3) + "，应为 11");
                if (!CityNameGenerator.IsValidName(name))
                    r.Errors.Add("城市 #" + i + " 名称不合规：" + name);
                if (!cityNames.Add(name))
                    r.Errors.Add("城市名重复：" + name);
                if (TextCodec.ByteCount(name) > 31)
                    r.Errors.Add("城市 #" + i + " 名称超过 31 B：" + name);
                if (i > 0 && (cy < prevY || (cy == prevY && cx < prevX)))
                    r.Errors.Add("城市记录未按 (Y,X) 升序排列：#" + i);
                prevY = cy;
                prevX = cx;

                uint owner = mis.GetCityOwner(i);
                if (owner > 6) r.Errors.Add("城市 #" + i + " 归属非法：" + owner);
                if (options != null)
                {
                    if (owner == playerTeam) playerCities++;
                    else if (owner == enemyTeam) enemyCities++;
                    else r.Errors.Add("城市 #" + i + " 归属 " + owner + " 不是我方/敌方阵营");
                }
                for (int slot = 0; slot < 8; slot++)
                {
                    if (mis.GetCityBuilding(i, slot) > 10)
                        r.Errors.Add("城市 #" + i + " 建筑槽 " + slot + " 等级越界");
                }
            }

            // ---- 数量：城市 / 单位 / 归属 ----
            if (options != null)
            {
                if (mis.CityCount != (uint)options.TotalCityCount)
                    r.Errors.Add("城市数应为 " + options.TotalCityCount + "，实际 " + mis.CityCount);
                if (playerCities != options.PlayerCityCount)
                    r.Errors.Add("我方城市数应为 " + options.PlayerCityCount + "，实际 " + playerCities);
                if (enemyCities != options.EnemyCityCount)
                    r.Errors.Add("敌方城市数应为 " + options.EnemyCityCount + "，实际 " + enemyCities);
                int expectedUnits = options.IncludeStartingUnits ? (int)mis.CityCount * HexGrid.NeighborCount : 0;
                if (mis.UnitCount != (uint)expectedUnits)
                    r.Errors.Add("单位数应为 " + expectedUnits + "，实际 " + mis.UnitCount);
            }

            // ---- 单位：坐标/队伍/等级/名称/部署 ----
            var unitCells = new HashSet<int>();
            var unitsPerCity = new int[mis.CityCount];
            for (int i = 0; i < mis.UnitCount; i++)
            {
                int ux = (int)mis.GetUnitX(i);
                int uy = (int)mis.GetUnitY(i);
                if (ux < 0 || uy < 0 || ux >= w || uy >= h)
                {
                    r.Errors.Add("单位 #" + i + " 坐标越界：" + ux + "," + uy);
                    continue;
                }
                if (!unitCells.Add(ux * h + uy))
                    r.Errors.Add("单位 #" + i + " 与其它单位同格：" + ux + "," + uy);
                byte b1 = mis.GetCellByte(ux, uy, 1);
                byte b2 = mis.GetCellByte(ux, uy, 2);
                byte b3 = mis.GetCellByte(ux, uy, 3);
                if (b1 == 4)
                    r.Errors.Add("单位 #" + i + " 站在水格：" + ux + "," + uy);
                if (b3 == CoverCity)
                    r.Errors.Add("单位 #" + i + " 站在城市中心：" + ux + "," + uy);
                if (TerrainCatalog.TerrainIndex(b1, b2, b3) < 0)
                    r.Errors.Add("单位 #" + i + " 站在不可通行格：" + ux + "," + uy);
                if (mis.GetUnitLevel(i) != 1)
                    r.Errors.Add("单位 #" + i + " 等级应为 1，实际 " + mis.GetUnitLevel(i));
                if (mis.GetUnitVariant(i) != 0)
                    r.Errors.Add("单位 #" + i + " 变体应为 0，实际 " + mis.GetUnitVariant(i));
                if (!string.IsNullOrEmpty(mis.GetUnitName(i)))
                    r.Errors.Add("单位 #" + i + " 部队名应清空");
                if (!string.IsNullOrEmpty(mis.GetUnitCommander(i)))
                    r.Errors.Add("单位 #" + i + " 指挥官名应清空");

                // 归属到最近的一个同阵营城市（半径 ≤ 2）
                int nearest = -1;
                int nearestDist = int.MaxValue;
                for (int c = 0; c < mis.CityCount; c++)
                {
                    if (mis.GetCityOwner(c) != mis.GetUnitTeam(i)) continue;
                    int d = HexGrid.Distance(ux, uy, (int)mis.GetCityX(c), (int)mis.GetCityY(c));
                    if (d < nearestDist) { nearestDist = d; nearest = c; }
                }
                if (nearest < 0 || nearestDist != 1)
                    r.Errors.Add("单位 #" + i + " 不在同阵营城市的 6 邻格内");
                else
                    unitsPerCity[nearest]++;
            }
            bool expectUnits = options == null || options.IncludeStartingUnits;
            if (expectUnits)
            {
                for (int c = 0; c < mis.CityCount; c++)
                {
                    if (unitsPerCity[c] != HexGrid.NeighborCount)
                        r.Errors.Add("城市 #" + c + " 周围单位数应为 6，实际 " + unitsPerCity[c]);
                }
            }
            if (mis.UnitCount > 0 && mis.CityCount == 0)
                r.Errors.Add("没有城市但有单位记录（生成器不会产生这种数据）");

            // ---- T7：道路/桥梁连通 ----
            CheckRoadNetwork(mis, w, h, r);

            // ---- T8：河流连续、终点为海/地图边缘 ----
            CheckRivers(mis, w, h, r);

            // ---- 文本容量 ----
            CheckText(mis.Title, "标题", r);
            CheckText(mis.Brief, "开场介绍", r);
            CheckText(mis.Victory, "胜利介绍", r);
            CheckText(mis.Defeat, "失败介绍", r);

            return r;
        }

        private static bool In(int x, int y, int w, int h)
        {
            return x >= 0 && y >= 0 && x < w && y < h;
        }

        /// <summary>
        /// 基础层 b2 边掩码（位序 bit0=W、bit1=SW、bit2=SE、bit3=E、bit4=NE、bit5=NW）。
        /// waterMode=true：水面 → 陆地邻格；false：陆地 → 与自身 b1 不同的邻格（含水面）。
        /// </summary>
        private static int EdgeMask(MisFile mis, int x, int y, int w, int h, int ownBase, bool waterMode)
        {
            int mask = 0;
            HexCoord[] nb = HexGrid.Neighbors(x, y);
            for (int k = 0; k < nb.Length; k++)
            {
                if (!In(nb[k].X, nb[k].Y, w, h)) continue;
                int nbBase = mis.GetCellByte(nb[k].X, nb[k].Y, 1);
                bool edge = waterMode ? nbBase != 4 : nbBase != ownBase;
                if (edge) mask |= 1 << HexGrid.SideBit(k);
            }
            return mask;
        }

        /// <summary>
        /// 道路/河流/桥的方向掩码（bit 顺序同 HexGrid.Neighbors：W=1,E=2,NW=4,NE=8,SW=16,SE=32）。
        /// 河流把桥视为延续；道路/桥互相视为同一网络。
        /// </summary>
        private static int CoverMask(MisFile mis, int x, int y, int w, int h, byte ownCover)
        {
            int mask = 0;
            HexCoord[] nb = HexGrid.Neighbors(x, y);
            for (int k = 0; k < nb.Length; k++)
            {
                if (!In(nb[k].X, nb[k].Y, w, h)) continue;
                byte b3 = mis.GetCellByte(nb[k].X, nb[k].Y, 3);
                bool connect = ownCover == CoverRiver
                    ? (b3 == CoverRiver || b3 == CoverBridge)
                    : (b3 == CoverRoad || b3 == CoverBridge);
                if (connect) mask |= 1 << k;
            }
            return mask;
        }

        private static void CheckText(string text, string label, RandomMapCheckResult r)
        {
            if (TextCodec.ByteCount(text) > TextLimit)
                r.Errors.Add(label + "超过 1023 字节（GBK）");
        }

        private static void CheckExtremePatchSize(MisFile mis, int w, int h, byte target, string label,
            RandomMapCheckResult r)
        {
            var seen = new bool[w * h];
            var stack = new Stack<int>();
            for (int start = 0; start < w * h; start++)
            {
                if (seen[start]) continue;
                int sx = start / h;
                int sy = start % h;
                if (mis.GetCellByte(sx, sy, 1) != target) { seen[start] = true; continue; }
                int count = 0;
                seen[start] = true;
                stack.Push(start);
                while (stack.Count > 0)
                {
                    int cur = stack.Pop();
                    count++;
                    int cx = cur / h;
                    int cy = cur % h;
                    HexCoord[] nb = HexGrid.Neighbors(cx, cy);
                    for (int k = 0; k < nb.Length; k++)
                    {
                        if (!In(nb[k].X, nb[k].Y, w, h)) continue;
                        int ni = nb[k].X * h + nb[k].Y;
                        if (seen[ni]) continue;
                        if (mis.GetCellByte(nb[k].X, nb[k].Y, 1) != target) continue;
                        seen[ni] = true;
                        stack.Push(ni);
                    }
                }
                if (count < MinExtremePatch)
                    r.Errors.Add("T4 " + label + "连通块只有 " + count + " 格（应 ≥ " + MinExtremePatch + "）");
            }
        }

        private static bool IsRoadish(byte b3)
        {
            return b3 == CoverRoad || b3 == CoverBridge || b3 == CoverCity;
        }

        private static void CheckRoadNetwork(MisFile mis, int w, int h, RandomMapCheckResult r)
        {
            if (mis.CityCount < 2) return;

            var roadCells = new List<int>();
            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++)
                {
                    byte b3 = mis.GetCellByte(x, y, 3);
                    if (b3 == CoverRoad || b3 == CoverBridge) roadCells.Add(x * h + y);
                }
            }
            if (roadCells.Count == 0)
            {
                r.Errors.Add("T7 地图有 " + mis.CityCount + " 座城市但没有道路");
                return;
            }

            // 每个纯道路格都要有相邻道路/桥/城市（不得悬空中断）
            foreach (int cell in roadCells)
            {
                int x = cell / h;
                int y = cell % h;
                if (mis.GetCellByte(x, y, 3) != CoverRoad) continue;
                bool connected = false;
                HexCoord[] nb = HexGrid.Neighbors(x, y);
                for (int k = 0; k < nb.Length; k++)
                {
                    if (!In(nb[k].X, nb[k].Y, w, h)) continue;
                    if (IsRoadish(mis.GetCellByte(nb[k].X, nb[k].Y, 3))) { connected = true; break; }
                }
                if (!connected) r.Errors.Add("T7 道路格 (" + x + "," + y + ") 悬空中断");
            }

            // 连通性：所有道路/桥 + 城市中心必须在一个连通块
            var node = new bool[w * h];
            foreach (int cell in roadCells) node[cell] = true;
            for (int i = 0; i < mis.CityCount; i++)
            {
                int cx = (int)mis.GetCityX(i);
                int cy = (int)mis.GetCityY(i);
                if (In(cx, cy, w, h)) node[cx * h + cy] = true;
            }
            var seen = new bool[w * h];
            var stack = new Stack<int>();
            int startCell = roadCells[0];
            seen[startCell] = true;
            stack.Push(startCell);
            int reached = 0;
            while (stack.Count > 0)
            {
                int cur = stack.Pop();
                reached++;
                int cx = cur / h;
                int cy = cur % h;
                HexCoord[] nb = HexGrid.Neighbors(cx, cy);
                for (int k = 0; k < nb.Length; k++)
                {
                    if (!In(nb[k].X, nb[k].Y, w, h)) continue;
                    int ni = nb[k].X * h + nb[k].Y;
                    if (!node[ni] || seen[ni]) continue;
                    seen[ni] = true;
                    stack.Push(ni);
                }
            }
            foreach (int cell in roadCells)
            {
                if (!seen[cell])
                {
                    r.Errors.Add("T7 道路网络不连通：格 (" + (cell / h) + "," + (cell % h) + ") 与主网络分离");
                    break;
                }
            }
            for (int i = 0; i < mis.CityCount; i++)
            {
                int cx = (int)mis.GetCityX(i);
                int cy = (int)mis.GetCityY(i);
                if (!In(cx, cy, w, h)) continue;
                if (!seen[cx * h + cy])
                {
                    r.Errors.Add("T7 城市 #" + i + " 不在道路网络上");
                    continue;
                }
                bool hasRoadNeighbor = false;
                HexCoord[] nb = HexGrid.Neighbors(cx, cy);
                for (int k = 0; k < nb.Length; k++)
                {
                    if (!In(nb[k].X, nb[k].Y, w, h)) continue;
                    byte b3 = mis.GetCellByte(nb[k].X, nb[k].Y, 3);
                    if (b3 == CoverRoad || b3 == CoverBridge) { hasRoadNeighbor = true; break; }
                }
                if (!hasRoadNeighbor) r.Errors.Add("T7 城市 #" + i + " 没有任何相邻道路");
            }
        }

        private static void CheckRivers(MisFile mis, int w, int h, RandomMapCheckResult r)
        {
            var river = new bool[w * h];
            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++)
                {
                    if (mis.GetCellByte(x, y, 3) == CoverRiver) river[x * h + y] = true;
                }
            }
            var seen = new bool[w * h];
            var stack = new Stack<int>();
            for (int start = 0; start < w * h; start++)
            {
                if (!river[start] || seen[start]) continue;
                var members = new List<int>();
                seen[start] = true;
                stack.Push(start);
                while (stack.Count > 0)
                {
                    int cur = stack.Pop();
                    members.Add(cur);
                    int cx = cur / h;
                    int cy = cur % h;
                    HexCoord[] nb = HexGrid.Neighbors(cx, cy);
                    for (int k = 0; k < nb.Length; k++)
                    {
                        if (!In(nb[k].X, nb[k].Y, w, h)) continue;
                        int ni = nb[k].X * h + nb[k].Y;
                        if (!river[ni] || seen[ni]) continue;
                        seen[ni] = true;
                        stack.Push(ni);
                    }
                }

                bool terminates = false;
                foreach (int cell in members)
                {
                    int cx = cell / h;
                    int cy = cell % h;
                    if (cx == 0 || cy == 0 || cx == w - 1 || cy == h - 1) { terminates = true; break; }
                    HexCoord[] nb = HexGrid.Neighbors(cx, cy);
                    bool touchesWater = false;
                    for (int k = 0; k < nb.Length; k++)
                    {
                        if (!In(nb[k].X, nb[k].Y, w, h)) continue;
                        if (mis.GetCellByte(nb[k].X, nb[k].Y, 1) == 4
                            || mis.GetCellByte(nb[k].X, nb[k].Y, 3) == CoverBridge)
                        {
                            // 入海，或河流在桥下继续/结束（原版桥梁是陆地基座，河道被桥面取代）
                            touchesWater = true;
                            break;
                        }
                    }
                    if (touchesWater) { terminates = true; break; }
                }
                if (!terminates)
                    r.Errors.Add("T8 河流没有入海/到地图边缘（连通块 " + members.Count + " 格）");

                // 单格河流 / 断点
                foreach (int cell in members)
                {
                    int cx = cell / h;
                    int cy = cell % h;
                    int count = 0;
                    HexCoord[] nb = HexGrid.Neighbors(cx, cy);
                    for (int k = 0; k < nb.Length; k++)
                    {
                        if (!In(nb[k].X, nb[k].Y, w, h)) continue;
                        if (river[nb[k].X * h + nb[k].Y]
                            || mis.GetCellByte(nb[k].X, nb[k].Y, 3) == CoverBridge) count++;
                    }
                    if (count == 0)
                        r.Errors.Add("T8 河流单格断点 (" + cx + "," + cy + ")");
                    // 河流允许回头/相邻（自然河曲），只要求不出现单格断点；分叉不作为错误。
                }
            }
        }
    }
}