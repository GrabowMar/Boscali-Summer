using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

// STORES page drives the native WeaponSelector dropdowns; TUNING page fits the Ace Combat style parts.
internal sealed partial class HangarConsole
{

    private const int PopupRows = 16; // longer lists page, so a store list never covers the whole screen
    private static readonly Vector3[] corners = new Vector3[4];

    // Strip cell i + 1 drives stations[i]; cell 0 is the livery.
    private readonly List<WeaponSelector> stations = new List<WeaponSelector>(16);
    private readonly List<TuningPart> parts = new List<TuningPart>(8); // TUNING strip cell i
    private readonly List<AvPopupEntry> entries = new List<AvPopupEntry>(24);
    private AvPopup popup;
    private AvSegmented grozaRole;
    private AvButtons grozaBay, grozaKit;
    private MegaplanePresets.MegaplanePresetStrip groza;
    private Aircraft grozaFor;
    private CellStrip strip, partStrip;
    private AvSection storeHead;
    private AvStatRow storeData;
    private AvNote storeNote;
    private AvAlert tuningOff;
    private bool tuningOffShown;
    private AvStatRow effect; // cell 0 is the parts budget, the rest what the fitted parts do to this airframe
    private TuningReadout readout;
    private AircraftDefinition storeFor;

    private void BuildStores()
    {
        AvTabBar tabs = sms.Tabs((AvIcon.Bomb, "STORES"), (AvIcon.AdjustmentsHorizontal, "TUNING"));
        TabHelp.Apply(tabs, "Weapon stations, livery and fuel.", "Aircraft parts within a point budget, Ace Combat style.");
        BuildStoresPage(sms.Page(0));
        BuildTuningPage(sms.Page(1));
        sms.PageChanged += _ => AvPopup.CloseAny();
    }

    private void BuildStoresPage(AvFlow page)
    {
        // The hardpoint row sits low on the screen, so its lists open over the whole overlay rather than inside the page.
        popup = new AvPopup(overlay, page.Width);
        grozaRole = page.Add(new AvSegmented(page.Content, "GROZA ROLE", new[] { "CARGO", "CARRIER", "DESTROYER" },
            () => groza != null ? (int)groza.Role : -1,
            i => Act(() => { if (groza != null) groza.SelectRole((MegaplaneRole)i, true); })));
        grozaBay = page.Buttons(new AvControl.Spec("BAY", () => Act(() => { if (groza != null) groza.CycleRoleBayOption(); }),
            AvButtonStyle.Default, AvIcon.Refresh));
        grozaKit = page.Buttons(new AvControl.Spec("FIGHTER FIT", () => Act(() => { if (groza != null) groza.CycleFighterKit(); }),
            AvButtonStyle.Default, AvIcon.Refresh));

        strip = page.Add(new CellStrip(page.Content, "HardpointStrip", OpenCell, true, 150f));
        storeHead = page.Section(AvIcon.Bomb, "STORE");
        storeData = AvStatRow.AddTo(page, "SEEKER", "RANGE", "AP", "HE", "RCS", "COST");
        storeNote = page.Add(new AvNote(page.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });
        sms.Orders(0, "Click a station to pick its store; paired stations load both sides until you split them.");
    }

    private void BuildTuningPage(AvFlow page)
    {
        tuningOff = page.Add(new AvAlert(page.Content));
        parts.AddRange(TuningCatalog.Parts);
        partStrip = page.Add(new CellStrip(page.Content, "PartStrip", i => TogglePart(parts[i]), false, 220f));
        // Budget and effects share one row so the page fits the short bottom panel without scrolling.
        effect = AvStatRow.AddTo(page, "BUDGET", "POWER", "THRUST", "REHEAT", "FUEL BURN", "G-LIMIT", "ROLL RATE", "FUEL");
        effect.SetHelp(0, "Every airframe gets " + TuningCatalog.Budget + " points; each part costs 1-3.");
        page.Buttons(new AvControl.Spec("STRIP ALL PARTS", () => Act(StripParts), AvButtonStyle.Quiet, AvIcon.Eraser));
        sms.Orders(1, "Fit parts within the budget; every part lists its trade-off. Parts are saved per airframe and fitted when you spawn.");
    }

    private void RefreshStores()
    {
        LoadoutSelector loadout = menu.loadoutSelector;
        Aircraft preview = menu.previewAircraft;
        if (preview != grozaFor)
        {
            grozaFor = preview;
            groza = preview != null && MegaplaneTemplate.Is(preview) ? MegaplanePresets.StripOf(loadout) : null;
        }
        bool isGroza = groza != null;
        MegaplaneRole role = isGroza ? groza.Role : MegaplaneRole.Cargo;
        grozaRole.SetShown(isGroza);
        if (isGroza) grozaRole.Refresh();
        bool bay = isGroza && (role == MegaplaneRole.Carrier || role == MegaplaneRole.Destroyer);
        grozaBay.SetShown(bay);
        if (bay) grozaBay.Controls[0].Label = groza.FormatBayCaption();
        bool kit = isGroza && role == MegaplaneRole.Carrier;
        grozaKit.SetShown(kit);
        if (kit) grozaKit.Controls[0].Label = "FIGHTER FIT: " + MegaplanePresets.FighterKitLabel(MegaplanePresets.CurrentFighterKit);

        // Only selectors the game shows: a paired station hides its partner, the Groza strip parks fixed ones.
        List<WeaponSelector> all = loadout != null ? loadout.weaponSelectors : null;
        stations.Clear();
        int fitted = 0;
        for (int i = 0; all != null && i < all.Count; i++)
            if (all[i] != null && all[i].gameObject.activeInHierarchy) stations.Add(all[i]);
        strip.SetCount(stations.Count + 1);

        TMP_Dropdown liveries = loadout != null ? loadout.liveryDropdown : null;
        int count = liveries != null ? liveries.options.Count : 0;
        strip.Bind(0, "LIVERY", count > 0 ? liveries.options[Mathf.Clamp(liveries.value, 0, count - 1)].text : "STANDARD",
            AvState.Info, count > 1, count > 1 ? "Pick the paint scheme." : "This airframe has one livery here.");
        for (int i = 0; i < stations.Count; i++)
        {
            WeaponSelector ws = stations[i];
            bool blocked = !ws.dropdown.interactable;
            WeaponMount mount = blocked ? null : ws.GetValue();
            if (mount != null) fitted++;
            string name = ws.hardpointSet == null ? Text(ws.hardpointName)
                : ws.forceSymmetry ? ws.hardpointSet.SymmetryName : ws.hardpointSet.name;
            strip.Bind(i + 1, (name ?? "").ToUpperInvariant(),
                blocked ? "Blocked by an adjacent store" : mount != null ? mount.mountName : "Empty",
                blocked ? AvState.Caution : mount != null ? AvState.Ready : AvState.Inert, !blocked,
                blocked ? "A store on a neighbouring station takes this one's space; change that store to free it."
                    : "Pick the store for " + (name ?? "this station") + ".");
        }
        if (strip.Focus > stations.Count) strip.Focus = -1;
        // The weapon card starts on the first loaded station, as the native card does once you hover one.
        AircraftDefinition shownType = preview != null ? preview.definition : null;
        if (shownType != storeFor)
        {
            storeFor = shownType;
            strip.Focus = -1;
            for (int i = 0; i < stations.Count && strip.Focus < 0; i++)
            {
                WeaponMount mount = stations[i].dropdown.interactable ? stations[i].GetValue() : null;
                if (mount == null) continue;
                strip.Focus = i + 1;
                ShowStore(mount);
            }
            if (strip.Focus < 0) ShowStore(null); // nothing loaded: the native card falls back to the airframe's description
        }
        storeHead.SetCaption(fitted + " / " + stations.Count + " STATIONS LOADED");

        bool info = menu.weaponInfoArea != null && menu.weaponInfoArea.activeSelf;
        storeData.SetShown(info);
        storeNote.Set(info ? Text(menu.info) : "");
        if (info)
        {
            storeData.Set(0, Text(menu.weaponSeeker).ToUpperInvariant());
            storeData.Set(1, After(menu.weaponRange));
            storeData.Set(2, After(menu.weaponAP));
            storeData.Set(3, After(menu.weaponHE));
            string rcs = Text(menu.weaponRCS);
            storeData.SetKey(4, rcs.StartsWith("M:", StringComparison.Ordinal) ? "MASS" : "RCS"); // unguided stores show mass there
            storeData.Set(4, After(menu.weaponRCS));
            storeData.Set(5, After(menu.weaponCost));
        }
    }

    private void OpenCell(int cell)
    {
        if (cell == 0) { OpenLivery(); return; }
        if (cell - 1 >= stations.Count) return;
        WeaponSelector ws = stations[cell - 1];
        if (ws == null || !ws.dropdown.interactable) return;
        strip.Focus = cell;
        TMP_Dropdown dropdown = ws.dropdown;
        int count = Mathf.Min(dropdown.options.Count, ws.dropdownOptions.Count);
        WeaponMount held = ws.GetValue();
        float heldMass = held != null ? held.mass : 0f;
        entries.Clear();
        for (int i = 0; i < count; i++)
        {
            WeaponMount mount = ws.dropdownOptions[i].Item2;
            entries.Add(new AvPopupEntry(dropdown.options[i].text, MassDetail(mount, heldMass, i == dropdown.value), i == dropdown.value));
        }
        if (ws.symmetryWeaponSelector != null && ws.forceSymmetry)
            entries.Add(new AvPopupEntry("SPLIT LEFT / RIGHT", "LOAD EACH SIDE"));
        ShowStore(held);
        popup.Show(PopupAbove(strip.CellRect(cell), entries.Count), entries, pick => Act(() =>
        {
            if (ws == null) return;
            if (pick >= count) { ws.SplitSymmetry(); return; }
            ws.dropdown.value = pick; // fires the native DropdownChanged chain: symmetry, UpdateWeapons, SaveDefaults
            ShowStore(ws.GetValue());
        }));
    }

    // Each option's mass, and what it adds or saves against the store fitted now (the in-place compare the native list lacks).
    private static string MassDetail(WeaponMount mount, float heldMass, bool held)
    {
        float mass = mount != null ? mount.mass : 0f, delta = mass - heldMass;
        string change = (delta > 0f ? "+" : "−") + UnitConverter.WeightReading(Mathf.Abs(delta));
        if (held || Mathf.Abs(delta) < 0.5f) return mount != null ? UnitConverter.WeightReading(mass) : "";
        return mount != null ? UnitConverter.WeightReading(mass) + "  " + change : change;
    }

    // The native data panel fills the SEEKER / RANGE / AP / HE / RCS / COST readouts.
    private void ShowStore(WeaponMount mount)
    {
        try { menu.DisplayInfo(mount != null ? mount.info : null); }
        catch (Exception e) { ModLog.WarnOnce("Hangar.StoreInfo", e); }
    }

    private void OpenLivery()
    {
        LoadoutSelector loadout = menu.loadoutSelector;
        TMP_Dropdown liveries = loadout != null ? loadout.liveryDropdown : null;
        if (liveries == null || liveries.options.Count < 2) return;
        strip.Focus = 0;
        entries.Clear();
        for (int i = 0; i < liveries.options.Count; i++) entries.Add(new AvPopupEntry(liveries.options[i].text, null, i == liveries.value));
        popup.Show(PopupAbove(strip.CellRect(0), entries.Count), entries, pick => Act(() =>
        {
            liveries.value = pick;
            loadout.SelectLivery();
            loadout.SaveDefaults();
        }));
    }

    private string FuelText()
    {
        if (menu.fuelLevel == null) return "-";
        string load = Mathf.RoundToInt(menu.fuelLevel.value * 100f) + "%", weight = Text(menu.fuelWeight);
        return weight.Length > 0 ? load + " · " + weight : load;
    }

    private void StepFuel(float delta) => Act(() =>
    {
        Slider slider = menu.fuelLevel;
        if (slider == null) return;
        float next = Mathf.Clamp(Mathf.Round((slider.value + delta) * 10f) / 10f, slider.minValue, slider.maxValue);
        slider.value = next; // the slider's own listener refuels the preview, as a drag would
        Slider own = menu.loadoutSelector != null ? menu.loadoutSelector.fuelLevel : null;
        if (own != null && own != slider) own.value = next;
    });

    private void RefreshTuning()
    {
        Aircraft preview = menu.previewAircraft;
        bool allowed = AircraftTuning.Allowed;
        if (allowed == tuningOffShown)
        {
            tuningOffShown = !allowed;
            if (allowed) tuningOff.Hide();
            else tuningOff.Show(AvIcon.Lock, "TUNING OFF", "This session's mission profile has aircraft tuning off, or the host " +
                "runs without Boscali. Your parts stay saved and fit again where tuning is on.", AvState.Caution);
        }
        IReadOnlyList<string> fitted = AircraftTuning.Equipped(preview != null ? preview.definition : null);
        int used = TuningRules.Cost(fitted);
        effect.Set(0, used + " / " + TuningCatalog.Budget + " PTS", null,
            used >= TuningCatalog.Budget ? AvState.Caution : AvState.Ready, used / (float)TuningCatalog.Budget);
        partStrip.SetCount(parts.Count);
        for (int i = 0; i < parts.Count; i++)
        {
            TuningPart part = parts[i];
            bool on = TuningRules.Contains(fitted, part.Id), applies = readout.Affects(part);
            bool fits = TuningRules.CanEquip(fitted, part.Id);
            string word = on ? "FITTED" : !applies ? "N/A" : fits ? part.Cost + " PTS" : "FULL";
            string effectText = applies ? part.Summary() : "NO EFFECT ON THIS AIRFRAME";
            partStrip.Bind(i, part.Name + " · " + word, effectText,
                on ? AvState.Ready : applies && fits ? AvState.Info : AvState.Inert,
                preview != null && allowed && (on || (applies && fits)),
                TuningCatalog.SlotLabel(part.Slot) + ": " + effectText.ToLowerInvariant() + ". Costs " + part.Cost + " of " +
                TuningCatalog.Budget + " points.", on);
        }
        FillEffects();
    }

    private void TogglePart(TuningPart part) => Act(() =>
    {
        Aircraft preview = menu.previewAircraft;
        if (preview == null || !AircraftTuning.Allowed || !AircraftTuning.Toggle(preview.definition, part.Id)) return;
        Refit(preview);
    });

    private void StripParts()
    {
        Aircraft preview = menu.previewAircraft;
        if (preview == null) return;
        AircraftTuning.Clear(preview.definition);
        Refit(preview);
    }

    private void Refit(Aircraft preview)
    {
        readout = Fit(preview);
        menu.AircraftSelectionMenu_OnChange(); // native readouts (T/W, gross weight) recompute next frame
    }

    private void FillEffects()
    {
        TuningReadout r = readout;
        Effect(1, r.Power0 > 0f, r.Power0, r.Power1, v => UnitConverter.PowerReading(v * 0.001f), false);
        Effect(2, r.Thrust0 > 0f, r.Thrust0, r.Thrust1, Kilonewtons, false);
        Effect(3, r.Reheat0 > 0f, r.Reheat0, r.Reheat1, Kilonewtons, false);
        Effect(4, r.Engines > 0, 1f, r.Burn, v => Mathf.RoundToInt(v * 100f) + "%", true);
        Effect(5, r.G0 > 0f, r.G0, r.G1, v => v.ToString("F1", Inv) + " G", false);
        Effect(6, r.Roll0 > 0f, r.Roll0, r.Roll1, v => v.ToString("F0", Inv) + " DEG/S", false);
        Effect(7, r.Fuel0 > 0f, r.Fuel0, r.Fuel1, v => UnitConverter.WeightReading(v), false);
    }

    private static string Kilonewtons(float newtons) => (newtons * 0.001f).ToString("F1", Inv) + " kN";

    // The tuned value with its signed change beside it, never colour alone; fuel burn is the one stat where lower is better.
    // The change rides in the value text: AvStatRow shows a unit only if it was there when the row was last laid out.
    private void Effect(int index, bool has, float stock, float tuned, Func<float, string> format, bool lowerIsBetter)
    {
        if (!has)
        {
            effect.Set(index, "—", null, AvState.Inert);
            return;
        }
        float change = stock > 0f ? tuned / stock : 1f;
        bool same = Mathf.Abs(change - 1f) < 0.005f, better = lowerIsBetter ? change < 1f : change > 1f;
        effect.Set(index, same ? format(tuned) : format(tuned) + "  " + TuningCatalog.Percent(change), null,
            same ? AvState.Inert : better ? AvState.Ready : AvState.Caution);
    }

    // Above the clicked cell, as the native dropdowns open, in overlay space; below it when the top has no room.
    // As many rows as fit, so long store lists need few pages.
    private Rect PopupAbove(RectTransform anchor, int count)
    {
        anchor.GetWorldCorners(corners);
        Vector3 topLeft = overlay.InverseTransformPoint(corners[1]);
        Rect bounds = overlay.rect;
        float x = topLeft.x - bounds.xMin, top = bounds.yMax - topLeft.y, below = bounds.height - top - anchor.rect.height;
        float width = Mathf.Max(anchor.rect.width, 300f);
        x = Mathf.Clamp(x, Margin, Mathf.Max(Margin, bounds.width - Margin - width));
        bool up = top - Margin >= Mathf.Min(count, AvPopup.MaxRows) * 32f + 8f || top >= below;
        float room = (up ? top : below) - Margin - 4f;
        float height = Mathf.Min(count, Mathf.Clamp(Mathf.FloorToInt((room - 8f) / 32f), AvPopup.MaxRows, PopupRows)) * 32f + 8f;
        float depth = up ? top - 4f - height : top + anchor.rect.height + 4f;
        return new Rect(x, -Mathf.Max(Margin, depth), width, height);
    }

    private static string After(TMP_Text t)
    {
        string s = Text(t);
        int colon = s.IndexOf(": ", StringComparison.Ordinal);
        return colon >= 0 ? s.Substring(colon + 2) : s;
    }
}
