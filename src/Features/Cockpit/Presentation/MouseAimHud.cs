using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using TMPro;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// Renders Boscali Summer's diegetic mouse-aim director reticle, boresight pipper, director tether, and envelope cues on
/// a lightweight click-through HUD overlay painted on Canvas.preWillRenderCanvases.
/// </summary>
internal sealed class MouseAimHud : ISceneService, IDisposable
{
    private const int BufferCapacity = 640;
    private const int HudSortingOrder = 11;
    private const float FarProjectionM = 4000f;
    private const float FeatherPx = 0.55f;
    private const float FontRetryIntervalS = 1f;
    private const float NvgBrightnessScale = 0.86f;
    private const float TagFontSize = NativeType.Label;

    private const float CornerArcSpanDeg = 48f;
    private const float MinimalCornerArcSpanDeg = 32f;
    private const float OverrideSubArcSpanDeg = 16f;
    private const float OverrideSubArcGapDeg = 8f;
    private const float CardinalTickLenPx = 4f;
    private const float ZoomStadiaInnerOffsetPx = 2.5f;
    private const float ZoomStadiaLenPx = 3.5f;

    private const float BoresightGapPx = 3f;
    private const float BoresightArmPx = 7f;
    private const float VtolStubInnerPx = 13f;
    private const float VtolStubOuterPx = 21f;
    private const float VtolStubHookPx = 2.5f;

    private const float TetherDashPx = 10f;
    private const float TetherGapPx = 12f;
    private const float TetherScrollPxPerSec = 22f;
    private const float TetherChevronSizePx = 7f;

    private const float OffScreenChevronSizePx = 11f;
    private const float OffScreenInnerChevronSizePx = 5.5f;
    private const float OffScreenLabelInsetPx = 32f;
    private const float TagMarginX = 52f;
    private const float TagMarginY = 18f;

    private readonly MouseAimSnapshotReader readSnapshot;
    private readonly char[] angleScratch = new char[12];
    private readonly char[] statusScratch = new char[16];

    private MouseAimHudAnimState anim;
    private AvHudHost host;
    private AvVector vector;
    private TextMeshProUGUI angleLabel;
    private TextMeshProUGUI statusLabel;
    private TextMeshProUGUI stallLabel;

    private bool usingVanillaFont;
    private bool hasDegreeGlyph;
    private float nextFontAttempt;
    private ulong lastAngleHash;
    private ulong lastStatusHash;
    private bool visible;
    private bool disposed;
    private int lastRenderFrame = -1;

    public MouseAimHud(MouseAimSnapshotReader readSnapshot)
    {
        this.readSnapshot = readSnapshot;
        Canvas.preWillRenderCanvases += OnPreRender;
    }

    public void ResetForScene()
    {
        anim.Reset();
        DestroyUi();
        lastRenderFrame = -1;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Canvas.preWillRenderCanvases -= OnPreRender;
        DestroyUi();
        anim.Reset();
    }

    private void OnPreRender()
    {
        if (disposed || Application.isBatchMode || readSnapshot == null) return;
        int frame = Time.frameCount;
        if (frame == lastRenderFrame) return;
        lastRenderFrame = frame;

        try
        {
            PaintFrame();
        }
        catch (Exception ex)
        {
            Hide();
            PatchGuard.Report("Cockpit.MouseAimHud", ex);
        }
    }

    private void PaintFrame()
    {
        readSnapshot(out MouseAimHudSnapshot snap);
        if (!snap.Visible || snap.ReticleStyle == MouseAimReticleStyle.Off ||
            snap.VisibilityAlpha <= 0.005f || snap.Opacity <= 0.005f)
        {
            Hide();
            anim.Reset();
            return;
        }

        CameraStateManager camMgr = SceneSingleton<CameraStateManager>.i;
        Camera cam = camMgr != null ? camMgr.mainCamera : null;
        if (cam == null)
        {
            Hide();
            return;
        }

        if (!EnsureUi()) return;

        host.Refresh(1f);
        float scale = host.ScaleFactor > 1e-4f ? host.ScaleFactor : 1f;
        RectTransform canvasRt = (RectTransform)host.Canvas.transform;
        Vector2 canvasSize = canvasRt.rect.size;
        if (canvasSize.x <= 1f || canvasSize.y <= 1f)
            canvasSize = new Vector2(Screen.width / scale, Screen.height / scale);

        HudView view = new HudView(cam, canvasSize, scale);
        if (!view.Valid)
        {
            Hide();
            return;
        }

        float halfW = view.CanvasSize.x * 0.5f;
        float halfH = view.CanvasSize.y * 0.5f;

        ProjectDirection(in view, cam, snap.AimDirWorld, halfH, out float aimX, out float aimY, out bool aimInFront, out float aimViewOffBoreDeg);
        ProjectDirection(in view, cam, snap.NoseDirWorld, halfH, out float noseX, out float noseY, out bool noseInFront, out _);

        MouseAimHudLayout layout = MouseAimHudMath.ComputeLayout(
            in snap,
            aimX, aimY, aimInFront,
            noseX, noseY, noseInFront,
            halfW, halfH,
            Time.unscaledDeltaTime,
            AvMotion.ReducedMotion,
            ref anim,
            aimViewOffBoreDeg);

        if (!layout.Show)
        {
            Hide();
            return;
        }

        host.SetVisible(true);
        visible = true;

        HudTokens tokens = VanillaHudStyle.Tokens;
        float nvgScale = GameAccess.TryGetNightVisionState(out bool nvgOn, out _) && nvgOn ? NvgBrightnessScale : 1f;

        AvQuadBuffer b = vector.Buffer;
        b.Clear();

        if (layout.ShowTether)
            PaintTether(b, in layout, in tokens, nvgScale);

        if (layout.ShowBoresight)
            PaintBoresight(b, in layout, in tokens, nvgScale);

        if (layout.ShowEnvelopeArcs)
            PaintEnvelopeArcs(b, in layout, in tokens, nvgScale);

        PaintAimDirector(b, in layout, in tokens, nvgScale);

        if (layout.ShowStallCue)
            PaintStallChevron(b, in layout, in tokens, nvgScale);

        BufferGuard.Check(b, "mouse-aim");
        vector.Commit();

        UpdateLabels(in layout, in tokens, nvgScale, halfW, halfH);
    }

    private static void ProjectDirection(
        in HudView view,
        Camera cam,
        Vec3 dir,
        float halfH,
        out float sx,
        out float sy,
        out bool inFront,
        out float viewOffBoreDeg)
    {
        Vector3 worldDir = new Vector3(dir.X, dir.Y, dir.Z);
        float sq = worldDir.sqrMagnitude;
        if (!float.IsFinite(sq) || sq < 1e-6f)
        {
            sx = 0f;
            sy = 0f;
            inFront = false;
            viewOffBoreDeg = -1f;
            return;
        }

        worldDir /= Mathf.Sqrt(sq);
        viewOffBoreDeg = Vector3.Angle(cam.transform.forward, worldDir);
        Vector3 camLocal = cam.transform.InverseTransformDirection(worldDir);
        if (camLocal.z > 0.01f && view.Project(view.Eye + worldDir * FarProjectionM, out Vector2 projected))
        {
            sx = projected.x;
            sy = projected.y;
            inFront = true;
            return;
        }

        // ComputeLayout negates (aimX, aimY) when !inFront; isotropic halfH scaling keeps diagonal clamping C1-continuous across z = 0.
        inFront = false;
        sx = -camLocal.x * halfH;
        sy = -camLocal.y * halfH;
    }

    private static void PaintTether(AvQuadBuffer b, in MouseAimHudLayout layout, in HudTokens tokens, float nvgScale)
    {
        float alpha = layout.TetherAlpha * nvgScale;
        if (alpha <= 0.005f) return;

        Rgba ink = tokens.InkRgba.WithAlpha(alpha);
        float period = TetherDashPx + TetherGapPx;
        float offset = AvMotion.ReducedMotion ? 0f : -((Time.unscaledTime * TetherScrollPxPerSec) % period);

        DrawKeyedDashedLine(
            b,
            layout.TetherStartX, layout.TetherStartY,
            layout.TetherEndX, layout.TetherEndY,
            TetherDashPx, TetherGapPx,
            HudStroke.Hairline,
            ink,
            offset);

        Rgba chevronInk = tokens.HiRgba.WithAlpha(Mathf.Clamp01(alpha * 1.45f));
        DrawKeyedChevron(b, layout.TetherMidX, layout.TetherMidY, TetherChevronSizePx, layout.TetherAngleDeg, HudStroke.Hairline, chevronInk);
    }

    private static void PaintBoresight(AvQuadBuffer b, in MouseAimHudLayout layout, in HudTokens tokens, float nvgScale)
    {
        float alpha = layout.MasterAlpha * nvgScale;
        Rgba crossInk = tokens.HiRgba.WithAlpha(0.85f * alpha);
        float cx = layout.BoresightX;
        float cy = layout.BoresightY;
        float outer = BoresightGapPx + BoresightArmPx;

        // Open-center hairline + cross so distant targets right on the nose stay unobstructed.
        DrawKeyedLine(b, cx - outer, cy, cx - BoresightGapPx, cy, HudStroke.Hairline, crossInk, FeatherPx);
        DrawKeyedLine(b, cx + BoresightGapPx, cy, cx + outer, cy, HudStroke.Hairline, crossInk, FeatherPx);
        DrawKeyedLine(b, cx, cy + BoresightGapPx, cx, cy + outer, HudStroke.Hairline, crossInk, FeatherPx);
        DrawKeyedLine(b, cx, cy - outer, cx, cy - BoresightGapPx, HudStroke.Hairline, crossInk, FeatherPx);

        if (!layout.ShowVtolHorizonStubs) return;

        // Crisp 8 px flanking waterline reference bars for VTOL and helicopter attitude cueing.
        Rgba stubInk = tokens.InkRgba.WithAlpha(0.68f * alpha);
        DrawKeyedLine(b, cx - VtolStubOuterPx, cy, cx - VtolStubInnerPx, cy, HudStroke.Hairline, stubInk, FeatherPx);
        DrawKeyedLine(b, cx - VtolStubInnerPx, cy, cx - VtolStubInnerPx, cy - VtolStubHookPx, HudStroke.Hairline, stubInk, 0f);
        DrawKeyedLine(b, cx + VtolStubInnerPx, cy, cx + VtolStubOuterPx, cy, HudStroke.Hairline, stubInk, FeatherPx);
        DrawKeyedLine(b, cx + VtolStubInnerPx, cy, cx + VtolStubInnerPx, cy - VtolStubHookPx, HudStroke.Hairline, stubInk, 0f);
    }

    private static void PaintAimDirector(AvQuadBuffer b, in MouseAimHudLayout layout, in HudTokens tokens, float nvgScale)
    {
        float cx = layout.ReticleX;
        float cy = layout.ReticleY;
        float r = layout.ReticleRadius;
        float alpha = layout.ReticleAlpha * nvgScale;
        if (alpha <= 0.005f) return;

        if (layout.OffScreen)
        {
            Rgba edgeInk = (layout.FreeLookLocked ? tokens.InkRgba : tokens.HiRgba).WithAlpha(Mathf.Clamp01(layout.MasterAlpha * nvgScale));
            DrawKeyedChevron(b, cx, cy, OffScreenChevronSizePx, layout.ChevronAngleDeg, HudStroke.Heavy, edgeInk);

            float rad = layout.ChevronAngleDeg * Mathf.Deg2Rad;
            float backX = cx - Mathf.Cos(rad) * 5.5f;
            float backY = cy - Mathf.Sin(rad) * 5.5f;
            DrawKeyedChevron(b, backX, backY, OffScreenInnerChevronSizePx, layout.ChevronAngleDeg, HudStroke.Hairline, edgeInk.WithAlpha(edgeInk.A * 0.72f));
            return;
        }

        if (layout.FreeLookLocked)
        {
            Rgba lockInk = tokens.DimRgba.WithAlpha(alpha);
            DrawKeyedDashedRing(b, cx, cy, r, 16, 0.55f, HudStroke.Standard, lockInk);
            if (!layout.IsMinimal)
            {
                Rgba tickInk = tokens.HiRgba.WithAlpha(alpha * 0.90f);
                PaintCardinalTicks(b, cx, cy, r, tickInk);
            }
            return;
        }

        Rgba ringInk = tokens.InkRgba.WithAlpha(alpha);

        if (layout.IsMinimal)
        {
            float halfSpan = MinimalCornerArcSpanDeg * 0.5f;
            for (int i = 0; i < 4; i++)
            {
                float mid = 45f + i * 90f;
                DrawKeyedArc(b, cx, cy, r, mid - halfSpan, mid + halfSpan, 5, HudStroke.Hairline, ringInk);
            }
            return;
        }

        if (layout.DashedBrackets)
        {
            // Keyboard override: split each corner arc into two crisp dashed bracket segments.
            float halfGap = OverrideSubArcGapDeg * 0.5f;
            for (int i = 0; i < 4; i++)
            {
                float mid = 45f + i * 90f;
                DrawKeyedArc(b, cx, cy, r, mid - halfGap - OverrideSubArcSpanDeg, mid - halfGap, 3, HudStroke.Standard, ringInk);
                DrawKeyedArc(b, cx, cy, r, mid + halfGap, mid + halfGap + OverrideSubArcSpanDeg, 3, HudStroke.Standard, ringInk);
            }
        }
        else
        {
            float halfSpan = CornerArcSpanDeg * 0.5f;
            for (int i = 0; i < 4; i++)
            {
                float mid = 45f + i * 90f;
                DrawKeyedArc(b, cx, cy, r, mid - halfSpan, mid + halfSpan, 6, HudStroke.Standard, ringInk);
            }
        }

        Rgba cardinalInk = tokens.HiRgba.WithAlpha(Mathf.Clamp01(alpha * 1.05f));
        PaintCardinalTicks(b, cx, cy, r, cardinalInk);

        if (layout.ZoomStadia)
        {
            Rgba stadiaInk = tokens.HiRgba.WithAlpha(alpha * 0.85f);
            float rIn = r + ZoomStadiaInnerOffsetPx;
            float rOut = rIn + ZoomStadiaLenPx;
            for (int i = 0; i < 4; i++)
            {
                float rad = (45f + i * 90f) * Mathf.Deg2Rad;
                float cos = Mathf.Cos(rad);
                float sin = Mathf.Sin(rad);
                DrawKeyedLine(b, cx + cos * rIn, cy + sin * rIn, cx + cos * rOut, cy + sin * rOut, HudStroke.Hairline, stadiaInk, FeatherPx);
            }
        }
    }

    private static void PaintCardinalTicks(AvQuadBuffer b, float cx, float cy, float r, Rgba ink)
    {
        float inner = r - CardinalTickLenPx;
        DrawKeyedLine(b, cx + r, cy, cx + inner, cy, HudStroke.Hairline, ink, FeatherPx);
        DrawKeyedLine(b, cx - r, cy, cx - inner, cy, HudStroke.Hairline, ink, FeatherPx);
        DrawKeyedLine(b, cx, cy + r, cx, cy + inner, HudStroke.Hairline, ink, FeatherPx);
        DrawKeyedLine(b, cx, cy - r, cx, cy - inner, HudStroke.Hairline, ink, FeatherPx);
    }

    private static void PaintEnvelopeArcs(AvQuadBuffer b, in MouseAimHudLayout layout, in HudTokens tokens, float nvgScale)
    {
        float halfSpan = Mathf.Clamp(layout.EnvelopeArcSpanDeg * 0.5f, 2f, 30f);
        float alpha = layout.MasterAlpha * nvgScale;
        bool warning = layout.SaturationTier >= 2;
        Rgba arcInk = (warning ? tokens.WarningRgba : tokens.CautionRgba).WithAlpha(alpha);
        float width = warning ? HudStroke.Heavy : HudStroke.Standard;
        int segs = Mathf.Max(3, Mathf.CeilToInt(halfSpan * 2f / 8f));
        float cx = layout.ReticleX;
        float cy = layout.ReticleY;
        float r = layout.EnvelopeArcRadius;

        DrawKeyedArc(b, cx, cy, r, -halfSpan, halfSpan, segs, width, arcInk);
        DrawKeyedArc(b, cx, cy, r, 180f - halfSpan, 180f + halfSpan, segs, width, arcInk);

        // Colorblind-safe shape distinction: single tick at caution, double thickened ticks at warning.
        if (warning)
        {
            PaintOuterRadialTick(b, cx, cy, r, -6f, 5f, HudStroke.Standard, arcInk);
            PaintOuterRadialTick(b, cx, cy, r, 6f, 5f, HudStroke.Standard, arcInk);
            PaintOuterRadialTick(b, cx, cy, r, 174f, 5f, HudStroke.Standard, arcInk);
            PaintOuterRadialTick(b, cx, cy, r, 186f, 5f, HudStroke.Standard, arcInk);
        }
        else
        {
            PaintOuterRadialTick(b, cx, cy, r, 0f, 4f, HudStroke.Hairline, arcInk);
            PaintOuterRadialTick(b, cx, cy, r, 180f, 4f, HudStroke.Hairline, arcInk);
        }
    }

    private static void PaintOuterRadialTick(AvQuadBuffer b, float cx, float cy, float r, float angleDeg, float len, float width, Rgba ink)
    {
        float rad = angleDeg * Mathf.Deg2Rad;
        float cos = Mathf.Cos(rad);
        float sin = Mathf.Sin(rad);
        DrawKeyedLine(b, cx + cos * (r + 1f), cy + sin * (r + 1f), cx + cos * (r + 1f + len), cy + sin * (r + 1f + len), width, ink, FeatherPx);
    }

    private static void PaintStallChevron(AvQuadBuffer b, in MouseAimHudLayout layout, in HudTokens tokens, float nvgScale)
    {
        float alpha = layout.StallPulseAlpha * nvgScale;
        if (alpha <= 0.005f) return;

        Rgba warnInk = tokens.WarningRgba.WithAlpha(alpha);
        float cx = layout.ReticleX;
        float cy = layout.ReticleY - layout.ReticleRadius - 11f;
        DrawKeyedChevron(b, cx, cy, 8.5f, 90f, HudStroke.Heavy, warnInk);
    }

    private void UpdateLabels(in MouseAimHudLayout layout, in HudTokens tokens, float nvgScale, float halfW, float halfH)
    {
        float masterAlpha = layout.MasterAlpha * nvgScale;

        // 1. Off-screen degree readout.
        bool showAngle = layout.OffScreen;
        AvBind.Active(angleLabel, showAngle);
        float angleX = 0f;
        float angleY = 0f;
        if (showAngle && angleLabel != null)
        {
            int len = AvNumFormat.Write(angleScratch, 0, layout.OffBoreDeg, 0);
            if (hasDegreeGlyph && len < angleScratch.Length)
                angleScratch[len++] = '\u00b0';
            AvBind.Chars(angleLabel, angleScratch, len, ref lastAngleHash);

            float rad = layout.ChevronAngleDeg * Mathf.Deg2Rad;
            angleX = Mathf.Clamp(layout.ReticleX - Mathf.Cos(rad) * OffScreenLabelInsetPx, -halfW + TagMarginX, halfW - TagMarginX);
            angleY = Mathf.Clamp(layout.ReticleY - Mathf.Sin(rad) * OffScreenLabelInsetPx, -halfH + TagMarginY, halfH - TagMarginY);
            angleLabel.rectTransform.anchoredPosition = new Vector2(angleX, angleY);

            Color c = tokens.Hi.WithAlpha(masterAlpha);
            AvBind.Color(angleLabel, c);
        }

        // 2. Free-Look LOCK or Keyboard Override OVR tag.
        bool showStatus = layout.ShowFreeLookTag || layout.ShowOverrideTag;
        AvBind.Active(statusLabel, showStatus);
        if (showStatus && statusLabel != null)
        {
            int len;
            Color statusColor;
            if (layout.ShowFreeLookTag)
            {
                len = AvNumFormat.Append(statusScratch, 0, MfdStrings.Hud.MouseAimTagLock);
                statusColor = tokens.Hi.WithAlpha(masterAlpha);
            }
            else
            {
                len = AvNumFormat.Append(statusScratch, 0, MfdStrings.Hud.MouseAimTagOvrPrefix);
                if ((layout.OverrideAxes & MouseAimOverrideAxes.Pitch) != 0 && len < statusScratch.Length) statusScratch[len++] = 'P';
                if ((layout.OverrideAxes & MouseAimOverrideAxes.Roll) != 0 && len < statusScratch.Length) statusScratch[len++] = 'R';
                if ((layout.OverrideAxes & MouseAimOverrideAxes.Yaw) != 0 && len < statusScratch.Length) statusScratch[len++] = 'Y';
                statusColor = tokens.Caution.WithAlpha(masterAlpha);
            }
            AvBind.Chars(statusLabel, statusScratch, len, ref lastStatusHash);

            float sx;
            float sy;
            if (layout.OffScreen)
            {
                sx = angleX;
                sy = angleY > -halfH + TagMarginY + 20f ? angleY - 16f : angleY + 16f;
            }
            else if (layout.ShowStallCue)
            {
                sx = layout.ReticleX;
                sy = layout.ReticleY + layout.ReticleRadius + 16f;
            }
            else
            {
                sx = layout.ReticleX;
                sy = layout.ReticleY - layout.ReticleRadius - 16f;
            }

            statusLabel.rectTransform.anchoredPosition = new Vector2(
                Mathf.Clamp(sx, -halfW + TagMarginX, halfW - TagMarginX),
                Mathf.Clamp(sy, -halfH + TagMarginY, halfH - TagMarginY));
            AvBind.Color(statusLabel, statusColor);
        }

        // 3. Steady STALL micro-tag (text never blinks; only the chevron pulses at onset).
        bool showStall = layout.ShowStallCue;
        AvBind.Active(stallLabel, showStall);
        if (showStall && stallLabel != null)
        {
            AvBind.Text(stallLabel, MfdStrings.Hud.MouseAimTagStall);
            float sy = Mathf.Clamp(layout.ReticleY - layout.ReticleRadius - 26f, -halfH + TagMarginY, halfH - TagMarginY);
            float sx = Mathf.Clamp(layout.ReticleX, -halfW + TagMarginX, halfW - TagMarginX);
            stallLabel.rectTransform.anchoredPosition = new Vector2(sx, sy);
            AvBind.Color(stallLabel, tokens.Warning.WithAlpha(masterAlpha));
        }
    }

    private static Rgba KeyColor(Rgba fg) => HudPlate.Key.WithAlpha(HudPlate.Key.A * fg.A);

    private static void DrawKeyedLine(AvQuadBuffer b, float ax, float ay, float bx, float by, float width, Rgba fg, float feather)
    {
        float dx = bx - ax;
        float dy = by - ay;
        float len = Mathf.Sqrt(dx * dx + dy * dy);
        if (!(len > 1e-4f)) return;

        float ex = dx / len * (HudPlate.KeyExtra * 0.5f);
        float ey = dy / len * (HudPlate.KeyExtra * 0.5f);
        AvStrokes.Line(b, ax - ex, ay - ey, bx + ex, by + ey, width + HudPlate.KeyExtra, KeyColor(fg), 0f);
        AvStrokes.Line(b, ax, ay, bx, by, width, fg, feather);
    }

    private static void DrawKeyedArc(AvQuadBuffer b, float cx, float cy, float radius, float fromDeg, float toDeg, int segs, float width, Rgba fg)
    {
        float padDeg = (HudPlate.KeyExtra * 0.5f) / Mathf.Max(radius, 4f) * Mathf.Rad2Deg;
        AvStrokes.Arc(b, cx, cy, radius, fromDeg - padDeg, toDeg + padDeg, segs, width + HudPlate.KeyExtra, KeyColor(fg), 0f);
        AvStrokes.Arc(b, cx, cy, radius, fromDeg, toDeg, segs, width, fg, FeatherPx);
    }

    private static void DrawKeyedDashedRing(AvQuadBuffer b, float cx, float cy, float radius, int dashes, float dutyCycle, float width, Rgba fg)
    {
        AvStrokes.DashedRing(b, cx, cy, radius, dashes, dutyCycle, width + HudPlate.KeyExtra, KeyColor(fg), 0f);
        AvStrokes.DashedRing(b, cx, cy, radius, dashes, dutyCycle, width, fg, 0f);
    }

    private static void DrawKeyedDashedLine(AvQuadBuffer b, float ax, float ay, float bx, float by, float dash, float gap, float width, Rgba fg, float offset)
    {
        AvStrokes.DashedLine(b, ax, ay, bx, by, dash, gap, width + HudPlate.KeyExtra, KeyColor(fg), offset);
        AvStrokes.DashedLine(b, ax, ay, bx, by, dash, gap, width, fg, offset);
    }

    private static void DrawKeyedChevron(AvQuadBuffer b, float cx, float cy, float size, float angleDeg, float width, Rgba fg)
    {
        AvStrokes.Chevron(b, cx, cy, size, angleDeg, width + HudPlate.KeyExtra, KeyColor(fg));
        AvStrokes.Chevron(b, cx, cy, size, angleDeg, width, fg);
    }

    private bool EnsureUi()
    {
        if (host != null && host.Root != null && host.Canvas != null && vector != null)
        {
            if (!usingVanillaFont && Time.unscaledTime >= nextFontAttempt)
                TryUpgradeFont();
            return true;
        }

        DestroyUi();

        ResolveFont(out TMP_FontAsset font, out Material mat, out bool vanilla);
        usingVanillaFont = vanilla;
        hasDegreeGlyph = font != null && font.HasCharacter('\u00b0', searchFallbacks: true);
        nextFontAttempt = Time.unscaledTime + FontRetryIntervalS;

        host = AvHudHost.Create("BoscaliMouseAimHud", null, HudSortingOrder);
        host.SetVisible(false);

        RectTransform center = HudUi.CenterHolder(host.Motion, "MouseAimCenter");
        vector = AvVector.Create(center, "MouseAimReticle", BufferCapacity);
        angleLabel = MakeLabel(center, "AngleTag", font, mat);
        statusLabel = MakeLabel(center, "StatusTag", font, mat);
        stallLabel = MakeLabel(center, "StallTag", font, mat);
        return true;
    }

    private void TryUpgradeFont()
    {
        nextFontAttempt = Time.unscaledTime + FontRetryIntervalS;
        if (!VanillaHudStyle.TryHudFont(out TMP_FontAsset font, out Material mat) || font == null) return;

        Material resolvedMat = mat != null ? mat : font.material;
        usingVanillaFont = true;
        hasDegreeGlyph = font.HasCharacter('\u00b0', searchFallbacks: true);
        lastAngleHash = 0UL;

        ApplyFont(angleLabel, font, resolvedMat);
        ApplyFont(statusLabel, font, resolvedMat);
        ApplyFont(stallLabel, font, resolvedMat);
    }

    private static void ResolveFont(out TMP_FontAsset font, out Material material, out bool vanilla)
    {
        if (VanillaHudStyle.TryHudFont(out font, out Material hudMat) && font != null)
        {
            material = hudMat != null ? hudMat : font.material;
            vanilla = true;
            return;
        }

        font = AvType.Face(AvFace.Mono);
        material = font != null ? font.material : null;
        vanilla = false;
    }

    private static TextMeshProUGUI MakeLabel(RectTransform parent, string name, TMP_FontAsset font, Material material)
    {
        TextMeshProUGUI text = HudText.Make(parent, name, font, material, TextAlignmentOptions.Center, TagFontSize);
        RectTransform rt = text.rectTransform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(124f, 22f);
        text.characterSpacing = 1.5f;
        text.richText = false;
        text.fontStyle = FontStyles.Bold;
        text.gameObject.SetActive(false);
        return text;
    }

    private static void ApplyFont(TextMeshProUGUI label, TMP_FontAsset font, Material material)
    {
        if (label == null || font == null) return;
        label.font = font;
        if (material != null) label.fontSharedMaterial = material;
    }

    private void Hide()
    {
        if (!visible) return;
        visible = false;

        if (vector != null && vector.Buffer != null)
        {
            vector.Buffer.Clear();
            vector.Commit();
        }
        AvBind.Active(angleLabel, false);
        AvBind.Active(statusLabel, false);
        AvBind.Active(stallLabel, false);

        if (host != null && host.Canvas != null)
            host.SetVisible(false);
    }

    private void DestroyUi()
    {
        visible = false;
        if (host != null)
            host.Destroy();
        host = null;
        vector = null;
        angleLabel = null;
        statusLabel = null;
        stallLabel = null;
        usingVanillaFont = false;
        hasDegreeGlyph = false;
        nextFontAttempt = 0f;
        lastAngleHash = 0UL;
        lastStatusHash = 0UL;
    }
}
