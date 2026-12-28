using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Creates a bare HUD text label in the font and material the caller passes, without wrapping and invisible to the mouse;
/// panels and MFD pages use other text.
/// </summary>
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
        text.textWrappingMode = TextWrappingModes.NoWrap;
        if (overflow != TextOverflowModes.Overflow) text.overflowMode = overflow;
        text.raycastTarget = false;
        return text;
    }
}

internal static class FeedCorner
{
    public const float  Header = 18f, Strip = 16f;
    public const float ShelfText = 0f, StateInset = 0f;
    public const string CellHead = "<alpha=#CC>", CellTail = "<alpha=#FF> ";

    public static float PictureBottom(float bottom) => bottom + Strip;

    public static void Frame(AvQuadBuffer b, float left, float bottom, float right, float top, Rgba ink)
    {
        float picTop = top - Header;
        AvStrokes.Line(b, left, picTop, right, picTop, HudStroke.Hairline, ink.WithAlpha(HudInk.LineMid));
    }

    public static float StripPt(float width) => NativeType.Label;
}

internal static class LeftHudStack
{
    public const float Left = HudZones.Margin,  Inset = 12f, BodySize = NativeType.Body;
    public static float LogBottom, CommsBottom;
    public static float NativeFeedBottomPx;
    public static float BootAlpha = 1f;
    public static float ShiftX, ShiftY;
    public static bool TearLeft;
    public static TMP_FontAsset Font;
    public static Material FontMaterial;

    public static float CommsTop => HudZones.CommsTop(LogBottom);
    public static float CueTop => HudZones.CueTop(Mathf.Max(LogBottom, CommsBottom));
}
