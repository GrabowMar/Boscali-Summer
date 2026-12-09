using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public sealed class AvAlert : AvPart
{
    private const float PadX = 12f, PadY = 10f, IconSize = 18f, TextX = 38f;
    private readonly AvFrame frame;
    private readonly Image rail;
    private readonly TMP_Text icon, title, body;
    private readonly AvFx fx, railFx;
    private AvControl action;
    private AvState state = AvState.Caution;

    public AvAlert(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "Alert");
        frame = AvFrame.Add(Rect, "Frame", default);
        frame.Radius = 4f; frame.Stroke = 1f; frame.Bracket = 0f;
        AvLay.Fill(frame.rectTransform);
        rail = AvLay.Solid(Rect, "Rail", Color.clear);
        icon = AvIcons.Make(Rect, AvIcon.AlertTriangle, IconSize, Color.white);
        title = AvText.Make(Rect, "Title", AvTextRole.Head, "", TextAlignmentOptions.TopLeft, true);
        body = AvText.Make(Rect, "Body", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true);
        fx = AvFx.On(frame); railFx = AvFx.On(rail);
        Rect.gameObject.SetActive(false);
    }

    public void SetAction(string label, Action onClick)
    {
        if (string.IsNullOrEmpty(label) || onClick == null) { ClearAction(); return; }
        if (action == null)
        {
            action = AvControl.Make(Rect, new AvControl.Spec(label, onClick, AvButtonStyle.Quiet));
            action.SingleLine();
            action.SetLabelRole(AvTextRole.Label);
        }
        else
        {
            action.Label = label;
            action.gameObject.SetActive(true);
        }
        Changed();
    }

    public void ClearAction()
    {
        if (action == null) return;
        action.gameObject.SetActive(false);
        Changed();
    }

    public void Show(AvIcon glyph, string t, string b, AvState st)
    {
        state = st == AvState.Danger ? AvState.Danger : AvState.Caution;
        AvIcons.Set(icon, glyph == AvIcon.None ? AvIcon.AlertTriangle : glyph, IconSize);

        AvBind.Text(title, t);
        AvBind.Text(body, b);
        bool was = Rect.gameObject.activeSelf;
        AvBind.Active(Rect, true);
        Changed();
        if (!was) fx.Play(AvFxKind.Dissolve, 0.8f, 6f);
        railFx.Set(state == AvState.Danger ? AvFxKind.Pulse : AvFxKind.None, 0.35f);
        Restyle();
    }

    public void Hide() => SetShown(false);

    private float ActionWidth => action != null && action.gameObject.activeSelf
        ? Mathf.Clamp(action.PreferredWidth + 14f, 52f, 96f)
        : 0f;

    private float TextWidth(float width)
    {
        float actW = ActionWidth;
        return Mathf.Max(40f, width - TextX - PadX - (actW > 0f ? actW + 8f : 0f));
    }

    public override float Measure(float width)
    {
        if (!Rect.gameObject.activeSelf) return 0f;
        float tw = TextWidth(width);
        float textH = AvText.Height(title, tw) + (body.text.Length > 0 ? 3f + AvText.Height(body, tw) : 0f);
        return Mathf.Max(40f, PadY + textH + PadY);
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float tw = TextWidth(s.W);
        float th = AvText.Height(title, tw);
        AvLay.Place(rail.rectTransform, 0f, 0f, 2f, s.H);
        AvLay.Place(icon.rectTransform, PadX, PadY + 1f, IconSize, IconSize);
        AvLay.Place(title.rectTransform, TextX, PadY, tw, th);
        if (body.text.Length > 0)
            AvLay.Place(body.rectTransform, TextX, PadY + th + 3f, tw, AvText.Height(body, tw));
        float actW = ActionWidth;
        if (action != null && actW > 0f)
            AvLay.Place(action.Rect, s.W - PadX - actW, (s.H - 26f) * 0.5f, actW, 26f);
    }

    public override void Restyle()
    {
        AvStyle a = AvStyleHost.FuiStyle(state == AvState.Danger ? "alert danger" : "alert");
        Color c = AvStyleHost.Resolve(a.Rail, state == AvState.Danger ? AvTheme.Alert : AvTheme.Warning);
        frame.Stroke = 1f;
        frame.Paint(AvStyleHost.Resolve(a.Background, c.WithAlpha(0.08f)), AvStyleHost.Resolve(a.Border, c.WithAlpha(0.45f)));
        rail.color = Color.clear;
        icon.color = c;
        title.color = AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary);
        body.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
        if (action != null) action.Restyle();
    }
}
