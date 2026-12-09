using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public sealed class AvChip : AvPart
{
    private readonly AvFrame pill, dot;
    private readonly TMP_Text text;
    private AvState state;
    private string body = "";
    private bool hasCustom, placed;
    private Color customInk, customFill;
    private AvSlot lastSlot;

    public bool RightAlignPill;

    public AvChip(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "Chip");
        pill = AvFrame.Add(Rect, "Pill", default);
        pill.Radius = 0f; pill.Stroke = 0f; pill.Bracket = 0f;
        dot = AvFrame.Add(Rect, "Dot", default);
        dot.Radius = 0f; dot.Stroke = 0f; dot.Bracket = 0f;
        text = AvText.Make(Rect, "Text", AvTextRole.Label);
        AvText.Fit(text, false);
        Restyle();
    }

    public float PreferredWidth => Mathf.Ceil(28f + AvText.Width(text));

    public override float Measure(float width) => 22f;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        lastSlot = s;
        placed = true;
        Arrange(s);
    }

    private void Arrange(AvSlot s)
    {
        float pillW = RightAlignPill ? Mathf.Min(s.W, Mathf.Max(44f, PreferredWidth)) : s.W;
        float pillX = RightAlignPill ? s.W - pillW : 0f;
        float pillH = Mathf.Min(22f, s.H);
        float pillY = (s.H - pillH) * 0.5f;
        AvLay.Place(pill.rectTransform, pillX, pillY, pillW, pillH);
        AvLay.Place(dot.rectTransform, pillX + 8f, pillY + (pillH - 4f) * 0.5f, 4f, 4f);
        AvLay.Place(text.rectTransform, pillX + 18f, pillY, Mathf.Max(0f, pillW - 26f), pillH);
    }

    public void Set(string value, AvState s)
    {
        string next = value ?? "";
        if (!hasCustom && next == body && s == state) return;
        hasCustom = false;
        body = next; state = s;
        if (AvText.Set(text, AvStates.Glyph(s) + next) && placed && RightAlignPill) Arrange(lastSlot);
        Restyle();
    }

    public void SetCustom(string value, Color dotAndInk, Color? fillTint = null)
    {
        string next = value ?? "";
        Color nextFill = fillTint ?? dotAndInk.WithAlpha(0.12f);
        if (hasCustom && next == body && customInk == dotAndInk && customFill == nextFill) return;
        hasCustom = true;
        body = next; customInk = dotAndInk; customFill = nextFill;
        if (AvText.Set(text, next) && placed && RightAlignPill) Arrange(lastSlot);
        Restyle();
    }

    public override void Restyle()
    {
        if (hasCustom)
        {
            pill.SetLeftBar(2f, customInk);
            pill.Paint(customFill, Color.clear);
            dot.Paint(customInk, Color.clear);
            text.color = customInk;
            return;
        }
        AvStyle st = AvStyleHost.FuiStyle("chip", state);
        if (state == AvState.Inert)
        {
            Color fill = AvStyleHost.Resolve(st.Background, AvTheme.SurfaceRaised);
            Color ink = AvStyleHost.Resolve(st.Color, AvTheme.Dim);
            pill.SetLeftBar(2f, st.Rail.HasValue ? AvStyleHost.Resolve(st.Rail, AvTheme.RailInert) : AvTheme.RailInert);
            pill.Paint(fill, Color.clear);
            dot.Paint(ink, Color.clear);
            text.color = ink;
            return;
        }
        Color stateInk = AvStyleHost.Resolve(st.Color, AvInk.State(state));
        Color stateFill = st.Background.HasValue ? AvStyleHost.Resolve(st.Background, stateInk.WithAlpha(0.12f)) : stateInk.WithAlpha(0.12f);
        pill.SetLeftBar(2f, st.Rail.HasValue ? AvStyleHost.Resolve(st.Rail, stateInk) : stateInk);
        pill.Paint(stateFill, Color.clear);
        dot.Paint(stateInk, Color.clear);
        text.color = stateInk;
    }
}
