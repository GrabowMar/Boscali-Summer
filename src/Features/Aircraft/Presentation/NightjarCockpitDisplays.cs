using System.Globalization;
using System.IO;
using System;
using UnityEngine.Rendering;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using TMPro;
using UnityEngine.UI;
using static BoscaliSummer.Features.Airframes.Presentation.NightjarCockpitDisplays;
using static BoscaliSummer.Features.Airframes.Presentation.NightjarInstrumentInk;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Both repeaters are part of the pilot's instrument panel. Their pixels and
// flight history belong to the occupied aircraft and follow its screen power.
internal sealed class NightjarCockpitDisplays : MonoBehaviour
{
    private const int Size = 512;
    private const int ProfileHeight = 320;
    private const int ClockWidth = 160, ClockHeight = 48;
    private const int HistorySeconds = 60;
    internal const int DigitWidth = 64;
    internal const int DigitHeight = 96;
    internal const string Digits = "0123456789.+-";
    private static readonly Color32 White = new Color32(231, 242, 239, 255);
    private static readonly Color32 Cyan = new Color32(116, 225, 217, 255);
    private static readonly Color32 Amber = new Color32(255, 182, 99, 255);
    private static readonly Color ClockLedTint = new Color(.82f, .08f, .04f);

    internal float AltitudeMetres { get; private set; }
    internal float RadarAltitudeMetres { get; private set; }
    internal float Mach { get; private set; }
    internal float VerticalSpeed { get; private set; }
    internal float ReserveSeconds { get; private set; }
    internal bool PackFitted { get; private set; }
    internal bool PackBurning { get; private set; }
    internal bool Powered { get; private set; }
    internal float DisplayBrightness { get; private set; }
    internal int LeftRpmPercent { get; private set; }
    internal int RightRpmPercent { get; private set; }
    internal int FuelPercent { get; private set; }
    internal int SamplesRendered { get; private set; }
    internal BootFrameState BootState => boot != null ? boot.CurrentState : default;
    internal bool BootOperational => boot == null || boot.IsOperational;

    private Aircraft aircraft;
    private NightjarCloakSkin cloak;
    private AircraftBootSequence boot;
    private GameObject bootCanvasRoot;
    private GameObject portOverlayRoot;
    private GameObject starOverlayRoot;
    private CanvasGroup portOverlayGroup;
    private CanvasGroup starOverlayGroup;
    private ScanlineSweepOverlay portScanlines;
    private ScanlineSweepOverlay starScanlines;
    private AnimatedBarGauge heatBar;
    private AnimatedBarGauge cloakBar;
    private AnimatedBarGauge reserveRibbon;
    private TextMeshProUGUI cloakStatusLabel;
    private EmiGlitchOverlay portGlitch;
    private EmiGlitchOverlay starGlitch;
    private AlertPulseDriver apogeePulse;
    private float lastHealth01 = 1f;
    private float cachedHealth01 = 1f;
    private float pendingFaultSeverity;
    private bool wasBootOperational;
    private float lastBootGain = -1f;
    private int shownBootLampHash = -1;
    private int shownGenState = -1;
    private float shownGenBrightness = -1f;
    private int lastCloakBadge = -1;
    private Texture2D profile, drive;
    private Material profileGlass, driveGlass, generatorLens, faceplateMaterial;
    private Texture2D clock;
    private Material clockGlass;
    private Color32[] clockPixels;
    private int shownMinute = -1;
    private readonly Light[] panelFloods = new Light[2];
    private readonly Light[] windowSpill = new Light[2];
    private readonly Light[] consoleFills = new Light[2];
    private Light footwellBounce;
    private readonly Texture2D[] dialFaces = new Texture2D[3];
    private readonly bool[] ownsDialFaces = new bool[3];
    private readonly Material[] dialFinishes = new Material[3];
    private NightjarStandbyHorizon standby;
    private readonly MeshRenderer[] lamps = new MeshRenderer[3];
    private MaterialPropertyBlock lampColors;
    private int shownLamps = -1;
    private Color32[] profileFace, driveFaces, glyphs;
    private readonly Color32[] profilePixels = new Color32[Size * ProfileHeight];
    private readonly Color32[] drivePixels = new Color32[Size * Size];
    private readonly float[] history = new float[HistorySeconds + 1];
    private int newest, historyCount, shownState = -1, shownSeconds = -1, shownBars = -1;
    private int shownLeftRpm = -2, shownRightRpm = -2, shownFuel = -1;
    private int lastSecond;
    private float nextSample;

    internal static void Bind(Aircraft aircraft, MeshRenderer[] screens, MeshRenderer mainDisplay = null, MeshRenderer mainFlightDisplay = null)
    {
        if (GameManager.IsHeadless || screens == null || screens.Length < 2 ||
            screens[0] == null || screens[1] == null) return;
        GameObject owner = screens[0].gameObject;
        if (owner.TryGetComponent(out NightjarCockpitDisplays existing)) return;
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null) return;
        var display = owner.AddComponent<NightjarCockpitDisplays>();
        try
        {
            display.aircraft = aircraft;
            display.cloak = aircraft != null ? aircraft.GetComponent<NightjarCloakSkin>() : null;
            display.profileFace = ReadPlate("profile", Size, ProfileHeight);
            display.driveFaces = ReadPlate("drive", Size, Size * 4);
            display.glyphs = ReadPlate("glyphs", Digits.Length * DigitWidth, DigitHeight);
            FitGlass(screens[0], lit, "Flight path", out display.profile, out display.profileGlass, ProfileHeight);
            FitGlass(screens[1], lit, "Apogee", out display.drive, out display.driveGlass);
            Transform deck = screens[0].transform.parent;
            display.FitDial(deck, lit, 0, "DialVsiFace", "dial-vsi");
            display.FitDial(deck, lit, 1, "DialReserveFace", "dial-reserve");
            display.FitDial(deck, lit, 2, "DialBusFace", "dial-bus");
            Transform collar = deck.Find("CollarDisplay");
            if (collar != null && collar.TryGetComponent(out MeshRenderer attitudeFace))
                display.standby = new NightjarStandbyHorizon(attitudeFace, lit, display.glyphs);
            Transform chrono = deck.Find("ChronoDisplay");
            if (chrono != null && chrono.TryGetComponent(out MeshRenderer clockFace))
            {
                FitGlass(clockFace, lit, "Mission clock", out display.clock, out display.clockGlass, ClockHeight, ClockWidth);
                display.clockPixels = new Color32[ClockWidth * ClockHeight];
            }
            string[] names = { "AnnunBus", "AnnunPack", "AnnunBurn" };
            for (int i = 0; i < names.Length; i++)
            {
                Transform lens = deck.Find(names[i]);
                if (lens != null) lens.TryGetComponent(out display.lamps[i]);
            }
            Transform gen = deck.Find("CautionGen");
            if (gen != null && gen.TryGetComponent(out MeshRenderer genFace))
            {
                display.generatorLens = genFace.material;
                display.generatorLens.EnableKeyword("_EMISSION");
            }
            foreach (MeshRenderer mr in deck.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (mr.sharedMaterial != null && mr.sharedMaterial.name == "Nightjar cockpit Engraved faceplate")
                {
                    display.faceplateMaterial = mr.sharedMaterial;
                    break;
                }
            }
            display.lampColors = new MaterialPropertyBlock();
            display.FitPanelFloods(deck);
            if (!Application.isBatchMode)
                display.MountAvionicsOverlays(deck, screens[0], screens[1], mainDisplay, mainFlightDisplay);
            display.Sample();
        }
        catch
        {
            display.enabled = false;
            Destroy(display);
            throw;
        }
    }

    private void MountAvionicsOverlays(
        Transform deck,
        MeshRenderer portFace,
        MeshRenderer starFace,
        MeshRenderer mainDisplay,
        MeshRenderer mainFlightDisplay)
    {
        CockpitThemeSpec spec = CockpitThemeCatalog.Get(CockpitThemePreset.NightjarStealth);
        CockpitThemePalette pal = CockpitThemePalette.Resolve(in spec);

        // 1. Mercator-grade XF-72 Nightjar cranked-delta animated boot sequence on PortDisplay.
        RectTransform bootRt = NightjarScreenGeometry.MountCanvas(
            portFace, deck, "NightjarBootCanvas", 512f, 320f, 0.0018f, out CanvasGroup _, sortingOrder: 16);
        if (bootRt != null)
        {
            bootCanvasRoot = bootRt.gameObject;
            boot = AircraftBootSequence.AttachToCanvas(bootRt, AircraftId.Nightjar);
            if (boot != null)
            {
                boot.ReleaseDisplayBlocksOnOperational = true;
                if (mainDisplay != null && mainFlightDisplay != null)
                    boot.BindEmissiveRenderers(new Renderer[] { mainDisplay, mainFlightDisplay }, null, null);
                else if (mainDisplay != null)
                    boot.BindEmissiveRenderers(new Renderer[] { mainDisplay }, null, null);

                if (aircraft != null && aircraft.Ignition && aircraft.speed > 20f)
                    boot.SkipToOperational();
                else if (aircraft != null && aircraft.Ignition)
                    boot.TriggerBoot();
            }
        }

        // 2. Live 60 FPS animated overlay on PortDisplay (scanline sweep + thermal envelope + hex cloak status).
        RectTransform portRt = NightjarScreenGeometry.MountCanvas(
            portFace, deck, "NightjarPortOverlay", 512f, 320f, 0.0011f, out portOverlayGroup, sortingOrder: 12);
        if (portRt != null)
        {
            portOverlayRoot = portRt.gameObject;
            CornerBracketsGraphic br = CornerBracketsGraphic.Create(portRt, "PortBrackets", 14f, 1.5f, pal.Primary.WithAlpha(0.65f));
            AvLay.Fill(br.rectTransform, 4f);

            heatBar = AnimatedBarGauge.Create(portRt, "ThermalEnvelope", in pal, thrustRibbon: true, vertical: false);
            heatBar.WarningStart01 = 0.72f;
            heatBar.DangerStart01 = 0.90f;
            heatBar.ShowPeakMarker = true;
            AvLay.Place(heatBar.rectTransform, 14f, 7f, 224f, 6f);

            cloakStatusLabel = AircraftCockpitUiKit.MakeLabel(
                portRt, "CloakTag", AvTextRole.Micro, "CAMO STBY", pal.Dim, TextAlignmentOptions.MidlineRight);
            AvLay.Place(cloakStatusLabel.rectTransform, 344f, 2f, 102f, 16f);

            cloakBar = AnimatedBarGauge.Create(portRt, "CloakBar", in pal, thrustRibbon: false, vertical: false);
            cloakBar.Segments = 8;
            cloakBar.SegmentGap = 1.5f;
            cloakBar.ShowPeakMarker = false;
            cloakBar.FillColor = pal.Info;
            AvLay.Place(cloakBar.rectTransform, 450f, 6f, 48f, 8f);

            portScanlines = ScanlineSweepOverlay.Create(portRt, "PortScan", 320f, spec.ScanlinePeriod, spec.ScanlineAlpha * 0.7f, pal.Primary);
            portGlitch = EmiGlitchOverlay.Create(portRt, "PortGlitch", in pal);
        }

        // 3. Live 60 FPS animated overlay on StarboardDisplay (scanline sweep + Apogee breathing glow + smooth reserve ribbon).
        RectTransform starRt = NightjarScreenGeometry.MountCanvas(
            starFace, deck, "NightjarStarOverlay", 512f, 512f, 0.0011f, out starOverlayGroup, sortingOrder: 12);
        if (starRt != null)
        {
            starOverlayRoot = starRt.gameObject;
            CornerBracketsGraphic br = CornerBracketsGraphic.Create(starRt, "StarBrackets", 16f, 1.5f, pal.Primary.WithAlpha(0.65f));
            AvLay.Fill(br.rectTransform, 5f);

            Image burnGlow = AvLay.Solid(starRt, "ApogeeBurnHalo", pal.Caution.WithAlpha(0f));
            AvLay.Place(burnGlow.rectTransform, 18f, 360f, 476f, 134f);
            apogeePulse = new AlertPulseDriver(null, burnGlow, in pal);

            reserveRibbon = AnimatedBarGauge.Create(starRt, "ReserveRibbon", in pal, thrustRibbon: true, vertical: false);
            reserveRibbon.WarningStart01 = 1.1f;
            reserveRibbon.DangerStart01 = 1.1f;
            reserveRibbon.FillColor = pal.Info;
            reserveRibbon.ShowPeakMarker = false;
            AvLay.Place(reserveRibbon.rectTransform, 92f, 484f, 396f, 5f);

            starScanlines = ScanlineSweepOverlay.Create(starRt, "StarScan", 512f, spec.ScanlinePeriod * 1.12f, spec.ScanlineAlpha * 0.7f, pal.Primary);
            starGlitch = EmiGlitchOverlay.Create(starRt, "StarGlitch", in pal);
        }
    }

    internal static Color32[] ReadPlate(string name, int width, int height)
    {
        Texture2D image = LoadFace(name, width, height, false);
        try { return image.GetPixels32(); }
        finally { Destroy(image); }
    }

    private static Texture2D LoadFace(string name, int width, int height, bool mipmaps)
    {
        string key = "BoscaliSummer.Nightjar.nightjar-screen-" + name + ".png";
        byte[] data = AssetStore.Bytes(key, 1024 * 1024);
        var image = new Texture2D(2, 2, TextureFormat.RGBA32, mipmaps, false)
        {
            name = "Nightjar " + name, wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear, anisoLevel = 4,
        };
        if (data != null && image.LoadImage(data, mipmaps) && image.width == width && image.height == height)
            return image;
        Destroy(image);
        throw new InvalidDataException("Invalid Nightjar cockpit artwork: " + name);
    }

    private void FitDial(Transform deck, Shader lit, int index, string part, string art)
    {
        Transform face = deck.Find(part);
        if (face == null || !face.TryGetComponent(out MeshRenderer renderer)) return;
        Texture2D texture = NightjarCoating.LoadFromBundle("nightjar-screen-" + art);
        bool owned = false;
        if (texture != null)
        {
            texture.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            texture.name = "Nightjar " + art;
        }
        else
        {
            texture = LoadFace(art, 512, 512, true);
            owned = true;
        }
        dialFaces[index] = texture;
        ownsDialFaces[index] = owned;
        var mat = dialFinishes[index] = new Material(lit) { name = "Nightjar printed " + art, mainTexture = texture };
        mat.SetColor(ShaderIds.BaseColor, new Color(.86f, .86f, .82f));
        mat.SetFloat(ShaderIds.Metallic, 0f);
        mat.SetFloat(ShaderIds.Smoothness, .14f);
        mat.SetTexture(ShaderIds.EmissionMap, texture);
        mat.SetColor(ShaderIds.EmissionColor, new Color(.22f, .22f, .16f));
        mat.EnableKeyword("_EMISSION");
        renderer.sharedMaterial = mat;
    }

    private void FitPanelFloods(Transform deck)
    {
        // Fixtures sit between the pilot and the coaming. Limit their reach
        // to the physical control faces when the pilot is in this cockpit.
        for (int i = 0; i < panelFloods.Length; i++)
        {
            var location = new Vector3(i == 0 ? -.18f : .18f, .06f, .22f);
            panelFloods[i] = InteriorLight(deck, "Nightjar panel flood", location, 1.85f, new Color(1f, .78f, .60f));
            var fillLocation = new Vector3(i == 0 ? -.18f : .18f, -.02f, -.02f);
            consoleFills[i] = InteriorLight(deck, "Nightjar console fill", fillLocation, 1.75f, new Color(.65f, .90f, 1f));

            // The cockpit is drawn with its own camera. Approximate the diffuse
            // skylight entering each real pane just inside the retaining rail.
            Transform pane = deck.Find(i == 0 ? "PortGlazing" : "StarboardGlazing");
            Vector3 center = pane.GetComponent<MeshFilter>().sharedMesh.bounds.center;
            Vector3 inside = Vector3.Lerp(center, new Vector3(0f, -.10f, .08f), .62f);
            windowSpill[i] = InteriorLight(deck, "Nightjar window light", inside, 1.75f, new Color(.86f, .92f, 1f));
        }
        footwellBounce = InteriorLight(deck, "Nightjar footwell bounce", new Vector3(0f, -.18f, .14f), 1.65f, new Color(.86f, .92f, 1f));
    }

    private Light InteriorLight(Transform deck, string name, Vector3 position, float range, Color color)
    {
        var mount = new GameObject(name) { layer = gameObject.layer };
        mount.transform.SetParent(deck, false);
        mount.transform.localPosition = position;
        var light = mount.AddComponent<Light>();
        light.type = LightType.Point;
        light.range = range;
        light.color = color;
        light.shadows = LightShadows.None;
        light.cullingMask = 1 << gameObject.layer;
        light.enabled = false;
        return light;
    }

    private float bootGain = 1f;

    private void PanelLighting(bool online)
    {
        LevelInfo level = LevelInfo.i;
        if (clock != null && online && level != null) PlotClock(level.NetworktimeOfDay);
        float ambient = level != null ? level.GetAmbientLight() : 1f;
        float daylight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.014f, .20f, ambient));
        float brightness = online ? Mathf.Lerp(.20f, 1f, daylight) : 0f;
        if (!Mathf.Approximately(brightness, DisplayBrightness) || !Mathf.Approximately(bootGain, lastBootGain) || SamplesRendered == 0)
        {
            DisplayBrightness = brightness;
            lastBootGain = bootGain;
            shownLamps = -1;
            shownGenState = -1;
            Color ink = Color.white * (brightness * bootGain);
            profileGlass.SetColor(ShaderIds.EmissionColor, ink);
            driveGlass.SetColor(ShaderIds.EmissionColor, ink);
            if (clockGlass != null) clockGlass.SetColor(ShaderIds.EmissionColor, ClockLedTint * (2.4f * brightness * bootGain));
            standby?.SetBrightness(ink);
            if (faceplateMaterial != null && faceplateMaterial.HasProperty(ShaderIds.EmissionColor))
                faceplateMaterial.SetColor(ShaderIds.EmissionColor, Color.white * (online ? Mathf.Lerp(.45f, .12f, daylight) * bootGain : 0f));
        }
        foreach (Light flood in panelFloods)
        {
            flood.intensity = .14f * (1f - daylight);
            flood.enabled = online && daylight < .99f;
        }
        foreach (Light fill in consoleFills)
        {
            if (fill == null) continue;
            fill.intensity = .09f * (1f - daylight);
            fill.enabled = online && daylight < .99f;
        }
        foreach (Light spill in windowSpill)
        {
            spill.intensity = .12f * Mathf.Clamp01((ambient - .014f) / .285f);
            spill.enabled = spill.intensity > .001f;
        }
        if (footwellBounce != null)
        {
            footwellBounce.intensity = .07f * Mathf.Clamp01((ambient - .014f) / .285f);
            footwellBounce.enabled = footwellBounce.intensity > .001f;
        }
    }

    internal static void FitGlass(MeshRenderer face, Shader shader, string title, out Texture2D texture, out Material glass, int height = Size, int width = Size)
    {
        texture = new Texture2D(width, height, TextureFormat.RGBA32, true, false)
        {
            name = "Nightjar " + title, wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear, anisoLevel = 4, mipMapBias = -.35f,
        };
        glass = new Material(shader) { name = title + " instrument glass" };
        glass.SetColor(ShaderIds.BaseColor, new Color(.015f, .022f, .025f));
        glass.SetFloat(ShaderIds.Smoothness, .14f);
        glass.SetFloat(ShaderIds.SpecularHighlights, 0f);
        glass.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
        glass.SetTexture(ShaderIds.EmissionMap, texture);
        glass.SetColor(ShaderIds.EmissionColor, Color.white);
        glass.EnableKeyword("_EMISSION");
        face.sharedMaterial = glass;
        face.shadowCastingMode = ShadowCastingMode.Off;
        face.receiveShadows = false;
    }

    private void OnEnable()
    {
        nextSample = 0f;
    }

    private void LateUpdate()
    {
        if (drive == null) return;
        float dt = Time.unscaledDeltaTime;
        bool online = aircraft != null && aircraft.rb != null && aircraft.Ignition && !aircraft.disabled;

        // Tick Mercator-grade XF-72 Nightjar boot sequence (zero alloc, early-outs once settled Operational).
        if (boot != null)
        {
            float fault = pendingFaultSeverity;
            pendingFaultSeverity = 0f;
            var tel = new BootTelemetry(
                powered: online,
                damaged: aircraft != null && aircraft.disabled,
                health01: cachedHealth01,
                faultSeverity01: fault,
                reducedMotion: AvMotion.ReducedMotion);
            boot.Tick(dt, in tel);
            BootFrameState bs = boot.CurrentState;
            bootGain = bs.IsDark ? 0f : (bs.IsOperational ? 1f : Mathf.Clamp01(bs.EmissionGain));
            if (bootCanvasRoot != null)
            {
                bool showBoot = !bs.IsDark && !bs.IsOperational;
                if (bootCanvasRoot.activeSelf != showBoot) bootCanvasRoot.SetActive(showBoot);
            }
            if (!bs.IsOperational)
            {
                wasBootOperational = false;
                UpdateBootLampWave(in bs);
            }
            else if (!wasBootOperational)
            {
                wasBootOperational = true;
                UpdateLamps(online ? (1 | (PackFitted ? 2 : 0) | (PackBurning ? 4 : 0)) : 0);
            }
        }
        else
        {
            bootGain = online ? 1f : 0f;
        }

        if (Time.unscaledTime >= nextSample) Sample();
        if (aircraft != null)
        {
            standby?.Tick(aircraft, Powered);
        }

        StepAvionicsOverlays(dt, online);
    }

    private void StepAvionicsOverlays(float dt, bool online)
    {
        bool showLive = online && (boot == null || boot.IsOperational);
        float alpha = showLive ? Mathf.Clamp01(DisplayBrightness + 0.25f) : 0f;

        if (portOverlayRoot != null)
        {
            if (portOverlayRoot.activeSelf != showLive) portOverlayRoot.SetActive(showLive);
            if (showLive)
            {
                portOverlayGroup.alpha = alpha;
                if (portScanlines != null) portScanlines.Step(dt);
                if (portGlitch != null) portGlitch.Step(dt);
                if (heatBar != null && aircraft != null)
                {
                    float thermal01 = Mathf.Clamp01(Mathf.InverseLerp(
                        0.65f * NightjarTemplate.UnboostedTopSpeed,
                        NightjarTemplate.UnboostedTopSpeed,
                        aircraft.speed));
                    heatBar.Step(thermal01, dt);
                }
                if (cloakBar != null)
                {
                    float cloak01 = cloak != null ? cloak.CloakProgress : 0f;
                    cloakBar.Step(cloak01, dt);
                    int badge = cloak == null ? 0 : (cloak.IsEngaged ? (cloak01 > 0.98f ? 2 : 1) : (cloak01 > 0.02f ? 3 : 0));
                    if (badge != lastCloakBadge && cloakStatusLabel != null)
                    {
                        lastCloakBadge = badge;
                        AvText.Set(cloakStatusLabel, badge switch
                        {
                            2 => "CAMO LOCK",
                            1 => "HEX FLIP",
                            3 => "HEX STBY",
                            _ => "CAMO STBY"
                        });
                    }
                }
            }
        }

        if (starOverlayRoot != null)
        {
            if (starOverlayRoot.activeSelf != showLive) starOverlayRoot.SetActive(showLive);
            if (showLive)
            {
                starOverlayGroup.alpha = alpha;
                if (starScanlines != null) starScanlines.Step(dt);
                if (starGlitch != null) starGlitch.Step(dt);
                if (reserveRibbon != null)
                {
                    float charge01 = PackFitted ? Mathf.Clamp01(ReserveSeconds / NightjarRocket.Endurance) : 0f;
                    reserveRibbon.Step(charge01, dt);
                }
                if (apogeePulse != null)
                {
                    apogeePulse.SetSeverity(PackBurning ? AlertSeverity.Caution : AlertSeverity.Nominal);
                    apogeePulse.Step(dt);
                }
            }
        }
    }

    private void UpdateBootLampWave(in BootFrameState bs)
    {
        int hash = (bs.LedLitCount * 31) ^ Mathf.RoundToInt(bs.LedWavePhase * 12f) ^ ((int)bs.Phase * 257);
        if (hash == shownBootLampHash) return;
        shownBootLampHash = hash;
        shownLamps = -1;
        for (int i = 0; i < lamps.Length; i++)
        {
            MeshRenderer lens = lamps[i];
            if (lens == null) continue;
            bool lit = !bs.IsDark && i < Math.Max(1, bs.LedLitCount / 3 + 1);
            float wave = 0.5f + 0.5f * Mathf.Sin(bs.LedWavePhase * 6.28318f - i * 1.1f);
            float gain = lit ? Mathf.Clamp01(bs.EmissionGain) * (0.45f + 0.55f * wave) : 0f;
            Color tint = i == 2 ? (Color)Amber : i == 1 ? (Color)Cyan : (Color)White;
            lampColors.Clear();
            lampColors.SetColor(ShaderIds.BaseColor, tint * (lit ? .35f : .07f));
            lampColors.SetColor(ShaderIds.EmissionColor, lit ? tint * Mathf.Lerp(.15f, .9f, gain) : Color.black);
            lens.SetPropertyBlock(lampColors);
        }
    }

    private void Sample()
    {
        nextSample = Time.unscaledTime + .25f;
        bool online = aircraft != null && aircraft.rb != null && aircraft.Ignition && !aircraft.disabled;
        PanelLighting(online);
        if (!online)
        {
            if (Powered || SamplesRendered == 0)
            {
                historyCount = 0;
            }
            Powered = false;
            UpdateLamps(0);
            UpdateGeneratorLens(false);
            return;
        }
        AltitudeMetres = aircraft.GlobalPosition().y;
        RadarAltitudeMetres = Mathf.Max(0f, aircraft.radarAlt);
        float soundSpeed = LevelInfo.GetSpeedOfSound(AltitudeMetres);
        Mach = soundSpeed > .01f ? aircraft.speed / soundSpeed : 0f;
        VerticalSpeed = aircraft.rb.linearVelocity.y;
        PackFitted = NightjarBooster.IsFitted(aircraft);
        NightjarRocket rocket = PackFitted ? MountedPack() : null;
        ReserveSeconds = rocket != null ? rocket.SecondsRemaining : 0f;
        PackBurning = rocket != null && rocket.Burning;
        ReadEngines();
        if (!aircraft.disabled)
        {
            int total = 0, detached = 0;
            var parts = aircraft.GetAllParts();
            for (int i = 0; i < parts.Count; i++)
            {
                UnitPart p = parts[i];
                if (p == null) continue;
                total++;
                if (p.IsDetached()) detached++;
            }
            if (total > 0)
            {
                cachedHealth01 = Mathf.Clamp01(1f - detached / (float)total);
                if (cachedHealth01 + 0.02f < lastHealth01)
                {
                    float sev = Mathf.Clamp01((lastHealth01 - cachedHealth01) * 4f + 0.35f);
                    pendingFaultSeverity = Mathf.Max(pendingFaultSeverity, sev);
                    if (portGlitch != null) portGlitch.TriggerGlitch(sev, 0.42f);
                    if (starGlitch != null) starGlitch.TriggerGlitch(sev, 0.42f);
                }
                lastHealth01 = cachedHealth01;
            }
        }
        int runningRpm = Mathf.Max(LeftRpmPercent, RightRpmPercent);
        UpdateGeneratorLens(runningRpm >= 0 && runningRpm < 8);
        FuelPercent = Mathf.RoundToInt(100f * AircraftReadout.Fuel(aircraft));
        if (!Powered)
        {
            shownState = -1;
        }
        Powered = true;
        if (boot == null || boot.IsOperational)
            UpdateLamps(1 | (PackFitted ? 2 : 0) | (PackBurning ? 4 : 0));
        PlotProfile();
        PlotDrive();
        SamplesRendered++;
    }

    private void ReadEngines()
    {
        LeftRpmPercent = RightRpmPercent = -1;
        foreach (IEngine engine in aircraft.engineStates)
        {
            if (engine == null || engine.transform == null) continue;
            float x = aircraft.transform.InverseTransformPoint(engine.transform.position).x;
            int percent = Mathf.RoundToInt(100f * Mathf.Clamp01(engine.GetRPMRatio()));
            if (x < 0f) LeftRpmPercent = percent;
            else RightRpmPercent = percent;
        }
    }

    private NightjarRocket MountedPack()
    {
        // Flight separation moves the hardpoint outside the aircraft transform.
        // The station also follows loadout changes and ground rearming.
        foreach (WeaponStation station in aircraft.weaponStations)
            foreach (Weapon store in station.Weapons)
                if (store is NightjarRocket pack && pack != null && pack.IsAttached()) return pack;
        return null;
    }

    private void UpdateGeneratorLens(bool warning)
    {
        if (generatorLens == null) return;
        int state = warning ? 1 : 0;
        if (state == shownGenState && Mathf.Approximately(DisplayBrightness, shownGenBrightness)) return;
        shownGenState = state;
        shownGenBrightness = DisplayBrightness;
        generatorLens.SetColor(ShaderIds.EmissionColor, warning ? (Color)Amber * DisplayBrightness : Color.black);
    }

    private void UpdateLamps(int state)
    {
        if (state == shownLamps) return;
        shownLamps = state;
        for (int i = 0; i < lamps.Length; i++)
        {
            MeshRenderer lens = lamps[i];
            if (lens == null) continue;
            bool on = (state & (1 << i)) != 0;
            Color tint = i == 2 ? (Color)Amber : i == 1 ? (Color)Cyan : (Color)White;
            lens.GetPropertyBlock(lampColors);
            lampColors.SetColor(ShaderIds.BaseColor, tint * (on ? .40f : .07f));
            lampColors.SetColor(ShaderIds.EmissionColor, on ? tint * Mathf.Lerp(.18f, .9f, DisplayBrightness) : Color.black);
            lens.SetPropertyBlock(lampColors);
        }
    }

    // The overhead four-digit clock follows mission time, including jumps and midnight.
    private void PlotClock(float hours)
    {
        int minute = Mathf.FloorToInt(Mathf.Repeat(hours, 24f) * 60f) % 1440;
        if (minute == shownMinute) return;
        shownMinute = minute;
        Array.Clear(clockPixels, 0, clockPixels.Length);
        ClockDigit(10, minute / 600);
        ClockDigit(43, minute / 60 % 10);
        ClockDigit(92, minute % 60 / 10);
        ClockDigit(125, minute % 10);
        FillRect(clockPixels, 77, 14, 82, 19, White, ClockWidth);
        FillRect(clockPixels, 77, 28, 82, 33, White, ClockWidth);
        Upload(clock, clockPixels);
    }

    // Segments start at the top, then run clockwise, with the center bar last.
    private static readonly byte[] ClockSegments = { 0x3f, 0x06, 0x5b, 0x4f, 0x66, 0x6d, 0x7d, 0x07, 0x7f, 0x6f };

    private void ClockDigit(int x, int digit)
    {
        byte mask = ClockSegments[digit];
        void Segment(int bit, int left, int top, int right, int bottom)
        {
            if ((mask & bit) != 0) FillRect(clockPixels, x + left, top, x + right, bottom, White, ClockWidth);
        }
        Segment(1, 3, 3, 21, 7);
        Segment(2, 20, 8, 24, 21);
        Segment(4, 20, 26, 24, 39);
        Segment(8, 3, 40, 21, 44);
        Segment(16, 0, 26, 4, 39);
        Segment(32, 0, 8, 4, 21);
        Segment(64, 3, 22, 21, 25);
    }

    private void PlotProfile()
    {
        int second = Mathf.FloorToInt(Time.time);
        // The deck sleeps in orbit view. Retain the recent trace but leave real
        // gaps for unsampled seconds instead of joining unrelated readings.
        int elapsed = second - lastSecond;
        if (elapsed < 0 || elapsed > HistorySeconds) historyCount = 0;
        int advance = historyCount == 0 ? 1 : elapsed;
        for (int i = 0; i < advance; i++)
        {
            newest = (newest + 1) % history.Length;
            history[newest] = float.NaN;
            historyCount = Math.Min(historyCount + 1, history.Length);
        }
        lastSecond = second;
        history[newest] = VerticalSpeed;
        Array.Copy(profileFace, profilePixels, profilePixels.Length);
        // Keep metres at every altitude. The signed rate remains readable beyond
        // the adjacent analogue instrument's +/-100 m/s stops.
        var culture = CultureInfo.InvariantCulture;
        float rateNow = Mathf.Abs(VerticalSpeed) < 9.95f ? Mathf.Round(VerticalSpeed * 10f) * .1f : Mathf.Round(VerticalSpeed);
        string rateFormat = Mathf.Abs(rateNow) < 10f ? "+0.0;-0.0;0.0" : "+0;-0;0";
        ProfileValue(132, 28, Mach.ToString("0.00", culture), White);
        ProfileValue(380, 28, Mathf.RoundToInt(AltitudeMetres).ToString(culture), White);
        ProfileValue(132, 126, rateNow.ToString(rateFormat, culture), rateNow < 0 ? Amber : Green);
        ProfileValue(380, 126, Mathf.RoundToInt(RadarAltitudeMetres).ToString(culture), Cyan);

        // Finer ranges for approach, doubling above 25 m/s for the climb.
        float peak = 0f;
        for (int age = 0; age < historyCount; age++)
        {
            float value = Mathf.Abs(history[(newest - age + history.Length) % history.Length]);
            if (value > peak) peak = value;
        }
        int range = peak <= 5f ? 5 : peak <= 10f ? 10 : 25;
        while (range < peak && range < 6400) range *= 2;
        string scale = range.ToString(culture);
        int labelWidth = Mathf.Min(21, 94 / (scale.Length + 1));
        Number(profilePixels, glyphs, 10, 201, "+" + scale, labelWidth, Green, Size);
        Number(profilePixels, glyphs, 10, 278, "-" + scale, labelWidth, Amber, Size);
        int previousX = -1, previousY = 0;
        for (int age = historyCount - 1; age >= 0; age--)
        {
            int x = 488 - 6 * age;
            float rate = history[(newest - age + history.Length) % history.Length];
            if (float.IsNaN(rate)) { previousX = -1; continue; }
            int y = 256 - Mathf.RoundToInt(42f * Mathf.Clamp(rate / range, -1f, 1f));
            if (previousX >= 0)
                Line(profilePixels, previousX, previousY, x, y, rate < 0 ? Amber : Green, 6, Size);
            if (age == 0) FillRect(profilePixels, x - 5, y - 5, x + 5, y + 5, White, Size);
            previousX = x;
            previousY = y;
        }
        Upload(profile, profilePixels);
    }

    private void ProfileValue(int center, int top, string value, Color32 color)
    {
        int width = Mathf.Min(45, 224 / value.Length);
        Number(profilePixels, glyphs, center - value.Length * width / 2, top, value, width, color, Size);
    }

    private void PlotDrive()
    {
        int state = !PackFitted ? 0 : PackBurning ? 2 : ReserveSeconds <= 0f ? 3 : 1;
        int seconds = Mathf.CeilToInt(ReserveSeconds);
        int bars = Mathf.Clamp(Mathf.CeilToInt(20f * ReserveSeconds / NightjarRocket.Endurance), 0, 20);
        if (state == shownState && seconds == shownSeconds && bars == shownBars &&
            LeftRpmPercent == shownLeftRpm && RightRpmPercent == shownRightRpm && FuelPercent == shownFuel) return;
        shownState = state;
        shownSeconds = seconds;
        shownBars = bars;
        shownLeftRpm = LeftRpmPercent;
        shownRightRpm = RightRpmPercent;
        shownFuel = FuelPercent;
        Array.Copy(driveFaces, (3 - state) * Size * Size, drivePixels, 0, drivePixels.Length);
        Color32 color = PackBurning ? NightjarInstrumentInk.Amber : NightjarInstrumentInk.Green;
        Number(drivePixels, glyphs, 364, 373, PackFitted ? seconds.ToString("00", CultureInfo.InvariantCulture) : "--", 40, color, Size);
        PlotEngine(100, LeftRpmPercent);
        PlotEngine(412, RightRpmPercent);
        string fuel = FuelPercent.ToString(CultureInfo.InvariantCulture);
        Number(drivePixels, glyphs, 444 - 40 * fuel.Length, 245, fuel, 40, White, Size);
        if (FuelPercent > 0) FillRect(drivePixels, 145, 270, 144 + FuelPercent * 3 / 2, 286, Cyan, Size);
        for (int quarter = 1; quarter < 4; quarter++)
        {
            int x = 145 + 150 * quarter / 4;
            FillRect(drivePixels, x - 1, 270, x + 1, quarter == 2 ? 280 : 276, Black, Size);
        }
        for (int bar = 0; bar < bars; bar++)
        {
            int x = 96 + bar * 20;
            NightjarInstrumentInk.FillRect(drivePixels, x - 4, 454, x + 4, 476, color, Size);
        }
        Upload(drive, drivePixels);
    }

    private void PlotEngine(int x, int rpm)
    {
        string value = rpm < 0 ? "--" : rpm.ToString(CultureInfo.InvariantCulture);
        Number(drivePixels, glyphs, x - 8 - value.Length * 17, 179, value, 34, White, Size);
        if (rpm >= 0)
            Needle(drivePixels, x, 117, 60, -130f + 2.6f * rpm, Cyan, Size, 6);
    }

    internal static void Upload(Texture2D target, Color32[] pixels)
    {
        target.SetPixels32(pixels);
        // From the pilot eye the trilinear sampler normally reads below mip zero.
        target.Apply(true, false);
    }

    private void OnDestroy()
    {
        if (bootCanvasRoot != null) Destroy(bootCanvasRoot);
        if (portOverlayRoot != null) Destroy(portOverlayRoot);
        if (starOverlayRoot != null) Destroy(starOverlayRoot);
        foreach (Material mat in dialFinishes) if (mat != null) Destroy(mat);
        for (int i = 0; i < dialFaces.Length; i++)
            if (ownsDialFaces[i] && dialFaces[i] != null) Destroy(dialFaces[i]);
        foreach (Light flood in panelFloods) if (flood != null) Destroy(flood.gameObject);
        foreach (Light spill in windowSpill) if (spill != null) Destroy(spill.gameObject);
        foreach (Light fill in consoleFills) if (fill != null) Destroy(fill.gameObject);
        if (footwellBounce != null) Destroy(footwellBounce.gameObject);
        standby?.Release();
        Destroy(clockGlass);
        Destroy(clock);
        Destroy(profileGlass);
        Destroy(driveGlass);
        Destroy(generatorLens);
        Destroy(profile);
        Destroy(drive);
    }
}

// The cockpit plates use a pilot-facing coordinate system (256px for standby, 512px for main repeaters).
// Keep fine strokes and figure baselines consistent across all four instruments.
internal static class NightjarInstrumentInk
{
    internal static readonly Color32 White = new Color32(230, 238, 242, 255);
    internal static readonly Color32 Green = new Color32(64, 240, 136, 255);
    internal static readonly Color32 Amber = new Color32(255, 173, 72, 255);
    internal static readonly Color32 Black = new Color32(4, 7, 10, 255);

    internal static void Line(Color32[] page, int x0, int y0, int x1, int y1, Color32 ink, int weight = 1, int pageWidth = 256)
    {
        int height = page.Length / pageWidth, dx = Mathf.Abs(x1 - x0), dy = Mathf.Abs(y1 - y0);
        int sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx - dy;
        while (true)
        {
            // Stamp across the minor axis so upright needles stay as legible as horizontal ones.
            for (int j = 0; j < weight; j++)
            {
                int offset = j - weight / 2;
                int x = dx >= dy ? x0 : x0 + offset;
                int y = dx >= dy ? y0 + offset : y0;
                if ((uint)x < pageWidth && (uint)y < height) page[(height - 1 - y) * pageWidth + x] = ink;
            }
            if (x0 == x1 && y0 == y1) break;
            int step = 2 * err;
            if (step > -dy) { err -= dy; x0 += sx; }
            if (step < dx) { err += dx; y0 += sy; }
        }
    }

    internal static void FillRect(Color32[] page, int x0, int y0, int x1, int y1, Color32 ink, int pageWidth = 512)
    {
        int height = page.Length / pageWidth;
        int minX = Mathf.Clamp(x0, 0, pageWidth - 1), maxX = Mathf.Clamp(x1, 0, pageWidth - 1);
        int minY = Mathf.Clamp(y0, 0, height - 1), maxY = Mathf.Clamp(y1, 0, height - 1);
        for (int y = minY; y <= maxY; y++)
        {
            int row = (height - 1 - y) * pageWidth;
            for (int x = minX; x <= maxX; x++) page[row + x] = ink;
        }
    }

    internal static void Needle(Color32[] page, int cx, int cy, int radius, float degrees, Color32 ink, int pageWidth = 256, int weight = 2)
    {
        float angle = degrees * Mathf.Deg2Rad;
        Line(page, cx, cy, cx + Mathf.RoundToInt(radius * Mathf.Sin(angle)),
            cy - Mathf.RoundToInt(radius * Mathf.Cos(angle)), ink, weight, pageWidth);
        int hub = weight > 2 ? 3 : 2;
        Line(page, cx - hub, cy, cx + hub, cy, White, weight, pageWidth);
    }

    internal static void Number(Color32[] page, Color32[] glyphs, int x, int top, string value, int width, Color32 ink, int pageWidth = 256)
    {
        int atlasWidth = Digits.Length * DigitWidth, height = DigitHeight * width / DigitWidth;
        int pageHeight = page.Length / pageWidth;
        foreach (char character in value)
        {
            int cell = Digits.IndexOf(character);
            if (cell >= 0)
            {
                int cellX = cell * DigitWidth;
                for (int row = 0; row < height; row++)
                {
                    if ((uint)(top + row) >= pageHeight) continue;
                    int dest = (pageHeight - 1 - top - row) * pageWidth;
                    int sy0 = row * DigitHeight / height;
                    int sy1 = Mathf.Max(sy0 + 1, (row + 1) * DigitHeight / height);
                    for (int col = 0; col < width; col++)
                    {
                        if ((uint)(x + col) >= pageWidth) continue;
                        int sx0 = col * DigitWidth / width;
                        int sx1 = Mathf.Max(sx0 + 1, (col + 1) * DigitWidth / width);
                        int sum = 0, samples = 0;
                        for (int sy = sy0; sy < sy1 && sy < DigitHeight; sy++)
                        {
                            int srcRow = (DigitHeight - 1 - sy) * atlasWidth + cellX;
                            for (int sx = sx0; sx < sx1 && sx < DigitWidth; sx++)
                            {
                                sum += glyphs[srcRow + sx].a;
                                samples++;
                            }
                        }
                        if (samples > 0 && sum > 0)
                            page[dest + x + col] = Color32.Lerp(page[dest + x + col], ink, (sum / (float)samples) / 255f);
                    }
                }
            }
            x += width;
        }
    }
}

// This independent backup is powered separately from the native tactical render target.
internal sealed class NightjarStandbyHorizon
{
    private static readonly Color32 Sky = new Color32(40, 79, 134, 255);
    private static readonly Color32 Earth = new Color32(121, 80, 56, 255);
    private const int Width = 256;
    private const int Height = 192;
    private readonly Color32[] overlay, digits, pixels;
    private readonly Texture2D texture;
    private readonly Material glass;
    private float nextSample;
    private bool powered;
    private Vector3 previousUp = Vector3.zero;
    private int previousHeading = -1;

    internal NightjarStandbyHorizon(MeshRenderer face, Shader shader, Color32[] glyphs)
    {
        overlay = NightjarCockpitDisplays.ReadPlate("standby", Width, Height);
        pixels = new Color32[overlay.Length];
        digits = glyphs;
        NightjarCockpitDisplays.FitGlass(face, shader, "Standby attitude", out texture, out glass, Height, Width);
        glass.SetColor(ShaderIds.EmissionColor, Color.black);
    }

    internal void Tick(Aircraft aircraft, bool online)
    {
        if (online != powered)
        {
            powered = online;
            previousHeading = -1;
        }
        if (!online || Time.unscaledTime < nextSample) return;
        nextSample = Time.unscaledTime + 1f/12f;
        Transform pose = aircraft.transform;
        Vector3 up = pose.InverseTransformDirection(Vector3.up);
        Vector3 forward = pose.forward;
        int heading = (360 + Mathf.RoundToInt(Mathf.Atan2(forward.x, forward.z)*Mathf.Rad2Deg)) % 360;
        if (heading == previousHeading && (up-previousUp).sqrMagnitude < .000008f) return;
        previousHeading = heading;
        previousUp = up;
        Array.Copy(overlay, pixels, pixels.Length);
        float pitch = Mathf.Asin(Mathf.Clamp(up.z, -1f, 1f)) * Mathf.Rad2Deg;
        PaintAttitude(up, pitch);
        DrawBankPointer(up);
        // Keep pitch outside the bank pointer's sweep, including when the
        // horizon is off the glass. North matches the primary's 360.
        string degrees = Mathf.RoundToInt(pitch).ToString("+0;-0;0", CultureInfo.InvariantCulture);
        FillRect(pixels, 178, 145, 238, 170, Black, Width);
        Number(pixels, digits, 228 - degrees.Length * 16, 143, degrees, 16, White);
        FillRect(pixels, 229, 147, 235, 153, White, Width);
        FillRect(pixels, 231, 149, 233, 151, Black, Width);
        Number(pixels, digits, 98, -6, (heading == 0 ? 360 : heading).ToString("000", CultureInfo.InvariantCulture), 20, White);
        Upload(texture, pixels);
    }

    internal void SetBrightness(Color ink) => glass.SetColor(ShaderIds.EmissionColor, ink);

    private void DrawBankPointer(Vector3 up)
    {
        float norm = Mathf.Sqrt(up.x * up.x + up.y * up.y);
        if (norm < .01f) return;
        float x = up.x / norm, y = up.y / norm;
        const int middle = 101;
        int tipX = 128 + Mathf.RoundToInt(63f * x), tipY = middle - Mathf.RoundToInt(63f * y);
        int baseX = 128 + Mathf.RoundToInt(53f * x), baseY = middle - Mathf.RoundToInt(53f * y);
        int dx = Mathf.RoundToInt(6f * y), dy = Mathf.RoundToInt(6f * x);
        Line(pixels, tipX, tipY, baseX - dx, baseY - dy, White, 3);
        Line(pixels, tipX, tipY, baseX + dx, baseY + dy, White, 3);
        Line(pixels, baseX - dx, baseY - dy, baseX + dx, baseY + dy, White, 3);
    }

    private void PaintAttitude(Vector3 up, float pitch)
    {
        const int left = 15, right = 240, top = 23, bottom = 175, centerY = 101;
        const float focal = 142f;
        float bank = Mathf.Sqrt(up.x * up.x + up.y * up.y);
        float sin = bank > .01f ? up.x / bank : 0f, cos = bank > .01f ? up.y / bank : 1f;
        for (int y = top; y <= bottom; y++)
        {
            float vertical = (centerY-y)*up.y + focal*up.z;
            int idx = (Height-1-y)*256 + left;
            for (int x = left; x <= right; x++,idx++)
            {
                if (overlay[idx].a == 255) continue;
                float level = (x-128)*up.x + vertical;
                Color32 tint = Mathf.Abs(level) < 1.5f ? White : level > 0f ? Sky : Earth;
                // Project the local pitch through the same focal length as the
                // horizon. The clipped ladder stays clear of the bank scale.
                float across = Mathf.Abs((x-128)*cos - (centerY-y)*sin);
                float rise = (x-128)*sin + (centerY-y)*cos;
                if (across > 6f && across < 28f && Mathf.Abs(rise) < 47f && bank > .01f)
                {
                    float angle = pitch + Mathf.Atan(rise / focal) * Mathf.Rad2Deg;
                    int rung = Mathf.RoundToInt(angle * .2f);
                    bool major = rung % 2 == 0;
                    if (rung != 0 && Mathf.Abs(rung) <= 17 && (major || across < 17f) &&
                        Mathf.Abs(angle - rung * 5f) < (major ? .60f : .40f))
                        tint = White;
                }
                pixels[idx] = overlay[idx].a == 0 ? tint : Color32.Lerp(tint, overlay[idx], overlay[idx].a / 255f);
            }
        }
    }

    internal void Release()
    {
        UnityEngine.Object.Destroy(glass);
        UnityEngine.Object.Destroy(texture);
    }
}

// Computes exact pilot-facing world-space Canvas orientation directly from any display mesh's vertices and UVs
// (works identically for full [0..1] quads and remapped sub-rect quads like MainDisplay).
internal static class NightjarScreenGeometry
{
    internal static RectTransform MountCanvas(
        MeshRenderer face,
        Transform deck,
        string name,
        float pxWidth,
        float pxHeight,
        float offsetMeters,
        out CanvasGroup group,
        int sortingOrder = 12)
    {
        group = null;
        if (face == null || !face.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null) return null;
        Mesh mesh = filter.sharedMesh;
        Vector3[] verts = mesh.vertices;
        Vector2[] uv = mesh.uv;
        if (verts == null || verts.Length < 4 || uv == null || uv.Length != verts.Length) return null;

        float minU = uv[0].x, maxU = uv[0].x, minV = uv[0].y, maxV = uv[0].y;
        for (int i = 1; i < uv.Length; i++)
        {
            if (uv[i].x < minU) minU = uv[i].x;
            if (uv[i].x > maxU) maxU = uv[i].x;
            if (uv[i].y < minV) minV = uv[i].y;
            if (uv[i].y > maxV) maxV = uv[i].y;
        }
        Vector3 p00 = Nearest(verts, uv, new Vector2(minU, minV));
        Vector3 p10 = Nearest(verts, uv, new Vector2(maxU, minV));
        Vector3 p01 = Nearest(verts, uv, new Vector2(minU, maxV));

        Transform tf = face.transform;
        Vector3 rightWorld = tf.TransformVector(p10 - p00);
        Vector3 upWorld = tf.TransformVector(p01 - p00);
        float wMeters = rightWorld.magnitude;
        float hMeters = upWorld.magnitude;
        if (wMeters < 0.01f || hMeters < 0.01f) return null;

        Vector3 upDir = upWorld.normalized;
        Vector3 normal = Vector3.Cross(rightWorld, upWorld).normalized;
        Vector3 centerWorld = tf.TransformPoint(mesh.bounds.center);
        Vector3 eyeWorld = deck != null ? deck.position : (centerWorld - normal);
        Vector3 awayFromPilot = Vector3.Dot(normal, eyeWorld - centerWorld) < 0f ? normal : -normal;

        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
        go.layer = face.gameObject.layer;
        var rt = (RectTransform)go.transform;
        rt.SetParent(face.transform, false);
        rt.position = centerWorld - awayFromPilot * offsetMeters;
        rt.rotation = Quaternion.LookRotation(awayFromPilot, upDir);
        rt.sizeDelta = new Vector2(pxWidth, pxHeight);
        rt.localScale = new Vector3(wMeters / pxWidth, hMeters / pxHeight, 1f);

        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = sortingOrder;

        group = go.GetComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;
        return rt;
    }

    private static Vector3 Nearest(Vector3[] verts, Vector2[] uv, Vector2 target)
    {
        int best = 0;
        float bestDist = (uv[0] - target).sqrMagnitude;
        for (int i = 1; i < uv.Length; i++)
        {
            float d = (uv[i] - target).sqrMagnitude;
            if (d < bestDist) { bestDist = d; best = i; }
        }
        return verts[best];
    }
}
