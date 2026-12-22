using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace DiplomacyOverhaul.Revolution
{
    public enum RevRegimeKind
    {
        None = 0,
        RevolutionaryRepublic = 1,
        RevolutionaryLeagueCentral = 2,
        RevolutionaryLeagueMember = 3,
        RepublicanFederation = 4
    }

    public enum RevStage
    {
        None = 0,
        Start = 1,
        Climax = 2,
        Ebb = 3,
        Failure = 4
    }

    /// <summary>
    /// 供 Actor.updateStats 等高频热路径单次查表使用的不可变值类型快照（零装箱、线程安全）。
    /// </summary>
    public struct RevKingdomFastState
    {
        public bool IsRev;
        public RevStage RevStage;
        public bool IsFed;
        public bool IsFedCentral;
        public int FedStructure;
        public int FedDefense;
        public bool FedAtWar;
    }

    /// <summary>
    /// 持久化与线程安全内存缓存层：
    /// - 革命单国状态写入 Kingdom.data / City.data / War.data；
    /// - 共和联邦全局状态以 Alliance.data 为单一权威数据源（兼容旧存档从 Kingdom.data 惰性迁移）；
    /// - 热路径使用单表 ConcurrentDictionary&lt;long, RevKingdomFastState&gt; 与领袖索引，实现零分配、单次哈希查表。
    /// </summary>
    public static class RevState
    {
        const string KeyKind = "rev_kind";
        const string KeyStage = "rev_stage";
        const string KeyLeaderId = "rev_leader_id";
        const string KeyStartYear = "rev_start_year";
        const string KeyFormerForm = "rev_former_form";
        const string KeyFormerClanId = "rev_former_clan_id";
        const string KeyFeudalRootId = "rev_feudal_root_id";
        const string KeyExiledNobles = "rev_exiled_nobles";
        const string KeyTruceUntilYear = "rev_truce_until";
        const string KeyLeagueCentralId = "rev_league_central";
        const string KeyLeagueReviewYear = "rev_league_review_yr";
        const string KeyProgress = "rev_progress";
        const string KeyZeal = "rev_zeal";
        const string KeyLastYearCities = "rev_last_cities";
        const string KeySplitCapturedYear = "rev_split_cap_yr";
        const string KeyCommittee = "rev_city_committee";

        // 战争开始时的参战国城市、兵力与年度已预支热情度快照（战后统一清理，防止存档体积膨胀）
        const string KeyWarStartCitiesPrefix = "rev_wsc_";
        const string KeyWarStartWarriorsPrefix = "rev_wsw_";
        const string KeyWarAdvancedZealPrefix = "rev_wadv_";

        // 共和联邦单国字段（存于 Kingdom.data）
        const string KeyFedId = "rev_fed_id";
        const string KeyFedCentral = "rev_fed_central";
        const string KeyFedTerms = "rev_fed_terms";
        const string KeyFedRejoinBanUntil = "rev_fed_rejoin_ban_until";
        const string KeyLibGraceUntil = "rev_lib_grace_until";
        const string KeyLibGraceFed = "rev_lib_grace_fed";

        // 共和联邦全局字段（优先存于 Alliance.data，兼容旧存档并镜像至 solo 期中央邦）
        const string KeyFedCentralId = "rev_fed_central_id";
        const string KeyFedLastDiet = "rev_fed_last_diet";
        const string KeyFedSoloYears = "rev_fed_solo_years";
        const string KeyFedLastLibWar = "rev_fed_last_lib_war";
        const string KeyFedStructure = "rev_fed_pol_struct";
        const string KeyFedDefense = "rev_fed_pol_def";
        const string KeyFedProtectorate = "rev_fed_pol_prot";
        const string KeyFedLastBill = "rev_fed_last_bill";
        const string KeyFedPendingBill = "rev_fed_pending_bill";
        const string KeyFedLockedMask = "rev_fed_locked_mask";
        const string KeyFedLastElection = "rev_fed_last_elec";

        // 热路径单表值类型缓存（供 Actor.updateStats 无锁单次查表）
        static readonly ConcurrentDictionary<long, RevKingdomFastState> _fastStates = new ConcurrentDictionary<long, RevKingdomFastState>();
        static readonly ConcurrentDictionary<long, long> _leaderToKingdom = new ConcurrentDictionary<long, long>();
        static readonly HashSet<long> _pendingAssassinationIds = new HashSet<long>();
        static volatile bool _cacheDirty = true;

        /// <summary>
        /// 重入保护标志：在复辟处决或低潮刺杀内部主动击杀领袖时，临时屏蔽 Actor.die 回调，避免二次触发。
        /// </summary>
        public static bool SuppressLeaderDeathHook;

        /// <summary>
        /// 和谈结算保护标志：当由自定义 PeaceTalks.Settle 或濒死解放直接处理完战争结果时，避免 endWar 前缀重复结算。
        /// </summary>
        public static bool SuppressEndWarHook;

        public static void ResetSession()
        {
            _fastStates.Clear();
            _leaderToKingdom.Clear();
            _pendingAssassinationIds.Clear();
            _cacheDirty = true;
            SuppressLeaderDeathHook = false;
            SuppressEndWarHook = false;
        }

        public static void EnsureCache()
        {
            if (!_cacheDirty) return;
            RebuildCache();
        }

        public static void RebuildCache()
        {
            _fastStates.Clear();
            _leaderToKingdom.Clear();
            _cacheDirty = false;

            if (World.world?.kingdoms == null) return;
            foreach (Kingdom k in World.world.kingdoms)
            {
                if (k?.data == null || !k.isAlive()) continue;
                RefreshKingdomFastState(k);
            }
        }

        static void RefreshKingdomFastState(Kingdom pKingdom)
        {
            if (pKingdom?.data == null) return;
            RevRegimeKind kind = GetKind(pKingdom);
            if (IsRevolutionaryKind(kind))
            {
                _fastStates[pKingdom.id] = new RevKingdomFastState
                {
                    IsRev = true,
                    RevStage = GetStage(pKingdom)
                };
                long lid = GetLeaderId(pKingdom);
                if (lid >= 0) _leaderToKingdom[lid] = pKingdom.id;
            }
            else if (kind == RevRegimeKind.RepublicanFederation)
            {
                bool isCentral = ReadFedCentralRaw(pKingdom);
                int ps = GetFedStructure(pKingdom);
                int pd = GetFedDefense(pKingdom);
                bool atWar = World.world?.wars != null && World.world.wars.hasWars(pKingdom);
                _fastStates[pKingdom.id] = new RevKingdomFastState
                {
                    IsFed = true,
                    IsFedCentral = isCentral,
                    FedStructure = ps,
                    FedDefense = pd,
                    FedAtWar = atWar
                };
            }
            else
            {
                _fastStates.TryRemove(pKingdom.id, out _);
            }
        }

        public static bool IsRevolutionaryKind(RevRegimeKind pKind) =>
            pKind == RevRegimeKind.RevolutionaryRepublic ||
            pKind == RevRegimeKind.RevolutionaryLeagueCentral ||
            pKind == RevRegimeKind.RevolutionaryLeagueMember;

        public static bool IsLeagueMember(Kingdom pKingdom) =>
            pKingdom != null && GetKind(pKingdom) == RevRegimeKind.RevolutionaryLeagueMember;

        public static bool IsLeagueCentral(Kingdom pKingdom) =>
            pKingdom != null && GetKind(pKingdom) == RevRegimeKind.RevolutionaryLeagueCentral;

        /// <summary>
        /// 严格线程安全、零分配单次查表接口（供并行 Actor.updateStats 调用，不触碰 Kingdom.data）。
        /// </summary>
        public static bool TryGetFastState(long pKingdomId, out RevKingdomFastState pState)
        {
            if (pKingdomId >= 0) return _fastStates.TryGetValue(pKingdomId, out pState);
            pState = default;
            return false;
        }

        public static bool IsRevolutionaryFast(long pKingdomId) =>
            pKingdomId >= 0 && _fastStates.TryGetValue(pKingdomId, out RevKingdomFastState s) && s.IsRev;

        public static int GetFedDefenseFast(long pKingdomId) =>
            pKingdomId >= 0 && _fastStates.TryGetValue(pKingdomId, out RevKingdomFastState s) && s.IsFed ? s.FedDefense : 0;

        public static bool IsFedAtWarFast(long pKingdomId) =>
            pKingdomId >= 0 && _fastStates.TryGetValue(pKingdomId, out RevKingdomFastState s) && s.IsFed && s.FedAtWar;

        /// <summary>Actor.die 极速前置过滤：无追踪领袖或非领袖死亡在 O(1) 内直接跳过。</summary>
        public static bool IsTrackedLeaderFast(long pActorId) =>
            pActorId >= 0 && !_leaderToKingdom.IsEmpty && _leaderToKingdom.ContainsKey(pActorId);

        public static void MarkAssassinating(long pActorId)
        {
            if (pActorId >= 0) _pendingAssassinationIds.Add(pActorId);
        }

        public static bool ConsumeAssassinating(long pActorId) =>
            pActorId >= 0 && _pendingAssassinationIds.Remove(pActorId);

        /// <summary>安全检测王国当前是否处于战争状态（兼容 WorldBox 全版本）。</summary>
        public static bool IsAtWar(Kingdom pKingdom) =>
            pKingdom != null && pKingdom.isAlive() && World.world?.wars != null && World.world.wars.hasWars(pKingdom);

        public static void RefreshFedWarCache()
        {
            if (World.world?.kingdoms == null || World.world?.wars == null) return;
            foreach (Kingdom k in World.world.kingdoms)
            {
                if (k == null || !k.isAlive()) continue;
                if (_fastStates.TryGetValue(k.id, out RevKingdomFastState s) && s.IsFed)
                {
                    bool atWar = World.world.wars.hasWars(k);
                    if (s.FedAtWar != atWar)
                    {
                        s.FedAtWar = atWar;
                        _fastStates[k.id] = s;
                    }
                }
            }
        }

        public static bool IsRevolutionary(Kingdom pKingdom)
        {
            if (pKingdom?.data == null) return false;
            if (_fastStates.TryGetValue(pKingdom.id, out RevKingdomFastState s)) return s.IsRev;
            RevRegimeKind kind = GetKind(pKingdom);
            if (IsRevolutionaryKind(kind))
            {
                RefreshKingdomFastState(pKingdom);
                return true;
            }
            return false;
        }

        public static bool IsFederation(Kingdom pKingdom)
        {
            if (pKingdom?.data == null) return false;
            if (_fastStates.TryGetValue(pKingdom.id, out RevKingdomFastState s)) return s.IsFed;
            if (GetKind(pKingdom) == RevRegimeKind.RepublicanFederation)
            {
                RefreshKingdomFastState(pKingdom);
                return true;
            }
            return false;
        }

        // --- Alliance.data 单一数据源读写辅助（带旧存档 Kingdom.data 惰性迁移） ---

        static BaseSystemData GetFedAllianceData(Kingdom pKingdom)
        {
            Alliance a = pKingdom?.getAlliance();
            return (a != null && a.isAlive()) ? a.data : null;
        }

        static int GetFedGlobalInt(Kingdom pKingdom, string pKey, int pDefault)
        {
            if (pKingdom?.data == null) return pDefault;
            BaseSystemData ad = GetFedAllianceData(pKingdom);
            if (ad != null && ad.custom_data_int != null && ad.custom_data_int.TryGetValue(pKey, out int av))
                return av;
            pKingdom.data.get(pKey, out int kv, pDefault);
            if (ad != null && pKingdom.data.custom_data_int != null && pKingdom.data.custom_data_int.dict.ContainsKey(pKey))
                ad.set(pKey, kv);
            return kv;
        }

        static void SetFedGlobalInt(Kingdom pKingdom, string pKey, int pValue)
        {
            if (pKingdom?.data == null) return;
            BaseSystemData ad = GetFedAllianceData(pKingdom);
            if (ad != null) ad.set(pKey, pValue);
            pKingdom.data.set(pKey, pValue);
        }

        static string GetFedGlobalString(Kingdom pKingdom, string pKey, string pDefault = "")
        {
            if (pKingdom?.data == null) return pDefault;
            BaseSystemData ad = GetFedAllianceData(pKingdom);
            if (ad != null && ad.custom_data_string != null && ad.custom_data_string.TryGetValue(pKey, out string av))
                return av ?? pDefault;
            pKingdom.data.get(pKey, out string kv, pDefault);
            if (ad != null && !string.IsNullOrEmpty(kv))
                ad.set(pKey, kv);
            return kv ?? pDefault;
        }

        static void SetFedGlobalString(Kingdom pKingdom, string pKey, string pValue)
        {
            if (pKingdom?.data == null) return;
            string v = pValue ?? "";
            BaseSystemData ad = GetFedAllianceData(pKingdom);
            if (ad != null) ad.set(pKey, v);
            pKingdom.data.set(pKey, v);
        }

        static bool ReadFedCentralRaw(Kingdom pKingdom)
        {
            if (pKingdom?.data == null) return false;
            BaseSystemData ad = GetFedAllianceData(pKingdom);
            if (ad != null && ad.custom_data_string != null && ad.custom_data_string.TryGetValue(KeyFedCentralId, out string cidRaw) &&
                long.TryParse(cidRaw, out long cid) && cid >= 0)
            {
                return cid == pKingdom.id;
            }
            pKingdom.data.get(KeyFedCentral, out int v, 0);
            if (v == 1 && ad != null)
                ad.set(KeyFedCentralId, pKingdom.id.ToString(CultureInfo.InvariantCulture));
            return v == 1;
        }

        public static bool IsFedCentral(Kingdom pKingdom)
        {
            if (pKingdom?.data == null) return false;
            if (_fastStates.TryGetValue(pKingdom.id, out RevKingdomFastState s) && s.IsFed)
                return s.IsFedCentral;
            if (!IsFederation(pKingdom)) return false;
            return ReadFedCentralRaw(pKingdom);
        }

        public static void SetFedCentral(Kingdom pKingdom, bool pIsCentral)
        {
            if (pKingdom?.data == null) return;
            pKingdom.data.set(KeyFedCentral, pIsCentral ? 1 : 0);
            BaseSystemData ad = GetFedAllianceData(pKingdom);
            if (ad != null)
            {
                if (pIsCentral)
                    ad.set(KeyFedCentralId, pKingdom.id.ToString(CultureInfo.InvariantCulture));
                else if (ad.custom_data_string != null && ad.custom_data_string.TryGetValue(KeyFedCentralId, out string cur) &&
                         long.TryParse(cur, out long curId) && curId == pKingdom.id)
                    ad.set(KeyFedCentralId, "");
            }
            if (_fastStates.TryGetValue(pKingdom.id, out RevKingdomFastState s) && s.IsFed)
            {
                s.IsFedCentral = pIsCentral;
                _fastStates[pKingdom.id] = s;
            }
        }

        public static long GetAllianceFedCentralId(Alliance pAlliance)
        {
            if (pAlliance?.data == null) return -1;
            pAlliance.data.get(KeyFedCentralId, out string raw, "");
            return long.TryParse(raw, out long id) ? id : -1;
        }

        public static void ClearAllianceFederationData(Alliance pAlliance)
        {
            if (pAlliance?.data == null) return;
            pAlliance.data.removeString(KeyFedCentralId);
            pAlliance.data.removeInt(KeyFedStructure);
            pAlliance.data.removeInt(KeyFedDefense);
            pAlliance.data.removeInt(KeyFedProtectorate);
            pAlliance.data.removeInt(KeyFedLockedMask);
            pAlliance.data.removeString(KeyFedPendingBill);
            pAlliance.data.removeString(KeyFedLastBill);
            pAlliance.data.removeString(KeyFedLastElection);
            pAlliance.data.removeInt(KeyFedLastDiet);
            pAlliance.data.removeInt(KeyFedLastLibWar);
            pAlliance.data.removeInt(KeyFedSoloYears);
        }

        public static int GetFedStructure(Kingdom pKingdom) =>
            GetFedGlobalInt(pKingdom, KeyFedStructure, (int)FedStructurePolicy.Balanced);

        public static int GetFedDefense(Kingdom pKingdom) =>
            GetFedGlobalInt(pKingdom, KeyFedDefense, (int)FedDefensePolicy.Peaceful);

        public static int GetFedProtectorate(Kingdom pKingdom) =>
            GetFedGlobalInt(pKingdom, KeyFedProtectorate, (int)FedProtectoratePolicy.Constitutional);

        public static void SetFedPolicies(Kingdom pKingdom, int pStructure, int pDefense, int pProtectorate)
        {
            if (pKingdom?.data == null) return;
            SetFedGlobalInt(pKingdom, KeyFedStructure, pStructure);
            SetFedGlobalInt(pKingdom, KeyFedDefense, pDefense);
            SetFedGlobalInt(pKingdom, KeyFedProtectorate, pProtectorate);

            // 同步更新本邦及同联盟全部成员的热路径缓存
            UpdateFedFastPolicies(pKingdom, pStructure, pDefense);
            Alliance a = pKingdom.getAlliance();
            if (a != null && a.isAlive() && a.kingdoms_list != null)
            {
                for (int i = 0; i < a.kingdoms_list.Count; i++)
                {
                    Kingdom m = a.kingdoms_list[i];
                    if (m != null && m.isAlive() && m != pKingdom && IsFederation(m))
                        UpdateFedFastPolicies(m, pStructure, pDefense);
                }
            }
        }

        static void UpdateFedFastPolicies(Kingdom pKingdom, int pStructure, int pDefense)
        {
            if (pKingdom == null) return;
            if (_fastStates.TryGetValue(pKingdom.id, out RevKingdomFastState s) && s.IsFed)
            {
                s.FedStructure = pStructure;
                s.FedDefense = pDefense;
                _fastStates[pKingdom.id] = s;
            }
        }

        public static string GetFedLastBill(Kingdom pKingdom) => GetFedGlobalString(pKingdom, KeyFedLastBill, "");
        public static void SetFedLastBill(Kingdom pKingdom, string pRecord) => SetFedGlobalString(pKingdom, KeyFedLastBill, pRecord);

        public static string GetFedPendingBill(Kingdom pKingdom) => GetFedGlobalString(pKingdom, KeyFedPendingBill, "");
        public static void SetFedPendingBill(Kingdom pKingdom, string pRecord) => SetFedGlobalString(pKingdom, KeyFedPendingBill, pRecord);

        public static int GetFedLockedMask(Kingdom pKingdom) => GetFedGlobalInt(pKingdom, KeyFedLockedMask, 0);
        public static void SetFedLockedMask(Kingdom pKingdom, int pMask) => SetFedGlobalInt(pKingdom, KeyFedLockedMask, pMask);

        public static bool IsFedAxisLocked(Kingdom pKingdom, FedPolicyAxis pAxis)
        {
            int bit = 1 << (int)pAxis;
            return (GetFedLockedMask(pKingdom) & bit) != 0;
        }

        public static string GetFedLastElection(Kingdom pKingdom) => GetFedGlobalString(pKingdom, KeyFedLastElection, "");
        public static void SetFedLastElection(Kingdom pKingdom, string pSummary) => SetFedGlobalString(pKingdom, KeyFedLastElection, pSummary);

        public static int GetFedLastLibWar(Kingdom pKingdom) => GetFedGlobalInt(pKingdom, KeyFedLastLibWar, 0);
        public static void SetFedLastLibWar(Kingdom pKingdom, int pYear) => SetFedGlobalInt(pKingdom, KeyFedLastLibWar, pYear);

        public static long GetFedId(Kingdom pKingdom)
        {
            if (pKingdom?.data == null) return -1;
            pKingdom.data.get(KeyFedId, out string raw, "");
            return long.TryParse(raw, out long id) ? id : -1;
        }

        public static void SetFedId(Kingdom pKingdom, long pFedId)
        {
            if (pKingdom?.data == null) return;
            pKingdom.data.set(KeyFedId, pFedId >= 0 ? pFedId.ToString(CultureInfo.InvariantCulture) : "");
        }

        public static int GetFedTerms(Kingdom pKingdom)
        {
            if (pKingdom?.data == null) return 0;
            pKingdom.data.get(KeyFedTerms, out int t, 0);
            return t;
        }

        public static void SetFedTerms(Kingdom pKingdom, int pTerms)
        {
            if (pKingdom?.data == null) return;
            pKingdom.data.set(KeyFedTerms, pTerms < 0 ? 0 : pTerms);
        }

        public static int GetFedLastDiet(Kingdom pKingdom) => GetFedGlobalInt(pKingdom, KeyFedLastDiet, 0);
        public static void SetFedLastDiet(Kingdom pKingdom, int pYear) => SetFedGlobalInt(pKingdom, KeyFedLastDiet, pYear);

        public static int GetFedSoloYears(Kingdom pKingdom) => GetFedGlobalInt(pKingdom, KeyFedSoloYears, 0);
        public static void SetFedSoloYears(Kingdom pKingdom, int pYears) => SetFedGlobalInt(pKingdom, KeyFedSoloYears, pYears < 0 ? 0 : pYears);

        // 战败强制中立化退盟后的重入禁令年限
        public static int GetFedRejoinBanUntil(Kingdom pKingdom)
        {
            if (pKingdom?.data == null) return 0;
            pKingdom.data.get(KeyFedRejoinBanUntil, out int y, 0);
            return y;
        }

        public static void SetFedRejoinBanUntil(Kingdom pKingdom, int pUntilYear)
        {
            if (pKingdom?.data == null) return;
            pKingdom.data.set(KeyFedRejoinBanUntil, pUntilYear);
        }

        // 解放战争改制后的建交红利（+60 逐年衰减，持续 10 年）
        public static void SetLiberationGrace(Kingdom pLiberated, long pFedId, int pUntilYear)
        {
            if (pLiberated?.data == null) return;
            pLiberated.data.set(KeyLibGraceFed, pFedId >= 0 ? pFedId.ToString(CultureInfo.InvariantCulture) : "");
            pLiberated.data.set(KeyLibGraceUntil, pUntilYear);
        }

        public static int GetLiberationGraceBonus(Kingdom pKingdom, Kingdom pOther)
        {
            if (pKingdom?.data == null || pOther?.data == null) return 0;
            int curYear = Date.getCurrentYear();
            int b1 = CalcOneWayGrace(pKingdom, pOther, curYear);
            int b2 = CalcOneWayGrace(pOther, pKingdom, curYear);
            return b1 > b2 ? b1 : b2;
        }

        static int CalcOneWayGrace(Kingdom pLiberated, Kingdom pFedSide, int pCurYear)
        {
            pLiberated.data.get(KeyLibGraceUntil, out int until, 0);
            if (until <= pCurYear) return 0;
            if (!IsFederation(pFedSide)) return 0;
            pLiberated.data.get(KeyLibGraceFed, out string fedRaw, "");
            if (!long.TryParse(fedRaw, out long targetFedId) || targetFedId < 0) return 0;
            Alliance a = pFedSide.getAlliance();
            long actualFedId = a != null ? a.id : GetFedId(pFedSide);
            if (actualFedId != targetFedId) return 0;
            int remain = Math.Min(10, until - pCurYear);
            return remain * 6; // 满 10 年为 +60，每年递减 6
        }

        public static void ClearFederation(Kingdom pKingdom)
        {
            if (pKingdom?.data == null) return;
            if (GetKind(pKingdom) == RevRegimeKind.RepublicanFederation)
                pKingdom.data.removeInt(KeyKind);
            pKingdom.data.removeString(KeyFedId);
            pKingdom.data.removeInt(KeyFedCentral);
            pKingdom.data.removeInt(KeyFedTerms);
            pKingdom.data.removeInt(KeyFedLastDiet);
            pKingdom.data.removeInt(KeyFedSoloYears);
            pKingdom.data.removeInt(KeyFedLastLibWar);
            pKingdom.data.removeInt(KeyFedStructure);
            pKingdom.data.removeInt(KeyFedDefense);
            pKingdom.data.removeInt(KeyFedProtectorate);
            pKingdom.data.removeString(KeyFedLastBill);
            pKingdom.data.removeString(KeyFedPendingBill);
            pKingdom.data.removeInt(KeyFedLockedMask);
            pKingdom.data.removeString(KeyFedLastElection);
            _fastStates.TryRemove(pKingdom.id, out _);
        }

        public static RevRegimeKind GetKind(Kingdom pKingdom)
        {
            if (pKingdom?.data == null) return RevRegimeKind.None;
            pKingdom.data.get(KeyKind, out int raw, 0);
            return (RevRegimeKind)raw;
        }

        public static void SetKind(Kingdom pKingdom, RevRegimeKind pKind)
        {
            if (pKingdom?.data == null) return;
            pKingdom.data.set(KeyKind, (int)pKind);


            RefreshKingdomFastState(pKingdom);
        }

        public static RevStage GetStage(Kingdom pKingdom)
        {
            if (pKingdom?.data == null) return RevStage.None;
            pKingdom.data.get(KeyStage, out int raw, 0);
            return (RevStage)raw;
        }

        public static void SetStage(Kingdom pKingdom, RevStage pStage)
        {
            if (pKingdom?.data == null) return;
            if (pStage == RevStage.None) pKingdom.data.removeInt(KeyStage);
            else pKingdom.data.set(KeyStage, (int)pStage);
            if (_fastStates.TryGetValue(pKingdom.id, out RevKingdomFastState s) && s.IsRev)
            {
                s.RevStage = pStage;
                _fastStates[pKingdom.id] = s;
            }
        }

        public static long GetLeaderId(Kingdom pKingdom)
        {
            if (pKingdom?.data == null) return -1;
            pKingdom.data.get(KeyLeaderId, out string raw, "");
            return long.TryParse(raw, out long id) ? id : -1;
        }

        public static void SetLeaderId(Kingdom pKingdom, long pActorId)
        {
            if (pKingdom?.data == null) return;
            long old = GetLeaderId(pKingdom);
            if (old >= 0) _leaderToKingdom.TryRemove(old, out _);
            pKingdom.data.set(KeyLeaderId, pActorId >= 0 ? pActorId.ToString(CultureInfo.InvariantCulture) : "");
            if (pActorId >= 0) _leaderToKingdom[pActorId] = pKingdom.id;
        }

        public static Kingdom FindKingdomByLeader(long pActorId)
        {
            if (pActorId < 0) return null;
            EnsureCache();
            if (_leaderToKingdom.TryGetValue(pActorId, out long kid))
            {
                Kingdom k = World.world?.kingdoms?.get(kid);
                if (k != null && k.isAlive() && GetLeaderId(k) == pActorId) return k;
                _leaderToKingdom.TryRemove(pActorId, out _);
            }
            return null;
        }

        public static int GetStartYear(Kingdom pKingdom)
        {
            pKingdom.data.get(KeyStartYear, out int y, 0);
            return y;
        }

        public static void SetStartYear(Kingdom pKingdom, int pYear) => pKingdom.data.set(KeyStartYear, pYear);

        public static int GetLeagueReviewYear(Kingdom pKingdom)
        {
            if (pKingdom?.data == null) return 0;
            pKingdom.data.get(KeyLeagueReviewYear, out int y, 0);
            return y;
        }

        public static void SetLeagueReviewYear(Kingdom pKingdom, int pYear)
        {
            if (pKingdom?.data == null) return;
            pKingdom.data.set(KeyLeagueReviewYear, pYear);
        }

        public static int GetLastYearCities(Kingdom pKingdom)
        {
            if (pKingdom?.data == null) return 0;
            pKingdom.data.get(KeyLastYearCities, out int c, -1);
            return c >= 0 ? c : pKingdom.countCities();
        }

        public static void SetLastYearCities(Kingdom pKingdom, int pCount)
        {
            if (pKingdom?.data == null) return;
            pKingdom.data.set(KeyLastYearCities, Math.Max(0, pCount));
        }

        public static int GetSplitCapturedThisYear(Kingdom pKingdom)
        {
            if (pKingdom?.data == null) return 0;
            pKingdom.data.get(KeySplitCapturedYear, out int c, 0);
            return c;
        }

        public static void AddSplitCapturedThisYear(Kingdom pKingdom, int pDelta)
        {
            if (pKingdom?.data == null) return;
            int cur = GetSplitCapturedThisYear(pKingdom);
            pKingdom.data.set(KeySplitCapturedYear, Math.Max(0, cur + pDelta));
        }

        public static void ResetSplitCapturedThisYear(Kingdom pKingdom)
        {
            if (pKingdom?.data == null) return;
            pKingdom.data.set(KeySplitCapturedYear, 0);
        }

        public static float GetProgress(Kingdom pKingdom)
        {
            pKingdom.data.get(KeyProgress, out float p, 18f);
            return p;
        }

        public static void SetProgress(Kingdom pKingdom, float pVal) =>
            pKingdom.data.set(KeyProgress, Mathf.Clamp(pVal, 0f, 100f));

        public static float GetZeal(Kingdom pKingdom)
        {
            if (pKingdom?.data == null) return 0f;
            pKingdom.data.get(KeyZeal, out float z, -1f);
            if (z >= 0f) return Mathf.Clamp(z, 0f, 100f);
            float p = GetProgress(pKingdom);
            if (p >= 35f && p < 70f) return 82f;
            if (p >= 70f) return 38f;
            return 62f;
        }

        public static void SetZeal(Kingdom pKingdom, float pVal)
        {
            if (pKingdom?.data == null) return;
            float clamped = Mathf.Clamp(pVal, 0f, 100f);
            pKingdom.data.set(KeyZeal, clamped);
            SetProgress(pKingdom, ZealToSituationProgress(clamped));
        }

        public static float ZealToSituationProgress(float pZeal) => Mathf.Clamp(100f - pZeal, 0f, 100f);

        public static RevStage StageFromZeal(float pZeal)
        {
            if (pZeal >= 80f) return RevStage.Climax;
            if (pZeal >= 50f) return RevStage.Start;
            if (pZeal >= 20f) return RevStage.Ebb;
            return RevStage.Failure;
        }

        // --- 战争快照与分治校正 / 战后清理 ---

        public static void RecordWarParticipants(War pWar)
        {
            if (pWar?.data == null || pWar.isTotalWar()) return;
            RecordSideCities(pWar, pWar.getAttackers());
            RecordSideCities(pWar, pWar.getDefenders());
        }

        static void RecordSideCities(War pWar, IEnumerable<Kingdom> pSide)
        {
            if (pSide == null) return;
            foreach (Kingdom k in pSide)
            {
                if (k == null || !k.isAlive()) continue;
                string key = KeyWarStartCitiesPrefix + k.id;
                pWar.data.get(key, out int existing, -1);
                if (existing < 0)
                    pWar.data.set(key, k.countCities());
                string wKey = KeyWarStartWarriorsPrefix + k.id;
                pWar.data.get(wKey, out int existingW, -1);
                if (existingW < 0)
                    pWar.data.set(wKey, k.countTotalWarriors());
            }
        }

        /// <summary>
        /// 城市分治移交时同步偏移共享战争的开战城市快照，避免攻城国功劳被接收姊妹国偷走。
        /// </summary>
        public static void AdjustWarStartCitiesForSplit(Kingdom pFrom, Kingdom pTo)
        {
            if (pFrom == null || World.world?.wars == null) return;
            foreach (War w in pFrom.getWars())
            {
                if (w?.data == null || w.hasEnded() || w.isTotalWar()) continue;
                string fk = KeyWarStartCitiesPrefix + pFrom.id;
                w.data.get(fk, out int fromStart, -1);
                if (fromStart >= 0) w.data.set(fk, fromStart - 1);

                if (pTo != null && pTo.isAlive() && w.onTheSameSide(pFrom, pTo))
                {
                    string tk = KeyWarStartCitiesPrefix + pTo.id;
                    w.data.get(tk, out int toStart, -1);
                    if (toStart >= 0) w.data.set(tk, toStart + 1);
                }
            }
        }

        public static int GetWarAdvancedZeal(War pWar, Kingdom pKingdom)
        {
            if (pWar?.data == null || pKingdom == null) return 0;
            pWar.data.get(KeyWarAdvancedZealPrefix + pKingdom.id, out int v, 0);
            return v;
        }

        public static void AddWarAdvancedZeal(War pWar, Kingdom pKingdom, int pDelta)
        {
            if (pWar?.data == null || pKingdom == null || pDelta == 0) return;
            int cur = GetWarAdvancedZeal(pWar, pKingdom);
            pWar.data.set(KeyWarAdvancedZealPrefix + pKingdom.id, cur + pDelta);
        }

        public static int GetWarStartWarriors(War pWar, Kingdom pKingdom)
        {
            if (pWar?.data == null || pKingdom == null) return -1;
            pWar.data.get(KeyWarStartWarriorsPrefix + pKingdom.id, out int val, -1);
            return val;
        }

        public static int GetWarStartCities(War pWar, Kingdom pKingdom)
        {
            if (pWar?.data == null || pKingdom == null) return 0;
            pWar.data.get(KeyWarStartCitiesPrefix + pKingdom.id, out int count, -1);
            return count >= 0 ? count : pKingdom.countCities();
        }

        /// <summary>
        /// 战争结束结算完毕后立即清理 War.data 临时快照键，防止长局历史战争导致存档膨胀。
        /// </summary>
        public static void CleanupWarSnapshots(War pWar)
        {
            if (pWar?.data?.custom_data_int?.dict == null) return;
            var toRemove = new List<string>();
            foreach (string key in pWar.data.custom_data_int.Keys)
            {
                if (key != null &&
                    (key.StartsWith(KeyWarStartCitiesPrefix, StringComparison.Ordinal) ||
                     key.StartsWith(KeyWarStartWarriorsPrefix, StringComparison.Ordinal) ||
                     key.StartsWith(KeyWarAdvancedZealPrefix, StringComparison.Ordinal)))
                {
                    toRemove.Add(key);
                }
            }
            for (int i = 0; i < toRemove.Count; i++)
                pWar.data.removeInt(toRemove[i]);
        }

        public static int GetFormerForm(Kingdom pKingdom)
        {
            pKingdom.data.get(KeyFormerForm, out int f, 0);
            return f;
        }

        public static void SetFormerForm(Kingdom pKingdom, int pForm) => pKingdom.data.set(KeyFormerForm, pForm);

        public static long GetFormerClanId(Kingdom pKingdom)
        {
            pKingdom.data.get(KeyFormerClanId, out string raw, "");
            return long.TryParse(raw, out long id) ? id : -1;
        }

        public static void SetFormerClanId(Kingdom pKingdom, long pClanId) =>
            pKingdom.data.set(KeyFormerClanId, pClanId >= 0 ? pClanId.ToString(CultureInfo.InvariantCulture) : "");

        public static long GetFeudalRootId(Kingdom pKingdom)
        {
            pKingdom.data.get(KeyFeudalRootId, out string raw, "");
            return long.TryParse(raw, out long id) ? id : -1;
        }

        public static void SetFeudalRootId(Kingdom pKingdom, long pRootId) =>
            pKingdom.data.set(KeyFeudalRootId, pRootId >= 0 ? pRootId.ToString(CultureInfo.InvariantCulture) : "");

        public static int GetTruceUntil(Kingdom pKingdom)
        {
            pKingdom.data.get(KeyTruceUntilYear, out int y, 0);
            return y;
        }

        public static void SetTruceUntil(Kingdom pKingdom, int pYear) => pKingdom.data.set(KeyTruceUntilYear, pYear);

        public static long GetLeagueCentralId(Kingdom pKingdom)
        {
            pKingdom.data.get(KeyLeagueCentralId, out string raw, "");
            return long.TryParse(raw, out long id) ? id : -1;
        }

        public static void SetLeagueCentralId(Kingdom pKingdom, long pCentralId) =>
            pKingdom.data.set(KeyLeagueCentralId, pCentralId >= 0 ? pCentralId.ToString(CultureInfo.InvariantCulture) : "");

        public static Kingdom GetLeagueCentralFor(Kingdom pKingdom)
        {
            if (pKingdom == null || !pKingdom.isAlive()) return null;
            RevRegimeKind kind = GetKind(pKingdom);
            if (kind == RevRegimeKind.RevolutionaryLeagueCentral) return pKingdom;
            if (kind == RevRegimeKind.RevolutionaryLeagueMember)
            {
                long cid = GetLeagueCentralId(pKingdom);
                if (cid >= 0)
                {
                    Kingdom ck = World.world?.kingdoms?.get(cid);
                    if (ck != null && ck.isAlive() && GetKind(ck) == RevRegimeKind.RevolutionaryLeagueCentral)
                        return ck;
                }
            }
            return null;
        }

        public static void SaveExiledNobles(Kingdom pKingdom, List<long> pActorIds)
        {
            if (pActorIds == null || pActorIds.Count == 0)
            {
                pKingdom.data.set(KeyExiledNobles, "");
                return;
            }
            var sb = new StringBuilder(pActorIds.Count * 10);
            for (int i = 0; i < pActorIds.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(pActorIds[i]);
            }
            pKingdom.data.set(KeyExiledNobles, sb.ToString());
        }

        public static List<long> LoadExiledNobles(Kingdom pKingdom)
        {
            var list = new List<long>();
            pKingdom.data.get(KeyExiledNobles, out string raw, "");
            if (string.IsNullOrEmpty(raw)) return list;
            string[] parts = raw.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                if (long.TryParse(parts[i], out long id)) list.Add(id);
            }
            return list;
        }

        public static void MarkCityCommittee(City pCity, bool pActive)
        {
            if (pCity?.data == null) return;
            if (pActive) pCity.data.set(KeyCommittee, 1);
            else pCity.data.removeInt(KeyCommittee);
        }

        public static bool HasCityCommittee(City pCity)
        {
            if (pCity?.data == null) return false;
            pCity.data.get(KeyCommittee, out int v, 0);
            return v == 1;
        }

        public static void ClearRevolution(Kingdom pKingdom)
        {
            if (pKingdom?.data == null) return;
            long oldLeader = GetLeaderId(pKingdom);
            if (oldLeader >= 0) _leaderToKingdom.TryRemove(oldLeader, out _);
            pKingdom.data.removeString(KeyLeaderId);
            pKingdom.data.removeInt(KeyKind);
            pKingdom.data.removeInt(KeyStage);
            pKingdom.data.removeString(KeyLeagueCentralId);
            pKingdom.data.removeInt(KeyStartYear);
            pKingdom.data.removeInt(KeyLeagueReviewYear);
            pKingdom.data.removeInt(KeyLastYearCities);
            pKingdom.data.removeInt(KeySplitCapturedYear);
            pKingdom.data.removeFloat(KeyProgress);
            pKingdom.data.removeFloat(KeyZeal);
            pKingdom.data.removeInt(KeyTruceUntilYear);
            pKingdom.data.removeInt(KeyFormerForm);
            pKingdom.data.removeString(KeyFormerClanId);
            pKingdom.data.removeString(KeyFeudalRootId);
            pKingdom.data.removeString(KeyExiledNobles);
            _fastStates.TryRemove(pKingdom.id, out _);
        }
    }
}
