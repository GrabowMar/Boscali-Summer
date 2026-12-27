using System;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using NuclearOption.PhysicalHUD;
using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// Theme palette for <see cref="AircraftBootSequence"/> derived exclusively from
/// the mod's shipped .avss sheets via <see cref="AvStyleHost"/> and <see cref="AvTheme"/>
/// (zero raw literal colors).
/// </summary>
internal readonly struct BootVisualPalette
{
    public readonly Color Backdrop;
    public readonly Color Primary;
    public readonly Color Secondary;
    public readonly Color AccentGlow;
    public readonly Color Ink;
    public readonly Color InkDim;
    public readonly Color Ready;
    public readonly Color Caution;
    public readonly Color Danger;
    public readonly Color Hairline;

    public BootVisualPalette(
        Color backdrop,
        Color primary,
        Color secondary,
        Color accentGlow,
        Color ink,
        Color inkDim,
        Color ready,
        Color caution,
        Color danger,
        Color hairline)
    {
        Backdrop = backdrop;
        Primary = primary;
        Secondary = secondary;
        AccentGlow = accentGlow;
        Ink = ink;
        InkDim = inkDim;
        Ready = ready;
        Caution = caution;
        Danger = danger;
        Hairline = hairline;
    }

    public static BootVisualPalette For(AircraftId id)
    {
        CockpitThemePreset preset = id switch
        {
            AircraftId.Groza => CockpitThemePreset.GrozaHeavy,
            AircraftId.Nightjar => CockpitThemePreset.NightjarStealth,
            AircraftId.Skylark => CockpitThemePreset.SkylarkEvtol,
            AircraftId.Sv78 => CockpitThemePreset.Sv78Tiltrotor,
            AircraftId.Kr37 => CockpitThemePreset.Kr37Stovl,
            AircraftId.Gigafly => CockpitThemePreset.GigaflyCarrier,
            AircraftId.Rh68 => CockpitThemePreset.Rh68Sparrowhawk,
            AircraftId.Hx42 => CockpitThemePreset.NightjarStealth,
            _ => CockpitThemePreset.Kr37Stovl,
        };

        CockpitThemePalette p = CockpitThemePalette.Resolve(preset);
        return new BootVisualPalette(
            p.Ground,
            p.Primary,
            p.Info,
            Color.Lerp(p.Primary, p.Ink, 0.45f),
            p.Ink,
            p.Dim,
            p.Ready,
            p.Caution,
            p.Danger,
            p.Hairline);
    }
}

/// <summary>
/// The standard boot (<see cref="GlassBoot"/>) on a canvas of a cockpit that does not use <see cref="CockpitGlass"/> yet, and the driver of
/// its emissive screens and lamps.
/// </summary>
internal sealed class AircraftBootSequence : MonoBehaviour
{
    private static readonly int BaseColorId = ShaderIds.BaseColor;
    private static readonly int ColorId = ShaderIds.Color;
    private static readonly int EmissionColorId = ShaderIds.EmissionColor;


    private BootTimeline timeline;
    private GlassSurface surface;
    private GlassData data;
    private Vector2 glassSize;
    private BootVisualPalette palette;
    private bool paletteInitialized;
    private AircraftId aircraftId;
    private bool prewarmed;

    // UI overlay bindings (all optional — works headless or on emissive-only meshes)
    private RectTransform rootRect;
    private RectTransform beamRect;
    private CanvasGroup ownBootGroup;
    private CanvasGroup bootGroup;
    private CanvasGroup operationalGroup;

    // Optional emissive mesh bindings
    private Renderer[] displayRenderers;
    private Renderer[] lampRenderers;
    private Renderer domeVeilRenderer;
    private MaterialPropertyBlock dispBlock;
    private MaterialPropertyBlock lampBlock;
    private MaterialPropertyBlock domeBlock;
    private float lastEmissiveApplied = -1f;
    private BootPhase lastEmissivePhase = (BootPhase)255;
    private bool lastOperationalApplied;

    // Cached layout metrics (computed on Prewarm / resize, never in Update)
    private float viewW = 512f;
    private float viewH = 512f;

    // Audio cue hook
    public Action<BootSoundCue> OnSoundCue;
    public bool UseDefaultAvUiSound = true;

    /// <summary>
    /// Releases MaterialPropertyBlocks on display renderers once settled Operational so basegame
    /// TacScreen.Update() can continue driving day/night _EmissionColor brightness.
    /// </summary>
    public bool ReleaseDisplayBlocksOnOperational = true;

    public AircraftId AircraftId => aircraftId;
    public BootProfile Profile => timeline != null ? timeline.Profile : BootProfile.For(aircraftId);
    public BootFrameState CurrentState => timeline != null ? timeline.Current : default;
    public bool IsOperational => timeline != null && timeline.IsOperational;

    private static Color WithAlpha(Color c, float a)
    {
        c.a = a <= 0f ? 0f : (a >= 1f ? 1f : a);
        return c;
    }

    private static Color ScaleRgb(Color c, float mul, float alpha)
    {
        c.r *= mul;
        c.g *= mul;
        c.b *= mul;
        c.a = alpha <= 0f ? 0f : (alpha >= 1f ? 1f : alpha);
        return c;
    }

    /// <summary>
    /// Creates and mounts a self-contained animated boot sequence overlay onto any world-space cockpit Canvas.
    /// </summary>
    public static AircraftBootSequence AttachToCanvas(
        RectTransform canvasRoot,
        AircraftId id,
        BootVisualPalette? customPalette = null,
        Action<BootSoundCue> soundCallback = null,
        uint seed = 0xB5C41E78u)
    {
        if (canvasRoot == null) return null;

        var host = new GameObject("BS_BootSequence_" + id, typeof(RectTransform), typeof(CanvasGroup));
        var rt = (RectTransform)host.transform;
        rt.SetParent(canvasRoot, false);
        Stretch(rt);

        var seq = host.AddComponent<AircraftBootSequence>();
        seq.aircraftId = id;
        seq.rootRect = rt;
        seq.ownBootGroup = host.GetComponent<CanvasGroup>();
        seq.ownBootGroup.interactable = false;
        seq.ownBootGroup.blocksRaycasts = false;
        seq.palette = customPalette ?? BootVisualPalette.For(id);
        seq.paletteInitialized = true;
        seq.OnSoundCue = soundCallback;
        seq.timeline = new BootTimeline(id, seed);

        seq.BuildOverlayTree();
        seq.Prewarm();
        return seq;
    }

    /// <summary>
    /// Binds external CanvasGroups (optional boot veil / operational screen crossfade) and CRT beam transform.
    /// </summary>
    public void BindVeil(CanvasGroup externalBootGroup, CanvasGroup externalOperationalGroup, RectTransform externalBeamTarget = null)
    {
        if (externalBootGroup != null) bootGroup = externalBootGroup;
        operationalGroup = externalOperationalGroup;
        if (externalBeamTarget != null) beamRect = externalBeamTarget;
        if (prewarmed && timeline != null)
            ApplyGroupAlphas(timeline.Current);
    }

    /// <summary>
    /// Binds optional cockpit display / lamp / virtual dome renderers driven through reusable MaterialPropertyBlocks.
    /// </summary>
    public void BindEmissiveRenderers(Renderer[] displays, Renderer[] lamps, Renderer domeVeil = null)
    {
        displayRenderers = displays;
        lampRenderers = lamps;
        domeVeilRenderer = domeVeil;
        EnsurePropertyBlocks();
        lastEmissiveApplied = -1f;
        lastEmissivePhase = (BootPhase)255;
    }

    /// <summary>
    /// Switches the active aircraft profile and wireframe catalog without allocating new GameObjects.
    /// </summary>
    public void SetAircraft(AircraftId id, BootVisualPalette? customPalette = null)
    {
        aircraftId = id;
        palette = customPalette ?? BootVisualPalette.For(id);
        paletteInitialized = true;
        if (timeline == null) timeline = new BootTimeline(id);
        else timeline.SetAircraft(id);
        DescribeAircraft();
        lastEmissiveApplied = -1f;
        lastEmissivePhase = (BootPhase)255;
        RenderFrame(timeline.Current);
    }

    /// <summary>
    /// Pre-allocates vector buffers, MaterialPropertyBlocks, and layout metrics so the first boot tick causes zero GC.
    /// </summary>
    public void Prewarm()
    {
        if (!paletteInitialized)
        {
            palette = BootVisualPalette.For(aircraftId);
            paletteInitialized = true;
        }
        if (timeline == null) timeline = new BootTimeline(aircraftId);
        EnsurePropertyBlocks();
        RefreshMetrics();
        DescribeAircraft();
        prewarmed = true;
        RenderFrame(timeline.Current);
    }

    public void TriggerBoot(bool fromCurrentProgress = false)
    {
        if (!prewarmed) Prewarm();
        timeline.TriggerBoot(fromCurrentProgress);
        lastEmissiveApplied = -1f;
        lastEmissivePhase = (BootPhase)255;
        lastOperationalApplied = false;
        DispatchCue(BootSoundCue.PowerRelay);
        RenderFrame(timeline.Current);
    }

    public void TriggerShutdown()
    {
        if (!prewarmed) Prewarm();
        timeline.TriggerShutdown();
        lastEmissiveApplied = -1f;
        lastEmissivePhase = (BootPhase)255;
        lastOperationalApplied = false;
        DispatchCue(BootSoundCue.Shutdown);
        RenderFrame(timeline.Current);
    }

    public void TriggerFault(float severity01)
    {
        if (!prewarmed) Prewarm();
        timeline.TriggerFault(severity01);
        lastEmissiveApplied = -1f;
        lastEmissivePhase = (BootPhase)255;
        lastOperationalApplied = false;
        DispatchCue(BootSoundCue.FaultBuzz);
        RenderFrame(timeline.Current);
    }

    public void ClearFault()
    {
        if (!prewarmed) Prewarm();
        timeline.ClearFault();
        lastEmissiveApplied = -1f;
        lastEmissivePhase = (BootPhase)255;
        RenderFrame(timeline.Current);
    }

    public void SkipToOperational()
    {
        if (!prewarmed) Prewarm();
        timeline.SkipToOperational();
        lastEmissiveApplied = -1f;
        lastEmissivePhase = (BootPhase)255;
        lastOperationalApplied = false;
        RenderFrame(timeline.Current);
    }

    /// <summary>
    /// Advances the boot state machine by <paramref name="dt"/> seconds and updates visuals (zero per-frame heap alloc).
    /// </summary>
    public void Tick(float dt, in BootTelemetry telemetry)
    {
        if (!prewarmed) Prewarm();
        BootTelemetry effective = telemetry;
        if (AvMotion.ReducedMotion) effective.ReducedMotion = true;
        BootSoundCue cue = timeline.Step(dt, effective);
        if (cue != BootSoundCue.None) DispatchCue(cue);
        BootFrameState state = timeline.Current;
        if (state.IsOperational && lastOperationalApplied && Math.Abs(lastEmissiveApplied - 1f) < 0.002f)
            return;
        RenderFrame(state);
    }

    private void DispatchCue(BootSoundCue cue)
    {
        Action<BootSoundCue> handler = OnSoundCue;
        if (handler != null)
        {
            handler(cue);
            return;
        }
        if (UseDefaultAvUiSound) PlayCue(cue);
    }

    internal static void PlayCue(BootSoundCue cue)
    {
        switch (cue)
        {
            case BootSoundCue.PowerRelay: AvUiSound.Play(AvUiCue.Open); break;
            case BootSoundCue.ScanSweep: AvUiSound.Play(AvUiCue.Navigate); break;
            case BootSoundCue.PostTick: AvUiSound.Play(AvUiCue.Press); break;
            case BootSoundCue.PostPass: AvUiSound.Play(AvUiCue.Engage); break;
            case BootSoundCue.PostWarn: AvUiSound.Play(AvUiCue.Caution); break;
            case BootSoundCue.BootComplete: AvUiSound.Play(AvUiCue.Confirm); break;
            case BootSoundCue.Shutdown: AvUiSound.Play(AvUiCue.Release); break;
            case BootSoundCue.FaultBuzz: AvUiSound.Play(AvUiCue.Caution); break;
        }
    }

    private void EnsurePropertyBlocks()
    {
        if (dispBlock == null) dispBlock = new MaterialPropertyBlock();
        if (lampBlock == null) lampBlock = new MaterialPropertyBlock();
        if (domeBlock == null) domeBlock = new MaterialPropertyBlock();
    }

    private void RefreshMetrics()
    {
        if (rootRect == null) return;
        Rect r = rootRect.rect;
        viewW = r.width > 64f ? r.width : 512f;
        viewH = r.height > 64f ? r.height : 512f;
    }

    private void BuildOverlayTree()
    {
        RefreshMetrics();
        // The standard counts in its own units on the glass; this canvas may count in anything.
        float metres = viewW * Mathf.Abs(rootRect.lossyScale.x);
        if (!(metres > 0.03f && metres < 3f)) metres = 0.25f;
        float unitsW = metres * GlassRules.UnitsPerMetre(GlassRules.ReferenceDistance), unitsH = unitsW * viewH / viewW;
        var go = new GameObject("BootGlass", typeof(RectTransform)) { layer = rootRect.gameObject.layer };
        beamRect = (RectTransform)go.transform;
        beamRect.SetParent(rootRect, false);
        beamRect.sizeDelta = new Vector2(unitsW, unitsH);
        beamRect.localScale = Vector3.one * (viewW / unitsW);
        glassSize = beamRect.sizeDelta;
        surface = new GlassSurface(beamRect, "Surface", go.layer);
        surface.Prepare(30);
    }

    private void DescribeAircraft()
    {
        CockpitGlassSpec spec = CockpitGlassCatalog.Find(KeyOf(aircraftId));
        data = spec == null ? null : new GlassData { Spec = spec, Pages = spec.MakePages() };
        if (data != null && surface != null) surface.Page.AccentColour = spec.Accent;
        Aircraft owner = GetComponentInParent<Aircraft>();
        string side = owner != null && owner.NetworkHQ != null && owner.NetworkHQ.faction != null ? owner.NetworkHQ.faction.factionName : null;
        if (data != null) data.Faction = side == SideNames.Bdf ? (byte)0 : side == SideNames.Pala ? (byte)1 : (byte)2;
    }

    private static string KeyOf(AircraftId id) => id switch
    {
        AircraftId.Groza => "BS_Megaplane",
        AircraftId.Nightjar => "BS_Nightjar",
        AircraftId.Skylark => "BS_Skylark",
        AircraftId.Sv78 => "BS_SV78Shearwater",
        AircraftId.Kr37 => "BS_KR37Rosomakha",
        AircraftId.Rh68 => "BS_RH68Sparrowhawk",
        AircraftId.Hx42 => "BS_HX42Lingfeng",
        _ => null,
    };

    private void ApplyGroupAlphas(in BootFrameState s)
    {
        float targetAlpha = s.IsDark ? 0f : s.DisplayAlpha;
        if (bootGroup != null && Math.Abs(bootGroup.alpha - targetAlpha) > 0.002f)
            bootGroup.alpha = targetAlpha;
        if (ownBootGroup != null && ownBootGroup != bootGroup)
        {
            // An external ancestor CanvasGroup already multiplies ownBootGroup's alpha; keep ownBootGroup at 1f
            // to avoid squaring alpha, while non-ancestor external groups still fade host's own CanvasGroup cleanly.
            bool ancestorExternal = bootGroup != null && ownBootGroup.transform.IsChildOf(bootGroup.transform);
            float ownTarget = ancestorExternal ? 1f : targetAlpha;
            if (Math.Abs(ownBootGroup.alpha - ownTarget) > 0.002f)
                ownBootGroup.alpha = ownTarget;
        }
        if (operationalGroup != null)
        {
            float opAlpha = s.IsDark ? 0f : (s.Phase == BootPhase.Operational ? 1f : s.IrisReveal01);
            if (Math.Abs(operationalGroup.alpha - opAlpha) > 0.002f)
                operationalGroup.alpha = opAlpha;
        }
    }

    private void RenderFrame(in BootFrameState s)
    {
        ApplyGroupAlphas(in s);
        ApplyEmissives(s);
        lastOperationalApplied = s.IsOperational;
        if (surface == null || data == null) return;

        GlassPainter g = surface.Page;
        g.Begin(glassSize.x, glassSize.y);
        if (s.Phase == BootPhase.Shutdown) GlassBoot.DrawShutdown(g, timeline.ShutdownProgress);
        // A hit makes the picture blink; it invents no failed tests.
        else if (s.Phase == BootPhase.Faulted) g.Fill(0f, 0f, g.W, g.H, GlassInk.Ground, 0.8f * (1f - Mathf.Clamp01(s.ScreenFlicker)));
        else if (!s.IsDark && !s.IsOperational) GlassBoot.Draw(g, data, timeline.Seconds, 0, "DISPLAYS");
        surface.ShowPage();
    }

    private void ApplyEmissives(in BootFrameState s)
    {
        float level = s.IsDark ? 0f : s.EmissionGain;
        if (s.Phase == lastEmissivePhase && s.IsOperational == lastOperationalApplied &&
            Math.Abs(level - lastEmissiveApplied) < 0.004f && s.Phase != BootPhase.Faulted)
            return;
        lastEmissiveApplied = level;
        lastEmissivePhase = s.Phase;

        EnsurePropertyBlocks();
        if (domeVeilRenderer != null)
        {
            float veilAlpha = s.IsDark ? 1f : (s.IsOperational ? 0f : 1f - s.IrisReveal01);
            Color tint = Color.Lerp(palette.Backdrop, palette.Primary, s.Phase == BootPhase.PowerSurge ? 0.25f : 0.08f);
            tint.a = veilAlpha;
            domeVeilRenderer.GetPropertyBlock(domeBlock);
            domeBlock.SetColor(BaseColorId, tint);
            domeBlock.SetColor(ColorId, tint);
            domeVeilRenderer.SetPropertyBlock(domeBlock);
        }

        if (displayRenderers != null)
        {
            if (s.IsOperational && ReleaseDisplayBlocksOnOperational)
            {
                for (int i = 0; i < displayRenderers.Length; i++)
                {
                    Renderer r = displayRenderers[i];
                    if (r == null) continue;
                    r.SetPropertyBlock(null);
                }
            }
            else
            {
                Color dispCol = ScaleRgb(palette.Ink, level, 1f);
                for (int i = 0; i < displayRenderers.Length; i++)
                {
                    Renderer r = displayRenderers[i];
                    if (r == null) continue;
                    r.GetPropertyBlock(dispBlock);
                    dispBlock.SetColor(EmissionColorId, dispCol);
                    r.SetPropertyBlock(dispBlock);
                }
            }
        }

        if (lampRenderers != null)
        {
            Color lampCol = ScaleRgb(s.Phase == BootPhase.Faulted ? palette.Danger : palette.Primary, level * 1.15f, 1f);
            for (int i = 0; i < lampRenderers.Length; i++)
            {
                Renderer r = lampRenderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(lampBlock);
                lampBlock.SetColor(EmissionColorId, lampCol);
                r.SetPropertyBlock(lampBlock);
            }
        }
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        rt.localScale = Vector3.one;
    }

    private void OnDestroy()
    {
        OnSoundCue = null;
    }
}

/// <summary>
/// Shared XVS-4K windowless optical dome &amp; panel boot driver unifying <c>Rh68XvsBootSequence</c> and <c>Sv78XvsBootSequence</c>.
/// </summary>
internal abstract class XvsDomeBootDriver : MonoBehaviour
{
    protected const float IrisMidAlpha = 0.42f;
    protected const float ClearOutsideAlpha = 0.06f;
    protected const float DisplayNominalEmission = 1.20f;

    [SerializeField] protected Aircraft aircraft;
    [SerializeField] protected UnitPart cockpitPart;
    [SerializeField] protected Renderer canopyIntRenderer;
    [SerializeField] protected Renderer tacscreenRenderer;
    [SerializeField] protected Renderer centerDisplayRenderer;
    [SerializeField] protected Renderer gaugesRenderer;
    [SerializeField] protected Transform gearLever;
    [SerializeField] protected int cockpitLayer;
    /// <summary>Set where the displays stand on <see cref="CockpitGlass"/>: the dome then opens on their clock and has no canvas of its own.</summary>
    [SerializeField] protected CockpitGlass glass;

    private Quaternion gearRest;
    private float gearTravel;

    protected BootVisualPalette palette;
    protected CockpitThemePalette uiPalette;
    protected AircraftBootSequence bootEngine;
    protected Canvas bootCanvas;
    protected EmiGlitchOverlay bootGlitch;
    private CornerBracketsGraphic bootBrackets;
    private AlertPulseDriver bootAlert;
    private AvFrame bootAlertFrame;

    protected MaterialPropertyBlock domeBlock;
    protected MaterialPropertyBlock dispBlock;
    protected MaterialPropertyBlock lampBlock;
    private BootTimeline fallbackTimeline;

    private Color obsidianDarkTint;
    private Color busWakeTint;
    private Color opticalIrisTint;
    private Color clearPassThroughTint;
    private Color domeTint;

    private float bootProgress;
    private float panelGain = 1f;
    private float faultClearTimer;
    private bool lastPowered;
    private bool settled;
    private bool wasInside;
    private bool paletteReady;

    internal bool IsBooting => lastPowered && bootProgress < 0.999f;
    internal float BootProgress => bootProgress;
    internal float LabelGain => Mathf.Sqrt(panelGain) * Mathf.InverseLerp(0.36f, 0.70f, bootProgress);
    internal float PanelGain => panelGain;
    internal bool Powered => lastPowered;
    internal CockpitThemePalette UiPalette { get { EnsurePalette(); return uiPalette; } }
    protected Color DomeTint => domeTint;

    internal string BootStageText
    {
        get
        {
            if (!lastPowered) return string.Empty;
            if (bootProgress < 0.28f) return Stage1Text;
            if (bootProgress < 0.72f) return Stage2Text;
            if (bootProgress < 0.99f) return Stage3Text;
            return string.Empty;
        }
    }

    protected abstract AircraftId BootAircraftId { get; }
    protected abstract string BootObjectPrefix { get; }
    protected abstract Transform BootCanvasAnchor { get; }
    protected abstract string Stage1Text { get; }
    protected abstract string Stage2Text { get; }
    protected abstract string Stage3Text { get; }

    protected virtual Vector2 BootCanvasSize => new Vector2(640f, 384f);
    protected virtual int BootCanvasSortingOrder => 2;
    protected virtual float AlertFrameStroke => 1.8f;
    protected virtual bool UseAverageZForCanvas => false;
    protected virtual float FallbackPanelH => 0.18f;
    protected virtual float GearLeverAngleDeg => 12f;
    protected virtual bool RequireLocalAircraft => true;
    protected virtual bool ManageAudioBySeat => false;
    protected virtual bool ReleaseTacscreenBlockManually => false;

    protected abstract CockpitThemePalette ResolveUiPalette();
    protected virtual void OnPaletteReady() { }
    protected virtual void OnEnsureCustomBlocks() { }
    protected virtual void OnStartCustom() { }
    protected virtual void OnInsideControls(float dt, bool wasInside) { }
    protected virtual void OnPostVisibility(bool inside) { }
    protected virtual void PollFaultsAndLasing(bool inside, bool powered) { }
    protected virtual void OnInsidePoweredFrame() { }
    protected virtual AlertSeverity EvaluateAlertSeverity() => AlertSeverity.Nominal;
    protected virtual void OnInsidePostStep() { }
    protected abstract void ApplyCustomBootEmissives(float t, in BootFrameState frame);

    protected void EnsurePalette()
    {
        if (paletteReady) return;
        paletteReady = true;
        uiPalette = ResolveUiPalette();
        palette = BootVisualPalette.For(BootAircraftId);

        obsidianDarkTint = ScaleRgb(palette.Backdrop, 0.35f, 1.0f);
        busWakeTint = Color.Lerp(palette.Backdrop, palette.Primary, 0.24f);
        busWakeTint.a = 1.0f;
        opticalIrisTint = Color.Lerp(palette.Backdrop, palette.Secondary, 0.42f);
        opticalIrisTint.a = IrisMidAlpha;
        clearPassThroughTint = Color.Lerp(palette.Backdrop, palette.Secondary, 0.16f);
        clearPassThroughTint.a = ClearOutsideAlpha;
        domeTint = obsidianDarkTint;
        OnPaletteReady();
    }

    protected void EnsureBlocks()
    {
        if (domeBlock == null) domeBlock = new MaterialPropertyBlock();
        if (dispBlock == null) dispBlock = new MaterialPropertyBlock();
        if (lampBlock == null) lampBlock = new MaterialPropertyBlock();
        OnEnsureCustomBlocks();
    }

    private void MountBootCanvas()
    {
        Transform hostTf = BootCanvasAnchor;
        if (hostTf == null) return;
        Vector2 sz = BootCanvasSize;
        string prefix = BootObjectPrefix;
        Canvas canvas = AircraftCockpitUiKit.CreatePanelCanvas(
            hostTf, prefix + "BootCanvas", sz.x, sz.y, 0.0055f, cockpitLayer, BootCanvasSortingOrder,
            useAverageZ: UseAverageZForCanvas, fallbackPanelH: FallbackPanelH);
        if (canvas == null) return;
        bootCanvas = canvas;
        var rootRt = (RectTransform)canvas.transform;

        bootEngine = AircraftBootSequence.AttachToCanvas(rootRt, BootAircraftId, palette, soundCallback: null);
        if (bootEngine != null)
        {
            if (ManageAudioBySeat) bootEngine.UseDefaultAvUiSound = false;
            bootEngine.BindEmissiveRenderers(
                displays: tacscreenRenderer != null ? new[] { tacscreenRenderer } : null,
                lamps: null,
                domeVeil: null);
            bootEngine.ReleaseDisplayBlocksOnOperational = true;
            if (aircraft != null && aircraft.speed > 20f && aircraft.Ignition)
            {
                bootEngine.SkipToOperational();
                lastPowered = true;
                bootProgress = 1f;
                settled = false;
            }
        }

        bootAlertFrame = AvFrame.Add(rootRt, prefix + "AlertFrame", default);
        bootAlertFrame.Stroke = AlertFrameStroke;
        bootAlertFrame.TacticalCut = 6f;
        bootAlertFrame.Paint(Color.clear, uiPalette.Hairline.WithAlpha(0.26f));
        AvLay.Fill(bootAlertFrame.rectTransform, 2f);
        bootAlert = new AlertPulseDriver(bootAlertFrame, null, in uiPalette);

        bootBrackets = CornerBracketsGraphic.Create(rootRt, prefix + "Brackets", 14f, 1.8f, uiPalette.Accent.WithAlpha(0.55f));
        AvLay.Fill(bootBrackets.rectTransform, 4f);

        bootGlitch = EmiGlitchOverlay.Create(rootRt, prefix + "BootGlitch", in uiPalette);
        AircraftCockpitUiKit.SetLayerRecursive(canvas.gameObject, cockpitLayer);
        canvas.enabled = false;
    }

    internal void TriggerHitGlitch(float intensity = 0.72f, float duration = 0.36f)
    {
        if (RequireLocalAircraft && (aircraft == null || !GameManager.IsLocalAircraft(aircraft))) return;
        if (lastPowered && bootEngine != null)
        {
            bootEngine.TriggerFault(Mathf.Clamp01(intensity));
            faultClearTimer = Mathf.Max(faultClearTimer, Mathf.Max(0.05f, duration));
            settled = false;
        }
        if (glass != null) glass.Disturb(duration);
        if (bootGlitch != null) bootGlitch.TriggerGlitch(intensity, duration, (uint)(Time.frameCount * 2654435761u));
    }

    private void Awake()
    {
        EnsurePalette();
        EnsureBlocks();
        fallbackTimeline = new BootTimeline(BootAircraftId);
    }

    private void Start()
    {
        if (aircraft == null) return;
        if (gearLever != null) gearRest = gearLever.localRotation;
        if (glass == null) glass = aircraft.GetComponent<CockpitGlass>();
        if (aircraft.speed > 20f && aircraft.Ignition) { fallbackTimeline.SkipToOperational(); lastPowered = true; bootProgress = 1f; }
        OnStartCustom();
        if (!Application.isBatchMode && !GameManager.IsHeadless && (!RequireLocalAircraft || GameManager.IsLocalAircraft(aircraft)))
            MountBootCanvas();
    }

    private void LateUpdate()
    {
        if (aircraft == null) return;
        float dt = Time.deltaTime;
        bool inside = canopyIntRenderer != null && canopyIntRenderer.enabled;
        if (inside)
        {
            float reqGear = aircraft.gearState == LandingGear.GearState.LockedRetracted ||
                            aircraft.gearState == LandingGear.GearState.Retracting ? 1f : 0f;
            gearTravel = wasInside ? Mathf.MoveTowards(gearTravel, reqGear, dt * 6f) : reqGear;
            if (gearLever != null)
                gearLever.localRotation = gearRest * Quaternion.AngleAxis(GearLeverAngleDeg * gearTravel, Vector3.right);
            OnInsideControls(dt, wasInside);
        }
        if (wasInside && !inside && aircraft.pilots != null)
        {
            for (int i = 0; i < aircraft.pilots.Length; i++)
            {
                Pilot member = aircraft.pilots[i];
                if (member != null && !member.ejected &&
                    (AircraftParts.OwnerOf(member) == aircraft ||
                     member.transform.IsChildOf(aircraft.transform) ||
                     (cockpitPart != null && member.transform.IsChildOf(cockpitPart.transform))))
                    member.TogglePilotVisibility(false);
            }
        }
        wasInside = inside;
        OnPostVisibility(inside);

        if (RequireLocalAircraft)
        {
            if (!GameManager.IsLocalAircraft(aircraft))
            {
                if (bootCanvas != null && bootCanvas.enabled) bootCanvas.enabled = false;
                return;
            }
            if (bootCanvas == null && !Application.isBatchMode && !GameManager.IsHeadless)
                MountBootCanvas();
        }
        else if (ManageAudioBySeat && bootEngine != null)
        {
            bootEngine.UseDefaultAvUiSound = inside && GameManager.IsLocalAircraft(aircraft);
        }

        bool detached = cockpitPart != null && cockpitPart.IsDetached();
        bool powered = !aircraft.disabled && aircraft.Ignition && !detached;
        if (powered != lastPowered)
        {
            lastPowered = powered;
            settled = false;
            if (!powered) faultClearTimer = 0f;
            if (bootEngine != null)
            {
                if (powered) bootEngine.TriggerBoot(fromCurrentProgress: true);
                else bootEngine.TriggerShutdown();
            }
            else if (fallbackTimeline != null)
            {
                if (powered) fallbackTimeline.TriggerBoot(fromCurrentProgress: true);
                else fallbackTimeline.TriggerShutdown();
            }
        }

        if (faultClearTimer > 0f)
        {
            faultClearTimer -= dt;
            if (faultClearTimer <= 0f)
            {
                faultClearTimer = 0f;
                if (bootEngine != null) bootEngine.ClearFault();
                settled = false;
            }
        }

        PollFaultsAndLasing(inside, powered);

        if (bootCanvas != null)
        {
            bool showBootCanvas = inside && (powered || bootProgress > 0.002f);
            if (bootCanvas.enabled != showBootCanvas) bootCanvas.enabled = showBootCanvas;
        }

        if (inside && powered)
        {
            OnInsidePoweredFrame();
            if (bootAlert != null)
            {
                bootAlert.SetSeverity(EvaluateAlertSeverity());
                bootAlert.Step(dt);
            }
            if (bootGlitch != null) bootGlitch.Step(dt);
        }

        float health01 = cockpitPart != null ? Mathf.Clamp01(cockpitPart.hitPoints / 100f) : 1f;
        var telemetry = new BootTelemetry(powered: powered, damaged: detached, health01: health01, reducedMotion: AvMotion.ReducedMotion);
        BootFrameState frame;
        if (glass != null) frame = glass.Boot;
        else if (bootEngine != null)
        {
            bootEngine.Tick(dt, in telemetry);
            frame = bootEngine.CurrentState;
        }
        else
        {
            fallbackTimeline.Step(dt, telemetry);
            frame = fallbackTimeline.Current;
        }

        float prevProgress = bootProgress;
        bool faulted = frame.Phase == BootPhase.Faulted;
        bootProgress = frame.IsDark ? 0f : (frame.IsOperational ? 1f : (faulted ? Mathf.Max(prevProgress, frame.NormalizedProgress) : frame.NormalizedProgress));
        bool progressMoved = Mathf.Abs(bootProgress - prevProgress) > 0.0005f;
        if (inside) OnInsidePostStep();

        if (settled && !progressMoved && (!powered || !inside)) return;
        float gain = Mathf.Lerp(0.44f, 1f, AircraftCockpitUiKit.Daylight());
        if (settled && !progressMoved && Mathf.Abs(gain - panelGain) < 0.005f) return;
        panelGain = gain;
        settled = (powered && frame.IsOperational) || (!powered && frame.IsDark);

        ApplyBootState(bootProgress, in frame);
    }

    private void ApplyBootState(float t, in BootFrameState frame)
    {
        EnsureBlocks();

        if (canopyIntRenderer != null)
        {
            Color tint;
            if (t <= 0.28f)
            {
                float wake = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.04f, 0.28f, t));
                tint = Color.Lerp(obsidianDarkTint, busWakeTint, wake);
                tint.a = 1.0f;
            }
            else if (t <= 0.72f)
            {
                float iris = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.28f, 0.72f, t));
                tint = Color.Lerp(busWakeTint, opticalIrisTint, iris);
                tint.a = Mathf.Lerp(1.0f, IrisMidAlpha, iris);
            }
            else
            {
                float clear = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.72f, 1.00f, t));
                tint = Color.Lerp(opticalIrisTint, clearPassThroughTint, clear);
                tint.a = Mathf.Lerp(IrisMidAlpha, ClearOutsideAlpha, clear);
            }
            float flick = frame.Phase == BootPhase.Faulted ? frame.ScreenFlicker : 1f;
            domeTint = ScaleRgb(tint, flick, tint.a);
            domeBlock.SetColor(ShaderIds.BaseColor, domeTint);
            canopyIntRenderer.SetPropertyBlock(domeBlock);
        }

        if (ReleaseTacscreenBlockManually && tacscreenRenderer != null && frame.IsOperational)
            tacscreenRenderer.SetPropertyBlock(null);

        ApplyCustomBootEmissives(t, in frame);
    }

    protected void SetEmissiveBrightness(Renderer r, MaterialPropertyBlock block, float level, float nominalIntensity, bool preserveBlock = false)
    {
        if (r == null || block == null) return;
        float e = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(level)) * nominalIntensity * panelGain;
        if (preserveBlock) r.GetPropertyBlock(block);
        block.SetColor(ShaderIds.EmissionColor, ScaleRgb(Color.white, e, 1f));
        r.SetPropertyBlock(block);
    }

    protected static Color ScaleRgb(Color c, float mul, float alpha)
    {
        c.r *= mul;
        c.g *= mul;
        c.b *= mul;
        c.a = Mathf.Clamp01(alpha);
        return c;
    }

    internal static void CloseHudLoadingPanel()
    {
        PhysicalHUDRoot hud = SceneSingleton<PhysicalHUDRoot>.i;
        PhysicalLoadingScreen loading = hud != null ? hud.LoadingScreen : null;
        if (loading != null && !loading.IsPlaying && loading.gameObject.activeSelf)
            loading.gameObject.SetActive(false);
    }
}

