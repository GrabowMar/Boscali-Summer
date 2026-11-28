using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Features.Wing.Presentation.Wmc;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Presentation
{
    internal static class WingUi
    {
        public static TMP_FontAsset Font { get; set; }

        public static Color TextPrimary => AvTheme.Unity(AvTokens.TextPrimary);

        public static AvFrame Backdrop(RectTransform panel)
        {
            AvFrame f = AvFrame.Add(panel, "Backdrop", default);
            AvLay.Fill(f.rectTransform);
            f.Paint(AvTheme.Ground, AvTheme.Unity(AvTokens.PanelEdge));
            f.raycastTarget = true;
            f.rectTransform.SetAsFirstSibling();
            return f;
        }

        public static TMP_Text Label(RectTransform parent, string text, Rect rect, Color color, float size, FontStyles style,
            TextAlignmentOptions align)
        {
            TMP_Text label = AvText.Make(parent, "Label", AvTextRole.ProseSmall, text ?? "", align);
            if (Font != null) label.font = Font;
            label.fontSize = size;
            label.fontStyle = style;
            label.characterSpacing = 0f;
            label.color = color;
            label.overflowMode = TextOverflowModes.Ellipsis;
            WmcDraw.Place(label.rectTransform, rect);
            return label;
        }

        public static AvFrame Panel(RectTransform parent, Rect rect, Color color)
        {
            AvFrame f = AvFrame.Add(parent, "Panel", AvChamfer.Diagonal(4f));
            WmcDraw.Place(f.rectTransform, rect);
            f.Paint(color, Color.clear);
            return f;
        }

        public static Image Rule(RectTransform parent, Rect rect, Color color)
        {
            Image img = AvLay.Solid(parent, "Rule", color);
            WmcDraw.Place(img.rectTransform, rect);
            return img;
        }

        public static Image HitButton(RectTransform parent, Rect rect, Action onClick)
        {
            Image hit = AvLay.Solid(parent, "HitTarget", Color.clear);
            WmcDraw.Place(hit.rectTransform, rect);
            AvHit.On(hit).Click = e => { if (e.button == PointerEventData.InputButton.Left) onClick?.Invoke(); };
            return hit;
        }

        public static AvControl Button(RectTransform parent, string text, Rect rect, Action onClick)
        {
            AvControl b = AvControl.Make(parent, new AvControl.Spec(text, onClick));
            WmcDraw.Place(b.Rect, rect);
            return b;
        }
    }
}
