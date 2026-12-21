using System.Reflection;
using HarmonyLib;

namespace DiplomacyOverhaul.Revolution
{
    /// <summary>
    /// 原生接入《外交大修》局势系统：
    /// 1) 通过 Decline.Tally 补丁在王朝衰落局势界面中真实展示“革命风暴酝酿”风险压力；
    /// 2) 注册外部驱动局势“大革命周期（革命疲惫度）”：严格对齐《外交大修》Situations.StageCount = 3 的三段进度条
    ///   （0-20% 狂热动员 → 20-50% 革命推进 → 50-100% 革命疲态，与 100 - Zeal 单调对齐），并将第 4 阶段“热情熄灭”映射为右端终点结果（DriveEnd）；
    /// 3) 取消局势固定攻击力加成（避免与 Actor.updateStats 叠乘导致 5–8 倍碾压），仅保留忠诚度阶段修正。
    /// </summary>
    public static class RevSituation
    {
        static MethodInfo _miDrive;
        static MethodInfo _miDriveEnd;

        /// <summary>
        /// 供 Hook_RevDeclineTally 注入王朝衰落局势面板的压力行。
        /// </summary>
        public static readonly SituationPressure DeclineRiskRow = new SituationPressure
        {
            id = "rev_sit_decline_risk"
        };

        public static readonly SituationDef Def = new SituationDef
        {
            id = "rev_sit_revolution",
            icon = "ui/Icons/rev_sit_revolution",
            leftIcon = "ui/Icons/rev_stage_climax",
            rightIcon = "ui/Icons/rev_stage_fail",
            start = 38f,
            stageEdges = new[] { 0f, 20f, 50f, 100f },
            years = 16f,
            settle = false,
            enabled = () => RevSafety.Active,
            moot = (k, by) => !RevState.IsRevolutionary(k),
            fail = (k, by) => !RevState.IsRevolutionary(k),
            drive = DriveRevolution,
            // 仅提供忠诚度阶段修正，取消固定 damage 加成（战斗力统一由 Actor.updateStats 按阶段倍率曲线控制）
            stages = new[]
            {
                new[] { new SituationPick { id = "rev_sit_s1_pick", loyalty = 15, damage = 0 } },
                new[] { new SituationPick { id = "rev_sit_s0_pick", loyalty = 8, damage = 0 } },
                new[] { new SituationPick { id = "rev_sit_s2_pick", loyalty = -8, damage = 0 } }
            }
        };

        public static void Init()
        {
            // Critical 致命依赖绑定：Situations.Drive / DriveEnd 失效将导致革命局势失控，触发核心熔断
            _miDrive = AccessTools.Method(typeof(DiplomacyOverhaul.Situations), "Drive",
                new[] { typeof(Kingdom), typeof(SituationDef), typeof(float) });
            _miDriveEnd = AccessTools.Method(typeof(DiplomacyOverhaul.Situations), "DriveEnd",
                new[] { typeof(Kingdom), typeof(SituationDef), typeof(bool), typeof(bool) });

            if (_miDrive == null)
                RevSafety.DisableCore("bind_sit_drive", "未能绑定 DiplomacyOverhaul.Situations.Drive");
            if (_miDriveEnd == null)
                RevSafety.DisableCore("bind_sit_drive_end", "未能绑定 DiplomacyOverhaul.Situations.DriveEnd");

            if (!DiplomacyOverhaul.Situations.All.Exists(d => d.id == Def.id))
                DiplomacyOverhaul.Situations.All.Add(Def);
        }

        static void InvokeDrive(Kingdom pKingdom, float pProgress)
        {
            if (_miDrive != null)
                _miDrive.Invoke(null, new object[] { pKingdom, Def, pProgress });
        }

        static void InvokeDriveEnd(Kingdom pKingdom, bool pRight, bool pRecord)
        {
            if (_miDriveEnd != null)
                _miDriveEnd.Invoke(null, new object[] { pKingdom, Def, pRight, pRecord });
        }

        static void DriveRevolution(Kingdom pKingdom)
        {
            if (!RevSafety.Active || !RevState.IsRevolutionary(pKingdom))
            {
                if (DiplomacyOverhaul.Situations.IsActive(pKingdom, Def))
                    InvokeDriveEnd(pKingdom, false, false);
                return;
            }
            InvokeDrive(pKingdom, RevState.GetProgress(pKingdom));
        }

        public static void Sync(Kingdom pKingdom)
        {
            if (pKingdom == null || !pKingdom.isAlive()) return;
            if (RevState.IsRevolutionary(pKingdom))
                InvokeDrive(pKingdom, RevState.GetProgress(pKingdom));
            else if (DiplomacyOverhaul.Situations.IsActive(pKingdom, Def))
                InvokeDriveEnd(pKingdom, true, false);
        }

        public static void End(Kingdom pKingdom, bool pRight, bool pRecord)
        {
            if (pKingdom == null || !pKingdom.isAlive()) return;
            if (DiplomacyOverhaul.Situations.IsActive(pKingdom, Def))
                InvokeDriveEnd(pKingdom, pRight, pRecord);
        }
    }
}
