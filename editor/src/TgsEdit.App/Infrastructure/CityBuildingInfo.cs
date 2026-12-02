namespace TgsEdit.App.Infrastructure
{
    /// <summary>
    /// 城市 8 建筑槽的共用元数据（文件顺序 = .mis 城市记录 +0x44..+0x60）。
    /// 名称/偏移/等级范围来自 REA 动态实验（doc\editor\mis-任务关卡格式.md §4.2.2）；
    /// 具体加成数值尚未在 REA 中定位到消费函数，作用说明按游戏机制推断并明确标注。
    /// </summary>
    public static class CityBuildingInfo
    {
        public static readonly string[] Names =
        {
            "雷达站", "生活区", "军营", "机械厂", "机场", "港口", "防空设施", "地面工事"
        };

        public static readonly string[] Icons =
        {
            "radar", "home", "barracks", "factory", "plane", "anchor", "shield", "bunker"
        };

        public static readonly int[] FileOffsets = { 0x44, 0x48, 0x4C, 0x50, 0x54, 0x58, 0x5C, 0x60 };

        private static readonly string[] Effects =
        {
            "扩大雷达/侦测范围，提升对空与远程预警；等级越高范围越大",
            "提供人口/补给与驻军恢复，支撑城市运转",
            "生产/补充步兵单位，等级限制可生产的兵种",
            "生产/维修车辆与重装备",
            "生产/起降飞机，提供空中支援",
            "生产/停靠舰船，提供海上运输",
            "提升城市对空防御，降低空袭伤害",
            "提升城市与驻军的地面防御"
        };

        /// <summary>建筑等级 tooltip：REA 已验证的偏移/等级范围 + 明确标注的机制推断。</summary>
        public static string Tooltip(int type, uint level, string slotNote = null)
        {
            if (type < 0 || type >= Names.Length) return string.Empty;
            string head = Names[type] + (string.IsNullOrEmpty(slotNote) ? string.Empty : "（" + slotNote + "）");
            string lv = level == 0 ? "未修建（0）" : level + " / 10";
            return head + " · 等级 " + lv + "\n" +
                   "作用（机制推断）：" + Effects[type] + "\n" +
                   "REA：.mis 城市记录 +0x" + FileOffsets[type].ToString("X2") +
                   "；0=未修建，1–10=等级（面板显示顺序 ≠ 文件顺序）\n" +
                   "左键 +1 · 右键 −1";
        }
    }
}