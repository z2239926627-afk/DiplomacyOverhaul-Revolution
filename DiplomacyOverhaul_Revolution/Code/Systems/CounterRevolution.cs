using System.Collections.Generic;
using UnityEngine;

namespace DiplomacyOverhaul.Revolution
{
    /// <summary>
    /// 反革命战争、前朝复辟、联邦解放战改制（含濒死强制停战改制）、战后热情度统一核算与快照清理，
    /// 以及与《外交大修》PeaceTalks 的兼容结算。
    /// </summary>
    public static class CounterRevolution
    {
        const int TruceYears = 5;
        const int FedSubmissionRejoinBanYears = 10;
        const int LiberationGraceYears = 10;
        const float RenewedCounterDistRatio = 0.45f;
        const float RenewedCounterJoinChance = 0.22f;
        const int RenewedCounterMaxJoinersPerYear = 2;
        const string KeyTreaty = "vd_treaty";
        const string KeyTreatyAttackers = "vd_treaty_att";
        const string KeyTreatyCeded = "vd_treaty_ceded";
        const string KeyTreatyPaid = "vd_treaty_paid";

        public static void TriggerFeudalCoalition(Kingdom pRevKingdom)
        {
            if (pRevKingdom == null || !pRevKingdom.isAlive() || World.world?.kingdoms == null) return;

            long rootId = RevState.GetFeudalRootId(pRevKingdom);
            Kingdom overlord = DiplomacyOverhaul.Vassals.GetOverlord(pRevKingdom);
            List<Kingdom> ownVassals = DiplomacyOverhaul.Vassals.GetVassals(pRevKingdom);

            if (overlord != null) DiplomacyOverhaul.Vassals.Release(pRevKingdom);
            if (ownVassals != null)
            {
                for (int i = 0; i < ownVassals.Count; i++)
                {
                    Kingdom v = ownVassals[i];
                    if (v != null && v.isAlive() && !RevState.IsRevolutionary(v))
                        DiplomacyOverhaul.Vassals.Release(v);
                }
            }

            var coalition = new List<Kingdom>();
            foreach (Kingdom other in World.world.kingdoms)
            {
                if (other == null || !other.isAlive() || !other.isCiv() || other == pRevKingdom) continue;
                if (RevState.IsRevolutionary(other)) continue;

                Kingdom otherRoot = DiplomacyOverhaul.Vassals.Root(other);
                bool sameFeudal =
                    other == overlord ||
                    (ownVassals != null && ownVassals.Contains(other)) ||
                    (otherRoot != null && otherRoot.id == rootId) ||
                    other.id == rootId;

                if (sameFeudal) coalition.Add(other);
            }

            if (coalition.Count == 0) return;

            War war = RevWars.StartOrJoinCounterWar(coalition, pRevKingdom);
            if (war == null) return;

            string firstLead = coalition[0].name;
            Vector2 pos = pRevKingdom.capital != null ? pRevKingdom.capital.city_center : Vector2.zero;
            RevLogs.Emit(RevLogs.CounterWar, pos, null, pRevKingdom, firstLead, pRevKingdom.name);
        }

        public static bool IsOldRegime(Kingdom pKingdom)
        {
            if (pKingdom == null || !pKingdom.isAlive() || !pKingdom.isCiv()) return false;
            if (RevState.IsRevolutionary(pKingdom) || RevState.IsFederation(pKingdom)) return false;
            return !DiplomacyOverhaul.Government.IsRepublic(pKingdom);
        }

        /// <summary>
        /// 战后统一结算参与战争的革命国「革命热情度」并清理 War.data 临时快照键：
        /// - 扣除战中已预支的年度占城热情度，防止重复计分；
        /// - 划水姊妹国（非主战、未占城、兵力折损 &lt;5%）胜利加分减半；
        /// - 明确白和/超时停战为 -5 分。
        /// </summary>
        public static void SettleWarZeal(War pWar, WarWinner pWinner, HashSet<long> pExclude = null)
        {
            if (pWar == null || pWar.isTotalWar()) return;

            int deadAtk = pWar.getDeadAttackers();
            int deadDef = pWar.getDeadDefenders();

            var participants = new List<(Kingdom k, bool isAtk)>();
            foreach (Kingdom k in pWar.getAttackers())
                if (k != null && k.isAlive() && RevState.IsRevolutionary(k) && (pExclude == null || !pExclude.Contains(k.id)))
                    participants.Add((k, true));
            foreach (Kingdom k in pWar.getDefenders())
                if (k != null && k.isAlive() && RevState.IsRevolutionary(k) && (pExclude == null || !pExclude.Contains(k.id)))
                    participants.Add((k, false));

            for (int i = 0; i < participants.Count; i++)
            {
                var (k, isAtk) = participants[i];
                if (!k.isAlive() || !RevState.IsRevolutionary(k)) continue;

                int startCities = RevState.GetWarStartCities(pWar, k);
                int cityDiff = k.countCities() - startCities;
                float cityDelta = cityDiff >= 0 ? cityDiff * 12f : cityDiff * 15f;
                // 扣除战中年度预支的占城热情度
                int alreadyAdvanced = RevState.GetWarAdvancedZeal(pWar, k);
                if (alreadyAdvanced > 0)
                    cityDelta = Mathf.Max(cityDelta - alreadyAdvanced, cityDiff < 0 ? cityDelta : 0f);

                float delta = cityDelta;

                int startWarriors = RevState.GetWarStartWarriors(pWar, k);
                float warriorRatio = 0f;
                bool hasWarriorSnap = startWarriors > 0;
                if (hasWarriorSnap)
                    warriorRatio = Mathf.Clamp((k.countTotalWarriors() - startWarriors) / (float)Mathf.Max(10, startWarriors), -1f, 1f);

                int ownDead = isAtk ? deadAtk : deadDef;
                int enemyDead = isAtk ? deadDef : deadAtk;
                int totalDead = ownDead + enemyDead;
                if (totalDead > 0)
                {
                    float scale = Mathf.Clamp01(totalDead / 25f);
                    float gain = (enemyDead / (float)totalDead) * 18f;
                    float loss = (ownDead / (float)totalDead) * 20f;
                    float casualtyDelta = (gain - loss) * scale;

                    if (hasWarriorSnap)
                    {
                        if (casualtyDelta < 0f && warriorRatio >= 0f)
                            casualtyDelta *= 0.5f;
                        else if (warriorRatio < -0.25f)
                            casualtyDelta += warriorRatio * 8f * scale;
                    }
                    delta += casualtyDelta;
                }

                bool isMain = pWar.isMainAttacker(k) || pWar.isMainDefender(k);
                bool lowContribution = !isMain && cityDiff <= 0 && (!hasWarriorSnap || warriorRatio > -0.05f);

                if (pWinner == WarWinner.Attackers)
                    delta += isAtk ? (lowContribution ? 6f : 12f) : -15f;
                else if (pWinner == WarWinner.Defenders)
                    delta += isAtk ? -15f : (lowContribution ? 6f : 12f);
                else
                    delta -= 5f; // 白和/超时停战：未能输出革命，士气微挫

                delta = Mathf.Clamp(delta, -40f, 40f);
                bool lostWar = (pWinner == WarWinner.Attackers && !isAtk) || (pWinner == WarWinner.Defenders && isAtk);
                RevolutionManager.ApplyZealDelta(k, delta, false, lostWar);
            }

            // 战后立即清理临时快照键，控制超长局存档体积
            RevState.CleanupWarSnapshots(pWar);
        }

        /// <summary>
        /// 解放战争濒死强制停战改制检测：在目标旧政体被彻底吞并灭国前，当其仅剩首都 1 城或丢城 >=50% 且兵力溃败时，
        /// 立即触发解放胜利结算并改制为独立共和国，消除“解放变吞并”悖论。
        /// </summary>
        public static bool TryForceLiberationVictory(War pWar)
        {
            if (!RevSafety.Active || pWar == null || !pWar.isAlive() || pWar.hasEnded() || !RevWars.IsLiberationWar(pWar))
                return false;

            Kingdom central = pWar.main_attacker;
            Kingdom defender = pWar.main_defender;
            if (central == null || !central.isAlive() || defender == null || !defender.isAlive()) return false;
            if (!IsOldRegime(defender)) return false;

            int startCities = Mathf.Max(1, RevState.GetWarStartCities(pWar, defender));
            int curCities = defender.countCities();
            float lostRatio = (startCities - curCities) / (float)startCities;
            bool nearCollapse = (curCities <= 1 && startCities >= 2) ||
                                (lostRatio >= 0.50f && defender.countTotalWarriors() <= 5);
            if (!nearCollapse) return false;

            var targets = new List<Kingdom>();
            foreach (Kingdom d in pWar.getDefenders())
                if (d != null && d.isAlive() && IsOldRegime(d)) targets.Add(d);

            RevState.SuppressEndWarHook = true;
            try
            {
                for (int i = 0; i < targets.Count; i++)
                    ConvertOldRegimeToRepublic(targets[i], central);
                RevState.CleanupWarSnapshots(pWar);
                World.world.wars.endWar(pWar, WarWinner.Attackers);
            }
            finally
            {
                RevState.SuppressEndWarHook = false;
            }
            RevState.RefreshFedWarCache();
            return true;
        }

        public static void OnWarEnded(War pWar, WarWinner pWinner)
        {
            if (!RevSafety.Active || pWar == null || !pWar.isAlive() || pWar.hasEnded() || pWar.isTotalWar()) return;
            OnWarEnded(pWar, pWinner, DiplomacyOverhaul.Treaty.None);
        }

        public static void OnWarEnded(War pWar, WarWinner pWinner, DiplomacyOverhaul.Treaty pTreaty)
        {
            if (!RevSafety.Active || pWar == null || !pWar.isAlive() || pWar.hasEnded() || pWar.isTotalWar()) return;

            if (RevWars.IsLiberationWar(pWar))
            {
                SettleWarZeal(pWar, pWinner);
                bool decisiveFedWin = pWinner == WarWinner.Attackers &&
                                      (pTreaty == DiplomacyOverhaul.Treaty.None ||
                                       pTreaty >= DiplomacyOverhaul.Treaty.Cession);
                if (decisiveFedWin)
                {
                    Kingdom central = pWar.main_attacker;
                    var targets = new List<Kingdom>();
                    foreach (Kingdom d in pWar.getDefenders())
                        if (d != null && d.isAlive() && IsOldRegime(d)) targets.Add(d);

                    for (int i = 0; i < targets.Count; i++)
                        ConvertOldRegimeToRepublic(targets[i], central);
                }
                return;
            }

            var revAttackers = new List<Kingdom>();
            var revDefenders = new List<Kingdom>();
            bool hasNonRevSide = false;
            bool attackersHaveOldRegime = false;
            bool defendersHaveOldRegime = false;

            foreach (Kingdom k in pWar.getAttackers())
            {
                if (k == null || !k.isAlive()) continue;
                if (RevState.IsRevolutionary(k)) revAttackers.Add(k);
                else
                {
                    hasNonRevSide = true;
                    if (IsOldRegime(k)) attackersHaveOldRegime = true;
                }
            }
            foreach (Kingdom k in pWar.getDefenders())
            {
                if (k == null || !k.isAlive()) continue;
                if (RevState.IsRevolutionary(k)) revDefenders.Add(k);
                else
                {
                    hasNonRevSide = true;
                    if (IsOldRegime(k)) defendersHaveOldRegime = true;
                }
            }

            if (!hasNonRevSide || (revAttackers.Count == 0 && revDefenders.Count == 0))
            {
                SettleWarZeal(pWar, pWinner);
                return;
            }

            bool isLightTreaty = pTreaty == DiplomacyOverhaul.Treaty.White ||
                                 pTreaty == DiplomacyOverhaul.Treaty.Reparations ||
                                 pTreaty == DiplomacyOverhaul.Treaty.Cession;

            if (pWinner == WarWinner.Peace || isLightTreaty)
            {
                SettleWarZeal(pWar, pWinner);
                int until = Date.getCurrentYear() + TruceYears;
                for (int i = 0; i < revDefenders.Count; i++)
                    if (RevState.IsRevolutionary(revDefenders[i])) MarkTruce(revDefenders[i], until);
                for (int i = 0; i < revAttackers.Count; i++)
                    if (RevState.IsRevolutionary(revAttackers[i])) MarkTruce(revAttackers[i], until);
                return;
            }

            if (pWinner == WarWinner.Attackers && revDefenders.Count > 0)
            {
                var exclude = new HashSet<long>();
                for (int i = 0; i < revDefenders.Count; i++) exclude.Add(revDefenders[i].id);
                SettleWarZeal(pWar, pWinner, exclude);

                for (int i = 0; i < revDefenders.Count; i++)
                {
                    if (attackersHaveOldRegime) RestoreOldRegime(revDefenders[i]);
                    else RevolutionManager.FailRevolution(revDefenders[i], false, true);
                }
                RevolutionaryLeague.SyncLeague();
            }
            else if (pWinner == WarWinner.Defenders && revAttackers.Count > 0)
            {
                var exclude = new HashSet<long>();
                for (int i = 0; i < revAttackers.Count; i++) exclude.Add(revAttackers[i].id);
                SettleWarZeal(pWar, pWinner, exclude);

                for (int i = 0; i < revAttackers.Count; i++)
                {
                    if (defendersHaveOldRegime) RestoreOldRegime(revAttackers[i]);
                    else RevolutionManager.FailRevolution(revAttackers[i], false, true);
                }
                RevolutionaryLeague.SyncLeague();
            }
            else
            {
                SettleWarZeal(pWar, pWinner);
                int until = Date.getCurrentYear() + TruceYears;
                for (int i = 0; i < revDefenders.Count; i++)
                    if (RevState.IsRevolutionary(revDefenders[i])) MarkTruce(revDefenders[i], until);
                for (int i = 0; i < revAttackers.Count; i++)
                    if (RevState.IsRevolutionary(revAttackers[i])) MarkTruce(revAttackers[i], until);
            }
        }

        /// <summary>
        /// 自定义和谈结算（最小化拦截范围）：
        /// - 仅拦截本模组专属战争（革命战争、解放战争）以及共和联邦成员面临 Submission（称臣）；
        /// - 涉及革命国的常规战争放行回《外交大修》原生 PeaceTalks.Settle，完整保留割让附庸、称臣、屈辱修正与单独媾和；
        /// - 世界日志按实际割城数区分 Cession / Reparations / White，避免无割城时误报“割让”。
        /// </summary>
        public static bool HandleCustomPeaceSettle(War pWar, Kingdom pWinner, Kingdom pLoser, DiplomacyOverhaul.Treaty pTreaty)
        {
            if (pWar == null || pWinner == null || pLoser == null) return false;

            bool isSpecialWar = RevWars.IsRevolutionWar(pWar) || RevWars.IsLiberationWar(pWar);
            bool blocksFedSubmission = pTreaty == DiplomacyOverhaul.Treaty.Submission && RevState.IsFederation(pLoser);
            if (!isSpecialWar && !blocksFedSubmission) return false;

            bool whole = pWar.isMainAttacker(pWinner) && pWar.isMainDefender(pLoser) ||
                         pWar.isMainDefender(pWinner) && pWar.isMainAttacker(pLoser);
            bool attackersWin = pWar.isAttacker(pWinner);
            Kingdom attacker = attackersWin ? pWinner : pLoser;
            Kingdom defender = attackersWin ? pLoser : pWinner;
            Vector2 where = pLoser.hasCapital() ? pLoser.capital.last_city_center : Vector2.zero;

            if (!whole)
            {
                Kingdom exiting = pWar.isMainAttacker(pWinner) || pWar.isMainDefender(pWinner) ? pLoser : pWinner;
                pWar.leaveWar(exiting);
                if (pTreaty >= DiplomacyOverhaul.Treaty.Reparations)
                    TransferGoldReparations(pLoser, pWinner, 15);
                int sepCeded = 0;
                if (blocksFedSubmission && exiting == pLoser)
                    sepCeded = ApplyFedSubmissionPenalty(pWar, pWinner, pLoser);
                EmitPeaceWorldLog(pTreaty, sepCeded, where, attacker, defender, pWinner, pLoser);
                return true;
            }

            int cededCount = 0;
            if (blocksFedSubmission && !isSpecialWar)
                cededCount = ApplyFedSubmissionPenalty(pWar, pWinner, pLoser);

            DiplomacyOverhaul.Treaty recorded = pTreaty == DiplomacyOverhaul.Treaty.White
                ? DiplomacyOverhaul.Treaty.White
                : (cededCount > 0 ? DiplomacyOverhaul.Treaty.Cession : DiplomacyOverhaul.Treaty.Reparations);

            if (pWar.data != null)
            {
                pWar.data.set(KeyTreaty, (int)recorded);
                pWar.data.set(KeyTreatyAttackers, attackersWin ? 1 : 0);
                pWar.data.set(KeyTreatyCeded, cededCount);
            }

            int paidGold = 0;
            if (pTreaty >= DiplomacyOverhaul.Treaty.Reparations)
                paidGold = TransferGoldReparations(pLoser, pWinner, pTreaty == DiplomacyOverhaul.Treaty.Reparations ? 15 : 25);
            if (paidGold > 0 && pWar.data != null)
                pWar.data.set(KeyTreatyPaid, $"gold:{paidGold}");

            RevState.SuppressEndWarHook = true;
            try
            {
                WarWinner ww = pTreaty == DiplomacyOverhaul.Treaty.White
                    ? WarWinner.Peace
                    : (attackersWin ? WarWinner.Attackers : WarWinner.Defenders);
                OnWarEnded(pWar, ww, pTreaty);
                World.world.wars.endWar(pWar, ww);
            }
            finally
            {
                RevState.SuppressEndWarHook = false;
            }

            EmitPeaceWorldLog(pTreaty, cededCount, where, attacker, defender, pWinner, pLoser);
            return true;
        }

        static int ApplyFedSubmissionPenalty(War pWar, Kingdom pWinner, Kingdom pLoser)
        {
            if (pLoser == null || !pLoser.isAlive() || !RevState.IsFederation(pLoser)) return 0;

            int startCities = Mathf.Max(1, RevState.GetWarStartCities(pWar, pLoser));
            bool heavilyDefeated = pLoser.countCities() <= startCities * 0.5f || pLoser.countTotalWarriors() <= 5;

            int ceded = 0;
            if (heavilyDefeated)
            {
                RepublicanFederation.RemoveMemberFromFederation(pLoser, true);
                RevState.SetFedRejoinBanUntil(pLoser, Date.getCurrentYear() + FedSubmissionRejoinBanYears);
                Vector2 pos = pLoser.capital != null ? pLoser.capital.city_center : Vector2.zero;
                RevLogs.Emit(RevLogs.FedSeceded, pos, pLoser.king, pLoser, pLoser.name);
            }

            // 若败方为多城邦（>=3城），放行割让 1 座距胜方最近的非首都边城
            if (pWinner != null && pWinner.isAlive() && pWinner.capital != null && pLoser.countCities() >= 3)
            {
                Vector2 wPos = pWinner.capital.city_center;
                City bestBorder = null;
                float bestD2 = float.MaxValue;
                foreach (City c in pLoser.cities)
                {
                    if (c == null || !c.isAlive() || c == pLoser.capital) continue;
                    float d2 = Vector2.SqrMagnitude(c.city_center - wPos);
                    if (d2 < bestD2) { bestD2 = d2; bestBorder = c; }
                }
                if (bestBorder != null)
                {
                    bestBorder.joinAnotherKingdom(pWinner, false, false);
                    ceded = 1;
                }
            }
            return ceded;
        }

        static void EmitPeaceWorldLog(DiplomacyOverhaul.Treaty pTreaty, int pCededCount, Vector2 pWhere, Kingdom pAttacker, Kingdom pDefender, Kingdom pWinner, Kingdom pLoser)
        {
            try
            {
                if (pTreaty == DiplomacyOverhaul.Treaty.White)
                {
                    DiplomacyOverhaul.WorldLogs.Add(
                        DiplomacyOverhaul.WorldLogs.PeaceWhite,
                        pWhere,
                        pLoser.king,
                        new[] { pAttacker.data.name, pDefender.data.name },
                        new[] { pAttacker, pDefender });
                }
                else
                {
                    string logId = pCededCount > 0
                        ? DiplomacyOverhaul.WorldLogs.PeaceCession
                        : DiplomacyOverhaul.WorldLogs.PeaceReparations;
                    DiplomacyOverhaul.WorldLogs.Add(
                        logId,
                        pWhere,
                        pLoser.king,
                        new[] { pLoser.data.name, pWinner.data.name },
                        new[] { pLoser, pWinner });
                }
            }
            catch (System.Exception e) { RevSafety.WarnOnce("peace_world_log", $"写入和谈世界日志异常：{e.Message}"); }
        }

        static int TransferGoldReparations(Kingdom pLoser, Kingdom pWinner, int pRatePercent)
        {
            if (pLoser == null || pWinner == null || !pLoser.isAlive() || !pWinner.isAlive()) return 0;
            try
            {
                int paid = DiplomacyOverhaul.Treasury.Take(pLoser, DiplomacyOverhaul.Treasury.Get(pLoser) * pRatePercent / 100);
                foreach (City city in pLoser.getCities())
                {
                    if (city == null || !city.isAlive()) continue;
                    int take = city.getResourcesAmount("gold") * pRatePercent / 100;
                    if (take <= 0) continue;
                    city.takeResource("gold", take);
                    paid += take;
                }
                if (paid > 0) DiplomacyOverhaul.Treasury.Add(pWinner, paid);
                return paid;
            }
            catch (System.Exception e)
            {
                RevSafety.WarnOnce("peace_reparations", $"和谈战争赔款划转异常：{e.Message}");
                return 0;
            }
        }

        /// <summary>
        /// 联邦解放战争胜利后，将战败旧政体改制为独立普通共和国，并赋予 10 年衰减“解放之恩”建交红利（+60）。
        /// </summary>
        static void ConvertOldRegimeToRepublic(Kingdom pTarget, Kingdom pCentral)
        {
            if (pTarget == null || !pTarget.isAlive()) return;
            DiplomacyOverhaul.Government.SetForm(pTarget, GovForm.Republic, false);
            RevTraits.StripLeakedTraits(pTarget);

            if (pCentral != null && pCentral.isAlive() && RevState.IsFederation(pCentral))
            {
                Alliance a = pCentral.getAlliance();
                long fedId = a != null ? a.id : RevState.GetFedId(pCentral);
                if (fedId >= 0)
                    RevState.SetLiberationGrace(pTarget, fedId, Date.getCurrentYear() + LiberationGraceYears);
            }

            Vector2 pos = pTarget.capital != null ? pTarget.capital.city_center : Vector2.zero;
            string centralName = pCentral != null ? pCentral.name : "";
            RevLogs.Emit(RevLogs.FedLiberated, pos, pTarget.king, pTarget, pTarget.name, centralName);
        }

        static void MarkTruce(Kingdom pRevKingdom, int pUntilYear)
        {
            if (pRevKingdom == null || !pRevKingdom.isAlive()) return;
            RevState.SetTruceUntil(pRevKingdom, pUntilYear);
            Vector2 pos = pRevKingdom.capital != null ? pRevKingdom.capital.city_center : Vector2.zero;
            RevLogs.Emit(RevLogs.Truce, pos, null, pRevKingdom, pRevKingdom.name);
        }

        public static void RestoreOldRegime(Kingdom pKingdom)
        {
            if (pKingdom == null || !pKingdom.isAlive() || !RevState.IsRevolutionary(pKingdom)) return;

            Actor leader = RevolutionManager.FindLivingLeader(pKingdom);
            List<long> exiled = RevState.LoadExiledNobles(pKingdom);
            long formerClanId = RevState.GetFormerClanId(pKingdom);
            GovForm oldForm = (GovForm)RevState.GetFormerForm(pKingdom);
            bool wasRepublicOrigin = oldForm == GovForm.Republic;

            if (DiplomacyOverhaul.Vassals.IsVassal(pKingdom))
                DiplomacyOverhaul.Vassals.Release(pKingdom);

            RevTraits.StripRevolutionTraits(pKingdom);
            RevState.ClearRevolution(pKingdom);
            RevSituation.End(pKingdom, false, false);

            RevState.SuppressLeaderDeathHook = true;
            try
            {
                if (leader != null && leader.isAlive())
                {
                    RevState.MarkAssassinating(leader.id);
                    if (leader.hasTrait(RevTraits.Ideal)) leader.removeTrait(RevTraits.Ideal);
                    leader.getHit(leader.getHealth() + 99999f, false, AttackType.Other, null, false, false);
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

            Actor restoredKing = null;
            City cap = pKingdom.capital;
            WorldTile capTile = cap != null && cap.isAlive() ? cap.getTile() : null;

            // 仅原旧政体革命召回流亡王室贵族并物理传回首都；共和国激进化战败走温和派宪政复位（不召回贵族）
            if (!wasRepublicOrigin)
            {
                for (int i = 0; i < exiled.Count; i++)
                {
                    Actor noble = World.world.units.get(exiled[i]);
                    if (noble == null || !noble.isAlive()) continue;
                    if (noble.isKing() && noble.kingdom != pKingdom) continue;
                    if (noble.isCityLeader() && noble.city != null && noble.kingdom != pKingdom)
                        noble.city.removeLeader();
                    noble.setKingdom(pKingdom);
                    if (cap != null && cap.isAlive())
                    {
                        noble.joinCity(cap);
                        if (capTile != null)
                        {
                            noble.cancelAllBeh();
                            noble.spawnOn(capTile);
                        }
                    }
                    if (restoredKing == null && (formerClanId < 0 || (noble.clan != null && noble.clan.id == formerClanId)))
                        restoredKing = noble;
                }
            }

            DiplomacyOverhaul.Government.SetForm(pKingdom, oldForm, false);
            if (restoredKing != null && restoredKing.isAlive())
                pKingdom.setKing(restoredKing);

            Vector2 pos = cap != null ? cap.city_center : Vector2.zero;
            RevLogs.Emit(RevLogs.Restoration, pos, restoredKing, pKingdom, pKingdom.name);

            RevolutionaryLeague.SyncLeague();
        }

        public static void CheckRenewedCounterWars(Kingdom pRevKingdom)
        {
            if (pRevKingdom == null || !pRevKingdom.isAlive() || pRevKingdom.capital == null) return;
            if (Date.getCurrentYear() < RevState.GetTruceUntil(pRevKingdom)) return;
            if (World.world?.kingdoms == null) return;

            float mapDiag = Mathf.Max(64f, Mathf.Sqrt(MapBox.width * MapBox.width + MapBox.height * MapBox.height));
            float maxDist = mapDiag * RenewedCounterDistRatio;
            Vector2 revPos = pRevKingdom.capital.city_center;

            var readyCoalition = new List<Kingdom>();
            foreach (Kingdom other in World.world.kingdoms)
            {
                if (other == null || !other.isAlive() || !other.isCiv() || other == pRevKingdom || other.capital == null) continue;
                if (!IsOldRegime(other) || RevState.IsAtWar(other)) continue;
                if (Vector2.Distance(other.capital.city_center, revPos) > maxDist) continue;

                int readyThreshold = other.countCities() * 10;
                if (readyThreshold < 12) readyThreshold = 12;
                if (other.countTotalWarriors() < readyThreshold) continue;

                if (Randy.randomChance(RenewedCounterJoinChance))
                {
                    readyCoalition.Add(other);
                    if (readyCoalition.Count >= RenewedCounterMaxJoinersPerYear) break;
                }
            }

            if (readyCoalition.Count == 0) return;

            bool hadActiveWar = RevWars.FindActiveRevolutionWar(pRevKingdom) != null;
            War war = RevWars.StartOrJoinCounterWar(readyCoalition, pRevKingdom);
            if (war != null && !hadActiveWar)
            {
                RevLogs.Emit(RevLogs.CounterWar, revPos, null, pRevKingdom, readyCoalition[0].name, pRevKingdom.name);
            }
        }
    }
}
