using System.Threading;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>
/// Draws the helmet visor glass under the HUD in the cockpit view: sun and flash tint, sunlit scratches, breath fog and the
/// helmet edge dropping under high G.
/// </summary>
internal sealed class VisorOverlay
{
    private const int Width = 512, Height = 288;
    private static readonly int TintColorId = Shader.PropertyToID("_TintColor");
    private GameObject root;
    private Canvas canvas;
    private RawImage image;
    private Canvas hud;
    private Material material;
    private Texture2D texture;
    private volatile byte[] mask;
    private int baking;
    private float retryMaskAt;
    private bool shaderWarned;

    internal bool IgnoreHud { get; set; }
    private FogPulse fog;
    private float tint, brow, sunLit, reflect = HelmetMath.DefaultReflection, light = 1f;
    private float atmosMist, combinedFog;
    private Color tintColor = new Color(0.30f, 0.26f, 0.20f, 1f);
    private Color writtenTintColor;
    private Vector4 sunView;
    private readonly float[] written = new float[8];
    private bool writtenValid;

    internal bool Visible => image != null && image.enabled;
    internal float Tint => tint;
    internal float SunLit => sunLit;
    internal float Fog => combinedFog;
    internal float AtmosMist => atmosMist;
    internal float Brow => brow;
    internal float Curve => HelmetMath.DefaultCurvature;
    internal int SortingOrder => canvas != null ? canvas.sortingOrder : 0;
    internal string HudMode => hud != null ? hud.renderMode.ToString() : "none";

    internal void Tick(PilotCue cues, PilotPhysiology p, float sunLit01, float light01, float temperatureC,
        bool temperatureKnown, bool enabled, float dt, Vector3 sunViewport, float sunFacing01,
        float cloudDensity01 = 0f, float precipitation01 = 0f, float cloudShade01 = 0f,
        float directTrans01 = 1f, float altitudeM = 0f, float airspeedMps = 0f)
    {
        ref readonly VisualProfile vp = ref FxBus.Profile;
        byte visorTier = vp.VisorTier;
        if (!enabled || visorTier == 0 || p == null || ForeignMods.HudOverlaysYielded) { Hide(); return; }
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        Light sun = level != null ? level.sun : null;
        float sunHeight = sun != null ? Mathf.Clamp(-sun.transform.forward.y, -1f, 1f) : -1f;
        float elevation = sun != null ? Mathf.Asin(sunHeight) * Mathf.Rad2Deg : -90f;
        float targetTint = HelmetMath.ElectroTint(elevation, sunFacing01, light01);
        tint = VisorMath.Ease(tint, targetTint, dt, 2f);

        if (!vp.ReducedFlashes)
            tint = Mathf.Max(tint, .85f * ExplosionFlash.Level(Time.time));
        light = Mathf.Clamp01(light01);
        float overcastGloom = CockpitAtmosphereMath.OvercastGloom(cloudShade01, precipitation01, cloudDensity01);
        // VisorTier 1 (Low): electrochromic tint + brow + breath fog only (skips 9-cell scratch shader loop & mist).
        sunLit = visorTier >= 2 ? Mathf.Clamp01(sunLit01) : 0f;
        if (visorTier >= 2)
        {
            CockpitAtmosphereMath.EvaluateVisorOptics(
                sunHeight, sunFacing01, directTrans01, cloudDensity01, overcastGloom, light,
                out float targetReflect, out float tr, out float tg, out float tb);
            reflect = VisorMath.Ease(reflect, targetReflect, dt, 0.45f);
            float tintLerp = dt > 0f ? 1f - Mathf.Exp(-dt / 0.65f) : 1f;
            tintColor = Color.Lerp(tintColor, new Color(tr, tg, tb, 1f), tintLerp);

            float targetMist = CockpitAtmosphereMath.VisorAtmosphericMistTarget(
                cloudDensity01, precipitation01, temperatureC, temperatureKnown, altitudeM, airspeedMps);
            atmosMist = CockpitAtmosphereMath.StepAtmosphericMist(atmosMist, targetMist, dt, directTrans01);
        }
        else
        {
            reflect = 0f;
            atmosMist = 0f;
        }
        sunView = new Vector4(sunViewport.x, sunViewport.y, sunViewport.z, 0f);

        // SA-74N double-flash visor response: fast electrochromic darkening + directional fireball scratch glare.
        NuclearAtmosphereSnapshot nuke = NuclearAtmosphereState.Current;
        if (nuke.Active && (nuke.Flash01 > 0.01f || nuke.Thermal01 > 0.01f))
        {
            CameraStateManager cams = SceneSingleton<CameraStateManager>.i;
            Camera eye = cams != null ? cams.mainCamera : null;
            if (eye != null)
            {
                Vector3 fbLocal = nuke.PrimarySiteLocalPos + Vector3.up * Mathf.Max(nuke.PrimaryFireballAltM, 200f);
                Vector3 toFb = fbLocal - eye.transform.position;
                float dist = toFb.magnitude;
                float reach = 85000f * Mathf.Clamp(nuke.PrimaryYieldScale, 0.45f, 1.45f);
                float range = 1f / (1f + (dist / reach) * (dist / reach));
                float facing = dist > 1f ? Mathf.Clamp01(Vector3.Dot(eye.transform.forward, toFb / dist)) : 1f;
                float brilliance = Mathf.Max(nuke.Flash01, nuke.Thermal01 * 0.85f) * range;
                bool reduced = WeatherState.ReducedFlashes != null && WeatherState.ReducedFlashes();

                tint = Mathf.Max(tint, brilliance * (reduced ? 0.35f : 0.96f));
                light = Mathf.Max(light, Mathf.Clamp01(brilliance * (reduced ? 0.3f : 0.95f)));

                if (!reduced && facing > 0.08f)
                {
                    float fbGlare = Mathf.Clamp01(brilliance * (0.35f + 0.65f * facing) * 1.25f);
                    if (fbGlare > sunLit)
                    {
                        Vector3 fireballView = eye.WorldToViewportPoint(fbLocal);
                        if (fireballView.z > 0f)
                        {
                            sunLit = fbGlare;
                            sunView = new Vector4(fireballView.x, fireballView.y, fireballView.z, 0f);
                        }
                    }
                }
            }
        }
        if ((cues & PilotCue.Exhale) != 0 && VisorMath.FogsOnExhale(p.Exertion01, temperatureC, temperatureKnown))
            fog.Trigger(.22f + .18f * p.Exertion01);
        fog.Step(dt);
        // Peripheral-only mask (VisorMask.G == 0 at center HUD) combines breath condensation with cloud mist / high-alt frost.
        combinedFog = Mathf.Clamp(Mathf.Max(fog.Value, atmosMist) + 0.35f * Mathf.Min(fog.Value, atmosMist), 0f, 0.78f);
        brow = VisorMath.Ease(brow, VisorMath.Brow(p.LoadG), dt, .4f);
        bool active = Mathf.Max(Mathf.Max(tint, sunLit), Mathf.Max(combinedFog, brow)) > VisorMath.Idle;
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
        atmosMist = combinedFog = 0f;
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
                if (Time.unscaledTime >= retryMaskAt && Interlocked.Exchange(ref baking, 1) == 0)
                {
                    retryMaskAt = Time.unscaledTime + 1f;
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try { mask = VisorMask.Build(Width, Height); }
                        catch (System.Exception ex) { ModLog.WarnOnce("VisorOverlay.MaskBake", ex); mask = null; }
                        finally { Interlocked.Exchange(ref baking, 0); }
                    });
                }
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
        Write(2, ShaderIds.Fog, combinedFog); Write(3, ShaderIds.Brow, brow);
        Write(4, ShaderIds.Light, light); Write(5, ShaderIds.Curve, HelmetMath.DefaultCurvature);
        Write(6, ShaderIds.Reflect, reflect);

        if (!writtenValid ||
            Mathf.Abs(tintColor.r - writtenTintColor.r) > .003f ||
            Mathf.Abs(tintColor.g - writtenTintColor.g) > .003f ||
            Mathf.Abs(tintColor.b - writtenTintColor.b) > .003f)
        {
            writtenTintColor = tintColor;
            if (material.HasProperty(TintColorId)) material.SetColor(TintColorId, tintColor);
        }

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
