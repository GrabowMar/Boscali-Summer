using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// The lines the quick map draws over the game's own map: range rings and a heading line from the player, north,
/// an arrow to the landing zone, mark or return field, and the grid letters and numbers when north is up.
/// All positions are frame units from the middle of the map square.
/// </summary>
internal sealed class QuickMapOverlay
{
    private const int MaxRings = 3, MaxGridLabels = 24;
    private const float EdgeInset = 26f;

    internal struct Scene
    {
        public float Side, Rotation, Heading, PxPerMetre;
        public bool Imperial, Flying, Extras;
        public Vector2 Own;
        /// <summary>Label of the cue, or null. <see cref="CueWhenOffMap"/> draws it only when the point is off the square.</summary>
        public string Cue;
        public Vector2 CueAt;
        public bool CueWhenOffMap;
        /// <summary>Frame x of the first grid column's middle, frame y of the first grid row's middle, and one square's width.</summary>
        public float GridX, GridY, GridStep;
        public int Columns, Rows;
    }

    private RectTransform root;
    private AvVector ink;
    private TMP_Text cueText, northText;
    private readonly TMP_Text[] ringText = new TMP_Text[MaxRings];
    private readonly TMP_Text[] columnText = new TMP_Text[MaxGridLabels];
    private readonly TMP_Text[] rowText = new TMP_Text[MaxGridLabels];
    private readonly string[] ringNames = new string[MaxRings];
    private float namedStep = -1f;
    private bool namedImperial;
    private int drawn = int.MinValue;

    internal RectTransform Layer => root;
    internal float LastRingStepMetres { get; private set; }

    internal void Ensure(RectTransform frame)
    {
        if (root != null && root.parent == frame) return;
        Destroy();
        root = AvLay.Child(frame, "BoscaliQuickMapOverlay");
        AvLay.Fill(root);
        root.gameObject.AddComponent<RectMask2D>();
        AvLay.Nest(root, false);
        // A vector draws from its parent's origin, so it gets a parent of no size in the middle of the square.
        RectTransform centre = AvLay.Child(root, "Centre");
        Centre(centre, Vector2.zero);
        ink = AvVector.Create(centre, "Lines", 900);
        ink.raycastTarget = false;
        for (int i = 0; i < MaxRings; i++) ringText[i] = Label("Ring" + i, AvTextRole.DataSmall, new Vector2(70f, 18f));
        for (int i = 0; i < MaxGridLabels; i++)
        {
            columnText[i] = Label("Column" + i, AvTextRole.DataStrong, new Vector2(30f, 18f));
            rowText[i] = Label("Row" + i, AvTextRole.DataStrong, new Vector2(30f, 18f));
            columnText[i].text = i.ToString(CultureInfo.InvariantCulture);
            rowText[i].text = ((char)('A' + i)).ToString();
        }
        cueText = Label("Cue", AvTextRole.Label, new Vector2(150f, 20f));
        northText = Label("North", AvTextRole.Head, new Vector2(24f, 20f));
        northText.text = "N";
        drawn = int.MinValue;
    }

    internal void Present(in Scene s)
    {
        if (root == null) return;
        float step = 0f, ringPx = 0f;
        int rings = 0;
        if (s.Extras && s.Flying)
            step = QuickMapMath.RingStepMetres(s.Side, s.PxPerMetre, 1f, s.Rotation == 0f, s.Imperial, out rings, out ringPx);
        LastRingStepMetres = step;

        // The picture only changes when the view moves by something a player can see.
        int hash = 17;
        unchecked
        {
            void Mix(float v) => hash = hash * 31 + Mathf.RoundToInt(v * 2f);
            Mix(s.Side); Mix(s.Own.x); Mix(s.Own.y); Mix(s.Rotation * 2f); Mix(s.Heading); Mix(ringPx); Mix(step / 100f);
            Mix(s.CueAt.x); Mix(s.CueAt.y); Mix(s.Cue == null ? 0f : s.Cue.GetHashCode() % 4096);
            Mix(s.GridX); Mix(s.GridY); Mix(s.GridStep);
            Mix(s.Columns * 100 + s.Rows + (s.Flying ? 1000 : 0) + (s.Extras ? 2000 : 0) + (s.Imperial ? 4000 : 0));
        }
        if (hash == drawn) return;
        drawn = hash;

        AvQuadBuffer b = ink.Buffer;
        b.Clear();
        float half = s.Side * .5f;
        Rgba line = AvInk.Ink.ToRgba();
        Rgba faint = line.WithAlpha(.35f), mid = line.WithAlpha(.65f);

        if (step != namedStep || s.Imperial != namedImperial) // built once per step, not once per redraw
        {
            namedStep = step;
            namedImperial = s.Imperial;
            for (int i = 0; i < MaxRings; i++)
                ringNames[i] = Mathf.RoundToInt(step * (i + 1) / (s.Imperial ? 1852f : 1000f))
                    .ToString(CultureInfo.InvariantCulture) + (s.Imperial ? " NM" : " KM");
        }

        for (int i = 0; i < MaxRings; i++)
        {
            float r = ringPx * (i + 1);
            bool on = i < rings;
            var at = s.Own + new Vector2(r * .7071f + 4f, r * .7071f + 4f);
            if (on) AvStrokes.DashedRing(b, s.Own.x, s.Own.y, r, Mathf.Clamp((int)(r * .25f), 28, 90), .5f, HudStroke.Hairline, faint);
            on &= Mathf.Abs(at.x) < half - 40f && Mathf.Abs(at.y) < half - 20f;
            if (on) Show(ringText[i], at, ringNames[i], AvInk.Dim);
            else AvBind.Active(ringText[i], false);
        }

        if (s.Flying)
        {
            float a = (s.Heading - s.Rotation) * Mathf.Deg2Rad;
            var dir = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
            Vector2 from = s.Own + dir * 18f, to = s.Own + dir * s.Side * 1.5f;
            AvStrokes.Line(b, from.x, from.y, to.x, to.y, HudStroke.Hairline, mid);
        }

        bool north = Mathf.Abs(Mathf.DeltaAngle(s.Rotation, 0f)) > 1f;
        AvBind.Active(northText, north);
        if (north)
        {
            QuickMapMath.NorthEdgePoint(half, s.Rotation, 24f, out float ex, out float ey, out float inX, out float inY, out float lx, out float ly);
            AvStrokes.Line(b, ex, ey, inX, inY, HudStroke.Heavy, line);
            northText.rectTransform.anchoredPosition = new Vector2(lx, ly);
            northText.color = AvInk.Ink;
        }

        DrawCue(s, b, half);
        DrawGrid(s, half);
        ink.Commit();
    }

    private void DrawCue(in Scene s, AvQuadBuffer b, float half)
    {
        float limit = half - EdgeInset;
        bool off = Mathf.Abs(s.CueAt.x) > limit || Mathf.Abs(s.CueAt.y) > limit;
        bool show = s.Cue != null && (off || !s.CueWhenOffMap);
        AvBind.Active(cueText, show);
        if (!show) return;
        Rgba hi = AvInk.Select.ToRgba();
        Vector2 at = s.CueAt;
        if (off)
        {
            at *= limit / Mathf.Max(Mathf.Abs(at.x), Mathf.Abs(at.y));
            AvStrokes.Chevron(b, at.x, at.y, 12f, Mathf.Atan2(s.CueAt.y, s.CueAt.x) * Mathf.Rad2Deg, HudStroke.Heavy, hi);
        }
        else AvStrokes.Diamond(b, at.x, at.y, 8f, HudStroke.Standard, hi);
        var label = new Vector2(Mathf.Clamp(at.x, 80f - half, half - 80f), at.y + (at.y > 0f ? -20f : 20f));
        Show(cueText, label, s.Cue, AvInk.Select);
    }

    private void DrawGrid(in Scene s, float half)
    {
        bool on = s.GridStep > 30f && Mathf.Abs(Mathf.DeltaAngle(s.Rotation, 0f)) <= 1f;
        for (int i = 0; i < MaxGridLabels; i++)
        {
            float x = s.GridX + i * s.GridStep, y = s.GridY - i * s.GridStep;
            bool column = on && i < s.Columns && Mathf.Abs(x) < half - 14f;
            bool row = on && i < s.Rows && Mathf.Abs(y) < half - 14f;
            AvBind.Active(columnText[i], column);
            AvBind.Active(rowText[i], row);
            if (column) Show(columnText[i], new Vector2(x, half - 12f), null, AvInk.Ink);
            if (row) Show(rowText[i], new Vector2(12f - half, y), null, AvInk.Ink);
        }
    }

    internal void Destroy()
    {
        if (root != null) Object.Destroy(root.gameObject);
        root = null;
        ink = null;
        cueText = northText = null;
        for (int i = 0; i < MaxRings; i++) ringText[i] = null;
        for (int i = 0; i < MaxGridLabels; i++) columnText[i] = rowText[i] = null;
        drawn = int.MinValue;
        LastRingStepMetres = 0f;
    }

    private static void Show(TMP_Text text, Vector2 at, string value, Color color)
    {
        AvBind.Active(text, true);
        if (value != null) AvText.Set(text, value);
        if (text.rectTransform.anchoredPosition != at) text.rectTransform.anchoredPosition = at;
        AvBind.Color(text, color);
    }

    private TMP_Text Label(string name, AvTextRole role, Vector2 size)
    {
        TMP_Text t = AvText.Make(root, name, role, "", TextAlignmentOptions.Center);
        Centre(t.rectTransform, size);
        t.gameObject.SetActive(false);
        return t;
    }

    private static void Centre(RectTransform t, Vector2 size)
    {
        t.anchorMin = t.anchorMax = t.pivot = new Vector2(.5f, .5f);
        t.anchoredPosition = Vector2.zero;
        t.sizeDelta = size;
    }
}
