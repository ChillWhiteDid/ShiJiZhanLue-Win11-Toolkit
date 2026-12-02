namespace TgsEdit.App.Infrastructure
{
    /// <summary>关卡类页面之间共享的小状态（同一会话内切页不丢）。</summary>
    public static class LevelState
    {
        /// <summary>上次打开的任务路径（地形/城市/单位/摘要共用）。</summary>
        public static string LastMissionPath;

        /// <summary>上次打开的存档路径（存档/存档城市共用）。</summary>
        public static string LastSavePath;

        /// <summary>上次选中的单位（Group/Name）与等级/变体（单位数值页）。</summary>
        public static string LastRenUnitKey;
        public static int LastRenLevel = 1;
        public static int LastRenVariant = 0;

        /// <summary>待定位的城市（城市页「在地图上定位」→ 地形页选中）。</summary>
        public static bool HasPendingCity;
        public static string PendingCityMissionPath;
        public static int PendingCityX;
        public static int PendingCityY;
    }
}