using System;
using System.IO;
using HarmonyLib;
using NeoModLoader.api;
using NeoModLoader.General;

namespace DiplomacyOverhaul.Revolution
{
    public class Main : BasicMod<Main>
    {
        const string HarmonyId = "gemini.diplomacy_overhaul.revolution";
        static Harmony _harmony;

        protected override void OnModLoad()
        {
            try
            {
                // 校验前置模组《外交大修》已加载
                if (typeof(DiplomacyOverhaul.Core) == null)
                {
                    LogError("未检测到前置模组《外交大修 Diplomacy Overhaul》，子模组将不会启用。");
                    return;
                }

                string folder = GetDeclaration().FolderPath;
                LoadLocales(folder);

                RevConfig.Config = GetConfig();
                RevIcons.Load(folder);
                RevTraits.Init();
                RevWars.Init();
                RevLogs.Init();
                RevPlots.Init();
                RevSituation.Init();

                _harmony = new Harmony(HarmonyId);
                _harmony.PatchAll(typeof(Main).Assembly);

                LogInfo($"大革命与共和国 (Age of Revolution) v{GetDeclaration().Version} 加载完成，已适配《外交大修》。");
            }
            catch (Exception e)
            {
                LogError("初始化失败：" + e);
            }
        }

        /// <summary>
        /// 显式加载并应用 Locales/*.json，确保在 Android / PC 端 NML 环境下中英文本地化全部生效，不出现 raw key 或乱码。
        /// </summary>
        static void LoadLocales(string pModFolder)
        {
            string dir = Path.Combine(pModFolder, "Locales");
            if (!Directory.Exists(dir)) return;
            foreach (string file in Directory.GetFiles(dir, "*.json"))
            {
                LM.LoadLocale(Path.GetFileNameWithoutExtension(file), file);
            }
            LM.ApplyLocale();
        }
    }
}
