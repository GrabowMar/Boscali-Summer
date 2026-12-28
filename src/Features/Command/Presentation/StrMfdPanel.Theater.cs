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

namespace BoscaliSummer.Features.Command.Presentation;

// Tab 0 — THEATER:
//   1. Unified Top Strip: Canonical Momentum bar + 5s EMA trend, War Pool ($M +/m), Morale %, Active Doctrine chip
//   2. OBJECTIVES Card: staff report, the towns to hold or take (main effort first, then the most urgent) and the orders
//      for the picked one: AUTO | DEFEND | WITHDRAW on ours, AUTO | ATTACK | LEAVE ALONE on any other, TEMPO, MAIN EFFORT
//   3. BATTLE GROUPS Card: groups in contact first, then by town, with what each one does and what is left of it;
//      multi-select and 1-click macro orders (SEND TO TOWN | GARRISON | RESERVE)
// A control that cannot be used is hidden, never greyed. Rows and lines build text only when what they show has changed.
internal sealed partial class StrMfdPanel
{
    private const int ReportLines = 4;

    private static readonly WarIntent[] OwnTownOrders = { WarIntent.Auto, WarIntent.Hold, WarIntent.Withdraw };
    private static readonly WarIntent[] OtherTownOrders = { WarIntent.Auto, WarIntent.Secure, WarIntent.Hold };

    private StrTheaterStrip theaterStrip;

    private AvCard theaterObjectivesCard;
    private AvNote theaterPlanNote;
    private readonly AvNote[] theaterReport = new AvNote[ReportLines];
    private readonly StrReportLine[] reportShown = new StrReportLine[ReportLines];
    private StrObjectiveDeck theaterObjectiveDeck;
    private AvSegmented theaterOwnOrders, theaterOtherOrders, theaterTempo;
    private AvButtons theaterMainEffort;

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

        // 2. Objectives card.
        theaterObjectivesCard = Live(TabTheater, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, MfdStrings.StrPanel.Objectives, brackets: false)));
        AvFlow of = theaterObjectivesCard.Flow;

        theaterPlanNote = of.Add(new AvNote(of.Content, AvTextRole.ProseSmall));
        for (int i = 0; i < ReportLines; i++)
            theaterReport[i] = of.Add(new AvNote(of.Content, AvTextRole.ProseSmall));

        theaterObjectiveDeck = of.Add(new StrObjectiveDeck(of.Content, id => SelectTown(id, focusMap: true)));

        theaterOwnOrders = OrderStrip(of, MfdStrings.StrPanel.Order, () => Array.IndexOf(OwnTownOrders, FindObjective(selectedZoneId).View.Directive.Intent),
            i => OrderTown(OwnTownOrders[i]),
            (MfdStrings.StrPanel.OrderAuto, MfdStrings.StrPanel.OrderAutoTip),
            (MfdStrings.StrPanel.OrderDefend, MfdStrings.StrPanel.OrderDefendTip),
            (MfdStrings.StrPanel.OrderWithdraw, MfdStrings.StrPanel.OrderWithdrawTip));
        theaterOtherOrders = OrderStrip(of, MfdStrings.StrPanel.Order, () => Array.IndexOf(OtherTownOrders, FindObjective(selectedZoneId).View.Directive.Intent),
            i => OrderTown(OtherTownOrders[i]),
            (MfdStrings.StrPanel.OrderAuto, MfdStrings.StrPanel.OrderAutoTip),
            (MfdStrings.StrPanel.OrderAttack, MfdStrings.StrPanel.OrderAttackTip),
            (MfdStrings.StrPanel.OrderLeaveAlone, MfdStrings.StrPanel.OrderLeaveAloneTip));
        theaterTempo = OrderStrip(of, MfdStrings.StrPanel.Tempo, () => (int)FindObjective(selectedZoneId).View.Aggressiveness, OnTempoPicked,
            (MfdStrings.StrPanel.TempoCareful, MfdStrings.StrPanel.TempoCarefulTip),
            (MfdStrings.StrPanel.TempoBalanced, MfdStrings.StrPanel.TempoBalancedTip),
            (MfdStrings.StrPanel.TempoRush, MfdStrings.StrPanel.TempoRushTip));

        theaterMainEffort = of.Buttons(
            new AvControl.Spec(MfdStrings.StrPanel.MainEffort, OnToggleMainEffort, AvButtonStyle.Toggle, AvIcon.Star));
        theaterMainEffort.Controls[0].SingleLine();
        AvTip.Set(theaterMainEffort.Controls[0].Rect, MfdStrings.StrPanel.MainEffortTip);

        // 3. Battle Groups card.
        theaterGroupsCard = Live(TabTheater, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, MfdStrings.StrPanel.BattleGroups, brackets: true)));
        AvFlow gf = theaterGroupsCard.Flow;

        theaterGroupSummary = gf.Add(new AvNote(gf.Content, AvTextRole.ProseSmall));

        theaterGroupDeck = gf.Add(new StrGroupDeck(
            gf.Content,
            (id, shift) => SelectGroup(id, toggleMulti: shift, focusMap: true)));

        theaterSelectedGroupNote = gf.Add(new AvNote(gf.Content, AvTextRole.DataSmall, emphasize: true));

        theaterGroupOrderBar = gf.Add(new AvButtonGrid(gf.Content, 3, 32f));
        AddOrder(theaterGroupOrderBar, MfdStrings.StrPanel.SendToTown, OnSendSelectedGroups, AvButtonStyle.Primary, AvIcon.Flag,
            MfdStrings.StrPanel.SendToTownTip);
        AddOrder(theaterGroupOrderBar, MfdStrings.StrPanel.Garrison, OnArmGarrisonForSelectedGroups, AvButtonStyle.Toggle, AvIcon.Shield,
            MfdStrings.StrPanel.GarrisonTip);
        AddOrder(theaterGroupOrderBar, MfdStrings.StrPanel.Reserve, OnMoveSelectedGroupsToReserve, AvButtonStyle.Quiet, AvIcon.Clock,
            MfdStrings.StrPanel.ReserveTip);
    }

    private static AvSegmented OrderStrip(AvFlow flow, string label, Func<int> get, Action<int> set, params (string Label, string Tip)[] choices)
    {
        var strip = flow.Add(new AvSegmented(flow.Content, label, Array.ConvertAll(choices, c => c.Label), get, set));
        for (int i = 0; i < choices.Length; i++) AvTip.Set(strip.Options[i].Rect, choices[i].Tip);
        return strip;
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
        theaterObjectivesCard = null;
        theaterPlanNote = null;
        Array.Clear(theaterReport, 0, ReportLines);
        Array.Clear(reportShown, 0, ReportLines);
        theaterObjectiveDeck = null;
        theaterOwnOrders = theaterOtherOrders = theaterTempo = null;
        theaterMainEffort = null;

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

        // 2. Objectives card: a hint when one is needed, then the staff report.
        WarObjectiveView town = FindObjective(selectedZoneId).View;
        StrMapTool tool = CommandOverlayState.ActiveStrTool;

        string hint = tool != StrMapTool.None ? TheaterToolHint(tool)
            : !MissionProfile.AllowsModule("living-war") ? MfdStrings.Theater.LivingWarOffStrWatches
            : string.Empty;
        theaterPlanNote.Set(hint, tool != StrMapTool.None ? AvState.Caution : AvState.Inert);
        theaterPlanNote.SetShown(hint.Length > 0);
        BindReport(in snap);

        theaterObjectiveDeck.Bind(in snap, scratch.Objectives, selectedZoneId);

        bool canOrder = canCommand && town.Exists, ours = WarIntel.ZoneOwner(in snap, town.ZoneId) == side;
        ShowStrip(theaterOwnOrders, canOrder && ours);
        ShowStrip(theaterOtherOrders, canOrder && !ours);
        ShowStrip(theaterTempo, canOrder && !ours && town.Directive.Intent == WarIntent.Secure);
        theaterMainEffort.SetShown(canOrder);
        theaterMainEffort.Controls[0].Latched = town.Directive.Priority == WarPriority.Main;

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
                        ? MfdStrings.StrPanel.NoBattleGroupsFielded + "\n" + MfdStrings.StrPanel.NoBattleGroupsHint
                        : MfdStrings.StrPanel.NoBattleGroupsMission
                    : MfdStrings.StrPanel.BattleGroupsSummary(
                        AvNum.CountLabel(groups, MfdStrings.StrPanel.GroupSingular, MfdStrings.StrPanel.GroupPlural),
                        AvNum.CountLabel(vehicles, MfdStrings.StrPanel.VehicleSingular, MfdStrings.StrPanel.VehiclePlural),
                        inContact),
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
                        ? MfdStrings.StrPanel.SelectedGroupsCount(selCount)
                        : MfdStrings.StrPanel.SelectedGroupReady(primary.Name.ToUpperInvariant(), AvNum.PercentWhole(primary.Readiness)),
                    AvState.Info);
            }
            ShowControl(theaterGroupsCard, theaterGroupOrderBar[0], town.Exists);
            theaterGroupOrderBar[1].Latched = tool == StrMapTool.Defend;
        }

        string footer = !canCommand
            ? ReadOnlyFooter(seat, MfdStrings.StrPanel.ReadOnlyUntilCommand)
            : tool != StrMapTool.None
                ? MfdStrings.StrPanel.MapToolArmedFooter
                : "";
        SetFooterWithFeedback(footer, tool != StrMapTool.None ? AvState.Caution : canCommand ? AvState.Ready : AvState.Inert);
    }

    private static void ShowStrip(AvSegmented strip, bool shown)
    {
        strip.SetShown(shown);
        if (shown) strip.Refresh();
    }

    private void BindReport(in WarSnapshotView snap)
    {
        StrStaffReport.Collect(in snap, scratch.Objectives, scratch.Groups, scratch.Report);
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
        StrReportKind.FallingBack => AvState.Danger,
        StrReportKind.LowSupply => AvState.Caution,
        _ => AvState.Inert,
    };

    private void OrderTown(WarIntent intent)
    {
        byte side = WarState.LocalSide;
        if (side == 0 || selectedZoneId == 0) return;
        Feedback(WarState.SubmitOrder(StrOrders.For(WarState.ViewerSnapshot, side, selectedZoneId, intent)), AvUiCue.Confirm);
        Refresh();
    }

    private void OnTempoPicked(int index)
    {
        byte side = WarState.LocalSide;
        if (side == 0 || selectedZoneId == 0) return;
        Feedback(WarState.SubmitOrder(new WarOrder
        {
            Side = side,
            Verb = WarVerbKind.Aggressiveness,
            ZoneId = selectedZoneId,
            Aggressiveness = (WarAggressiveness)index,
        }), AvUiCue.Confirm);
        Refresh();
    }

    private void OnToggleMainEffort()
    {
        byte side = WarState.LocalSide;
        if (side == 0 || selectedZoneId == 0) return;
        WarPriority next = FindObjective(selectedZoneId).IsMain ? WarPriority.Normal : WarPriority.Main;
        Feedback(WarState.SubmitOrder(StrOrders.Priority(WarState.ViewerSnapshot, side, selectedZoneId, next)), AvUiCue.Confirm);
        Refresh();
    }

    private void OnSendSelectedGroups()
    {
        CollectActiveSelectedGroups(selectedGroupScratch);
        if (selectedGroupScratch.Count == 0 || !WarState.TryGetZone(selectedZoneId, out WarZoneView town)) return;
        Feedback(StrOrders.Send(WarState.ViewerSnapshot, WarState.LocalSide, selectedGroupScratch.ToArray(), in town), AvUiCue.Confirm);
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
        StrMapTool.Attack => MfdStrings.StrPanel.ToolHintAttack,
        StrMapTool.Defend => MfdStrings.StrPanel.ToolHintDefend,
        StrMapTool.AirPackage => MfdStrings.StrPanel.ToolHintAirPackage,
        StrMapTool.DeployGroup => MfdStrings.StrPanel.ToolHintDeployGroup,
        StrMapTool.AssignGeneral => MfdStrings.StrPanel.ToolHintAssignGeneral,
        _ => string.Empty,
    };

    // Compact 3-cell Theater Strip: Canonical Momentum + Pool + Morale/Doctrine.
    private sealed class StrTheaterStrip : AvPart
    {
        private const float StripH = 56f, Pad = 10f, Gap = 16f;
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

            momLbl = AvText.Make(Rect, "MomLbl", AvTextRole.Label, MfdStrings.StrPanel.Momentum, TextAlignmentOptions.MidlineLeft);
            momVal = AvText.Make(Rect, "MomVal", AvTextRole.DataStrong, "50%", TextAlignmentOptions.MidlineLeft);
            momTrend = AvText.Make(Rect, "MomTrend", AvTextRole.Micro, MfdStrings.StrPanel.TrendSteady, TextAlignmentOptions.MidlineRight);
            var barGo = new GameObject("MomBar", typeof(RectTransform), typeof(CanvasRenderer));
            barGo.transform.SetParent(Rect, false);
            momBar = barGo.AddComponent<AvGaugeGraphic>();
            momBar.Shape = AvGaugeShape.Bar;
            momBar.raycastTarget = false;

            poolLbl = AvText.Make(Rect, "PoolLbl", AvTextRole.Label, MfdStrings.StrPanel.WarPool, TextAlignmentOptions.MidlineLeft);
            poolVal = AvText.Make(Rect, "PoolVal", AvTextRole.DataStrong, "--", TextAlignmentOptions.MidlineLeft);
            poolSub = AvText.Make(Rect, "PoolSub", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft);

            morLbl = AvText.Make(Rect, "MorLbl", AvTextRole.Label, MfdStrings.StrPanel.Morale, TextAlignmentOptions.MidlineLeft);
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
            AvText.Set(momTrend, MfdStrings.StrPanel.TrendCaption(trend));
            AvText.Set(poolVal, pool < 0 ? "--" : MfdStrings.StrPanel.Millions(pool.ToString(CultureInfo.InvariantCulture)));
            AvText.Set(poolSub, pool < 0 ? string.Empty : MfdStrings.StrPanel.MillionsPerMin(income.ToString(CultureInfo.InvariantCulture)));
            AvText.Set(morVal, morale.ToString(CultureInfo.InvariantCulture) + "%");
            AvText.Set(docChip, doctrine == WarDoctrine.None ? MfdStrings.StrPanel.NoDoctrine : StrGeneralSeatModel.DoctrineLabel(doctrine));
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
            AvLay.Place(momTrend.rectTransform, x0 + c0W * 0.56f, 5f, Mathf.Max(20f, c0W * 0.44f - 8f), 14f);
            AvLay.Place(momVal.rectTransform, x0, 19f, c0W, 18f);
            AvLay.Place((RectTransform)momBar.transform, x0, StripH - 11f, c0W - 8f, 5f);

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
            sepA.color = sepB.color = AvInk.Hairline.WithAlpha(0.68f);
            momBar.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
            momBar.FillColor = momBar.FillEnd = AvInk.Friendly;
            momBar.SetVerticesDirty();
        }
    }

    // Objective rows: a shield for a town of ours and an arrow for one to take, who stands there, and how it goes.
    private sealed class StrObjectiveDeck : AvPart
    {
        private const int MaxRows = 8;
        private const float RowH = 40f, RowGap = 4f, MoreH = 18f, TextX = 42f;

        private sealed class Row
        {
            public RectTransform Rect;
            public AvFrame Frame, Plate;
            public TMP_Text Icon, Title, Sub, Tag;
            public int ZoneId;
            public WarObjectiveState State;
            public bool Selected, Main, Hover;
            public (int Topology, int ZoneId, string Tag, bool Main, int Groups, int Enemy, int TrenchPct, bool Selected) Shown;
        }

        private readonly List<Row> rows = new List<Row>(MaxRows);
        private readonly Action<int> onSelect;
        private readonly TMP_Text note;
        private AvSlot slot;
        private int count, total = -1;

        public StrObjectiveDeck(RectTransform parent, Action<int> onSelect)
        {
            this.onSelect = onSelect;
            Rect = AvLay.Child(parent, "ObjectiveDeck");
            note = AvText.Make(Rect, "Note", AvTextRole.ProseSmall, string.Empty, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(note, false);
            Restyle();
        }

        private Row MakeRow()
        {
            RectTransform rt = AvLay.Child(Rect, "ObjectiveRow" + rows.Count);
            var row = new Row
            {
                Rect = rt,
                Frame = AvFrame.Add(rt, "Frame", default),
                Plate = AvFrame.Add(rt, "Plate", default),
                Icon = AvIcons.Make(rt, AvIcon.Shield, 15f, AvInk.Ink),
                Title = AvText.Make(rt, "Title", AvTextRole.Head, string.Empty, TextAlignmentOptions.MidlineLeft),
                Sub = AvText.Make(rt, "Sub", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft),
                Tag = AvText.Make(rt, "Tag", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineRight),
            };
            row.Frame.Radius = row.Plate.Radius = 0f;
            row.Frame.Bracket = row.Plate.Bracket = 0f;
            row.Frame.Stroke = 1f;
            row.Plate.Stroke = 0f;
            AvLay.Fill(row.Frame.rectTransform);
            AvText.Fit(row.Title, false);
            AvText.Fit(row.Sub, false);
            AvText.Fit(row.Tag, false);
            row.Title.overflowMode = TextOverflowModes.Ellipsis;
            row.Sub.overflowMode = TextOverflowModes.Ellipsis;
            AvTip.Set(row.Frame.rectTransform, MfdStrings.StrPanel.ShowTownTip);

            AvHit hit = AvHit.On(row.Frame);
            hit.Hover = h => { row.Hover = h; PaintRow(row); };
            hit.Click = e =>
            {
                if (e.button == PointerEventData.InputButton.Left && row.ZoneId > 0) onSelect?.Invoke(row.ZoneId);
            };
            return row;
        }

        public void Bind(in WarSnapshotView snap, List<StrObjectiveRow> objectives, int selectedZoneId)
        {
            int next = Math.Min(objectives.Count, MaxRows);
            while (rows.Count < next) rows.Add(MakeRow());

            // The picked town always has a row: it takes the last one when it is further down the list.
            int picked = -1;
            for (int i = MaxRows; i < objectives.Count; i++)
                if (objectives[i].View.ZoneId == selectedZoneId) picked = i;

            bool wider = false;
            for (int i = 0; i < rows.Count; i++)
            {
                AvBind.Active(rows[i].Rect, i < next);
                if (i < next) wider |= BindRow(rows[i], in snap, objectives[i == MaxRows - 1 && picked >= 0 ? picked : i], selectedZoneId);
            }
            if (total != objectives.Count)
            {
                AvBind.Active(note, next == 0 || objectives.Count > next);
                AvText.Set(note, next == 0 ? MfdStrings.StrPanel.NoObjectives : MfdStrings.StrPanel.MoreObjectives(objectives.Count - next));
                total = objectives.Count;
                count = next;
                Changed();
            }
            else if (!wider) return;
            // New rows stand in their place at once; the flow makes room for them at its next pass.
            if (slot.W > 0f) Place(slot);
        }

        /// <summary>True when the state tag has another text, so the title needs another width.</summary>
        private static bool BindRow(Row r, in WarSnapshotView snap, in StrObjectiveRow o, int selectedZoneId)
        {
            WarObjectiveView view = o.View;
            bool selected = view.ZoneId == selectedZoneId;
            var next = (WarState.TopologyRevision, view.ZoneId, o.Tag, o.IsMain, view.GroupCount,
                StrGeneralSeatModel.EnemyLevel(in view), StrGeneralSeatModel.TrenchPercent(in view), selected);
            if (r.Shown == next) return false;
            r.Shown = next;
            r.ZoneId = view.ZoneId;
            r.State = o.State;
            r.Selected = selected;
            r.Main = o.IsMain;

            AvIcons.Set(r.Icon, IconOf(o.State), 15f);
            string name = StrGeneralSeatModel.ZoneName(in snap, view.ZoneId).ToUpperInvariant();
            AvText.Set(r.Title, r.Main ? name + " ★" : name);
            AvText.Set(r.Sub, StrGeneralSeatModel.Forces(in view));
            PaintRow(r);
            return AvText.Set(r.Tag, o.Tag);
        }

        private static AvIcon IconOf(WarObjectiveState state) => state switch
        {
            WarObjectiveState.UnderAttack => AvIcon.AlertTriangle,
            WarObjectiveState.Threatened or WarObjectiveState.Holding => AvIcon.Shield,
            WarObjectiveState.Withdrawing => AvIcon.ArrowBackUp,
            WarObjectiveState.Target => AvIcon.Target,
            WarObjectiveState.LeftAlone => AvIcon.Minus,
            _ => AvIcon.ArrowUpRight,
        };

        public override float Measure(float width) =>
            count == 0 ? 24f : count * RowH + (count - 1) * RowGap + (total > count ? RowGap + MoreH : 0f);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            slot = s;
            for (int i = 0; i < count; i++)
            {
                Row r = rows[i];
                AvLay.Place(r.Rect, 0f, i * (RowH + RowGap), s.W, RowH);
                AvLay.Place(r.Plate.rectTransform, 6f, 8f, 30f, 24f);
                AvLay.Place(r.Icon.rectTransform, 6f, 8f, 30f, 24f);
                float tagW = Mathf.Min(AvText.Width(r.Tag) + 4f, (s.W - TextX) * 0.6f);
                AvLay.Place(r.Title.rectTransform, TextX, 4f, Mathf.Max(40f, s.W - TextX - tagW - 12f), 17f);
                AvLay.Place(r.Tag.rectTransform, s.W - tagW - 8f, 4f, tagW, 17f);
                AvLay.Place(r.Sub.rectTransform, TextX, 20f, s.W - TextX - 8f, 16f);
            }
            AvLay.Place(note.rectTransform, 4f, count == 0 ? 0f : count * (RowH + RowGap), s.W - 8f, count == 0 ? 24f : MoreH);
        }

        public override void Restyle()
        {
            note.color = AvInk.Dim;
            for (int i = 0; i < rows.Count; i++) PaintRow(rows[i]);
        }

        private static void PaintRow(Row r)
        {
            Color sel = StrUiKit.PickedColor();
            r.Frame.Paint(r.Selected ? Color.Lerp(AvInk.Surface, sel, 0.14f) : r.Hover ? AvInk.Raised : AvInk.Surface,
                r.Selected ? sel : AvInk.Hairline.WithAlpha(0.45f));
            r.Frame.SetLeftBar(r.Selected ? 3f : r.Main ? 2f : 0f, r.Selected ? sel : AvInk.State(AvState.Caution));
            r.Plate.Paint(r.Selected ? sel.WithAlpha(0.22f) : StrUiKit.SunkenSurface(), Color.clear);
            r.Icon.color = r.Tag.color = StrUiKit.ObjectiveColor(r.State);
            r.Title.color = r.Selected ? sel : AvInk.Ink;
            r.Sub.color = AvInk.Dim;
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
            TMP_Text tagText = AvText.Make(rt, "TagTxt", AvTextRole.Micro, string.Empty, TextAlignmentOptions.Center);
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
            if (selected == r.Selected && km == r.KmToGo && SameRow(in g, in r.Group)) return;
            r.Group = g;
            r.KmToGo = km;
            r.Selected = selected;
            AvText.Set(r.TagText, StrGeneralSeatModel.GroupTemplateShort(g.Template));
            AvText.Set(r.Name, g.Name);
            AvText.Set(r.Sub, StrGeneralSeatModel.GroupLine(in snap, in g, km));
            AvText.Set(r.CountText, g.AliveCount.ToString(CultureInfo.InvariantCulture) + "/" + g.MaxCount.ToString(CultureInfo.InvariantCulture));
            PaintRow(r);
        }

        private static bool SameRow(in WarGroupView a, in WarGroupView b) =>
            a.Id == b.Id && a.Name == b.Name && a.Template == b.Template && a.Mission == b.Mission &&
            a.TargetZoneId == b.TargetZoneId && a.Activity == b.Activity && a.IsSettledHold == b.IsSettledHold &&
            a.AliveCount == b.AliveCount && a.MaxCount == b.MaxCount;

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
