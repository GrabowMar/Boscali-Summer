using System.Collections.Generic;
using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Features.Support.Presentation;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Fronts;

internal sealed class FrontSkin
{
    private readonly List<Action> parts = new List<Action>(64);

    public void Add(Action restyle) { parts.Add(restyle); restyle(); }

    public void Apply() { for (int i = 0; i < parts.Count; i++) parts[i](); }
}

internal static class FrontKit
{
    public const float HeaderH = 22f;

    public static TMP_Text Mono(RectTransform p, string name, float x, float y, float w, float h, float size, TextAlignmentOptions a,
        bool strong = false, float tracking = 0f, string text = null)
    {
        TMP_Text t = C2Kit.Mono(p, name, size, a, strong, tracking);
        AvLay.Place(t.rectTransform, x, y, w, h);
        t.color = AvInk.Ink;
        t.raycastTarget = false;
        if (!string.IsNullOrEmpty(text)) t.text = text;
        return t;
    }

    public static TMP_Text Cond(RectTransform p, string name, float x, float y, float w, float h, float size, TextAlignmentOptions a,
        AvTextRole role = AvTextRole.Head)
    {
        TMP_Text t = C2Kit.Cond(p, name, role, size, a);
        AvLay.Place(t.rectTransform, x, y, w, h);
        t.color = AvInk.Ink;
        t.raycastTarget = false;
        return t;
    }

    public static void Set(TMP_Text t, string s, Color c)
    {
        AvText.Set(t, s);
        if (t.color != c) t.color = c;
    }

    public static string Fit(TMP_Text t, string s, float size)
    {
        float w = t.rectTransform.rect.width;
        AvText.Size(t, size);
        if (!string.IsNullOrEmpty(s) && C2Kit.Width(t, s) > w) AvText.Size(t, AvTokens.FontMicro);
        return C2Kit.FitTo(t, s, w);
    }

    public static Image Solid(RectTransform p, string name, float x, float y, float w, float h, Color c)
    {
        Image i = AvLay.Solid(p, name, c);
        AvLay.Place(i.rectTransform, x, y, w, h);
        return i;
    }

    public static AvFrame Panel(RectTransform p, string name, float x, float y, float w, float h, float chamfer = 0f, float bracket = 0f)
    {
        AvFrame f = AvFrame.Add(p, name, chamfer > 0f ? AvChamfer.Diagonal(chamfer) : default(AvChamfer));
        f.Bracket = bracket;
        AvLay.Place(f.rectTransform, x, y, w, h);
        return f;
    }

    public static string Clock(float seconds) => BoscaliSummer.Features.Support.Domain.Fronts.FrontRules.Clock(seconds);

    public static string Signed(int v) => v > 0 ? "+" + v : v.ToString();

    public static void Cross(FrontVector g, Vector2 p, float r, Color k)
    {
        g.Line(p + new Vector2(-r, -r), p + new Vector2(r, r), 2f, k);
        g.Line(p + new Vector2(-r, r), p + new Vector2(r, -r), 2f, k);
    }

    public static void Brackets(FrontVector g, Vector2 p, float r, Color k)
    {
        for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
            {
                Vector2 q = p + new Vector2(sx * r, sy * r);
                g.Line(q, q + new Vector2(-sx * 6f, 0f), 1.8f, k);
                g.Line(q, q + new Vector2(0f, -sy * 6f), 1.8f, k);
            }
    }

    public static void Put(RectTransform t, float x, float y, float w, float h)
    {
        if (t != null) AvLay.Place(t, x, y, w, h);
    }

    public static void Show(Component c, bool on) => AvLay.Show(c, on);

    public static void Show(GameObject g, bool on) => AvLay.Show(g, on);

    public static TMP_Text Head(RectTransform p, string name, float x, float y, float w, string text = "", float size = 11.5f)
    {
        TMP_Text t = Mono(p, name, x, y, w, 18f, size, TextAlignmentOptions.MidlineLeft, true, 1f);
        if (!string.IsNullOrEmpty(text)) t.text = text;
        return t;
    }

    public static RawImage Raw(RectTransform p, string name, bool enabled = false)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(p, false);
        RawImage r = go.AddComponent<RawImage>();
        r.raycastTarget = false;
        r.enabled = enabled;
        return r;
    }

    public static FrontVector Vec(RectTransform p, string name, float w, float h)
    {
        FrontVector v = FrontVector.Add(p, name);
        AvLay.Place(v.rectTransform, 0f, 0f, w, h);
        return v;
    }

    public static Image ClickHit(RectTransform p, string name, float x, float y, float w, float h, Action click,
        Action<bool> hover = null, bool active = true)
    {
        Image hit = Solid(p, name, x, y, w, h, Color.clear);
        hit.raycastTarget = true;
        AvHit av = AvHit.On(hit);
        if (click != null) av.Click = e => { if (e.button == UnityEngine.EventSystems.PointerEventData.InputButton.Left) click(); };
        if (hover != null) av.Hover = hover;
        if (!active) hit.gameObject.SetActive(false);
        return hit;
    }

    public static void PickRing(FrontVector g, Vector2 p, float r, Color k, bool disc = true)
    {
        if (disc) g.Disc(p, r, k.WithAlpha(0.11f), 48);
        g.Ring(p, r, 1.8f, k.WithAlpha(0.95f), 64);
        g.Ring(p, r + 4f, 1f, k.WithAlpha(0.4f), 64, 1f, 1f);
    }

    public static bool WheelScroll(RectTransform box, Vector2 mouse, ref int scroll, int count, bool moreBelow)
    {
        float wheel = FrontPointer.Wheel;
        if (Mathf.Abs(wheel) <= 0.01f || box == null || !box.gameObject.activeInHierarchy ||
            !RectTransformUtility.RectangleContainsScreenPoint(box, mouse, null)) return false;
        int to = Mathf.Clamp(scroll + (wheel > 0f ? -1 : 1), 0, Math.Max(0, count - 1));
        if (to == scroll || (wheel <= 0f && !moreBelow)) return false;
        scroll = to;
        return true;
    }

    public static void Slab(FrontVector g, float x, float y, float w, float h, Color fill, Color edge, Color rail)
    {
        g.Rect(x, y, w, h, fill);
        g.Frame(x, y, w, h, 1f, edge);
        g.Rect(x, y, 3f, h, rail.WithAlpha(0.9f));
    }

    public static AvControl Button(RectTransform p, string label, float x, float y, float w, float h, Color accent, Action click, string help = "",
        AvButtonStyle style = AvButtonStyle.Default, AvIcon icon = AvIcon.None)
    {
        AvControl c = AvControl.Make(p, new AvControl.Spec(label, click, style, icon));
        c.Accent = accent;
        AvLay.Place(c.Rect, x, y, w, h);
        c.SingleLine();
        if (!string.IsNullOrEmpty(help)) c.Help = help;
        return c;
    }

    public static TMP_Text Wrap(RectTransform p, string name, float x, float y, float w, float h, float size,
        TextAlignmentOptions align = TextAlignmentOptions.TopLeft, bool autoSize = false, bool strong = false)
    {
        TMP_Text t = Mono(p, name, x, y, w, h, size, align, strong);
        t.enableWordWrapping = true;
        if (autoSize) { t.enableAutoSizing = true; t.fontSizeMin = AvTokens.FontMicro; t.fontSizeMax = size; }
        return t;
    }

    public static bool Local(RectTransform target, Vector2 screen, out Vector2 p)
    {
        p = default;
        if (target == null || !RectTransformUtility.ScreenPointToLocalPointInRectangle(target, screen, null, out Vector2 lp)) return false;
        p = new Vector2(lp.x - target.rect.xMin, target.rect.yMax - lp.y);
        return true;
    }

    public static Color Tone(AvState s) => s == AvState.Inert ? AvInk.Muted : s == AvState.Info ? AvInk.Key : OpsInk.Word(s);
}

internal enum FrontLook
{
    Plain,

    Console,

    Terminal,

    Folder,
}

internal sealed class FrontBox
{
    private const float TagH = 14f;

    private readonly AvFrame frame;
    private readonly Image band, rule, rail, tagPlate;
    private readonly TMP_Text title, meta, icon, tag;
    private readonly FrontVector dress;
    private readonly FrontLook look;
    private readonly float textX;
    private Color metaTone;
    private bool laidOut;

    public RectTransform Rect { get; }
    public float Width { get; private set; }
    public float Height { get; private set; }

    public FrontBox(RectTransform parent, FrontSkin skin, string name, float x, float y, float w, float h, string heading, AvIcon glyph = AvIcon.None,
        FrontLook look = FrontLook.Plain)
    {
        Width = w; Height = h; this.look = look;
        Rect = AvLay.Child(parent, "Box " + name);
        AvLay.Place(Rect, x, y, w, h);
        bool paper = look == FrontLook.Folder;
        frame = FrontKit.Panel(Rect, "Frame", 0f, 0f, w, h, 6f, 7f);
        if (paper) dress = FrontKit.Vec(Rect, "Dress", w, h);
        band = FrontKit.Solid(Rect, "Band", 1f, 1f, w - 2f, FrontKit.HeaderH - 1f, Color.clear);
        rail = FrontKit.Solid(Rect, "Rail", 1f, 1f, 3f, FrontKit.HeaderH - 1f, Color.clear);
        rule = FrontKit.Solid(Rect, "Rule", 1f, FrontKit.HeaderH, w - 2f, paper ? 2f : 1f, Color.clear);
        textX = 10f;
        if (glyph != AvIcon.None)
        {
            icon = AvIcons.Make(Rect, glyph, 14f, AvInk.Dim);
            AvLay.Place(icon.rectTransform, 8f, 4f, 14f, 14f);
            textX = 28f;
        }
        if (look == FrontLook.Console) tagPlate = FrontKit.Solid(Rect, "TagPlate", textX, 4f, 0f, TagH, Color.clear);
        if (look != FrontLook.Plain)
            tag = FrontKit.Mono(Rect, "Tag", textX, 0f, 0f, FrontKit.HeaderH, 10.5f, TextAlignmentOptions.MidlineLeft, true, 1f);
        title = FrontKit.Cond(Rect, "Title", textX, 0f, w * 0.55f, FrontKit.HeaderH, 12.5f, TextAlignmentOptions.MidlineLeft);
        title.characterSpacing = 3f;
        title.text = heading;
        meta = FrontKit.Mono(Rect, "Meta", w * 0.45f - 8f, 0f, w * 0.55f, FrontKit.HeaderH, 10.5f, TextAlignmentOptions.MidlineRight);
        Layout();
        skin.Add(Restyle);
    }

    public void SetMeta(string text, Color tone) { metaTone = tone; FrontKit.Set(meta, text, tone); }

    public void Resize(float w, float h)
    {
        Width = w; Height = h;
        AvLay.Place(Rect, 0f, 0f, w, h);
        AvLay.Place(frame.rectTransform, 0f, 0f, w, h);
        AvLay.Place(band.rectTransform, 1f, 1f, w - 2f, FrontKit.HeaderH - 1f);
        AvLay.Place(rule.rectTransform, 1f, FrontKit.HeaderH, w - 2f, look == FrontLook.Folder ? 2f : 1f);
        if (dress != null) AvLay.Place(dress.rectTransform, 0f, 0f, w, h);
        AvLay.Place(meta.rectTransform, w * 0.45f - 8f, 0f, w * 0.55f, FrontKit.HeaderH);
        laidOut = false;
        Restyle();
    }

    public FrontBox Tagged(string text)
    {
        if (tag == null) return this;
        tag.text = text ?? "";
        laidOut = false;
        Layout();
        return this;
    }

    private void Layout()
    {
        if (laidOut || !Rect.gameObject.activeInHierarchy) return;
        laidOut = true;
        float x = textX;
        if (tag != null && tag.text.Length > 0)
        {
            float tw = C2Kit.Width(tag, tag.text) + 2f;
            if (look == FrontLook.Console)
            {
                AvLay.Place(tagPlate.rectTransform, x - 3f, 4f, tw + 6f, TagH);
                AvLay.Place(tag.rectTransform, x, 0f, tw, FrontKit.HeaderH);
                x += tw + 12f;
            }
            else if (look == FrontLook.Terminal)
            {
                AvLay.Place(tag.rectTransform, x, 0f, tw, FrontKit.HeaderH);
                x += tw + 8f;
            }
        }
        float titleW = C2Kit.Width(title, title.text) + 2f;
        AvLay.Place(title.rectTransform, x, 0f, Mathf.Max(titleW, Width * 0.55f - (x - textX)), FrontKit.HeaderH);
        if (look != FrontLook.Folder) return;

        float tabEnd = x + titleW + 10f;
        if (tag != null && tag.text.Length > 0)
        {
            float tw = C2Kit.Width(tag, tag.text) + 2f;
            AvLay.Place(tag.rectTransform, tabEnd + 4f, 0f, tw, FrontKit.HeaderH);
            tabEnd += tw + 14f;
        }
        AvLay.Place(band.rectTransform, 1f, 1f, tabEnd - 1f, FrontKit.HeaderH - 1f);
        dress.Clear();
        dress.Tri(new Vector2(tabEnd, 1f), new Vector2(tabEnd + 12f, FrontKit.HeaderH), new Vector2(tabEnd, FrontKit.HeaderH), RoomInk.OliveGlass);
        dress.Flush();
    }

    private void Restyle()
    {
        Layout();
        switch (look)
        {
            case FrontLook.Console:
                frame.Paint(RoomInk.ConsoleBody, RoomInk.Bezel.WithAlpha(0.9f));
                frame.BracketColor = RoomInk.Ice;
                band.color = RoomInk.Plate;
                rail.color = RoomInk.Telemetry;
                rule.color = RoomInk.Bezel.WithAlpha(0.8f);
                title.color = RoomInk.Engrave;
                tagPlate.color = RoomInk.Telemetry;
                tag.color = RoomInk.Plate.WithAlpha(1f);
                if (icon != null) icon.color = RoomInk.Telemetry;
                break;
            case FrontLook.Terminal:
                frame.Paint(RoomInk.Crt, RoomInk.Phosphor.WithAlpha(0.3f));
                frame.BracketColor = RoomInk.Phosphor;
                band.color = RoomInk.CrtBar;
                rail.color = RoomInk.Phosphor;
                rule.color = RoomInk.Phosphor.WithAlpha(0.3f);
                title.color = RoomInk.PhosphorInk;
                tag.color = RoomInk.PhosphorDim;
                if (icon != null) icon.color = RoomInk.Phosphor;
                break;
            case FrontLook.Folder:
                frame.Paint(RoomInk.Board, RoomInk.Gold.WithAlpha(0.35f));
                frame.BracketColor = RoomInk.Gold;
                band.color = RoomInk.OliveGlass;
                rail.color = RoomInk.Gold;
                rule.color = RoomInk.Gold.WithAlpha(0.5f);
                title.color = RoomInk.FieldInk;
                tag.color = RoomInk.Gold;
                if (icon != null) icon.color = RoomInk.Gold;
                break;
            default:
                frame.Paint(AvInk.Surface.WithAlpha(0.62f), AvInk.Hairline);
                frame.BracketColor = AvInk.Frame.WithAlpha(0.8f);
                band.color = AvInk.Raised.WithAlpha(0.7f);
                rail.color = AvInk.Select;
                rule.color = AvInk.Frame.WithAlpha(0.55f);
                title.color = AvInk.Ink;
                if (icon != null) icon.color = AvInk.Dim;
                break;
        }
        Color quiet = look == FrontLook.Terminal ? RoomInk.PhosphorDim : look == FrontLook.Console ? RoomInk.Engrave.WithAlpha(0.75f)
            : look == FrontLook.Folder ? RoomInk.Gold.WithAlpha(0.8f) : AvInk.Dim;
        if (meta != null) meta.color = metaTone.a > 0f ? metaTone : quiet;
    }
}

internal sealed class FrontBar
{
    private readonly Image well, fill;
    private readonly float w, h;
    private float shown = -1f;
    private Color tone = Color.clear;

    public FrontBar(RectTransform parent, FrontSkin skin, float x, float y, float width, float height)
    {
        w = width; h = height;
        well = FrontKit.Solid(parent, "BarWell", x, y, width, height, Color.clear);
        fill = FrontKit.Solid(parent, "BarFill", x + 1f, y + 1f, 0f, height - 2f, Color.clear);
        skin.Add(() => well.color = AvInk.Ground.WithAlpha(0.92f));
    }

    public void Set(float fraction, Color color)
    {
        fraction = Mathf.Clamp01(fraction);
        if (Mathf.Abs(fraction - shown) > 0.0005f)
        {
            shown = fraction;
            fill.rectTransform.sizeDelta = new Vector2(Mathf.Round((w - 2f) * fraction), h - 2f);
        }
        if (tone != color) { tone = color; fill.color = color; }
    }

    public void Show(bool on)
    {
        if (well.gameObject.activeSelf != on) { well.gameObject.SetActive(on); fill.gameObject.SetActive(on); }
    }
}
