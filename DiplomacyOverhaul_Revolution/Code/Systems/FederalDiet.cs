using System;
using System.Collections.Generic;
using System.Text;
using NeoModLoader.General;
using UnityEngine;

namespace DiplomacyOverhaul.Revolution
{
    public enum FedStructurePolicy
    {
        Loose = 0,      // 松散邦联
        Balanced = 1,   // 平衡联邦（默认）
        Tight = 2       // 紧密合众国
    }

    public enum FedDefensePolicy
    {
        Peaceful = 0,     // 和平互保（默认）
        JointArmy = 1,    // 联邦联防军
        Expansionist = 2  // 主动解放宪章
    }

    public enum FedProtectoratePolicy
    {
        Autonomy = 0,       // 宽容自治
        Constitutional = 1, // 宪政熏陶（默认）
        FastTrack = 2       // 加速入邦
    }

    public enum FedPolicyAxis
    {
        Structure = 0,
        Defense = 1,
        Protectorate = 2
    }

    public struct FedBillVoteResult
    {
        public FedPolicyAxis axis;
        public int targetOption;
        public int yesSeats;
        public int noSeats;
        public bool passed;
        public string proposerName;
    }

    public struct FedPendingBill
    {
        public FedPolicyAxis axis;
        public int targetOption;
        public long proposerId;
        public int voteYear;
        public bool isPlayer;
    }

    public struct FedMemberVote
    {
        public Kingdom kingdom;
        public int seats;
        public bool voteYes;
        public bool isCentral;
    }

    /// <summary>
    /// 超国家「联邦议会」核心引擎（v1.8.0）：
    /// - 席位核算：正式加盟邦 = 10 基础平等席 + round(2 * sqrt(总人口)) [+ 5 中央邦主席团席]；自治保护领 = 0 席（列席观察）；
    /// - 防垄断选举：全规模联邦适用连任满 2 届强制轮换（至少隔届），3 邦及以上单邦选举权重封顶 45% 总席位；
    /// - 三条超国家联邦宪章政策轴（联邦结构 / 共同防务 / 保护领政策），紧密合众国同时赋予全体加盟邦共享收益。
    /// </summary>
    public static class FederalDiet
    {
        public const int BaseMemberSeats = 10;
        public const int CentralPresidiumBonus = 5;

        public static int GetKingdomPopulation(Kingdom pKingdom)
        {
            if (pKingdom == null || !pKingdom.isAlive()) return 0;
            int pop = 0;
            foreach (City c in pKingdom.getCities())
            {
                if (c != null && c.isAlive()) pop += c.getPopulationPeople();
            }
            return pop;
        }

        /// <summary>
        /// 核算正式加盟邦在联邦议会中的席位（自治保护领固定为 0 席）。
        /// </summary>
        public static int CalcMemberSeats(Kingdom pMember, bool pIsCentral)
        {
            if (pMember == null || !pMember.isAlive() || !RevState.IsFederation(pMember)) return 0;
            int pop = GetKingdomPopulation(pMember);
            int popSeats = Mathf.RoundToInt(2f * Mathf.Sqrt(Mathf.Max(0, pop)));
            return BaseMemberSeats + popSeats + (pIsCentral ? CentralPresidiumBonus : 0);
        }

        public static int CalcTotalSeats(List<Kingdom> pMembers, Kingdom pCentral)
        {
            int total = 0;
            if (pMembers == null) return 0;
            for (int i = 0; i < pMembers.Count; i++)
                total += CalcMemberSeats(pMembers[i], pMembers[i] == pCentral);
            return total;
        }

        // --- 联邦宪章政策动态参数 ---

        public static float GetCentralMobilizationMultiplier(int pStructure)
        {
            switch ((FedStructurePolicy)pStructure)
            {
                case FedStructurePolicy.Loose: return 1.00f;
                case FedStructurePolicy.Tight: return 1.25f;
                default: return 1.15f;
            }
        }

        /// <summary>紧密合众国赋予非中央正式加盟邦的共享动员加成。</summary>
        public static float GetMemberStructureMobilizationMultiplier(int pStructure)
        {
            return (FedStructurePolicy)pStructure == FedStructurePolicy.Tight ? 1.08f : 1.00f;
        }

        public static float GetMemberWarMobilizationMultiplier(int pDefense)
        {
            switch ((FedDefensePolicy)pDefense)
            {
                case FedDefensePolicy.JointArmy: return 1.12f;
                case FedDefensePolicy.Expansionist: return 1.18f;
                default: return 1.00f;
            }
        }

        public static int GetMemberOpinionBonus(int pStructure)
        {
            switch ((FedStructurePolicy)pStructure)
            {
                case FedStructurePolicy.Loose: return 25;
                case FedStructurePolicy.Tight: return 28;
                default: return 35;
            }
        }

        public static int GetSecedeThreshold(int pStructure)
        {
            return (FedStructurePolicy)pStructure == FedStructurePolicy.Tight ? 0 : -15;
        }

        public static float GetTermsFatiguePenalty(int pStructure)
        {
            switch ((FedStructurePolicy)pStructure)
            {
                case FedStructurePolicy.Loose: return 18f;
                case FedStructurePolicy.Tight: return 38f;
                default: return 28f;
            }
        }

        public static float GetProtectorateReformThreshold(int pProtPolicy, int pDefPolicy)
        {
            float baseVal = pProtPolicy == (int)FedProtectoratePolicy.Autonomy ? 62f :
                            pProtPolicy == (int)FedProtectoratePolicy.FastTrack ? 45f : 55f;
            if (pDefPolicy == (int)FedDefensePolicy.Expansionist) baseVal -= 5f;
            return baseVal;
        }

        public static float GetProtectorateElevateThreshold(int pProtPolicy, int pDefPolicy, int pStructPolicy = (int)FedStructurePolicy.Balanced)
        {
            float baseVal = pProtPolicy == (int)FedProtectoratePolicy.Autonomy ? 78f :
                            pProtPolicy == (int)FedProtectoratePolicy.FastTrack ? 60f : 70f;
            if (pDefPolicy == (int)FedDefensePolicy.Expansionist) baseVal -= 5f;
            if (pStructPolicy == (int)FedStructurePolicy.Tight) baseVal -= 5f;
            return baseVal;
        }

        public static float GetProtectorateReformChance(int pProtPolicy, int pStructure)
        {
            float chance = pProtPolicy == (int)FedProtectoratePolicy.Autonomy ? 0.20f :
                           pProtPolicy == (int)FedProtectoratePolicy.FastTrack ? 0.55f : 0.35f;
            if (pStructure == (int)FedStructurePolicy.Tight) chance += 0.12f;
            return Mathf.Clamp01(chance);
        }

        public static void SyncPoliciesToMembers(List<Kingdom> pMembers, int pStructure, int pDefense, int pProtectorate)
        {
            if (pMembers == null) return;
            for (int i = 0; i < pMembers.Count; i++)
            {
                Kingdom m = pMembers[i];
                if (m == null || !m.isAlive()) continue;
                RevState.SetFedPolicies(m, pStructure, pDefense, pProtectorate);
            }
        }

        /// <summary>
        /// 真·席位投票选举新一届「联邦中央邦」：
        /// - 全规模联邦适用连任满 2 届强制轮换（当届禁止现任中央邦参选，防止单极大邦终身垄断）；
        /// - 3 邦及以上时对单邦有效投票权重设置 45% 总席位上限，让中小邦合纵连横真正生效。
        /// </summary>
        public static Kingdom ElectCentralBySeats(List<Kingdom> pMembers, Kingdom pIncumbent, bool pRecordSummary)
        {
            if (pMembers == null || pMembers.Count == 0) return null;
            if (pMembers.Count == 1) return pMembers[0];

            bool forceRotateOut = pIncumbent != null && RevState.GetFedTerms(pIncumbent) >= 2;

            // 二邦联邦强制轮换快路径
            if (pMembers.Count == 2 && forceRotateOut)
            {
                Kingdom other = pMembers[0] == pIncumbent ? pMembers[1] : pMembers[0];
                if (other != null && other.isAlive())
                {
                    if (pRecordSummary)
                    {
                        string rotTag = LM.Get("rev_fed_elec_rotated");
                        string summary = $"{other.name} {rotTag} · {pIncumbent.name}";
                        for (int i = 0; i < pMembers.Count; i++)
                            RevState.SetFedLastElection(pMembers[i], summary);
                    }
                    return other;
                }
            }

            // 构建合法候选列表（满 2 届时排除现任中央邦）
            var candidates = new List<Kingdom>(pMembers.Count);
            for (int i = 0; i < pMembers.Count; i++)
            {
                Kingdom m = pMembers[i];
                if (m == null || !m.isAlive()) continue;
                if (forceRotateOut && m == pIncumbent) continue;
                candidates.Add(m);
            }
            if (candidates.Count == 0) candidates.AddRange(pMembers);

            int structure = pIncumbent != null ? RevState.GetFedStructure(pIncumbent) : (int)FedStructurePolicy.Balanced;
            float fatiguePerTerm = GetTermsFatiguePenalty(structure);

            int totalRawSeats = CalcTotalSeats(pMembers, pIncumbent);
            int maxMemberVoteWeight = pMembers.Count >= 3 ? Mathf.Max(1, Mathf.FloorToInt(totalRawSeats * 0.45f)) : int.MaxValue;

            var tallies = new Dictionary<long, int>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
                tallies[candidates[i].id] = 0;

            for (int i = 0; i < pMembers.Count; i++)
            {
                Kingdom voter = pMembers[i];
                if (voter == null || !voter.isAlive()) continue;

                int voterSeats = Math.Min(CalcMemberSeats(voter, voter == pIncumbent), maxMemberVoteWeight);
                Kingdom pick = PickPreferredCandidate(voter, candidates, pIncumbent, fatiguePerTerm, true);
                if (pick != null && tallies.ContainsKey(pick.id))
                    tallies[pick.id] += voterSeats;
            }

            Kingdom winner = null;
            int bestVotes = -1;
            int bestPower = -1;
            for (int i = 0; i < candidates.Count; i++)
            {
                Kingdom cand = candidates[i];
                if (cand == null || !cand.isAlive()) continue;
                int votes = tallies.TryGetValue(cand.id, out int v) ? v : 0;
                int power = DiplomacyOverhaul.Vassals.Power(cand);
                bool beats = votes > bestVotes ||
                             (votes == bestVotes && cand == pIncumbent) ||
                             (votes == bestVotes && winner != pIncumbent && power > bestPower);
                if (beats)
                {
                    bestVotes = votes;
                    bestPower = power;
                    winner = cand;
                }
            }

            if (pRecordSummary && winner != null)
            {
                var sb = new StringBuilder(64);
                var ordered = new List<(Kingdom k, int votes)>(candidates.Count);
                for (int i = 0; i < candidates.Count; i++)
                {
                    Kingdom m = candidates[i];
                    if (m == null || !m.isAlive()) continue;
                    int v = tallies.TryGetValue(m.id, out int tv) ? tv : 0;
                    ordered.Add((m, v));
                }
                ordered.Sort((a, b) => b.votes.CompareTo(a.votes));
                int show = Math.Min(3, ordered.Count);
                for (int i = 0; i < show; i++)
                {
                    if (i > 0) sb.Append(" · ");
                    sb.Append(ordered[i].k.name).Append(' ').Append(ordered[i].votes);
                }
                string summary = sb.ToString();
                for (int i = 0; i < pMembers.Count; i++)
                    RevState.SetFedLastElection(pMembers[i], summary);
            }

            return winner;
        }

        /// <summary>
        /// 单个加盟邦在中央邦改选中的投票偏好判定。
        /// </summary>
        public static Kingdom PickPreferredCandidate(Kingdom pVoter, List<Kingdom> pCandidates, Kingdom pIncumbent, float pFatiguePerTerm, bool pIncludeJitter)
        {
            Kingdom best = null;
            float bestScore = float.MinValue;

            for (int i = 0; i < pCandidates.Count; i++)
            {
                Kingdom cand = pCandidates[i];
                if (cand == null || !cand.isAlive()) continue;

                float power = DiplomacyOverhaul.Vassals.Power(cand) * 0.42f + cand.countCities() * 5.5f;
                float op = cand == pVoter ? 42f : RepublicanFederation.GetOpinion(pVoter, cand) * 1.35f;
                float termsPenalty = (cand == pIncumbent) ? RevState.GetFedTerms(cand) * pFatiguePerTerm : 0f;
                float declinePenalty = DiplomacyOverhaul.Cycle.Get(cand) == CyclePhase.Decline ? 55f : 0f;
                float jitter = pIncludeJitter ? Randy.randomFloat(-10f, 10f) : 0f;

                float score = power + op - termsPenalty - declinePenalty + jitter;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = cand;
                }
            }
            return best;
        }

        public static FedBillVoteResult RunAutoCharterBill(Kingdom pCentral, List<Kingdom> pMembers)
        {
            if (pCentral == null || pMembers == null || pMembers.Count < 2)
                return default;

            int curStruct = RevState.GetFedStructure(pCentral);
            int curDef = RevState.GetFedDefense(pCentral);
            int curProt = RevState.GetFedProtectorate(pCentral);

            bool anyAtWar = false;
            for (int i = 0; i < pMembers.Count; i++)
            {
                if (pMembers[i] != null && (World.world?.wars != null && World.world.wars.hasWars(pMembers[i]))) { anyAtWar = true; break; }
            }
            int protCount = DiplomacyOverhaul.Vassals.GetVassals(pCentral).Count;

            FedPolicyAxis axis;
            int target;
            if (anyAtWar && curDef < (int)FedDefensePolicy.JointArmy && Randy.randomChance(0.60f))
            {
                axis = FedPolicyAxis.Defense;
                target = (int)FedDefensePolicy.JointArmy;
            }
            else if (protCount > 0 && curProt != (int)FedProtectoratePolicy.FastTrack && Randy.randomChance(0.45f))
            {
                axis = FedPolicyAxis.Protectorate;
                target = curProt < (int)FedProtectoratePolicy.FastTrack ? curProt + 1 : curProt - 1;
            }
            else
            {
                int pick = Randy.randomInt(0, 3);
                axis = (FedPolicyAxis)pick;
                int cur = axis == FedPolicyAxis.Structure ? curStruct :
                          axis == FedPolicyAxis.Defense ? curDef : curProt;
                if (cur == 0) target = 1;
                else if (cur == 2) target = 1;
                else target = Randy.randomBool() ? 2 : 0;
            }

            if (IsAxisLocked(pCentral, axis)) return default;
            return ProposeAndVoteBill(pCentral, pMembers, axis, target, pCentral);
        }

        public const int BillVoteDelayYears = 2;

        public static int GetCurrentOption(Kingdom pCentral, FedPolicyAxis pAxis)
        {
            if (pCentral == null) return 0;
            switch (pAxis)
            {
                case FedPolicyAxis.Structure: return RevState.GetFedStructure(pCentral);
                case FedPolicyAxis.Defense: return RevState.GetFedDefense(pCentral);
                default: return RevState.GetFedProtectorate(pCentral);
            }
        }

        public static FedPendingBill? GetPendingBill(Kingdom pCentral)
        {
            if (pCentral == null) return null;
            string raw = RevState.GetFedPendingBill(pCentral);
            if (string.IsNullOrEmpty(raw)) return null;
            string[] parts = raw.Split('|');
            if (parts.Length < 5) return null;
            if (!int.TryParse(parts[0], out int axisIdx) ||
                !int.TryParse(parts[1], out int targetOpt) ||
                !long.TryParse(parts[2], out long proposerId) ||
                !int.TryParse(parts[3], out int voteYear)) return null;
            FedPolicyAxis axis = (FedPolicyAxis)Mathf.Clamp(axisIdx, 0, 2);
            targetOpt = Mathf.Clamp(targetOpt, 0, 2);
            if (GetCurrentOption(pCentral, axis) == targetOpt) return null;
            return new FedPendingBill
            {
                axis = axis,
                targetOption = targetOpt,
                proposerId = proposerId,
                voteYear = voteYear,
                isPlayer = parts[4] == "1"
            };
        }

        public static bool IsAxisLocked(Kingdom pCentral, FedPolicyAxis pAxis) =>
            RevState.IsFedAxisLocked(pCentral, pAxis);

        public static void SetAxisLocked(Kingdom pCentral, List<Kingdom> pMembers, FedPolicyAxis pAxis, bool pLocked)
        {
            if (pCentral == null || pMembers == null) return;
            int mask = RevState.GetFedLockedMask(pCentral);
            int bit = 1 << (int)pAxis;
            mask = pLocked ? (mask | bit) : (mask & ~bit);
            for (int i = 0; i < pMembers.Count; i++)
            {
                if (pMembers[i] != null && pMembers[i].isAlive())
                    RevState.SetFedLockedMask(pMembers[i], mask);
            }
            if (pLocked)
            {
                FedPendingBill? cur = GetPendingBill(pCentral);
                if (cur.HasValue && cur.Value.axis == pAxis)
                    SetPendingBill(pMembers, null);
            }
        }

        public static void ToggleLockOption(Kingdom pCentral, List<Kingdom> pMembers, FedPolicyAxis pAxis, int pOption)
        {
            if (pCentral == null || pMembers == null) return;
            int cur = GetCurrentOption(pCentral, pAxis);
            int target = Mathf.Clamp(pOption, 0, 2);
            bool wasLocked = IsAxisLocked(pCentral, pAxis);
            if (cur != target)
            {
                int s = RevState.GetFedStructure(pCentral);
                int d = RevState.GetFedDefense(pCentral);
                int p = RevState.GetFedProtectorate(pCentral);
                if (pAxis == FedPolicyAxis.Structure) s = target;
                else if (pAxis == FedPolicyAxis.Defense) d = target;
                else p = target;
                SyncPoliciesToMembers(pMembers, s, d, p);
                SetAxisLocked(pCentral, pMembers, pAxis, true);
                return;
            }
            SetAxisLocked(pCentral, pMembers, pAxis, !wasLocked);
        }

        public static void SetPendingBill(List<Kingdom> pMembers, FedPendingBill? pBill)
        {
            if (pMembers == null) return;
            string raw = pBill.HasValue
                ? $"{(int)pBill.Value.axis}|{pBill.Value.targetOption}|{pBill.Value.proposerId}|{pBill.Value.voteYear}|{(pBill.Value.isPlayer ? 1 : 0)}"
                : "";
            for (int i = 0; i < pMembers.Count; i++)
            {
                if (pMembers[i] != null && pMembers[i].isAlive())
                    RevState.SetFedPendingBill(pMembers[i], raw);
            }
        }

        public static void ProposeBill(Kingdom pCentral, List<Kingdom> pMembers, FedPolicyAxis pAxis, int pTargetOption, Kingdom pProposer, bool pIsPlayer)
        {
            if (pCentral == null || pMembers == null || pMembers.Count == 0) return;
            if (IsAxisLocked(pCentral, pAxis)) return;
            int target = Mathf.Clamp(pTargetOption, 0, 2);
            if (GetCurrentOption(pCentral, pAxis) == target) return;
            var bill = new FedPendingBill
            {
                axis = pAxis,
                targetOption = target,
                proposerId = pProposer != null ? pProposer.id : pCentral.id,
                voteYear = Date.getCurrentYear() + BillVoteDelayYears,
                isPlayer = pIsPlayer
            };
            SetPendingBill(pMembers, bill);
        }

        public static FedBillVoteResult PreviewBillVote(Kingdom pCentral, List<Kingdom> pMembers, FedPendingBill pBill, out List<FedMemberVote> pBreakdown)
        {
            pBreakdown = new List<FedMemberVote>();
            Kingdom proposer = null;
            if (pMembers != null)
            {
                for (int i = 0; i < pMembers.Count; i++)
                    if (pMembers[i] != null && pMembers[i].id == pBill.proposerId) { proposer = pMembers[i]; break; }
            }
            var res = new FedBillVoteResult
            {
                axis = pBill.axis,
                targetOption = Mathf.Clamp(pBill.targetOption, 0, 2),
                proposerName = proposer != null ? proposer.name : (pCentral != null ? pCentral.name : "")
            };
            if (pCentral == null || pMembers == null || pMembers.Count == 0) return res;

            int centralSeats = 0;
            bool centralVotesYes = true;

            for (int i = 0; i < pMembers.Count; i++)
            {
                Kingdom m = pMembers[i];
                if (m == null || !m.isAlive()) continue;
                bool isCentral = m == pCentral;
                int seats = CalcMemberSeats(m, isCentral);
                bool yes = EvaluateMemberBillVote(m, pCentral, pMembers, pBill.axis, res.targetOption);
                if (yes) res.yesSeats += seats;
                else res.noSeats += seats;

                pBreakdown.Add(new FedMemberVote
                {
                    kingdom = m,
                    seats = seats,
                    voteYes = yes,
                    isCentral = isCentral
                });

                if (isCentral)
                {
                    centralSeats = seats;
                    centralVotesYes = yes;
                }
            }
            pBreakdown.Sort((a, b) => b.seats.CompareTo(a.seats));
            res.passed = res.yesSeats > res.noSeats || (res.yesSeats == res.noSeats && centralVotesYes && centralSeats > 0);
            return res;
        }

        public static FedBillVoteResult VotePendingBillNow(Kingdom pCentral, List<Kingdom> pMembers)
        {
            FedPendingBill? pending = GetPendingBill(pCentral);
            if (!pending.HasValue) return default;
            FedBillVoteResult res = PreviewBillVote(pCentral, pMembers, pending.Value, out _);
            ApplyBillOutcome(pCentral, pMembers, res);
            SetPendingBill(pMembers, null);
            return res;
        }

        public static void ForceEnactPendingBill(Kingdom pCentral, List<Kingdom> pMembers)
        {
            FedPendingBill? pending = GetPendingBill(pCentral);
            if (!pending.HasValue) return;
            FedBillVoteResult res = PreviewBillVote(pCentral, pMembers, pending.Value, out _);
            res.passed = true;
            ApplyBillOutcome(pCentral, pMembers, res);
            SetPendingBill(pMembers, null);
        }

        public static void WithdrawPendingBill(List<Kingdom> pMembers)
        {
            SetPendingBill(pMembers, null);
        }

        static void ApplyBillOutcome(Kingdom pCentral, List<Kingdom> pMembers, FedBillVoteResult pRes)
        {
            if (pCentral == null || pMembers == null) return;
            int s = RevState.GetFedStructure(pCentral);
            int d = RevState.GetFedDefense(pCentral);
            int p = RevState.GetFedProtectorate(pCentral);
            if (pRes.passed)
            {
                if (pRes.axis == FedPolicyAxis.Structure) s = pRes.targetOption;
                else if (pRes.axis == FedPolicyAxis.Defense) d = pRes.targetOption;
                else p = pRes.targetOption;
                SyncPoliciesToMembers(pMembers, s, d, p);

                Vector2 pos = pCentral.capital != null ? pCentral.capital.city_center : Vector2.zero;
                string axisName = LM.Get(GetAxisLocaleKey(pRes.axis));
                string optName = LM.Get(GetOptionLocaleKey(pRes.axis, pRes.targetOption));
                RevLogs.Emit(RevLogs.FedBillPassed, pos, pCentral.king, pCentral, pCentral.name, $"{axisName}·{optName}", $"{pRes.yesSeats}:{pRes.noSeats}");
            }

            string billRecord = $"{(int)pRes.axis}|{pRes.targetOption}|{pRes.yesSeats}|{pRes.noSeats}|{(pRes.passed ? 1 : 0)}";
            for (int i = 0; i < pMembers.Count; i++)
                RevState.SetFedLastBill(pMembers[i], billRecord);
        }

        public static FedBillVoteResult ProposeAndVoteBill(Kingdom pCentral, List<Kingdom> pMembers, FedPolicyAxis pAxis, int pTargetOption, Kingdom pProposer)
        {
            var bill = new FedPendingBill
            {
                axis = pAxis,
                targetOption = Mathf.Clamp(pTargetOption, 0, 2),
                proposerId = pProposer != null ? pProposer.id : (pCentral != null ? pCentral.id : -1L),
                voteYear = Date.getCurrentYear(),
                isPlayer = false
            };
            FedBillVoteResult res = PreviewBillVote(pCentral, pMembers, bill, out _);
            ApplyBillOutcome(pCentral, pMembers, res);
            return res;
        }

        static bool EvaluateMemberBillVote(Kingdom pMember, Kingdom pCentral, List<Kingdom> pMembers, FedPolicyAxis pAxis, int pTargetOption)
        {
            float score = 0f;
            bool isCentral = pMember == pCentral;
            int myPower = DiplomacyOverhaul.Vassals.Power(pMember);
            int avgPower = 0;
            for (int i = 0; i < pMembers.Count; i++)
                avgPower += DiplomacyOverhaul.Vassals.Power(pMembers[i]);
            avgPower = pMembers.Count > 0 ? avgPower / pMembers.Count : myPower;
            bool isStrong = isCentral || myPower >= avgPower;

            int opCentral = isCentral ? 60 : RepublicanFederation.GetOpinion(pMember, pCentral);
            bool atWar = World.world?.wars != null && World.world.wars.hasWars(pMember);
            bool declining = DiplomacyOverhaul.Cycle.Get(pMember) == CyclePhase.Decline;

            switch (pAxis)
            {
                case FedPolicyAxis.Structure:
                    // 紧密合众国现已赋予全邦 +8% 动员与战时联防移速/护甲共享收益，战时或高好感中小邦亦有理性动机支持
                    if (pTargetOption == (int)FedStructurePolicy.Tight)
                        score += (isStrong ? 18f : -8f) + (atWar ? 16f : 0f) + (opCentral - 15f) * 0.45f - (declining ? 12f : 0f);
                    else if (pTargetOption == (int)FedStructurePolicy.Loose)
                        score += (isStrong ? -20f : 22f) + (20f - opCentral) * 0.45f + (declining ? 14f : 0f);
                    else
                        score += 12f + (opCentral >= 10 ? 8f : -6f);
                    break;

                case FedPolicyAxis.Defense:
                    if (pTargetOption == (int)FedDefensePolicy.JointArmy)
                        score += (atWar ? 35f : 8f) + (opCentral >= 15 ? 10f : -10f);
                    else if (pTargetOption == (int)FedDefensePolicy.Expansionist)
                        score += (isStrong ? 16f : -14f) + (atWar ? 18f : -8f) - (declining ? 20f : 0f);
                    else
                        score += (atWar ? -25f : 18f) + (declining ? 15f : 0f);
                    break;

                case FedPolicyAxis.Protectorate:
                    if (pTargetOption == (int)FedProtectoratePolicy.FastTrack)
                        score += (isCentral ? 22f : 4f) + (opCentral >= 20 ? 10f : -12f);
                    else if (pTargetOption == (int)FedProtectoratePolicy.Autonomy)
                        score += (isCentral ? -14f : 16f) + (declining ? 10f : 0f);
                    else
                        score += 12f;
                    break;
            }

            return score >= 0f;
        }

        public static string GetAxisLocaleKey(FedPolicyAxis pAxis)
        {
            switch (pAxis)
            {
                case FedPolicyAxis.Structure: return "rev_fed_pol_structure";
                case FedPolicyAxis.Defense: return "rev_fed_pol_defense";
                default: return "rev_fed_pol_protectorate";
            }
        }

        public static string GetOptionLocaleKey(FedPolicyAxis pAxis, int pOption)
        {
            int opt = Mathf.Clamp(pOption, 0, 2);
            switch (pAxis)
            {
                case FedPolicyAxis.Structure: return "rev_fed_pol_structure_" + opt;
                case FedPolicyAxis.Defense: return "rev_fed_pol_defense_" + opt;
                default: return "rev_fed_pol_protectorate_" + opt;
            }
        }
    }
}
