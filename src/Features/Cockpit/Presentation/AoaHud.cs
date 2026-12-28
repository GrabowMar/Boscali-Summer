using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Runtime;
using TMPro;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// Draws the angle of attack (AoA) gauge beside the HUD centre with limiter, AOA OVRD and energy bleed, and the dashed
/// tether from nose to flight path, for aircraft with an AoA limiter.
/// </summary>
internal sealed class AoaHud
{
    private const int GaugeQuads = 320;
    private const int TetherQuads = 128;

    private const float ColLeft = -16f;
    private const float BadgeW = 74f;
    private const float BadgeH = 20f;
    private const float BadgeMidX = ColLeft + BadgeW * 0.5f;
    private const float LimitY = 38f;
    private const float AlphaY = 15f;
    private const float RuleY = 2f;
    private const float BadgeMidY = -13f;
    private const float BarBottomY = -37f;
    private const float BarH = 4f;
    private const float BarCaptionY = -46f;

    private RectTransform canvasRoot, measureRoot, root, holder;
    private CanvasGroup group;
    private AvVector gaugeMesh;
    private ScopeText gaugeText;

    private RectTransform tetherRoot;
    private AvVector tetherMesh;

    private readonly List<AoADisplay> aoaDisplays = new List<AoADisplay>(2);
    private readonly Vector3[] corners = new Vector3[4];
    private readonly char[] scratch = new char[24];
    private FlightHud aoaScanOwner;
    private AoADisplay cachedAoaDisplay;
    private float nextAoaScan;

    private bool hasAlphaGlyph;
    private float lastK, tetherLastK;
    private float shiftX, shiftY, shiftK;
    private float placedX = float.NaN, placedY = float.NaN;
    private int drawnSig = int.MinValue;
    private bool gaugeActive, tetherActive;
    private bool lastWant;

    public bool Ensure()
    {
        FlightHud flightHud = SceneSingleton<FlightHud>.i;
        Canvas canvas = flightHud != null ? flightHud.canvas : null;
        Transform hudCenter = flightHud != null ? flightHud.GetHUDCenter() : null;
        if (canvas == null || hudCenter == null) return false;

        bool gaugeOk = root != null && canvasRoot == canvas.transform && measureRoot == hudCenter;
        if (!gaugeOk)
        {
            DestroyGauge();
            canvasRoot = (RectTransform)canvas.transform;
            measureRoot = hudCenter as RectTransform;
            if (measureRoot == null) return false;

            if (!VanillaHudStyle.TryNativeAdditiveFont(out TMP_FontAsset font, out Material fontMaterial))
                VanillaHudStyle.TryHudFont(out font, out fontMaterial);
            hasAlphaGlyph = font != null && font.HasCharacter('\u03b1', searchFallbacks: true);

            root = HudUi.CenterHolder(measureRoot, "BoscaliAoaHud");
            group = HudUi.QuietGroup(root.gameObject);
            holder = HudUi.CenterHolder(root, "Gauge");
            gaugeMesh = AvVector.Create(holder, "Strokes", GaugeQuads);
            gaugeText = new ScopeText(HudUi.CenterHolder(holder, "Words"), font, fontMaterial);
            root.gameObject.SetActive(false);
            gaugeActive = false;
            lastK = 0f;
            placedX = placedY = float.NaN;
            drawnSig = int.MinValue;
        }

        if (HudLayer.Ensure() && HudLayer.Motion != null && (tetherRoot == null || tetherRoot.parent != HudLayer.Motion))
        {
            if (tetherRoot != null) UnityEngine.Object.Destroy(tetherRoot.gameObject);
            tetherRoot = HudUi.CenterHolder(HudLayer.Motion, "BoscaliAoaTether");
            tetherMesh = AvVector.Create(tetherRoot, "Lines", TetherQuads, HudGlow.Stroke, HudGlow.Alpha);
            tetherRoot.gameObject.SetActive(false);
            tetherActive = false;
            tetherLastK = 0f;
        }

        return true;
    }

    public void Frame(bool want, Aircraft aircraft, BoardDeclutter declutter, float now)
    {
        lastWant = false;
        if (!want || aircraft == null || !AircraftCapabilityState.Aoa.Fitted || !AircraftCapabilityState.Aoa.TryRead(out AoaTelemetry t) || !t.Fitted)
        {
            Down();
            return;
        }
        if (!Ensure()) { Down(); return; }

        CameraStateManager cams = SceneSingleton<CameraStateManager>.i;
        Camera cam = cams != null ? cams.mainCamera : null;
        Vector3 bore = aircraft.cockpit != null ? aircraft.cockpit.transform.forward : aircraft.transform.forward;
        if (cam != null && Vector3.Dot(cam.transform.forward, bore) <= 0.15f) { Down(); return; }

        HeadMountedDisplay hmd = SceneSingleton<HeadMountedDisplay>.i;
        if (hmd != null && hmd.horizon != null && hmd.horizon.gameObject.activeInHierarchy) { Down(); return; }

        lastWant = true;

        if (!AoaHudMath.ShowUnderDeclutter(declutter, t))
        {
            SetGaugeVisible(false);
            return;
        }

        float k = canvasRoot.rect.height / 1080f;
        if (!(k > 0.01f)) { SetGaugeVisible(false); return; }
        if (k != lastK)
        {
            root.localScale = new Vector3(k, k, 1f);
            lastK = k;
        }

        float anchorX = AoaHudMath.DefaultAnchorX;
        float anchorY = AoaHudMath.ClampAnchorY(MeasureNativeAoaBottomY(k, out bool hasAoaBottom), hasAoaBottom);
        if (placedX != anchorX || placedY != anchorY)
        {
            holder.anchoredPosition = new Vector2(anchorX, anchorY);
            placedX = anchorX;
            placedY = anchorY;
        }

        VanillaHudStyle.Palette palette = VanillaHudStyle.Colours;
        bool calm = AvMotion.ReducedMotion;
        float pulse = t.OverrideEngaged ? AoaHudMath.PulseAlpha(now, calm) : 1f;
        int pulseBucket = t.OverrideEngaged && !calm ? Mathf.RoundToInt(pulse * 12f) : 12;

        int alphaQ = Mathf.RoundToInt((float.IsFinite(t.AlphaDeg) ? t.AlphaDeg : 0f) * 10f);
        int limQ = Mathf.RoundToInt(AoaHudMath.SafeLimiter(t.LimiterDeg));
        int ceilQ = Mathf.RoundToInt(AoaHudMath.SafeCeiling(t.OverrideCeilingDeg, t.LimiterDeg));
        int critQ = Mathf.RoundToInt(AoaHudMath.SafeCrit(t.AlphaCritDeg, t.LimiterDeg));
        int bleedQ = Mathf.RoundToInt(Mathf.Clamp01(t.EnergyBleed01) * 50f);
        int buffetQ = Mathf.RoundToInt(Mathf.Clamp01(t.Buffet01) * 50f);
        int recQ = Mathf.RoundToInt(Mathf.Clamp01(t.Recovery01) * 50f);
        int flags = (t.OverrideEngaged ? 1 : 0) | (t.InPostStall ? 2 : 0) | (t.Recovering ? 4 : 0) | (t.Airborne ? 8 : 0);

        Color32 cOk = palette.AllClear, cWarn = palette.Warning, cAlert = palette.Alert, cHi = VanillaHudStyle.InkHi;
        int colourKey = Pack(cOk) ^ (Pack(cWarn) * 31) ^ (Pack(cAlert) * 131) ^ (Pack(cHi) * 521);
        int sig = Mix(alphaQ, limQ, ceilQ, critQ, bleedQ * 64 + buffetQ, recQ * 16 + flags, pulseBucket, colourKey);

        if (sig != drawnSig)
        {
            PaintGauge(in t, palette, pulse);
            drawnSig = sig;
        }

        SetGaugeVisible(!gaugeMesh.Buffer.Overflowed);
    }

    public void PaintTether(Aircraft aircraft, float now, in HudView view)
    {
        if (tetherRoot == null || tetherMesh == null) return;
        if (!lastWant || aircraft == null || aircraft.disabled || !IsCockpitFirstPerson() || !view.Valid)
        {
            HideTether();
            return;
        }
        if (!AircraftCapabilityState.Aoa.Fitted || !AircraftCapabilityState.Aoa.TryRead(out AoaTelemetry t) || !t.Fitted)
        {
            HideTether();
            return;
        }

        float absAlpha = float.IsFinite(t.AlphaDeg) ? Mathf.Abs(t.AlphaDeg) : 0f;
        Rigidbody rb = aircraft.rb;
        if (!t.OverrideEngaged || absAlpha <= AoaHudMath.TetherMinAlphaDeg || rb == null)
        {
            HideTether();
            return;
        }

        Vector3 vel = rb.linearVelocity;
        if (vel.sqrMagnitude <= AoaHudMath.TetherMinSpeedMps * AoaHudMath.TetherMinSpeedMps)
        {
            HideTether();
            return;
        }

        float k = view.CanvasSize.y / 1080f;
        if (!(k > 0.01f)) { HideTether(); return; }
        if (k != tetherLastK)
        {
            tetherRoot.localScale = new Vector3(k, k, 1f);
            tetherLastK = k;
        }

        Vector3 pos = aircraft.transform.position;
        Vector3 noseWorld = pos + aircraft.transform.forward * 4000f;
        Vector3 fpvWorld = pos + vel.normalized * 4000f;

        bool noseOn = view.Project(noseWorld, out Vector2 noseProj);
        bool fpvOn = view.Project(fpvWorld, out Vector2 fpvProj);

        float halfW = view.CanvasSize.x / k * 0.5f;
        float halfH = 540f;
        bool noseInBounds = noseOn && Mathf.Abs(noseProj.x / k) <= halfW && Mathf.Abs(noseProj.y / k) <= halfH;
        bool fpvInBounds = fpvOn && Mathf.Abs(fpvProj.x / k) <= halfW && Mathf.Abs(fpvProj.y / k) <= halfH;

        float nx, ny, fx, fy;
        bool fpvClipped = false;
        if (noseInBounds && fpvInBounds)
        {
            nx = noseProj.x / k;
            ny = noseProj.y / k;
            fx = fpvProj.x / k;
            fy = fpvProj.y / k;
        }
        else if (view.Clip(noseWorld, fpvWorld, out Vector2 ca, out Vector2 cb))
        {
            nx = ca.x / k;
            ny = ca.y / k;
            fx = cb.x / k;
            fy = cb.y / k;
            fpvClipped = !fpvInBounds;
            if (fpvClipped)
                AoaHudMath.ClampEndpointToBox(nx, ny, ref fx, ref fy, halfW - 20f, halfH - 20f);
        }
        else
        {
            HideTether();
            return;
        }

        VanillaHudStyle.Palette palette = VanillaHudStyle.Colours;
        float tetherAlpha = AoaHudMath.TetherAlpha(absAlpha);
        bool postStall = t.InPostStall || absAlpha >= AoaHudMath.SafeLimiter(t.LimiterDeg);
        Rgba ink = (postStall ? palette.Alert : palette.Warning).ToRgba().WithAlpha(tetherAlpha);
        Rgba hi = VanillaHudStyle.InkHi.ToRgba().WithAlpha(tetherAlpha);

        AvQuadBuffer b = tetherMesh.Buffer;
        b.Clear();

        if (AoaHudMath.TrimSegment(nx, ny, fx, fy,
                noseInBounds ? AoaHudMath.TetherNoseTrimPx : 4f,
                fpvClipped ? 14f : AoaHudMath.TetherFpvTrimPx,
                out float x0, out float y0, out float x1, out float y1))
        {
            float dashOffset = AvMotion.ReducedMotion ? 0f : (now * 24f) % 15f;
            AvStrokes.DashedLine(b, x0, y0, x1, y1, 9f, 6f, HudStroke.Standard, ink, dashOffset);
        }

        if (noseInBounds)
        {
            // Open side brackets around boresight so native gun pipper / waterline stays unobstructed.
            const float bw = 11f, bh = 6f;
            AvStrokes.Line(b, nx - bw, ny - bh, nx - bw, ny + bh, HudStroke.Hairline, hi);
            AvStrokes.Line(b, nx - bw, ny + bh, nx - bw + 4f, ny + bh, HudStroke.Hairline, hi);
            AvStrokes.Line(b, nx - bw, ny - bh, nx - bw + 4f, ny - bh, HudStroke.Hairline, hi);
            AvStrokes.Line(b, nx + bw, ny - bh, nx + bw, ny + bh, HudStroke.Hairline, hi);
            AvStrokes.Line(b, nx + bw, ny + bh, nx + bw - 4f, ny + bh, HudStroke.Hairline, hi);
            AvStrokes.Line(b, nx + bw, ny - bh, nx + bw - 4f, ny - bh, HudStroke.Hairline, hi);
        }

        if (fpvClipped)
        {
            float angle = Mathf.Atan2(fy - ny, fx - nx) * Mathf.Rad2Deg;
            AvStrokes.Chevron(b, fx, fy, 10f, angle, HudStroke.Standard, ink);
        }
        else if (fpvInBounds)
        {
            AvStrokes.Diamond(b, fx, fy, 7.5f, HudStroke.Standard, ink);
            AvStrokes.Bracket(b, fx - 12f, fy - 12f, 24f, 24f, 5f, HudStroke.Hairline, ink.WithAlpha(tetherAlpha * 0.75f));
        }

        BufferGuard.Check(b, "aoa tether");
        tetherMesh.Commit();
        SetTetherVisible(!b.Overflowed);
    }

    private void PaintGauge(in AoaTelemetry t, in VanillaHudStyle.Palette palette, float pulse)
    {
        float lim = AoaHudMath.SafeLimiter(t.LimiterDeg);
        float ceil = AoaHudMath.SafeCeiling(t.OverrideCeilingDeg, lim);
        float crit = AoaHudMath.SafeCrit(t.AlphaCritDeg, lim);
        float alphaDeg = float.IsFinite(t.AlphaDeg) ? t.AlphaDeg : 0f;
        float alphaFrac = AoaHudMath.AlphaToFraction(alphaDeg, lim, ceil);

        AoaHudTone tone = AoaHudMath.ToneOf(t);
        Color toneColor = tone == AoaHudTone.Alert ? palette.Alert
            : tone == AoaHudTone.Warning ? palette.Warning
            : palette.AllClear;
        Color hiColor = VanillaHudStyle.InkHi;

        Rgba okRgba = palette.AllClear.ToRgba();
        Rgba warnRgba = palette.Warning.ToRgba();
        Rgba alertRgba = palette.Alert.ToRgba();
        Rgba toneRgba = toneColor.ToRgba();
        Rgba hiRgba = hiColor.ToRgba();
        Rgba trackRgba = okRgba.WithAlpha(FlightArcs.UnlitAlpha * 0.75f);
        Rgba dimRgba = okRgba.WithAlpha(HudInk.LineLow);

        AvQuadBuffer b = gaugeMesh.Buffer;
        b.Clear();

        float cx = AoaHudMath.ArcCenterX;
        float cy = AoaHudMath.ArcCenterY;
        float r = AoaHudMath.ArcRadius;

        // 1. Background rail for carefree zone (0 .. LimiterDeg).
        float limAngle = AoaHudMath.FractionToAngleDeg(AoaHudMath.CarefreeShare);
        DrawArcBand(b, cx, cy, r, AoaHudMath.ArcBottomDeg, limAngle, FlightArcs.UnlitWidth, trackRgba);

        // 2. Post-stall over-alpha zone (LimiterDeg .. OverrideCeilingDeg): shaded rail + hatch ticks.
        Rgba overZoneRgba = t.OverrideEngaged
            ? alertRgba.WithAlpha(0.70f)
            : warnRgba.WithAlpha(0.26f);
        DrawArcBand(b, cx, cy, r, limAngle, AoaHudMath.ArcTopDeg, t.OverrideEngaged ? FlightArcs.UnlitWidth * 1.4f : FlightArcs.UnlitWidth, overZoneRgba);
        DrawArcBand(b, cx, cy, r - 4.5f, limAngle, AoaHudMath.ArcTopDeg, 5f,
            t.OverrideEngaged ? alertRgba.WithAlpha(0.18f) : warnRgba.WithAlpha(0.08f));

        // Subtle hatch ticks across the post-stall band.
        const int hatches = 5;
        for (int i = 1; i <= hatches; i++)
        {
            float hf = AoaHudMath.CarefreeShare + (1f - AoaHudMath.CarefreeShare) * (i / (float)(hatches + 1));
            float ha = AoaHudMath.FractionToAngleDeg(hf) * Mathf.Deg2Rad;
            float cos = Mathf.Cos(ha), sin = Mathf.Sin(ha);
            float rIn = r - 7f, rOut = r - 1.5f;
            AvStrokes.Line(b, cx + rIn * cos, cy + rIn * sin, cx + rOut * cos, cy + rOut * sin,
                HudStroke.Hairline, t.OverrideEngaged ? alertRgba.WithAlpha(0.65f) : dimRgba);
        }

        // 3. Live feathered AoA fill arc from 0 to current alpha.
        if (alphaFrac > 0.005f)
        {
            float curAngle = AoaHudMath.FractionToAngleDeg(alphaFrac);
            if (alphaFrac <= AoaHudMath.CarefreeShare)
            {
                DrawArcBand(b, cx, cy, r, AoaHudMath.ArcBottomDeg, curAngle, FlightArcs.LitWidth, toneRgba);
            }
            else
            {
                DrawArcBand(b, cx, cy, r, AoaHudMath.ArcBottomDeg, limAngle, FlightArcs.LitWidth,
                    t.OverrideEngaged ? warnRgba : toneRgba);
                DrawArcBand(b, cx, cy, r, limAngle, curAngle, FlightArcs.LitWidth * 1.15f, alertRgba);
            }
        }

        // 4. Scale reference ticks: 0 deg bottom cap, optimal lift chevron (~9 deg), crit stall tick, limiter wall, max cap.
        DrawRadialTick(b, cx, cy, r, AoaHudMath.ArcBottomDeg, -5f, 3f, HudStroke.Hairline, trackRgba);
        DrawRadialTick(b, cx, cy, r, AoaHudMath.ArcTopDeg, -5f, 3f, HudStroke.Hairline, overZoneRgba);

        // Optimal lift / on-speed chevron on inner side of arc.
        float optFrac = AoaHudMath.AlphaToFraction(AoaHudMath.OptimalLiftDeg, lim, ceil);
        float optAngle = AoaHudMath.FractionToAngleDeg(optFrac);
        float optRad = optAngle * Mathf.Deg2Rad;
        float optPx = cx + (r - 8f) * Mathf.Cos(optRad);
        float optPy = cy + (r - 8f) * Mathf.Sin(optRad);
        AvStrokes.Chevron(b, optPx, optPy, 6.5f, optAngle, HudStroke.Standard, okRgba.WithAlpha(0.85f));

        // Critical stall onset tick (inner edge).
        float critAngle = AoaHudMath.FractionToAngleDeg(AoaHudMath.AlphaToFraction(crit, lim, ceil));
        DrawRadialTick(b, cx, cy, r, critAngle, -6f, -1f, HudStroke.Hairline, warnRgba.WithAlpha(0.8f));

        // Limiter ceiling crossing tick (bold across arc).
        Rgba limTickColor = t.OverrideEngaged ? warnRgba : (alphaDeg >= lim * 0.90f ? warnRgba : hiRgba);
        DrawRadialTick(b, cx, cy, r, limAngle, -6f, 6f, HudStroke.Heavy, limTickColor);

        // 5. Moving live AoA pointer needle + outer chevron.
        float ptrAngle = AoaHudMath.FractionToAngleDeg(alphaFrac);
        float ptrRad = ptrAngle * Mathf.Deg2Rad;
        float pCos = Mathf.Cos(ptrRad), pSin = Mathf.Sin(ptrRad);
        Rgba ptrColor = alphaFrac > AoaHudMath.CarefreeShare ? alertRgba : (tone == AoaHudTone.Warning ? warnRgba : hiRgba);
        AvStrokes.Line(b, cx + (r - 2f) * pCos, cy + (r - 2f) * pSin, cx + (r + 8f) * pCos, cy + (r + 8f) * pSin,
            HudStroke.Heavy, ptrColor, FlightArcs.Feather);
        AvStrokes.Chevron(b, cx + (r + 11f) * pCos, cy + (r + 11f) * pSin, 6f, ptrAngle - 180f, HudStroke.Standard, ptrColor);

        // Subtle negative-AoA caret at bottom end if pushing negative G.
        if (alphaDeg < -1.5f)
        {
            float botRad = AoaHudMath.ArcBottomDeg * Mathf.Deg2Rad;
            AvStrokes.Chevron(b, cx + r * Mathf.Cos(botRad), cy + r * Mathf.Sin(botRad) - 6f, 5.5f, -90f, HudStroke.Standard, warnRgba);
        }

        // 6. Divider rule beneath live alpha readout.
        AvStrokes.Line(b, ColLeft, RuleY, ColLeft + BadgeW, RuleY, HudStroke.Hairline, toneRgba.WithAlpha(HudInk.LineMid));

        // 7. Mode annunciator frame (AOA LIM / AOA OVRD / RECOV).
        float badgeBottom = BadgeMidY - BadgeH * 0.5f;
        if (t.OverrideEngaged)
        {
            Rgba ovrdInk = alertRgba.WithAlpha(pulse);
            AvStrokes.Fill(b, ColLeft, badgeBottom, BadgeW, BadgeH, alertRgba.WithAlpha(0.16f * pulse));
            AvStrokes.Bracket(b, ColLeft, badgeBottom, BadgeW, BadgeH, 5.5f, HudStroke.Standard, ovrdInk);
        }
        else if (t.Recovering)
        {
            AvStrokes.Fill(b, ColLeft, badgeBottom, BadgeW, BadgeH, warnRgba.WithAlpha(0.12f));
            AvStrokes.Bracket(b, ColLeft, badgeBottom, BadgeW, BadgeH, 5f, HudStroke.Standard, warnRgba);
        }
        else
        {
            // Clean minimalist carefree edge ticks.
            Rgba limFrame = toneRgba.WithAlpha(HudInk.LineLow);
            AvStrokes.Line(b, ColLeft, badgeBottom, ColLeft, badgeBottom + BadgeH, HudStroke.Hairline, limFrame);
            AvStrokes.Line(b, ColLeft + BadgeW, badgeBottom, ColLeft + BadgeW, badgeBottom + BadgeH, HudStroke.Hairline, limFrame);
        }

        // 8. Sleek Energy-Bleed / Buffet / Recovery bar.
        bool showBar = t.OverrideEngaged || t.Recovering || t.EnergyBleed01 > 0.02f || t.Buffet01 > 0.05f;
        float barFill = 0f;
        string barWord = null;
        if (showBar)
        {
            float bleed = Mathf.Clamp01(t.EnergyBleed01);
            float buffet = Mathf.Clamp01(t.Buffet01);
            float rec = t.Recovering ? Mathf.Clamp01(t.Recovery01) : 0f;
            if (bleed >= 0.06f)
            {
                barFill = bleed;
                barWord = "BLEED";
            }
            else if (t.Recovering && rec > 0.02f)
            {
                barFill = rec;
                barWord = "RECOV";
            }
            else if (buffet >= 0.08f)
            {
                barFill = buffet;
                barWord = "BUFFET";
            }
            else
            {
                barFill = Mathf.Max(bleed, buffet * 0.5f);
                barWord = "ENERGY";
            }

            Rgba barColor = bleed >= 0.35f || t.InPostStall ? alertRgba : warnRgba;
            AvStrokes.Fill(b, ColLeft, BarBottomY, BadgeW, BarH, dimRgba);
            if (barFill > 0.01f)
                AvStrokes.Fill(b, ColLeft, BarBottomY, BadgeW * barFill, BarH, barColor);
            AvStrokes.Line(b, ColLeft, BarBottomY - 2f, ColLeft, BarBottomY + BarH + 2f, HudStroke.Hairline, barColor.WithAlpha(HudInk.LineMid));
            AvStrokes.Line(b, ColLeft + BadgeW, BarBottomY - 2f, ColLeft + BadgeW, BarBottomY + BarH + 2f, HudStroke.Hairline, barColor.WithAlpha(HudInk.LineMid));
        }

        BufferGuard.Check(b, "aoa gauge");
        gaugeMesh.Commit();

        // Text layer (ScopeText expects Y-down, so negate Unity +Y-up coordinates).
        ScopeText text = gaugeText;
        text.Begin();

        int limLen = AoaHudMath.FormatLimit(scratch, t.OverrideEngaged, lim, ceil);
        Color limLabelColor = t.OverrideEngaged ? palette.Alert : palette.AllClear.WithAlpha(HudInk.LineMid);
        text.Draw(new ReadOnlySpan<char>(scratch, 0, limLen), ColLeft, -LimitY, HudType.Label, ScopeAlign.Left, limLabelColor, t.OverrideEngaged);

        int alphaLen = AoaHudMath.FormatAlpha(scratch, alphaDeg, hasAlphaGlyph);
        Color alphaColor = tone == AoaHudTone.Alert ? palette.Alert
            : tone == AoaHudTone.Warning ? palette.Warning
            : hiColor;
        text.Draw(new ReadOnlySpan<char>(scratch, 0, alphaLen), ColLeft, -AlphaY, HudType.Value, ScopeAlign.Left, alphaColor, true);

        if (t.OverrideEngaged)
        {
            text.Draw("AOA OVRD".AsSpan(), BadgeMidX, -BadgeMidY, HudType.Label, ScopeAlign.Center, palette.Alert.WithAlpha(pulse), true);
        }
        else if (t.Recovering)
        {
            text.Draw("RECOV".AsSpan(), BadgeMidX, -BadgeMidY, HudType.Label, ScopeAlign.Center, palette.Warning, true);
        }
        else
        {
            text.Draw("AOA LIM".AsSpan(), BadgeMidX, -BadgeMidY, HudType.Label, ScopeAlign.Center, toneColor, false);
        }

        if (showBar && barWord != null)
        {
            Color capColor = t.InPostStall || t.EnergyBleed01 >= 0.35f ? palette.Alert : palette.Warning;
            text.Draw(barWord.AsSpan(), ColLeft, -BarCaptionY, HudType.Label, ScopeAlign.Left, capColor, false);
        }

        text.End();
    }

    private static void DrawArcBand(AvQuadBuffer b, float cx, float cy, float radius, float fromDeg, float toDeg, float width, Rgba c)
    {
        float span = Mathf.Abs(toDeg - fromDeg);
        if (span < 0.05f) return;
        float lo = fromDeg < toDeg ? fromDeg : toDeg;
        float hi = fromDeg < toDeg ? toDeg : fromDeg;
        int steps = Mathf.Max(2, Mathf.CeilToInt(span / 2.2f));
        AvStrokes.Arc(b, cx, cy, radius, lo, hi, steps, width, c, FlightArcs.Feather);
    }

    private static void DrawRadialTick(AvQuadBuffer b, float cx, float cy, float radius, float angleDeg, float inOffset, float outOffset, float width, Rgba c)
    {
        float rad = angleDeg * Mathf.Deg2Rad;
        float cos = Mathf.Cos(rad), sin = Mathf.Sin(rad);
        AvStrokes.Line(b,
            cx + (radius + inOffset) * cos, cy + (radius + inOffset) * sin,
            cx + (radius + outOffset) * cos, cy + (radius + outOffset) * sin,
            width, c, FlightArcs.Feather);
    }

    private float MeasureNativeAoaBottomY(float k, out bool valid)
    {
        valid = false;
        FlightHud hud = SceneSingleton<FlightHud>.i;
        if (hud == null || measureRoot == null) return 0f;

        if (aoaScanOwner != hud || (cachedAoaDisplay == null && Time.unscaledTime >= nextAoaScan))
        {
            aoaScanOwner = hud;
            nextAoaScan = Time.unscaledTime + 0.5f;
            cachedAoaDisplay = null;
            aoaDisplays.Clear();
            hud.GetComponentsInChildren(false, aoaDisplays);
            if (aoaDisplays.Count > 0) cachedAoaDisplay = aoaDisplays[0];
            aoaDisplays.Clear();
        }

        if (cachedAoaDisplay == null || cachedAoaDisplay.AoAText == null || !cachedAoaDisplay.AoAText.gameObject.activeInHierarchy)
            return 0f;

        cachedAoaDisplay.AoAText.rectTransform.GetWorldCorners(corners);
        float minY = float.PositiveInfinity;
        float minX = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;
        for (int i = 0; i < 4; i++)
        {
            Vector3 local = measureRoot.InverseTransformPoint(corners[i]);
            if (local.y < minY) minY = local.y;
            if (local.x < minX) minX = local.x;
            if (local.x > maxX) maxX = local.x;
        }
        float leftRef = minX / k;
        float rightRef = maxX / k;
        // Only nudge vertically below AoADisplay if its horizontal span overlaps AoaHud [-311, -207].
        if (!float.IsFinite(minY) || !float.IsFinite(leftRef) || !float.IsFinite(rightRef) || leftRef > -199f || rightRef < -319f)
            return 0f;
        valid = true;
        return minY / k;
    }

    private static bool IsCockpitFirstPerson()
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null || cam.currentState != cam.cockpitState) return false;
        if (ExternalHudEnabler.IsOwnAircraftExternalView(out _)) return false;
        if (MissileCam.IsOwnMissileView(out _, out _)) return false;
        return true;
    }

    private static int Pack(Color32 c) => (c.r << 16) | (c.g << 8) | c.b;

    private static int Mix(int a, int b, int c, int d, int e, int f, int g, int h)
    {
        unchecked
        {
            int x = a;
            x = x * 31 + b;
            x = x * 31 + c;
            x = x * 31 + d;
            x = x * 31 + e;
            x = x * 31 + f;
            x = x * 31 + g;
            x = x * 31 + h;
            return x;
        }
    }

    public void ApplyFx(float alpha, float x, float y)
    {
        if (root == null) return;
        if (group != null && group.alpha != alpha) group.alpha = alpha;
        if (shiftX != x || shiftY != y || shiftK != lastK)
        {
            shiftX = x;
            shiftY = y;
            shiftK = lastK;
            root.anchoredPosition = new Vector2(x, y) * (lastK > 0.01f ? lastK : 1f);
        }
    }

    private void SetGaugeVisible(bool on)
    {
        if (root == null || gaugeActive == on) return;
        gaugeActive = on;
        root.gameObject.SetActive(on);
    }

    private void SetTetherVisible(bool on)
    {
        if (tetherRoot == null || tetherActive == on) return;
        tetherActive = on;
        tetherRoot.gameObject.SetActive(on);
    }

    public void HideTether()
    {
        if (tetherMesh != null && tetherActive)
        {
            tetherMesh.Buffer.Clear();
            tetherMesh.Commit();
        }
        SetTetherVisible(false);
    }

    public void Down()
    {
        lastWant = false;
        SetGaugeVisible(false);
        HideTether();
    }

    public void Fail() => Down();

    private void DestroyGauge()
    {
        if (root != null) UnityEngine.Object.Destroy(root.gameObject);
        root = null;
        holder = null;
        canvasRoot = null;
        measureRoot = null;
        group = null;
        gaugeMesh = null;
        gaugeText = null;
        gaugeActive = false;
        aoaScanOwner = null;
        cachedAoaDisplay = null;
        nextAoaScan = 0f;
    }

    public void Destroy()
    {
        DestroyGauge();
        if (tetherRoot != null) UnityEngine.Object.Destroy(tetherRoot.gameObject);
        tetherRoot = null;
        tetherMesh = null;
        tetherActive = false;
        lastWant = false;
        lastK = tetherLastK = 0f;
        placedX = placedY = float.NaN;
        drawnSig = int.MinValue;
    }
}
