using Cysharp.Text;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Creates text labels in a type role, shrinks text to fit down to the smallest legible size, and measures text height and
/// width with a cache for the layout.
/// </summary>
public static class AvText
{
    public static TextMeshProUGUI Make(RectTransform parent, string name, AvTextRole role, string text = "",
        TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft, bool wrap = false)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        AvType.Apply(t, role);
        t.alignment = align;
        t.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
        t.overflowMode = TextOverflowModes.Overflow;
        t.isTextObjectScaleStatic = true;
        t.text = AvStyleHost.Wording(text ?? "");
        return t;
    }

    public static void Fit(TMP_Text t, bool wrap)
    {
        if (t == null) return;
        t.fontSizeMax = t.fontSize;
        t.fontSizeMin = AvTypeScale.Floor;
        t.enableAutoSizing = true;
        t.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
    }

    public static void Clip(TMP_Text t, bool wrap)
    {
        if (t == null) return;
        if (t.enableAutoSizing) t.enableAutoSizing = false;
        t.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
        t.overflowMode = TextOverflowModes.Ellipsis;
    }

    public static void Size(TMP_Text t, float size)
    {
        if (t == null) return;
        t.fontSize = Mathf.Max(AvTypeScale.Floor, size);
        if (t.enableAutoSizing) t.fontSizeMax = t.fontSize;
    }

    public static void RestoreNativeSize(TMP_Text text, float size, float maxSize)
    {
        text.fontSize = size;
        text.fontSizeMax = maxSize;
    }

    public static bool Set(TMP_Text t, string value)
    {
        string v = AvStyleHost.Wording(value ?? "");
        if (t == null || t.text == v) return false;
        t.text = v;
        return true;
    }

    public static bool Set(TMP_Text t, ref Utf16ValueStringBuilder sb, ref ulong lastHash) =>
        AvZString.Set(t, ref sb, ref lastHash);

    private sealed class Measured
    {
        public string Text;
        public float W = -1f, Size, Spacing, Value;
        public TMP_FontAsset Font;
        public FontStyles Style;
        public TextWrappingModes Wrap;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TMP_Text, Measured> heights =
        new System.Runtime.CompilerServices.ConditionalWeakTable<TMP_Text, Measured>();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TMP_Text, Measured> widths =
        new System.Runtime.CompilerServices.ConditionalWeakTable<TMP_Text, Measured>();

    private static float Cached(System.Runtime.CompilerServices.ConditionalWeakTable<TMP_Text, Measured> table, TMP_Text t, float box, bool wantWidth)
    {
        if (t == null) return 0f;
        string text = t.text;

        if (!t.isActiveAndEnabled || t.font == null)
        {
            Vector2 cold = t.GetPreferredValues(text, box, 0f);
            return Mathf.Ceil(wantWidth ? cold.x : cold.y);
        }
        TMP_FontAsset font = t.font;
        if (!table.TryGetValue(t, out Measured m)) { m = new Measured(); table.Add(t, m); }
        if (m.W == box && m.Size == t.fontSize && m.Spacing == t.characterSpacing &&
            m.Wrap == t.textWrappingMode && m.Style == t.fontStyle &&
            ReferenceEquals(m.Font, font) && (ReferenceEquals(m.Text, text) || m.Text == text)) return m.Value;
        Vector2 pref = t.GetPreferredValues(text, box, 0f);
        float measured = Mathf.Ceil(wantWidth ? pref.x : pref.y);
        if (!t.isActiveAndEnabled || t.font == null) return measured;
        m.Text = text; m.W = box; m.Size = t.fontSize; m.Spacing = t.characterSpacing;
        m.Wrap = t.textWrappingMode; m.Style = t.fontStyle; m.Font = t.font;
        m.Value = measured;
        return measured;
    }

    public static float Height(TMP_Text t, float width) =>
        t == null ? 0f : Cached(heights, t, Mathf.Max(1f, width), false);

    public static float Width(TMP_Text t) =>
        t == null ? 0f : Cached(widths, t, 100000f, true);
}
