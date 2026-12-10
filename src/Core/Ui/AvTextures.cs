using System;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public static class AvTextures
{
    private const int MaxBytes = 2 << 20;

    private static Texture2D anodizedBezel, headerCarbon, phosphorScope, glassCoat;
    private static bool anodizedAttempted, headerAttempted, phosphorAttempted, glassAttempted;

    public static Texture2D AnodizedBezel =>
        Load(ref anodizedBezel, ref anodizedAttempted, "NOAvionics.tex.anodized-bezel.png", TextureWrapMode.Repeat);

    public static Texture2D HeaderCarbon =>
        Load(ref headerCarbon, ref headerAttempted, "NOAvionics.tex.header-carbon.png", TextureWrapMode.Clamp);

    public static Color ScopeTint => Color.Lerp(AvStyleHost.FuiColor("select", AvTheme.RailInfo), AvInk.Ink, 0.45f);

    public static Texture2D PhosphorScope =>
        Load(ref phosphorScope, ref phosphorAttempted, "NOAvionics.tex.phosphor-scope.png", TextureWrapMode.Clamp);

    public static Texture2D GlassCoat =>
        Load(ref glassCoat, ref glassAttempted, "NOAvionics.tex.glass-coat.png", TextureWrapMode.Clamp);

    public static RawImage AttachBacking(
        RectTransform parent,
        string layerName,
        Texture2D tex,
        Color tint,
        float topHeight = 0f,
        Vector2? uvTiles = null)
    {
        if (parent == null) return null;

        string childName = string.IsNullOrEmpty(layerName) ? "TexBacking" : layerName;
        Transform existing = parent.Find(childName);
        RectTransform rt = existing != null ? existing as RectTransform : null;
        RawImage raw = null;
        if (rt != null)
        {
            raw = rt.GetComponent<RawImage>();
            if (raw == null) raw = rt.gameObject.AddComponent<RawImage>();
        }
        else
        {
            var go = new GameObject(childName, typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            raw = go.GetComponent<RawImage>();
        }

        rt.SetAsFirstSibling();
        if (!rt.TryGetComponent<LayoutElement>(out var layout))
            layout = rt.gameObject.AddComponent<LayoutElement>();
        layout.ignoreLayout = true;

        rt.localScale = Vector3.one;
        rt.localRotation = Quaternion.identity;

        if (topHeight > 0f)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(0f, topHeight);
        }
        else
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        bool fxOn = AvFxDriver.Tier != AvFxTier.Off;
        raw.texture = tex;
        raw.color = fxOn ? tint : Color.clear;
        raw.uvRect = uvTiles.HasValue
            ? new Rect(0f, 0f, uvTiles.Value.x, uvTiles.Value.y)
            : new Rect(0f, 0f, 1f, 1f);
        raw.raycastTarget = false;
        raw.maskable = true;
        raw.enabled = tex != null && tint.a > 0.001f && fxOn;
        return raw;
    }

    private static Texture2D Load(ref Texture2D cache, ref bool attempted, string resource, TextureWrapMode wrap)
    {
        if (cache != null) return cache;
        if (attempted && ReferenceEquals(cache, null)) return null;
        attempted = true;
        cache = LoadTexture(resource, wrap);
        return cache;
    }

    private static Texture2D LoadTexture(string resource, TextureWrapMode wrap)
    {
        Texture2D t = null;
        try
        {
            byte[] png = AssetStore.Bytes(resource, MaxBytes);
            if (png == null) return null;

            t = new Texture2D(2, 2, TextureFormat.RGBA32, false)
            {
                name = resource,
                filterMode = FilterMode.Bilinear,
                wrapMode = wrap,
                hideFlags = HideFlags.HideAndDontSave
            };
            if (ImageConversion.LoadImage(t, png, false))
            {
                bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
                var lut = new byte[256];
                for (int i = 0; i < 256; i++)
                    lut[i] = linear ? (byte)Mathf.RoundToInt(Mathf.Pow(i / 255f, 2.2f) * 255f) : (byte)i;
                Color32[] px = t.GetPixels32();
                for (int i = 0; i < px.Length; i++)
                    px[i] = new Color32(255, 255, 255, lut[px[i].r]);
                t.SetPixels32(px);
                if ((t.width & 3) == 0 && (t.height & 3) == 0) t.Compress(false);
                t.Apply(false, true);
                return t;
            }

            UnityEngine.Object.Destroy(t);
            return null;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("AvTextures:" + resource, ex);
            if (t != null) UnityEngine.Object.Destroy(t);
            return null;
        }
    }
}
