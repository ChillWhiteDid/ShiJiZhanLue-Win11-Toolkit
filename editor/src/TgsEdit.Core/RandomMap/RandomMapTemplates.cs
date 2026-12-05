using System;
using System.Collections.Generic;

namespace TgsEdit.Core.RandomMap
{
    /// <summary>
    /// 从当前任务解析出的生成模板（随机地图生成方案 §2.2 / §5.1 / §6.2）：
    /// - 玩家阵营 = 源任务 +0x10C4；敌方阵营按「非玩家城市归属 → 非玩家单位队伍 → 默认」推断；
    /// - 城市模板 = 源任务第一条城市记录；单位模板 = 源任务第一条同阵营单位记录。
    /// 全部只读，不修改源任务。
    /// </summary>
    public sealed class RandomMapTemplates
    {
        public uint PlayerTeam;
        public uint EnemyTeam;

        /// <summary>敌方阵营来自兜底规则（源任务既没有敌方城市也没有敌方单位）。</summary>
        public bool EnemyTeamFallback;

        /// <summary>城市模板记录下标；-1 = 源任务没有城市记录（生成最小记录）。</summary>
        public int CityTemplateIndex = -1;

        /// <summary>我方单位模板下标；-1 = 没有可用记录。</summary>
        public int PlayerTemplateIndex = -1;

        /// <summary>敌方单位模板下标；-1 = 没有可用记录。</summary>
        public int EnemyTemplateIndex = -1;

        /// <summary>我方模板不是本阵营记录，而是借用其它记录（生成时覆盖队伍）。</summary>
        public bool PlayerTemplateBorrowed;

        /// <summary>敌方模板不是本阵营记录（同上）。</summary>
        public bool EnemyTemplateBorrowed;

        public int CityCount;
        public int UnitCount;

        /// <summary>源任务是否有任何可复制的单位记录（决定「包含初始兵力」能否勾选）。</summary>
        public bool HasAnyUnitTemplate { get { return UnitCount > 0; } }

        /// <summary>模板来源说明（UI 摘要用，例如「我方 t2（单位 #7）· 敌方 t1（单位 #3）」）。</summary>
        public string Note = string.Empty;

        /// <summary>解析模板时产生的非致命提示。</summary>
        public List<string> Warnings = new List<string>();

        private static bool IsTeam(uint team)
        {
            return team <= 6;
        }

        /// <summary>推断玩家/敌方阵营、选择模板。source 为 null 时返回 null。</summary>
        public static RandomMapTemplates Resolve(MisFile source)
        {
            if (source == null) return null;

            var t = new RandomMapTemplates();
            t.CityCount = (int)source.CityCount;
            t.UnitCount = (int)source.UnitCount;

            uint player = source.PlayerTeam;
            if (!IsTeam(player))
            {
                t.Warnings.Add("源任务玩家阵营字段非法（" + player + "），按 t0 处理");
                player = 0;
            }
            t.PlayerTeam = player;
            t.CityTemplateIndex = source.CityCount > 0 ? 0 : -1;

            // ---- 敌方阵营：非玩家城市归属（排除与玩家结盟的阵营）最多者 ----
            var cityOwners = new Dictionary<uint, int>();
            var unitTeams = new Dictionary<uint, int>();
            for (int i = 0; i < source.CityCount; i++)
            {
                uint owner = source.GetCityOwner(i);
                if (!IsTeam(owner) || owner == player || source.GetRelation((int)owner, (int)player) != 0) continue;
                int n;
                cityOwners.TryGetValue(owner, out n);
                cityOwners[owner] = n + 1;
            }
            for (int i = 0; i < source.UnitCount; i++)
            {
                uint team = source.GetUnitTeam(i);
                if (!IsTeam(team) || team == player || source.GetRelation((int)team, (int)player) != 0) continue;
                int n;
                unitTeams.TryGetValue(team, out n);
                unitTeams[team] = n + 1;
            }

            uint enemy = 0;
            bool found = false;
            if (TryMostCommonTeam(cityOwners, out enemy)) found = true;
            else if (TryMostCommonTeam(unitTeams, out enemy)) found = true;

            if (!found)
            {
                enemy = player == 1 ? 2u : 1u;
                t.EnemyTeamFallback = true;
                t.Warnings.Add("源任务没有敌方城市/单位，敌方阵营按默认取 t" + enemy);
            }
            t.EnemyTeam = enemy;

            // ---- 单位模板：第一条同阵营记录；没有则借其它记录并覆盖队伍 ----
            t.PlayerTemplateIndex = FirstUnitOfTeam(source, player);
            if (t.PlayerTemplateIndex < 0 && source.UnitCount > 0)
            {
                t.PlayerTemplateIndex = FirstUnitNotTeam(source, player);
                if (t.PlayerTemplateIndex >= 0)
                {
                    t.PlayerTemplateBorrowed = true;
                    t.Warnings.Add("源任务没有 t" + player + " 单位记录，我方部队借用其它记录模板（队伍会被改写为 t" + player + "）");
                }
            }

            t.EnemyTemplateIndex = FirstUnitOfTeam(source, enemy);
            if (t.EnemyTemplateIndex < 0 && source.UnitCount > 0)
            {
                t.EnemyTemplateIndex = FirstUnitNotTeam(source, player);
                if (t.EnemyTemplateIndex < 0) t.EnemyTemplateIndex = 0;
                t.EnemyTemplateBorrowed = true;
                t.Warnings.Add("源任务没有 t" + enemy + " 单位记录，敌方部队借用其它记录模板（队伍会被改写为 t" + enemy + "）");
            }

            if (!t.HasAnyUnitTemplate)
            {
                t.Warnings.Add("当前任务没有可复制的单位记录：初始兵力不可用");
            }

            t.Note = BuildNote(t);
            return t;
        }

        private static string BuildNote(RandomMapTemplates t)
        {
            string player = "t" + t.PlayerTeam + (t.PlayerTemplateIndex >= 0
                ? "（单位 #" + t.PlayerTemplateIndex + (t.PlayerTemplateBorrowed ? "，借用" : "") + "）"
                : "（无单位模板）");
            string enemy = "t" + t.EnemyTeam + (t.EnemyTemplateIndex >= 0
                ? "（单位 #" + t.EnemyTemplateIndex + (t.EnemyTemplateBorrowed ? "，借用" : "") + "）"
                : "（无单位模板）");
            string city = t.CityTemplateIndex >= 0 ? "城市 #0" : "无（生成最小记录）";
            return "我方 " + player + " · 敌方 " + enemy + " · 城市模板 " + city;
        }

        private static bool TryMostCommonTeam(Dictionary<uint, int> counts, out uint team)
        {
            team = 0;
            bool found = false;
            int best = -1;
            foreach (KeyValuePair<uint, int> pair in counts)
            {
                // 数量优先，平票取较小阵营号，保证确定性
                if (pair.Value > best || (pair.Value == best && pair.Key < team))
                {
                    best = pair.Value;
                    team = pair.Key;
                    found = true;
                }
            }
            return found;
        }

        private static int FirstUnitOfTeam(MisFile source, uint team)
        {
            for (int i = 0; i < source.UnitCount; i++)
            {
                if (source.GetUnitTeam(i) == team) return i;
            }
            return -1;
        }

        private static int FirstUnitNotTeam(MisFile source, uint team)
        {
            for (int i = 0; i < source.UnitCount; i++)
            {
                if (source.GetUnitTeam(i) != team) return i;
            }
            return -1;
        }

        /// <summary>
        /// 从源任务推断城市数量默认值：我方 = 玩家阵营城市数、敌方 = 敌方阵营城市数；
        /// 两者都为 0 时给 3/3（无城市任务的默认体验）。
        /// </summary>
        public static void SuggestCityCounts(MisFile source, RandomMapTemplates templates,
            out int playerCities, out int enemyCities)
        {
            playerCities = 0;
            enemyCities = 0;
            if (source == null || templates == null) return;

            for (int i = 0; i < source.CityCount; i++)
            {
                uint owner = source.GetCityOwner(i);
                if (owner == templates.PlayerTeam) playerCities++;
                else if (owner == templates.EnemyTeam) enemyCities++;
            }
            if (playerCities + enemyCities == 0)
            {
                playerCities = 3;
                enemyCities = 3;
            }
        }
    }
}