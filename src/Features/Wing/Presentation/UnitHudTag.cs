using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Wing.Presentation
{
    /// <summary>One label of the unit HUD in the game's HUD font; rewritten only when its characters change. Positions are top-left, y down.</summary>
    internal sealed class UnitHudTag
    {
        private const float Box = 48f;

        private readonly TextMeshProUGUI text;
        private ulong hash;

        public UnitHudTag(Transform parent, string name, TMP_FontAsset font, Material material, TextAlignmentOptions align, float size, bool bold = false)
        {
            text = HudText.Make(parent, name, font, material, align, size);
            if (bold) text.fontStyle = FontStyles.Bold;
            text.characterSpacing = size <= NativeType.Body ? 2f : size <= NativeType.Value ? 1f : 0f;
        }

        public float Width => text.preferredWidth;

        /// <summary>For a label that says different things in different places.</summary>
        public void Style(float size, TextAlignmentOptions align)
        {
            if (text.fontSize != size) text.fontSize = size;
            if (text.alignment != align) text.alignment = align;
        }

        /// <summary>Centres the label's line on yCentre inside a box of the given width.</summary>
        public void At(float x, float yCentre, float width) => AvBind.Place(text.rectTransform, x, yCentre - Box * 0.5f, width, Box);

        public void Set(char[] chars, int length, Color color)
        {
            AvBind.Active(text, true);
            AvBind.Chars(text, chars, length, ref hash);
            AvBind.Color(text, color);
        }

        public void Set(string value, Color color)
        {
            AvBind.Active(text, true);
            hash = 0UL;
            AvBind.Text(text, value);
            AvBind.Color(text, color);
        }

        public void Hide() => AvBind.Active(text, false);
    }
}
