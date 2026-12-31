using System.Collections.Generic;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission.Presentation;

/// <summary>
/// Voidspawn Cosmic Horror tactical map layer for The Aperture and The Fold:
/// - Overworld mode (!Inside): ragged breathing ultraviolet-cyan abyssal sky-wound fissure sigil + organic scalloped
///   void-ichor Reality Bleed zones + pale-gold Outer Void Spire pips, with ZERO Fold pocket interference on the map.
/// - Fold mode (Inside): centered deep indigo-violet local tactical schematic immune to DynamicMap's +/-920 px pan
///   clamp, displaying the 0.82R lensing ring, 1.0R fold ring, scalloped ossuary islands, pale-gold Void Hearts &amp;
///   umbilical tethers, neural-glitched header on Anomaly Pulse impact, and live aircraft/unit tracks.
/// </summary>
internal sealed class HellPortalMapLayer : TacticalMapLayerBase, ISceneService
{
    private const int MaxSigns = 4;
    private const int MaxZones = 32, BleedLobes = 12, MawVerts = 12;
    private const float PollInterval = 0.25f, BreathInterval = 0.12f;

    // Linear HDR / ACES calibrated Geometric + Void-Horror tactical palette: cold Cherenkov cyan, pale-gold, void-slate.
    private static readonly Rgba VoidCore = new Rgba(0.012f, 0.016f, 0.032f, 0.96f);
    private static readonly Rgba CyanRim = new Rgba(0.49f, 0.83f, 0.99f, 0.94f);
    private static readonly Rgba VoidViolet = new Rgba(0.42f, 0.36f, 0.68f, 0.84f);
    private static readonly Rgba PaleGold = new Rgba(1.00f, 0.94f, 0.74f, 0.96f);
    private static readonly Rgba SlateDim = new Rgba(0.42f, 0.48f, 0.58f, 0.68f);
    private static readonly Rgba BleedFill = new Rgba(0.07f, 0.09f, 0.14f, 0.32f);
    private static readonly Rgba FoldOuterRim = new Rgba(0.012f, 0.016f, 0.028f, 0.90f);
    private static readonly Rgba FoldFill = new Rgba(0.024f, 0.030f, 0.048f, 0.96f);
    private static readonly Rgba IslandFill = new Rgba(0.18f, 0.22f, 0.29f, 0.62f);

    private static readonly float[] LobeXs = new float[BleedLobes], LobeYs = new float[BleedLobes];
    private static readonly float[] MawXs = new float[MawVerts], MawYs = new float[MawVerts];

    private readonly List<TMP_Text> portalLabels = new List<TMP_Text>(MaxSigns);
    private readonly List<TMP_Text> zoneLabels = new List<TMP_Text>(MaxZones);
    private readonly List<TMP_Text> anchorLabels = new List<TMP_Text>(HellRules.Anchors);
    private TMP_Text foldHeaderLabel;
    private RectTransform labelOwnerRoot;
    private float nextPoll;
    private ulong lastStateHash;
    private int dataRevision;

    protected override string LayerObjectName => "Boscali Fold Map Layer";
    protected override int VectorCapacity => (MaxZones + 2) * 36 + MaxSigns * 56 + 512;
    protected override bool AllowInReliefProjection => true;
    protected override bool LastSibling => true;
    protected override float AnimatedRedrawIntervalSeconds => BreathInterval;

    protected override int DataRevision
    {
        get
        {
            float now = Time.unscaledTime;
            if (now >= nextPoll)
            {
                nextPoll = now + PollInterval;
                ulong hash = ComputeStateHash();
                if (hash != lastStateHash)
                {
                    lastStateHash = hash;
                    dataRevision++;
                }
            }
            return dataRevision;
        }
    }

    protected override bool ShouldDisplay(in TacticalMapViewport viewport) =>
        HellPortal.Count > 0 || HellTerritory.Zones.Count > 0 || HellDimension.Inside;

    public override void ResetForScene()
    {
        ClearLabelRefs();
        nextPoll = 0f;
        lastStateHash = 0UL;
        dataRevision = 0;
        base.ResetForScene();
    }

    protected override void OnLayerHidden() => HideCustomLabels();

    protected override void Populate(in TacticalMapViewport viewport, AvQuadBuffer buffer, float inverseScalePx)
    {
        if (!EnsureLabels()) return;
        Rect mapRect = MapRoot != null ? MapRoot.rect : viewport.MapImage.rect;

        if (HellDimension.Inside && HellDimension.Built)
        {
            HideList(zoneLabels);
            HideList(portalLabels);
            DrawFoldLocalSchematic(buffer, inverseScalePx, mapRect);
            HasAnimatedContent = true;
            return;
        }

        // Overworld mode: zero Fold pocket interference; draw ONLY organic Reality Bleed zones + Sky-Maw fissure sigil.
        if (foldHeaderLabel != null) AvBind.Active(foldHeaderLabel, false);
        HideList(anchorLabels);

        DrawOverworldBleedZones(in viewport, buffer, inverseScalePx);
        DrawOverworldApertures(in viewport, buffer, inverseScalePx, mapRect);
    }

    private void DrawOverworldBleedZones(in TacticalMapViewport viewport, AvQuadBuffer buffer, float inverseScalePx)
    {
        int shownZones = 0;
        IReadOnlyList<HellTerritory.Zone> zones = HellTerritory.Zones;
        for (int z = 0; z < zones.Count; z++)
        {
            HellTerritory.Zone zone = zones[z];
            if (shownZones >= MaxZones || (!zone.Controlled && zone.Progress <= 0.01f)) continue;
            if (!DrawGeometricBleedZone(in viewport, buffer, zone.Center, zone.Radius,
                BleedFill.WithAlpha(zone.Controlled ? 0.34f : 0.14f),
                zone.Controlled ? CyanRim : VoidViolet, 1.60f * inverseScalePx, zone.Controlled,
                out float cx, out float cy))
                continue;

            TMP_Text label = shownZones < zoneLabels.Count ? zoneLabels[shownZones] : null;
            bool showLabel = label != null && zone.Base != null;
            if (label != null) AvBind.Active(label, showLabel);
            if (showLabel)
            {
                string text = zone.Controlled
                    ? MfdStrings.Ares.HellZoneLabel(zone.Label)
                    : MfdStrings.Ares.CorruptingPct(Mathf.RoundToInt(zone.Progress * 100f));
                AvBind.Text(label, text);
                label.rectTransform.anchoredPosition = new Vector2(cx, cy - 18f * inverseScalePx);
                label.rectTransform.localScale = Vector3.one * inverseScalePx;
            }
            shownZones++;
        }
        for (int i = shownZones; i < zoneLabels.Count; i++)
            if (zoneLabels[i] != null) AvBind.Active(zoneLabels[i], false);
    }

    private void DrawOverworldApertures(in TacticalMapViewport viewport, AvQuadBuffer buffer, float inverseScalePx, Rect mapRect)
    {
        float sigilScale = 1.38f * inverseScalePx;
        float bottomClear = mapRect.yMin + 34f * inverseScalePx;
        float halfLabelW = 72f * sigilScale;
        float now = Time.unscaledTime;
        int shown = 0;

        IReadOnlyList<HellPortal> portals = HellPortal.All;
        for (int i = 0; i < portals.Count && shown < MaxSigns; i++)
        {
            HellPortal portal = portals[i];
            if (!portal.Alive || portal.Root == null) continue;

            GlobalPosition at = portal.GroundAnchor.ToGlobalPosition();
            if (!viewport.TryProject(at.x, at.z, out float x, out float y)) continue;

            DrawFissureSigil(buffer, x, y, sigilScale, now + shown * 1.7f);

            // Pale-gold Outer Resonance Pylon pips linked by subtle cyan-indigo filaments into the Aperture.
            IReadOnlyList<Unit> pylons = HellGate.Pylons;
            for (int p = 0; p < pylons.Count; p++)
            {
                Unit pylon = pylons[p];
                if (pylon == null || pylon.disabled) continue;
                GlobalPosition gp = pylon.transform.position.ToGlobalPosition();
                if (viewport.TryProject(gp.x, gp.z, out float px, out float py))
                {
                    AvStrokes.Line(buffer, px, py, x, y, 0.85f * inverseScalePx, CyanRim.WithAlpha(0.42f));
                    AvStrokes.Diamond(buffer, px, py, 4.8f * inverseScalePx, 1.4f * inverseScalePx, PaleGold);
                }
            }

            TMP_Text label = shown < portalLabels.Count ? portalLabels[shown] : null;
            if (label != null)
            {
                AvBind.Active(label, true);
                AvBind.Text(label, MfdStrings.Ares.Hellgate);
                bool flipAbove = y - 52f * sigilScale < bottomClear;
                label.rectTransform.pivot = flipAbove ? new Vector2(0.5f, 0f) : new Vector2(0.5f, 1f);
                float clampedX = mapRect.width > halfLabelW * 2f
                    ? Mathf.Clamp(x, mapRect.xMin + halfLabelW, mapRect.xMax - halfLabelW)
                    : x;
                float labelY = y + (flipAbove ? 28f : -32f) * sigilScale;
                label.rectTransform.anchoredPosition = new Vector2(clampedX, labelY);
                label.rectTransform.localScale = new Vector3(sigilScale, sigilScale, 1f);
            }
            shown++;
        }

        HasAnimatedContent = shown > 0;
        for (int i = shown; i < portalLabels.Count; i++)
            if (portalLabels[i] != null) AvBind.Active(portalLabels[i], false);
    }

    // Centered local Fold schematic immune to DynamicMap's +/-920 px pan clamp.
    private void DrawFoldLocalSchematic(AvQuadBuffer b, float invPx, Rect mapRect)
    {
        float halfSpan = Mathf.Clamp(Mathf.Min(mapRect.width, mapRect.height) * 0.34f, 125f, 305f);
        if (halfSpan < 20f || !float.IsFinite(halfSpan)) halfSpan = 240f;
        float worldToLocal = halfSpan / HellRules.DimensionRadius;
        float stroke = 1.6f * invPx;
        float cy = -10f * invPx;

        // 1. Opaque void-slate abyssal scope + 0.5R reference + 0.82R lensing onset + 1.0R antipodal fold boundary.
        FillPolygon(b, 0f, cy, halfSpan * 1.07f, 24, FoldOuterRim);
        FillPolygon(b, 0f, cy, halfSpan * 1.02f, 24, FoldFill);
        AvStrokes.Ring(b, 0f, cy, halfSpan * 0.50f, 36, 0.9f * invPx, SlateDim.WithAlpha(0.32f));
        AvStrokes.DashedRing(b, 0f, cy, halfSpan * HellRules.BoundaryOnsetRatio, 24, 0.55f, 1.25f * invPx, VoidViolet);
        AvStrokes.Ring(b, 0f, cy, halfSpan, 48, 2.0f * invPx, CyanRim);

        AvStrokes.Line(b, -halfSpan, cy, halfSpan, cy, 0.7f * invPx, SlateDim.WithAlpha(0.22f));
        AvStrokes.Line(b, 0f, cy - halfSpan, 0f, cy + halfSpan, 0.7f * invPx, SlateDim.WithAlpha(0.22f));

        // 2. Stepped brutalist plateau footprints + live pale-gold horizon tethers between Resonant Anchors.
        FoldLayoutData data = HellDimension.Layout;
        if (data != null)
        {
            FoldPlateau[] pads = data.Plateaus;
            for (int i = 0; i < pads.Length; i++)
            {
                FoldPlateau p = pads[i];
                float px = p.Center.X * worldToLocal;
                float py = cy + p.Center.Z * worldToLocal;
                float pr = Mathf.Max(3.5f * invPx, p.BoundingRadius * worldToLocal);
                FillPolygon(b, px, py, pr, 8, p.IsAnchorPad ? CyanRim.WithAlpha(0.26f) : IslandFill);
            }

            IReadOnlyList<Unit> anchors = HellDimension.Anchors;
            for (int i = 0; i < data.Tethers.Length; i++)
            {
                FoldTether t = data.Tethers[i];
                bool aAlive = t.FromAnchor < anchors.Count && anchors[t.FromAnchor] != null && !anchors[t.FromAnchor].disabled;
                bool bAlive = t.ToAnchor < anchors.Count && anchors[t.ToAnchor] != null && !anchors[t.ToAnchor].disabled;
                if (!aAlive || !bAlive) continue;
                AvStrokes.Line(b,
                    t.Start.X * worldToLocal, cy + t.Start.Z * worldToLocal,
                    t.End.X * worldToLocal, cy + t.End.Z * worldToLocal,
                    1.15f * invPx, PaleGold.WithAlpha(0.55f));
            }
        }

        // 3. Resonant Anchor markers (pale-gold diamond + cold cyan inner cross when live; dim slate diamond when shattered).
        GlobalPosition foldCenter = HellDimension.Center;
        IReadOnlyList<Unit> anchorUnits = HellDimension.Anchors;
        int shownLabels = 0;
        for (int i = 0; i < anchorUnits.Count && i < anchorLabels.Count; i++)
        {
            Unit anchor = anchorUnits[i];
            bool alive = anchor != null && !anchor.disabled;
            float lx, ly;
            byte tier = 0;
            if (data != null && i < data.Anchors.Length)
            {
                lx = data.Anchors[i].Position.X * worldToLocal;
                ly = cy + data.Anchors[i].Position.Z * worldToLocal;
                tier = data.Anchors[i].AltitudeTier;
            }
            else if (anchor != null)
            {
                GlobalPosition gp = anchor.transform.position.ToGlobalPosition();
                lx = (gp.x - foldCenter.x) * worldToLocal;
                ly = cy + (gp.z - foldCenter.z) * worldToLocal;
            }
            else continue;

            float sz = (alive ? 9.5f : 6.5f) * invPx;
            Rgba col = alive ? PaleGold : SlateDim;
            AvStrokes.Diamond(b, lx, ly, sz, stroke, col);
            if (alive) AvStrokes.Cross(b, lx, ly, sz * 0.55f, stroke * 0.85f, CyanRim);

            TMP_Text label = anchorLabels[i];
            if (label != null)
            {
                AvBind.Active(label, true);
                string tierTag = tier == 0 ? "L" : tier == 1 ? "M" : "H";
                AvBind.Text(label, MfdStrings.Ares.HellAnchor(i + 1) + " · " + tierTag);
                // Outward from the middle, where no tether runs through the words.
                Vector2 away = new Vector2(lx, ly - cy).normalized;
                label.rectTransform.anchoredPosition = new Vector2(lx + away.x * 58f * invPx, ly + away.y * 22f * invPx);
                label.rectTransform.localScale = Vector3.one * invPx;
                shownLabels++;
            }
        }
        for (int i = shownLabels; i < anchorLabels.Count; i++)
            if (anchorLabels[i] != null) AvBind.Active(anchorLabels[i], false);

        // 4. Live Fold constructs inside The Fold.
        IReadOnlyList<Unit> guards = HellDimension.Guards;
        for (int i = 0; i < guards.Count; i++)
        {
            Unit g = guards[i];
            if (g == null || g.disabled) continue;
            GlobalPosition gp = g.transform.position.ToGlobalPosition();
            float gx = (gp.x - foldCenter.x) * worldToLocal;
            float gy = (gp.z - foldCenter.z) * worldToLocal;
            if (gx * gx + gy * gy > halfSpan * halfSpan * 1.1f) continue;
            AvStrokes.Diamond(b, gx, cy + gy, (g is Aircraft ? 5.4f : 3.8f) * invPx, 1.35f * invPx, g is Aircraft ? CyanRim : PaleGold);
        }

        // 5. Local pilot chevron & heading vector.
        if (GameAccess.TryGetLiveLocalAircraft(out Aircraft me, allowEjected: true))
        {
            GlobalPosition mp = me.transform.position.ToGlobalPosition();
            float mx = (mp.x - foldCenter.x) * worldToLocal;
            float my = cy + (mp.z - foldCenter.z) * worldToLocal;
            Vector3 fwd = me.transform.forward;
            float deg = Mathf.Atan2(fwd.z, fwd.x) * Mathf.Rad2Deg;
            AvStrokes.Chevron(b, mx, my, 12f * invPx, deg, 2.0f * invPx, new Rgba(0.95f, 1.0f, 1.0f, 1f));
        }

        // 6. Header caption positioned cleanly below the top command bar (numbers stay crisp >=4.5:1).
        if (foldHeaderLabel != null)
        {
            AvBind.Active(foldHeaderLabel, true);
            string baseTitle = MfdStrings.Ares.Hell;
            float disturb = HellAtmosphere.AnomalyDisturbance;
            if (disturb > 0.14f) baseTitle = SpookText.Glitch(baseTitle, (int)(Time.unscaledTime * 8f), disturb * 0.32f);
            AvBind.Text(foldHeaderLabel, baseTitle + " · T" + HellDimension.ResonanceTier + " · " + HellDimension.Remaining + " ANCHORS");
            foldHeaderLabel.rectTransform.anchoredPosition = new Vector2(0f, cy + halfSpan + 16f * invPx);
            foldHeaderLabel.rectTransform.localScale = Vector3.one * invPx;
        }
    }

    private bool EnsureLabels()
    {
        if (MapRoot == null) return false;
        if (labelOwnerRoot != MapRoot || foldHeaderLabel == null)
        {
            ClearLabelRefs();
            labelOwnerRoot = MapRoot;

            for (int i = 0; i < MaxZones; i++)
                zoneLabels.Add(CreateMapLabel("BleedZone_" + i, 12f, 230f, 26f, HellArmy.MapInk));

            foldHeaderLabel = CreateMapLabel("FoldHeader", 14f, 320f, 24f, HellArmy.MapInkSelected);
            foldHeaderLabel.characterSpacing = 4f;

            for (int i = 0; i < HellRules.Anchors; i++)
                anchorLabels.Add(CreateMapLabel("FoldAnchor_" + (i + 1), 11f, 130f, 20f, HellArmy.MapInkSelected));

            for (int i = 0; i < MaxSigns; i++)
            {
                TMP_Text portal = CreateMapLabel("Aperture_" + i, 13f, 160f, 22f, HellArmy.MapInk);
                portal.characterSpacing = 5f;
                AvBind.Text(portal, MfdStrings.Ares.Hellgate);
                portalLabels.Add(portal);
            }
        }
        return foldHeaderLabel != null;
    }

    private TMP_Text CreateMapLabel(string name, float size, float width, float height, Color color)
    {
        TMP_Text label = AvText.Make(MapRoot, name, AvTextRole.DataSmall, "", TextAlignmentOptions.Top);
        label.rectTransform.anchorMin = label.rectTransform.anchorMax = label.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        label.rectTransform.sizeDelta = new Vector2(width, height);
        label.fontSize = size;
        label.fontStyle = FontStyles.Bold;
        label.color = color;
        label.raycastTarget = false;
        label.gameObject.SetActive(false);
        return label;
    }

    private void ClearLabelRefs()
    {
        portalLabels.Clear();
        zoneLabels.Clear();
        anchorLabels.Clear();
        foldHeaderLabel = null;
        labelOwnerRoot = null;
    }

    private void HideCustomLabels()
    {
        HideList(zoneLabels);
        HideList(anchorLabels);
        HideList(portalLabels);
        if (foldHeaderLabel != null) AvBind.Active(foldHeaderLabel, false);
    }

    private static void HideList(List<TMP_Text> list)
    {
        for (int i = 0; i < list.Count; i++)
            if (list[i] != null) AvBind.Active(list[i], false);
    }

    private static ulong ComputeStateHash()
    {
        ulong h = 14695981039346656037UL;
        h = MixHash(h, HellDimension.Inside ? 1UL : 0UL);
        h = MixHash(h, HellDimension.Built ? 1UL : 0UL);
        h = MixHash(h, (ulong)(uint)HellPortal.Count);
        h = MixHash(h, (ulong)(uint)HellGate.OuterPylonsAlive);
        if (HellDimension.Inside)
        {
            h = MixHash(h, (ulong)(uint)HellDimension.Broken);
            h = MixHash(h, (ulong)(uint)HellDimension.ResonanceTier);
            if (GameAccess.TryGetLiveLocalAircraft(out Aircraft me, allowEjected: true))
            {
                GlobalPosition mp = me.transform.position.ToGlobalPosition();
                h = MixHash(h, (ulong)(uint)Mathf.RoundToInt(mp.x * 0.1f));
                h = MixHash(h, (ulong)(uint)Mathf.RoundToInt(mp.z * 0.1f));
            }
            return h;
        }

        IReadOnlyList<HellTerritory.Zone> zones = HellTerritory.Zones;
        h = MixHash(h, (ulong)(uint)zones.Count);
        for (int i = 0; i < zones.Count; i++)
        {
            HellTerritory.Zone zone = zones[i];
            bool visible = zone.Controlled || zone.Progress > 0.01f;
            h = MixHash(h, visible ? 1UL : 0UL);
            if (!visible) continue;
            h = MixHash(h, zone.Controlled ? 1UL : 0UL);
            h = MixHash(h, (ulong)(uint)Mathf.RoundToInt(zone.Progress * 100f));
            h = MixHash(h, (ulong)(uint)Mathf.RoundToInt(zone.Center.x * 10f));
            h = MixHash(h, (ulong)(uint)Mathf.RoundToInt(zone.Center.z * 10f));
            h = MixHash(h, (ulong)(uint)Mathf.RoundToInt(zone.Radius * 10f));
        }
        return h;
    }

    private static ulong MixHash(ulong h, ulong v) => (h ^ v) * 1099511628211UL;

    // Faceted octagonal Reality Bleed zone with thin cold Cherenkov cyan fracture seams.
    private static bool DrawGeometricBleedZone(
        in TacticalMapViewport viewport,
        AvQuadBuffer b,
        GlobalPosition center,
        float radius,
        Rgba fill,
        Rgba strokeColor,
        float strokeWidth,
        bool controlled,
        out float cx,
        out float cy)
    {
        if (!viewport.TryProject(center.x, center.z, out cx, out cy)) return false;
        const int sides = 8;
        for (int i = 0; i < sides; i++)
        {
            float a = i * (Mathf.PI * 2f / sides) + 0.39f;
            if (!viewport.TryProject(center.x + Mathf.Cos(a) * radius, center.z + Mathf.Sin(a) * radius,
                out LobeXs[i], out LobeYs[i])) return false;
        }
        for (int i = 0; i < sides; i++)
        {
            int next = (i + 1) % sides;
            b.Add(cx, cy, LobeXs[i], LobeYs[i], LobeXs[next], LobeYs[next], cx, cy, fill, fill, fill, fill);
            if (controlled || (i & 1) == 0)
                AvStrokes.Line(b, LobeXs[i], LobeYs[i], LobeXs[next], LobeYs[next], strokeWidth, strokeColor);
        }
        if (controlled)
        {
            Rgba seam = CyanRim.WithAlpha(0.28f);
            for (int i = 0; i < sides; i += 2)
                AvStrokes.Line(b, cx, cy, LobeXs[i], LobeYs[i], strokeWidth * 0.55f, seam);
        }
        return true;
    }

    private static void FillPolygon(AvQuadBuffer b, float cx, float cy, float radius, int sides, Rgba fill)
    {
        for (int i = 0; i < sides; i++)
        {
            float a0 = i * (Mathf.PI * 2f / sides);
            float a1 = (i + 1) * (Mathf.PI * 2f / sides);
            b.Add(cx, cy,
                cx + Mathf.Cos(a0) * radius, cy + Mathf.Sin(a0) * radius,
                cx + Mathf.Cos(a1) * radius, cy + Mathf.Sin(a1) * radius,
                cx, cy, fill, fill, fill, fill);
        }
    }

    // Crisp chiseled vertical diamond Aperture sigil with cold Cherenkov cyan edge & faint deep-violet shadow rim.
    private static void DrawFissureSigil(AvQuadBuffer b, float ox, float oy, float scale, float t)
    {
        float breath = (1f + Mathf.Sin(t * 0.85f) * 0.03f) * scale;
        Rgba outerHalo = VoidViolet.WithAlpha(0.42f);
        float rx = 12.5f * breath, ry = 23.5f * breath;
        // 6-point chiseled tall diamond.
        MawXs[0] = ox;           MawYs[0] = oy + ry;
        MawXs[1] = ox + rx;      MawYs[1] = oy + ry * 0.16f;
        MawXs[2] = ox + rx * 0.82f; MawYs[2] = oy - ry * 0.24f;
        MawXs[3] = ox;           MawYs[3] = oy - ry;
        MawXs[4] = ox - rx * 0.82f; MawYs[4] = oy - ry * 0.24f;
        MawXs[5] = ox - rx;      MawYs[5] = oy + ry * 0.16f;

        const int pts = 6;
        for (int i = 0; i < pts; i++)
        {
            int next = (i + 1) % pts;
            float hx0 = ox + (MawXs[i] - ox) * 1.24f, hy0 = oy + (MawYs[i] - oy) * 1.16f;
            float hx1 = ox + (MawXs[next] - ox) * 1.24f, hy1 = oy + (MawYs[next] - oy) * 1.16f;
            AvStrokes.Line(b, hx0, hy0, hx1, hy1, 1.15f * scale, outerHalo);
        }
        for (int i = 0; i < pts; i++)
        {
            int next = (i + 1) % pts;
            b.Add(ox, oy, MawXs[i], MawYs[i], MawXs[next], MawYs[next], ox, oy, VoidCore, VoidCore, VoidCore, VoidCore);
            AvStrokes.Line(b, MawXs[i], MawYs[i], MawXs[next], MawYs[next], 1.75f * scale, CyanRim);
        }
    }
}
