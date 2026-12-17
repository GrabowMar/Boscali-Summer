using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Effects;

namespace BoscaliSummer.Core.Ui;

public static class AvBundle
{
    public const string ResourceName = "NOAvionics.avionics-ui.bundle";
    public const string FxResourceName = "NOAvionics.avionics-fx.bundle";
    public const string IconResourceName = "NOAvionics.avionics-icons.bundle";

    private const int MaxBytes = 4 * 1024 * 1024;

    private static bool attempted;
    private static AssetBundle bundle;
    private static AssetBundle fxBundle;
    private static AssetBundle iconBundle;
    private static readonly Dictionary<string, TMP_FontAsset> Fonts = new Dictionary<string, TMP_FontAsset>(5);
    private static readonly Dictionary<string, Shader> Shaders = new Dictionary<string, Shader>(3);
    private static readonly Dictionary<string, Texture2D> ConsoleArtCache = new Dictionary<string, Texture2D>(16);
    private static Texture2D noise;

    public static bool Available { get; private set; }
    public static Texture2D Noise => noise;
    public static Texture2D Illustration(string name) => bundle != null ? bundle.LoadAsset<Texture2D>(name) : null;

    public static float OverlayAlpha(float a) =>
        QualitySettings.activeColorSpace == ColorSpace.Linear ? Mathf.Pow(Mathf.Clamp01(a), 2.2f) : a;

    public static Texture2D ConsoleArt(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        if (ConsoleArtCache.TryGetValue(id, out Texture2D hit) && (ReferenceEquals(hit, null) || hit != null)) return hit;
        Texture2D t = null;
        try
        {
            byte[] png = AssetStore.Bytes("NOAvionics.art." + id.ToLowerInvariant() + ".png", 2 << 20);
            if (png != null)
            {
                t = new Texture2D(2, 2, TextureFormat.RGBA32, false)
                {
                    name = "NOA art " + id,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (ImageConversion.LoadImage(t, png, false))
                {
                    bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
                    var lut = new byte[256];
                    for (int i = 0; i < 256; i++) lut[i] = linear ? (byte)Mathf.RoundToInt(Mathf.Pow(i / 255f, 2.2f) * 255f) : (byte)i;
                    Color32[] px = t.GetPixels32();
                    for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, 255, 255, lut[px[i].r]);
                    t.SetPixels32(px);
                    if ((t.width & 3) == 0 && (t.height & 3) == 0) t.Compress(false);
                    t.Apply(false, true);
                }
                else
                {
                    UnityEngine.Object.Destroy(t);
                    t = null;
                }
            }
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("AvBundle.ConsoleArt:" + id, ex);
            t = null;
        }
        ConsoleArtCache[id] = t;
        return t;
    }

    public static void Load(Action<string> log = null)
    {
        if (attempted) return;
        attempted = true;
        try
        {
            foreach (AssetBundle loaded in AssetBundle.GetAllLoadedAssetBundles())
                if (loaded != null && loaded.name == "boscali-mfd-ui.bundle") { bundle = loaded; break; }
            if (bundle == null) bundle = AssetStore.Bundle(ResourceName, MaxBytes);
            if (bundle == null)
            {
                log?.Invoke("avionics-ui.bundle not available; using vanilla fonts, no UI effects");
                return;
            }
            RegisterUiBundle(bundle, log);
            LoadFx(log);
        }
        catch (Exception e)
        {
            Available = false;
            log?.Invoke("avionics-ui.bundle error: " + e.Message);
        }
    }

    private static void LoadFx(Action<string> log)
    {
        if (fxBundle != null) return;
        try
        {
            fxBundle = AssetStore.Bundle(FxResourceName, 1024 * 1024);
            RegisterFxBundle(fxBundle, log);
        }
        catch (Exception e)
        {
            log?.Invoke("avionics-fx.bundle error: " + e.Message);
        }
    }

    private static void LoadIcons(Action<string> log)
    {
        if (iconBundle != null) return;
        try
        {
            iconBundle = AssetStore.Bundle(IconResourceName, MaxBytes);
            RegisterIconBundle(iconBundle, log);
        }
        catch (Exception e)
        {
            log?.Invoke("avionics-icons.bundle error: " + e.Message);
        }
    }

    private static void RegisterUiBundle(AssetBundle uiBundle, Action<string> log)
    {
        Shader sdf = UnityEngine.Shader.Find("TextMeshPro/Distance Field");
        foreach (TMP_FontAsset f in uiBundle.LoadAllAssets<TMP_FontAsset>())
            if (f != null && Usable(f, sdf, log)) Fonts[f.name] = f;
        foreach (Shader s in uiBundle.LoadAllAssets<Shader>())
            if (s != null && s.isSupported) Shaders[s.name] = s;
            else if (s != null) log?.Invoke("UI shader unsupported on this GPU: " + s.name);
        noise = uiBundle.LoadAsset<Texture2D>("noise64");

        if (sdf != null)
            foreach (TMP_FontAsset f in Fonts.Values)
                if (f.material != null) f.material.shader = sdf;

        Available = Fonts.Count > 0 || Shaders.Count > 0;
        log?.Invoke("avionics-ui.bundle loaded: " + Fonts.Count + " fonts, " + Shaders.Count + " shaders");
        LoadIcons(log);
    }

    private static void RegisterFxBundle(AssetBundle fx, Action<string> log)
    {
        if (fx == null) { log?.Invoke("avionics-fx.bundle failed to load; first-generation UI shaders stay in use"); return; }
        int count = 0;
        foreach (Shader shader in fx.LoadAllAssets<Shader>())
            if (shader != null && shader.isSupported) { Shaders[shader.name] = shader; count++; }
            else if (shader != null) log?.Invoke("UI shader unsupported on this GPU: " + shader.name);
        log?.Invoke("avionics-fx.bundle loaded: " + count + " shaders");
    }

    private static void RegisterIconBundle(AssetBundle icons, Action<string> log)
    {
        if (icons == null) { log?.Invoke("avionics-icons.bundle failed to load; the older icon face stays in use"); return; }
        Shader sdf = UnityEngine.Shader.Find("TextMeshPro/Distance Field");
        foreach (TMP_FontAsset f in icons.LoadAllAssets<TMP_FontAsset>())
        {
            if (f == null || !Usable(f, sdf, log)) continue;
            if (sdf != null && f.material != null) f.material.shader = sdf;
            Fonts[f.name] = f;
        }
        log?.Invoke("avionics-icons.bundle loaded");
    }

    // Game 0.35 (Unity 6) loads the 2022.3 bundles' font assets without their material. Rebuild it the way
    // TMP_FontAsset.CreateFontAsset does; a font with no atlas either stays out, so callers use the vanilla face.
    // shortcut: runtime repair for the 2022.3-built avionics bundles; drop it once Phase 3 of plans/game-0.35-port rebuilds them in Unity 6.
    private static bool Usable(TMP_FontAsset f, Shader sdf, Action<string> log)
    {
        Texture2D atlas = f.atlasTextures != null && f.atlasTextures.Length > 0 ? f.atlasTextures[0] : null;
        if (f.material == null && atlas != null && sdf != null)
        {
            var m = new Material(sdf) { name = f.name + " Material" };
            m.SetTexture(ShaderUtilities.ID_MainTex, atlas);
            m.SetFloat(ShaderUtilities.ID_TextureWidth, f.atlasWidth);
            m.SetFloat(ShaderUtilities.ID_TextureHeight, f.atlasHeight);
            m.SetFloat(ShaderUtilities.ID_GradientScale, f.atlasPadding + 1);
            m.SetFloat(ShaderUtilities.ID_WeightNormal, f.normalStyle);
            m.SetFloat(ShaderUtilities.ID_WeightBold, f.boldStyle);
            f.material = m;
            log?.Invoke("font material rebuilt for this game build: " + f.name);
        }
        if (f.material != null) return true;
        log?.Invoke("font unusable on this game build (no atlas), vanilla face used instead: " + f.name);
        return false;
    }

    public static TMP_FontAsset Font(string assetName) =>
        assetName != null && Fonts.TryGetValue(assetName, out TMP_FontAsset f) ? f : null;

    public static Shader Shader(string name) =>
        name != null && Shaders.TryGetValue(name, out Shader s) ? s : null;
}
