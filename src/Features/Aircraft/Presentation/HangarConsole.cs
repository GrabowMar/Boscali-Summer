using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using NuclearOption.MissionEditorScripts.Buttons;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Avionics rebuild of the native aircraft selection / loadout menu, the same hijack as the MFD rebuilds: the native
// menu keeps running underneath, faded out and click-through, and every control here reads native state and calls
// the native method its own button would, so cost, rank, warhead and multiplayer rules stay the game's.
// Laid out like the native screen so the airframe stays in view (user ruling 2026-12-07): HANGAR (pilot, airbase,
// airframe tiles, requisition) top centre, FACTION top right, STORES / TUNING along the bottom with the hardpoint row
// and weapon card, SORTIE readouts and FLY bottom right.
internal sealed partial class HangarConsole : MonoBehaviour
{
    private const float Margin = 16f, FactionHeight = 252f;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    internal static ConfigEntry<bool> Enabled;
    private static HangarConsole live;

    private AircraftSelectionMenu menu;
    private RectTransform overlay;
    private AvConsole hangar, factionPanel, sms, sortie;
    private CanvasGroup mute;
    private bool addedMute, wasInteractable, wasBlocking;
    private float wasAlpha;
    private readonly List<(CanvasGroup Group, bool Added, bool Ignored)> kept = new List<(CanvasGroup, bool, bool)>(2);

    private AvStatRow pilot, faction, costs, weights;
    private AvStepper airbase, fuel;
    private AvSection airframesHead;
    private AirframeTiles airframes;
    private AvNote reserve;
    private AvButtons acquire, donate, launch;
    private AvRow escalation;
    private string factionTitle;

    public static void Attach(AircraftSelectionMenu menu)
    {
        if (menu == null || Enabled == null || !Enabled.Value || Application.isBatchMode) return;
        if (!(menu.transform.parent is RectTransform) || menu.GetComponent<HangarConsole>() != null) return;
        menu.gameObject.AddComponent<HangarConsole>().Bind(menu);
    }

    // Every preview gets the fitted parts, console or not, so the native T/W readout shows them too.
    public static void OnPreviewSpawned(AircraftSelectionMenu menu)
    {
        if (menu == null || menu.previewAircraft == null) return;
        TuningReadout fitted = Fit(menu.previewAircraft);
        if (live != null && live.menu == menu) live.readout = fitted;
    }

    internal static void CloseAll()
    {
        if (live == null) return;
        live.Unmute();
        Destroy(live);
    }

    private static TuningReadout Fit(Aircraft preview) =>
        AircraftTuning.Apply(preview, AircraftTuning.Allowed ? AircraftTuning.Equipped(preview.definition) : Array.Empty<string>());

    private void Bind(AircraftSelectionMenu owner)
    {
        menu = owner;
        live = this;
        try
        {
            Build((RectTransform)menu.transform.parent);
            Mute();
            if (menu.previewAircraft != null) readout = Fit(menu.previewAircraft);
            Refresh();
        }
        catch (Exception e)
        {
            ModLog.WarnOnce("Hangar.Attach", e);
            Unmute();
            Destroy(this);
        }
    }

    private void OnDestroy()
    {
        if (live == this) live = null;
        if (overlay != null) Destroy(overlay.gameObject);
    }

    private void Mute()
    {
        mute = menu.GetComponent<CanvasGroup>();
        addedMute = mute == null;
        if (addedMute) mute = menu.gameObject.AddComponent<CanvasGroup>();
        wasAlpha = mute.alpha; wasInteractable = mute.interactable; wasBlocking = mute.blocksRaycasts;
        mute.alpha = 0f; mute.interactable = false; mute.blocksRaycasts = false;
        // The DONATE dialog and the no-free-hangar notice stay native, drawn over the consoles.
        Keep(menu.contributePanel);
        Keep(menu.noHangarsPanel);
    }

    private void Keep(GameObject dialog)
    {
        if (dialog == null) return;
        CanvasGroup group = dialog.GetComponent<CanvasGroup>();
        bool added = group == null;
        if (added) group = dialog.AddComponent<CanvasGroup>();
        kept.Add((group, added, group.ignoreParentGroups));
        group.ignoreParentGroups = true;
    }

    private void Unmute()
    {
        if (mute != null)
        {
            mute.alpha = wasAlpha; mute.interactable = wasInteractable; mute.blocksRaycasts = wasBlocking;
            if (addedMute) Destroy(mute);
        }
        mute = null;
        foreach ((CanvasGroup group, bool added, bool ignored) in kept)
        {
            if (group == null) continue;
            group.ignoreParentGroups = ignored;
            if (added) Destroy(group);
        }
        kept.Clear();
    }

    private void Build(RectTransform host)
    {
        overlay = AvLay.Child(host, "BS_HangarConsole");
        AvLay.Fill(overlay);
        overlay.SetSiblingIndex(menu.transform.GetSiblingIndex()); // under the menu, so its native dialogs draw on top
        float w = overlay.rect.width, h = overlay.rect.height;
        if (w < 640f || h < 480f) throw new InvalidOperationException("gameplay canvas " + w + "x" + h + " is too small");

        // shortcut: sized once from the canvas when the menu opens; re-layout on resize if a resolution change mid-menu clips them
        float head = Mathf.Clamp(w * 0.34f, 560f, 680f), side = Mathf.Clamp(w * 0.2f, 300f, 380f);
        float top = Mathf.Clamp(h * 0.35f, 330f, 380f), bottom = Mathf.Clamp(h * 0.27f, 250f, 300f);
        float headX = Mathf.Max(Margin, Mathf.Min((w - head) * 0.5f, w - 2f * Margin - side - head));
        hangar = AvConsole.Build(overlay, "HGR", "HANGAR", 1, head, top);
        AvLay.Place(hangar.Root, headX, Margin, head, top);
        factionPanel = AvConsole.Build(overlay, "FCT", "FACTION", 1, side, FactionHeight);
        AvLay.Place(factionPanel.Root, w - Margin - side, Margin, side, FactionHeight);
        float stores = w - side - 3f * Margin;
        sms = AvConsole.Build(overlay, "SMS", "STORES MANAGEMENT", 2, stores, bottom);
        AvLay.Place(sms.Root, Margin, h - Margin - bottom, stores, bottom);
        sortie = AvConsole.Build(overlay, "SRT", "SORTIE", 1, side, bottom);
        AvLay.Place(sortie.Root, w - Margin - side, h - Margin - bottom, side, bottom);

        BuildHangar(hangar.Page(0));
        BuildFaction(factionPanel.Page(0));
        BuildStores();
        BuildSortie(sortie.Page(0));
        hangar.Finish(); factionPanel.Finish(); sms.Finish(); sortie.Finish();

        hangar.Ticker.Add(-1, AvTickRate.Slow, Tick);
        sortie.Ticker.Add(-1, AvTickRate.Fast, TickSortie);
    }

    private void Tick()
    {
        if (Enabled == null || !Enabled.Value) { Unmute(); Destroy(this); return; }
        Refresh();
    }

    private void TickSortie()
    {
        try { RefreshSortie(); }
        catch (Exception e) { ModLog.WarnOnce("Hangar.Sortie", e); }
    }

    private void Refresh()
    {
        try
        {
            RefreshHangar();
            RefreshFaction();
            RefreshStores();
            RefreshTuning();
            RefreshSortie();
        }
        catch (Exception e)
        {
            ModLog.WarnOnce("Hangar.Refresh", e);
            hangar.Footer.Set("NATIVE ADAPTER ERROR — " + e.GetType().Name, AvState.Danger);
        }
    }

    // Runs a native action the way its own button would, then shows the result.
    private void Act(Action action, bool refresh = true)
    {
        AvPopup.CloseAny();
        try { action(); }
        catch (Exception e) { ModLog.WarnOnce("Hangar.Action", e); }
        if (refresh) Refresh();
    }

    private void BuildHangar(AvFlow page)
    {
        AircraftInventoryMenu inv = menu.aircraftInventoryMenu;
        pilot = AvStatRow.AddTo(page, "PILOT", "RANK", "FUNDS");
        airbase = page.Add(new AvStepper(page.Content, "AIRBASE", () => Text(menu.airbaseName),
            () => Act(menu.GoToPreviousAirbase), () => Act(menu.GoToNextAirbase)) { ValueMax = 300f });
        airbase.Minus.Help = "Previous friendly airbase.";
        airbase.Plus.Help = "Next friendly airbase.";

        airframesHead = page.Section(AvIcon.Plane, "AIRFRAMES");
        airframes = page.Add(new AirframeTiles(page.Content, PickAirframe));
        acquire = page.Buttons(
            new AvControl.Spec("REQUISITION", () => Act(inv.RequestAirframe), AvButtonStyle.Default, AvIcon.Clipboard),
            new AvControl.Spec("PURCHASE", () => Act(inv.BuyAirframe), AvButtonStyle.Default, AvIcon.Coins),
            new AvControl.Spec("SELL", () => Act(inv.SellAirframe), AvButtonStyle.Quiet, AvIcon.ArrowBackUp));
        reserve = page.Add(new AvNote(page.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });
        hangar.Orders(0, "Pick an airframe; requisition or buy one if your hangar has none. Fit its stores below, then FLY.");
    }

    private void BuildFaction(AvFlow page)
    {
        escalation = page.Add(new AvRow(page.Content));
        faction = AvStatRow.AddTo(page, "FUNDS", "SCORE", "WARHEADS", "AT BASE");
        faction.SetHelp(3, "Warheads stored at this airbase; nuclear stores need them once escalation is tactical.");
        donate = page.Buttons(new AvControl.Spec("DONATE TO FACTION", () => Act(ToggleDonate), AvButtonStyle.Default, AvIcon.Coins));
        donate.Controls[0].Help = "Give part of your funds to the faction (opens the game's donation dialog).";
        factionPanel.Orders(0, "Your faction's war chest and escalation; donate to share your funds.");
    }

    private void BuildSortie(AvFlow page)
    {
        costs = AvStatRow.AddTo(page, "VALUE", "PAYLOAD", "RCS");
        costs.SetHelp(0, "What the loadout costs from your funds.");
        costs.SetHelp(2, "Radar cross-section with the current stores.");
        weights = AvStatRow.AddTo(page, "GROSS", "T/W");
        weights.SetHelp(0, "Take-off weight against the airframe's maximum; the bar turns amber past it.");
        weights.SetHelp(1, "Thrust (or power) to weight at this fuel and loadout, with fitted parts.");
        fuel = page.Add(new AvStepper(page.Content, "FUEL LOAD", FuelText, () => StepFuel(-0.1f), () => StepFuel(0.1f)));
        launch = page.Buttons(
            new AvControl.Spec("BACK TO MAP", () => Act(menu.ReturnToMap, false), AvButtonStyle.Quiet, AvIcon.ArrowBackUp),
            new AvControl.Spec("FLY", () => Act(menu.FlyAircraft, false), AvButtonStyle.Primary, AvIcon.Plane));
    }

    private void PickAirframe(int index)
    {
        AircraftInventoryMenu inv = menu.aircraftInventoryMenu;
        List<AircraftSelectionButton> list = inv.listAircraftButtons;
        if (index < 0 || index >= list.Count || list[index] == null) return;
        AircraftDefinition type = list[index].definition;
        Act(() => inv.SetSelectedType(type));
    }

    private void ToggleDonate()
    {
        GameObject panel = menu.contributePanel;
        if (panel != null) panel.SetActive(!panel.activeSelf);
    }

    private void RefreshHangar()
    {
        AircraftInventoryMenu inv = menu.aircraftInventoryMenu;
        pilot.Set(0, Text(menu.playerName));
        pilot.Set(1, Text(menu.playerRank).Replace("Rank ", ""));
        pilot.Set(2, Text(menu.playerAllocation));
        airbase.Refresh();

        List<AircraftSelectionButton> list = inv.listAircraftButtons;
        int here = 0, selected = -1;
        airframes.SetCount(list.Count);
        for (int i = 0; i < list.Count; i++)
        {
            AircraftSelectionButton b = list[i];
            if (b == null || b.definition == null)
            {
                airframes.Bind(i, null, "", "", "", AvState.Inert, "");
                continue;
            }
            if (menu.CanFlyAircraft(b.definition)) here++;
            if (b.definition == inv.selectedType) selected = i;
            int stock = menu.localPlayer.HQ != null ? menu.localPlayer.HQ.GetUnitSupply(b.definition) : 0;
            string owned = Owned(b);
            airframes.Bind(i, b.definition.mapIcon, b.definition.code, owned == "-" ? "" : owned,
                stock > 0 ? stock.ToString(Inv) : "", AirframeState(b), AirframeHelp(b));
        }
        airframes.Selected = selected;
        AircraftDefinition type = inv.selectedType;
        airframesHead.SetCaption((type != null ? type.unitName.ToUpperInvariant() + " · " : "") + here + " AT THIS AIRBASE");
        Mirror(acquire.Controls[0], inv.requestButton, inv.requestLabel, inv.requestButtonHoverText);
        Mirror(acquire.Controls[1], inv.buyButton, inv.buyLabel, inv.buyButtonHoverText);
        Mirror(acquire.Controls[2], inv.sellButton, inv.sellLabel, inv.sellButtonHoverText);
        reserve.Set(inv.reserveNotice != null && inv.reserveNotice.activeSelf ? Text(inv.reserveNoticeText) : "", AvState.Caution);
    }

    private void RefreshFaction()
    {
        string name = Text(menu.factionName).ToUpperInvariant();
        if (name != factionTitle)
        {
            factionTitle = name;
            factionPanel.SetTitle(name.Length > 0 ? name : "FACTION");
        }
        faction.Set(0, Text(menu.factionFunds));
        faction.Set(1, Text(menu.factionScore));
        faction.Set(2, Text(menu.warheads));
        bool atBase = menu.warheadsAtAirbasePanel != null && menu.warheadsAtAirbasePanel.activeSelf;
        faction.Set(3, atBase ? Text(menu.warheadsAtAirbase).Replace("x", "").Trim() : "—");
        string level = Text(menu.escalationText).ToUpperInvariant();
        escalation.Set("ESCALATION", level, "", level.Contains("STRATEGIC") ? AvState.Danger
            : level.Contains("TACTICAL") ? AvState.Caution : AvState.Ready);
        donate.Controls[0].Interactable = menu.contributeButton != null && menu.contributeButton.interactable;
        donate.Controls[0].Latched = menu.contributePanel != null && menu.contributePanel.activeSelf;
    }

    private void RefreshSortie()
    {
        costs.Set(0, Text(menu.loadoutValue), null, menu.loadoutUnaffordable.enabled ? AvState.Danger : AvState.Ready);
        costs.Set(1, Text(menu.loadoutWeight));
        costs.Set(2, Text(menu.RCS));
        // The native "gross / max" pair, as a value over its limit with a bar, like a bullet graph.
        string gross = Text(menu.grossWeight);
        int cut = gross.IndexOf(" / ", StringComparison.Ordinal);
        AircraftDefinition type = menu.selectedType;
        float max = type != null && type.aircraftInfo != null ? type.aircraftInfo.maxWeight : 0f;
        weights.Set(0, cut > 0 ? gross.Substring(0, cut) : gross, cut > 0 ? "OF " + gross.Substring(cut + 3) : null,
            menu.overWeight.enabled ? AvState.Caution : AvState.Ready, max > 0f ? Mathf.Clamp01(menu.cachedGrossWeight / max) : -1f);
        weights.SetKey(1, Text(menu.TWRLabel).ToUpperInvariant());
        weights.Set(1, Text(menu.TWR));
        fuel.Refresh();
        launch.Controls[1].Interactable = menu.flyButton.interactable;
        (string status, AvState state) = Status();
        sortie.Footer.Set(status, state);
    }

    // Why FLY is (not) live, in words: the native screen only tints icons.
    private (string, AvState) Status()
    {
        AircraftDefinition type = menu.selectedType;
        if (menu.previewAircraft == null || type == null) return ("NO AIRFRAME AVAILABLE AT THIS AIRBASE", AvState.Caution);
        if (!menu.localPlayer.OwnsAirframe(type, true)) return ("NOT IN YOUR HANGAR — REQUISITION OR PURCHASE IT", AvState.Caution);
        if (menu.loadoutUnaffordable.enabled) return ("LOADOUT COSTS MORE THAN YOUR FUNDS", AvState.Danger);
        if (menu.insufficientWarheads.enabled) return ("NOT ENOUGH WARHEADS AT THIS AIRBASE", AvState.Danger);
        if (menu.overWeight.enabled) return ("OVER MAXIMUM TAKE-OFF WEIGHT — FLYABLE BUT SLUGGISH", AvState.Caution);
        return ("READY — " + type.unitName.ToUpperInvariant(), AvState.Ready);
    }

    private string Owned(AircraftSelectionButton b)
    {
        if (menu.localPlayer.PossessesReservedAirframe(b.definition)) return "R";
        int n = menu.localPlayer.OwnedAirframeTypeCount(b.definition, true);
        return n > 0 ? n.ToString(Inv) : "-";
    }

    private AvState AirframeState(AircraftSelectionButton b)
    {
        bool owned = menu.localPlayer.OwnsAirframe(b.definition, true), here = menu.CanFlyAircraft(b.definition);
        return owned && here ? AvState.Ready : owned ? AvState.Caution : here ? AvState.Info : AvState.Inert;
    }

    private string AirframeHelp(AircraftSelectionButton b)
    {
        AircraftDefinition d = b.definition;
        string text = d.unitName + ": rank " + d.aircraftParameters.rankRequired.ToString(Inv) + ", " +
                      UnitConverter.ValueReading(d.value) + ", you own " + Owned(b) + ", faction stock " +
                      (menu.localPlayer.HQ != null ? menu.localPlayer.HQ.GetUnitSupply(d).ToString(Inv) : "—") + ".";
        if (!menu.CanFlyAircraft(d)) text += " Not available at this airbase.";
        return string.IsNullOrEmpty(d.description) ? text : text + "\n" + d.description;
    }

    private static void Mirror(AvControl control, Button button, TMP_Text label, ShowHoverText hover)
    {
        string text = Text(label).Replace("\n", " ").Replace("  ", " ").ToUpperInvariant();
        if (text.Length > 0) control.Label = text;
        control.Interactable = button != null && button.interactable;
        string tip = hover != null ? hover.showText : null;
        if (!string.IsNullOrEmpty(tip) && control.Help != tip) control.Help = tip;
    }

    private static string Text(TMP_Text t) => t != null ? t.text ?? "" : "";
}
