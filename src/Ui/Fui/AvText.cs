using TMPro;
using UnityEngine;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Ui.Fui
{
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
            t.enableWordWrapping = wrap;
            t.overflowMode = TextOverflowModes.Overflow;
            t.isTextObjectScaleStatic = true;
            t.text = text ?? "";
            return t;
        }

        public static void Fit(TMP_Text t, bool wrap)
        {
            if (t == null) return;
            t.fontSizeMax = t.fontSize;
            t.fontSizeMin = AvTypeScale.Floor;
            t.enableAutoSizing = true;
            t.enableWordWrapping = wrap;
        }

        public static void Size(TMP_Text t, float size)
        {
            if (t != null) t.fontSize = Mathf.Max(AvTypeScale.Floor, size);
        }

        public static bool Set(TMP_Text t, string value)
        {
            string v = value ?? "";
            if (t == null || t.text == v) return false;
            t.text = v;
            return true;
        }

        private sealed class Measured { public string Text; public float W = -1f, Size, Value; public TMP_FontAsset Font; public FontStyles Style; public bool Wrap; }
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TMP_Text, Measured> heights = new System.Runtime.CompilerServices.ConditionalWeakTable<TMP_Text, Measured>();
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TMP_Text, Measured> widths = new System.Runtime.CompilerServices.ConditionalWeakTable<TMP_Text, Measured>();

        private static float Cached(System.Runtime.CompilerServices.ConditionalWeakTable<TMP_Text, Measured> table, TMP_Text t, float box, bool wantWidth)
        {
            string text = t.text;

            if (!t.isActiveAndEnabled)
            {
                Vector2 cold = t.GetPreferredValues(text, box, 0f);
                return Mathf.Ceil(wantWidth ? cold.x : cold.y);
            }
            if (!table.TryGetValue(t, out Measured m)) { m = new Measured(); table.Add(t, m); }
            if (m.W == box && m.Size == t.fontSize && m.Wrap == t.enableWordWrapping && m.Style == t.fontStyle &&
                ReferenceEquals(m.Font, t.font) && (ReferenceEquals(m.Text, text) || m.Text == text)) return m.Value;
            Vector2 pref = t.GetPreferredValues(text, box, 0f);
            if (!t.isActiveAndEnabled) return Mathf.Ceil(wantWidth ? pref.x : pref.y);
            m.Text = text; m.W = box; m.Size = t.fontSize; m.Wrap = t.enableWordWrapping; m.Style = t.fontStyle; m.Font = t.font;
            m.Value = Mathf.Ceil(wantWidth ? pref.x : pref.y);
            return m.Value;
        }

        public static float Height(TMP_Text t, float width) =>
            t == null ? 0f : Cached(heights, t, Mathf.Max(1f, width), false);

        public static float Width(TMP_Text t) =>
            t == null ? 0f : Cached(widths, t, 100000f, true);
    }
}
