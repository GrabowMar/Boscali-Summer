using System;
using System.Collections.Generic;
using NuclearOption.UIStyleSystem;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Game;

internal static class VanillaHudStyle
{
    private static readonly Color VanillaGreen = new Color(0f, 1f, 0f, 1f);
    private static readonly Color VanillaYellow = new Color(1f, 1f, 0f, 1f);
    private static readonly Color VanillaRed = new Color(1f, 0f, 0f, 1f);
    private const float RetrySeconds = 2f;

    private static CockpitStyle cockpit;
    private static bool cockpitReady;
    private static bool cockpitSearched;
    private static float nextAttempt;

    internal struct CockpitStyle
    {
        public TMP_FontAsset Font;
        public Material FontMaterial;
        public float LabelScale;
    }

    internal struct Palette
    {
        public Color NativeInk;
        public Color AllClear;
        public Color Warning;
        public Color Alert;
    }

    internal static bool Metric => PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric;

    internal static float OverlayTextSize => PlayerSettings.overlayTextSize;

    internal static bool TryHudFont(out TMP_FontAsset font, out Material material)
    {
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        WeaponStatus status = hud != null ? hud.weaponStatus : null;
        TextMeshProUGUI label = status != null ? status.nameText : null;
        font = label != null ? label.font : null;
        material = Glow(label != null ? label.fontSharedMaterial : null);
        return font != null;
    }

    internal static bool TryNativeAdditiveFont(out TMP_FontAsset font, out Material nativeMaterial)
    {
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        WeaponStatus status = hud != null ? hud.weaponStatus : null;
        TextMeshProUGUI label = status != null ? status.nameText : null;
        font = label != null ? label.font : null;
        nativeMaterial = label != null ? label.fontSharedMaterial : null;
        return font != null && nativeMaterial != null;
    }

    internal const string GlitchTextShader = "NOA/TMP/VisorGlitchSDF";

    internal static void UseStockText(bool stock)
    {
        Shader shader = stock ? Shader.Find("TextMeshPro/Distance Field") : AvBundle.Shader(GlitchTextShader);
        if (shader == null) return;
        foreach (Material m in glows.Values) if (m != null) m.shader = shader;
    }

    private static readonly Dictionary<Material, Material> glows = new Dictionary<Material, Material>();
    private static readonly HashSet<Material> styled = new HashSet<Material>();

    internal const float HaloAlpha = 0.42f, HaloDilate = HudGlow.TextDilate, HaloSoftness = HudGlow.TextSoftness, FaceDilate = -0.045f;
    internal const float EdgeDefault = 0.16f, EdgeMax = 0.25f, EdgeFaceBack = 1.1f;
    private static readonly Color EdgeColour = new Color(HudInk.TextEdge.R, HudInk.TextEdge.G, HudInk.TextEdge.B, HudInk.TextEdge.A);
    internal static float Edge { get; private set; } = EdgeDefault;

    internal static void SetEdge(float width)
    {
        width = float.IsNaN(width) ? EdgeDefault : Mathf.Clamp(width, 0f, EdgeMax);
        if (width == Edge) return;
        Edge = width;
        foreach (Material m in glows.Values) if (m != null) ApplyEdge(m);
    }

    private static void ApplyEdge(Material m)
    {
        bool on = Edge > 0.001f;
        if (on) m.EnableKeyword(ShaderUtilities.Keyword_Outline); else m.DisableKeyword(ShaderUtilities.Keyword_Outline);
        if (on) m.EnableKeyword(ShaderUtilities.Keyword_Underlay); else m.DisableKeyword(ShaderUtilities.Keyword_Underlay);
        float weight = Mathf.Min(1f, Edge / EdgeDefault);
        m.SetColor(ShaderUtilities.ID_UnderlayColor, new Color(EdgeColour.r, EdgeColour.g, EdgeColour.b, HaloAlpha * weight));
        m.SetFloat(ShaderUtilities.ID_UnderlayDilate, HaloDilate * weight);
        m.SetColor(ShaderUtilities.ID_OutlineColor, EdgeColour);
        m.SetFloat(ShaderUtilities.ID_OutlineWidth, on ? Edge : 0f);
        m.SetFloat(ShaderUtilities.ID_FaceDilate, FaceDilate + (on ? Edge * EdgeFaceBack : 0f));
        ShaderUtilities.UpdateShaderRatios(m);
    }

    // The face colour comes from vertex tint. One neutral keyline per source material keeps
    // adjacent labels in the same batch, including when a value changes to amber or red.
    internal static Material Glow(Material native)
    {
        if (native == null) return null;
        if (styled.Contains(native)) return native;
        if (glows.TryGetValue(native, out Material m) && m != null) return m;
        m = new Material(native) { name = native.name + " (Boscali AR glow)", hideFlags = HideFlags.HideAndDontSave };

        Shader sdf = Shader.Find("TextMeshPro/Distance Field");
        if (sdf != null) m.shader = sdf;
        // The native additive font has a 1.5x HDR face. Normal blending needs a neutral
        // face so the same vertex tint matches the vector gauges instead of clipping.
        if (m.HasProperty(ShaderUtilities.ID_FaceColor))
        {
            Color face = m.GetColor(ShaderUtilities.ID_FaceColor);
            m.SetColor(ShaderUtilities.ID_FaceColor, new Color(1f, 1f, 1f, face.a));
        }
        m.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, 0f);
        m.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, 0f);
        m.SetFloat(ShaderUtilities.ID_UnderlaySoftness, HaloSoftness);
        ApplyEdge(m);
        glows[native] = m;
        styled.Add(m);
        return m;
    }

    internal static Palette Colours
    {
        get
        {
            int frame = Time.frameCount;
            if (frame != coloursFrame)
            {
                colours = ReadColours();
                coloursFrame = frame;
            }
            return colours;
        }
    }

    private static int coloursFrame = -1;
    private static Palette colours;
    private static Color baseCaution, baseAlert;
    private static bool paletteReady;

    private static Palette ReadColours()
    {
        try
        {
            ThemeGroup group = ThemeManager.Active;
            if (group == null) group = ThemeManager.Vanilla;
            ColorTheme theme = group != null ? group.ColorTheme : null;
            if (theme != null) return ResolvePalette(theme.AllClear, theme.Warning, theme.Alert);
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("VanillaHudStyle.ReadColours", ex);
        }

        return ResolvePalette(VanillaGreen, VanillaYellow, VanillaRed);
    }

    private static Palette ResolvePalette(Color ink, Color caution, Color alert)
    {
        if (paletteReady && ink == colours.NativeInk && caution == baseCaution && alert == baseAlert) return colours;
        baseCaution = caution;
        baseAlert = alert;
        paletteReady = true;
        return new Palette
        {
            NativeInk = ink,
            AllClear = ink,
            Warning = caution,
            Alert = alert
        };
    }

    internal static Color Ink => Colours.AllClear;
    internal static Color InkHi => ToColor(HudInk.Hi(ToRgba(Colours.AllClear)));
    internal static Color InkDim => ToColor(HudInk.Dim(ToRgba(Colours.AllClear)));
    internal static Color Caution => Colours.Warning;
    internal static Color WarningRed => Colours.Alert;

    private static Rgba ToRgba(Color c) => new Rgba(c.r, c.g, c.b, 1f);
    private static Color ToColor(Rgba c) => new Color(c.R, c.G, c.B, c.A);

    public static void Invalidate()
    {
        coloursFrame = -1;
        paletteReady = false;
        cockpitReady = false;
        cockpitSearched = false;
        cockpit = default;
        nextAttempt = 0f;
    }

    internal static bool TryCockpit(out CockpitStyle style)
    {
        Resolve();
        style = cockpit;
        return cockpitReady;
    }

    private static void Resolve()
    {
        if (cockpitReady) return;
        float now = Time.unscaledTime;
        if (now >= nextAttempt)
        {
            nextAttempt = now + RetrySeconds;
            if (!cockpitReady) cockpitReady = TryReadCockpit(out cockpit);
        }
    }

    private static bool TryReadCockpit(out CockpitStyle style)
    {
        style = default;
        try
        {
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            ObjectiveOverlayManager manager = hud != null ? hud.objectiveOverlay : null;
            if (manager == null && !cockpitSearched)
            {
                cockpitSearched = true;
                manager = UnityEngine.Object.FindObjectOfType<ObjectiveOverlayManager>();
            }
            ObjectiveOverlay prefab = manager != null ? manager.overlayPrefab : null;
            if (prefab == null) return false;

            TextMeshProUGUI label = prefab.objectiveInfo;
            if (label == null) label = Named<TextMeshProUGUI>(prefab, "ObjectiveInfo");
            if (label == null) return false;

            style = new CockpitStyle
            {
                Font = label.font,
                FontMaterial = Glow(label.fontSharedMaterial),
                LabelScale = Scale(label.rectTransform, 0.5f)
            };
            return style.Font != null;
        }
        catch (Exception e)
        {
            Plugin.Logger?.LogWarning("Cockpit marker style unavailable: " + e.Message);
            return false;
        }
    }

    private static T Named<T>(Component prefab, string name) where T : Component
    {
        foreach (T candidate in prefab.GetComponentsInChildren<T>(true))
            if (string.Equals(candidate.gameObject.name, name, StringComparison.Ordinal))
                return candidate;
        return null;
    }

    private static float Scale(RectTransform rect, float fallback) =>
        rect != null && rect.localScale.x > 0.01f && rect.localScale.x <= 4f ? rect.localScale.x : fallback;
}
