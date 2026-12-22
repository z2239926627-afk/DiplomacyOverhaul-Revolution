using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NeoModLoader.General;
using UnityEngine;

namespace DiplomacyOverhaul.Revolution
{
    /// <summary>
    /// 共和联邦系统（正式加盟邦【中央邦 + 平等加盟邦】沿用原版 Alliance + 自治保护领沿用《外交大修》Vassals）：
    /// - 联邦全局宪章、锁定掩码、议案与冷却统一以 Alliance.data 为单一数据源；
    /// - 统一 OnCentralRemoved 事务：中央邦意外离盟/革命/政体脱轨/灭国前先紧急补选并无损移交保护领；
    /// - 单邦解体只看正式加盟邦数量（<=1 满 2 年），宽限期尝试紧急提前升格，解体时按保护领政策释放或降级为常规附庸；
    /// - 支持普通纯共和联盟满 10 年原地升格为共和联邦。
    /// </summary>
    public static class RepublicanFederation
    {
        public const int DietIntervalYears = 16;
        public const int MinFormOpinion = 30;
        public const int MinJoinOpinion = 30;
        public const int MinElevateAllianceYears = 10;
        public const int MinElevateAllianceOpinion = 20;
        public const int SecedeOpinionThreshold = -15;
        public const float ProtectorateReformIntegration = 55f;
        public const float ProtectorateElevateIntegration = 70f;

        static MethodInfo _miNewAlliance;
        static MethodInfo _miJoinAlliance;
        static MethodInfo _miLeaveAlliance;
        static ParameterInfo[] _psNewAlliance;
        static ParameterInfo[] _psJoinAlliance;
        static ParameterInfo[] _psLeaveAlliance;
        static bool _allianceMethodsResolved;

        static int _plotCacheYear = -1;
        static readonly Dictionary<long, long> _formPartnerCache = new Dictionary<long, long>();
        static readonly Dictionary<long, long> _joinCentralCache = new Dictionary<long, long>();

        public static void ResetSession()
        {
            _plotCacheYear = -1;
            _formPartnerCache.Clear();
            _joinCentralCache.Clear();
        }

        public static void InvalidatePlotCache()
        {
            _plotCacheYear = -1;
            _formPartnerCache.Clear();
            _joinCentralCache.Clear();
        }

        static void ResolveAllianceMethods()
        {
            if (_allianceMethodsResolved) return;
            _allianceMethodsResolved = true;
            try
            {
                foreach (MethodInfo m in typeof(AllianceManager).GetMethods(BindingFlags.Instance | BindingFlags.Public))
                {
                    if (m.Name == "newAlliance")
                    {
                        ParameterInfo[] ps = m.GetParameters();
                        if (ps.Length >= 2 && ps[0].ParameterType == typeof(Kingdom) && ps[1].ParameterType == typeof(Kingdom))
                        {
                            _miNewAlliance = m; _psNewAlliance = ps;
                            break;
                        }
                    }
                }
                foreach (MethodInfo m in typeof(Alliance).GetMethods(BindingFlags.Instance | BindingFlags.Public))
                {
                    if (m.Name == "join")
                    {
                        ParameterInfo[] ps = m.GetParameters();
                        if (ps.Length >= 1 && ps[0].ParameterType == typeof(Kingdom))
                        {
                            _miJoinAlliance = m; _psJoinAlliance = ps;
                            break;
                        }
                    }
                }
                foreach (MethodInfo m in typeof(Alliance).GetMethods(BindingFlags.Instance | BindingFlags.Public))
                {
                    if (m.Name == "leave")
                    {
                        ParameterInfo[] ps = m.GetParameters();
                        if (ps.Length >= 1 && ps[0].ParameterType == typeof(Kingdom))
                        {
                            _miLeaveAlliance = m; _psLeaveAlliance = ps;
                            break;
                        }
                    }
                }
            }
            catch (Exception e) { RevSafety.Fail("解析原版联盟方法", e); }
        }

        static Alliance CreateAllianceSafe(Kingdom pA, Kingdom pB)
        {
            if (pA == null || pB == null || pA == pB) return null;
            ResolveAllianceMethods();
            if (_miNewAlliance == null || World.world?.alliances == null) return null;
            try
            {
                ParameterInfo[] ps = _psNewAlliance;
                object[] args = new object[ps.Length];
                args[0] = pA;
                args[1] = pB;
                for (int i = 2; i < ps.Length; i++)
                    args[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : GetDefault(ps[i].ParameterType);
                return _miNewAlliance.Invoke(World.world.alliances, args) as Alliance;
            }
            catch (Exception e)
            {
                RevSafety.Fail("创建联邦联盟", e);
                return null;
            }
        }

        static bool JoinAllianceSafe(Alliance pAlliance, Kingdom pKingdom)
        {
            if (pAlliance == null || pKingdom == null) return false;
            if (pKingdom.getAlliance() == pAlliance) return true;
            if (pKingdom.hasAlliance()) LeaveAllianceSafe(pKingdom);
            if (DiplomacyOverhaul.Vassals.IsVassal(pKingdom))
                DiplomacyOverhaul.Vassals.Release(pKingdom);

            ResolveAllianceMethods();
            if (_miJoinAlliance == null) return false;
            try
            {
                ParameterInfo[] ps = _psJoinAlliance;
                object[] args = new object[ps.Length];
                args[0] = pKingdom;
                for (int i = 1; i < ps.Length; i++)
                {
                    if (ps[i].ParameterType == typeof(bool)) args[i] = true;
                    else args[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : GetDefault(ps[i].ParameterType);
                }
                _miJoinAlliance.Invoke(pAlliance, args);
                return pKingdom.getAlliance() == pAlliance;
            }
            catch (Exception e)
            {
                RevSafety.Fail("加入联邦联盟", e);
                return false;
            }
        }

        internal static void LeaveAllianceSafe(Kingdom pKingdom)
        {
            if (pKingdom == null || !pKingdom.hasAlliance()) return;
            Alliance a = pKingdom.getAlliance();
            if (a == null) return;
            ResolveAllianceMethods();
            if (_miLeaveAlliance == null) return;
            try
            {
                ParameterInfo[] ps = _psLeaveAlliance;
                object[] args = new object[ps.Length];
                args[0] = pKingdom;
                for (int i = 1; i < ps.Length; i++)
                    args[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : GetDefault(ps[i].ParameterType);
                _miLeaveAlliance.Invoke(a, args);
            }
            catch (Exception e) { RevSafety.Fail("退出联邦联盟", e); }
        }

        static object GetDefault(Type pType) => pType.IsValueType ? Activator.CreateInstance(pType) : null;

        public static int GetOpinion(Kingdom pA, Kingdom pB)
        {
            if (pA == null || pB == null || World.world?.diplomacy == null) return 0;
            try { return World.world.diplomacy.getOpinion(pA, pB).total; }
            catch (Exception e) { RevSafety.WarnOnce("fed_opinion", $"查询双边好感失败，已回退 0：{e.Message}"); return 0; }
        }

        public static bool CanBeFederationMember(Kingdom pKingdom)
        {
            if (pKingdom == null || !pKingdom.isAlive() || !pKingdom.isCiv()) return false;
            if (RevState.IsRevolutionary(pKingdom)) return false;
            if (DiplomacyOverhaul.Vassals.IsVassal(pKingdom)) return false;
            if (!RevState.IsFederation(pKingdom) && Date.getCurrentYear() < RevState.GetFedRejoinBanUntil(pKingdom))
                return false;
            return DiplomacyOverhaul.Government.IsRepublic(pKingdom);
        }

        public static bool IsEligibleOrdinaryRepublic(Kingdom pKingdom)
        {
            if (pKingdom == null || !pKingdom.isAlive() || !pKingdom.isCiv()) return false;
            if (pKingdom.countCities() < 1) return false;
            if (RevState.IsRevolutionary(pKingdom) || RevState.IsFederation(pKingdom)) return false;
            if (DiplomacyOverhaul.Vassals.IsVassal(pKingdom)) return false;
            if (Date.getCurrentYear() < RevState.GetFedRejoinBanUntil(pKingdom)) return false;
            return DiplomacyOverhaul.Government.IsRepublic(pKingdom);
        }

        public static bool InSameFederation(Kingdom pA, Kingdom pB)
        {
            if (pA == null || pB == null || !RevState.IsFederation(pA) || !RevState.IsFederation(pB)) return false;
            if (pA == pB) return true;
            Alliance a1 = pA.getAlliance();
            Alliance a2 = pB.getAlliance();
            if (a1 != null && a2 != null) return a1 == a2;
            long f1 = RevState.GetFedId(pA);
            long f2 = RevState.GetFedId(pB);
            return f1 >= 0 && f1 == f2;
        }

        public static List<Kingdom> GetFormalMembers(Kingdom pMember)
        {
            var list = new List<Kingdom>();
            if (pMember == null || !pMember.isAlive() || !RevState.IsFederation(pMember)) return list;
            if (World.world?.kingdoms == null) return list;

            Alliance alliance = pMember.getAlliance();
            long fedId = RevState.GetFedId(pMember);

            foreach (Kingdom k in World.world.kingdoms)
            {
                if (k == null || !k.isAlive() || !RevState.IsFederation(k)) continue;
                if (alliance != null && k.getAlliance() == alliance)
                    list.Add(k);
                else if (alliance == null && fedId >= 0 && RevState.GetFedId(k) == fedId)
                    list.Add(k);
            }
            if (!list.Contains(pMember)) list.Add(pMember);
            return list;
        }

        public static bool IsFederationAtWar(Kingdom pMember)
        {
            if (pMember == null || !pMember.isAlive()) return false;
            if (RevState.IsAtWar(pMember)) return true;
            List<Kingdom> members = GetFormalMembers(pMember);
            for (int i = 0; i < members.Count; i++)
            {
                if (members[i] != null && members[i].isAlive() && RevState.IsAtWar(members[i]))
                    return true;
            }
            return false;
        }

        public static Kingdom FindCentralFor(Kingdom pMember)
        {
            List<Kingdom> members = GetFormalMembers(pMember);
            for (int i = 0; i < members.Count; i++)
            {
                if (RevState.IsFedCentral(members[i])) return members[i];
            }
            return members.Count > 0 ? members[0] : null;
        }

        public static bool FormFromRepublics(Kingdom pInitiator, Kingdom pPartner)
        {
            if (!IsEligibleOrdinaryRepublic(pInitiator) || !IsEligibleOrdinaryRepublic(pPartner)) return false;
            if (pInitiator == pPartner || pInitiator.isEnemy(pPartner)) return false;
            if (RevState.IsAtWar(pInitiator) || RevState.IsAtWar(pPartner)) return false;

            Alliance alliance = null;
            Alliance shared = pInitiator.hasAlliance() ? pInitiator.getAlliance() : null;
            if (shared != null && shared == pPartner.getAlliance() &&
                shared.kingdoms_list != null && shared.kingdoms_list.Count == 2 &&
                shared.hasKingdom(pInitiator) && shared.hasKingdom(pPartner))
            {
                alliance = shared;
            }
            else
            {
                if (pInitiator.hasAlliance()) LeaveAllianceSafe(pInitiator);
                if (pPartner.hasAlliance()) LeaveAllianceSafe(pPartner);
                alliance = CreateAllianceSafe(pInitiator, pPartner);
            }

            if (alliance == null) return false;

            int pInit = DiplomacyOverhaul.Vassals.Power(pInitiator);
            int pPart = DiplomacyOverhaul.Vassals.Power(pPartner);
            Kingdom central = pInit >= pPart ? pInitiator : pPartner;
            Kingdom other = central == pInitiator ? pPartner : pInitiator;

            int curYear = Date.getCurrentYear();
            long fedId = alliance.id;

            SetupFederationMember(central, fedId, true, curYear);
            SetupFederationMember(other, fedId, false, curYear);
            RevState.SetFedPolicies(central, (int)FedStructurePolicy.Balanced, (int)FedDefensePolicy.Peaceful, (int)FedProtectoratePolicy.Constitutional);
            RevState.SetFedPolicies(other, (int)FedStructurePolicy.Balanced, (int)FedDefensePolicy.Peaceful, (int)FedProtectoratePolicy.Constitutional);

            TransferProtectorates(other, central);
            EnsureFederationAllianceName(alliance, central);

            Vector2 pos = central.capital != null ? central.capital.city_center : Vector2.zero;
            InvalidatePlotCache();
            RevLogs.Emit(RevLogs.FedFormed, pos, central.king, central, central.name, other.name);
            return true;
        }

        /// <summary>
        /// 校验一个普通原版 Alliance 是否满足原地升格为共和联邦的条件：
        /// 全体成员均为独立普通共和国（>=2 国）、联盟存续满 10 年、平均双边好感 >=20。
        /// </summary>
        public static bool CanElevateOrdinaryAlliance(Kingdom pInitiator)
        {
            if (!IsEligibleOrdinaryRepublic(pInitiator) || RevState.IsAtWar(pInitiator)) return false;
            Alliance a = pInitiator.getAlliance();
            if (a == null || !a.isAlive() || a.kingdoms_list == null || IsFederationAlliance(a)) return false;
            if (a.data == null || Date.getYearsSince(a.data.created_time) < MinElevateAllianceYears) return false;

            int aliveCount = 0;
            int opSum = 0;
            int opPairs = 0;
            for (int i = 0; i < a.kingdoms_list.Count; i++)
            {
                Kingdom m = a.kingdoms_list[i];
                if (m == null || !m.isAlive()) continue;
                if (!IsEligibleOrdinaryRepublic(m) || RevState.IsAtWar(m)) return false;
                aliveCount++;
                if (m != pInitiator)
                {
                    opSum += GetOpinion(pInitiator, m);
                    opPairs++;
                }
            }
            if (aliveCount < 2 || opPairs == 0) return false;
            return (opSum / opPairs) >= MinElevateAllianceOpinion;
        }

        /// <summary>
        /// 将纯共和普通联盟原地升格为共和联邦，实力最强者成为首任中央邦。
        /// </summary>
        public static bool ElevateOrdinaryAllianceToFederation(Kingdom pInitiator)
        {
            if (!CanElevateOrdinaryAlliance(pInitiator)) return false;
            Alliance a = pInitiator.getAlliance();
            if (a == null || !a.isAlive() || a.kingdoms_list == null) return false;

            var members = new List<Kingdom>();
            for (int i = 0; i < a.kingdoms_list.Count; i++)
            {
                Kingdom m = a.kingdoms_list[i];
                if (m != null && m.isAlive() && IsEligibleOrdinaryRepublic(m))
                    members.Add(m);
            }
            if (members.Count < 2) return false;

            Kingdom central = members[0];
            int bestPow = DiplomacyOverhaul.Vassals.Power(central);
            for (int i = 1; i < members.Count; i++)
            {
                int pow = DiplomacyOverhaul.Vassals.Power(members[i]);
                if (pow > bestPow) { bestPow = pow; central = members[i]; }
            }

            int curYear = Date.getCurrentYear();
            long fedId = a.id;

            SetupFederationMember(central, fedId, true, curYear);
            RevState.SetFedPolicies(central, (int)FedStructurePolicy.Balanced, (int)FedDefensePolicy.Peaceful, (int)FedProtectoratePolicy.Constitutional);

            Kingdom firstPartner = null;
            for (int i = 0; i < members.Count; i++)
            {
                Kingdom m = members[i];
                if (m == central) continue;
                if (firstPartner == null) firstPartner = m;
                SetupFederationMember(m, fedId, false, curYear);
                RevState.SetFedPolicies(m, (int)FedStructurePolicy.Balanced, (int)FedDefensePolicy.Peaceful, (int)FedProtectoratePolicy.Constitutional);
                TransferProtectorates(m, central);
            }

            EnsureFederationAllianceName(a, central);
            InvalidatePlotCache();

            Vector2 pos = central.capital != null ? central.capital.city_center : Vector2.zero;
            RevLogs.Emit(RevLogs.FedFormed, pos, central.king, central, central.name, firstPartner != null ? firstPartner.name : pInitiator.name);
            return true;
        }

        public static void InitFromLeagueCollapse(Kingdom pOldCentral)
        {
            if (pOldCentral == null || !pOldCentral.isAlive()) return;
            int curYear = Date.getCurrentYear();
            SetupFederationMember(pOldCentral, pOldCentral.id, true, curYear);
            RevState.SetFedPolicies(pOldCentral, (int)FedStructurePolicy.Balanced, (int)FedDefensePolicy.Peaceful, (int)FedProtectoratePolicy.Constitutional);
        }

        public static bool JoinAsMember(Kingdom pCentral, Kingdom pJoiner, bool pEmitJoinLog = true)
        {
            if (pCentral == null || !pCentral.isAlive() || !RevState.IsFederation(pCentral)) return false;
            if (pJoiner == null || !pJoiner.isAlive() || pJoiner == pCentral || pCentral.isEnemy(pJoiner)) return false;
            if (Date.getCurrentYear() < RevState.GetFedRejoinBanUntil(pJoiner)) return false;

            if (DiplomacyOverhaul.Vassals.IsVassal(pJoiner))
                DiplomacyOverhaul.Vassals.Release(pJoiner);

            Alliance alliance = pCentral.getAlliance();
            if (alliance == null)
            {
                if (pJoiner.hasAlliance()) LeaveAllianceSafe(pJoiner);
                alliance = CreateAllianceSafe(pCentral, pJoiner);
            }
            else
            {
                if (!JoinAllianceSafe(alliance, pJoiner)) return false;
            }

            if (alliance == null) return false;

            long fedId = alliance.id;
            int curYear = Date.getCurrentYear();
            RevState.SetFedId(pCentral, fedId);
            RevState.SetFedCentral(pCentral, true); // 确保写入 Alliance.data
            RevState.SetFedSoloYears(pCentral, 0);

            int ps = RevState.GetFedStructure(pCentral);
            int pd = RevState.GetFedDefense(pCentral);
            int pp = RevState.GetFedProtectorate(pCentral);

            SetupFederationMember(pJoiner, fedId, false, curYear);
            RevState.SetFedPolicies(pCentral, ps, pd, pp);
            RevState.SetFedPolicies(pJoiner, ps, pd, pp);
            RevState.SetFedLockedMask(pJoiner, RevState.GetFedLockedMask(pCentral));
            RevState.SetFedPendingBill(pJoiner, RevState.GetFedPendingBill(pCentral));
            RevState.SetFedLastBill(pJoiner, RevState.GetFedLastBill(pCentral));
            RevState.SetFedLastElection(pJoiner, RevState.GetFedLastElection(pCentral));
            TransferProtectorates(pJoiner, pCentral);
            EnsureFederationAllianceName(alliance, pCentral);

            if (pEmitJoinLog)
            {
                Vector2 pos = pJoiner.capital != null ? pJoiner.capital.city_center : Vector2.zero;
                RevLogs.Emit(RevLogs.FedJoined, pos, pJoiner.king, pJoiner, pJoiner.name, pCentral.name);
            }
            return true;
        }

        static void SetupFederationMember(Kingdom pKingdom, long pFedId, bool pIsCentral, int pCurYear)
        {
            RevState.SetKind(pKingdom, RevRegimeKind.RepublicanFederation);
            RevState.SetStage(pKingdom, RevStage.None);
            RevState.SetFedId(pKingdom, pFedId);
            RevState.SetFedCentral(pKingdom, pIsCentral);
            RevState.SetFedTerms(pKingdom, pIsCentral ? 1 : 0);
            if (pIsCentral) RevState.SetFedLastDiet(pKingdom, pCurYear);
            RevState.SetFedSoloYears(pKingdom, 0);
            DiplomacyOverhaul.Government.SetForm(pKingdom, GovForm.Republic, false);
            RevTraits.SyncKingdomTraits(pKingdom);
        }

        public static void TransferProtectorates(Kingdom pFromLord, Kingdom pToLord)
        {
            if (pFromLord == null || pToLord == null || pFromLord == pToLord || !pToLord.isAlive()) return;
            List<Kingdom> vassals = DiplomacyOverhaul.Vassals.GetVassals(pFromLord);
            for (int i = 0; i < vassals.Count; i++)
            {
                Kingdom v = vassals[i];
                if (v == null || !v.isAlive() || v == pToLord || RevState.IsFederation(v)) continue;
                float integ = DiplomacyOverhaul.Integration.Get(v);
                DiplomacyOverhaul.Vassals.Release(v);
                if (!DiplomacyOverhaul.Vassals.IsVassal(pToLord) && !DiplomacyOverhaul.Vassals.HasVassals(v))
                {
                    DiplomacyOverhaul.Vassals.MakeVassal(pToLord, v, integ);
                }
            }
        }

        public static void YearlyAll()
        {
            if (!RevSafety.Active || World.world?.kingdoms == null) return;
            RevState.RefreshFedWarCache();

            // 0. 检查进行中的主动解放战争是否达到濒死强制停战改制阈值
            if (World.world?.wars != null)
            {
                var libWars = new List<War>();
                foreach (War w in World.world.wars)
                {
                    if (w != null && w.isAlive() && !w.hasEnded() && RevWars.IsLiberationWar(w))
                        libWars.Add(w);
                }
                for (int i = 0; i < libWars.Count; i++)
                    CounterRevolution.TryForceLiberationVictory(libWars[i]);
            }

            var fedKingdoms = new List<Kingdom>();
            foreach (Kingdom k in World.world.kingdoms)
            {
                if (k?.data != null && k.isAlive() && RevState.IsFederation(k))
                    fedKingdoms.Add(k);
            }
            if (fedKingdoms.Count == 0) return;

            // 1. 政体纯洁性与附庸冲突校验
            for (int i = 0; i < fedKingdoms.Count; i++)
            {
                Kingdom k = fedKingdoms[i];
                if (k == null || !k.isAlive() || !RevState.IsFederation(k)) continue;
                if (!CanBeFederationMember(k))
                    RemoveMemberFromFederation(k, true);
            }

            // 1b. 扫描底层原版 Alliance 成员表，清退混入的非共和/附庸并补录合法共和国
            var sweptAlliances = new HashSet<long>();
            for (int i = 0; i < fedKingdoms.Count; i++)
            {
                Kingdom k = fedKingdoms[i];
                if (k == null || !k.isAlive() || !RevState.IsFederation(k)) continue;
                Alliance a = k.getAlliance();
                if (a == null || !a.isAlive() || !sweptAlliances.Add(a.id)) continue;

                Kingdom fedCentral = FindCentralForAlliance(a) ?? k;
                var snapshot = new List<Kingdom>(a.kingdoms_list);
                for (int j = 0; j < snapshot.Count; j++)
                {
                    Kingdom m = snapshot[j];
                    if (m == null || !m.isAlive()) continue;
                    if (!CanBeFederationMember(m))
                    {
                        if (RevState.IsFederation(m))
                            RemoveMemberFromFederation(m, true);
                        else
                            LeaveAllianceSafe(m);
                    }
                    else if (!RevState.IsFederation(m))
                    {
                        if (JoinAsMember(fedCentral, m))
                            fedKingdoms.Add(m);
                    }
                }
            }

            // 2. 按联邦分组推进年度演进
            var visited = new HashSet<long>();
            int curYear = Date.getCurrentYear();

            for (int i = 0; i < fedKingdoms.Count; i++)
            {
                Kingdom k = fedKingdoms[i];
                if (k == null || !k.isAlive() || !RevState.IsFederation(k) || visited.Contains(k.id)) continue;

                List<Kingdom> members = GetFormalMembers(k);
                for (int j = 0; j < members.Count; j++) visited.Add(members[j].id);

                Alliance sharedAlliance = k.getAlliance();
                long fedId = sharedAlliance != null ? sharedAlliance.id : (RevState.GetFedId(k) >= 0 ? RevState.GetFedId(k) : k.id);

                Kingdom central = null;
                for (int j = 0; j < members.Count; j++)
                {
                    RevState.SetFedId(members[j], fedId);
                    if (RevState.IsFedCentral(members[j]))
                    {
                        if (central == null) central = members[j];
                        else
                        {
                            RevState.SetFedCentral(members[j], false);
                            RevTraits.SyncKingdomTraits(members[j]);
                        }
                    }
                }

                if (central == null && members.Count > 0)
                {
                    central = FederalDiet.ElectCentralBySeats(members, null, true);
                    if (central != null)
                    {
                        RevState.SetFedCentral(central, true);
                        RevState.SetFedTerms(central, 1);
                        RevState.SetFedLastDiet(central, curYear);
                        RevTraits.SyncKingdomTraits(central);
                        InvalidatePlotCache();
                        Vector2 cPos = central.capital != null ? central.capital.city_center : Vector2.zero;
                        RevLogs.Emit(RevLogs.FedElected, cPos, central.king, central, central.name, "—");
                    }
                }

                if (central == null) continue;

                SyncFederationStateFromCentral(central, members);

                List<Kingdom> protectorates = DiplomacyOverhaul.Vassals.GetVassals(central);

                // 3. 单邦解体逻辑统一（只看正式加盟邦数量 <= 1，杜绝“光杆中央+小保护领”单邦殖民永动机）：
                // 宽限期内尝试紧急提前升格达标保护领以挽救联邦；满 2 年仍仅剩 1 正式邦则强制解体并清理保护领
                if (members.Count <= 1)
                {
                    bool rescued = TryEmergencyElevateProtectorate(central, protectorates);
                    if (rescued)
                    {
                        RevState.SetFedSoloYears(central, 0);
                        members = GetFormalMembers(central);
                        protectorates = DiplomacyOverhaul.Vassals.GetVassals(central);
                    }
                    else
                    {
                        int solo = RevState.GetFedSoloYears(central) + 1;
                        RevState.SetFedSoloYears(central, solo);
                        if (solo >= 2)
                        {
                            DissolveFederation(central);
                        }
                        continue;
                    }
                }
                else
                {
                    RevState.SetFedSoloYears(central, 0);
                }

                if (central.hasAlliance()) EnsureFederationAllianceName(central.getAlliance(), central);

                TickProtectorates(central, protectorates);
                TryLaunchLiberationWar(central, members, curYear);

                FedPendingBill? pendingBill = FederalDiet.GetPendingBill(central);
                if (pendingBill.HasValue && curYear >= pendingBill.Value.voteYear)
                {
                    FederalDiet.VotePendingBillNow(central, members);
                }

                int lastDiet = RevState.GetFedLastDiet(central);
                if (lastDiet <= 0)
                {
                    RevState.SetFedLastDiet(central, curYear);
                    lastDiet = curYear;
                }
                bool inDecline = DiplomacyOverhaul.Cycle.Get(central) == CyclePhase.Decline;
                int elapsed = curYear - lastDiet;
                if (elapsed >= DietIntervalYears || (inDecline && elapsed >= 6 && members.Count >= 2))
                {
                    RunFederalDiet(central, false);
                }
            }
        }

        /// <summary>
        /// 联邦濒临单邦解体时的紧急提前升格检定：若有已共和化且高整合度的保护领，直接升格为第 2 个正式加盟邦以挽救联邦。
        /// </summary>
        static bool TryEmergencyElevateProtectorate(Kingdom pCentral, List<Kingdom> pProtectorates)
        {
            if (pCentral == null || pProtectorates == null || pProtectorates.Count == 0) return false;
            float elevReq = FederalDiet.GetProtectorateElevateThreshold(
                RevState.GetFedProtectorate(pCentral),
                RevState.GetFedDefense(pCentral),
                RevState.GetFedStructure(pCentral)) - 10f;

            for (int i = 0; i < pProtectorates.Count; i++)
            {
                Kingdom v = pProtectorates[i];
                if (v == null || !v.isAlive() || RevState.IsRevolutionary(v)) continue;
                if (!DiplomacyOverhaul.Government.IsRepublic(v)) continue;
                if (DiplomacyOverhaul.Integration.Get(v) >= elevReq && GetOpinion(v, pCentral) >= 20)
                {
                    if (JoinAsMember(pCentral, v, false))
                    {
                        Vector2 pos = v.capital != null ? v.capital.city_center : Vector2.zero;
                        RevLogs.Emit(RevLogs.FedProtectorateElevated, pos, v.king, v, v.name, pCentral.name);
                        return true;
                    }
                }
            }
            return false;
        }

        const int LiberationWarCooldownYears = 12;

        static void TryLaunchLiberationWar(Kingdom pCentral, List<Kingdom> pMembers, int pCurYear)
        {
            if (pCentral == null || !pCentral.isAlive() || pMembers == null || pMembers.Count == 0) return;
            if (RevState.GetFedDefense(pCentral) != (int)FedDefensePolicy.Expansionist) return;
            if (pCurYear - RevState.GetFedLastLibWar(pCentral) < LiberationWarCooldownYears) return;

            // 放宽“全体成员和平”死锁：要求中央邦和平 + 至少 70% 正式加盟邦和平（且无全面战争）
            if (RevState.IsAtWar(pCentral)) return;
            int aliveMembers = 0;
            int peacefulMembers = 0;
            for (int i = 0; i < pMembers.Count; i++)
            {
                Kingdom m = pMembers[i];
                if (m == null || !m.isAlive()) continue;
                aliveMembers++;
                if (!RevState.IsAtWar(m))
                {
                    peacefulMembers++;
                }
                else
                {
                    foreach (War w in m.getWars())
                    {
                        if (w != null && !w.hasEnded() && w.isTotalWar()) return;
                    }
                }
            }
            if (aliveMembers == 0 || (peacefulMembers / (float)aliveMembers) < 0.70f) return;

            int readyThreshold = Mathf.Max(16, pCentral.countCities() * 8);
            if (pCentral.countTotalWarriors() < readyThreshold) return;
            if (World.world?.kingdoms == null) return;

            var memberIds = new HashSet<long>();
            for (int i = 0; i < pMembers.Count; i++)
                if (pMembers[i] != null) memberIds.Add(pMembers[i].id);

            Vector2 origin = pCentral.capital != null ? pCentral.capital.city_center : Vector2.zero;
            Kingdom bestTarget = null;
            float bestDist2 = float.MaxValue;

            foreach (Kingdom other in World.world.kingdoms)
            {
                if (other == null || !other.isAlive() || !other.isCiv() || other == pCentral) continue;
                if (!CounterRevolution.IsOldRegime(other)) continue;

                // 严格过滤目标：排除自家保护领、任何联邦成员附庸，以及宗主非旧政体（如友邦普通共和国附庸）的目标
                Kingdom overlord = DiplomacyOverhaul.Vassals.GetOverlord(other);
                if (overlord != null)
                {
                    if (memberIds.Contains(overlord.id) || RevState.IsFederation(overlord)) continue;
                    if (!CounterRevolution.IsOldRegime(overlord)) continue;
                }

                if (other.capital == null) continue;
                if (Mathf.Min(GetOpinion(pCentral, other), GetOpinion(other, pCentral)) >= 10) continue;

                float d2 = Vector2.SqrMagnitude(other.capital.city_center - origin);
                if (d2 < bestDist2)
                {
                    bestDist2 = d2;
                    bestTarget = other;
                }
            }

            if (bestTarget == null) return;
            if (!Randy.randomChance(0.40f)) return;

            War war = RevWars.StartLiberationWar(pCentral, pMembers, bestTarget);
            if (war != null)
            {
                RevState.SetFedLastLibWar(pCentral, pCurYear);
                RevLogs.Emit(RevLogs.FedLiberationWar, origin, pCentral.king, pCentral, pCentral.name, bestTarget.name);
            }
        }

        static void TickProtectorates(Kingdom pCentral, List<Kingdom> pProtectorates)
        {
            for (int i = 0; i < pProtectorates.Count; i++)
            {
                Kingdom v = pProtectorates[i];
                if (v == null || !v.isAlive() || RevState.IsRevolutionary(v)) continue;

                float integ = DiplomacyOverhaul.Integration.Get(v);
                int op = GetOpinion(v, pCentral);

                float reformReq = FederalDiet.GetProtectorateReformThreshold(RevState.GetFedProtectorate(pCentral), RevState.GetFedDefense(pCentral));
                float reformChance = FederalDiet.GetProtectorateReformChance(RevState.GetFedProtectorate(pCentral), RevState.GetFedStructure(pCentral));
                if (!DiplomacyOverhaul.Government.IsRepublic(v) && integ >= reformReq && op >= 20)
                {
                    if (Randy.randomChance(reformChance))
                    {
                        DiplomacyOverhaul.Government.SetForm(v, GovForm.Republic, false);
                        Vector2 pos = v.capital != null ? v.capital.city_center : Vector2.zero;
                        RevLogs.Emit(RevLogs.FedProtectorateReformed, pos, v.king, pCentral, v.name, pCentral.name);
                    }
                }
            }
        }

        public static bool RunFederalDiet(Kingdom pAnyMember, bool pFromPlot)
        {
            if (pAnyMember == null || !pAnyMember.isAlive() || !RevState.IsFederation(pAnyMember)) return false;

            Kingdom oldCentral = FindCentralFor(pAnyMember);
            if (oldCentral == null) return false;

            int curYear = Date.getCurrentYear();
            RevState.SetFedLastDiet(oldCentral, curYear);

            // 议题一：升格达标的共和自治保护领为正式平等加盟邦
            List<Kingdom> protectorates = DiplomacyOverhaul.Vassals.GetVassals(oldCentral);
            for (int i = 0; i < protectorates.Count; i++)
            {
                Kingdom v = protectorates[i];
                if (v == null || !v.isAlive() || RevState.IsRevolutionary(v)) continue;
                if (!DiplomacyOverhaul.Government.IsRepublic(v)) continue;

                float integ = DiplomacyOverhaul.Integration.Get(v);
                int op = GetOpinion(v, oldCentral);
                float elevReq = FederalDiet.GetProtectorateElevateThreshold(
                    RevState.GetFedProtectorate(oldCentral),
                    RevState.GetFedDefense(oldCentral),
                    RevState.GetFedStructure(oldCentral));
                if (integ >= elevReq && op >= 25)
                {
                    if (JoinAsMember(oldCentral, v, false))
                    {
                        Vector2 pos = v.capital != null ? v.capital.city_center : Vector2.zero;
                        RevLogs.Emit(RevLogs.FedProtectorateElevated, pos, v.king, v, v.name, oldCentral.name);
                    }
                }
            }

            // 议题二：全体正式加盟邦按联邦席位表决联邦宪章法案
            List<Kingdom> members = GetFormalMembers(oldCentral);
            if (members.Count < 2) return true;
            if (FederalDiet.GetPendingBill(oldCentral).HasValue)
                FederalDiet.VotePendingBillNow(oldCentral, members);
            else
                FederalDiet.RunAutoCharterBill(oldCentral, members);

            // 议题三：全体正式加盟邦按联邦席位真投票选举新一届「联邦中央邦」
            Kingdom winner = FederalDiet.ElectCentralBySeats(members, oldCentral, true);
            if (winner == null) return false;

            if (winner == oldCentral)
            {
                RevState.SetFedTerms(oldCentral, RevState.GetFedTerms(oldCentral) + 1);
                RevState.SetFedLastDiet(oldCentral, curYear);
                return true;
            }

            RevState.SetFedCentral(oldCentral, false);
            RevState.SetFedTerms(oldCentral, 0);
            RevTraits.SyncKingdomTraits(oldCentral);

            RevState.SetFedCentral(winner, true);
            RevState.SetFedTerms(winner, 1);
            RevState.SetFedLastDiet(winner, curYear);
            RevTraits.SyncKingdomTraits(winner);

            TransferProtectorates(oldCentral, winner);

            Vector2 wPos = winner.capital != null ? winner.capital.city_center : Vector2.zero;
            InvalidatePlotCache();
            RevLogs.Emit(RevLogs.FedElected, wPos, winner.king, winner, winner.name, oldCentral.name);
            return true;
        }

        public static bool IsFederationAlliance(Alliance pAlliance)
        {
            if (pAlliance == null || !pAlliance.isAlive() || pAlliance.kingdoms_list == null) return false;
            if (RevState.GetAllianceFedCentralId(pAlliance) >= 0) return true;
            List<Kingdom> list = pAlliance.kingdoms_list;
            for (int i = 0; i < list.Count; i++)
            {
                Kingdom k = list[i];
                if (k != null && k.isAlive() && RevState.IsFederation(k))
                    return true;
            }
            return false;
        }

        public static Kingdom FindCentralForAlliance(Alliance pAlliance)
        {
            if (pAlliance == null || !pAlliance.isAlive() || pAlliance.kingdoms_list == null) return null;
            long authCentralId = RevState.GetAllianceFedCentralId(pAlliance);
            Kingdom fallback = null;
            List<Kingdom> list = pAlliance.kingdoms_list;
            for (int i = 0; i < list.Count; i++)
            {
                Kingdom k = list[i];
                if (k == null || !k.isAlive() || !RevState.IsFederation(k)) continue;
                if (authCentralId >= 0 && k.id == authCentralId) return k;
                if (RevState.IsFedCentral(k)) return k;
                if (fallback == null) fallback = k;
            }
            return fallback;
        }

        static readonly string[] GenericAllianceSuffixes =
        {
            "共和联邦", "共和聯邦", "Republican Federation",
            "联盟", "聯盟", "同盟", "邦联", "邦聯", "协约", "協約",
            "Alliance", "Pact", "Coalition", "Union", "League"
        };

        public static string FormatFederationName(string pRawName, Kingdom pCentral = null)
        {
            string suffix = LM.Get("rev_suffix_federation");
            if (string.IsNullOrEmpty(suffix) || suffix == "rev_suffix_federation") suffix = "共和联邦";
            string raw = (pRawName ?? "").Trim();
            if (raw.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return raw;

            string stem = raw;
            for (int i = 0; i < GenericAllianceSuffixes.Length; i++)
            {
                string s = GenericAllianceSuffixes[i];
                if (stem.EndsWith(s, StringComparison.OrdinalIgnoreCase))
                {
                    stem = stem.Substring(0, stem.Length - s.Length).Trim();
                    break;
                }
            }
            if (string.IsNullOrEmpty(stem) && pCentral != null) stem = pCentral.name?.Trim() ?? "";
            if (string.IsNullOrEmpty(stem)) return suffix;

            bool needsSpace = suffix.Length > 0 && suffix[0] < 128 && stem[stem.Length - 1] < 128;
            return needsSpace ? $"{stem} {suffix}" : $"{stem}{suffix}";
        }

        public static void EnsureFederationAllianceName(Alliance pAlliance, Kingdom pCentral = null)
        {
            if (pAlliance?.data == null) return;
            string formatted = FormatFederationName(pAlliance.data.name, pCentral);
            if (!string.IsNullOrEmpty(formatted) && pAlliance.data.name != formatted)
                pAlliance.data.name = formatted;
        }

        public static string FormatLeagueDisplayName(Kingdom pCentral)
        {
            if (pCentral == null) return "";
            string suffix = LM.Get("rev_suffix_league");
            if (string.IsNullOrEmpty(suffix) || suffix == "rev_suffix_league") suffix = "革命联盟";
            string baseName = (pCentral.name ?? "").Trim();
            if (baseName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return baseName;
            bool needsSpace = suffix.Length > 0 && suffix[0] < 128 && baseName.Length > 0 && baseName[baseName.Length - 1] < 128;
            return needsSpace ? $"{baseName} {suffix}" : $"{baseName}{suffix}";
        }

        public static bool SecedeMember(Kingdom pMember)
        {
            if (pMember == null || !pMember.isAlive() || !RevState.IsFederation(pMember)) return false;
            if (RevState.IsAtWar(pMember) || IsFederationAtWar(pMember)) return false;
            RemoveMemberFromFederation(pMember, true);
            Vector2 pos = pMember.capital != null ? pMember.capital.city_center : Vector2.zero;
            RevLogs.Emit(RevLogs.FedSeceded, pos, pMember.king, pMember, pMember.name);
            return true;
        }

        /// <summary>
        /// 统一 OnCentralRemoved 事务：将指定国家移出共和联邦（用于退盟、政体脱轨、爆发大革命、战败强制中立化或灭国前拦截）。
        /// 若移出者为中央邦且仍有剩余正式加盟邦，先在同帧紧急补选新中央邦并无损移交所有保护领，再清理原中央邦状态，
        /// 杜绝权力真空与联邦保护领被误释放。
        /// </summary>
        public static void RemoveMemberFromFederation(Kingdom pKingdom, bool pLeaveAlliance)
        {
            if (pKingdom == null) return;
            bool wasCentral = RevState.IsFedCentral(pKingdom);
            List<Kingdom> peers = GetFormalMembers(pKingdom);
            peers.Remove(pKingdom);

            // 事务第一步：若原为中央邦且存在剩余正式加盟邦，先推举新中央邦并无损移交全部保护领
            if (wasCentral && peers.Count > 0)
            {
                Kingdom nextCentral = FederalDiet.ElectCentralBySeats(peers, null, true);
                if (nextCentral != null)
                {
                    RevState.SetFedCentral(nextCentral, true);
                    RevState.SetFedTerms(nextCentral, 1);
                    RevState.SetFedLastDiet(nextCentral, Date.getCurrentYear());
                    RevTraits.SyncKingdomTraits(nextCentral);
                    TransferProtectorates(pKingdom, nextCentral);
                    SyncFederationStateFromCentral(nextCentral, peers);
                    if (nextCentral.hasAlliance())
                        EnsureFederationAllianceName(nextCentral.getAlliance(), nextCentral);

                    Vector2 pos = nextCentral.capital != null ? nextCentral.capital.city_center : Vector2.zero;
                    RevLogs.Emit(RevLogs.FedElected, pos, nextCentral.king, nextCentral, nextCentral.name, pKingdom.name);
                }
            }
            else if (wasCentral && peers.Count == 0 && pKingdom.hasAlliance())
            {
                RevState.ClearAllianceFederationData(pKingdom.getAlliance());
            }

            // 事务第二步：清理离盟者的联邦身份与联盟归属
            RevState.ClearFederation(pKingdom);
            RevTraits.StripFederationTraits(pKingdom);
            if (pLeaveAlliance && pKingdom.hasAlliance())
                LeaveAllianceSafe(pKingdom);
            if (pKingdom.isAlive())
                RevTraits.SyncKingdomTraits(pKingdom);
            InvalidatePlotCache();
        }

        static void SyncFederationStateFromCentral(Kingdom pCentral, List<Kingdom> pMembers)
        {
            if (pCentral == null || pMembers == null || pMembers.Count == 0) return;
            int s = RevState.GetFedStructure(pCentral);
            int d = RevState.GetFedDefense(pCentral);
            int p = RevState.GetFedProtectorate(pCentral);
            int mask = RevState.GetFedLockedMask(pCentral);
            string pending = RevState.GetFedPendingBill(pCentral);
            string lastBill = RevState.GetFedLastBill(pCentral);
            string lastElec = RevState.GetFedLastElection(pCentral);

            // 写入 Alliance.data 权威源并同步各邦热路径缓存
            RevState.SetFedPolicies(pCentral, s, d, p);
            RevState.SetFedLockedMask(pCentral, mask);
            RevState.SetFedPendingBill(pCentral, pending);
            RevState.SetFedLastBill(pCentral, lastBill);
            RevState.SetFedLastElection(pCentral, lastElec);

            for (int i = 0; i < pMembers.Count; i++)
            {
                Kingdom m = pMembers[i];
                if (m == null || !m.isAlive() || m == pCentral) continue;
                RevState.SetFedPolicies(m, s, d, p);
            }
        }

        /// <summary>
        /// 联邦解体：按保护领政策清理残留保护领（宽容自治下和平释放，其余降级为常规附庸并剥离联邦痕迹），
        /// 清空 Alliance.data 联邦全局键，退回普通共和国。
        /// </summary>
        static void DissolveFederation(Kingdom pLastMember)
        {
            if (pLastMember == null) return;

            int protPolicy = RevState.GetFedProtectorate(pLastMember);
            List<Kingdom> protectorates = DiplomacyOverhaul.Vassals.GetVassals(pLastMember);
            if (protectorates != null && protectorates.Count > 0)
            {
                for (int i = 0; i < protectorates.Count; i++)
                {
                    Kingdom v = protectorates[i];
                    if (v == null || !v.isAlive()) continue;
                    RevTraits.StripLeakedTraits(v);
                    if (protPolicy == (int)FedProtectoratePolicy.Autonomy)
                        DiplomacyOverhaul.Vassals.Release(v);
                }
            }

            if (pLastMember.hasAlliance())
            {
                RevState.ClearAllianceFederationData(pLastMember.getAlliance());
                LeaveAllianceSafe(pLastMember);
            }

            RevState.ClearFederation(pLastMember);
            RevTraits.StripFederationTraits(pLastMember);
            DiplomacyOverhaul.Government.SetForm(pLastMember, GovForm.Republic, false);
            RevTraits.SyncKingdomTraits(pLastMember);

            Vector2 pos = pLastMember.capital != null ? pLastMember.capital.city_center : Vector2.zero;
            InvalidatePlotCache();
            RevLogs.Emit(RevLogs.FedDissolved, pos, pLastMember.king, pLastMember, pLastMember.name);
        }

        static void EnsurePlotCacheYear()
        {
            int y = Date.getCurrentYear();
            if (_plotCacheYear != y)
            {
                _plotCacheYear = y;
                _formPartnerCache.Clear();
                _joinCentralCache.Clear();
            }
        }

        static bool CanJoinTargetPeacefully(Kingdom pJoiner, Kingdom pCentral)
        {
            if (pJoiner == null || pCentral == null || !pCentral.isAlive() || !RevState.IsFedCentral(pCentral)) return false;
            if (pJoiner.isEnemy(pCentral) || IsFederationAtWar(pCentral)) return false;
            List<Kingdom> members = GetFormalMembers(pCentral);
            for (int i = 0; i < members.Count; i++)
            {
                if (members[i] != null && members[i].isAlive() && pJoiner.isEnemy(members[i]))
                    return false;
            }
            return true;
        }

        public static Kingdom FindFormPartner(Kingdom pInitiator)
        {
            if (!IsEligibleOrdinaryRepublic(pInitiator) || RevState.IsAtWar(pInitiator) || World.world?.kingdoms == null) return null;
            EnsurePlotCacheYear();
            if (_formPartnerCache.TryGetValue(pInitiator.id, out long cachedId))
            {
                if (cachedId < 0) return null;
                Kingdom ck = World.world.kingdoms.get(cachedId);
                if (ck != null && ck != pInitiator && IsEligibleOrdinaryRepublic(ck) && !pInitiator.isEnemy(ck) && !RevState.IsAtWar(ck))
                    return ck;
            }
            Kingdom best = null;
            int bestOp = MinFormOpinion - 1;
            foreach (Kingdom k in World.world.kingdoms)
            {
                if (k == pInitiator || !IsEligibleOrdinaryRepublic(k)) continue;
                if (pInitiator.isEnemy(k) || RevState.IsAtWar(k)) continue;
                int op = GetOpinion(pInitiator, k);
                if (op > bestOp)
                {
                    bestOp = op;
                    best = k;
                }
            }
            _formPartnerCache[pInitiator.id] = best != null ? best.id : -1L;
            return best;
        }

        public static Kingdom FindJoinTargetCentral(Kingdom pJoiner)
        {
            if (!IsEligibleOrdinaryRepublic(pJoiner) || RevState.IsAtWar(pJoiner) || World.world?.kingdoms == null) return null;
            EnsurePlotCacheYear();
            if (_joinCentralCache.TryGetValue(pJoiner.id, out long cachedId))
            {
                if (cachedId < 0) return null;
                Kingdom ck = World.world.kingdoms.get(cachedId);
                if (CanJoinTargetPeacefully(pJoiner, ck))
                    return ck;
            }
            Kingdom best = null;
            int bestOp = MinJoinOpinion - 1;
            foreach (Kingdom k in World.world.kingdoms)
            {
                if (!CanJoinTargetPeacefully(pJoiner, k)) continue;
                int op = GetOpinion(pJoiner, k);
                if (op > bestOp)
                {
                    bestOp = op;
                    best = k;
                }
            }
            _joinCentralCache[pJoiner.id] = best != null ? best.id : -1L;
            return best;
        }
    }
}
