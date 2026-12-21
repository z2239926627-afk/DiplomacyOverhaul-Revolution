using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.UI;
using static DiplomacyOverhaul.UiKit;
using Object = UnityEngine.Object;

namespace DiplomacyOverhaul.Revolution
{
    /// <summary>
    /// 挂载于《WorldBox》联盟窗口（AllianceWindow）左侧页签栏的「联邦议会」专属界面（v1.5.2）：
    /// - 全面复用《外交大修》UiKit 视觉体系（Header / Slot / Swatch / Frame / SeatLayout 半圆席位图 / 蓝红投票条）；
    /// - 仅当当前查看的联盟为「共和联邦」时显示该左侧页签，普通外交联盟自动隐藏；
    /// - 支持点击三档联邦宪章选项直接发起全员席位表决、一键召开联邦议会、点击成员/保护领直达王国窗口。
    /// </summary>
    public static class FederalDietTab
    {
        internal const string TabName = "rev_fed_diet_tab";
        const string TitleName = "tab_title_container_rev_fed_diet";
        const string BodyName = "rev_fed_diet_body";
        const string IconPath = "ui/Icons/rev_plot_fed_diet";
        const float W = 196f;
        const int MaxRenderedDots = 160;

        static readonly Color YesBar = Hex("#1e90d6");
        static readonly Color NoBar = Hex("#d5491b");
        static readonly Color YesText = Hex("#5fb8f0");
        static readonly Color NoText = Hex("#ff7a4a");
        static readonly Color GreenText = Hex("#6ee08a");

        static GameObject _titleObj;
        static RectTransform _body;
        static LayoutElement _bodyLayout;
        static string _lastKey;

        public static void ResetSession()
        {
            _titleObj = null;
            _body = null;
            _bodyLayout = null;
            _lastKey = null;
        }

        static void ConfigureTipButton(TipButton pTip)
        {
            if (pTip == null) return;
            pTip.textOnClick = TabName;
            pTip.textOnClickDescription = TabName + "_description";
            pTip.text_description_2 = "";
            pTip.text_override_non_steam = "";
            pTip.description_override_non_steam = "";
        }

        static void SyncTabWorldTipCache(WindowMetaTab pTab, TipButton pTip)
        {
            if (pTab == null) return;
            if (pTip != null)
                AccessTools.Field(typeof(WindowMetaTab), "_tip_button")?.SetValue(pTab, pTip);
            AccessTools.Field(typeof(WindowMetaTab), "_worldtip_text")?.SetValue(pTab, pTab.getWorldTipText());
        }

        internal static void ShowDietWorldTip()
        {
            try
            {
                if (WorldTip.instance == null) return;
                string title = LM.Get(TabName);
                string desc = LM.Get(TabName + "_description");
                var m3 = AccessTools.Method(typeof(WorldTip), "showToolbarText", new[] { typeof(string), typeof(string), typeof(bool) });
                if (m3 != null)
                {
                    m3.Invoke(WorldTip.instance, new object[] { title, desc, false });
                    return;
                }
                var m2 = AccessTools.Method(typeof(WorldTip), "showToolbarText", new[] { typeof(string), typeof(string) });
                if (m2 != null)
                {
                    m2.Invoke(WorldTip.instance, new object[] { title, desc });
                    return;
                }
                WorldTip.showNow(title, false, "top");
            }
            catch (Exception e) { RevSafety.WarnOnce("diet_tab_tip", $"显示议会工具栏提示失败：{e.Message}"); }
        }

        static void SyncTitleObj()
        {
            if (_titleObj == null) return;
            Sprite dietSprite = SpriteTextureLoader.getSprite(IconPath);
            string titleText = LM.Get("rev_fed_diet_title");

            foreach (LocalizedText lt in _titleObj.GetComponentsInChildren<LocalizedText>(true))
            {
                if (lt == null) continue;
                lt.key = "rev_fed_diet_title";
                lt.setKeyAndUpdate("rev_fed_diet_title");
            }
            foreach (Text t in _titleObj.GetComponentsInChildren<Text>(true))
            {
                if (t != null) t.text = titleText;
            }
            if (dietSprite != null)
            {
                foreach (Image img in _titleObj.GetComponentsInChildren<Image>(true))
                {
                    if (img == null || img.transform == _titleObj.transform) continue;
                    string n = img.gameObject.name;
                    if (n.IndexOf("icon", StringComparison.OrdinalIgnoreCase) >= 0)
                        img.sprite = dietSprite;
                }
            }
            foreach (TipButton tip in _titleObj.GetComponentsInChildren<TipButton>(true))
            {
                ConfigureTipButton(tip);
            }
        }

        static Transform FindContent(AllianceWindow pWindow) =>
            pWindow?.transform.Find("Background/Scroll View/Viewport/Content");

        static List<WindowMetaTab> TabsOf(WindowMetaTabButtonsContainer pContainer) =>
            AccessTools.Field(typeof(WindowMetaTabButtonsContainer), "_tabs")?.GetValue(pContainer) as List<WindowMetaTab>;

        static void EditTabs(WindowMetaTabButtonsContainer pContainer, Action<List<WindowMetaTab>> pEdit)
        {
            List<WindowMetaTab> old = TabsOf(pContainer);
            if (old == null) return;
            var copy = new List<WindowMetaTab>(old);
            pEdit(copy);
            AccessTools.Field(typeof(WindowMetaTabButtonsContainer), "_tabs")?.SetValue(pContainer, copy);
        }

        public static void Ensure(AllianceWindow pWindow)
        {
            if (pWindow == null) return;
            Alliance alliance = SelectedMetas.selected_alliance;
            bool isFed = RepublicanFederation.IsFederationAlliance(alliance);

            Transform tabs = pWindow.transform.Find("Background/Tabs");
            Transform content = FindContent(pWindow);
            WindowMetaTabButtonsContainer container = pWindow.tabs;
            if (tabs == null || content == null || container == null) return;

            Transform existing = tabs.Find(TabName);
            if (existing != null)
            {
                foreach (TipButton existingTip in existing.GetComponentsInChildren<TipButton>(true))
                    ConfigureTipButton(existingTip);
                WindowMetaTab existingTab = existing.GetComponent<WindowMetaTab>();
                SyncTabWorldTipCache(existingTab, existing.GetComponent<TipButton>());
                SyncTitleObj();

                if (!isFed && existingTab != null && container.isActiveTab(existingTab))
                {
                    if (container.tab_default != null) container.showTab(container.tab_default);
                    else container.showTab("Info");
                }
                if (existing.gameObject.activeSelf != isFed)
                {
                    existing.gameObject.SetActive(isFed);
                    AccessTools.Method(typeof(WindowMetaTabButtonsContainer), "refillTabsWithContent")?.Invoke(container, null);
                    LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)tabs);
                }
                if (isFed && _body != null && _body.gameObject.activeInHierarchy)
                {
                    _lastKey = null;
                    Refresh();
                }
                return;
            }

            Transform template = null;
            for (int i = 0; i < tabs.childCount; i++)
            {
                Transform child = tabs.GetChild(i);
                if (child.GetComponent<WindowMetaTab>() == null) continue;
                template = child;
                if (child.name != "Info") break;
            }
            if (template == null) return;

            Transform titleTemplate = null;
            for (int i = 0; i < content.childCount; i++)
            {
                Transform c = content.GetChild(i);
                if (c.name.StartsWith("tab_title_container"))
                {
                    titleTemplate = c;
                    break;
                }
            }
            Transform header = pWindow.transform.Find("Background/Scroll View/Viewport/Header/header_top");

            Transform titleTransform = null;
            if (titleTemplate != null)
            {
                _titleObj = Object.Instantiate(titleTemplate.gameObject, content);
                _titleObj.name = TitleName;
                SyncTitleObj();
                _titleObj.SetActive(false);
                titleTransform = _titleObj.transform;
            }

            var bodyGo = new GameObject(BodyName, typeof(RectTransform));
            _body = bodyGo.GetComponent<RectTransform>();
            _body.SetParent(content, false);
            _body.sizeDelta = new Vector2(W, 200f);
            _bodyLayout = bodyGo.AddComponent<LayoutElement>();
            _bodyLayout.preferredWidth = W;
            _bodyLayout.preferredHeight = 200f;
            bodyGo.SetActive(false);
            _lastKey = null;

            GameObject button = Object.Instantiate(template.gameObject, tabs);
            button.SetActive(false);
            button.name = TabName;
            foreach (Component c in button.GetComponents<Component>())
            {
                if (c is DragOrderElement || c is UnityEngine.EventSystems.EventTrigger)
                    Object.DestroyImmediate(c);
            }

            // 彻底销毁从模板克隆来的旧 TipButton（防止其 Awake/Start 已缓存「有趣的生物」等旧提示）
            foreach (TipButton oldTip in button.GetComponentsInChildren<TipButton>(true))
            {
                if (oldTip != null) Object.DestroyImmediate(oldTip);
            }
            TipButton rootTip = button.AddComponent<TipButton>();
            ConfigureTipButton(rootTip);

            Image iconImage = (button.transform.Find("Icon") ?? button.transform.Find("icon"))?.GetComponent<Image>();
            if (iconImage != null) iconImage.sprite = SpriteTextureLoader.getSprite(IconPath);

            foreach (LocalizedText lt in button.GetComponentsInChildren<LocalizedText>(true))
            {
                if (lt == null) continue;
                lt.key = TabName;
                lt.setKeyAndUpdate(TabName);
            }

            WindowMetaTab tab = button.GetComponent<WindowMetaTab>();
            SyncTabWorldTipCache(tab, rootTip);

            tab.tab_elements = new List<Transform>();
            if (header != null) tab.tab_elements.Add(header);
            if (titleTransform != null) tab.tab_elements.Add(titleTransform);
            tab.tab_elements.Add(_body);

            void ActivateDietView()
            {
                Alliance liveAlliance = SelectedMetas.selected_alliance;
                if (!RepublicanFederation.IsFederationAlliance(liveAlliance))
                {
                    if (container.tab_default != null) container.showTab(container.tab_default);
                    return;
                }
                if (RevConfig.WideDietWindow)
                {
                    FederalDietWindow.Open(liveAlliance);
                    return;
                }
                _lastKey = null;
                container.showTab(tab);
                SyncTitleObj();
                Refresh();
                ShowDietWorldTip();
            }

            // 仅由 uiBtn.onClick 驱动 ActivateDietView，避免与 tab_action 重复触发
            tab.tab_action = new WindowMetaTabEvent();

            // 清空从模板继承的持久化 Button.onClick 监听（根治移动端点击后弹出「有趣的生物」顶部提示）
            UnityEngine.UI.Button uiBtn = button.GetComponent<UnityEngine.UI.Button>();
            if (uiBtn != null)
            {
                uiBtn.onClick = new UnityEngine.UI.Button.ButtonClickedEvent();
                uiBtn.onClick.AddListener(ActivateDietView);
            }

            AccessTools.Field(typeof(WindowMetaTab), "container")?.SetValue(tab, container);
            EditTabs(container, list => { if (!list.Contains(tab)) list.Add(tab); });
            button.SetActive(isFed);
            AccessTools.Method(typeof(WindowMetaTabButtonsContainer), "refillTabsWithContent")?.Invoke(container, null);
            LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)tabs);
        }

        public static void Refresh()
        {
            if (_body == null || !_body.gameObject.activeInHierarchy) return;
            SyncTitleObj();
            Alliance alliance = SelectedMetas.selected_alliance;
            if (!RepublicanFederation.IsFederationAlliance(alliance)) return;

            Kingdom central = RepublicanFederation.FindCentralForAlliance(alliance);
            if (central == null) return;

            List<Kingdom> members = RepublicanFederation.GetFormalMembers(central);
            List<Kingdom> protectorates = DiplomacyOverhaul.Vassals.GetVassals(central);
            int curYear = Date.getCurrentYear();
            int lastDiet = RevState.GetFedLastDiet(central);
            int terms = RevState.GetFedTerms(central);
            int ps = RevState.GetFedStructure(central);
            int pd = RevState.GetFedDefense(central);
            int pp = RevState.GetFedProtectorate(central);
            string pendingRaw = RevState.GetFedPendingBill(central);
            string lastBill = RevState.GetFedLastBill(central);
            string lastElec = RevState.GetFedLastElection(central);
            int lockMask = RevState.GetFedLockedMask(central);

            var keySb = new StringBuilder(192);
            keySb.Append(alliance.id).Append('|').Append(central.id).Append('|').Append(terms)
                 .Append('|').Append(lastDiet).Append('|').Append(curYear)
                 .Append('|').Append(ps).Append(',').Append(pd).Append(',').Append(pp).Append('|').Append(lockMask)
                 .Append('|').Append(pendingRaw).Append('|').Append(lastBill).Append('|').Append(lastElec);
            for (int i = 0; i < members.Count; i++)
                keySb.Append(',').Append(members[i].id).Append(':').Append(FederalDiet.CalcMemberSeats(members[i], members[i] == central));
            for (int i = 0; i < protectorates.Count; i++)
                keySb.Append(';').Append(protectorates[i].id).Append(':').Append((int)DiplomacyOverhaul.Integration.Get(protectorates[i]))
                     .Append(':').Append(DiplomacyOverhaul.Government.IsRepublic(protectorates[i]) ? 'R' : 'O');

            string key = keySb.ToString();
            if (key == _lastKey) return;
            _lastKey = key;

            for (int i = _body.childCount - 1; i >= 0; i--)
            {
                GameObject child = _body.GetChild(i).gameObject;
                child.SetActive(false);
                Object.Destroy(child);
            }

            float totalH = BuildPanel(central, members, protectorates, curYear, lastDiet, terms, ps, pd, pp, lastBill, lastElec);
            _body.sizeDelta = new Vector2(W, totalH);
            if (_bodyLayout != null)
            {
                _bodyLayout.minHeight = totalH;
                _bodyLayout.preferredHeight = totalH;
            }
            LayoutRebuilder.MarkLayoutForRebuild(_body);
            if (_body.parent is RectTransform parentRect)
                LayoutRebuilder.MarkLayoutForRebuild(parentRect);
        }

        static Color GetKingdomColor(Kingdom pKingdom, bool pIsCentral)
        {
            try
            {
                ColorAsset ca = pKingdom?.getColor();
                if (ca != null) return ca.getColorMain();
            }
            catch (Exception e) { RevSafety.WarnOnce("diet_tab_color", $"读取王国主题色失败，已回退默认色：{e.Message}"); }
            return pIsCentral ? Gold : YesText;
        }

        static Color ReadableColor(Color pColor)
        {
            float luma = 0.299f * pColor.r + 0.587f * pColor.g + 0.114f * pColor.b;
            return luma < 0.45f ? Color.Lerp(pColor, Color.white, (0.45f - luma) / 0.45f * 0.7f) : pColor;
        }

        static float BuildPanel(
            Kingdom pCentral, List<Kingdom> pMembers, List<Kingdom> pProtectorates,
            int pCurYear, int pLastDiet, int pTerms,
            int pStruct, int pDef, int pProt, string pLastBill, string pLastElec)
        {
            float y = 2f;
            int nextIn = Math.Max(0, RepublicanFederation.DietIntervalYears - (pCurYear - pLastDiet));
            int displayTerms = Math.Max(1, pTerms);

            var memberRows = new List<(Kingdom k, int seats, Color col)>(pMembers.Count);
            int totalSeats = 0;
            for (int i = 0; i < pMembers.Count; i++)
            {
                Kingdom m = pMembers[i];
                if (m == null || !m.isAlive()) continue;
                bool isC = m == pCentral;
                int seats = FederalDiet.CalcMemberSeats(m, isC);
                totalSeats += seats;
                memberRows.Add((m, seats, GetKingdomColor(m, isC)));
            }
            memberRows.Sort((a, b) => b.seats.CompareTo(a.seats));

            // === 1. 半圆议会席位图（沿用《外交大修》SeatLayout + Swatch） ===
            Header(_body, 0f, y, W, $"{LM.Get("rev_fed_ui_seats_header")} · {LM.Get("rev_fed_ui_total_seats").Replace("$s$", totalSeats.ToString())}", IconPath);
            y += 22f;

            const float hemiBoxH = 104f;
            RectTransform hemiCard = Sliced(_body, Slot, 0f, y, W, hemiBoxH);
            if (totalSeats > 0 && memberRows.Count > 0)
            {
                DrawHemicycle(hemiCard, memberRows, totalSeats, pCentral, displayTerms, nextIn, pProtectorates.Count);
            }
            y += hemiBoxH + 4f;

            // 上届得票摘要 + 一键召开联邦议会按钮
            if (!string.IsNullOrEmpty(pLastElec))
            {
                RectTransform elecRow = Sliced(_body, Slot, 0f, y, W, 16f);
                Text(elecRow, Fit($"{LM.Get("rev_fed_ui_last_elec")}: {pLastElec}", 6, W - 10f), 5f, 0f, W - 10f, 16f, 6, Muted, TextAnchor.MiddleCenter);
                y += 18f;
            }

            RectTransform conveneBtn = Button(_body, 0f, y, W, 18f, Slot, () =>
            {
                RevSafety.Guard("手动召开联邦议会", () =>
                {
                    Kingdom liveCentral = RepublicanFederation.FindCentralForAlliance(SelectedMetas.selected_alliance);
                    if (liveCentral != null && liveCentral.isAlive() && RevState.IsFederation(liveCentral))
                    {
                        RepublicanFederation.RunFederalDiet(liveCentral, false);
                        _lastKey = null;
                        Refresh();
                    }
                });
            });
            Frame(conveneBtn, -0.5f);
            Text(conveneBtn, LM.Get("rev_fed_ui_convene_btn"), 0f, 0f, W, 18f, 7, Gold, TextAnchor.MiddleCenter);
            y += 23f;

            // === 2. 现行联邦宪章（三档并排政策按钮 + 金框高亮 + 蓝红投票条） ===
            Header(_body, 0f, y, W, LM.Get("rev_fed_ui_charter_header"), "ui/Icons/rev_gov_federation");
            y += 22f;

            y = DrawPolicyAxis(_body, y, FedPolicyAxis.Structure, pStruct);
            y = DrawPolicyAxis(_body, y, FedPolicyAxis.Defense, pDef);
            y = DrawPolicyAxis(_body, y, FedPolicyAxis.Protectorate, pProt);

            FedPendingBill? pending = FederalDiet.GetPendingBill(pCentral);
            if (pending.HasValue)
            {
                y = DrawCompactPendingBill(_body, y, pCentral, pMembers, pCurYear, pending.Value);
            }
            else if (!string.IsNullOrEmpty(pLastBill))
            {
                y = DrawLastBillBar(_body, y, pLastBill);
            }
            y += 3f;

            // === 3. 正式加盟邦席位明细（仿《外交大修》ClanRow，可点击直达王国窗口） ===
            Header(_body, 0f, y, W, $"{LM.Get("rev_fed_ui_members_header")} ({memberRows.Count})", "ui/Icons/rev_trait_fed_central");
            y += 22f;

            for (int i = 0; i < memberRows.Count; i++)
            {
                Kingdom m = memberRows[i].k;
                int seats = memberRows[i].seats;
                Color col = memberRows[i].col;
                bool isC = m == pCentral;
                float pct = totalSeats > 0 ? (seats * 100f / totalSeats) : 0f;

                Kingdom targetKingdom = m;
                RectTransform row = Button(_body, 0f, y, W, 18f, Slot, () =>
                {
                    if (targetKingdom != null && targetKingdom.isAlive())
                    {
                        SelectedMetas.selected_kingdom = targetKingdom;
                        ScrollWindow.showWindow("kingdom");
                    }
                });
                if (isC) Frame(row, -0.5f);

                Swatch(row, 6f, 6f, 6f, col, 1f);
                string role = isC ? LM.Get("rev_fed_ui_role_central") : "";
                string decline = DiplomacyOverhaul.Cycle.Get(m) == CyclePhase.Decline ? $" [{LM.Get("rev_fed_ui_declining")}]" : "";
                string leftText = $"{m.name} {role}{decline}".Trim();
                Text(row, Fit(leftText, 7, 118f), 16f, 0f, 118f, 18f, 7, isC ? Gold : ReadableColor(col), TextAnchor.MiddleLeft);
                Text(row, $"{seats} ({pct:0}%)", W - 62f, 0f, 56f, 18f, 7, Gold, TextAnchor.MiddleRight);
                y += 20f;
            }
            y += 3f;

            // === 4. 自治保护领（列席观察 · 0 席，可点击直达王国窗口） ===
            int elevThreshold = (int)FederalDiet.GetProtectorateElevateThreshold(pProt, pDef, pStruct);
            Header(_body, 0f, y, W, $"{LM.Get("rev_fed_ui_prot_header")} ({pProtectorates.Count})", "ui/Icons/rev_plot_fed_union");
            y += 22f;

            if (pProtectorates.Count == 0)
            {
                RectTransform emptyRow = Sliced(_body, Slot, 0f, y, W, 18f);
                Text(emptyRow, $"{LM.Get("rev_fed_ui_no_prot")} ({LM.Get("rev_fed_ui_prot_observer")})", 4f, 0f, W - 8f, 18f, 6, Muted, TextAnchor.MiddleCenter);
                y += 20f;
            }
            else
            {
                for (int i = 0; i < pProtectorates.Count; i++)
                {
                    Kingdom v = pProtectorates[i];
                    if (v == null || !v.isAlive()) continue;
                    float integ = DiplomacyOverhaul.Integration.Get(v);
                    bool isRep = DiplomacyOverhaul.Government.IsRepublic(v);
                    string govTag = isRep ? LM.Get("rev_fed_ui_prot_rep") : LM.Get("rev_fed_ui_prot_old");

                    Kingdom targetProt = v;
                    RectTransform row = Button(_body, 0f, y, W, 18f, Slot, () =>
                    {
                        if (targetProt != null && targetProt.isAlive())
                        {
                            SelectedMetas.selected_kingdom = targetProt;
                            ScrollWindow.showWindow("kingdom");
                        }
                    });
                    Swatch(row, 6f, 6f, 6f, GetKingdomColor(v, false), 0.85f);
                    Text(row, Fit($"{v.name} [{govTag}]", 7, 118f), 16f, 0f, 118f, 18f, 7, isRep ? GreenText : Ink, TextAnchor.MiddleLeft);
                    Text(row, $"{integ:0}/{elevThreshold} · 0", W - 62f, 0f, 56f, 18f, 6, Muted, TextAnchor.MiddleRight);
                    y += 20f;
                }
            }

            return y + 6f;
        }

        static void DrawHemicycle(
            RectTransform pCard,
            List<(Kingdom k, int seats, Color col)> pRows,
            int pTotalSeats,
            Kingdom pCentral,
            int pTerms,
            int pNextIn,
            int pProtCount)
        {
            const float aw = W - 8f, ah = 92f;
            RectTransform area = Box(pCard, 4f, 4f, aw, ah, "hemicycle");

            // 若总席位极大，按比例缩放渲染圆点总数以保障流畅度，仍保留精确占比
            int[] segs = new int[pRows.Count];
            if (pTotalSeats <= MaxRenderedDots)
            {
                for (int i = 0; i < pRows.Count; i++) segs[i] = pRows[i].seats;
            }
            else
            {
                float scale = (float)MaxRenderedDots / pTotalSeats;
                for (int i = 0; i < pRows.Count; i++)
                    segs[i] = Math.Max(1, Mathf.RoundToInt(pRows[i].seats * scale));
            }

            List<Vector3> pts = SeatLayout(segs, aw, ah, 0f, out float dotSize, out Ring ring, out _);
            int idx = 0;
            for (int i = 0; i < pRows.Count; i++)
            {
                Color c = pRows[i].col;
                int count = segs[i];
                for (int j = 0; j < count && idx < pts.Count; j++, idx++)
                {
                    Swatch(area, pts[idx].x - dotSize / 2f, pts[idx].y - dotSize / 2f, dotSize, c, 1f);
                }
            }

            // 拱心信息：中央邦名称、届数与下届改选倒计时
            float centerW = Mathf.Max(70f, ring.rIn * 1.85f);
            float cx = ring.cx - centerW / 2f;
            Text(area, Fit(pCentral.name, 7, centerW), cx, ring.cy - 30f, centerW, 11f, 7, Gold, TextAnchor.MiddleCenter);
            Text(area, $"{LM.Get("rev_fed_ui_term").Replace("$n$", pTerms.ToString())} · {pNextIn}{LM.Get("rev_fed_ui_years")}", cx, ring.cy - 18f, centerW, 10f, 6, Muted, TextAnchor.MiddleCenter);
            Text(area, LM.Get("rev_fed_ui_counts").Replace("$m$", pRows.Count.ToString()).Replace("$p$", pProtCount.ToString()), cx, ring.cy - 8f, centerW, 9f, 6, Ink, TextAnchor.MiddleCenter);
        }

        static float DrawPolicyAxis(RectTransform pParent, float pY, FedPolicyAxis pAxis, int pCurOption)
        {
            Text(pParent, LM.Get(FederalDiet.GetAxisLocaleKey(pAxis)), 2f, pY, W - 4f, 11f, 7, Muted, TextAnchor.MiddleLeft);
            pY += 12f;

            const float gap = 3f;
            float btnW = (W - gap * 2f) / 3f;
            for (int opt = 0; opt < 3; opt++)
            {
                int targetOpt = opt;
                bool active = opt == pCurOption;
                string label = LM.Get(FederalDiet.GetOptionLocaleKey(pAxis, opt));
                RectTransform btn = Button(pParent, opt * (btnW + gap), pY, btnW, 17f, Slot, () =>
                {
                    if (active) return;
                    RevSafety.Guard("发起联邦宪章提案表决", () =>
                    {
                        Kingdom liveCentral = RepublicanFederation.FindCentralForAlliance(SelectedMetas.selected_alliance);
                        if (liveCentral != null && liveCentral.isAlive() && RevState.IsFederation(liveCentral))
                        {
                            List<Kingdom> liveMembers = RepublicanFederation.GetFormalMembers(liveCentral);
                            FederalDiet.ProposeBill(liveCentral, liveMembers, pAxis, targetOpt, liveCentral, true);
                            _lastKey = null;
                            Refresh();
                        }
                    });
                });
                if (active) Frame(btn, -0.5f);
                Text(btn, Fit(label, 6, btnW - 6f), 3f, 0f, btnW - 6f, 17f, 6, active ? Gold : Ink, TextAnchor.MiddleCenter);
            }
            return pY + 20f;
        }

        static float DrawCompactPendingBill(RectTransform pParent, float pY, Kingdom pCentral, List<Kingdom> pMembers, int pCurYear, FedPendingBill pBill)
        {
            FedBillVoteResult preview = FederalDiet.PreviewBillVote(pCentral, pMembers, pBill, out _);
            string axisName = LM.Get(FederalDiet.GetAxisLocaleKey(pBill.axis));
            string tgtName = LM.Get(FederalDiet.GetOptionLocaleKey(pBill.axis, pBill.targetOption));
            int yearsLeft = Math.Max(0, pBill.voteYear - pCurYear);

            RectTransform box = Sliced(pParent, Slot, 0f, pY, W, 48f);
            Text(box, Fit($"{axisName} → {tgtName} ({yearsLeft}{LM.Get("rev_fed_ui_years")})", 6, W - 10f), 5f, 2f, W - 10f, 10f, 6, Gold, TextAnchor.MiddleLeft);

            float barW = W - 10f;
            int total = Math.Max(1, preview.yesSeats + preview.noSeats);
            float yesW = barW * preview.yesSeats / total;
            if (yesW > 0.5f) Rect(box, 5f, 14f, yesW, 10f, YesBar);
            if (barW - yesW > 0.5f) Rect(box, 5f + yesW, 14f, barW - yesW, 10f, NoBar);
            Rect(box, 5f + barW * 0.5f - 0.5f, 13f, 1.2f, 12f, Color.white);
            Text(box, $"{LM.Get("rev_fed_ui_vote_yes")} {preview.yesSeats}", 7f, 14f, barW * 0.5f - 4f, 10f, 6, Color.white, TextAnchor.MiddleLeft);
            Text(box, $"{LM.Get("rev_fed_ui_vote_no")} {preview.noSeats}", 5f + barW * 0.5f + 2f, 14f, barW * 0.5f - 4f, 10f, 6, Color.white, TextAnchor.MiddleRight);

            float gap = 3f, bw = (W - 10f - gap * 2f) / 3f;
            RectTransform b1 = Button(box, 5f, 28f, bw, 15f, "ui/special/special_buttonRed", () =>
            {
                RevSafety.Guard("窄页签立即表决", () =>
                {
                    Kingdom liveC = RepublicanFederation.FindCentralForAlliance(SelectedMetas.selected_alliance);
                    if (liveC != null && liveC.isAlive() && RevState.IsFederation(liveC))
                    {
                        FederalDiet.VotePendingBillNow(liveC, RepublicanFederation.GetFormalMembers(liveC));
                        _lastKey = null;
                        Refresh();
                    }
                });
            });
            Text(b1, LM.Get("rev_fed_ui_vote_now"), 0f, 0f, bw, 15f, 6, Color.white, TextAnchor.MiddleCenter);

            RectTransform b2 = Button(box, 5f + bw + gap, 28f, bw, 15f, "ui/special/special_buttonGray", () =>
            {
                RevSafety.Guard("窄页签强行颁布", () =>
                {
                    Kingdom liveC = RepublicanFederation.FindCentralForAlliance(SelectedMetas.selected_alliance);
                    if (liveC != null && liveC.isAlive() && RevState.IsFederation(liveC))
                    {
                        FederalDiet.ForceEnactPendingBill(liveC, RepublicanFederation.GetFormalMembers(liveC));
                        _lastKey = null;
                        Refresh();
                    }
                });
            });
            Text(b2, LM.Get("rev_fed_ui_force_enact"), 0f, 0f, bw, 15f, 6, Color.white, TextAnchor.MiddleCenter);

            RectTransform b3 = Button(box, 5f + (bw + gap) * 2f, 28f, bw, 15f, "ui/special/special_buttonGray", () =>
            {
                RevSafety.Guard("窄页签撤回议案", () =>
                {
                    Kingdom liveC = RepublicanFederation.FindCentralForAlliance(SelectedMetas.selected_alliance);
                    if (liveC != null && liveC.isAlive() && RevState.IsFederation(liveC))
                    {
                        FederalDiet.WithdrawPendingBill(RepublicanFederation.GetFormalMembers(liveC));
                        _lastKey = null;
                        Refresh();
                    }
                });
            });
            Text(b3, LM.Get("rev_fed_ui_withdraw"), 0f, 0f, bw, 15f, 6, Color.white, TextAnchor.MiddleCenter);

            return pY + 51f;
        }

        static float DrawLastBillBar(RectTransform pParent, float pY, string pRaw)
        {
            string[] parts = pRaw.Split('|');
            if (parts.Length < 5) return pY;
            if (!int.TryParse(parts[0], out int axisIdx) ||
                !int.TryParse(parts[1], out int optIdx) ||
                !int.TryParse(parts[2], out int yesSeats) ||
                !int.TryParse(parts[3], out int noSeats)) return pY;
            bool passed = parts[4] == "1";

            FedPolicyAxis axis = (FedPolicyAxis)Mathf.Clamp(axisIdx, 0, 2);
            string optName = LM.Get(FederalDiet.GetOptionLocaleKey(axis, optIdx));
            string statusTxt = passed ? LM.Get("rev_fed_ui_bill_passed") : LM.Get("rev_fed_ui_bill_rejected");

            RectTransform box = Sliced(pParent, Slot, 0f, pY, W, 28f);
            Text(box, Fit($"{LM.Get("rev_fed_ui_last_bill")}: {optName} [{statusTxt}]", 6, W - 10f), 5f, 2f, W - 10f, 10f, 6, passed ? GreenText : NoText, TextAnchor.MiddleLeft);
            Text(box, $"{LM.Get("rev_fed_ui_vote_yes")} {yesSeats}", 5f, 12f, 80f, 9f, 6, YesText, TextAnchor.MiddleLeft);
            Text(box, $"{LM.Get("rev_fed_ui_vote_no")} {noSeats}", W - 85f, 12f, 80f, 9f, 6, NoText, TextAnchor.MiddleRight);

            int total = yesSeats + noSeats;
            if (total > 0)
            {
                float barW = W - 10f;
                float yesW = barW * yesSeats / total;
                if (yesW > 0.5f) Rect(box, 5f, 22f, yesW, 3.5f, YesBar);
                if (barW - yesW > 0.5f) Rect(box, 5f + yesW, 22f, barW - yesW, 3.5f, NoBar);
            }
            return pY + 31f;
        }
    }
}
