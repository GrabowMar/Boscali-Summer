using TMPro;
using UnityEngine;
using UnityEngine.UI;
using NuclearOption.Networking;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Presentation;

// The strip across the top: who is flying, from which airfield, and for whom.
internal sealed class HangarHeader
{
    private const float AirfieldWidth = 420f, MinAirfieldWidth = 220f;

    private readonly AircraftSelectionMenu menu;
    private readonly RectTransform rect;
    private readonly Image fill, rule, logo;
    private readonly TMP_Text pilot, funds, faction;
    private readonly AvChip rank, escalation;
    private readonly AvControl previous, airfield, next, donate, classic;
    private float width, chips, lastFundsW;

    public HangarHeader(HangarScreen screen, HangarConsole model, AircraftSelectionMenu menu, AvTicker ticker)
    {
        this.menu = menu;
        rect = AvLay.Child(screen.Root, "Header");
        fill = AvLay.Solid(rect, "Fill", Color.clear);
        fill.raycastTarget = true;
        AvSurfaceGradient.ApplyHeader(fill);
        rule = AvLay.Solid(rect, "Rule", Color.clear);
        pilot = AvText.Make(rect, "Pilot", AvTextRole.Title);
        AvText.Fit(pilot, false);
        rank = new AvChip(rect);
        funds = AvText.Make(rect, "Funds", AvTextRole.DataStrong);
        AvText.Fit(funds, false);

        previous = screen.Control(rect, new AvControl.Spec("", () => model.StepAirfield(-1), AvButtonStyle.Quiet, AvIcon.ChevronLeft));
        airfield = screen.Control(rect, new AvControl.Spec(MfdStrings.Hangar.PageAirfield, () => screen.Open("airfield"), AvButtonStyle.Quiet, AvIcon.Runway));
        next = screen.Control(rect, new AvControl.Spec("", () => model.StepAirfield(1), AvButtonStyle.Quiet, AvIcon.ChevronRight));
        airfield.SetLabelRole(AvTextRole.Title);
        AvTip.Set(previous.Rect, MfdStrings.Hangar.PrevAirfieldTip);
        AvTip.Set(next.Rect, MfdStrings.Hangar.NextAirfieldTip);
        AvTip.Set(airfield.Rect, MfdStrings.Hangar.PickAirfieldTip);

        escalation = new AvChip(rect);
        logo = AvLay.Solid(rect, "Faction logo", Color.white);
        logo.preserveAspect = true;
        faction = AvText.Make(rect, "Faction", AvTextRole.Head);
        AvText.Fit(faction, false);
        donate = screen.Control(rect, new AvControl.Spec(MfdStrings.Hangar.Donate, () => HangarConsole.Press(menu.contributeButton), AvButtonStyle.Quiet, AvIcon.Coins));
        AvTip.Set(donate.Rect, MfdStrings.Hangar.DonateTip);
        classic = screen.Control(rect, new AvControl.Spec(MfdStrings.Hangar.Classic, () => model.SetClassic(true), AvButtonStyle.Quiet));
        AvTip.Set(classic.Rect, MfdStrings.Hangar.ClassicTip);
        ticker.Register(rank);
        ticker.Register(escalation);
        ticker.Register(new AvRestyleHook(Restyle));
        ticker.Add(-1, AvTickRate.Slow, Refresh);
        Restyle();
    }

    private void Restyle()
    {
        fill.color = AvStyleHost.FuiFill("header", AvTheme.SurfaceInert).WithAlpha(.97f);
        rule.color = AvInk.Frame;
        pilot.color = AvInk.Ink;
        funds.color = AvInk.Ink;
        faction.color = AvInk.Dim;
    }

    public void Place(float w)
    {
        width = w;
        AvLay.Place(rect, 0f, 0f, w, HangarScreen.Strip);
        AvLay.Fill(fill.rectTransform);
        AvLay.Place(rule.rectTransform, 0f, HangarScreen.Strip - 1f, w, 1f);
        PlaceTexts();
    }

    private void PlaceTexts()
    {
        chips = rank.PreferredWidth + escalation.PreferredWidth;
        float classicW = Mathf.Clamp(classic.PreferredWidth + 10f, 76f, 136f);
        float donateW = Mathf.Clamp(donate.PreferredWidth + 12f, 96f, 168f);
        float classicX = width - 8f - classicW;
        float donateX = classicX - 6f - donateW;
        AvLay.Place(classic.Rect, classicX, 8f, classicW, 32f);
        AvLay.Place(donate.Rect, donateX, 8f, donateW, 32f);

        float name = Mathf.Min(220f, AvText.Width(pilot) + 2f), chip = rank.PreferredWidth;
        lastFundsW = Mathf.Clamp(AvText.Width(funds) + 6f, 80f, 150f);
        AvLay.Place(pilot, 16f, 0f, name, HangarScreen.Strip);
        rank.Place(new AvSlot(26f + name, 13f, chip, 22f));
        AvLay.Place(funds, 38f + name + chip, 0f, lastFundsW, HangarScreen.Strip);

        float leftEnd = 48f + name + chip + lastFundsW;
        float rightControls = donateX - 10f;
        float maxCenterW = Mathf.Max(MinAirfieldWidth, rightControls - leftEnd - escalation.PreferredWidth - 52f);
        float centerW = Mathf.Clamp(AirfieldWidth, MinAirfieldWidth, maxCenterW);
        float centerLeft = Mathf.Clamp((width - centerW) * .5f, leftEnd, Mathf.Max(leftEnd, rightControls - escalation.PreferredWidth - 48f - centerW));
        AvLay.Place(previous.Rect, centerLeft, 6f, 36f, 36f);
        AvLay.Place(airfield.Rect, centerLeft + 40f, 6f, centerW - 80f, 36f);
        AvLay.Place(next.Rect, centerLeft + centerW - 36f, 6f, 36f, 36f);

        // From the donate button leftwards: the faction, its logo, the escalation. A narrow screen drops the faction's name.
        float right = rightControls, room = right - (centerLeft + centerW) - escalation.PreferredWidth - 56f;
        float label = Mathf.Min(AvText.Width(faction) + 2f, Mathf.Max(0f, room));
        AvLay.Show(faction, label > 60f);
        if (label > 60f)
        {
            AvLay.Place(faction, right - label, 0f, label, HangarScreen.Strip);
            right -= label + 8f;
        }
        AvLay.Place(logo.rectTransform, right - 30f, 9f, 30f, 30f);
        escalation.Place(new AvSlot(right - 42f - escalation.PreferredWidth, 13f, escalation.PreferredWidth, 22f));
    }

    public void Refresh()
    {
        Player player = menu.localPlayer;
        Airbase at = menu.airbase;
        if (player == null || at == null || at.CurrentHQ == null) return;
        bool moved = AvText.Set(pilot, menu.playerName.text);
        rank.Set(menu.playerRank.text, AvState.Info);
        moved |= AvText.Set(faction, menu.factionName.text);
        moved |= AvText.Set(funds, UnitConverter.ValueReading(player.Allocation));
        airfield.Label = menu.airbaseName.text;
        logo.sprite = menu.factionLogo.sprite;

        MissionManager mission = NetworkSceneSingleton<MissionManager>.i;
        if (mission != null)
        {
            bool strategic = mission.currentEscalation >= mission.strategicThreshold, tactical = mission.currentEscalation >= mission.tacticalThreshold;
            escalation.Set(menu.escalationText.text, strategic ? AvState.Danger : tactical ? AvState.Caution : AvState.Inert);
        }
        AvTip.Set(escalation.Rect, MfdStrings.Hangar.WarheadsTip(at.GetWarheads(), at.CurrentHQ.GetWarheadStockpile()));
        AvTip.Set(logo.rectTransform, MfdStrings.Hangar.FactionTip(menu.factionName.text,
            UnitConverter.ValueReading(at.CurrentHQ.factionFunds), at.CurrentHQ.factionScore.ToString("F1")));
        donate.Interactable = menu.contributeButton != null && menu.contributeButton.interactable;
        moved |= rank.PreferredWidth + escalation.PreferredWidth != chips;
        moved |= Mathf.Abs(Mathf.Clamp(AvText.Width(funds) + 6f, 80f, 150f) - lastFundsW) > 1f;
        if (moved && width > 0f) PlaceTexts();
    }
}
