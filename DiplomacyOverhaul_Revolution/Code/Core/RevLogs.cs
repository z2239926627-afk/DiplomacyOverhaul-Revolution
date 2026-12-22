using UnityEngine;

namespace DiplomacyOverhaul.Revolution
{
    /// <summary>
    /// 历史世界日志（全部通过 DiplomacyOverhaul.Core.Upsert 幂等注册，显式配置 locale_id 与染色占位符）。
    /// </summary>
    public static class RevLogs
    {
        public const string Outbreak = "rev_log_outbreak";
        public const string CounterWar = "rev_log_counter_war";
        public const string Truce = "rev_log_truce";
        public const string Restoration = "rev_log_restoration";
        public const string Assassinated = "rev_log_assassinated";
        public const string Failed = "rev_log_failed";
        public const string LeaderReplaced = "rev_log_leader_replaced";
        public const string Split = "rev_log_split";
        public const string LeagueFormed = "rev_log_league_formed";
        public const string LeagueJoined = "rev_log_league_joined";
        public const string LeagueCollapse = "rev_log_league_collapse";
        public const string LeagueCivilWar = "rev_log_league_civil_war";
        public const string MemberMilitary = "rev_log_member_military";

        // 共和联邦专属世界日志
        public const string FedFormed = "rev_log_fed_formed";
        public const string FedJoined = "rev_log_fed_joined";
        public const string FedElected = "rev_log_fed_elected";
        public const string FedSeceded = "rev_log_fed_seceded";
        public const string FedDissolved = "rev_log_fed_dissolved";
        public const string FedProtectorateReformed = "rev_log_fed_prot_reformed";
        public const string FedProtectorateElevated = "rev_log_fed_prot_elevated";
        public const string FedBillPassed = "rev_log_fed_bill_passed";
        public const string FedLiberationWar = "rev_log_fed_liberation";
        public const string FedLiberated = "rev_log_fed_liberated";

        public static void Init()
        {
            Register(Outbreak, "ui/Icons/rev_gov_republic", new Color(0.95f, 0.25f, 0.25f), "$reason$", "$leader$", "$kingdom$");
            Register(CounterWar, "ui/Icons/rev_war_counter", new Color(0.95f, 0.45f, 0.20f), "$coalition$", "$target$");
            Register(Truce, "ui/Icons/rev_stage_start", new Color(0.85f, 0.75f, 0.30f), "$kingdom$");
            Register(Restoration, "ui/Icons/rev_stage_fail", new Color(0.85f, 0.65f, 0.25f), "$kingdom$");
            Register(Assassinated, "ui/Icons/rev_stage_ebb", new Color(0.85f, 0.20f, 0.25f), "$kingdom$", "$leader$");
            Register(Failed, "ui/Icons/rev_stage_fail", new Color(0.60f, 0.60f, 0.70f), "$kingdom$");
            Register(LeaderReplaced, "ui/Icons/rev_stage_start", new Color(0.95f, 0.65f, 0.25f), "$kingdom$", "$leader$");
            Register(Split, "ui/Icons/rev_gov_republic", new Color(0.95f, 0.30f, 0.30f), "$origin$", "$child$");
            Register(LeagueFormed, "ui/Icons/rev_gov_league", new Color(0.95f, 0.20f, 0.20f), "$central$");
            Register(LeagueJoined, "ui/Icons/rev_gov_league", new Color(0.95f, 0.35f, 0.30f), "$member$", "$central$");
            Register(LeagueCollapse, "ui/Icons/rev_gov_federation", new Color(0.35f, 0.60f, 0.95f), "$central$");
            Register(LeagueCivilWar, "ui/Icons/rev_war_counter", new Color(0.95f, 0.25f, 0.25f), "$new_central$", "$federation$");
            Register(MemberMilitary, "ui/Icons/rev_stage_fail", new Color(0.75f, 0.55f, 0.35f), "$member$");

            Register(FedFormed, "ui/Icons/rev_plot_fed_union", new Color(0.30f, 0.65f, 0.95f), "$central$", "$partner$");
            Register(FedJoined, "ui/Icons/rev_gov_federation", new Color(0.35f, 0.70f, 0.95f), "$member$", "$central$");
            Register(FedElected, "ui/Icons/rev_plot_fed_diet", new Color(0.40f, 0.75f, 0.98f), "$new_central$", "$old_central$");
            Register(FedSeceded, "ui/Icons/rev_plot_fed_secede", new Color(0.85f, 0.55f, 0.30f), "$member$");
            Register(FedDissolved, "ui/Icons/rev_stage_fail", new Color(0.55f, 0.65f, 0.80f), "$central$");
            Register(FedProtectorateReformed, "ui/Icons/rev_gov_federation", new Color(0.35f, 0.78f, 0.75f), "$protectorate$", "$central$");
            Register(FedProtectorateElevated, "ui/Icons/rev_trait_fed_central", new Color(0.35f, 0.80f, 0.65f), "$protectorate$", "$central$");
            Register(FedBillPassed, "ui/Icons/rev_plot_fed_diet", new Color(0.35f, 0.80f, 0.95f), "$central$", "$policy$", "$tally$");
            Register(FedLiberationWar, "ui/Icons/rev_war_counter", new Color(0.35f, 0.72f, 0.98f), "$central$", "$target$");
            Register(FedLiberated, "ui/Icons/rev_gov_federation", new Color(0.35f, 0.85f, 0.70f), "$target$", "$central$");
        }

        static void Register(string pId, string pIcon, Color pColor, params string[] pTokens)
        {
            DiplomacyOverhaul.Core.Upsert(AssetManager.world_log_library, new WorldLogAsset
            {
                id = pId,
                locale_id = pId,
                group = "kingdoms",
                path_icon = pIcon,
                color = pColor,
                text_replacer = (WorldLogMessage pMessage, ref string pText) =>
                {
                    for (int i = 0; i < pTokens.Length; i++)
                    {
                        string val = pMessage.getSpecial(i + 1);
                        if (!string.IsNullOrEmpty(val))
                            pText = pText.Replace(pTokens[i], val);
                    }
                }
            });
        }

        public static void Emit(string pId, Vector2 pPos, Actor pUnit, Kingdom pColorKingdom, string pS1, string pS2 = null, string pS3 = null)
        {
            try
            {
                RevDebugLogger.Info($"[EVENT] y={Date.getCurrentYear()} id={pId} k={pColorKingdom?.name ?? "-"} s1={pS1 ?? ""} s2={pS2 ?? ""} s3={pS3 ?? ""}");
                WorldLogAsset asset = AssetManager.world_log_library.get(pId);
                if (asset == null) return;
                var msg = new WorldLogMessage(asset, pS1, pS2, pS3)
                {
                    kingdom = pColorKingdom,
                    location = pPos,
                    unit = pUnit
                };
                ColorAsset ca = pColorKingdom?.getColor();
                if (ca != null)
                {
                    Color c = ca.getColorText();
                    msg.color_special1 = c;
                    msg.color_special2 = c;
                    msg.color_special3 = c;
                }
                msg.add();
            }
            catch (System.Exception e) { RevSafety.WarnOnce("log_" + pId, $"写入世界日志 {pId} 失败：{e.Message}"); }
        }
    }
}
