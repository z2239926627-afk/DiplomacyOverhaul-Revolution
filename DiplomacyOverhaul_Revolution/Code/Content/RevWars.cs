using System;
using System.Collections.Generic;
using HarmonyLib;
using NeoModLoader.General;

namespace DiplomacyOverhaul.Revolution
{
    /// <summary>
    /// 专属战争类型「革命战争」与「联邦解放战争」管理：
    /// - 克隆自 WarTypeLibrary.normal 并通过自定义 PeaceTalks 补丁接管和谈条款，杜绝强制附庸污染；
    /// - 绑定专属像素图标 ui/Icons/rev_war_counter 与本地化战争类型名；
    /// - 合并同一场反革命/解放战争的参战方至单一战争条目。
    /// </summary>
    public static class RevWars
    {
        public const string RevolutionWarId = "rev_war_revolution";
        public const string LiberationWarId = "rev_war_liberation";
        public const string IconPath = "ui/Icons/rev_war_counter";

        static WarTypeAsset _revolutionWar;
        static WarTypeAsset _liberationWar;

        public static WarTypeAsset RevolutionWar => _revolutionWar ?? WarTypeLibrary.normal;
        public static WarTypeAsset LiberationWar => _liberationWar ?? WarTypeLibrary.normal;

        public static void Init()
        {
            _revolutionWar = RegisterWarType(RevolutionWarId, "war_type_rev_revolution");
            _liberationWar = RegisterWarType(LiberationWarId, "war_type_rev_liberation");
        }

        static WarTypeAsset RegisterWarType(string pId, string pLocaleKey)
        {
            try
            {
                WarTypeAsset existing = AssetManager.war_types_library.get(pId);
                WarTypeAsset asset = existing ?? AssetManager.war_types_library.clone(pId, WarTypeLibrary.normal.id);
                if (asset == null) return WarTypeLibrary.normal;

                Traverse tr = Traverse.Create(asset);
                SetIfExists(tr, "path_icon", IconPath);
                SetIfExists(tr, "icon", IconPath);
                SetIfExists(tr, "localized_type", pLocaleKey);
                SetIfExists(tr, "localized_war_name", pLocaleKey);
                SetIfExists(tr, "can_end_with_plot", true);
                SetIfExists(tr, "total_war", false);

                return asset;
            }
            catch (Exception e)
            {
                RevSafety.Fail("注册战争类型 " + pId, e);
                return WarTypeLibrary.normal;
            }
        }

        public static bool IsRevolutionWar(War pWar) =>
            pWar != null && pWar.getAsset() != null && pWar.getAsset().id == RevolutionWarId;

        public static bool IsLiberationWar(War pWar) =>
            pWar != null && pWar.getAsset() != null && pWar.getAsset().id == LiberationWarId;

        static void SetIfExists(Traverse pTraverse, string pField, object pValue)
        {
            Traverse f = pTraverse.Field(pField);
            if (f.FieldExists()) f.SetValue(pValue);
        }

        /// <summary>
        /// 查找针对目标革命共和国（或其所属革命联盟）当前正在进行的统一「革命战争」。
        /// </summary>
        public static War FindActiveRevolutionWar(Kingdom pDefender)
        {
            if (pDefender == null || !pDefender.isAlive()) return null;

            foreach (War w in pDefender.getWars())
            {
                if (w != null && !w.hasEnded() && w.getAsset() == RevolutionWar && w.isDefender(pDefender))
                    return w;
            }

            long centralId = RevState.GetLeagueCentralId(pDefender);
            if (centralId >= 0 && centralId != pDefender.id)
            {
                Kingdom central = World.world?.kingdoms?.get(centralId);
                if (central != null && central.isAlive())
                {
                    foreach (War w in central.getWars())
                    {
                        if (w != null && !w.hasEnded() && w.getAsset() == RevolutionWar && w.isDefender(central))
                            return w;
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// 将所有宣战国合并至单一「革命战争」。
        /// </summary>
        public static War StartOrJoinCounterWar(List<Kingdom> pAttackers, Kingdom pDefender)
        {
            if (pAttackers == null || pAttackers.Count == 0 || pDefender == null || !pDefender.isAlive())
                return null;

            var valid = new List<Kingdom>();
            for (int i = 0; i < pAttackers.Count; i++)
            {
                Kingdom k = pAttackers[i];
                if (k == null || !k.isAlive() || !k.isCiv() || k == pDefender) continue;
                if (RevState.IsRevolutionary(k)) continue;
                if (!valid.Contains(k)) valid.Add(k);
            }
            if (valid.Count == 0) return null;

            War war = FindActiveRevolutionWar(pDefender);
            if (war != null)
            {
                if (!war.hasKingdom(pDefender))
                    war.joinDefenders(pDefender);

                for (int i = 0; i < valid.Count; i++)
                {
                    Kingdom enemy = valid[i];
                    if (!war.hasKingdom(enemy))
                        war.joinAttackers(enemy);
                }
                SyncLeagueDefenders(war, pDefender);
                RevState.RecordWarParticipants(war);
                return war;
            }

            war = World.world.diplomacy.startWar(valid[0], pDefender, RevolutionWar);
            if (war == null) return null;

            string customName = LM.Get("rev_war_name_counter").Replace("$target$", pDefender.name);
            if (!string.IsNullOrEmpty(customName) && war.data != null)
                war.data.name = customName;

            for (int i = 1; i < valid.Count; i++)
            {
                Kingdom enemy = valid[i];
                if (!war.hasKingdom(enemy))
                    war.joinAttackers(enemy);
            }

            SyncLeagueDefenders(war, pDefender);
            RevState.RecordWarParticipants(war);
            return war;
        }

        /// <summary>
        /// 发起革命联盟内战或成员国分裂战争。
        /// </summary>
        public static War StartRevolutionWar(Kingdom pAttacker, Kingdom pDefender, string pNameLocaleKey)
        {
            if (pAttacker == null || !pAttacker.isAlive() || pDefender == null || !pDefender.isAlive() || pAttacker == pDefender)
                return null;

            foreach (War existing in pAttacker.getWars())
            {
                if (existing != null && !existing.hasEnded() && existing.isInWarWith(pAttacker, pDefender))
                    return existing;
            }

            War war = World.world.diplomacy.startWar(pAttacker, pDefender, RevolutionWar);
            if (war != null && war.data != null && !string.IsNullOrEmpty(pNameLocaleKey))
            {
                string name = LM.Get(pNameLocaleKey)
                    .Replace("$attacker$", pAttacker.name)
                    .Replace("$target$", pDefender.name);
                if (!string.IsNullOrEmpty(name))
                    war.data.name = name;
            }
            if (war != null) RevState.RecordWarParticipants(war);
            return war;
        }

        /// <summary>
        /// 共和联邦「主动解放宪章」发起的解放战争：全体联邦正式加盟邦共同进攻目标旧政体。
        /// </summary>
        public static War StartLiberationWar(Kingdom pCentral, List<Kingdom> pFedMembers, Kingdom pTarget)
        {
            if (pCentral == null || !pCentral.isAlive() || pTarget == null || !pTarget.isAlive() || pCentral == pTarget)
                return null;

            foreach (War existing in pCentral.getWars())
            {
                if (existing != null && !existing.hasEnded() && existing.isInWarWith(pCentral, pTarget))
                    return existing;
            }

            War war = World.world.diplomacy.startWar(pCentral, pTarget, LiberationWar);
            if (war == null) return null;

            string name = LM.Get("rev_war_name_liberation")
                .Replace("$attacker$", pCentral.name)
                .Replace("$target$", pTarget.name);
            if (!string.IsNullOrEmpty(name) && war.data != null)
                war.data.name = name;

            if (pFedMembers != null)
            {
                for (int i = 0; i < pFedMembers.Count; i++)
                {
                    Kingdom m = pFedMembers[i];
                    if (m != null && m.isAlive() && m != pCentral && !war.hasKingdom(m))
                        war.joinAttackers(m);
                }
            }

            RevState.RecordWarParticipants(war);
            return war;
        }

        static void SyncLeagueDefenders(War pWar, Kingdom pDefender)
        {
            if (pWar == null || pDefender == null || World.world?.kingdoms == null) return;
            long centralId = RevState.GetLeagueCentralId(pDefender);
            if (centralId < 0) return;

            foreach (Kingdom k in World.world.kingdoms)
            {
                if (k == null || !k.isAlive() || k == pDefender) continue;
                if (RevState.IsRevolutionary(k) &&
                    (k.id == centralId || RevState.GetLeagueCentralId(k) == centralId))
                {
                    if (!pWar.hasKingdom(k))
                        pWar.joinDefenders(k);
                }
            }
        }

        /// <summary>
        /// 同步革命联盟全体成员的在战状态（独立于附庸机制，直接驱动联盟共同进退）。
        /// </summary>
        public static void SyncLeagueWars(Kingdom pCentral)
        {
            if (pCentral == null || !pCentral.isAlive() || World.world?.kingdoms == null || World.world?.wars == null)
                return;

            var members = new List<Kingdom> { pCentral };
            foreach (Kingdom k in World.world.kingdoms)
            {
                if (k == null || !k.isAlive() || k == pCentral) continue;
                if (RevState.IsRevolutionary(k) && RevState.GetLeagueCentralId(k) == pCentral.id)
                    members.Add(k);
            }
            if (members.Count < 2) return;

            foreach (War war in World.world.wars)
            {
                if (war == null || !war.isAlive() || war.hasEnded() || war.isTotalWar()) continue;

                bool hasRevAttacker = false;
                bool hasRevDefender = false;
                for (int i = 0; i < members.Count; i++)
                {
                    Kingdom m = members[i];
                    if (war.isAttacker(m)) hasRevAttacker = true;
                    if (war.isDefender(m)) hasRevDefender = true;
                }

                if (hasRevAttacker == hasRevDefender) continue;

                bool joined = false;
                for (int i = 0; i < members.Count; i++)
                {
                    Kingdom m = members[i];
                    if (war.hasKingdom(m)) continue;
                    if (hasRevDefender) { war.joinDefenders(m); joined = true; }
                    else if (hasRevAttacker) { war.joinAttackers(m); joined = true; }
                }
                if (joined) RevState.RecordWarParticipants(war);
            }
        }
    }
}
