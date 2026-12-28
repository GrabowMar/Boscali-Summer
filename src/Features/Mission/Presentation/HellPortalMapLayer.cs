using System.Collections.Generic;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission.Presentation;

/// <summary>
/// Draws the Hell's Army event on the tactical map: the HELLGATE sign, bases being corrupted or held by Hell, and the
/// caldera with its rift anchors.
/// </summary>
internal sealed class HellPortalMapLayer : TacticalMapLayerBase, ISceneService
{
    private const int MaxSigns = 4;
    private const int MaxZones = 32, ZoneSegments = 32;
    private const float PollInterval = 0.25f, BreathInterval = 0.1f;

    private static readonly Rgba Hole = new Rgba(0.08f, 0.015f, 0.008f, 0.92f);
    private static readonly Rgba Outer = new Rgba(1f, 0.34f, 0.14f, 0.92f);
    private static readonly Rgba Amber = new Rgba(1f, 0.68f, 0.28f, 0.95f);
    private static readonly Rgba Crimson = new Rgba(0.90f, 0.23f, 0.08f, 0.85f);
    private static readonly Rgba TerritoryFill = new Rgba(0.75f, 0.16f, 0.05f, 0.18f);
    private static readonly Rgba CalderaFill = new Rgba(0.45f, 0.07f, 0.02f, 0.15f);
    private static readonly float[] Xs = new float[12], Ys = new float[12];
    private static readonly float[] ZoneXs = new float[ZoneSegments], ZoneYs = new float[ZoneSegments];

    private readonly List<TMP_Text> portalLabels = new List<TMP_Text>(MaxSigns);
    private readonly List<TMP_Text> zoneLabels = new List<TMP_Text>(MaxZones);
    private readonly List<TMP_Text> anchorLabels = new List<TMP_Text>(HellRules.Anchors);
    private TMP_Text calderaLabel;
    private float nextPoll;
    private ulong lastTerritoryHash;
    private int dataRevision;

    protected override string LayerObjectName => "Boscali Hellgate Map Layer";
    protected override int VectorCapacity => (MaxZones + 2) * ZoneSegments * 2 + MaxSigns * 64;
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
                ulong hash = ComputeTerritoryHash();
                if (hash != lastTerritoryHash)
                {
                    lastTerritoryHash = hash;
                    dataRevision++;
                }
            }
            return dataRevision;
        }
    }

    protected override bool ShouldDisplay(in TacticalMapViewport viewport) =>
        HellPortal.Count > 0 || HellTerritory.Zones.Count > 0 || HellDimension.Built;

    public override void ResetForScene()
    {
        portalLabels.Clear();
        zoneLabels.Clear();
        anchorLabels.Clear();
        calderaLabel = null;
        nextPoll = 0f;
        lastTerritoryHash = 0UL;
        dataRevision = 0;
        base.ResetForScene();
    }

    protected override void OnLayerHidden() => HideCustomLabels();

    protected override void Populate(in TacticalMapViewport viewport, AvQuadBuffer buffer, float inverseScalePx)
    {
        EnsureLabels();
        Rect mapRect = MapRoot != null ? MapRoot.rect : viewport.MapImage.rect;
        float screenScale = inverseScalePx > 1e-4f ? 1f / inverseScalePx : 1f;

        int shownZones = 0;
        if (!HellDimension.Inside)
        {
            IReadOnlyList<HellTerritory.Zone> zones = HellTerritory.Zones;
            for (int z = 0; z < zones.Count; z++)
            {
                HellTerritory.Zone zone = zones[z];
                if (shownZones >= MaxZones || (!zone.Controlled && zone.Progress <= .01f)) continue;
                if (!DrawCircle(in viewport, buffer, zone.Center, zone.Radius,
                    TerritoryFill.WithAlpha(zone.Controlled ? .18f : .06f), Outer, 1.7f * inverseScalePx,
                    zone.Controlled, out float cx, out float cy, out _)) continue;

                TMP_Text label = zoneLabels[shownZones];
                bool showLabel = zone.Base != null;
                AvBind.Active(label, showLabel);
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
        }
        for (int i = shownZones; i < zoneLabels.Count; i++) AvBind.Active(zoneLabels[i], false);

        DrawCalderaAndAnchors(in viewport, buffer, inverseScalePx, screenScale, mapRect);
        DrawPortals(in viewport, buffer, inverseScalePx, mapRect);
    }

    private void EnsureLabels()
    {
        if (calderaLabel != null || MapRoot == null) return;
        for (int i = 0; i < MaxZones; i++)
            zoneLabels.Add(CreateMapLabel("Territory " + i, 12f, 230f, 28f, HellArmy.MapInkSelected));

        calderaLabel = CreateMapLabel("Hell Caldera", 14f, 160f, 24f, HellArmy.MapInkSelected);
        calderaLabel.characterSpacing = 6f;

        for (int i = 0; i < HellRules.Anchors; i++)
            anchorLabels.Add(CreateMapLabel("Hell Anchor " + (i + 1), 11f, 120f, 20f, HellArmy.MapInkSelected));

        for (int i = 0; i < MaxSigns; i++)
        {
            TMP_Text portal = CreateMapLabel("Hellgate " + i, 13f, 140f, 20f, HellArmy.MapInkSelected);
            portal.characterSpacing = 6f;
            AvBind.Text(portal, MfdStrings.Ares.Hellgate);
            portalLabels.Add(portal);
        }
    }

    private TMP_Text CreateMapLabel(string name, float size, float width, float height, Color color)
    {
        TMP_Text label = AvText.Make(MapRoot, name, AvTextRole.DataSmall, "", TextAlignmentOptions.Top);
        label.rectTransform.anchorMin = label.rectTransform.anchorMax = label.rectTransform.pivot = new Vector2(.5f, .5f);
        label.rectTransform.sizeDelta = new Vector2(width, height);
        label.fontSize = size;
        label.fontStyle = FontStyles.Bold;
        label.color = color;
        label.raycastTarget = false;
        label.gameObject.SetActive(false);
        return label;
    }

    private void HideCustomLabels()
    {
        for (int i = 0; i < zoneLabels.Count; i++) AvBind.Active(zoneLabels[i], false);
        for (int i = 0; i < anchorLabels.Count; i++) AvBind.Active(anchorLabels[i], false);
        for (int i = 0; i < portalLabels.Count; i++) AvBind.Active(portalLabels[i], false);
        if (calderaLabel != null) AvBind.Active(calderaLabel, false);
    }

    private void DrawCalderaAndAnchors(
        in TacticalMapViewport viewport,
        AvQuadBuffer b,
        float labelScale,
        float screenScale,
        Rect mapRect)
    {
        float calX = 0f, calY = 0f, circleRadiusY = 0f;
        bool showCaldera = HellDimension.Built &&
            DrawCircle(in viewport, b, HellDimension.Center, HellRules.DimensionRadius,
                CalderaFill, Outer, 2.2f * labelScale, true, out calX, out calY, out circleRadiusY);

        AvBind.Active(calderaLabel, showCaldera);
        if (showCaldera)
        {
            AvBind.Text(calderaLabel, MfdStrings.Ares.Hell);
            float padX = 50f * labelScale;
            float clampedX = mapRect.width > padX * 2f ? Mathf.Clamp(calX, mapRect.xMin + padX, mapRect.xMax - padX) : calX;
            float aboveY = calY + circleRadiusY + 20f * labelScale;
            float belowY = calY - circleRadiusY - 12f * labelScale;
            float calLabelY = aboveY + 14f * labelScale <= mapRect.yMax - 12f * labelScale
                ? aboveY
                : Mathf.Max(mapRect.yMin + 38f * labelScale, belowY);
            calderaLabel.rectTransform.anchoredPosition = new Vector2(clampedX, calLabelY);
            calderaLabel.rectTransform.localScale = Vector3.one * labelScale;
        }

        int shownAnchors = 0;
        if (showCaldera)
        {
            IReadOnlyList<Unit> anchors = HellDimension.Anchors;
            float size = 8f * labelScale;
            float stroke = 1.8f * labelScale;
            bool showAnchorLabels = circleRadiusY * screenScale >= 85f;
            float padX = 48f * labelScale;
            float minY = mapRect.yMin + 34f * labelScale;
            float maxY = mapRect.yMax - 14f * labelScale;

            for (int i = 0; i < anchors.Count && i < anchorLabels.Count; i++)
            {
                Unit anchor = anchors[i];
                if (anchor == null || anchor.disabled) continue;
                GlobalPosition gp = anchor.transform.position.ToGlobalPosition();
                if (!viewport.TryProject(gp.x, gp.z, out float ax, out float ay)) continue;
                AvStrokes.Diamond(b, ax, ay, size, stroke, Amber);
                AvStrokes.Cross(b, ax, ay, size * 0.55f, stroke, Crimson);

                if (showAnchorLabels)
                {
                    TMP_Text label = anchorLabels[shownAnchors];
                    AvBind.Active(label, true);
                    AvBind.Text(label, MfdStrings.Ares.HellAnchor(i + 1));
                    Vector2 radial = new Vector2(ax - calX, ay - calY);
                    Vector2 dir = radial.sqrMagnitude > 1e-3f ? radial.normalized : Vector2.down;
                    float lx = ax + dir.x * 16f * labelScale;
                    float ly = ay + dir.y * 16f * labelScale;
                    if (mapRect.width > padX * 2f) lx = Mathf.Clamp(lx, mapRect.xMin + padX, mapRect.xMax - padX);
                    if (maxY > minY) ly = Mathf.Clamp(ly, minY, maxY);
                    label.rectTransform.anchoredPosition = new Vector2(lx, ly);
                    label.rectTransform.localScale = Vector3.one * labelScale;
                    shownAnchors++;
                }
            }
        }
        for (int i = shownAnchors; i < anchorLabels.Count; i++) AvBind.Active(anchorLabels[i], false);
    }

    private void DrawPortals(in TacticalMapViewport viewport, AvQuadBuffer buffer, float inverseScalePx, Rect mapRect)
    {
        float sigilScale = 1.4f * inverseScalePx;
        float bottomClear = mapRect.yMin + 34f * inverseScalePx;
        float halfLabelW = 72f * sigilScale;
        float now = Time.unscaledTime;
        int shown = 0;

        if (!HellDimension.Inside)
        {
            IReadOnlyList<HellPortal> portals = HellPortal.All;
            for (int i = 0; i < portals.Count && shown < MaxSigns; i++)
            {
                HellPortal portal = portals[i];
                if (!portal.Alive || portal.Root == null) continue;

                GlobalPosition at = portal.Root.transform.position.ToGlobalPosition();
                if (!viewport.TryProject(at.x, at.z, out float x, out float y)) continue;

                DrawSigil(buffer, x, y, sigilScale, now + shown * 1.7f);
                TMP_Text label = portalLabels[shown];
                AvBind.Active(label, true);
                bool flipAbove = y - 52f * sigilScale < bottomClear;
                label.rectTransform.pivot = flipAbove ? new Vector2(0.5f, 0f) : new Vector2(0.5f, 1f);
                float clampedX = mapRect.width > halfLabelW * 2f
                    ? Mathf.Clamp(x, mapRect.xMin + halfLabelW, mapRect.xMax - halfLabelW)
                    : x;
                float labelY = y + (flipAbove ? 26f : -30f) * sigilScale;
                label.rectTransform.anchoredPosition = new Vector2(clampedX, labelY);
                label.rectTransform.localScale = new Vector3(sigilScale, sigilScale, 1f);
                shown++;
            }
        }
        HasAnimatedContent = shown > 0;
        for (int i = shown; i < portalLabels.Count; i++) AvBind.Active(portalLabels[i], false);
    }

    private static ulong ComputeTerritoryHash()
    {
        ulong h = 14695981039346656037UL;
        h = MixHash(h, HellDimension.Inside ? 1UL : 0UL);
        h = MixHash(h, HellDimension.Built ? 1UL : 0UL);
        h = MixHash(h, (ulong)(uint)HellPortal.Count);
        if (HellDimension.Built)
        {
            GlobalPosition center = HellDimension.Center;
            h = MixHash(h, (ulong)(uint)Mathf.RoundToInt(center.x));
            h = MixHash(h, (ulong)(uint)Mathf.RoundToInt(center.z));
            h = MixHash(h, (ulong)(uint)HellDimension.Broken);
            IReadOnlyList<Unit> anchors = HellDimension.Anchors;
            h = MixHash(h, (ulong)(uint)anchors.Count);
            for (int i = 0; i < anchors.Count; i++)
            {
                Unit a = anchors[i];
                bool alive = a != null && !a.disabled;
                h = MixHash(h, alive ? 1UL : 0UL);
                if (alive)
                {
                    GlobalPosition gp = a.transform.position.ToGlobalPosition();
                    h = MixHash(h, (ulong)(uint)Mathf.RoundToInt(gp.x));
                    h = MixHash(h, (ulong)(uint)Mathf.RoundToInt(gp.z));
                }
            }
        }

        IReadOnlyList<HellTerritory.Zone> zones = HellTerritory.Zones;
        h = MixHash(h, (ulong)(uint)zones.Count);
        if (!HellDimension.Inside)
        {
            for (int i = 0; i < zones.Count; i++)
            {
                HellTerritory.Zone zone = zones[i];
                bool visible = zone.Controlled || zone.Progress > .01f;
                h = MixHash(h, visible ? 1UL : 0UL);
                if (!visible) continue;
                h = MixHash(h, zone.Controlled ? 1UL : 0UL);
                h = MixHash(h, (ulong)(uint)Mathf.RoundToInt(zone.Progress * 100f));
                h = MixHash(h, (ulong)(uint)Mathf.RoundToInt(zone.Center.x * 10f));
                h = MixHash(h, (ulong)(uint)Mathf.RoundToInt(zone.Center.z * 10f));
                h = MixHash(h, (ulong)(uint)Mathf.RoundToInt(zone.Radius * 10f));
                bool hasBase = zone.Base != null;
                h = MixHash(h, hasBase ? 1UL : 0UL);
                if (hasBase && zone.Label != null)
                {
                    string s = zone.Label;
                    for (int c = 0; c < s.Length; c++) h = MixHash(h, s[c]);
                }
            }
        }
        return h;
    }

    private static ulong MixHash(ulong h, ulong v) => (h ^ v) * 1099511628211UL;

    private static bool DrawCircle(
        in TacticalMapViewport viewport,
        AvQuadBuffer b,
        GlobalPosition center,
        float radius,
        Rgba fill,
        Rgba strokeColor,
        float strokeWidth,
        bool solidStroke,
        out float cx,
        out float cy,
        out float maxDy)
    {
        maxDy = 0f;
        if (!viewport.TryProject(center.x, center.z, out cx, out cy)) return false;
        for (int i = 0; i < ZoneSegments; i++)
        {
            float a = i * (Mathf.PI * 2f / ZoneSegments);
            if (!viewport.TryProject(center.x + Mathf.Cos(a) * radius, center.z + Mathf.Sin(a) * radius,
                out ZoneXs[i], out ZoneYs[i])) return false;
            float dy = Mathf.Abs(ZoneYs[i] - cy);
            if (dy > maxDy) maxDy = dy;
        }
        for (int i = 0; i < ZoneSegments; i++)
        {
            int next = (i + 1) % ZoneSegments;
            b.Add(cx, cy, ZoneXs[i], ZoneYs[i], ZoneXs[next], ZoneYs[next], cx, cy, fill, fill, fill, fill);
            if (!solidStroke && i % 2 == 0)
                AvStrokes.Line(b, ZoneXs[i], ZoneYs[i], ZoneXs[next], ZoneYs[next], strokeWidth, strokeColor);
        }
        if (solidStroke)
            viewport.DrawWorldRing(b, center.x, center.z, radius, strokeWidth, strokeColor, ZoneSegments);
        return true;
    }

    private static void DrawSigil(AvQuadBuffer b, float ox, float oy, float scale, float t)
    {
        float breath = (1f + Mathf.Sin(t * .65f) * .025f) * scale;
        var shadow = new Rgba(.08f, .015f, .005f, .48f);
        for (int i = 0; i < Xs.Length; i++)
        {
            float angle = i * Mathf.PI * 2f / Xs.Length;
            float fracture = 1f + Mathf.Sin(i * 2.9f) * .16f + Mathf.Cos(i * 5.1f) * .09f;
            float x = Mathf.Cos(angle) * 23f * fracture * breath;
            float y = Mathf.Sin(angle) * 8f * fracture * breath;
            Xs[i] = ox + x * .93f - y * .37f;
            Ys[i] = oy + x * .37f + y * .93f;
        }
        for (int i = 0; i < Xs.Length; i++)
        {
            int next = (i + 1) % Xs.Length;
            float sx0 = ox + (Xs[i] - ox) * 1.18f, sy0 = oy + (Ys[i] - oy) * 1.18f;
            float sx1 = ox + (Xs[next] - ox) * 1.18f, sy1 = oy + (Ys[next] - oy) * 1.18f;
            b.Add(ox, oy, sx0, sy0, sx1, sy1, ox, oy, shadow, shadow, shadow, shadow);
        }
        for (int i = 0; i < Xs.Length; i++)
        {
            int next = (i + 1) % Xs.Length;
            b.Add(ox, oy, Xs[i], Ys[i], Xs[next], Ys[next], ox, oy, Hole, Hole, Hole, Hole);
            if (i == 2 || i == 6 || i == 9) continue;
            Rgba edge = i % 3 == 0 ? Amber : Crimson;
            AvStrokes.Line(b, Xs[i], Ys[i], Xs[next], Ys[next], 3f * scale, edge.WithAlpha(.16f));
            AvStrokes.Line(b, Xs[i], Ys[i], Xs[next], Ys[next], .95f * scale, edge);
        }
    }
}
