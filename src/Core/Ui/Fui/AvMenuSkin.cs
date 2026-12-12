using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

// Scene-local references to the surrounding game's UI. Only new graphics are styled.
// The original materials, selectable states and event listeners stay with their owners.
internal sealed class AvMenuSkin
{
    private readonly TMP_Text sample;
    private readonly Image panel, button;
    private readonly ColorBlock action, neutral;

    internal AvMenuSkin(TMP_Text sample, Image panel, Button action, TMP_Dropdown dropdown)
    {
        this.sample = sample;
        this.panel = panel;
        button = action != null ? action.image : dropdown.image;
        this.action = action != null ? action.colors : ColorBlock.defaultColorBlock;
        neutral = dropdown.colors;
    }

    internal Color Ink => sample != null ? sample.color : AvInk.Ink;
    internal Color Dim => Ink.WithAlpha(.86f);
    internal Color Muted => Ink.WithAlpha(.64f);
    internal Color Selected => Color.Lerp(Ink, action.highlightedColor, .28f);
    internal Color Rule => Ink.WithAlpha(.14f);
    internal Color Fill => action.highlightedColor;

    internal void Match(TMP_Text text)
    {
        if (sample != null && sample.font != null)
        {
            text.font = sample.font;
            text.fontSharedMaterial = sample.fontSharedMaterial;
            text.fontStyle = sample.fontStyle;
            text.characterSpacing = sample.characterSpacing;
            text.wordSpacing = sample.wordSpacing;
        }
        text.color = Ink;
        text.richText = false;
        text.raycastTarget = false;
    }

    internal Image Face(RectTransform parent, Image source = null)
    {
        if (source == null) source = panel;
        Image face = AvLay.Solid(parent, "Background", source != null ? source.color : AvInk.Ground);
        AvLay.Fill(face.rectTransform);
        face.raycastTarget = true;
        if (source != null)
        {
            face.sprite = source.sprite;
            face.type = source.type;
            face.material = source.material;
            face.pixelsPerUnitMultiplier = source.pixelsPerUnitMultiplier;
        }
        return face;
    }

    internal Image ButtonFace(RectTransform parent) => Face(parent, button);

    internal void Paint(Image face, TMP_Text text, bool enabled, bool hover, bool pressed,
        bool selected, bool armed, bool primary, bool danger)
    {
        ColorBlock colors = selected || primary ? action : neutral;
        Color tint = pressed ? colors.pressedColor : hover ? colors.highlightedColor : colors.normalColor;
        if (!enabled && !selected) tint = action.disabledColor.WithAlpha(.38f);
        else if (armed || danger)
        {
            tint = Color.Lerp(action.normalColor, Color.red, armed ? .78f : .52f);
            if (hover) tint = Color.Lerp(tint, Color.white, .13f);
            if (pressed) tint = Color.Lerp(tint, Color.black, .22f);
        }
        face.color = tint * colors.colorMultiplier;
        text.color = enabled || selected ? Ink : Muted;
    }
}
