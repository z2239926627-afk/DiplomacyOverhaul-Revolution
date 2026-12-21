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
    /// 《外交大修》ParliamentWindow 同款宽屏双栏「联邦议会」专属窗口（v1.6.0）：
    /// - 560x330 宽屏双栏布局，自动等比缩放适配横/竖屏（复刻 KingdomTabWindow.Fit）；
    /// - 左侧完整保留 AllianceWindow 原生页签栏，支持无缝切回联盟概览/成员/统计等原生页签；
    /// - 左栏：上半部大尺寸半圆席位图 + 召开改选按钮；下半部左右分列「正式加盟邦」与「自治保护领（0席）」；
    /// - 右栏：上半部折叠式「现行联邦宪章」条目（红胶囊 + 展开三档）；下半部完整「议案」表决区（过半白线蓝红条 + 逐邦情绪表态 + 立即表决/强行颁布/撤回）。
    /// </summary>
    public static class FederalDietWindow
    {
        public const string WindowId = "rev_fed_diet_window";
        const string AllianceWindowId = "alliance";
        const string TabsName = "rev_fed_diet_tabs";
        const string IconPath = "ui/Icons/rev_plot_fed_diet";
        const string CharterIcon = "ui/Icons/vd_charter";
        const string LockIcon = "ui/Icons/vd_lock";
        const string UnlockIcon = "ui/Icons/vd_unlock";
        const string FoldOpenIcon = "ui/Icons/vd_fold_open";
        const string FoldClosedIcon = "ui/Icons/vd_fold_closed";
        const float LockW = 9f, LockH = 9f;

        const float W = 560f, H = 330f;
        const float Margin = 6f, TitleSpace = 20f;
        const float Top = 22f;
        const float LeftX = 12f, LeftW = 262f;
        const float RightX = 282f, RightW = 266f;
        const int MaxRenderedDots = 180;

        static readonly Vector2 CloseInset = new Vector2(15.8f, 7.5f);
        static readonly Color YesBar = Hex("#1e90d6");
        static readonly Color NoBar = Hex("#d5491b");
        static readonly Color YesText = Hex("#5fb8f0");
        static readonly Color NoText = Hex("#ff7a4a");
        static readonly Color GreenText = Hex("#6ee08a");
        static readonly Color RegimeText = Hex("#f5d08a");

        static ScrollWindow _window;
        static RectTransform _root;
        static Transform _tabsBar;
        static Vector3 _tabsOffset;
        static float _shift;
        static Alliance _alliance;
        static int _openAxis = -1; // -1 = 全部折叠；0/1/2 = 当前展开的宪章轴
        static string _lastKey;
        static Sprite _charterSprite;

        static void ApplyCharterSprite(RectTransform pButton)
        {
            if (pButton == null) return;
            if (_charterSprite == null)
            {
                Sprite raw = SpriteTextureLoader.getSprite("ui/special/vd_charter_button");
                Sprite red = SpriteTextureLoader.getSprite("ui/special/special_buttonRed");
                if (raw == null || red == null) return;
                _charterSprite = Sprite.Create(raw.texture, raw.rect, new Vector2(0.5f, 0.5f), red.pixelsPerUnit, 0, SpriteMeshType.FullRect,
                    new Vector4(8f, 8f, 8f, 7f));
            }
            Image img = pButton.GetComponent<Image>();
            if (img != null && _charterSprite != null)
            {
                img.sprite = _charterSprite;
                img.type = Image.Type.Sliced;
            }
        }

        public static bool IsOpen => _window != null && _window.gameObject.activeInHierarchy && ScrollWindow.isCurrentWindow(WindowId);

        public static void ResetSession()
        {
            _alliance = null;
            _lastKey = null;
            _openAxis = -1;
            if (_window != null && _window.gameObject.activeSelf)
                ScrollWindow.hideAllEvent(false);
        }

        static AllianceWindow GetAllianceWindow() =>
            ScrollWindow._all_windows.TryGetValue(AllianceWindowId, out ScrollWindow w) && w != null ? w.GetComponent<AllianceWindow>() : null;

        static void EnsureWindow()
        {
            if (_window != null) return;
            _shift = 0f;
            _window = CreateEmptyWindow(WindowId, WindowId);
            Transform background = _window.transform.Find("Background");
            background.Find("Scroll View")?.gameObject.SetActive(false);
            Image bgImg = background.GetComponent<Image>();
            if (bgImg != null) bgImg.type = Image.Type.Sliced;

            var rootGo = new GameObject("rev_fed_diet_root", typeof(RectTransform));
            _root = rootGo.GetComponent<RectTransform>();
            _root.SetParent(background, false);
            _root.anchorMin = _root.anchorMax = new Vector2(0.5f, 1f);
            _root.pivot = new Vector2(0.5f, 1f);
            _root.sizeDelta = new Vector2(W, H);
            _root.anchoredPosition = Vector2.zero;

            _window.gameObject.AddComponent<FederalDietWindowTicker>();
        }

        public static void Open(Alliance pAlliance)
        {
            if (pAlliance == null || !pAlliance.isAlive() || !RepublicanFederation.IsFederationAlliance(pAlliance)) return;
            _alliance = pAlliance;
            SelectedMetas.selected_alliance = pAlliance;
            EnsureWindow();

            bool alreadyOpen = _window.gameObject.activeSelf && ScrollWindow.isCurrentWindow(WindowId);
            LayoutWindow();
            BuildTabs();

            Kingdom central = RepublicanFederation.FindCentralForAlliance(pAlliance);
            RepublicanFederation.EnsureFederationAllianceName(pAlliance, central);
            string winTitle = pAlliance.data?.name ?? LM.Get("rev_fed_diet_title");
            LM.AddToCurrentLocale(WindowId + "_title", winTitle);
            _window.titleText?.GetComponent<LocalizedText>()?.setKeyAndUpdate(WindowId + "_title");

            _lastKey = null;
            if (!alreadyOpen) ScrollWindow.showWindow(WindowId);
            FitWindow();
            Refresh();
            FederalDietTab.ShowDietWorldTip();
        }

        static void LayoutWindow()
        {
            if (_window == null) return;
            RectTransform bg = (RectTransform)_window.transform.Find("Background");
            bg.sizeDelta = new Vector2(W, H);
            Place(_window.transform.Find("CloseBackground"), new Vector3(W / 2f - CloseInset.x, H / 2f - CloseInset.y));
            if (_window.titleText != null) Place(_window.titleText.transform, new Vector3(0f, H / 2f - 2f));
            if (_tabsBar != null) _tabsBar.localPosition = new Vector3(bg.rect.xMin, bg.rect.yMax) + _tabsOffset;
        }

        static void Place(Transform pPart, Vector3 pPos)
        {
            if (pPart == null) return;
            pPart.localPosition = pPos + (pPart.parent == _window.transform ? new Vector3(_shift, 0f) : Vector3.zero);
        }

        static void BuildTabs()
        {
            Transform background = _window.transform.Find("Background");
            Transform old = background.Find(TabsName);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            AllianceWindow allianceWin = GetAllianceWindow();
            if (allianceWin == null) return;
            FederalDietTab.Ensure(allianceWin);
            RectTransform source = allianceWin.transform.Find("Background/Tabs") as RectTransform;
            if (source == null) return;

            var holder = new GameObject(TabsName + "_holder");
            holder.SetActive(false);
            GameObject go = Object.Instantiate(source.gameObject, holder.transform);
            go.name = TabsName;
            foreach (Component c in go.GetComponentsInChildren<Component>(true))
            {
                if (c is PlatformRemover) Object.DestroyImmediate(c);
            }
            foreach (Component c in go.GetComponentsInChildren<Component>(true))
            {
                if (c is WindowMetaTab || c is WindowMetaTabButtonsContainer || c is DragOrderElement || c is ScrollableButton || c is UnityEngine.EventSystems.EventTrigger)
                    Object.DestroyImmediate(c);
            }
            foreach (Transform t in go.transform)
            {
                UnityEngine.UI.Button btn = t.GetComponent<UnityEngine.UI.Button>();
                if (btn == null) continue;
                bool self = t.name == FederalDietTab.TabName;
                Image img = t.GetComponent<Image>();
                if (img != null) img.sprite = SpriteTextureLoader.getSprite(self ? "ui/tab_button_vertical_selected" : "ui/tab_button_vertical");
                btn.onClick = new UnityEngine.UI.Button.ButtonClickedEvent();
                if (self) continue;
                string tabName = t.name;
                btn.onClick.AddListener(() => OpenAllianceTab(tabName));
            }

            RectTransform from = (RectTransform)source.parent;
            RectTransform to = (RectTransform)background;
            go.transform.SetParent(background, false);
            _tabsOffset = source.localPosition - new Vector3(from.rect.xMin, from.rect.yMax);
            _tabsBar = go.transform;
            go.transform.localPosition = new Vector3(to.rect.xMin, to.rect.yMax) + _tabsOffset;
            Object.Destroy(holder);
        }

        static void OpenAllianceTab(string pTabName)
        {
            if (_alliance == null || !_alliance.isAlive()) return;
            SelectedMetas.selected_alliance = _alliance;
            ScrollWindow.showWindow(AllianceWindowId);
            if (ScrollWindow._all_windows.TryGetValue(AllianceWindowId, out ScrollWindow win) && win != null)
            {
                win.tabs?.showTab(pTabName);
            }
        }

        static void FitWindow()
        {
            if (_window == null) return;
            Canvas canvas = _window.GetComponentInParent<Canvas>();
            Transform parent = _window.transform.parent;
            if (canvas == null || parent == null) return;
            var corners = new Vector3[4];
            ((RectTransform)canvas.transform).GetWorldCorners(corners);
            float left = parent.InverseTransformPoint(corners[0]).x;
            float right = parent.InverseTransformPoint(corners[2]).x;
            float height = parent.InverseTransformPoint(corners[2]).y - parent.InverseTransformPoint(corners[0]).y;

            RectTransform toolbar = canvas.transform.Find("WindowToolbarContainer/WindowToolbar") as RectTransform;
            UiMover mover = toolbar != null && toolbar.gameObject.activeInHierarchy ? toolbar.GetComponent<UiMover>() : null;
            if (mover != null && mover.visible)
            {
                Vector3 edge = toolbar.parent.TransformPoint(mover.initPos + new Vector3(toolbar.rect.xMax * toolbar.localScale.x, 0f));
                left = Mathf.Max(left, parent.InverseTransformPoint(edge).x);
            }

            float side = W / 2f;
            Transform bg = _window.transform.Find("Background");
            if (bg != null)
            {
                foreach (Transform c in bg)
                {
                    if (!c.gameObject.activeSelf) continue;
                    RectTransform rt = c as RectTransform;
                    if (rt == null) continue;
                    UnityEngine.Rect r = rt.rect;
                    side = Mathf.Max(side, -(c.localPosition.x + r.xMin), c.localPosition.x + r.xMax);
                }
            }
            side += Margin;
            float s = Mathf.Clamp(Mathf.Min(1f, (right - left) / (2f * side), height / (H + 2f * (TitleSpace + Margin))), 0.25f, 1f);
            float shift = Mathf.Max(0f, left - (-s * side)) / s;
            _window.transform.localScale = new Vector3(s, s, 1f);
            foreach (Transform c in _window.transform) c.localPosition += new Vector3(shift - _shift, 0f, 0f);
            _shift = shift;
        }

        internal static void Tick()
        {
            if (!IsOpen) return;
            if (_alliance == null || !_alliance.isAlive() || !RepublicanFederation.IsFederationAlliance(_alliance))
            {
                ScrollWindow.hideAllEvent(false);
                return;
            }
            Refresh();
        }

        public static void Refresh()
        {
            if (_root == null || !IsOpen) return;
            Alliance alliance = _alliance ?? SelectedMetas.selected_alliance;
            if (alliance == null || !alliance.isAlive() || !RepublicanFederation.IsFederationAlliance(alliance)) return;

            Kingdom central = RepublicanFederation.FindCentralForAlliance(alliance);
            if (central == null || !central.isAlive()) return;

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
            int lockMask = RevState.GetFedLockedMask(central);

            var sb = new StringBuilder(192);
            sb.Append(alliance.id).Append('|').Append(central.id).Append('|').Append(terms)
              .Append('|').Append(lastDiet).Append('|').Append(curYear).Append('|').Append(_openAxis)
              .Append('|').Append(ps).Append(',').Append(pd).Append(',').Append(pp).Append('|').Append(lockMask)
              .Append('|').Append(pendingRaw).Append('|').Append(lastBill);
            for (int i = 0; i < members.Count; i++)
                sb.Append(',').Append(members[i].id).Append(':').Append(FederalDiet.CalcMemberSeats(members[i], members[i] == central));
            for (int i = 0; i < protectorates.Count; i++)
                sb.Append(';').Append(protectorates[i].id).Append(':').Append((int)DiplomacyOverhaul.Integration.Get(protectorates[i]))
                  .Append(':').Append(DiplomacyOverhaul.Government.IsRepublic(protectorates[i]) ? 'R' : 'O');
            FedPendingBill? previewBill = FederalDiet.GetPendingBill(central);
            if (previewBill.HasValue)
            {
                FedBillVoteResult prev = FederalDiet.PreviewBillVote(central, members, previewBill.Value, out _);
                sb.Append("|P:").Append(prev.yesSeats).Append(':').Append(prev.noSeats);
            }

            string key = sb.ToString();
            if (key == _lastKey) return;
            _lastKey = key;

            for (int i = _root.childCount - 1; i >= 0; i--)
            {
                GameObject child = _root.GetChild(i).gameObject;
                child.SetActive(false);
                Object.Destroy(child);
            }

            BuildDualColumn(central, members, protectorates, curYear, lastDiet, terms, ps, pd, pp, lastBill);
        }

        static Color GetKingdomColor(Kingdom pKingdom, bool pIsCentral)
        {
            try
            {
                ColorAsset ca = pKingdom?.getColor();
                if (ca != null) return ca.getColorMain();
            }
            catch (Exception e) { RevSafety.WarnOnce("diet_win_color", $"读取王国主题色失败，已回退默认色：{e.Message}"); }
            return pIsCentral ? Gold : YesText;
        }

        static Color ReadableColor(Color pColor)
        {
            float luma = 0.299f * pColor.r + 0.587f * pColor.g + 0.114f * pColor.b;
            return luma < 0.45f ? Color.Lerp(pColor, Color.white, (0.45f - luma) / 0.45f * 0.7f) : pColor;
        }

        static void BuildDualColumn(
            Kingdom pCentral, List<Kingdom> pMembers, List<Kingdom> pProtectorates,
            int pCurYear, int pLastDiet, int pTerms,
            int pStruct, int pDef, int pProt, string pLastBill)
        {
            // 顶部政体副标题（对齐《外交大修》ParliamentWindow 的「单一共和制」副标题位置）
            Text(_root, LM.Get("rev_regime_federation"), 0f, 8f, W, 12f, 7, RegimeText, TextAnchor.MiddleCenter);

            // 整理正式加盟邦席位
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

            int nextIn = Math.Max(0, RepublicanFederation.DietIntervalYears - (pCurYear - pLastDiet));
            int displayTerms = Math.Max(1, pTerms);
            FedPendingBill? pending = FederalDiet.GetPendingBill(pCentral);

            // ============================================================
            // 左栏：上半部大尺寸半圆席位图 + 下半部左右分列（加盟邦 | 保护领）
            // ============================================================
            Header(_root, LeftX, Top, LeftW, $"{LM.Get("rev_fed_diet_title")} · {LM.Get("rev_fed_ui_total_seats").Replace("$s$", totalSeats.ToString())}", IconPath);

            const float hemiY = Top + 22f, hemiH = 136f;
            RectTransform hemiCard = Sliced(_root, Slot, LeftX, hemiY, LeftW, hemiH);
            if (totalSeats > 0 && memberRows.Count > 0)
            {
                DrawWideHemicycle(hemiCard, LeftW, hemiH, memberRows, totalSeats, pCentral, displayTerms, nextIn, pProtectorates.Count);
            }

            // 右上角紧凑「召开改选」按钮（嵌入半圆卡片右上角，不占额外纵向空间）
            RectTransform electBtn = Button(hemiCard, LeftW - 56f, 5f, 51f, 14f, "ui/special/special_buttonGray", () =>
            {
                RevSafety.Guard("宽屏议会召开改选", () =>
                {
                    Kingdom liveCentral = RepublicanFederation.FindCentralForAlliance(_alliance);
                    if (liveCentral != null && liveCentral.isAlive() && RevState.IsFederation(liveCentral))
                    {
                        RepublicanFederation.RunFederalDiet(liveCentral, false);
                        _lastKey = null;
                        Refresh();
                    }
                });
            });
            Frame(electBtn, -0.5f);
            Text(electBtn, LM.Get("rev_fed_ui_convene_short"), 0f, 0f, 51f, 14f, 6, Gold, TextAnchor.MiddleCenter);

            // 左下分栏：左侧正式加盟邦（134px） | 右侧自治保护领（124px）
            const float lowerY = hemiY + hemiH + 6f;
            const float lowerH = H - lowerY - 12f;
            const float memW = 134f, protGap = 4f, protX = LeftX + memW + protGap, protW = LeftW - memW - protGap;

            BuildMembersColumn(LeftX, lowerY, memW, lowerH, memberRows, pCentral);
            BuildProtectoratesColumn(protX, lowerY, protW, lowerH, pProtectorates, pProt, pDef, pStruct);

            // ============================================================
            // 右栏：上半部折叠式「现行联邦宪章」 + 下半部「议案」表决区
            // ============================================================
            Header(_root, RightX, Top, RightW, LM.Get("rev_fed_ui_charter_header"), "ui/Icons/rev_gov_federation");
            const float polY = Top + 22f, polH = 122f;
            BuildFoldablePolicies(RightX, polY, RightW, polH, pCentral, pStruct, pDef, pProt, pending);

            const float billHeadY = polY + polH + 6f;
            Header(_root, RightX, billHeadY, RightW, LM.Get("rev_fed_ui_bill_header"), IconPath);
            const float billY = billHeadY + 22f;
            const float billH = H - billY - 12f;
            BuildBillPanel(RightX, billY, RightW, billH, pCentral, pMembers, pCurYear, pending, pLastBill);
        }

        static void DrawWideHemicycle(
            RectTransform pCard, float pW, float pH,
            List<(Kingdom k, int seats, Color col)> pRows,
            int pTotalSeats, Kingdom pCentral, int pTerms, int pNextIn, int pProtCount)
        {
            float aw = pW - 8f, ah = pH - 8f;
            RectTransform area = Box(pCard, 4f, 4f, aw, ah, "hemicycle_wide");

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

            float centerW = Mathf.Max(92f, ring.rIn * 1.9f);
            float cx = ring.cx - centerW / 2f;
            Text(area, UiKit.Fit(pCentral.name, 8, centerW), cx, ring.cy - 36f, centerW, 13f, 8, Gold, TextAnchor.MiddleCenter);
            Text(area, $"{LM.Get("rev_fed_ui_term").Replace("$n$", pTerms.ToString())} · {pNextIn}{LM.Get("rev_fed_ui_years")}", cx, ring.cy - 22f, centerW, 10f, 6, Muted, TextAnchor.MiddleCenter);
            Text(area, LM.Get("rev_fed_ui_counts").Replace("$m$", pRows.Count.ToString()).Replace("$p$", pProtCount.ToString()), cx, ring.cy - 11f, centerW, 10f, 6, Ink, TextAnchor.MiddleCenter);
        }

        static void BuildMembersColumn(float pX, float pY, float pW, float pH, List<(Kingdom k, int seats, Color col)> pRows, Kingdom pCentral)
        {
            RectTransform box = Sliced(_root, Slot, pX, pY, pW, pH);
            Text(box, $"{LM.Get("rev_fed_ui_members_short")} ({pRows.Count})", 5f, 3f, pW - 10f, 11f, 6, HeaderGold, TextAnchor.MiddleLeft);

            float listY = 16f, listH = pH - 19f;
            float rowH = 15f, gap = 2f;
            float contentH = Math.Max(listH, pRows.Count * (rowH + gap) + 2f);
            RectTransform content = Scroll(box, "scroll_fed_members", 3f, listY, pW - 6f, listH, contentH);

            float y = 0f;
            float itemW = pW - 12f;
            for (int i = 0; i < pRows.Count; i++)
            {
                Kingdom m = pRows[i].k;
                int seats = pRows[i].seats;
                Color col = pRows[i].col;
                bool isC = m == pCentral;

                Kingdom target = m;
                RectTransform row = Button(content, 0f, y, itemW, rowH, "ui/special/windowInnerSlicedRound", () =>
                {
                    if (target != null && target.isAlive())
                    {
                        SelectedMetas.selected_kingdom = target;
                        ScrollWindow.showWindow("kingdom");
                    }
                });
                if (isC) Frame(row, -0.5f);
                Swatch(row, 4f, 4.5f, 5.5f, col, 1f);
                string tag = isC ? "★" : "";
                Text(row, UiKit.Fit(tag + m.name, 6, itemW - 38f), 12f, 0f, itemW - 38f, rowH, 6, isC ? Gold : ReadableColor(col), TextAnchor.MiddleLeft);
                Text(row, seats.ToString(), itemW - 26f, 0f, 22f, rowH, 6, Gold, TextAnchor.MiddleRight);
                y += rowH + gap;
            }
        }

        static void BuildProtectoratesColumn(float pX, float pY, float pW, float pH, List<Kingdom> pProtectorates, int pProtPolicy, int pDefPolicy, int pStructPolicy)
        {
            RectTransform box = Sliced(_root, Slot, pX, pY, pW, pH);
            Text(box, $"{LM.Get("rev_fed_ui_prot_short")} ({pProtectorates.Count})", 5f, 3f, pW - 10f, 11f, 6, Muted, TextAnchor.MiddleLeft);

            float listY = 16f, listH = pH - 19f;
            int elevThreshold = (int)FederalDiet.GetProtectorateElevateThreshold(pProtPolicy, pDefPolicy, pStructPolicy);

            if (pProtectorates.Count == 0)
            {
                Text(box, $"{LM.Get("rev_fed_ui_no_prot")}\n({LM.Get("rev_fed_ui_prot_observer")})", 5f, listY + 12f, pW - 10f, 32f, 6, Muted, TextAnchor.MiddleCenter);
                return;
            }

            float rowH = 15f, gap = 2f;
            float contentH = Math.Max(listH, pProtectorates.Count * (rowH + gap) + 2f);
            RectTransform content = Scroll(box, "scroll_fed_prots", 3f, listY, pW - 6f, listH, contentH);

            float y = 0f;
            float itemW = pW - 12f;
            for (int i = 0; i < pProtectorates.Count; i++)
            {
                Kingdom v = pProtectorates[i];
                if (v == null || !v.isAlive()) continue;
                float integ = DiplomacyOverhaul.Integration.Get(v);
                bool isRep = DiplomacyOverhaul.Government.IsRepublic(v);

                Kingdom target = v;
                RectTransform row = Button(content, 0f, y, itemW, rowH, "ui/special/windowInnerSlicedRound", () =>
                {
                    if (target != null && target.isAlive())
                    {
                        SelectedMetas.selected_kingdom = target;
                        ScrollWindow.showWindow("kingdom");
                    }
                });
                Swatch(row, 4f, 4.5f, 5.5f, GetKingdomColor(v, false), 0.8f);
                Text(row, UiKit.Fit(v.name, 6, itemW - 44f), 12f, 0f, itemW - 44f, rowH, 6, isRep ? GreenText : Ink, TextAnchor.MiddleLeft);
                Text(row, $"{integ:0}/{elevThreshold}", itemW - 32f, 0f, 28f, rowH, 6, Muted, TextAnchor.MiddleRight);
                y += rowH + gap;
            }
        }

        static void BuildFoldablePolicies(
            float pX, float pY, float pW, float pH,
            Kingdom pCentral, int pStruct, int pDef, int pProt, FedPendingBill? pPending)
        {
            var axes = new[]
            {
                (FedPolicyAxis.Structure, pStruct, "ui/Icons/rev_gov_federation"),
                (FedPolicyAxis.Defense, pDef, "ui/Icons/rev_war_counter"),
                (FedPolicyAxis.Protectorate, pProt, "ui/Icons/rev_plot_fed_union"),
            };

            float contentH = 0f;
            for (int i = 0; i < axes.Length; i++) contentH += (_openAxis == i ? 42f : 22f) + 3f;
            RectTransform content = Scroll(_root, "scroll_fed_policies", pX, pY, pW, pH, Math.Max(pH, contentH));

            float y = 0f;
            float rowW = pW - 8f;
            for (int i = 0; i < axes.Length; i++)
            {
                int axisIdx = i;
                FedPolicyAxis axis = axes[i].Item1;
                int current = axes[i].Item2;
                string icon = axes[i].Item3;
                bool open = _openAxis == axisIdx;
                float h = open ? 42f : 22f;

                RectTransform slot = Sliced(content, "ui/special/windowInnerSlicedRound", 0f, y, rowW, h);
                RectTransform head = Button(slot, 0f, 0f, rowW, 22f, null, () =>
                {
                    _openAxis = _openAxis == axisIdx ? -1 : axisIdx;
                    _lastKey = null;
                    Refresh();
                });

                bool locked = FederalDiet.IsAxisLocked(pCentral, axis);
                Icon(head, icon, 5f, 4f, 14f);
                string axisName = LM.Get(FederalDiet.GetAxisLocaleKey(axis));
                Text(head, axisName, 23f, 0f, 92f, 22f, 7, Ink, TextAnchor.MiddleLeft);

                if (locked)
                {
                    float cx = 23f + Measure(axisName, 7) + 3f;
                    Sprite cSprite = SpriteTextureLoader.getSprite(CharterIcon);
                    if (cSprite != null) Picture(head, cSprite, cx, 3.5f, 13f, 14f);
                    Text(head, LM.Get("rev_fed_ui_charter_locked"), cx + 15f, 0f, 36f, 22f, 6, Gold, TextAnchor.MiddleLeft);
                }

                string curName = LM.Get(FederalDiet.GetOptionLocaleKey(axis, current));
                float pillW = Mathf.Clamp(Measure(curName, 6) + 14f, 48f, 96f);
                RectTransform pill = Sliced(head, "ui/special/special_buttonRed", rowW - 22f - pillW, 4f, pillW, 14f);
                if (locked) ApplyCharterSprite(pill);
                Text(pill, curName, 0f, 0f, pillW, 14f, 6, Color.white, TextAnchor.MiddleCenter);

                Sprite foldSprite = SpriteTextureLoader.getSprite(open ? FoldOpenIcon : FoldClosedIcon);
                if (foldSprite != null)
                    Picture(head, foldSprite, rowW - 15f, 6.5f, 9f, 9f);
                else
                    Text(head, open ? "▲" : "▼", rowW - 18f, 0f, 14f, 22f, 6, Muted, TextAnchor.MiddleCenter);

                if (open)
                {
                    int lockOpt = pPending.HasValue && pPending.Value.axis == axis ? pPending.Value.targetOption : current;
                    float ow = (rowW - 10f - 4f * 2f) / 3f;
                    for (int o = 0; o < 3; o++)
                    {
                        int targetOpt = o;
                        bool isCur = o == current;
                        bool isPendingOpt = pPending.HasValue && pPending.Value.axis == axis && pPending.Value.targetOption == o;
                        bool showLock = o == lockOpt;
                        string optLabel = LM.Get(FederalDiet.GetOptionLocaleKey(axis, o));
                        RectTransform ob = Button(slot, 5f + o * (ow + 4f), 23f, ow, 15f,
                            isCur ? "ui/special/special_buttonRed" : "ui/special/special_buttonGray", () =>
                            {
                                if (isCur || locked) return;
                                RevSafety.Guard("宽屏议会提出宪章议案", () =>
                                {
                                    Kingdom liveCentral = RepublicanFederation.FindCentralForAlliance(_alliance);
                                    if (liveCentral != null && liveCentral.isAlive() && RevState.IsFederation(liveCentral))
                                    {
                                        List<Kingdom> liveMembers = RepublicanFederation.GetFormalMembers(liveCentral);
                                        FederalDiet.ProposeBill(liveCentral, liveMembers, axis, targetOpt, liveCentral, true);
                                        _lastKey = null;
                                        Refresh();
                                    }
                                });
                            });
                        if (locked && isCur) ApplyCharterSprite(ob);
                        if (isPendingOpt) Frame(ob, -1f);
                        float textW = showLock ? ow - LockW - 8f : ow - 4f;
                        Text(ob, UiKit.Fit(optLabel, 6, textW), 2f, 0f, textW, 15f, 6, Color.white, TextAnchor.MiddleCenter);

                        if (showLock)
                        {
                            bool isLockedState = locked && isCur;
                            RectTransform lb = Button(ob, ow - LockW - 7f, 0f, LockW + 7f, 15f, null, () =>
                            {
                                RevSafety.Guard("联邦宪章锁定切换", () =>
                                {
                                    Kingdom liveCentral = RepublicanFederation.FindCentralForAlliance(_alliance);
                                    if (liveCentral != null && liveCentral.isAlive() && RevState.IsFederation(liveCentral))
                                    {
                                        FederalDiet.ToggleLockOption(liveCentral, RepublicanFederation.GetFormalMembers(liveCentral), axis, targetOpt);
                                        _lastKey = null;
                                        Refresh();
                                    }
                                });
                            });
                            Sprite lockSp = SpriteTextureLoader.getSprite(isLockedState ? LockIcon : UnlockIcon);
                            if (lockSp != null) Picture(lb, lockSp, 2f, (15f - LockH) / 2f, LockW, LockH);
                            TipButton lTip = lb.gameObject.AddComponent<TipButton>();
                            lTip.showOnClick = false;
                            lTip.textOnClick = isLockedState ? "rev_fed_ui_unlock" : "rev_fed_ui_lock";
                            lTip.textOnClickDescription = isLockedState ? "rev_fed_ui_unlock_desc" : "rev_fed_ui_lock_desc";
                            lTip.text_description_2 = "";
                        }
                    }
                }
                y += h + 3f;
            }
        }

        static void BuildBillPanel(
            float pX, float pY, float pW, float pH,
            Kingdom pCentral, List<Kingdom> pMembers, int pCurYear,
            FedPendingBill? pPending, string pLastBill)
        {
            RectTransform card = Sliced(_root, Slot, pX, pY, pW, pH);
            if (!pPending.HasValue)
            {
                Text(card, LM.Get("rev_fed_ui_no_bill"), 8f, 18f, pW - 16f, 14f, 7, Muted, TextAnchor.MiddleCenter);
                Text(card, LM.Get("rev_fed_ui_no_bill_hint"), 10f, 34f, pW - 20f, 26f, 6, Muted, TextAnchor.MiddleCenter);

                if (!string.IsNullOrEmpty(pLastBill))
                {
                    DrawLastBillSummary(card, 6f, 64f, pW - 12f, pLastBill);
                }

                // 底部保留「立即召开联邦议会」按钮
                RectTransform convBtn = Button(card, 8f, pH - 22f, pW - 16f, 16f, "ui/special/special_buttonRed", () =>
                {
                    RevSafety.Guard("议案空态召开联邦议会", () =>
                    {
                        Kingdom liveCentral = RepublicanFederation.FindCentralForAlliance(_alliance);
                        if (liveCentral != null && liveCentral.isAlive() && RevState.IsFederation(liveCentral))
                        {
                            RepublicanFederation.RunFederalDiet(liveCentral, false);
                            _lastKey = null;
                            Refresh();
                        }
                    });
                });
                Text(convBtn, LM.Get("rev_fed_ui_convene_btn"), 0f, 0f, pW - 16f, 16f, 7, Color.white, TextAnchor.MiddleCenter);
                return;
            }

            FedPendingBill bill = pPending.Value;
            FedBillVoteResult preview = FederalDiet.PreviewBillVote(pCentral, pMembers, bill, out List<FedMemberVote> breakdown);
            int curOpt = FederalDiet.GetCurrentOption(pCentral, bill.axis);
            string axisName = LM.Get(FederalDiet.GetAxisLocaleKey(bill.axis));
            string curName = LM.Get(FederalDiet.GetOptionLocaleKey(bill.axis, curOpt));
            string tgtName = LM.Get(FederalDiet.GetOptionLocaleKey(bill.axis, bill.targetOption));
            int yearsLeft = Math.Max(0, bill.voteYear - pCurYear);

            // 第 1 行：议案标题 + 提案者与倒计时
            string leftTitle = $"{axisName}: {curName} → {tgtName}";
            string rightMeta = $"{LM.Get("rev_fed_ui_proposed_by").Replace("$k$", preview.proposerName)} · {LM.Get("rev_fed_ui_vote_in").Replace("$y$", yearsLeft.ToString())}";
            Text(card, UiKit.Fit(leftTitle, 6, pW - 106f), 6f, 4f, pW - 106f, 12f, 6, Ink, TextAnchor.MiddleLeft);
            Text(card, UiKit.Fit(rightMeta, 6, 98f), pW - 102f, 4f, 96f, 12f, 6, Muted, TextAnchor.MiddleRight);

            // 第 2 行：蓝红席位进度条 + 中间 50% 通过门槛白线（精准复刻外交大修议案条）
            const float barY = 18f, barH = 12f;
            float barW = pW - 12f;
            int total = Math.Max(1, preview.yesSeats + preview.noSeats);
            float yesW = barW * preview.yesSeats / total;
            if (yesW > 0.5f) Rect(card, 6f, barY, yesW, barH, YesBar);
            if (barW - yesW > 0.5f) Rect(card, 6f + yesW, barY, barW - yesW, barH, NoBar);
            // 50% 过半白竖标
            Rect(card, 6f + barW * 0.5f - 0.5f, barY - 1f, 1.2f, barH + 2f, Color.white);
            Text(card, $"{LM.Get("rev_fed_ui_vote_yes")} {preview.yesSeats}", 9f, barY, barW * 0.5f - 6f, barH, 6, Color.white, TextAnchor.MiddleLeft);
            Text(card, $"{LM.Get("rev_fed_ui_vote_no")} {preview.noSeats}", 6f + barW * 0.5f + 3f, barY, barW * 0.5f - 6f, barH, 6, Color.white, TextAnchor.MiddleRight);

            // 第 3 块：可滚动逐邦投票意向明细（带色块 + 邦名 + 席位 + 笑脸/怒脸 + 赞成/反对）
            const float listY = 33f;
            float listH = pH - listY - 24f;
            const float rowH = 12f;
            float contentH = Math.Max(listH, breakdown.Count * rowH + 2f);
            RectTransform listContent = Scroll(card, "scroll_fed_bill_votes", 4f, listY, pW - 8f, listH, contentH);
            float rw = pW - 14f;
            for (int i = 0; i < breakdown.Count; i++)
            {
                FedMemberVote mv = breakdown[i];
                float ry = i * rowH;
                Color c = GetKingdomColor(mv.kingdom, mv.isCentral);
                Swatch(listContent, 4f, ry + 3f, 5f, c, 1f);
                string nm = mv.isCentral ? "★" + mv.kingdom.name : mv.kingdom.name;
                Text(listContent, UiKit.Fit(nm, 6, rw - 88f), 12f, ry, rw - 88f, rowH, 6, mv.isCentral ? Gold : ReadableColor(c), TextAnchor.MiddleLeft);
                Text(listContent, mv.seats.ToString(), rw - 74f, ry, 26f, rowH, 6, Gold, TextAnchor.MiddleRight);
                Icon(listContent, mv.voteYes ? "ui/Icons/iconMoodHappy" : "ui/Icons/iconMoodAngry", rw - 44f, ry + 2f, 8f);
                Text(listContent, LM.Get(mv.voteYes ? "rev_fed_ui_vote_yes" : "rev_fed_ui_vote_no"), rw - 34f, ry, 30f, rowH, 6, mv.voteYes ? YesText : NoText, TextAnchor.MiddleRight);
            }

            // 底部三枚操作按钮：立即表决（红） | 强行颁布（灰） | 撤回（灰）
            float btnY = pH - 20f;
            float gap = 4f;
            float bw1 = (pW - 12f - gap * 2f) * 0.42f;
            float bw2 = (pW - 12f - gap * 2f) * 0.34f;
            float bw3 = (pW - 12f - gap * 2f) - bw1 - bw2;

            RectTransform bVote = Button(card, 6f, btnY, bw1, 16f, "ui/special/special_buttonRed", () =>
            {
                RevSafety.Guard("立即表决联邦议案", () =>
                {
                    Kingdom liveCentral = RepublicanFederation.FindCentralForAlliance(_alliance);
                    if (liveCentral != null && liveCentral.isAlive() && RevState.IsFederation(liveCentral))
                    {
                        FederalDiet.VotePendingBillNow(liveCentral, RepublicanFederation.GetFormalMembers(liveCentral));
                        _lastKey = null;
                        Refresh();
                    }
                });
            });
            Text(bVote, LM.Get("rev_fed_ui_vote_now"), 0f, 0f, bw1, 16f, 6, Color.white, TextAnchor.MiddleCenter);

            RectTransform bForce = Button(card, 6f + bw1 + gap, btnY, bw2, 16f, "ui/special/special_buttonGray", () =>
            {
                RevSafety.Guard("强行颁布联邦议案", () =>
                {
                    Kingdom liveCentral = RepublicanFederation.FindCentralForAlliance(_alliance);
                    if (liveCentral != null && liveCentral.isAlive() && RevState.IsFederation(liveCentral))
                    {
                        FederalDiet.ForceEnactPendingBill(liveCentral, RepublicanFederation.GetFormalMembers(liveCentral));
                        _lastKey = null;
                        Refresh();
                    }
                });
            });
            Text(bForce, LM.Get("rev_fed_ui_force_enact"), 0f, 0f, bw2, 16f, 6, Color.white, TextAnchor.MiddleCenter);

            RectTransform bWithdraw = Button(card, 6f + bw1 + bw2 + gap * 2f, btnY, bw3, 16f, "ui/special/special_buttonGray", () =>
            {
                RevSafety.Guard("撤回联邦议案", () =>
                {
                    Kingdom liveCentral = RepublicanFederation.FindCentralForAlliance(_alliance);
                    if (liveCentral != null && liveCentral.isAlive() && RevState.IsFederation(liveCentral))
                    {
                        FederalDiet.WithdrawPendingBill(RepublicanFederation.GetFormalMembers(liveCentral));
                        _lastKey = null;
                        Refresh();
                    }
                });
            });
            Text(bWithdraw, LM.Get("rev_fed_ui_withdraw"), 0f, 0f, bw3, 16f, 6, Color.white, TextAnchor.MiddleCenter);
        }

        static void DrawLastBillSummary(RectTransform pParent, float pX, float pY, float pW, string pRaw)
        {
            string[] parts = pRaw.Split('|');
            if (parts.Length < 5) return;
            if (!int.TryParse(parts[0], out int axisIdx) ||
                !int.TryParse(parts[1], out int optIdx) ||
                !int.TryParse(parts[2], out int yesSeats) ||
                !int.TryParse(parts[3], out int noSeats)) return;
            bool passed = parts[4] == "1";

            FedPolicyAxis axis = (FedPolicyAxis)Mathf.Clamp(axisIdx, 0, 2);
            string optName = LM.Get(FederalDiet.GetOptionLocaleKey(axis, optIdx));
            string statusTxt = passed ? LM.Get("rev_fed_ui_bill_passed") : LM.Get("rev_fed_ui_bill_rejected");

            RectTransform box = Sliced(pParent, "ui/special/windowInnerSlicedRound", pX, pY, pW, 24f);
            Text(box, UiKit.Fit($"{LM.Get("rev_fed_ui_last_bill")}: {optName} [{statusTxt}] ({yesSeats}:{noSeats})", 6, pW - 10f), 5f, 2f, pW - 10f, 11f, 6, passed ? GreenText : NoText, TextAnchor.MiddleLeft);
            int total = Math.Max(1, yesSeats + noSeats);
            float bw = pW - 10f;
            float yw = bw * yesSeats / total;
            if (yw > 0.5f) Rect(box, 5f, 16f, yw, 3.5f, YesBar);
            if (bw - yw > 0.5f) Rect(box, 5f + yw, 16f, bw - yw, 3.5f, NoBar);
        }
    }

    public class FederalDietWindowTicker : MonoBehaviour
    {
        float _timer;

        void Update()
        {
            _timer -= Time.unscaledDeltaTime;
            if (_timer > 0f) return;
            _timer = 0.5f;
            FederalDietWindow.Tick();
        }
    }
}
