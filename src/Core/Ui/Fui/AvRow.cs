using System;
using System.Collections.Generic;
using Cysharp.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Draws a list line with name, second line, value at the right, a state-coloured left edge and action buttons (three at
/// most) that move below the text when the panel is narrow.
/// </summary>
public sealed class AvRow : AvPart
{
    private const float PadX = 10f, PadY = 7f, ValueMaxW = 88f, TrailW = 56f, ColumnGap = 8f, BadgeW = 22f;
    private readonly AvFrame frame;
    private readonly Image rail, bottomRule;
    private readonly TMP_Text name, sub, value;
    private readonly AvHit hit;
    private readonly List<AvControl> trailing = new List<AvControl>(3);
    private AvState state = AvState.Info;
    private bool hover, armed, badgeSlot, interactable = true, dense;
    private AvSlot lastSlot;
    private bool placed;
    private ulong lastValueHash;
    private bool hasValueText;
    private int styledLook = -1, styledGen = -1, styledTrailing = -1;

    public AvRow(RectTransform parent, Action onClick = null)
    {
        Rect = AvLay.Child(parent, "Row");
        frame = AvFrame.Add(Rect, "Frame", default);
        frame.Radius = 0f; frame.Stroke = 0f; frame.Bracket = 0f;
        AvLay.Fill(frame.rectTransform);
        bottomRule = AvLay.Solid(Rect, "Rule", Color.clear);
        rail = AvLay.Solid(Rect, "Rail", Color.clear);
        name = AvText.Make(Rect, "Name", AvTextRole.Head, "", TextAlignmentOptions.TopLeft, true);
        sub = AvText.Make(Rect, "Sub", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true);
        value = AvText.Make(Rect, "Value", AvTextRole.DataStrong, "", TextAlignmentOptions.TopRight);
        AvText.Clip(value, false);
        if (onClick != null)
        {
            hit = AvHit.On(frame);
            hit.Hover = h => { hover = h; Restyle(); };
            hit.Click = _ => onClick();
        }
        Restyle();
    }

    public bool Dense
    {
        get => dense;
        set { if (dense == value) return; dense = value; LayoutChanged(); }
    }

    private float MinRowH => dense ? 34f : 46f;

    public bool Armed { get => armed; set { if (armed == value) return; armed = value; Restyle(); } }

    public void Set(string n, string s, string v, AvState st = AvState.Info)
    {
        string nextN = AvStyleHost.Wording(n ?? ""), nextS = AvStyleHost.Wording(s ?? ""), nextV = AvStyleHost.Wording(v ?? "");
        bool wasSingleLine = string.IsNullOrEmpty(sub.text);
        bool isSingleLine = nextS.Length == 0;
        bool nameChanged = name.text != nextN;
        bool subChanged = sub.text != nextS;
        bool nextHasVal = nextV.Length > 0;
        bool valPresenceChanged = hasValueText != nextHasVal;
        bool wasCharArray = lastValueHash != 0UL;
        bool valChanged = wasCharArray || value.text != nextV;

        if (nameChanged) name.text = nextN;
        if (subChanged) sub.text = nextS;
        if (valChanged)
        {
            if (wasCharArray && string.Equals(value.text, nextV, StringComparison.Ordinal))
                value.text = nextV.Length == 0 ? " " : string.Empty;
            value.text = nextV;
        }
        lastValueHash = 0UL;
        hasValueText = nextHasVal;
        if (st != state) { state = st; Restyle(); }

        if (!nameChanged && !subChanged && !valChanged) return;

        if (wasSingleLine && isSingleLine && trailing.Count == 0 && placed)
        {
            float vw = ValueColumnWidth(lastSlot.W);
            float w = TextWidth(lastSlot.W, vw);
            float nh = AvText.Height(name, w);
            if (nh <= lastSlot.H - 4f && Mathf.Abs(Mathf.Max(MinRowH, nh + 2f * PadY) - lastSlot.H) < 0.5f)
            {
                PlaceSingleLineInline(lastSlot);
                return;
            }
        }

        bool grew = nameChanged || subChanged || valPresenceChanged || trailing.Count == 0;
        if (!grew) return;

        if (placed) Place(lastSlot);
        Changed();
    }

    public void Set(string n, string s, ref Utf16ValueStringBuilder valueSb, AvState st = AvState.Info)
    {
        string nextN = AvStyleHost.Wording(n ?? ""), nextS = AvStyleHost.Wording(s ?? "");
        bool wasSingleLine = string.IsNullOrEmpty(sub.text);
        bool isSingleLine = nextS.Length == 0;
        bool nameChanged = name.text != nextN;
        bool subChanged = sub.text != nextS;
        bool nextHasVal = valueSb.Length > 0;
        bool valPresenceChanged = hasValueText != nextHasVal;
        bool valChanged = AvZString.Set(value, ref valueSb, ref lastValueHash);
        hasValueText = nextHasVal;

        if (nameChanged) name.text = nextN;
        if (subChanged) sub.text = nextS;
        if (st != state) { state = st; Restyle(); }

        if (!nameChanged && !subChanged && !valChanged) return;

        if (wasSingleLine && isSingleLine && trailing.Count == 0 && placed)
        {
            float vw = ValueColumnWidth(lastSlot.W);
            float w = TextWidth(lastSlot.W, vw);
            float nh = AvText.Height(name, w);
            if (nh <= lastSlot.H - 4f && Mathf.Abs(Mathf.Max(MinRowH, nh + 2f * PadY) - lastSlot.H) < 0.5f)
            {
                PlaceSingleLineInline(lastSlot);
                return;
            }
        }

        bool grew = nameChanged || subChanged || valPresenceChanged || trailing.Count == 0;
        if (!grew) return;

        if (placed) Place(lastSlot);
        Changed();
    }

    public AvControl AddTrailing(AvControl.Spec spec)
    {
        if (trailing.Count >= 3) return null;
        AvControl c = AvControl.Make(Rect, spec);
        trailing.Add(c);
        LayoutChanged();
        return c;
    }

    private float BadgeSpace => BadgeSlot ? BadgeW + 6f : 0f;

    public bool BadgeSlot
    {
        get => badgeSlot;
        set { if (badgeSlot == value) return; float before = BadgeSpace; badgeSlot = value; if (before != BadgeSpace) LayoutChanged(); }
    }

    private void LayoutChanged()
    {
        if (placed) Place(lastSlot);
        Changed();
    }

    private float ValueColumnWidth(float width)
    {
        if (!hasValueText) return 0f;
        float innerW = Mathf.Max(1f, width - 2f * PadX - 4f - BadgeSpace - InlineActionsWidth);
        if (trailing.Count == 0)
        {
            float maxValW = Mathf.Max(0f, innerW * 0.46f);
            float minValW = Mathf.Min(56f, maxValW);
            float measuredW = lastValueHash != 0UL
                ? Mathf.Ceil(value.GetPreferredValues(100000f, 0f).x)
                : AvText.Width(value);
            return Mathf.Clamp(measuredW + 8f, minValW, maxValW);
        }
        return ValueMaxW;
    }

    private float ValueHeight(float valW) => lastValueHash != 0UL
        ? Mathf.Ceil(value.GetPreferredValues(Mathf.Max(1f, valW), 0f).y)
        : AvText.Height(value, valW);

    private float InlineTextWidth(float width, float valW) => width - 2f * PadX - 4f - BadgeSpace -
        (valW > 0f ? valW + ColumnGap : trailing.Count > 0 ? ColumnGap : 0f) - InlineActionsWidth;

    private static float TrailingWidth(AvControl control) => Mathf.Max(TrailW, control.PreferredWidth);

    private float InlineActionsWidth
    {
        get { float width = 0f; foreach (AvControl control in trailing) width += TrailingWidth(control) + 4f; return width; }
    }

    private bool Stacked(float width, float valW) => trailing.Count > 0 && InlineTextWidth(width, valW) < 80f;

    private float TextWidth(float width, float valW) => Mathf.Max(1f, Stacked(width, valW)
        ? width - 2f * PadX - 4f - BadgeSpace - (valW > 0f ? valW + ColumnGap : 0f)
        : InlineTextWidth(width, valW));

    private float MainHeight(float textWidth, float valW)
    {
        float h = AvText.Height(name, textWidth) + (sub.text.Length > 0 ? 2f + AvText.Height(sub, textWidth) : 0f);
        if (valW > 0f) h = Mathf.Max(h, ValueHeight(valW));
        return Mathf.Max(h, BadgeSpace > 0f ? BadgeW : 0f);
    }

    private float ActionWidth(float width) => AvFlowMath.ColumnWidth(Mathf.Max(0f, width - 2f * PadX - 4f), trailing.Count, 4f);

    private float ActionsHeight(float width, bool stacked)
    {
        float h = 24f;
        foreach (AvControl control in trailing) h = Mathf.Max(h, control.PreferredHeight(stacked ? width : TrailingWidth(control)));
        return trailing.Count > 0 ? h : 0f;
    }

    public override float Measure(float width)
    {
        float valW = ValueColumnWidth(width);
        bool stacked = Stacked(width, valW);
        float main = MainHeight(TextWidth(width, valW), valW), actions = ActionsHeight(ActionWidth(width), stacked);
        if (!stacked) return Mathf.Max(MinRowH, Mathf.Max(main + 2f * PadY, actions + 4f));
        return Mathf.Max(MinRowH, main + ColumnGap + actions + 2f * PadY);
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        lastSlot = s; placed = true;
        float valW = ValueColumnWidth(s.W);
        bool stacked = Stacked(s.W, valW);
        float w = TextWidth(s.W, valW), nh = AvText.Height(name, w), main = MainHeight(w, valW);
        float actionW = ActionWidth(s.W), actionH = ActionsHeight(actionW, stacked);
        AvLay.Place(bottomRule.rectTransform, 0f, s.H - 1f, s.W, 1f);
        AvLay.Place(rail.rectTransform, 0f, 4f, 3f, Mathf.Max(0f, s.H - 8f));
        float x0 = PadX + 4f + BadgeSpace;

        bool hasSub = sub.text.Length > 0;
        float textH = nh + (hasSub ? 2f + AvText.Height(sub, w) : 0f);
        float textY = stacked ? PadY : Mathf.Max(2f, (s.H - textH) * .5f);
        AvLay.Place(name.rectTransform, x0, textY, w, nh);
        if (sub.gameObject.activeSelf != hasSub) sub.gameObject.SetActive(hasSub);
        if (hasSub) AvLay.Place(sub.rectTransform, x0, textY + nh + 2f, w, AvText.Height(sub, w));
        float x = s.W - PadX;
        if (stacked)
        {
            for (int i = 0; i < trailing.Count; i++) AvLay.Place(trailing[i].Rect,
                PadX + 4f + i * (actionW + 4f), PadY + main + ColumnGap, actionW, actionH);
        }
        else
        {
            for (int i = trailing.Count - 1; i >= 0; i--)
            {
                float controlW = TrailingWidth(trailing[i]);
                x -= controlW; AvLay.Place(trailing[i].Rect, x, (s.H - actionH) * 0.5f, controlW, actionH); x -= 4f;
            }
        }
        if (valW > 0f)
        {
            float vh = ValueHeight(valW);
            AvLay.Place(value.rectTransform, x - valW, stacked ? PadY : Mathf.Max(2f, (s.H - vh) * .5f), valW, vh);
        }
    }

    private void PlaceSingleLineInline(AvSlot s)
    {
        float valW = ValueColumnWidth(s.W);
        float w = TextWidth(s.W, valW);
        float nh = AvText.Height(name, w);
        float x0 = PadX + 4f + BadgeSpace;
        float textY = Mathf.Max(2f, (s.H - nh) * 0.5f);
        AvBind.Place(name.rectTransform, x0, textY, w, nh);
        if (valW > 0f)
        {
            float vh = ValueHeight(valW);
            AvBind.Place(value.rectTransform, s.W - PadX - valW, Mathf.Max(2f, (s.H - vh) * 0.5f), valW, vh);
        }
    }

    public override void Restyle()
    {
        int look = (interactable ? 0 : 1) | (armed ? 2 : 0) | (hover ? 4 : 0) | ((int)state << 3);
        if (look == styledLook && styledGen == AvStyleHost.FuiGeneration && styledTrailing == trailing.Count) return;
        styledLook = look; styledGen = AvStyleHost.FuiGeneration; styledTrailing = trailing.Count;
        string st = !interactable ? "disabled" : armed ? "armed" : hover ? "hover" : null;
        AvStyle r = AvStyleHost.FuiStyle("row", state, st);
        Color fill = AvStyleHost.Resolve(r.Background, Color.clear);
        frame.Stroke = 0f;
        frame.Paint(fill, Color.clear);
        frame.SetBottomBar(armed ? 2f : 0f, AvInk.Ink);
        bottomRule.color = AvInk.Hairline.WithAlpha(.34f);
        rail.color = state == AvState.Caution || state == AvState.Danger || state == AvState.Ready
            ? AvStyleHost.Resolve(r.Rail, AvInk.State(state))
            : Color.clear;
        name.color = !interactable ? AvInk.Muted : AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary);
        sub.color = !interactable ? AvInk.Muted : AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
        value.color = !interactable ? AvInk.Muted : AvStyleHost.FuiInk("row-value", state, AvTheme.TextPrimary);
        foreach (AvControl c in trailing) c.Restyle();
    }
}
