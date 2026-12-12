using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal sealed partial class HangarConsole
{
    private enum Confirm { None, Replace, Delete }
    private Confirm confirm;
    private readonly AvControl[] slots = new AvControl[HangarPresets.Slots];
    private readonly TMP_Text[] descriptions = new TMP_Text[HangarPresets.Slots];
    private AvControl save, load, delete;
    private AvField nameField;
    private int selected;

    private void BuildPresets(RectTransform root)
    {
        for (int i = 0; i < slots.Length; i++)
        {
            int id = i;
            slots[i] = Button(root, 0, i * 31, Inner, 28, "", () => SelectSlot(id));
            slots[i].SetLabelInsets(8, 0, 238, 0);
            TMP_Text label = slots[i].GetComponentInChildren<TMP_Text>();
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.richText = false;
            descriptions[i] = Label(slots[i].Rect, 196, 0, 224, 28, AvTextRole.Prose, skin.Dim, TextAlignmentOptions.MidlineRight);
        }
        nameField = new AvField(root, "Preset name", HangarPresets.NameLimit, null);
        nameField.MatchMenu(skin);
        AvLay.Place(nameField.Rect, 0, 160, 177, 32);
        nameField.Rect.GetComponent<TMP_InputField>().richText = false;
        save = Button(root, 182, 160, 84, 32, "Save", SaveSlot, AvButtonStyle.Primary);
        load = Button(root, 271, 160, 73, 32, "Load", LoadSlot, AvButtonStyle.Primary);
        delete = Button(root, 349, 160, 81, 32, "Delete", DeleteSlot, AvButtonStyle.Danger);
    }

    private void SelectSlot(int index)
    {
        selected = index;
        nameField.Text = presets.Get(Key, index)?.Name ?? "";
        ClearMessage();
        Refresh();
    }

    private void RefreshPresets()
    {
        int count = 0;
        for (int i = 0; i < slots.Length; i++)
        {
            HangarPreset item = presets.Get(Key, i);
            slots[i].Latched = i == selected;
            slots[i].Label = "0" + (i + 1) + "  " + (item?.Name ?? "Empty");
            string description = i == selected ? "Save current setup here" : "";
            bool active = current.Matches(item, allowed);
            if (item != null)
            {
                count++;
                int paint = FindPaint(item.Livery);
                description = (active ? "Active  " : "") + (paint < 0 ? "-" : PaintName(paint)) +
                              "  " + Percent(item.Fuel) + "  " + TuningRules.Cost(item.Parts) + " pts";
            }
            descriptions[i].color = active ? skin.Ink : skin.Dim;
            AvText.Set(descriptions[i], description);
        }
        AvText.Set(title, "Saved setups");
        AvText.Set(detail, count + " / " + HangarPresets.Slots + " saved");
        HangarPreset saved = presets.Get(Key, selected);
        load.Interactable = saved != null && !current.Matches(saved, allowed);
        delete.Interactable = saved != null;
        delete.Armed = confirm == Confirm.Delete;
        save.Armed = confirm == Confirm.Replace;
        save.Label = save.Armed ? "Replace?" : "Save";
        delete.Label = delete.Armed ? "Delete?" : "Delete";
    }

    private void SaveSlot()
    {
        if (presets.Get(Key, selected) != null && confirm != Confirm.Replace)
        {
            confirm = Confirm.Replace;
            Message("Click Replace to overwrite slot " + (selected + 1), true);
            return;
        }
        HangarPreset item = Capture();
        item.Name = string.IsNullOrWhiteSpace(nameField.Text) ? "Preset " + (selected + 1) : nameField.Text.Trim();
        HangarPreset before = presets.Get(Key, selected);
        presets.Set(Key, selected, item);
        if (presets.Get(Key, selected) == before)
        {
            confirm = Confirm.None;
            Message("Setup could not be saved", true);
            return;
        }
        SavedPresets.Value = presets.Format();
        SelectSlot(selected);
        Message("Saved to slot " + (selected + 1));
    }

    private void LoadSlot() => Restore(presets.Get(Key, selected));

    private void DeleteSlot()
    {
        if (presets.Get(Key, selected) == null) return;
        if (confirm != Confirm.Delete)
        {
            confirm = Confirm.Delete;
            Message("Click Delete again to clear slot " + (selected + 1), true);
            return;
        }
        presets.Set(Key, selected, null);
        SavedPresets.Value = presets.Format();
        SelectSlot(selected);
        Message("Slot cleared");
    }

    private readonly AvControl[] parts = new AvControl[TuningCatalog.Parts.Length];
    private readonly TMP_Text[] effects = new TMP_Text[TuningCatalog.Parts.Length];
    private readonly TMP_Text[] prices = new TMP_Text[TuningCatalog.Parts.Length];
    private readonly Image[] budget = new Image[TuningCatalog.Budget];
    private TMP_Text totals;
    private AvControl stock;

    private void BuildTuning(RectTransform root)
    {
        for (int i = 0; i < parts.Length; i++)
        {
            int index = i;
            parts[i] = Button(root, 0, i * 31, Inner, 28, MenuCase(TuningCatalog.Parts[i].Name), () => TogglePart(index));
            parts[i].SetLabelInsets(8, 0, 255, 0);
            parts[i].GetComponentInChildren<TMP_Text>().alignment = TextAlignmentOptions.MidlineLeft;
            effects[i] = Label(parts[i].Rect, 178, 0, 185, 28, AvTextRole.Prose, skin.Dim);
            prices[i] = Label(parts[i].Rect, 366, 0, 56, 28, AvTextRole.Head, skin.Ink, TextAlignmentOptions.MidlineRight);
        }
        for (int i = 0; i < budget.Length; i++)
            budget[i] = AvLay.Rule(root, "Point", 72 * i, 187, 69, 3, skin.Rule);
        totals = Label(root, 0, 194, 322, 30, AvTextRole.Prose, skin.Ink);
        AvText.Fit(totals, true);
        stock = Button(root, 329, 194, 101, 30, "Stock", StripParts);
    }

    private static string MenuCase(string text) => text[0] + text.Substring(1).ToLowerInvariant().Replace("g-limiter", "G-limiter");

    private void RefreshTuning()
    {
        var ids = AircraftTuning.Equipped(Definition);
        int cost = TuningRules.Cost(ids);
        AvText.Set(title, "Aircraft tuning");
        AvText.Set(detail, allowed ? cost + " / " + TuningCatalog.Budget + " points" : "Session locked");
        for (int i = 0; i < budget.Length; i++) budget[i].color = allowed && i < cost ? skin.Fill : skin.Rule;
        for (int i = 0; i < parts.Length; i++)
        {
            TuningPart part = TuningCatalog.Parts[i];
            bool fitted = TuningRules.Contains(ids, part.Id);
            bool applies = readout.Affects(part);
            bool fits = TuningRules.CanEquip(ids, part.Id);
            parts[i].Latched = allowed && fitted;
            parts[i].Interactable = allowed && (fitted || (fits && applies));
            string effect = "";
            for (int n = 0; n < part.Channels.Length; n++)
            {
                if (!readout.Has(part.Channels[n])) continue;
                if (effect.Length > 0) effect += "  ";
                effect += MenuCase(TuningCatalog.Label(part.Channels[n])) + " " + TuningCatalog.Percent(part.Factors[n]);
            }
            AvText.Set(effects[i], applies ? effect : "Unavailable");
            prices[i].color = parts[i].Interactable ? skin.Ink : skin.Muted;
            AvText.Set(prices[i], !allowed ? "Locked" : fitted ? "On " + part.Cost : !applies ? "N/A" :
                !fits ? "Need " + part.Cost : part.Cost + (part.Cost == 1 ? " pt" : " pts"));
        }
        stock.Interactable = allowed && cost > 0;
        string changes = "";
        for (int i = 0; i <= (int)TuningChannel.FuelCapacity; i++)
        {
            var channel = (TuningChannel)i;
            float m = TuningRules.Multiplier(ids, channel);
            // Omit changes below the readout's precision when two effects cancel.
            if (!readout.Has(channel) || Mathf.RoundToInt((m - 1f) * 100f) == 0) continue;
            if (changes.Length > 0) changes += "  ";
            changes += MenuCase(TuningCatalog.Label(channel)) + " " + TuningCatalog.Percent(m);
        }
        AvText.Set(totals, !allowed ? "Tuning disabled here. Saved parts are kept." :
            changes.Length > 0 ? changes : "Select a part to fit it to this aircraft.");
    }

    private readonly AvControl[] levels = new AvControl[4];
    private AvControl previous, nextPaint, less, more, standard;
    private RectTransform liveryArrows, fuelSteps;
    private const float ShortcutWidth = 276;

    private void BuildShortcuts()
    {
        // Leave the native caption, dropdown, slider and mass readout in place.
        liveryArrows = AvLay.Child(overlay, "Livery shortcuts");
        AvLay.Place(liveryArrows, 0, 0, ShortcutWidth, 32);
        previous = Button(liveryArrows, 2, 0, 42, 32, "<", () => StepLivery(-1), role: AvTextRole.Headline);
        nextPaint = Button(liveryArrows, ShortcutWidth - 44, 0, 42, 32, ">", () => StepLivery(1), role: AvTextRole.Headline);
        fuelSteps = Surface(overlay, "Fuel shortcuts", menu.infoPanel.parent.GetComponent<Image>());
        AvLay.Place(fuelSteps, 0, 0, ShortcutWidth, 78);
        less = Button(fuelSteps, 5, 5, 56, 32, "-5%", () => SetFuel(menu.fuelLevel.value - .05f), role: AvTextRole.Title);
        standard = Button(fuelSteps, 65, 5, 146, 32, "Default fuel",
            () => SetFuel(Definition.aircraftParameters.DefaultFuelLevel), role: AvTextRole.Title);
        more = Button(fuelSteps, 215, 5, 56, 32, "+5%", () => SetFuel(menu.fuelLevel.value + .05f), role: AvTextRole.Title);
        for (int i = 0; i < levels.Length; i++)
        {
            float level = (i + 1) * .25f;
            levels[i] = Button(fuelSteps, 5 + i * 67.5f, 41, 63.5f, 32, Percent(level), () => SetFuel(level), role: AvTextRole.Title);
        }
    }

    private void PositionShortcuts()
    {
        // The game can reflow these anchors on a preview swap or canvas resize. Keep the
        // controls in our own layer so they never enter a stock layout group or dropdown.
        DockAbove(liveryArrows, (RectTransform)selector.liveryDropdown.transform, PaintCount > 1, 1f);
        DockAbove(fuelSteps, menu.infoPanel as RectTransform, menu.fuelLevel.gameObject.activeInHierarchy, 3f);
    }

    private void DockAbove(RectTransform strip, RectTransform anchor, bool show, float gap)
    {
        show &= anchor != null && anchor.gameObject.activeInHierarchy && anchor.rect.width > 0;
        AvLay.Show(strip, show);
        if (!show) return;
        Rect bounds = anchor.rect;
        Vector3 left = overlay.InverseTransformPoint(anchor.TransformPoint(new Vector3(bounds.xMin, bounds.yMax)));
        Vector3 right = overlay.InverseTransformPoint(anchor.TransformPoint(new Vector3(bounds.xMax, bounds.yMax)));
        float scale = (right.x - left.x) / ShortcutWidth;
        Vector2 position = new(left.x - overlay.rect.xMin, left.y - overlay.rect.yMax + (strip.rect.height + gap) * scale);
        if (strip.anchoredPosition != position) strip.anchoredPosition = position;
        if (!Mathf.Approximately(strip.localScale.x, scale)) strip.localScale = Vector3.one * scale;
    }

    private void RefreshShortcuts()
    {
        previous.Interactable = nextPaint.Interactable = selector.liveryDropdown.IsInteractable();
        Slider slider = menu.fuelLevel;
        float value = slider.value;
        bool editable = slider.IsInteractable();
        for (int i = 0; i < levels.Length; i++)
        {
            float level = (i + 1) * .25f;
            levels[i].Interactable = editable && level >= slider.minValue && level <= slider.maxValue;
            levels[i].Latched = Mathf.Approximately(value, level);
        }
        less.Interactable = editable && value > slider.minValue;
        more.Interactable = editable && value < slider.maxValue;
        standard.Interactable = editable && !Mathf.Approximately(value, Definition.aircraftParameters.DefaultFuelLevel);
    }
}
