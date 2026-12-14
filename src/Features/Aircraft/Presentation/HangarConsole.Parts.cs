using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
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

    private const float PartRowHeight = 27f;
    private const float PartRowPitch = 29f;
    private const float PartViewportHeight = 174f;
    private const float PartRowWidth = Inner - 12f;
    private const int TelemetrySlots = 8;
    private const float TelemetryColWidth = 210f;
    private const float TelemetryBaseAnchor = 0.60f;

    private struct TelemetryCell
    {
        public RectTransform Root;
        public TMP_Text Name;
        public TMP_Text Value;
        public Image Track;
        public Image BaseFill;
        public Image DeltaFill;
        public Image StockTick;
    }

    private struct TelemetryEntry
    {
        public int Order;
        public string Label;
        public string ValueText;
        public float Ratio;
        public bool Modified;
        public bool Tradeoff;
    }

    private sealed class PartHoverRelay : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public int Index;
        public Action<int, bool> Callback;

        public void OnPointerEnter(PointerEventData eventData) => Callback?.Invoke(Index, true);
        public void OnPointerExit(PointerEventData eventData) => Callback?.Invoke(Index, false);
        private void OnDisable() => Callback?.Invoke(Index, false);
    }

    private readonly AvControl[] slotTabs = new AvControl[4];
    private readonly Image[] slotIndicators = new Image[4];
    private readonly AvControl[] parts = new AvControl[TuningCatalog.Parts.Length];
    private readonly Image[] partStripes = new Image[TuningCatalog.Parts.Length];
    private readonly TMP_Text[] effects = new TMP_Text[TuningCatalog.Parts.Length];
    private readonly TMP_Text[] tradeoffs = new TMP_Text[TuningCatalog.Parts.Length];
    private readonly Image[] pricePills = new Image[TuningCatalog.Parts.Length];
    private readonly TMP_Text[] prices = new TMP_Text[TuningCatalog.Parts.Length];
    private readonly Image[] budgetWells = new Image[TuningCatalog.Budget];
    private readonly Image[] budget = new Image[TuningCatalog.Budget];
    private readonly TelemetryCell[] telemetryCells = new TelemetryCell[TelemetrySlots];
    private readonly TelemetryEntry[] telemetryBuf = new TelemetryEntry[TuningCatalog.ChannelCount];
    private readonly TelemetryEntry[] telemetryPicked = new TelemetryEntry[TelemetrySlots];

    private AvScrollView partScroll;
    private TMP_Text budgetReadout, briefTitle, briefBadge, briefBody, totals;
    private Image briefStripe;
    private AvControl stock;
    private int slotFilter;
    private int hoveredPart = -1;
    private int lastFocusedPart = -1;

    private void BuildTuning(RectTransform root)
    {
        // 1. Subsystem category filter bar (y = 0..26).
        float[] tabX = { 0f, 90f, 206f, 314f };
        float[] tabW = { 86f, 112f, 104f, 116f };
        string[] tabLabels = { "All", "Engine", "FCS", "Airframe" };
        for (int i = 0; i < slotTabs.Length; i++)
        {
            int filterIdx = i;
            slotTabs[i] = Button(root, tabX[i], 0f, tabW[i], 26f, tabLabels[i],
                () => SelectSlotFilter(filterIdx), AvButtonStyle.Tab, AvTextRole.Label);
            slotTabs[i].Cue = AvUiCue.Navigate;
            slotIndicators[i] = AvLay.Rule(slotTabs[i].Rect, "FittedPip", 6f, 23f, tabW[i] - 12f, 2f, Color.clear);
        }

        // 2. Segmented engineering budget strip (y = 30..48).
        const float budgetSpan = 318f;
        const float blockGap = 4f;
        float blockW = (budgetSpan - (budget.Length - 1) * blockGap) / budget.Length;
        for (int i = 0; i < budget.Length; i++)
        {
            float bx = i * (blockW + blockGap);
            budgetWells[i] = AvLay.Rule(root, "PointWell", bx, 34f, blockW, 9f, skin.Rule.WithAlpha(0.24f));
            budget[i] = AvLay.Rule(root, "Point", bx + 1f, 35f, blockW - 2f, 7f, skin.Rule.WithAlpha(0.10f));
        }
        budgetReadout = Label(root, 324f, 29f, Inner - 324f, 19f, AvTextRole.DataSmall, skin.Ink, TextAlignmentOptions.MidlineRight);
        AvLay.Rule(root, "PartsSepTop", 0f, 51f, Inner, 1f, skin.Rule);

        // 3. Scrollable part catalog list (y = 55..229; 6 visible rows, filtered categories need no scroll).
        RectTransform listHost = AvLay.Child(root, "PartsList");
        AvLay.Place(listHost, 0f, 55f, Inner, PartViewportHeight);
        partScroll = new AvScrollView(listHost, withContent: true);
        partScroll.Place(Inner, PartViewportHeight);
        partScroll.Restyle();

        for (int i = 0; i < parts.Length; i++)
        {
            int index = i;
            TuningPart part = TuningCatalog.Parts[i];
            parts[i] = Button(partScroll.Content, 0f, i * PartRowPitch, PartRowWidth, PartRowHeight,
                MenuCase(part.Name), () => TogglePart(index), AvButtonStyle.Default, AvTextRole.Label);
            parts[i].SetLabelInsets(10f, 0f, PartRowWidth - 170f, 0f);
            parts[i].GetComponentInChildren<TMP_Text>().alignment = TextAlignmentOptions.MidlineLeft;

            partStripes[i] = AvLay.Rule(parts[i].Rect, "Stripe", 0f, 2f, 3f, PartRowHeight - 4f, SlotAccent(part.Slot));
            effects[i] = Label(parts[i].Rect, 172f, 0f, 96f, PartRowHeight, AvTextRole.ProseSmall, skin.Dim);
            tradeoffs[i] = Label(parts[i].Rect, 270f, 0f, 84f, PartRowHeight, AvTextRole.ProseSmall, AvInk.State(AvState.Caution));
            pricePills[i] = AvLay.Rule(parts[i].Rect, "Pill", 358f, 3f, 55f, PartRowHeight - 6f, skin.Rule);
            prices[i] = Label(parts[i].Rect, 358f, 0f, 55f, PartRowHeight, AvTextRole.DataSmall, skin.Ink, TextAlignmentOptions.Center);

            var relay = parts[i].gameObject.AddComponent<PartHoverRelay>();
            relay.Index = index;
            relay.Callback = OnPartHover;
        }
        AvLay.Rule(root, "PartsSepBrief", 0f, 231f, Inner, 1f, skin.Rule);

        // 4. Compact 2-line Engineering Brief strip (y = 234..285).
        AvLay.Rule(root, "BriefBg", 0f, 234f, Inner, 51f, AvInk.Ground.WithAlpha(0.32f));
        briefStripe = AvLay.Rule(root, "BriefStripe", 0f, 234f, 3f, 51f, AvInk.Key);
        briefTitle = Label(root, 9f, 236f, 266f, 16f, AvTextRole.Label, skin.Ink);
        briefBadge = Label(root, 278f, 236f, 146f, 16f, AvTextRole.DataSmall, skin.Selected, TextAlignmentOptions.MidlineRight);
        briefBody = Label(root, 9f, 253f, 415f, 30f, AvTextRole.ProseSmall, skin.Dim, TextAlignmentOptions.TopLeft);
        AvText.Fit(briefBody, true);
        AvLay.Rule(root, "PartsSepTelemetry", 0f, 287f, Inner, 1f, skin.Rule);

        // 5. Live Before -> After Flight Envelope Telemetry grid (y = 289..377; 2 cols x 4 rows).
        TMP_Text telHead = Label(root, 0f, 289f, 250f, 14f, AvTextRole.Micro, skin.Muted);
        AvText.Set(telHead, "FLIGHT ENVELOPE TELEMETRY");
        TMP_Text telSub = Label(root, 250f, 289f, Inner - 250f, 14f, AvTextRole.Micro, skin.Muted, TextAlignmentOptions.MidlineRight);
        AvText.Set(telSub, "STOCK  ->  TUNED");

        for (int i = 0; i < TelemetrySlots; i++)
        {
            int col = i / 4;
            int row = i % 4;
            float cx = col * (TelemetryColWidth + 10f);
            float cy = 305f + row * 18f;
            RectTransform cell = AvLay.Child(root, "Telemetry" + i);
            AvLay.Place(cell, cx, cy, TelemetryColWidth, 17f);
            telemetryCells[i] = new TelemetryCell
            {
                Root = cell,
                Name = Label(cell, 0f, 0f, 48f, 13f, AvTextRole.Micro, skin.Dim),
                Value = Label(cell, 48f, 0f, TelemetryColWidth - 48f, 13f, AvTextRole.DataSmall, skin.Muted, TextAlignmentOptions.MidlineRight),
                Track = AvLay.Rule(cell, "Track", 0f, 14f, TelemetryColWidth, 3f, skin.Rule.WithAlpha(0.22f)),
                BaseFill = AvLay.Rule(cell, "Base", 0f, 14f, 0f, 3f, skin.Muted.WithAlpha(0.45f)),
                DeltaFill = AvLay.Rule(cell, "Delta", 0f, 14f, 0f, 3f, Color.clear),
                StockTick = AvLay.Rule(cell, "Tick", TelemetryColWidth * TelemetryBaseAnchor, 13f, 1f, 5f, skin.Ink.WithAlpha(0.75f)),
            };
        }
        AvLay.Rule(root, "PartsSepFooter", 0f, 379f, Inner, 1f, skin.Rule);

        // 6. Footer status & Stock button (y = 382..412).
        totals = Label(root, 0f, 382f, 322f, 30f, AvTextRole.ProseSmall, skin.Dim);
        AvText.Fit(totals, true);
        stock = Button(root, 329f, 382f, 101f, 30f, "Stock", StripParts);
        stock.Cue = AvUiCue.Release;
    }

    private void ClearStaleFocusedPart(IReadOnlyList<string> equipped)
    {
        if (lastFocusedPart >= 0 && lastFocusedPart < TuningCatalog.Parts.Length &&
            !TuningRules.Contains(equipped, TuningCatalog.Parts[lastFocusedPart].Id))
            lastFocusedPart = -1;
    }

    private void ResetTuningScroll()
    {
        if (partScroll == null || partScroll.Scroll == null || partScroll.Content == null) return;
        partScroll.Scroll.StopMovement();
        partScroll.Content.anchoredPosition = Vector2.zero;
        partScroll.Scroll.verticalNormalizedPosition = 1f;
    }

    private void SelectSlotFilter(int filterIndex)
    {
        if (slotFilter == filterIndex) return;
        slotFilter = filterIndex;
        hoveredPart = -1;
        ResetTuningScroll();
        RefreshTuning();
    }

    private void OnPartHover(int index, bool entered)
    {
        if (entered)
        {
            if (hoveredPart == index) return;
            hoveredPart = index;
        }
        else
        {
            if (hoveredPart != index) return;
            hoveredPart = -1;
        }
        if (page == 2 && aircraft != null) RefreshTuningHover();
    }

    private Color SlotAccent(TuningSlot slot) => slot switch
    {
        TuningSlot.Engine => AvInk.State(AvState.Caution),
        TuningSlot.FlightControl => AvInk.Key,
        _ => AvInk.State(AvState.Info),
    };

    private static bool MatchesSlotFilter(TuningSlot slot, int filter) => filter switch
    {
        1 => slot == TuningSlot.Engine,
        2 => slot == TuningSlot.FlightControl,
        3 => slot == TuningSlot.Airframe,
        _ => true,
    };

    private static string MenuCase(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return (text[0] + text.Substring(1).ToLowerInvariant())
            .Replace("g-limiter", "G-limiter")
            .Replace("Anti-g ", "Anti-G ")
            .Replace("Aoa ", "AoA ")
            .Replace("fadec", "FADEC")
            .Replace("Ram ", "RAM ")
            .Replace("Rcs", "RCS");
    }

    private static string ShortChannelLabel(TuningChannel channel) => channel switch
    {
        TuningChannel.Thrust => "Thrust",
        TuningChannel.Reheat => "Reheat",
        TuningChannel.FuelBurn => "Burn",
        TuningChannel.GLimit => "G-limit",
        TuningChannel.RollRate => "Roll",
        TuningChannel.FuelCapacity => "Fuel",
        TuningChannel.AoaLimiter => "AoA",
        TuningChannel.SpoolRate => "Spool",
        TuningChannel.GTolerance => "G-tol",
        TuningChannel.Rcs => "RCS",
        TuningChannel.PowerCap => "Cap",
        _ => "Fuel",
    };

    private void RefreshTuning()
    {
        IReadOnlyList<string> ids = AircraftTuning.Equipped(Definition);
        int cost = TuningRules.Cost(ids);
        AvText.Set(title, "Aircraft tuning");
        AvText.Set(detail, allowed ? cost + " / " + TuningCatalog.Budget + " PTS" : "Session locked");

        // Update category filter tabs + fitted subsystem counts/pips.
        int engFitted = 0, fcsFitted = 0, frmFitted = 0;
        for (int i = 0; i < TuningCatalog.Parts.Length; i++)
        {
            if (!TuningRules.Contains(ids, TuningCatalog.Parts[i].Id)) continue;
            switch (TuningCatalog.Parts[i].Slot)
            {
                case TuningSlot.Engine: engFitted++; break;
                case TuningSlot.FlightControl: fcsFitted++; break;
                default: frmFitted++; break;
            }
        }
        int totalFitted = engFitted + fcsFitted + frmFitted;
        UpdateSlotTab(0, "All", totalFitted, skin.Fill);
        UpdateSlotTab(1, "Engine", engFitted, SlotAccent(TuningSlot.Engine));
        UpdateSlotTab(2, "FCS", fcsFitted, SlotAccent(TuningSlot.FlightControl));
        UpdateSlotTab(3, "Airframe", frmFitted, SlotAccent(TuningSlot.Airframe));

        // Layout visible part rows in the active filter and refresh each row's badges/effects.
        int visibleCount = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            TuningPart part = TuningCatalog.Parts[i];
            bool visible = MatchesSlotFilter(part.Slot, slotFilter);
            AvLay.Show(parts[i], visible);
            if (visible)
            {
                AvLay.Place(parts[i].Rect, 0f, visibleCount * PartRowPitch, PartRowWidth, PartRowHeight);
                visibleCount++;
            }

            bool fitted = TuningRules.Contains(ids, part.Id);
            bool applies = readout.Affects(part);
            bool fits = TuningRules.CanEquip(ids, part.Id);
            parts[i].Latched = allowed && fitted;
            parts[i].Interactable = allowed && (fitted || (fits && applies));

            Color accent = SlotAccent(part.Slot);
            bool activeRow = allowed && (fitted || (fits && applies));
            float stripeW = allowed && fitted ? 4f : activeRow ? 3f : 2f;
            AvLay.Place(partStripes[i].rectTransform, 0f, 2f, stripeW, PartRowHeight - 4f);
            partStripes[i].color = allowed && fitted ? accent : activeRow ? accent.WithAlpha(0.58f) : skin.Rule.WithAlpha(0.24f);

            RefreshPartEffectRow(i, part, applies, allowed && fitted, activeRow);
            RefreshPartPricePill(i, part, fitted, applies, fits);
        }

        float targetH = Mathf.Max(PartViewportHeight, visibleCount > 0 ? visibleCount * PartRowPitch - 2f : PartViewportHeight);
        partScroll.Content.sizeDelta = new Vector2(PartRowWidth, targetH);
        float maxY = Mathf.Max(0f, targetH - PartViewportHeight);
        Vector2 scrollPos = partScroll.Content.anchoredPosition;
        float clampedY = Mathf.Clamp(scrollPos.y, 0f, maxY);
        if (!Mathf.Approximately(scrollPos.x, 0f) || !Mathf.Approximately(scrollPos.y, clampedY))
            partScroll.Content.anchoredPosition = new Vector2(0f, clampedY);

        RefreshTuningHover();
        RefreshTelemetryGrid();

        stock.Interactable = allowed && cost > 0;
        int remaining = Mathf.Max(0, TuningCatalog.Budget - cost);
        if (!allowed)
            AvText.Set(totals, "Tuning disabled here. Saved parts are kept.");
        else if (totalFitted == 0)
            AvText.Set(totals, "Select a part to fit it. Native T/W, Fuel & RCS update live.");
        else
        {
            string summaryText = totalFitted + (totalFitted == 1 ? " part fitted" : " parts fitted") +
                (remaining > 0 ? "  ·  " + remaining + (remaining == 1 ? " pt free" : " pts free") : "  ·  Budget full");
            if (readout.AoaPaddleUnlocked)
                summaryText += "  ·  Paddle [" + AircraftTuning.AoaOverrideKeyLabel + "]";
            AvText.Set(totals, summaryText);
        }
    }

    private void UpdateSlotTab(int idx, string baseName, int fittedCount, Color indicatorColor)
    {
        slotTabs[idx].Latched = slotFilter == idx;
        slotTabs[idx].Label = fittedCount > 0 ? baseName + " (" + fittedCount + ")" : baseName;
        slotIndicators[idx].color = allowed && fittedCount > 0 ? indicatorColor : Color.clear;
    }

    private void RefreshPartEffectRow(int i, TuningPart part, bool applies, bool fitted, bool activeRow)
    {
        if (!applies)
        {
            AvLay.Place(effects[i], 172f, 0f, 182f, PartRowHeight);
            effects[i].color = skin.Muted;
            AvText.Set(effects[i], "Unavailable");
            AvLay.Show(tradeoffs[i], false);
            return;
        }

        string gainText = "";
        string tradeText = "";
        for (int n = 0; n < part.Channels.Length; n++)
        {
            TuningChannel ch = part.Channels[n];
            if (!readout.Has(ch)) continue;
            string token = ShortChannelLabel(ch) + " " + TuningCatalog.Percent(part.Factors[n]);
            if (ch == TuningChannel.AoaLimiter) token += " · Paddle";
            if (TuningCatalog.IsTradeoff(ch, part.Factors[n]))
                tradeText = tradeText.Length == 0 ? token : tradeText + " " + token;
            else
                gainText = gainText.Length == 0 ? token : gainText + " " + token;
        }

        bool hasTrade = tradeText.Length > 0;
        AvLay.Place(effects[i], 172f, 0f, hasTrade ? 96f : 182f, PartRowHeight);
        effects[i].color = fitted ? AvInk.State(AvState.Ready) : activeRow ? skin.Ink : skin.Muted;
        AvText.Set(effects[i], gainText);

        AvLay.Show(tradeoffs[i], hasTrade);
        if (hasTrade)
        {
            tradeoffs[i].color = activeRow ? AvInk.State(AvState.Caution) : skin.Muted;
            AvText.Set(tradeoffs[i], tradeText);
        }
    }

    private void RefreshPartPricePill(int i, TuningPart part, bool fitted, bool applies, bool fits)
    {
        if (!allowed)
        {
            pricePills[i].color = skin.Rule.WithAlpha(0.10f);
            prices[i].color = skin.Muted;
            AvText.Set(prices[i], "LOCK");
        }
        else if (fitted)
        {
            pricePills[i].color = skin.Fill.WithAlpha(0.34f);
            prices[i].color = skin.Ink;
            AvText.Set(prices[i], "ON " + part.Cost);
        }
        else if (!applies)
        {
            pricePills[i].color = skin.Rule.WithAlpha(0.08f);
            prices[i].color = skin.Muted;
            AvText.Set(prices[i], "N/A");
        }
        else if (!fits)
        {
            pricePills[i].color = AvInk.State(AvState.Caution).WithAlpha(0.18f);
            prices[i].color = AvInk.State(AvState.Caution);
            AvText.Set(prices[i], "NEED " + part.Cost);
        }
        else
        {
            pricePills[i].color = skin.Rule.WithAlpha(0.24f);
            prices[i].color = skin.Ink;
            AvText.Set(prices[i], part.Cost + (part.Cost == 1 ? " PT" : " PTS"));
        }
    }

    private void RefreshTuningHover()
    {
        IReadOnlyList<string> ids = AircraftTuning.Equipped(Definition);
        int cost = TuningRules.Cost(ids);
        TuningPart hover = hoveredPart >= 0 && hoveredPart < TuningCatalog.Parts.Length
            ? TuningCatalog.Parts[hoveredPart] : null;
        bool hoverFitted = hover != null && TuningRules.Contains(ids, hover.Id);
        bool hoverApplies = hover != null && readout.Affects(hover);
        bool hoverFits = hover != null && TuningRules.CanEquip(ids, hover.Id);

        // Update 8-block segmented engineering budget strip with live hover preview.
        Color emptyBlock = skin.Rule.WithAlpha(0.10f);
        for (int i = 0; i < budget.Length; i++)
        {
            if (!allowed)
            {
                budget[i].color = emptyBlock;
                continue;
            }
            if (hover != null && hoverFitted)
            {
                int afterRemove = Mathf.Max(0, cost - hover.Cost);
                if (i < afterRemove) budget[i].color = skin.Fill;
                else if (i < cost) budget[i].color = AvInk.State(AvState.Caution).WithAlpha(0.75f);
                else budget[i].color = emptyBlock;
            }
            else if (hover != null && hoverApplies && hoverFits)
            {
                if (i < cost) budget[i].color = skin.Fill;
                else if (i < cost + hover.Cost) budget[i].color = skin.Selected.WithAlpha(0.80f);
                else budget[i].color = emptyBlock;
            }
            else if (hover != null && hoverApplies && !hoverFits)
            {
                if (i < cost) budget[i].color = skin.Fill;
                else budget[i].color = AvInk.State(AvState.Danger).WithAlpha(0.68f);
            }
            else
            {
                budget[i].color = i < cost ? skin.Fill : emptyBlock;
            }
        }

        if (!allowed)
        {
            budgetReadout.color = skin.Muted;
            AvText.Set(budgetReadout, "LOCKED");
        }
        else if (hover != null && hoverFitted)
        {
            budgetReadout.color = AvInk.State(AvState.Caution);
            AvText.Set(budgetReadout, cost + "-" + hover.Cost + " / " + TuningCatalog.Budget + " PTS");
        }
        else if (hover != null && hoverApplies && hoverFits)
        {
            budgetReadout.color = skin.Selected;
            AvText.Set(budgetReadout, cost + "+" + hover.Cost + " / " + TuningCatalog.Budget + " PTS");
        }
        else if (hover != null && hoverApplies && !hoverFits)
        {
            budgetReadout.color = AvInk.State(AvState.Caution);
            AvText.Set(budgetReadout, "NEED " + hover.Cost + " PTS");
        }
        else
        {
            budgetReadout.color = cost >= TuningCatalog.Budget ? skin.Selected : skin.Ink;
            AvText.Set(budgetReadout, cost + " / " + TuningCatalog.Budget + " PTS");
        }

        // Select which part populates the 2-line Engineering Brief strip.
        int briefIndex = ResolveBriefPartIndex(ids);
        if (briefIndex < 0)
        {
            briefStripe.color = skin.Rule;
            AvText.Set(briefTitle, "ENGINEERING BRIEF");
            AvText.Set(briefBadge, "");
            AvText.Set(briefBody, allowed ? "Hover or select a tuning part to inspect its aerospace mechanism."
                : "Tuning disabled by session host. Saved part selections are preserved.");
            return;
        }

        TuningPart inspected = TuningCatalog.Parts[briefIndex];
        bool inspectedFitted = TuningRules.Contains(ids, inspected.Id);
        bool inspectedApplies = readout.Affects(inspected);
        bool inspectedFits = TuningRules.CanEquip(ids, inspected.Id);
        bool isAoa = string.Equals(inspected.Id, TuningCatalog.AoaPartId, StringComparison.Ordinal);
        string paddleKey = AircraftTuning.AoaOverrideKeyLabel;

        briefStripe.color = inspectedApplies ? SlotAccent(inspected.Slot) : skin.Rule;
        briefTitle.color = inspectedApplies ? skin.Ink : skin.Muted;
        AvText.Set(briefTitle, TuningCatalog.SlotShortLabel(inspected.Slot) + "  ·  " + MenuCase(inspected.Name));

        if (!allowed)
        {
            briefBadge.color = skin.Muted;
            AvText.Set(briefBadge, "SESSION LOCKED");
        }
        else if (isAoa && inspectedApplies)
        {
            briefBadge.color = inspectedFitted ? AvInk.State(AvState.Ready) : AvInk.Key;
            AvText.Set(briefBadge, (inspectedFitted ? "ON · " : "") + "PADDLE [" + paddleKey + "]");
        }
        else if (inspectedFitted)
        {
            briefBadge.color = AvInk.State(AvState.Ready);
            AvText.Set(briefBadge, "FITTED · " + inspected.Cost + (inspected.Cost == 1 ? " PT" : " PTS"));
        }
        else if (!inspectedApplies)
        {
            briefBadge.color = skin.Muted;
            AvText.Set(briefBadge, "NOT APPLICABLE");
        }
        else if (!inspectedFits)
        {
            briefBadge.color = AvInk.State(AvState.Caution);
            AvText.Set(briefBadge, "REQUIRES " + inspected.Cost + " PTS");
        }
        else
        {
            briefBadge.color = skin.Selected;
            AvText.Set(briefBadge, inspected.Cost + (inspected.Cost == 1 ? " PT · CLICK TO FIT" : " PTS · CLICK TO FIT"));
        }

        if (!allowed)
        {
            briefBody.color = skin.Muted;
            AvText.Set(briefBody, "Tuning disabled by session host. Saved part selections are preserved.");
        }
        else if (!inspectedApplies)
        {
            briefBody.color = skin.Muted;
            AvText.Set(briefBody, inspected.Description + " (Not applicable to this airframe.)");
        }
        else if (isAoa)
        {
            briefBody.color = skin.Dim;
            string aoa0 = readout.Aoa0.ToString("F0", CultureInfo.InvariantCulture);
            string aoa1 = AoaLimiterDomain.CarefreeLimiterDeg(readout.Aoa0).ToString("F0", CultureInfo.InvariantCulture);
            string ovrd = AoaLimiterDomain.OverrideCeilingDeg.ToString("F0", CultureInfo.InvariantCulture);
            AvText.Set(briefBody, "Carefree AoA " + aoa0 + "° -> " + aoa1 + "°; hold [" + paddleKey +
                "] or C-menu for Paddle Override (post-stall to " + ovrd + "°).");
        }
        else
        {
            briefBody.color = skin.Dim;
            AvText.Set(briefBody, inspected.Description);
        }
    }

    private int ResolveBriefPartIndex(IReadOnlyList<string> ids)
    {
        if (hoveredPart >= 0 && hoveredPart < TuningCatalog.Parts.Length) return hoveredPart;
        if (lastFocusedPart >= 0 && lastFocusedPart < TuningCatalog.Parts.Length) return lastFocusedPart;
        // Prefer AOA if fitted, then any fitted part visible in the active filter, then any fitted part.
        for (int i = 0; i < TuningCatalog.Parts.Length; i++)
            if (string.Equals(TuningCatalog.Parts[i].Id, TuningCatalog.AoaPartId, StringComparison.Ordinal) &&
                TuningRules.Contains(ids, TuningCatalog.Parts[i].Id)) return i;
        for (int i = 0; i < TuningCatalog.Parts.Length; i++)
            if (MatchesSlotFilter(TuningCatalog.Parts[i].Slot, slotFilter) &&
                TuningRules.Contains(ids, TuningCatalog.Parts[i].Id)) return i;
        for (int i = 0; i < TuningCatalog.Parts.Length; i++)
            if (TuningRules.Contains(ids, TuningCatalog.Parts[i].Id)) return i;
        // Otherwise highlight the first applicable part in the active filter (or AOA on FCS).
        for (int i = 0; i < TuningCatalog.Parts.Length; i++)
            if (MatchesSlotFilter(TuningCatalog.Parts[i].Slot, slotFilter) &&
                readout.Affects(TuningCatalog.Parts[i])) return i;
        return TuningCatalog.Parts.Length > 0 ? 0 : -1;
    }

    private void RefreshTelemetryGrid()
    {
        int count = CollectTelemetryEntries();
        int pickedCount = SelectTelemetryEntries(count);
        for (int i = 0; i < TelemetrySlots; i++)
        {
            TelemetryCell cell = telemetryCells[i];
            bool show = i < pickedCount;
            AvLay.Show(cell.Root, show);
            if (!show) continue;

            TelemetryEntry e = telemetryPicked[i];
            AvText.Set(cell.Name, e.Label);
            AvText.Set(cell.Value, e.ValueText);
            cell.Name.color = e.Modified ? skin.Ink : skin.Dim;
            cell.Value.color = !e.Modified ? skin.Muted
                : e.Tradeoff ? AvInk.State(AvState.Caution)
                : AvInk.State(AvState.Ready);

            float delta = e.Ratio - 1f;
            float baseX = TelemetryColWidth * TelemetryBaseAnchor;
            float tunedFrac = Mathf.Clamp(TelemetryBaseAnchor + delta * 0.72f, 0.08f, 1.0f);
            float tunedX = TelemetryColWidth * tunedFrac;

            if (!e.Modified)
            {
                AvLay.Place(cell.BaseFill.rectTransform, 0f, 14f, baseX, 3f);
                AvLay.Place(cell.DeltaFill.rectTransform, baseX, 14f, 0f, 3f);
                cell.DeltaFill.color = Color.clear;
            }
            else if (tunedX >= baseX)
            {
                AvLay.Place(cell.BaseFill.rectTransform, 0f, 14f, baseX, 3f);
                AvLay.Place(cell.DeltaFill.rectTransform, baseX, 14f, Mathf.Max(2f, tunedX - baseX), 3f);
                cell.DeltaFill.color = e.Tradeoff ? AvInk.State(AvState.Caution) : AvInk.State(AvState.Ready);
            }
            else
            {
                AvLay.Place(cell.BaseFill.rectTransform, 0f, 14f, tunedX, 3f);
                AvLay.Place(cell.DeltaFill.rectTransform, tunedX, 14f, Mathf.Max(2f, baseX - tunedX), 3f);
                cell.DeltaFill.color = e.Tradeoff ? AvInk.State(AvState.Caution) : AvInk.State(AvState.Ready);
            }
            AvLay.Place(cell.StockTick.rectTransform, baseX, 13f, 1f, 5f);
        }
    }

    private int CollectTelemetryEntries()
    {
        int n = 0;
        CultureInfo inv = CultureInfo.InvariantCulture;

        // 0. Thrust (kN) or Shaft Power (kW/MW)
        if (readout.Thrust0 > 0f)
        {
            float r = readout.Thrust1 / readout.Thrust0;
            bool mod = DeltaPercent(r) != 0;
            string t0 = FormatKn(readout.Thrust0);
            string t1 = FormatKn(readout.Thrust1);
            telemetryBuf[n++] = MakeEntry(0, "THRUST",
                mod ? t0 + "->" + t1 + " kN " + TuningCatalog.Percent(r) : t0 + " kN",
                r, mod, TuningChannel.Thrust);
        }
        else if (readout.Power0 > 0f)
        {
            float r = readout.Power1 / readout.Power0;
            bool mod = DeltaPercent(r) != 0;
            bool mw = readout.Power0 >= 1000f;
            float div = mw ? 1000f : 1f;
            string unit = mw ? " MW" : " kW";
            string fmt = mw ? "F2" : "F0";
            string p0 = (readout.Power0 / div).ToString(fmt, inv);
            string p1 = (readout.Power1 / div).ToString(fmt, inv);
            telemetryBuf[n++] = MakeEntry(0, "POWER",
                mod ? p0 + "->" + p1 + unit + " " + TuningCatalog.Percent(r) : p0 + unit,
                r, mod, TuningChannel.Thrust);
        }

        // 1. Afterburner Reheat (kN)
        if (readout.Reheat0 > 0f)
        {
            float r = readout.Reheat1 / readout.Reheat0;
            bool mod = DeltaPercent(r) != 0;
            string r0 = FormatKn(readout.Reheat0);
            string r1 = FormatKn(readout.Reheat1);
            telemetryBuf[n++] = MakeEntry(1, "REHEAT",
                mod ? r0 + "->" + r1 + " kN " + TuningCatalog.Percent(r) : r0 + " kN",
                r, mod, TuningChannel.Reheat);
        }

        // 2. G-Limit (G)
        if (readout.G0 > 0f)
        {
            float r = readout.G1 / readout.G0;
            bool mod = DeltaPercent(r) != 0;
            string g0 = readout.G0.ToString("F1", inv);
            string g1 = readout.G1.ToString("F1", inv);
            telemetryBuf[n++] = MakeEntry(2, "G-LIM",
                mod ? g0 + "->" + g1 + " G " + TuningCatalog.Percent(r) : g0 + " G",
                r, mod, TuningChannel.GLimit);
        }

        // 3. AoA Limiter & Paddle Override (deg)
        if (readout.HasFbw && readout.Aoa0 > 0f)
        {
            float r = readout.Aoa1 / readout.Aoa0;
            bool mod = readout.AoaPaddleUnlocked || DeltaPercent(r) != 0;
            string a0 = readout.Aoa0.ToString("F0", inv) + "°";
            string a1 = readout.Aoa1.ToString("F0", inv) + "°";
            string val = readout.AoaPaddleUnlocked ? a0 + "->" + a1 + " [OVRD]" : a0;
            telemetryBuf[n++] = MakeEntry(3, "AOA", val, r, mod, TuningChannel.AoaLimiter);
        }

        // 4. Roll Rate (deg/s)
        if (readout.Roll0 > 0f)
        {
            float r = readout.Roll1 / readout.Roll0;
            bool mod = DeltaPercent(r) != 0;
            string rl0 = readout.Roll0.ToString("F0", inv);
            string rl1 = readout.Roll1.ToString("F0", inv);
            telemetryBuf[n++] = MakeEntry(4, "ROLL",
                mod ? rl0 + "->" + rl1 + " °/s " + TuningCatalog.Percent(r) : rl0 + " °/s",
                r, mod, TuningChannel.RollRate);
        }

        // 5. Fuel Capacity (kg)
        if (readout.Fuel0 > 0f)
        {
            float r = readout.Fuel1 / readout.Fuel0;
            bool mod = DeltaPercent(r) != 0;
            string f0 = readout.Fuel0.ToString("F0", inv);
            string f1 = readout.Fuel1.ToString("F0", inv);
            telemetryBuf[n++] = MakeEntry(5, "FUEL",
                mod ? f0 + "->" + f1 + " kg " + TuningCatalog.Percent(r) : f0 + " kg",
                r, mod, TuningChannel.FuelCapacity);
        }

        // 6. Base Radar Cross Section (m^2)
        if (readout.Rcs0 > 0f)
        {
            float r = readout.Rcs1 / readout.Rcs0;
            bool mod = DeltaPercent(r) != 0;
            string fmt = readout.Rcs0 >= 10f ? "F1" : readout.Rcs0 >= 1f ? "F2" : "F3";
            string s0 = readout.Rcs0.ToString(fmt, inv);
            string s1 = readout.Rcs1.ToString(fmt, inv);
            telemetryBuf[n++] = MakeEntry(6, "RCS",
                mod ? s0 + "->" + s1 + " m² " + TuningCatalog.Percent(r) : s0 + " m²",
                r, mod, TuningChannel.Rcs);
        }

        // 7. Electrical Capacitance / Recharge
        if (readout.HasPowerSupply && readout.PowerCap0 > 0f)
        {
            float r = readout.PowerCap1 / readout.PowerCap0;
            bool mod = DeltaPercent(r) != 0;
            string fmt = readout.PowerCap0 >= 10f ? "F0" : "F1";
            string c0 = readout.PowerCap0.ToString(fmt, inv);
            string c1 = readout.PowerCap1.ToString(fmt, inv);
            telemetryBuf[n++] = MakeEntry(7, "CAP",
                mod ? c0 + "->" + c1 + " " + TuningCatalog.Percent(r) : c0 + " cap",
                r, mod, TuningChannel.PowerCap);
        }

        // 8. Fuel Burn Multiplier (prioritized automatically whenever modified)
        if (readout.Engines > 0)
        {
            float r = readout.Burn;
            bool mod = DeltaPercent(r) != 0;
            telemetryBuf[n++] = MakeEntry(8, "BURN",
                mod ? "100->" + Mathf.RoundToInt(r * 100f).ToString(inv) + "% " + TuningCatalog.Percent(r) : "100%",
                r, mod, TuningChannel.FuelBurn);
        }

        // 9. Throttle Spool Rate
        if (readout.Engines > 0 && readout.Spool0 > 0f)
        {
            float r = readout.Spool1 / readout.Spool0;
            bool mod = DeltaPercent(r) != 0;
            telemetryBuf[n++] = MakeEntry(9, "SPOOL",
                mod ? "100->" + Mathf.RoundToInt(r * 100f).ToString(inv) + "% " + TuningCatalog.Percent(r) : "100%",
                r, mod, TuningChannel.SpoolRate);
        }

        // 10. Pilot Sustained G-LOC Floor
        if (readout.HasPilotGloc && readout.GTolerance0 > 0f)
        {
            float r = readout.GTolerance1 / readout.GTolerance0;
            bool mod = DeltaPercent(r) != 0;
            string gt0 = readout.GTolerance0.ToString("F1", inv);
            string gt1 = readout.GTolerance1.ToString("F1", inv);
            telemetryBuf[n++] = MakeEntry(10, "G-TOL",
                mod ? gt0 + "->" + gt1 + " G " + TuningCatalog.Percent(r) : gt0 + " G",
                r, mod, TuningChannel.GTolerance);
        }

        return n;
    }

    private int SelectTelemetryEntries(int count)
    {
        int picked = 0;
        // Pass 1: always include every modified metric first.
        for (int i = 0; i < count && picked < TelemetrySlots; i++)
            if (telemetryBuf[i].Modified) telemetryPicked[picked++] = telemetryBuf[i];
        // Pass 2: fill remaining slots with unmodified core envelope channels in stable order.
        for (int i = 0; i < count && picked < TelemetrySlots; i++)
            if (!telemetryBuf[i].Modified) telemetryPicked[picked++] = telemetryBuf[i];
        // Insertion sort back into natural envelope order so rows never jump around on toggle.
        for (int i = 1; i < picked; i++)
        {
            TelemetryEntry cur = telemetryPicked[i];
            int j = i - 1;
            while (j >= 0 && telemetryPicked[j].Order > cur.Order)
            {
                telemetryPicked[j + 1] = telemetryPicked[j];
                j--;
            }
            telemetryPicked[j + 1] = cur;
        }
        return picked;
    }

    private static TelemetryEntry MakeEntry(int order, string label, string valueText, float ratio,
        bool modified, TuningChannel channel) =>
        new TelemetryEntry
        {
            Order = order,
            Label = label,
            ValueText = valueText,
            Ratio = ratio,
            Modified = modified,
            Tradeoff = modified && TuningCatalog.IsTradeoff(channel, ratio),
        };

    private static int DeltaPercent(float ratio) => Mathf.RoundToInt((ratio - 1f) * 100f);

    private static string FormatKn(float newtons)
    {
        float kn = newtons * 0.001f;
        return kn >= 20f ? Mathf.RoundToInt(kn).ToString(CultureInfo.InvariantCulture)
            : kn.ToString("F1", CultureInfo.InvariantCulture);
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
