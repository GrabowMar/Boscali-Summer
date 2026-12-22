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

// Tab 0 — THEATER:
//   1. Unified Top Strip: Canonical Momentum bar + 5s EMA trend, War Pool ($M +/m), Morale %, Active Doctrine chip
//   2. FRONT SECTORS Card: staff report (at most one line a front, most urgent first), crisp #ID sector list, 4-Posture strip
//      (HOLD | ADVANCE | BREAKTHRU | FALL BACK), Priority + ATTACK + DEFEND (and conditional DELETE for drawn lines)
//   3. BATTLE GROUPS Card: groups in contact first, then by front, with what each one does and what is left of it;
//      multi-select and 1-click macro orders (ASSIGN FRONT | GARRISON | RESERVE — NO 4-way stance micro strip).
// A control that cannot be used is hidden, never greyed. Rows and lines build text only when what they show has changed.
internal sealed partial class StrMfdPanel
{
    private const int ReportLines = 6;

    private static readonly WarPosture[] TheaterPostureOrder =
    {
        WarPosture.Hold,
        WarPosture.Advance,
        WarPosture.Breakthrough,
        WarPosture.FallBack,
    };

    private static readonly string[] TheaterPostureChoices = { "HOLD", "ADVANCE", "BREAKTHRU", "FALL BACK" };

    private StrTheaterStrip theaterStrip;

    private AvCard theaterFrontsCard;
    private AvNote theaterPlanNote;
    private readonly AvNote[] theaterReport = new AvNote[ReportLines];
    private readonly StrReportLine[] reportShown = new StrReportLine[ReportLines];
    private StrFrontDeck theaterFrontDeck;
    private AvSegmented theaterPostureStrip;
    private AvButtonGrid theaterFrontActionBar;
    private AvButtons theaterDeleteLineBar;

    private AvCard theaterGroupsCard;
    private AvNote theaterGroupSummary;
    private StrGroupDeck theaterGroupDeck;
    private AvNote theaterSelectedGroupNote;
    private AvButtonGrid theaterGroupOrderBar;
    private (bool Set, int Groups, int Vehicles, int InContact) groupSummaryShown;
    private (int Count, int PrimaryId, int ReadyPct) selectionShown;

    private void ComposeTheaterTab(AvConsole console)
    {
        AvFlow page = console.Page(TabTheater);

        // 1. Canonical Theater telemetry strip.
        theaterStrip = Live(TabTheater, page.Add(new StrTheaterStrip(page.Content)));

        // 2. Front Sectors card.
        theaterFrontsCard = Live(TabTheater, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "FRONT SECTORS", brackets: false)));
        AvFlow ff = theaterFrontsCard.Flow;

        theaterPlanNote = ff.Add(new AvNote(ff.Content, AvTextRole.ProseSmall));
        for (int i = 0; i < ReportLines; i++)
            theaterReport[i] = ff.Add(new AvNote(ff.Content, AvTextRole.ProseSmall));

        theaterFrontDeck = ff.Add(new StrFrontDeck(
            ff.Content,
            id => SelectFront(id, focusMap: true)));

        theaterPostureStrip = ff.Add(new AvSegmented(
            ff.Content,
            "POSTURE",
            TheaterPostureChoices,
            GetSelectedFrontPostureIndex,
            OnSelectedFrontPostureChanged));
        AvTip.Set(theaterPostureStrip.Options[0].Rect, "Hold the line and dig entrenchments.");
        AvTip.Set(theaterPostureStrip.Options[1].Rect, "Measured combined-arms advance along the front.");
        AvTip.Set(theaterPostureStrip.Options[2].Rect, "Concentrated spearhead push on the front's objective. Takes the main effort.");
        AvTip.Set(theaterPostureStrip.Options[3].Rect, "Withdraw cleanly toward rear fallback positions.");

        theaterFrontActionBar = ff.Add(new AvButtonGrid(ff.Content, 3, 32f));
        AddOrder(theaterFrontActionBar, "MAIN EFFORT", OnToggleSelectedFrontPriority, AvButtonStyle.Toggle, AvIcon.Star,
            "Toggle Main Effort priority for reinforcements and air support.");
        AddOrder(theaterFrontActionBar, "ATTACK", () => ToggleMapTool(StrMapTool.Attack), AvButtonStyle.Toggle, AvIcon.ArrowUpRight,
            "Drag from a front onto a hostile zone on the map to launch an offensive.");
        AddOrder(theaterFrontActionBar, "DEFEND", () => ToggleMapTool(StrMapTool.Defend), AvButtonStyle.Toggle, AvIcon.Shield,
            "Click a friendly zone to garrison/fortify, or drag to draw a fallback line.");

        theaterDeleteLineBar = ff.Buttons(
            new AvControl.Spec("DELETE DRAWN LINE", OnDeleteSelectedFrontClicked, AvButtonStyle.Danger, AvIcon.Trash));
        theaterDeleteLineBar.Controls[0].SingleLine();
        AvTip.Set(theaterDeleteLineBar.Controls[0].Rect, "Remove the selected player-drawn fallback line.");
        theaterDeleteLineBar.SetShown(false);

        // 3. Battle Groups card.
        theaterGroupsCard = Live(TabTheater, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "BATTLE GROUPS", brackets: false)));
        AvFlow gf = theaterGroupsCard.Flow;

        theaterGroupSummary = gf.Add(new AvNote(gf.Content, AvTextRole.ProseSmall));

        theaterGroupDeck = gf.Add(new StrGroupDeck(
            gf.Content,
            (id, shift) => SelectGroup(id, toggleMulti: shift, focusMap: true)));

        theaterSelectedGroupNote = gf.Add(new AvNote(gf.Content, AvTextRole.DataSmall, emphasize: true));

        theaterGroupOrderBar = gf.Add(new AvButtonGrid(gf.Content, 3, 32f));
        AddOrder(theaterGroupOrderBar, "ASSIGN FRONT", OnAssignSelectedGroupsToFront, AvButtonStyle.Primary, AvIcon.Flag,
            "Assign all selected Battle Groups to the currently selected front.");
        AddOrder(theaterGroupOrderBar, "GARRISON", OnArmGarrisonForSelectedGroups, AvButtonStyle.Toggle, AvIcon.Shield,
            "Click a friendly zone on the map to garrison all selected Battle Groups there.");
        AddOrder(theaterGroupOrderBar, "RESERVE", OnMoveSelectedGroupsToReserve, AvButtonStyle.Quiet, AvIcon.Clock,
            "Pull all selected Battle Groups into theater reserve to recover readiness.");
    }

    private static void AddOrder(AvButtonGrid grid, string label, Action onClick, AvButtonStyle style, AvIcon icon, string tip)
    {
        AvControl control = grid.Add(new AvControl.Spec(label, onClick, style, icon));
        control.SingleLine();
        AvTip.Set(control.Rect, tip);
    }

    // The grid closes the gap of a hidden control at the next layout.
    private static void ShowControl(AvCard card, AvControl control, bool shown)
    {
        if (AvBind.Active(control, shown)) card.Flow.RequestRelayout();
    }

    private void ClearTheaterParts()
    {
        theaterStrip = null;
        theaterFrontsCard = null;
        theaterPlanNote = null;
        Array.Clear(theaterReport, 0, ReportLines);
        Array.Clear(reportShown, 0, ReportLines);
        theaterFrontDeck = null;
        theaterPostureStrip = null;
        theaterFrontActionBar = null;
        theaterDeleteLineBar = null;

        theaterGroupsCard = null;
        theaterGroupSummary = null;
        theaterGroupDeck = null;
        theaterSelectedGroupNote = null;
        theaterGroupOrderBar = null;
        groupSummaryShown = default;
        selectionShown = default;
    }

    private void RenderTheaterPage(in WarSnapshotView snap, WarSeatView seat, byte side, bool canCommand)
    {
        // 1. Canonical top strip.
        float share = StrGeneralSeatModel.ComputeMomentumShare(in snap, side);
        int momentumPct = StrGeneralSeatModel.ComputeMomentumPct(in snap, side);
        string trend = StrGeneralSeatModel.UpdateMomentumTrend(side, share, Time.unscaledTime);

        bool hasPool = WarState.TryGetPool(side, out WarPoolView pool);
        theaterStrip.Bind(
            share, momentumPct, trend,
            hasPool ? Mathf.RoundToInt(pool.Balance) : -1, hasPool ? Mathf.RoundToInt(pool.IncomePerMin) : 0,
            Mathf.RoundToInt(Mathf.Clamp(WarState.GetMorale(side), 0f, 100f)), WarState.GetDoctrine(side));

        // 2. Front Sectors card: a hint when one is needed, then the staff report.
        WarFrontView selectedFront = FindFront(selectedFrontId);
        bool hasFront = selectedFront.Id != 0;
        StrMapTool tool = CommandOverlayState.ActiveStrTool;

        string hint = tool != StrMapTool.None ? TheaterToolHint(tool)
            : !MissionProfile.AllowsModule("living-war") ? MfdStrings.Theater.LivingWarOffStrWatches
            : canCommand || seat.HasPlayerSeat || !seat.LocalCanTake ? string.Empty
            : "Take the Commander Seat above to issue orders.";
        theaterPlanNote.Set(hint, tool != StrMapTool.None ? AvState.Caution : AvState.Inert);
        theaterPlanNote.SetShown(hint.Length > 0);
        BindReport(in snap, side);

        theaterFrontDeck.Bind(in snap, scratch.Fronts, selectedFrontId);

        // A fallback line only holds: no posture, no priority, no attack.
        bool canLead = canCommand && hasFront && !selectedFront.IsFallbackLine;
        theaterPostureStrip.SetShown(canLead);
        if (canLead) theaterPostureStrip.Refresh();

        theaterFrontActionBar.SetShown(canCommand);
        ShowControl(theaterFrontsCard, theaterFrontActionBar[0], canLead);
        ShowControl(theaterFrontsCard, theaterFrontActionBar[1], canLead);
        if (canLead)
        {
            bool isMain = selectedFront.Directive.Priority == WarPriority.Main;
            theaterFrontActionBar[0].Latched = isMain;
            theaterFrontActionBar[0].Label = isMain ? "MAIN EFFORT" : "PRIORITY";
        }
        theaterFrontActionBar[1].Latched = tool == StrMapTool.Attack;
        theaterFrontActionBar[2].Latched = tool == StrMapTool.Defend;

        theaterDeleteLineBar.SetShown(canCommand && hasFront && selectedFront.IsPlayerDrawn);

        // 3. Battle Groups card.
        int groups = scratch.Groups.Count, vehicles = 0, inContact = 0;
        for (int i = 0; i < groups; i++)
        {
            vehicles += Math.Max(0, scratch.Groups[i].AliveCount);
            if (StrGeneralSeatModel.InContact(scratch.Groups[i].Activity)) inContact++;
        }
        if (groupSummaryShown != (true, groups, vehicles, inContact))
        {
            groupSummaryShown = (true, groups, vehicles, inContact);
            theaterGroupSummary.Set(
                groups == 0
                    ? MissionProfile.AllowsModule("living-war")
                        ? "No Battle Groups fielded. Deploy groups from HQ & INTEL."
                        : "No Battle Groups in this mission."
                    : AvNum.CountLabel(groups, "group", "groups") + " · " + AvNum.CountLabel(vehicles, "vehicle", "vehicles") +
                      (inContact > 0 ? " · " + inContact.ToString(CultureInfo.InvariantCulture) + " in contact" : string.Empty),
                AvState.Info);
        }

        theaterGroupDeck.SetShown(groups > 0);
        if (!theaterGroupDeck.Bind(in snap, scratch.Groups)) overlayDirty = true;

        CollectActiveSelectedGroups(selectedGroupScratch);
        int selCount = selectedGroupScratch.Count;
        theaterSelectedGroupNote.SetShown(selCount > 0);
        theaterGroupOrderBar.SetShown(canCommand && selCount > 0);
        if (selCount > 0)
        {
            WarGroupView primary = FindGroup(selectedGroupScratch[0]);
            var selection = (selCount, primary.Id, selCount > 1 ? 0 : Mathf.RoundToInt(primary.Readiness * 100f));
            if (selectionShown != selection)
            {
                selectionShown = selection;
                theaterSelectedGroupNote.Set(
                    selCount > 1
                        ? selCount.ToString(CultureInfo.InvariantCulture) + " BATTLE GROUPS SELECTED · Orders apply to all selected"
                        : primary.Name.ToUpperInvariant() + " · RDY " + AvNum.PercentWhole(primary.Readiness),
                    AvState.Info);
            }
            ShowControl(theaterGroupsCard, theaterGroupOrderBar[0], hasFront);
            theaterGroupOrderBar[1].Latched = tool == StrMapTool.Defend;
        }

        string footer = !canCommand
            ? ReadOnlyFooter(seat, "Theater read-only until Commander Seat is taken.")
            : tool != StrMapTool.None
                ? "Map tool armed · Right-click or Esc cancels."
                : "Shift+drag on the map boxes groups · Double-click takes all of a kind in view.";
        SetFooterWithFeedback(footer, tool != StrMapTool.None ? AvState.Caution : canCommand ? AvState.Ready : AvState.Inert);
    }

    private void BindReport(in WarSnapshotView snap, byte side)
    {
        StrStaffReport.Collect(in snap, side, scratch.Fronts, scratch.Groups, scratch.Report);
        for (int i = 0; i < ReportLines; i++)
        {
            bool shown = i < scratch.Report.Count;
            theaterReport[i].SetShown(shown);
            if (!shown) continue;
            StrReportLine line = scratch.Report[i];
            if (line.Same(in reportShown[i])) continue;
            reportShown[i] = line;
            theaterReport[i].Set(StrStaffReport.Format(in snap, in line), ReportState(line.Kind));
        }
    }

    private static AvState ReportState(StrReportKind kind) => kind switch
    {
        StrReportKind.TownAttacked or StrReportKind.FallingBack => AvState.Danger,
        StrReportKind.AttackWaits or StrReportKind.LowSupply => AvState.Caution,
        StrReportKind.Attack => AvState.Info,
        _ => AvState.Inert,
    };

    private int GetSelectedFrontPostureIndex()
    {
        WarFrontView f = FindFront(selectedFrontId);
        for (int i = 0; i < TheaterPostureOrder.Length; i++)
            if (TheaterPostureOrder[i] == f.Posture) return i;
        return 0;
    }

    private void OnSelectedFrontPostureChanged(int index)
    {
        if (index < 0 || index >= TheaterPostureOrder.Length) return;
        byte side = WarState.LocalSide;
        WarFrontView f = FindFront(selectedFrontId);
        if (side == 0 || f.Id == 0) return;

        WarPosture next = TheaterPostureOrder[index];
        var order = new WarOrder
        {
            Side = side,
            Verb = WarVerbKind.Posture,
            FrontId = f.Id,
            Posture = next,
        };
        Feedback(WarState.SubmitOrder(order), AvUiCue.Confirm);
        Refresh();
    }

    private void OnToggleSelectedFrontPriority()
    {
        byte side = WarState.LocalSide;
        WarFrontView f = FindFront(selectedFrontId);
        if (side == 0 || f.Id == 0) return;

        WarDirective dir = f.Directive;
        dir.Priority = dir.Priority == WarPriority.Main ? WarPriority.Normal : WarPriority.Main;
        var order = new WarOrder
        {
            Side = side,
            Verb = WarVerbKind.Directive,
            FrontId = f.Id,
            Posture = f.Posture,
            Aggressiveness = f.Aggressiveness,
            Directive = dir,
        };
        Feedback(WarState.SubmitOrder(order), AvUiCue.Confirm);
        Refresh();
    }

    private void OnDeleteSelectedFrontClicked()
    {
        WarFrontView f = FindFront(selectedFrontId);
        if (f.Id == 0 || !f.IsPlayerDrawn) return;
        Feedback(WarState.DeleteFrontLine(f.Id), AvUiCue.Release);
        Refresh();
    }

    private void OnAssignSelectedGroupsToFront()
    {
        WarFrontView f = FindFront(selectedFrontId);
        if (f.Id == 0) return;
        CollectActiveSelectedGroups(selectedGroupScratch);
        if (selectedGroupScratch.Count == 0) return;

        WarGroupMission mission = f.IsFallbackLine ? WarGroupMission.Fallback : WarGroupMission.Frontline;
        Feedback(WarState.CommandGroups(selectedGroupScratch.ToArray(), mission, f.Id), AvUiCue.Confirm);
        Refresh();
    }

    private void OnArmGarrisonForSelectedGroups()
    {
        ToggleMapTool(StrMapTool.Defend);
    }

    private void OnMoveSelectedGroupsToReserve()
    {
        CollectActiveSelectedGroups(selectedGroupScratch);
        if (selectedGroupScratch.Count == 0) return;

        Feedback(WarState.CommandGroups(selectedGroupScratch.ToArray(), WarGroupMission.Reserve), AvUiCue.Release);
        Refresh();
    }

    private static string TheaterToolHint(StrMapTool tool) => tool switch
    {
        StrMapTool.Attack => "ATTACK ARMED · Drag from a front onto a hostile objective on the map.",
        StrMapTool.Defend => "DEFEND ARMED · Click a friendly zone to garrison/fortify, or drag to draw a fallback line.",
        StrMapTool.AirPackage => "AIR PACKAGE ARMED · Click a front or zone on the map to launch.",
        StrMapTool.DeployGroup => "DEPLOY ARMED · Click a friendly base or factory on the map.",
        StrMapTool.AssignGeneral => "OFFICER ASSIGN ARMED · Click a friendly front, factory, or city on the map.",
        _ => string.Empty,
    };

    // Compact 3-cell Theater Strip: Canonical Momentum + Pool + Morale/Doctrine.
    private sealed class StrTheaterStrip : AvPart
    {
        private const float StripH = 54f, Pad = 8f, Gap = 6f;
        private readonly AvFrame frame;
        private readonly TMP_Text momLbl, momVal, momTrend;
        private readonly AvGaugeGraphic momBar;
        private readonly TMP_Text poolLbl, poolVal, poolSub;
        private readonly TMP_Text morLbl, morVal, docChip;
        private readonly Image sepA, sepB;
        private (bool Set, int Pct, string Trend, int Pool, int Income, int Morale, WarDoctrine Doctrine) shown;

        public StrTheaterStrip(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "TheaterStrip");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 0f;
            frame.Stroke = 1f;
            frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);

            momLbl = AvText.Make(Rect, "MomLbl", AvTextRole.Label, "MOMENTUM", TextAlignmentOptions.MidlineLeft);
            momVal = AvText.Make(Rect, "MomVal", AvTextRole.DataStrong, "50%", TextAlignmentOptions.MidlineLeft);
            momTrend = AvText.Make(Rect, "MomTrend", AvTextRole.Micro, "steady", TextAlignmentOptions.MidlineRight);
            var barGo = new GameObject("MomBar", typeof(RectTransform), typeof(CanvasRenderer));
            barGo.transform.SetParent(Rect, false);
            momBar = barGo.AddComponent<AvGaugeGraphic>();
            momBar.Shape = AvGaugeShape.Bar;
            momBar.raycastTarget = false;

            poolLbl = AvText.Make(Rect, "PoolLbl", AvTextRole.Label, "WAR POOL", TextAlignmentOptions.MidlineLeft);
            poolVal = AvText.Make(Rect, "PoolVal", AvTextRole.DataStrong, "--", TextAlignmentOptions.MidlineLeft);
            poolSub = AvText.Make(Rect, "PoolSub", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft);

            morLbl = AvText.Make(Rect, "MorLbl", AvTextRole.Label, "MORALE", TextAlignmentOptions.MidlineLeft);
            morVal = AvText.Make(Rect, "MorVal", AvTextRole.DataStrong, "100%", TextAlignmentOptions.MidlineLeft);
            docChip = AvText.Make(Rect, "DocChip", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft);

            sepA = AvLay.Solid(Rect, "SepA", Color.clear);
            sepB = AvLay.Solid(Rect, "SepB", Color.clear);

            AvText.Fit(momLbl, false); AvText.Fit(momVal, false); AvText.Fit(momTrend, false);
            AvText.Fit(poolLbl, false); AvText.Fit(poolVal, false); AvText.Fit(poolSub, false);
            AvText.Fit(morLbl, false); AvText.Fit(morVal, false); AvText.Fit(docChip, false);
            Restyle();
        }

        /// <param name="pool">Whole millions, or -1 when the side has no pool yet.</param>
        public void Bind(float share01, int pct, string trend, int pool, int income, int morale, WarDoctrine doctrine)
        {
            SetGaugeValue(momBar, share01);
            var next = (true, pct, trend, pool, income, morale, doctrine);
            if (shown == next) return;
            shown = next;
            AvText.Set(momVal, pct.ToString(CultureInfo.InvariantCulture) + "%");
            AvText.Set(momTrend, trend ?? string.Empty);
            AvText.Set(poolVal, pool < 0 ? "--" : "$" + pool.ToString(CultureInfo.InvariantCulture) + "M");
            AvText.Set(poolSub, pool < 0 ? string.Empty : "+" + income.ToString(CultureInfo.InvariantCulture) + "M/m");
            AvText.Set(morVal, morale.ToString(CultureInfo.InvariantCulture) + "%");
            AvText.Set(docChip, doctrine == WarDoctrine.None ? "No doctrine" : StrGeneralSeatModel.DoctrineLabel(doctrine));
            PaintValues();
        }

        private void PaintValues()
        {
            momTrend.color = shown.Trend == "rising" ? AvInk.Friendly : shown.Trend == "falling" ? AvInk.Hostile : AvInk.Dim;
            morVal.color = shown.Set && shown.Morale < 40 ? AvInk.State(AvState.Caution) : AvInk.Ink;
        }

        public override float Measure(float width) => StripH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float innerW = Mathf.Max(120f, s.W - 2f * Pad);
            float c0W = Mathf.Floor(innerW * 0.42f);
            float c1W = Mathf.Floor(innerW * 0.28f);
            float c2W = Mathf.Max(60f, innerW - c0W - c1W - 2f * Gap);

            float x0 = Pad;
            AvLay.Place(momLbl.rectTransform, x0, 5f, c0W * 0.56f, 14f);
            AvLay.Place(momTrend.rectTransform, x0 + c0W * 0.56f, 5f, Mathf.Max(20f, c0W * 0.44f - 6f), 14f);
            AvLay.Place(momVal.rectTransform, x0, 19f, c0W, 18f);
            AvLay.Place((RectTransform)momBar.transform, x0, StripH - 11f, c0W - 6f, 5f);

            AvLay.Place(sepA.rectTransform, x0 + c0W + Gap * 0.5f, 8f, 1f, StripH - 16f);

            float x1 = x0 + c0W + Gap;
            AvLay.Place(poolLbl.rectTransform, x1, 5f, c1W, 14f);
            AvLay.Place(poolVal.rectTransform, x1, 19f, c1W, 18f);
            AvLay.Place(poolSub.rectTransform, x1, 37f, c1W, 13f);

            AvLay.Place(sepB.rectTransform, x1 + c1W + Gap * 0.5f, 8f, 1f, StripH - 16f);

            float x2 = x1 + c1W + Gap;
            AvLay.Place(morLbl.rectTransform, x2, 5f, c2W, 14f);
            AvLay.Place(morVal.rectTransform, x2, 19f, c2W, 18f);
            AvLay.Place(docChip.rectTransform, x2, 37f, c2W, 13f);
        }

        public override void Restyle()
        {
            frame.Paint(AvInk.Surface, AvInk.Hairline.WithAlpha(0.55f));
            frame.SetLeftBar(2f, AvInk.Select);
            momLbl.color = poolLbl.color = morLbl.color = AvInk.Dim;
            momVal.color = poolVal.color = AvInk.Ink;
            poolSub.color = docChip.color = AvInk.Dim;
            PaintValues();
            sepA.color = sepB.color = AvInk.Hairline.WithAlpha(0.45f);
            momBar.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
            momBar.FillColor = momBar.FillEnd = AvInk.Friendly;
            momBar.SetVerticesDirty();
        }
    }

    // Crisp Front Sector rows: #ID chip, disambiguated sector title, group count, posture chip (NO PAUSE button, NO rank initials).
    private sealed class StrFrontDeck : AvPart
    {
        private const float RowH = 40f, RowGap = 4f;

        private sealed class Row
        {
            public RectTransform Rect;
            public AvFrame Frame;
            public AvFrame IdPlate;
            public TMP_Text IdText;
            public TMP_Text Title;
            public TMP_Text Sub;
            public TMP_Text PostureTag;
            public int FrontId;
            public WarPosture Posture;
            public bool Selected;
            public bool MainEffort;
            public bool Hover;
            public (int Topology, int FrontId, WarPosture Posture, bool Main, int ObjectiveId, int Groups, int Units, int TrenchPct, bool Selected) Shown;
        }

        private readonly List<Row> rows = new List<Row>(8);
        private readonly Action<int> onSelect;
        private readonly TMP_Text emptyText;
        private AvSlot slot;
        private int count;

        public StrFrontDeck(RectTransform parent, Action<int> onSelect)
        {
            this.onSelect = onSelect;
            Rect = AvLay.Child(parent, "FrontDeck");
            emptyText = AvText.Make(Rect, "Empty", AvTextRole.ProseSmall, "No active frontlines yet.", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(emptyText, false);
            Restyle();
        }

        private Row MakeRow()
        {
            RectTransform rt = AvLay.Child(Rect, "FrontRow" + rows.Count);
            AvFrame frame = AvFrame.Add(rt, "Frame", default);
            frame.Radius = 0f;
            frame.Stroke = 1f;
            frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);

            AvFrame idPlate = AvFrame.Add(rt, "IdPlate", default);
            idPlate.Radius = 0f;
            idPlate.Stroke = 0f;
            idPlate.Bracket = 0f;
            TMP_Text idText = AvText.Make(rt, "IdText", AvTextRole.DataSmall, "#1", TextAlignmentOptions.Center);
            TMP_Text title = AvText.Make(rt, "Title", AvTextRole.Head, string.Empty, TextAlignmentOptions.MidlineLeft);
            TMP_Text sub = AvText.Make(rt, "Sub", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft);
            TMP_Text postureTag = AvText.Make(rt, "PostureTag", AvTextRole.Micro, "HOLD", TextAlignmentOptions.MidlineRight);
            AvText.Fit(idText, false);
            AvText.Fit(title, false);
            AvText.Fit(sub, false);
            AvText.Fit(postureTag, false);
            title.overflowMode = TextOverflowModes.Ellipsis;
            sub.overflowMode = TextOverflowModes.Ellipsis;

            var row = new Row
            {
                Rect = rt,
                Frame = frame,
                IdPlate = idPlate,
                IdText = idText,
                Title = title,
                Sub = sub,
                PostureTag = postureTag,
            };

            AvHit hit = AvHit.On(frame);
            hit.Hover = h => { row.Hover = h; PaintRow(row); };
            hit.Click = e =>
            {
                if (e.button == PointerEventData.InputButton.Left && row.FrontId > 0)
                    onSelect?.Invoke(row.FrontId);
            };
            return row;
        }

        public void Bind(in WarSnapshotView snap, List<WarFrontView> fronts, int selectedFrontId)
        {
            while (rows.Count < fronts.Count) rows.Add(MakeRow());
            AvBind.Active(emptyText, fronts.Count == 0);
            for (int i = 0; i < rows.Count; i++)
            {
                AvBind.Active(rows[i].Rect, i < fronts.Count);
                if (i < fronts.Count) BindRow(rows[i], in snap, fronts[i], selectedFrontId);
            }
            if (count == fronts.Count) return;
            count = fronts.Count;
            // New rows stand in their place at once; the flow makes room for them at its next pass.
            if (slot.W > 0f) Place(slot);
            Changed();
        }

        private static void BindRow(Row r, in WarSnapshotView snap, WarFrontView f, int selectedFrontId)
        {
            int grpCount = StrGeneralSeatModel.CountFrontGroups(in snap, f.Side, f.Id, out int aliveUnits, out _);
            if (grpCount == 0 && f.GroupCount > 0) grpCount = f.GroupCount;
            if (aliveUnits == 0 && f.UnitCount > 0) aliveUnits = f.UnitCount;
            int trench = Mathf.RoundToInt(StrGeneralSeatModel.ComputeFrontEntrench01(in snap, in f) * 100f);

            var next = (WarState.TopologyRevision, f.Id, f.Posture, f.Directive.Priority == WarPriority.Main, f.Directive.ObjectiveId,
                grpCount, aliveUnits, trench, f.Id == selectedFrontId);
            if (r.Shown == next) return;
            r.Shown = next;
            r.FrontId = f.Id;
            r.Posture = f.Posture;
            r.Selected = f.Id == selectedFrontId;
            r.MainEffort = f.Directive.Priority == WarPriority.Main;

            string id = f.Id.ToString(CultureInfo.InvariantCulture);
            AvText.Set(r.IdText, "#" + id);

            // Strip leading "#N · " since the crisp #N chip already displays the sector ID on the left.
            string fullLabel = StrGeneralSeatModel.FrontLabel(in snap, f);
            int dotIdx = fullLabel.IndexOf(" · ", StringComparison.Ordinal);
            string shortTitle = dotIdx > 0 && dotIdx + 3 < fullLabel.Length ? fullLabel.Substring(dotIdx + 3) : fullLabel;
            AvText.Set(r.Title, r.MainEffort ? shortTitle + " ★" : shortTitle);

            string trenchPart = trench >= 5 ? " · TRENCH " + trench.ToString(CultureInfo.InvariantCulture) + "%" : string.Empty;
            string objName = f.Directive.ObjectiveId > 0 ? " → " + StrGeneralSeatModel.ZoneName(in snap, f.Directive.ObjectiveId) : string.Empty;
            AvText.Set(r.Sub,
                grpCount.ToString(CultureInfo.InvariantCulture) + " GRP (" + aliveUnits.ToString(CultureInfo.InvariantCulture) + ")" +
                trenchPart + objName);

            AvText.Set(r.PostureTag, StrGeneralSeatModel.PostureShort(f.Posture));
            AvTip.Set(r.Frame.rectTransform, "Click to focus Front #" + id + " on the map.");
            PaintRow(r);
        }

        public override float Measure(float width)
        {
            if (count == 0) return 24f;
            return count * RowH + (count - 1) * RowGap;
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            slot = s;
            if (count == 0)
            {
                AvLay.Place(emptyText.rectTransform, 4f, 0f, s.W - 8f, 24f);
                return;
            }
            float y = 0f;
            for (int i = 0; i < count; i++)
            {
                Row r = rows[i];
                AvLay.Place(r.Rect, 0f, y, s.W, RowH);
                AvLay.Place(r.IdPlate.rectTransform, 6f, 8f, 30f, 24f);
                AvLay.Place(r.IdText.rectTransform, 6f, 8f, 30f, 24f);
                float tagW = 72f;
                float textX = 42f;
                float textW = Mathf.Max(40f, s.W - textX - tagW - 10f);
                AvLay.Place(r.Title.rectTransform, textX, 4f, textW, 17f);
                AvLay.Place(r.Sub.rectTransform, textX, 20f, textW, 16f); // an arrow needs 16 px, or the text ends in front of it
                AvLay.Place(r.PostureTag.rectTransform, s.W - tagW - 8f, 0f, tagW, RowH);
                y += RowH + RowGap;
            }
        }

        public override void Restyle()
        {
            emptyText.color = AvInk.Dim;
            for (int i = 0; i < rows.Count; i++) PaintRow(rows[i]);
        }

        private static void PaintRow(Row r)
        {
            Color sel = StrUiKit.PickedColor();
            Color postureCol = r.Posture == WarPosture.Breakthrough ? AvInk.Hostile
                : r.Posture == WarPosture.Advance ? AvInk.State(AvState.Caution)
                : r.Posture == WarPosture.FallBack ? AvInk.Dim : AvInk.Friendly;
            Color bg = r.Selected ? Color.Lerp(AvInk.Surface, sel, 0.14f)
                : r.Hover ? AvInk.Raised : AvInk.Surface;
            Color border = r.Selected ? sel : AvInk.Hairline.WithAlpha(0.45f);
            r.Frame.Paint(bg, border);
            r.Frame.SetLeftBar(r.Selected ? 3f : r.MainEffort ? 2f : 0f, r.Selected ? sel : AvInk.State(AvState.Caution));
            r.IdPlate.Paint(r.Selected ? sel.WithAlpha(0.22f) : StrUiKit.SunkenSurface(), Color.clear);
            r.IdText.color = r.Selected ? sel : AvInk.Ink;
            r.Title.color = r.Selected ? sel : AvInk.Ink;
            r.Sub.color = AvInk.Dim;
            r.PostureTag.color = postureCol;
        }
    }

    // Battle Group rows: what each group does, where it is heading, vehicles left and a readiness bar.
    // Up to 12 rows the page scrolls; a longer list scrolls in its own frame, so the orders below stay within reach.
    private sealed class StrGroupDeck : AvPart
    {
        private const int VisibleRows = 12, RowsPerPass = 8;
        private const float RowH = 38f, RowGap = 3f;

        private sealed class Row
        {
            public RectTransform Rect;
            public AvFrame Frame;
            public AvFrame TagPlate;
            public TMP_Text TagText;
            public TMP_Text Name;
            public TMP_Text Sub;
            public TMP_Text CountText;
            public AvGaugeGraphic RdyBar;
            public WarGroupView Group;
            public int KmToGo;
            public bool Selected;
            public bool Hover;
        }

        private readonly List<Row> rows = new List<Row>(48);
        private readonly AvScrollView scroll;
        private readonly Action<int, bool> onSelect;
        private AvSlot slot;
        private int count;

        public StrGroupDeck(RectTransform parent, Action<int, bool> onSelect)
        {
            this.onSelect = onSelect;
            Rect = AvLay.Child(parent, "GroupDeck");
            scroll = new AvScrollView(Rect, true);
            scroll.Content.anchorMin = scroll.Content.anchorMax = scroll.Content.pivot = new Vector2(0f, 1f);
            Restyle();
        }

        private Row MakeRow()
        {
            RectTransform rt = AvLay.Child(scroll.Content, "GroupRow" + rows.Count);
            AvFrame frame = AvFrame.Add(rt, "Frame", default);
            frame.Radius = 0f;
            frame.Stroke = 1f;
            frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);

            AvFrame tagPlate = AvFrame.Add(rt, "Tag", default);
            tagPlate.Radius = 0f;
            tagPlate.Stroke = 0f;
            tagPlate.Bracket = 0f;
            TMP_Text tagText = AvText.Make(rt, "TagTxt", AvTextRole.Micro, "ARM", TextAlignmentOptions.Center);
            TMP_Text name = AvText.Make(rt, "Name", AvTextRole.DataStrong, string.Empty, TextAlignmentOptions.MidlineLeft);
            TMP_Text sub = AvText.Make(rt, "Sub", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft);
            TMP_Text cnt = AvText.Make(rt, "Count", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
            AvText.Fit(tagText, false);
            AvText.Fit(name, false);
            AvText.Fit(sub, false);
            AvText.Fit(cnt, false);
            name.overflowMode = TextOverflowModes.Ellipsis;
            sub.overflowMode = TextOverflowModes.Ellipsis;

            var barGo = new GameObject("RdyBar", typeof(RectTransform), typeof(CanvasRenderer));
            barGo.transform.SetParent(rt, false);
            AvGaugeGraphic rdyBar = barGo.AddComponent<AvGaugeGraphic>();
            rdyBar.Shape = AvGaugeShape.Bar;
            rdyBar.raycastTarget = false;

            var row = new Row
            {
                Rect = rt,
                Frame = frame,
                TagPlate = tagPlate,
                TagText = tagText,
                Name = name,
                Sub = sub,
                CountText = cnt,
                RdyBar = rdyBar,
            };

            AvHit hit = AvHit.On(frame);
            hit.Hover = h => { row.Hover = h; PaintRow(row); };
            hit.Click = e =>
            {
                if (e.button == PointerEventData.InputButton.Left && row.Group.Id > 0)
                {
                    bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                    onSelect?.Invoke(row.Group.Id, shift);
                }
            };
            StyleBar(row);
            return row;
        }

        /// <summary>Shows the groups. False while rows are still missing: building all 48 in one frame is a visible hitch.</summary>
        public bool Bind(in WarSnapshotView snap, List<WarGroupView> groups)
        {
            for (int i = 0; i < RowsPerPass && rows.Count < groups.Count; i++) rows.Add(MakeRow());
            int next = Math.Min(groups.Count, rows.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                AvBind.Active(rows[i].Rect, i < next);
                if (i >= next) continue;
                WarGroupView g = groups[i];
                BindRow(rows[i], in snap, in g, CommandOverlayState.IsGroupSelected(g.Id));
            }
            if (next != count)
            {
                count = next;
                if (slot.W > 0f) Place(slot);
                Changed();
            }
            return next == groups.Count;
        }

        private static void BindRow(Row r, in WarSnapshotView snap, in WarGroupView g, bool selected)
        {
            // Steps of one pixel: a slow recovery must not redraw the page at every war tick.
            SetGaugeValue(r.RdyBar, Mathf.Round(g.Readiness * 50f) / 50f);
            int km = StrGeneralSeatModel.KmToGo(in g);
            if (selected == r.Selected && km == r.KmToGo && SameRow(in g, in r.Group, km > 0)) return;
            r.Group = g;
            r.KmToGo = km;
            r.Selected = selected;
            AvText.Set(r.TagText, StrGeneralSeatModel.GroupTemplateShort(g.Template));
            AvText.Set(r.Name, g.Name);
            AvText.Set(r.Sub, StrGeneralSeatModel.GroupLine(in snap, in g, km));
            AvText.Set(r.CountText, g.AliveCount.ToString(CultureInfo.InvariantCulture) + "/" + g.MaxCount.ToString(CultureInfo.InvariantCulture));
            PaintRow(r);
        }

        private static bool SameRow(in WarGroupView a, in WarGroupView b, bool moving) =>
            a.Id == b.Id && a.Name == b.Name && a.Template == b.Template && a.Mission == b.Mission && a.FrontId == b.FrontId &&
            a.TargetZoneId == b.TargetZoneId && a.Activity == b.Activity && a.IsSettledHold == b.IsSettledHold &&
            a.AliveCount == b.AliveCount && a.MaxCount == b.MaxCount &&
            (!moving || (a.DestX == b.DestX && a.DestZ == b.DestZ));

        private static float Height(int rowCount) => rowCount == 0 ? 0f : rowCount * RowH + (rowCount - 1) * RowGap;

        public override float Measure(float width) => Height(Math.Min(count, VisibleRows));

        public override void Place(AvSlot s)
        {
            base.Place(s);
            slot = s;
            bool overflow = count > VisibleRows;
            // Switched off, the wheel over the rows moves the page.
            scroll.Scroll.enabled = overflow;
            AvLay.Show(scroll.Bar, overflow);
            scroll.Place(s.W, s.H);
            scroll.Content.sizeDelta = new Vector2(s.W, Height(count));
            if (!overflow) scroll.Content.anchoredPosition = Vector2.zero;
            float w = overflow ? s.W - 14f : s.W;
            for (int i = 0; i < count; i++)
            {
                Row r = rows[i];
                AvLay.Place(r.Rect, 0f, i * (RowH + RowGap), w, RowH);
                AvLay.Place(r.TagPlate.rectTransform, 6f, 8f, 38f, 22f);
                AvLay.Place(r.TagText.rectTransform, 6f, 8f, 38f, 22f);
                float rightW = 54f;
                float tx = 50f;
                float tw = Mathf.Max(40f, w - tx - rightW - 10f);
                AvLay.Place(r.Name.rectTransform, tx, 4f, tw, 17f);
                AvLay.Place(r.Sub.rectTransform, tx, 20f, tw, 16f);
                AvLay.Place(r.CountText.rectTransform, w - rightW - 6f, 4f, rightW, 16f);
                AvLay.Place((RectTransform)r.RdyBar.transform, w - rightW - 6f, 24f, rightW, 4f);
            }
        }

        public override void Restyle()
        {
            scroll.Restyle();
            for (int i = 0; i < rows.Count; i++)
            {
                StyleBar(rows[i]);
                PaintRow(rows[i]);
            }
        }

        private static void StyleBar(Row r)
        {
            r.RdyBar.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
            r.RdyBar.FillColor = r.RdyBar.FillEnd = AvInk.Friendly;
            r.RdyBar.SetVerticesDirty();
        }

        private static void PaintRow(Row r)
        {
            Color sel = StrUiKit.PickedColor();
            Color danger = AvInk.State(AvState.Danger);
            bool fallingBack = r.Group.Activity == WarGroupActivity.Withdraw;
            Color bg = r.Selected ? Color.Lerp(AvInk.Surface, sel, 0.15f)
                : r.Hover ? AvInk.Raised : AvInk.Surface;
            Color border = r.Selected ? sel : AvInk.Hairline.WithAlpha(0.42f);
            r.Frame.Paint(bg, border);
            r.Frame.SetLeftBar(r.Selected ? 3f : fallingBack ? 2f : 0f, r.Selected ? sel : danger);
            r.TagPlate.Paint(r.Selected ? sel.WithAlpha(0.22f) : StrUiKit.SunkenSurface(), Color.clear);
            r.TagText.color = r.Selected ? sel : AvInk.Friendly;
            r.Name.color = r.Selected ? sel : AvInk.Ink;
            r.Sub.color = fallingBack ? danger : StrGeneralSeatModel.InContact(r.Group.Activity) ? AvInk.Ink : AvInk.Dim;
            r.CountText.color = StrGeneralSeatModel.HeavyLosses(in r.Group) ? AvInk.State(AvState.Caution) : AvInk.Ink;
        }
    }
}
