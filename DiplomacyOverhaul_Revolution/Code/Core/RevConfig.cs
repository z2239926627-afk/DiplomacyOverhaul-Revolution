using NeoModLoader.api;

namespace DiplomacyOverhaul.Revolution
{
    public static class RevConfig
    {
        public static ModConfig Config;

        public static bool Enabled => GetBool("rev_group_general", "rev_enabled", true);
        public static float OutbreakChance => GetInt("rev_group_general", "rev_outbreak_chance", 18) / 100f;
        public static float AssassinationChance => GetInt("rev_group_general", "rev_assassination_chance", 15) / 100f;
        public static int SplitCityLimit => GetInt("rev_group_general", "rev_split_city_limit", 8);
        public static bool WideDietWindow => GetBool("rev_group_general", "rev_wide_diet_window", true);
        public static bool DebugLog => GetBool("rev_group_general", "rev_debug_log", false);

#if REV_DEV
        public static bool DevFastMode => GetBool("rev_group_dev", "rev_dev_fast_mode", false);
        public static bool DevSkipDecline => GetBool("rev_group_dev", "rev_dev_skip_decline", false);
        public static bool DevVerboseLog => GetBool("rev_group_dev", "rev_dev_verbose_log", false);
#endif

        static bool GetBool(string pGroup, string pId, bool pDefault)
        {
            try { return Config != null ? Config[pGroup][pId].BoolVal : pDefault; }
            catch (System.Exception e) { RevSafety.WarnOnce("cfg_" + pId, $"读取配置项 {pId} 失败，已回退默认值：{e.Message}"); return pDefault; }
        }

        static int GetInt(string pGroup, string pId, int pDefault)
        {
            try { return Config != null ? Config[pGroup][pId].IntVal : pDefault; }
            catch (System.Exception e) { RevSafety.WarnOnce("cfg_" + pId, $"读取配置项 {pId} 失败，已回退默认值：{e.Message}"); return pDefault; }
        }
    }
}
