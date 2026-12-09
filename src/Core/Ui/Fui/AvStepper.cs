using System;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public sealed class AvStepper : AvPart
{
    private readonly AvFrame valueFrame;
    private readonly TMP_Text label, value;
    private readonly AvControl minus, plus;
    public AvControl Minus => minus;
    public AvControl Plus => plus;
    private readonly Func<string> read;

    public float ValueMax = 90f;

    public AvStepper(RectTransform parent, string labelText, Func<string> valueText, Action onMinus, Action onPlus)
    {
        Rect = AvLay.Child(parent, "Stepper " + labelText);
        read = valueText;
        label = AvText.Make(Rect, "Label", AvTextRole.Label, labelText, TextAlignmentOptions.MidlineLeft, true);
        valueFrame = AvFrame.Add(Rect, "ValueFrame", AvChamfer.Diagonal(3f));
        value = AvText.Make(Rect, "Value", AvTextRole.Data, "", TextAlignmentOptions.Center);
        AvText.Fit(value, true);
        minus = AvControl.Make(Rect, new AvControl.Spec("", () => { onMinus?.Invoke(); Refresh(); }, AvButtonStyle.Quiet, AvIcon.Minus));
        plus = AvControl.Make(Rect, new AvControl.Spec("", () => { onPlus?.Invoke(); Refresh(); }, AvButtonStyle.Quiet, AvIcon.Plus));
        Refresh();
        Restyle();
    }

    public void Refresh() { if (AvText.Set(value, read?.Invoke())) Changed(); }

    private bool Stacked(float width) => label.text.Length > 0 && AvText.Width(label) + ValueMax + 76f > width;
    private float ValueWidth(float width) => Mathf.Min(ValueMax, Mathf.Max(1f, width - 68f));
    private float ControlsHeight(float width) => Mathf.Max(AvGridTokens.Row, AvText.Height(value, Mathf.Max(1f, ValueWidth(width) - 8f)) + 8f);

    public override float Measure(float width)
    {
        if (Stacked(width)) return AvText.Height(label, width) + 4f + ControlsHeight(width);
        return Mathf.Max(ControlsHeight(width), AvText.Height(label, Mathf.Max(1f, width - ValueMax - 76f)) + 8f);
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        bool stacked = Stacked(s.W);
        float height = ControlsHeight(s.W), labelH = stacked ? AvText.Height(label, s.W) : s.H;
        float y = stacked ? labelH + 4f : (s.H - height) * 0.5f;
        float valW = ValueWidth(s.W);
        AvLay.Place(label.rectTransform, 0f, 0f, stacked ? s.W : Mathf.Max(0f, s.W - ValueMax - 76f), labelH);
        float groupX = Mathf.Max(0f, s.W - ValueMax - 68f);
        AvLay.Place(minus.Rect, groupX, y + (height - AvGridTokens.Row) * 0.5f, 30f, AvGridTokens.Row);
        AvLay.Place(valueFrame.rectTransform, groupX + 34f, y, valW, height);
        AvLay.Place(value.rectTransform, groupX + 38f, y, Mathf.Max(1f, valW - 8f), height);
        AvLay.Place(plus.Rect, s.W - 30f, y + (height - AvGridTokens.Row) * 0.5f, 30f, AvGridTokens.Row);
    }

    public override void Restyle()
    {
        label.color = AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary);
        AvStyle field = AvStyleHost.FuiStyle("field");
        valueFrame.Paint(AvStyleHost.Resolve(field.Background, AvTheme.SurfaceInert), AvStyleHost.Resolve(field.Border, AvTheme.Hairline));
        value.color = AvStyleHost.FuiInk("row-value", AvTheme.TextPrimary);
        minus.Restyle(); plus.Restyle();
    }
}
