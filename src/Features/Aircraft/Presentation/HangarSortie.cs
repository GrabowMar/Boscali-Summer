using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using NuclearOption.MissionEditorScripts.Buttons;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Horizontal bottom sortie command bar: identity, live telemetry, weight/fuel meters,
// acquisition actions, and FLY. Every figure is read from the native menu.
internal sealed class HangarSortie
{
    // Right-side reserve keeps HangarScreen.FreeRight / StageRight framing stable across layouts.
    internal const float RightReserve = 340f;
    internal const float Width = RightReserve;
    private const float MaxBarWidth = 1440f, WideThreshold = 1020f;
    private const float WideHeight = 72f, CompactHeight = 112f;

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

    private sealed class StatCell
    {
        public readonly AvFrame Frame;
        public readonly TMP_Text Key;
        public readonly TMP_Text Value;
        public AvState State;
        public string RawValue = "";

        public StatCell(RectTransform parent, string label)
        {
            Frame = AvFrame.Add(parent, "Stat_" + label, default);
            Frame.Radius = 0f;
            Frame.Stroke = 1f;
            Frame.Recessed = true;
            Frame.Shade = 0f;
            Frame.raycastTarget = false;
            Key = AvText.Make(Frame.rectTransform, "Key", AvTextRole.Micro, label, TextAlignmentOptions.MidlineLeft);
            Key.raycastTarget = false;
            AvText.Fit(Key, false);
            Value = AvText.Make(Frame.rectTransform, "Value", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineLeft);
            Value.raycastTarget = false;
            AvText.Fit(Value, false);
        }

        public void Place(float x, float y, float w, float h)
        {
            AvLay.Place(Frame.rectTransform, x, y, w, h);
            float inner = Mathf.Max(20f, w - 12f);
            float keyY = h >= 50f ? 6f : 4f;
            float valY = h >= 50f ? 22f : 18f;
            float valH = h >= 50f ? 26f : 24f;
            AvLay.Place(Key, 6f, keyY, inner, 15f);
            AvLay.Place(Value, 6f, valY, inner, valH);
            HangarCard.FitClip(Value, RawValue, inner);
        }

        public void SetKey(string label) => AvText.Set(Key, label);

        public void SetValue(string text, AvState state)
        {
            RawValue = text ?? "";
            State = state;
            float inner = Mathf.Max(20f, Frame.rectTransform.rect.width - 12f);
            if (Frame.rectTransform.rect.width > 1f) HangarCard.FitClip(Value, RawValue, inner);
            else AvText.Set(Value, RawValue);
            Restyle();
        }

        public void Restyle()
        {
            Color edge = State == AvState.Danger ? AvInk.State(AvState.Danger).WithAlpha(0.75f) : AvInk.Hairline.WithAlpha(0.45f);
            Color bar = State == AvState.Danger ? AvInk.State(AvState.Danger)
                : State == AvState.Ready ? AvInk.State(AvState.Ready)
                : State == AvState.Caution ? AvInk.State(AvState.Caution)
                : Color.clear;
            Frame.Paint(AvInk.Ground.WithAlpha(0.42f), edge);
            Frame.SetLeftBar(bar.a > 0f ? 2f : 0f, bar);
            Frame.SetTopSpecular(AvInk.Ink.WithAlpha(0.03f));
            Key.color = AvInk.Muted;
            Value.color = State == AvState.Danger ? AvInk.State(AvState.Danger)
                : State == AvState.Caution ? AvInk.State(AvState.Caution)
                : AvInk.Ink;
        }
    }

    private readonly HangarScreen screen;
    private readonly HangarConsole model;
    private readonly AircraftSelectionMenu menu;
    private readonly RectTransform holder;
    private readonly AvFrame barFrame, fuelFocusFrame;
    private readonly TMP_Text title, statusIcon, statusText;
    private readonly AvChip chip;
    private readonly StatCell[] stats = new StatCell[3];
    private readonly TMP_Text weightLbl, weightVal, fuelGlyph, fuelLbl, fuelVal;
    private readonly Image weightTrack, weightFill, fuelTrack, fuelFill, fuelThumb, fuelHit;
    private readonly Image[] fuelTicks = new Image[3];
    private readonly Image div1, div2, div3, divH;
    private readonly AvControl buy, request, sell, fly;

    private float barLeft, barWidth, barHeight = WideHeight;
    private float meterX, meterW, weightBarY, weightBarH, fuelBarY, fuelBarH;
    private float dealX, dealY, dealW, dealH;
    private float idX, idW;
    private bool compact, fuelHovered, fuelFocused, haveAircraft;
    private float weightLevel, fuelLevel;
    private bool overweightState;

    private float cachedValue = -1f, cachedGross = -1f, cachedMaxW = -1f, cachedFuelVal = -1f;
    private string cachedPrice = "", cachedTitle = "", cachedTwrLabel = "", cachedTwr = "", cachedRcs = "", cachedLoadoutVal = "";
    private string cachedGrossText = "", cachedFuelText = "", cachedFuelPct = "", cachedFuelWt = "", cachedStatusText = "";
    private int cachedOwned = -1, cachedRankReq = -1;
    private bool cachedLoan, cachedOverweight, cachedUnpaid, cachedFlyInteract, hasSortieSnap;
    private HangarAccess cachedAccess;
    private AvState cachedStatusState = AvState.Info;

    internal float TopEdge => HangarScreen.Bottom - barHeight;
    internal float BarLeft => barLeft;
    internal float BarWidth => barWidth;

    public HangarSortie(HangarScreen screen, HangarConsole model, AircraftSelectionMenu menu, AvTicker ticker)
    {
        this.screen = screen;
        this.model = model;
        this.menu = menu;

        holder = AvLay.Child(screen.Root, "Sortie");
        barFrame = AvFrame.Add(holder, "BarFrame", default);
        barFrame.Radius = 0f;
        barFrame.Stroke = 1f;
        barFrame.Shade = 0.045f;
        barFrame.raycastTarget = true;
        AvLay.Fill(barFrame.rectTransform);

        title = AvText.Make(holder, "Title", AvTextRole.Title);
        title.raycastTarget = false;
        AvText.Fit(title, false);

        chip = new AvChip(holder);
        chip.RightAlignPill = true;
        ticker.Register(chip);

        statusIcon = AvIcons.Make(holder, AvIcon.CircleCheck, 13f, Color.white);
        statusIcon.raycastTarget = false;
        statusText = AvText.Make(holder, "Status", AvTextRole.ProseSmall);
        statusText.raycastTarget = false;
        AvText.Fit(statusText, false);

        stats[0] = new StatCell(holder, MfdStrings.Hangar.StatTwr);
        stats[1] = new StatCell(holder, MfdStrings.Hangar.StatRadar);
        stats[2] = new StatCell(holder, MfdStrings.Hangar.StatStores);

        weightLbl = AvText.Make(holder, "WeightLabel", AvTextRole.Micro, MfdStrings.Hangar.Weight);
        weightLbl.raycastTarget = false;
        AvText.Fit(weightLbl, false);
        weightVal = AvText.Make(holder, "WeightValue", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
        weightVal.raycastTarget = false;
        AvText.Fit(weightVal, false);
        weightTrack = AvLay.Solid(holder, "WeightTrack", Color.clear);
        weightTrack.raycastTarget = false;
        weightFill = AvLay.Solid(holder, "WeightFill", Color.clear);
        weightFill.raycastTarget = false;

        fuelFocusFrame = AvFrame.Add(holder, "FuelFocus", default);
        fuelFocusFrame.Fill = false;
        fuelFocusFrame.Stroke = 1f;
        fuelFocusFrame.Bracket = 0f;
        fuelFocusFrame.Shade = 0f;
        fuelFocusFrame.raycastTarget = false;

        fuelGlyph = AvIcons.Make(holder, AvIcon.Fuel, 12f, Color.white);
        fuelGlyph.raycastTarget = false;
        fuelLbl = AvText.Make(holder, "FuelLabel", AvTextRole.Micro, MfdStrings.Hangar.Fuel);
        fuelLbl.raycastTarget = false;
        AvText.Fit(fuelLbl, false);
        fuelVal = AvText.Make(holder, "FuelValue", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
        fuelVal.raycastTarget = false;
        AvText.Fit(fuelVal, false);
        fuelTrack = AvLay.Solid(holder, "FuelTrack", Color.clear);
        fuelTrack.raycastTarget = false;
        fuelFill = AvLay.Solid(holder, "FuelFill", Color.clear);
        fuelFill.raycastTarget = false;
        for (int i = 0; i < fuelTicks.Length; i++)
        {
            fuelTicks[i] = AvLay.Solid(holder, "FuelTick" + i, Color.clear);
            fuelTicks[i].raycastTarget = false;
        }
        fuelThumb = AvLay.Solid(holder, "FuelThumb", Color.clear);
        fuelThumb.raycastTarget = false;
        fuelHit = AvLay.Solid(holder, "FuelHit", Color.clear);
        fuelHit.raycastTarget = true;
        var slide = fuelHit.gameObject.AddComponent<Slide>();
        slide.Moved = level => model.DragFuel(level);
        slide.Stepped = step => model.StepFuel(step);
        slide.Hovered = on => { fuelHovered = on; PlaceFuelLevel(); RestyleMeters(); };
        AvHit navHit = AvHit.On(fuelHit);
        navHit.FocusChanged = f => { fuelFocused = f; PlaceFuelLevel(); RestyleMeters(); };
        navHit.Adjust = dir => model.StepFuel(dir > 0f ? 1 : -1);
        AvTip.Set(fuelHit.rectTransform, MfdStrings.Hangar.FuelTip);

        div1 = AvLay.Solid(holder, "Div1", Color.clear);
        div1.raycastTarget = false;
        div2 = AvLay.Solid(holder, "Div2", Color.clear);
        div2.raycastTarget = false;
        div3 = AvLay.Solid(holder, "Div3", Color.clear);
        div3.raycastTarget = false;
        divH = AvLay.Solid(holder, "DivH", Color.clear);
        divH.raycastTarget = false;

        buy = screen.Control(holder, new AvControl.Spec(MfdStrings.Hangar.Purchase, () => Deal(menu.aircraftInventoryMenu.buyButton), AvButtonStyle.Primary));
        buy.SingleLine();
        buy.SetLabelRole(AvTextRole.Label);
        buy.SetLabelInsets(4f, 0f, 4f, 0f);
        request = screen.Control(holder, new AvControl.Spec(MfdStrings.Hangar.Requisition, () => Deal(menu.aircraftInventoryMenu.requestButton)));
        request.SingleLine();
        request.SetLabelRole(AvTextRole.Label);
        request.SetLabelInsets(4f, 0f, 4f, 0f);
        sell = screen.Control(holder, new AvControl.Spec(MfdStrings.Hangar.Sell, () => Deal(menu.aircraftInventoryMenu.sellButton), AvButtonStyle.Default));
        sell.SingleLine();
        sell.SetLabelRole(AvTextRole.Label);
        sell.SetLabelInsets(4f, 0f, 4f, 0f);
        AvLay.Show(sell, false);

        fly = screen.Control(holder, new AvControl.Spec(MfdStrings.Hangar.Fly, () => Deal(menu.flyButton), AvButtonStyle.Primary, AvIcon.Plane));
        fly.SingleLine();
        fly.SetLabelRole(AvTextRole.Headline);
        fly.SetGlyphSize(20f);
        fly.Glyph.rectTransform.sizeDelta = new Vector2(26f, 22f);
        fly.Cue = AvUiCue.Confirm;

        ticker.Register(new AvRestyleHook(Restyle));
        ticker.Add(-1, AvTickRate.Fast, Refresh);
        Restyle();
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

    public void Place(float deckLeft, float deckRight)
    {
        float span = Mathf.Max(320f, deckRight - deckLeft);
        barWidth = Mathf.Min(span, MaxBarWidth);
        barLeft = deckLeft + Mathf.Max(0f, (span - barWidth) * 0.5f);
        compact = barWidth < WideThreshold;
        barHeight = compact ? CompactHeight : WideHeight;
        AvLay.Place(holder, barLeft, HangarScreen.Bottom - barHeight, barWidth, barHeight);

        if (!compact) PlaceWide();
        else PlaceCompact();
        PlaceIdentityTexts();
        PlaceWeightLevel();
        PlaceFuelLevel();
        PlaceDeal();
        Restyle();
    }

    private void PlaceWide()
    {
        const float padX = 12f, gap = 12f;
        float usable = barWidth - 2f * padX - 4f * gap;
        float flyW = Mathf.Clamp(barWidth * 0.125f, 134f, 166f);
        float dealWLocal = Mathf.Clamp(barWidth * 0.155f, 152f, 206f);
        float telW = Mathf.Clamp(barWidth * 0.215f, 218f, 276f);
        idW = Mathf.Clamp(barWidth * 0.195f, 196f, 256f);
        meterW = Mathf.Max(160f, usable - flyW - dealWLocal - telW - idW);

        idX = padX;
        float x = idX + idW;
        AvLay.Show(div1, true);
        AvLay.Place(div1.rectTransform, x + gap * 0.5f, 11f, 1f, barHeight - 22f);
        x += gap;

        float cellGap = 4f;
        float cellW = (telW - cellGap * 2f) / 3f;
        for (int i = 0; i < stats.Length; i++)
            stats[i].Place(x + i * (cellW + cellGap), 9f, cellW, 54f);
        x += telW;

        AvLay.Show(div2, true);
        AvLay.Place(div2.rectTransform, x + gap * 0.5f, 11f, 1f, barHeight - 22f);
        x += gap;

        meterX = x;
        PlaceMeters(yWeight: 7f, hWeightTrack: 5f, yFuel: 36f, hFuelTrack: 6f, fuelHitTop: 44f, fuelHitH: 24f);
        x += meterW;

        AvLay.Show(div3, true);
        AvLay.Place(div3.rectTransform, x + gap * 0.5f, 11f, 1f, barHeight - 22f);
        x += gap;

        dealX = x;
        dealY = 9f;
        dealW = dealWLocal;
        dealH = 54f;
        x += dealWLocal + gap;

        AvLay.Show(divH, false);
        AvLay.Place(fly.Rect, x, 9f, flyW, 54f);
    }

    private void PlaceCompact()
    {
        const float padX = 10f, gap = 10f;
        float usable = barWidth - 2f * padX - 2f * gap;
        idW = Mathf.Floor(usable * 0.32f);
        float telW = Mathf.Floor(usable * 0.31f);
        meterW = Mathf.Max(140f, usable - idW - telW);

        idX = padX;
        float x = idX + idW;
        AvLay.Show(div1, true);
        AvLay.Place(div1.rectTransform, x + gap * 0.5f, 10f, 1f, 44f);
        x += gap;

        float cellGap = 4f;
        float cellW = (telW - cellGap * 2f) / 3f;
        for (int i = 0; i < stats.Length; i++)
            stats[i].Place(x + i * (cellW + cellGap), 9f, cellW, 46f);
        x += telW;

        AvLay.Show(div2, true);
        AvLay.Place(div2.rectTransform, x + gap * 0.5f, 10f, 1f, 44f);
        x += gap;

        meterX = x;
        PlaceMeters(yWeight: 7f, hWeightTrack: 4f, yFuel: 31f, hFuelTrack: 5f, fuelHitTop: 38f, fuelHitH: 20f);

        AvLay.Show(div3, false);
        AvLay.Show(divH, true);
        AvLay.Place(divH.rectTransform, padX, 60f, barWidth - 2f * padX, 1f);

        float row2W = barWidth - 2f * padX - gap;
        dealX = padX;
        dealY = 66f;
        dealW = Mathf.Floor(row2W * 0.56f);
        dealH = 38f;
        float flyW = row2W - dealW;
        AvLay.Place(fly.Rect, dealX + dealW + gap, 66f, flyW, 38f);
    }

    private void PlaceMeters(float yWeight, float hWeightTrack, float yFuel, float hFuelTrack, float fuelHitTop, float fuelHitH)
    {
        float wLblW = Mathf.Clamp(AvText.Width(weightLbl) + 4f, 42f, meterW * 0.34f);
        AvLay.Place(weightLbl, meterX, yWeight, wLblW, 16f);
        AvLay.Place(weightVal, meterX + wLblW + 4f, yWeight, Mathf.Max(40f, meterW - wLblW - 4f), 16f);
        weightBarY = yWeight + 18f;
        weightBarH = hWeightTrack;
        AvLay.Place(weightTrack.rectTransform, meterX, weightBarY, meterW, weightBarH);

        AvLay.Place(fuelGlyph.rectTransform, meterX, yFuel + 2f, 12f, 12f);
        float fLblW = Mathf.Clamp(AvText.Width(fuelLbl) + 4f, 34f, meterW * 0.28f);
        AvLay.Place(fuelLbl, meterX + 16f, yFuel, fLblW, 16f);
        AvLay.Place(fuelVal, meterX + 20f + fLblW, yFuel, Mathf.Max(40f, meterW - 20f - fLblW), 16f);
        fuelBarY = yFuel + 19f;
        fuelBarH = hFuelTrack;
        AvLay.Place(fuelTrack.rectTransform, meterX, fuelBarY, meterW, fuelBarH);
        for (int i = 0; i < fuelTicks.Length; i++)
            AvLay.Place(fuelTicks[i].rectTransform, meterX + meterW * ((i + 1) * 0.25f) - 0.5f, fuelBarY - 1f, 1f, fuelBarH + 2f);
        AvLay.Place(fuelFocusFrame.rectTransform, meterX - 3f, yFuel - 2f, meterW + 6f, (fuelBarY + fuelBarH) - yFuel + 5f);
        AvLay.Place(fuelHit.rectTransform, meterX, fuelHitTop, meterW, fuelHitH);

        if (cachedGrossText.Length > 0) HangarCard.FitClip(weightVal, cachedGrossText, Mathf.Max(40f, meterW - wLblW - 4f));
        if (cachedFuelText.Length > 0) HangarCard.FitClip(fuelVal, cachedFuelText, Mathf.Max(40f, meterW - 20f - fLblW));
    }

    private void PlaceIdentityTexts()
    {
        if (idW <= 1f) return;
        float topY = compact ? 8f : 10f;
        float chipW = Mathf.Clamp(chip.PreferredWidth, 48f, Mathf.Min(92f, idW * 0.44f));
        chip.Place(new AvSlot(idX + idW - chipW, topY + 1f, chipW, 20f));
        float titleW = Mathf.Max(40f, idW - chipW - 8f);
        AvLay.Place(title, idX, topY, titleW, 22f);
        if (cachedTitle.Length > 0) HangarCard.FitClip(title, cachedTitle, titleW);

        float stY = compact ? 33f : 39f;
        AvLay.Place(statusIcon.rectTransform, idX, stY + 4f, 13f, 13f);
        float stW = Mathf.Max(40f, idW - 18f);
        AvLay.Place(statusText, idX + 18f, stY, stW, 21f);
        if (cachedStatusText.Length > 0) HangarCard.FitClip(statusText, cachedStatusText, stW);
    }

    private void PlaceDeal()
    {
        if (dealW <= 1f) return;
        if (haveAircraft)
        {
            float sellH = compact ? dealH : 42f;
            float sellY = compact ? dealY : dealY + (dealH - sellH) * 0.5f;
            AvLay.Place(sell.Rect, dealX, sellY, dealW, sellH);
        }
        else if (compact)
        {
            const float gap = 6f;
            float buyW = Mathf.Floor((dealW - gap) * 0.55f);
            float reqW = dealW - gap - buyW;
            AvLay.Place(buy.Rect, dealX, dealY, buyW, dealH);
            AvLay.Place(request.Rect, dealX + buyW + gap, dealY, reqW, dealH);
        }
        else
        {
            AvLay.Place(buy.Rect, dealX, dealY, dealW, 26f);
            AvLay.Place(request.Rect, dealX, dealY + 29f, dealW, 25f);
        }
    }

    private void PlaceWeightLevel()
    {
        if (meterW <= 1f) return;
        AvLay.Place(weightFill.rectTransform, meterX, weightBarY, meterW * Mathf.Clamp01(weightLevel), weightBarH);
    }

    private void PlaceFuelLevel()
    {
        if (meterW <= 1f) return;
        float clamped = Mathf.Clamp01(fuelLevel);
        bool hot = fuelHovered || fuelFocused;
        float thumbW = hot ? 7f : 5f;
        float thumbH = hot ? fuelBarH + 10f : fuelBarH + 7f;
        AvLay.Place(fuelFill.rectTransform, meterX, fuelBarY, meterW * clamped, fuelBarH);
        AvLay.Place(fuelThumb.rectTransform, meterX + (meterW - thumbW) * clamped, fuelBarY + fuelBarH * 0.5f - thumbH * 0.5f, thumbW, thumbH);
    }

    private void Restyle()
    {
        AvStyle c = AvStyleHost.FuiStyle("console");
        float a = Mathf.Clamp(AvConsoleLook.Opacity * 0.96f, 0.40f, 0.98f);
        Color back = AvStyleHost.Resolve(c.Background, AvTheme.SurfaceInert).WithAlpha(a);
        Color edge = AvStyleHost.Resolve(c.Border, AvTheme.Frame);
        Color bar = AvInk.State(cachedStatusState == AvState.Info ? AvState.Ready : cachedStatusState);
        if (cachedStatusState == AvState.Info) bar = AvInk.Select;
        barFrame.Paint(back, edge);
        barFrame.SetLeftBar(3f, bar);
        barFrame.SetBracket(6f, AvInk.Select.WithAlpha(0.45f));
        barFrame.SetTopSpecular(AvInk.Ink.WithAlpha(0.09f));

        title.color = AvInk.Ink;
        Color stColor = cachedStatusState == AvState.Danger ? AvInk.State(AvState.Danger)
            : cachedStatusState == AvState.Caution ? AvInk.State(AvState.Caution)
            : cachedStatusState == AvState.Ready ? AvInk.State(AvState.Ready)
            : AvInk.Dim;
        statusIcon.color = stColor;
        statusText.color = cachedStatusState == AvState.Ready ? AvInk.Dim : stColor;

        Color divCol = AvInk.Hairline.WithAlpha(0.55f);
        div1.color = div2.color = div3.color = divH.color = divCol;
        for (int i = 0; i < stats.Length; i++) stats[i].Restyle();
        RestyleMeters();
        buy.Restyle();
        request.Restyle();
        sell.Restyle();
        fly.Restyle();
    }

    private void RestyleMeters()
    {
        weightLbl.color = AvInk.Muted;
        weightVal.color = overweightState ? AvInk.State(AvState.Danger) : AvInk.Ink;
        weightTrack.color = AvInk.Frame.WithAlpha(0.52f);
        weightFill.color = overweightState ? AvInk.State(AvState.Danger) : AvInk.State(AvState.Ready);

        bool hot = fuelHovered || fuelFocused;
        fuelFocusFrame.Stroke = fuelFocused ? 1f : 0f;
        fuelFocusFrame.Paint(Color.clear, fuelFocused ? AvInk.Select.WithAlpha(0.75f) : Color.clear);
        fuelGlyph.color = hot ? AvInk.Select : AvInk.Dim;
        fuelLbl.color = hot ? AvInk.Ink : AvInk.Muted;
        fuelVal.color = AvInk.Ink;
        fuelTrack.color = AvInk.Frame.WithAlpha(0.62f);
        fuelFill.color = AvInk.Select;
        for (int i = 0; i < fuelTicks.Length; i++) fuelTicks[i].color = AvInk.Ground.WithAlpha(0.65f);
        fuelThumb.color = hot ? AvInk.Select : AvInk.Ink;
    }

    public void Refresh()
    {
        AircraftDefinition type = model.Definition;
        AircraftInventoryMenu inventory = menu.aircraftInventoryMenu;
        if (type == null || inventory == null || menu.localPlayer == null || menu.aircraftInfo == null) return;

        bool idMoved = false;
        string unitName = type.unitName ?? "";
        if (!hasSortieSnap || unitName != cachedTitle)
        {
            cachedTitle = unitName;
            AvTip.Set(title.rectTransform, unitName);
            idMoved = true;
        }

        bool overweight = menu.overWeight.enabled, unpaid = menu.loadoutUnaffordable.enabled;
        string twrLbl = menu.TWRLabel.text, twrTxt = menu.TWR.text, rcsTxt = menu.RCS.text, lvTxt = menu.loadoutValue.text;
        if (!hasSortieSnap || twrLbl != cachedTwrLabel) { cachedTwrLabel = twrLbl; stats[0].SetKey(twrLbl); }
        if (!hasSortieSnap || twrTxt != cachedTwr || overweight != cachedOverweight)
        {
            cachedTwr = twrTxt;
            AvState twrState = overweight ? AvState.Danger : AvState.Info;
            if (!overweight && float.TryParse(twrTxt, NumberStyles.Float, CultureInfo.InvariantCulture, out float twrVal))
                twrState = twrVal >= 1.0f ? AvState.Ready : twrVal < 0.7f ? AvState.Danger : AvState.Caution;
            stats[0].SetValue(twrTxt, twrState);
        }
        if (!hasSortieSnap || rcsTxt != cachedRcs) { cachedRcs = rcsTxt; stats[1].SetValue(FormatRcs(rcsTxt), AvState.Info); }
        if (!hasSortieSnap || lvTxt != cachedLoadoutVal || unpaid != cachedUnpaid)
        {
            cachedLoadoutVal = lvTxt;
            cachedUnpaid = unpaid;
            stats[2].SetValue(lvTxt, unpaid ? AvState.Danger : AvState.Info);
        }

        string gwTxt = menu.grossWeight.text ?? "";
        float gw = menu.cachedGrossWeight, maxW = menu.aircraftInfo.maxWeight;
        if (!hasSortieSnap || gwTxt != cachedGrossText || overweight != cachedOverweight || !Mathf.Approximately(gw, cachedGross) || !Mathf.Approximately(maxW, cachedMaxW))
        {
            cachedGrossText = gwTxt;
            cachedOverweight = overweight;
            overweightState = overweight;
            cachedGross = gw;
            cachedMaxW = maxW;
            weightLevel = maxW > 0f ? Mathf.Clamp01(gw / maxW) : 0f;
            float wLblW = Mathf.Clamp(AvText.Width(weightLbl) + 4f, 42f, Mathf.Max(42f, meterW * 0.34f));
            if (meterW > 1f) HangarCard.FitClip(weightVal, gwTxt, Mathf.Max(40f, meterW - wLblW - 4f));
            else AvText.Set(weightVal, gwTxt);
            PlaceWeightLevel();
            RestyleMeters();
        }

        Slider level = menu.fuelLevel;
        string fpTxt = menu.fuelPercentage.text ?? "", fwTxt = menu.fuelWeight.text ?? "";
        float fv = level.value;
        if (!hasSortieSnap || fpTxt != cachedFuelPct || fwTxt != cachedFuelWt || !Mathf.Approximately(fv, cachedFuelVal))
        {
            cachedFuelPct = fpTxt;
            cachedFuelWt = fwTxt;
            cachedFuelVal = fv;
            cachedFuelText = MfdStrings.Hangar.FuelReadout(fpTxt, fwTxt);
            fuelLevel = Mathf.InverseLerp(level.minValue, level.maxValue, fv);
            float fLblW = Mathf.Clamp(AvText.Width(fuelLbl) + 4f, 34f, Mathf.Max(34f, meterW * 0.28f));
            if (meterW > 1f) HangarCard.FitClip(fuelVal, cachedFuelText, Mathf.Max(40f, meterW - 20f - fLblW));
            else AvText.Set(fuelVal, cachedFuelText);
            PlaceFuelLevel();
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
            haveAircraft = access is HangarAccess.Owned or HangarAccess.OnLoan;
            AvLay.Show(sell, haveAircraft);
            AvLay.Show(buy, !haveAircraft);
            AvLay.Show(request, !haveAircraft);
            buy.Label = MfdStrings.Hangar.PurchaseFor(cachedPrice);
            sell.Label = loan ? MfdStrings.Hangar.ReturnLoan : MfdStrings.Hangar.SellFor(cachedPrice);
            PlaceDeal();
            idMoved = true;
        }
        Mirror(buy, inventory.buyButton, inventory.buyButtonHoverText);
        Mirror(request, inventory.requestButton, inventory.requestButtonHoverText);
        Mirror(sell, inventory.sellButton, inventory.sellButtonHoverText);

        bool canFly = menu.flyButton.interactable;
        (string text, AvState state) = model.Status();
        if (!hasSortieSnap || canFly != cachedFlyInteract || text != cachedStatusText || state != cachedStatusState)
        {
            cachedFlyInteract = canFly;
            cachedStatusText = text ?? "";
            cachedStatusState = state;
            fly.Interactable = canFly;
            AvIcons.Set(statusIcon, state == AvState.Ready ? AvIcon.CircleCheck : state == AvState.Info ? AvIcon.InfoCircle : AvIcon.AlertTriangle, 13f);
            AvTip.Set(statusText.rectTransform, cachedStatusText);
            AvTip.Set(fly.Rect, canFly ? MfdStrings.Hangar.FlyTip : cachedStatusText);
            idMoved = true;
            Restyle();
        }
        if (idMoved) PlaceIdentityTexts();
        hasSortieSnap = true;
    }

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
        if (float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        return raw;
    }
}
