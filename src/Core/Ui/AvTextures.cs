using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Decodes packed greyscale PNGs into transparency masks and lays them as tinted backgrounds behind panels, such as the
/// phosphor scope picture on radar-style displays.
/// </summary>
public static class AvTextures
{
    private const int MaxBytes = 2 << 20;
    private static readonly byte[] LinearLut = BuildLinearLut();

    private static Texture2D phosphorScope;
    private static bool phosphorAttempted;

    public static Func<string, int, byte[]> BytesProvider { get; set; }

    public static Color ScopeTint => Color.Lerp(AvStyleHost.FuiColor("select", AvTheme.RailInfo), AvInk.Ink, 0.45f);

    public static Texture2D PhosphorScope =>
        Load(ref phosphorScope, ref phosphorAttempted, "NOAvionics.tex.phosphor-scope.png", TextureWrapMode.Clamp);

    private static byte[] BuildLinearLut()
    {
        var lut = new byte[256];
        for (int i = 0; i < 256; i++)
            lut[i] = (byte)Mathf.RoundToInt(Mathf.Pow(i / 255f, 2.2f) * 255f);
        return lut;
    }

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
        RawImage raw;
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

        raw.texture = tex;
        raw.color = tint;
        raw.uvRect = uvTiles.HasValue
            ? new Rect(0f, 0f, uvTiles.Value.x, uvTiles.Value.y)
            : new Rect(0f, 0f, 1f, 1f);
        raw.raycastTarget = false;
        raw.maskable = true;
        raw.enabled = tex != null && tint.a > 0.001f;
        return raw;
    }

    internal static Texture2D DecodeAlphaMask(
        byte[] png,
        string name,
        TextureWrapMode wrap,
        FilterMode filter = FilterMode.Bilinear)
    {
        if (png == null || png.Length == 0) return null;
        var t = new Texture2D(2, 2, TextureFormat.RGBA32, false)
        {
            name = name,
            filterMode = filter,
            wrapMode = wrap,
            hideFlags = HideFlags.HideAndDontSave,
        };
        if (!ImageConversion.LoadImage(t, png, false))
        {
            UnityEngine.Object.Destroy(t);
            return null;
        }

        bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
        NativeArray<Color32> raw = t.GetRawTextureData<Color32>();
        for (int i = 0; i < raw.Length; i++)
        {
            byte r = raw[i].r;
            raw[i] = new Color32(255, 255, 255, linear ? LinearLut[r] : r);
        }
        if ((t.width & 3) == 0 && (t.height & 3) == 0) t.Compress(false);
        t.Apply(false, true);
        return t;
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
        try
        {
            Func<string, int, byte[]> read = BytesProvider ?? AvBundle.BytesProvider;
            byte[] png = read != null ? read(resource, MaxBytes) : null;
            return DecodeAlphaMask(png, resource, wrap);
        }
        catch (Exception ex)
        {
            AvStyleHost.WarnOnce("AvTextures:" + resource, ex);
            return null;
        }
    }
}
