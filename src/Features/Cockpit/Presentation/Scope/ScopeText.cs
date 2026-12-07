using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain.Scope;
using TMPro;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation.Scope;

internal enum ScopeAlign : byte { Left, Center, Right }

internal sealed class ScopeText
{
    public const float DesignAdvance = 0.65f;

    private sealed class Slot
    {
        public TextMeshProUGUI Text;
        public char[] Chars = new char[32];
        public int Length;
        public float Size = -1f, Spacing = float.NaN;
        public Color Color;
        public TextAlignmentOptions Alignment = (TextAlignmentOptions)(-1);
        public bool Bold, Rich;
    }

    private readonly RectTransform parent;
    private readonly TMP_FontAsset font;
    private readonly Material material;
    private readonly AvPool<Slot> pool;
    private float advance = -1f, boldSpacing;

    private char[] dotLead, dotTrail;
    private char[] marked = new char[64];

    public ScopeText(RectTransform parent, TMP_FontAsset font, Material material)
    {
        this.parent = parent;
        this.font = font;
        this.material = material;
        pool = new AvPool<Slot>(() => new Slot { Text = NewLabel() }, (s, on) => AvBind.Active(s.Text, on), initialCapacity: 16, maxCapacity: 256);
    }

    public void Begin() => pool.BeginFrame();

    public void End() => pool.EndFrame();

    public void Draw(ReadOnlySpan<char> text, float x, float yMid, float size, ScopeAlign align, Color color, bool bold)
    {
        if (text.Length == 0 || color.a <= 0.001f) return;
        Measure();
        Slot s = pool.Rent();
        if (s == null) return;

        float fontSize = size * DesignAdvance / advance;
        if (s.Size != fontSize) { s.Text.fontSize = fontSize; s.Size = fontSize; }
        float spacing = bold ? boldSpacing : 0f;
        if (s.Bold != bold || float.IsNaN(s.Spacing)) { s.Text.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal; s.Bold = bold; }
        if (s.Spacing != spacing) { s.Text.characterSpacing = spacing; s.Spacing = spacing; }
        TextAlignmentOptions alignment = align == ScopeAlign.Left ? TextAlignmentOptions.MidlineLeft : align == ScopeAlign.Right ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.Midline;
        if (s.Alignment != alignment) { s.Text.alignment = alignment; s.Alignment = alignment; }
        if (s.Color != color)
        {
            s.Text.color = color;
            s.Color = color;
            Material glow = VanillaHudStyle.Glow(material, color);
            if (glow != null && s.Text.fontSharedMaterial != glow) s.Text.fontSharedMaterial = glow;
        }

        bool rich = PageInk.Decimals(text) > 0 && text.IndexOf('<') < 0;
        if (s.Rich != rich) { s.Text.richText = rich; s.Rich = rich; s.Length = -1; }
        ReadOnlySpan<char> shown = rich ? Mark(text) : text;
        if (s.Length != shown.Length || !shown.SequenceEqual(new ReadOnlySpan<char>(s.Chars, 0, s.Length)))
        {
            if (s.Chars.Length < shown.Length) s.Chars = new char[Math.Max(shown.Length, s.Chars.Length * 2)];
            shown.CopyTo(s.Chars);
            s.Length = shown.Length;
            s.Text.SetCharArray(s.Chars, 0, s.Length);
        }

        float w = text.Length * DesignAdvance * size * 1.1f + 6f, h = size * 1.5f;
        float left = align == ScopeAlign.Left ? x : align == ScopeAlign.Right ? x - w : x - w * 0.5f, top = yMid - h * 0.5f;
        AvBind.Place(s.Text.rectTransform, left, top, w, h);
    }

    private ReadOnlySpan<char> Mark(ReadOnlySpan<char> s)
    {
        int need = s.Length + PageInk.Decimals(s) * (dotLead.Length + dotTrail.Length);
        if (marked.Length < need) marked = new char[need * 2];
        int n = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (!PageInk.IsDecimal(s, i)) { marked[n++] = s[i]; continue; }
            dotLead.CopyTo(marked, n); n += dotLead.Length;
            marked[n++] = '.';
            dotTrail.CopyTo(marked, n); n += dotTrail.Length;
        }
        return new ReadOnlySpan<char>(marked, 0, n);
    }

    private char[] Space(float designEm) =>
        ("<space=-" + (designEm * advance / DesignAdvance).ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture) + "em>").ToCharArray();

    private void Measure()
    {
        if (advance > 0f) return;
        TMP_FontAsset face = font != null ? font : AvType.Face(AvFace.Mono);
        FontMetrics m = AvLabelPool.MeasureFont(face);
        advance = m.Advance;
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
        label.enableWordWrapping = false;
        label.overflowMode = TextOverflowModes.Overflow;
        label.richText = false;
        label.raycastTarget = false;
        label.enableAutoSizing = false;
        label.enableKerning = false;
        label.isTextObjectScaleStatic = true;
        return label;
    }
}
