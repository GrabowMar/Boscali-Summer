using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Draws the small status label coloured by state (ready, caution, danger), such as the one at the right of a panel header;
/// it can shrink to its text at the right edge.
/// </summary>
public sealed class AvChip : AvPart
{
    private readonly AvFrame pill;
    private readonly TMP_Text text;
    private AvState state;
    private string body = "";
    private bool placed;
    private AvSlot lastSlot;

    public bool RightAlignPill;

    public AvChip(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "Chip");
        pill = AvFrame.Add(Rect, "Pill", default);
        pill.Radius = 0f; pill.Stroke = 0f; pill.Bracket = 0f;
        text = AvText.Make(Rect, "Text", AvTextRole.Label);
        AvText.Fit(text, false);
        Restyle();
    }

    public float PreferredWidth => Mathf.Ceil(18f + AvText.Width(text));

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
        AvLay.Place(text.rectTransform, pillX + 9f, pillY, Mathf.Max(0f, pillW - 16f), pillH);
    }

    public void Set(string value, AvState s)
    {
        string next = value ?? "";
        if (next == body && s == state) return;
        body = next; state = s;
        if (AvText.Set(text, next) && placed && RightAlignPill) Arrange(lastSlot);
        Restyle();
    }

    public override void Restyle()
    {
        AvStyle st = AvStyleHost.FuiStyle("chip", state);
        if (state == AvState.Inert)
        {
            Color fill = AvStyleHost.Resolve(st.Background, AvTheme.SurfaceRaised);
            Color ink = AvStyleHost.Resolve(st.Color, AvTheme.Dim);
            pill.Stroke = 1f;
            pill.SetLeftBar(2f, st.Rail.HasValue ? AvStyleHost.Resolve(st.Rail, AvTheme.RailInert) : AvTheme.RailInert);
            pill.SetTopSpecular(AvInk.Ink.WithAlpha(0.05f));
            pill.Paint(fill, AvInk.Hairline.WithAlpha(0.50f));
            text.color = ink;
            return;
        }
        Color stateInk = AvStyleHost.Resolve(st.Color, AvInk.State(state));
        Color stateFill = st.Background.HasValue ? AvStyleHost.Resolve(st.Background, stateInk.WithAlpha(0.12f)) : stateInk.WithAlpha(0.12f);
        pill.Stroke = 1f;
        pill.SetLeftBar(2f, st.Rail.HasValue ? AvStyleHost.Resolve(st.Rail, stateInk) : stateInk);
        pill.SetTopSpecular(stateInk.WithAlpha(0.14f));
        pill.Paint(stateFill, stateInk.WithAlpha(0.35f));
        text.color = stateInk;
    }
}
