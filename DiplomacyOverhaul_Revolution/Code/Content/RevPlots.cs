using System;
using NeoModLoader.General;

namespace DiplomacyOverhaul.Revolution
{
    /// <summary>
    /// 共和联邦专属密谋（基于 WorldBox 原生 PlotsLibrary，共 5 项，复用 3 张 28×28 密谋图）：
    /// 1) 缔结共和联邦（两友好共和国主动建邦，图标 rev_plot_fed_union）；
    /// 2) 立宪建邦（纯共和普通联盟满 10 年原地升格为共和联邦，图标复用 rev_plot_fed_union）；
    /// 3) 加入共和联邦（外部友好共和国申请成为平等加盟邦，图标复用 rev_plot_fed_union）；
    /// 4) 召开联邦议会（平等加盟邦推动改选中央邦与保护领升格，图标 rev_plot_fed_diet）；
    /// 5) 退出共和联邦（低好感或衰落期加盟邦发起邦联离心，图标 rev_plot_fed_secede）。
    /// </summary>
    public static class RevPlots
    {
        public static PlotAsset PlotFormFederation;
        public static PlotAsset PlotElevateAllianceToFed;
        public static PlotAsset PlotJoinFederation;
        public static PlotAsset PlotFedDiet;
        public static PlotAsset PlotFedSecede;

        public static void Init()
        {
            PlotFormFederation = RegisterPlot(
                id: "rev_plot_form_federation",
                icon: "ui/Icons/rev_plot_fed_union",
                canStart: a =>
                {
                    if (!ValidKing(a)) return false;
                    return RepublicanFederation.FindFormPartner(a.kingdom) != null;
                },
                start: (a, asset, forced) =>
                {
                    Kingdom partner = RepublicanFederation.FindFormPartner(a.kingdom);
                    if (partner == null) return false;
                    Plot p = World.world.plots.newPlot(a, asset, forced);
                    p.target_kingdom = partner;
                    return true;
                },
                shouldContinue: a =>
                {
                    if (!ValidKing(a) || a.plot?.target_kingdom == null) return false;
                    Kingdom target = a.plot.target_kingdom;
                    return RepublicanFederation.IsEligibleOrdinaryRepublic(a.kingdom) &&
                           RepublicanFederation.IsEligibleOrdinaryRepublic(target) &&
                           !a.kingdom.isEnemy(target) &&
                           !RevState.IsAtWar(a.kingdom) &&
                           !RevState.IsAtWar(target);
                },
                execute: a =>
                {
                    if (!ValidKing(a) || a.plot?.target_kingdom == null) return false;
                    return RepublicanFederation.FormFromRepublics(a.kingdom, a.plot.target_kingdom);
                },
                descKey: "plot_rev_plot_form_federation_info"
            );

            // 普通纯共和联盟原地升格为共和联邦（打通无大革命世界线的联邦起源，避免原版结盟阻断建邦）
            PlotElevateAllianceToFed = RegisterPlot(
                id: "rev_plot_elevate_fed",
                icon: "ui/Icons/rev_plot_fed_union",
                canStart: a =>
                {
                    if (!ValidKing(a)) return false;
                    return RepublicanFederation.CanElevateOrdinaryAlliance(a.kingdom);
                },
                start: (a, asset, forced) =>
                {
                    if (!RepublicanFederation.CanElevateOrdinaryAlliance(a.kingdom)) return false;
                    Plot p = World.world.plots.newPlot(a, asset, forced);
                    p.target_kingdom = a.kingdom;
                    return true;
                },
                shouldContinue: a => ValidKing(a) && RepublicanFederation.CanElevateOrdinaryAlliance(a.kingdom),
                execute: a => ValidKing(a) && RepublicanFederation.ElevateOrdinaryAllianceToFederation(a.kingdom),
                descKey: "plot_rev_plot_elevate_fed_info"
            );

            PlotJoinFederation = RegisterPlot(
                id: "rev_plot_join_federation",
                icon: "ui/Icons/rev_plot_fed_union",
                canStart: a =>
                {
                    if (!ValidKing(a)) return false;
                    return RepublicanFederation.FindJoinTargetCentral(a.kingdom) != null;
                },
                start: (a, asset, forced) =>
                {
                    Kingdom central = RepublicanFederation.FindJoinTargetCentral(a.kingdom);
                    if (central == null) return false;
                    Plot p = World.world.plots.newPlot(a, asset, forced);
                    p.target_kingdom = central;
                    return true;
                },
                shouldContinue: a =>
                {
                    if (!ValidKing(a) || a.plot?.target_kingdom == null) return false;
                    Kingdom central = a.plot.target_kingdom;
                    if (!RepublicanFederation.IsEligibleOrdinaryRepublic(a.kingdom) ||
                        RevState.IsAtWar(a.kingdom) ||
                        !central.isAlive() || !RevState.IsFederation(central) ||
                        RepublicanFederation.IsFederationAtWar(central) ||
                        a.kingdom.isEnemy(central)) return false;
                    var fedMembers = RepublicanFederation.GetFormalMembers(central);
                    for (int i = 0; i < fedMembers.Count; i++)
                    {
                        if (fedMembers[i] != null && fedMembers[i].isAlive() && a.kingdom.isEnemy(fedMembers[i]))
                            return false;
                    }
                    return true;
                },
                execute: a =>
                {
                    if (!ValidKing(a) || a.plot?.target_kingdom == null) return false;
                    if (RevState.IsAtWar(a.kingdom)) return false;
                    Kingdom central = RepublicanFederation.FindCentralFor(a.plot.target_kingdom);
                    return central != null && !RepublicanFederation.IsFederationAtWar(central) &&
                           RepublicanFederation.JoinAsMember(central, a.kingdom, true);
                },
                descKey: "plot_rev_plot_join_federation_info"
            );

            PlotFedDiet = RegisterPlot(
                id: "rev_plot_fed_diet",
                icon: "ui/Icons/rev_plot_fed_diet",
                canStart: a =>
                {
                    if (!ValidKing(a) || !RevState.IsFederation(a.kingdom)) return false;
                    if (RevState.IsFedCentral(a.kingdom) || RevState.IsAtWar(a.kingdom)) return false;
                    Kingdom central = RepublicanFederation.FindCentralFor(a.kingdom);
                    if (central == null || central == a.kingdom || RepublicanFederation.IsFederationAtWar(central)) return false;
                    int elapsed = Date.getCurrentYear() - RevState.GetFedLastDiet(central);
                    if (elapsed < 8) return false;
                    int myPow = DiplomacyOverhaul.Vassals.Power(a.kingdom);
                    int cPow = DiplomacyOverhaul.Vassals.Power(central);
                    return myPow >= cPow * 0.85f || DiplomacyOverhaul.Cycle.Get(central) == CyclePhase.Decline;
                },
                start: (a, asset, forced) =>
                {
                    Kingdom central = RepublicanFederation.FindCentralFor(a.kingdom);
                    if (central == null) return false;
                    Plot p = World.world.plots.newPlot(a, asset, forced);
                    p.target_kingdom = central;
                    return true;
                },
                shouldContinue: a => ValidKing(a) && RevState.IsFederation(a.kingdom) && !RevState.IsFedCentral(a.kingdom) &&
                                     !RevState.IsAtWar(a.kingdom) && !RepublicanFederation.IsFederationAtWar(a.kingdom),
                execute: a => ValidKing(a) && !RevState.IsAtWar(a.kingdom) && !RepublicanFederation.IsFederationAtWar(a.kingdom) &&
                              RepublicanFederation.RunFederalDiet(a.kingdom, true),
                descKey: "plot_rev_plot_fed_diet_info"
            );

            PlotFedSecede = RegisterPlot(
                id: "rev_plot_fed_secede",
                icon: "ui/Icons/rev_plot_fed_secede",
                canStart: a =>
                {
                    if (!ValidKing(a) || !RevState.IsFederation(a.kingdom)) return false;
                    if (RevState.IsFedCentral(a.kingdom) || RevState.IsAtWar(a.kingdom)) return false;
                    Kingdom central = RepublicanFederation.FindCentralFor(a.kingdom);
                    if (central == null || central == a.kingdom || RepublicanFederation.IsFederationAtWar(central)) return false;
                    int op = RepublicanFederation.GetOpinion(a.kingdom, central);
                    int threshold = FederalDiet.GetSecedeThreshold(RevState.GetFedStructure(central));
                    return op <= threshold;
                },
                start: (a, asset, forced) =>
                {
                    Kingdom central = RepublicanFederation.FindCentralFor(a.kingdom);
                    if (central == null) return false;
                    Plot p = World.world.plots.newPlot(a, asset, forced);
                    p.target_kingdom = central;
                    return true;
                },
                shouldContinue: a =>
                {
                    if (!ValidKing(a) || !RevState.IsFederation(a.kingdom) || RevState.IsFedCentral(a.kingdom)) return false;
                    if (RevState.IsAtWar(a.kingdom)) return false;
                    Kingdom central = RepublicanFederation.FindCentralFor(a.kingdom);
                    return central != null && !RepublicanFederation.IsFederationAtWar(central) &&
                           RepublicanFederation.GetOpinion(a.kingdom, central) <= 0;
                },
                execute: a => ValidKing(a) && RepublicanFederation.SecedeMember(a.kingdom),
                descKey: "plot_rev_plot_fed_secede_info"
            );
        }

        static bool ValidKing(Actor pActor) =>
            RevSafety.Active && pActor != null && pActor.isAlive() && pActor.kingdom != null &&
            pActor.kingdom.isAlive() && pActor.isKing();

        static PlotAsset RegisterPlot(
            string id,
            string icon,
            Func<Actor, bool> canStart,
            Func<Actor, PlotAsset, bool, bool> start,
            Func<Actor, bool> shouldContinue,
            Func<Actor, bool> execute,
            string descKey)
        {
            PlotAsset asset = DiplomacyOverhaul.Core.Upsert(AssetManager.plots_library, new PlotAsset
            {
                id = id,
                is_basic_plot = true,
                path_icon = icon,
                group_id = "diplomacy",
                money_cost = 0,
                can_be_done_by_king = true,
                check_is_possible = Guarded(id + "_check", canStart),
                check_can_be_forced = Guarded(id + "_force", canStart),
                try_to_start_advanced = (a, pa, forced) =>
                {
                    if (!RevSafety.Active) return false;
                    try { return start(a, pa, forced); }
                    catch (Exception e) { RevSafety.Fail(id + "_start", e); return false; }
                },
                check_should_continue = Guarded(id + "_cont", shouldContinue),
                action = new PlotAction(Guarded(id + "_act", execute))
            });

            asset.get_formatted_description = pPlot =>
            {
                string tpl = LM.Get(descKey);
                if (string.IsNullOrEmpty(tpl)) return id;
                string initName = pPlot?.getAuthor()?.kingdom?.name ?? pPlot?.getAuthor()?.name ?? "";
                string tgtName = pPlot?.target_kingdom?.name ?? "";
                return tpl.Replace("$initiator$", initName).Replace("$target$", tgtName);
            };

            if (!AssetManager.plots_library.basic_plots.Contains(asset))
                AssetManager.plots_library.basic_plots.Add(asset);

            return asset;
        }

        static PlotCheckerDelegate Guarded(string pWhere, Func<Actor, bool> pFn) => a =>
        {
            if (!RevSafety.Active) return false;
            try { return pFn(a); }
            catch (Exception e) { RevSafety.Fail(pWhere, e); return false; }
        };
    }
}
