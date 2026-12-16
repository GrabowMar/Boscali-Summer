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

// Tab 0 — ARMY:
// Compact Theater strip (Momentum / War Pool / Morale), Frontlines Card (auto & player-drawn lines,
// assigned General, entrenchment %, posture, tempo, HoI4 EXECUTE toggle, direct map-tool buttons),
// and Persistent Brigades & Standing Missions Card (roster, quick actions, REJOIN FRONT).
internal sealed partial class StrMfdPanel
{
    private static readonly string[] ArmyPostureChoices = { "HOLD", "FALL BACK", "ADVANCE" };
    private static readonly string[] ArmyTempoChoices = { MfdStrings.Theater.Careful, MfdStrings.Theater.Balanced, MfdStrings.Theater.Rush };
    private static readonly string[] ArmyStanceChoices = { "BALANCED", "AGGRESSIVE", "HOLD FIRE", "DEFENSIVE" };

    private StrArmyTheaterStrip armyTheaterStrip;
    private AvCard armyFrontsCard;
    private AvButtons armyMapToolsBar;
    private AvNote planNote;
    private StrArmyFrontDeck armyFrontDeck;
    private AvSegmented armyPostureStrip;
    private AvSegmented armyTempoStrip;

    private AvCard armyBrigadesCard;
    private AvNote armyBrigadeSummary;
    private StrArmyBrigadeDeck armyBrigadeDeck;
    private AvNote armySelectedBrigadeNote;
    private AvButtons armyBrigadeFrontBar;
    private AvButtons armyBrigadeMissionBar;
    private AvButtons armyBrigadeMapPinBar;
    private AvSegmented armyBrigadeStanceStrip;

    private float prevMomentumPct = -1f;

    private void ComposeArmyTab(AvConsole console)
    {
        AvFlow page = console.Page(TabArmy);

        // 1. Compact Theater telemetry strip (Momentum | War Pool | Morale).
        armyTheaterStrip = Live(TabArmy, page.Add(new StrArmyTheaterStrip(page.Content)));

        // 2. Frontlines Card: direct map-drawing tools, front roster with EXECUTE toggles, inline posture/tempo.
        armyFrontsCard = Live(TabArmy, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "FRONTLINES", brackets: false)));
        AvFlow ff = armyFrontsCard.Flow;

        armyMapToolsBar = ff.Buttons(
            new AvControl.Spec("+ DRAW FRONT", () => ToggleMapTool(StrMapTool.DrawFront), AvButtonStyle.Toggle, AvIcon.Line),
            new AvControl.Spec("+ FALLBACK", () => ToggleMapTool(StrMapTool.DrawFallback), AvButtonStyle.Toggle, AvIcon.ShieldLock),
            new AvControl.Spec("OFFENSIVE", () => ToggleMapTool(StrMapTool.DrawOffensive), AvButtonStyle.Toggle, AvIcon.ArrowUpRight),
            new AvControl.Spec("DELETE LINE", OnDeleteSelectedFrontClicked, AvButtonStyle.Danger, AvIcon.Trash));
        for (int i = 0; i < armyMapToolsBar.Controls.Length; i++)
            armyMapToolsBar.Controls[i].SingleLine();
        AvTip.Set(armyMapToolsBar.Controls[0].Rect, "Draw a custom frontline on the map. Right-click or Esc cancels.");
        AvTip.Set(armyMapToolsBar.Controls[1].Rect, "Draw a rear fallback / entrenchment line on the map. Right-click or Esc cancels.");
        AvTip.Set(armyMapToolsBar.Controls[2].Rect, "Draw an offensive spearhead arrow from the selected front. Right-click or Esc cancels.");
        AvTip.Set(armyMapToolsBar.Controls[3].Rect, "Delete the currently selected player-drawn frontline or fallback line.");

        planNote = ff.Add(new AvNote(ff.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });

        armyFrontDeck = ff.Add(new StrArmyFrontDeck(
            ff.Content,
            id => SelectFront(id, focusMap: true),
            OnToggleFrontExecute));

        armyPostureStrip = ff.Add(new AvSegmented(
            ff.Content,
            "POSTURE",
            ArmyPostureChoices,
            GetSelectedFrontPostureIndex,
            OnSelectedFrontPostureChanged));
        AvTip.Set(armyPostureStrip.Options[0].Rect, "Hold the line and build entrenchments.");
        AvTip.Set(armyPostureStrip.Options[1].Rect, "Fall back to shorten the line or withdraw to fallback earthworks.");
        AvTip.Set(armyPostureStrip.Options[2].Rect, "Advance against hostile sectors when EXECUTE is active.");

        armyTempoStrip = ff.Add(new AvSegmented(
            ff.Content,
            MfdStrings.Theater.Tempo,
            ArmyTempoChoices,
            GetSelectedFrontTempoIndex,
            OnSelectedFrontTempoChanged));
        AvTip.Set(armyTempoStrip.Options[0].Rect, "Careful: preserve strength and wait for favorable odds.");
        AvTip.Set(armyTempoStrip.Options[1].Rect, "Balanced: standard combined-arms tempo.");
        AvTip.Set(armyTempoStrip.Options[2].Rect, "Rush: press attacks aggressively even under pressure.");

        // 3. Persistent Brigades & Standing Missions Card.
        armyBrigadesCard = Live(TabArmy, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "BRIGADES & MISSIONS", brackets: false)));
        AvFlow bf = armyBrigadesCard.Flow;

        armyBrigadeSummary = bf.Add(new AvNote(bf.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });

        armyBrigadeDeck = bf.Add(new StrArmyBrigadeDeck(
            bf.Content,
            id => SelectBrigade(id, focusMap: true),
            OnRejoinFrontClicked));

        armySelectedBrigadeNote = bf.Add(new AvNote(bf.Content, AvTextRole.DataSmall, emphasize: true) { CollapseEmpty = true });

        armyBrigadeFrontBar = bf.Buttons(
            new AvControl.Spec("REJOIN FRONT", OnSelectedBrigadeRejoinClicked, AvButtonStyle.Primary, AvIcon.ArrowBackUp),
            new AvControl.Spec("ASSIGN FRONT", OnAssignBrigadeToSelectedFront, AvButtonStyle.Default, AvIcon.Flag),
            new AvControl.Spec("PICK ON MAP", () => ToggleMapTool(StrMapTool.AssignBrigade), AvButtonStyle.Toggle, AvIcon.MapPin));
        for (int i = 0; i < armyBrigadeFrontBar.Controls.Length; i++)
            armyBrigadeFrontBar.Controls[i].SingleLine();
        AvTip.Set(armyBrigadeFrontBar.Controls[0].Rect, "Clear Micro Override and return this brigade to its standing front plan.");
        AvTip.Set(armyBrigadeFrontBar.Controls[1].Rect, "Assign the selected brigade to the currently selected front.");
        AvTip.Set(armyBrigadeFrontBar.Controls[2].Rect, "Click a friendly frontline on the map to assign the selected brigade.");

        armyBrigadeMissionBar = bf.Buttons(
            new AvControl.Spec("GARRISON", () => OnAssignStandingMission(WarBrigadeMission.Garrison), AvButtonStyle.Default, AvIcon.Shield),
            new AvControl.Spec("PATROL", () => OnAssignStandingMission(WarBrigadeMission.Patrol), AvButtonStyle.Default, AvIcon.Radar2),
            new AvControl.Spec("ESCORT", () => OnAssignStandingMission(WarBrigadeMission.ConvoyEscort), AvButtonStyle.Default, AvIcon.Truck),
            new AvControl.Spec("FIRE SUP", () => OnAssignStandingMission(WarBrigadeMission.FireSupport), AvButtonStyle.Default, AvIcon.Target),
            new AvControl.Spec("RESERVE", () => OnAssignStandingMission(WarBrigadeMission.Reserve), AvButtonStyle.Quiet, AvIcon.Clock));
        for (int i = 0; i < armyBrigadeMissionBar.Controls.Length; i++)
            armyBrigadeMissionBar.Controls[i].SingleLine();
        AvTip.Set(armyBrigadeMissionBar.Controls[0].Rect, "Hold and defend the sector/city garrison.");
        AvTip.Set(armyBrigadeMissionBar.Controls[1].Rect, "Patrol forward approaches and screen flanks.");
        AvTip.Set(armyBrigadeMissionBar.Controls[2].Rect, "Escort friendly supply convoys along contested supply routes.");
        AvTip.Set(armyBrigadeMissionBar.Controls[3].Rect, "Provide indirect artillery / air-defense fire support for the selected front.");
        AvTip.Set(armyBrigadeMissionBar.Controls[4].Rect, "Pull brigade into theater reserve for rest and replenishment.");

        armyBrigadeMapPinBar = bf.Buttons(
            new AvControl.Spec("PIN GARRISON ON MAP", () => ToggleMapTool(StrMapTool.PlaceGarrison), AvButtonStyle.Toggle, AvIcon.ShieldLock),
            new AvControl.Spec("PIN PATROL ON MAP", () => ToggleMapTool(StrMapTool.PlacePatrol), AvButtonStyle.Toggle, AvIcon.Crosshair));
        armyBrigadeMapPinBar.Controls[0].SingleLine();
        armyBrigadeMapPinBar.Controls[1].SingleLine();
        AvTip.Set(armyBrigadeMapPinBar.Controls[0].Rect, "Click a friendly zone or city on the map to garrison the selected brigade there.");
        AvTip.Set(armyBrigadeMapPinBar.Controls[1].Rect, "Click a point on the map to establish a patrol sector for the selected brigade.");

        armyBrigadeStanceStrip = bf.Add(new AvSegmented(
            bf.Content,
            "STANCE",
            ArmyStanceChoices,
            GetSelectedBrigadeStanceIndex,
            OnSelectedBrigadeStanceChanged));
        AvTip.Set(armyBrigadeStanceStrip.Options[0].Rect, "Balanced: engage threats normally while executing standing orders.");
        AvTip.Set(armyBrigadeStanceStrip.Options[1].Rect, "Aggressive: press forward and pursue spotted hostile ground units.");
        AvTip.Set(armyBrigadeStanceStrip.Options[2].Rect, "Hold Fire: withhold fire until ordered or under direct attack.");
        AvTip.Set(armyBrigadeStanceStrip.Options[3].Rect, "Defensive: hold cover and engage close-in threats only.");
    }

    private void ClearArmyParts()
    {
        armyTheaterStrip = null;
        armyFrontsCard = null;
        armyMapToolsBar = null;
        planNote = null;
        armyFrontDeck = null;
        armyPostureStrip = null;
        armyTempoStrip = null;

        armyBrigadesCard = null;
        armyBrigadeSummary = null;
        armyBrigadeDeck = null;
        armySelectedBrigadeNote = null;
        armyBrigadeFrontBar = null;
        armyBrigadeMissionBar = null;
        armyBrigadeMapPinBar = null;
        armyBrigadeStanceStrip = null;
        prevMomentumPct = -1f;
    }

    private void RenderArmyPage(in WarSnapshotView snap, WarSeatView seat, byte side, bool seated)
    {
        BindArmyTheaterStrip(in snap, side);

        WarFrontView selectedFront = FindFront(selectedFrontId);
        bool hasFront = selectedFront.Id != 0;
        StrMapTool tool = CommandOverlayState.ActiveStrTool;

        // Direct map tool buttons
        armyMapToolsBar.Controls[0].Interactable = seated;
        armyMapToolsBar.Controls[0].Latched = tool == StrMapTool.DrawFront;
        armyMapToolsBar.Controls[1].Interactable = seated;
        armyMapToolsBar.Controls[1].Latched = tool == StrMapTool.DrawFallback;
        armyMapToolsBar.Controls[2].Interactable = seated && hasFront;
        armyMapToolsBar.Controls[2].Latched = tool == StrMapTool.DrawOffensive;
        armyMapToolsBar.Controls[3].Interactable = seated && hasFront && selectedFront.IsPlayerDrawn;

        // Tool prompt or causal feedback / plan line
        string toolHint = ActiveToolHint(tool);
        if (!string.IsNullOrEmpty(toolHint))
        {
            planNote.Set(toolHint, AvState.Caution);
        }
        else
        {
            string fallback = !seated
                ? MissionProfile.AllowsModule("living-war")
                    ? "AI General executing standing orders — take Commander Seat above to draw fronts or task brigades."
                    : MfdStrings.Theater.LivingWarOffStrWatches
                : hasFront && !string.IsNullOrEmpty(selectedFront.PlanSentence)
                    ? selectedFront.PlanSentence
                    : StrGeneralSeatModel.FindActivePlanSentence(in snap, side);
            BindCausalOrFallback(planNote, fallback, seated ? AvState.Info : AvState.Inert);
        }

        armyFrontDeck.Bind(in snap, scratch.Fronts, scratch.Generals, selectedFrontId, seated);

        armyPostureStrip.SetShown(hasFront);
        armyTempoStrip.SetShown(hasFront);
        if (hasFront)
        {
            armyPostureStrip.Refresh();
            armyTempoStrip.Refresh();
            for (int i = 0; i < armyPostureStrip.Options.Length; i++)
                armyPostureStrip.Options[i].Interactable = seated;
            for (int i = 0; i < armyTempoStrip.Options.Length; i++)
                armyTempoStrip.Options[i].Interactable = seated;
        }

        // Brigades roster + selected brigade controls
        int microCount = 0;
        int totalAlive = 0;
        for (int i = 0; i < scratch.Brigades.Count; i++)
        {
            if (scratch.Brigades[i].Mission == WarBrigadeMission.MicroOverride) microCount++;
            totalAlive += Math.Max(0, scratch.Brigades[i].AliveCount);
        }
        string bdeSummary = scratch.Brigades.Count == 0
            ? "No deployed brigades — deploy formations in the PRODUCTION tab."
            : AvNum.CountLabel(scratch.Brigades.Count, "brigade", "brigades") + " · " +
              AvNum.CountLabel(totalAlive, "vehicle", "vehicles") + " active" +
              (microCount > 0 ? " · " + AvNum.CountLabel(microCount, "manual override", "manual overrides") : string.Empty) +
              " · Select a row to focus the map.";
        armyBrigadeSummary.Set(bdeSummary, microCount > 0 ? AvState.Caution : AvState.Info);

        armyBrigadeDeck.Bind(scratch.Brigades, selectedBrigadeId, seated);

        WarBrigadeView selBde = FindBrigade(selectedBrigadeId);
        bool hasBde = selBde.Id != 0;
        armySelectedBrigadeNote.SetShown(hasBde);
        armyBrigadeFrontBar.SetShown(hasBde);
        armyBrigadeMissionBar.SetShown(hasBde);
        armyBrigadeMapPinBar.SetShown(hasBde);
        armyBrigadeStanceStrip.SetShown(hasBde);

        if (hasBde)
        {
            bool isMicro = selBde.Mission == WarBrigadeMission.MicroOverride;
            string frontTag = selBde.FrontId > 0 ? "Front #" + selBde.FrontId.ToString(CultureInfo.InvariantCulture) : "Unassigned";
            string selLine = selBde.Name + " [" + StrGeneralSeatModel.BrigadeTemplateShort(selBde.Template) + "] · " +
                             selBde.AliveCount.ToString(CultureInfo.InvariantCulture) + "/" +
                             selBde.MaxCount.ToString(CultureInfo.InvariantCulture) + " · " +
                             StrGeneralSeatModel.BrigadeMissionLabel(selBde.Mission) + " · " + frontTag;
            armySelectedBrigadeNote.Set(selLine, isMicro ? AvState.Caution : AvState.Ready);

            armyBrigadeFrontBar.Controls[0].Interactable = seated && isMicro;
            armyBrigadeFrontBar.Controls[0].SetStyle(isMicro ? AvButtonStyle.Primary : AvButtonStyle.Quiet);

            armyBrigadeFrontBar.Controls[1].Label = hasFront
                ? "ASSIGN -> #" + selectedFront.Id.ToString(CultureInfo.InvariantCulture)
                : "ASSIGN FRONT";
            armyBrigadeFrontBar.Controls[1].Interactable = seated && hasFront;

            armyBrigadeFrontBar.Controls[2].Interactable = seated;
            armyBrigadeFrontBar.Controls[2].Latched = tool == StrMapTool.AssignBrigade;

            WarBrigadeMission[] missionOrder =
            {
                WarBrigadeMission.Garrison,
                WarBrigadeMission.Patrol,
                WarBrigadeMission.ConvoyEscort,
                WarBrigadeMission.FireSupport,
                WarBrigadeMission.Reserve,
            };
            for (int i = 0; i < missionOrder.Length; i++)
            {
                AvControl btn = armyBrigadeMissionBar.Controls[i];
                btn.Interactable = seated;
                btn.Latched = selBde.Mission == missionOrder[i];
            }

            armyBrigadeMapPinBar.Controls[0].Interactable = seated;
            armyBrigadeMapPinBar.Controls[0].Latched = tool == StrMapTool.PlaceGarrison;
            armyBrigadeMapPinBar.Controls[1].Interactable = seated;
            armyBrigadeMapPinBar.Controls[1].Latched = tool == StrMapTool.PlacePatrol;

            armyBrigadeStanceStrip.Refresh();
            for (int i = 0; i < armyBrigadeStanceStrip.Options.Length; i++)
                armyBrigadeStanceStrip.Options[i].Interactable = seated;
        }

        UpdateArmyFooter(seat, seated, tool);
    }

    private void BindArmyTheaterStrip(in WarSnapshotView snap, byte side)
    {
        float share = StrGeneralSeatModel.ComputeMomentumShare(in snap, side);
        int pct = Mathf.RoundToInt(share * 100f);
        string trend = prevMomentumPct < 0f ? "steady"
            : pct > prevMomentumPct ? "rising"
            : pct < prevMomentumPct ? "falling"
            : pct >= 55 ? "holding" : "steady";
        prevMomentumPct = pct;
        AvState momState = pct >= 55 ? AvState.Ready : pct <= 45 ? AvState.Caution : AvState.Info;

        string poolText = "--";
        if (WarState.TryGetPool(side, out WarPoolView pool))
        {
            int bal = Mathf.RoundToInt(pool.Balance);
            int inc = Mathf.RoundToInt(pool.IncomePerMin);
            poolText = bal.ToString(CultureInfo.InvariantCulture) + " (" + (inc >= 0 ? "+" : string.Empty) + inc.ToString(CultureInfo.InvariantCulture) + "/m)";
        }

        int morale = Mathf.RoundToInt(WarState.GetMorale(side));
        armyTheaterStrip.Bind(share, pct.ToString(CultureInfo.InvariantCulture) + "% · " + trend, momState,
            poolText, morale.ToString(CultureInfo.InvariantCulture) + "%");
    }

    private void UpdateArmyFooter(WarSeatView seat, bool seated, StrMapTool tool)
    {
        if (tool != StrMapTool.None)
        {
            Console.Footer.Set(ActiveToolHint(tool), AvState.Caution);
            return;
        }
        if (seat.SeatLocked && !seat.HasPlayerSeat)
            Console.Footer.Set("Commander seat locked by host.", AvState.Caution);
        else if (!seat.HasPlayerSeat)
            Console.Footer.Set("AI General active · Take Seat to command fronts and brigades.", AvState.Inert);
        else if (!seated)
            Console.Footer.Set(MfdStrings.Theater.SeatHeldBy(StrUiKit.MixedTitle(seat.HolderName)), AvState.Caution);
        else
            Console.Footer.Set("Direct orders live · RMB on map issues instant brigade orders.", AvState.Ready);
    }

    private static string ActiveToolHint(StrMapTool tool) => tool switch
    {
        StrMapTool.DrawFront => "DRAW FRONT ARMED — Drag across map to trace frontline. RMB / Esc cancels.",
        StrMapTool.DrawFallback => "FALLBACK LINE ARMED — Drag across map to trace fallback earthworks. RMB / Esc cancels.",
        StrMapTool.DrawOffensive => "OFFENSIVE ARROW ARMED — Drag from front toward objective. RMB / Esc cancels.",
        StrMapTool.AssignBrigade => "ASSIGN BRIGADE ARMED — Click a friendly frontline on the map. RMB / Esc cancels.",
        StrMapTool.PlaceGarrison => "GARRISON PIN ARMED — Click a friendly city or base on the map. RMB / Esc cancels.",
        StrMapTool.PlacePatrol => "PATROL PIN ARMED — Click a sector on the map to patrol. RMB / Esc cancels.",
        StrMapTool.AssignGeneral => "ASSIGN GENERAL ARMED — Click a Front, Factory, or City on the map. RMB / Esc cancels.",
        _ => string.Empty,
    };

    private int GetSelectedFrontPostureIndex()
    {
        WarFrontView f = FindFront(selectedFrontId);
        return f.Posture switch
        {
            WarPosture.FallBack => 1,
            WarPosture.Attack => 2,
            _ => 0,
        };
    }

    private void OnSelectedFrontPostureChanged(int index)
    {
        WarFrontView f = FindFront(selectedFrontId);
        if (f.Id == 0) return;
        WarPosture posture = index switch
        {
            1 => WarPosture.FallBack,
            2 => WarPosture.Attack,
            _ => WarPosture.Hold,
        };
        WarOrderResult res = WarState.SubmitOrder(new WarOrder
        {
            Side = WarState.LocalSide,
            Verb = WarVerbKind.Posture,
            FrontId = f.Id,
            Posture = posture,
        });
        Feedback(res, AvUiCue.Confirm);
        Refresh();
    }

    private int GetSelectedFrontTempoIndex()
    {
        WarFrontView f = FindFront(selectedFrontId);
        return (int)f.Aggressiveness;
    }

    private void OnSelectedFrontTempoChanged(int index)
    {
        WarFrontView f = FindFront(selectedFrontId);
        if (f.Id == 0) return;
        WarAggressiveness agg = (WarAggressiveness)Mathf.Clamp(index, 0, 2);
        WarOrderResult res = WarState.SubmitOrder(new WarOrder
        {
            Side = WarState.LocalSide,
            Verb = WarVerbKind.Aggressiveness,
            FrontId = f.Id,
            Aggressiveness = agg,
        });
        Feedback(res, AvUiCue.Confirm);
        Refresh();
    }

    private void OnToggleFrontExecute(int frontId)
    {
        WarFrontView f = FindFront(frontId);
        if (f.Id == 0) return;
        WarOrderResult res = WarState.SetFrontExecute(f.Id, !f.ExecutePlan);
        Feedback(res, !f.ExecutePlan ? AvUiCue.Engage : AvUiCue.Release);
        Refresh();
    }

    private void OnDeleteSelectedFrontClicked()
    {
        WarFrontView f = FindFront(selectedFrontId);
        if (f.Id == 0 || !f.IsPlayerDrawn) return;
        WarOrderResult res = WarState.DeleteFrontLine(f.Id);
        Feedback(res, AvUiCue.Release);
        if (res.Accepted) selectedFrontId = 0;
        Refresh();
    }

    private void OnRejoinFrontClicked(int brigadeId)
    {
        if (brigadeId <= 0) return;
        WarOrderResult res = WarState.RejoinFront(brigadeId);
        Feedback(res, AvUiCue.Confirm);
        Refresh();
    }

    private void OnSelectedBrigadeRejoinClicked()
    {
        if (selectedBrigadeId <= 0) return;
        OnRejoinFrontClicked(selectedBrigadeId);
    }

    private void OnAssignBrigadeToSelectedFront()
    {
        WarBrigadeView b = FindBrigade(selectedBrigadeId);
        WarFrontView f = FindFront(selectedFrontId);
        if (b.Id == 0 || f.Id == 0) return;
        WarBrigadeMission mission = f.IsFallbackLine ? WarBrigadeMission.Fallback : WarBrigadeMission.Frontline;
        WarOrderResult res = WarState.CommandBrigade(b.Id, mission, f.Id, b.Stance);
        Feedback(res, AvUiCue.Confirm);
        Refresh();
    }

    private void OnAssignStandingMission(WarBrigadeMission mission)
    {
        WarBrigadeView b = FindBrigade(selectedBrigadeId);
        if (b.Id == 0) return;
        WarFrontView f = FindFront(selectedFrontId);
        int targetId = mission switch
        {
            WarBrigadeMission.FireSupport => f.Id != 0 ? f.Id : b.FrontId,
            WarBrigadeMission.Garrison => b.TargetZoneId != 0 ? b.TargetZoneId : f.HqZoneId,
            WarBrigadeMission.Patrol => b.TargetZoneId != 0 ? b.TargetZoneId : f.HqZoneId,
            WarBrigadeMission.ConvoyEscort => b.TargetLinkId != 0 ? b.TargetLinkId : (b.TargetZoneId != 0 ? b.TargetZoneId : f.HqZoneId),
            _ => 0,
        };
        WarOrderResult res = WarState.CommandBrigade(b.Id, mission, targetId, b.Stance);
        Feedback(res, AvUiCue.Confirm);
        Refresh();
    }

    private int GetSelectedBrigadeStanceIndex()
    {
        WarBrigadeView b = FindBrigade(selectedBrigadeId);
        return (int)b.Stance;
    }

    private void OnSelectedBrigadeStanceChanged(int index)
    {
        WarBrigadeView b = FindBrigade(selectedBrigadeId);
        if (b.Id == 0) return;
        WarBrigadeStance stance = (WarBrigadeStance)Mathf.Clamp(index, 0, 3);
        int targetId = b.Mission == WarBrigadeMission.Frontline || b.Mission == WarBrigadeMission.Fallback || b.Mission == WarBrigadeMission.FireSupport
            ? b.FrontId
            : b.TargetZoneId;
        WarOrderResult res = WarState.CommandBrigade(b.Id, b.Mission, targetId, stance, b.MicroTargetX, b.MicroTargetZ, b.FocusUnitId);
        Feedback(res, AvUiCue.Confirm);
        Refresh();
    }

    // Compact 1-row Theater Telemetry Strip: Momentum bar + Pool + Morale (zero clutter).
    private sealed class StrArmyTheaterStrip : AvPart
    {
        private const float TotalH = 34f;
        private readonly AvFrame plate;
        private readonly Image div1, div2;
        private readonly TMP_Text momKey, momVal, poolKey, poolVal, moraleKey, moraleVal;
        private readonly AvGaugeGraphic momBar;
        private AvState momState = AvState.Info;

        public StrArmyTheaterStrip(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "ArmyTheaterStrip");
            plate = AvFrame.Add(Rect, "Plate", default);
            plate.Radius = 0f;
            plate.Stroke = 1f;
            plate.Bracket = 0f;
            AvLay.Fill(plate.rectTransform);

            momKey = AvText.Make(Rect, "MomKey", AvTextRole.Label, "MOMENTUM");
            momVal = AvText.Make(Rect, "MomVal", AvTextRole.DataSmall, "50%", TextAlignmentOptions.MidlineRight);
            poolKey = AvText.Make(Rect, "PoolKey", AvTextRole.Label, "POOL");
            poolVal = AvText.Make(Rect, "PoolVal", AvTextRole.DataStrong, "--", TextAlignmentOptions.MidlineRight);
            moraleKey = AvText.Make(Rect, "MoraleKey", AvTextRole.Label, "MORALE");
            moraleVal = AvText.Make(Rect, "MoraleVal", AvTextRole.DataStrong, "--", TextAlignmentOptions.MidlineRight);
            AvText.Fit(momKey, false);
            AvText.Fit(momVal, false);
            AvText.Fit(poolKey, false);
            AvText.Fit(poolVal, false);
            AvText.Fit(moraleKey, false);
            AvText.Fit(moraleVal, false);

            var barGo = new GameObject("MomBar", typeof(RectTransform), typeof(CanvasRenderer));
            barGo.transform.SetParent(Rect, false);
            momBar = barGo.AddComponent<AvGaugeGraphic>();
            momBar.Shape = AvGaugeShape.Bar;
            momBar.raycastTarget = false;

            div1 = AvLay.Solid(Rect, "Div1", Color.clear);
            div2 = AvLay.Solid(Rect, "Div2", Color.clear);
            Restyle();
        }

        public void Bind(float share01, string momText, AvState nextMomState, string poolText, string moraleText)
        {
            momBar.Value = Mathf.Clamp01(share01);
            AvText.Set(momVal, momText);
            AvText.Set(poolVal, poolText);
            AvText.Set(moraleVal, moraleText);
            if (momState != nextMomState)
            {
                momState = nextMomState;
                Restyle();
            }
        }

        public override float Measure(float width) => TotalH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            const float pad = 8f;
            float innerW = s.W - pad * 2f;
            float c0W = Mathf.Floor(innerW * 0.44f);
            float c1W = Mathf.Floor(innerW * 0.34f);
            float c2W = Mathf.Max(52f, innerW - c0W - c1W);
            float x0 = pad;
            float x1 = x0 + c0W;
            float x2 = x1 + c1W;

            AvLay.Place(momKey.rectTransform, x0, 3f, 70f, 15f);
            AvLay.Place(momVal.rectTransform, x0 + 70f, 3f, Mathf.Max(20f, c0W - 78f), 15f);
            AvLay.Place((RectTransform)momBar.transform, x0, 23f, Mathf.Max(24f, c0W - 8f), 4f);

            AvLay.Place(div1.rectTransform, x1, 6f, 1f, TotalH - 12f);
            AvLay.Place(poolKey.rectTransform, x1 + 8f, 0f, 36f, TotalH);
            AvLay.Place(poolVal.rectTransform, x1 + 44f, 0f, Mathf.Max(20f, c1W - 52f), TotalH);

            AvLay.Place(div2.rectTransform, x2, 6f, 1f, TotalH - 12f);
            AvLay.Place(moraleKey.rectTransform, x2 + 8f, 0f, 48f, TotalH);
            AvLay.Place(moraleVal.rectTransform, x2 + 56f, 0f, Mathf.Max(20f, c2W - 58f), TotalH);
        }

        public override void Restyle()
        {
            plate.Paint(AvInk.Surface, AvInk.Hairline.WithAlpha(0.45f));
            div1.color = div2.color = AvInk.Hairline;
            momKey.color = poolKey.color = moraleKey.color = AvInk.Dim;
            momVal.color = AvInk.State(momState);
            poolVal.color = moraleVal.color = AvInk.Ink;
            momBar.Track = AvInk.Hostile.WithAlpha(0.75f);
            momBar.FillColor = momBar.FillEnd = StrUiKit.FriendlyBlue();
            momBar.SetVerticesDirty();
        }
    }

    // Frontlines Roster with assigned General, entrenchment %, posture/tempo, and HoI4 EXECUTE toggle.
    private sealed class StrArmyFrontDeck : AvPart
    {
        private const int MaxRows = 10;
        private const float RowH = 48f;

        private readonly Action<int> onSelect;
        private readonly Action<int> onToggleExecute;
        private readonly FrontRowSlot[] rows = new FrontRowSlot[MaxRows];
        private readonly AvNote emptyNote;
        private int count;

        private sealed class FrontRowSlot
        {
            public RectTransform Rect;
            public AvFrame Back;
            public Image LeftBar, Hairline;
            public TMP_Text Title, Sub, EntrenchText, PostureText;
            public AvControl ExecuteBtn;
            public AvHit Hit;
            public int FrontId;
            public bool Selected, Hover, HqDown, Executing, Fallback;
        }

        public StrArmyFrontDeck(RectTransform parent, Action<int> selectFront, Action<int> toggleExecute)
        {
            onSelect = selectFront;
            onToggleExecute = toggleExecute;
            Rect = AvLay.Child(parent, "ArmyFrontDeck");

            for (int i = 0; i < MaxRows; i++)
            {
                var r = new FrontRowSlot { Rect = AvLay.Child(Rect, "FrontRow" + i) };
                r.Back = AvFrame.Add(r.Rect, "Back", default);
                r.Back.Radius = 0f;
                r.Back.Stroke = 0f;
                AvLay.Fill(r.Back.rectTransform);
                r.LeftBar = AvLay.Solid(r.Rect, "SelBar", Color.clear);
                r.Hairline = AvLay.Solid(r.Rect, "Rule", Color.clear);

                r.Title = AvText.Make(r.Rect, "Title", AvTextRole.Head, string.Empty);
                r.Sub = AvText.Make(r.Rect, "Sub", AvTextRole.ProseSmall, string.Empty);
                r.PostureText = AvText.Make(r.Rect, "Posture", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
                r.EntrenchText = AvText.Make(r.Rect, "Entrench", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
                AvText.Fit(r.Title, false);
                AvText.Fit(r.Sub, false);
                AvText.Fit(r.PostureText, false);
                AvText.Fit(r.EntrenchText, false);
                r.Title.overflowMode = TextOverflowModes.Ellipsis;
                r.Sub.overflowMode = TextOverflowModes.Ellipsis;

                r.ExecuteBtn = AvControl.Make(r.Rect, new AvControl.Spec("EXEC", () =>
                {
                    if (r.FrontId != 0) onToggleExecute?.Invoke(r.FrontId);
                }, AvButtonStyle.Default, AvIcon.PlayerPlay));
                r.ExecuteBtn.SingleLine();

                r.Hit = AvHit.On(r.Back);
                r.Hit.Hover = h => { r.Hover = h; PaintRow(r); };
                r.Hit.Click = e => { if (e.button == PointerEventData.InputButton.Left && r.FrontId != 0) onSelect?.Invoke(r.FrontId); };
                AvTip.Set(r.Rect, "Select this frontline and focus it on the map.");
                r.Rect.gameObject.SetActive(false);
                rows[i] = r;
            }

            emptyNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 24f };
            emptyNote.Set("No active frontlines. Use + DRAW FRONT or + FALLBACK above to trace a line.");
            Restyle();
        }

        public void Bind(
            in WarSnapshotView snap,
            List<WarFrontView> fronts,
            List<WarGeneralView> generals,
            int selectedFrontId,
            bool seated)
        {
            int next = fronts != null ? Mathf.Min(fronts.Count, MaxRows) : 0;
            bool changed = next != count;
            count = next;
            emptyNote.SetShown(count == 0);

            for (int i = 0; i < MaxRows; i++)
            {
                FrontRowSlot r = rows[i];
                bool show = i < count;
                AvBind.Active(r.Rect, show);
                if (!show) { r.FrontId = 0; continue; }

                WarFrontView f = fronts[i];
                r.FrontId = f.Id;
                r.Selected = f.Id == selectedFrontId;
                r.HqDown = !f.HqAlive;
                r.Executing = f.ExecutePlan;
                r.Fallback = f.IsFallbackLine;

                string label = StrGeneralSeatModel.FrontLabel(in snap, f);
                AvText.Set(r.Title, label);

                string genName = StrGeneralSeatModel.FindGeneralName(generals, f.AssignedGeneralId, f.CommanderName);
                int bdeCount = StrGeneralSeatModel.CountFrontBrigades(in snap, f.Side, f.Id, out int alive, out _);
                string forceSummary = bdeCount > 0
                    ? bdeCount.ToString(CultureInfo.InvariantCulture) + " bde (" + alive.ToString(CultureInfo.InvariantCulture) + " veh)"
                    : f.RegimentCount.ToString(CultureInfo.InvariantCulture) + " reg";
                string subLine = genName + " · " + forceSummary + (r.HqDown ? " · HQ LOST" : string.Empty);
                AvText.Set(r.Sub, subLine);

                string postureStr = StrGeneralSeatModel.PostureLabel(f.Posture) + " · " +
                                    StrUiKit.MixedTitle(StrGeneralSeatModel.AggressivenessLabel(f.Aggressiveness));
                AvText.Set(r.PostureText, postureStr);

                float entrench = StrGeneralSeatModel.ComputeFrontEntrench01(in snap, in f);
                AvText.Set(r.EntrenchText, "DIG " + AvNum.PercentWhole(entrench));

                r.ExecuteBtn.Label = f.ExecutePlan ? "EXEC" : "PAUSE";
                r.ExecuteBtn.SetIcon(f.ExecutePlan ? AvIcon.PlayerPlay : AvIcon.PlayerPause);
                r.ExecuteBtn.SetStyle(f.ExecutePlan ? AvButtonStyle.Primary : AvButtonStyle.Quiet);
                r.ExecuteBtn.Latched = f.ExecutePlan;
                r.ExecuteBtn.Interactable = seated;
                AvTip.Set(r.ExecuteBtn.Rect, seated
                    ? (f.ExecutePlan ? "Executing plan — click to pause advance orders." : "Plan paused — click to execute front orders.")
                    : "Commander seat required to toggle plan execution.");

                PaintRow(r);
            }
            if (changed) Changed();
        }

        public override float Measure(float width) => count == 0 ? 28f : count * RowH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            if (count == 0)
            {
                emptyNote.Place(new AvSlot(6f, 2f, Mathf.Max(40f, s.W - 12f), 24f));
                return;
            }
            const float pad = 6f, gap = 6f, execW = 78f, statW = 114f;
            float leftW = Mathf.Max(80f, s.W - execW - statW - 2f * pad - 2f * gap);
            float xStat = pad + leftW + gap;
            float xExec = s.W - pad - execW;

            for (int i = 0; i < count; i++)
            {
                FrontRowSlot r = rows[i];
                AvLay.Place(r.Rect, 0f, i * RowH, s.W, RowH);
                AvLay.Place(r.LeftBar.rectTransform, 0f, 4f, 3f, RowH - 8f);
                AvLay.Place(r.Hairline.rectTransform, 0f, RowH - 1f, s.W, 1f);
                AvLay.Place(r.Title.rectTransform, pad + 3f, 5f, leftW - 3f, 19f);
                AvLay.Place(r.Sub.rectTransform, pad + 3f, 25f, leftW - 3f, 17f);
                AvLay.Place(r.PostureText.rectTransform, xStat, 6f, statW, 18f);
                AvLay.Place(r.EntrenchText.rectTransform, xStat, 25f, statW, 17f);
                AvLay.Place(r.ExecuteBtn.Rect, xExec, (RowH - 28f) * 0.5f, execW, 28f);
            }
        }

        public override void Restyle()
        {
            emptyNote.Restyle();
            for (int i = 0; i < MaxRows; i++) PaintRow(rows[i]);
        }

        private static void PaintRow(FrontRowSlot r)
        {
            Color bg = r.Selected ? AvInk.Raised : r.Hover ? AvInk.Surface : Color.clear;
            r.Back.Paint(bg, Color.clear);
            r.LeftBar.color = r.Selected ? StrUiKit.PickedColor()
                : r.HqDown ? AvInk.State(AvState.Danger)
                : r.Executing ? AvInk.State(AvState.Ready) : Color.clear;
            r.Hairline.color = AvInk.Hairline.WithAlpha(0.45f);
            r.Title.color = r.Fallback ? AvInk.State(AvState.Info) : AvInk.Ink;
            r.Sub.color = r.HqDown ? AvInk.State(AvState.Danger) : AvInk.Dim;
            r.PostureText.color = r.Executing ? AvInk.State(AvState.Ready) : AvInk.Dim;
            r.EntrenchText.color = AvInk.Dim;
            r.ExecuteBtn.Restyle();
        }
    }

    // Persistent Brigade Roster with template, strength, mission, stance, and one-click REJOIN FRONT on MicroOverride.
    private sealed class StrArmyBrigadeDeck : AvPart
    {
        private const int MaxRows = 24;
        private const float RowH = 44f;

        private readonly Action<int> onSelect;
        private readonly Action<int> onRejoin;
        private readonly BrigadeRowSlot[] rows = new BrigadeRowSlot[MaxRows];
        private readonly AvNote emptyNote;
        private int count;
        private AvSlot lastSlot;
        private bool placed;

        private sealed class BrigadeRowSlot
        {
            public RectTransform Rect;
            public AvFrame Back;
            public Image LeftBar, Hairline;
            public TMP_Text NameText, SubText, StrengthText, MissionText;
            public AvControl RejoinBtn;
            public AvHit Hit;
            public int BrigadeId;
            public bool Selected, Hover, Micro, Depleted;
        }

        public StrArmyBrigadeDeck(RectTransform parent, Action<int> selectBrigade, Action<int> rejoinFront)
        {
            onSelect = selectBrigade;
            onRejoin = rejoinFront;
            Rect = AvLay.Child(parent, "ArmyBrigadeDeck");

            for (int i = 0; i < MaxRows; i++)
            {
                var r = new BrigadeRowSlot { Rect = AvLay.Child(Rect, "BrigadeRow" + i) };
                r.Back = AvFrame.Add(r.Rect, "Back", default);
                r.Back.Radius = 0f;
                r.Back.Stroke = 0f;
                AvLay.Fill(r.Back.rectTransform);
                r.LeftBar = AvLay.Solid(r.Rect, "SelBar", Color.clear);
                r.Hairline = AvLay.Solid(r.Rect, "Rule", Color.clear);

                r.NameText = AvText.Make(r.Rect, "Name", AvTextRole.Head, string.Empty);
                r.SubText = AvText.Make(r.Rect, "Sub", AvTextRole.ProseSmall, string.Empty);
                r.StrengthText = AvText.Make(r.Rect, "Str", AvTextRole.DataStrong, string.Empty, TextAlignmentOptions.MidlineRight);
                r.MissionText = AvText.Make(r.Rect, "Miss", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
                AvText.Fit(r.NameText, false);
                AvText.Fit(r.SubText, false);
                AvText.Fit(r.StrengthText, false);
                AvText.Fit(r.MissionText, false);
                r.NameText.overflowMode = TextOverflowModes.Ellipsis;
                r.SubText.overflowMode = TextOverflowModes.Ellipsis;

                r.RejoinBtn = AvControl.Make(r.Rect, new AvControl.Spec("REJOIN", () =>
                {
                    if (r.BrigadeId != 0) onRejoin?.Invoke(r.BrigadeId);
                }, AvButtonStyle.Primary, AvIcon.ArrowBackUp));
                r.RejoinBtn.SingleLine();
                r.RejoinBtn.gameObject.SetActive(false);
                AvTip.Set(r.RejoinBtn.Rect, "Clear Micro Override and rejoin standing front plan.");

                r.Hit = AvHit.On(r.Back);
                r.Hit.Hover = h => { r.Hover = h; PaintRow(r); };
                r.Hit.Click = e => { if (e.button == PointerEventData.InputButton.Left && r.BrigadeId != 0) onSelect?.Invoke(r.BrigadeId); };
                AvTip.Set(r.Rect, "Select brigade and focus it on the map.");
                r.Rect.gameObject.SetActive(false);
                rows[i] = r;
            }

            emptyNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 22f };
            emptyNote.Set("No active brigades yet.");
            Restyle();
        }

        public void Bind(List<WarBrigadeView> brigades, int selectedBrigadeId, bool seated)
        {
            int next = brigades != null ? Mathf.Min(brigades.Count, MaxRows) : 0;
            bool changed = next != count;
            bool layoutDirty = false;
            count = next;
            emptyNote.SetShown(count == 0);

            for (int i = 0; i < MaxRows; i++)
            {
                BrigadeRowSlot r = rows[i];
                bool show = i < count;
                AvBind.Active(r.Rect, show);
                if (!show) { r.BrigadeId = 0; continue; }

                WarBrigadeView b = brigades[i];
                r.BrigadeId = b.Id;
                r.Selected = b.Id == selectedBrigadeId || CommandOverlayState.IsBrigadeSelected(b.Id);
                bool nextMicro = b.Mission == WarBrigadeMission.MicroOverride;
                if (r.Micro != nextMicro) layoutDirty = true;
                r.Micro = nextMicro;
                r.Depleted = b.MaxCount > 0 && b.AliveCount * 2 < b.MaxCount;

                string title = (string.IsNullOrEmpty(b.Name) ? "Brigade #" + b.Id.ToString(CultureInfo.InvariantCulture) : b.Name) +
                               " · " + StrGeneralSeatModel.BrigadeTemplateShort(b.Template);
                AvText.Set(r.NameText, title);

                string frontTag = b.FrontId > 0 ? "Front #" + b.FrontId.ToString(CultureInfo.InvariantCulture) : "Reserve";
                string stanceTag = StrUiKit.MixedTitle(StrGeneralSeatModel.BrigadeStanceLabel(b.Stance));
                string sub = frontTag + " · " + stanceTag + " · " + AvNum.PercentWhole(b.Readiness) + " rdy";
                AvText.Set(r.SubText, sub);

                AvText.Set(r.StrengthText, b.AliveCount.ToString(CultureInfo.InvariantCulture) + "/" + b.MaxCount.ToString(CultureInfo.InvariantCulture));
                AvText.Set(r.MissionText, StrGeneralSeatModel.BrigadeMissionLabel(b.Mission));

                AvBind.Active(r.RejoinBtn.Rect, r.Micro);
                r.RejoinBtn.Interactable = seated && r.Micro;
                PaintRow(r);
            }
            if (changed) Changed();
            else if (layoutDirty && placed) Place(lastSlot);
        }

        public override float Measure(float width) => count == 0 ? 24f : count * RowH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            lastSlot = s;
            placed = true;
            if (count == 0)
            {
                emptyNote.Place(new AvSlot(6f, 2f, Mathf.Max(40f, s.W - 12f), 20f));
                return;
            }
            const float pad = 6f, gap = 6f, rejoinW = 84f, rightW = 104f;
            for (int i = 0; i < count; i++)
            {
                BrigadeRowSlot r = rows[i];
                AvLay.Place(r.Rect, 0f, i * RowH, s.W, RowH);
                AvLay.Place(r.LeftBar.rectTransform, 0f, 4f, 3f, RowH - 8f);
                AvLay.Place(r.Hairline.rectTransform, 0f, RowH - 1f, s.W, 1f);

                float trailingW = r.Micro ? rejoinW + gap : 0f;
                float textW = Mathf.Max(80f, s.W - rightW - trailingW - 2f * pad - gap);
                float xRight = s.W - pad - trailingW - rightW;

                AvLay.Place(r.NameText.rectTransform, pad + 3f, 4f, textW - 3f, 18f);
                AvLay.Place(r.SubText.rectTransform, pad + 3f, 23f, textW - 3f, 17f);
                AvLay.Place(r.StrengthText.rectTransform, xRight, 4f, rightW, 18f);
                AvLay.Place(r.MissionText.rectTransform, xRight, 23f, rightW, 17f);
                if (r.Micro)
                    AvLay.Place(r.RejoinBtn.Rect, s.W - pad - rejoinW, (RowH - 26f) * 0.5f, rejoinW, 26f);
            }
        }

        public override void Restyle()
        {
            emptyNote.Restyle();
            for (int i = 0; i < MaxRows; i++) PaintRow(rows[i]);
        }

        private static void PaintRow(BrigadeRowSlot r)
        {
            Color bg = r.Selected ? AvInk.Raised : r.Hover ? AvInk.Surface : Color.clear;
            r.Back.Paint(bg, Color.clear);
            r.LeftBar.color = r.Selected ? StrUiKit.PickedColor()
                : r.Micro ? AvInk.State(AvState.Caution)
                : r.Depleted ? AvInk.State(AvState.Danger) : Color.clear;
            r.Hairline.color = AvInk.Hairline.WithAlpha(0.42f);
            r.NameText.color = AvInk.Ink;
            r.SubText.color = AvInk.Dim;
            r.StrengthText.color = r.Depleted ? AvInk.State(AvState.Caution) : AvInk.Ink;
            r.MissionText.color = r.Micro ? AvInk.State(AvState.Caution) : AvInk.State(AvState.Info);
            r.RejoinBtn.Restyle();
        }
    }
}
