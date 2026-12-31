using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// The background frame and coloured left edge shared by custom list rows and cards, painted from the row style for a state
/// such as hover, armed or caution; it holds no text.
/// </summary>
public sealed class AvRowChrome
{
    public AvFrame Frame { get; }
    public Image Rail { get; }

    public AvRowChrome(
        RectTransform parent,
        AvChamfer chamfer = default,
        bool withRail = true,
        string frameName = "Frame",
        string railName = "Rail")
    {
        Frame = AvFrame.Add(parent, frameName, chamfer);
        Frame.Stroke = 0f; Frame.Bracket = 0f;
        AvLay.Fill(Frame.rectTransform);
        Rail = withRail ? AvLay.Solid(parent, railName, Color.clear) : null;
    }

    /// <summary>The one look of a list row without a box: a hairline below it, a soft wash and a white underline when picked.</summary>
    public static void Flat(AvFrame frame, bool on = false, bool hover = false)
    {
        frame.Stroke = 0f;
        frame.Paint(on ? AvInk.Select.WithAlpha(hover ? .11f : .07f) : hover ? AvInk.Raised.WithAlpha(.45f) : Color.clear, Color.clear);
        frame.SetBottomBar(on ? 2f : 1f, on ? AvInk.Ink : AvInk.Hairline.WithAlpha(.34f));
    }

    public void Place(float height, float railInsetY = 0f, float railWidth = 2f)
    {
        if (Rail != null)
            AvLay.Place(Rail.rectTransform, 0f, railInsetY, railWidth, Mathf.Max(0f, height - 2f * railInsetY));
    }

    public void Paint(
        AvState state,
        string subState = null,
        bool activeRail = true,
        bool armedHoverBoost = false,
        string stylePrefix = "row")
    {
        AvStyle style = AvStyleHost.FuiStyle(stylePrefix, state, subState);
        Color edge = subState == "armed" && style.Border.HasValue ? AvStyleHost.Resolve(style.Border, Color.clear) : Color.clear;
        if (armedHoverBoost && edge.a > 0f) edge = Color.Lerp(edge, AvInk.Ink, .35f);
        Frame.Stroke = edge.a > 0f ? 1f : 0f;
        Frame.Paint(AvStyleHost.Resolve(style.Background, Color.clear), edge);
        if (Rail != null)
            Rail.color = activeRail ? AvStyleHost.Resolve(style.Rail, AvTheme.RailInfo) : Color.clear;
    }

    public void PaintCustom(Color fill, Color border, Color railColor)
    {
        Frame.Stroke = border.a > 0f ? 1f : 0f;
        Frame.Paint(fill, border);
        if (Rail != null) Rail.color = railColor;
    }
}

/// <summary>Draws a one-line caption and value pair of fixed height with an optional thin level bar below, such as the aircraft weight in the hangar.</summary>
public sealed class AvKeyValueRow : AvPart
{
    private const float Gap = 6f, ValueMinW = 72f;
    private readonly AvRowChrome chrome;
    private readonly Image bottomRule;
    private readonly TMP_Text key, value;
    private readonly Image meterTrack, meterFill;
    private readonly float rowHeight;
    private readonly bool recessed;
    private AvState state = AvState.Info;
    private float fill01 = -1f;
    private AvSlot lastSlot;
    private bool placed;

    public AvKeyValueRow(
        RectTransform parent,
        string keyText = "",
        bool withMeter = false,
        float height = 28f,
        AvChamfer chamfer = default,
        bool recessed = false)
    {
        this.recessed = recessed;
        rowHeight = Mathf.Max(18f, height);
        Rect = AvLay.Child(parent, "KeyValueRow");
        chrome = new AvRowChrome(Rect, chamfer, withRail: true);
        if (recessed)
        {
            chrome.Frame.Recessed = true;
            chrome.Frame.Shade = 0f;
            chrome.Frame.Stroke = 1f;
        }
        bottomRule = AvLay.Solid(Rect, "Rule", Color.clear);
        key = AvText.Make(Rect, "Key", AvTextRole.ProseSmall, keyText ?? "", TextAlignmentOptions.MidlineLeft);
        value = AvText.Make(Rect, "Value", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineRight);
        AvText.Fit(key, false);
        AvText.Fit(value, false);
        if (withMeter)
        {
            meterTrack = AvLay.Solid(Rect, "Track", Color.clear);
            meterFill = AvLay.Solid(Rect, "Fill", Color.clear);
        }
        Restyle();
    }

    public void Set(string keyText, string valueText, AvState nextState = AvState.Info, float nextFill01 = -1f)
    {
        bool changed = AvText.Set(key, keyText);
        changed |= AvText.Set(value, valueText);
        bool stateChanged = state != nextState;
        bool fillChanged = !Mathf.Approximately(fill01, nextFill01);
        state = nextState;
        fill01 = nextFill01;
        if (changed && placed) Place(lastSlot);
        else if (fillChanged && meterFill != null && placed) PlaceMeter(lastSlot);
        if (stateChanged) Restyle();
    }

    public override float Measure(float width) => rowHeight;

    public override void Place(AvSlot slot)
    {
        base.Place(slot);
        lastSlot = slot;
        placed = true;
        float padX = recessed ? 12f : 10f;
        float leftPad = recessed ? 14f : padX + 4f;
        float rightPad = recessed ? 14f : padX;
        AvLay.Place(bottomRule.rectTransform, 0f, slot.H - 1f, slot.W, 1f);
        bottomRule.gameObject.SetActive(!recessed);
        chrome.Place(slot.H, railInsetY: 5f);
        float innerW = Mathf.Max(1f, slot.W - leftPad - rightPad);
        float valW = Mathf.Min(Mathf.Max(ValueMinW, AvText.Width(value) + 4f), innerW * 0.55f);
        float keyW = Mathf.Max(1f, innerW - valW - Gap);
        float textH = meterTrack != null ? Mathf.Max(14f, slot.H - (recessed ? 12f : 7f)) : slot.H - 1f;
        float textY = recessed ? 2f : 0f;
        AvLay.Place(key.rectTransform, leftPad, textY, keyW, textH);
        AvLay.Place(value.rectTransform, slot.W - rightPad - valW, textY, valW, textH);
        PlaceMeter(slot);
    }

    private void PlaceMeter(AvSlot slot)
    {
        if (meterTrack == null || meterFill == null) return;
        bool hasFill = fill01 >= 0f && !float.IsNaN(fill01);
        AvLay.Show(meterTrack, hasFill);
        AvLay.Show(meterFill, hasFill);
        if (!hasFill) return;
        float left = recessed ? 14f : 14f;
        float right = recessed ? 14f : 10f;
        float barW = Mathf.Max(0f, slot.W - left - right);
        float barH = recessed ? 5f : 4f;
        float y = slot.H - (recessed ? 11f : 6f);
        AvLay.Place(meterTrack.rectTransform, left, y, barW, barH);
        AvLay.Place(meterFill.rectTransform, left, y, barW * Mathf.Clamp01(fill01), barH);
    }

    public override void Restyle()
    {
        if (recessed)
        {
            Color railCol = state == AvState.Caution || state == AvState.Danger ? AvInk.State(state) : Color.clear;
            chrome.PaintCustom(Color.clear, Color.clear, railCol);
            bottomRule.color = Color.clear;
            bottomRule.gameObject.SetActive(false);
        }
        else
        {
            chrome.Paint(state, activeRail: state == AvState.Caution || state == AvState.Danger || state == AvState.Ready);
            bottomRule.color = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        }
        key.color = recessed ? AvInk.Dim : AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary);
        value.color = state == AvState.Caution || state == AvState.Danger
            ? AvInk.State(state)
            : AvStyleHost.FuiInk("row-value", state, AvTheme.TextPrimary);
        if (meterTrack != null && meterFill != null)
        {
            meterTrack.color = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
            meterFill.color = AvStyleHost.FuiFill("metric-fill", state, AvTheme.Accent);
        }
    }
}
