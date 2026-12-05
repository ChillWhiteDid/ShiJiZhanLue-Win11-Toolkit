using System;
using System.Collections.Generic;

namespace TgsEdit.Core.RandomMap
{
    /// <summary>
    /// 随机地图生成器（唯一实现，方案：doc\editor\随机地图生成方案.md v0.6）。
    ///
    /// 边界：
    /// - 只读 source（当前任务）作为 W/H、玩家阵营、关系矩阵、城市/单位模板；
    /// - 只返回全新的 .mis 字节，不修改 source；
    /// - 不写盘、不写胜利条件、不碰 .ren / Tgs.exe / ddraw.dll。
    ///
    /// 确定性：所有随机来自 Random(seed)；同选项 + 同种子逐字节一致。
    /// 若某次因「城市放不下 / 城市周围空间不足」失败，会按确定性的派生种子重试
    /// （同一输入仍然可复现，见 <see cref="MaxGenerateAttempts"/>）。
    ///
    /// 地形 b4 方向帧来自原版 23 个 .mis 的统计（out\tmp\terrain_analyze*.py）：
    /// 道路/河流只用「直行（对向）」与「120° 弯」帧，本生成器在寻路时禁止 60° 转向，
    /// 因此每条道路/河流都能落到原版用过的帧上。
    /// </summary>
    public static class RandomMapGenerator
    {
        /// <summary>单侧城市数上限（UI 输入上限；实际还受陆地面积/间距限制）。</summary>
        public const int MaxCityCountLimit = 40;

        /// <summary>内部重试次数（只对「放不下」这类可重试失败生效）。</summary>
        public const int MaxGenerateAttempts = 8;

        /// <summary>文本区可用字节数（末字节必须是 NUL，所以实际内容 ≤ 0x3FF）。</summary>
        public const int TextByteLimit = 0x3FF;

        // ---- 地物覆盖 b3 常量（doc\editor\mis-任务关卡格式.md §4.2） ----
        private const byte CoverNone = 0;
        private const byte CoverHill = 5;
        private const byte CoverForest = 6;
        private const byte CoverRiver = 7;
        private const byte CoverRoad = 8;
        private const byte CoverBridge = 10;
        private const byte CoverCity = 11;

        // 城市间最小六角距离（按地图尺寸缩放）
        private static int MinCityDistance(int w, int h)
        {
            int minDim = Math.Min(w, h);
            int d = minDim / 14;              // 41→2, 61→4, 81→5, 101→7
            if (d < 3) d = 3;
            if (d > 10) d = 10;
            return d;
        }

        // ======================= 公开入口 =======================

        /// <summary>生成一张新的独立任务字节；失败返回 Success=false 与中文 Error。</summary>
        public static RandomMapResult Generate(MisFile source, RandomMapOptions options)
        {
            var result = new RandomMapResult();
            if (source == null)
            {
                result.Error = "随机地图需要以当前任务作为模板，但当前没有打开任务";
                return result;
            }
            if (options == null)
            {
                result.Error = "缺少生成选项";
                return result;
            }

            string error;
            if (!ValidateOptions(source, options, out error))
            {
                result.Error = error;
                return result;
            }

            RandomMapTemplates templates = RandomMapTemplates.Resolve(source);
            result.PlayerTeam = templates.PlayerTeam;
            result.EnemyTeam = templates.EnemyTeam;
            result.TemplateNote = templates.Note;
            result.W = source.W;
            result.H = source.H;
            result.FileName = options.FileName;

            var warnings = new List<string>(templates.Warnings);
            if (options.PlayerCityCount == 0) warnings.Add("我方 0 座城市：只能靠初始部队取胜，城市不会自动提供部队");
            if (options.EnemyCityCount == 0) warnings.Add("敌方 0 座城市：消灭全部敌方单位后结束回合即可胜利");
            if (options.TotalCityCount == 0) warnings.Add("无城市地图（城市数量为 0）");

            byte[] bytes = null;
            AttemptOutcome lastFailure = null;
            int bestMax = 0;
            int usedSeed = options.Seed;

            for (int attempt = 0; attempt < MaxGenerateAttempts && bytes == null; attempt++)
            {
                int attemptSeed = attempt == 0 ? options.Seed : unchecked(options.Seed + attempt * 1000003);
                AttemptOutcome outcome = TryGenerate(source, options, templates, attemptSeed);
                if (outcome.Bytes != null)
                {
                    bytes = outcome.Bytes;
                    usedSeed = attemptSeed;
                    result.LandCellCount = outcome.LandCells;
                    result.WaterCellCount = outcome.WaterCells;
                    result.CityCount = outcome.CityCount;
                    result.GeneratedUnitCount = outcome.UnitCount;
                    result.SampleCityNames = outcome.SampleNames;
                }
                else
                {
                    lastFailure = outcome;
                    if (outcome.MaxCities > bestMax) bestMax = outcome.MaxCities;
                    if (!outcome.Retryable) break;
                }
            }

            if (bytes == null)
            {
                result.Success = false;
                result.Seed = options.Seed;
                result.MaxCityEstimate = bestMax;
                string detail = lastFailure != null ? lastFailure.Error : "未知原因";
                if (bestMax > 0 && options.TotalCityCount > bestMax)
                {
                    result.Error = detail + "（当前地形/间距下最多约 " + bestMax + " 座城市，请减少到 " + bestMax + " 座以内）";
                }
                else
                {
                    result.Error = detail;
                }
                return result;
            }

            result.Success = true;
            result.Seed = usedSeed;
            result.NewMisBytes = bytes;
            result.Warnings = warnings.ToArray();
            result.MaxCityEstimate = options.TotalCityCount;
            return result;
        }

        /// <summary>选项合法性（不依赖地形；地形容量在生成阶段校验）。</summary>
        public static bool ValidateOptions(MisFile source, RandomMapOptions options, out string error)
        {
            error = null;
            if (source == null) { error = "缺少源任务"; return false; }
            if (options == null) { error = "缺少生成选项"; return false; }

            if (source.W == 0 || source.H == 0) { error = "源任务地图尺寸非法"; return false; }

            string nameError;
            if (!ValidateFileName(options.FileName, out nameError)) { error = nameError; return false; }

            if (options.PlayerCityCount < 0 || options.PlayerCityCount > MaxCityCountLimit)
            {
                error = "我方城市数量必须在 0–" + MaxCityCountLimit + " 之间";
                return false;
            }
            if (options.EnemyCityCount < 0 || options.EnemyCityCount > MaxCityCountLimit)
            {
                error = "敌方城市数量必须在 0–" + MaxCityCountLimit + " 之间";
                return false;
            }

            if (TextCodec.ByteCount(options.Title) > TextByteLimit) { error = "任务标题超过 1023 字节（GBK）"; return false; }
            if (TextCodec.ByteCount(options.Brief) > TextByteLimit) { error = "开场介绍超过 1023 字节（GBK）"; return false; }
            if (TextCodec.ByteCount(options.Victory) > TextByteLimit) { error = "胜利介绍超过 1023 字节（GBK）"; return false; }
            if (TextCodec.ByteCount(options.Defeat) > TextByteLimit) { error = "失败介绍超过 1023 字节（GBK）"; return false; }

            if (options.IncludeStartingUnits && source.UnitCount == 0)
            {
                error = "当前任务没有可复制的单位记录：请先载入含单位的任务，或关闭「包含初始兵力」";
                return false;
            }
            if (options.PlayerCityCount == 0 && !options.IncludeStartingUnits)
            {
                error = "我方 0 座城市且不包含初始兵力：结束回合会立即判负，请增加我方城市或勾选初始兵力";
                return false;
            }
            if (options.TotalCityCount == 0 && !options.IncludeStartingUnits)
            {
                error = "城市与初始兵力都为 0：无法生成可玩的任务";
                return false;
            }
            return true;
        }

        /// <summary>文件名规则：只允许 ASCII 字母/数字/下划线/短横线，非空、不以点开头、不是 Windows 保留名。</summary>
        public static bool ValidateFileName(string fileName, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(fileName)) { error = "任务文件名不能为空"; return false; }
            if (fileName.Length > 32) { error = "任务文件名过长（最多 32 个字符）"; return false; }
            if (fileName[0] == '.') { error = "任务文件名不能以点开头"; return false; }
            foreach (char c in fileName)
            {
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-';
                if (!ok)
                {
                    error = "任务文件名只能包含 ASCII 字母、数字、下划线和短横线（不能有中文、空格、路径分隔符）";
                    return false;
                }
            }
            string upper = fileName.ToUpperInvariant();
            string[] reserved = { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };
            foreach (string r in reserved)
            {
                if (upper == r) { error = "任务文件名不能使用 Windows 保留名：" + fileName; return false; }
            }
            return true;
        }

        // ======================= 生成实现 =======================

        /// <summary>
        /// 原版道路/河流 b4 帧表覆盖的邻接掩码（位序 W=1,E=2,NW=4,NE=8,SW=16,SE=32）：
        /// 3 条直行 + 6 种 120° 弯 + 2 种三叉 + 6 个端点。不在表里的掩码没有对应帧，
        /// 游戏会画出断头/错位的地物（T-cover 校验用）。
        /// </summary>
        private static readonly int[] SupportedCoverMasks =
        {
            1, 2, 4, 8, 16, 32,
            3, 36, 24, 9, 6, 40, 33, 18, 20, 41, 22
        };

        internal static bool IsSupportedCoverMask(int mask)
        {
            for (int i = 0; i < SupportedCoverMasks.Length; i++)
            {
                if (SupportedCoverMasks[i] == mask) return true;
            }
            return false;
        }

        private sealed class AttemptOutcome
        {
            public byte[] Bytes;
            public bool Retryable;
            public string Error;
            public int MaxCities;
            public int LandCells;
            public int WaterCells;
            public int UnitCount;
            public int CityCount;
            public string[] SampleNames;
        }

        private sealed class RetryableException : Exception
        {
            public readonly int MaxCities;
            public RetryableException(string message, int maxCities) : base(message)
            {
                MaxCities = maxCities;
            }
        }

        private sealed class AttemptFailedException : Exception
        {
            public AttemptFailedException(string message) : base(message) { }
        }

        private static AttemptOutcome TryGenerate(MisFile source, RandomMapOptions options,
            RandomMapTemplates templates, int seed)
        {
            try
            {
                var builder = new Builder(source, options, templates, seed);
                return builder.Build();
            }
            catch (RetryableException ex)
            {
                return new AttemptOutcome
                {
                    Retryable = true,
                    Error = ex.Message,
                    MaxCities = ex.MaxCities
                };
            }
            catch (AttemptFailedException ex)
            {
                return new AttemptOutcome { Retryable = false, Error = ex.Message };
            }
            catch (Exception ex)
            {
                return new AttemptOutcome
                {
                    Retryable = false,
                    Error = "生成失败：" + ex.GetType().Name + "：" + ex.Message
                };
            }
        }

        /// <summary>一次完整生成（地形 → 城市 → 道路 → 部队 → 字节）。</summary>
        private sealed class Builder
        {
            private readonly MisFile _source;
            private readonly RandomMapOptions _options;
            private readonly RandomMapTemplates _templates;
            private readonly int _seed;

            private readonly int _w;
            private readonly int _h;
            private readonly int _n;
            private readonly byte[] _grid;      // W*H*5，输出字节
            private readonly Random _rng;

            private double[] _elev;
            private double[] _moist;
            private bool[] _water;
            private bool[] _mainLand;
            private int[] _distWater;

            private readonly List<CityPlan> _cities = new List<CityPlan>();
            private readonly HashSet<int> _occupied = new HashSet<int>();

            private int _landCells;
            private int _waterCells;
            private int _unitCount;
            private string[] _sampleNames = new string[0];
            private bool _avoidExistingRoads;
            private HashSet<int> _roadBlocked;

            private byte[] _hillGroup;

            public Builder(MisFile source, RandomMapOptions options, RandomMapTemplates templates, int seed)
            {
                _source = source;
                _options = options;
                _templates = templates;
                _seed = seed;
                _w = (int)source.W;
                _h = (int)source.H;
                _n = _w * _h;
                _grid = new byte[_n * 5];
                _rng = new Random(seed);
            }

            private int Cell(int x, int y) { return (x * _h + y) * 5; }
            private bool In(int x, int y) { return x >= 0 && y >= 0 && x < _w && y < _h; }
            private byte Get(int x, int y, int i) { return _grid[Cell(x, y) + i]; }
            private void Set(int x, int y, int i, byte v) { _grid[Cell(x, y) + i] = v; }

            public AttemptOutcome Build()
            {
                BuildTerrain();
                PlaceCities();
                BuildRoads();
                FinalizeCells();
                PlaceUnits();

                byte[] bytes = BuildMissionBytes();
                VerifyBytes(bytes);

                var outcome = new AttemptOutcome
                {
                    Bytes = bytes,
                    LandCells = _landCells,
                    WaterCells = _waterCells,
                    UnitCount = _unitCount,
                    CityCount = _cities.Count,
                    SampleNames = _sampleNames
                };
                return outcome;
            }

            // ---------------------------------------------------------- 1. 地形

            private void BuildTerrain()
            {
                int seedWarpX = _rng.Next();
                int seedWarpY = _rng.Next();
                int seedElev = _rng.Next();
                int seedMoist = _rng.Next();
                int seedHill = _rng.Next();
                int seedForest = _rng.Next();
                int seedTie = _rng.Next();
                int seedBandE = _rng.Next();
                int seedBandM = _rng.Next();

                double baseCell = Math.Max(6.0, Math.Min(_w, _h) / 3.5);
                double warpCell = Math.Max(8.0, Math.Min(_w, _h) / 2.2);
                double warpAmp = Math.Max(4.0, Math.Min(_w, _h) * 0.16);

                _elev = new double[_n];
                for (int x = 0; x < _w; x++)
                {
                    for (int y = 0; y < _h; y++)
                    {
                        double wx = x + (Fbm(x, y, warpCell, 3, seedWarpX) - 0.5) * warpAmp;
                        double wy = y + (Fbm(x, y, warpCell, 3, seedWarpY) - 0.5) * warpAmp;
                        double e = Fbm(wx, wy, baseCell, 4, seedElev);
                        // 拉伸对比度，让水/山都有明显区域
                        e = Clamp((e - 0.5) * 1.9 + 0.5, 0.0, 1.0);
                        _elev[x * _h + y] = e;
                    }
                }

                // 海洋/主大陆
                _water = new bool[_n];
                _mainLand = new bool[_n];
                if (_options.IncludeOcean)
                {
                    double seaLevel = 0.37;
                    bool[] bestWater = null;
                    bool[] bestMain = null;
                    int bestMainCount = -1;
                    for (int attempt = 0; attempt < 8; attempt++)
                    {
                        bool[] water = ComputeWater(seaLevel);
                        int[] component;
                        int mainId;
                        int mainCount = LargestLand(water, out component, out mainId);
                        var main = new bool[_n];
                        for (int i = 0; i < _n; i++) main[i] = !water[i] && component[i] == mainId;
                        if (mainCount > bestMainCount)
                        {
                            bestMainCount = mainCount;
                            bestWater = water;
                            bestMain = main;
                        }
                        if (mainCount >= Math.Max(60, _n * 22 / 100)) break;
                        seaLevel -= 0.04;
                        if (seaLevel < 0.18) break;
                    }
                    _water = bestWater;
                    _mainLand = bestMain;
                }
                else
                {
                    for (int i = 0; i < _n; i++) { _water[i] = false; _mainLand[i] = true; }
                }

                // 到水的距离（湿度加成；无海洋时视为到地图边缘的距离）
                _distWater = ComputeDistanceToWater();

                // 湿度
                _moist = new double[_n];
                for (int x = 0; x < _w; x++)
                {
                    for (int y = 0; y < _h; y++)
                    {
                        double m = Fbm(x + 31.7, y + 17.3, baseCell * 1.6, 3, seedMoist);
                        m = Clamp((m - 0.5) * 1.5 + 0.5, 0.0, 1.0);
                        int i = x * _h + y;
                        double nearWater = 1.0 - Clamp(_distWater[i] / 10.0, 0.0, 1.0);
                        m = Clamp(m + nearWater * 0.22, 0.0, 1.0);
                        _moist[i] = m;
                    }
                }

                // ---- 基础地表 b1：按分位数分带，保证沙地/雪地/农田都有合理占比 ----
                // 先把高度/湿度叠一层 2–5 格尺度的细节扰动，避免分带边界是大块平滑弧线：
                // 百分比切分用扰动后的值，判定也用扰动后的值，占比仍由分位数保证。
                var landIndices = new List<int>();
                for (int i = 0; i < _n; i++) if (!_water[i]) landIndices.Add(i);
                if (landIndices.Count == 0) throw new AttemptFailedException("地图上没有陆地");
                var eBand = new double[_n];
                var mBand = new double[_n];
                double bandCell = Math.Max(4.0, Math.Min(_w, _h) / 5.5);
                for (int i = 0; i < _n; i++)
                {
                    if (_water[i]) { eBand[i] = _elev[i]; mBand[i] = _moist[i]; continue; }
                    int bx = i / _h;
                    int by = i % _h;
                    double pe = Fbm(bx + 101.3, by + 57.7, bandCell, 2, seedBandE);
                    double pm = Fbm(bx + 53.1, by + 117.9, bandCell * 1.35, 2, seedBandM);
                    // 再叠一层 2–3 格尺度的高频扰动：让分界线在单格尺度上自然起伏，
                    // 而不是沿六角格走出长直线（大块的沙/雪仍然成片，不会被 T4 的 ≥12 删掉）。
                    double pf2 = Fbm(bx + 211.7, by + 97.3, 2.6, 2, seedBandE + 17);
                    double pm2 = Fbm(bx + 143.9, by + 61.1, 2.6, 2, seedBandM + 29);
                    eBand[i] = Clamp(_elev[i] + (pe - 0.5) * 0.11 + (pf2 - 0.5) * 0.065, 0.0, 1.0);
                    mBand[i] = Clamp(_moist[i] + (pm - 0.5) * 0.17 + (pm2 - 0.5) * 0.09, 0.0, 1.0);
                }
                List<int> byElev = SortIndices(landIndices, eBand);
                List<int> byMoist = SortIndices(landIndices, mBand);
                List<int> byElevRaw = SortIndices(landIndices, _elev);
                // 目标占比（以陆地计，对齐原版 23 张 .mis 的平均值：农田 ~50%、旱地 ~21%、
                // 沙地 ~14%、雪地 ~15%）：雪=高处且不太干，沙=干且不高，农田=湿润低地/低洼，
                // 其余为旱地。另加原始高度限位，避免「低洼雪原 / 高山沙地」这类不自然组合。
                double snowElevCut = ValueAtPercentile(byElev, eBand, 0.76);
                double snowMoistCut = ValueAtPercentile(byMoist, mBand, 0.22);
                double snowRawCut = ValueAtPercentile(byElevRaw, _elev, 0.62);
                double desertMoistCut = ValueAtPercentile(byMoist, mBand, 0.21);
                double desertElevCut = ValueAtPercentile(byElev, eBand, 0.88);
                double desertRawCut = ValueAtPercentile(byElevRaw, _elev, 0.88);
                double farmMoistCut = ValueAtPercentile(byMoist, mBand, 0.48);
                double farmHighElevCut = ValueAtPercentile(byElev, eBand, 0.82);
                double farmLowElevCut = ValueAtPercentile(byElev, eBand, 0.25);
                double farmLowMoistCut = ValueAtPercentile(byMoist, mBand, 0.20);

                var b1 = new byte[_n];
                for (int i = 0; i < _n; i++)
                {
                    if (_water[i]) { b1[i] = 4; continue; }
                    double e = eBand[i];
                    double m = mBand[i];
                    if (e >= snowElevCut && m >= snowMoistCut && _elev[i] >= snowRawCut) b1[i] = 3;   // 雪地
                    else if (m <= desertMoistCut && e <= desertElevCut && _elev[i] <= desertRawCut) b1[i] = 2; // 沙地
                    else if ((m >= farmMoistCut && e <= farmHighElevCut)
                             || (e <= farmLowElevCut && m >= farmLowMoistCut)) b1[i] = 0; // 农田
                    else b1[i] = 1;                                                   // 旱地
                }

                MajorityFilter(b1, 1);
                RemoveSmallPatches(b1, 2, 12);
                RemoveSmallPatches(b1, 3, 12);
                // 分界线毛边：把沙/雪/旱地/农田的交界打散成 1 格锯齿，
                // 避免出现「沿六角格走的直线分界」（现实里没有这种分界）。
                RoughenTerrainBoundaries(b1, seedTie);
                RemoveSmallPatches(b1, 2, 12);
                RemoveSmallPatches(b1, 3, 12);
                FixSandSnowAdjacency(b1);
                RemoveSmallPatches(b1, 2, 12);
                RemoveSmallPatches(b1, 3, 12);

                for (int x = 0; x < _w; x++)
                {
                    for (int y = 0; y < _h; y++)
                    {
                        int i = x * _h + y;
                        Set(x, y, 0, 0);
                        Set(x, y, 1, b1[i]);
                        Set(x, y, 2, 0);
                        Set(x, y, 3, CoverNone);
                        Set(x, y, 4, 0);
                        if (b1[i] == 4) _waterCells++; else _landCells++;
                    }
                }

                // ---- 丘陵 b3=5 / 森林 b3=6（成片出现，去孤块） ----
                // 原版 23 张 .mis 里丘陵只占陆地 1.6%（但每格是 187×176 大山体，视觉上很显眼），
                // 森林占 34%；这里对齐这个稀疏/成片比例。
                double forestMoistCut = ValueAtPercentile(byMoist, mBand, 0.38);
                byte[] coverMask = new byte[_n];
                for (int x = 0; x < _w; x++)
                {
                    for (int y = 0; y < _h; y++)
                    {
                        int i = x * _h + y;
                        if (_water[i] || !_mainLand[i]) continue;
                        double forest = Fbm(x + 19.3, y + 23.7, baseCell * 1.3, 3, seedForest);
                        if (mBand[i] >= forestMoistCut && forest > 0.48) coverMask[i] = CoverForest;
                    }
                }
                MajorityFilterCover(coverMask, 2);
                RemoveSmallCoverPatches(coverMask, CoverForest, 3);

                // 丘陵是 187×176 的大图，帧里自带「山脚地表」画片（雪山的山脚就是白的），
                // 压在两种地形的交界上会拼出硬边。原版统计：92.4%（606/656）的丘陵 6 邻格
                // 基础地表完全相同。所以这里只在「6 邻格同 b1 的同质区域」里成片生长丘陵。
                var homogeneous = new bool[_n];
                for (int i = 0; i < _n; i++)
                {
                    if (_water[i] || !_mainLand[i]) continue;
                    byte own = b1[i];
                    if (own > 3) continue;
                    bool ok = true;
                    int hx = i / _h;
                    int hy = i % _h;
                    // 山体贴图实际覆盖约 3×3 格（含环 2 的四个角），所以要求距离 ≤2 的格
                    // 基础地表全部相同：这样山脚画片四周都是同一种地表，接壤处交给基础层过渡帧。
                    for (int radius = 1; radius <= 2 && ok; radius++)
                    {
                        List<HexCoord> ring = HexGrid.Ring(hx, hy, radius);
                        for (int k = 0; k < ring.Count && ok; k++)
                        {
                            if (!In(ring[k].X, ring[k].Y)) { ok = false; break; }
                            int ni = ring[k].X * _h + ring[k].Y;
                            if (_water[ni] || b1[ni] != own) ok = false;
                        }
                    }
                    homogeneous[i] = ok;
                }
                double hillSeedElevCut = ValueAtPercentile(byElev, eBand, 0.55);
                var hillSeeds = new List<int>();
                for (int x = 0; x < _w; x++)
                {
                    for (int y = 0; y < _h; y++)
                    {
                        int i = x * _h + y;
                        if (!homogeneous[i] || eBand[i] < hillSeedElevCut) continue;
                        if (Fbm(x + 7.1, y + 3.9, baseCell * 1.1, 3, seedHill) <= 0.50) continue;
                        hillSeeds.Add(i);
                    }
                }
                Shuffle(hillSeeds);
                // 丘陵贴图一张就盖住周围一圈（约 6 格），所以只放「孤立单格山」：
                //   ① 距已有丘陵 ≥3 格，保证 187×176 的山体画片互不重叠；
                //   ② 只有 6 邻格 b1 完全相同的位置（homogeneous）才收，山脚画片与周围地表一致，
                //      接壤处由基础地表的过渡帧自然过渡，不会出现「白雪山压着草地」的硬边。
                int hillTarget = Math.Max(3, _landCells * 12 / 1000);
                var placedHills = new List<int>();
                foreach (int seedCell in hillSeeds)
                {
                    if (placedHills.Count >= hillTarget) break;
                    if (coverMask[seedCell] == CoverHill) continue;
                    int sx = seedCell / _h;
                    int sy = seedCell % _h;
                    bool tooClose = false;
                    foreach (int h in placedHills)
                    {
                        if (HexGrid.Distance(sx, sy, h / _h, h % _h) < 3) { tooClose = true; break; }
                    }
                    if (tooClose) continue;
                    coverMask[seedCell] = CoverHill;
                    placedHills.Add(seedCell);
                }
                AssignHillFrameGroups(coverMask, b1);

                // 森林边缘稀疏化：林缘只留一部分树，避免森林边界是一条生硬的六角直线。
                for (int x = 0; x < _w; x++)
                {
                    for (int y = 0; y < _h; y++)
                    {
                        int i = x * _h + y;
                        if (coverMask[i] != CoverForest) continue;
                        int forestNbrs = 0;
                        HexCoord[] nb = HexGrid.Neighbors(x, y);
                        for (int k = 0; k < nb.Length; k++)
                        {
                            if (!In(nb[k].X, nb[k].Y)) continue;
                            if (coverMask[nb[k].X * _h + nb[k].Y] == CoverForest) forestNbrs++;
                        }
                        if (forestNbrs <= 2 && Hash01(x + 101, y + 37, seedForest) < 0.45)
                            coverMask[i] = CoverNone;
                    }
                }
                for (int x = 0; x < _w; x++)
                {
                    for (int y = 0; y < _h; y++)
                    {
                        byte v = coverMask[x * _h + y];
                        if (v != 0) Set(x, y, 3, v);
                    }
                }

                // ---- 河流 b3=7 ----
                BuildRivers(seedTie);
            }

            private bool[] ComputeWater(double seaLevel)
            {
                var water = new bool[_n];
                double minDim = Math.Min(_w, _h);
                double edgeSpan = Math.Max(3.0, minDim * 0.20);
                for (int x = 0; x < _w; x++)
                {
                    for (int y = 0; y < _h; y++)
                    {
                        double edge = Math.Min(Math.Min(x, y), Math.Min(_w - 1 - x, _h - 1 - y));
                        double edgeT = Clamp(edge / edgeSpan, 0.0, 1.0);
                        // 边缘压低、中央抬高 → 一个主大陆 + 边缘海
                        double e = _elev[x * _h + y] * 0.85 + edgeT * 0.15 - (1.0 - edgeT) * 0.25;
                        water[x * _h + y] = e < seaLevel;
                    }
                }
                return water;
            }

            private int LargestLand(bool[] water, out int[] component, out int mainId)
            {
                component = new int[_n];
                for (int i = 0; i < _n; i++) component[i] = -1;
                int bestId = -1;
                int bestCount = 0;
                int id = 0;
                var stack = new Stack<int>();
                for (int start = 0; start < _n; start++)
                {
                    if (water[start] || component[start] >= 0) continue;
                    int count = 0;
                    component[start] = id;
                    stack.Push(start);
                    while (stack.Count > 0)
                    {
                        int cur = stack.Pop();
                        count++;
                        int cx = cur / _h;
                        int cy = cur % _h;
                        HexCoord[] nb = HexGrid.Neighbors(cx, cy);
                        for (int k = 0; k < nb.Length; k++)
                        {
                            int nx = nb[k].X, ny = nb[k].Y;
                            if (!In(nx, ny)) continue;
                            int ni = nx * _h + ny;
                            if (water[ni] || component[ni] >= 0) continue;
                            component[ni] = id;
                            stack.Push(ni);
                        }
                    }
                    if (count > bestCount) { bestCount = count; bestId = id; }
                    id++;
                }
                mainId = bestId;
                return bestCount;
            }

            private int[] ComputeDistanceToWater()
            {
                var dist = new int[_n];
                for (int i = 0; i < _n; i++) dist[i] = -1;
                var queue = new Queue<int>();
                bool any = false;
                for (int i = 0; i < _n; i++)
                {
                    if (!_water[i]) continue;
                    dist[i] = 0;
                    queue.Enqueue(i);
                    any = true;
                }
                if (!any)
                {
                    // 无海洋：湿度按到地图边缘的距离（越靠边越干）
                    for (int x = 0; x < _w; x++)
                    {
                        for (int y = 0; y < _h; y++)
                        {
                            dist[x * _h + y] = Math.Min(Math.Min(x, y), Math.Min(_w - 1 - x, _h - 1 - y));
                        }
                    }
                    return dist;
                }
                while (queue.Count > 0)
                {
                    int cur = queue.Dequeue();
                    int cx = cur / _h;
                    int cy = cur % _h;
                    HexCoord[] nb = HexGrid.Neighbors(cx, cy);
                    for (int k = 0; k < nb.Length; k++)
                    {
                        int nx = nb[k].X, ny = nb[k].Y;
                        if (!In(nx, ny)) continue;
                        int ni = nx * _h + ny;
                        if (dist[ni] >= 0) continue;
                        dist[ni] = dist[cur] + 1;
                        queue.Enqueue(ni);
                    }
                }
                for (int i = 0; i < _n; i++) if (dist[i] < 0) dist[i] = 99;
                return dist;
            }

            private void MajorityFilter(byte[] b1, int rounds)
            {
                for (int round = 0; round < rounds; round++)
                {
                    var next = (byte[])b1.Clone();
                    for (int x = 0; x < _w; x++)
                    {
                        for (int y = 0; y < _h; y++)
                        {
                            int i = x * _h + y;
                            if (b1[i] == 4) continue;
                            int[] counts = new int[5];
                            counts[b1[i]]++;
                            HexCoord[] nb = HexGrid.Neighbors(x, y);
                            for (int k = 0; k < nb.Length; k++)
                            {
                                if (!In(nb[k].X, nb[k].Y)) continue;
                                byte v = b1[nb[k].X * _h + nb[k].Y];
                                if (v <= 4) counts[v]++;
                            }
                            int best = b1[i], bestCount = counts[b1[i]];
                            for (int v = 0; v <= 3; v++)
                            {
                                if (counts[v] > bestCount) { best = v; bestCount = counts[v]; }
                            }
                            next[i] = (byte)best;
                        }
                    }
                    Array.Copy(next, b1, _n);
                }
            }

            private void RemoveSmallPatches(byte[] b1, byte target, int minSize)
            {
                bool[] seen = new bool[_n];
                var stack = new Stack<int>();
                for (int start = 0; start < _n; start++)
                {
                    if (seen[start] || b1[start] != target) continue;
                    var members = new List<int>();
                    seen[start] = true;
                    stack.Push(start);
                    while (stack.Count > 0)
                    {
                        int cur = stack.Pop();
                        members.Add(cur);
                        int cx = cur / _h;
                        int cy = cur % _h;
                        HexCoord[] nb = HexGrid.Neighbors(cx, cy);
                        for (int k = 0; k < nb.Length; k++)
                        {
                            if (!In(nb[k].X, nb[k].Y)) continue;
                            int ni = nb[k].X * _h + nb[k].Y;
                            if (seen[ni] || b1[ni] != target) continue;
                            seen[ni] = true;
                            stack.Push(ni);
                        }
                    }
                    if (members.Count >= minSize) continue;
                    // 并回邻接最多的非极端地表（0 农田 / 1 旱地）
                    foreach (int i in members)
                    {
                        int cx = i / _h;
                        int cy = i % _h;
                        int c0 = 0, c1 = 0;
                        HexCoord[] nb = HexGrid.Neighbors(cx, cy);
                        for (int k = 0; k < nb.Length; k++)
                        {
                            if (!In(nb[k].X, nb[k].Y)) continue;
                            byte v = b1[nb[k].X * _h + nb[k].Y];
                            if (v == 0) c0++;
                            else if (v == 1) c1++;
                        }
                        b1[i] = (byte)(c1 > c0 ? 1 : 0);
                    }
                }
            }

            /// <summary>
            /// 给基础地表分界加「毛边」：沙/雪边界随机向内蚀出 1 格缺口，农田/旱地边界
            /// 随机互换少量格子，让分界线成为不规则的锯齿，而不是沿六角格走的直线。
            /// 之后由 RemoveSmallPatches/FixSandSnowAdjacency 收尾保证 T4/T5。
            /// </summary>
            private void RoughenTerrainBoundaries(byte[] b1, int seedRough)
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    var next = (byte[])b1.Clone();
                    for (int x = 0; x < _w; x++)
                    {
                        for (int y = 0; y < _h; y++)
                        {
                            int i = x * _h + y;
                            byte own = b1[i];
                            if (own == 4) continue;
                            var counts = new int[4];
                            HexCoord[] nb = HexGrid.Neighbors(x, y);
                            for (int k = 0; k < nb.Length; k++)
                            {
                                if (!In(nb[k].X, nb[k].Y)) continue;
                                byte v = b1[nb[k].X * _h + nb[k].Y];
                                if (v <= 3) counts[v]++;
                            }
                            double r = Hash01(x + 17, y + 53, seedRough + pass * 7919);
                            if (own == 2 || own == 3)
                            {
                                // 沙/雪边界：向内蚀掉一些格（变成相邻的农田/旱地），形成海湾状缺口
                                int alt = -1;
                                if (counts[0] > 0 && counts[1] > 0) alt = counts[0] >= counts[1] ? 0 : 1;
                                else if (counts[0] > 0) alt = 0;
                                else if (counts[1] > 0) alt = 1;
                                if (alt >= 0 && r < 0.26) next[i] = (byte)alt;
                            }
                            else
                            {
                                // 农田/旱地边界：少量格子互换，让交界自然弯曲
                                if (own == 0 && counts[1] > counts[0] && r > 0.78) next[i] = 1;
                                else if (own == 1 && counts[0] > counts[1] && r > 0.78) next[i] = 0;
                            }
                        }
                    }
                    Array.Copy(next, b1, _n);
                }
            }

            private void FixSandSnowAdjacency(byte[] b1)
            {
                for (int pass = 0; pass < 4; pass++)
                {
                    bool changed = false;
                    for (int x = 0; x < _w; x++)
                    {
                        for (int y = 0; y < _h; y++)
                        {
                            int i = x * _h + y;
                            if (b1[i] != 2) continue;
                            HexCoord[] nb = HexGrid.Neighbors(x, y);
                            for (int k = 0; k < nb.Length; k++)
                            {
                                if (!In(nb[k].X, nb[k].Y)) continue;
                                if (b1[nb[k].X * _h + nb[k].Y] == 3)
                                {
                                    b1[i] = 1;
                                    changed = true;
                                    break;
                                }
                            }
                        }
                    }
                    if (!changed) break;
                }
            }

            private void MajorityFilterCover(byte[] coverMask, int rounds)
            {
                for (int round = 0; round < rounds; round++)
                {
                    var next = (byte[])coverMask.Clone();
                    for (int x = 0; x < _w; x++)
                    {
                        for (int y = 0; y < _h; y++)
                        {
                            int i = x * _h + y;
                            if (!_mainLand[i] || _water[i]) continue;
                            int hill = coverMask[i] == CoverHill ? 1 : 0;
                            int forest = coverMask[i] == CoverForest ? 1 : 0;
                            int none = 1 - hill - forest;
                            HexCoord[] nb = HexGrid.Neighbors(x, y);
                            for (int k = 0; k < nb.Length; k++)
                            {
                                if (!In(nb[k].X, nb[k].Y)) continue;
                                byte v = coverMask[nb[k].X * _h + nb[k].Y];
                                if (v == CoverHill) hill++;
                                else if (v == CoverForest) forest++;
                                else none++;
                            }
                            byte current = coverMask[i];
                            // 只在明显多数（≥5/7）时才改动，尽量保留成片形状
                            if (hill >= 5 && hill > forest && hill > none) next[i] = CoverHill;
                            else if (forest >= 5 && forest > hill && forest > none) next[i] = CoverForest;
                            else if (none >= 6) next[i] = CoverNone;
                            else next[i] = current;
                        }
                    }
                    Array.Copy(next, coverMask, _n);
                }
            }

            /// <summary>
            /// 给每片相连的丘陵指定统一的季节帧组（= 该片多数基础地表 b1）：
            /// 原版丘陵 b4 = b1×4 + 变体，若相邻丘陵各自按脚下 b1 取帧，雪山/沙山/绿山会在边界处
            /// 出现生硬的拼贴；同一片山体统一季节后，边界只剩山脚地形过渡。
            /// </summary>
            private void AssignHillFrameGroups(byte[] coverMask, byte[] b1)
            {
                _hillGroup = new byte[_n];
                var seen = new bool[_n];
                var stack = new Stack<int>();
                for (int start = 0; start < _n; start++)
                {
                    if (seen[start] || coverMask[start] != CoverHill) continue;
                    var counts = new int[4];
                    var members = new List<int>();
                    seen[start] = true;
                    stack.Push(start);
                    while (stack.Count > 0)
                    {
                        int cur = stack.Pop();
                        members.Add(cur);
                        if (b1[cur] <= 3) counts[b1[cur]]++;
                        int cx = cur / _h;
                        int cy = cur % _h;
                        HexCoord[] nb = HexGrid.Neighbors(cx, cy);
                        for (int k = 0; k < nb.Length; k++)
                        {
                            if (!In(nb[k].X, nb[k].Y)) continue;
                            int ni = nb[k].X * _h + nb[k].Y;
                            if (seen[ni] || coverMask[ni] != CoverHill) continue;
                            seen[ni] = true;
                            stack.Push(ni);
                        }
                    }
                    int best = 0;
                    for (int g = 1; g < 4; g++)
                    {
                        if (counts[g] > counts[best]) best = g;
                    }
                    foreach (int m in members) _hillGroup[m] = (byte)best;
                }
            }

            private void RemoveSmallCoverPatches(byte[] coverMask, byte target, int minSize)
            {
                bool[] seen = new bool[_n];
                var stack = new Stack<int>();
                for (int start = 0; start < _n; start++)
                {
                    if (seen[start] || coverMask[start] != target) continue;
                    var members = new List<int>();
                    seen[start] = true;
                    stack.Push(start);
                    while (stack.Count > 0)
                    {
                        int cur = stack.Pop();
                        members.Add(cur);
                        int cx = cur / _h;
                        int cy = cur % _h;
                        HexCoord[] nb = HexGrid.Neighbors(cx, cy);
                        for (int k = 0; k < nb.Length; k++)
                        {
                            if (!In(nb[k].X, nb[k].Y)) continue;
                            int ni = nb[k].X * _h + nb[k].Y;
                            if (seen[ni] || coverMask[ni] != target) continue;
                            seen[ni] = true;
                            stack.Push(ni);
                        }
                    }
                    if (members.Count >= minSize) continue;
                    foreach (int i in members) coverMask[i] = CoverNone;
                }
            }

            // ---------------------------------------------------------- 1b. 河流

            private void BuildRivers(int seedTie)
            {
                // 河流「少而长」：41×41 只放 1 条、大地图最多 2–3 条；每河至少 minLen 格，
                // 且新河与已有河保持 ≥3 格间距，避免两条短河并排。
                int riverCount = _n <= 2600 ? 2 : (_n <= 7000 ? 3 : 4);
                int minLen = Math.Max(8, Math.Min(_w, _h) / 5);
                var placed = new List<int>();
                int made = 0;
                int tries = 0;
                while (made < riverCount && tries < riverCount * 80)
                {
                    tries++;
                    int source = PickRiverSource(seedTie, tries);
                    if (source < 0) continue;
                    List<int> path = TraceRiver(source, seedTie);
                    if (path == null || path.Count < minLen) continue;
                    if (!IsRiverPathClean(path)) continue;
                    if (!RiverOnGreenLand(path)) continue;
                    if (!RiverFarFromExisting(path, placed, 3)) continue;
                    foreach (int i in path)
                    {
                        int x = i / _h;
                        int y = i % _h;
                        if (Get(x, y, 1) == 4) continue;
                        if (Get(x, y, 3) == CoverCity) continue;
                        Set(x, y, 3, CoverRiver);
                        placed.Add(i);
                    }
                    made++;
                }
                if (made == 0)
                {
                    // 兜底：从任意「无地物」陆地格出发，找一条 ≥6 格、河岸是农田/旱地的河；
                    // 找不到就保持 0 条（宁可没有河，也不要 2–3 格的断头小水沟）。
                    var fallbackSeeds = new List<int>();
                    for (int x = 1; x < _w - 1; x++)
                    {
                        for (int y = 1; y < _h - 1; y++)
                        {
                            int i = x * _h + y;
                            if (_water[i] || !_mainLand[i]) continue;
                            if (Get(x, y, 3) != CoverNone) continue;
                            fallbackSeeds.Add(i);
                        }
                    }
                    Shuffle(fallbackSeeds);
                    int fallbackMin = Math.Max(6, minLen - 2);
                    int limit = Math.Min(fallbackSeeds.Count, 400);
                    for (int attempt = 0; attempt < limit; attempt++)
                    {
                        List<int> path = TraceRiver(fallbackSeeds[attempt], seedTie);
                        if (path == null || path.Count < fallbackMin) continue;
                        if (!IsRiverPathClean(path)) continue;
                        if (!RiverOnGreenLand(path)) continue;
                        foreach (int i in path)
                        {
                            int x = i / _h, y = i % _h;
                            if (Get(x, y, 1) == 4 || Get(x, y, 3) == CoverCity) continue;
                            Set(x, y, 3, CoverRiver);
                        }
                        break;
                    }
                }
            }

            /// <summary>河流只走农田/旱地：河岸美术是草地，穿过雪原/沙漠会露出「绿岸横穿」的怪画面。</summary>
            private bool RiverOnGreenLand(List<int> path)
            {
                foreach (int c in path)
                {
                    int x = c / _h;
                    int y = c % _h;
                    if (Get(x, y, 1) == 4) continue;
                    byte b1 = Get(x, y, 1);
                    if (b1 != 0 && b1 != 1) return false;
                }
                return true;
            }

            /// <summary>新河与已有河流每格至少间隔 gap 格（六角距离），避免两条河挨太近。</summary>
            private bool RiverFarFromExisting(List<int> path, List<int> placed, int gap)
            {
                if (placed.Count == 0) return true;
                foreach (int c in path)
                {
                    int px = c / _h;
                    int py = c % _h;
                    foreach (int o in placed)
                    {
                        int ox = o / _h;
                        int oy = o % _h;
                        if (HexGrid.Distance(px, py, ox, oy) < gap) return false;
                    }
                }
                return true;
            }

            /// <summary>
            /// 河流路径必须「单格宽、不自贴、不贴已有河流」：否则会出现 2 格宽的水带/
            /// 分叉掩码，原版河流帧表里没有对应帧，游戏里会画出断头或错位的河。
            /// </summary>
            private bool IsRiverPathClean(List<int> path)
            {
                if (path == null || path.Count < 2) return false;
                var pos = new Dictionary<int, int>();
                for (int i = 0; i < path.Count; i++) pos[path[i]] = i;
                for (int i = 0; i < path.Count; i++)
                {
                    int cell = path[i];
                    int x = cell / _h;
                    int y = cell % _h;
                    HexCoord[] nb = HexGrid.Neighbors(x, y);
                    for (int k = 0; k < nb.Length; k++)
                    {
                        if (!In(nb[k].X, nb[k].Y)) continue;
                        int ni = nb[k].X * _h + nb[k].Y;
                        if (Get(nb[k].X, nb[k].Y, 3) == CoverRiver) return false;
                        int p;
                        if (pos.TryGetValue(ni, out p) && Math.Abs(p - i) != 1) return false;
                    }
                }
                return true;
            }

            private int PickRiverSource(int seedTie, int salt)
            {
                var candidates = new List<int>();
                // 随尝试次数逐步放宽「离水距离/海拔」要求，保证复杂海湾地形也能找到河源
                int baseMin = Math.Max(5, Math.Min(_w, _h) / 3);
                int minDistWater = Math.Max(4, baseMin - (salt % 10));
                double minElev = salt % 3 == 0 ? 0.50 : 0.55;
                for (int x = 1; x < _w - 1; x++)
                {
                    for (int y = 1; y < _h - 1; y++)
                    {
                        int i = x * _h + y;
                        if (_water[i] || !_mainLand[i]) continue;
                        if (Get(x, y, 3) != CoverNone) continue;
                        // 源头取高处、离水远的内陆：河道才有足够长度，不会一出山就入海。
                        if (_elev[i] <= minElev) continue;
                        if (_distWater[i] < minDistWater) continue;
                        candidates.Add(i);
                    }
                }
                if (candidates.Count == 0) return -1;
                int pick = (int)(Hash01(salt, seedTie & 0xFFFF, seedTie) * candidates.Count);
                if (pick >= candidates.Count) pick = candidates.Count - 1;
                return candidates[pick];
            }

            /// <summary>
            /// 从高处找一条到水面或地图边缘的平滑路径（A*，禁止回头、60° 转向加高代价）。
            /// 只返回陆地格；水面终点不写入（河在入海处结束）。失败返回 null。
            /// </summary>
            private List<int> TraceRiver(int start, int seedTie)
            {
                int startX = start / _h;
                int startY = start % _h;
                if (!In(startX, startY)) return null;

                int stateCount = _n * HexGrid.NeighborCount;
                var dist = new double[stateCount];
                var prev = new int[stateCount];
                for (int i = 0; i < stateCount; i++) { dist[i] = double.MaxValue; prev[i] = -1; }
                var heap = new MinHeap();
                for (int d = 0; d < HexGrid.NeighborCount; d++)
                {
                    int st = start * HexGrid.NeighborCount + d;
                    dist[st] = 0;
                    heap.Push(st, 0);
                }

                int found = -1;
                int guard = 0;
                while (heap.Count > 0 && guard++ < 400000)
                {
                    double key;
                    int st = heap.Pop(out key);
                    int cell = st / HexGrid.NeighborCount;
                    int dirIn = st % HexGrid.NeighborCount;
                    if (key > dist[st] + 1e-9) continue;
                    int cx = cell / _h;
                    int cy = cell % _h;
                    // 到水面或地图边缘即成功（水面格本身不写入河）
                    if (cell != start && (_water[cell] || cx == 0 || cy == 0 || cx == _w - 1 || cy == _h - 1))
                    {
                        found = st;
                        break;
                    }
                    for (int dOut = 0; dOut < HexGrid.NeighborCount; dOut++)
                    {
                        int diff = (dOut - dirIn + 6) % 6;
                        if (diff == 3) continue;
                        HexCoord nb = HexGrid.Neighbor(cx, cy, dOut);
                        if (!In(nb.X, nb.Y)) continue;
                        int ni = nb.X * _h + nb.Y;
                        // 不穿过已有河流/城市（避免汇流成团与破坏城市地面）
                        byte nb3 = Get(nb.X, nb.Y, 3);
                        if (nb3 == CoverRiver || nb3 == CoverCity) continue;
                        double stepCost = 1.0 + _elev[ni] * 1.2;
                        // 河谷偏好：河流尽量走农田/旱地（河岸美术是草地），避开雪原/沙地，
                        // 免得出现「绿岸河流横穿雪原」这种不自然的画面。
                        byte rb1 = Get(nb.X, nb.Y, 1);
                        if (rb1 == 0) stepCost -= 0.25;
                        else if (rb1 == 2 || rb1 == 3) stepCost += 9.0;
                        // 蜿蜒：叠加确定性噪声成本（幅度要足够大，否则 A* 还是走直线水渠）
                        stepCost += 3.2 * Fbm(nb.X + 13.7, nb.Y + 7.3, 3.2, 2, seedTie);
                        if (_water[ni]) stepCost = 0.2;              // 入海格很便宜
                        if (diff == 1 || diff == 5) stepCost += 1.2; // 60° 急转较贵
                        else if (diff == 2 || diff == 4) stepCost += 0.05; // 120° 缓弯几乎免费
                        double nd = dist[st] + stepCost;
                        int nst = ni * HexGrid.NeighborCount + dOut;
                        if (nd + 1e-9 < dist[nst])
                        {
                            dist[nst] = nd;
                            prev[nst] = st;
                            heap.Push(nst, nd);
                        }
                    }
                }
                if (found < 0) return null;

                var cells = new List<int>();
                int cur = found;
                while (cur >= 0)
                {
                    cells.Add(cur / HexGrid.NeighborCount);
                    cur = prev[cur];
                }
                cells.Reverse();
                // 去掉地图边缘外/水面终点（只保留陆地河道路径）
                var landPath = new List<int>();
                foreach (int c in cells)
                {
                    int x = c / _h;
                    int y = c % _h;
                    if (Get(x, y, 1) == 4) continue;
                    landPath.Add(c);
                }
                return landPath;
            }

            // ---- 分位数工具（生物群系分带） ----

            private static List<int> SortIndices(List<int> indices, double[] values)
            {
                var copy = new List<int>(indices);
                copy.Sort(delegate(int a, int b)
                {
                    int cmp = values[a].CompareTo(values[b]);
                    return cmp != 0 ? cmp : a.CompareTo(b);
                });
                return copy;
            }

            private static double ValueAtPercentile(List<int> sortedIndices, double[] values, double percentile)
            {
                if (sortedIndices.Count == 0) return 0;
                int idx = (int)Math.Round((sortedIndices.Count - 1) * percentile);
                if (idx < 0) idx = 0;
                if (idx >= sortedIndices.Count) idx = sortedIndices.Count - 1;
                return values[sortedIndices[idx]];
            }

            // ---------------------------------------------------------- 2. 城市

            private sealed class CityPlan
            {
                public int X;
                public int Y;
                public uint Owner;
                public string Name = string.Empty;

                /// <summary>部署格（半径 1 不足 6 个时含半径 2 的补齐格）。</summary>
                public List<int> SpotList;

                /// <summary>该城市部队使用的单位模板下标。</summary>
                public int UnitTemplateIndex = -1;
            }

            private void PlaceCities()
            {
                int total = _options.TotalCityCount;
                if (total == 0) return;

                int minDist = MinCityDistance(_w, _h);
                var candidates = new List<int>();
                for (int x = 0; x < _w; x++)
                {
                    for (int y = 0; y < _h; y++)
                    {
                        int i = x * _h + y;
                        if (!IsCitySite(x, y)) continue;
                        candidates.Add(i);
                    }
                }
                Shuffle(candidates);

                foreach (int candidate in candidates)
                {
                    if (_cities.Count >= total) break;
                    int cx = candidate / _h;
                    int cy = candidate % _h;
                    bool ok = true;
                    foreach (CityPlan city in _cities)
                    {
                        if (HexGrid.Distance(cx, cy, city.X, city.Y) < minDist) { ok = false; break; }
                    }
                    if (!ok) continue;
                    if (CountUnitSpots(cx, cy) < HexGrid.NeighborCount) continue;
                    _cities.Add(new CityPlan { X = cx, Y = cy });
                }

                if (_cities.Count < total)
                {
                    throw new RetryableException(
                        "地图上放不下 " + total + " 座城市（最小间距 " + minDist + " 格）",
                        _cities.Count);
                }

                // 归属：先随机打乱再分配，避免「我方总在上面」
                var owners = new List<uint>();
                for (int i = 0; i < _options.PlayerCityCount; i++) owners.Add(_templates.PlayerTeam);
                for (int i = 0; i < _options.EnemyCityCount; i++) owners.Add(_templates.EnemyTeam);
                Shuffle(owners);
                for (int i = 0; i < _cities.Count; i++) _cities[i].Owner = owners[i];

                // 城市名（同图唯一）
                var used = new HashSet<string>(StringComparer.Ordinal);
                foreach (CityPlan city in _cities)
                {
                    city.Name = CityNameGenerator.Next(_rng, used);
                }

                // 写城市地面（b3=11）
                foreach (CityPlan city in _cities)
                {
                    Set(city.X, city.Y, 3, CoverCity);
                    Set(city.X, city.Y, 4, 0);
                }

                // 城市记录按 (Y, X) 升序（与原版 23/23 一致；游戏加载时也会自行排序插入）
                _cities.Sort(delegate(CityPlan a, CityPlan b)
                {
                    if (a.Y != b.Y) return a.Y.CompareTo(b.Y);
                    return a.X.CompareTo(b.X);
                });

                var samples = new List<string>();
                foreach (CityPlan city in _cities)
                {
                    if (samples.Count >= 6) break;
                    samples.Add(city.Name);
                }
                _sampleNames = samples.ToArray();
            }

            private bool IsCitySite(int x, int y)
            {
                int i = x * _h + y;
                if (!_mainLand[i] || _water[i]) return false;
                if (Get(x, y, 1) == 4) return false;
                byte b3 = Get(x, y, 3);
                if (b3 == CoverRiver || b3 == CoverCity) return false;
                return true;
            }

            /// <summary>
            /// 城市周围可部署单位的格数：只数半径 1 的 6 邻格（验收要求「6 个邻格单位」）。
            /// 邻格被水/河流/城市占用时该城市选址直接不合格，而不是把部队放到 2 格外。
            /// </summary>
            private int CountUnitSpots(int cx, int cy)
            {
                int count = 0;
                foreach (HexCoord c in HexGrid.Ring(cx, cy, 1))
                {
                    if (IsUnitSpot(c.X, c.Y)) count++;
                }
                return count;
            }

            private bool IsUnitSpot(int x, int y)
            {
                if (!In(x, y)) return false;
                int i = x * _h + y;
                if (_water[i]) return false;
                byte b3 = Get(x, y, 3);
                if (b3 == CoverCity || b3 == CoverRiver) return false;
                if (Get(x, y, 1) == 4) return false;
                return TerrainCatalog.IsPassable(Get(x, y, 1), Get(x, y, 2), b3);
            }

            // ---------------------------------------------------------- 3. 道路

            private void BuildRoads()
            {
                int n = _cities.Count;
                if (n < 2) return;

                // 最小生成树（Prim，距离 = 六角距离；平票按下标稳定）
                var inTree = new bool[n];
                var best = new double[n];
                var parent = new int[n];
                for (int i = 0; i < n; i++) { best[i] = double.MaxValue; parent[i] = -1; }
                best[0] = 0;
                var edges = new List<int[]>();
                for (int step = 0; step < n; step++)
                {
                    int pick = -1;
                    for (int i = 0; i < n; i++)
                    {
                        if (inTree[i]) continue;
                        if (pick < 0 || best[i] < best[pick]) pick = i;
                    }
                    if (pick < 0) break;
                    inTree[pick] = true;
                    if (parent[pick] >= 0) edges.Add(new[] { parent[pick], pick });
                    for (int i = 0; i < n; i++)
                    {
                        if (inTree[i]) continue;
                        double d = HexGrid.Distance(_cities[pick].X, _cities[pick].Y, _cities[i].X, _cities[i].Y);
                        if (d < best[i]) { best[i] = d; parent[i] = pick; }
                    }
                }

                _avoidExistingRoads = true;
                var roadCells = new HashSet<int>();
                foreach (int[] edge in edges)
                {
                    List<int> path = null;
                    _roadBlocked = new HashSet<int>();
                    for (int attempt = 0; attempt < 8; attempt++)
                    {
                        path = FindRoad(_cities[edge[0]], _cities[edge[1]]);
                        if (path == null) break;
                        int conflict = FindRoadPathConflict(path);
                        if (conflict < 0) break;
                        _roadBlocked.Add(conflict);
                        path = null;
                    }
                    _roadBlocked = null;
                    if (path == null) path = FindRoadLoose(_cities[edge[0]], _cities[edge[1]]);
                    if (path == null)
                    {
                        throw new RetryableException("城市之间无法连通（河/海把陆地切断了）", _cities.Count);
                    }
                    foreach (int i in path)
                    {
                        roadCells.Add(i);
                        LayRoadCell(i);
                    }
                }

                // 额外环路：原版道路网比「最小生成树」密得多（约占陆地 11.8%，这里原来只有 ~5%）。
                // 按城市对距离从近到远补若干条不重复的连接，形成自然的路网环路。
                var edgeKeys = new HashSet<string>();
                foreach (int[] edge in edges)
                {
                    int a0 = Math.Min(edge[0], edge[1]);
                    int b0 = Math.Max(edge[0], edge[1]);
                    edgeKeys.Add(a0 + ":" + b0);
                }
                var pairs = new List<int[]>();
                for (int i = 0; i < n; i++)
                {
                    for (int j = i + 1; j < n; j++)
                    {
                        int d = HexGrid.Distance(_cities[i].X, _cities[i].Y, _cities[j].X, _cities[j].Y);
                        pairs.Add(new[] { d, i, j });
                    }
                }
                pairs.Sort((p, q) => p[0] != q[0] ? p[0].CompareTo(q[0]) : (p[1] != q[1] ? p[1].CompareTo(q[1]) : p[2].CompareTo(q[2])));
                int extraTarget = Math.Max(1, n / 2);
                int extraAdded = 0;
                foreach (int[] pair in pairs)
                {
                    if (extraAdded >= extraTarget) break;
                    string key = Math.Min(pair[1], pair[2]) + ":" + Math.Max(pair[1], pair[2]);
                    if (edgeKeys.Contains(key)) continue;
                    List<int> path = FindRoad(_cities[pair[1]], _cities[pair[2]]);
                    if (path == null) continue;
                    // 绕路太夸张的连法不采用（避免为了环路硬架桥/绕远）
                    if (path.Count > pair[0] * 3 + 6) continue;
                    if (FindRoadPathConflict(path) >= 0) continue;
                    // 只在不会产生「原版帧表覆盖不到的分叉/并行路」时才加环路
                    if (!RoadMasksStaySupported(roadCells, path)) continue;
                    foreach (int i in path)
                    {
                        roadCells.Add(i);
                        LayRoadCell(i);
                    }
                    edgeKeys.Add(key);
                    extraAdded++;
                }
                _avoidExistingRoads = false;
                // 把互不相连的道路碎段接通成一张路网：否则城市之间会出现「悬空的一小段路」，
                // 看起来像断头路。连通后再收尾（河流孤格等）。
                ConnectRoadComponents();
                CleanupIsolatedRiverCells();
            }

            /// <summary>
            /// 道路连通化：把剩余的小碎段用最短连接路并入最大的一支，保证所有道路是一张连通的网
            /// （否则城市之间会出现悬空的小段路，看起来像断头路）。
            /// </summary>
            private void ConnectRoadComponents()
            {
                for (int guard = 0; guard < 32; guard++)
                {
                    List<List<int>> comps = CollectRoadComponents();
                    if (comps.Count <= 1) return;
                    comps.Sort((a, b) => a.Count.CompareTo(b.Count));
                    List<int> small = comps[0];
                    List<int> main = comps[comps.Count - 1];
                    List<int> path = Dijkstra(small, main,
                        double.PositiveInfinity, double.PositiveInfinity, 4.0, false);
                    if (path == null) return;
                    bool changed = false;
                    foreach (int i in path)
                    {
                        int x = i / _h;
                        int y = i % _h;
                        if (Get(x, y, 3) == CoverRoad) continue;
                        LayRoadCell(i);
                        changed = true;
                    }
                    if (!changed) return;
                }
            }

            /// <summary>道路格（含桥）的连通块列表。</summary>
            private List<List<int>> CollectRoadComponents()
            {
                var comps = new List<List<int>>();
                var seen = new bool[_n];
                for (int s = 0; s < _n; s++)
                {
                    int sx = s / _h;
                    int sy = s % _h;
                    byte kind = Get(sx, sy, 3);
                    if (seen[s] || (kind != CoverRoad && kind != CoverBridge)) continue;
                    var comp = new List<int>();
                    var stack = new Stack<int>();
                    stack.Push(s);
                    seen[s] = true;
                    while (stack.Count > 0)
                    {
                        int cur = stack.Pop();
                        comp.Add(cur);
                        int cx = cur / _h;
                        int cy = cur % _h;
                        HexCoord[] nb = HexGrid.Neighbors(cx, cy);
                        for (int k = 0; k < nb.Length; k++)
                        {
                            if (!In(nb[k].X, nb[k].Y)) continue;
                            int ni = nb[k].X * _h + nb[k].Y;
                            if (seen[ni]) continue;
                            byte nk = Get(nb[k].X, nb[k].Y, 3);
                            if (nk != CoverRoad && nk != CoverBridge) continue;
                            seen[ni] = true;
                            stack.Push(ni);
                        }
                    }
                    comps.Add(comp);
                }
                return comps;
            }

            /// <summary>落一格道路/桥：陆地写道路；水面写桥；河流格改「桥（保留陆地基座）」。</summary>
            private void LayRoadCell(int i)
            {
                int x = i / _h;
                int y = i % _h;
                if (Get(x, y, 1) == 4)
                {
                    Set(x, y, 3, CoverBridge);
                }
                else if (Get(x, y, 3) == CoverRiver)
                {
                    // 原版桥梁 96/96 都是陆地基座（b1=0..3）+ b3=10，没有「水基座桥」；
                    // 这里保留河流格原有的 b1，b2 由 FinalizeCells 按新邻接关系重算。
                    Set(x, y, 3, CoverBridge);
                }
                else
                {
                    Set(x, y, 3, CoverRoad);
                }
            }

            /// <summary>
            /// 道路路径冲突检查：路径自贴（非相邻格的 60° 接触）或贴着已有道路，会产生原版
            /// b4 帧表覆盖不到的掩码（3+ 叉 / 60° 弯）。返回 -1 表示干净，否则返回一个应屏蔽、
            /// 重新寻路的格。
            /// </summary>
            private int FindRoadPathConflict(List<int> path)
            {
                if (path == null || path.Count < 2) return -1;
                var pos = new Dictionary<int, int>();
                for (int i = 0; i < path.Count; i++) pos[path[i]] = i;
                for (int i = 0; i < path.Count; i++)
                {
                    int cell = path[i];
                    int x = cell / _h;
                    int y = cell % _h;
                    HexCoord[] nb = HexGrid.Neighbors(x, y);
                    for (int k = 0; k < nb.Length; k++)
                    {
                        if (!In(nb[k].X, nb[k].Y)) continue;
                        int ni = nb[k].X * _h + nb[k].Y;
                        int p;
                        if (pos.TryGetValue(ni, out p))
                        {
                            if (Math.Abs(p - i) != 1) return cell;
                        }
                        else
                        {
                            byte b3 = Get(nb[k].X, nb[k].Y, 3);
                            if (b3 == CoverRoad || b3 == CoverBridge) return cell;
                        }
                    }
                }
                return -1;
            }

            /// <summary>
            /// 把 path 并入道路网后，受影响格（path 及其道路邻格）的邻接掩码是否都能在原版帧表里找到帧。
            /// 用来拒绝会产生「无帧可画」的分叉/并行路的额外环路。
            /// </summary>
            private bool RoadMasksStaySupported(HashSet<int> roadCells, List<int> path)
            {
                var temp = new HashSet<int>(roadCells);
                foreach (int c in path) temp.Add(c);
                var check = new HashSet<int>();
                foreach (int c in path)
                {
                    check.Add(c);
                    int x = c / _h;
                    int y = c % _h;
                    HexCoord[] nb = HexGrid.Neighbors(x, y);
                    for (int k = 0; k < nb.Length; k++)
                    {
                        if (!In(nb[k].X, nb[k].Y)) continue;
                        int ni = nb[k].X * _h + nb[k].Y;
                        byte b3n = Get(nb[k].X, nb[k].Y, 3);
                        if (temp.Contains(ni) || b3n == CoverRoad || b3n == CoverBridge) check.Add(ni);
                    }
                }
                foreach (int c in check)
                {
                    int x = c / _h;
                    int y = c % _h;
                    int mask = 0;
                    HexCoord[] nb = HexGrid.Neighbors(x, y);
                    for (int k = 0; k < nb.Length; k++)
                    {
                        if (!In(nb[k].X, nb[k].Y)) continue;
                        int ni = nb[k].X * _h + nb[k].Y;
                        byte b3 = Get(nb[k].X, nb[k].Y, 3);
                        bool isRoad = temp.Contains(ni) || b3 == CoverRoad || b3 == CoverBridge;
                        if (isRoad) mask |= 1 << k;
                    }
                    if (!IsSupportedCoverMask(mask)) return false;
                }
                return true;
            }

            /// <summary>
            /// 道路跨河可能把短河切断成单格残段（T8 不允许单格断点）：
            /// 把没有河流邻格的残段并回陆地（它两侧已经是桥/水，视觉上河中桥两侧收口）。
            /// </summary>
            private void CleanupIsolatedRiverCells()
            {
                for (int pass = 0; pass < 8; pass++)
                {
                    bool changed = false;
                    for (int x = 0; x < _w; x++)
                    {
                        for (int y = 0; y < _h; y++)
                        {
                            if (Get(x, y, 3) != CoverRiver) continue;
                            bool hasRiverNeighbor = false;
                            HexCoord[] nb = HexGrid.Neighbors(x, y);
                            for (int k = 0; k < nb.Length; k++)
                            {
                                if (!In(nb[k].X, nb[k].Y)) continue;
                                if (Get(nb[k].X, nb[k].Y, 3) == CoverRiver) { hasRiverNeighbor = true; break; }
                            }
                            if (hasRiverNeighbor) continue;
                            // 两岸已有桥/水：残段并回陆地（保留原地表）
                            Set(x, y, 3, CoverNone);
                            Set(x, y, 4, 0);
                            changed = true;
                        }
                    }
                    if (!changed) break;
                }
            }

            /// <summary>
            /// 城市间寻路：优先「只允许直行/120° 转向」的纯陆路（绝不为了抄近路在开阔海面架桥）；
            /// 陆路走不通时才逐步放宽（仍只允许窄水道/河流处架桥）。
            /// 起点/终点 = 城市周围的可通行陆地邻格；不经过城市中心。
            /// </summary>
            private List<int> FindRoad(CityPlan a, CityPlan b)
            {
                List<int> starts = CollectApproachCells(a);
                List<int> goals = CollectApproachCells(b);
                if (starts.Count == 0 || goals.Count == 0) return null;

                double blocked = double.PositiveInfinity;
                // 只允许「直行 / 120° 弯」：60° 急转会产生原版 b4 帧表没有的掩码（如 0x5/0x11），
                // 游戏里会画出断头或错位的道路。水面/河流一律不走：桥的美术帧自带一条河，
                // 与道路/河流方向一旦对不齐就会错位，最稳妥是让道路绕开河流（路网可从河尽头绕）。
                List<int> path = Dijkstra(starts, goals, blocked, blocked, 4.0, true);
                if (path != null) return path;
                path = Dijkstra(starts, goals, blocked, blocked, 2.0, true);
                if (path != null) return path;
                path = Dijkstra(starts, goals, blocked, blocked, 1.0, true);
                return path;
            }

            /// <summary>
            /// 兜底寻路：允许 60° 急转（会产生帧表外的掩码，属已知小瑕疵），
            /// 仅当严格寻路 + 冲突重试都失败时使用。水面一律禁止：桥的美术帧是「道路跨河」，
            /// 架在海面上会把河的画片一起画出来，看起来就是「海里冒出河流」。
            /// </summary>
            private List<int> FindRoadLoose(CityPlan a, CityPlan b)
            {
                List<int> starts = CollectApproachCells(a);
                List<int> goals = CollectApproachCells(b);
                if (starts.Count == 0 || goals.Count == 0) return null;
                return Dijkstra(starts, goals, double.PositiveInfinity, double.PositiveInfinity, 4.0, false);
            }

            private List<int> CollectApproachCells(CityPlan city)
            {
                var list = new List<int>();
                HexCoord[] nb = HexGrid.Neighbors(city.X, city.Y);
                for (int k = 0; k < nb.Length; k++)
                {
                    if (!In(nb[k].X, nb[k].Y)) continue;
                    int i = nb[k].X * _h + nb[k].Y;
                    if (Get(nb[k].X, nb[k].Y, 1) == 4) continue;              // 陆地起步（不先架桥）
                    if (Get(nb[k].X, nb[k].Y, 3) == CoverCity) continue;      // 不经过城市中心
                    if (_avoidExistingRoads)
                    {
                        byte b3 = Get(nb[k].X, nb[k].Y, 3);
                        // 尽量从没铺过路的城郊格出发，避免多路共用一格形成 3+ 叉路口
                        if (b3 == CoverRoad || b3 == CoverBridge) continue;
                    }
                    list.Add(i);
                }
                if (list.Count == 0)
                {
                    // 全被占满时退回原逻辑（保证连通性优先）
                    for (int k = 0; k < nb.Length; k++)
                    {
                        if (!In(nb[k].X, nb[k].Y)) continue;
                        int i = nb[k].X * _h + nb[k].Y;
                        if (Get(nb[k].X, nb[k].Y, 1) == 4) continue;
                        if (Get(nb[k].X, nb[k].Y, 3) == CoverCity) continue;
                        list.Add(i);
                    }
                }
                return list;
            }

            /// <summary>Dijkstra/A*（状态 = 格 × 进入方向；禁止 180° 掉头；启发式 = 到最近终点的六角距离）。</summary>
            private List<int> Dijkstra(List<int> starts, List<int> goals, double waterCost,
                double riverCost, double hillCost, bool restrictTurns)
            {
                var goalSet = new HashSet<int>(goals);
                int[] heuristic = BuildGoalDistance(goals);
                int stateCount = _n * HexGrid.NeighborCount;
                var dist = new double[stateCount];
                var prev = new int[stateCount];
                for (int i = 0; i < stateCount; i++) { dist[i] = double.MaxValue; prev[i] = -1; }
                var heap = new MinHeap();
                // 起点：任意进入方向（用 dir 0..5 各初始化一份，保证第一步方向自由）
                foreach (int s in starts)
                {
                    for (int d = 0; d < HexGrid.NeighborCount; d++)
                    {
                        int st = s * HexGrid.NeighborCount + d;
                        dist[st] = 0;
                        heap.Push(st, heuristic[s]);
                    }
                }

                int found = -1;
                while (heap.Count > 0)
                {
                    double key;
                    int st = heap.Pop(out key);
                    int cell = st / HexGrid.NeighborCount;
                    int dirIn = st % HexGrid.NeighborCount;
                    if (key > dist[st] + heuristic[cell] + 1e-9) continue;
                    if (goalSet.Contains(cell)) { found = st; break; }
                    int cx = cell / _h;
                    int cy = cell % _h;
                    for (int dOut = 0; dOut < HexGrid.NeighborCount; dOut++)
                    {
                        int diff = (dOut - dirIn + 6) % 6;
                        if (diff == 3) continue;                     // 180° 掉头
                        if (restrictTurns && diff != 0 && diff != 2 && diff != 4) continue; // 禁止 60° 转向
                        HexCoord nb = HexGrid.Neighbor(cx, cy, dOut);
                        if (!In(nb.X, nb.Y)) continue;
                        int ni = nb.X * _h + nb.Y;
                        double stepCost = EnterCost(nb.X, nb.Y, waterCost, riverCost, hillCost);
                        if (double.IsPositiveInfinity(stepCost)) continue;
                        if (restrictTurns && diff != 0) stepCost += 0.25; // 轻微偏好直行
                        double nd = dist[st] + stepCost;
                        int nst = ni * HexGrid.NeighborCount + dOut;
                        if (nd + 1e-9 < dist[nst])
                        {
                            dist[nst] = nd;
                            prev[nst] = st;
                            heap.Push(nst, nd + heuristic[ni]);
                        }
                    }
                }
                if (found < 0) return null;

                var cells = new List<int>();
                int cur = found;
                while (cur >= 0)
                {
                    cells.Add(cur / HexGrid.NeighborCount);
                    cur = prev[cur];
                }
                cells.Reverse();
                // 去掉重复（起点多方向初始化可能造成同格重复，理论上不会）
                var unique = new List<int>();
                foreach (int c in cells)
                {
                    if (unique.Count == 0 || unique[unique.Count - 1] != c) unique.Add(c);
                }
                return unique;
            }

            /// <summary>每个格到最近终点的六角距离（多源 BFS，A* 启发式）。</summary>
            private int[] BuildGoalDistance(List<int> goals)
            {
                var dist = new int[_n];
                for (int i = 0; i < _n; i++) dist[i] = int.MaxValue;
                var queue = new Queue<int>();
                foreach (int g in goals)
                {
                    if (dist[g] == 0) continue;
                    dist[g] = 0;
                    queue.Enqueue(g);
                }
                while (queue.Count > 0)
                {
                    int cur = queue.Dequeue();
                    int cx = cur / _h;
                    int cy = cur % _h;
                    HexCoord[] nb = HexGrid.Neighbors(cx, cy);
                    for (int k = 0; k < nb.Length; k++)
                    {
                        if (!In(nb[k].X, nb[k].Y)) continue;
                        int ni = nb[k].X * _h + nb[k].Y;
                        if (dist[ni] != int.MaxValue) continue;
                        dist[ni] = dist[cur] + 1;
                        queue.Enqueue(ni);
                    }
                }
                for (int i = 0; i < _n; i++) if (dist[i] == int.MaxValue) dist[i] = _w + _h;
                return dist;
            }

            private double EnterCost(int x, int y, double waterCost, double riverCost, double hillCost)
            {
                byte b1 = Get(x, y, 1);
                byte b3 = Get(x, y, 3);
                if (b3 == CoverCity) return double.PositiveInfinity;
                if (_roadBlocked != null && _roadBlocked.Contains(x * _h + y)) return double.PositiveInfinity;
                double cost;
                if (b1 == 4) cost = waterCost;
                else if (b3 == CoverRiver) cost = riverCost;
                else if (b3 == CoverHill) cost = hillCost;
                else if (b3 == CoverForest) cost = 2.5;
                else
                {
                    switch (b1)
                    {
                        case 0: cost = 1.0; break;
                        case 1: cost = 1.2; break;
                        case 2: cost = 1.6; break;
                        case 3: cost = 2.2; break;
                        default: cost = 1.0; break;
                    }
                }
                // 铺路阶段：尽量不走已经铺过的路，也避开已有道路的相邻格
                //（否则会在城郊/并行段形成原版帧表没有的 3+ 叉路口）
                if (_avoidExistingRoads)
                {
                    if (b3 == CoverRoad || b3 == CoverBridge) cost += 30.0;
                    int adjacency = 0;
                    HexCoord[] nb = HexGrid.Neighbors(x, y);
                    for (int k = 0; k < nb.Length; k++)
                    {
                        if (!In(nb[k].X, nb[k].Y)) continue;
                        byte b3n = Get(nb[k].X, nb[k].Y, 3);
                        if (b3n == CoverRoad || b3n == CoverBridge) adjacency++;
                    }
                    cost += adjacency * 12.0;
                }
                return cost;
            }

            // ---------------------------------------------------------- 4. 收尾（b2/b0/b4）

            private void FinalizeCells()
            {
                // b2 = 基础层「边掩码」（原版语义，位序 bit0=W、bit1=SW、bit2=SE、bit3=E、bit4=NE、bit5=NW）：
                //   水面：陆地邻格掩码（0=深水，非 0=海岸；Sea 帧按掩码取海滩朝向）；
                //   陆地：与自身 b1 不同的邻格掩码（Earth/Desert/Snow 帧按掩码取过渡边）。
                // 原版 23 个 .mis 统计：水面 99.11% 精确、陆地 98.4–99.5% 精确（b1=0 的 b2 渲染器
                // 不读取——草地块固定用 b0%4——但原版数据同样写入，这里保持一致）。
                for (int x = 0; x < _w; x++)
                {
                    for (int y = 0; y < _h; y++)
                    {
                        byte b1 = Get(x, y, 1);
                        byte b3 = Get(x, y, 3);
                        int mask = 0;
                        // 跨海桥梁格：桥下按深水画（b2=0）。若沿用海岸掩码，会画出海滩环岛，
                        // 在海上看起来像一块青色/沙滩色补丁。
                        if (!(b1 == 4 && b3 == CoverBridge))
                        {
                            HexCoord[] nb = HexGrid.Neighbors(x, y);
                            for (int k = 0; k < nb.Length; k++)
                            {
                                if (!In(nb[k].X, nb[k].Y)) continue;
                                byte nb1 = Get(nb[k].X, nb[k].Y, 1);
                                if (b1 == 4)
                                {
                                    if (nb1 != 4) mask |= 1 << HexGrid.SideBit(k);
                                }
                                else if (nb1 != b1)
                                {
                                    mask |= 1 << HexGrid.SideBit(k);
                                }
                            }
                        }
                        Set(x, y, 2, (byte)mask);
                    }
                }

                // b0：陆地 = 基础帧低位（0..3）；水面 = 动画相位（0..3）
                for (int x = 0; x < _w; x++)
                {
                    for (int y = 0; y < _h; y++) Set(x, y, 0, (byte)_rng.Next(4));
                }

                // b4：按地物类型取帧
                for (int x = 0; x < _w; x++)
                {
                    for (int y = 0; y < _h; y++)
                    {
                        byte b3 = Get(x, y, 3);
                        switch (b3)
                        {
                            case CoverHill:
                                // 原版丘陵 b4 = 基础地表×4 + 变体(0..3)；同一片山体统一用多数地表组
                                int hillGroup = _hillGroup != null
                                    ? _hillGroup[x * _h + y]
                                    : Math.Min(Get(x, y, 1), (byte)3);
                                Set(x, y, 4, (byte)(hillGroup * 4 + _rng.Next(4)));
                                break;
                            case CoverForest:
                                // 原版森林 b4：雪地 4..7、沙地 8..11、农田/旱地 0..3
                                int forestGroup = Get(x, y, 1) == 3 ? 1 : (Get(x, y, 1) == 2 ? 2 : 0);
                                Set(x, y, 4, (byte)(forestGroup * 4 + _rng.Next(4)));
                                break;
                            case CoverRiver:
                                int riverMask = ConnectionMask(x, y, true);
                                Set(x, y, 4, (byte)RiverFrame(riverMask, IsRiverMouth(x, y)));
                                break;
                            case CoverRoad:
                                Set(x, y, 4, (byte)RoadFrame(ConnectionMask(x, y, false)));
                                break;
                            case CoverBridge:
                                Set(x, y, 4, (byte)BridgeFrame(ConnectionMask(x, y, false), ConnectionMask(x, y, true)));
                                break;
                            case CoverCity:
                                // 原版城市地面 b4 在 0..9 之间（城市外观变体）
                                Set(x, y, 4, (byte)_rng.Next(10));
                                break;
                            default:
                                Set(x, y, 4, 0);
                                break;
                        }
                    }
                }
            }

            /// <summary>邻接方向掩码：bit0 W、bit1 E、bit2 NW、bit3 NE、bit4 SW、bit5 SE。</summary>
            private int ConnectionMask(int x, int y, bool riverMode)
            {
                int mask = 0;
                HexCoord[] nb = HexGrid.Neighbors(x, y);
                for (int k = 0; k < nb.Length; k++)
                {
                    if (!In(nb[k].X, nb[k].Y)) continue;
                    byte b3 = Get(nb[k].X, nb[k].Y, 3);
                    bool connect;
                    if (riverMode) connect = b3 == CoverRiver || b3 == CoverBridge;
                    // 河流的方向掩码把「桥」也算作河道延续：原版统计里邻桥的河流格使用
                    // 「河+桥」的组合帧（如 mask=0x18 直行 27 次），否则河到桥边会断头。
                    // 道路/桥视为同一网络；城市不算方向连接（原版道路到城边用「端点帧」收口，
                    // 帧表里没有把城市方向算进去的掩码）。
                    else connect = b3 == CoverRoad || b3 == CoverBridge;
                    if (connect) mask |= 1 << k;
                }
                return mask;
            }

            // ---------------------------------------------------------- 5. 部队

            private void PlaceUnits()
            {
                _unitCount = 0;
                if (!_options.IncludeStartingUnits) return;
                if (_templates.PlayerTemplateIndex < 0 || _templates.EnemyTemplateIndex < 0)
                {
                    throw new AttemptFailedException("当前任务没有可复制的单位记录");
                }

                for (int c = 0; c < _cities.Count; c++)
                {
                    CityPlan city = _cities[c];
                    List<int> spots = FindUnitSpots(city);
                    if (spots == null)
                    {
                        throw new RetryableException(
                            "城市 (" + city.X + "," + city.Y + ") 周围空间不足，放不下 6 个单位", _cities.Count);
                    }
                    int templateIndex = city.Owner == _templates.PlayerTeam
                        ? _templates.PlayerTemplateIndex
                        : _templates.EnemyTemplateIndex;
                    foreach (int spot in spots)
                    {
                        int x = spot / _h;
                        int y = spot % _h;
                        _occupied.Add(spot);
                        _unitCount++;
                    }
                    _cities[c].SpotList = spots;
                    _cities[c].UnitTemplateIndex = templateIndex;
                }
            }

            private List<int> FindUnitSpots(CityPlan city)
            {
                var spots = new List<int>();
                AddSpotCandidates(city, HexGrid.Ring(city.X, city.Y, 1), spots, false);
                if (spots.Count < HexGrid.NeighborCount)
                {
                    AddSpotCandidates(city, HexGrid.Ring(city.X, city.Y, 2), spots, true);
                }
                if (spots.Count < HexGrid.NeighborCount) return null;
                if (spots.Count > HexGrid.NeighborCount)
                {
                    // 取前 6 个（环序固定，结果确定）
                    spots.RemoveRange(HexGrid.NeighborCount, spots.Count - HexGrid.NeighborCount);
                }
                return spots;
            }

            private void AddSpotCandidates(CityPlan city, List<HexCoord> ring, List<int> spots, bool requireNearest)
            {
                foreach (HexCoord c in ring)
                {
                    if (!In(c.X, c.Y)) continue;
                    int i = c.X * _h + c.Y;
                    if (_occupied.Contains(i)) continue;
                    if (!IsUnitSpot(c.X, c.Y)) continue;
                    if (requireNearest)
                    {
                        // 半径 2 补齐格必须离本城最近，避免同一阵营两城之间归属错乱
                        bool tooCloseToOther = false;
                        foreach (CityPlan other in _cities)
                        {
                            if (other == city) continue;
                            int d = HexGrid.Distance(c.X, c.Y, other.X, other.Y);
                            if (d <= HexGrid.Distance(c.X, c.Y, city.X, city.Y)) { tooCloseToOther = true; break; }
                        }
                        if (tooCloseToOther) continue;
                    }
                    spots.Add(i);
                }
            }

            // ---------------------------------------------------------- 6. 组装 .mis

            private byte[] BuildMissionBytes()
            {
                // 城市记录：模板复制 + 覆盖名称/归属/坐标/8 建筑槽
                var cityRecords = new List<byte[]>();
                byte[] cityTemplate = _templates.CityTemplateIndex >= 0
                    ? _source.GetCityRecord(_templates.CityTemplateIndex)
                    : null;
                foreach (CityPlan city in _cities)
                {
                    var rec = new byte[MisFile.CityRecordSize];
                    if (cityTemplate != null) Array.Copy(cityTemplate, rec, MisFile.CityRecordSize);
                    WriteName(rec, 0x00, 0x20, city.Name);
                    WriteUInt32(rec, 0x20, city.Owner);
                    WriteUInt32(rec, 0x24, (uint)city.X);
                    WriteUInt32(rec, 0x28, (uint)city.Y);
                    for (int slot = 0; slot < 8; slot++) WriteUInt32(rec, 0x44 + slot * 4, 1);
                    cityRecords.Add(rec);
                }

                // 单位记录：模板复制 + 清名/队伍/坐标/等级/变体
                var unitRecords = new List<byte[]>();
                for (int c = 0; c < _cities.Count; c++)
                {
                    CityPlan city = _cities[c];
                    if (city.SpotList == null) continue;
                    foreach (int spot in city.SpotList)
                    {
                        byte[] rec = _source.GetUnitRecord(city.UnitTemplateIndex);
                        if (rec == null) throw new AttemptFailedException("单位模板读取失败");
                        Array.Clear(rec, 0x18, 0x20);
                        Array.Clear(rec, 0x38, 0x20);
                        WriteUInt32(rec, 0x08, 0);              // 等级-1 = 0 → 1 级
                        WriteUInt32(rec, 0x0C, 0);              // 变体 0
                        WriteUInt32(rec, 0x10, (uint)(spot / _h));
                        WriteUInt32(rec, 0x14, (uint)(spot % _h));
                        rec[0x58] = (byte)city.Owner;
                        unitRecords.Add(rec);
                    }
                }

                byte[] bytes = _source.BuildNewMission(_grid, cityRecords, unitRecords,
                    _options.Title, _options.Brief, _options.Victory, _options.Defeat, _templates.PlayerTeam);
                return bytes;
            }

            private void VerifyBytes(byte[] bytes)
            {
                string error;
                MisFile check = MisFile.LoadBytes(bytes, out error);
                if (check == null)
                {
                    throw new AttemptFailedException("生成结果无法重新解析：" + error);
                }
                RandomMapCheckResult report = RandomMapValidator.Validate(check, _options, _templates.PlayerTeam, _templates.EnemyTeam);
                if (report.Errors.Count > 0)
                {
                    throw new AttemptFailedException("生成结果未通过自检：" + string.Join("；", report.Errors.ToArray()));
                }
            }

            // ---------------------------------------------------------- 工具

            private static void WriteUInt32(byte[] buffer, int offset, uint value)
            {
                buffer[offset] = (byte)value;
                buffer[offset + 1] = (byte)(value >> 8);
                buffer[offset + 2] = (byte)(value >> 16);
                buffer[offset + 3] = (byte)(value >> 24);
            }

            private static void WriteName(byte[] buffer, int offset, int capacity, string name)
            {
                Array.Clear(buffer, offset, capacity);
                if (string.IsNullOrEmpty(name)) return;
                byte[] encoded = TextCodec.Encode(name);
                int n = Math.Min(encoded.Length, capacity - 1);
                Array.Copy(encoded, 0, buffer, offset, n);
                buffer[offset + n] = 0;
            }

            private void Shuffle<T>(List<T> list)
            {
                for (int i = list.Count - 1; i > 0; i--)
                {
                    int j = _rng.Next(i + 1);
                    T tmp = list[i];
                    list[i] = list[j];
                    list[j] = tmp;
                }
            }

            // ---- 值噪声 ----

            private static double Smooth(double t)
            {
                return t * t * (3.0 - 2.0 * t);
            }

            private static double Clamp(double v, double min, double max)
            {
                if (v < min) return min;
                if (v > max) return max;
                return v;
            }

            private static double Hash01(int x, int y, int seed)
            {
                unchecked
                {
                    uint h = (uint)seed;
                    h ^= (uint)x * 0x9E3779B1u;
                    h = (h << 13) | (h >> 19);
                    h ^= (uint)y * 0x85EBCA77u;
                    h ^= h >> 15;
                    h *= 0xC2B2AE3Du;
                    h ^= h >> 13;
                    return (h & 0xFFFFFFu) / 16777215.0;
                }
            }

            private static double ValueNoise(double x, double y, double cell, int seed)
            {
                double gx = x / cell;
                double gy = y / cell;
                int x0 = (int)Math.Floor(gx);
                int y0 = (int)Math.Floor(gy);
                double fx = Smooth(gx - x0);
                double fy = Smooth(gy - y0);
                double v00 = Hash01(x0, y0, seed);
                double v10 = Hash01(x0 + 1, y0, seed);
                double v01 = Hash01(x0, y0 + 1, seed);
                double v11 = Hash01(x0 + 1, y0 + 1, seed);
                double a = v00 + (v10 - v00) * fx;
                double b = v01 + (v11 - v01) * fx;
                return a + (b - a) * fy;
            }

            private static double Fbm(double x, double y, double baseCell, int octaves, int seed)
            {
                double sum = 0;
                double amp = 1;
                double total = 0;
                double cell = baseCell;
                for (int i = 0; i < octaves; i++)
                {
                    sum += ValueNoise(x, y, cell, seed + i * 1013) * amp;
                    total += amp;
                    amp *= 0.5;
                    cell *= 0.5;
                }
                return total > 0 ? sum / total : 0.5;
            }

            // ---- 方向帧（b4） ----

            /// <summary>
            /// 原版 23 个 .mis 统计出的「邻接掩码 → b4 帧」表（道路与河流共用同一套直行/120° 弯帧）。
            /// 掩码 bit 顺序：W=1, E=2, NW=4, NE=8, SW=16, SE=32。
            /// </summary>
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

            private int RoadFrame(int mask)
            {
                return FrameForMask(mask, SingleMaskFrames);
            }

            private int RiverFrame(int mask, bool isMouth)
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
            private bool IsRiverMouth(int x, int y)
            {
                HexCoord[] nb = HexGrid.Neighbors(x, y);
                for (int k = 0; k < nb.Length; k++)
                {
                    if (!In(nb[k].X, nb[k].Y)) return true;
                    if (Get(nb[k].X, nb[k].Y, 1) == 4) return true;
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
            private int BridgeFrame(int roadMask, int riverMask)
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
        }

        // ======================= 最小堆（Dijkstra 用） =======================

        private sealed class MinHeap
        {
            private int[] _node = new int[256];
            private double[] _key = new double[256];
            private int _count;

            public int Count { get { return _count; } }

            public void Push(int node, double key)
            {
                if (_count == _node.Length)
                {
                    Array.Resize(ref _node, _node.Length * 2);
                    Array.Resize(ref _key, _key.Length * 2);
                }
                int i = _count++;
                _node[i] = node;
                _key[i] = key;
                while (i > 0)
                {
                    int parent = (i - 1) / 2;
                    if (_key[parent] <= _key[i]) break;
                    Swap(i, parent);
                    i = parent;
                }
            }

            public int Pop(out double key)
            {
                int result = _node[0];
                key = _key[0];
                _count--;
                if (_count > 0)
                {
                    _node[0] = _node[_count];
                    _key[0] = _key[_count];
                    int i = 0;
                    while (true)
                    {
                        int left = i * 2 + 1;
                        int right = left + 1;
                        int smallest = i;
                        if (left < _count && _key[left] < _key[smallest]) smallest = left;
                        if (right < _count && _key[right] < _key[smallest]) smallest = right;
                        if (smallest == i) break;
                        Swap(i, smallest);
                        i = smallest;
                    }
                }
                return result;
            }

            private void Swap(int a, int b)
            {
                int tn = _node[a]; _node[a] = _node[b]; _node[b] = tn;
                double tk = _key[a]; _key[a] = _key[b]; _key[b] = tk;
            }
        }
    }
}