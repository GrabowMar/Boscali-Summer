using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Theater.Domain.Trenches;
using BoscaliSummer.Features.Theater.Runtime.Trenches;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Theater.Presentation.Trenches;

[DefaultExecutionOrder(101)]
internal sealed class TrenchMapOverlay : MonoBehaviour, ISceneService
{
    private TrenchesSettings settings;
    private TrenchManager trenchManager;

    private DynamicMap dynamicMap;
    private GameObject layerObject;
    private TrenchMapGraphic layer;

    private bool initialized;
    private bool isMapMaximized;
    private float lastZoom = -1f;
    private FactionHQ lastHq;
    private bool lastProjectionActive;
    private int lastProjectionRevision;
    private int lastHostsRevision = -1;

    public void Configure(TrenchesSettings config, TrenchManager manager)
    {
        settings = config;
        trenchManager = manager;

        if (trenchManager != null)
        {
            trenchManager.OnLinesChanged += HandleLinesChanged;
        }
    }

    public void ResetForScene()
    {
        if (layerObject != null)
        {
            Destroy(layerObject);
            layerObject = null;
        }
        layer = null;
        dynamicMap = null;
        initialized = false;
        isMapMaximized = false;
        lastZoom = -1f;
        lastHq = null;
        lastProjectionActive = false;
        lastProjectionRevision = 0;
        lastHostsRevision = -1;
    }

    private void OnDestroy()
    {
        if (trenchManager != null)
        {
            trenchManager.OnLinesChanged -= HandleLinesChanged;
        }
        ResetForScene();
    }

    private void HandleLinesChanged()
    {
        if (isMapMaximized && layer != null)
        {
            layer.SetVerticesDirty();
        }
    }

    private void LateUpdate()
    {
        if (settings == null || !settings.Enabled.Value || !settings.ShowOnTacticalMap.Value ||
            !MissionProfile.AllowsModule("trenches"))
        {
            if (layerObject != null) layerObject.SetActive(false);
            return;
        }

        if (!initialized)
        {
            TryInitialize();
            return;
        }

        if (dynamicMap == null) return;

        bool currentMaximized = DynamicMap.mapMaximized;
        if (layerObject != null && layerObject.activeSelf != currentMaximized)
        {
            layerObject.SetActive(currentMaximized);
            if (currentMaximized && layer != null) layer.SetVerticesDirty();
        }
        isMapMaximized = currentMaximized;
        if (!currentMaximized) return;

        RectTransform targetHost = CommandOverlayState.MapProjection.TheaterVectorHost;
        if (targetHost == null && dynamicMap.mapImage != null)
            targetHost = dynamicMap.mapImage.transform as RectTransform;
        int hostsRevision = CommandOverlayState.MapProjection.HostsRevision;
        if (targetHost != null && layerObject != null &&
            (layerObject.transform.parent != targetHost || hostsRevision != lastHostsRevision))
        {
            AttachLayerToHost(targetHost);
            lastHostsRevision = hostsRevision;
            if (layer != null) layer.SetVerticesDirty();
        }

        if (layerObject != null)
        {
            float zoom = Mathf.Abs(layerObject.transform.lossyScale.x);
            if (Mathf.Abs(zoom - lastZoom) > Mathf.Max(0.0005f, Mathf.Abs(lastZoom) * 0.01f))
            {
                lastZoom = zoom;
                if (layer != null) layer.SetVerticesDirty();
            }
        }
        if (dynamicMap.HQ != lastHq)
        {
            lastHq = dynamicMap.HQ;
            if (layer != null) layer.SetVerticesDirty();
        }
        bool projected = CommandOverlayState.MapProjection.IsActive;
        int projectionRevision = projected ? CommandOverlayState.MapProjection.Revision : 0;
        if (projected != lastProjectionActive || projectionRevision != lastProjectionRevision)
        {
            lastProjectionActive = projected;
            lastProjectionRevision = projectionRevision;
            if (layer != null) layer.SetVerticesDirty();
        }
    }

    private void TryInitialize()
    {
        dynamicMap = SceneSingleton<DynamicMap>.i;
        if (dynamicMap == null || dynamicMap.mapImage == null) return;

        if (!dynamicMap.mapImage.TryGetComponent<RectTransform>(out var mapImageRect)) return;

        layerObject = new GameObject("TrenchMapLayer", typeof(RectTransform));
        RectTransform initialHost = CommandOverlayState.MapProjection.TheaterVectorHost;
        if (initialHost == null) initialHost = mapImageRect;
        AttachLayerToHost(initialHost);
        lastHostsRevision = CommandOverlayState.MapProjection.HostsRevision;

        layer = layerObject.AddComponent<TrenchMapGraphic>();
        layer.raycastTarget = false;
        layer.SetSource(trenchManager, dynamicMap);

        lastZoom = Mathf.Abs(layerObject.transform.lossyScale.x);
        lastHq = dynamicMap.HQ;
        initialized = true;
        isMapMaximized = DynamicMap.mapMaximized;
        layerObject.SetActive(isMapMaximized);
        Plugin.Logger?.LogInfo("[TRENCHES] Tactical map overlay initialized.");
    }

    private void AttachLayerToHost(RectTransform host)
    {
        if (layerObject == null || host == null) return;
        layerObject.transform.SetParent(host, false);
        RectTransform layerRect = layerObject.GetComponent<RectTransform>();
        layerRect.anchorMin = Vector2.zero;
        layerRect.anchorMax = Vector2.one;
        layerRect.offsetMin = Vector2.zero;
        layerRect.offsetMax = Vector2.zero;
        layerRect.pivot = new Vector2(0.5f, 0.5f);
        layerRect.localScale = Vector3.one;
        layerRect.localPosition = Vector3.zero;
        layerObject.transform.SetAsLastSibling();
    }
}

internal sealed class TrenchMapGraphic : MaskableGraphic
{
    private const float FireHalfWidth = 1.7f;
    private const float RearHalfWidth = 1.0f;
    private const float LinkHalfWidth = 0.8f;
    private const float UnderExtra = 1.0f;
    private const float ToothSpacingPixels = 13f;
    private const float ToothLengthPixels = 6.5f;
    private const float ToothHalfWidthPixels = 1.1f;
    private const float MarkHalfSizePixels = 1.7f;
    private const float StepPixels = 2f;
    private const int MaximumSegments = 640;
    private const int MaximumSegmentsPerStroke = 200;
    private const int MaximumVertices = 12000;

    private static readonly Color32 Under = new Color32(5, 8, 12, 160);
    private static readonly Color32 FriendlyInk = new Color32(88, 200, 255, 235);
    private static readonly Color32 HostileInk = new Color32(255, 74, 61, 235);
    private static readonly Color32 SuppressedInk = new Color32(255, 176, 46, 235);
    private static readonly Color32 NeutralizedInk = new Color32(150, 150, 150, 190);

    private TrenchManager manager;
    private DynamicMap map;
    private static bool populateProjected;
    private static bool populateUseSurface;
    private static Matrix4x4 populateToSurface = Matrix4x4.identity;

    public void SetSource(TrenchManager source, DynamicMap dynamicMap)
    {
        manager = source;
        map = dynamicMap;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (manager == null || map == null || !isActiveAndEnabled) return;

        float factor = map.mapDisplayFactor;
        populateProjected = CommandOverlayState.MapProjection.IsActive;
        if (!populateProjected && !(factor > 0.0001f)) return;
        Transform mapImg = map.mapImage != null ? map.mapImage.transform : null;
        populateUseSurface = mapImg != null && transform.parent != mapImg;
        populateToSurface = populateUseSurface
            ? rectTransform.worldToLocalMatrix * mapImg.localToWorldMatrix
            : Matrix4x4.identity;

        float scale = Mathf.Abs(transform.lossyScale.x);
        if (!(scale > 1e-4f)) scale = 1f;
        float pixel = 1f / scale;

        IReadOnlyList<TrenchLine> lines = manager.DisplayLines;

        float step = Mathf.Max(pixel * StepPixels, Measure(lines, factor) / MaximumSegments);
        for (int i = 0; i < lines.Count; i++)
        {
            TrenchLine line = lines[i];
            if (line == null || line.Curve == null) continue;

            Color32 ink = InkFor(line);
            Color32 rear = ink;
            rear.a = 150;

            Stroke(vh, line.Curve, factor, step, pixel, FireHalfWidth, ink);
            Teeth(vh, line.Curve, line.Threat, factor, pixel, ink);
            Stroke(vh, line.Support, factor, step, pixel, RearHalfWidth, rear);
            Stroke(vh, line.Redoubt, factor, step, pixel, RearHalfWidth, rear);
            StrokeAll(vh, line.Links, factor, step, pixel, LinkHalfWidth, rear);
            StrokeAll(vh, line.Spurs, factor, step, pixel, LinkHalfWidth, rear);
            Marks(vh, line, factor, pixel, ink);
            States(vh, line, factor, pixel, ink);

            if (vh.currentVertCount > MaximumVertices) return;
        }
    }

    private static float Measure(IReadOnlyList<TrenchLine> lines, float factor)
    {
        float total = 0f;
        for (int i = 0; i < lines.Count; i++)
        {
            TrenchLine line = lines[i];
            if (line == null) continue;
            total += Length(line.Curve, factor);
            total += Length(line.Support, factor);
            total += Length(line.Redoubt, factor);
            total += LengthAll(line.Links, factor);
            total += LengthAll(line.Spurs, factor);
        }
        return total;
    }

    private static float Length(Vector3[] path, float factor)
    {
        if (path == null || path.Length < 2) return 0f;
        float total = 0f;
        for (int i = 1; i < path.Length; i++)
            total += (ToLocal(path[i], factor) - ToLocal(path[i - 1], factor)).magnitude;
        return total;
    }

    private static float LengthAll(Vector3[][] traces, float factor)
    {
        if (traces == null) return 0f;
        float total = 0f;
        for (int t = 0; t < traces.Length; t++) total += Length(traces[t], factor);
        return total;
    }

    private Color32 InkFor(TrenchLine line)
    {
        if (line.Overrun) return NeutralizedInk;
        if (line.Suppressed) return SuppressedInk;
        if (line.OwnerHq != null) return line.OwnerHq == map.HQ ? FriendlyInk : HostileInk;
        if (map.HQ != null && line.OwnerHash != 0 && line.OwnerHash == TrenchWire.OwnerHashFor(map.HQ.name))
            return FriendlyInk;
        return HostileInk;
    }

    private static void Marks(VertexHelper vh, TrenchLine line, float factor, float pixel, Color32 ink)
    {
        int budget = Mathf.Clamp(line.DefenderCount, 0, TrenchTraceMath.DefenderBudget(line.Stage));
        Vector3[] nodes = line.Nodes;
        if (budget > 0 && nodes != null && nodes.Length > 0)
        {
            for (int slot = 0; slot < budget; slot++)
                Mark(vh, nodes, TrenchTraceMath.NodeFraction(slot, budget), factor, pixel, ink);
        }
        else if (budget > 0)
        {
            Mark(vh, line.Anchors, 0.15f, factor, pixel, ink);
            Mark(vh, line.Anchors, 0.5f, factor, pixel, ink);
            Mark(vh, line.Anchors, 0.85f, factor, pixel, ink);
        }
        Mark(vh, line.SupportAnchors, 0.5f, factor, pixel, ink);
    }

    private static void Mark(VertexHelper vh, Vector3[] anchors, float fraction, float factor,
        float pixel, Color32 ink)
    {
        if (anchors == null || anchors.Length == 0) return;
        Vector3 anchor = anchors[Mathf.Clamp(Mathf.RoundToInt(fraction * (anchors.Length - 1)), 0, anchors.Length - 1)];
        AddRect(vh, ToLocal(anchor, factor), MarkHalfSizePixels * pixel, ink);
    }

    private static void States(VertexHelper vh, TrenchLine line, float factor, float pixel, Color32 ink)
    {
        Vector2 at = ToLocal(line.Center, factor);
        if (line.Overrun && line.DefenderCount <= 0)
        {
            float arm = 4f * pixel;
            AvMesh.Segment(vh, at + new Vector2(-arm, -arm), at + new Vector2(arm, arm), pixel * 1.2f, ink, 0f);
            AvMesh.Segment(vh, at + new Vector2(-arm, arm), at + new Vector2(arm, -arm), pixel * 1.2f, ink, 0f);
            return;
        }
        for (int tick = 0; tick < (int)line.Stage; tick++)
        {
            float x = at.x + (tick - 2) * 3f * pixel;
            AvMesh.Segment(vh, new Vector2(x, at.y + 6f * pixel), new Vector2(x, at.y + 9f * pixel), pixel, ink, 0f);
        }
    }

    private static void StrokeAll(VertexHelper vh, Vector3[][] traces, float factor, float step,
        float pixel, float halfWidthPixels, Color32 ink)
    {
        if (traces == null) return;
        for (int t = 0; t < traces.Length; t++)
            Stroke(vh, traces[t], factor, step, pixel, halfWidthPixels, ink);
    }

    private static void Stroke(VertexHelper vh, Vector3[] path, float factor, float step,
        float pixel, float halfWidthPixels, Color32 ink)
    {
        if (path == null || path.Length < 2) return;
        Vector2 anchor = ToLocal(path[0], factor);
        int segments = 0;
        for (int i = 1; i < path.Length; i++)
        {
            Vector2 here = ToLocal(path[i], factor);
            if (i < path.Length - 1 && (here - anchor).sqrMagnitude < step * step) continue;

            float half = halfWidthPixels * pixel;
            AvMesh.Segment(vh, anchor, here, half + UnderExtra * pixel, Under, 0f);
            AvMesh.Segment(vh, anchor, here, half, ink, 0f);
            anchor = here;
            if (++segments >= MaximumSegmentsPerStroke) return;
        }
    }

    private static void Teeth(VertexHelper vh, Vector3[] path, Vector3[] threat, float factor,
        float pixel, Color32 ink)
    {
        if (path == null || path.Length < 2) return;
        float spacing = ToothSpacingPixels * pixel;
        float sinceTooth = spacing;
        int teeth = 0;
        for (int i = 0; i + 1 < path.Length && teeth < MaximumSegmentsPerStroke; i++)
        {
            Vector2 a = ToLocal(path[i], factor);
            Vector2 b = ToLocal(path[i + 1], factor);
            Vector2 delta = b - a;
            float length = delta.magnitude;
            if (length < 1e-4f) continue;

            sinceTooth += length;
            if (sinceTooth < spacing) continue;
            sinceTooth = 0f;

            Vector2 side = new Vector2(-delta.y, delta.x) / length;
            Vector2 enemy = ThreatAt(threat, i);
            if (enemy.sqrMagnitude > 1e-6f && Vector2.Dot(side, enemy) < 0f) side = -side;
            AvMesh.Segment(vh, b, b + side * (ToothLengthPixels * pixel),
                ToothHalfWidthPixels * pixel, ink, 0f);
            teeth++;
        }
    }

    private static Vector2 ThreatAt(Vector3[] threat, int index)
    {
        if (threat == null || threat.Length == 0) return Vector2.zero;
        Vector3 direction = threat[Mathf.Min(index, threat.Length - 1)];
        return new Vector2(direction.x, direction.z);
    }

    private static Vector2 ToLocal(Vector3 world, float factor)
    {
        Vector2 pt;
        if (populateProjected &&
            CommandOverlayState.MapProjection.TryProject(world.x, world.z, out float x, out float y))
            pt = new Vector2(x, y);
        else
            pt = new Vector2(world.x * factor, world.z * factor);
        if (populateUseSurface)
            pt = populateToSurface.MultiplyPoint3x4(new Vector3(pt.x, pt.y, 0f));
        return pt;
    }

    private static void AddRect(VertexHelper vh, Vector2 center, float half, Color32 ink)
        => AvMesh.Quad(vh,
            new Vector2(center.x - half, center.y - half),
            new Vector2(center.x - half, center.y + half),
            new Vector2(center.x + half, center.y + half),
            new Vector2(center.x + half, center.y - half), ink);
}
