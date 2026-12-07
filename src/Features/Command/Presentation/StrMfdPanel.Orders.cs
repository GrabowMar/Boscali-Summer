using System;
using System.Globalization;
using NuclearOption.Networking;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.MapUi;

namespace BoscaliSummer.Features.Command.Presentation;

internal sealed partial class StrMfdPanel : MfdPage
{
    private void ComposeOrdersTab(AvConsole console)
    {
        AvFlow page = console.Page(TabOrders);
        ordersStats = AvStatRow.AddTo(page, "FRONTS", "REGIMENTS", "SUPPLY");
        ordersStats.SetHelp(0, "Active friendly front lines and offensive operations.");
        ordersStats.SetHelp(1, "Friendly regiments and average combat readiness.");
        ordersStats.SetHelp(2, "Average friendly zone supply level and faction morale.");

        planNote = page.Add(new AvNote(page.Content, AvTextRole.DataSmall, emphasize: true) { CollapseEmpty = false, MinHeight = 20f });

        ordersCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, null, brackets: true));
        AvFlow cardFlow = ordersCard.Flow;
        actionHeader = cardFlow.Add(new AvKeyHeader(
            cardFlow.Content, AvIcon.Crosshair, "ORDERS",
            new AvControl.Spec(string.Empty, OnBackClicked, AvButtonStyle.Quiet, AvIcon.ChevronLeft)));
        actionHeader[0].Help = "Back to orders.";

        for (int i = 0; i < ChoiceCapacity; i++)
        {
            int idx = i;
            choiceBars[i] = cardFlow.Buttons(new AvControl.Spec("CHOICE", () => slotActions[idx]?.Invoke(), AvButtonStyle.Default, AvIcon.Target));
            choiceBars[i].MinHeight = 28f;
            choiceBars[i].Controls[0].SingleLine();
        }

        airAssaultBar = cardFlow.Buttons(new AvControl.Spec("AIR ASSAULT: OFF", OnAirAssaultToggled, AvButtonStyle.Default, AvIcon.Helicopter));
        airAssaultBar.MinHeight = 28f;
        airAssaultBar.Controls[0].SingleLine();
        airAssaultBar.Controls[0].Help = "Toggle helicopter air assault wave on offensive launch.";
        airAssaultBar.SetShown(false);

        previewNote = cardFlow.Add(new AvNote(cardFlow.Content, AvTextRole.DataSmall, emphasize: true) { CollapseEmpty = true, MinHeight = 18f });

        confirmBar = cardFlow.Buttons(new AvControl.Spec("CONFIRM", OnConfirmClicked, AvButtonStyle.Primary, AvIcon.Check));
        confirmBar.MinHeight = 30f;
        confirmBar.Controls[0].SingleLine();
        confirmBar.Controls[0].Cue = AvUiCue.Confirm;
        confirmBar.Controls[0].Help = "Execute the previewed order.";

        contextualOpsBar = cardFlow.Buttons(new AvControl.Spec("OPS ON ZONE", OnContextualOpsClicked, AvButtonStyle.Default, AvIcon.Radar2));
        contextualOpsBar.MinHeight = 28f;
        contextualOpsBar.Controls[0].SingleLine();
        contextualOpsBar.Controls[0].Help = "Open contextual tactical OPS for this target zone.";
        contextualOpsBar.SetShown(false);

        ordersSitrepCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "FRONT SITUATION", brackets: true));
        frontTable = ordersSitrepCard.Flow.Add(new AvTable<StrFrontSitrepRow>(
            ordersSitrepCard.Flow.Content,
            ordersSitrepCard.Flow.Ticker,
            3,
            new[]
            {
                new AvColumn<StrFrontSitrepRow>("FRONT", r => r.Name, weight: 1.4f),
                new AvColumn<StrFrontSitrepRow>("STATUS", r => r.PostureText, fixedWidth: 82f, state: r => r.State),
                new AvColumn<StrFrontSitrepRow>("TEMPO", r => r.TempoText, fixedWidth: 74f),
                new AvColumn<StrFrontSitrepRow>("FORCE", r => r.ForceText, align: TextAlignmentOptions.MidlineRight, fixedWidth: 56f),
            },
            rowState: r => r.State,
            rowHelp: r => "Select " + r.Name + " (" + r.PostureText + " · " + r.ForceText + ")."));
        frontTable.EmptyText = "No active fronts";
        frontTable.RowClicked += (_, row) =>
        {
            if (row.FrontId == 0) return;
            selectedFrontId = row.FrontId;
            AvUiSound.Play(AvUiCue.Press);
            Refresh();
        };

        console.Orders(TabOrders, "Take command seat to set posture, launch offensives, or reassign regiments.");
    }

    private void RenderOrdersPage(in WarSnapshotView snap, WarSeatView seat, byte side, bool localSeated)
    {
        StrGeneralSeatModel.ComputeSideOverview(
            in snap, side,
            out float avgSupply, out float avgReadiness, out int activeOffensives, out int ownedZones, out int totalZones);
        int morale = Mathf.RoundToInt(WarState.GetMorale(side));
        int fCount = scratch.Fronts.Count;
        int rCount = scratch.Regiments.Count;

        ordersStats.Set(
            0,
            fCount.ToString(CultureInfo.InvariantCulture) + " LINE",
            activeOffensives > 0 ? activeOffensives.ToString(CultureInfo.InvariantCulture) + " OFF" : "HOLD",
            activeOffensives > 0 ? AvState.Ready : fCount > 0 ? AvState.Info : AvState.Inert,
            totalZones > 0 ? (float)ownedZones / totalZones : 0f);
        ordersStats.Set(
            1,
            rCount.ToString(CultureInfo.InvariantCulture) + " REG",
            AvNum.PercentWhole(avgReadiness) + " RDY",
            avgReadiness >= 0.65f ? AvState.Ready : avgReadiness >= 0.35f ? AvState.Info : AvState.Caution,
            avgReadiness);
        ordersStats.Set(
            2,
            AvNum.PercentWhole(avgSupply),
            "MOR " + morale.ToString(CultureInfo.InvariantCulture) + "%",
            avgSupply >= 0.65f ? AvState.Ready : avgSupply >= 0.35f ? AvState.Info : AvState.Caution,
            avgSupply);

        BindPlanStrip(planNote, in snap, side, "AI holding fronts");
        if (step == SeatStep.PickTarget) EnsureTargetPicker();
        else DisarmTargetPicker();

        contextualOpsBar.SetShown(false);
        airAssaultBar.SetShown(false);

        switch (step)
        {
            case SeatStep.Verbs: RenderVerbs(seat, localSeated); break;
            case SeatStep.PickFront: RenderPickFront(snap, localSeated); break;
            case SeatStep.PickPosture: RenderPickPosture(snap, localSeated); break;
            case SeatStep.PickTarget: RenderPickTarget(snap, side, localSeated); break;
            case SeatStep.PickRegiment: RenderPickRegiment(snap, localSeated); break;
            case SeatStep.PickDestFront: RenderPickDestFront(snap, localSeated); break;
            case SeatStep.PickAggressiveness: RenderPickAggressiveness(snap, localSeated); break;
            case SeatStep.Appoint: RenderAppoint(); break;
        }

        bool showSitrep = step == SeatStep.Verbs;
        ordersSitrepCard.SetShown(showSitrep);
        if (showSitrep)
        {
            StrGeneralSeatModel.CollectFrontSitrep(in snap, side, scratch.Fronts, scratch.FrontRows);
            frontTable.SetItems(scratch.FrontRows);
            int selIdx = -1;
            for (int i = 0; i < scratch.FrontRows.Count; i++)
            {
                if (scratch.FrontRows[i].FrontId == selectedFrontId) { selIdx = i; break; }
            }
            frontTable.SelectedIndex = selIdx;
        }

        UpdateOrdersFooter(seat, localSeated);
    }

    private void RenderVerbs(WarSeatView seat, bool localSeated)
    {
        actionHeader.SetTitle(localSeated ? "ORDERS" : "AI IN COMMAND");
        actionHeader.SetCaption(scratch.Fronts.Count + "F · " + scratch.Regiments.Count + "R");
        actionHeader[0].Interactable = false;

        bool canOrder = localSeated && scratch.Fronts.Count > 0;
        string lockTip = !seat.HasPlayerSeat ? "Press TAKE SEAT first." : !localSeated ? "Seat held by another player." : "No active front.";

        SetSlot(0, "POSTURE", AvIcon.Shield, AvButtonStyle.Default, canOrder, false, false,
            canOrder ? "Set front posture (Attack / Hold / Fall Back)." : lockTip, () => StartVerb(WarVerbKind.Posture));
        SetSlot(1, "OFFENSIVE", AvIcon.Target, AvButtonStyle.Default, canOrder, false, false,
            canOrder ? "Launch offensive on a hostile zone." : lockTip, () => StartVerb(WarVerbKind.Offensive));

        bool canReassign = localSeated && scratch.Regiments.Count > 0 && scratch.Fronts.Count > 1;
        SetSlot(2, "REASSIGN", AvIcon.ChartArrows, AvButtonStyle.Default, canReassign, false, false,
            canReassign ? "Move a regiment to another front." : (localSeated ? "Need 2+ fronts and a regiment." : lockTip),
            () => StartVerb(WarVerbKind.Reassign));

        SetSlot(3, "AGGRESSIVENESS", AvIcon.Bolt, AvButtonStyle.Default, canOrder, false, false,
            canOrder ? "Set tempo (Careful / Balanced / Rush)." : lockTip, () => StartVerb(WarVerbKind.Aggressiveness));

        previewNote.Set(string.Empty);
        confirmBar.SetShown(false);
    }

    private void RenderPickFront(WarSnapshotView snap, bool localSeated)
    {
        actionHeader.SetTitle(activeVerb == WarVerbKind.Offensive ? "OFFENSIVE · FRONT" : "POSTURE · FRONT");
        actionHeader.SetCaption(scratch.Fronts.Count + " FRONTS");
        actionHeader[0].Interactable = true;

        RenderPagedList(scratch.Fronts.Count, idx =>
        {
            WarFrontView f = scratch.Fronts[idx];
            string label = StrGeneralSeatModel.FrontLabel(in snap, f) + " · " + StrGeneralSeatModel.PostureLabel(f.Posture);
            return (label, AvIcon.Flag, f.Id == selectedFrontId, false, localSeated, "Select this front.", () =>
            {
                selectedFrontId = f.Id;
                step = activeVerb == WarVerbKind.Offensive ? SeatStep.PickTarget : SeatStep.PickPosture;
                pageOffset = 0;
                ClearStaged();
                Refresh();
            });
        });

        previewNote.Set("Pick front or click on map", AvState.Info);
        confirmBar.SetShown(false);
    }

    private void RenderPickPosture(WarSnapshotView snap, bool localSeated)
    {
        WarFrontView front = FindFront(selectedFrontId);
        string frontLabel = front.Id != 0 ? StrGeneralSeatModel.FrontLabel(in snap, front) : "FRONT";
        actionHeader.SetTitle("POSTURE · " + frontLabel);
        actionHeader.SetCaption(StrGeneralSeatModel.PostureLabel(front.Posture));
        actionHeader[0].Interactable = true;

        SetPostureSlot(0, "ATTACK", AvIcon.Target, WarPosture.Attack, front.Posture, localSeated);
        SetPostureSlot(1, "HOLD", AvIcon.Shield, WarPosture.Hold, front.Posture, localSeated);
        SetPostureSlot(2, "FALL BACK", AvIcon.ArrowBackUp, WarPosture.FallBack, front.Posture, localSeated);
        SetSlotHidden(3);

        RenderBeforeAndConfirm(localSeated, "Choose posture to preview");
    }

    private void SetPostureSlot(int slot, string label, AvIcon icon, WarPosture posture, WarPosture current, bool enabled) =>
        SetSlot(slot, label, icon, AvButtonStyle.Default, enabled, stagedPosture.HasValue && stagedPosture.Value == posture,
            posture == current, "Preview " + label + " posture on this front.", () => StagePosture(posture));

    private void RenderPickTarget(WarSnapshotView snap, byte side, bool localSeated)
    {
        string frontLabel = StrGeneralSeatModel.FrontLabel(in snap, selectedFrontId);
        actionHeader.SetTitle("TARGET · " + frontLabel);
        actionHeader[0].Interactable = true;

        StrGeneralSeatModel.CollectReachableEnemyZones(in snap, side, selectedFrontId, scratch, scratch.Zones);
        actionHeader.SetCaption(scratch.Zones.Count > 0 ? scratch.Zones.Count + " IN RANGE" : "NO ROUTE");

        RenderPagedList(scratch.Zones.Count, idx =>
        {
            WarZoneView z = scratch.Zones[idx];
            string label = (string.IsNullOrEmpty(z.Name) ? "ZONE " + z.Id : z.Name).ToUpperInvariant();
            return (label, AvIcon.Crosshair, z.Id == selectedZoneId, false, localSeated, "Preview offensive against " + label + ".", () => StageOffensiveTarget(z.Id));
        });

        airAssaultBar.SetShown(true);
        AvControl aaCtrl = airAssaultBar.Controls[0];
        aaCtrl.Interactable = localSeated;
        aaCtrl.Latched = airAssault;
        aaCtrl.Label = airAssault ? "AIR ASSAULT: ON (HELI DROP)" : "AIR ASSAULT: OFF";

        RenderBeforeAndConfirm(localSeated, "Click target zone on map or list");
        bool showContextOps = selectedZoneId != 0 && StrGeneralSeatModel.HasAvailableOpsAtZone(side, in snap, selectedZoneId);
        contextualOpsBar.SetShown(showContextOps);
        if (showContextOps)
        {
            string zName = StrGeneralSeatModel.ZoneName(in snap, selectedZoneId);
            contextualOpsBar.Controls[0].Label = string.IsNullOrEmpty(zName) ? "OPS ON ZONE" : "OPS · " + zName.ToUpperInvariant();
        }
    }

    private void RenderPickRegiment(WarSnapshotView snap, bool localSeated)
    {
        actionHeader.SetTitle("REASSIGN · REGIMENT");
        actionHeader.SetCaption(scratch.Regiments.Count + " TOTAL");
        actionHeader[0].Interactable = true;

        RenderPagedList(scratch.Regiments.Count, idx =>
        {
            WarRegimentView r = scratch.Regiments[idx];
            string label = "REG " + r.Id + " · " + StrGeneralSeatModel.RoleLabel(r.Role) + " · " + StrGeneralSeatModel.FrontLabel(in snap, r.FrontId);
            return (label, AvIcon.Formation, r.Id == selectedRegimentId, false, localSeated, "Select regiment " + r.Id + " to reassign.", () =>
            {
                selectedRegimentId = r.Id;
                step = SeatStep.PickDestFront;
                pageOffset = 0;
                ClearStaged();
                Refresh();
            });
        });

        previewNote.Set("Select regiment to move", AvState.Info);
        confirmBar.SetShown(false);
    }

    private void RenderPickDestFront(WarSnapshotView snap, bool localSeated)
    {
        actionHeader.SetTitle("MOVE REG " + selectedRegimentId);
        actionHeader.SetCaption("TO FRONT");
        actionHeader[0].Interactable = true;

        int originFrontId = 0;
        for (int i = 0; i < scratch.Regiments.Count; i++)
            if (scratch.Regiments[i].Id == selectedRegimentId) { originFrontId = scratch.Regiments[i].FrontId; break; }

        scratch.ZoneIds.Clear();
        for (int i = 0; i < scratch.Fronts.Count; i++)
            if (scratch.Fronts[i].Id != originFrontId) scratch.ZoneIds.Add(scratch.Fronts[i].Id);

        RenderPagedList(scratch.ZoneIds.Count, idx =>
        {
            int frontId = scratch.ZoneIds[idx];
            string label = StrGeneralSeatModel.FrontLabel(in snap, frontId);
            return (label, AvIcon.Flag, frontId == selectedDestFrontId, false, localSeated, "Preview move to " + label + ".", () => StageReassignDest(frontId));
        });

        RenderBeforeAndConfirm(localSeated, "Choose destination front");
    }

    private void RenderPickAggressiveness(WarSnapshotView snap, bool localSeated)
    {
        WarFrontView front = FindFront(selectedFrontId);
        string frontLabel = front.Id != 0 ? StrGeneralSeatModel.FrontLabel(in snap, front) : "FRONT";
        actionHeader.SetTitle("TEMPO · " + frontLabel);
        actionHeader.SetCaption(StrGeneralSeatModel.AggressivenessLabel(front.Aggressiveness));
        actionHeader[0].Interactable = true;

        SetAggSlot(0, "CAREFUL", AvIcon.Shield, WarAggressiveness.Careful, front.Aggressiveness, localSeated);
        SetAggSlot(1, "BALANCED", AvIcon.Gauge, WarAggressiveness.Balanced, front.Aggressiveness, localSeated);
        SetAggSlot(2, "RUSH", AvIcon.Bolt, WarAggressiveness.Rush, front.Aggressiveness, localSeated);
        SetSlotHidden(3);

        RenderBeforeAndConfirm(localSeated, "Choose tempo to preview");
    }

    private void SetAggSlot(int slot, string label, AvIcon icon, WarAggressiveness agg, WarAggressiveness current, bool enabled) =>
        SetSlot(slot, label, icon, AvButtonStyle.Default, enabled, stagedAggressiveness.HasValue && stagedAggressiveness.Value == agg,
            agg == current, "Preview " + label + " tempo.", () => StageAggressiveness(agg));

    private void RenderAppoint()
    {
        actionHeader.SetTitle("APPOINT SEAT");
        actionHeader.SetCaption("HOST");
        actionHeader[0].Interactable = true;

        CollectFactionPlayers();
        SetSlot(0, "AI GENERAL", AvIcon.Terminal, AvButtonStyle.Default, true, false, false,
            "Return command seat to AI general.", () => ExecuteAppoint(0UL));

        int maxPlayers = Math.Min(ChoiceCapacity - 1, scratch.PlayerIds.Count);
        for (int i = 0; i < ChoiceCapacity - 1; i++)
        {
            if (i < maxPlayers)
            {
                ulong pid = scratch.PlayerIds[i];
                string pname = scratch.PlayerNames[i].ToUpperInvariant();
                SetSlot(i + 1, pname, AvIcon.Pilot, AvButtonStyle.Default, true, false, false,
                    "Appoint " + pname + " to command seat.", () => ExecuteAppoint(pid));
            }
            else SetSlotHidden(i + 1);
        }

        previewNote.Set("Pick who holds the command seat", AvState.Info);
        confirmBar.SetShown(false);
    }

    private void RenderBeforeAndConfirm(bool localSeated, string emptyPrompt)
    {
        if (!HasStagedOrder())
        {
            previewNote.Set(emptyPrompt, AvState.Info);
            confirmBar.SetShown(true);
            confirmBar.Controls[0].Interactable = false;
            return;
        }

        AvState state = !stagedPreview.Valid || stagedPreview.HasGapWarning ? AvState.Caution : AvState.Ready;
        string line = stagedPreview.SummaryLine;
        if (stagedPreview.Valid && stagedPreview.Verb == WarVerbKind.Posture && stagedPreview.OddsRatio > 0f)
            line = line + " · " + stagedPreview.OddsRatio.ToString("0.0") + "x";
        previewNote.Set(line, state);

        confirmBar.SetShown(true);
        confirmBar.Controls[0].Interactable = localSeated && stagedPreview.Valid;
    }

    private void OnAirAssaultToggled()
    {
        airAssault = !airAssault;
        AvUiSound.Play(airAssault ? AvUiCue.Engage : AvUiCue.Release);
        if (selectedZoneId != 0)
            StageOffensiveTarget(selectedZoneId);
        else
            Refresh();
    }

    private void OnBackClicked()
    {
        DisarmTargetPicker();
        WarState.ClearActivePreview();
        ClearStaged();
        pageOffset = 0;

        if ((step == SeatStep.PickPosture || step == SeatStep.PickTarget) && scratch.Fronts.Count > 1)
            step = SeatStep.PickFront;
        else if (step == SeatStep.PickDestFront && scratch.Regiments.Count > 1)
            step = SeatStep.PickRegiment;
        else
            step = SeatStep.Verbs;

        Refresh();
    }

    private void StartVerb(WarVerbKind verb)
    {
        activeVerb = verb;
        pageOffset = 0;
        ClearStaged();

        switch (verb)
        {
            case WarVerbKind.Posture:
                step = scratch.Fronts.Count > 1 ? SeatStep.PickFront : SeatStep.PickPosture;
                break;
            case WarVerbKind.Offensive:
                step = scratch.Fronts.Count > 1 ? SeatStep.PickFront : SeatStep.PickTarget;
                break;
            case WarVerbKind.Reassign:
                if (scratch.Regiments.Count == 1) { selectedRegimentId = scratch.Regiments[0].Id; step = SeatStep.PickDestFront; }
                else step = SeatStep.PickRegiment;
                break;
            case WarVerbKind.Aggressiveness:
                step = SeatStep.PickAggressiveness;
                break;
        }
        Refresh();
    }

    private void StagePosture(WarPosture posture)
    {
        stagedPosture = posture;
        stagedOrder = new WarOrder { Side = WarState.LocalSide, Verb = WarVerbKind.Posture, FrontId = selectedFrontId, Posture = posture };
        ApplyStagePreview();
    }

    private void StageOffensiveTarget(int zoneId)
    {
        selectedZoneId = zoneId;
        stagedOrder = new WarOrder { Side = WarState.LocalSide, Verb = WarVerbKind.Offensive, FrontId = selectedFrontId, ZoneId = zoneId, IsAirAssault = airAssault };
        ApplyStagePreview();
    }

    private void StageReassignDest(int destFrontId)
    {
        selectedDestFrontId = destFrontId;
        stagedOrder = new WarOrder { Side = WarState.LocalSide, Verb = WarVerbKind.Reassign, RegimentId = selectedRegimentId, TargetFrontId = destFrontId };
        ApplyStagePreview();
    }

    private void StageAggressiveness(WarAggressiveness agg)
    {
        stagedAggressiveness = agg;
        stagedOrder = new WarOrder { Side = WarState.LocalSide, Verb = WarVerbKind.Aggressiveness, FrontId = selectedFrontId, Aggressiveness = agg };
        ApplyStagePreview();
    }

    private void ApplyStagePreview()
    {
        stagedPreview = WarState.PreviewOrder(stagedOrder);
        WarState.SetActivePreview(stagedPreview);
        Refresh();
    }

    private void RecomputeStagedPreview()
    {
        stagedPreview = WarState.PreviewOrder(stagedOrder);
        WarState.SetActivePreview(stagedPreview);
    }

    private void OnConfirmClicked()
    {
        if (!HasStagedOrder() || !stagedPreview.Valid) return;

        WarOrderResult result = WarState.SubmitOrder(stagedOrder);
        lastOrderAccepted = result.Accepted;
        if (!result.Accepted)
        {
            AvUiSound.Play(AvUiCue.Caution);
            if (!string.IsNullOrEmpty(result.CausalSentence))
                WarState.RecordCausalFeedback(result.CausalSentence, WarState.GameTime);
            Refresh();
            return;
        }

        AvUiSound.Play(AvUiCue.Confirm);
        DisarmTargetPicker();
        ResetDraftState();
        Refresh();
    }

    private void ResetDraftState()
    {
        step = SeatStep.Verbs;
        pageOffset = 0;
        ClearStaged();
    }

    private void ClearStaged()
    {
        selectedZoneId = 0;
        selectedDestFrontId = 0;
        airAssault = false;
        stagedPosture = null;
        stagedAggressiveness = null;
        stagedOrder = default;
        stagedPreview = default;
        WarState.ClearActivePreview();
    }

    private bool HasStagedOrder() =>
        stagedPosture.HasValue || stagedAggressiveness.HasValue || selectedZoneId != 0 || selectedDestFrontId != 0;

    private void HandleMapFrontSelect(byte side, float worldX, float worldZ)
    {
        WarSnapshotView snap = WarState.Snapshot;
        if (!StrGeneralSeatModel.TryFindFrontAtWorldPoint(in snap, side, worldX, worldZ, out WarFrontView front)) return;
        selectedFrontId = front.Id;
        AvUiSound.Play(AvUiCue.Press);
        Refresh();
    }

    private void HandleMapTargetClick(byte side, float worldX, float worldZ)
    {
        WarSnapshotView snap = WarState.Snapshot;
        if (!StrGeneralSeatModel.TryFindZoneAtWorldPoint(in snap, side, worldX, worldZ, hostileOnly: true, out WarZoneView zone)) return;
        AvUiSound.Play(AvUiCue.Press);
        StageOffensiveTarget(zone.Id);
    }

    private void HandleMapFrontClick(byte side, float worldX, float worldZ)
    {
        WarSnapshotView snap = WarState.Snapshot;
        if (!StrGeneralSeatModel.TryFindFrontAtWorldPoint(in snap, side, worldX, worldZ, out WarFrontView front)) return;
        AvUiSound.Play(AvUiCue.Press);
        if (step == SeatStep.PickFront)
        {
            selectedFrontId = front.Id;
            step = activeVerb == WarVerbKind.Offensive ? SeatStep.PickTarget : SeatStep.PickPosture;
            pageOffset = 0;
            ClearStaged();
            Refresh();
        }
        else if (step == SeatStep.PickDestFront)
            StageReassignDest(front.Id);
    }

    private void EnsureTargetPicker()
    {
        if (!MapPicker.IsOwner(PickOwner))
            MapPicker.TryArm(PickOwner, MapPicker.GestureRight, "TARGET ZONE · CLICK MAP");
    }

    private void DisarmTargetPicker() { rightPickDown = false; MapPicker.Disarm(PickOwner); }

    private void UpdateOrdersFooter(WarSeatView seat, bool localSeated)
    {
        if (step == SeatStep.PickTarget && MapPicker.IsBusy)
        {
            Console.Footer.Set(MapPicker.Prompt, AvState.Caution);
            return;
        }
        if (!seat.HasPlayerSeat)
        {
            Console.Footer.Set("AI GENERAL ACTIVE · PRESS TAKE SEAT TO COMMAND", AvState.Inert);
            return;
        }
        if (!localSeated)
        {
            Console.Footer.Set("SEAT HELD BY " + seat.HolderName.ToUpperInvariant(), AvState.Caution);
            return;
        }
        if (HasStagedOrder())
        {
            Console.Footer.Set(
                stagedPreview.Valid ? "ORDER STAGED · PRESS CONFIRM TO EXECUTE" : "INVALID ORDER · ADJUST SELECTION",
                stagedPreview.Valid ? AvState.Ready : AvState.Caution);
            return;
        }
        Console.Footer.Set("COMMAND SEAT ACTIVE · SELECT ORDER", AvState.Ready);
    }

}
