using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

internal sealed class SetToggleBar : AvPart
{
    private const float H = AvGridTokens.Row, Pad = 10f, Stripe = 3f, PillW = 58f, PillH = 20f, KnobW = 14f, KnobH = 14f;
    private readonly AvFrame frame, pillFrame;
    private readonly RectTransform pillRect;
    private readonly Image stripe, knob;
    private readonly TMP_Text title, stateWord;
    private readonly Func<bool> get;
    private bool on, hover, interactable = true;
    private AvHit hit;
    private AvHelpTip helpTip;
    private string lastHelp;
    private int styledKey = -1, styledGen = -1;

    public SetToggleBar(RectTransform parent, string titleText, Func<bool> get, Action<bool> set)
    {
        this.get = get;
        Rect = AvLay.Child(parent, "Cell " + titleText);
        frame = AvFrame.Add(Rect, "Frame", AvChamfer.Diagonal(4f));
        frame.Stroke = 1f;
        AvLay.Fill(frame.rectTransform);
        stripe = AvLay.Solid(Rect, "Stripe", Color.clear);
        title = AvText.Make(Rect, "Title", AvTextRole.Label, titleText, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(title, false);

        pillRect = AvLay.Child(Rect, "Pill");
        pillFrame = AvFrame.Add(pillRect, "Frame", AvChamfer.Diagonal(3f));
        pillFrame.Stroke = 1f;
        AvLay.Fill(pillFrame.rectTransform);
        knob = AvLay.Solid(pillRect, "Knob", Color.clear);
        stateWord = AvText.Make(pillRect, "State", AvTextRole.DataSmall, "", TextAlignmentOptions.Center);
        AvText.Fit(stateWord, false);

        stripe.raycastTarget = knob.raycastTarget = false;
        hit = AvHit.On(frame);
        hit.Hover = h => { hover = h; Restyle(); };
        hit.Click = e =>
        {
            if (e.button != PointerEventData.InputButton.Left || !interactable) return;
            set(!on);
            Refresh();
        };
        Refresh();
    }

    public string Help
    {
        set
        {
            if (lastHelp == value) return;
            lastHelp = value;
            if (helpTip == null) helpTip = AvHelpTip.Attach(frame.gameObject, value, title);
            else helpTip.Text = value;
        }
    }

    public bool Interactable
    {
        get => interactable;
        set { if (interactable == value) return; interactable = value; if (hit != null) hit.Interactable = value; Restyle(); }
    }

    public void Refresh()
    {
        bool now = get();
        if (now != on) { on = now; PlaceKnob(); }
        AvText.Set(stateWord, on ? "ON" : "OFF");
        Restyle();
    }

    public override float Measure(float w) => H;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float pillX = s.W - Pad - PillW;
        float pillY = (s.H - PillH) * .5f;
        AvLay.Place(stripe.rectTransform, 0f, 3f, Stripe, s.H - 6f);
        AvLay.Place(title.rectTransform, Pad + 4f, 0f, Mathf.Max(1f, pillX - Pad - 12f), s.H);
        AvLay.Place(pillRect, pillX, pillY, PillW, PillH);
        PlaceKnob();
    }

    private void PlaceKnob()
    {
        float inset = (PillH - KnobH) * .5f;
        float knobX = on ? PillW - inset - KnobW : inset;
        float wordX = on ? 4f : inset + KnobW + 2f;
        float wordW = PillW - KnobW - inset - 6f;
        AvLay.Place(knob.rectTransform, knobX, inset, KnobW, KnobH);
        AvLay.Place(stateWord.rectTransform, wordX, 0f, Mathf.Max(1f, wordW), PillH);
    }

    public override void Restyle()
    {
        int key = (on ? 1 : 0) | (interactable ? 2 : 0) | (hover ? 4 : 0);
        int gen = AvStyleHost.FuiGeneration;
        if (key == styledKey && gen == styledGen) return;
        styledKey = key;
        styledGen = gen;
        string st = !interactable ? "disabled" : hover ? "hover" : on ? "on" : null;
        AvStyle c = AvStyleHost.FuiStyle("cell", st);
        frame.Paint(AvStyleHost.Resolve(c.Background, AvTheme.SurfaceInert), AvStyleHost.Resolve(c.Border, AvTheme.Hairline));
        Color lit = AvStyleHost.FuiFill("cell-led", AvTheme.RailReady, "on");
        Color sunken = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground);
        Color hair = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        Color muted = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
        bool shown = on && interactable;
        title.color = interactable ? AvStyleHost.Resolve(c.Color, AvTheme.TextPrimary) : AvStyleHost.Resolve(c.Color, AvInk.Muted);
        stripe.color = shown ? lit : on ? lit.WithAlpha(.45f) : Color.clear;
        if (shown)
        {
            pillFrame.Paint(lit.WithAlpha(.22f), lit);
            knob.color = lit;
            stateWord.color = AvInk.Ink;
        }
        else if (interactable)
        {
            pillFrame.Paint(sunken, hair);
            knob.color = muted;
            stateWord.color = muted;
        }
        else
        {
            pillFrame.Paint(sunken, hair.WithAlpha(.5f));
            knob.color = AvInk.Muted;
            stateWord.color = AvInk.Muted;
        }
    }
}

internal sealed class SetRingCell : AvPart
{
    private const float Pad = 10f, H = 38f, BtnW = 26f, BtnH = 22f, Ladder = 6f;
    private readonly AvFrame frame;
    private readonly Image rail;
    private readonly TMP_Text title, value;
    private readonly AvGaugeGraphic dial;
    private readonly AvControl minus, plus;
    private AvState state = AvState.Ready;
    private bool available = true;
    private AvHelpTip frameTip;
    private string lastHelp;
    private float lastLevel = -1f;
    private bool boundOnce, lastCanMinus, lastCanPlus;

    public SetRingCell(RectTransform parent, string titleText, Action onMinus, Action onPlus)
    {
        Rect = AvLay.Child(parent, "Cell " + titleText);
        frame = AvFrame.Add(Rect, "Frame", AvChamfer.Diagonal(5f));
        frame.Stroke = 1f;
        AvLay.Fill(frame.rectTransform);
        frame.raycastTarget = true;
        rail = AvLay.Solid(Rect, "Rail", Color.clear);
        rail.raycastTarget = false;
        title = AvText.Make(Rect, "Title", AvTextRole.Label, titleText, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(title, false);
        var go = new GameObject("Dial", typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(Rect, false);
        dial = go.AddComponent<AvGaugeGraphic>();
        dial.Shape = AvGaugeShape.Segments;
        dial.Segments = 12;
        dial.SegmentGap = 2f;
        dial.ValueMarker = true;
        dial.raycastTarget = false;
        value = AvText.Make(Rect, "Value", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineRight);
        AvText.Fit(value, false);
        minus = AvControl.Make(Rect, new AvControl.Spec("", onMinus, AvButtonStyle.Quiet, AvIcon.Minus));
        plus = AvControl.Make(Rect, new AvControl.Spec("", onPlus, AvButtonStyle.Quiet, AvIcon.Plus));
        Restyle();
    }

    public void Bind(string ringText, float level01, bool isAvailable, bool canMinus, bool canPlus,
        string help, string minusHelp, string plusHelp)
    {
        string text = ringText ?? "";
        if (value.text != text) value.text = text;
        if (!boundOnce || !Mathf.Approximately(lastLevel, level01))
        {
            lastLevel = level01;
            dial.Value = level01;
        }
        if (isAvailable != available)
        {
            available = isAvailable;
            state = available ? AvState.Ready : AvState.Inert;
            Restyle();
        }
        bool m = isAvailable && canMinus, p = isAvailable && canPlus;
        if (!boundOnce || m != lastCanMinus) { lastCanMinus = m; minus.Interactable = m; }
        if (!boundOnce || p != lastCanPlus) { lastCanPlus = p; plus.Interactable = p; }
        if (!boundOnce || lastHelp != help)
        {
            lastHelp = help;
            if (frameTip == null) frameTip = AvHelpTip.Attach(frame.gameObject, help, title);
            else frameTip.Text = help;
        }
        minus.Help = minusHelp;
        plus.Help = plusHelp;
        boundOnce = true;
    }

    public override float Measure(float width) => H;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float topH = H - Ladder - 6f;
        float y = (topH - BtnH) * .5f + 2f, bx = s.W - Pad - 2f * BtnW - 3f;
        AvLay.Place(rail.rectTransform, 0f, 3f, 2f, s.H - 6f);
        AvLay.Place(minus.Rect, bx, y, BtnW, BtnH);
        AvLay.Place(plus.Rect, bx + BtnW + 3f, y, BtnW, BtnH);
        AvLay.Place(value.rectTransform, bx - 78f, 2f, 72f, topH);
        AvLay.Place(title.rectTransform, Pad + 4f, 2f, Mathf.Max(1f, bx - 84f - Pad), topH);
        AvLay.Place((RectTransform)dial.transform, Pad + 4f, H - Ladder - 4f, Mathf.Max(1f, s.W - 2f * Pad - 4f), Ladder);
    }

    public override void Restyle()
    {
        AvStyle cell = AvStyleHost.FuiStyle("cell", available ? null : "disabled");
        frame.Paint(AvStyleHost.Resolve(cell.Background, AvTheme.SurfaceInert), AvStyleHost.Resolve(cell.Border, AvTheme.Hairline));
        rail.color = available ? AvInk.State(state) : AvInk.Muted;
        title.color = available
            ? AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary)
            : AvStyleHost.Resolve(cell.Color, AvInk.Muted);
        value.color = available
            ? AvStyleHost.FuiInk("metric-value", AvTheme.TextPrimary)
            : AvStyleHost.Resolve(cell.Color, AvInk.Muted);
        dial.Track = AvStyleHost.FuiFill("gauge-track", AvTheme.Hairline);
        Color fill = AvStyleHost.FuiFill("metric-fill", state, AvTheme.Accent);
        dial.FillColor = fill;
        dial.FillEnd = Color.Lerp(fill, Color.white, 0.25f);
        dial.SetVerticesDirty();
        minus.Restyle();
        plus.Restyle();
    }
}

internal sealed class SetRingRow : AvPart
{
    private const float Gap = AvGridTokens.Gap;
    private readonly List<AvPart> cells = new List<AvPart>(4);

    public SetRingRow(RectTransform parent) { Rect = AvLay.Child(parent, "RingRow"); }

    public T Add<T>(T part) where T : AvPart
    {
        part.Parent = this;
        cells.Add(part);
        part.Rect.SetParent(Rect, false);
        return part;
    }

    public override float Measure(float width)
    {
        float total = 0f;
        bool any = false;
        for (int i = 0; i < cells.Count; i++)
        {
            if (!cells[i].Shown) continue;
            if (any) total += Gap;
            total += cells[i].Measure(width);
            any = true;
        }
        return total;
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float y = 0f;
        for (int i = 0; i < cells.Count; i++)
        {
            if (!cells[i].Shown) continue;
            float h = cells[i].Measure(s.W);
            cells[i].Place(new AvSlot(0f, y, s.W, h));
            y += h + Gap;
        }
    }

    public override void Restyle()
    {
        for (int i = 0; i < cells.Count; i++) cells[i].Restyle();
    }
}
