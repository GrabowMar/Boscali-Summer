using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using TMPro;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

internal enum ScopeAlign : byte { Left, Center, Right }

/// <summary>
/// Writes the words of the HUD board from reused text labels at a fixed character pitch, with narrow decimal points, so
/// changing digits do not jitter or rebuild unchanged text.
/// </summary>
internal sealed class ScopeText
{
    public const float DesignAdvance = 0.65f;
    // TMP character spacing is in hundredths of an em. Budget the extra air
    // inside the existing advance so labels and tabular digits stay aligned.
    private const float Tracking = 1.5f;

    private sealed class Slot
    {
        public TextMeshProUGUI Text;
        public char[] Chars = new char[32];
        public int Length, Decimals, Look;
        public float Size = -1f, Spacing = float.NaN;
        public Color Color;
        public TextAlignmentOptions Alignment = (TextAlignmentOptions)(-1);
        public bool Bold, Rich, Active = true;
        public Vector2 Position = new Vector2(float.NaN, float.NaN), Bounds;
    }

    private readonly RectTransform parent;
    private readonly TMP_FontAsset font;
    private readonly Material material;
    private readonly AvPool<Slot> pool;
    private float advance = -1f, boldSpacing;
    private int measuredLook = -1;

    private char[] dotLead, dotTrail;
    private char[] marked = new char[64];

    public ScopeText(RectTransform parent, TMP_FontAsset font, Material material)
    {
        this.parent = parent;
        this.font = font;
        this.material = material;
        pool = new AvPool<Slot>(() => new Slot { Text = NewLabel() }, SetActive, initialCapacity: 16, maxCapacity: 256);
    }

    private static void SetActive(Slot slot, bool on)
    {
        if (slot.Active == on) return;
        slot.Text.gameObject.SetActive(on);
        slot.Active = on;
    }

    public void Begin() => pool.BeginFrame();

    public void End() => pool.EndFrame();

    // Return the decimal count for ScopeCanvas's width calculation, including
    // when an invisible word still needs to advance the following column.
    public int Draw(ReadOnlySpan<char> text, float x, float yMid, float size, ScopeAlign align, Color color, bool bold)
    {
        if (text.IsEmpty) return 0;
        if (color.a <= 0.001f) return PageInk.Decimals(text);
        Measure();
        Slot s = pool.Rent();
        if (s == null) return PageInk.Decimals(text);

        float fontSize = size * DesignAdvance / advance;
        if (s.Size != fontSize) { s.Text.fontSize = fontSize; s.Size = fontSize; }
        float spacing = Tracking + (bold ? boldSpacing : 0f);
        if (s.Bold != bold || float.IsNaN(s.Spacing)) { s.Text.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal; s.Bold = bold; }
        if (s.Spacing != spacing) { s.Text.characterSpacing = spacing; s.Spacing = spacing; }
        // A shared font baseline keeps changing digits, punctuation and units
        // steady. Midline alignment moves each word to its own ink bounds.
        TextAlignmentOptions alignment = align == ScopeAlign.Left ? TextAlignmentOptions.Left : align == ScopeAlign.Right ? TextAlignmentOptions.Right : TextAlignmentOptions.Center;
        if (s.Alignment != alignment) { s.Text.alignment = alignment; s.Alignment = alignment; }
        if (s.Color != color)
        {
            s.Text.color = color;
            s.Color = color;
        }

        // Compare the unformatted value. A steady reading needs no decimal markup or TMP update.
        // A style switch re-measures the font, so decimal markup built for the old advance is rebuilt too.
        if (s.Look != measuredLook || s.Length != text.Length || !text.SequenceEqual(new ReadOnlySpan<char>(s.Chars, 0, s.Length)))
        {
            s.Look = measuredLook;
            if (s.Chars.Length < text.Length) s.Chars = new char[Math.Max(text.Length, s.Chars.Length * 2)];
            text.CopyTo(s.Chars);
            s.Length = text.Length;
            s.Decimals = PageInk.Decimals(text);
            bool rich = s.Decimals > 0 && text.IndexOf('<') < 0;
            if (s.Rich != rich) { s.Text.richText = rich; s.Rich = rich; }
            if (rich)
            {
                int length = Mark(text, s.Decimals);
                s.Text.SetCharArray(marked, 0, length);
            }
            else s.Text.SetCharArray(s.Chars, 0, s.Length);
        }

        float w = text.Length * DesignAdvance * size * 1.1f + 6f, h = size * 1.5f;
        float left = align == ScopeAlign.Left ? x : align == ScopeAlign.Right ? x - w : x - w * 0.5f, top = yMid - h * 0.5f;
        // The pool owns these transforms. Their anchor and pivot are fixed in NewLabel.
        var position = new Vector2(left, -top);
        var bounds = new Vector2(w, h);
        if (s.Position != position) s.Text.rectTransform.anchoredPosition = s.Position = position;
        if (s.Bounds != bounds) s.Text.rectTransform.sizeDelta = s.Bounds = bounds;
        return s.Decimals;
    }

    private int Mark(ReadOnlySpan<char> s, int decimals)
    {
        int need = s.Length + decimals * (dotLead.Length + dotTrail.Length);
        if (marked.Length < need) marked = new char[need * 2];
        int n = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (!PageInk.IsDecimal(s, i)) { marked[n++] = s[i]; continue; }
            dotLead.CopyTo(marked, n); n += dotLead.Length;
            marked[n++] = '.';
            dotTrail.CopyTo(marked, n); n += dotTrail.Length;
        }
        return n;
    }

    private char[] Space(float designEm) =>
        ("<space=-" + (designEm * advance / DesignAdvance).ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture) + "em>").ToCharArray();

    private void Measure()
    {
        if (advance > 0f && measuredLook == HudLooks.Version) return;
        measuredLook = HudLooks.Version;
        TMP_FontAsset face = font != null ? font : AvType.Face(AvFace.Mono);
        FontMetrics m = AvLabelPool.MeasureFont(face);
        // Default sizes glyphs from the font's own advance, like the original visor HUD, so words keep the design pitch.
        // Vanilla+ was tuned on a 0.65 em floor: the narrow game mono (0.47 em) draws ~30% smaller than its layout there.
        advance = (HudLooks.Default ? m.Advance : Math.Max(0.65f, m.Advance)) + Tracking * 0.01f;
        boldSpacing = m.BoldSpacing;

        float lead = (DesignAdvance - PageInk.DotAdvance) * 0.5f - PageInk.DotShift, trail = DesignAdvance - PageInk.DotAdvance - lead;
        dotLead = Space(lead);
        dotTrail = Space(trail);
    }

    private TextMeshProUGUI NewLabel()
    {
        var go = new GameObject("Word", typeof(RectTransform), typeof(TextMeshProUGUI));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
        TextMeshProUGUI label = go.GetComponent<TextMeshProUGUI>();
        label.font = font;
        if (material != null) label.fontSharedMaterial = material;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Overflow;
        label.richText = false;
        label.raycastTarget = false;
        label.enableAutoSizing = false;
        label.fontFeatures.Remove(UnityEngine.TextCore.OTL_FeatureTag.kern);
        label.isTextObjectScaleStatic = true;
        return label;
    }
}
