using System;
using System.Collections.Generic;
using UnityEngine;

namespace DiplomacyOverhaul.Revolution
{
    /// <summary>
    /// 革命联盟（完全独立于《外交大修》附庸机制，支持全球多个独立革命联盟并存）：
    /// - 按地理连通性（<= 0.40 * MapDiag）将存活革命国划分为多个连通分量；
    /// - 单国孤立分量保持独立革命共和国，>=2 国连通分量各自选举并维护独立的革命联盟与中央国；
    /// - 动态实力选中央（城市×20 + 兵力 + 热情度，现任 +20% 惯性防抖，每 5 年或成员变动复核）；
    /// - 完整降级闭环（有效成员降至 1 时立即退回革命共和国并恢复单国名牌）；
    /// - 严格限定“热月蜕变”组建共和联邦的条件与归一化褪色公式。
    /// </summary>
    public static class RevolutionaryLeague
    {
        const float LeagueMergeDistRatio = 0.40f;
        const int CentralReviewIntervalYears = 5;

        static void SafeMakeProtectorate(Kingdom pLord, Kingdom pVassal)
        {
            if (pLord == null || pVassal == null || pLord == pVassal) return;
            if (DiplomacyOverhaul.Vassals.IsVassal(pLord))
                DiplomacyOverhaul.Vassals.Release(pLord);
            foreach (Kingdom sub in DiplomacyOverhaul.Vassals.GetVassals(pVassal))
            {
                if (sub != null && sub.isAlive())
                    DiplomacyOverhaul.Vassals.Release(sub);
            }
            if (DiplomacyOverhaul.Vassals.GetOverlord(pVassal) != pLord)
                DiplomacyOverhaul.Vassals.MakeVassal(pLord, pVassal);
        }

        static float CalcCentralStrength(Kingdom pKingdom, bool pIsIncumbent)
        {
            if (pKingdom == null || !pKingdom.isAlive()) return 0f;
            float score = pKingdom.countCities() * 20f + pKingdom.countTotalWarriors() + RevState.GetZeal(pKingdom);
            return pIsIncumbent ? score * 1.20f : score;
        }

        static float MinCapitalDist(Kingdom pA, Kingdom pB)
        {
            if (pA?.capital == null || pB?.capital == null) return float.MaxValue;
            return Vector2.Distance(pA.capital.city_center, pB.capital.city_center);
        }

        public static void SyncLeague()
        {
            if (!RevSafety.Active || World.world?.kingdoms == null) return;

            var revList = new List<Kingdom>();
            foreach (Kingdom k in World.world.kingdoms)
            {
                if (k != null && k.isAlive() && RevState.IsRevolutionary(k))
                    revList.Add(k);
            }

            if (revList.Count < 2)
            {
                if (revList.Count == 1) DowngradeToSoloRepublic(revList[0]);
                return;
            }

            float mapDiag = Mathf.Max(64f, Mathf.Sqrt(MapBox.width * MapBox.width + MapBox.height * MapBox.height));
            float mergeDist = mapDiag * LeagueMergeDistRatio;

            // 按地理连通性（<= 0.40 * MapDiag）划分多个独立连通分量，支持地图不同区域并存多个革命联盟
            int n = revList.Count;
            bool[] visited = new bool[n];
            var components = new List<List<Kingdom>>();
            var queue = new Queue<int>();

            for (int i = 0; i < n; i++)
            {
                if (visited[i]) continue;
                visited[i] = true;
                queue.Enqueue(i);
                var comp = new List<Kingdom>();
                while (queue.Count > 0)
                {
                    int cur = queue.Dequeue();
                    comp.Add(revList[cur]);
                    for (int j = 0; j < n; j++)
                    {
                        if (visited[j]) continue;
                        if (MinCapitalDist(revList[cur], revList[j]) <= mergeDist)
                        {
                            visited[j] = true;
                            queue.Enqueue(j);
                        }
                    }
                }
                components.Add(comp);
            }

            int curYear = Date.getCurrentYear();
            for (int c = 0; c < components.Count; c++)
            {
                List<Kingdom> comp = components[c];
                if (comp.Count < 2)
                {
                    if (comp.Count == 1) DowngradeToSoloRepublic(comp[0]);
                    continue;
                }
                SyncSingleLeagueComponent(comp, curYear);
            }
        }

        static void SyncSingleLeagueComponent(List<Kingdom> pComponent, int pCurYear)
        {
            // 在当前连通分量内查找原中央国（若两联盟扩张合流，取实力更强者为现任中央）
            Kingdom oldCentral = null;
            float bestOldStr = float.MinValue;
            for (int i = 0; i < pComponent.Count; i++)
            {
                Kingdom cand = pComponent[i];
                if (RevState.GetKind(cand) == RevRegimeKind.RevolutionaryLeagueCentral)
                {
                    float s = CalcCentralStrength(cand, false);
                    if (s > bestOldStr)
                    {
                        bestOldStr = s;
                        oldCentral = cand;
                    }
                }
            }

            bool membershipChanged = false;
            if (oldCentral != null)
            {
                for (int i = 0; i < pComponent.Count; i++)
                {
                    if (RevState.GetLeagueCentralId(pComponent[i]) != oldCentral.id)
                    {
                        membershipChanged = true;
                        break;
                    }
                }
            }

            bool shouldReview = oldCentral == null || membershipChanged ||
                                (pCurYear - RevState.GetLeagueReviewYear(oldCentral) >= CentralReviewIntervalYears);

            Kingdom central = oldCentral;
            bool newlyFormed = oldCentral == null;
            if (shouldReview)
            {
                Kingdom best = null;
                float bestScore = float.MinValue;
                for (int i = 0; i < pComponent.Count; i++)
                {
                    Kingdom cand = pComponent[i];
                    float score = CalcCentralStrength(cand, cand == oldCentral);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = cand;
                    }
                }
                central = best ?? pComponent[0];
            }

            // 继承当前联盟内最大停战冷却年限，防止中央更迭丢失停战期
            int maxTruce = 0;
            for (int i = 0; i < pComponent.Count; i++)
            {
                int t = RevState.GetTruceUntil(pComponent[i]);
                if (t > maxTruce) maxTruce = t;
            }

            if (DiplomacyOverhaul.Vassals.IsVassal(central))
                DiplomacyOverhaul.Vassals.Release(central);

            bool centralChanged = central != oldCentral;
            RevState.SetKind(central, RevRegimeKind.RevolutionaryLeagueCentral);
            RevState.SetLeagueCentralId(central, central.id);
            RevState.SetLeagueReviewYear(central, pCurYear);
            if (maxTruce > RevState.GetTruceUntil(central))
                RevState.SetTruceUntil(central, maxTruce);
            RevTraits.SyncKingdomTraits(central);

            if (newlyFormed)
            {
                Vector2 pos = central.capital != null ? central.capital.city_center : Vector2.zero;
                RevLogs.Emit(RevLogs.LeagueFormed, pos, null, central, central.name);
            }

            for (int i = 0; i < pComponent.Count; i++)
            {
                Kingdom member = pComponent[i];
                if (member == central) continue;

                if (DiplomacyOverhaul.Vassals.IsVassal(member))
                    DiplomacyOverhaul.Vassals.Release(member);

                bool justJoined = RevState.GetKind(member) != RevRegimeKind.RevolutionaryLeagueMember ||
                                  RevState.GetLeagueCentralId(member) != central.id;

                RevState.SetKind(member, RevRegimeKind.RevolutionaryLeagueMember);
                RevState.SetLeagueCentralId(member, central.id);
                RevTraits.SyncKingdomTraits(member);

                if (justJoined && !newlyFormed && !centralChanged)
                {
                    Vector2 pos = member.capital != null ? member.capital.city_center : Vector2.zero;
                    RevLogs.Emit(RevLogs.LeagueJoined, pos, null, member, member.name, central.name);
                }
            }

            RevWars.SyncLeagueWars(central);
        }

        static void DowngradeToSoloRepublic(Kingdom pKingdom)
        {
            if (pKingdom == null || !pKingdom.isAlive()) return;
            if (DiplomacyOverhaul.Vassals.IsVassal(pKingdom))
                DiplomacyOverhaul.Vassals.Release(pKingdom);
            if (RevState.GetKind(pKingdom) != RevRegimeKind.RevolutionaryRepublic || RevState.GetLeagueCentralId(pKingdom) >= 0)
            {
                RevState.SetKind(pKingdom, RevRegimeKind.RevolutionaryRepublic);
                RevState.SetLeagueCentralId(pKingdom, -1);
                RevTraits.SyncKingdomTraits(pKingdom);
            }
        }

        /// <summary>
        /// 革命联盟中央国家革命失败：
        /// - 仅当“非刺杀且非军事大败”导致热情滑落（&lt;20）且保有 >=3 座城时，才触发热月体制转型（组建共和联邦）；
        /// - 其余情况直接清算为普通共和国，剩余姊妹国重选中央国继续革命（不逆向奖励联邦）；
        /// - 褪色公式按地图对角线归一化：距离原中央越近，受热月转向影响越强（85% → 20%）。
        /// </summary>
        public static void OnCentralStateFailed(Kingdom pOldCentral, bool pFromAssassination, bool pFromMilitaryDefeat)
        {
            if (pOldCentral == null) return;

            Vector2 originPos = pOldCentral.capital != null ? pOldCentral.capital.city_center : Vector2.zero;
            float mapDiag = Mathf.Max(64f, Mathf.Sqrt(MapBox.width * MapBox.width + MapBox.height * MapBox.height));

            var members = new List<Kingdom>();
            if (World.world?.kingdoms != null)
            {
                foreach (Kingdom k in World.world.kingdoms)
                {
                    if (k == null || !k.isAlive() || k == pOldCentral) continue;
                    if (RevState.GetKind(k) == RevRegimeKind.RevolutionaryLeagueMember &&
                        RevState.GetLeagueCentralId(k) == pOldCentral.id)
                    {
                        members.Add(k);
                    }
                }
            }

            bool eligibleForThermidorFed = !pFromAssassination && !pFromMilitaryDefeat &&
                                           pOldCentral.countCities() >= 3 && members.Count > 0;

            if (!eligibleForThermidorFed)
            {
                // 战败或暗杀崩盘：不赠送联邦，直接清算回普通共和国，剩余革命国重选中央继续战斗
                RevState.ClearRevolution(pOldCentral);
                DiplomacyOverhaul.Government.SetForm(pOldCentral, GovForm.Republic, false);
                RevTraits.SyncKingdomTraits(pOldCentral);
                PromoteRemainingRevolutionaries(members, null, originPos, false);
                return;
            }

            RevState.SetLeaderId(pOldCentral, -1);
            RevState.SetLeagueCentralId(pOldCentral, -1);
            RepublicanFederation.InitFromLeagueCollapse(pOldCentral);

            RevLogs.Emit(RevLogs.LeagueCollapse, originPos, null, pOldCentral, pOldCentral.name);

            var steadfast = new List<Kingdom>();
            var fadedFedMembers = new List<Kingdom> { pOldCentral };

            for (int i = 0; i < members.Count; i++)
            {
                Kingdom m = members[i];
                if (DiplomacyOverhaul.Vassals.GetOverlord(m) == pOldCentral)
                    DiplomacyOverhaul.Vassals.Release(m);

                Vector2 mPos = m.capital != null ? m.capital.city_center : originPos;
                float dist = Vector2.Distance(originPos, mPos);
                // 归一化褪色公式：距离原中央越近，受热月转向影响越强（0.85 → 0.20）
                float fadeChance = Mathf.Lerp(0.85f, 0.20f, Mathf.Clamp01(dist / (0.60f * mapDiag)));

                if (Randy.randomChance(fadeChance))
                {
                    RevolutionManager.PurgeRevolutionaryLeadership(m);
                    RevTraits.StripRevolutionTraits(m);
                    RevState.ClearRevolution(m);
                    RevSituation.End(m, true, false);
                    DiplomacyOverhaul.Government.SetForm(m, GovForm.Republic, false);

                    if (Randy.randomChance(0.50f))
                    {
                        if (m.countCities() >= 2)
                        {
                            if (RepublicanFederation.JoinAsMember(pOldCentral, m, false))
                                fadedFedMembers.Add(m);
                        }
                        else
                        {
                            SafeMakeProtectorate(pOldCentral, m);
                            fadedFedMembers.Add(m);
                        }
                    }
                    RevTraits.SyncKingdomTraits(m);
                }
                else
                {
                    steadfast.Add(m);
                }
            }

            // 若无任何姊妹国愿加入新联邦，则不保留空壳单邦联邦，直接转为普通共和国
            if (fadedFedMembers.Count <= 1)
            {
                RevState.ClearFederation(pOldCentral);
                RevTraits.StripFederationTraits(pOldCentral);
                DiplomacyOverhaul.Government.SetForm(pOldCentral, GovForm.Republic, false);
                RevTraits.SyncKingdomTraits(pOldCentral);
            }

            PromoteRemainingRevolutionaries(steadfast, fadedFedMembers, originPos, true);
        }

        static void PromoteRemainingRevolutionaries(List<Kingdom> pSteadfast, List<Kingdom> pFedSide, Vector2 pOriginPos, bool pStartCivilWar)
        {
            if (pSteadfast == null || pSteadfast.Count == 0) return;

            pSteadfast.Sort((a, b) => CalcCentralStrength(b, false).CompareTo(CalcCentralStrength(a, false)));
            Kingdom newCentral = pSteadfast[0];
            RevState.SetKind(newCentral, pSteadfast.Count >= 2 ? RevRegimeKind.RevolutionaryLeagueCentral : RevRegimeKind.RevolutionaryRepublic);
            RevState.SetLeagueCentralId(newCentral, pSteadfast.Count >= 2 ? newCentral.id : -1);
            RevTraits.SyncKingdomTraits(newCentral);

            for (int i = 1; i < pSteadfast.Count; i++)
            {
                Kingdom sub = pSteadfast[i];
                if (DiplomacyOverhaul.Vassals.IsVassal(sub))
                    DiplomacyOverhaul.Vassals.Release(sub);
                RevState.SetKind(sub, RevRegimeKind.RevolutionaryLeagueMember);
                RevState.SetLeagueCentralId(sub, newCentral.id);
                RevTraits.SyncKingdomTraits(sub);
            }

            if (pStartCivilWar && pFedSide != null && pFedSide.Count > 0)
            {
                Kingdom oldCentral = pFedSide[0];
                DetachSharedWars(pFedSide, pSteadfast);
                if (oldCentral != null && oldCentral.isAlive() && !newCentral.isEnemy(oldCentral))
                    RevWars.StartRevolutionWar(newCentral, oldCentral, "rev_war_name_civil");
                RevWars.SyncLeagueWars(newCentral);

                Vector2 ncPos = newCentral.capital != null ? newCentral.capital.city_center : pOriginPos;
                RevLogs.Emit(RevLogs.LeagueCivilWar, ncPos, null, newCentral, newCentral.name, oldCentral != null ? oldCentral.name : "");
            }
        }

        static void DetachSharedWars(List<Kingdom> pFedSide, List<Kingdom> pRevSide)
        {
            if (pFedSide == null || pRevSide == null || World.world?.wars == null) return;
            var wars = new List<War>();
            foreach (War w in World.world.wars)
            {
                if (w != null && w.isAlive() && !w.hasEnded() && !w.isTotalWar()) wars.Add(w);
            }
            for (int i = 0; i < wars.Count; i++)
            {
                War war = wars[i];
                bool revOnAtk = false, revOnDef = false;
                for (int r = 0; r < pRevSide.Count; r++)
                {
                    Kingdom rk = pRevSide[r];
                    if (rk == null || !rk.isAlive()) continue;
                    if (war.isAttacker(rk)) revOnAtk = true;
                    if (war.isDefender(rk)) revOnDef = true;
                }
                if (!revOnAtk && !revOnDef) continue;

                for (int f = 0; f < pFedSide.Count; f++)
                {
                    Kingdom fk = pFedSide[f];
                    if (fk == null || !fk.isAlive()) continue;
                    if ((revOnAtk && war.isAttacker(fk)) || (revOnDef && war.isDefender(fk)))
                        war.leaveWar(fk);
                }
            }
        }

        public static void OnMemberStateFailed(Kingdom pMember)
        {
            if (pMember == null || !pMember.isAlive()) return;

            Kingdom central = RevState.GetLeagueCentralFor(pMember);

            if (DiplomacyOverhaul.Vassals.GetOverlord(pMember) != null)
                DiplomacyOverhaul.Vassals.Release(pMember);

            RevState.ClearRevolution(pMember);
            DiplomacyOverhaul.Government.SetForm(pMember, GovForm.Republic, true);
            RevTraits.SyncKingdomTraits(pMember);

            if (central != null && central.isAlive() && central != pMember)
            {
                var leagueSide = new List<Kingdom> { central };
                if (World.world?.kingdoms != null)
                {
                    foreach (Kingdom k in World.world.kingdoms)
                    {
                        if (k != null && k.isAlive() && k != central && k != pMember &&
                            RevState.IsRevolutionary(k) && RevState.GetLeagueCentralId(k) == central.id)
                            leagueSide.Add(k);
                    }
                }
                DetachSharedWars(new List<Kingdom> { pMember }, leagueSide);
                if (!pMember.isEnemy(central))
                    RevWars.StartRevolutionWar(central, pMember, "rev_war_name_member");
                RevWars.SyncLeagueWars(central);
            }

            Vector2 pos = pMember.capital != null ? pMember.capital.city_center : Vector2.zero;
            RevLogs.Emit(RevLogs.MemberMilitary, pos, null, pMember, pMember.name);
            SyncLeague();
        }
    }
}
