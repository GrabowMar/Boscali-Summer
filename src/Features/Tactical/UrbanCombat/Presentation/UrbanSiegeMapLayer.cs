using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.UrbanCombat.Presentation
{
    [DefaultExecutionOrder(1002)]
    internal sealed class UrbanSiegeMapLayer : MonoBehaviour, ISceneService
    {
        private const float PollInterval = 0.25f;

        private RectTransform mapRoot;
        private AvVector pips;
        private float nextPoll;
        private readonly List<StrongpointPip> pipBuffer = new List<StrongpointPip>(96);

        public void ResetForScene()
        {
            nextPoll = 0f;
            pipBuffer.Clear();
            if (mapRoot != null) Destroy(mapRoot.gameObject);
            mapRoot = null;
            pips = null;
        }

        private void OnDestroy() => ResetForScene();

        private void LateUpdate()
        {
            if (Application.isBatchMode) return;
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map == null || map.mapImage == null || !DynamicMap.mapMaximized)
            {
                if (mapRoot != null) mapRoot.gameObject.SetActive(false);
                return;
            }

            if (Time.unscaledTime >= nextPoll)
            {
                nextPoll = Time.unscaledTime + PollInterval;
                pipBuffer.Clear();
                if (ModuleServices.TryGet(out IUrbanSiegeView view))
                    view.CopyVisibleStrongpoints(map.HQ, pipBuffer);
            }

            if (pipBuffer.Count == 0)
            {
                if (mapRoot != null) mapRoot.gameObject.SetActive(false);
                return;
            }

            if (mapRoot == null)
            {
                var rootGo = new GameObject("Boscali Strongpoints Map Layer", typeof(RectTransform));
                mapRoot = (RectTransform)rootGo.transform;
                mapRoot.sizeDelta = Vector2.zero;
                mapRoot.SetParent(map.mapImage.transform, false);
                mapRoot.anchorMin = mapRoot.anchorMax = mapRoot.pivot = new Vector2(0.5f, 0.5f);
                mapRoot.anchoredPosition = Vector2.zero;
                CanvasGroup group = rootGo.AddComponent<CanvasGroup>();
                group.blocksRaycasts = false;
                group.interactable = false;
                pips = AvVector.Create(mapRoot, "Strongpoint pips", 512);
            }

            mapRoot.gameObject.SetActive(true);
            if (mapRoot.parent != map.mapImage.transform)
            {
                mapRoot.SetParent(map.mapImage.transform, false);
                mapRoot.anchorMin = mapRoot.anchorMax = mapRoot.pivot = new Vector2(0.5f, 0.5f);
                mapRoot.anchoredPosition = Vector2.zero;
            }
            mapRoot.SetAsLastSibling();

            float factor = map.mapDisplayFactor;
            float screenScale = Mathf.Abs(mapRoot.lossyScale.x);
            if (!float.IsFinite(factor) || factor <= 0f || !float.IsFinite(screenScale) || screenScale < 0.001f)
            {
                mapRoot.gameObject.SetActive(false);
                return;
            }

            bool projected = ModuleServices.TryGet(out IMapProjection projection) && projection.IsActive;
            float invScale = 1f / screenScale;
            float r = 6f * invScale;
            float w = 1.8f * invScale;
            float pulse = 0.55f + 0.45f * Mathf.Sin(Time.unscaledTime * 6f);

            AvQuadBuffer buf = pips.Buffer;
            buf.Clear();

            for (int i = 0; i < pipBuffer.Count; i++)
            {
                StrongpointPip pip = pipBuffer[i];
                if (!pip.IsSpotted) continue;
                float cx = pip.Position.x * factor;
                float cy = pip.Position.z * factor;
                if (projected && !projection.TryProject(pip.Position.x, pip.Position.z, out cx, out cy)) continue;

                Rgba color;
                if (pip.IsBreaching)
                    color = new Rgba(1f, 0.78f, 0.22f, pulse);
                else if (pip.IsFriendly)
                    color = pip.DamageStage >= 2 ? new Rgba(0.35f, 0.72f, 0.65f, 0.85f) : new Rgba(0.32f, 0.92f, 0.65f, 0.92f);
                else
                    color = pip.DamageStage >= 2 ? new Rgba(0.95f, 0.52f, 0.25f, 0.9f) : new Rgba(1f, 0.30f, 0.26f, 0.95f);

                // Diamond marker representing a fortified urban strongpoint.
                AvStrokes.Line(buf, cx, cy + r, cx + r, cy, w, color);
                AvStrokes.Line(buf, cx + r, cy, cx, cy - r, w, color);
                AvStrokes.Line(buf, cx, cy - r, cx - r, cy, w, color);
                AvStrokes.Line(buf, cx - r, cy, cx, cy + r, w, color);

                if (pip.IsBreaching)
                {
                    float r2 = r * 1.55f;
                    var ring = new Rgba(1f, 0.85f, 0.35f, pulse * 0.75f);
                    AvStrokes.Line(buf, cx, cy + r2, cx + r2, cy, w * 0.8f, ring);
                    AvStrokes.Line(buf, cx + r2, cy, cx, cy - r2, w * 0.8f, ring);
                    AvStrokes.Line(buf, cx, cy - r2, cx - r2, cy, w * 0.8f, ring);
                    AvStrokes.Line(buf, cx - r2, cy, cx, cy + r2, w * 0.8f, ring);
                }
            }

            pips.Commit();
        }
    }
}
