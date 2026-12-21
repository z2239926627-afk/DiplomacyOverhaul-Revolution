using UnityEngine;

namespace DiplomacyOverhaul.Revolution
{
    public static class RevLogs
    {
        public const string Outbreak = "rev_log_outbreak";
        public const string Failed = "rev_log_failed";
        public const string CounterWar = "rev_log_counter_war";
        public const string Restoration = "rev_log_restoration";
        public const string Truce = "rev_log_truce";
        public const string Assassinated = "rev_log_assassinated";
        public const string LeaderReplaced = "rev_log_leader_replaced";
        public const string Split = "rev_log_split";
        public const string LeagueFormed = "rev_log_league_formed";
        public const string LeagueJoined = "rev_log_league_joined";
        public const string LeagueCollapse = "rev_log_league_collapse";
        public const string LeagueCivilWar = "rev_log_league_civil_war";
        public const string MemberMilitary = "rev_log_member_military";

        // 共和联邦日志
        public const string FedFormed = "rev_log_fed_formed";
        public const string FedJoined = "rev_log_fed_joined";
        public const string FedElected = "rev_log_fed_elected";
        public const string FedProtectorateReformed = "rev_log_fed_prot_reformed";
        public const string FedProtectorateElevated = "rev_log_fed_prot_elevated";
        public const string FedSeceded = "rev_log_fed_seceded";
        public const string FedDissolved = "rev_log_fed_dissolved";
        public const string FedBillPassed = "rev_log_fed_bill_passed";
        public const string FedLiberationWar = "rev_log_fed_liberation";
        public const string FedLiberated = "rev_log_fed_liberated";

        public static void Init()
        {
            Register(Outbreak, "ui/Icons/rev_sit_revolution", Toolbox.color_log_warning, "$reason$", "$leader$", "$kingdom$");
            Register(Failed, "ui/Icons/rev_stage_fail", Toolbox.color_log_neutral, "$kingdom$");
            Register(CounterWar, "ui/Icons/rev_war_counter", Toolbox.color_log_warning, "$coalition$", "$target$");
            Register(Restoration, "ui/Icons/iconKings", Toolbox.color_log_warning, "$kingdom$");
            Register(Truce, "ui/Icons/rev_trait_tremble_tyrants", Toolbox.color_log_neutral, "$kingdom$");
            Register(Assassinated, "ui/Icons/rev_stage_ebb", Toolbox.color_log_warning, "$kingdom$", "$leader$");
            Register(LeaderReplaced, "ui/Icons/rev_committee", Toolbox.color_log_neutral, "$kingdom$", "$leader$");
            Register(Split, "ui/Icons/rev_gov_republic", Toolbox.color_log_neutral, "$origin$", "$child$");
            Register(LeagueFormed, "ui/Icons/rev_gov_league", Toolbox.color_log_warning, "$central$");
            Register(LeagueJoined, "ui/Icons/rev_gov_league", Toolbox.color_log_neutral, "$member$", "$central$");
            Register(LeagueCollapse, "ui/Icons/rev_gov_federation", Toolbox.color_log_warning, "$central$");
            Register(LeagueCivilWar, "ui/Icons/rev_war_counter", Toolbox.color_log_warning, "$new_central$", "$federation$");
            Register(MemberMilitary, "ui/Icons/vd_gov_military_republic", Toolbox.color_log_warning, "$member$");

            Register(FedFormed, "ui/Icons/rev_plot_fed_union", Toolbox.color_log_good, "$central$", "$partner$");
            Register(FedJoined, "ui/Icons/rev_plot_fed_union", Toolbox.color_log_neutral, "$member$", "$central$");
            Register(FedElected, "ui/Icons/rev_trait_fed_central", Toolbox.color_log_good, "$new_central$", "$old_central$");
            Register(FedProtectorateReformed, "ui/Icons/rev_gov_federation", Toolbox.color_log_neutral, "$protectorate$", "$central$");
            Register(FedProtectorateElevated, "ui/Icons/rev_plot_fed_diet", Toolbox.color_log_good, "$protectorate$", "$central$");
            Register(FedSeceded, "ui/Icons/rev_plot_fed_secede", Toolbox.color_log_warning, "$member$");
            Register(FedDissolved, "ui/Icons/rev_plot_fed_secede", Toolbox.color_log_neutral, "$central$");
            Register(FedBillPassed, "ui/Icons/rev_plot_fed_diet", Toolbox.color_log_good, "$central$", "$policy$", "$tally$");
            Register(FedLiberationWar, "ui/Icons/rev_war_counter", Toolbox.color_log_warning, "$central$", "$target$");
            Register(FedLiberated, "ui/Icons/rev_gov_federation", Toolbox.color_log_good, "$target$", "$central$");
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
