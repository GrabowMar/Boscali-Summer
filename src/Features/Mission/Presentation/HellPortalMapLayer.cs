using System.Collections.Generic;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission.Presentation;

[DefaultExecutionOrder(101)]
internal sealed class HellPortalMapLayer : MonoBehaviour, ISceneService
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

    private RectTransform rootRect;
    private readonly List<RectTransform> signs = new List<RectTransform>();
    private readonly List<AvVector> strokes = new List<AvVector>();
    private readonly List<TMP_Text> portalLabels = new List<TMP_Text>();
    private readonly List<TMP_Text> zoneLabels = new List<TMP_Text>();
    private readonly List<TMP_Text> anchorLabels = new List<TMP_Text>();
    private TMP_Text calderaLabel;
    private AvVector territory;
    private float nextPoll, nextBreath, nextZoomRebuildAt;
    private float lastFactor = -1f, lastScreenScale = -1f;
    private ulong lastTerritoryHash;
    private int lastProjRev = -1;
    private bool wasVisible, polledDirty, pendingZoomSettle, lastProjected;

    public void ResetForScene()
    {
        if (rootRect != null) Destroy(rootRect.gameObject);
        rootRect = null;
        signs.Clear();
        strokes.Clear();
        portalLabels.Clear();
        zoneLabels.Clear();
        anchorLabels.Clear();
        calderaLabel = null;
        territory = null;
        nextPoll = nextBreath = nextZoomRebuildAt = 0f;
        lastFactor = lastScreenScale = -1f;
        lastTerritoryHash = 0UL;
        lastProjRev = -1;
        wasVisible = polledDirty = pendingZoomSettle = lastProjected = false;
    }

    private void OnDestroy() => ResetForScene();

    private void LateUpdate()
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if ((HellPortal.Count == 0 && HellTerritory.Zones.Count == 0 && !HellDimension.Built) ||
            map == null || map.mapImage == null || !DynamicMap.mapMaximized)
        {
            HideLayer();
            return;
        }
        if (rootRect == null) Build(map.mapImage.transform);
        AvBind.Active(rootRect, true);
        if (rootRect.parent != map.mapImage.transform)
        {
            rootRect.SetParent(map.mapImage.transform, false);
            rootRect.anchorMin = rootRect.anchorMax = rootRect.pivot = new Vector2(.5f, .5f);
            rootRect.sizeDelta = Vector2.zero;
            rootRect.anchoredPosition = Vector2.zero;
        }
        if (rootRect.GetSiblingIndex() != map.mapImage.transform.childCount - 1)
            AvBind.SiblingLast(rootRect);

        float factor = map.mapDisplayFactor;
        float screenScale = Mathf.Abs(rootRect.lossyScale.x);
        if (!float.IsFinite(factor) || factor <= 0f || !float.IsFinite(screenScale) || screenScale < .001f)
        {
            HideLayer();
            return;
        }
        float now = Time.unscaledTime;
        bool projected = CommandOverlayState.MapProjection.IsActive;
        int projRev = projected ? CommandOverlayState.MapProjection.Revision : 0;

        if (!wasVisible || now >= nextPoll)
        {
            nextPoll = now + PollInterval;
            ulong hash = ComputeTerritoryHash();
            if (hash != lastTerritoryHash)
            {
                lastTerritoryHash = hash;
                polledDirty = true;
            }
        }

        bool scaleChanged = lastScreenScale < 0f || Mathf.Abs(screenScale - lastScreenScale) > Mathf.Max(0.002f, lastScreenScale * 0.04f);
        bool factorChanged = lastFactor < 0f || Mathf.Abs(factor - lastFactor) > Mathf.Max(1e-5f, lastFactor * 0.04f);
        bool zoomDrifted = !scaleChanged && !factorChanged &&
            (Mathf.Abs(screenScale - lastScreenScale) > Mathf.Max(0.0005f, lastScreenScale * 0.008f) ||
             Mathf.Abs(factor - lastFactor) > Mathf.Max(1e-5f, lastFactor * 0.008f));

        bool dataDirty = !wasVisible || polledDirty || projected != lastProjected || projRev != lastProjRev;
        polledDirty = false;

        bool zoomDirty = false;
        if (scaleChanged || factorChanged)
        {
            if (!wasVisible || now >= nextZoomRebuildAt)
            {
                zoomDirty = true;
                nextZoomRebuildAt = now + 0.12f;
                pendingZoomSettle = true;
            }
        }
        else if (pendingZoomSettle && now >= nextZoomRebuildAt)
        {
            pendingZoomSettle = false;
            if (zoomDrifted) zoomDirty = true;
        }

        Rect mapRect = ((RectTransform)map.mapImage.transform).rect;
        if (dataDirty || zoomDirty)
        {
            if (dataDirty) pendingZoomSettle = false;
            wasVisible = true;
            lastProjected = projected;
            lastProjRev = projRev;
            lastFactor = factor;
            lastScreenScale = screenScale;
            DrawTerritory(factor, screenScale, projected, mapRect);
        }

        float inverse = 1.4f / screenScale;
        float bottomClear = mapRect.yMin + 34f / screenScale;
        float halfLabelW = 72f * inverse;
        bool breathTick = now >= nextBreath;
        if (breathTick) nextBreath = now + BreathInterval;
        int shown = 0;
        IReadOnlyList<HellPortal> portals = HellPortal.All;
        for (int i = 0; i < portals.Count; i++)
        {
            HellPortal portal = portals[i];
            if (shown >= MaxSigns || !portal.Alive) continue;
            if (HellDimension.Inside && !portal.IsDimensionExit) continue;

            GlobalPosition at = portal.Root.transform.position.ToGlobalPosition();
            if (!Project(at.x, at.z, factor, projected, out float x, out float y)) continue;
            RectTransform sign = signs[shown];
            bool newlyShown = !sign.gameObject.activeSelf;
            Vector2 pos = new Vector2(x, y);
            if (sign.anchoredPosition != pos) sign.anchoredPosition = pos;
            Vector3 scale = new Vector3(inverse, inverse, 1f);
            if (sign.localScale != scale) sign.localScale = scale;
            TMP_Text label = portalLabels[shown];
            AvBind.Text(label, portal.IsDimensionExit ? "RETURN RIFT" : "HELLGATE");

            bool flipAbove = y - 52f * inverse < bottomClear;
            label.rectTransform.pivot = flipAbove ? new Vector2(0.5f, 0f) : new Vector2(0.5f, 1f);
            float clampedX = mapRect.width > halfLabelW * 2f ? Mathf.Clamp(x, mapRect.xMin + halfLabelW, mapRect.xMax - halfLabelW) : x;
            float labelX = inverse > 1e-4f ? (clampedX - x) / inverse : 0f;
            float labelY = flipAbove ? 26f : -30f;
            label.rectTransform.anchoredPosition = new Vector2(labelX, labelY);

            if (breathTick || newlyShown)
            {
                Draw(strokes[shown].Buffer, now + shown * 1.7f);
                strokes[shown].Commit();
            }
            shown++;
        }
        Show(shown);
    }

    private void HideLayer()
    {
        wasVisible = false;
        Show(0);
        AvBind.Active(rootRect, false);
    }

    private void Show(int count)
    {
        for (int i = 0; i < signs.Count; i++)
            AvBind.Active(signs[i], i < count);
    }

    private void Build(Transform mapImageTransform)
    {
        var root = new GameObject("Boscali Hellgate Map Layer", typeof(RectTransform));
        rootRect = (RectTransform)root.transform;

        rootRect.sizeDelta = Vector2.zero;
        rootRect.SetParent(mapImageTransform, false);
        rootRect.anchorMin = rootRect.anchorMax = rootRect.pivot = new Vector2(.5f, .5f);
        rootRect.anchoredPosition = Vector2.zero;
        AvLay.Nest(rootRect, false);
        CanvasGroup group = root.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;

        territory = AvVector.Create(rootRect, "Corruption fields", (MaxZones + 2) * ZoneSegments * 2);
        for (int i = 0; i < MaxZones; i++)
        {
            TMP_Text label = CreateMapLabel("Territory " + i, 12f, 230f, 28f, HellArmy.MapInkSelected);
            zoneLabels.Add(label);
        }

        calderaLabel = CreateMapLabel("Hell Caldera", 14f, 160f, 24f, HellArmy.MapInkSelected);
        calderaLabel.characterSpacing = 6f;

        for (int i = 0; i < HellRules.Anchors; i++)
        {
            TMP_Text anchorLabel = CreateMapLabel("Hell Anchor " + (i + 1), 11f, 120f, 20f, HellArmy.MapInkSelected);
            anchorLabels.Add(anchorLabel);
        }

        RectTransform signsRoot = AvLay.Child(rootRect, "HellgatePortals");
        AvLay.Fill(signsRoot);
        AvLay.Nest(signsRoot, false);
        for (int i = 0; i < MaxSigns; i++)
        {
            RectTransform sign = AvLay.Child(signsRoot, "Hellgate " + i);
            sign.anchorMin = sign.anchorMax = sign.pivot = new Vector2(.5f, .5f);
            sign.sizeDelta = Vector2.zero;
            strokes.Add(AvVector.Create(sign, "Sigil", 256));
            TMP_Text label = AvText.Make(sign, "Name", AvTextRole.DataSmall, "HELLGATE", TextAlignmentOptions.Top);
            label.rectTransform.anchorMin = label.rectTransform.anchorMax = new Vector2(.5f, .5f);
            label.rectTransform.pivot = new Vector2(.5f, 1f);
            label.rectTransform.sizeDelta = new Vector2(140f, 20f);
            label.rectTransform.anchoredPosition = new Vector2(0f, -30f);
            label.fontSize = 13f;
            label.fontStyle = FontStyles.Bold;
            label.characterSpacing = 6f;
            label.color = HellArmy.MapInkSelected;
            label.raycastTarget = false;
            portalLabels.Add(label);
            signs.Add(sign);
            sign.gameObject.SetActive(false);
        }
    }

    private TMP_Text CreateMapLabel(string name, float size, float width, float height, Color color)
    {
        TMP_Text label = AvText.Make(rootRect, name, AvTextRole.DataSmall, "", TextAlignmentOptions.Top);
        label.rectTransform.anchorMin = label.rectTransform.anchorMax = label.rectTransform.pivot = new Vector2(.5f, .5f);
        label.rectTransform.sizeDelta = new Vector2(width, height);
        label.fontSize = size;
        label.fontStyle = FontStyles.Bold;
        label.color = color;
        label.raycastTarget = false;
        label.gameObject.SetActive(false);
        return label;
    }

    private static ulong ComputeTerritoryHash()
    {
        ulong h = 14695981039346656037UL;
        h = MixHash(h, HellDimension.Inside ? 1UL : 0UL);
        h = MixHash(h, HellDimension.Built ? 1UL : 0UL);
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
                    h = MixHash(h, (ulong)(uint)gp.z);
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

    private static ulong MixHash(ulong h, ulong v)
    {
        h ^= v;
        return h * 1099511628211UL;
    }

    private void DrawTerritory(float factor, float screenScale, bool projected, Rect mapRect)
    {
        AvQuadBuffer b = territory.Buffer;
        b.Clear();

        int shownZones = 0;
        if (!HellDimension.Inside)
        {
            IReadOnlyList<HellTerritory.Zone> zones = HellTerritory.Zones;
            for (int z = 0; z < zones.Count; z++)
            {
                HellTerritory.Zone zone = zones[z];
                if (shownZones >= MaxZones || (!zone.Controlled && zone.Progress <= .01f)) continue;
                if (!DrawCircle(b, zone.Center, zone.Radius, factor, screenScale, projected,
                    TerritoryFill.WithAlpha(zone.Controlled ? .18f : .06f), Outer, 1.7f / screenScale,
                    zone.Controlled, out float cx, out float cy, out _)) continue;

                TMP_Text label = zoneLabels[shownZones];
                bool showLabel = zone.Base != null;
                AvBind.Active(label, showLabel);
                if (showLabel)
                {
                    string text = zone.Controlled
                        ? "HELL · " + zone.Label
                        : "CORRUPTING · " + Mathf.RoundToInt(zone.Progress * 100f) + "%";
                    AvBind.Text(label, text);
                    label.rectTransform.anchoredPosition = new Vector2(cx, cy - 18f / screenScale);
                    label.rectTransform.localScale = Vector3.one / screenScale;
                }
                shownZones++;
            }
        }
        for (int i = shownZones; i < zoneLabels.Count; i++) AvBind.Active(zoneLabels[i], false);

        DrawCalderaAndAnchors(b, factor, screenScale, projected, mapRect);
        territory.Commit();
    }

    private void DrawCalderaAndAnchors(AvQuadBuffer b, float factor, float screenScale, bool projected, Rect mapRect)
    {
        float calX = 0f, calY = 0f, circleRadiusY = 0f;
        bool showCaldera = HellDimension.Built &&
            DrawCircle(b, HellDimension.Center, HellRules.DimensionRadius, factor, screenScale, projected,
                CalderaFill, Outer, 2.2f / screenScale, true, out calX, out calY, out circleRadiusY);

        float labelScale = 1f / screenScale;
        AvBind.Active(calderaLabel, showCaldera);
        if (showCaldera)
        {
            AvBind.Text(calderaLabel, "HELL");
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

        IReadOnlyList<Unit> anchors = HellDimension.Anchors;
        int shownAnchors = 0;
        if (showCaldera)
        {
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
                if (!Project(gp.x, gp.z, factor, projected, out float ax, out float ay)) continue;
                AvStrokes.Diamond(b, ax, ay, size, stroke, Amber);
                AvStrokes.Cross(b, ax, ay, size * 0.55f, stroke, Crimson);

                if (showAnchorLabels)
                {
                    TMP_Text label = anchorLabels[shownAnchors];
                    AvBind.Active(label, true);
                    AvBind.Text(label, "ANCHOR " + (i + 1));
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

    private static bool DrawCircle(AvQuadBuffer b, GlobalPosition center, float radius, float factor, float screenScale,
        bool projected, Rgba fill, Rgba strokeColor, float strokeWidth, bool solidStroke, out float cx, out float cy, out float maxDy)
    {
        maxDy = 0f;
        if (!Project(center.x, center.z, factor, projected, out cx, out cy)) return false;
        for (int i = 0; i < ZoneSegments; i++)
        {
            float a = i * (Mathf.PI * 2f / ZoneSegments);
            if (!Project(center.x + Mathf.Cos(a) * radius, center.z + Mathf.Sin(a) * radius,
                factor, projected, out ZoneXs[i], out ZoneYs[i])) return false;
            float dy = Mathf.Abs(ZoneYs[i] - cy);
            if (dy > maxDy) maxDy = dy;
        }
        for (int i = 0; i < ZoneSegments; i++)
        {
            int next = (i + 1) % ZoneSegments;
            b.Add(cx, cy, ZoneXs[i], ZoneYs[i], ZoneXs[next], ZoneYs[next], cx, cy, fill, fill, fill, fill);
            if (solidStroke || i % 2 == 0)
                AvStrokes.Line(b, ZoneXs[i], ZoneYs[i], ZoneXs[next], ZoneYs[next], strokeWidth, strokeColor);
        }
        return true;
    }

    private static bool Project(float x, float z, float factor, bool projected, out float mapX, out float mapY)
    {
        if (projected) return CommandOverlayState.MapProjection.TryProject(x, z, out mapX, out mapY);
        mapX = x * factor;
        mapY = z * factor;
        return float.IsFinite(mapX) && float.IsFinite(mapY);
    }

    private static void Draw(AvQuadBuffer b, float t)
    {
        b.Clear();
        float breath = 1f + Mathf.Sin(t * .65f) * .025f;
        var shadow = new Rgba(.08f, .015f, .005f, .48f);
        for (int i = 0; i < Xs.Length; i++)
        {
            float angle = i * Mathf.PI * 2f / Xs.Length;
            float fracture = 1f + Mathf.Sin(i * 2.9f) * .16f + Mathf.Cos(i * 5.1f) * .09f;
            float x = Mathf.Cos(angle) * 23f * fracture * breath;
            float y = Mathf.Sin(angle) * 8f * fracture * breath;
            Xs[i] = x * .93f - y * .37f;
            Ys[i] = x * .37f + y * .93f;
        }
        for (int i = 0; i < Xs.Length; i++)
        {
            int next = (i + 1) % Xs.Length;
            b.Add(0f, 0f, Xs[i] * 1.18f, Ys[i] * 1.18f, Xs[next] * 1.18f, Ys[next] * 1.18f,
                0f, 0f, shadow, shadow, shadow, shadow);
        }
        for (int i = 0; i < Xs.Length; i++)
        {
            int next = (i + 1) % Xs.Length;
            b.Add(0f, 0f, Xs[i], Ys[i], Xs[next], Ys[next], 0f, 0f, Hole, Hole, Hole, Hole);
            if (i == 2 || i == 6 || i == 9) continue;
            Rgba edge = i % 3 == 0 ? Amber : Crimson;
            AvStrokes.Line(b, Xs[i], Ys[i], Xs[next], Ys[next], 3f, edge.WithAlpha(.16f));
            AvStrokes.Line(b, Xs[i], Ys[i], Xs[next], Ys[next], .95f, edge);
        }
    }
}
