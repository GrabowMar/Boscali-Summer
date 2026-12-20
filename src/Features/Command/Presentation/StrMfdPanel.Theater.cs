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
//   2. FRONT SECTORS Card: Crisp #ID sector list (NO PAUSE/GO toggle, NO LG/MG/BG initials), 4-Posture strip
//      (HOLD | ADVANCE | BREAKTHRU | FALL BACK), Priority + ATTACK + DEFEND (and conditional DELETE for drawn lines)
//   3. BATTLE GROUPS Card: Frontline-first macro Battle Group list with multi-select support and 1-click macro orders
//      (ASSIGN FRONT | GARRISON | RESERVE — NO 4-way stance micro strip).
internal sealed partial class StrMfdPanel
{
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
    private StrFrontDeck theaterFrontDeck;
    private AvNote theaterFrontOverflowNote;
    private AvSegmented theaterPostureStrip;
    private AvButtons theaterFrontActionBar;
    private AvButtons theaterDeleteLineBar;

    private AvCard theaterGroupsCard;
    private AvNote theaterGroupSummary;
    private StrGroupDeck theaterGroupDeck;
    private AvNote theaterGroupOverflowNote;
    private AvNote theaterSelectedGroupNote;
    private AvButtons theaterGroupOrderBar;

    private void ComposeTheaterTab(AvConsole console)
    {
        AvFlow page = console.Page(TabTheater);

        // 1. Canonical Theater telemetry strip.
        theaterStrip = Live(TabTheater, page.Add(new StrTheaterStrip(page.Content)));

        // 2. Front Sectors card.
        theaterFrontsCard = Live(TabTheater, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "FRONT SECTORS", brackets: false)));
        AvFlow ff = theaterFrontsCard.Flow;

        theaterPlanNote = ff.Add(new AvNote(ff.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });

        theaterFrontDeck = ff.Add(new StrFrontDeck(
            ff.Content,
            id => SelectFront(id, focusMap: true)));

        theaterFrontOverflowNote = ff.Add(new AvNote(ff.Content, AvTextRole.Micro) { CollapseEmpty = true });

        theaterPostureStrip = ff.Add(new AvSegmented(
            ff.Content,
            "POSTURE",
            TheaterPostureChoices,
            GetSelectedFrontPostureIndex,
            OnSelectedFrontPostureChanged));
        AvTip.Set(theaterPostureStrip.Options[0].Rect, "Hold the line and dig entrenchments.");
        AvTip.Set(theaterPostureStrip.Options[1].Rect, "Measured combined-arms advance along the front.");
        AvTip.Set(theaterPostureStrip.Options[2].Rect, "Concentrated spearhead push on the front's objective.");
        AvTip.Set(theaterPostureStrip.Options[3].Rect, "Withdraw cleanly toward rear fallback positions.");

        theaterFrontActionBar = ff.Buttons(
            new AvControl.Spec("MAIN EFFORT", OnToggleSelectedFrontPriority, AvButtonStyle.Toggle, AvIcon.Star),
            new AvControl.Spec("ATTACK", () => ToggleMapTool(StrMapTool.Attack), AvButtonStyle.Toggle, AvIcon.ArrowUpRight),
            new AvControl.Spec("DEFEND", () => ToggleMapTool(StrMapTool.Defend), AvButtonStyle.Toggle, AvIcon.Shield));
        for (int i = 0; i < theaterFrontActionBar.Controls.Length; i++)
            theaterFrontActionBar.Controls[i].SingleLine();
        AvTip.Set(theaterFrontActionBar.Controls[0].Rect, "Toggle Main Effort priority for reinforcements and air support.");
        AvTip.Set(theaterFrontActionBar.Controls[1].Rect, "Drag from a front onto a hostile zone on the map to launch an offensive.");
        AvTip.Set(theaterFrontActionBar.Controls[2].Rect, "Click a friendly zone to garrison/fortify, or drag to draw a fallback line.");

        theaterDeleteLineBar = ff.Buttons(
            new AvControl.Spec("DELETE DRAWN LINE", OnDeleteSelectedFrontClicked, AvButtonStyle.Danger, AvIcon.Trash));
        theaterDeleteLineBar.Controls[0].SingleLine();
        AvTip.Set(theaterDeleteLineBar.Controls[0].Rect, "Remove the selected player-drawn fallback line.");
        theaterDeleteLineBar.SetShown(false);

        // 3. Battle Groups card (frontline combat groups sorted first; rear garrisons last).
        theaterGroupsCard = Live(TabTheater, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "BATTLE GROUPS", brackets: false)));
        AvFlow gf = theaterGroupsCard.Flow;

        theaterGroupSummary = gf.Add(new AvNote(gf.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });

        theaterGroupDeck = gf.Add(new StrGroupDeck(
            gf.Content,
            (id, shift) => SelectGroup(id, toggleMulti: shift, focusMap: true)));

        theaterGroupOverflowNote = gf.Add(new AvNote(gf.Content, AvTextRole.Micro) { CollapseEmpty = true });

        theaterSelectedGroupNote = gf.Add(new AvNote(gf.Content, AvTextRole.DataSmall, emphasize: true) { CollapseEmpty = true });

        theaterGroupOrderBar = gf.Buttons(
            new AvControl.Spec("ASSIGN FRONT", OnAssignSelectedGroupsToFront, AvButtonStyle.Primary, AvIcon.Flag),
            new AvControl.Spec("GARRISON", OnArmGarrisonForSelectedGroups, AvButtonStyle.Toggle, AvIcon.Shield),
            new AvControl.Spec("RESERVE", OnMoveSelectedGroupsToReserve, AvButtonStyle.Quiet, AvIcon.Clock));
        for (int i = 0; i < theaterGroupOrderBar.Controls.Length; i++)
            theaterGroupOrderBar.Controls[i].SingleLine();
        AvTip.Set(theaterGroupOrderBar.Controls[0].Rect, "Assign all selected Battle Groups to the currently selected front.");
        AvTip.Set(theaterGroupOrderBar.Controls[1].Rect, "Click a friendly zone on the map to garrison all selected Battle Groups there.");
        AvTip.Set(theaterGroupOrderBar.Controls[2].Rect, "Pull all selected Battle Groups into theater reserve to recover readiness.");
    }

    private void ClearTheaterParts()
    {
        theaterStrip = null;
        theaterFrontsCard = null;
        theaterPlanNote = null;
        theaterFrontDeck = null;
        theaterFrontOverflowNote = null;
        theaterPostureStrip = null;
        theaterFrontActionBar = null;
        theaterDeleteLineBar = null;

        theaterGroupsCard = null;
        theaterGroupSummary = null;
        theaterGroupDeck = null;
        theaterGroupOverflowNote = null;
        theaterSelectedGroupNote = null;
        theaterGroupOrderBar = null;
    }

    private void RenderTheaterPage(in WarSnapshotView snap, WarSeatView seat, byte side, bool canCommand)
    {
        // 1. Canonical top strip.
        float share = StrGeneralSeatModel.ComputeMomentumShare(in snap, side);
        int momentumPct = StrGeneralSeatModel.ComputeMomentumPct(in snap, side);
        string trend = StrGeneralSeatModel.UpdateMomentumTrend(side, share, Time.unscaledTime);

        string poolVal = "--";
        string poolSub = string.Empty;
        if (WarState.TryGetPool(side, out WarPoolView pool))
        {
            poolVal = "$" + AvNum.Fixed(pool.Balance, 0) + "M";
            poolSub = "+" + AvNum.Fixed(pool.IncomePerMin, 0) + "M/m";
        }

        float morale = WarState.GetMorale(side);
        WarDoctrine doc = WarState.GetDoctrine(side);
        string docText = doc == WarDoctrine.None ? "No doctrine" : StrGeneralSeatModel.DoctrineLabel(doc);
        theaterStrip.Bind(share, momentumPct, trend, poolVal, poolSub, morale, docText);

        // 2. Front Sectors card — always shows real front plan or tool hint (never hijacked by global causal toast).
        WarFrontView selectedFront = FindFront(selectedFrontId);
        bool hasFront = selectedFront.Id != 0;
        StrMapTool tool = CommandOverlayState.ActiveStrTool;

        string toolHint = TheaterToolHint(tool);
        if (!string.IsNullOrEmpty(toolHint))
        {
            theaterPlanNote.Set(toolHint, AvState.Caution);
        }
        else
        {
            string planLine = !canCommand
                ? MissionProfile.AllowsModule("living-war")
                    ? "Take the Commander Seat above to issue orders."
                    : MfdStrings.Theater.LivingWarOffStrWatches
                : hasFront && !string.IsNullOrEmpty(selectedFront.PlanSentence)
                    ? selectedFront.PlanSentence
                    : StrGeneralSeatModel.FindActivePlanSentence(in snap, side);
            theaterPlanNote.Set(planLine, canCommand ? AvState.Info : AvState.Inert);
        }

        int hiddenFronts = theaterFrontDeck.Bind(in snap, scratch.Fronts, selectedFrontId);
        theaterFrontOverflowNote.Set(
            hiddenFronts > 0 ? "+" + hiddenFronts.ToString(CultureInfo.InvariantCulture) + " more fronts on map (click any front to select)" : string.Empty,
            AvState.Inert);

        theaterPostureStrip.SetShown(hasFront);
        if (hasFront)
        {
            theaterPostureStrip.Refresh();
            for (int i = 0; i < theaterPostureStrip.Options.Length; i++)
                theaterPostureStrip.Options[i].Interactable = canCommand;
        }

        bool isMain = hasFront && selectedFront.Directive.Priority == WarPriority.Main;
        theaterFrontActionBar.Controls[0].Interactable = canCommand && hasFront;
        theaterFrontActionBar.Controls[0].Latched = isMain;
        theaterFrontActionBar.Controls[0].Label = isMain ? "MAIN EFFORT" : "PRIORITY";

        theaterFrontActionBar.Controls[1].Interactable = canCommand && hasFront;
        theaterFrontActionBar.Controls[1].Latched = tool == StrMapTool.Attack;

        theaterFrontActionBar.Controls[2].Interactable = canCommand;
        theaterFrontActionBar.Controls[2].Latched = tool == StrMapTool.Defend;

        bool canDeleteLine = canCommand && hasFront && selectedFront.IsPlayerDrawn;
        theaterDeleteLineBar.SetShown(canDeleteLine);
        if (canDeleteLine) theaterDeleteLineBar.Controls[0].Interactable = true;

        // 3. Battle Groups card (sorted: selected front combat groups first, rear garrisons last).
        int totalVehicles = 0;
        for (int i = 0; i < scratch.Groups.Count; i++)
            totalVehicles += Math.Max(0, scratch.Groups[i].AliveCount);

        CollectActiveSelectedGroups(selectedGroupScratch);
        int selCount = selectedGroupScratch.Count;

        string grpSummary = scratch.Groups.Count == 0
            ? "No Battle Groups fielded. Deploy groups from HQ & INTEL."
            : AvNum.CountLabel(scratch.Groups.Count, "group", "groups") + " · " +
              AvNum.CountLabel(totalVehicles, "vehicle", "vehicles") +
              (selCount > 0 ? " · " + selCount.ToString(CultureInfo.InvariantCulture) + " selected" : " · Front #" + Math.Max(1, selectedFrontId).ToString(CultureInfo.InvariantCulture) + " first");
        theaterGroupSummary.Set(grpSummary, selCount > 0 ? AvState.Ready : AvState.Info);

        int hiddenGroups = theaterGroupDeck.Bind(in snap, scratch.Groups, selectedGroupId);
        theaterGroupOverflowNote.Set(
            hiddenGroups > 0 ? "+" + hiddenGroups.ToString(CultureInfo.InvariantCulture) + " more Battle Groups on map" : string.Empty,
            AvState.Inert);

        bool hasSelGroup = selCount > 0;
        theaterSelectedGroupNote.SetShown(hasSelGroup);
        theaterGroupOrderBar.SetShown(hasSelGroup);

        if (hasSelGroup)
        {
            WarGroupView primary = FindGroup(selectedGroupScratch[0]);
            string selLabel = selCount > 1
                ? selCount.ToString(CultureInfo.InvariantCulture) + " BATTLE GROUPS SELECTED · Orders apply to all selected"
                : primary.Name.ToUpperInvariant() + " · " +
                  StrGeneralSeatModel.GroupMissionLabel(primary.Mission).ToUpperInvariant() +
                  (primary.FrontId > 0 ? " #" + primary.FrontId.ToString(CultureInfo.InvariantCulture) : string.Empty) +
                  " · RDY " + AvNum.PercentWhole(primary.Readiness);
            theaterSelectedGroupNote.Set(selLabel, AvState.Info);

            theaterGroupOrderBar.Controls[0].Interactable = canCommand && hasFront;
            theaterGroupOrderBar.Controls[1].Interactable = canCommand;
            theaterGroupOrderBar.Controls[1].Latched = tool == StrMapTool.Defend;
            theaterGroupOrderBar.Controls[2].Interactable = canCommand;
        }

        string footer = !canCommand
            ? "Theater read-only until Commander Seat is taken."
            : tool != StrMapTool.None
                ? "Map tool armed · Right-click or Esc cancels."
                : "Click a front to set posture · Shift+click groups to multi-select · RMB front/zone to assign.";
        SetFooterWithFeedback(footer, tool != StrMapTool.None ? AvState.Caution : canCommand ? AvState.Ready : AvState.Inert);
        _ = seat;
    }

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
        WarOrderResult res = WarState.SubmitOrder(order);
        if (res.Accepted && (next == WarPosture.Advance || next == WarPosture.Breakthrough))
            WarState.SetFrontExecute(f.Id, true);
        Feedback(res, AvUiCue.Confirm);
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
        WarOrderResult last = default;
        for (int i = 0; i < selectedGroupScratch.Count; i++)
        {
            int gId = selectedGroupScratch[i];
            WarGroupView g = FindGroup(gId);
            last = WarState.CommandGroup(gId, mission, f.Id, g.Id != 0 ? g.Stance : WarGroupStance.Balanced);
        }
        Feedback(last, AvUiCue.Confirm);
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

        WarOrderResult last = default;
        for (int i = 0; i < selectedGroupScratch.Count; i++)
        {
            int gId = selectedGroupScratch[i];
            WarGroupView g = FindGroup(gId);
            last = WarState.CommandGroup(gId, WarGroupMission.Reserve, 0, g.Id != 0 ? g.Stance : WarGroupStance.Balanced);
        }
        Feedback(last, AvUiCue.Release);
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

        public void Bind(float share01, int pct, string trend, string pool, string poolIncome, float morale, string doctrine)
        {
            AvText.Set(momVal, pct.ToString(CultureInfo.InvariantCulture) + "%");
            AvText.Set(momTrend, trend ?? string.Empty);
            SetGaugeValue(momBar, share01);

            AvText.Set(poolVal, pool ?? "--");
            AvText.Set(poolSub, poolIncome ?? string.Empty);

            AvText.Set(morVal, Mathf.RoundToInt(Mathf.Clamp(morale, 0f, 100f)).ToString(CultureInfo.InvariantCulture) + "%");
            AvText.Set(docChip, doctrine ?? string.Empty);

            momTrend.color = string.Equals(trend, "rising", StringComparison.Ordinal) ? AvInk.Friendly
                : string.Equals(trend, "falling", StringComparison.Ordinal) ? AvInk.Hostile : AvInk.Dim;
            morVal.color = morale < 40f ? AvInk.State(AvState.Caution) : AvInk.Ink;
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
            momVal.color = poolVal.color = morVal.color = AvInk.Ink;
            poolSub.color = docChip.color = AvInk.Dim;
            sepA.color = sepB.color = AvInk.Hairline.WithAlpha(0.45f);
            momBar.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
            momBar.FillColor = momBar.FillEnd = AvInk.Friendly;
            momBar.SetVerticesDirty();
        }
    }

    // Crisp Front Sector rows: #ID chip, disambiguated sector title, group count, posture chip (NO PAUSE button, NO rank initials).
    private sealed class StrFrontDeck : AvPart
    {
        private const int MaxRows = 8;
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
        }

        private readonly Row[] rows = new Row[MaxRows];
        private readonly TMP_Text emptyText;
        private int count;

        public StrFrontDeck(RectTransform parent, Action<int> onSelect)
        {
            Rect = AvLay.Child(parent, "FrontDeck");
            emptyText = AvText.Make(Rect, "Empty", AvTextRole.ProseSmall, "No active frontlines yet.", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(emptyText, false);

            for (int i = 0; i < MaxRows; i++)
            {
                RectTransform rt = AvLay.Child(Rect, "FrontRow" + i);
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

                rt.gameObject.SetActive(false);
                rows[i] = row;
            }
            Restyle();
        }

        public int Bind(in WarSnapshotView snap, List<WarFrontView> fronts, int selectedFrontId)
        {
            int total = fronts != null ? fronts.Count : 0;
            int prevCount = count;
            count = Math.Min(total, MaxRows);
            AvBind.Active(emptyText, count == 0);

            for (int i = 0; i < MaxRows; i++)
            {
                Row r = rows[i];
                bool active = i < count;
                AvBind.Active(r.Rect, active);
                if (!active)
                {
                    r.FrontId = 0;
                    continue;
                }

                WarFrontView f = fronts[i];
                r.FrontId = f.Id;
                r.Posture = f.Posture;
                r.Selected = f.Id == selectedFrontId;
                r.MainEffort = f.Directive.Priority == WarPriority.Main;

                AvText.Set(r.IdText, "#" + f.Id.ToString(CultureInfo.InvariantCulture));

                int grpCount = StrGeneralSeatModel.CountFrontGroups(in snap, f.Side, f.Id, out int aliveUnits, out _);
                if (grpCount == 0 && f.GroupCount > 0) grpCount = f.GroupCount;
                if (aliveUnits == 0 && f.UnitCount > 0) aliveUnits = f.UnitCount;

                // Strip leading "#N · " since the crisp #N chip already displays the sector ID on the left.
                string fullLabel = StrGeneralSeatModel.FrontLabel(in snap, f);
                int dotIdx = fullLabel.IndexOf(" · ", StringComparison.Ordinal);
                string shortTitle = dotIdx > 0 && dotIdx + 3 < fullLabel.Length ? fullLabel.Substring(dotIdx + 3) : fullLabel;
                AvText.Set(r.Title, r.MainEffort ? shortTitle + " ★" : shortTitle);

                float entrench = StrGeneralSeatModel.ComputeFrontEntrench01(in snap, in f);
                string trenchPart = entrench >= 0.05f ? " · TRENCH " + AvNum.PercentWhole(entrench) : string.Empty;
                string objName = f.Directive.ObjectiveId > 0 ? " → " + StrGeneralSeatModel.ZoneName(in snap, f.Directive.ObjectiveId) : string.Empty;
                AvText.Set(r.Sub,
                    grpCount.ToString(CultureInfo.InvariantCulture) + " GRP (" + aliveUnits.ToString(CultureInfo.InvariantCulture) + ")" +
                    trenchPart + objName);

                AvText.Set(r.PostureTag, StrGeneralSeatModel.PostureShort(f.Posture));
                AvTip.Set(r.Frame.rectTransform, "Click to focus Front #" + f.Id.ToString(CultureInfo.InvariantCulture) + " on the map.");
                PaintRow(r);
            }

            if (count != prevCount) Changed();
            return Math.Max(0, total - count);
        }

        public override float Measure(float width)
        {
            if (count == 0) return 24f;
            return count * RowH + (count - 1) * RowGap;
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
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
                AvLay.Place(r.Sub.rectTransform, textX, 21f, textW, 15f);
                AvLay.Place(r.PostureTag.rectTransform, s.W - tagW - 8f, 0f, tagW, RowH);
                y += RowH + RowGap;
            }
        }

        public override void Restyle()
        {
            emptyText.color = AvInk.Dim;
            for (int i = 0; i < MaxRows; i++) PaintRow(rows[i]);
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

    // Compact Macro Battle Group rows with multi-select highlighting & readiness bar.
    private sealed class StrGroupDeck : AvPart
    {
        private const int MaxRows = 12;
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
            public int GroupId;
            public bool Selected;
            public bool Hover;
        }

        private readonly Row[] rows = new Row[MaxRows];
        private readonly TMP_Text emptyText;
        private int count;

        public StrGroupDeck(RectTransform parent, Action<int, bool> onSelect)
        {
            Rect = AvLay.Child(parent, "GroupDeck");
            emptyText = AvText.Make(Rect, "Empty", AvTextRole.ProseSmall, "No Battle Groups fielded.", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(emptyText, false);

            for (int i = 0; i < MaxRows; i++)
            {
                RectTransform rt = AvLay.Child(Rect, "GroupRow" + i);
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
                    if (e.button == PointerEventData.InputButton.Left && row.GroupId > 0)
                    {
                        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                        onSelect?.Invoke(row.GroupId, shift);
                    }
                };

                rt.gameObject.SetActive(false);
                rows[i] = row;
            }
            Restyle();
        }

        public int Bind(in WarSnapshotView snap, List<WarGroupView> groups, int fallbackSelectedId)
        {
            int total = groups != null ? groups.Count : 0;
            int prevCount = count;
            count = Math.Min(total, MaxRows);
            AvBind.Active(emptyText, count == 0);

            for (int i = 0; i < MaxRows; i++)
            {
                Row r = rows[i];
                bool active = i < count;
                AvBind.Active(r.Rect, active);
                if (!active)
                {
                    r.GroupId = 0;
                    continue;
                }

                WarGroupView g = groups[i];
                r.GroupId = g.Id;
                r.Selected = CommandOverlayState.IsGroupSelected(g.Id) ||
                             (CommandOverlayState.SelectedGroupIds.Count == 0 && g.Id == fallbackSelectedId);

                AvText.Set(r.TagText, StrGeneralSeatModel.GroupTemplateShort(g.Template));
                AvText.Set(r.Name, g.Name);

                string target = g.Mission switch
                {
                    WarGroupMission.Frontline => g.FrontId > 0 ? "FRONT #" + g.FrontId.ToString(CultureInfo.InvariantCulture) : "FRONT",
                    WarGroupMission.Fallback => g.FrontId > 0 ? "FALLBK #" + g.FrontId.ToString(CultureInfo.InvariantCulture) : "FALLBACK",
                    WarGroupMission.Garrison => g.TargetZoneId > 0 ? "GARR " + StrGeneralSeatModel.ZoneName(in snap, g.TargetZoneId).ToUpperInvariant() : "GARRISON",
                    _ => "RESERVE",
                };
                string holdTag = g.IsSettledHold ? " · DUG IN" : string.Empty;
                AvText.Set(r.Sub, target + holdTag);
                AvText.Set(r.CountText, g.AliveCount.ToString(CultureInfo.InvariantCulture) + "/" + g.MaxCount.ToString(CultureInfo.InvariantCulture));
                SetGaugeValue(r.RdyBar, g.Readiness);
                PaintRow(r);
            }

            if (count != prevCount) Changed();
            return Math.Max(0, total - count);
        }

        public override float Measure(float width)
        {
            if (count == 0) return 22f;
            return count * RowH + (count - 1) * RowGap;
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            if (count == 0)
            {
                AvLay.Place(emptyText.rectTransform, 4f, 0f, s.W - 8f, 22f);
                return;
            }
            float y = 0f;
            for (int i = 0; i < count; i++)
            {
                Row r = rows[i];
                AvLay.Place(r.Rect, 0f, y, s.W, RowH);
                AvLay.Place(r.TagPlate.rectTransform, 6f, 8f, 38f, 22f);
                AvLay.Place(r.TagText.rectTransform, 6f, 8f, 38f, 22f);
                float rightW = 54f;
                float tx = 50f;
                float tw = Mathf.Max(40f, s.W - tx - rightW - 10f);
                AvLay.Place(r.Name.rectTransform, tx, 4f, tw, 17f);
                AvLay.Place(r.Sub.rectTransform, tx, 20f, tw, 16f);
                AvLay.Place(r.CountText.rectTransform, s.W - rightW - 6f, 4f, rightW, 16f);
                AvLay.Place((RectTransform)r.RdyBar.transform, s.W - rightW - 6f, 24f, rightW, 4f);
                y += RowH + RowGap;
            }
        }

        public override void Restyle()
        {
            emptyText.color = AvInk.Dim;
            for (int i = 0; i < MaxRows; i++)
            {
                Row r = rows[i];
                r.RdyBar.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
                r.RdyBar.FillColor = r.RdyBar.FillEnd = AvInk.Friendly;
                r.RdyBar.SetVerticesDirty();
                PaintRow(r);
            }
        }

        private static void PaintRow(Row r)
        {
            Color sel = StrUiKit.PickedColor();
            Color bg = r.Selected ? Color.Lerp(AvInk.Surface, sel, 0.15f)
                : r.Hover ? AvInk.Raised : AvInk.Surface;
            Color border = r.Selected ? sel : AvInk.Hairline.WithAlpha(0.42f);
            r.Frame.Paint(bg, border);
            r.Frame.SetLeftBar(r.Selected ? 3f : 0f, sel);
            r.TagPlate.Paint(r.Selected ? sel.WithAlpha(0.22f) : StrUiKit.SunkenSurface(), Color.clear);
            r.TagText.color = r.Selected ? sel : AvInk.Friendly;
            r.Name.color = r.Selected ? sel : AvInk.Ink;
            r.Sub.color = AvInk.Dim;
            r.CountText.color = AvInk.Ink;
        }
    }
}
