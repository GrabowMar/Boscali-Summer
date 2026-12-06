using System.Collections.Generic;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public static class AvType
{
    private static readonly Dictionary<AvFace, TMP_FontAsset> Faces = new Dictionary<AvFace, TMP_FontAsset>(5);
    private static TMP_FontAsset vanilla;
    private static bool fallbacksLinked;

    public static TMP_FontAsset VanillaFallback
    {
        get
        {
            if (vanilla != null) return vanilla;
            MFDScreen screen = Object.FindObjectOfType<MFDScreen>();
            if (screen != null && screen.label != null) vanilla = screen.label.font;
            if (vanilla == null) vanilla = TMP_Settings.defaultFontAsset;
            return vanilla;
        }
    }

    public static TMP_FontAsset Face(AvFace face)
    {
        if (Faces.TryGetValue(face, out TMP_FontAsset f) && f != null) return f;
        f = AvBundle.Font(AvTypeScale.AssetName(face));
        if (f != null) { Faces[face] = f; LinkFallbacks(); return f; }
        return VanillaFallback;
    }

    public static void Apply(TMP_Text text, AvTextRole role)
    {
        if (text == null) return;
        AvTypeSpec spec = AvTypeScale.Of(role);
        TMP_FontAsset font = Face(spec.Face);
        if (font != null && text.font != font) text.font = font;
        text.fontSize = spec.Size;
        text.characterSpacing = spec.Tracking;
        text.fontStyle = spec.Upper ? FontStyles.UpperCase : FontStyles.Normal;
        text.enableAutoSizing = false;
        text.raycastTarget = false;
    }

    public static void ResetScene() { vanilla = null; }

    private static void LinkFallbacks()
    {
        if (fallbacksLinked) return;
        TMP_FontAsset cond = AvBundle.Font(AvTypeScale.AssetName(AvFace.Cond));
        TMP_FontAsset strong = AvBundle.Font(AvTypeScale.AssetName(AvFace.CondStrong));
        TMP_FontAsset mono = AvBundle.Font(AvTypeScale.AssetName(AvFace.Mono));
        if (cond == null || mono == null) return;
        fallbacksLinked = true;
        foreach (TMP_FontAsset f in new[] { cond, strong })
        {
            if (f == null) continue;
            if (f.fallbackFontAssetTable == null) f.fallbackFontAssetTable = new List<TMP_FontAsset>();
            if (!f.fallbackFontAssetTable.Contains(mono)) f.fallbackFontAssetTable.Add(mono);
        }
        TMP_FontAsset v = VanillaFallback;
        if (v != null)
        {
            if (mono.fallbackFontAssetTable == null) mono.fallbackFontAssetTable = new List<TMP_FontAsset>();
            if (!mono.fallbackFontAssetTable.Contains(v)) mono.fallbackFontAssetTable.Add(v);
        }
    }
}

public static class AvIcons
{
    public static bool Available => AvType.Face(AvFace.Icons) != null && AvBundle.Font(AvTypeScale.AssetName(AvFace.Icons)) != null;

    public static string Glyph(AvIcon icon)
    {
        char c = AvIconTable.Char(icon);
        return c == '\0' ? "" : c.ToString();
    }

    public static TMP_Text Make(RectTransform parent, AvIcon icon, float size, Color color)
    {
        var go = new GameObject("Icon " + icon, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        t.alignment = TextAlignmentOptions.Center;
        t.enableWordWrapping = false;
        t.overflowMode = TextOverflowModes.Overflow;
        t.color = color;
        t.raycastTarget = false;
        Set(t, icon, size);
        return t;
    }

    public static void Set(TMP_Text text, AvIcon icon, float size)
    {
        if (text == null) return;
        if (Available)
        {
            TMP_FontAsset f = AvBundle.Font(AvTypeScale.AssetName(AvFace.Icons));
            if (text.font != f) text.font = f;
            text.fontStyle = FontStyles.Normal;
            text.fontSize = size;
            text.text = Glyph(icon);
        }
        else
        {
            AvType.Apply(text, AvTextRole.Micro);
            text.fontSize = size * 0.7f;
            text.text = icon == AvIcon.None ? "" : "·";
        }
    }
}
