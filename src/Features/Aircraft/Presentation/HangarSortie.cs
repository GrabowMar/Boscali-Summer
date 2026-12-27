using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using NuclearOption.MissionEditorScripts.Buttons;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Presentation;

// The bottom right corner: what the choices add up to, the fuel, how to get the aircraft, and FLY.
// Every figure is read from the native menu, which stays the one that calculates it.
internal sealed class HangarSortie
{
    internal const float Width = 340f;
    // The status line may need two lines. It always gets the room, so the card never jumps.
    private const float FlyHeight = 56f, Gap = 6f, StatusHeight = 36f;

    // Follows the pointer from the press on, also outside the bar.
    private sealed class Slide : MonoBehaviour, IPointerDownHandler, IDragHandler, IScrollHandler, IPointerEnterHandler, IPointerExitHandler
    {
        public Action<float> Moved;
        public Action<int> Stepped;
        public Action<bool> Hovered;

        public void OnPointerDown(PointerEventData e) => Follow(e);
        public void OnDrag(PointerEventData e) => Follow(e);
        public void OnScroll(PointerEventData e) => Stepped(e.scrollDelta.y > 0f ? 1 : -1);
        public void OnPointerEnter(PointerEventData e) => Hovered?.Invoke(true);
        public void OnPointerExit(PointerEventData e) => Hovered?.Invoke(false);

        private void Follow(PointerEventData e)
        {
            var bar = (RectTransform)transform;
            if (e.button == PointerEventData.InputButton.Left &&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(bar, e.position, e.pressEventCamera, out Vector2 at))
                Moved(Mathf.InverseLerp(bar.rect.xMin, bar.rect.xMax, at.x));
        }
    }

    private sealed class FuelBar : AvPart
    {
        private readonly AvFrame frame;
        private readonly TMP_Text glyph, label, value;
        private readonly Image hit, track, fill, thumb;
        private readonly Image[] ticks = new Image[3];
        private float level, width;
        private bool hovered, focused;

        public FuelBar(RectTransform parent, Action<float> moved, Action<int> stepped)
        {
            Rect = AvLay.Child(parent, "Fuel");
            frame = AvFrame.Add(Rect, "Back", default);
            frame.Radius = 0f;
            frame.Stroke = 1f;
            frame.Recessed = true;
            frame.Shade = 0f;
            frame.raycastTarget = false;
            AvLay.Fill(frame.rectTransform);
            glyph = AvIcons.Make(Rect, AvIcon.Fuel, 14f, Color.white);
            glyph.raycastTarget = false;
            label = AvText.Make(Rect, "Label", AvTextRole.ProseSmall, MfdStrings.Hangar.Fuel);
            label.raycastTarget = false;
            AvText.Fit(label, false);
            value = AvText.Make(Rect, "Value", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineRight);
            value.raycastTarget = false;
            AvText.Fit(value, false);
            track = AvLay.Solid(Rect, "Track", Color.clear);
            track.raycastTarget = false;
            fill = AvLay.Solid(Rect, "Fill", Color.clear);
            fill.raycastTarget = false;
            for (int i = 0; i < ticks.Length; i++)
            {
                ticks[i] = AvLay.Solid(Rect, "Tick" + i, Color.clear);
                ticks[i].raycastTarget = false;
            }
            thumb = AvLay.Solid(Rect, "Thumb", Color.clear);
            thumb.raycastTarget = false;
            hit = AvLay.Solid(Rect, "Hit", Color.clear);
            hit.raycastTarget = true;
            var slide = hit.gameObject.AddComponent<Slide>();
            slide.Moved = moved;
            slide.Stepped = stepped;
            slide.Hovered = on => { hovered = on; PlaceLevel(); Restyle(); };
            AvHit navHit = AvHit.On(hit);
            navHit.FocusChanged = f => { focused = f; PlaceLevel(); Restyle(); };
            navHit.Adjust = dir => stepped(dir > 0f ? 1 : -1);
            AvTip.Set(Rect, MfdStrings.Hangar.FuelTip);
            Restyle();
        }

        public void Set(string text, float level01)
        {
            AvText.Set(value, text);
            if (Mathf.Approximately(level, level01)) return;
            level = level01;
            PlaceLevel();
        }

        public override float Measure(float w) => 54f;

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            width = slot.W - 28f;
            float labelW = Mathf.Clamp(AvText.Width(label) + 4f, 48f, Mathf.Min(116f, width * 0.38f));
            AvLay.Place(glyph.rectTransform, 12f, 8f, 14f, 14f);
            AvLay.Place(label, 30f, 4f, labelW, 22f);
            AvLay.Place(value, 34f + labelW, 4f, Mathf.Max(40f, slot.W - 48f - labelW), 22f);
            AvLay.Place(track.rectTransform, 14f, 34f, width, 7f);
            for (int i = 0; i < ticks.Length; i++)
                AvLay.Place(ticks[i].rectTransform, 14f + width * ((i + 1) * 0.25f) - 0.5f, 33f, 1f, 9f);
            AvLay.Place(hit.rectTransform, 14f, 23f, width, 28f);
            PlaceLevel();
        }

        private void PlaceLevel()
        {
            bool hot = hovered || focused;
            float thumbW = hot ? 8f : 6f;
            float thumbH = hot ? 21f : 18f;
            AvLay.Place(fill.rectTransform, 14f, 34f, width * level, 7f);
            AvLay.Place(thumb.rectTransform, 14f + (width - thumbW) * level, 37.5f - thumbH * 0.5f, thumbW, thumbH);
        }

        public override void Restyle()
        {
            bool hot = hovered || focused;
            frame.Paint(AvInk.Ground.WithAlpha(.45f), focused ? AvInk.Select : hot ? AvInk.Frame : AvInk.Hairline.WithAlpha(.48f));
            frame.SetTopSpecular(AvInk.Ink.WithAlpha(0.04f));
            glyph.color = hot ? AvInk.Select : AvInk.Dim;
            label.color = hot ? AvInk.Ink : AvInk.Dim;
            value.color = AvInk.Ink;
            track.color = AvInk.Frame.WithAlpha(.72f);
            fill.color = AvInk.Select;
            for (int i = 0; i < ticks.Length; i++) ticks[i].color = AvInk.Ground.WithAlpha(.65f);
            thumb.color = hot ? AvInk.Select : AvInk.Ink;
        }
    }

    private readonly HangarScreen screen;
    private readonly HangarConsole model;
    private readonly AircraftSelectionMenu menu;
    private readonly AvConsole console;
    private readonly AvChip chip;
    private readonly AvStatRow figures;
    private readonly AvKeyValueRow weight;
    private readonly FuelBar fuel;
    private readonly AvButtonGrid deal;
    private readonly AvControl buy, request, sell, fly;
    private readonly RectTransform holder;
    private float height, cachedValue = -1f, cachedGross = -1f, cachedMaxW = -1f, cachedFuelVal = -1f;
    private string cachedPrice = "", cachedTitle = "", cachedTwrLabel = "", cachedTwr = "", cachedRcs = "", cachedLoadoutVal = "", cachedGrossText = "", cachedFuelPct = "", cachedFuelWt = "", cachedStatusText = "";
    private int cachedOwned = -1, cachedRankReq = -1;
    private bool cachedLoan, cachedOverweight, cachedUnpaid, cachedFlyInteract, hasSortieSnap;
    private HangarAccess cachedAccess;
    private AvState cachedStatusState;

    public HangarSortie(HangarScreen screen, HangarConsole model, AircraftSelectionMenu menu, AvTicker ticker)
    {
        this.screen = screen;
        this.model = model;
        this.menu = menu;
        holder = AvLay.Child(screen.Root, "Sortie");
        console = AvConsole.Build(holder, "hangar-sortie", "", 1, Width, 300f);
        console.Footer.Telemetry = false;
        console.Footer.MinHeight = 34f;
        HangarScreen.Ground(console);
        chip = console.Chips(1)[0];
        AvFlow flow = console.Page(0);
        figures = flow.Add(new AvStatRow(flow.Content, MfdStrings.Hangar.StatTwr, MfdStrings.Hangar.StatRadar, MfdStrings.Hangar.StatStores));
        weight = flow.Add(new AvKeyValueRow(flow.Content, MfdStrings.Hangar.Weight, withMeter: true, height: 42f, recessed: true));
        fuel = flow.Add(new FuelBar(flow.Content, level => model.DragFuel(level), step => model.StepFuel(step)));
        deal = flow.Add(new AvButtonGrid(flow.Content, 2, 36f));
        buy = deal.Add(new AvControl.Spec(MfdStrings.Hangar.Purchase, () => Deal(menu.aircraftInventoryMenu.buyButton), AvButtonStyle.Primary));
        request = deal.Add(new AvControl.Spec(MfdStrings.Hangar.Requisition, () => Deal(menu.aircraftInventoryMenu.requestButton)));
        sell = deal.Add(new AvControl.Spec(MfdStrings.Hangar.Sell, () => Deal(menu.aircraftInventoryMenu.sellButton), AvButtonStyle.Default), 2);
        // Buying and selling never show together. Measured with both, the card would keep an empty row.
        AvLay.Show(sell, false);
        console.Finish();
        fly = screen.Control(holder, new AvControl.Spec(MfdStrings.Hangar.Fly, () => Deal(menu.flyButton), AvButtonStyle.Primary, AvIcon.Plane));
        fly.SetLabelRole(AvTextRole.Headline);
        fly.SetGlyphSize(22f);
        fly.Glyph.rectTransform.sizeDelta = new Vector2(30f, 26f);
        fly.Cue = AvUiCue.Confirm;
        console.Ticker.Add(0, AvTickRate.Fast, Refresh);
    }

    internal void PressFly()
    {
        if (fly != null && fly.Interactable) Deal(menu.flyButton);
    }

    private void Deal(Button native)
    {
        model.Adopt();
        HangarConsole.Press(native);
        screen.Refresh();
    }

    public void Place()
    {
        height = 46f + 6f + console.Page(0).ContentHeight + StatusHeight;
        console.SetHeight(height);
        AvLay.Place(holder, screen.FreeRight, HangarScreen.Bottom - height - Gap - FlyHeight, Width, height + Gap + FlyHeight);
        AvLay.Place(fly.Rect, 0f, height + Gap, Width, FlyHeight);
    }

    public void Refresh()
    {
        AircraftDefinition type = model.Definition;
        AircraftInventoryMenu inventory = menu.aircraftInventoryMenu;
        if (type == null || inventory == null || menu.localPlayer == null || menu.aircraftInfo == null) return;
        string unitName = type.unitName;
        if (!hasSortieSnap || unitName != cachedTitle) { cachedTitle = unitName; console.SetTitle(unitName); }

        bool overweight = menu.overWeight.enabled, unpaid = menu.loadoutUnaffordable.enabled;
        string twrLbl = menu.TWRLabel.text, twrTxt = menu.TWR.text, rcsTxt = menu.RCS.text, lvTxt = menu.loadoutValue.text;
        if (!hasSortieSnap || twrLbl != cachedTwrLabel) { cachedTwrLabel = twrLbl; figures.SetKey(0, twrLbl); }
        if (!hasSortieSnap || twrTxt != cachedTwr || overweight != cachedOverweight)
        {
            cachedTwr = twrTxt;
            AvState twrState = overweight ? AvState.Danger : AvState.Info;
            if (!overweight && float.TryParse(twrTxt, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float twrVal))
                twrState = twrVal >= 1.0f ? AvState.Ready : twrVal < 0.7f ? AvState.Danger : AvState.Caution;
            figures.Set(0, twrTxt, null, twrState);
        }
        if (!hasSortieSnap || rcsTxt != cachedRcs) { cachedRcs = rcsTxt; figures.Set(1, FormatRcs(rcsTxt), null, AvState.Info); }
        if (!hasSortieSnap || lvTxt != cachedLoadoutVal || unpaid != cachedUnpaid)
        {
            cachedLoadoutVal = lvTxt;
            cachedUnpaid = unpaid;
            figures.Set(2, lvTxt, null, unpaid ? AvState.Danger : AvState.Info);
        }
        string gwTxt = menu.grossWeight.text;
        float gw = menu.cachedGrossWeight, maxW = menu.aircraftInfo.maxWeight;
        if (!hasSortieSnap || gwTxt != cachedGrossText || overweight != cachedOverweight || !Mathf.Approximately(gw, cachedGross) || !Mathf.Approximately(maxW, cachedMaxW))
        {
            cachedGrossText = gwTxt;
            cachedOverweight = overweight;
            cachedGross = gw;
            cachedMaxW = maxW;
            weight.Set(MfdStrings.Hangar.Weight, gwTxt, overweight ? AvState.Danger : AvState.Ready,
                maxW > 0f ? Mathf.Clamp01(gw / maxW) : -1f);
        }
        Slider level = menu.fuelLevel;
        string fpTxt = menu.fuelPercentage.text, fwTxt = menu.fuelWeight.text;
        float fv = level.value;
        if (!hasSortieSnap || fpTxt != cachedFuelPct || fwTxt != cachedFuelWt || !Mathf.Approximately(fv, cachedFuelVal))
        {
            cachedFuelPct = fpTxt;
            cachedFuelWt = fwTxt;
            cachedFuelVal = fv;
            fuel.Set(MfdStrings.Hangar.FuelReadout(fpTxt, fwTxt), Mathf.InverseLerp(level.minValue, level.maxValue, fv));
        }

        int owned = menu.localPlayer.OwnedAirframeTypeCount(type, true);
        bool loan = menu.localPlayer.PossessesReservedAirframe(type);
        int rankReq = type.aircraftParameters.rankRequired;
        HangarAccess access = HangarAccessRules.Of(owned, loan, type.value, menu.localPlayer.Allocation, menu.localPlayer.PlayerRank, rankReq);
        bool priceChanged = !hasSortieSnap || type.value != cachedValue;
        if (priceChanged)
        {
            cachedValue = type.value;
            cachedPrice = UnitConverter.ValueReading(type.value);
        }
        if (!hasSortieSnap || priceChanged || access != cachedAccess || owned != cachedOwned || loan != cachedLoan || rankReq != cachedRankReq)
        {
            cachedAccess = access;
            cachedOwned = owned;
            cachedLoan = loan;
            cachedRankReq = rankReq;
            chip.Set(MfdStrings.Hangar.AccessBadge((int)access, owned, cachedPrice, rankReq), HangarConsole.StateOf(access));
            bool have = access is HangarAccess.Owned or HangarAccess.OnLoan;
            bool changed = sell.gameObject.activeSelf != have;
            AvLay.Show(sell, have);
            AvLay.Show(buy, !have);
            AvLay.Show(request, !have);
            if (changed) deal.Changed();
            buy.Label = MfdStrings.Hangar.PurchaseFor(cachedPrice);
            sell.Label = loan ? MfdStrings.Hangar.ReturnLoan : MfdStrings.Hangar.SellFor(cachedPrice);
        }
        Mirror(buy, inventory.buyButton, inventory.buyButtonHoverText);
        Mirror(request, inventory.requestButton, inventory.requestButtonHoverText);
        Mirror(sell, inventory.sellButton, inventory.sellButtonHoverText);

        bool canFly = menu.flyButton.interactable;
        (string text, AvState state) = model.Status();
        if (!hasSortieSnap || canFly != cachedFlyInteract || text != cachedStatusText || state != cachedStatusState)
        {
            cachedFlyInteract = canFly;
            cachedStatusText = text;
            cachedStatusState = state;
            fly.Interactable = canFly;
            console.Footer.Set(text, state);
            AvTip.Set(fly.Rect, canFly ? MfdStrings.Hangar.FlyTip : text);
        }
        hasSortieSnap = true;
    }

    // Same state and the same explanation as the native button it presses.
    private static void Mirror(AvControl control, Button native, ShowHoverText why)
    {
        bool canUse = native != null && native.enabled && native.interactable;
        control.Interactable = canUse;
        string tip = why != null ? why.showText : "";
        if (!canUse && string.IsNullOrWhiteSpace(tip)) tip = MfdStrings.Hangar.ActionUnavailable;
        AvTip.Set(control.Rect, tip);
    }

    private static string FormatRcs(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return raw;
        if (float.TryParse(raw.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float value))
            return value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        return raw;
    }
}
