using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.Str;

namespace BoscaliSummer.Features.Command.Presentation;

// INTEL tab (A-Theater.dc.html): Balance of forces Us-vs-Them split bars, dense Enemy fronts table, Active modifiers with On us / On them switch + pager.
internal sealed partial class StrMfdPanel
{
    private static readonly string[] BalanceKeys =
    {
        "Territory", "Airbases", "Regiments", "Units", "Readiness", "Supply", "Morale", "Offensives",
    };

    private static readonly string[] BalanceHelp =
    {
        "Zones each side holds.",
        "Airbases each side holds.",
        "Regiments in the field.",
        "Ground units across all regiments.",
        "Average readiness of each side's regiments.",
        "Average supply across each side's zones.",
        "Home-front morale of each side.",
        "Offensives staging or under way.",
    };

    private static readonly AvIcon[] BalanceIcons =
    {
        AvIcon.Territory, AvIcon.Runway, AvIcon.Shield, AvIcon.Tank,
        AvIcon.Gauge, AvIcon.Truck, AvIcon.Flame, AvIcon.Swords,
    };

    private static readonly string[] ModifierSides = { "ON US", "ON THEM" };

    private AvRow cabinetAlert;
    private StrCardBanner eventBanner;
    private readonly StrBalanceBarRow[] balanceRows = new StrBalanceBarRow[8];
    private StrSectionBar enemyFrontsSection;
    private StrEnemyFrontTableDeck enemyFrontTable;
    private AvSegmented modifierSideStrip;
    private StrModifierTableDeck modifierTable;
    private StrWarAssetsStrip warAssetsStrip;

    private readonly List<WarModifierRow> filteredModifiers = new List<WarModifierRow>(16);
    private bool showEnemyModifiers;
    private int modifierPage;

    private void ComposeIntelTab(AvConsole console)
    {
        AvFlow page = console.Page(TabIntel);

        cabinetAlert = Live(TabIntel, page.Add(new AvRow(page.Content)));
        cabinetAlert.Help = "The cabinet is waiting on a decision. Answer it on FACTION › POLITICS.";
        AvControl decide = cabinetAlert.AddTrailing(new AvControl.Spec("DECIDE", () => AvConsole.Open("FAC", "POLITICS"), AvButtonStyle.Primary, AvIcon.ArrowRight, iconRight: true));
        decide.SingleLine();
        decide.Help = "Open FACTION › POLITICS to answer the cabinet.";

        eventBanner = Live(TabIntel, page.Add(new StrCardBanner(page.Content)));

        Live(TabIntel, page.Add(new StrBalanceHeader(page.Content)));
        for (int i = 0; i < BalanceKeys.Length; i++)
        {
            balanceRows[i] = Live(TabIntel, page.Add(new StrBalanceBarRow(page.Content, BalanceKeys[i], BalanceIcons[i])));
            balanceRows[i].Help = BalanceHelp[i] + " Blue is our share, red is theirs.";
        }

        enemyFrontsSection = Live(TabIntel, page.Add(new StrSectionBar(page.Content, "Enemy fronts", string.Empty, AvIcon.Flag)));
        enemyFrontTable = Live(TabIntel, page.Add(new StrEnemyFrontTableDeck(page.Content, FocusEnemyFront)));

        modifierSideStrip = Live(TabIntel, page.Add(new AvSegmented(page.Content, "Active modifiers", ModifierSides,
            () => showEnemyModifiers ? 1 : 0,
            idx =>
            {
                showEnemyModifiers = idx == 1;
                modifierPage = 0;
                Refresh();
            })));
        modifierTable = Live(TabIntel, page.Add(new StrModifierTableDeck(page.Content, StepModifierPage)));

        warAssetsStrip = Live(TabIntel, page.Add(new StrWarAssetsStrip(page.Content)));

        console.Orders(TabIntel,
            "The war at a glance: balance of forces, enemy fronts, and active modifiers. Click an enemy front to locate it on the map.");
    }

    private void ClearIntelParts()
    {
        cabinetAlert = null;
        eventBanner = null;
        for (int i = 0; i < balanceRows.Length; i++) balanceRows[i] = null;
        enemyFrontsSection = null;
        enemyFrontTable = null;
        modifierSideStrip = null;
        modifierTable = null;
        warAssetsStrip = null;
        filteredModifiers.Clear();
        showEnemyModifiers = false;
        modifierPage = 0;
    }

    private void StepModifierPage(int delta)
    {
        modifierPage = Mathf.Max(0, modifierPage + delta);
        Refresh();
    }

    private void RenderIntelPage(in WarSnapshotView snap, byte side)
    {
        float now = snap.GameTime;

        WarCabinetCardView card = WarState.GetCabinetCard(side);
        bool pending = card.Valid && card.ChosenIndex < 0;
        cabinetAlert.SetShown(pending);
        if (pending)
            cabinetAlert.Set("Cabinet decision", StrUiKit.MixedTitle(card.Title), AvNum.Clock(Mathf.Ceil(Mathf.Max(0f, card.ExpiresAt - now))), AvState.Caution);

        WarWorldEventView ev = snap.ActiveWorldEvent;
        eventBanner.SetShown(ev.Active);
        if (ev.Active)
        {
            string target = ev.TargetSide == 0 ? "Whole theater" : ev.TargetSide == side ? "Our side" : "Enemy side";
            eventBanner.Bind(ev.PosterId, StrUiKit.MixedTitle(ev.Title), ev.Summary + " · " + target,
                AvNum.Clock(Mathf.Ceil(Mathf.Max(0f, ev.EndsAt - now))), AvState.Info, AvIcon.AlertTriangle);
        }

        byte enemy = WarIntel.EnemyOf(in snap, side);
        bool known = enemy != 0;
        WarSideTally us = WarIntel.Tally(in snap, side);
        WarSideTally them = known ? WarIntel.Tally(in snap, enemy) : default;
        float moraleUs = WarState.GetMorale(side);
        float moraleThem = known ? WarState.GetMorale(enemy) : 0f;

        BindBalance(0, us.Zones, them.Zones, Whole(us.Zones), Whole(them.Zones), known);
        BindBalance(1, us.Airbases, them.Airbases, Whole(us.Airbases), Whole(them.Airbases), known);
        BindBalance(2, us.Regiments, them.Regiments, Whole(us.Regiments), Whole(them.Regiments), known);
        BindBalance(3, us.Units, them.Units, Whole(us.Units), Whole(them.Units), known);
        BindBalance(4, us.Readiness01, them.Readiness01, AvNum.PercentWhole(us.Readiness01), AvNum.PercentWhole(them.Readiness01), known);
        BindBalance(5, us.Supply01, them.Supply01, AvNum.PercentWhole(us.Supply01), AvNum.PercentWhole(them.Supply01), known);
        BindBalance(6, moraleUs, moraleThem, AvNum.PercentWhole(moraleUs / 100f), AvNum.PercentWhole(moraleThem / 100f), known);
        BindBalance(7, us.Offensives, them.Offensives, Whole(us.Offensives), Whole(them.Offensives), known);

        StrGeneralSeatModel.CollectSideFronts(in snap, enemy, scratch.EnemyFronts);
        int enemyOff = CountActiveOffensivesForSide(in snap, enemy);
        enemyFrontsSection.SetSummary(scratch.EnemyFronts.Count == 0 ? "None in contact"
            : enemyOff > 0 ? enemyOff.ToString(CultureInfo.InvariantCulture) + " offensive active"
            : scratch.EnemyFronts.Count.ToString(CultureInfo.InvariantCulture) + " fronts");
        enemyFrontTable.Bind(in snap, scratch.EnemyFronts);

        WarIntel.CollectModifiers(in snap, side, enemy, scratch.Modifiers);
        filteredModifiers.Clear();
        for (int i = 0; i < scratch.Modifiers.Count; i++)
        {
            if (scratch.Modifiers[i].OnEnemy == showEnemyModifiers)
                filteredModifiers.Add(scratch.Modifiers[i]);
        }
        modifierSideStrip.Refresh();
        int maxPage = Mathf.Max(0, (filteredModifiers.Count - 1) / StrModifierTableDeck.PageSize);
        if (modifierPage > maxPage) modifierPage = maxPage;
        modifierTable.Bind(filteredModifiers, modifierPage, snap.GameTime);

        int sitesUp = 0, sitesAll = 0;
        IReadOnlyList<WarOpsSiteView> sites = WarState.OpsSites;
        if (sites != null)
        {
            for (int i = 0; i < sites.Count; i++)
            {
                if (sites[i].Side != side) continue;
                sitesAll++;
                if (sites[i].Alive) sitesUp++;
            }
        }
        StrGeneralSeatModel.CountActiveContracts(in snap, side, out int offered, out int active);
        WarDoctrine doc = WarState.GetDoctrine(side);
        warAssetsStrip.Bind(sitesUp, sitesAll, active, offered,
            doc == WarDoctrine.None ? "None" : StrUiKit.MixedTitle(StrGeneralSeatModel.DoctrineLabel(doc)),
            AvNum.PercentWhole(WarState.GetOpsCostFactor(side)), doc != WarDoctrine.None);

        int total = snap.Zones != null ? snap.Zones.Count : 0;
        string footer = Whole(us.Zones) + " of " + Whole(total) + " zones held." +
                        (them.Offensives > 0 ? " Enemy offensive under way." : string.Empty);
        Console.Footer.Set(footer, them.Offensives > 0 ? AvState.Caution : AvState.Info);
    }

    private void BindBalance(int row, float ours, float theirs, string oursText, string theirsText, bool known)
    {
        float sum = ours + theirs;
        float share = !known ? 0.5f : sum > 0f ? ours / sum : 0.5f;
        bool trailing = known && ours + 0.0001f < theirs;
        // shortcut: no "▼" prefix, it is missing from the NOA font atlases and drew an empty box; the amber tint and the bar carry the state, restore it once the glyph is baked in.
        balanceRows[row].Bind(oursText, known ? theirsText : "--", share, trailing);
    }

    private void FocusEnemyFront(int frontId)
    {
        for (int i = 0; i < scratch.EnemyFronts.Count; i++)
        {
            if (scratch.EnemyFronts[i].Id != frontId) continue;
            FocusZone(scratch.EnemyFronts[i].HqZoneId);
            return;
        }
    }

    private static string Whole(int v) => v.ToString(CultureInfo.InvariantCulture);

    // Balance of forces header with leading icon and APP-6 Us / Them legend.
    private sealed class StrBalanceHeader : AvPart
    {
        private readonly TMP_Text icon, title, usText, themText;
        private readonly StrApp6Mark usMark, themMark;

        public StrBalanceHeader(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "BalanceHeader");
            icon = AvIcons.Make(Rect, AvIcon.Scale, 14f, Color.white);
            title = AvText.Make(Rect, "Title", AvTextRole.Head, "Balance of forces");
            usMark = StrApp6Mark.Add(Rect, "UsMark", StrApp6Shape.Friendly);
            usText = AvText.Make(Rect, "UsText", AvTextRole.ProseSmall, "Us");
            themMark = StrApp6Mark.Add(Rect, "ThemMark", StrApp6Shape.Hostile);
            themText = AvText.Make(Rect, "ThemText", AvTextRole.ProseSmall, "Them");
            AvText.Fit(title, false); AvText.Fit(usText, false); AvText.Fit(themText, false);
            Restyle();
        }

        public override float Measure(float width) => 22f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvLay.Place(icon.rectTransform, 0f, 4f, 14f, 14f);
            AvLay.Place(title.rectTransform, 18f, 0f, Mathf.Max(0f, s.W - 128f), 22f);
            float tx = s.W - 34f;
            AvLay.Place(themMark.rectTransform, tx - 18f, 4f, 14f, 14f);
            AvLay.Place(themText.rectTransform, tx, 0f, 34f, 22f);
            float ux = tx - 56f;
            AvLay.Place(usMark.rectTransform, ux - 18f, 4f, 14f, 14f);
            AvLay.Place(usText.rectTransform, ux, 0f, 26f, 22f);
        }

        public override void Restyle()
        {
            icon.color = AvStyleHost.FuiColor("select", AvTheme.Accent).WithAlpha(0.85f);
            title.color = AvInk.Ink;
            usMark.color = StrUiKit.FriendlyBlue();
            usText.color = AvInk.Dim;
            themMark.color = AvInk.State(AvState.Danger);
            themText.color = AvInk.Dim;
        }
    }

    // 12-segment horizontal comparison bar (blue Us left, red Them right, 2px dark center 50% tick).
    private sealed class StrSplitBarGraphic : MaskableGraphic
    {
        private const int Segments = 12;
        private const float Gap = 1.5f;
        public float Share01 = 0.5f;
        public Color FriendlyColor = Color.cyan;
        public Color EnemyColor = Color.red;
        public Color TickColor = Color.black;

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width <= 2f || r.height <= 0f) return;
            float s = Mathf.Clamp01(Share01);
            float splitX = r.xMin + r.width * s;
            float segW = (r.width - Gap * (Segments - 1)) / Segments;
            for (int i = 0; i < Segments; i++)
            {
                float x0 = r.xMin + i * (segW + Gap);
                float x1 = x0 + segW;
                if (x1 <= splitX) AvMesh.Quad(vh, x0, r.yMin, x1, r.yMax, FriendlyColor);
                else if (x0 >= splitX) AvMesh.Quad(vh, x0, r.yMin, x1, r.yMax, EnemyColor);
                else
                {
                    AvMesh.Quad(vh, x0, r.yMin, splitX, r.yMax, FriendlyColor);
                    AvMesh.Quad(vh, splitX, r.yMin, x1, r.yMax, EnemyColor);
                }
            }
            float mid = r.xMin + r.width * 0.5f;
            AvMesh.Quad(vh, mid - 1f, r.yMin - 1f, mid + 1f, r.yMax + 1f, TickColor);
        }
    }

    private sealed class StrBalanceBarRow : AvPart
    {
        private readonly TMP_Text icon, label, usVal, themVal;
        private readonly StrSplitBarGraphic bar;
        private readonly AvFrame hitFrame;
        private bool trailing;

        public StrBalanceBarRow(RectTransform parent, string nameText, AvIcon rowIcon)
        {
            Rect = AvLay.Child(parent, "Balance " + nameText);
            hitFrame = AvFrame.Add(Rect, "Hit", default);
            hitFrame.Fill = false;
            hitFrame.Stroke = 0f;
            AvLay.Fill(hitFrame.rectTransform);

            icon = AvIcons.Make(Rect, rowIcon, 13f, Color.white);
            label = AvText.Make(Rect, "Label", AvTextRole.Prose, nameText);
            usVal = AvText.Make(Rect, "Us", AvTextRole.DataStrong, string.Empty, TextAlignmentOptions.MidlineRight);
            themVal = AvText.Make(Rect, "Them", AvTextRole.DataStrong, string.Empty, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(label, false); AvText.Fit(usVal, false); AvText.Fit(themVal, false);

            var go = new GameObject("SplitBar", typeof(RectTransform), typeof(CanvasRenderer));
            go.transform.SetParent(Rect, false);
            bar = go.AddComponent<StrSplitBarGraphic>();
            bar.raycastTarget = false;
            Restyle();
        }

        public string Help
        {
            set
            {
                hitFrame.raycastTarget = !string.IsNullOrEmpty(value);
                AvHelpTip.Attach(hitFrame.gameObject, value, label);
            }
        }

        public void Bind(string usText, string themText, float share01, bool isTrailing)
        {
            AvText.Set(usVal, usText);
            AvText.Set(themVal, themText);
            bar.Share01 = share01;
            bar.SetVerticesDirty();
            if (trailing != isTrailing)
            {
                trailing = isTrailing;
                Restyle();
            }
        }

        public override float Measure(float width) => 28f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float labelW = 74f, valW = 42f, gap = 8f, iconW = 18f;
            float barW = Mathf.Max(20f, s.W - iconW - labelW - 2f * valW - 3f * gap);
            float x1 = iconW + labelW + gap;
            float x2 = x1 + valW + gap;
            float x3 = x2 + barW + gap;
            AvLay.Place(icon.rectTransform, 0f, (s.H - 13f) * 0.5f, 13f, 13f);
            AvLay.Place(label.rectTransform, iconW, 0f, labelW, s.H);
            AvLay.Place(usVal.rectTransform, x1, 0f, valW, s.H);
            AvLay.Place(bar.rectTransform, x2, (s.H - 5f) * 0.5f, barW, 5f);
            AvLay.Place(themVal.rectTransform, x3, 0f, valW, s.H);
        }

        public override void Restyle()
        {
            icon.color = trailing ? AvInk.State(AvState.Caution).WithAlpha(0.85f) : AvInk.Dim;
            label.color = AvInk.Ink;
            usVal.color = trailing ? AvInk.State(AvState.Caution) : AvInk.Ink;
            themVal.color = AvInk.Ink;
            bar.FriendlyColor = StrUiKit.FriendlyBlue();
            bar.EnemyColor = AvInk.State(AvState.Danger);
            bar.TickColor = AvInk.Ground;
            bar.SetVerticesDirty();
        }
    }

    // Dense 30px hairline table for Enemy fronts (# | Front | Status | Tempo | Force).
    private sealed class StrEnemyFrontTableDeck : AvPart
    {
        private const int MaxRows = 6;
        private const float HeadH = 20f, RowH = 30f;

        private readonly Action<int> onFocus;
        private readonly TMP_Text[] headers = new TMP_Text[5];
        private readonly Image headRule;
        private readonly RowSlot[] rows = new RowSlot[MaxRows];
        private readonly AvNote emptyNote;
        private int count;

        private sealed class RowSlot
        {
            public RectTransform Rect;
            public AvFrame Back;
            public Image Hairline;
            public TMP_Text Num, Name, Status, Tempo, Force;
            public AvGaugeGraphic Bar;
            public AvHit Hit;
            public int FrontId;
            public bool Staging, Hover;
        }

        public StrEnemyFrontTableDeck(RectTransform parent, Action<int> focusFront)
        {
            onFocus = focusFront;
            Rect = AvLay.Child(parent, "EnemyFrontTable");
            string[] cols = { "#", "FRONT", "STATUS", "TEMPO", "FORCE" };
            for (int i = 0; i < 5; i++)
            {
                headers[i] = AvText.Make(Rect, "H" + i, AvTextRole.Label, cols[i],
                    i == 4 ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft);
                headers[i].fontStyle = FontStyles.UpperCase;
                AvText.Fit(headers[i], false);
            }
            headRule = AvLay.Solid(Rect, "HeadRule", Color.clear);

            for (int i = 0; i < MaxRows; i++)
            {
                var r = new RowSlot { Rect = AvLay.Child(Rect, "EnemyRow" + i) };
                r.Back = AvFrame.Add(r.Rect, "Back", default);
                AvLay.Fill(r.Back.rectTransform);
                r.Hairline = AvLay.Solid(r.Rect, "Line", Color.clear);
                r.Num = AvText.Make(r.Rect, "Num", AvTextRole.DataSmall, string.Empty);
                r.Name = AvText.Make(r.Rect, "Name", AvTextRole.Prose, string.Empty);
                r.Status = AvText.Make(r.Rect, "Status", AvTextRole.ProseSmall, string.Empty);
                r.Tempo = AvText.Make(r.Rect, "Tempo", AvTextRole.ProseSmall, string.Empty);
                r.Force = AvText.Make(r.Rect, "Force", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
                AvText.Fit(r.Num, false); AvText.Fit(r.Name, false);
                AvText.Fit(r.Status, false); AvText.Fit(r.Tempo, false); AvText.Fit(r.Force, false);

                var barGo = new GameObject("Bar", typeof(RectTransform), typeof(CanvasRenderer));
                barGo.transform.SetParent(r.Rect, false);
                r.Bar = barGo.AddComponent<AvGaugeGraphic>();
                r.Bar.Shape = AvGaugeShape.Bar;
                r.Bar.raycastTarget = false;
                r.Bar.gameObject.SetActive(false);

                r.Hit = AvHit.On(r.Back);
                r.Hit.Hover = h => { r.Hover = h; PaintRow(r); };
                r.Hit.Click = e => { if (e.button == PointerEventData.InputButton.Left && r.FrontId != 0) onFocus?.Invoke(r.FrontId); };
                rows[i] = r;
            }
            emptyNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 24f };
            emptyNote.Set("No enemy front in contact.");
            Restyle();
        }

        public void Bind(in WarSnapshotView snap, List<WarFrontView> fronts)
        {
            int next = fronts != null ? Mathf.Min(fronts.Count, MaxRows) : 0;
            bool changed = next != count;
            count = next;
            emptyNote.SetShown(count == 0);
            for (int i = 0; i < MaxRows; i++)
            {
                RowSlot r = rows[i];
                bool show = i < count;
                AvBind.Active(r.Rect, show);
                if (!show) { r.FrontId = 0; continue; }

                WarFrontView f = fronts[i];
                r.FrontId = f.Id;
                AvText.Set(r.Num, f.Id.ToString(CultureInfo.InvariantCulture));
                string zName = StrUiKit.MixedTitle(StrGeneralSeatModel.ZoneName(in snap, f.HqZoneId));
                AvText.Set(r.Name, string.IsNullOrEmpty(zName) ? "Front " + f.Id.ToString(CultureInfo.InvariantCulture) : zName);
                AvText.Set(r.Tempo, StrUiKit.MixedTitle(StrGeneralSeatModel.AggressivenessLabel(f.Aggressiveness)));
                AvText.Set(r.Force, f.RegimentCount.ToString(CultureInfo.InvariantCulture) + " reg");

                string stText = StrUiKit.MixedTitle(StrGeneralSeatModel.PostureLabel(f.Posture));
                bool staging = false;
                float bar01 = 0f;
                if (snap.Offensives != null)
                {
                    for (int o = 0; o < snap.Offensives.Count; o++)
                    {
                        WarOffensiveView off = snap.Offensives[o];
                        if (off.Side != f.Side || off.FrontId != f.Id || off.Phase == WarOffensivePhase.Cooldown) continue;
                        staging = true;
                        bar01 = off.Phase == WarOffensivePhase.BuildUp
                            ? Mathf.Clamp01(1f - off.BuildUpRemainingS / 45f)
                            : Mathf.Clamp01(off.Progress);
                        stText = off.Phase == WarOffensivePhase.BuildUp ? "Staging" : "Attack";
                        break;
                    }
                }
                r.Staging = staging;
                AvBind.Active(r.Bar, staging);
                if (staging) r.Bar.Value = bar01;
                AvText.Set(r.Status, stText);
                PaintRow(r);
            }
            if (changed) Changed();
        }

        public override float Measure(float width) => HeadH + (count == 0 ? 26f : count * RowH);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float wNum = 34f, wSt = 104f, wTempo = 74f, wForce = 56f, pad = 8f, gap = 6f;
            float wName = Mathf.Max(40f, s.W - wNum - wSt - wTempo - wForce - 2f * pad - 4f * gap);
            float x0 = pad, x1 = x0 + wNum + gap, x2 = x1 + wName + gap, x3 = x2 + wSt + gap, x4 = x3 + wTempo + gap;

            AvLay.Place(headers[0].rectTransform, x0, 0f, wNum, HeadH);
            AvLay.Place(headers[1].rectTransform, x1, 0f, wName, HeadH);
            AvLay.Place(headers[2].rectTransform, x2, 0f, wSt, HeadH);
            AvLay.Place(headers[3].rectTransform, x3, 0f, wTempo, HeadH);
            AvLay.Place(headers[4].rectTransform, x4, 0f, wForce, HeadH);
            AvLay.Place(headRule.rectTransform, 0f, HeadH - 1f, s.W, 1f);

            if (count == 0)
            {
                emptyNote.Place(new AvSlot(pad, HeadH + 2f, s.W - 2f * pad, 22f));
                return;
            }
            for (int i = 0; i < count; i++)
            {
                RowSlot r = rows[i];
                float ry = HeadH + i * RowH;
                AvLay.Place(r.Rect, 0f, ry, s.W, RowH);
                AvLay.Place(r.Hairline.rectTransform, 0f, RowH - 1f, s.W, 1f);
                AvLay.Place(r.Num.rectTransform, x0, 0f, wNum, RowH);
                AvLay.Place(r.Name.rectTransform, x1, 0f, wName, RowH);
                AvLay.Place(r.Status.rectTransform, x2, 0f, r.Staging ? 56f : wSt, RowH);
                AvLay.Place((RectTransform)r.Bar.transform, x2 + 60f, (RowH - 4f) * 0.5f, 34f, 4f);
                AvLay.Place(r.Tempo.rectTransform, x3, 0f, wTempo, RowH);
                AvLay.Place(r.Force.rectTransform, x4, 0f, wForce, RowH);
            }
        }

        public override void Restyle()
        {
            for (int i = 0; i < 5; i++) headers[i].color = AvInk.Muted;
            headRule.color = AvInk.Hairline;
            emptyNote.Restyle();
            for (int i = 0; i < MaxRows; i++) PaintRow(rows[i]);
        }

        private static void PaintRow(RowSlot r)
        {
            r.Back.Paint(r.Hover ? AvInk.Surface : Color.clear, Color.clear);
            r.Hairline.color = AvInk.Hairline;
            r.Num.color = AvInk.Dim;
            r.Name.color = AvInk.Ink;
            Color danger = AvInk.State(AvState.Danger);
            r.Status.color = r.Staging ? danger : AvInk.Dim;
            r.Tempo.color = AvInk.Dim;
            r.Force.color = AvInk.Dim;
            r.Bar.Track = StrUiKit.RaisedSlot();
            r.Bar.FillColor = r.Bar.FillEnd = danger;
            r.Bar.SetVerticesDirty();
        }
    }

    // Dense 30px hairline table for Active modifiers with ‹ Prev / 1–5 of N / Next › pager.
    private sealed class StrModifierTableDeck : AvPart
    {
        public const int PageSize = 5;
        private const float HeadH = 20f, RowH = 30f, PagerH = 30f;

        private readonly TMP_Text[] headers = new TMP_Text[3];
        private readonly Image headRule;
        private readonly ModSlot[] rows = new ModSlot[PageSize];
        private readonly AvNote emptyNote;
        private readonly AvControl prevBtn, nextBtn;
        private readonly TMP_Text pagerText;
        private int count;
        private bool showPager;

        private sealed class ModSlot
        {
            public RectTransform Rect;
            public Image Hairline;
            public TMP_Text Name, Effect, Left;
            public bool Positive, Perm;
        }

        public StrModifierTableDeck(RectTransform parent, Action<int> stepPage)
        {
            Rect = AvLay.Child(parent, "ModifierTable");
            string[] cols = { "MODIFIER", "EFFECT", "LEFT" };
            for (int i = 0; i < 3; i++)
            {
                headers[i] = AvText.Make(Rect, "H" + i, AvTextRole.Label, cols[i],
                    i == 2 ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft);
                headers[i].fontStyle = FontStyles.UpperCase;
                AvText.Fit(headers[i], false);
            }
            headRule = AvLay.Solid(Rect, "HeadRule", Color.clear);

            for (int i = 0; i < PageSize; i++)
            {
                var r = new ModSlot { Rect = AvLay.Child(Rect, "ModRow" + i) };
                r.Hairline = AvLay.Solid(r.Rect, "Line", Color.clear);
                r.Name = AvText.Make(r.Rect, "Name", AvTextRole.Prose, string.Empty);
                r.Effect = AvText.Make(r.Rect, "Effect", AvTextRole.ProseSmall, string.Empty);
                r.Left = AvText.Make(r.Rect, "Left", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
                AvText.Fit(r.Name, false); AvText.Fit(r.Effect, false); AvText.Fit(r.Left, false);
                rows[i] = r;
            }

            emptyNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 24f };
            emptyNote.Set("No active modifier.");

            prevBtn = AvControl.Make(Rect, new AvControl.Spec("‹ PREV", () => stepPage?.Invoke(-1), AvButtonStyle.Quiet));
            prevBtn.SingleLine();
            pagerText = AvText.Make(Rect, "PagerText", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.Center);
            AvText.Fit(pagerText, false);
            nextBtn = AvControl.Make(Rect, new AvControl.Spec("NEXT ›", () => stepPage?.Invoke(1), AvButtonStyle.Quiet));
            nextBtn.SingleLine();
            Restyle();
        }

        public void Bind(List<WarModifierRow> all, int page, float gameTime)
        {
            int total = all != null ? all.Count : 0;
            int start = page * PageSize;
            int next = total > start ? Mathf.Min(PageSize, total - start) : 0;
            bool nextPager = total > PageSize;
            bool layoutChanged = next != count || nextPager != showPager;
            count = next;
            showPager = nextPager;

            emptyNote.SetShown(count == 0);
            for (int i = 0; i < PageSize; i++)
            {
                ModSlot r = rows[i];
                bool show = i < count;
                AvBind.Active(r.Rect, show);
                if (!show) continue;
                WarModifierRow m = all[start + i];
                string label = StrUiKit.MixedTitle(m.Label) + (m.Copies > 1 ? " ×" + m.Copies.ToString(CultureInfo.InvariantCulture) : string.Empty);
                AvText.Set(r.Name, label);
                AvText.Set(r.Effect, m.Effect.ToLowerInvariant());
                string ttl = WarIntel.TtlText(m.Until, gameTime).ToLowerInvariant();
                AvText.Set(r.Left, ttl);
                r.Positive = !m.Effect.StartsWith("-", StringComparison.Ordinal) && !string.Equals(m.Effect, "FROZEN", StringComparison.Ordinal);
                r.Perm = string.Equals(ttl, "perm", StringComparison.Ordinal);
                PaintRow(r);
            }

            AvBind.Active(prevBtn.Rect, showPager);
            AvBind.Active(pagerText.rectTransform, showPager);
            AvBind.Active(nextBtn.Rect, showPager);
            if (showPager)
            {
                int end = start + count;
                AvText.Set(pagerText, (start + 1).ToString(CultureInfo.InvariantCulture) + "–" + end.ToString(CultureInfo.InvariantCulture) + " of " + total.ToString(CultureInfo.InvariantCulture));
                prevBtn.Interactable = page > 0;
                nextBtn.Interactable = end < total;
            }
            if (layoutChanged) Changed();
        }

        public override float Measure(float width) =>
            HeadH + (count == 0 ? 26f : count * RowH) + (showPager ? PagerH + 6f : 0f);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float wEffect = 152f, wLeft = 52f, pad = 8f, gap = 6f;
            float wName = Mathf.Max(40f, s.W - wEffect - wLeft - 2f * pad - 2f * gap);
            float x0 = pad, x1 = x0 + wName + gap, x2 = x1 + wEffect + gap;

            AvLay.Place(headers[0].rectTransform, x0, 0f, wName, HeadH);
            AvLay.Place(headers[1].rectTransform, x1, 0f, wEffect, HeadH);
            AvLay.Place(headers[2].rectTransform, x2, 0f, wLeft, HeadH);
            AvLay.Place(headRule.rectTransform, 0f, HeadH - 1f, s.W, 1f);

            if (count == 0)
            {
                emptyNote.Place(new AvSlot(pad, HeadH + 2f, s.W - 2f * pad, 22f));
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    ModSlot r = rows[i];
                    float ry = HeadH + i * RowH;
                    AvLay.Place(r.Rect, 0f, ry, s.W, RowH);
                    AvLay.Place(r.Hairline.rectTransform, 0f, RowH - 1f, s.W, 1f);
                    AvLay.Place(r.Name.rectTransform, x0, 0f, wName, RowH);
                    AvLay.Place(r.Effect.rectTransform, x1, 0f, wEffect, RowH);
                    AvLay.Place(r.Left.rectTransform, x2, 0f, wLeft, RowH);
                }
            }
            if (showPager)
            {
                float py = HeadH + (count == 0 ? 26f : count * RowH) + 6f;
                AvLay.Place(prevBtn.Rect, 0f, py, 72f, 26f);
                AvLay.Place(pagerText.rectTransform, 72f, py, Mathf.Max(0f, s.W - 144f), 26f);
                AvLay.Place(nextBtn.Rect, Mathf.Max(0f, s.W - 72f), py, 72f, 26f);
            }
        }

        public override void Restyle()
        {
            for (int i = 0; i < 3; i++) headers[i].color = AvInk.Muted;
            headRule.color = AvInk.Hairline;
            emptyNote.Restyle();
            prevBtn.Restyle();
            nextBtn.Restyle();
            pagerText.color = AvInk.Dim;
            for (int i = 0; i < PageSize; i++) PaintRow(rows[i]);
        }

        private static void PaintRow(ModSlot r)
        {
            r.Hairline.color = AvInk.Hairline;
            r.Name.color = AvInk.Ink;
            r.Effect.color = r.Positive ? AvInk.State(AvState.Ready) : AvInk.State(AvState.Danger);
            r.Left.color = r.Perm ? AvInk.Muted : AvInk.Ink;
        }
    }

    // Compact 3-tile s2 War assets footer inside Intel (Ops sites | Sorties | Doctrine) with AvIcons, 12-seg LED gauges, and corner reticles.
    private sealed class StrWarAssetsStrip : AvPart
    {
        private readonly AvFrame[] frames = new AvFrame[3];
        private readonly TMP_Text[] keys = new TMP_Text[3];
        private readonly TMP_Text[] icons = new TMP_Text[3];
        private readonly TMP_Text[] vals = new TMP_Text[3];
        private readonly TMP_Text[] subs = new TMP_Text[3];
        private readonly AvGaugeGraphic[] bars = new AvGaugeGraphic[3];
        private bool docActive;

        public StrWarAssetsStrip(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "WarAssets");
            string[] titles = { "OPS SITES", "SORTIES", "DOCTRINE" };
            AvIcon[] glyphs = { AvIcon.RadarDish, AvIcon.Plane, AvIcon.ShieldLock };
            for (int i = 0; i < 3; i++)
            {
                frames[i] = AvFrame.Add(Rect, "Tile" + i, default);
                frames[i].Radius = 0f;
                frames[i].Stroke = 0f;
                keys[i] = AvText.Make(Rect, "K" + i, AvTextRole.Label, titles[i]);
                keys[i].fontStyle = FontStyles.UpperCase;
                icons[i] = AvIcons.Make(Rect, glyphs[i], 16f, Color.white);
                vals[i] = AvText.Make(Rect, "V" + i, AvTextRole.Head, "--");
                subs[i] = AvText.Make(Rect, "S" + i, AvTextRole.ProseSmall, "");
                AvText.Fit(keys[i], false); AvText.Fit(vals[i], false); AvText.Fit(subs[i], false);

                var go = new GameObject("Bar" + i, typeof(RectTransform), typeof(CanvasRenderer));
                go.transform.SetParent(Rect, false);
                bars[i] = go.AddComponent<AvGaugeGraphic>();
                bars[i].Shape = AvGaugeShape.Segments;
                bars[i].Segments = 12;
                bars[i].SegmentGap = 1.5f;
                bars[i].raycastTarget = false;
            }
            Restyle();
        }

        public void Bind(int sitesUp, int sitesAll, int activeContracts, int offeredContracts, string docName, string opsCostFactor, bool hasDoc)
        {
            AvText.Set(vals[0], sitesAll == 0 ? "None" : sitesUp.ToString(CultureInfo.InvariantCulture) + " / " + sitesAll.ToString(CultureInfo.InvariantCulture));
            AvText.Set(subs[0], sitesAll == 0 ? "No sites" : "standing");
            bars[0].Value = sitesAll > 0 ? Mathf.Clamp01(sitesUp / (float)sitesAll) : 0f;
            AvText.Set(vals[1], activeContracts.ToString(CultureInfo.InvariantCulture) + " flying");
            AvText.Set(subs[1], offeredContracts.ToString(CultureInfo.InvariantCulture) + " open");
            bars[1].Value = Mathf.Clamp01(activeContracts / 4f);
            AvText.Set(vals[2], docName);
            AvText.Set(subs[2], "OPS " + opsCostFactor);
            bars[2].Value = hasDoc ? 1f : 0f;
            if (docActive != hasDoc) { docActive = hasDoc; Restyle(); }
        }

        public override float Measure(float width) => 70f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float colW = AvFlowMath.ColumnWidth(s.W, 3, 8f);
            for (int i = 0; i < 3; i++)
            {
                float x = i * (colW + 8f);
                float ix = x + 10f, iw = Mathf.Max(0f, colW - 20f);
                AvLay.Place(frames[i].rectTransform, x, 0f, colW, s.H);
                AvLay.Place(keys[i].rectTransform, ix, 7f, Mathf.Max(0f, iw - 20f), 14f);
                AvLay.Place(icons[i].rectTransform, x + colW - 10f - 16f, 6f, 16f, 16f);
                AvLay.Place(vals[i].rectTransform, ix, 22f, iw, 18f);
                AvLay.Place(subs[i].rectTransform, ix, 40f, iw, 15f);
                AvLay.Place((RectTransform)bars[i].transform, ix, s.H - 9f, iw, 4f);
            }
        }

        public override void Restyle()
        {
            Color surface = AvInk.Surface;
            Color hairline = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
            Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
            Color track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
            Color fill = AvStyleHost.FuiFill("metric-fill", AvState.Info, AvTheme.Accent);
            for (int i = 0; i < 3; i++)
            {
                frames[i].SetTopSpecular(Color.white.WithAlpha(0.055f));
                frames[i].SetBracket(3.5f, hairline.WithAlpha(0.55f));
                frames[i].Paint(surface, Color.clear);
                keys[i].color = AvInk.Muted;
                icons[i].color = i == 2 && !docActive ? AvInk.Dim.WithAlpha(0.35f) : select.WithAlpha(0.45f);
                vals[i].color = i == 2 && !docActive ? AvInk.Dim : AvInk.Ink;
                subs[i].color = AvInk.Dim;
                bars[i].Track = track;
                bars[i].FillColor = bars[i].FillEnd = i == 2 && !docActive ? AvInk.Dim : fill;
                bars[i].SetVerticesDirty();
            }
        }
    }
}
