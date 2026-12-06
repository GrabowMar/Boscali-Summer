using System.Threading;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects.Immersion;

internal sealed class VisorOverlay
{
    private const int Width = 512, Height = 288;
    private GameObject root;
    private Canvas canvas;
    private RawImage image;
    private Canvas hud;
    private Material material;
    private Texture2D texture;
    private volatile byte[] mask;
    private int baking;
    private bool shaderWarned;

    internal bool IgnoreHud { get; set; }
    private FogPulse fog;
    private float tint, brow, sunLit, curve, reflect, light = 1f;
    private Vector4 sunView;
    private readonly float[] written = new float[8];
    private bool writtenValid;

    internal bool Visible => image != null && image.enabled;
    internal float Tint => tint;
    internal float SunLit => sunLit;
    internal float Fog => fog.Value;
    internal float Brow => brow;
    internal float Curve => curve;
    internal int SortingOrder => canvas != null ? canvas.sortingOrder : 0;
    internal string HudMode => hud != null ? hud.renderMode.ToString() : "none";

    internal void Tick(PilotCue cues, PilotPhysiology p, float sunLit01, float light01, float temperatureC,
        bool temperatureKnown, bool enabled, float dt, Vector3 sunViewport, float sunFacing01,
        float curvature01, float reflection01)
    {
        if (!enabled || p == null || ForeignMods.HudOverlaysYielded) { Hide(); return; }
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        Light sun = level != null ? level.sun : null;
        float elevation = sun != null ? Mathf.Asin(Mathf.Clamp(-sun.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg : -90f;
        curve = HelmetMath.Sanitize(curvature01, HelmetMath.DefaultCurvature);
        reflect = HelmetMath.Sanitize(reflection01, HelmetMath.DefaultReflection);
        float targetTint = HelmetMath.ElectroTint(elevation, sunFacing01, light01);
        tint = VisorMath.Ease(tint, targetTint, dt, 2f);

        tint = Mathf.Max(tint, .85f * ExplosionFlash.Level(Time.time));
        light = Mathf.Clamp01(light01); sunLit = Mathf.Clamp01(sunLit01);
        sunView = new Vector4(sunViewport.x, sunViewport.y, sunViewport.z, 0f);
        if ((cues & PilotCue.Exhale) != 0 && VisorMath.FogsOnExhale(p.Exertion01, temperatureC, temperatureKnown))
            fog.Trigger(.22f + .18f * p.Exertion01);
        fog.Step(dt);
        brow = VisorMath.Ease(brow, VisorMath.Brow(p.LoadG), dt, .4f);
        bool active = Mathf.Max(Mathf.Max(tint, sunLit), Mathf.Max(fog.Value, brow)) > VisorMath.Idle;
        if (!active || !Ensure()) { SetEnabled(false); return; }
        bool hudVisible = IgnoreHud || hud == null || hud.gameObject.activeInHierarchy;
        SetEnabled(hudVisible);
        if (!hudVisible) return;
        WriteAll();
    }

    internal void Hide()
    {
        SetEnabled(false);
        fog = default;
        brow = sunLit = 0f;
    }

    internal void Release()
    {
        Hide();
        if (root != null) Object.Destroy(root);
        if (material != null) Object.Destroy(material);
        if (texture != null) Object.Destroy(texture);
        root = null; canvas = null; image = null; hud = null;
        material = null; texture = null;
        writtenValid = false;
    }

    private void SetEnabled(bool on)
    {
        if (image != null && image.enabled != on) image.enabled = on;
    }

    private bool Ensure()
    {
        if (root != null && image != null) return true;
        if (texture == null)
        {
            byte[] data = mask;
            if (data == null)
            {
                if (Interlocked.Exchange(ref baking, 1) == 0)
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try { mask = VisorMask.Build(Width, Height); }
                        catch (System.Exception) { mask = null; }
                    });
                return false;
            }
            texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false, true)
                { name = "Boscali.VisorMask", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            texture.LoadRawTextureData(data);
            texture.Apply(false, true);
            mask = null;
        }
        if (material == null)
        {
            Shader shader = PilotAssets.GetVisor();
            if (shader == null)
            {
                if (!shaderWarned) { shaderWarned = true; Plugin.Logger?.LogWarning("[Immersion] Helmet visor shader missing from pilot.bundle; visor disabled."); }
                return false;
            }
            material = new Material(shader) { name = "Boscali.VisorGlass", hideFlags = HideFlags.HideAndDontSave };
        }
        ResolveOrder(out int order, out int layerId);
        root = new GameObject("Boscali.VisorGlass");
        canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = order;
        canvas.sortingLayerID = layerId;
        var node = new GameObject("Visor", typeof(RectTransform));
        node.transform.SetParent(root.transform, false);
        var rect = (RectTransform)node.transform;
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero;
        image = node.AddComponent<RawImage>();
        image.raycastTarget = false;
        image.texture = texture;
        image.material = material;
        image.enabled = false;
        writtenValid = false;
        return true;
    }

    private void ResolveOrder(out int order, out int layerId) => order = UnderHud(out layerId, out hud);

    internal static int UnderHud(out int layerId, out Canvas hudCanvas)
    {
        FlightHud flight = SceneSingleton<FlightHud>.i;
        hudCanvas = flight != null ? flight.canvas : null;
        int hudOrder = hudCanvas != null ? hudCanvas.rootCanvas.sortingOrder : 0;
        layerId = hudCanvas != null ? hudCanvas.rootCanvas.sortingLayerID : 0;
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Image blackout = cameras != null ? cameras.GetBlackoutImage() : null;
        int blackoutOrder = blackout != null && blackout.canvas != null ? blackout.canvas.rootCanvas.sortingOrder : int.MaxValue;
        return Mathf.Min(hudOrder, blackoutOrder) - 1;
    }

    private void WriteAll()
    {
        Write(0, ShaderIds.Tint, tint); Write(1, ShaderIds.SunLit, sunLit);
        Write(2, ShaderIds.Fog, fog.Value); Write(3, ShaderIds.Brow, brow);
        Write(4, ShaderIds.Light, light); Write(5, ShaderIds.Curve, curve);
        Write(6, ShaderIds.Reflect, reflect);

        material.SetVector(ShaderIds.SunView, sunView);
        writtenValid = true;
    }

    private void Write(int slot, int id, float value)
    {
        if (writtenValid && Mathf.Abs(value - written[slot]) <= .002f) return;
        written[slot] = value;
        material.SetFloat(id, value);
    }
}

internal sealed class CanopyFrost
{
    private const int Width = 384, Height = 216, Steps = 25;
    private GameObject root;
    private RawImage image;
    private Texture2D texture;
    private float[] reach;
    private byte[] crystal;
    private Color32[] pixels;
    private int baked = -1;

    internal float Level { get; private set; }
    internal bool Visible => image != null && image.enabled;

    internal static float Step(float frost, float temperatureC, float moisture01, float dt)
    {
        if (temperatureC > 1f) return Mathf.Max(0f, frost - dt / 12f * Mathf.InverseLerp(1f, 6f, temperatureC) - dt / 40f);
        float freezing = Mathf.InverseLerp(0f, -10f, temperatureC);
        if (moisture01 > .1f) return Mathf.Min(1f, frost + dt / 25f * freezing * moisture01);
        return Mathf.Max(0f, frost - dt / 150f);
    }

    internal void Tick(bool enabled, bool cockpit, float temperatureC, float moisture01, float light01, float dt)
    {
        if (!enabled) { Level = 0f; Hide(); return; }
        Level = Step(Level, temperatureC, moisture01, dt);
        if (!cockpit || Level < .02f) { Hide(); return; }
        if (image == null && !Create()) return;
        int step = Mathf.RoundToInt(Level * Steps);
        if (step != baked) Bake(step / (float)Steps);
        image.color = new Color(light01, light01, light01, 1f);
        image.enabled = true;
    }

    private bool Create()
    {
        baked = -1;
        if (texture != null) { UnderHudCanvas(); return true; }
        texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false)
            { name = "Boscali.CanopyFrost", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        reach = new float[Width * Height];
        crystal = new byte[Width * Height];
        pixels = new Color32[Width * Height];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                float u = x / (float)(Width - 1), v = y / (float)(Height - 1);
                float frame = Mathf.Min(Mathf.Min(u, 1f - u) * 2f, (1f - v) * 2.2f);
                float noise = Mathf.PerlinNoise(u * 6f, v * 3.4f) * .6f + Mathf.PerlinNoise(u * 23f + 7f, v * 13f) * .4f;
                float angle = Mathf.Atan2(v - .5f, (u - .5f) * 1.78f);
                float feather = Mathf.PerlinNoise(angle * 9f + 3f, frame * 2f) * .35f;
                int i = y * Width + x;
                reach[i] = Mathf.Lerp(1f, Mathf.Clamp01(frame * .9f + noise * .25f - feather * .35f), Scalar.SmoothStep(.28f, .46f, v));
                float grain = Mathf.PerlinNoise(u * 70f + 3f, v * 40f) * .6f + Mathf.PerlinNoise(u * 160f, v * 90f + 5f) * .4f;
                crystal[i] = (byte)(Mathf.Clamp01((grain - .3f) * 1.8f) * 255f);
            }
        UnderHudCanvas();
        return true;
    }

    private void UnderHudCanvas()
    {
        int order = VisorOverlay.UnderHud(out int layer, out _);
        root = new GameObject("Boscali.CanopyFrost");
        Canvas canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = order - 1;
        canvas.sortingLayerID = layer;
        var node = new GameObject("Frost", typeof(RectTransform));
        node.transform.SetParent(root.transform, false);
        var rect = (RectTransform)node.transform;
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero;
        image = node.AddComponent<RawImage>();
        image.raycastTarget = false;
        image.texture = texture;
        image.enabled = false;
    }

    private void Bake(float level)
    {
        baked = Mathf.RoundToInt(level * Steps);
        float edge = level * .72f;
        for (int i = 0; i < pixels.Length; i++)
        {
            float a = Mathf.Clamp01((edge - reach[i]) * 6f);
            float body = Mathf.Lerp(.25f + .75f * crystal[i] / 255f, 1f, Mathf.Clamp01((edge - reach[i]) * 2.5f));
            pixels[i] = new Color32(235, 242, 255, (byte)(a * body * 235f));
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, false);
    }

    internal void Hide()
    {
        if (image != null && image.enabled) image.enabled = false;
    }

    internal void Release()
    {
        if (root != null) Object.Destroy(root);
        if (texture != null) Object.Destroy(texture);
        root = null; image = null; texture = null; reach = null; crystal = null; pixels = null;
        baked = -1;
        Level = 0f;
    }
}
