using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NeoModLoader.General;

namespace DiplomacyOverhaul.Revolution
{
    /// <summary>
    /// 全部采用非侵入式 Harmony 补丁，零改动《外交大修》源码文件。
    /// - 全部跨模组非公开/字符串方法均通过 Prepare()+TargetMethod() 反射绑定，缺失时触发 RevSafety.DisableCore 熔断；
    /// - 所有补丁主体均具备异常隔离保护，运行期异常归口 RevSafety.Fail / WarnOnce；
    /// - 表现层反射（BorderMap / AllianceWindow）失败仅 WarnOnce 安全跳过；
    /// - 补挂 SaveManager.loadData 读档缓存重建与 KingdomManager.removeObject 灭国前保护领移交拦截。
    /// </summary>

    static class RevHookHelpers
    {
        public static void RebuildCachesAndRefreshWarriors()
        {
            RevolutionManager.ResetSession();
            RevState.RebuildCache();
            if (World.world?.kingdoms == null) return;
            foreach (Kingdom k in World.world.kingdoms)
            {
                if (k == null || !k.isAlive()) continue;
                if (!RevState.IsRevolutionary(k) && !RevState.IsFederation(k)) continue;
                foreach (Actor u in k.units)
                {
                    if (u != null && u.isAlive() && u.isWarrior())
                        u.setStatsDirty();
                }
            }
        }
    }

    [HarmonyPatch(typeof(MapBox), nameof(MapBox.clearWorld))]
    static class Hook_RevClearWorld
    {
        static void Postfix()
        {
            try
            {
                RevState.ResetSession();
                RevolutionManager.ResetSession();
                RepublicanFederation.ResetSession();
                FederalDietTab.ResetSession();
                FederalDietWindow.ResetSession();
                RevSafety.Reset();
            }
            catch (Exception e) { RevSafety.Fail("清档重置", e); }
        }
    }

    // 生成世界完成：重建热路径缓存并标记相关战士重算属性
    [HarmonyPatch(typeof(MapBox), nameof(MapBox.finishMakingWorld))]
    static class Hook_RevFinishMakingWorld
    {
        static void Postfix()
        {
            if (!RevSafety.Active) return;
            RevSafety.Guard("世界就绪缓存重建", RevHookHelpers.RebuildCachesAndRefreshWarriors);
        }
    }

    // 读档完成统一入口：确保存档反序列化完毕后第 1 帧缓存即处于就绪态，消除读档首年 Buff 真空
    [HarmonyPatch(typeof(SaveManager), nameof(SaveManager.loadData))]
    static class Hook_RevSaveLoaded
    {
        static void Postfix()
        {
            if (!RevSafety.Active) return;
            RevSafety.Guard("读档缓存重建", RevHookHelpers.RebuildCachesAndRefreshWarriors);
        }
    }

    // 灭国前优先拦截（Priority.First）：在《外交大修》Vassals.OnKingdomRemoved 释放附庸之前，
    // 若即将销毁的国家是联邦中央邦，立即紧急补选新中央邦并无损移交全部自治保护领
    [HarmonyPatch(typeof(KingdomManager), nameof(KingdomManager.removeObject))]
    static class Hook_RevKingdomRemoved
    {
        [HarmonyPriority(Priority.First)]
        static void Prefix(Kingdom pKingdom)
        {
            if (!RevSafety.Active || pKingdom == null) return;
            RevSafety.Guard("灭国前联邦保护领移交与联盟同步", () =>
            {
                if (RevState.IsFederation(pKingdom))
                {
                    RepublicanFederation.RemoveMemberFromFederation(pKingdom, true);
                }
                else if (RevState.IsRevolutionary(pKingdom))
                {
                    RevState.ClearRevolution(pKingdom);
                    RevolutionaryLeague.SyncLeague();
                }
            });
        }
    }

    // 攻城监听：主动解放战争中目标旧政体被攻至仅剩首都 1 城时，在灭国前即时触发强制停战改制
    [HarmonyPatch(typeof(City), nameof(City.joinAnotherKingdom))]
    static class Hook_RevCityCaptured
    {
        static void Postfix(City __instance, bool pCaptured)
        {
            if (!pCaptured || !RevSafety.Active || World.world?.wars == null) return;
            RevSafety.Guard("解放战攻城改制检定", () =>
            {
                Kingdom conqueror = __instance?.kingdom;
                if (conqueror == null || !conqueror.isAlive() || !RevState.IsFederation(conqueror)) return;
                var libWars = new List<War>();
                foreach (War w in conqueror.getWars())
                {
                    if (w != null && w.isAlive() && !w.hasEnded() && RevWars.IsLiberationWar(w))
                        libWars.Add(w);
                }
                for (int i = 0; i < libWars.Count; i++)
                    CounterRevolution.TryForceLiberationVictory(libWars[i]);
            });
        }
    }

    // Critical 跨模组绑定：Clock.Yearly
    [HarmonyPatch]
    static class Hook_RevYearly
    {
        static bool Prepare()
        {
            if (TargetMethod() != null) return true;
            RevSafety.DisableCore("bind_clock_yearly", "未能绑定 DiplomacyOverhaul.Clock.Yearly");
            return false;
        }

        static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(DiplomacyOverhaul.Clock), "Yearly", Type.EmptyTypes);

        static void Postfix()
        {
            RevSafety.Guard("年度结算", RevolutionManager.YearlyAll);
        }
    }

    [HarmonyPatch(typeof(DiplomacyOverhaul.Government), nameof(DiplomacyOverhaul.Government.Current))]
    static class Hook_RevGovCurrent
    {
        static void Postfix(Kingdom pKingdom, ref KingdomTrait __result)
        {
            if (!RevSafety.Active || pKingdom == null) return;
            try
            {
                RevState.EnsureCache();
                string expected = RevTraits.GetExpectedGovTraitId(pKingdom);
                if (!string.IsNullOrEmpty(expected))
                {
                    __result = AssetManager.kingdoms_traits.get(expected) ?? __result;
                }
            }
            catch (Exception e) { RevSafety.Fail("政体特质解析", e); }
        }
    }

    [HarmonyPatch(typeof(DiplomacyOverhaul.RegimeNames), nameof(DiplomacyOverhaul.RegimeNames.Name))]
    static class Hook_RevRegimeName
    {
        static bool Prefix(Kingdom pKingdom, ref string __result)
        {
            if (!RevSafety.Active || pKingdom == null) return true;
            try
            {
                switch (RevState.GetKind(pKingdom))
                {
                    case RevRegimeKind.RevolutionaryRepublic:
                        __result = LM.Get("rev_regime_republic");
                        return false;
                    case RevRegimeKind.RevolutionaryLeagueCentral:
                        __result = LM.Get("rev_regime_league_central");
                        return false;
                    case RevRegimeKind.RevolutionaryLeagueMember:
                        __result = LM.Get("rev_regime_league_sister");
                        return false;
                    case RevRegimeKind.RepublicanFederation:
                        __result = LM.Get(RevState.IsFedCentral(pKingdom) ? "rev_regime_fed_central" : "rev_regime_fed_member");
                        return false;
                    default:
                        return true;
                }
            }
            catch (Exception e)
            {
                RevSafety.Fail("政体名称解析", e);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(DiplomacyOverhaul.Government), nameof(DiplomacyOverhaul.Government.RulerKey))]
    static class Hook_RevRulerKey
    {
        static bool Prefix(Kingdom pKingdom, ref string __result)
        {
            if (!RevSafety.Active || pKingdom == null) return true;
            try
            {
                if (!RevState.IsRevolutionary(pKingdom)) return true;
                __result = "rev_ruler_leader";
                return false;
            }
            catch (Exception e)
            {
                RevSafety.Fail("统治者头衔解析", e);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(DiplomacyOverhaul.Decline), nameof(DiplomacyOverhaul.Decline.Tally))]
    static class Hook_RevDeclineTally
    {
        static void Postfix(Kingdom pKingdom, SituationTally __result)
        {
            if (!RevSafety.Active || pKingdom == null || __result == null) return;
            try
            {
                if (RevConfig.OutbreakChance <= 0f) return;
                if (pKingdom.countCities() < RevolutionManager.MinOutbreakCities) return;
                if (DiplomacyOverhaul.Cycle.Get(pKingdom) != CyclePhase.Decline) return;
                if (RevState.IsRevolutionary(pKingdom)) return;

                bool isRep = RevState.IsFederation(pKingdom) || DiplomacyOverhaul.Government.IsRepublic(pKingdom);
                float pressure = isRep ? -0.2f : -0.5f;
                __result.pressures.Add((RevSituation.DeclineRiskRow, pressure));
                __result.total += pressure;
            }
            catch (Exception e) { RevSafety.Fail("衰落局势革命压力计算", e); }
        }
    }

    // Critical 跨模组绑定：Regime.TryElect
    [HarmonyPatch]
    static class Hook_RevBlockElection
    {
        static bool Prepare()
        {
            if (TargetMethod() != null) return true;
            RevSafety.DisableCore("bind_regime_tryelect", "未能绑定 DiplomacyOverhaul.Regime.TryElect");
            return false;
        }

        static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(DiplomacyOverhaul.Regime), "TryElect", new[] { typeof(Kingdom) });

        static bool Prefix(Kingdom pKingdom, ref bool __result)
        {
            if (!RevSafety.Active || pKingdom == null) return true;
            try
            {
                if (!RevState.IsRevolutionary(pKingdom)) return true;
                __result = false;
                return false;
            }
            catch (Exception e)
            {
                RevSafety.Fail("屏蔽常规选举", e);
                return true;
            }
        }
    }

    // Critical 跨模组绑定：Regime.TryMutiny
    [HarmonyPatch]
    static class Hook_RevBlockMutiny
    {
        static bool Prepare()
        {
            if (TargetMethod() != null) return true;
            RevSafety.DisableCore("bind_regime_trymutiny", "未能绑定 DiplomacyOverhaul.Regime.TryMutiny");
            return false;
        }

        static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(DiplomacyOverhaul.Regime), "TryMutiny", new[] { typeof(Kingdom) });

        static bool Prefix(Kingdom pKingdom, ref bool __result)
        {
            if (!RevSafety.Active || pKingdom == null) return true;
            try
            {
                if (!RevState.IsRevolutionary(pKingdom)) return true;
                __result = false;
                return false;
            }
            catch (Exception e)
            {
                RevSafety.Fail("屏蔽常规军变", e);
                return true;
            }
        }
    }

    // Critical 跨模组绑定：Regime.TryCrown
    [HarmonyPatch]
    static class Hook_RevBlockCrown
    {
        static bool Prepare()
        {
            if (TargetMethod() != null) return true;
            RevSafety.DisableCore("bind_regime_trycrown", "未能绑定 DiplomacyOverhaul.Regime.TryCrown");
            return false;
        }

        static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(DiplomacyOverhaul.Regime), "TryCrown", new[] { typeof(Kingdom) });

        static bool Prefix(Kingdom pKingdom)
        {
            if (!RevSafety.Active || pKingdom == null) return true;
            try
            {
                return !RevState.IsRevolutionary(pKingdom);
            }
            catch (Exception e)
            {
                RevSafety.Fail("屏蔽常规加冕", e);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(DiplomacyOverhaul.Regime), nameof(DiplomacyOverhaul.Regime.Reform))]
    static class Hook_RevBlockReform
    {
        static bool Prefix(Kingdom pKingdom)
        {
            if (!RevSafety.Active || pKingdom == null) return true;
            try
            {
                return !RevState.IsRevolutionary(pKingdom);
            }
            catch (Exception e)
            {
                RevSafety.Fail("屏蔽常规改制", e);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(DiplomacyOverhaul.Cycle), nameof(DiplomacyOverhaul.Cycle.Get))]
    static class Hook_RevExcludeCycle
    {
        static bool Prefix(Kingdom pKingdom, ref CyclePhase __result)
        {
            if (!RevSafety.Active || pKingdom == null) return true;
            try
            {
                if (!RevState.IsRevolutionary(pKingdom)) return true;
                __result = CyclePhase.None;
                return false;
            }
            catch (Exception e)
            {
                RevSafety.Fail("屏蔽王朝周期读取", e);
                return true;
            }
        }
    }

    // Critical 跨模组绑定：Cycle.Update
    [HarmonyPatch]
    static class Hook_RevExcludeCycleUpdate
    {
        static bool Prepare()
        {
            if (TargetMethod() != null) return true;
            RevSafety.DisableCore("bind_cycle_update", "未能绑定 DiplomacyOverhaul.Cycle.Update");
            return false;
        }

        static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(DiplomacyOverhaul.Cycle), "Update", new[] { typeof(Kingdom), typeof(bool) });

        static bool Prefix(Kingdom pKingdom)
        {
            if (!RevSafety.Active || pKingdom == null) return true;
            try
            {
                return !RevState.IsRevolutionary(pKingdom);
            }
            catch (Exception e)
            {
                RevSafety.Fail("屏蔽王朝周期推进", e);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(DiplomacyOverhaul.Parliament), nameof(DiplomacyOverhaul.Parliament.Vote))]
    static class Hook_RevForcePassVote
    {
        static void Postfix(Kingdom pKingdom, List<ParliamentClan> pClans, DiplomacyOverhaul.VoteResult __result)
        {
            if (!RevSafety.Active || __result == null || !RevState.IsRevolutionary(pKingdom)) return;
            try
            {
                int total = DiplomacyOverhaul.Parliament.TotalSeats(pClans);
                __result.yes = total > 0 ? total : 1;
                __result.no = 0;
                if (__result.final != null)
                {
                    for (int i = 0; i < __result.final.Length; i++) __result.final[i] = true;
                }
                if (pClans != null)
                {
                    for (int i = 0; i < pClans.Count; i++) __result.votes[pClans[i].Key] = true;
                }
            }
            catch (Exception e) { RevSafety.Fail("议会强制通过", e); }
        }
    }

    // 征兵上限倍率：革命国按热情阶段阶梯动员（1.35 / 1.28 / 1.15）；联邦紧密合众国赋予非中央加盟邦共享动员加成
    [HarmonyPatch(typeof(City), nameof(City.getArmyMaxMultiplier))]
    static class Hook_RevHomelandMobilization
    {
        static void Postfix(City __instance, ref float __result)
        {
            if (!RevSafety.Active || __instance?.kingdom == null) return;
            try
            {
                Kingdom k = __instance.kingdom;
                if (RevState.IsRevolutionary(k))
                {
                    RevStage st = RevState.GetStage(k);
                    __result *= st == RevStage.Climax ? 1.35f : (st == RevStage.Ebb ? 1.15f : 1.28f);
                }
                else if (RevState.IsFederation(k))
                {
                    int structPol = RevState.GetFedStructure(k);
                    if (RevState.IsFedCentral(k))
                        __result *= FederalDiet.GetCentralMobilizationMultiplier(structPol);
                    else
                        __result *= FederalDiet.GetMemberStructureMobilizationMultiplier(structPol);

                    if (World.world?.wars != null && World.world.wars.hasWars(k))
                        __result *= FederalDiet.GetMemberWarMobilizationMultiplier(RevState.GetFedDefense(k));
                }
            }
            catch (Exception e) { RevSafety.Fail("动员倍率加成", e); }
        }
    }

    // 战士属性热路径（严格单次值类型哈希查表、零分配、线程安全）：
    // 革命军改走“高动员、快冲锋、轻护甲、重热情曲线”不对称数值；紧密合众国战时赋予全邦共享护甲/移速
    [HarmonyPatch(typeof(Actor), nameof(Actor.updateStats))]
    static class Hook_RevTrembleTyrants
    {
        static void Postfix(Actor __instance)
        {
            if (!RevSafety.Active || __instance == null || !__instance.isWarrior()) return;
            try
            {
                Kingdom k = __instance.kingdom;
                if (k == null) return;
                if (!RevState.TryGetFastState(k.id, out RevKingdomFastState fs)) return;

                if (fs.IsRev)
                {
                    if (fs.RevStage == RevStage.Climax)
                    {
                        __instance.stats["damage"] *= 1.25f;
                        __instance.stats["health"] *= 1.10f;
                        __instance.stats["armor"] += 5f;
                        __instance.stats["speed"] += 5f;
                    }
                    else if (fs.RevStage == RevStage.Start)
                    {
                        __instance.stats["damage"] *= 1.15f;
                        __instance.stats["health"] *= 1.10f;
                        __instance.stats["armor"] += 3f;
                        __instance.stats["speed"] += 4f;
                    }
                    else if (fs.RevStage == RevStage.Ebb)
                    {
                        __instance.stats["speed"] += 2f;
                    }
                    return;
                }

                if (fs.IsFed && fs.FedAtWar)
                {
                    if (fs.FedStructure == (int)FedStructurePolicy.Tight)
                    {
                        __instance.stats["armor"] += 3f;
                        __instance.stats["speed"] += 2f;
                    }
                    if (fs.FedDefense >= (int)FedDefensePolicy.JointArmy)
                    {
                        __instance.stats["armor"] += 5f;
                        __instance.stats["speed"] += 4f;
                    }
                }
            }
            catch (Exception e) { RevSafety.Fail("战士属性热路径加成", e); }
        }
    }

    // 领袖死亡实时监听：O(1) 快速过滤非领袖死亡；先消费本模组内部刺杀/处决标记以防跨帧二次触发
    [HarmonyPatch(typeof(Actor), nameof(Actor.die))]
    static class Hook_RevLeaderDeath
    {
        static void Postfix(Actor __instance)
        {
            if (!RevSafety.Active || __instance == null) return;
            if (RevState.ConsumeAssassinating(__instance.id)) return;
            if (RevState.SuppressLeaderDeathHook) return;
            if (!RevState.IsTrackedLeaderFast(__instance.id)) return;
            RevSafety.Guard("领袖身亡补选", () =>
            {
                Kingdom k = RevState.FindKingdomByLeader(__instance.id);
                if (k != null && k.isAlive() && __instance.kingdom == k && RevState.IsRevolutionary(k))
                    RevolutionManager.OnLeaderDied(k);
            });
        }
    }

    [HarmonyPatch(typeof(WarManager), nameof(WarManager.newWar))]
    static class Hook_RevWarStarted
    {
        static void Postfix(War __result)
        {
            if (!RevSafety.Active) return;
            RevSafety.Guard("战争开始记录与缓存刷新", () =>
            {
                if (__result != null)
                {
                    RevState.RecordWarParticipants(__result);
                    if (!__result.isTotalWar())
                    {
                        var syncedCentrals = new HashSet<long>();
                        foreach (Kingdom k in __result.getAttackers())
                        {
                            if (k == null || !k.isAlive() || !RevState.IsRevolutionary(k)) continue;
                            Kingdom central = RevState.GetLeagueCentralFor(k);
                            if (central != null && central.isAlive() && syncedCentrals.Add(central.id))
                                RevWars.SyncLeagueWars(central);
                        }
                        foreach (Kingdom k in __result.getDefenders())
                        {
                            if (k == null || !k.isAlive() || !RevState.IsRevolutionary(k)) continue;
                            Kingdom central = RevState.GetLeagueCentralFor(k);
                            if (central != null && central.isAlive() && syncedCentrals.Add(central.id))
                                RevWars.SyncLeagueWars(central);
                        }
                    }
                }
                RevState.RefreshFedWarCache();
            });
        }
    }

    [HarmonyPatch(typeof(WarManager), nameof(WarManager.endWar))]
    static class Hook_RevWarEnded
    {
        static void Prefix(War pWar, WarWinner pWinner)
        {
            if (RevState.SuppressEndWarHook) return;
            RevSafety.Guard("反革命与解放战争结算", () => CounterRevolution.OnWarEnded(pWar, pWinner));
        }

        static void Postfix()
        {
            if (!RevSafety.Active) return;
            RevSafety.Guard("联邦战争缓存刷新", RevState.RefreshFedWarCache);
        }
    }

    // Critical 致命依赖：PeaceTalks.CanTalk
    [HarmonyPatch]
    static class Hook_RevPeaceCanTalk
    {
        static bool Prepare()
        {
            if (TargetMethod() != null) return true;
            RevSafety.DisableCore("bind_peace_cantalk", "未能绑定 DiplomacyOverhaul.PeaceTalks.CanTalk");
            return false;
        }

        static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(DiplomacyOverhaul.PeaceTalks), "CanTalk", new[] { typeof(War), typeof(Kingdom) });

        static void Postfix(War pWar, Kingdom pKingdom, ref bool __result)
        {
            if (!__result || !RevSafety.Active || pWar == null || pKingdom == null) return;
            try
            {
                if (!RevState.IsLeagueMember(pKingdom)) return;
                long centralId = RevState.GetLeagueCentralId(pKingdom);
                Kingdom central = centralId >= 0 ? World.world?.kingdoms?.get(centralId) : null;
                if (central != null && central.isAlive() && pWar.onTheSameSide(pKingdom, central))
                    __result = false;
            }
            catch (Exception e) { RevSafety.Fail("联盟成员单独媾和限制", e); }
        }
    }

    // Critical 致命依赖：PeaceTalks.Settle
    [HarmonyPatch]
    static class Hook_RevPeaceSettle
    {
        static bool Prepare()
        {
            if (TargetMethod() != null) return true;
            RevSafety.DisableCore("bind_peace_settle", "未能绑定 DiplomacyOverhaul.PeaceTalks.Settle");
            return false;
        }

        static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(DiplomacyOverhaul.PeaceTalks), "Settle",
                new[] { typeof(War), typeof(Kingdom), typeof(Kingdom), typeof(DiplomacyOverhaul.Treaty) });

        static bool Prefix(War pWar, Kingdom winner, Kingdom loser, DiplomacyOverhaul.Treaty pTreaty)
        {
            if (!RevSafety.Active) return true;
            bool handled = false;
            RevSafety.Guard("革命与联邦和谈结算", () =>
            {
                handled = CounterRevolution.HandleCustomPeaceSettle(pWar, winner, loser, pTreaty);
            });
            return !handled;
        }
    }

    [HarmonyPatch(typeof(DiplomacyOverhaul.Government), nameof(DiplomacyOverhaul.Government.Update))]
    static class Hook_RevProtectGovTrait
    {
        static bool Prefix(Kingdom pKingdom)
        {
            if (!RevSafety.Active || pKingdom == null) return true;
            try
            {
                if (RevState.IsRevolutionary(pKingdom))
                {
                    RevTraits.SyncKingdomTraits(pKingdom);
                    return false;
                }
                if (RevState.IsFederation(pKingdom))
                {
                    if (!DiplomacyOverhaul.Government.IsRepublic(pKingdom))
                    {
                        RepublicanFederation.RemoveMemberFromFederation(pKingdom, true);
                        return true;
                    }
                    RevTraits.SyncKingdomTraits(pKingdom);
                    return false;
                }
                RevTraits.StripLeakedTraits(pKingdom);
                return true;
            }
            catch (Exception e)
            {
                RevSafety.Fail("政体特质同步防护", e);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(Alliance), nameof(Alliance.canJoin))]
    static class Hook_RevFedAllianceCanJoin
    {
        static void Postfix(Alliance __instance, Kingdom pKingdom, ref bool __result)
        {
            if (!__result || !RevSafety.Active || __instance == null) return;
            try
            {
                if (RevState.IsRevolutionary(pKingdom))
                {
                    __result = false;
                    return;
                }
                if (RepublicanFederation.IsFederationAlliance(__instance) && !RepublicanFederation.CanBeFederationMember(pKingdom))
                    __result = false;
            }
            catch (Exception e) { RevSafety.Fail("联邦联盟准入校验", e); }
        }
    }

    [HarmonyPatch(typeof(Alliance), nameof(Alliance.join))]
    static class Hook_RevFedAllianceJoin
    {
        static bool Prefix(Alliance __instance, Kingdom pKingdom, ref bool __result)
        {
            if (!RevSafety.Active || __instance == null || pKingdom == null) return true;
            try
            {
                if (RevState.IsRevolutionary(pKingdom) ||
                    (RepublicanFederation.IsFederationAlliance(__instance) && !RepublicanFederation.CanBeFederationMember(pKingdom)))
                {
                    __result = false;
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                RevSafety.Fail("联邦联盟加入拦截", e);
                return true;
            }
        }
    }

    // Optional 表现层注入：AllianceWindow
    [HarmonyPatch]
    static class Hook_RevAllianceWindow
    {
        static bool Prepare() => TargetMethod() != null;

        static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(AllianceWindow), "showStatsRows")
            ?? AccessTools.Method(typeof(AllianceWindow), "showTopPartInformation");

        static void Postfix(AllianceWindow __instance)
        {
            if (!RevSafety.Active || __instance == null) return;
            RevSafety.Guard("联邦窗口渲染", () =>
            {
                Alliance alliance = SelectedMetas.selected_alliance;
                if (alliance != null && alliance.isAlive() && RepublicanFederation.IsFederationAlliance(alliance))
                {
                    Kingdom central = RepublicanFederation.FindCentralForAlliance(alliance);
                    RepublicanFederation.EnsureFederationAllianceName(alliance, central);
                    if (central?.data != null && central.isAlive())
                    {
                        __instance.showStatRow("rev_fed_ui_central", central.data.name, MetaType.Kingdom, central.getID(), "rev_trait_fed_central");
                        int protCount = DiplomacyOverhaul.Vassals.GetVassals(central).Count;
                        __instance.showStatRow("rev_fed_ui_prot_count", protCount, MetaType.None, -1L, "rev_plot_fed_diet");
                    }
                }
                FederalDietTab.Ensure(__instance);
            });
        }
    }

    [HarmonyPatch(typeof(DiplomacyOverhaul.Government), nameof(DiplomacyOverhaul.Government.WarTimeout))]
    static class Hook_RevFedWarTimeout
    {
        static void Postfix(Kingdom pKingdom, ref int __result)
        {
            if (!RevSafety.Active || pKingdom == null || !RevState.IsFederation(pKingdom)) return;
            try
            {
                __result = UnityEngine.Mathf.RoundToInt(10 * DiplomacyOverhaul.Policies.WarTimeoutFactor(pKingdom));
            }
            catch (Exception e) { RevSafety.Fail("联邦战争超时计算", e); }
        }
    }

    // Optional 表现层反射：BorderMap.Owners
    [HarmonyPatch]
    static class Hook_RevBorderMapOwners
    {
        static FieldInfo _fiLayer;

        static bool Prepare()
        {
            if (TargetMethod() != null) return true;
            RevSafety.WarnOnce("bind_bordermap_owners", "未能绑定 DiplomacyOverhaul.Borders.BorderMap.Owners，联盟视图革命联盟合并显示未启用。");
            return false;
        }

        static MethodBase TargetMethod()
        {
            Type bm = AccessTools.TypeByName("DiplomacyOverhaul.Borders.BorderMap");
            if (bm == null) return null;
            _fiLayer = AccessTools.Field(bm, "_layer");
            return AccessTools.Method(bm, "Owners",
                new[] { typeof(int), typeof(int), typeof(object).MakeByRefType(), typeof(object).MakeByRefType() });
        }

        static void Postfix(ref object pOuter, ref object pInner)
        {
            if (!RevSafety.Active) return;
            try
            {
                MetaTypeAsset layer = _fiLayer?.GetValue(null) as MetaTypeAsset;
                if (layer == null || layer.id != "alliance") return;

                Kingdom k = pOuter as Kingdom ?? pInner as Kingdom;
                if (k == null || !RevState.IsLeagueMember(k)) return;
                long centralId = RevState.GetLeagueCentralId(k);
                Kingdom central = centralId >= 0 ? World.world?.kingdoms?.get(centralId) : null;
                if (central != null && central.isAlive())
                {
                    pOuter = central;
                    pInner = central;
                }
            }
            catch (Exception e) { RevSafety.WarnOnce("bordermap_owners_err", $"渲染联盟视图革命联盟边界异常：{e.Message}"); }
        }
    }

    // Optional 表现层反射：BorderMap.LabelName
    [HarmonyPatch]
    static class Hook_RevBorderMapLabelName
    {
        static FieldInfo _fiLayer;

        static bool Prepare()
        {
            if (TargetMethod() != null) return true;
            RevSafety.WarnOnce("bind_bordermap_label", "未能绑定 DiplomacyOverhaul.Borders.BorderMap.LabelName，联盟视图政体后缀名牌未启用。");
            return false;
        }

        static MethodBase TargetMethod()
        {
            Type bm = AccessTools.TypeByName("DiplomacyOverhaul.Borders.BorderMap");
            if (bm == null) return null;
            _fiLayer = AccessTools.Field(bm, "_layer");
            return AccessTools.Method(bm, "LabelName", new[] { typeof(object) });
        }

        static void Postfix(object pKey, ref string __result)
        {
            if (!RevSafety.Active || pKey == null) return;
            try
            {
                if (pKey is Alliance a && RepublicanFederation.IsFederationAlliance(a))
                {
                    __result = RepublicanFederation.FormatFederationName(__result, RepublicanFederation.FindCentralForAlliance(a));
                    return;
                }
                if (pKey is Kingdom k && RevState.GetKind(k) == RevRegimeKind.RevolutionaryLeagueCentral)
                {
                    MetaTypeAsset layer = _fiLayer?.GetValue(null) as MetaTypeAsset;
                    if (layer != null && layer.id == "alliance")
                        __result = RepublicanFederation.FormatLeagueDisplayName(k);
                }
            }
            catch (Exception e) { RevSafety.WarnOnce("bordermap_label_err", $"渲染联盟视图政体名牌异常：{e.Message}"); }
        }
    }
}
