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
    private const float AirfieldWidth = 420f;

    private readonly AircraftSelectionMenu menu;
    private readonly RectTransform rect;
    private readonly Image fill, rule, logo;
    private readonly TMP_Text pilot, funds, faction;
    private readonly AvChip rank, escalation;
    private readonly AvControl previous, airfield, next, donate, classic;
    private float width, chips;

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

        previous = screen.Control(rect, new AvControl.Spec("", () => model.StepAirfield(-1), AvButtonStyle.Quiet, AvIcon.ChevronLeft));
        airfield = screen.Control(rect, new AvControl.Spec("Airfield", () => screen.Open("airfield"), AvButtonStyle.Quiet, AvIcon.Runway));
        next = screen.Control(rect, new AvControl.Spec("", () => model.StepAirfield(1), AvButtonStyle.Quiet, AvIcon.ChevronRight));
        airfield.SetLabelRole(AvTextRole.Title);
        AvTip.Set(previous.Rect, "Previous airfield with aircraft");
        AvTip.Set(next.Rect, "Next airfield with aircraft");
        AvTip.Set(airfield.Rect, "Pick an airfield on the map");

        escalation = new AvChip(rect);
        logo = AvLay.Solid(rect, "Faction logo", Color.white);
        logo.preserveAspect = true;
        faction = AvText.Make(rect, "Faction", AvTextRole.Head);
        AvText.Fit(faction, false);
        donate = screen.Control(rect, new AvControl.Spec("Donate", () => HangarConsole.Press(menu.contributeButton), AvButtonStyle.Quiet, AvIcon.Coins));
        AvTip.Set(donate.Rect, "Give funds, aircraft or vehicles to your faction");
        classic = screen.Control(rect, new AvControl.Spec("Classic", () => model.SetClassic(true), AvButtonStyle.Quiet));
        AvTip.Set(classic.Rect, "Show the game's own menu this time");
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
        float left = (w - AirfieldWidth) * .5f;
        AvLay.Place(previous.Rect, left, 6f, 36f, 36f);
        AvLay.Place(airfield.Rect, left + 40f, 6f, AirfieldWidth - 80f, 36f);
        AvLay.Place(next.Rect, left + AirfieldWidth - 36f, 6f, 36f, 36f);
        AvLay.Place(classic.Rect, w - 84f, 8f, 76f, 32f);
        AvLay.Place(donate.Rect, w - 184f, 8f, 96f, 32f);
        PlaceTexts();
    }

    private void PlaceTexts()
    {
        chips = rank.PreferredWidth + escalation.PreferredWidth;
        float name = Mathf.Min(220f, AvText.Width(pilot) + 2f), chip = rank.PreferredWidth;
        AvLay.Place(pilot, 16f, 0f, name, HangarScreen.Strip);
        rank.Place(new AvSlot(26f + name, 13f, chip, 22f));
        AvLay.Place(funds, 38f + name + chip, 0f, 130f, HangarScreen.Strip);

        // From the donate button leftwards: the faction, its logo, the escalation. A narrow screen drops the faction's name.
        float right = width - 194f, room = right - (width + AirfieldWidth) * .5f - escalation.PreferredWidth - 64f;
        float label = Mathf.Min(AvText.Width(faction) + 2f, room);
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
        AvText.Set(funds, UnitConverter.ValueReading(player.Allocation));
        airfield.Label = menu.airbaseName.text;
        logo.sprite = menu.factionLogo.sprite;

        MissionManager mission = NetworkSceneSingleton<MissionManager>.i;
        if (mission != null)
        {
            bool strategic = mission.currentEscalation >= mission.strategicThreshold, tactical = mission.currentEscalation >= mission.tacticalThreshold;
            escalation.Set(menu.escalationText.text, strategic ? AvState.Danger : tactical ? AvState.Caution : AvState.Inert);
        }
        AvTip.Set(escalation.Rect, "Warheads: " + at.GetWarheads() + " here, " + at.CurrentHQ.GetWarheadStockpile() + " in the faction's stockpile");
        AvTip.Set(logo.rectTransform, menu.factionName.text + "\nFunds " + UnitConverter.ValueReading(at.CurrentHQ.factionFunds) +
            "\nScore " + at.CurrentHQ.factionScore.ToString("F1"));
        donate.Interactable = menu.contributeButton != null && menu.contributeButton.interactable;
        moved |= rank.PreferredWidth + escalation.PreferredWidth != chips;
        if (moved && width > 0f) PlaceTexts();
    }
}
