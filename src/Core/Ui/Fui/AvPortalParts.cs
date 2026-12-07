using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public abstract class AvGraphicPart<T> : AvPart where T : MaskableGraphic
{
    protected const float Head = 15f;
    protected readonly TMP_Text Key, Value;
    protected readonly T Graphic;
    protected AvState State = AvState.Ready;
    private readonly float graphicH;
    private AvHelpTip tip;

    protected AvGraphicPart(RectTransform parent, string name, string keyText, float height)
    {
        graphicH = height;
        Rect = AvLay.Child(parent, name + " " + keyText);
        Key = AvText.Make(Rect, "Key", AvTextRole.Micro, "// " + keyText);
        Value = AvText.Make(Rect, "Value", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineRight);
        AvText.Fit(Key, false); AvText.Fit(Value, false);
        var go = new GameObject("Graphic", typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(Rect, false);
        Graphic = go.AddComponent<T>();
        Graphic.raycastTarget = false;
    }

    public string Help
    {
        get => tip != null ? tip.Text : null;
        set { Graphic.raycastTarget = !string.IsNullOrEmpty(value); tip = AvHelpTip.Attach(Graphic.gameObject, value, Key); }
    }

    public override float Measure(float width) => Head + 3f + graphicH;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        AvLay.Place(Key.rectTransform, 0f, 0f, s.W * 0.6f, Head);
        AvLay.Place(Value.rectTransform, s.W * 0.6f, 0f, s.W * 0.4f, Head);
        AvLay.Place((RectTransform)Graphic.transform, 0f, Head + 3f, s.W, Mathf.Max(graphicH, s.H - Head - 3f));
    }

    protected void SetText(string v, AvState st)
    {
        string t = AvStates.Glyph(st) + (v ?? "");
        AvBind.Text(Value, t);
        if (st != State) { State = st; Restyle(); }
    }

    protected Color Fill() => AvStyleHost.FuiFill("metric-fill", State, AvTheme.Accent);
    protected Color Track() => AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);

    public override void Restyle()
    {
        Key.color = AvStyleHost.FuiInk("metric-key", AvTheme.RailInfo);
        Value.color = State == AvState.Ready || State == AvState.Info || State == AvState.Inert
            ? AvStyleHost.FuiInk("metric-value", AvTheme.TextPrimary)
            : AvStyleHost.FuiInk("chip", State, AvTheme.TextPrimary);
        Paint();
        Graphic.SetVerticesDirty();
    }

    protected abstract void Paint();
}

public sealed class AvHazardBar : AvGraphicPart<AvHazardGraphic>
{
    public AvHazardBar(RectTransform parent, string keyText) : base(parent, "Hazard", keyText, 10f) { Restyle(); }
    public void Set(float v01, string text, AvState st = AvState.Ready) { Graphic.Value = v01; SetText(text, st); }
    protected override void Paint() { Graphic.FillColor = Fill(); Graphic.FrameColor = Track(); }
}

public sealed class AvStepProgress
{
    public readonly RectTransform Rect;
    private readonly Image background, fill;
    private int currentSteps, maxSteps = 1;
    public float NormalizedProgress => (float)currentSteps / maxSteps;

    public AvStepProgress(RectTransform parent, string name)
    {
        Rect = AvLay.Child(parent, name);
        background = AvLay.Solid(Rect, "Track", AvTheme.Hairline);
        AvLay.Fill(background.rectTransform);
        fill = AvLay.Solid(Rect, "Fill", AvTheme.RailInfo);
        AvSurfaceGradient.Apply(fill, Color.white, Color.white * 0.72f);
        SetProgress(0, 1);
    }

    public void SetProgress(int steps, int maximum)
    {
        maxSteps = Mathf.Max(1, maximum);
        currentSteps = Mathf.Clamp(steps, 0, maxSteps);
        RectTransform bar = fill.rectTransform;
        bar.anchorMin = Vector2.zero;
        bar.anchorMax = new Vector2(NormalizedProgress, 1f);
        bar.offsetMin = bar.offsetMax = Vector2.zero;
    }

    public void Paint(Color ink, Color track)
    {
        fill.color = ink;
        background.color = track;
    }
}
