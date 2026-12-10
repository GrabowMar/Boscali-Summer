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

// The selected front and its orders precede the roster and theater-wide figures.
internal sealed partial class StrMfdPanel
{
    private enum OrderMode : byte { None, Offensive, Move }

    private static readonly string[] PostureChoices = { MfdStrings.Theater.Hold, MfdStrings.Theater.Attack, MfdStrings.Theater.FallBack };
    private static readonly AvIcon[] PostureIcons = { AvIcon.Shield, AvIcon.Swords, AvIcon.ArrowBackUp };
    private static readonly string[] TempoChoices = { MfdStrings.Theater.Careful, MfdStrings.Theater.Balanced, MfdStrings.Theater.Rush };
    private static readonly AvIcon[] TempoIcons = { AvIcon.ShieldLock, AvIcon.Scale, AvIcon.Bolt };

    private StrCommandKpiDeck commandKpiDeck;
    private AvNote planNote;
    private StrSectionBar frontsSection;
    private StrFrontTableDeck frontTable;
    private AvCard frontCard;
    private StrSelectedFrontHeader frontHeader;
    private AvNote seatHint;
    private StrIconSegmented postureStrip;
    private StrIconSegmented tempoStrip;
    private AvButtons modeBar;
    private AvTable<WarZoneView> targetTable;
    private AvButtons airAssaultBar;
    private AvTable<WarRegimentView> moveRegimentTable;
    private AvTable<StrFrontSitrepRow> destTable;
    private AvNote previewNote;
    private AvButtons confirmBar;
    private StrSectionBar offensivesSection;
    private StrOffensiveTableDeck offensiveTable;

    private float prevMomentumPct = -1f;
    private OrderMode mode;
    private int selectedZoneId;
    private int selectedRegimentId;
    private int selectedDestFrontId;
    private bool airAssault;
    private bool hasStaged;
    private WarOrder stagedOrder;
    private WarOrderPreview stagedPreview;

    private void ComposeCommandTab(AvConsole console)
    {
        AvFlow page = console.Page(TabCommand);
        frontCard = Live(TabCommand, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, null, brackets: false)));
        AvFlow f = frontCard.Flow;
        frontHeader = f.Add(new StrSelectedFrontHeader(f.Content));
        seatHint = f.Add(new AvNote(f.Content, AvTextRole.ProseSmall, emphasize: true) { CollapseEmpty = true, MinHeight = 16f });

        postureStrip = f.Add(new StrIconSegmented(f.Content, MfdStrings.Theater.Posture, PostureChoices, PostureIcons, PostureIndex, i => StagePosture((WarPosture)i)));
        tempoStrip = f.Add(new StrIconSegmented(f.Content, MfdStrings.Theater.Tempo, TempoChoices, TempoIcons, TempoIndex, i => StageTempo((WarAggressiveness)i)));

        modeBar = f.Buttons(
            new AvControl.Spec(MfdStrings.Theater.LaunchOffensive, () => ToggleMode(OrderMode.Offensive), AvButtonStyle.Primary, AvIcon.Rocket),
            new AvControl.Spec(MfdStrings.Theater.MoveRegiment, () => ToggleMode(OrderMode.Move), AvButtonStyle.Default, AvIcon.ArrowRight));
        modeBar.Controls[0].SingleLine();
        modeBar.Controls[1].SingleLine();

        targetTable = f.Add(new AvTable<WarZoneView>(f.Content, f.Ticker, 5, new[]
        {
            new AvColumn<WarZoneView>(MfdStrings.Theater.Target, ZoneTitle, weight: 1.5f),
            new AvColumn<WarZoneView>(MfdStrings.Theater.Type, z => StrGeneralSeatModel.ZoneKindLabel(z.Kind), fixedWidth: 70f),
            new AvColumn<WarZoneView>(MfdStrings.Theater.HeldBy, z => z.Owner == 0 ? MfdStrings.Theater.Neutral : MfdStrings.Theater.Enemy, fixedWidth: 64f,
                state: z => z.Owner == 0 ? AvState.Info : AvState.Danger),
            new AvColumn<WarZoneView>(MfdStrings.Theater.Str, z => AvNum.PercentWhole(z.Strength), align: TextAlignmentOptions.MidlineRight, fixedWidth: 44f),
        }));
        targetTable.EmptyText = MfdStrings.Theater.NoEnemyZoneInReachOfThis;
        targetTable.RowClicked += (_, z) => StageOffensive(z.Id);

        airAssaultBar = f.Buttons(new AvControl.Spec(MfdStrings.Theater.AirAssault, OnAirAssaultToggled, AvButtonStyle.Toggle, AvIcon.Helicopter));
        airAssaultBar.Controls[0].SingleLine();

        moveRegimentTable = f.Add(new AvTable<WarRegimentView>(f.Content, f.Ticker, 4, RegimentColumns(withStatus: false),
            rowState: r => ReadinessState(r.Readiness)));
        moveRegimentTable.EmptyText = MfdStrings.Theater.NoRegimentOnThisFront;
        moveRegimentTable.RowClicked += (_, r) =>
        {
            ClearStaged();
            selectedRegimentId = r.Id;
            Refresh();
        };

        destTable = f.Add(new AvTable<StrFrontSitrepRow>(f.Content, f.Ticker, 4, FrontColumns(),
            rowState: r => r.State));
        destTable.EmptyText = MfdStrings.Theater.NoOtherFrontToMoveTo;
        destTable.RowClicked += (_, r) => StageMove(r.FrontId);

        previewNote = f.Add(new AvNote(f.Content, AvTextRole.DataSmall, emphasize: true) { CollapseEmpty = true, MinHeight = 18f });
        confirmBar = f.Buttons(
            new AvControl.Spec(MfdStrings.Theater.ConfirmOrder, OnConfirmClicked, AvButtonStyle.Primary, AvIcon.Check),
            new AvControl.Spec(MfdStrings.Theater.Cancel, CancelOrder, AvButtonStyle.Quiet, AvIcon.X));
        confirmBar.Controls[0].SingleLine();
        confirmBar.Controls[1].SingleLine();

        frontsSection = Live(TabCommand, page.Add(new StrSectionBar(page.Content, MfdStrings.Theater.Fronts, string.Empty, AvIcon.Target)));
        frontTable = Live(TabCommand, page.Add(new StrFrontTableDeck(page.Content, SelectFront)));

        planNote = Live(TabCommand, page.Add(new AvNote(page.Content, AvTextRole.ProseSmall, emphasize: false) { CollapseEmpty = true, MinHeight = 16f }));
        offensivesSection = Live(TabCommand, page.Add(new StrSectionBar(page.Content, MfdStrings.Theater.Offensives, string.Empty, AvIcon.Swords)));
        offensiveTable = Live(TabCommand, page.Add(new StrOffensiveTableDeck(page.Content, FocusZone)));
        commandKpiDeck = Live(TabCommand, page.Add(new StrCommandKpiDeck(page.Content)));

    }

    private void ClearCommandParts()
    {
        commandKpiDeck = null;
        planNote = null;
        frontsSection = null;
        frontTable = null;
        frontCard = null;
        frontHeader = null;
        seatHint = null;
        postureStrip = null;
        tempoStrip = null;
        modeBar = null;
        targetTable = null;
        airAssaultBar = null;
        moveRegimentTable = null;
        destTable = null;
        previewNote = null;
        confirmBar = null;
        offensivesSection = null;
        offensiveTable = null;
        prevMomentumPct = -1f;
    }

    private void RenderCommandPage(in WarSnapshotView snap, WarSeatView seat, byte side, bool seated)
    {
        BindKpiDeck(in snap, side);
        BindPlanStrip(planNote, in snap, side, string.Empty);

        StrGeneralSeatModel.CollectFrontSitrep(in snap, side, scratch.Fronts, scratch.FrontRows);
        int stagingCount = CountActiveOffensivesForSide(in snap, side);
        string frontsSummary = scratch.Fronts.Count.ToString(CultureInfo.InvariantCulture) +
                               (scratch.Fronts.Count == 1 ? " front" : " fronts") +
                               (stagingCount > 0 ? " · " + stagingCount.ToString(CultureInfo.InvariantCulture) + " active" : string.Empty);
        frontsSection.SetSummary(frontsSummary);
        frontTable.Bind(in snap, scratch.Fronts, selectedFrontId);

        WarFrontView front = FindFront(selectedFrontId);
        bool hasFront = front.Id != 0;
        bool canOrder = seated && hasFront;
        if (!canOrder && (mode != OrderMode.None || hasStaged)) ClearDraft();

        frontCard.SetShown(hasFront);
        if (hasFront)
        {
            frontCard.SetHighlight(StrUiKit.PickedColor().WithAlpha(0.18f), StrUiKit.PickedColor());
            string zoneTitle = StrUiKit.MixedTitle(StrGeneralSeatModel.ZoneName(in snap, front.HqZoneId));
            if (string.IsNullOrEmpty(zoneTitle)) zoneTitle = "Front " + front.Id.ToString(CultureInfo.InvariantCulture);
            string statusPill = StrUiKit.MixedTitle(StrGeneralSeatModel.PostureLabel(front.Posture)) + " · " +
                                StrUiKit.MixedTitle(StrGeneralSeatModel.AggressivenessLabel(front.Aggressiveness));
            AvState pillState = front.Posture == WarPosture.Attack ? AvState.Caution
                : front.Posture == WarPosture.FallBack ? AvState.Danger : AvState.Inert;

            string hq = HqStatus(in front, snap.GameTime, out AvState hqState);
            string cmdName = StrUiKit.MixedTitle(StrGeneralSeatModel.FormatCommanderName(front.CommanderName));
            string cmdDetail = StrUiKit.MixedTitle(StrGeneralSeatModel.CommanderTraitText(front.CommanderTrait)) + " · " +
                               front.RegimentCount.ToString(CultureInfo.InvariantCulture) +
                               (front.RegimentCount == 1 ? " regiment" : " regiments");

            MfdPlate area = WarState.TryGetZone(front.HqZoneId, out WarZoneView headquarters)
                ? headquarters.Kind switch
                {
                    WarZoneKind.Airbase => MfdPlate.Airfield,
                    WarZoneKind.Port => MfdPlate.Coast,
                    WarZoneKind.OpsSite => MfdPlate.Convoy,
                    _ => MfdPlate.Contours,
                }
                : MfdPlate.Contours;
            frontHeader.Bind(area,
                "SELECTED FRONT · " + front.Id.ToString(CultureInfo.InvariantCulture),
                zoneTitle,
                statusPill,
                pillState,
                StrUiKit.InitialsOf(front.CommanderName),
                cmdName,
                cmdDetail,
                hq,
                hqState);

            bool showSeatHint = !canOrder && seat.HasPlayerSeat;
            seatHint.SetShown(showSeatHint);
            seatHint.Set(showSeatHint
                ? MfdStrings.Theater.SeatHeldByOrdersLocked(StrUiKit.MixedTitle(seat.HolderName))
                : string.Empty,
                AvState.Caution);
        }

        postureStrip.SetShown(canOrder);
        tempoStrip.SetShown(canOrder);
        modeBar.SetShown(canOrder);
        if (canOrder)
        {
            postureStrip.Refresh();
            tempoStrip.Refresh();
            modeBar.Controls[0].Latched = mode == OrderMode.Offensive;
            modeBar.Controls[1].Latched = mode == OrderMode.Move;
        }

        bool offensive = canOrder && mode == OrderMode.Offensive;
        targetTable.SetShown(offensive);
        airAssaultBar.SetShown(offensive);
        if (offensive)
        {
            StrGeneralSeatModel.CollectReachableEnemyZones(in snap, side, front.Id, scratch, scratch.Zones);
            targetTable.SetItems(scratch.Zones);
            int sel = -1;
            for (int i = 0; i < scratch.Zones.Count; i++) if (scratch.Zones[i].Id == selectedZoneId) { sel = i; break; }
            targetTable.SelectedIndex = sel;
            airAssaultBar.Controls[0].Latched = airAssault;
            EnsureTargetPicker();
        }
        else DisarmTargetPicker();

        bool move = canOrder && mode == OrderMode.Move;
        moveRegimentTable.SetShown(move);
        if (move)
        {
            scratch.FrontRegiments.Clear();
            int sel = -1;
            for (int i = 0; i < scratch.Regiments.Count; i++)
            {
                if (scratch.Regiments[i].FrontId != front.Id) continue;
                if (scratch.Regiments[i].Id == selectedRegimentId) sel = scratch.FrontRegiments.Count;
                scratch.FrontRegiments.Add(scratch.Regiments[i]);
            }
            if (sel < 0 && selectedRegimentId != 0) { ClearStaged(); selectedRegimentId = 0; }
            moveRegimentTable.SetItems(scratch.FrontRegiments);
            moveRegimentTable.SelectedIndex = sel;

            scratch.DestRows.Clear();
            for (int i = 0; i < scratch.FrontRows.Count; i++)
                if (scratch.FrontRows[i].FrontId != front.Id) scratch.DestRows.Add(scratch.FrontRows[i]);
            destTable.SetItems(scratch.DestRows);
            destTable.SelectedIndex = RowIndex(scratch.DestRows, selectedDestFrontId);
        }
        destTable.SetShown(move && selectedRegimentId != 0);

        AvState previewState = AvState.Inert;
        previewNote.Set(canOrder ? PreviewText(out previewState) : string.Empty, previewState);
        confirmBar.SetShown(canOrder && hasStaged);
        confirmBar.Controls[0].Interactable = hasStaged && stagedPreview.Valid;

        WarIntel.CollectOffensives(in snap, side, scratch.Offensives);
        int offStaging = 0;
        for (int i = 0; i < scratch.Offensives.Count; i++)
            if (string.Equals(scratch.Offensives[i].Phase, "STAGING", StringComparison.Ordinal)) offStaging++;
        offensivesSection.SetSummary(scratch.Offensives.Count == 0 ? MfdStrings.Theater.NoneActive
            : offStaging > 0 ? MfdStrings.Theater.Staging(offStaging.ToString(CultureInfo.InvariantCulture))
            : MfdStrings.Theater.ActiveFormat(scratch.Offensives.Count.ToString(CultureInfo.InvariantCulture)));
        offensiveTable.Bind(scratch.Offensives);

        UpdateCommandFooter(seat, seated);
    }

    private void BindKpiDeck(in WarSnapshotView snap, byte side)
    {
        float share = StrGeneralSeatModel.ComputeMomentumShare(in snap, side);
        int pct = Mathf.RoundToInt(share * 100f);
        string delta = prevMomentumPct < 0f ? "steady"
            : pct > prevMomentumPct ? "▲ rising"
            : pct < prevMomentumPct ? "falling" // shortcut: "▼" is missing from the NOA font atlases (drew an empty box), restore it once baked in.
            : pct >= 55 ? "▲ holding" : "steady";
        prevMomentumPct = pct;
        AvState momState = pct >= 55 ? AvState.Ready : pct <= 45 ? AvState.Caution : AvState.Info;

        string poolVal = "--";
        string poolSub = MfdStrings.Theater.Offline;
        AvState poolSubState = AvState.Inert;
        float pool01 = 0f;
        if (WarState.TryGetPool(side, out WarPoolView pool))
        {
            poolVal = Mathf.RoundToInt(pool.Balance).ToString(CultureInfo.InvariantCulture);
            pool01 = Mathf.Clamp01(pool.Balance / 100f);
            int inc = Mathf.RoundToInt(pool.IncomePerMin);
            poolSub = (inc >= 0 ? "+" : string.Empty) + inc.ToString(CultureInfo.InvariantCulture) + " / min";
            poolSubState = inc > 0 ? AvState.Ready : AvState.Info;
        }

        WarDoctrine doc = WarState.GetDoctrine(side);
        string docVal = doc == WarDoctrine.None ? MfdStrings.Theater.None : StrUiKit.MixedTitle(StrGeneralSeatModel.DoctrineLabel(doc));
        string docSub = doc == WarDoctrine.None ? MfdStrings.Theater.SetInChainOfCommand : StrGeneralSeatModel.DoctrineEffect(doc);
        commandKpiDeck.Bind(pct, delta, momState, poolVal, poolSub, pool01, poolSubState, docVal, docSub, doc != WarDoctrine.None);
    }

    private static int CountActiveOffensivesForSide(in WarSnapshotView snap, byte side)
    {
        if (snap.Offensives == null) return 0;
        int n = 0;
        for (int i = 0; i < snap.Offensives.Count; i++)
            if (snap.Offensives[i].Side == side && snap.Offensives[i].Phase != WarOffensivePhase.Cooldown) n++;
        return n;
    }

    private string PreviewText(out AvState state)
    {
        state = AvState.Info;
        if (hasStaged)
        {
            state = !stagedPreview.Valid || stagedPreview.HasGapWarning ? AvState.Caution : AvState.Ready;
            string line = stagedPreview.SummaryLine;
            if (stagedPreview.Valid && stagedPreview.Verb == WarVerbKind.Posture && stagedPreview.OddsRatio > 0f)
                line += " · " + AvNum.Fixed(stagedPreview.OddsRatio, 1) + "x ODDS";
            return line;
        }
        if (mode == OrderMode.Offensive) return MfdStrings.Theater.PickTheTargetInTheListOr;
        if (mode == OrderMode.Move) return selectedRegimentId == 0 ? MfdStrings.Theater.PickTheRegimentToMove : MfdStrings.Theater.PickTheFrontItMovesTo;
        return string.Empty;
    }

    private void UpdateCommandFooter(WarSeatView seat, bool seated)
    {
        if (mode == OrderMode.Offensive && MapPicker.IsBusy)
            Console.Footer.Set(MapPicker.Prompt, AvState.Caution);
        else if (!seat.HasPlayerSeat)
            Console.Footer.Set(MfdStrings.Theater.AiGeneralInCommandClickTakeSeat, AvState.Inert);
        else if (!seated)
            Console.Footer.Set(MfdStrings.Theater.SeatHeldBy(StrUiKit.MixedTitle(seat.HolderName)), AvState.Caution);
        else if (hasStaged)
            Console.Footer.Set(stagedPreview.Valid ? MfdStrings.Theater.OrderReadyPressConfirmOrderToSend : MfdStrings.Theater.OrderNotValidAdjustSelectionOrCancel,
                stagedPreview.Valid ? AvState.Ready : AvState.Caution);
        else
            Console.Footer.Set(MfdStrings.Theater.YouHaveCommandPickAFrontThen, AvState.Ready);
    }

    private bool StagedFor(WarVerbKind verb, int frontId) =>
        hasStaged && stagedOrder.Verb == verb && stagedOrder.FrontId == frontId;

    private int PostureIndex()
    {
        WarFrontView f = FindFront(selectedFrontId);
        if (f.Id == 0) return -1;
        return (int)(StagedFor(WarVerbKind.Posture, f.Id) ? stagedOrder.Posture : f.Posture);
    }

    private int TempoIndex()
    {
        WarFrontView f = FindFront(selectedFrontId);
        if (f.Id == 0) return -1;
        return (int)(StagedFor(WarVerbKind.Aggressiveness, f.Id) ? stagedOrder.Aggressiveness : f.Aggressiveness);
    }

    private void StagePosture(WarPosture posture)
    {
        WarFrontView f = FindFront(selectedFrontId);
        if (f.Id == 0) return;
        ClearStaged();
        mode = OrderMode.None;
        if (posture == f.Posture) { Refresh(); return; }
        Stage(new WarOrder { Side = WarState.LocalSide, Verb = WarVerbKind.Posture, FrontId = f.Id, Posture = posture });
    }

    private void StageTempo(WarAggressiveness tempo)
    {
        WarFrontView f = FindFront(selectedFrontId);
        if (f.Id == 0) return;
        ClearStaged();
        mode = OrderMode.None;
        if (tempo == f.Aggressiveness) { Refresh(); return; }
        Stage(new WarOrder { Side = WarState.LocalSide, Verb = WarVerbKind.Aggressiveness, FrontId = f.Id, Aggressiveness = tempo });
    }

    private void StageOffensive(int zoneId)
    {
        if (zoneId == 0 || selectedFrontId == 0) return;
        mode = OrderMode.Offensive;
        selectedZoneId = zoneId;
        Stage(new WarOrder { Side = WarState.LocalSide, Verb = WarVerbKind.Offensive, FrontId = selectedFrontId, ZoneId = zoneId, IsAirAssault = airAssault });
    }

    private void StageMove(int destFrontId)
    {
        if (selectedRegimentId == 0 || destFrontId == 0) return;
        selectedDestFrontId = destFrontId;
        Stage(new WarOrder { Side = WarState.LocalSide, Verb = WarVerbKind.Reassign, RegimentId = selectedRegimentId, TargetFrontId = destFrontId });
    }

    private void Stage(WarOrder order)
    {
        stagedOrder = order;
        hasStaged = true;
        RecomputeStagedPreview();
        Refresh();
    }

    private void RecomputeStagedPreview()
    {
        stagedPreview = WarState.PreviewOrder(stagedOrder);
        WarState.SetActivePreview(stagedPreview);
    }

    private void ToggleMode(OrderMode next)
    {
        ClearStaged();
        selectedRegimentId = 0;
        mode = mode == next ? OrderMode.None : next;
        Refresh();
    }

    private void OnAirAssaultToggled()
    {
        airAssault = !airAssault;
        if (selectedZoneId != 0) StageOffensive(selectedZoneId);
        else Refresh();
    }

    private void OnConfirmClicked()
    {
        if (!hasStaged || !stagedPreview.Valid) return;
        WarOrderResult result = WarState.SubmitOrder(stagedOrder);
        Feedback(result, AvUiCue.Confirm);
        if (result.Accepted)
        {
            DisarmTargetPicker();
            ClearDraft();
        }
        Refresh();
    }

    private void CancelOrder()
    {
        DisarmTargetPicker();
        ClearDraft();
        Refresh();
    }

    private void ClearStaged()
    {
        hasStaged = false;
        stagedOrder = default;
        stagedPreview = default;
        selectedZoneId = 0;
        selectedDestFrontId = 0;
        WarState.ClearActivePreview();
    }

    private void ClearDraft()
    {
        ClearStaged();
        mode = OrderMode.None;
        selectedRegimentId = 0;
        airAssault = false;
    }

    private static AvColumn<StrFrontSitrepRow>[] FrontColumns() => new[]
    {
        new AvColumn<StrFrontSitrepRow>(MfdStrings.Theater.FrontUpper, r => r.Name, weight: 1.4f),
        new AvColumn<StrFrontSitrepRow>(MfdStrings.Theater.Status, r => r.PostureText, fixedWidth: 82f, state: r => r.State),
        new AvColumn<StrFrontSitrepRow>(MfdStrings.Theater.Tempo, r => r.TempoText, fixedWidth: 74f),
        new AvColumn<StrFrontSitrepRow>(MfdStrings.Theater.Force, r => r.ForceText, align: TextAlignmentOptions.MidlineRight, fixedWidth: 56f),
    };

    private static AvColumn<WarRegimentView>[] RegimentColumns(bool withStatus)
    {
        var name = new AvColumn<WarRegimentView>(MfdStrings.Theater.Regiment, r => MfdStrings.Theater.Reg(r.Id.ToString(CultureInfo.InvariantCulture)), weight: 1f);
        var role = new AvColumn<WarRegimentView>(MfdStrings.Theater.Role, r => StrGeneralSeatModel.RoleLabel(r.Role), fixedWidth: 52f);
        var ready = new AvColumn<WarRegimentView>(MfdStrings.Theater.Ready, r => AvNum.PercentWhole(r.Readiness), align: TextAlignmentOptions.MidlineRight,
            fixedWidth: 52f, state: r => ReadinessState(r.Readiness));
        var units = new AvColumn<WarRegimentView>(MfdStrings.Theater.Units, r => r.UnitCount.ToString(CultureInfo.InvariantCulture),
            align: TextAlignmentOptions.MidlineRight, fixedWidth: 46f);
        if (!withStatus) return new[] { name, role, ready, units };
        var status = new AvColumn<WarRegimentView>(MfdStrings.Theater.Status, r => r.EtaSeconds > 0.5f
            ? "EN ROUTE " + AvNum.Clock(Mathf.Ceil(r.EtaSeconds))
            : r.Role == WarRegimentRole.Reserve ? MfdStrings.Theater.InReserve : MfdStrings.Theater.OnTheLine, fixedWidth: 104f,
            state: r => r.EtaSeconds > 0.5f ? AvState.Caution : AvState.Info);
        return new[] { name, role, ready, units, status };
    }

    private static string ZoneTitle(WarZoneView z) =>
        string.IsNullOrEmpty(z.Name) ? MfdStrings.Theater.Zone(z.Id.ToString(CultureInfo.InvariantCulture)) : z.Name.ToUpperInvariant();

    private static AvState ReadinessState(float readiness) =>
        readiness >= 0.65f ? AvState.Ready : readiness >= 0.35f ? AvState.Info : AvState.Caution;

    private static int RowIndex(List<StrFrontSitrepRow> rows, int frontId)
    {
        for (int i = 0; i < rows.Count; i++) if (rows[i].FrontId == frontId) return i;
        return -1;
    }

    // 3 tactical .kv KPI tiles: Momentum, Pool, Doctrine — 18px AvIcons, 12-segment LED gauges, 3.5px corner fiducials.
    private sealed class StrCommandKpiDeck : AvPart
    {
        private readonly AvFrame[] frames = new AvFrame[3];
        private readonly TMP_Text[] eyebrows = new TMP_Text[3];
        private readonly TMP_Text[] icons = new TMP_Text[3];
        private readonly AvGaugeGraphic[] bars = new AvGaugeGraphic[3];
        private readonly TMP_Text momVal, momDelta, poolVal, poolSub, docVal, docSub;
        private AvState momState = AvState.Caution, poolState = AvState.Ready;
        private bool docActive;

        public StrCommandKpiDeck(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "CommandKpis");
            string[] keys = { "MOMENTUM", "POOL", "DOCTRINE" };
            AvIcon[] glyphs = { AvIcon.ChartArrows, AvIcon.Bolt, AvIcon.ShieldLock };
            for (int i = 0; i < 3; i++)
            {
                frames[i] = AvFrame.Add(Rect, "Tile" + i, default);
                frames[i].Radius = 0f;
                frames[i].Stroke = 0f;
                eyebrows[i] = AvText.Make(Rect, "Key" + i, AvTextRole.Label, keys[i]);
                eyebrows[i].fontStyle = FontStyles.UpperCase;
                AvText.Fit(eyebrows[i], false);
                icons[i] = AvIcons.Make(Rect, glyphs[i], 18f, Color.white);

                var barGo = new GameObject("Bar" + i, typeof(RectTransform), typeof(CanvasRenderer));
                barGo.transform.SetParent(Rect, false);
                bars[i] = barGo.AddComponent<AvGaugeGraphic>();
                bars[i].Shape = AvGaugeShape.Bar;
                bars[i].raycastTarget = false;
            }
            momVal = AvText.Make(Rect, "MomVal", AvTextRole.Display, "50%");
            momDelta = AvText.Make(Rect, "MomDelta", AvTextRole.ProseSmall, MfdStrings.Theater.Steady);

            poolVal = AvText.Make(Rect, "PoolVal", AvTextRole.Display, "--");
            poolSub = AvText.Make(Rect, "PoolSub", AvTextRole.DataSmall, "");
            docVal = AvText.Make(Rect, "DocVal", AvTextRole.Title, MfdStrings.Theater.None);
            docSub = AvText.Make(Rect, "DocSub", AvTextRole.ProseSmall, string.Empty);

            AvText.Fit(momVal, false); AvText.Fit(momDelta, false);
            AvText.Fit(poolVal, false); AvText.Fit(poolSub, false);
            AvText.Fit(docVal, false); AvText.Fit(docSub, false);
            Restyle();
        }

        public void Bind(int pct, string delta, AvState mState, string pVal, string pSub, float pool01, AvState pState, string dVal, string dSub, bool dOn)
        {
            AvText.Set(momVal, pct.ToString(CultureInfo.InvariantCulture) + "%");
            AvText.Set(momDelta, delta);
            bars[0].Value = Mathf.Clamp01(pct / 100f);
            AvText.Set(poolVal, pVal);
            AvText.Set(poolSub, pSub);
            bars[1].Value = Mathf.Clamp01(pool01);
            AvText.Set(docVal, dVal);
            AvText.Set(docSub, dSub);
            bars[2].Value = dOn ? 1f : 0f;
            if (momState != mState || poolState != pState || docActive != dOn)
            {
                momState = mState;
                poolState = pState;
                docActive = dOn;
                Restyle();
            }
        }

        public override float Measure(float width) => 82f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float colW = AvFlowMath.ColumnWidth(s.W, 3, 8f);
            for (int i = 0; i < 3; i++)
            {
                float x = i * (colW + 8f);
                float ix = x + 12f, iw = Mathf.Max(0f, colW - 24f);
                AvLay.Place(frames[i].rectTransform, x, 0f, colW, s.H);
                AvLay.Place(eyebrows[i].rectTransform, ix, 8f, Mathf.Max(0f, iw - 22f), 14f);
                AvLay.Place(icons[i].rectTransform, x + colW - 12f - 18f, 7f, 18f, 18f);
                AvLay.Place((RectTransform)bars[i].transform, ix, s.H - 10f, iw, 4f);
                if (i == 0)
                {
                    float vw = Mathf.Min(iw * 0.56f, AvText.Width(momVal) + 4f);
                    AvLay.Place(momVal.rectTransform, ix, 24f, vw, 26f);
                    AvLay.Place(momDelta.rectTransform, ix + vw + 4f, 30f, Mathf.Max(0f, iw - vw - 4f), 16f);
                }
                else if (i == 1)
                {
                    AvLay.Place(poolVal.rectTransform, ix, 24f, iw, 24f);
                    AvLay.Place(poolSub.rectTransform, ix, 49f, iw, 16f);
                }
                else
                {
                    AvLay.Place(docVal.rectTransform, ix, 24f, iw, 24f);
                    AvLay.Place(docSub.rectTransform, ix, 49f, iw, 16f);
                }
            }
        }

        public override void Restyle()
        {
            Color surface = AvInk.Surface;
            Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
            Color track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
            for (int i = 0; i < 3; i++)
            {


                frames[i].Paint(surface, Color.clear);
                eyebrows[i].color = AvInk.Muted;
                bars[i].Track = track;
            }

            Color momInk = AvInk.State(momState);
            momVal.color = momInk;
            momDelta.color = momInk;
            icons[0].color = momState == AvState.Caution || momState == AvState.Danger ? momInk.WithAlpha(0.65f) : select.WithAlpha(0.45f);
            bars[0].FillColor = bars[0].FillEnd = momInk;

            poolVal.color = AvInk.Ink;
            poolSub.color = poolState == AvState.Ready ? AvInk.State(AvState.Ready) : AvInk.Muted;
            icons[1].color = poolState == AvState.Inert ? AvInk.Dim.WithAlpha(0.35f) : select.WithAlpha(0.45f);
            bars[1].FillColor = bars[1].FillEnd = AvStyleHost.FuiFill("metric-fill", poolState, AvTheme.Accent);

            docVal.color = docActive ? AvInk.Ink : AvInk.Dim;
            docSub.color = AvInk.Dim;
            icons[2].color = docActive ? select.WithAlpha(0.45f) : AvInk.Dim.WithAlpha(0.35f);
            bars[2].FillColor = bars[2].FillEnd = AvStyleHost.FuiFill("metric-fill", docActive ? AvState.Ready : AvState.Inert, AvTheme.Accent);

            for (int i = 0; i < 3; i++) bars[i].SetVerticesDirty();
        }
    }

    // Hairline table for Fronts (# | Front | Status | Tempo | Force) with inline staging bar and 3px Magenta bar on selected front.
    private sealed class StrFrontTableDeck : AvPart
    {
        private const int MaxRows = 6;
        private const float HeadH = 20f, RowH = 34f;

        private readonly Action<int> onPick;
        private readonly TMP_Text[] headers = new TMP_Text[5];
        private readonly Image headRule;
        private readonly FrontSlot[] rows = new FrontSlot[MaxRows];
        private readonly AvNote emptyNote;
        private int count;

        private sealed class FrontSlot
        {
            public RectTransform Rect;
            public AvFrame Back;
            public Image LeftBar, Hairline;
            public TMP_Text Num, Name, PostureIcon, Status, Tempo, Force;
            public AvGaugeGraphic Bar;
            public AvHit Hit;
            public int FrontId;
            public bool Selected, Hover, ShowBar;
            public AvState StatusState;
        }

        public StrFrontTableDeck(RectTransform parent, Action<int> onSelect)
        {
            onPick = onSelect;
            Rect = AvLay.Child(parent, "FrontTable");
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
                var r = new FrontSlot { Rect = AvLay.Child(Rect, "FrontRow" + i) };
                r.Back = AvFrame.Add(r.Rect, "Back", default);
                AvLay.Fill(r.Back.rectTransform);
                r.LeftBar = AvLay.Solid(r.Rect, "SelBar", Color.clear);
                r.Hairline = AvLay.Solid(r.Rect, "Line", Color.clear);
                r.Num = AvText.Make(r.Rect, "Num", AvTextRole.DataSmall, string.Empty);
                r.Name = AvText.Make(r.Rect, "Name", AvTextRole.Prose, string.Empty);
                r.PostureIcon = AvIcons.Make(r.Rect, AvIcon.Shield, 12f, Color.white);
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
                r.Hit.Click = e => { if (e.button == PointerEventData.InputButton.Left && r.FrontId != 0) onPick?.Invoke(r.FrontId); };
                rows[i] = r;
            }
            emptyNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 26f };
            emptyNote.Set(MfdStrings.Theater.NoActiveFronts);
            Restyle();
        }

        public void Bind(in WarSnapshotView snap, List<WarFrontView> fronts, int selectedFrontId)
        {
            int next = fronts != null ? Mathf.Min(fronts.Count, MaxRows) : 0;
            bool countChanged = next != count;
            count = next;
            emptyNote.SetShown(count == 0);
            for (int i = 0; i < MaxRows; i++)
            {
                FrontSlot r = rows[i];
                bool show = i < count;
                AvBind.Active(r.Rect, show);
                if (!show) { r.FrontId = 0; continue; }

                WarFrontView f = fronts[i];
                r.FrontId = f.Id;
                r.Selected = f.Id == selectedFrontId;
                AvText.Set(r.Num, f.Id.ToString(CultureInfo.InvariantCulture));
                string zName = StrUiKit.MixedTitle(StrGeneralSeatModel.ZoneName(in snap, f.HqZoneId));
                AvText.Set(r.Name, string.IsNullOrEmpty(zName) ? MfdStrings.Theater.Front(f.Id.ToString(CultureInfo.InvariantCulture)) : zName);
                AvText.Set(r.Tempo, StrUiKit.MixedTitle(StrGeneralSeatModel.AggressivenessLabel(f.Aggressiveness)));
                AvText.Set(r.Force, MfdStrings.Theater.RegFormat(f.RegimentCount.ToString(CultureInfo.InvariantCulture)));

                string stText = StrUiKit.MixedTitle(StrGeneralSeatModel.PostureLabel(f.Posture));
                AvState stState = !f.HqAlive ? AvState.Danger : AvState.Inert;
                bool showBar = false;
                float bar01 = 0f;
                if (snap.Offensives != null)
                {
                    for (int o = 0; o < snap.Offensives.Count; o++)
                    {
                        WarOffensiveView off = snap.Offensives[o];
                        if (off.Side != f.Side || off.FrontId != f.Id || off.Phase == WarOffensivePhase.Cooldown) continue;
                        showBar = true;
                        bar01 = off.Phase == WarOffensivePhase.BuildUp
                            ? Mathf.Clamp01(1f - off.BuildUpRemainingS / 45f)
                            : Mathf.Clamp01(off.Progress);
                        stText = off.Phase == WarOffensivePhase.BuildUp ? "Staging" : "Push";
                        stState = !f.HqAlive ? AvState.Danger : off.Phase == WarOffensivePhase.BuildUp ? AvState.Caution : AvState.Ready;
                        break;
                    }
                }
                r.ShowBar = showBar;
                r.StatusState = stState;
                AvBind.Active(r.Bar, showBar);
                if (showBar) r.Bar.Value = bar01;
                AvIcons.Set(r.PostureIcon, PostureIconOf(f.Posture), 12f);
                AvText.Set(r.Status, stText);
                PaintRow(r);
            }
            if (countChanged) Changed();
        }

        public override float Measure(float width) => HeadH + (count == 0 ? 28f : count * RowH);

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
                emptyNote.Place(new AvSlot(pad, HeadH + 4f, s.W - 2f * pad, 22f));
                return;
            }
            for (int i = 0; i < count; i++)
            {
                FrontSlot r = rows[i];
                float ry = HeadH + i * RowH;
                AvLay.Place(r.Rect, 0f, ry, s.W, RowH);
                AvLay.Place(r.LeftBar.rectTransform, 0f, 0f, 3f, RowH);
                AvLay.Place(r.Hairline.rectTransform, 0f, RowH - 1f, s.W, 1f);
                AvLay.Place(r.Num.rectTransform, x0, 0f, wNum, RowH);
                AvLay.Place(r.Name.rectTransform, x1, 0f, wName, RowH);
                AvLay.Place(r.PostureIcon.rectTransform, x2, (RowH - 12f) * 0.5f, 12f, 12f);
                AvLay.Place(r.Status.rectTransform, x2 + 15f, 0f, r.ShowBar ? 48f : Mathf.Max(20f, wSt - 15f), RowH);
                AvLay.Place((RectTransform)r.Bar.transform, x2 + 66f, (RowH - 4f) * 0.5f, 34f, 4f);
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

        private static void PaintRow(FrontSlot r)
        {
            Color bg = r.Selected ? AvInk.Raised : r.Hover ? AvInk.Surface : Color.clear;
            r.Back.Paint(bg, Color.clear);
            r.LeftBar.color = r.Selected ? StrUiKit.PickedColor() : Color.clear;
            r.Hairline.color = AvInk.Hairline;
            r.Num.color = r.Selected ? StrUiKit.PickedColor() : AvInk.Dim;
            r.Name.color = AvInk.Ink;
            Color stColor = r.StatusState == AvState.Inert ? AvInk.Dim : AvInk.State(r.StatusState);
            r.PostureIcon.color = stColor;
            r.Status.color = stColor;
            r.Tempo.color = r.Selected ? AvInk.Ink : AvInk.Dim;
            r.Force.color = r.Selected ? AvInk.Ink : AvInk.Dim;
            r.Bar.Track = StrUiKit.RaisedSlot();
            r.Bar.FillColor = r.Bar.FillEnd = stColor;
            r.Bar.SetVerticesDirty();
        }

        private static AvIcon PostureIconOf(WarPosture p) => p switch
        {
            WarPosture.Attack => AvIcon.Swords,
            WarPosture.FallBack => AvIcon.ArrowBackUp,
            _ => AvIcon.Shield,
        };
    }

    // Icon-equipped segmented control for Posture / Tempo with crisp single-line labels.
    private sealed class StrIconSegmented : AvPart
    {
        private const float WellPad = 2f;
        private readonly AvFrame well;
        private readonly TMP_Text label;
        private readonly AvControl[] options;
        private readonly Func<int> get;

        public AvControl[] Options => options;

        public StrIconSegmented(RectTransform parent, string labelText, string[] choices, AvIcon[] icons, Func<int> getter, Action<int> set)
        {
            Rect = AvLay.Child(parent, "Segmented " + labelText);
            get = getter;
            well = AvFrame.Add(Rect, "Well", default);
            well.Radius = 0f; well.Stroke = 0f; well.Bracket = 0f;
            label = AvText.Make(Rect, "Label", AvTextRole.Label, labelText, TextAlignmentOptions.MidlineLeft, true);
            options = new AvControl[choices.Length];
            for (int i = 0; i < choices.Length; i++)
            {
                int index = i;
                AvIcon icon = icons != null && i < icons.Length ? icons[i] : AvIcon.None;
                options[i] = AvControl.Make(Rect, new AvControl.Spec(choices[i], () => { set?.Invoke(index); Refresh(); }, AvButtonStyle.Default, icon), "seg-option");
                options[i].SingleLine();
                options[i].SetRadius(0f);
                if (options[i].Glyph != null)
                {
                    options[i].Glyph.rectTransform.anchoredPosition = new Vector2(6f, 0f);
                    options[i].SetLabelInsets(21f, 0f, 5f, 0f);
                }
            }
            Refresh();
            Restyle();
        }

        public void Refresh()
        {
            int sel = get != null ? get() : -1;
            for (int i = 0; i < options.Length; i++) options[i].Latched = i == sel;
        }

        private bool Stacked(float width)
        {
            float widest = 0f;
            foreach (AvControl option in options) widest = Mathf.Max(widest, option.PreferredWidth);
            return label.text.Length > 0 && AvText.Width(label) + 8f + options.Length * widest + Mathf.Max(0, options.Length - 1) * 2f + 2f * WellPad > width;
        }

        private float GroupWidth(float width) =>
            label.text.Length == 0 || Stacked(width) ? width : Mathf.Min(width * 0.76f, options.Length * 112f + 2f * WellPad);

        private float ControlsHeight(float width)
        {
            float innerW = Mathf.Max(1f, width - 2f * WellPad);
            float column = AvFlowMath.ColumnWidth(innerW, options.Length, 2f), height = 32f;
            foreach (AvControl option in options) height = Mathf.Max(height, option.PreferredHeight(column) + 2f * WellPad);
            return height;
        }

        public override float Measure(float width)
        {
            float group = GroupWidth(width), controls = ControlsHeight(group);
            if (Stacked(width)) return AvText.Height(label, width) + 4f + controls;
            return Mathf.Max(controls, label.text.Length == 0 ? 0f : AvText.Height(label, width - group - 8f) + 8f);
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            bool stacked = Stacked(s.W);
            float gw = GroupWidth(s.W), innerW = Mathf.Max(0f, gw - 2f * WellPad);
            float ow = AvFlowMath.ColumnWidth(innerW, options.Length, 2f), height = ControlsHeight(gw);
            float labelH = stacked ? AvText.Height(label, s.W) : s.H, y = stacked ? labelH + 4f : (s.H - height) * 0.5f;
            label.gameObject.SetActive(label.text.Length > 0);
            AvLay.Place(label.rectTransform, 0f, 0f, stacked ? s.W : Mathf.Max(0f, s.W - gw - 8f), labelH);
            float gx = s.W - gw;
            AvLay.Place(well.rectTransform, gx, y, gw, height);
            float optH = Mathf.Max(20f, height - 2f * WellPad);
            for (int i = 0; i < options.Length; i++)
                AvLay.Place(options[i].Rect, gx + WellPad + i * (ow + 2f), y + WellPad, ow, optH);
        }

        public override void Restyle()
        {
            well.Paint(AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground), Color.clear);
            label.color = AvStyleHost.FuiInk("row-name", AvTheme.Dim);
            foreach (AvControl o in options) o.Restyle();
        }
    }

    // Selected front header + commander avatar row inside the highlighted s2 card.
    private sealed class StrSelectedFrontHeader : AvPart
    {
        private readonly TMP_Text eyebrow, title, cmdName, cmdSub;
        private readonly StrPill statusPill, hqPill;
        private readonly StrAvatar avatar;
        private readonly MfdPlateArt areaArt;
        private MfdPlate? areaPlate, paintedPlate;
        private float placedW = -1f;

        public StrSelectedFrontHeader(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "SelectedFrontHeader");
            areaArt = AvLay.Child(Rect, "HQ terrain").gameObject.AddComponent<MfdPlateArt>();
            areaArt.FadeRight = true;
            areaArt.enabled = false;
            areaArt.raycastTarget = false;
            eyebrow = AvText.Make(Rect, "Eyebrow", AvTextRole.Label, MfdStrings.Theater.SelectedFront);
            eyebrow.fontStyle = FontStyles.UpperCase;
            title = AvText.Make(Rect, "Title", AvTextRole.Title, string.Empty);
            statusPill = new StrPill(Rect, "StatusPill");

            avatar = new StrAvatar(Rect, "CommanderAvatar", tacticalBadge: true);
            cmdName = AvText.Make(Rect, "Commander", AvTextRole.Head, string.Empty);
            cmdSub = AvText.Make(Rect, "Trait", AvTextRole.ProseSmall, string.Empty);
            hqPill = new StrPill(Rect, "HqPill");

            AvText.Fit(eyebrow, false); AvText.Fit(title, false);
            AvText.Fit(cmdName, false); AvText.Fit(cmdSub, false);
            Restyle();
        }

        public void Bind(MfdPlate area, string eb, string frontTitle, string statusText, AvState statusSt,
            string initials, string commander, string detail, string hqText, AvState hqSt)
        {
            areaPlate = area;
            AvText.Set(eyebrow, eb);
            AvText.Set(title, frontTitle);
            statusPill.Set(statusText, statusSt);
            Color rim = statusSt == AvState.Caution ? AvInk.State(AvState.Caution)
                : statusSt == AvState.Danger ? AvInk.State(AvState.Danger) : AvInk.Select;
            AvIcon rankIcon = statusSt == AvState.Inert ? AvIcon.Star : AvIcon.Crest;
            avatar.SetBadge(initials, rankIcon, rim, AvInk.State(AvState.Caution));
            AvText.Set(cmdName, commander);
            AvText.Set(cmdSub, detail);
            hqPill.Set(hqText, hqSt);
            if (placedW > 0f) Arrange(placedW);
        }

        public override float Measure(float width) => 96f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            placedW = s.W;
            Arrange(s.W);
        }

        private void Arrange(float w)
        {
            bool allowArt = w >= 390f && areaPlate.HasValue && AvConsoleLook.Art && AvFxDriver.Tier != AvFxTier.Off;
            if (allowArt && paintedPlate != areaPlate)
            {
                MfdPlates.Apply(areaArt, areaPlate.Value);
                paintedPlate = areaPlate;
            }
            bool illustrate = allowArt && areaArt.texture != null;
            areaArt.enabled = illustrate;
            float left = illustrate ? 60f : 0f;
            if (illustrate) AvLay.Place(areaArt.rectTransform, 0f, 0f, 50f, 50f);
            float stW = Mathf.Min(w * 0.42f, Mathf.Max(84f, statusPill.PreferredWidth));
            AvLay.Place(eyebrow.rectTransform, left, 1f, Mathf.Max(0f, w - left - stW - 8f), 14f);
            AvLay.Place(title.rectTransform, left, 17f, Mathf.Max(0f, w - left - stW - 8f), 24f);
            statusPill.Place(Mathf.Max(0f, w - stW), 8f, stW, 22f);

            float cy = 55f;
            avatar.Place(0f, cy, 36f);
            float hqW = Mathf.Min(w * 0.34f, Mathf.Max(68f, hqPill.PreferredWidth));
            float tx = 46f;
            float tw = Mathf.Max(0f, w - tx - hqW - 8f);
            AvLay.Place(cmdName.rectTransform, tx, cy, tw, 18f);
            AvLay.Place(cmdSub.rectTransform, tx, cy + 19f, tw, 16f);
            hqPill.Place(Mathf.Max(0f, w - hqW), cy + 7f, hqW, 22f);
        }

        public override void Restyle()
        {
            areaArt.color = MfdPlates.Tint();
            eyebrow.color = StrUiKit.PickedColor();
            title.color = AvInk.Ink;
            statusPill.Restyle();
            avatar.Restyle();
            cmdName.color = AvInk.Ink;
            cmdSub.color = AvInk.Dim;
            hqPill.Restyle();
        }
    }

    // Hairline Offensives table (Objective | Side with APP-6 frame | Phase | Prog).
    private sealed class StrOffensiveTableDeck : AvPart
    {
        private const int MaxRows = 6;
        private const float HeadH = 20f, RowH = 34f;

        private readonly Action<int> onFocus;
        private readonly TMP_Text[] headers = new TMP_Text[4];
        private readonly Image headRule;
        private readonly OffSlot[] rows = new OffSlot[MaxRows];
        private readonly AvNote emptyNote;
        private int count;

        private sealed class OffSlot
        {
            public RectTransform Rect;
            public AvFrame Back;
            public Image Hairline;
            public TMP_Text PhaseIcon, Objective, SideText, Phase, Prog;
            public StrApp6Mark Mark;
            public AvHit Hit;
            public int ZoneId;
            public bool Ours, Hover, Staging;
        }

        public StrOffensiveTableDeck(RectTransform parent, Action<int> focusZone)
        {
            onFocus = focusZone;
            Rect = AvLay.Child(parent, "OffensiveTable");
            string[] cols = { "OBJECTIVE", "SIDE", "PHASE", "PROG" };
            for (int i = 0; i < 4; i++)
            {
                headers[i] = AvText.Make(Rect, "H" + i, AvTextRole.Label, cols[i],
                    i == 3 ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft);
                headers[i].fontStyle = FontStyles.UpperCase;
                AvText.Fit(headers[i], false);
            }
            headRule = AvLay.Solid(Rect, "HeadRule", Color.clear);

            for (int i = 0; i < MaxRows; i++)
            {
                var r = new OffSlot { Rect = AvLay.Child(Rect, "OffRow" + i) };
                r.Back = AvFrame.Add(r.Rect, "Back", default);
                AvLay.Fill(r.Back.rectTransform);
                r.Hairline = AvLay.Solid(r.Rect, "Line", Color.clear);
                r.PhaseIcon = AvIcons.Make(r.Rect, AvIcon.Rocket, 12f, Color.white);
                r.Objective = AvText.Make(r.Rect, "Obj", AvTextRole.Prose, string.Empty);
                r.Mark = StrApp6Mark.Add(r.Rect, "Mark", StrApp6Shape.Friendly);
                r.SideText = AvText.Make(r.Rect, "Side", AvTextRole.ProseSmall, string.Empty);
                r.Phase = AvText.Make(r.Rect, "Phase", AvTextRole.ProseSmall, string.Empty);
                r.Prog = AvText.Make(r.Rect, "Prog", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
                AvText.Fit(r.Objective, false); AvText.Fit(r.SideText, false);
                AvText.Fit(r.Phase, false); AvText.Fit(r.Prog, false);

                r.Hit = AvHit.On(r.Back);
                r.Hit.Hover = h => { r.Hover = h; PaintRow(r); };
                r.Hit.Click = e => { if (e.button == PointerEventData.InputButton.Left && r.ZoneId != 0) onFocus?.Invoke(r.ZoneId); };
                rows[i] = r;
            }
            emptyNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 26f };
            emptyNote.Set(MfdStrings.Theater.NoOffensiveUnderWay);
            Restyle();
        }

        public void Bind(List<WarOffensiveRow> list)
        {
            int next = list != null ? Mathf.Min(list.Count, MaxRows) : 0;
            bool countChanged = next != count;
            count = next;
            emptyNote.SetShown(count == 0);
            for (int i = 0; i < MaxRows; i++)
            {
                OffSlot r = rows[i];
                bool show = i < count;
                AvBind.Active(r.Rect, show);
                if (!show) { r.ZoneId = 0; continue; }

                WarOffensiveRow item = list[i];
                r.ZoneId = item.TargetZoneId;
                r.Ours = item.Ours;
                r.Staging = string.Equals(item.Phase, "STAGING", StringComparison.OrdinalIgnoreCase);
                r.Mark.Shape = item.Ours ? StrApp6Shape.Friendly : StrApp6Shape.Hostile;
                r.Mark.SetVerticesDirty();
                AvIcons.Set(r.PhaseIcon, r.Staging ? AvIcon.Clock : AvIcon.Rocket, 12f);
                AvText.Set(r.Objective, StrUiKit.MixedTitle(item.Objective));
                AvText.Set(r.SideText, item.Ours ? MfdStrings.Theater.Ours : MfdStrings.Theater.EnemyLabel);
                AvText.Set(r.Phase, StrUiKit.MixedTitle(item.Phase));
                AvText.Set(r.Prog, item.Progress);
                PaintRow(r);
            }
            if (countChanged) Changed();
        }

        public override float Measure(float width) => HeadH + (count == 0 ? 28f : count * RowH);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float wSide = 96f, wPhase = 84f, wProg = 54f, pad = 8f, gap = 6f;
            float wObj = Mathf.Max(40f, s.W - wSide - wPhase - wProg - 2f * pad - 3f * gap);
            float x0 = pad, x1 = x0 + wObj + gap, x2 = x1 + wSide + gap, x3 = x2 + wPhase + gap;

            AvLay.Place(headers[0].rectTransform, x0, 0f, wObj, HeadH);
            AvLay.Place(headers[1].rectTransform, x1, 0f, wSide, HeadH);
            AvLay.Place(headers[2].rectTransform, x2, 0f, wPhase, HeadH);
            AvLay.Place(headers[3].rectTransform, x3, 0f, wProg, HeadH);
            AvLay.Place(headRule.rectTransform, 0f, HeadH - 1f, s.W, 1f);

            if (count == 0)
            {
                emptyNote.Place(new AvSlot(pad, HeadH + 4f, s.W - 2f * pad, 22f));
                return;
            }
            for (int i = 0; i < count; i++)
            {
                OffSlot r = rows[i];
                float ry = HeadH + i * RowH;
                AvLay.Place(r.Rect, 0f, ry, s.W, RowH);
                AvLay.Place(r.Hairline.rectTransform, 0f, RowH - 1f, s.W, 1f);
                AvLay.Place(r.PhaseIcon.rectTransform, x0, (RowH - 12f) * 0.5f, 12f, 12f);
                AvLay.Place(r.Objective.rectTransform, x0 + 16f, 0f, Mathf.Max(24f, wObj - 16f), RowH);
                AvLay.Place(r.Mark.rectTransform, x1, (RowH - 14f) * 0.5f, 14f, 14f);
                AvLay.Place(r.SideText.rectTransform, x1 + 20f, 0f, wSide - 20f, RowH);
                AvLay.Place(r.Phase.rectTransform, x2, 0f, wPhase, RowH);
                AvLay.Place(r.Prog.rectTransform, x3, 0f, wProg, RowH);
            }
        }

        public override void Restyle()
        {
            for (int i = 0; i < 4; i++) headers[i].color = AvInk.Muted;
            headRule.color = AvInk.Hairline;
            emptyNote.Restyle();
            for (int i = 0; i < MaxRows; i++) PaintRow(rows[i]);
        }

        private static void PaintRow(OffSlot r)
        {
            r.Back.Paint(r.Hover ? AvInk.Surface : Color.clear, Color.clear);
            r.Hairline.color = AvInk.Hairline;
            r.Objective.color = AvInk.Ink;
            Color sideColor = r.Ours ? StrUiKit.FriendlyBlue() : AvInk.State(AvState.Danger);
            r.PhaseIcon.color = r.Staging ? AvInk.State(AvState.Caution) : sideColor;
            r.Mark.color = sideColor;
            r.SideText.color = sideColor;
            r.Phase.color = AvInk.Dim;
            r.Prog.color = AvInk.Ink;
        }
    }
}
