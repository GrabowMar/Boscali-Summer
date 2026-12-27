using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Local to the occupied Nightjar. Leave the game's atlas and the adjacent
// flight display live underneath the temporary video surface, framed by a
// lightweight animated EO nose-camera overlay (zero extra cameras).
internal sealed class NightjarTaxiDisplay
{
    private static readonly Vector3 Nose = new Vector3(0f, .10f, 10.32f);
    private static readonly Quaternion Down = Quaternion.Euler(15f, 0f, 0f);
    private const float FadeInSeconds = 0.24f;
    private const float FadeOutSeconds = 0.20f;

    private readonly FeedCamera video = new FeedCamera("Nightjar taxi", 640, 360, FeedLook.Eo, pointFilter: false)
    {
        FieldOfView = 50f,
        Fps = 24f
    };
    private readonly MeshRenderer face;
    private readonly Material glass;
    private readonly GameObject overlayRoot;
    private readonly CanvasGroup overlayGroup;
    private readonly GlassSurface ink;
    private readonly GlassData units = new GlassData();
    private readonly Vector2 inkSize;
    private float nextInk;
    private float fade01;
    private bool hasFrame;

    internal bool Live { get; private set; }

    internal NightjarTaxiDisplay(MeshRenderer map)
    {
        // Reuse the center glass quad. Its UVs address the upper left
        // three quarters of the stock atlas on both axes.
        var panel = new GameObject("TaxiDisplay") { layer = map.gameObject.layer };
        panel.transform.SetParent(map.transform, false);
        panel.transform.localPosition = Vector3.back * .0008f;
        panel.AddComponent<MeshFilter>().sharedMesh = map.GetComponent<MeshFilter>().sharedMesh;
        face = panel.AddComponent<MeshRenderer>();
        face.enabled = false;
        face.shadowCastingMode = ShadowCastingMode.Off;
        face.receiveShadows = false;
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        if (shader != null)
        {
            glass = new Material(shader) { name = "Nightjar taxi glass" };
            glass.SetTextureScale(ShaderIds.BaseMap, Vector2.one * (4f / 3f));
            glass.SetTextureOffset(ShaderIds.BaseMap, new Vector2(0f, -1f / 3f));
            glass.SetColor(ShaderIds.BaseColor, Color.black);
            glass.SetFloat(ShaderIds.Cull, (float)CullMode.Off);
            glass.SetFloat(ShaderIds.Smoothness, 0f);
            glass.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            glass.EnableKeyword("_EMISSION");
            face.sharedMaterial = glass;
        }

        if (!Application.isBatchMode && !GameManager.IsHeadless)
        {
            Transform deck = map.transform.parent;
            Vector3 size = map.GetComponent<MeshFilter>().sharedMesh.bounds.size;
            float per = GlassRules.UnitsPerMetre(0.57f), across = Mathf.Max(0.05f, size.x), high = Mathf.Max(0.05f, Mathf.Sqrt(size.y * size.y + size.z * size.z));
            var units = new Vector2(across * per, high * per);
            RectTransform root = NightjarScreenGeometry.MountCanvas(
                map, deck, "NightjarTaxiOverlay", units.x, units.y, 0.0014f, out overlayGroup, sortingOrder: 14);
            if (root != null)
            {
                overlayRoot = root.gameObject;
                overlayGroup.alpha = 0f;
                overlayRoot.SetActive(false);

                ink = new GlassSurface(root, "TaxiInk", overlayRoot.layer);
                ink.Page.AccentColour = NightjarGlass.Spec.Accent;
                inkSize = units;
            }
        }
    }

    internal void Tick(Transform airframe, float brightness, float groundSpeed = 0f)
    {
        if (glass == null || airframe == null) return;
        Live = true;
        float dt = Time.unscaledDeltaTime;
        fade01 = Mathf.MoveTowards(fade01, 1f, dt / FadeInSeconds);
        float eased = AircraftUiEase.EaseOutCubic(fade01);

        bool gotFrame = video.Shoot(airframe.TransformPoint(Nose), airframe.rotation * Down, Time.unscaledTime);
        if (gotFrame)
        {
            if (!hasFrame)
            {
                glass.mainTexture = video.Texture;
                glass.SetTexture(ShaderIds.EmissionMap, video.Texture);
                hasFrame = true;
            }
        }
        if (!hasFrame)
        {
            if (face.enabled) face.enabled = false;
            if (overlayRoot != null && overlayRoot.activeSelf) overlayRoot.SetActive(false);
            return;
        }
        if (!face.enabled) face.enabled = true;
        glass.SetColor(ShaderIds.EmissionColor, Color.white * (brightness * eased));

        if (overlayRoot != null)
        {
            if (!overlayRoot.activeSelf) overlayRoot.SetActive(true);
            overlayGroup.alpha = Mathf.Clamp01(eased * Mathf.Clamp01(brightness + 0.25f));
            if (ink != null && Time.unscaledTime >= nextInk)
            {
                nextInk = Time.unscaledTime + 1f / GlassRules.SlowHz;
                units.Imperial = PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Imperial;
                ink.Page.Begin(inkSize.x, inkSize.y);
                NightjarTaxiInk.Draw(ink.Page, units, airframe.eulerAngles.y, Mathf.Abs(groundSpeed));
                ink.ShowPage();
            }
        }
    }

    // Parks the surface between taxi runs; rebuilding it costs a GameObject, a material and a render texture each time.
    internal void Idle()
    {
        if (!Live && fade01 <= 0.001f) return;
        if (Live)
        {
            Live = false;
            video.Idle();
        }
        fade01 = Mathf.MoveTowards(fade01, 0f, Time.unscaledDeltaTime / FadeOutSeconds);
        float eased = AircraftUiEase.EaseOutCubic(fade01);
        if (eased <= 0.01f)
        {
            if (face != null) face.enabled = false;
            if (overlayRoot != null && overlayRoot.activeSelf) overlayRoot.SetActive(false);
            hasFrame = false;
            return;
        }
        if (glass != null)
            glass.SetColor(ShaderIds.EmissionColor, Color.white * eased);
        if (overlayGroup != null)
            overlayGroup.alpha = eased;
    }

    internal void Release()
    {
        if (overlayRoot != null) Object.Destroy(overlayRoot);
        if (face != null)
        {
            face.enabled = false;
            Object.Destroy(face.gameObject);
        }
        if (glass != null) Object.Destroy(glass);
        video.Release();
    }
}
