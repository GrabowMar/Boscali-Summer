using System;
using System.Reflection;
using HarmonyLib;
using NuclearOption.UIStyleSystem;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Contracts;

namespace BoscaliSummer.Core.Game
{
    internal static class VanillaHudStyle
    {
        private static readonly Color VanillaGreen = new Color(0f, 1f, 0f, 1f);
        private static readonly Color VanillaYellow = new Color(1f, 1f, 0f, 1f);
        private static readonly Color VanillaRed = new Color(1f, 0f, 0f, 1f);
        private const float RetrySeconds = 2f;

        private static FieldInfo overlayPrefabField;
        private static FieldInfo overlayInfoField;
        private static CockpitStyle cockpit;
        private static bool cockpitReady;
        private static float nextAttempt;
        private static bool reflectionTried;

        internal struct CockpitStyle
        {
            public TMP_FontAsset Font;
            public Material FontMaterial;

            public float LabelScale;
        }

        internal struct Palette
        {
            public Color AllClear;
            public Color Warning;
            public Color Alert;
        }

        internal static bool Metric => PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric;

        internal static float OverlayTextSize => PlayerSettings.overlayTextSize;

        private static readonly FieldInfo WeaponStatusField = AccessTools.Field(typeof(CombatHUD), "weaponStatus");
        private static readonly FieldInfo NameTextField = AccessTools.Field(typeof(WeaponStatus), "nameText");

        internal static bool TryHudFont(out TMP_FontAsset font, out Material material)
        {
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            WeaponStatus status = hud != null ? WeaponStatusField?.GetValue(hud) as WeaponStatus : null;
            TextMeshProUGUI label = status != null ? NameTextField?.GetValue(status) as TextMeshProUGUI : null;
            font = label != null ? label.font : null;
            material = Glow(label != null ? label.fontSharedMaterial : null);
            return font != null;
        }

        internal const string GlitchTextShader = "NOA/TMP/VisorGlitchSDF";

        internal static void UseStockText(bool stock)
        {
            Shader shader = stock ? Shader.Find("TextMeshPro/Distance Field") : BoscaliSummer.Ui.AvBundle.Shader(GlitchTextShader);
            if (shader == null) return;
            foreach (Material m in glows.Values) if (m != null) m.shader = shader;
        }

        private static readonly System.Collections.Generic.Dictionary<long, Material> glows = new System.Collections.Generic.Dictionary<long, Material>();

        private static readonly System.Collections.Generic.Dictionary<Material, Material> sourceOf = new System.Collections.Generic.Dictionary<Material, Material>();

        internal const float HaloAlpha = HudGlow.Alpha, HaloDilate = HudGlow.TextDilate, HaloSoftness = HudGlow.TextSoftness, FaceDilate = -0.06f;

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
            m.SetColor(ShaderUtilities.ID_OutlineColor, EdgeColour);
            m.SetFloat(ShaderUtilities.ID_OutlineWidth, on ? Edge : 0f);
            m.SetFloat(ShaderUtilities.ID_FaceDilate, FaceDilate + (on ? Edge * EdgeFaceBack : 0f));
            ShaderUtilities.UpdateShaderRatios(m);
        }

        internal static Material Glow(Material native) => Glow(native, Ink);

        internal static Material Glow(Material native, Color tint)
        {
            if (native == null) return null;
            if (sourceOf.TryGetValue(native, out Material source)) native = source;
            Color32 c = tint;
            long key = ((long)native.GetInstanceID() << 16) ^ ((c.r >> 4) << 8 | (c.g >> 4) << 4 | (c.b >> 4));
            if (glows.TryGetValue(key, out Material m) && m != null) return m;
            if (glows.Count >= 64 && tint != Ink) return Glow(native);
            m = new Material(native) { name = native.name + " (Boscali AR glow)", hideFlags = HideFlags.HideAndDontSave };

            Shader sdf = BoscaliSummer.Ui.AvBundle.Shader(GlitchTextShader);
            if (sdf == null) sdf = Shader.Find("TextMeshPro/Distance Field");
            if (sdf != null) m.shader = sdf;
            m.EnableKeyword(ShaderUtilities.Keyword_Underlay);
            m.SetColor(ShaderUtilities.ID_UnderlayColor, new Color(c.r / 255f, c.g / 255f, c.b / 255f, HaloAlpha));
            m.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, 0f);
            m.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, 0f);
            m.SetFloat(ShaderUtilities.ID_UnderlayDilate, HaloDilate);
            m.SetFloat(ShaderUtilities.ID_UnderlaySoftness, HaloSoftness);
            ApplyEdge(m);
            glows[key] = m;
            sourceOf[m] = native;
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

        private static Palette ReadColours()
        {
            try
            {
                ThemeGroup group = ThemeManager.Active;
                if (group == null) group = ThemeManager.Vanilla;
                ColorTheme theme = group != null ? group.ColorTheme : null;
                if (theme != null)
                    return new Palette
                    {
                        AllClear = Washed(theme.AllClear),
                        Warning = ToColor(HudInk.Caution(ToRgba(theme.Warning))),
                        Alert = ToColor(HudInk.Warning(ToRgba(theme.Alert)))
                    };
            }
            catch (Exception)
            {
            }

            return new Palette
            {
                AllClear = Washed(VanillaGreen),
                Warning = ToColor(HudInk.Caution(ToRgba(VanillaYellow))),
                Alert = ToColor(HudInk.Warning(ToRgba(VanillaRed)))
            };
        }

        internal static Color Ink => Colours.AllClear;
        internal static Color InkHi => ToColor(HudInk.Hi(ToRgba(Colours.AllClear)));
        internal static Color InkDim => ToColor(HudInk.Dim(ToRgba(Colours.AllClear)));
        internal static Color Caution => Colours.Warning;
        internal static Color WarningRed => Colours.Alert;

        private static Color Washed(Color theme) => ToColor(HudInk.Ink(ToRgba(theme)));

        private static BoscaliSummer.Ui.Pure.Rgba ToRgba(Color c) => new BoscaliSummer.Ui.Pure.Rgba(c.r, c.g, c.b, 1f);
        private static Color ToColor(BoscaliSummer.Ui.Pure.Rgba c) => new Color(c.R, c.G, c.B, c.A);

        public static void Initialise()
        {
            try
            {
                overlayPrefabField = AccessTools.Field(typeof(ObjectiveOverlayManager), "overlayPrefab");
                overlayInfoField = AccessTools.Field(typeof(ObjectiveOverlay), "objectiveInfo");
            }
            catch (Exception e)
            {
                Plugin.Logger?.LogWarning("Vanilla HUD style unavailable: " + e.Message);
            }
        }

        public static void Invalidate()
        {
            cockpitReady = false;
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
            EnsureReflection();
            float now = Time.unscaledTime;
            if (now >= nextAttempt)
            {
                nextAttempt = now + RetrySeconds;
                if (!cockpitReady) cockpitReady = TryReadCockpit(out cockpit);
            }
        }

        private static void EnsureReflection()
        {
            if (reflectionTried) return;
            reflectionTried = true;
            if (overlayPrefabField != null && overlayInfoField != null)
                return;
            Initialise();
        }

        private static bool TryReadCockpit(out CockpitStyle style)
        {
            style = default;
            try
            {
                ObjectiveOverlayManager manager = UnityEngine.Object.FindObjectOfType<ObjectiveOverlayManager>();
                ObjectiveOverlay prefab = manager != null && overlayPrefabField != null
                    ? overlayPrefabField.GetValue(manager) as ObjectiveOverlay
                    : null;
                if (prefab == null) return false;

                TextMeshProUGUI label = Typed<TextMeshProUGUI>(prefab, overlayInfoField);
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

        private static T Typed<T>(Component prefab, FieldInfo field) where T : Component =>
            field != null ? field.GetValue(prefab) as T : null;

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
}
