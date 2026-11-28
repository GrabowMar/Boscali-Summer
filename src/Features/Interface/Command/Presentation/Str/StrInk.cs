using TMPro;
using UnityEngine;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.Str
{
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
}
