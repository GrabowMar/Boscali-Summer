using TMPro;
using UnityEngine;

namespace BoscaliSummer.Core.Ui
{
    internal static class HudText
    {
        public static TextMeshProUGUI Make(Transform parent, string name, TMP_FontAsset font, Material material,
            TextAlignmentOptions alignment, float fontSize = 0f, TextOverflowModes overflow = TextOverflowModes.Overflow)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
            text.font = font;
            text.fontSharedMaterial = material;
            if (fontSize > 0f) text.fontSize = fontSize;
            text.alignment = alignment;
            text.enableWordWrapping = false;
            if (overflow != TextOverflowModes.Overflow) text.overflowMode = overflow;
            text.raycastTarget = false;
            return text;
        }
    }
}
