using Cysharp.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// The lines the quick map draws over the game's own map: range rings, a ring and a heading line on the player, north,
/// an arrow to the landing zone, mark or return field, and the grid letters and numbers when north is up.
/// All positions are frame units from the middle of the map.
/// </summary>
internal sealed class QuickMapOverlay
{
    private const int MaxRings = 3, MaxGridLabels = 24;
    private const float EdgeInset = 26f, OwnRing = 16f;

    internal struct Scene
    {
        public Vector2 Size;
        public float Rotation, Heading, PxPerMetre;
        /// <summary>Height at the bottom the buttons cover: nothing is pinned there.</summary>
        public float Foot;
        public bool Imperial, Flying, Extras;
        public Vector2 Own;
        /// <summary>Label of the cue, or null. <see cref="CueCircled"/>: a circle already marks the point.</summary>
        public string Cue;
        public Vector2 CueAt;
        public bool CueCircled;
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
    private readonly ulong[] ringHash = new ulong[MaxRings];
    private float namedStep = -1f;
    private bool namedImperial;
    private int drawn = int.MinValue;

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
        for (int i = 0; i < MaxRings; i++) ringText[i] = Label("Ring" + i, new Vector2(90f, 24f));
        System.Array.Clear(ringHash, 0, MaxRings);
        namedStep = -1f;
        var sb = ZString.CreateStringBuilder();
        try
        {
            for (int i = 0; i < MaxGridLabels; i++)
            {
                columnText[i] = Label("Column" + i, new Vector2(40f, 24f));
                rowText[i] = Label("Row" + i, new Vector2(40f, 24f));
                ulong colHash = 0UL, rowHash = 0UL;
                sb.Append(i);
                AvZString.SetAndClear(columnText[i], ref sb, ref colHash);
                sb.Append((char)('A' + i));
                AvZString.SetAndClear(rowText[i], ref sb, ref rowHash);
            }
            cueText = Label("Cue", new Vector2(420f, 24f));
            northText = Label("North", new Vector2(30f, 26f));
            ulong northHash = 0UL;
            sb.Append('N');
            AvZString.SetAndClear(northText, ref sb, ref northHash);
        }
        finally
        {
            sb.Dispose();
        }
        drawn = int.MinValue;
    }

    /// <summary>The HUD's lettering, asked for at every opening.</summary>
    internal void Dress()
    {
        if (root == null) return;
        foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(true)) QuickMapScreen.Dress(text, GlassType.Label);
        drawn = int.MinValue;
    }

    internal void Present(in Scene s)
    {
        if (root == null) return;
        float step = 0f, ringPx = 0f;
        int rings = 0;
        if (s.Extras && s.Flying)
            step = QuickMapMath.RingStepMetres(s.Size.y, s.PxPerMetre, 1f, s.Rotation == 0f, s.Imperial, out rings, out ringPx);
        LastRingStepMetres = step;

        // The picture only changes when the view moves by something a player can see.
        int hash = 17;
        unchecked
        {
            void Mix(float v) => hash = hash * 31 + Mathf.RoundToInt(v * 2f);
            Mix(s.Size.x); Mix(s.Size.y); Mix(s.Own.x); Mix(s.Own.y); Mix(s.Rotation * 2f); Mix(s.Heading); Mix(ringPx); Mix(step / 100f);
            Mix(s.CueAt.x); Mix(s.CueAt.y); Mix(s.Cue == null ? 0f : s.Cue.GetHashCode() % 4096);
            Mix(s.GridX); Mix(s.GridY); Mix(s.GridStep);
            Mix(s.Columns * 100 + s.Rows + (s.Flying ? 1000 : 0) + (s.Extras ? 2000 : 0) + (s.Imperial ? 4000 : 0));
        }
        if (hash == drawn) return;
        drawn = hash;

        AvQuadBuffer b = ink.Buffer;
        b.Clear();
        Vector2 half = s.Size * .5f;
        Rgba line = Color.white.ToRgba(), mid = line.WithAlpha(.65f), faint = QuickMapScreen.Ink(.6f).ToRgba();
        // A shade under the row of words, gone before it reaches the middle of the map.
        Rgba deep = QuickMapScreen.Glass.WithAlpha(.96f), none = QuickMapScreen.Glass.WithAlpha(0f);
        float foot = s.Foot * .8f - half.y, shade = s.Foot * 3f - half.y;
        b.Add(-half.x, -half.y, half.x, -half.y, half.x, foot, -half.x, foot, deep, deep, deep, deep);
        b.Add(-half.x, foot, half.x, foot, half.x, shade, -half.x, shade, deep, deep, none, none);

        if (step != namedStep || s.Imperial != namedImperial) // built once per step, not once per redraw
        {
            namedStep = step;
            namedImperial = s.Imperial;
            float divisor = s.Imperial ? 1852f : 1000f;
            string unit = s.Imperial ? " NM" : " KM";
            var sb = ZString.CreateStringBuilder();
            try
            {
                for (int i = 0; i < MaxRings; i++)
                {
                    sb.Append(Mathf.RoundToInt(step * (i + 1) / divisor));
                    sb.Append(unit);
                    AvZString.SetAndClear(ringText[i], ref sb, ref ringHash[i]);
                }
            }
            finally
            {
                sb.Dispose();
            }
        }

        for (int i = 0; i < MaxRings; i++)
        {
            float r = ringPx * (i + 1);
            bool on = i < rings;
            var at = s.Own + new Vector2(r * .7071f + 4f, r * .7071f + 4f);
            if (on) AvStrokes.DashedRing(b, s.Own.x, s.Own.y, r, Mathf.Clamp((int)(r * .25f), 28, 90), .5f, HudStroke.Hairline, faint);
            on &= Mathf.Abs(at.x) < half.x - 40f && Mathf.Abs(at.y) < half.y - 20f;
            if (on) Show(ringText[i], at, null, QuickMapScreen.Ink(.78f));
            else AvBind.Active(ringText[i], false);
        }

        if (s.Flying)
        {
            float a = (s.Heading - s.Rotation) * Mathf.Deg2Rad;
            var dir = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
            AvStrokes.Ring(b, s.Own.x, s.Own.y, OwnRing, 28, HudStroke.Standard, line); // finds you at a glance
            Vector2 from = s.Own + dir * OwnRing, to = s.Own + dir * s.Size.y * .18f;
            AvStrokes.Line(b, from.x, from.y, to.x, to.y, HudStroke.Standard, mid);
        }

        bool north = Mathf.Abs(Mathf.DeltaAngle(s.Rotation, 0f)) > 1f;
        AvBind.Active(northText, north);
        if (north)
        {
            QuickMapMath.NorthEdgePoint(half.x, half.y, s.Rotation, 24f, out float ex, out float ey, out float inX, out float inY, out float lx, out float ly);
            if (ey < 1f - half.y) { ey += s.Foot; inY += s.Foot; ly += s.Foot; }
            AvStrokes.Line(b, ex, ey, inX, inY, HudStroke.Heavy, line);
            var northAt = new Vector2(lx, ly);
            if (northText.rectTransform.anchoredPosition != northAt) northText.rectTransform.anchoredPosition = northAt;
            AvBind.Color(northText, Color.white);
        }

        DrawCue(s, b, half);
        DrawGrid(s, half);
        ink.Commit();
    }

    private void DrawCue(in Scene s, AvQuadBuffer b, Vector2 half)
    {
        Vector2 limit = half - Vector2.one * EdgeInset;
        if (s.CueAt.y < 0f) limit.y -= s.Foot;
        bool off = Mathf.Abs(s.CueAt.x) > limit.x || Mathf.Abs(s.CueAt.y) > limit.y;
        AvBind.Active(cueText, s.Cue != null);
        if (s.Cue == null) return;
        Rgba hi = Color.white.ToRgba();
        Vector2 at = s.CueAt;
        if (off)
        {
            at /= Mathf.Max(Mathf.Abs(at.x) / limit.x, Mathf.Abs(at.y) / limit.y);
            AvStrokes.Chevron(b, at.x, at.y, 12f, Mathf.Atan2(s.CueAt.y, s.CueAt.x) * Mathf.Rad2Deg, HudStroke.Heavy, hi);
        }
        else if (!s.CueCircled) AvStrokes.Diamond(b, at.x, at.y, 8f, HudStroke.Standard, hi);
        float below = s.CueCircled && !off ? 28f : 20f; // clear of the circle and its ring
        var label = new Vector2(Mathf.Clamp(at.x, 210f - half.x, half.x - 210f), at.y + (at.y > 0f ? -below : below));
        Show(cueText, label, s.Cue, Color.white);
        // The field's buildings lie right under it: a shade that thins out to both sides, not a plate.
        Rgba deep = QuickMapScreen.Glass.WithAlpha(.8f), none = QuickMapScreen.Glass.WithAlpha(0f);
        float reach = cueText.preferredWidth * .5f + 36f, core = reach * .6f, low = label.y - 13f, high = label.y + 13f;
        b.Add(label.x - reach, low, label.x - core, low, label.x - core, high, label.x - reach, high, none, deep, deep, none);
        b.Add(label.x - core, low, label.x + core, low, label.x + core, high, label.x - core, high, deep, deep, deep, deep);
        b.Add(label.x + core, low, label.x + reach, low, label.x + reach, high, label.x + core, high, deep, none, none, deep);
    }

    private void DrawGrid(in Scene s, Vector2 half)
    {
        bool on = s.GridStep > 30f && Mathf.Abs(Mathf.DeltaAngle(s.Rotation, 0f)) <= 1f;
        for (int i = 0; i < MaxGridLabels; i++)
        {
            float x = s.GridX + i * s.GridStep, y = s.GridY - i * s.GridStep;
            bool column = on && i < s.Columns && Mathf.Abs(x) < half.x - 14f;
            bool row = on && i < s.Rows && Mathf.Abs(y) < half.y - 14f;
            AvBind.Active(columnText[i], column);
            AvBind.Active(rowText[i], row);
            if (column) Show(columnText[i], new Vector2(x, half.y - 16f), null, QuickMapScreen.Ink(.78f));
            if (row) Show(rowText[i], new Vector2(16f - half.x, y), null, QuickMapScreen.Ink(.78f));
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
        System.Array.Clear(ringHash, 0, MaxRings);
        namedStep = -1f;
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

    private TMP_Text Label(string name, Vector2 size)
    {
        TMP_Text t = AvText.Make(root, name, AvTextRole.DataStrong, "", TextAlignmentOptions.Center);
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
