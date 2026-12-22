using System;
using System.Collections.Generic;
using NeoModLoader.General;
using UnityEngine;

namespace DiplomacyOverhaul.Revolution
{
    public static class RevolutionManager
    {
        public const int MinOutbreakCities = 5;
        public const float RepublicOutbreakMultiplier = 0.25f;
        public const float InitialZeal = 62f;

        static readonly string[] ReasonKeys =
        {
            "rev_reason_decay",
            "rev_reason_tax",
            "rev_reason_army",
            "rev_reason_strife",
            "rev_reason_defeat"
        };

        static readonly string[] VanillaCycleTraits =
        {
            "vd_cycle_renewal",
            "vd_cycle_prime",
            "vd_cycle_decline",
            "vd_cycle_collapse"
        };

        static int _lastYearlyYear = int.MinValue;

        public static void ResetSession()
        {
            _lastYearlyYear = int.MinValue;
        }

        public static void YearlyAll()
        {
            if (!RevSafety.Active || World.world?.kingdoms == null) return;

            int curYear = Date.getCurrentYear();
            if (curYear == _lastYearlyYear) return;
            _lastYearlyYear = curYear;

            RevState.EnsureCache();

            var kingdoms = new List<Kingdom>();
            foreach (Kingdom k in World.world.kingdoms)
            {
                if (k?.data != null && k.isAlive() && k.isCiv()) kingdoms.Add(k);
            }

            for (int i = 0; i < kingdoms.Count; i++)
            {
                Kingdom k = kingdoms[i];
                if (k == null || !k.isAlive()) continue;

                if (RevState.IsRevolutionary(k))
                    TickRevolutionary(k);
                else
                {
                    if (!RevState.IsFederation(k)) RevTraits.StripLeakedTraits(k);
                    TryOutbreak(k);
                }
            }

            CleanStrayCityCommittees();
            PurgeOrphanedRevolutionaryLeaders();
            RevolutionaryLeague.SyncLeague();
            RepublicanFederation.YearlyAll();
        }

        static void TryOutbreak(Kingdom pKingdom)
        {
            if (pKingdom.countCities() < MinOutbreakCities) return;
#if REV_DEV
            if (!RevConfig.DevSkipDecline && DiplomacyOverhaul.Cycle.Get(pKingdom) != CyclePhase.Decline) return;
#else
            if (DiplomacyOverhaul.Cycle.Get(pKingdom) != CyclePhase.Decline) return;
#endif

            float chance = RevConfig.OutbreakChance;
            if (RevState.IsFederation(pKingdom) || DiplomacyOverhaul.Government.IsRepublic(pKingdom))
                chance *= RepublicOutbreakMultiplier;

            if (!Randy.randomChance(chance)) return;
            FoundRevolution(pKingdom, false, null);
        }

        public static void FoundRevolution(Kingdom pKingdom, bool pFromSplit, Kingdom pOrigin)
        {
            if (pKingdom == null || !pKingdom.isAlive()) return;

            Actor leader = PickLeader(pKingdom);
            if (leader == null) return;

            bool wasFederation = RevState.IsFederation(pKingdom);
            bool wasRepublic = wasFederation || DiplomacyOverhaul.Government.IsRepublic(pKingdom);
            int curYear = Date.getCurrentYear();

            // 关键事务顺序：若为联邦成员（尤其是中央邦），必须先执行 RemoveMemberFromFederation
            // 触发紧急补选与自治保护领无损移交，随后才进入革命与反革命战争流程，防止联邦共有保护领被误释放
            if (wasFederation)
                RepublicanFederation.RemoveMemberFromFederation(pKingdom, true);
            else if (pKingdom.hasAlliance())
                RepublicanFederation.LeaveAllianceSafe(pKingdom);

            Kingdom feudalRoot = DiplomacyOverhaul.Vassals.Root(pKingdom);

            if (pFromSplit && pOrigin != null)
            {
                int originForm = RevState.GetFormerForm(pOrigin);
                RevState.SetFormerForm(pKingdom, originForm != 0 ? originForm : (int)GovForm.Republic);
                RevState.SetFormerClanId(pKingdom, -1);
                RevState.SaveExiledNobles(pKingdom, null);
            }
            else if (wasRepublic)
            {
                // 共和国/联邦成员激进化：无王室贵族可流放，跳过 PurgeNobility，战败走温和派宪政复位
                RevState.SetFormerForm(pKingdom, (int)GovForm.Republic);
                RevState.SetFormerClanId(pKingdom, -1);
                RevState.SaveExiledNobles(pKingdom, null);
                if (pKingdom.hasKing() && pKingdom.king != leader)
                    pKingdom.removeKing();
            }
            else
            {
                RevState.SetFormerForm(pKingdom, (int)DiplomacyOverhaul.Government.Form(pKingdom));
                RevState.SetFormerClanId(pKingdom, pKingdom.king?.clan != null ? pKingdom.king.clan.id : -1);
                PurgeNobility(pKingdom, leader);
            }

            RevState.SetFeudalRootId(pKingdom, feudalRoot != null ? feudalRoot.id : pKingdom.id);
            if (pFromSplit && pKingdom.hasKing() && pKingdom.king != leader)
                pKingdom.removeKing();

            leader.addTrait(RevTraits.Ideal);
            pKingdom.setKing(leader);
            DiplomacyOverhaul.Government.SetForm(pKingdom, GovForm.Republic, false);

            StripCycleTraits(pKingdom);
            RevState.SetKind(pKingdom, RevRegimeKind.RevolutionaryRepublic);
            RevState.SetStage(pKingdom, RevStage.Start);
            RevState.SetLeaderId(pKingdom, leader.id);
            RevState.SetStartYear(pKingdom, curYear);
            RevState.SetZeal(pKingdom, InitialZeal);
            RevState.SetTruceUntil(pKingdom, curYear + 3);
            RevState.SetLastYearCities(pKingdom, pKingdom.countCities());
            RevState.ResetSplitCapturedThisYear(pKingdom);

            InstallCommittees(pKingdom, leader);
            EnforceRadicalCentralPolicies(pKingdom);

            RevTraits.SyncKingdomTraits(pKingdom);
            RevSituation.Sync(pKingdom);

            Vector2 pos = pKingdom.capital != null ? pKingdom.capital.city_center : leader.current_position;
            if (pFromSplit && pOrigin != null)
            {
                RevLogs.Emit(RevLogs.Split, pos, leader, pKingdom, pOrigin.name, pKingdom.name);
            }
            else
            {
                string reason = PickReason(pKingdom);
                RevLogs.Emit(RevLogs.Outbreak, pos, leader, pKingdom, reason, leader.getName(), pKingdom.name);
            }

            if (!pFromSplit)
                CounterRevolution.TriggerFeudalCoalition(pKingdom);

            RevolutionaryLeague.SyncLeague();
        }

        /// <summary>
        /// 统一变更某革命国的「革命热情度」并立即同步阶段、政体特质与局势面板。
        /// </summary>
        public static void ApplyZealDelta(Kingdom pKingdom, float pDelta, bool pFromAssassination = false, bool pFromMilitaryDefeat = false)
        {
            if (pKingdom == null || !pKingdom.isAlive() || !RevState.IsRevolutionary(pKingdom)) return;
            float next = Mathf.Clamp(RevState.GetZeal(pKingdom) + pDelta, 0f, 100f);
            RevState.SetZeal(pKingdom, next);
            RevStage stage = RevState.StageFromZeal(next);
            RevState.SetStage(pKingdom, stage);
            RevTraits.SyncKingdomTraits(pKingdom);
            RevSituation.Sync(pKingdom);
            if (stage == RevStage.Failure)
                FailRevolution(pKingdom, pFromAssassination, pFromMilitaryDefeat);
        }

        /// <summary>
        /// 领袖自然老死或战死处理：由革命委员会补选壮年继任领袖并扣除 8 点热情度，仅当无人可继任或热情跌破 20 时失败。
        /// </summary>
        public static void OnLeaderDied(Kingdom pKingdom)
        {
            if (pKingdom == null || !pKingdom.isAlive() || !RevState.IsRevolutionary(pKingdom)) return;

            Actor replacement = PickSuccessorFromCommittee(pKingdom);
            if (replacement == null)
            {
                FailRevolution(pKingdom, false, false);
                return;
            }

            replacement.addTrait(RevTraits.Ideal);
            pKingdom.setKing(replacement);
            RevState.SetLeaderId(pKingdom, replacement.id);

            Vector2 pos = pKingdom.capital != null ? pKingdom.capital.city_center : replacement.current_position;
            RevLogs.Emit(RevLogs.LeaderReplaced, pos, replacement, pKingdom, pKingdom.name, replacement.getName());

            ApplyZealDelta(pKingdom, -8f, false, false);
        }

        static Actor PickSuccessorFromCommittee(Kingdom pKingdom, Actor pExclude = null)
        {
            Actor best = null;
            float bestScore = float.MinValue;
            foreach (City c in pKingdom.cities)
            {
                if (c == null || !c.isAlive() || c.leader == null || !c.leader.isAlive() || !c.leader.isAdult()) continue;
                Actor cand = c.leader;
                float score = cand.stats["diplomacy"] + cand.stats["stewardship"] + cand.stats["warfare"];
                if (cand.getAgeRatio() <= 0.55f) score += 10f;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = cand;
                }
            }
            return best ?? PickLeader(pKingdom, pExclude);
        }

        static void TickRevolutionary(Kingdom pKingdom)
        {
            Actor leader = FindLivingLeader(pKingdom);
            if (leader == null)
            {
                OnLeaderDied(pKingdom);
                if (!pKingdom.isAlive() || !RevState.IsRevolutionary(pKingdom)) return;
                leader = FindLivingLeader(pKingdom);
                if (leader == null) return;
            }

            if (!leader.hasTrait(RevTraits.Ideal)) leader.addTrait(RevTraits.Ideal);

            StripCycleTraits(pKingdom);
            EnforceRadicalCentralPolicies(pKingdom);
            EnsureCommitteesOnAllCities(pKingdom, leader);

            // 1. 年度占城预支反馈（零逐击杀开销）：解决跨海持久战把绝对优势的革命军熬死的问题
            int curCities = pKingdom.countCities();
            int lastCities = RevState.GetLastYearCities(pKingdom);
            int splitCredited = RevState.GetSplitCapturedThisYear(pKingdom);
            bool atWar = RevState.IsAtWar(pKingdom);
            float advanceZeal = 0f;
            if (atWar)
            {
                int netGain = (curCities - lastCities) + splitCredited;
                if (netGain > 0)
                {
                    int adv = Mathf.Min(18, netGain * 6);
                    advanceZeal = adv;
                    // 记录到主战争快照中，战后核算时扣除已预支部分，避免重复计分
                    foreach (War w in pKingdom.getWars())
                    {
                        if (w != null && !w.hasEnded() && !w.isTotalWar())
                        {
                            RevState.AddWarAdvancedZeal(w, pKingdom, adv);
                            break;
                        }
                    }
                }
            }
            RevState.SetLastYearCities(pKingdom, curCities);
            RevState.ResetSplitCapturedThisYear(pKingdom);

            // 2. 革命热情度年度自然衰减 + 占城预支
            int elapsed = Math.Max(0, Date.getCurrentYear() - RevState.GetStartYear(pKingdom));
            float zeal = RevState.GetZeal(pKingdom);
            float drift = atWar ? -1.5f : -3.5f;
            if (elapsed > 12) drift -= 1.5f;
            zeal = Mathf.Clamp(zeal + drift + advanceZeal, 0f, 100f);
            RevState.SetZeal(pKingdom, zeal);

            RevStage stage = RevState.StageFromZeal(zeal);
            RevState.SetStage(pKingdom, stage);
            RevTraits.SyncKingdomTraits(pKingdom);
            RevSituation.Sync(pKingdom);

            // 3. 革命疲态期刺杀事件：getHit 会在下一帧才完成死亡判定，因此登记防重入 ID 后当帧直接结算刺杀
            if (stage == RevStage.Ebb && Randy.randomChance(RevConfig.AssassinationChance))
            {
                Vector2 pos = leader.current_position;
                string leaderName = leader.getName();
                RevState.MarkAssassinating(leader.id);
                RevState.SuppressLeaderDeathHook = true;
                try
                {
                    if (leader.hasTrait(RevTraits.Ideal)) leader.removeTrait(RevTraits.Ideal);
                    leader.getHit(leader.getHealth() + 99999f, false, AttackType.Other, null, false, false);
                }
                finally
                {
                    RevState.SuppressLeaderDeathHook = false;
                }

                RevLogs.Emit(RevLogs.Assassinated, pos, leader, pKingdom, pKingdom.name, leaderName);
                float afterAssassination = Mathf.Clamp(zeal - 25f, 0f, 100f);
                RevState.SetZeal(pKingdom, afterAssassination);
                RevStage nextStage = RevState.StageFromZeal(afterAssassination);
                RevState.SetStage(pKingdom, nextStage);
                RevTraits.SyncKingdomTraits(pKingdom);
                RevSituation.Sync(pKingdom);

                if (nextStage == RevStage.Failure)
                {
                    FailRevolution(pKingdom, true, false);
                    return;
                }
                // 险境幸存：革命委员会推举紧急继任者（排除刚遇刺的领袖）
                Actor emergency = PickSuccessorFromCommittee(pKingdom, leader);
                if (emergency == null)
                {
                    FailRevolution(pKingdom, true, false);
                    return;
                }
                emergency.addTrait(RevTraits.Ideal);
                pKingdom.setKing(emergency);
                RevState.SetLeaderId(pKingdom, emergency.id);
                RevLogs.Emit(RevLogs.LeaderReplaced, pos, emergency, pKingdom, pKingdom.name, emergency.getName());
                return;
            }

            if (stage == RevStage.Failure)
            {
                FailRevolution(pKingdom, false, false);
                return;
            }

            TrySplitExcessCities(pKingdom);
            if (!RevState.IsLeagueMember(pKingdom))
                CounterRevolution.CheckRenewedCounterWars(pKingdom);
        }

        public static void FailRevolution(Kingdom pKingdom, bool pFromAssassination, bool pFromMilitaryDefeat = false)
        {
            if (pKingdom == null || !pKingdom.isAlive()) return;
            if (!RevState.IsRevolutionary(pKingdom)) return;

            RevRegimeKind prevKind = RevState.GetKind(pKingdom);
            Vector2 pos = pKingdom.capital != null ? pKingdom.capital.city_center : Vector2.zero;

            RevLogs.Emit(RevLogs.Failed, pos, null, pKingdom, pKingdom.name);
            PurgeRevolutionaryLeadership(pKingdom);

            RevTraits.StripRevolutionTraits(pKingdom);
            RevState.SetStage(pKingdom, RevStage.Failure);
            RevSituation.End(pKingdom, true, true);

            if (prevKind == RevRegimeKind.RevolutionaryLeagueCentral)
            {
                RevolutionaryLeague.OnCentralStateFailed(pKingdom, pFromAssassination, pFromMilitaryDefeat);
            }
            else if (prevKind == RevRegimeKind.RevolutionaryLeagueMember)
            {
                RevolutionaryLeague.OnMemberStateFailed(pKingdom);
            }
            else
            {
                RevState.ClearRevolution(pKingdom);
                DiplomacyOverhaul.Government.SetForm(pKingdom, GovForm.Republic, false);
                RevTraits.SyncKingdomTraits(pKingdom);
            }
        }

        /// <summary>
        /// 地理距离优先查找合理半径（0.35 × 地图对角线）内未满上限的革命国，避免跨图硬塞飞地。
        /// </summary>
        static Kingdom FindNearestFillTarget(Kingdom pSource, Vector2 pCityPos, int pLimit, float pMaxDist)
        {
            if (World.world?.kingdoms == null) return null;
            float maxDist2 = pMaxDist * pMaxDist;
            Kingdom best = null;
            float bestDist2 = float.MaxValue;

            foreach (Kingdom k in World.world.kingdoms)
            {
                if (k == null || !k.isAlive() || k == pSource) continue;
                if (!RevState.IsRevolutionary(k)) continue;
                if (k.countCities() >= pLimit) continue;

                // 计算该革命国所有城市到待移交城市的最近距离
                float kMinD2 = float.MaxValue;
                foreach (City c in k.cities)
                {
                    if (c == null || !c.isAlive()) continue;
                    float d2 = Vector2.SqrMagnitude(c.city_center - pCityPos);
                    if (d2 < kMinD2) kMinD2 = d2;
                }
                if (kMinD2 <= maxDist2 && kMinD2 < bestDist2)
                {
                    bestDist2 = kMinD2;
                    best = k;
                }
            }
            return best;
        }

        static bool HasLivingAdult(City pCity)
        {
            if (pCity == null || !pCity.isAlive()) return false;
            foreach (Actor a in pCity.units)
            {
                if (a != null && a.isAlive() && a.isAdult()) return true;
            }
            return false;
        }

        static City PopBestCandidate(List<City> pCandidates, Vector2? pTargetPos, bool pPreferClosest, bool pRequireAdult)
        {
            int bestIdx = -1;
            float bestMetric = pPreferClosest ? float.MaxValue : float.MinValue;
            for (int i = 0; i < pCandidates.Count; i++)
            {
                City c = pCandidates[i];
                if (c == null || !c.isAlive()) continue;
                if (pRequireAdult && !HasLivingAdult(c)) continue;
                if (!pTargetPos.HasValue)
                {
                    bestIdx = i;
                    break;
                }
                float d2 = Vector2.SqrMagnitude(c.city_center - pTargetPos.Value);
                if ((pPreferClosest && d2 < bestMetric) || (!pPreferClosest && d2 > bestMetric))
                {
                    bestMetric = d2;
                    bestIdx = i;
                }
            }
            if (bestIdx < 0) return null;
            City chosen = pCandidates[bestIdx];
            pCandidates.RemoveAt(bestIdx);
            return chosen;
        }

        static void TrySplitExcessCities(Kingdom pKingdom)
        {
            int limit = Math.Max(5, RevConfig.SplitCityLimit);
            if (pKingdom.countCities() <= limit) return;

            float mapDiag = Mathf.Max(64f, Mathf.Sqrt(MapBox.width * MapBox.width + MapBox.height * MapBox.height));
            float maxFillDist = mapDiag * 0.35f;

            City cap = pKingdom.capital;
            Vector2? capPos = cap != null ? (Vector2?)cap.city_center : null;
            var candidates = new List<City>();
            foreach (City c in pKingdom.cities)
            {
                if (c != null && c.isAlive() && c != cap) candidates.Add(c);
            }

            // 第一步：优先将超限城市就近移交给合理半径内未满上限的邻近革命国（同步校正战争快照与年度占城计数）
            int safetyIter = candidates.Count;
            while (pKingdom.countCities() > limit && candidates.Count > 0 && safetyIter-- > 0)
            {
                // 找到离其他未满革命国最近的一座候选边城
                City chosenCity = null;
                Kingdom chosenTarget = null;
                float bestPairD2 = float.MaxValue;

                for (int i = 0; i < candidates.Count; i++)
                {
                    City c = candidates[i];
                    if (c == null || !c.isAlive() || c.kingdom != pKingdom) continue;
                    Kingdom t = FindNearestFillTarget(pKingdom, c.city_center, limit, maxFillDist);
                    if (t == null || t.capital == null) continue;
                    float d2 = Vector2.SqrMagnitude(c.city_center - t.capital.city_center);
                    if (d2 < bestPairD2)
                    {
                        bestPairD2 = d2;
                        chosenCity = c;
                        chosenTarget = t;
                    }
                }

                if (chosenCity == null || chosenTarget == null) break;
                candidates.Remove(chosenCity);
                RevState.AdjustWarStartCitiesForSplit(pKingdom, chosenTarget);
                RevState.AddSplitCapturedThisYear(pKingdom, 1);
                chosenCity.joinAnotherKingdom(chosenTarget, false, false);
                RevState.SetLastYearCities(chosenTarget, chosenTarget.countCities());
            }

            // 第二步：若仍超限且无邻近未满革命国，等到达到 limit + 2 时成组裂土（2–3 城起步，避免 1 城脆皮姊妹国）
            if (pKingdom.countCities() < limit + 2 || candidates.Count < 2) return;

            City anchor = PopBestCandidate(candidates, capPos, false, true);
            if (anchor == null || anchor.kingdom != pKingdom) return;

            // 挑选紧邻 anchor 的 1–2 座伴随城市组成完整疆域
            int clusterExtra = Math.Min(2, Math.Max(1, pKingdom.countCities() - limit - 1));
            var companions = new List<City>();
            Vector2 anchorPos = anchor.city_center;
            for (int i = 0; i < clusterExtra && candidates.Count > 0; i++)
            {
                City nb = PopBestCandidate(candidates, anchorPos, true, false);
                if (nb != null && nb.kingdom == pKingdom) companions.Add(nb);
            }

            RevState.AdjustWarStartCitiesForSplit(pKingdom, null);
            RevState.AddSplitCapturedThisYear(pKingdom, 1);
            DiplomacyOverhaul.Vassals.ReleaseCity(anchor, out Kingdom child);
            if (child != null && child.isAlive() && child != pKingdom)
            {
                for (int i = 0; i < companions.Count; i++)
                {
                    City comp = companions[i];
                    if (comp != null && comp.isAlive() && comp.kingdom == pKingdom)
                    {
                        RevState.AdjustWarStartCitiesForSplit(pKingdom, child);
                        RevState.AddSplitCapturedThisYear(pKingdom, 1);
                        comp.joinAnotherKingdom(child, false, false);
                    }
                }
                FoundRevolution(child, true, pKingdom);
            }
        }

        static Actor PickLeader(Kingdom pKingdom, Actor pExclude = null)
        {
            Actor bestPrime = null;
            float bestPrimeScore = float.MinValue;
            Actor bestAny = null;
            float bestAnyScore = float.MinValue;
            long royalClanId = pKingdom.king?.clan != null ? pKingdom.king.clan.id : -1;

            foreach (Actor a in pKingdom.units)
            {
                if (a == null || !a.isAlive() || !a.isAdult() || a == pExclude) continue;
                float score = a.stats["diplomacy"] + a.stats["stewardship"] + a.stats["warfare"];
                if (royalClanId >= 0 && a.clan != null && a.clan.id == royalClanId) score -= 2f;

                if (score > bestAnyScore)
                {
                    bestAnyScore = score;
                    bestAny = a;
                }
                if (a.getAgeRatio() <= 0.55f && score > bestPrimeScore)
                {
                    bestPrimeScore = score;
                    bestPrime = a;
                }
            }
            return bestPrime ?? bestAny;
        }

        static void PurgeNobility(Kingdom pKingdom, Actor pLeader)
        {
            var exiledIds = new List<long>();
            long royalClanId = RevState.GetFormerClanId(pKingdom);
            Kingdom refuge = FindRefugeMonarchy(pKingdom);
            City refugeCity = refuge?.capital;
            WorldTile refugeTile = refugeCity != null && refugeCity.isAlive() ? refugeCity.getTile() : null;

            var toProcess = new List<Actor>();
            foreach (Actor a in pKingdom.units)
            {
                if (a == null || !a.isAlive() || a == pLeader) continue;
                bool isRoyal = a.isKing() || (royalClanId > 0 && a.clan != null && a.clan.id == royalClanId);
                if (isRoyal) toProcess.Add(a);
            }

            if (pKingdom.hasKing() && pKingdom.king != pLeader)
                pKingdom.removeKing();

            for (int i = 0; i < toProcess.Count; i++)
            {
                Actor noble = toProcess[i];
                exiledIds.Add(noble.id);

                if (noble.isCityLeader() && noble.city != null)
                    noble.city.removeLeader();

                if (refuge != null && refugeCity != null && refugeCity.isAlive())
                {
                    noble.setKingdom(refuge);
                    noble.joinCity(refugeCity);
                    if (refugeTile != null)
                    {
                        noble.cancelAllBeh();
                        noble.spawnOn(refugeTile);
                    }
                }
            }

            RevState.SaveExiledNobles(pKingdom, exiledIds);
        }

        static Kingdom FindRefugeMonarchy(Kingdom pExclude)
        {
            if (World.world?.kingdoms == null) return null;
            Vector2 origin = pExclude?.capital != null ? pExclude.capital.city_center : Vector2.zero;
            Kingdom bestMonarchy = null;
            float bestMonD2 = float.MaxValue;
            Kingdom bestFallback = null;
            float bestFbD2 = float.MaxValue;

            foreach (Kingdom k in World.world.kingdoms)
            {
                if (k == null || !k.isAlive() || !k.isCiv() || k == pExclude) continue;
                if (RevState.IsRevolutionary(k) || k.capital == null) continue;
                float d2 = Vector2.SqrMagnitude(k.capital.city_center - origin);
                if (!DiplomacyOverhaul.Government.IsRepublic(k))
                {
                    if (d2 < bestMonD2) { bestMonD2 = d2; bestMonarchy = k; }
                }
                else
                {
                    if (d2 < bestFbD2) { bestFbD2 = d2; bestFallback = k; }
                }
            }
            return bestMonarchy ?? bestFallback;
        }

        static void InstallCommitteeForCity(City pCity, Actor pLeader)
        {
            if (pCity == null || !pCity.isAlive()) return;
            RevState.MarkCityCommittee(pCity, true);

            Actor best = null;
            float bestScore = float.MinValue;
            foreach (Actor u in pCity.units)
            {
                if (u == null || !u.isAlive() || !u.isAdult() || u == pLeader) continue;
                if (u.hasClan()) continue;
                float score = u.stats["stewardship"] + u.stats["diplomacy"] + u.stats["warfare"];
                if (score > bestScore)
                {
                    bestScore = score;
                    best = u;
                }
            }
            if (best != null) pCity.setLeader(best, true);
        }

        static void InstallCommittees(Kingdom pKingdom, Actor pLeader)
        {
            foreach (City city in pKingdom.cities)
                InstallCommitteeForCity(city, pLeader);
        }

        static void EnsureCommitteesOnAllCities(Kingdom pKingdom, Actor pLeader)
        {
            foreach (City city in pKingdom.cities)
            {
                if (city == null || !city.isAlive()) continue;
                if (!RevState.HasCityCommittee(city))
                    InstallCommitteeForCity(city, pLeader);
            }
        }

        static void CleanStrayCityCommittees()
        {
            if (World.world?.cities == null) return;
            foreach (City city in World.world.cities)
            {
                if (city == null || !city.isAlive()) continue;
                if (RevState.HasCityCommittee(city) && !RevState.IsRevolutionary(city.kingdom))
                    RevState.MarkCityCommittee(city, false);
            }
        }

        static void PurgeOrphanedRevolutionaryLeaders()
        {
            if (World.world?.units == null) return;
            var orphans = new List<Actor>();
            foreach (Actor a in World.world.units)
            {
                if (a == null || !a.isAlive() || !a.hasTrait(RevTraits.Ideal)) continue;
                Kingdom k = a.kingdom;
                bool valid = k != null && k.isAlive() && RevState.IsRevolutionary(k) && RevState.GetLeaderId(k) == a.id;
                if (!valid) orphans.Add(a);
            }
            if (orphans.Count == 0) return;

            for (int i = 0; i < orphans.Count; i++)
            {
                Actor a = orphans[i];
                if (a == null || !a.isAlive()) continue;
                if (a.hasTrait(RevTraits.Ideal)) a.removeTrait(RevTraits.Ideal);
            }
        }

        public static void EnforceRadicalCentralPolicies(Kingdom pKingdom)
        {
            if (pKingdom == null || !pKingdom.isAlive()) return;
            foreach (Policy pol in DiplomacyOverhaul.Policies.All)
            {
                if (pol == null || !pol.active || !pol.shown(pKingdom)) continue;
                if (pol.id == DiplomacyOverhaul.Policies.Form)
                {
                    if (pol.Get(pKingdom) != 1) pol.Set(pKingdom, 1);
                    continue;
                }
                if (pol.id == DiplomacyOverhaul.Policies.Navy) continue;

                int maxOpt = pol.count - 1;
                if (maxOpt <= 0) continue;
                int cur = pol.Get(pKingdom);
                if (cur < maxOpt) pol.Set(pKingdom, cur + 1);
            }
        }

        public static void PurgeRevolutionaryLeadership(Kingdom pKingdom)
        {
            if (pKingdom == null || !pKingdom.isAlive()) return;

            Actor leader = FindLivingLeader(pKingdom);
            Actor king = pKingdom.king;

            RevState.SuppressLeaderDeathHook = true;
            try
            {
                if (leader != null && leader.isAlive())
                {
                    RevState.MarkAssassinating(leader.id);
                    if (leader.hasTrait(RevTraits.Ideal)) leader.removeTrait(RevTraits.Ideal);
                    leader.getHit(leader.getHealth() + 99999f, false, AttackType.Other, null, false, false);
                }
                if (king != null && king != leader && king.isAlive() && king.hasTrait(RevTraits.Ideal))
                {
                    king.removeTrait(RevTraits.Ideal);
                    king.getHit(king.getHealth() + 99999f, false, AttackType.Other, null, false, false);
                }

                foreach (City c in pKingdom.cities)
                {
                    if (c == null || !c.isAlive()) continue;
                    if (RevState.HasCityCommittee(c) && c.leader != null && c.leader.isAlive())
                    {
                        Actor comm = c.leader;
                        if (comm.hasTrait(RevTraits.Ideal)) comm.removeTrait(RevTraits.Ideal);
                        comm.getHit(comm.getHealth() + 99999f, false, AttackType.Other, null, false, false);
                    }
                    RevState.MarkCityCommittee(c, false);
                }
            }
            finally
            {
                RevState.SuppressLeaderDeathHook = false;
            }
        }

        public static Actor FindLivingLeader(Kingdom pKingdom)
        {
            long id = RevState.GetLeaderId(pKingdom);
            if (id < 0) return null;
            Actor a = World.world.units.get(id);
            if (a != null && a.isAlive() && a.kingdom == pKingdom) return a;
            return null;
        }

        static void StripCycleTraits(Kingdom pKingdom)
        {
            for (int i = 0; i < VanillaCycleTraits.Length; i++)
            {
                if (pKingdom.hasTrait(VanillaCycleTraits[i]))
                    pKingdom.removeTrait(VanillaCycleTraits[i]);
            }
        }

        static string PickReason(Kingdom pKingdom)
        {
            string key;
            if (RevState.IsAtWar(pKingdom)) key = "rev_reason_defeat";
            else key = ReasonKeys[Randy.randomInt(0, ReasonKeys.Length)];
            return LM.Get(key);
        }
    }
}
