using System;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using NuclearOption.PhysicalHUD;
using TMPro;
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
/// Shared zero-allocation Mercator-grade cockpit boot sequence controller and procedural
/// vector overlay renderer for all six shipped aircraft.
/// Reuses <see cref="AvVector"/>, <see cref="AvStrokes"/>, <see cref="AvText"/>, <see cref="AvMotion"/>,
/// and <see cref="AvUiSound"/> with zero extra cameras, zero LayoutGroups, zero LINQ, and zero per-frame GC.
/// </summary>
internal sealed class AircraftBootSequence : MonoBehaviour
{
    private const int VectorCapacity = 1600;
    private static readonly int BaseColorId = ShaderIds.BaseColor;
    private static readonly int ColorId = ShaderIds.Color;
    private static readonly int EmissionColorId = ShaderIds.EmissionColor;

    private static readonly string[] PercentStrings = BuildPercentStrings();
    private const string TagPending = "[WAIT]";
    private const string TagTesting = "[TEST]";
    private const string TagPass = "[ OK ]";
    private const string TagWarn = "[WARN]";
    private const string TagFail = "[FAIL]";

    private BootTimeline timeline;
    private AircraftWireframeSpec wireframe;
    private BootVisualPalette palette;
    private bool paletteInitialized;
    private AircraftId aircraftId;
    private bool prewarmed;

    // UI overlay bindings (all optional — works headless or on emissive-only meshes)
    private RectTransform rootRect;
    private RectTransform beamRect;
    private Canvas parentCanvas;
    private CanvasGroup ownBootGroup;
    private CanvasGroup bootGroup;
    private CanvasGroup operationalGroup;
    private AvVector vectorLayer;
    private TMP_Text headerLabel;
    private TMP_Text phaseLabel;
    private TMP_Text percentLabel;
    private TMP_Text footerLabel;
    private readonly TMP_Text[] postCodeLabels = new TMP_Text[BootProfile.PostCount];
    private readonly TMP_Text[] postDetailLabels = new TMP_Text[BootProfile.PostCount];
    private readonly TMP_Text[] postStateLabels = new TMP_Text[BootProfile.PostCount];
    // 0 = pending, 1 = refreshed on first active visible frame, 2 = refreshed at full CRT scale
    private byte labelRefreshStage;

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

    private static string[] BuildPercentStrings()
    {
        var arr = new string[101];
        for (int i = 0; i <= 100; i++)
            arr[i] = i.ToString() + "%";
        return arr;
    }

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
        seq.wireframe = AircraftWireframeCatalog.For(id);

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
        wireframe = AircraftWireframeCatalog.For(id);
        ApplyStaticLabels();
        labelRefreshStage = 0;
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
        if (wireframe == null) wireframe = AircraftWireframeCatalog.For(aircraftId);
        if (parentCanvas == null && rootRect != null) parentCanvas = rootRect.GetComponentInParent<Canvas>(true);
        EnsurePropertyBlocks();
        RefreshMetrics();
        ApplyStaticLabels();
        labelRefreshStage = 0;
        prewarmed = true;
        RenderFrame(timeline.Current);
    }

    public void TriggerBoot(bool fromCurrentProgress = false)
    {
        if (!prewarmed) Prewarm();
        timeline.TriggerBoot(fromCurrentProgress);
        labelRefreshStage = 0;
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
        if (!UseDefaultAvUiSound) return;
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

    private static TMP_Text MakeBootLabel(RectTransform parent, string name, AvTextRole role, string text, TextAlignmentOptions align)
    {
        TextMeshProUGUI t = AvText.Make(parent, name, role, text, align);
        // CRTBeam animates localScale from 0.001..1.0; static-scale caching while Prewarm runs on a hidden canvas
        // leaves TMP SDF glyph UVs as solid vertical bars on labels that never change text/color afterwards.
        t.isTextObjectScaleStatic = false;
        return t;
    }

    private void ForceRefreshLabels()
    {
        if (headerLabel != null) headerLabel.ForceMeshUpdate(true, false);
        if (phaseLabel != null) phaseLabel.ForceMeshUpdate(true, false);
        if (percentLabel != null) percentLabel.ForceMeshUpdate(true, false);
        if (footerLabel != null) footerLabel.ForceMeshUpdate(true, false);
        for (int i = 0; i < BootProfile.PostCount; i++)
        {
            if (postCodeLabels[i] != null) postCodeLabels[i].ForceMeshUpdate(true, false);
            if (postDetailLabels[i] != null) postDetailLabels[i].ForceMeshUpdate(true, false);
            if (postStateLabels[i] != null) postStateLabels[i].ForceMeshUpdate(true, false);
        }
    }

    private void BuildOverlayTree()
    {
        // Inner CRT beam container — scaled horizontally/vertically on PowerSurge & Shutdown.
        var beamGo = new GameObject("CRTBeam", typeof(RectTransform));
        beamRect = (RectTransform)beamGo.transform;
        beamRect.SetParent(rootRect, false);
        Stretch(beamRect);

        vectorLayer = AvVector.Create(beamRect, "BootVector", VectorCapacity, 1.35f, 0.24f);
        vectorLayer.color = Color.white;

        float padX = 24f;
        float rightW = 92f;

        headerLabel = MakeBootLabel(beamRect, "BootHeader", AvTextRole.Label, "", TextAlignmentOptions.MidlineLeft);
        PlaceTop(headerLabel.rectTransform, padX, 14f, -padX - rightW - 56f, 22f);

        phaseLabel = MakeBootLabel(beamRect, "BootPhase", AvTextRole.Micro, "", TextAlignmentOptions.MidlineRight);
        PlaceTopRight(phaseLabel.rectTransform, padX, 14f, rightW + 48f, 22f);

        // 6-row cascading POST checklist anchored in lower half.
        for (int i = 0; i < BootProfile.PostCount; i++)
        {
            float rowFromBottom = 68f + (BootProfile.PostCount - 1 - i) * 20f;
            postCodeLabels[i] = MakeBootLabel(beamRect, "PostCode_" + i, AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineLeft);
            PlaceBottom(postCodeLabels[i].rectTransform, padX, rowFromBottom, 118f, 18f);

            postDetailLabels[i] = MakeBootLabel(beamRect, "PostDetail_" + i, AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineLeft);
            PlaceBottomStretch(postDetailLabels[i].rectTransform, padX + 122f, rowFromBottom, padX + 68f, 18f);

            postStateLabels[i] = MakeBootLabel(beamRect, "PostState_" + i, AvTextRole.DataStrong, TagPending, TextAlignmentOptions.MidlineRight);
            PlaceBottomRight(postStateLabels[i].rectTransform, padX, rowFromBottom, 64f, 18f);
        }

        percentLabel = MakeBootLabel(beamRect, "BootPercent", AvTextRole.DataStrong, "0%", TextAlignmentOptions.MidlineRight);
        PlaceBottomRight(percentLabel.rectTransform, padX, 34f, 64f, 20f);

        footerLabel = MakeBootLabel(beamRect, "BootFooter", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft);
        PlaceBottom(footerLabel.rectTransform, padX, 12f, 320f, 18f);
    }

    private void ApplyStaticLabels()
    {
        BootProfile profile = timeline.Profile;
        if (headerLabel != null)
        {
            headerLabel.color = palette.Primary;
            AvText.Set(headerLabel, profile.BusHeader);
        }
        if (footerLabel != null)
        {
            footerLabel.color = palette.InkDim;
            AvText.Set(footerLabel, profile.OsTag + "   [" + wireframe.SpanLabel + " x " + wireframe.LengthLabel + "]");
        }
        for (int i = 0; i < BootProfile.PostCount; i++)
        {
            if (postCodeLabels[i] != null)
            {
                postCodeLabels[i].color = palette.InkDim;
                AvText.Set(postCodeLabels[i], profile.PostItems[i].Code);
            }
            if (postDetailLabels[i] != null)
            {
                postDetailLabels[i].color = palette.InkDim;
                AvText.Set(postDetailLabels[i], profile.PostItems[i].Detail);
            }
        }
    }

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
        // 1. CanvasGroup crossfade & CRT beam collapse/expand
        ApplyGroupAlphas(in s);
        if (beamRect != null)
        {
            float sx = s.BeamScaleX <= 0.001f ? 0.001f : s.BeamScaleX;
            float sy = s.BeamScaleY <= 0.001f ? 0.001f : s.BeamScaleY;
            beamRect.localScale = new Vector3(sx, sy, 1f);
            beamRect.anchoredPosition = new Vector2(s.JitterX, s.JitterY);
        }

        // 2. Emissive cockpit mesh property blocks
        ApplyEmissives(s);
        lastOperationalApplied = s.IsOperational;

        // Refresh static TMP meshes once the canvas is actually visible and once CRTBeam reaches full scale.
        if (s.IsDark)
        {
            labelRefreshStage = 0;
        }
        else if (s.DisplayAlpha > 0.01f && isActiveAndEnabled && (parentCanvas == null || parentCanvas.isActiveAndEnabled))
        {
            bool fullScale = s.BeamScaleX >= 0.99f && s.BeamScaleY >= 0.99f;
            byte targetStage = fullScale ? (byte)2 : (byte)1;
            if (labelRefreshStage < targetStage)
            {
                ForceRefreshLabels();
                labelRefreshStage = targetStage;
            }
        }

        // 3. Skip vector rebuild when dark or fully handed off to operational display
        if (vectorLayer == null) return;
        AvQuadBuffer b = vectorLayer.Buffer;
        b.Clear();

        if (s.IsDark || s.DisplayAlpha <= 0.005f)
        {
            vectorLayer.Commit();
            return;
        }

        RefreshMetrics();
        float w = viewW;
        float h = viewH;
        float flick = s.ScreenFlicker;

        Rgba bg = WithAlpha(palette.Backdrop, 0.94f * (1f - s.IrisReveal01 * 0.92f)).ToRgba();
        Rgba primary = ScaleRgb(palette.Primary, s.EmissionGain, flick).ToRgba();
        Rgba secondary = WithAlpha(palette.Secondary, 0.72f * flick).ToRgba();
        Rgba glow = WithAlpha(palette.AccentGlow, 0.92f * flick).ToRgba();
        Rgba hairline = WithAlpha(palette.Hairline, 0.45f * flick).ToRgba();
        Rgba caution = WithAlpha(palette.Caution, flick).ToRgba();
        Rgba danger = WithAlpha(palette.Danger, flick).ToRgba();
        Rgba ready = WithAlpha(palette.Ready, flick).ToRgba();

        // Backdrop plate + CRT border brackets
        AvStrokes.Fill(b, 0f, 0f, w, h, bg);
        AvStrokes.Bracket(b, 12f, 12f, w - 24f, h - 24f, 22f, 1.8f, primary);
        AvStrokes.Line(b, 20f, h - 52f, w - 20f, h - 52f, 1.0f, hairline);
        AvStrokes.Line(b, 20f, 198f, w - 20f, 198f, 1.0f, hairline);

        // Subtle horizontal CRT scanline grid inside wireframe viewport
        float wfTop = h - 58f;
        float wfBot = 206f;
        float wfH = wfTop - wfBot;
        float wfW = w - 48f;
        if (wfH > 40f && wfW > 40f)
        {
            int gridRows = 5;
            for (int r = 1; r < gridRows; r++)
            {
                float gy = wfBot + wfH * (r / (float)gridRows);
                AvStrokes.DashedLine(b, 24f, gy, w - 24f, gy, 4f, 8f, 0.7f, hairline);
            }

            float cx = w * 0.5f;
            float cy = wfBot + wfH * 0.5f;
            float wfRadius = Math.Min(wfW * 0.38f, wfH * 0.46f);

            // Center crosshairs
            AvStrokes.Line(b, cx - wfRadius * 1.15f, cy, cx + wfRadius * 1.15f, cy, 0.6f, hairline);
            AvStrokes.Line(b, cx, cy - wfRadius * 1.05f, cx, cy + wfRadius * 1.05f, 0.6f, hairline);

            // Animated aircraft wireframe silhouette (top-down primary + side-profile inset)
            if (s.SilhouetteAlpha > 0.01f)
            {
                float chroma = s.ChromaticSplitPx;
                if (chroma > 0.35f)
                {
                    Rgba splitA = WithAlpha(palette.Danger, 0.30f * s.SilhouetteAlpha).ToRgba();
                    Rgba splitB = WithAlpha(palette.Secondary, 0.30f * s.SilhouetteAlpha).ToRgba();
                    DrawWireframe(b, wireframe.TopSegments, cx - chroma, cy, wfRadius, s.SilhouetteMaskY, splitA, splitA, splitA, 0.85f);
                    DrawWireframe(b, wireframe.TopSegments, cx + chroma, cy, wfRadius, s.SilhouetteMaskY, splitB, splitB, splitB, 0.85f);
                }

                Rgba outerCol = WithAlpha(palette.Primary, s.SilhouetteAlpha * flick).ToRgba();
                Rgba structCol = WithAlpha(palette.Secondary, 0.72f * s.SilhouetteAlpha * flick).ToRgba();
                Rgba detailCol = WithAlpha(palette.AccentGlow, 0.88f * s.SilhouetteAlpha * flick).ToRgba();
                DrawWireframe(b, wireframe.TopSegments, cx, cy, wfRadius, s.SilhouetteMaskY, outerCol, structCol, detailCol, 1.45f);

                // Side profile inset in bottom-right of wireframe viewport
                float sideCx = w - 82f;
                float sideCy = wfBot + 34f;
                float sideR = Math.Min(54f, wfW * 0.14f);
                AvStrokes.Bracket(b, sideCx - sideR - 6f, sideCy - 26f, (sideR + 6f) * 2f, 52f, 8f, 0.9f, hairline);
                DrawWireframe(b, wireframe.SideSegments, sideCx, sideCy, sideR, 1f, outerCol, structCol, detailCol, 1.0f);

                // Blueprint callout diamonds revealed as scanline passes each node
                WireframeCallout[] callouts = wireframe.Callouts;
                for (int i = 0; i < callouts.Length; i++)
                {
                    WireframeCallout c = callouts[i];
                    if (c.Y > s.SilhouetteMaskY) continue;
                    float px = cx + c.X * wfRadius;
                    float py = cy + c.Y * wfRadius;
                    AvStrokes.Diamond(b, px, py, 4.5f, 1.0f, glow);
                }
            }

            // Moving scanline sweep bar & glow band during SilhouetteScan
            if (s.ScanGlowBand > 0.01f && s.Phase == BootPhase.SilhouetteScan)
            {
                float scanY = cy + s.SilhouetteMaskY * wfRadius;
                Rgba bandCol = WithAlpha(palette.Primary, 0.18f * s.ScanGlowBand).ToRgba();
                AvStrokes.Fill(b, 24f, scanY - 12f, wfW, 12f, bandCol);
                AvStrokes.Line(b, 24f, scanY, w - 24f, scanY, 2.0f, glow);
            }
        }

        // Eased segmented progress bar
        float barX = 24f;
        float barY = 38f;
        float barW = w - 108f;
        float barH = 12f;
        int barSegs = 20;
        float segGap = 2.5f;
        float segW = (barW - segGap * (barSegs - 1)) / barSegs;
        int litSegs = AvMeshMath.SegmentsLit(barSegs, s.ProgressBar01);
        for (int i = 0; i < barSegs; i++)
        {
            float sx = barX + i * (segW + segGap);
            Rgba fillCol = i < litSegs
                ? (s.Phase == BootPhase.Faulted ? danger : primary)
                : hairline;
            AvStrokes.Fill(b, sx, barY, segW, barH, fillCol);
        }

        // 8-12 LED wave cascade indicator strip under top header
        int ledCount = s.LedTotalCount;
        float ledY = h - 48f;
        float ledStartX = 24f;
        float ledStep = 14f;
        for (int i = 0; i < ledCount; i++)
        {
            float lx = ledStartX + i * ledStep;
            bool lit = i < s.LedLitCount;
            float wave = 0.5f + 0.5f * (float)Math.Sin((s.LedWavePhase * 6.28318f) - i * 0.55f);
            Rgba ledCol;
            if (!lit) ledCol = hairline;
            else if (s.Phase == BootPhase.Faulted) ledCol = (i & 1) == 0 ? danger : caution;
            else if (i >= ledCount - 2 && s.ProgressBar01 >= 0.90f) ledCol = ready;
            else ledCol = WithAlpha(palette.Primary, 0.55f + 0.45f * wave).ToRgba();
            AvStrokes.Fill(b, lx, ledY, 9f, 5f, ledCol);
        }

        // Brief horizontal hot line flash at PowerSurge start or CRT Shutdown collapse
        if (s.BeamScaleY < 0.12f && !s.IsDark)
            AvStrokes.Line(b, 8f, h * 0.5f, w - 8f, h * 0.5f, 3.0f, glow);

        vectorLayer.Commit();

        // 4. Text labels (zero alloc — pre-cached string tables)
        if (phaseLabel != null)
        {
            Color phCol = s.Phase == BootPhase.Faulted ? palette.Danger
                : (s.Phase == BootPhase.Operational ? palette.Ready : palette.Primary);
            phaseLabel.color = phCol;
            AvText.Set(phaseLabel, timeline.Profile.GetStatusLabel(s.Phase));
        }
        if (percentLabel != null)
        {
            int pct = (int)(BootMath.Clamp01(s.ProgressBar01) * 100f + 0.5f);
            percentLabel.color = s.Phase == BootPhase.Faulted ? palette.Danger : palette.Ink;
            AvText.Set(percentLabel, PercentStrings[pct]);
        }
        for (int i = 0; i < BootProfile.PostCount; i++)
        {
            PostItemState st = s.GetPostState(i);
            string tag;
            Color ink;
            switch (st)
            {
                case PostItemState.Testing: tag = TagTesting; ink = palette.Primary; break;
                case PostItemState.Pass: tag = TagPass; ink = palette.Ready; break;
                case PostItemState.Warn: tag = TagWarn; ink = palette.Caution; break;
                case PostItemState.Fail: tag = TagFail; ink = palette.Danger; break;
                default: tag = TagPending; ink = palette.InkDim; break;
            }
            if (postStateLabels[i] != null)
            {
                postStateLabels[i].color = ink;
                AvText.Set(postStateLabels[i], tag);
            }
            if (postCodeLabels[i] != null)
                postCodeLabels[i].color = st == PostItemState.Pending ? palette.InkDim : palette.Ink;
            if (postDetailLabels[i] != null)
                postDetailLabels[i].color = st == PostItemState.Testing ? palette.Secondary : palette.InkDim;
        }
    }

    private static void DrawWireframe(
        AvQuadBuffer b,
        WireframeSegment[] segments,
        float cx,
        float cy,
        float radius,
        float maskY,
        Rgba outerCol,
        Rgba structCol,
        Rgba detailCol,
        float baseWidth)
    {
        for (int i = 0; i < segments.Length; i++)
        {
            WireframeSegment seg = segments[i];
            // Progressive bottom-to-top scanline clip mask.
            if (seg.Y0 > maskY && seg.Y1 > maskY) continue;

            float x0 = seg.X0, y0 = seg.Y0, x1 = seg.X1, y1 = seg.Y1;
            if (y0 > maskY)
            {
                float t = (maskY - y1) / (y0 - y1);
                x0 = x1 + (x0 - x1) * t;
                y0 = maskY;
            }
            else if (y1 > maskY)
            {
                float t = (maskY - y0) / (y1 - y0);
                x1 = x0 + (x1 - x0) * t;
                y1 = maskY;
            }

            Rgba col = seg.Group == 0 ? outerCol : (seg.Group == 1 ? structCol : detailCol);
            AvStrokes.Line(b, cx + x0 * radius, cy + y0 * radius, cx + x1 * radius, cy + y1 * radius, baseWidth * seg.Weight, col);
        }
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

    private static void PlaceTop(RectTransform rt, float left, float top, float rightInsetNeg, float height)
    {
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.offsetMin = new Vector2(left, -top - height);
        rt.offsetMax = new Vector2(rightInsetNeg, -top);
    }

    private static void PlaceTopRight(RectTransform rt, float right, float top, float width, float height)
    {
        rt.anchorMin = new Vector2(1f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(1f, 1f);
        rt.anchoredPosition = new Vector2(-right, -top);
        rt.sizeDelta = new Vector2(width, height);
    }

    private static void PlaceBottom(RectTransform rt, float left, float bottom, float width, float height)
    {
        rt.anchorMin = new Vector2(0f, 0f);
        rt.anchorMax = new Vector2(0f, 0f);
        rt.pivot = new Vector2(0f, 0f);
        rt.anchoredPosition = new Vector2(left, bottom);
        rt.sizeDelta = new Vector2(width, height);
    }

    private static void PlaceBottomRight(RectTransform rt, float right, float bottom, float width, float height)
    {
        rt.anchorMin = new Vector2(1f, 0f);
        rt.anchorMax = new Vector2(1f, 0f);
        rt.pivot = new Vector2(1f, 0f);
        rt.anchoredPosition = new Vector2(-right, bottom);
        rt.sizeDelta = new Vector2(width, height);
    }

    private static void PlaceBottomStretch(RectTransform rt, float left, float bottom, float rightInset, float height)
    {
        rt.anchorMin = new Vector2(0f, 0f);
        rt.anchorMax = new Vector2(1f, 0f);
        rt.pivot = new Vector2(0f, 0f);
        rt.offsetMin = new Vector2(left, bottom);
        rt.offsetMax = new Vector2(-rightInset, bottom + height);
    }

    private void OnEnable()
    {
        labelRefreshStage = 0;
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
        if (bootEngine != null)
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

