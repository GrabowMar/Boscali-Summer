using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Presentation.Str;

internal static class StrInk
{
    internal static Color Of(StrInkRole role)
    {
        switch (role)
        {
            case StrInkRole.Effort:
            case StrInkRole.Wave: return AvInk.Effort;
            case StrInkRole.Own: return AvInk.Friendly;
            case StrInkRole.Hostile:
            case StrInkRole.Strike: return AvInk.Hostile;
            case StrInkRole.Offered: return AvInk.Key;
            case StrInkRole.Caution: return AvInk.State(AvState.Caution);
            case StrInkRole.Danger: return AvInk.State(AvState.Danger);
            default: return AvInk.Muted;
        }
    }

    internal static Rgba RgbaOf(StrInkRole role) => Of(role).ToRgba();

    internal static Color On(Color fill)
    {
        Color dark = AvInk.Ground, light = AvInk.Ink;
        Rgba f = fill.WithAlpha(1f).ToRgba();
        return Rgba.Contrast(dark.WithAlpha(1f).ToRgba(), f) >= Rgba.Contrast(light.WithAlpha(1f).ToRgba(), f) ? dark.WithAlpha(1f) : light;
    }
}

internal sealed class StrSlab
{
    private readonly AvFrame frame;
    private readonly TMP_Text text;

    internal RectTransform Rect { get; }

    internal StrSlab(RectTransform parent, string name, AvTextRole role = AvTextRole.Micro)
    {
        Rect = AvLay.Child(parent, name);
        frame = AvFrame.Add(Rect, "Frame", default(AvChamfer));
        AvLay.Fill(frame.rectTransform);
        text = AvText.Make(Rect, "Text", role, "", TextAlignmentOptions.Center);
        AvText.Fit(text, false);
        text.raycastTarget = false;
        AvLay.Fill(text.rectTransform, 1f);
    }

    internal string Text => text.text;

    internal void Set(string value, Color fill)
    {
        AvText.Set(text, value);
        frame.Paint(fill, fill);
        text.color = StrInk.On(fill);
    }

    internal void SetOutline(string value, Color ink)
    {
        AvText.Set(text, value);
        frame.Paint(ink.WithAlpha(0.10f), ink.WithAlpha(0.9f));
        text.color = ink;
    }

    internal void SetChip(string value, Color ink)
    {
        AvText.Set(text, value);
        frame.Paint(AvInk.Ground.WithAlpha(0.86f), ink.WithAlpha(0.95f));
        text.color = ink;
    }

    internal float WidthFor() => Mathf.Ceil(AvText.Width(text)) + 14f;

    internal void Place(float x, float y, float w, float h) => AvLay.Place(Rect, x, y, w, h);

    internal void SetActive(bool on)
    {
        if (Rect.gameObject.activeSelf != on) Rect.gameObject.SetActive(on);
    }
}

internal static class StrShapeInk
{
    internal const float GlyphRadius = 7f, StrokeWidth = 1.5f;

    internal static bool Glyph(AvQuadBuffer b, StrShape shape, float cx, float cy, float px, Rgba ink, Rgba under)
    {
        float r = GlyphRadius * px, w = StrokeWidth * px;
        switch (shape)
        {
            case StrShape.Cross: return AvStrokes.Cross(b, cx, cy, r * 0.85f, w, ink);
            case StrShape.Diamond: return AvStrokes.Diamond(b, cx, cy, r, w, ink);
            case StrShape.DiamondSolid: return Plate(b, cx, cy, r + 1.5f * px, under) & Plate(b, cx, cy, r, ink);
            case StrShape.Hex: return StrStrokes.Hex(b, cx, cy, r * 1.3f, w, ink);
            case StrShape.Box:
            {
                float hw = r * 1.2f, hh = r * 0.8f;
                return AvStrokes.Line(b, cx - hw, cy - hh, cx + hw, cy - hh, w, ink) & AvStrokes.Line(b, cx + hw, cy - hh, cx + hw, cy + hh, w, ink) &
                       AvStrokes.Line(b, cx + hw, cy + hh, cx - hw, cy + hh, w, ink) & AvStrokes.Line(b, cx - hw, cy + hh, cx - hw, cy - hh, w, ink);
            }
            case StrShape.Notch:
                return AvStrokes.Line(b, cx, cy - r, cx, cy + r * 0.6f, w * 1.6f, ink) &
                       b.Add(cx, cy + r * 0.6f, cx + r * 0.5f, cy + r * 1.3f, cx - r * 0.5f, cy + r * 1.3f, cx, cy + r * 0.6f, ink, ink, ink, ink);
            default: return true;
        }
    }

    private static bool Plate(AvQuadBuffer b, float cx, float cy, float r, Rgba c) =>
        b.Add(cx - r, cy, cx, cy + r, cx + r, cy, cx, cy - r, c, c, c, c);
}

internal sealed class StrControls
{
    internal readonly struct PressResult
    {
        public readonly bool Ok;
        public readonly StrAct Act;
        public PressResult(bool ok, StrAct act) { Ok = ok; Act = act; }
    }

    private sealed class Entry
    {
        public Func<StrAct> Gate, Press;
    }

    private readonly Dictionary<string, Entry> map = new Dictionary<string, Entry>(64);

    internal int Collisions { get; private set; }

    internal void Register(string id, Func<StrAct> gate, Func<StrAct> press)
    {
        if (string.IsNullOrEmpty(id) || press == null) return;
        if (map.ContainsKey(id)) Collisions++;
        map[id] = new Entry { Gate = gate, Press = press };
    }

    internal void Remove(string id)
    {
        if (id != null) map.Remove(id);
    }

    internal int Count => map.Count;

    internal PressResult Press(string id)
    {
        if (id == null || !map.TryGetValue(id, out Entry e)) return new PressResult(false, Unknown(id));
        StrAct gate = e.Gate != null ? e.Gate() : new StrAct(StrWhy.None, "");
        if (!gate.Allowed) return new PressResult(false, gate);
        StrAct done = e.Press();
        return new PressResult(done.Allowed, done);
    }

    internal void Clear()
    {
        map.Clear();
        Collisions = 0;
    }

    private static StrAct Unknown(string id) =>
        new StrAct(StrWhy.NoBoard, "NO CONTROL NAMED " + (string.IsNullOrEmpty(id) ? "NOTHING" : id.ToUpperInvariant()) + " ON THIS PAGE");
}

internal sealed class StrFlap
{
    internal const float Width = 84f, Height = 22f;
    private const float Cell = 17f, Gap = 2f;

    private readonly RectTransform rect;
    private readonly AvFrame[] cells = new AvFrame[4];
    private readonly TMP_Text[] digits = new TMP_Text[4];
    private readonly TMP_Text colon;
    private string shown = "";

    internal StrFlap(RectTransform parent, string name)
    {
        rect = AvLay.Child(parent, name);
        for (int i = 0; i < 4; i++)
        {
            RectTransform box = AvLay.Child(rect, "Digit " + i);
            cells[i] = AvFrame.Add(box, "Frame", default(AvChamfer));
            AvLay.Fill(cells[i].rectTransform);
            digits[i] = AvText.Make(box, "Number", AvTextRole.DataStrong, "", TextAlignmentOptions.Center);
            AvLay.Fill(digits[i].rectTransform);
        }
        colon = AvText.Make(rect, "Colon", AvTextRole.DataStrong, ":", TextAlignmentOptions.Center);
        Restyle();
    }

    internal void Set(string mmss)
    {
        mmss = mmss ?? "";
        if (mmss == shown) return;
        shown = mmss;
        for (int i = 0; i < 4; i++) digits[i].text = mmss.Length == 4 ? mmss[i].ToString() : "";
        colon.text = mmss.Length == 4 ? ":" : "";
    }

    internal void Place(float x, float y)
    {
        AvLay.Place(rect, x, y, Width, Height);
        float x0 = 0f;
        for (int i = 0; i < 4; i++)
        {
            if (i == 2) x0 += 8f;
            AvLay.Place(cells[i].transform.parent as RectTransform, x0, 0f, Cell, Height);
            x0 += Cell + Gap;
        }
        AvLay.Place(colon.rectTransform, 2f * (Cell + Gap) - 1f, 0f, 10f, Height - 2f);
    }

    internal void SetActive(bool on)
    {
        if (rect.gameObject.activeSelf != on) rect.gameObject.SetActive(on);
    }

    internal void Restyle(StrInkRole role = StrInkRole.Effort)
    {
        Color ink = StrInk.Of(role);
        for (int i = 0; i < 4; i++)
        {
            cells[i].Paint(AvInk.Inert, ink.WithAlpha(0.55f));
            digits[i].color = AvInk.Ink;
        }
        colon.color = ink;
    }
}

internal sealed class StrLaneBar
{
    internal const float PadTop = 9f, PadBottom = 3f;

    private readonly RectTransform rect;
    private readonly AvVector vector;
    private float w = -1f, h = -1f, value = float.NaN, trend = float.NaN;
    private bool dirty = true;

    internal StrLaneBar(RectTransform parent, string name)
    {
        rect = AvLay.Child(parent, name);
        vector = AvVector.Create(rect, "Lane", StrStrokes.LaneQuads);
    }

    internal void Set(float share, float change)
    {
        if (share.Equals(value) && change.Equals(trend)) return;
        value = share; trend = change; dirty = true;
    }

    internal void Place(float x, float y, float width, float height)
    {
        AvLay.Place(rect, x, y - PadTop, width, height + PadTop + PadBottom);
        if (!width.Equals(w) || !height.Equals(h)) { w = width; h = height; dirty = true; }
        Draw();
    }

    internal void Restyle() { dirty = true; Draw(); }

    internal void SetActive(bool on)
    {
        if (rect.gameObject.activeSelf != on) rect.gameObject.SetActive(on);
    }

    private void Draw()
    {
        if (!dirty || w <= 0f || h <= 0f) return;
        dirty = false;
        vector.Buffer.Clear();
        var lane = new StrLane
        {
            X = 0f, Y = PadBottom, W = w, H = h, Value = value, Trend = trend,
            Own = AvInk.Friendly.WithAlpha(0.85f).ToRgba(), Hostile = AvInk.Hostile.WithAlpha(0.85f).ToRgba(),
            Notch = AvInk.Ink.ToRgba(), Ghost = AvInk.Ink.WithAlpha(0.7f).ToRgba(), Tick = AvInk.Ink.WithAlpha(0.25f).ToRgba(),
        };
        StrStrokes.LaneBar(vector.Buffer, in lane);
        vector.Commit();
    }
}
