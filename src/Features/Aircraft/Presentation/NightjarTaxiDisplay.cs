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
    private static readonly string[] HeadingStrings = BuildHeadingStrings();
    private static readonly string[] SpeedStrings = BuildSpeedStrings();
    private const string ModeLabel = "EO NOSE CAM";
    private const string GearLabel = "GEAR DN";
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
    private readonly ScanlineSweepOverlay scanlines;
    private readonly TextMeshProUGUI headingLabel;
    private readonly TextMeshProUGUI speedLabel;
    private float fade01;
    private bool hasFrame;
    private int lastHeading = -1;
    private int lastSpeed = -1;

    internal bool Live { get; private set; }

    private static string[] BuildHeadingStrings()
    {
        var arr = new string[361];
        for (int i = 0; i <= 360; i++)
            arr[i] = "HDG " + i.ToString("000");
        return arr;
    }

    private static string[] BuildSpeedStrings()
    {
        var arr = new string[61];
        for (int i = 0; i <= 60; i++)
            arr[i] = "GS " + i.ToString() + " M/S";
        return arr;
    }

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
            RectTransform root = NightjarScreenGeometry.MountCanvas(
                map, deck, "NightjarTaxiOverlay", 512f, 320f, 0.0014f, out overlayGroup, sortingOrder: 14);
            if (root != null)
            {
                overlayRoot = root.gameObject;
                overlayGroup.alpha = 0f;
                overlayRoot.SetActive(false);

                CockpitThemeSpec spec = CockpitThemeCatalog.Get(CockpitThemePreset.NightjarStealth);
                CockpitThemePalette pal = CockpitThemePalette.Resolve(in spec);

                CornerBracketsGraphic brackets = CornerBracketsGraphic.Create(root, "TaxiBrackets", 20f, 2f, pal.Primary.WithAlpha(0.85f));
                AvLay.Fill(brackets.rectTransform, 10f);

                // Minimal center steering reticle (4 crisp ticks, zero textures).
                Image tickL = AvLay.Solid(root, "ReticleL", pal.Primary.WithAlpha(0.75f));
                AvLay.Place(tickL.rectTransform, 256f - 28f, 160f - 1f, 18f, 2f);
                Image tickR = AvLay.Solid(root, "ReticleR", pal.Primary.WithAlpha(0.75f));
                AvLay.Place(tickR.rectTransform, 256f + 10f, 160f - 1f, 18f, 2f);
                Image tickU = AvLay.Solid(root, "ReticleU", pal.Primary.WithAlpha(0.75f));
                AvLay.Place(tickU.rectTransform, 256f - 1f, 160f - 22f, 2f, 14f);
                Image tickD = AvLay.Solid(root, "ReticleD", pal.Primary.WithAlpha(0.75f));
                AvLay.Place(tickD.rectTransform, 256f - 1f, 160f + 8f, 2f, 14f);

                // Top & bottom compact EO telemetry strips.
                TextMeshProUGUI mode = AircraftCockpitUiKit.MakeLabel(
                    root, "EoMode", AvTextRole.Micro, ModeLabel, pal.Primary, TextAlignmentOptions.MidlineLeft);
                AvLay.Place(mode.rectTransform, 22f, 12f, 160f, 20f);

                headingLabel = AircraftCockpitUiKit.MakeLabel(
                    root, "EoHdg", AvTextRole.DataSmall, HeadingStrings[360], pal.Ink, TextAlignmentOptions.MidlineRight);
                AvLay.Place(headingLabel.rectTransform, 512f - 160f, 12f, 138f, 20f);

                TextMeshProUGUI gear = AircraftCockpitUiKit.MakeLabel(
                    root, "EoGear", AvTextRole.Micro, GearLabel, pal.Ready, TextAlignmentOptions.MidlineLeft);
                AvLay.Place(gear.rectTransform, 22f, 320f - 32f, 120f, 20f);

                speedLabel = AircraftCockpitUiKit.MakeLabel(
                    root, "EoSpeed", AvTextRole.DataSmall, SpeedStrings[0], pal.Ink, TextAlignmentOptions.MidlineRight);
                AvLay.Place(speedLabel.rectTransform, 512f - 160f, 320f - 32f, 138f, 20f);

                scanlines = ScanlineSweepOverlay.Create(root, "TaxiScanlines", 320f, 3.8f, spec.ScanlineAlpha * 0.9f, pal.Primary);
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
            if (scanlines != null) scanlines.Step(dt);

            Vector3 fwd = airframe.forward;
            int hdg = (360 + Mathf.RoundToInt(Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg)) % 360;
            if (hdg == 0) hdg = 360;
            if (hdg != lastHeading && headingLabel != null)
            {
                lastHeading = hdg;
                AvText.Set(headingLabel, HeadingStrings[hdg]);
            }

            int spd = Mathf.Clamp(Mathf.RoundToInt(Mathf.Abs(groundSpeed)), 0, 60);
            if (spd != lastSpeed && speedLabel != null)
            {
                lastSpeed = spd;
                AvText.Set(speedLabel, SpeedStrings[spd]);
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
