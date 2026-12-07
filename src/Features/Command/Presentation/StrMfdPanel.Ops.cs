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
    private void ComposeOpsTab(AvConsole console)
    {
        AvFlow opsPage = console.Page(TabOps);
        opsStats = AvStatRow.AddTo(opsPage, "WAR POOL", "OPS SITES", "ACTIVE OPS");
        opsStats.SetHelp(0, "Shared faction OPS pool balance and income per minute.");
        opsStats.SetHelp(1, "Operational friendly tactical support sites and average integrity.");
        opsStats.SetHelp(2, "Live tactical OPS effects and active doctrine cost modifier.");

        opsPlanNote = opsPage.Add(new AvNote(opsPage.Content, AvTextRole.DataSmall, emphasize: true) { CollapseEmpty = false, MinHeight = 20f });

        opsCard = opsPage.Add(new AvCard(opsPage.Content, opsPage.Ticker, opsPage.Inner, null, brackets: true));
        AvFlow opsFlow = opsCard.Flow;
        opsHeader = opsFlow.Add(new AvKeyHeader(
            opsFlow.Content, AvIcon.Radar2, "OPS",
            new AvControl.Spec(string.Empty, OnOpsBackClicked, AvButtonStyle.Quiet, AvIcon.ChevronLeft)));
        opsHeader[0].Help = "Back to zone selection or orders.";

        for (int i = 0; i < ChoiceCapacity; i++)
        {
            int idx = i;
            opsChoiceBars[i] = opsFlow.Buttons(new AvControl.Spec("OPS", () => opsSlotActions[idx]?.Invoke(), AvButtonStyle.Default, AvIcon.Radar2));
            opsChoiceBars[i].MinHeight = 28f;
            opsChoiceBars[i].Controls[0].SingleLine();
        }

        opsPreviewNote = opsFlow.Add(new AvNote(opsFlow.Content, AvTextRole.DataSmall, emphasize: true) { CollapseEmpty = true, MinHeight = 18f });

        opsConfirmBar = opsFlow.Buttons(new AvControl.Spec("CALL OPS", OnOpsConfirmClicked, AvButtonStyle.Primary, AvIcon.Check));
        opsConfirmBar.MinHeight = 30f;
        opsConfirmBar.Controls[0].SingleLine();
        opsConfirmBar.Controls[0].Cue = AvUiCue.Confirm;
        opsConfirmBar.Controls[0].Help = "Execute the previewed OPS action.";

        opsAssetsCard = opsPage.Add(new AvCard(opsPage.Content, opsPage.Ticker, opsPage.Inner, "OPS INFRASTRUCTURE", brackets: true));
        opsSiteTable = opsAssetsCard.Flow.Add(new AvTable<StrOpsSiteRow>(
            opsAssetsCard.Flow.Content,
            opsAssetsCard.Flow.Ticker,
            3,
            new[]
            {
                new AvColumn<StrOpsSiteRow>("ASSET", r => r.SiteLabel, weight: 1.0f),
                new AvColumn<StrOpsSiteRow>("ZONE", r => r.ZoneName, weight: 1.1f),
                new AvColumn<StrOpsSiteRow>("STATUS", r => r.StatusText, fixedWidth: 94f, state: r => r.State),
                new AvColumn<StrOpsSiteRow>("HP", r => r.HealthText, align: TextAlignmentOptions.MidlineRight, fixedWidth: 44f, state: r => r.State),
            },
            rowState: r => r.State,
            rowHelp: r => "Focus map on " + r.SiteLabel + " at " + r.ZoneName + "."));
        opsSiteTable.EmptyText = "No tactical OPS sites deployed";
        opsSiteTable.RowClicked += (_, row) =>
        {
            if (row.ZoneId != 0 && WarState.TryGetZone(row.ZoneId, out WarZoneView z))
            {
                CommandOverlayState.MapProjection.Focus(z.X, z.Z);
                AvUiSound.Play(AvUiCue.Press);
            }
        };

        opsTargetCard = opsPage.Add(new AvCard(opsPage.Content, opsPage.Ticker, opsPage.Inner, "TARGET ZONE INTEL", brackets: true));
        opsTargetControlRow = opsTargetCard.Flow.Add(new AvKeyValueRow(opsTargetCard.Flow.Content, "CONTROL & GARRISON", withMeter: true, height: 24f));
        opsTargetControlRow.Help = "Zone ownership and garrison defensive strength.";
        opsTargetSupplyRow = opsTargetCard.Flow.Add(new AvKeyValueRow(opsTargetCard.Flow.Content, "SUPPLY & OPS OPTIONS", withMeter: true, height: 24f));
        opsTargetSupplyRow.Help = "Zone supply saturation and available OPS actions in range.";
        opsTargetCard.SetShown(false);

        console.Orders(TabOps, "Click a zone on the map or list to inspect and deploy Space, Cyber, Fires, or SOF OPS.");
    }

    private void RenderOpsPage(in WarSnapshotView snap, byte side)
    {
        StrGeneralSeatModel.CollectOpsSiteRows(in snap, side, scratch.SiteRows, out int aliveSites, out int totalSites, out float avgHp);
        StrGeneralSeatModel.CollectActiveEffects(in snap, scratch.ActiveEffects, out int liveEffects);
        bool hasPool = WarState.TryGetPool(side, out WarPoolView pool);
        float costFactor = WarState.GetOpsCostFactor(side);
        int discountPct = costFactor < 0.99f ? Mathf.RoundToInt((1f - costFactor) * 100f) : 0;

        if (hasPool)
        {
            int bal = Mathf.RoundToInt(pool.Balance);
            int inc = Mathf.RoundToInt(pool.IncomePerMin);
            opsStats.Set(0, bal.ToString(CultureInfo.InvariantCulture), "+" + inc.ToString(CultureInfo.InvariantCulture) + "/M",
                bal >= 40 ? AvState.Ready : bal > 0 ? AvState.Info : AvState.Caution);
        }
        else
        {
            opsStats.Set(0, "--", "OFF", AvState.Inert);
        }

        opsStats.Set(
            1,
            aliveSites.ToString(CultureInfo.InvariantCulture) + " / " + totalSites.ToString(CultureInfo.InvariantCulture),
            totalSites > 0 ? AvNum.PercentWhole(avgHp) + " HP" : "NONE",
            aliveSites > 0 ? AvState.Ready : totalSites > 0 ? AvState.Danger : AvState.Inert,
            totalSites > 0 ? avgHp : 0f);
        opsStats.Set(
            2,
            liveEffects.ToString(CultureInfo.InvariantCulture) + " LIVE",
            discountPct > 0 ? "-" + discountPct.ToString(CultureInfo.InvariantCulture) + "% COST" : "STD COST",
            liveEffects > 0 ? AvState.Ready : AvState.Info);

        BindPlanStrip(opsPlanNote, in snap, side, "Click zone on map for OPS");
        string poolCaption = hasPool
            ? "POOL " + Mathf.RoundToInt(pool.Balance).ToString(CultureInfo.InvariantCulture)
            : "OPS";
        opsHeader.SetCaption(poolCaption);

        if (opsStep == OpsStep.PickAction &&
            selectedOpsZoneId != 0 &&
            StrGeneralSeatModel.TryFindZoneById(in snap, selectedOpsZoneId, out WarZoneView zone))
        {
            DisarmOpsPicker();
            string zLabel = string.IsNullOrEmpty(zone.Name) ? "ZONE " + zone.Id : zone.Name.ToUpperInvariant();
            opsHeader.SetTitle("OPS · " + zLabel);
            opsHeader[0].Interactable = true;

            StrGeneralSeatModel.CollectOpsActionsAtZone(side, in zone, scratch.OpsActions, ChoiceCapacity);
            SyncStagedOpsChoice();
            if (!hasStagedOps && scratch.OpsActions.Count == 1 && scratch.OpsActions[0].Available)
                StageOpsChoice(scratch.OpsActions[0]);

            opsAssetsCard.SetShown(false);
            opsTargetCard.SetShown(true);
            string ownerText = zone.Owner == side ? "FRIENDLY" : zone.Owner == 0 ? "NEUTRAL" : "HOSTILE";
            AvState zoneState = zone.Owner == side ? AvState.Ready : zone.Owner == 0 ? AvState.Info : AvState.Caution;
            opsTargetControlRow.Set("OWNER · " + ownerText, AvNum.PercentWhole(zone.Strength) + " STR", zoneState, Mathf.Clamp01(zone.Strength));
            int availCount = 0;
            for (int i = 0; i < scratch.OpsActions.Count; i++)
                if (scratch.OpsActions[i].Available) availCount++;
            opsTargetSupplyRow.Set(
                "SUPPLY " + AvNum.PercentWhole(zone.Supply),
                availCount.ToString(CultureInfo.InvariantCulture) + " READY / " + scratch.OpsActions.Count.ToString(CultureInfo.InvariantCulture) + " OPS",
                availCount > 0 ? AvState.Ready : AvState.Caution,
                Mathf.Clamp01(zone.Supply));

            int count = scratch.OpsActions.Count;
            if (count <= 0)
            {
                SetSlotOn(opsChoiceBars, opsSlotActions, "StrOps.", 0, "NO OPS IN RANGE", AvIcon.AlertCircle,
                    AvButtonStyle.Quiet, false, false, false, "No OPS assets in range of this zone.", null);
                for (int i = 1; i < ChoiceCapacity; i++) SetOpsSlotHidden(i);
                opsPreviewNote.Set("No OPS in range", AvState.Inert);
                opsConfirmBar.SetShown(false);
                Console.Footer.Set("NO OPS IN RANGE OF " + zLabel + " · PICK ANOTHER ZONE", AvState.Inert);
                return;
            }

            for (int i = 0; i < ChoiceCapacity; i++)
            {
                if (i < count)
                {
                    WarOpsActionChoice c = scratch.OpsActions[i];
                    bool latched = hasStagedOps && stagedOpsActionId == c.ActionId;
                    string label = StrGeneralSeatModel.OpsActionButtonLabel(in c);
                    SetSlotOn(opsChoiceBars, opsSlotActions, "StrOps.", i, label, IconForOpsFamily(c.Family),
                        AvButtonStyle.Default, c.Available, latched, false, c.PreviewLine, () =>
                        {
                            StageOpsChoice(c);
                            Refresh();
                        });
                }
                else SetOpsSlotHidden(i);
            }

            if (hasStagedOps)
            {
                opsPreviewNote.Set(stagedOpsChoice.PreviewLine, stagedOpsChoice.Available ? AvState.Ready : AvState.Caution);
                opsConfirmBar.SetShown(true);
                opsConfirmBar.Controls[0].Interactable = stagedOpsChoice.Available;
                Console.Footer.Set(
                    stagedOpsChoice.Available
                        ? "ARMED " + stagedOpsChoice.Label.ToUpperInvariant() + " ON " + zLabel + " · PRESS CALL OPS"
                        : "OPS UNAVAILABLE · " + stagedOpsChoice.PreviewLine,
                    stagedOpsChoice.Available ? AvState.Ready : AvState.Caution);
            }
            else if (count == 1 && !scratch.OpsActions[0].Available)
            {
                opsPreviewNote.Set(scratch.OpsActions[0].PreviewLine, AvState.Caution);
                opsConfirmBar.SetShown(true);
                opsConfirmBar.Controls[0].Interactable = false;
                Console.Footer.Set("OPS UNAVAILABLE ON " + zLabel, AvState.Caution);
            }
            else
            {
                opsPreviewNote.Set("Select OPS action to preview", AvState.Info);
                opsConfirmBar.SetShown(true);
                opsConfirmBar.Controls[0].Interactable = false;
                Console.Footer.Set("SELECT OPS ACTION FOR " + zLabel, AvState.Info);
            }
            return;
        }

        opsStep = OpsStep.PickZone;
        selectedOpsZoneId = 0;
        ClearStagedOps();
        EnsureOpsPicker();
        opsHeader.SetTitle("OPS · PICK ZONE");
        opsHeader[0].Interactable = opsEnteredFromOrders;

        StrGeneralSeatModel.CollectOpsTargetZones(in snap, side, scratch.OpsZones);
        RenderPagedSlots(opsChoiceBars, opsSlotActions, ref opsPageOffset, "StrOpsZone.",
            "NO OPS IN RANGE", "No zones in range of active OPS assets.", scratch.OpsZones.Count, idx =>
            {
                WarZoneView z = scratch.OpsZones[idx];
                string label = (string.IsNullOrEmpty(z.Name) ? "ZONE " + z.Id : z.Name).ToUpperInvariant();
                return (label, z.Owner == side ? AvIcon.Shield : AvIcon.Crosshair, false, false, true,
                    "Inspect in-range OPS for " + label + ".", () => SelectOpsZone(side, in z));
            });

        opsPreviewNote.Set(scratch.OpsZones.Count > 0 ? "Click zone on map or list" : "No OPS in range", AvState.Info);
        opsConfirmBar.SetShown(false);
        opsTargetCard.SetShown(false);
        opsAssetsCard.SetShown(true);
        opsSiteTable.SetItems(scratch.SiteRows);

        Console.Footer.Set(MapPicker.IsOwner(OpsPickOwner) ? MapPicker.Prompt : "CLICK ZONE ON MAP OR LIST", AvState.Info);
    }

    private void SyncStagedOpsChoice()
    {
        if (!hasStagedOps) return;
        for (int i = 0; i < scratch.OpsActions.Count; i++)
        {
            if (scratch.OpsActions[i].ActionId == stagedOpsActionId) { stagedOpsChoice = scratch.OpsActions[i]; return; }
        }
        ClearStagedOps();
    }

    private void StageOpsChoice(in WarOpsActionChoice choice)
    {
        hasStagedOps = true;
        stagedOpsActionId = choice.ActionId;
        stagedOpsChoice = choice;
    }

    private void SelectOpsZone(byte side, in WarZoneView zone)
    {
        selectedOpsZoneId = zone.Id;
        opsStep = OpsStep.PickAction;
        opsPageOffset = 0;
        ClearStagedOps();
        StrGeneralSeatModel.CollectOpsActionsAtZone(side, in zone, scratch.OpsActions, ChoiceCapacity);
        if (scratch.OpsActions.Count == 1 && scratch.OpsActions[0].Available)
            StageOpsChoice(scratch.OpsActions[0]);
        Refresh();
    }

    private void OpenOpsForZone(int zoneId, bool fromOrders)
    {
        if (!WarState.Available || zoneId == 0) return;
        byte side = WarState.LocalSide;
        if (side == 0) return;
        WarSnapshotView snap = WarState.Snapshot;
        if (!StrGeneralSeatModel.TryFindZoneById(in snap, zoneId, out WarZoneView zone)) return;

        DisarmTargetPicker();
        opsEnteredFromOrders = fromOrders;
        selectedOpsZoneId = zone.Id;
        opsStep = OpsStep.PickAction;
        opsPageOffset = 0;
        ClearStagedOps();
        StrGeneralSeatModel.CollectOpsActionsAtZone(side, in zone, scratch.OpsActions, ChoiceCapacity);
        if (scratch.OpsActions.Count == 1 && scratch.OpsActions[0].Available)
            StageOpsChoice(scratch.OpsActions[0]);

        if (Console != null && Console.CurrentPage != TabOps)
        {
            if (TabBar != null) TabBar.Select(TabOps);
            else Console.SetPage(TabOps);
        }
        Refresh();
    }

    private void OnContextualOpsClicked()
    {
        if (selectedZoneId != 0) OpenOpsForZone(selectedZoneId, fromOrders: true);
    }

    private void OnOpsBackClicked()
    {
        if (opsStep == OpsStep.PickAction)
        {
            ClearStagedOps();
            selectedOpsZoneId = 0;
            opsStep = OpsStep.PickZone;
            opsPageOffset = 0;
            opsHighlight.Hide();
            Refresh();
            return;
        }

        DisarmOpsPicker();
        opsHighlight.Hide();
        opsEnteredFromOrders = false;
        if (Console != null && Console.CurrentPage != TabOrders)
        {
            if (TabBar != null) TabBar.Select(TabOrders);
            else Console.SetPage(TabOrders);
        }
        Refresh();
    }

    private void OnOpsConfirmClicked()
    {
        if (!WarState.Available || !hasStagedOps || !stagedOpsChoice.Available || selectedOpsZoneId == 0) return;
        byte side = WarState.LocalSide;
        if (side == 0) return;
        WarSnapshotView snap = WarState.Snapshot;
        if (!StrGeneralSeatModel.TryFindZoneById(in snap, selectedOpsZoneId, out WarZoneView zone))
        {
            ResetOpsDraft();
            Refresh();
            return;
        }

        WarOpsResult result = WarState.CallOpsAction(side, stagedOpsChoice.ActionId, zone.Id, 0, 0, zone.X, zone.Z);
        lastOrderAccepted = result.Accepted;
        AvUiSound.Play(result.Accepted ? AvUiCue.Confirm : AvUiCue.Caution);
        if (!result.Accepted) { Refresh(); return; }
        ResetOpsDraft();
        Refresh();
    }

    private void ResetOpsDraft()
    {
        opsStep = OpsStep.PickZone;
        selectedOpsZoneId = 0;
        opsEnteredFromOrders = false;
        opsPageOffset = 0;
        ClearStagedOps();
        opsHighlight.Hide();
    }

    private void ClearStagedOps()
    {
        hasStagedOps = false;
        stagedOpsActionId = default;
        stagedOpsChoice = default;
    }

    private void SyncOpsMapHighlight(bool warUp, byte side, int currentPage)
    {
        if (warUp && side != 0 && currentPage == TabOps && selectedOpsZoneId != 0 &&
            WarState.TryGetZone(selectedOpsZoneId, out WarZoneView zone))
        {
            opsHighlight.Sync(true, in zone, hasStagedOps, stagedOpsChoice.Family, stagedOpsChoice.RangeM, side);
            return;
        }
        opsHighlight.Hide();
    }

    private static AvIcon IconForOpsFamily(WarOpsFamily family) => family switch
    {
        WarOpsFamily.Fires => AvIcon.Target,
        WarOpsFamily.Space => AvIcon.Satellite,
        WarOpsFamily.Cyber => AvIcon.Radar2,
        _ => AvIcon.Crosshair,
    };

    private void HandleMapOpsZoneClick(byte side, float worldX, float worldZ, bool requireActions)
    {
        WarSnapshotView snap = WarState.Snapshot;
        if (!StrGeneralSeatModel.TryFindZoneAtWorldPoint(in snap, side, worldX, worldZ, hostileOnly: false, out WarZoneView zone)) return;
        if (requireActions && !StrGeneralSeatModel.HasAnyOpsAtZone(side, in zone, availableOnly: false)) return;
        AvUiSound.Play(AvUiCue.Press);
        OpenOpsForZone(zone.Id, fromOrders: requireActions);
    }

    private void EnsureOpsPicker()
    {
        if (!MapPicker.IsOwner(OpsPickOwner))
            MapPicker.TryArm(OpsPickOwner, MapPicker.GestureRight, "OPS ZONE · CLICK MAP");
    }

    private void DisarmOpsPicker() { rightPickDown = false; MapPicker.Disarm(OpsPickOwner); }

}
