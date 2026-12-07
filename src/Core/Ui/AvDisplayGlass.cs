using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public sealed class AvDisplayGlass : MonoBehaviour
{
    private Image image;
    private static bool effects = true, autoLight = true;
    private static float reflection = .35f, scanStrength, edgeStrength;
    private static int revision;
    private static Texture2D scanTexture, edgeTexture;
    private static float sharedLightLevel = 1f;
    private static int lightTaskId;
    private int appliedRevision = -1;
    private int appliedFxRevision = -1;
    private float appliedLight = -1f;
    private RawImage scanlines, vignette;
    private bool shaderMode;
    private static bool glitchVisible;
    private static readonly List<AvDisplayGlass> visible = new List<AvDisplayGlass>(4);
    private static float life = .6f;

    public static void ConfigureLife(float value)
    {
        value = Mathf.Clamp01(value);
        if (Mathf.Approximately(life, value)) return;
        life = value;
        revision++;
        RefreshVisible();
    }

    private void PowerOn()
    {
        if (shaderMode && effects && life > 0f && AvFxDriver.Tier == AvFxTier.Full && !AvFxDriver.ReducedMotion && Application.isPlaying)
            Shader.SetGlobalFloat(ShaderIds.NOA_Boot, AvFxDriver.Now);
    }

    private void OnEnable()
    {
        if (!visible.Contains(this)) visible.Add(this);
        EnsureLightSampler();
        AvFxDriver.Changed += SettingsChanged;
        SettingsChanged();
        PowerOn();
    }

    private void OnDisable()
    {
        visible.Remove(this);
        AvFxDriver.Changed -= SettingsChanged;
    }

    private static void EnsureLightSampler()
    {
        if (lightTaskId != 0 || UiScheduler.Instance == null) return;
        lightTaskId = UiScheduler.Instance.Register(
            UiScheduleTier.Custom,
            SampleSharedLight,
            () => effects && autoLight && reflection > 0f && visible.Count > 0,
            0.75f,
            persistent: true);
    }

    private static void SampleSharedLight()
    {
        float ambient = Mathf.Clamp01(RenderSettings.ambientIntensity);
        Light sun = RenderSettings.sun;
        float daylight = sun != null && sun.enabled
            ? Mathf.Clamp01(Vector3.Dot(-sun.transform.forward, Vector3.up) * sun.intensity) : 0f;
        float next = 0.45f + 0.55f * Mathf.Clamp01(ambient * 0.55f + daylight * 0.45f);
        if (Mathf.Approximately(sharedLightLevel, next)) return;
        sharedLightLevel = next;
        for (int i = 0; i < visible.Count; i++)
            visible[i].ApplyState();
    }

    internal static void Teardown()
    {
        if (lightTaskId != 0 && UiScheduler.Instance != null)
            UiScheduler.Instance.Unregister(lightTaskId);
        lightTaskId = 0;
        visible.Clear();
        sharedLightLevel = 1f;
        if (scanTexture != null) { Destroy(scanTexture); scanTexture = null; }
        if (edgeTexture != null) { Destroy(edgeTexture); edgeTexture = null; }
    }

    private void SettingsChanged() { appliedRevision = -1; ApplyState(); }

    private static void RefreshVisible()
    {
        for (int i = 0; i < visible.Count; i++) visible[i].SettingsChanged();
    }

    internal static bool HasLiveDisplay
    {
        get
        {
            if (!effects || AvFxDriver.Tier != AvFxTier.Full || AvFxDriver.ReducedMotion) return false;
            for (int i = 0; i < visible.Count; i++)
            {
                AvDisplayGlass display = visible[i];
                if (display.shaderMode && display.image != null && display.image.canvas != null && display.image.canvas.isActiveAndEnabled)
                    return true;
            }
            return false;
        }
    }

    internal static void SetGlitchVisible(bool value)
    {
        if (glitchVisible == value) return;
        glitchVisible = value;
        RefreshVisible();
    }

    public static void Configure(bool enabled, float glass, bool adaptToLight,
        float scan, float edge)
    {
        glass = Mathf.Clamp01(glass); scan = Mathf.Clamp01(scan); edge = Mathf.Clamp01(edge);
        if (effects == enabled && reflection == glass && autoLight == adaptToLight && scanStrength == scan && edgeStrength == edge) return;
        effects = enabled;
        reflection = glass;
        autoLight = adaptToLight;
        scanStrength = scan;
        edgeStrength = edge;
        if (!effects || !autoLight || reflection <= 0f) sharedLightLevel = 1f;
        revision++;
        RefreshVisible();
    }

    public static Image Attach(RectTransform content) =>
        Attach(content, "DisplayGlass", AvSprites.DisplayGlass, 6f);

    public static Image AttachFullDisplay(RectTransform content)
    {
        Material glassMat = AvFxDriver.GlassMaterial;
        Image glass = Attach(content, "DisplayScreenFinish", glassMat != null ? null : AvSprites.DisplayScreen, 0f);
        if (glass == null) return null;
        var driver = glass.GetComponent<AvDisplayGlass>();
        if (glassMat != null)
        {
            glass.material = glassMat;
            driver.shaderMode = true;
            AvFxDriver.EnsureRunning();
            driver.PowerOn();
        }
        else
        {
            EnsureTextures();
            driver.scanlines = Layer(glass.rectTransform, "CrtScanlines", scanTexture);
            driver.vignette = Layer(glass.rectTransform, "EdgeShading", edgeTexture);
        }
        driver.appliedRevision = -1;
        driver.ApplyState();
        return glass;
    }

    private static Image Attach(RectTransform content, string name, Sprite sprite, float inset)
    {
        if (content == null) return null;

        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        var rect = (RectTransform)go.transform;
        rect.SetParent(content, false);
        AvLay.Fill(rect);

        rect.offsetMin = new Vector2(inset, inset);
        rect.offsetMax = new Vector2(-inset, -inset);

        Image glass = go.GetComponent<Image>();
        glass.sprite = sprite;
        glass.type = Image.Type.Simple;
        glass.raycastTarget = false;
        glass.color = new Color(1f, 1f, 1f, 0.72f);
        var driver = go.AddComponent<AvDisplayGlass>();
        driver.image = glass;
        driver.ApplyState();
        return glass;
    }

    public void Awake() => image = GetComponent<Image>();

    private void OnRectTransformDimensionsChange()
    {
        if (scanlines == null) return;
        Canvas canvas = image.canvas;
        float scale = canvas == null ? 1f : canvas.scaleFactor;
        Rect nextUv = new Rect(0f, 0f, 1f, Mathf.Max(1f, image.rectTransform.rect.height * scale / 4f));
        if (scanlines.uvRect != nextUv) scanlines.uvRect = nextUv;
    }

    private void ApplyState()
    {
        if (image == null) return;
        bool changed = appliedRevision != revision || appliedFxRevision != AvFxDriver.Revision;
        float level = effects && autoLight && reflection > 0f ? sharedLightLevel : 1f;
        if (!changed && Mathf.Approximately(appliedLight, level)) return;

        appliedRevision = revision;
        appliedFxRevision = AvFxDriver.Revision;

        if (shaderMode)
        {
            Material m = image.material;
            bool motion = AvFxDriver.Tier == AvFxTier.Full && !AvFxDriver.ReducedMotion;
            if (changed)
            {
                m.SetFloat(ShaderIds.Reflection, reflection * .45f);
                m.SetFloat(ShaderIds.Scan, scanStrength);
                m.SetFloat(ShaderIds.Edge, edgeStrength);

                if (m.HasProperty(ShaderIds.TintStrength)) m.SetFloat(ShaderIds.TintStrength, 0f);
                m.SetFloat(ShaderIds.Life, motion ? life : 0f);
                if (image.color != Color.white) image.color = Color.white;

                bool on = effects && (reflection > 0f || scanStrength > 0f || edgeStrength > 0f || (motion && (life > 0f || glitchVisible)));
                if (image.enabled != on) image.enabled = on;
            }
            if (changed || !Mathf.Approximately(appliedLight, level)) m.SetFloat(ShaderIds.Light, level);
            appliedLight = level;
            return;
        }

        appliedLight = level;
        Color tint = new Color(1f, 1f, 1f, effects ? reflection * level * .45f : 0f);
        if (image.color != tint) image.color = tint;

        bool imgEnabled = effects && reflection > 0f;
        if (image.enabled != imgEnabled) image.enabled = imgEnabled;
        if (scanlines == null) return;
        bool scanOn = effects && scanStrength > 0f;
        if (scanlines.enabled != scanOn) scanlines.enabled = scanOn;
        Color scanColor = new Color(0f, 0f, 0f, scanStrength * .28f);
        if (scanlines.color != scanColor) scanlines.color = scanColor;
        if (changed) OnRectTransformDimensionsChange();
        bool vigOn = effects && edgeStrength > 0f;
        if (vignette.enabled != vigOn) vignette.enabled = vigOn;
        Color vigColor = new Color(0f, 0f, 0f, edgeStrength * .5f);
        if (vignette.color != vigColor) vignette.color = vigColor;
    }

    private static RawImage Layer(RectTransform parent, string name, Texture texture)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(RawImage));
        go.transform.SetParent(parent, false);
        AvLay.Fill((RectTransform)go.transform);
        var graphic = go.GetComponent<RawImage>();
        graphic.texture = texture;
        graphic.raycastTarget = false;
        graphic.enabled = false;
        return graphic;
    }

    private static void EnsureTextures()
    {
        if (scanTexture == null)
        {
            scanTexture = new Texture2D(1, 4, TextureFormat.RGBA32, false)
            { name = "AvCrtScanlines", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Point };
            scanTexture.SetPixels(new[] { Color.black, Color.clear, Color.clear, Color.clear });
            scanTexture.Apply(false, true);
        }
        if (edgeTexture != null) return;
        const int size = 128;
        edgeTexture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        { name = "AvDisplayVignette", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Abs(2f * x / (size - 1) - 1f);
                float dy = Mathf.Abs(2f * y / (size - 1) - 1f);
                float edge = Mathf.Max(dx, dy);
                pixels[y * size + x] = new Color(0f, 0f, 0f, Mathf.SmoothStep(0f, 1f,
                    Mathf.Clamp01((edge - .55f) / .45f)));
            }
        edgeTexture.SetPixels(pixels);
        edgeTexture.Apply(false, true);
    }
}
