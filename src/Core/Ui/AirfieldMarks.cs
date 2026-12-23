using System.Collections.Generic;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// The pickable airfields of one map: how each looks, where its name goes and which one a point is on. The host gives
/// positions in its own units (y up) and draws <see cref="Paint"/>'s quads wherever its layering wants them.
/// </summary>
public sealed class AirfieldMarks
{
    /// <summary>Quads for a whole map of airfields, plates and rings included.</summary>
    public const int Room = 4500;
    private const float NameMax = 240f;
    private static readonly Rgba Gold = new(241f / 255f, 220f / 255f, 170f / 255f, 1f);

    private struct Mark
    {
        public Vector2 At;
        public string Caption;
        public Color Side;
        public bool Usable, Hovered, Chosen, Named, Home;
        public AirfieldBox Name; // no width when it got no name
    }

    private readonly List<Mark> marks = new();
    private readonly List<AirfieldBox> taken = new();
    private readonly List<TMP_Text> texts = new();
    // Add and Layout run every frame: a caption is put together and its width measured once.
    private readonly Dictionary<(string, int), string> captions = new();
    private readonly Dictionary<string, float> widths = new();
    private readonly RectTransform host;
    private float scale = 1f;

    public AirfieldMarks(RectTransform host) => this.host = host;

    public int Count => marks.Count;
    public Vector2 At(int i) => marks[i].At;
    /// <summary>Where that airfield's name went; no width when it has none.</summary>
    public AirfieldBox NameBox(int i) => marks[i].Name;

    /// <summary>The colours of a mark on <paramref name="side"/>'s field, for a picture that draws one by itself.</summary>
    public static AirfieldInks Inks(Color side) =>
        new(side.ToRgba(), AvInk.Ground.ToRgba().WithAlpha(.9f), AvInk.Ink.ToRgba(), Gold);
    public void Clear() => marks.Clear();

    /// <summary><paramref name="named"/> false: the name shows only under the pointer.</summary>
    public void Add(Vector2 at, string name, AirfieldUse use, Color side, bool hovered, bool chosen, bool named = true,
        bool home = false)
    {
        if (!captions.TryGetValue((name, (int)use), out string caption))
            captions[(name, (int)use)] = caption = AirfieldLook.Caption(name, use);
        marks.Add(new Mark
        {
            At = at, Side = side, Usable = AirfieldLook.Usable(use), Hovered = hovered, Chosen = chosen, Named = named,
            Home = home, Caption = caption
        });
    }

    /// <summary>Finds a place for every name inside <paramref name="bounds"/> and puts the text there. Call after the last Add.</summary>
    public void Layout(Rect bounds, float symbolScale)
    {
        scale = symbolScale;
        var map = new AirfieldBox(bounds.xMin, bounds.yMin, bounds.width, bounds.height);
        taken.Clear();
        float disc = (AirfieldLook.Radius + 2f) * scale;
        for (int i = 0; i < marks.Count; i++)
            taken.Add(new AirfieldBox(marks[i].At.x - disc, marks[i].At.y - disc, 2f * disc, 2f * disc));
        // The chosen field is named first and the rest in a fixed order, so no name moves under the pointer. The
        // pointed field gets a name last if it has none.
        int used = 0;
        for (int i = 0; i < marks.Count; i++) if (marks[i].Chosen && marks[i].Named) used = PlaceName(i, used, true, map);
        for (int i = 0; i < marks.Count; i++) if (!marks[i].Chosen && marks[i].Named) used = PlaceName(i, used, false, map);
        for (int i = 0; i < marks.Count; i++)
            if (marks[i].Hovered && marks[i].Name.W <= 0f) used = PlaceName(i, used, true, map);
        for (int i = used; i < texts.Count; i++) AvLay.Show(texts[i], false);
        Signature = Fingerprint();
    }

    private int PlaceName(int i, int used, bool force, in AirfieldBox map)
    {
        Mark mark = marks[i];
        TMP_Text text = Text(used);
        float gap = (mark.Chosen ? AirfieldLook.ChosenRadius + 4f : AirfieldLook.Radius + 6f) * scale;
        if (!AirfieldLook.TryLabel(mark.At.x, mark.At.y, Mathf.Min(Width(text, mark.Caption) + 10f, NameMax),
                AirfieldLook.LabelHeight, gap, map, taken, force, out AirfieldBox box))
            return used;
        AvText.Set(text, mark.Caption);
        mark.Name = box;
        marks[i] = mark;
        Place(text.rectTransform, box);
        text.color = mark.Chosen ? new Color(Gold.R, Gold.G, Gold.B) : mark.Usable ? AvInk.Ink : AvInk.Dim;
        AvLay.Show(text, true);
        return used + 1;
    }

    private float Width(TMP_Text slot, string caption)
    {
        if (widths.TryGetValue(caption, out float width)) return width;
        AvLay.Show(slot, true); // measured while live; Layout hides it again if no name lands in it
        AvText.Set(slot, caption);
        width = AvText.Width(slot);
        if (slot.isActiveAndEnabled && slot.font != null) widths[caption] = width;
        return width;
    }

    /// <summary>Changes when what <see cref="Paint"/> would draw changes.</summary>
    public int Signature { get; private set; }

    private int Fingerprint()
    {
        int hash = marks.Count;
        // Not one long tuple: Mono boxes those.
        foreach (Mark mark in marks)
        {
            hash = unchecked(hash * 397 ^ (Mathf.RoundToInt(mark.At.x * 2f), Mathf.RoundToInt(mark.At.y * 2f)).GetHashCode());
            hash = unchecked(hash * 397 ^ (mark.Usable, mark.Hovered, mark.Chosen, mark.Home).GetHashCode());
            hash = unchecked(hash * 397 ^ (mark.Name.X, mark.Name.Y, mark.Name.W).GetHashCode());
            hash = unchecked(hash * 397 ^ mark.Side.GetHashCode());
        }
        return hash;
    }

    /// <summary>Appends the name plates and the marks. The caller clears and commits its own buffer.</summary>
    public void Paint(AvQuadBuffer q)
    {
        Rgba plate = AvInk.Ground.ToRgba().WithAlpha(.8f);
        foreach (Mark mark in marks)
            if (mark.Name.W > 0f) AvStrokes.Fill(q, mark.Name.X, mark.Name.Y, mark.Name.W, mark.Name.H, plate);
        // The rings of the chosen and the pointed field lie over their neighbours' discs.
        for (int pass = 0; pass < 2; pass++)
        foreach (Mark mark in marks)
        {
            if ((mark.Chosen || mark.Hovered) != (pass == 1)) continue;
            AirfieldLook.Paint(q, mark.At.x, mark.At.y, scale, mark.Usable, mark.Hovered, mark.Chosen, Inks(mark.Side), mark.Home);
        }
    }

    /// <summary>The airfield whose disc is nearest within reach of the point, else the one whose name holds it; -1 for none.</summary>
    public int Hit(Vector2 at)
    {
        int best = -1;
        float reach = AirfieldLook.Reach * scale, nearest = reach * reach;
        for (int i = 0; i < marks.Count; i++)
        {
            float distance = (marks[i].At - at).sqrMagnitude;
            if (distance > nearest) continue;
            nearest = distance;
            best = i;
        }
        if (best >= 0) return best;
        for (int i = 0; i < marks.Count; i++)
            if (marks[i].Name.W > 0f && marks[i].Name.Holds(at.x, at.y)) return i;
        return -1;
    }

    /// <summary>How far a point is from that airfield; nothing on its name.</summary>
    public float Distance(int i, Vector2 at) => marks[i].Name.Holds(at.x, at.y) ? 0f : (marks[i].At - at).magnitude;

    public void Hide()
    {
        marks.Clear();
        foreach (TMP_Text text in texts) AvLay.Show(text, false);
    }

    private TMP_Text Text(int i)
    {
        while (texts.Count <= i)
        {
            TMP_Text made = AvText.Make(host, "Airfield name", AvTextRole.ProseSmall, "", TextAlignmentOptions.Midline);
            made.overflowMode = TextOverflowModes.Ellipsis;
            made.raycastTarget = false;
            // Placed from the host's middle by its own lower left corner, like the plate under it.
            made.rectTransform.anchorMin = made.rectTransform.anchorMax = new Vector2(.5f, .5f);
            made.rectTransform.pivot = Vector2.zero;
            texts.Add(made);
        }
        return texts[i];
    }

    private void Place(RectTransform t, in AirfieldBox box)
    {
        t.anchoredPosition = new Vector2(box.X, box.Y) - host.rect.center;
        t.sizeDelta = new Vector2(box.W, box.H);
    }
}
