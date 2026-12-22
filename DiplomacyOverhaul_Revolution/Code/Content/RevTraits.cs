using System.Collections.Generic;

namespace DiplomacyOverhaul.Revolution
{
    public static class RevTraits
    {
        // 政体栏目直接并入《外交大修》原生政体组 "vd_government"：
        // 取消「联盟体制」与「联邦制度」独立栏，将 5 个专属政体特质直接并入政体栏并做严格互斥与隔离
        public const string GroupGovernment = DiplomacyOverhaul.Government.GroupId;
        // 革命周期单独成栏（四阶段内部互斥，与政体及军事特质完全共存）
        public const string GroupCycle = "rev_cycle";
        // 革命动员特质单独成栏（非互斥，两项军事特质可同时共存）
        public const string GroupSpirit = "rev_spirit";
        public const string GroupActor = "rev_actor";

        public const string Ideal = "rev_ideal";

        // 5 大互斥专属政体特质（全部位于 vd_government 内，严禁非联盟/非联邦国家持有）
        public const string GovRepublic = "rev_gov_republic";
        public const string GovLeagueCentral = "rev_gov_league_central";
        public const string GovLeagueSister = "rev_gov_league_sister";
        public const string GovFedCentral = "rev_gov_fed_central";
        public const string GovFedMember = "rev_gov_fed_member";

        // 旧版存档遗留特质 ID（仅用于迁移清理，不再注册展示）
        static readonly string[] LegacyTraitIds = { "rev_gov_league", "rev_gov_federation", "rev_trait_fed_central" };

        public const string HomelandInDanger = "rev_homeland_in_danger";
        public const string TrembleTyrants = "rev_tremble_tyrants";

        public const string StageStart = "rev_stage_start";
        public const string StageClimax = "rev_stage_climax";
        public const string StageEbb = "rev_stage_ebb";
        public const string StageFail = "rev_stage_fail";

        public const string OpinionPariah = "opinion_rev_pariah";
        public const string OpinionComrades = "opinion_rev_comrades";
        public const string OpinionFedMembers = "opinion_rev_fed_members";
        public const string OpinionFedExpansion = "opinion_rev_fed_expansion";
        public const string OpinionLiberationGrace = "opinion_rev_liberation_grace";

        static readonly string[] GovTraits =
        {
            GovRepublic,
            GovLeagueCentral,
            GovLeagueSister,
            GovFedCentral,
            GovFedMember
        };

        static readonly string[] GovIcons =
        {
            "ui/Icons/rev_gov_republic",
            "ui/Icons/rev_gov_league",
            "ui/Icons/rev_committee",
            "ui/Icons/rev_trait_fed_central",
            "ui/Icons/rev_gov_federation"
        };

        static readonly string[] StageIds = { StageStart, StageClimax, StageEbb, StageFail };
        static readonly string[] StageIcons = { "ui/Icons/rev_stage_start", "ui/Icons/rev_stage_climax", "ui/Icons/rev_stage_ebb", "ui/Icons/rev_stage_fail" };
        static readonly string[] StageByEnum = { "", StageStart, StageClimax, StageEbb, StageFail };

        public static void Init()
        {
            // 1. 个人特质 [理想]：赋予革命领袖极高全属性加成
            DiplomacyOverhaul.Core.Upsert(AssetManager.trait_groups, new ActorTraitGroupAsset
            {
                id = GroupActor,
                name = "trait_group_" + GroupActor,
                color = "#E53935"
            });

            var ideal = new ActorTrait
            {
                id = Ideal,
                group_id = GroupActor,
                path_icon = "ui/Icons/rev_trait_ideal",
                rarity = Rarity.R3_Legendary,
                needs_to_be_explored = false
            };
            ideal.base_stats = new BaseStats();
            ideal.base_stats["diplomacy"] = 20f;
            ideal.base_stats["stewardship"] = 20f;
            ideal.base_stats["warfare"] = 20f;
            ideal.base_stats["intelligence"] = 15f;
            ideal.base_stats["health"] = 150f;
            ideal.base_stats["damage"] = 12f;
            ideal.base_stats["armor"] = 8f;
            ideal.base_stats["speed"] = 8f;
            ideal.base_stats["critical_chance"] = 0.10f;
            ideal.base_stats["lifespan"] = 15f;
            ActorTrait savedIdeal = DiplomacyOverhaul.Core.Upsert(AssetManager.traits, ideal);
            savedIdeal.base_stats = ideal.base_stats;
            savedIdeal.cached_sprite = null;

            // 2. 将 5 大互斥专属政体特质直接并入《外交大修》原生“政体”栏（vd_government）
            RegisterRegimeTraitsIntoGovernmentGroup();

            // 3. 革命周期特质（革命推进 / 狂热动员 / 革命疲态 / 热情熄灭）：另立“革命周期”栏目，仅四阶段内部互斥
            DiplomacyOverhaul.Government.AddTraitGroup(GroupCycle, "#E64A19", StageIds, StageIcons);

            // 4. 革命动员特质（祖国处于危难中 / 让暴君们发抖吧！）：另立“革命动员”栏目，互不排斥
            RegisterNonExclusiveSpiritTraits();

            // 5. 外交好感项
            DiplomacyOverhaul.Core.Upsert(AssetManager.opinion_library, new OpinionAsset
            {
                id = OpinionPariah,
                translation_key = OpinionPariah,
                translation_key_negative = OpinionPariah,
                calc = (pMain, pTarget) =>
                {
                    if (!RevSafety.Active || pMain == null || pTarget == null) return 0;
                    bool mainRev = RevState.IsRevolutionary(pMain);
                    bool targetRev = RevState.IsRevolutionary(pTarget);
                    if (mainRev == targetRev) return 0;
                    Kingdom nonRev = mainRev ? pTarget : pMain;
                    if (RevState.IsFederation(nonRev) || DiplomacyOverhaul.Government.IsRepublic(nonRev))
                        return -50;
                    return -180;
                }
            });

            DiplomacyOverhaul.Core.Upsert(AssetManager.opinion_library, new OpinionAsset
            {
                id = OpinionComrades,
                translation_key = OpinionComrades,
                calc = (pMain, pTarget) =>
                {
                    if (!RevSafety.Active || pMain == null || pTarget == null) return 0;
                    return RevState.IsRevolutionary(pMain) && RevState.IsRevolutionary(pTarget) ? 120 : 0;
                }
            });

            DiplomacyOverhaul.Core.Upsert(AssetManager.opinion_library, new OpinionAsset
            {
                id = OpinionFedMembers,
                translation_key = OpinionFedMembers,
                calc = (pMain, pTarget) =>
                {
                    if (!RevSafety.Active || pMain == null || pTarget == null || pMain == pTarget) return 0;
                    if (!RevState.IsFederation(pMain) || !RevState.IsFederation(pTarget)) return 0;
                    return RepublicanFederation.InSameFederation(pMain, pTarget) ? FederalDiet.GetMemberOpinionBonus(RevState.GetFedStructure(pMain)) : 0;
                }
            });

            DiplomacyOverhaul.Core.Upsert(AssetManager.opinion_library, new OpinionAsset
            {
                id = OpinionFedExpansion,
                translation_key = OpinionFedExpansion,
                translation_key_negative = OpinionFedExpansion,
                calc = (pMain, pTarget) =>
                {
                    if (!RevSafety.Active || pMain == null || pTarget == null || pMain == pTarget) return 0;
                    if (!RevState.IsFederation(pTarget)) return 0;
                    if (RevState.GetFedDefense(pTarget) != (int)FedDefensePolicy.Expansionist) return 0;
                    if (RevState.IsFederation(pMain) || DiplomacyOverhaul.Government.IsRepublic(pMain)) return 0;
                    return -35;
                }
            });

            // 主动解放战争改制后的“解放之恩”建交红利（+60 逐年衰减，持续 10 年）
            DiplomacyOverhaul.Core.Upsert(AssetManager.opinion_library, new OpinionAsset
            {
                id = OpinionLiberationGrace,
                translation_key = OpinionLiberationGrace,
                calc = (pMain, pTarget) =>
                {
                    if (!RevSafety.Active || pMain == null || pTarget == null || pMain == pTarget) return 0;
                    return RevState.GetLiberationGraceBonus(pMain, pTarget);
                }
            });
        }

        static void RegisterRegimeTraitsIntoGovernmentGroup()
        {
            if (!AssetManager.kingdoms_traits_groups.dict.ContainsKey(GroupGovernment))
            {
                DiplomacyOverhaul.Core.Upsert(AssetManager.kingdoms_traits_groups, new KingdomTraitGroupAsset
                {
                    id = GroupGovernment,
                    name = "trait_group_" + GroupGovernment,
                    color = "#FFD27F"
                });
            }

            for (int i = 0; i < GovTraits.Length; i++)
            {
                KingdomTrait trait = DiplomacyOverhaul.Core.Upsert(AssetManager.kingdoms_traits, new KingdomTrait
                {
                    id = GovTraits[i],
                    group_id = GroupGovernment,
                    path_icon = GovIcons[i],
                    spawn_random_trait_allowed = false,
                    needs_to_be_explored = false,
                    has_description_2 = false,
                    rarity = (GovTraits[i] == GovFedCentral || GovTraits[i] == GovLeagueCentral) ? Rarity.R1_Rare : Rarity.R0_Normal
                });
                trait.cached_sprite = null;
            }

            var allGovTraits = new List<KingdomTrait>();
            foreach (KingdomTrait t in AssetManager.kingdoms_traits.list)
            {
                if (t != null && t.group_id == GroupGovernment) allGovTraits.Add(t);
            }

            for (int i = 0; i < allGovTraits.Count; i++)
            {
                KingdomTrait a = allGovTraits[i];
                if (a.opposite_list == null) a.opposite_list = new List<string>();
                if (a.opposite_traits == null) a.opposite_traits = new HashSet<KingdomTrait>();

                for (int j = 0; j < allGovTraits.Count; j++)
                {
                    if (i == j) continue;
                    KingdomTrait b = allGovTraits[j];
                    if (!a.opposite_list.Contains(b.id)) a.addOpposite(b.id);
                    a.opposite_traits.Add(b);
                }
            }
        }

        static void RegisterNonExclusiveSpiritTraits()
        {
            DiplomacyOverhaul.Core.Upsert(AssetManager.kingdoms_traits_groups, new KingdomTraitGroupAsset
            {
                id = GroupSpirit,
                name = "trait_group_" + GroupSpirit,
                color = "#C62828"
            });

            string[] ids = { HomelandInDanger, TrembleTyrants };
            string[] icons = { "ui/Icons/rev_trait_homeland_in_danger", "ui/Icons/rev_trait_tremble_tyrants" };

            for (int i = 0; i < ids.Length; i++)
            {
                KingdomTrait trait = DiplomacyOverhaul.Core.Upsert(AssetManager.kingdoms_traits, new KingdomTrait
                {
                    id = ids[i],
                    group_id = GroupSpirit,
                    path_icon = icons[i],
                    spawn_random_trait_allowed = false,
                    needs_to_be_explored = false,
                    has_description_2 = false,
                    rarity = Rarity.R0_Normal
                });
                trait.opposite_list = new List<string>();
                trait.opposite_traits = new HashSet<KingdomTrait>();
                trait.cached_sprite = null;
            }
        }

        /// <summary>
        /// 计算王国当前唯一合法的扩展政体特质 ID（若非革命/非联邦国家则返回 null）。
        /// </summary>
        public static string GetExpectedGovTraitId(Kingdom pKingdom)
        {
            if (pKingdom == null || !pKingdom.isAlive()) return null;
            switch (RevState.GetKind(pKingdom))
            {
                case RevRegimeKind.RevolutionaryRepublic:
                    return GovRepublic;
                case RevRegimeKind.RevolutionaryLeagueCentral:
                    return GovLeagueCentral;
                case RevRegimeKind.RevolutionaryLeagueMember:
                    return GovLeagueSister;
                case RevRegimeKind.RepublicanFederation:
                    return RevState.IsFedCentral(pKingdom) ? GovFedCentral : GovFedMember;
                default:
                    return null;
            }
        }

        public static void SyncKingdomTraits(Kingdom pKingdom)
        {
            if (pKingdom == null || !pKingdom.isAlive()) return;
            RevRegimeKind kind = RevState.GetKind(pKingdom);
            RevStage stage = RevState.GetStage(pKingdom);
            bool activeRev = RevState.IsRevolutionaryKind(kind);

            // 清理旧版遗留的独立栏特质 ID（兼容旧存档）
            for (int i = 0; i < LegacyTraitIds.Length; i++)
                SetTrait(pKingdom, LegacyTraitIds[i], false);

            // 1. 政体栏（vd_government）：严格唯一且互斥，非联盟/非联邦国家绝不持有对应特质
            string expectedGov = GetExpectedGovTraitId(pKingdom);
            for (int i = 0; i < GovTraits.Length; i++)
                SetTrait(pKingdom, GovTraits[i], GovTraits[i] == expectedGov);

            // 2. 革命动员栏目（非互斥，两项同时生效）
            SetTrait(pKingdom, HomelandInDanger, activeRev);
            SetTrait(pKingdom, TrembleTyrants, activeRev);

            // 3. 革命周期栏目（仅四阶段内部互斥）
            for (int i = 1; i < StageByEnum.Length; i++)
                SetTrait(pKingdom, StageByEnum[i], activeRev && (int)stage == i);
        }

        /// <summary>
        /// 严格隔离：清理任何误挂在非革命/非联邦国家身上的专属政体特质或旧版遗留特质。
        /// </summary>
        public static void StripLeakedTraits(Kingdom pKingdom)
        {
            if (pKingdom == null) return;
            RevRegimeKind kind = RevState.GetKind(pKingdom);
            if (kind != RevRegimeKind.None) return;

            for (int i = 0; i < LegacyTraitIds.Length; i++)
                SetTrait(pKingdom, LegacyTraitIds[i], false);
            for (int i = 0; i < GovTraits.Length; i++)
                SetTrait(pKingdom, GovTraits[i], false);
            SetTrait(pKingdom, HomelandInDanger, false);
            SetTrait(pKingdom, TrembleTyrants, false);
            for (int i = 1; i < StageByEnum.Length; i++)
                SetTrait(pKingdom, StageByEnum[i], false);
        }

        public static void StripRevolutionTraits(Kingdom pKingdom)
        {
            if (pKingdom == null) return;
            SetTrait(pKingdom, GovRepublic, false);
            SetTrait(pKingdom, GovLeagueCentral, false);
            SetTrait(pKingdom, GovLeagueSister, false);
            for (int i = 0; i < LegacyTraitIds.Length; i++) SetTrait(pKingdom, LegacyTraitIds[i], false);
            SetTrait(pKingdom, HomelandInDanger, false);
            SetTrait(pKingdom, TrembleTyrants, false);
            for (int i = 1; i < StageByEnum.Length; i++) SetTrait(pKingdom, StageByEnum[i], false);
        }

        public static void StripFederationTraits(Kingdom pKingdom)
        {
            if (pKingdom == null) return;
            SetTrait(pKingdom, GovFedCentral, false);
            SetTrait(pKingdom, GovFedMember, false);
            for (int i = 0; i < LegacyTraitIds.Length; i++) SetTrait(pKingdom, LegacyTraitIds[i], false);
        }

        static void SetTrait(Kingdom pKingdom, string pId, bool pWant)
        {
            if (string.IsNullOrEmpty(pId)) return;
            bool has = pKingdom.hasTrait(pId);
            if (pWant && !has) pKingdom.addTrait(pId, true);
            else if (!pWant && has) pKingdom.removeTrait(pId);
        }
    }
}
