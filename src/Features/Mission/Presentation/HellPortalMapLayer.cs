using System.Collections.Generic;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission.Presentation;

[DefaultExecutionOrder(101)]
internal sealed class HellPortalMapLayer : MonoBehaviour, ISceneService
{
    private const int MaxSigns = 4;
    private const int MaxZones = 32, ZoneSegments = 32;
    private const float PollInterval = 0.25f, BreathInterval = 0.1f;
    private static readonly Rgba Hole = new Rgba(0f, 0f, 0f, .92f);
    private static readonly Rgba Outer = new Rgba(.82f, .32f, 1f, .9f);
    private static readonly Rgba TerritoryFill = new Rgba(.48f, .02f, .68f, .18f);
    private static readonly float[] Xs = new float[12], Ys = new float[12];
    private static readonly float[] ZoneXs = new float[ZoneSegments], ZoneYs = new float[ZoneSegments];

    private RectTransform rootRect;
    private readonly List<RectTransform> signs = new List<RectTransform>();
    private readonly List<AvVector> strokes = new List<AvVector>();
    private readonly List<TMP_Text> portalLabels = new List<TMP_Text>();
    private readonly List<TMP_Text> zoneLabels = new List<TMP_Text>();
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
        if ((HellPortal.Count == 0 && HellTerritory.Zones.Count == 0) || map == null || map.mapImage == null || !DynamicMap.mapMaximized)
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

        if (dataDirty || zoomDirty)
        {
            if (dataDirty) pendingZoomSettle = false;
            wasVisible = true;
            lastProjected = projected;
            lastProjRev = projRev;
            lastFactor = factor;
            lastScreenScale = screenScale;
            DrawTerritory(factor, screenScale, projected);
        }

        float inverse = 1.4f / screenScale;
        bool breathTick = now >= nextBreath;
        if (breathTick) nextBreath = now + BreathInterval;
        int shown = 0;
        foreach (HellPortal portal in HellPortal.All)
        {
            if (shown >= MaxSigns || !portal.Alive || portal.IsDimensionExit != HellDimension.Inside) continue;
            GlobalPosition at = portal.Root.transform.position.ToGlobalPosition();
            if (!Project(at.x, at.z, factor, projected, out float x, out float y)) continue;
            RectTransform sign = signs[shown];
            bool newlyShown = !sign.gameObject.activeSelf;
            Vector2 pos = new Vector2(x, y);
            if (sign.anchoredPosition != pos) sign.anchoredPosition = pos;
            Vector3 scale = new Vector3(inverse, inverse, 1f);
            if (sign.localScale != scale) sign.localScale = scale;
            TMP_Text label = portalLabels[shown];
            string name = portal.IsDimensionExit ? "RETURN RIFT" : "HELLGATE";
            AvBind.Text(label, name);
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
        territory = AvVector.Create(rootRect, "Corruption fields", MaxZones * ZoneSegments * 2);
        for (int i = 0; i < MaxZones; i++)
        {
            TMP_Text label = AvText.Make(rootRect, "Territory " + i, AvTextRole.DataSmall, "", TextAlignmentOptions.Top);
            label.rectTransform.anchorMin = label.rectTransform.anchorMax = label.rectTransform.pivot = new Vector2(.5f, .5f);
            label.rectTransform.sizeDelta = new Vector2(230f, 28f);
            label.fontSize = 12f;
            label.fontStyle = FontStyles.Bold;
            label.color = HellArmy.MapInkSelected;
            label.raycastTarget = false;
            label.gameObject.SetActive(false);
            zoneLabels.Add(label);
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
            label.rectTransform.sizeDelta = new Vector2(120f, 20f);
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

    private static ulong ComputeTerritoryHash()
    {
        ulong h = 14695981039346656037UL;
        h = MixHash(h, HellDimension.Inside ? 1UL : 0UL);
        IReadOnlyList<HellTerritory.Zone> zones = HellTerritory.Zones;
        h = MixHash(h, (ulong)(uint)zones.Count);
        if (HellDimension.Inside) return h;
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
        return h;
    }

    private static ulong MixHash(ulong h, ulong v)
    {
        h ^= v;
        return h * 1099511628211UL;
    }

    private void DrawTerritory(float factor, float screenScale, bool projected)
    {
        AvQuadBuffer b = territory.Buffer;
        b.Clear();
        if (HellDimension.Inside)
        {
            for (int i = 0; i < zoneLabels.Count; i++) AvBind.Active(zoneLabels[i], false);
            territory.Commit();
            return;
        }
        int shown = 0;
        foreach (HellTerritory.Zone zone in HellTerritory.Zones)
        {
            if (shown >= MaxZones || !zone.Controlled && zone.Progress <= .01f) continue;
            GlobalPosition center = zone.Center;
            if (!Project(center.x, center.z, factor, projected, out float cx, out float cy)) continue;
            bool valid = true;
            for (int i = 0; i < ZoneSegments; i++)
            {
                float a = i * (Mathf.PI * 2f / ZoneSegments);
                if (!Project(center.x + Mathf.Cos(a) * zone.Radius, center.z + Mathf.Sin(a) * zone.Radius,
                    factor, projected, out ZoneXs[i], out ZoneYs[i])) { valid = false; break; }
            }
            if (!valid) continue;
            Rgba fill = TerritoryFill.WithAlpha(zone.Controlled ? .18f : .06f);
            for (int i = 0; i < ZoneSegments; i++)
            {
                int next = (i + 1) % ZoneSegments;

                b.Add(cx, cy, ZoneXs[i], ZoneYs[i], ZoneXs[next], ZoneYs[next], cx, cy, fill, fill, fill, fill);
                if (zone.Controlled || i % 2 == 0)
                    AvStrokes.Line(b, ZoneXs[i], ZoneYs[i], ZoneXs[next], ZoneYs[next], 1.7f / screenScale, Outer);
            }
            TMP_Text label = zoneLabels[shown];

            bool showLabel = zone.Base != null;
            AvBind.Active(label, showLabel);
            if (showLabel)
            {
                string text = zone.Controlled ? "HELL · " + zone.Label : "CORRUPTING · " + Mathf.RoundToInt(zone.Progress * 100f) + "%";
                AvBind.Text(label, text);
                label.rectTransform.anchoredPosition = new Vector2(cx, cy - 18f / screenScale);
                label.rectTransform.localScale = Vector3.one / screenScale;
            }
            shown++;
        }
        for (int i = shown; i < zoneLabels.Count; i++) AvBind.Active(zoneLabels[i], false);
        territory.Commit();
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
        var shadow = new Rgba(.018f, .006f, .025f, .48f);
        var violet = new Rgba(.45f, .24f, .56f, .68f);
        var crimson = new Rgba(.47f, .06f, .14f, .7f);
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
            Rgba edge = i % 3 == 0 ? crimson : violet;
            AvStrokes.Line(b, Xs[i], Ys[i], Xs[next], Ys[next], 3f, edge.WithAlpha(.14f));
            AvStrokes.Line(b, Xs[i], Ys[i], Xs[next], Ys[next], .9f, edge);
        }
    }
}
