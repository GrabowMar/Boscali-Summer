using System.Collections.Generic;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Gives page text its font, size and letter spacing by role, falls back to the game's font when ours did not load, and
/// finds a font that has the ellipsis character.
/// </summary>
public static class AvType
{
    private static readonly TMP_FontAsset[] Faces = new TMP_FontAsset[5];
    private static TMP_FontAsset vanilla;
    private static bool fallbacksLinked;

    public static System.Func<TMP_FontAsset> FallbackFontProvider { get; set; }

    public static TMP_FontAsset VanillaFallback
    {
        get
        {
            if (vanilla != null) return vanilla;
            if (FallbackFontProvider != null) vanilla = FallbackFontProvider();
            if (vanilla == null) vanilla = TMP_Settings.defaultFontAsset;
            return vanilla;
        }
    }

    public static TMP_FontAsset Face(AvFace face)
    {
        int idx = (int)face;
        if ((uint)idx < (uint)Faces.Length)
        {
            TMP_FontAsset cached = Faces[idx];
            if (cached != null) return cached;
        }
        TMP_FontAsset f = AvBundle.Font(AvTypeScale.AssetName(face));
        if (f != null)
        {
            if ((uint)idx < (uint)Faces.Length) Faces[idx] = f;
            LinkFallbacks();
            return f;
        }
        return VanillaFallback;
    }

    public static void Apply(TMP_Text text, AvTextRole role)
    {
        if (text == null) return;
        AvTypeSpec spec = AvTypeScale.Of(role);
        TMP_FontAsset font = Face(spec.Face);
        if (font != null && text.font != font) text.font = font;
        if (!Mathf.Approximately(text.fontSize, spec.Size)) text.fontSize = spec.Size;
        if (!Mathf.Approximately(text.characterSpacing, spec.Tracking)) text.characterSpacing = spec.Tracking;
        FontStyles style = spec.Upper ? FontStyles.UpperCase : FontStyles.Normal;
        if (text.fontStyle != style) text.fontStyle = style;
        if (text.enableAutoSizing) text.enableAutoSizing = false;
        if (text.raycastTarget) text.raycastTarget = false;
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
        AddEllipsisFallback();
        TMP_FontAsset cyrillic = SystemFace("Ж", ("Bahnschrift", "SemiCondensed"), ("Bahnschrift", "Regular"), ("Arial Narrow", "Regular"),
            ("Segoe UI", "Regular"), ("Noto Sans", "Regular"), ("DejaVu Sans", "Book"));
        TMP_FontAsset chinese = SystemFace("简", ("Microsoft YaHei", "Regular"), ("Microsoft YaHei UI", "Regular"), ("Noto Sans CJK SC", "Regular"),
            ("Noto Sans SC", "Regular"), ("Source Han Sans SC", "Regular"), ("WenQuanYi Micro Hei", "Regular"), ("SimSun", "Regular"));
        if (chinese != null) TMP_Settings.fallbackFontAssets.Add(chinese);
        foreach (TMP_FontAsset f in new[] { cond, strong })
        {
            if (f == null) continue;
            if (f.fallbackFontAssetTable == null) f.fallbackFontAssetTable = new List<TMP_FontAsset>();
            // Ahead of the mono face, which has the letters too but sets them a third wider.
            if (cyrillic != null) f.fallbackFontAssetTable.Insert(0, cyrillic);
            if (!f.fallbackFontAssetTable.Contains(mono)) f.fallbackFontAssetTable.Add(mono);
        }
        TMP_FontAsset v = VanillaFallback;
        if (v != null)
        {
            if (mono.fallbackFontAssetTable == null) mono.fallbackFontAssetTable = new List<TMP_FontAsset>();
            if (!mono.fallbackFontAssetTable.Contains(v)) mono.fallbackFontAssetTable.Add(v);
        }
    }

    // The bundled condensed faces have Latin letters only. Russian and Chinese use a face of the player's system: nothing is shipped.
    // shortcut: a system without any of these shows Russian in the mono face and Chinese as boxes, ship subset fonts when that is reported.
    private static TMP_FontAsset SystemFace(string sample, params (string Family, string Style)[] faces)
    {
        try
        {
            foreach ((string family, string style) in faces)
            {
                TMP_FontAsset font = TMP_FontAsset.CreateFontAsset(family, style);
                if (font == null || !font.TryAddCharacters(sample)) continue;
                font.hideFlags = HideFlags.HideAndDontSave;
                return font;
            }
        }
        catch (System.Exception ex) { AvStyleHost.WarnOnce("Ui.SystemFont", ex); }
        return null;
    }

    // Neither the bundled nor the game's faces have U+2026, so TMP truncates without it; a system font supplies it and nothing is shipped.
    private static void AddEllipsisFallback()
    {
        List<TMP_FontAsset> global = TMP_Settings.fallbackFontAssets;
        if (global == null) TMP_Settings.fallbackFontAssets = global = new List<TMP_FontAsset>();
        try
        {
            foreach (string family in new[] { "Arial", "Segoe UI", "Liberation Sans", "DejaVu Sans" })
            {
                TMP_FontAsset font = TMP_FontAsset.CreateFontAsset(family, "Regular");
                if (font == null || !font.TryAddCharacters("\u2026")) continue;
                font.hideFlags = HideFlags.HideAndDontSave;
                global.Add(font);
                return;
            }
        }
        catch (System.Exception ex) { AvStyleHost.WarnOnce("Ui.EllipsisFont", ex); }
    }
}

/// <summary>
/// Creates and changes the small icons on pages and menus, drawn as characters of the icon font, with a dot in their place
/// when that font is missing.
/// </summary>
public static class AvIcons
{
    private static readonly string[] Glyphs = BuildGlyphs();

    private static string[] BuildGlyphs()
    {
        int count = System.Enum.GetValues(typeof(AvIcon)).Length;
        var table = new string[count];
        table[0] = "";
        for (int i = 1; i < count; i++)
        {
            char c = AvIconTable.Char((AvIcon)i);
            table[i] = c == '\0' ? "" : c.ToString();
        }
        return table;
    }

    public static bool Available => AvType.Face(AvFace.Icons) != null && AvBundle.Font(AvTypeScale.AssetName(AvFace.Icons)) != null;

    public static string Glyph(AvIcon icon)
    {
        int idx = (int)icon;
        return idx > 0 && idx < Glyphs.Length ? Glyphs[idx] : "";
    }

    public static TMP_Text Make(RectTransform parent, AvIcon icon, float size, Color color)
    {
        var go = new GameObject("Icon " + icon, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        t.alignment = TextAlignmentOptions.Center;
        t.textWrappingMode = TextWrappingModes.NoWrap;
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
            if (text.fontStyle != FontStyles.Normal) text.fontStyle = FontStyles.Normal;
            if (!Mathf.Approximately(text.fontSize, size)) text.fontSize = size;
            string g = Glyph(icon);
            if (!string.Equals(text.text, g, System.StringComparison.Ordinal)) text.text = g;
        }
        else
        {
            AvType.Apply(text, AvTextRole.Micro);
            float fallbackSize = size * 0.7f;
            if (!Mathf.Approximately(text.fontSize, fallbackSize)) text.fontSize = fallbackSize;
            string g = icon == AvIcon.None ? "" : "·";
            if (!string.Equals(text.text, g, System.StringComparison.Ordinal)) text.text = g;
        }
    }
}
