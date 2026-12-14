using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Theater.Runtime.UrbanCombat;

namespace BoscaliSummer.Features.Theater.Presentation.UrbanCombat;

[DefaultExecutionOrder(1002)]
internal sealed class UrbanSiegeMapLayer : MonoBehaviour, ISceneService
{
    private const float PollInterval = 0.25f;
    private const float AnimIntervalSeconds = 0.15f;

    private RectTransform mapRoot;
    private MapOverlayHost staticHost;
    private MapOverlayHost animHost;
    private float nextPoll, nextZoomRebuildAt, nextAnimRebuildAt;
    private float lastFactor = -1f, lastScreenScale = -1f;
    private ulong lastPolledHash;
    private int lastProjectionRevision = -1;
    private int lastHostsRevision = -1;
    private bool wasVisible, polledDirty, pendingZoomSettle, hasBreaching, animWasNonEmpty, lastProjected, useSurface;
    private Matrix4x4 imageToSurface = Matrix4x4.identity;
    private readonly List<StrongpointPip> pipBuffer = new List<StrongpointPip>(96);

    public void ResetForScene()
    {
        nextPoll = nextZoomRebuildAt = nextAnimRebuildAt = 0f;
        lastFactor = lastScreenScale = -1f;
        lastPolledHash = 0UL;
        lastProjectionRevision = -1;
        lastHostsRevision = -1;
        wasVisible = polledDirty = pendingZoomSettle = hasBreaching = animWasNonEmpty = lastProjected = useSurface = false;
        imageToSurface = Matrix4x4.identity;
        pipBuffer.Clear();
        staticHost?.Destroy();
        animHost?.Destroy();
        staticHost = null;
        animHost = null;
        if (mapRoot != null) Destroy(mapRoot.gameObject);
        mapRoot = null;
    }

    private void OnDestroy() => ResetForScene();

    private void LateUpdate()
    {
        if (Application.isBatchMode) return;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (!MissionProfile.AllowsModule("urban-combat") ||
            map == null || map.mapImage == null || !DynamicMap.mapMaximized)
        {
            HideLayer();
            return;
        }

        float now = Time.unscaledTime;
        if (now >= nextPoll)
        {
            nextPoll = now + PollInterval;
            pipBuffer.Clear();
            if (BaseDefenseAlarmService.Active != null)
                BaseDefenseAlarmService.Active.CopyVisibleStrongpoints(map.HQ, pipBuffer);
            UpdatePollHash();
        }

        if (pipBuffer.Count == 0)
        {
            HideLayer();
            return;
        }

        if (mapRoot == null && !EnsureLayer(map)) return;
        AvBind.Active(mapRoot, true);
        RectTransform targetHost = CommandOverlayState.MapProjection.TheaterVectorHost;
        if (targetHost == null) targetHost = map.mapImage.transform as RectTransform;
        bool onMapImage = targetHost == (map.mapImage.transform as RectTransform);
        int hostsRev = CommandOverlayState.MapProjection.HostsRevision;
        bool hostChanged = mapRoot.parent != targetHost || hostsRev != lastHostsRevision;
        if (hostChanged && targetHost != null)
        {
            AttachToHost(targetHost, onMapImage);
            lastHostsRevision = hostsRev;
        }
        AvBind.SiblingLast(mapRoot);
        useSurface = !onMapImage;
        imageToSurface = useSurface
            ? mapRoot.worldToLocalMatrix * map.mapImage.transform.localToWorldMatrix
            : Matrix4x4.identity;

        float factor = map.mapDisplayFactor;
        float screenScale = Mathf.Abs(mapRoot.lossyScale.x);
        bool projected = CommandOverlayState.MapProjection.IsActive;
        if ((!projected && (!float.IsFinite(factor) || factor <= 0f)) || !float.IsFinite(screenScale) || screenScale < 0.001f)
        {
            HideLayer();
            return;
        }

        int projRev = projected ? CommandOverlayState.MapProjection.Revision : 0;

        bool scaleChanged = lastScreenScale < 0f || Mathf.Abs(screenScale - lastScreenScale) > Mathf.Max(0.002f, lastScreenScale * 0.04f);
        bool factorChanged = lastFactor < 0f || Mathf.Abs(factor - lastFactor) > Mathf.Max(1e-5f, lastFactor * 0.04f);
        bool zoomDrifted = !scaleChanged && !factorChanged &&
            (Mathf.Abs(screenScale - lastScreenScale) > Mathf.Max(0.0005f, lastScreenScale * 0.008f) ||
             Mathf.Abs(factor - lastFactor) > Mathf.Max(1e-5f, lastFactor * 0.008f));

        bool dataDirty = !wasVisible || polledDirty || hostChanged || projected != lastProjected || projRev != lastProjectionRevision;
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

        bool staticDirty = dataDirty || zoomDirty;
        bool animDirty = (hasBreaching && (staticDirty || now >= nextAnimRebuildAt)) || (!hasBreaching && animWasNonEmpty);
        if (!staticDirty && !animDirty) return;

        if (staticDirty)
        {
            if (dataDirty) pendingZoomSettle = false;
            wasVisible = true;
            lastProjected = projected;
            lastProjectionRevision = projRev;
            lastFactor = factor;
            lastScreenScale = screenScale;
            RebuildStatic(projected, factor, 1f / screenScale);
        }

        if (animDirty)
        {
            nextAnimRebuildAt = now + AnimIntervalSeconds;
            RebuildAnim(projected, lastFactor, 1f / lastScreenScale, now);
        }
    }

    private void HideLayer()
    {
        wasVisible = false;
        AvBind.Active(mapRoot, false);
    }

    private bool EnsureLayer(DynamicMap map)
    {
        if (map == null || map.mapImage == null) return false;
        var rootGo = new GameObject("Boscali Strongpoints Map Layer", typeof(RectTransform));
        mapRoot = (RectTransform)rootGo.transform;
        RectTransform host = CommandOverlayState.MapProjection.TheaterVectorHost;
        if (host == null) host = map.mapImage.transform as RectTransform;
        AttachToHost(host, host == (map.mapImage.transform as RectTransform));
        lastHostsRevision = CommandOverlayState.MapProjection.HostsRevision;
        CanvasGroup group = rootGo.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;
        staticHost = MapOverlayHost.Create(mapRoot, "StrongpointStaticCanvas", interactive: false, vectorCapacity: 512);
        animHost = MapOverlayHost.Create(mapRoot, "StrongpointAnimCanvas", interactive: false, vectorCapacity: 128);
        animWasNonEmpty = false;
        return staticHost != null && animHost != null;
    }

    private void AttachToHost(Transform hostTransform, bool onMapImage)
    {
        mapRoot.SetParent(hostTransform, false);
        if (onMapImage)
        {
            mapRoot.anchorMin = mapRoot.anchorMax = mapRoot.pivot = new Vector2(0.5f, 0.5f);
            mapRoot.sizeDelta = mapRoot.anchoredPosition = Vector2.zero;
        }
        else
        {
            AvLay.Fill(mapRoot);
            mapRoot.pivot = new Vector2(0.5f, 0.5f);
        }
        mapRoot.localScale = Vector3.one;
        mapRoot.localPosition = Vector3.zero;
    }

    private void UpdatePollHash()
    {
        ulong hash = 14695981039346656037UL;
        bool breaching = false;
        for (int i = 0; i < pipBuffer.Count; i++)
        {
            StrongpointPip pip = pipBuffer[i];
            if (!pip.IsSpotted) continue;
            if (pip.IsBreaching) breaching = true;
            hash = MixHash(hash, pip.Position.x);
            hash = MixHash(hash, pip.Position.z);
            hash = MixHash(hash, pip.IsFriendly ? 1UL : 0UL);
            hash = MixHash(hash, (ulong)(uint)pip.DamageStage);
            hash = MixHash(hash, pip.IsBreaching ? 1UL : 0UL);
        }
        hasBreaching = breaching;
        if (hash != lastPolledHash)
        {
            lastPolledHash = hash;
            polledDirty = true;
        }
    }

    private static ulong MixHash(ulong h, float value)
    {
        int quantized = Mathf.RoundToInt(value * 10f);
        return MixHash(h, (ulong)(uint)quantized);
    }

    private static ulong MixHash(ulong h, ulong v)
    {
        h ^= v;
        return h * 1099511628211UL;
    }

    private void RebuildStatic(bool projected, float factor, float invScale)
    {
        if (staticHost == null || staticHost.Vector == null) return;
        float r = 6f * invScale;
        float w = 1.8f * invScale;

        AvQuadBuffer buf = staticHost.Vector.Buffer;
        buf.Clear();

        for (int i = 0; i < pipBuffer.Count; i++)
        {
            StrongpointPip pip = pipBuffer[i];
            if (!pip.IsSpotted || pip.IsBreaching) continue;
            if (!TryProjectPip(in pip, projected, factor, out float cx, out float cy)) continue;

            Rgba color = pip.IsFriendly
                ? (pip.DamageStage >= 2 ? new Rgba(0.35f, 0.72f, 0.65f, 0.85f) : new Rgba(0.32f, 0.92f, 0.65f, 0.92f))
                : (pip.DamageStage >= 2 ? new Rgba(0.95f, 0.52f, 0.25f, 0.9f) : new Rgba(1f, 0.30f, 0.26f, 0.95f));

            DrawDiamond(buf, cx, cy, r, w, color);
        }

        staticHost.Vector.Commit();
    }

    private void RebuildAnim(bool projected, float factor, float invScale, float now)
    {
        if (animHost == null || animHost.Vector == null) return;
        AvQuadBuffer buf = animHost.Vector.Buffer;
        buf.Clear();

        if (hasBreaching)
        {
            float r = 6f * invScale;
            float r2 = r * 1.55f;
            float w = 1.8f * invScale;
            float pulse = 0.55f + 0.45f * Mathf.Sin(now * 6f);
            var inner = new Rgba(1f, 0.78f, 0.22f, pulse);
            var ring = new Rgba(1f, 0.85f, 0.35f, pulse * 0.75f);

            for (int i = 0; i < pipBuffer.Count; i++)
            {
                StrongpointPip pip = pipBuffer[i];
                if (!pip.IsSpotted || !pip.IsBreaching) continue;
                if (!TryProjectPip(in pip, projected, factor, out float cx, out float cy)) continue;

                DrawDiamond(buf, cx, cy, r, w, inner);
                DrawDiamond(buf, cx, cy, r2, w * 0.8f, ring);
            }
        }

        bool hasQuads = buf.Count > 0;
        if (hasQuads || animWasNonEmpty)
        {
            animHost.Vector.Commit();
            animWasNonEmpty = hasQuads;
        }
    }

    private bool TryProjectPip(in StrongpointPip pip, bool projected, float factor, out float cx, out float cy)
    {
        if (projected)
        {
            if (!CommandOverlayState.MapProjection.TryProject(pip.Position.x, pip.Position.z, out cx, out cy)) return false;
        }
        else
        {
            cx = pip.Position.x * factor;
            cy = pip.Position.z * factor;
        }
        if (useSurface)
        {
            Vector3 mapped = imageToSurface.MultiplyPoint3x4(new Vector3(cx, cy, 0f));
            cx = mapped.x;
            cy = mapped.y;
        }
        return float.IsFinite(cx) && float.IsFinite(cy);
    }

    private static void DrawDiamond(AvQuadBuffer buf, float cx, float cy, float r, float w, Rgba color)
    {
        // Diamond marker representing a fortified urban strongpoint.
        AvStrokes.Line(buf, cx, cy + r, cx + r, cy, w, color);
        AvStrokes.Line(buf, cx + r, cy, cx, cy - r, w, color);
        AvStrokes.Line(buf, cx, cy - r, cx - r, cy, w, color);
        AvStrokes.Line(buf, cx - r, cy, cx, cy + r, w, color);
    }
}
