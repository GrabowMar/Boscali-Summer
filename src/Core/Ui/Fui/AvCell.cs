using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public sealed class AvCell : AvPart
{
    private const float PadX = 10f, PadY = 7f, Led = 6f, StateW = 34f, StateGap = 8f;
    private AvFrame frame;
    private Image led;
    private TMP_Text title, sub, stateWord, glyph;
    private Func<bool> get;
    private Action<bool> set;
    private string onWord, offWord;
    private bool on, hover, pressed, interactable = true;
    private AvHit hit;
    private AvFx fx;
    private AvSlot lastSlot;
    private bool placed;
    private int styledLook = -1, styledGen = -1;

    public Action OnRightClick;
    public Action<bool> Hovered;

    public string Help { set => AvHelpTip.Attach(frame.gameObject, value, title); }

    public static AvCell Toggle(RectTransform parent, string titleText, string subText, Func<bool> get, Action<bool> set,
        string onWord = "ON", string offWord = "OFF", AvIcon icon = AvIcon.None)
    {
        var c = new AvCell { get = get, set = set, onWord = onWord, offWord = offWord };
        c.Rect = AvLay.Child(parent, "Cell " + titleText);
        c.frame = AvFrame.Add(c.Rect, "Frame", AvChamfer.Diagonal(5f)); AvLay.Fill(c.frame.rectTransform);
        c.led = AvLay.Solid(c.Rect, "Led", Color.clear);

        if (icon != AvIcon.None) { c.glyph = AvIcons.Make(c.Rect, icon, AvGridTokens.IconTool, Color.clear); c.led.enabled = false; }
        c.title = AvText.Make(c.Rect, "Title", AvTextRole.Label, titleText, TextAlignmentOptions.TopLeft, true);
        c.sub = AvText.Make(c.Rect, "Sub", AvTextRole.ProseSmall, subText ?? "", TextAlignmentOptions.TopLeft, true);
        c.stateWord = AvText.Make(c.Rect, "State", AvTextRole.DataSmall, "", TextAlignmentOptions.TopRight);
        AvText.Fit(c.stateWord, false);
        c.fx = AvFx.On(c.frame);
        AvHit hit = c.hit = AvHit.On(c.frame);
        hit.Hover = h => { c.hover = h; c.Restyle(); c.Hovered?.Invoke(h); };
        hit.Press = p => { c.pressed = p; c.Restyle(); };
        hit.Click = e =>
        {
            if (e.button == PointerEventData.InputButton.Right) { c.OnRightClick?.Invoke(); c.Refresh(); return; }
            if (e.button != PointerEventData.InputButton.Left || c.set == null) return;
            c.set(!c.on); c.Refresh();
        };
        c.Refresh();
        return c;
    }

    public bool Interactable
    {
        get => interactable;
        set { if (interactable == value) return; interactable = value; hit.Interactable = value; Restyle(); }
    }

    public bool SetTitle(string titleText, string subText)
    {
        bool changed = AvText.Set(title, titleText);
        changed |= AvText.Set(sub, subText);
        if (!changed) return false;
        if (placed) Place(lastSlot);
        Changed();
        return true;
    }

    public bool SetGlyph(AvIcon icon)
    {
        if (icon == AvIcon.None)
        {
            if (glyph == null || !glyph.gameObject.activeSelf) return false;
            AvLay.Show(glyph, false);
            led.enabled = true;
            if (placed) Place(lastSlot);
            Changed();
            return true;
        }
        bool created = glyph == null;
        if (created) glyph = AvIcons.Make(Rect, icon, AvGridTokens.IconTool, Color.clear);
        else AvIcons.Set(glyph, icon, AvGridTokens.IconTool);
        AvLay.Show(glyph, true);
        led.enabled = false;
        styledLook = -1;
        Restyle();
        if (placed && created) Place(lastSlot);
        if (created) Changed();
        return created;
    }

    public void Refresh()
    {
        bool now = get != null && get();
        if (now != on) { on = now; if (on) fx.Play(AvFxKind.Shine, 0.4f); }
        bool hadState = stateWord.text.Length > 0;
        AvText.Set(stateWord, on ? onWord : offWord);
        if (hadState != (stateWord.text.Length > 0))
        {
            if (placed) Place(lastSlot);
            Changed();
        }
        Restyle();
    }

    public override float Measure(float width)
    {
        float textW = TextWidth(width);
        float h = PadY + AvText.Height(title, textW) + (sub.text.Length > 0 ? 2f + AvText.Height(sub, textW) : 0f) + PadY;
        return Mathf.Max(AvGridTokens.ToolCell, h);
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        lastSlot = s; placed = true;
        float x = PadX + Lead + 6f, textW = TextWidth(s.W);
        float th = AvText.Height(title, textW);
        AvLay.Place(led.rectTransform, PadX, PadY + 4f, Led, Led);
        if (HasGlyph) AvLay.Place(glyph.rectTransform, PadX, PadY, Lead, Lead);
        AvLay.Place(title.rectTransform, x, PadY, textW, th);
        AvLay.Place(sub.rectTransform, x, PadY + th + 2f, textW, AvText.Height(sub, textW));
        AvLay.Place(stateWord.rectTransform, s.W - PadX - StateW, PadY, StateW, 16f);
    }

    public override void Restyle()
    {
        int look = (interactable ? 0 : 1) | (on ? 2 : 0) | (hover ? 4 : 0) | (pressed ? 8 : 0);
        if (look == styledLook && styledGen == AvStyleHost.FuiGeneration) return;
        styledLook = look; styledGen = AvStyleHost.FuiGeneration;
        string st = !interactable ? "disabled" : pressed ? "pressed" : on ? "on" : hover ? "hover" : null;
        AvStyle c = AvStyleHost.FuiStyle("cell", st);
        Color fill = AvStyleHost.Resolve(c.Background, AvTheme.SurfaceInert), edge = AvStyleHost.Resolve(c.Border, AvTheme.Hairline);
        if (on && !interactable)
        {
            AvStyle selected = AvStyleHost.FuiStyle("cell", "on");
            fill = AvStyleHost.Resolve(selected.Background, fill); fill.a *= .7f;
            edge = AvStyleHost.Resolve(selected.Border, edge).WithAlpha(.75f);
        }
        if (on && interactable && hover && !pressed) edge = Color.Lerp(edge, AvInk.Ink, .35f);
        frame.Paint(fill, edge);
        title.color = AvStyleHost.Resolve(c.Color, AvTheme.TextPrimary);
        sub.color = interactable ? AvStyleHost.FuiInk("cell-sub", AvTheme.Dim) : AvInk.Muted;
        stateWord.color = AvStyleHost.FuiInk("cell-state", AvTheme.Disabled, on ? "on" : null);
        if (!interactable) stateWord.color = Color.Lerp(sub.color, stateWord.color, .5f);
        led.color = AvStyleHost.FuiFill("cell-led", AvTheme.RailInert, on ? "on" : null);
        if (!interactable) led.color = led.color.WithAlpha(.75f);
        if (HasGlyph) glyph.color = on ? led.color : sub.color;
    }

    private bool HasGlyph => glyph != null && glyph.gameObject.activeSelf;
    private float Lead => HasGlyph ? AvGridTokens.IconTool : Led;
    private float TextWidth(float width) => Mathf.Max(1f, width - 2f * PadX - Lead - 6f -
        (stateWord.text.Length > 0 ? StateW + StateGap : 0f));
}
