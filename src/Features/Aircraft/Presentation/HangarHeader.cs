using System.Collections.Generic;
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
    private const float AirfieldWidth = 420f, MinAirfieldWidth = 220f, ThemeBtnW = 32f, ThemePopupW = 212f;
    private static readonly AvThemeId[] ThemeOrder =
    {
        AvThemeId.Tactical, AvThemeId.Glass, AvThemeId.Steel, AvThemeId.FieldOps, AvThemeId.Ace,
        AvThemeId.Phosphor, AvThemeId.Amber, AvThemeId.NightOps, AvThemeId.Portal, AvThemeId.Custom,
    };

    private readonly AircraftSelectionMenu menu;
    private readonly RectTransform rect;
    private readonly Image fill, rule, accentRule, logo, leftSep, rightSep;
    private readonly AvFrame airfieldBezel;
    private readonly TMP_Text pilot, funds, faction;
    private readonly AvChip rank, escalation;
    private readonly AvControl previous, airfield, next, themeBtn, donate, classic;
    private readonly AvPopup themePopup;
    private readonly Transform themePopupNode;
    private float width, chips, lastFundsW, themeRightX;
    private Airbase lastAirbase;
    private float lastAllocation = -1f, lastFactionFunds = -1f, lastFactionScore = -1f, lastEsc = -1f;
    private int lastWarheads = -1, lastStockpile = -1;
    private bool lastDonateInteract, hasRefreshed;
    private string lastPilotName = "", lastRankText = "", lastFactionName = "", lastBaseName = "", lastEscText = "";

    public HangarHeader(HangarScreen screen, HangarConsole model, AircraftSelectionMenu menu, AvTicker ticker)
    {
        this.menu = menu;
        rect = AvLay.Child(screen.Root, "Header");
        fill = AvLay.Solid(rect, "Fill", Color.clear);
        fill.raycastTarget = true;
        AvSurfaceGradient.ApplyHeader(fill);
        rule = AvLay.Solid(rect, "Rule", Color.clear);
        rule.raycastTarget = false;
        accentRule = AvLay.Solid(rect, "AccentRule", Color.clear);
        accentRule.raycastTarget = false;
        leftSep = AvLay.Solid(rect, "LeftSep", Color.clear);
        leftSep.raycastTarget = false;
        rightSep = AvLay.Solid(rect, "RightSep", Color.clear);
        rightSep.raycastTarget = false;
        pilot = AvText.Make(rect, "Pilot", AvTextRole.Title);
        pilot.raycastTarget = false;
        AvText.Fit(pilot, false);
        rank = new AvChip(rect);
        funds = AvText.Make(rect, "Funds", AvTextRole.DataStrong);
        funds.raycastTarget = false;
        AvText.Fit(funds, false);

        airfieldBezel = AvFrame.Add(rect, "AirfieldBezel", default);
        airfieldBezel.Radius = 0f;
        airfieldBezel.Stroke = 1f;
        airfieldBezel.Shade = 0.055f;
        airfieldBezel.raycastTarget = false;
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
        themeBtn = screen.Control(rect, new AvControl.Spec("", OpenThemePicker, AvButtonStyle.Quiet, AvIcon.LayersSubtract));
        themeBtn.SetGlyphSize(16f);
        themePopup = new AvPopup(screen.Root, ThemePopupW);
        themePopupNode = screen.Root.Find("AvPopup");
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

    internal bool ClosePopups()
    {
        if (themePopupNode == null || !themePopupNode.gameObject.activeSelf) return false;
        themePopup.Close();
        return true;
    }

    private void OpenThemePicker()
    {
        if (ClosePopups()) return;
        AvThemeId current = AvStyleHost.Theme;
        var entries = new List<AvPopupEntry>(ThemeOrder.Length);
        for (int i = 0; i < ThemeOrder.Length; i++)
        {
            AvThemeId id = ThemeOrder[i];
            bool active = id == current;
            entries.Add(new AvPopupEntry(AvThemes.Names[(int)id], active ? MfdStrings.Hangar.ThemeActiveTag : null, selected: active));
        }
        float popupX = Mathf.Clamp(themeRightX - ThemePopupW, HangarScreen.Edge, Mathf.Max(HangarScreen.Edge, width - HangarScreen.Edge - ThemePopupW));
        themePopup.Show(new Rect(popupX, -(HangarScreen.Strip + 4f), ThemePopupW, entries.Count * 32f + 12f), entries,
            pick => { if ((uint)pick < (uint)ThemeOrder.Length) AvStyleHost.RequestTheme(ThemeOrder[pick]); });
    }

    private void Restyle()
    {
        float alpha = Mathf.Clamp(AvConsoleLook.Opacity, 0.45f, 0.98f);
        Color sunken = AvStyleHost.FuiColor("surface-sunken", AvTheme.SurfaceSunken);
        fill.color = AvStyleHost.FuiFill("header", AvTheme.SurfaceRaised).WithAlpha(alpha);
        rule.color = AvInk.Frame;
        accentRule.color = AvInk.Select.WithAlpha(.72f);
        leftSep.color = rightSep.color = AvInk.Hairline.WithAlpha(.65f);
        airfieldBezel.Paint(sunken.WithAlpha(Mathf.Clamp(AvConsoleLook.Opacity * 0.78f, 0.35f, 0.92f)), AvInk.Frame.WithAlpha(.70f));
        airfieldBezel.SetBracket(5f, AvInk.Select.WithAlpha(.50f));
        airfieldBezel.SetTopSpecular(AvInk.Ink.WithAlpha(.09f));
        AvTip.Set(themeBtn.Rect, MfdStrings.Hangar.ThemeTip(AvThemes.Names[(int)AvStyleHost.Theme]));
        pilot.color = AvInk.Ink;
        funds.color = AvInk.Select;
        faction.color = AvInk.Dim;
    }

    public void Place(float w)
    {
        width = w;
        AvLay.Place(rect, 0f, 0f, w, HangarScreen.Strip);
        AvLay.Fill(fill.rectTransform);
        AvLay.Place(rule.rectTransform, 0f, HangarScreen.Strip - 1f, w, 1f);
        AvLay.Place(accentRule.rectTransform, 0f, HangarScreen.Strip - 2f, Mathf.Min(180f, w * 0.14f), 2f);
        PlaceTexts();
    }

    private void PlaceTexts()
    {
        chips = rank.PreferredWidth + escalation.PreferredWidth;
        float classicW = Mathf.Clamp(classic.PreferredWidth + 10f, 76f, 136f);
        float donateW = Mathf.Clamp(donate.PreferredWidth + 12f, 96f, 168f);
        float classicX = width - 8f - classicW;
        float donateX = classicX - 6f - donateW;
        float themeX = donateX - 6f - ThemeBtnW;
        themeRightX = themeX + ThemeBtnW;
        AvLay.Place(classic.Rect, classicX, 8f, classicW, 32f);
        AvLay.Place(donate.Rect, donateX, 8f, donateW, 32f);
        AvLay.Place(themeBtn.Rect, themeX, 8f, ThemeBtnW, 32f);

        float name = Mathf.Min(220f, AvText.Width(pilot) + 2f), chip = rank.PreferredWidth;
        lastFundsW = Mathf.Clamp(AvText.Width(funds) + 6f, 80f, 150f);
        AvLay.Place(pilot, 16f, 0f, name, HangarScreen.Strip);
        rank.Place(new AvSlot(26f + name, 13f, chip, 22f));
        AvLay.Place(funds, 38f + name + chip, 0f, lastFundsW, HangarScreen.Strip);

        float leftEnd = 48f + name + chip + lastFundsW;
        AvLay.Place(leftSep.rectTransform, leftEnd - 6f, 11f, 1f, HangarScreen.Strip - 22f);
        float rightControls = themeX - 10f;
        AvLay.Place(rightSep.rectTransform, themeX - 5f, 11f, 1f, HangarScreen.Strip - 22f);
        float maxCenterW = Mathf.Max(MinAirfieldWidth, rightControls - leftEnd - escalation.PreferredWidth - 52f);
        float centerW = Mathf.Clamp(AirfieldWidth, MinAirfieldWidth, maxCenterW);
        float centerLeft = Mathf.Clamp((width - centerW) * .5f, leftEnd, Mathf.Max(leftEnd, rightControls - escalation.PreferredWidth - 48f - centerW));
        AvLay.Place(airfieldBezel.rectTransform, centerLeft - 4f, 7f, centerW + 8f, 34f);
        AvLay.Place(previous.Rect, centerLeft, 8f, 36f, 32f);
        AvLay.Place(airfield.Rect, centerLeft + 40f, 8f, centerW - 80f, 32f);
        AvLay.Place(next.Rect, centerLeft + centerW - 36f, 8f, 36f, 32f);

        // From the donate button leftwards: the faction, its logo, the escalation. A narrow screen drops the faction's name.
        float right = rightControls, room = right - (centerLeft + centerW) - escalation.PreferredWidth - 56f;
        float label = Mathf.Min(AvText.Width(faction) + 2f, Mathf.Max(0f, room));
        AvLay.Show(faction, label > 60f);
        if (label > 60f)
        {
            AvLay.Place(faction, right - label, 0f, label, HangarScreen.Strip);
            right -= label + 10f;
        }
        AvLay.Place(logo.rectTransform, right - 30f, 9f, 30f, 30f);
        escalation.Place(new AvSlot(right - 46f - escalation.PreferredWidth, 13f, escalation.PreferredWidth, 22f));
    }

    public void Refresh()
    {
        Player player = menu.localPlayer;
        Airbase at = menu.airbase;
        if (player == null || at == null || at.CurrentHQ == null) return;
        bool moved = false;
        string pName = menu.playerName.text;
        string rText = menu.playerRank.text;
        string fName = menu.factionName.text;
        string bName = menu.airbaseName.text;
        float alloc = player.Allocation;
        if (!hasRefreshed || pName != lastPilotName) { lastPilotName = pName; moved |= AvText.Set(pilot, pName); }
        if (!hasRefreshed || rText != lastRankText) { lastRankText = rText; rank.Set(rText, AvState.Info); }
        if (!hasRefreshed || fName != lastFactionName) { lastFactionName = fName; moved |= AvText.Set(faction, fName); }
        if (!hasRefreshed || !Mathf.Approximately(alloc, lastAllocation))
        {
            lastAllocation = alloc;
            moved |= AvText.Set(funds, UnitConverter.ValueReading(alloc));
        }
        if (!hasRefreshed || bName != lastBaseName) { lastBaseName = bName; airfield.Label = bName; }
        if (logo.sprite != menu.factionLogo.sprite) logo.sprite = menu.factionLogo.sprite;

        MissionManager mission = NetworkSceneSingleton<MissionManager>.i;
        if (mission != null)
        {
            float esc = mission.currentEscalation;
            string escText = menu.escalationText.text;
            if (!hasRefreshed || !Mathf.Approximately(esc, lastEsc) || escText != lastEscText)
            {
                lastEsc = esc;
                lastEscText = escText;
                bool strategic = esc >= mission.strategicThreshold, tactical = esc >= mission.tacticalThreshold;
                escalation.Set(escText, strategic ? AvState.Danger : tactical ? AvState.Caution : AvState.Inert);
            }
        }
        int warheads = at.GetWarheads();
        int stockpile = at.CurrentHQ.GetWarheadStockpile();
        if (!hasRefreshed || at != lastAirbase || warheads != lastWarheads || stockpile != lastStockpile)
        {
            lastAirbase = at;
            lastWarheads = warheads;
            lastStockpile = stockpile;
            AvTip.Set(escalation.Rect, MfdStrings.Hangar.WarheadsTip(warheads, stockpile));
        }
        float fFunds = at.CurrentHQ.factionFunds;
        float fScore = at.CurrentHQ.factionScore;
        if (!hasRefreshed || fName != lastFactionName || !Mathf.Approximately(fFunds, lastFactionFunds) || !Mathf.Approximately(fScore, lastFactionScore))
        {
            lastFactionFunds = fFunds;
            lastFactionScore = fScore;
            AvTip.Set(logo.rectTransform, MfdStrings.Hangar.FactionTip(fName,
                UnitConverter.ValueReading(fFunds), fScore.ToString("F1")));
        }
        bool canDonate = menu.contributeButton != null && menu.contributeButton.interactable;
        if (!hasRefreshed || canDonate != lastDonateInteract)
        {
            lastDonateInteract = canDonate;
            donate.Interactable = canDonate;
        }
        hasRefreshed = true;
        moved |= rank.PreferredWidth + escalation.PreferredWidth != chips;
        moved |= Mathf.Abs(Mathf.Clamp(AvText.Width(funds) + 6f, 80f, 150f) - lastFundsW) > 1f;
        if (moved && width > 0f) PlaceTexts();
    }
}
