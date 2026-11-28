using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Core.Territory;
using BoscaliSummer.Features.Command.Configuration;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Features.Command.Presentation.MapUi;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation
{
    internal sealed class ComMapOverlay : MonoBehaviour, ISceneService
    {
        private const int BaseTextureWidth = TacticalSectorGrid.MaximumTextureSize;

        private CommandSettings settings;

        private DynamicMap dynamicMap;
        private GameObject overlayObj;
        private RawImage overlayImage;
        private FrontlineGraphic frontlineGraphic;
        private Texture2D overlayTexture;
        private TacticalSectorGrid sectorGrid;

        private float nextGridUpdate;
        private FactionHQ gridHq;
        private bool isMapMaximized;
        private bool initialized;

        private const float BakeMinInterval = 3f;
        private float lastBakeTime = -999f;
        private ulong lastBakeDisplayHash;
        private bool lastBakeShowSectors;
        private float lastBakeOverlayAlpha = -1f;
        private int lastBakeTexW;
        private int lastBakeTexH;
        private bool hasBakedTexture;

        private sealed class BakeJob
        {
            internal Task Task;
            internal Color32[] Pixels;
            internal int Width;
            internal int Height;
            internal Exception Error;
            internal bool Discard;
        }

        private TacticalSectorGrid bakeGrid;
        private BakeJob pendingBake;
        private bool bakeFaultLogged;
        private bool textureClear;

        public TacticalSectorGrid Grid => sectorGrid;

        public bool LayersAvailable => initialized && dynamicMap != null;

        public bool HasControlData => gridHq != null;

        public float CellMetres => sectorGrid != null ? sectorGrid.CellSize : 0f;

        public bool ControlFieldVisible => settings != null && settings.FrontlinesOverlay.Value;

        public bool FrontLineVisible => ControlFieldVisible && settings != null && settings.FrontlineTrace.Value;

        public void SetControlFieldVisible(bool visible)
        {
            if (settings == null || settings.FrontlinesOverlay.Value == visible) return;
            settings.FrontlinesOverlay.Value = visible;
            SyncSettings();
        }

        public void SetFrontLineVisible(bool visible)
        {
            if (settings == null || settings.FrontlineTrace.Value == visible) return;
            settings.FrontlineTrace.Value = visible;
            SyncSettings();
        }

        public void Configure(CommandSettings config)
        {
            settings = config;

            float cell = settings.GridCellSizeMetres.Value;
            sectorGrid = new TacticalSectorGrid(cell > 0f ? cell : TacticalSectorGrid.DefaultCellSize, 100000f);

            DynamicMapMaximizePatch.OnMaximized += HandleMapMaximized;
            DynamicMapMinimizePatch.OnMinimized += HandleMapMinimized;
        }

        public void ResetForScene()
        {
            if (overlayObj != null)
            {
                Destroy(overlayObj);
                overlayObj = null;
            }
            overlayImage = null;
            if (frontlineGraphic != null)
            {
                Destroy(frontlineGraphic.gameObject);
                frontlineGraphic = null;
            }

            if (overlayTexture != null)
            {
                Destroy(overlayTexture);
                overlayTexture = null;
            }

            sectorGrid = FreshGrid();

            if (pendingBake != null) pendingBake.Discard = true;
            pendingBake = null;
            bakeGrid = null;
            bakeFaultLogged = false;
            textureClear = false;

            dynamicMap = null;
            initialized = false;
            isMapMaximized = false;
            nextGridUpdate = 0f;
            gridHq = null;
            hasBakedTexture = false;
            lastBakeDisplayHash = 0UL;
            TheaterFrame.Invalidate();
        }

        public void SyncSettings()
        {
            nextGridUpdate = 0f;
            if (initialized && isMapMaximized)
            {
                UpdateSectorGrid();
            }
        }

        private void OnDestroy()
        {
            DynamicMapMaximizePatch.OnMaximized -= HandleMapMaximized;
            DynamicMapMinimizePatch.OnMinimized -= HandleMapMinimized;
            ResetForScene();
        }

        private void HandleMapMaximized()
        {
            isMapMaximized = true;
            nextGridUpdate = 0f;
            lastBakeTime = -999f;
            SetOverlayVisible(true);
        }

        private void HandleMapMinimized()
        {
            isMapMaximized = false;
            SetOverlayVisible(false);
        }

        private void SetOverlayVisible(bool visible)
        {
            if (overlayObj != null) overlayObj.SetActive(visible);
            if (frontlineGraphic != null) frontlineGraphic.gameObject.SetActive(visible);
        }

        private void Update()
        {
            PollBake();

            if (settings == null || !settings.Enabled.Value)
            {
                SetOverlayVisible(false);
                return;
            }

            if (dynamicMap == null) dynamicMap = SceneSingleton<DynamicMap>.i;
            if (dynamicMap == null) return;
            isMapMaximized = DynamicMap.mapMaximized;
            bool quickMap = !isMapMaximized && Runtime.MapHoldKey.ShowOverlays;
            bool showOverlay = isMapMaximized || quickMap;

            if (showOverlay && !initialized) TryInitialize();

            if (overlayObj != null && overlayObj.activeSelf != showOverlay)
            {
                SetOverlayVisible(showOverlay);
            }
            if (overlayImage != null)
            {
                Color tint = Color.white;
                if (quickMap) tint.a = 0.65f;
                if (overlayImage.color != tint) overlayImage.color = tint;
            }

            if (showOverlay && overlayObj != null && dynamicMap.mapImage != null && overlayObj.transform.parent != dynamicMap.mapImage.transform)
            {
                overlayObj.transform.SetParent(dynamicMap.mapImage.transform, false);
                RectTransform overlayRect = overlayObj.GetComponent<RectTransform>();
                overlayRect.anchorMin = Vector2.zero;
                overlayRect.anchorMax = Vector2.one;
                overlayRect.offsetMin = Vector2.zero;
                overlayRect.offsetMax = Vector2.zero;
                overlayRect.localScale = Vector3.one;
                overlayRect.localPosition = Vector3.zero;
            }

            float now = Time.unscaledTime;

            if (now >= nextGridUpdate)
            {
                nextGridUpdate = now + Math.Max(0.2f, settings.GridRefreshInterval.Value);
                UpdateSectorGrid(showOverlay && initialized);
            }
        }

        private void EnsureTexture(int texW, int texH)
        {
            if (overlayTexture != null && overlayTexture.width == texW && overlayTexture.height == texH)
                return;

            if (overlayTexture != null)
            {
                Destroy(overlayTexture);
            }

            overlayTexture = new Texture2D(texW, texH, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            textureClear = false;
            ClearTexture(texW, texH);

            if (overlayImage != null)
            {
                overlayImage.texture = overlayTexture;
            }
        }

        private void ClearTexture(int texW, int texH)
        {
            if (textureClear) return;
            Color32[] transparentPixels = new Color32[texW * texH];
            overlayTexture.SetPixels32(transparentPixels);
            overlayTexture.Apply(false);
            textureClear = true;
        }

        private void PollBake()
        {
            BakeJob job = pendingBake;
            if (job == null || !job.Task.IsCompleted) return;
            pendingBake = null;

            nextGridUpdate = 0f;
            if (job.Task.IsFaulted && job.Error == null) job.Error = job.Task.Exception?.GetBaseException();
            if (job.Error != null)
            {
                if (!bakeFaultLogged)
                {
                    bakeFaultLogged = true;
                    Plugin.Logger?.LogWarning("[COM] Tactical overlay bake failed: " + job.Error.Message);
                }
                return;
            }
            if (job.Discard || job.Pixels == null) return;
            if (overlayTexture == null || overlayTexture.width != job.Width || overlayTexture.height != job.Height)
            {
                hasBakedTexture = false;
                return;
            }
            overlayTexture.SetPixels32(job.Pixels);
            overlayTexture.Apply(false);
            textureClear = false;
        }

        private void StartBake(int texW, int texH, float overlayAlpha)
        {
            if (bakeGrid == null || !bakeGrid.SharesBakeLayout(sectorGrid)) bakeGrid = sectorGrid.NewBakeTwin();
            bakeGrid.CopyBakeStateFrom(sectorGrid);
            TacticalSectorGrid grid = bakeGrid;
            var job = new BakeJob { Width = texW, Height = texH };
            job.Task = Task.Run(() =>
            {
                try { job.Pixels = grid.BakeTexture(texW, texH, true, overlayAlpha); }
                catch (Exception ex) { job.Error = ex; }
            });
            pendingBake = job;
        }

        private void TryInitialize()
        {
            dynamicMap = SceneSingleton<DynamicMap>.i;
            if (dynamicMap == null || dynamicMap.mapImage == null) return;

            RectTransform mapImageRect = dynamicMap.mapImage.GetComponent<RectTransform>();
            if (mapImageRect == null) return;

            Vector2 mapSize = TheaterFrame.Resolve(dynamicMap);
            overlayObj = new GameObject("ComSectorGridOverlay", typeof(RectTransform), typeof(RawImage));
            overlayObj.transform.SetParent(dynamicMap.mapImage.transform, false);

            RectTransform overlayRect = overlayObj.GetComponent<RectTransform>();
            overlayRect.anchorMin = Vector2.zero;
            overlayRect.anchorMax = Vector2.one;
            overlayRect.offsetMin = Vector2.zero;
            overlayRect.offsetMax = Vector2.zero;
            overlayRect.pivot = mapImageRect.pivot;
            overlayRect.localScale = Vector3.one;
            overlayRect.localPosition = Vector3.zero;

            overlayImage = overlayObj.GetComponent<RawImage>();
            overlayImage.enabled = false;
            overlayImage.raycastTarget = false;
            EnsureFrontlineGraphic(mapImageRect);
            SetOverlayVisible(DynamicMap.mapMaximized);

            overlayObj.transform.SetAsFirstSibling();

            initialized = true;
            nextGridUpdate = 0f;
            Plugin.Logger?.LogInfo("[COM] Dynamic frontline overlay initialized (" + sectorGrid.ResolutionX + "x" +
                sectorGrid.ResolutionY + " sectors of " + sectorGrid.CellSize + "m, " +
                mapSize.x + "x" + mapSize.y + "m theater).");
        }

        private void EnsureFrontlineGraphic(RectTransform mapImageRect)
        {
            if (frontlineGraphic != null || mapImageRect == null || dynamicMap == null || dynamicMap.mapImage == null)
                return;

            var go = new GameObject("ComFrontlineLine", typeof(RectTransform), typeof(FrontlineGraphic));
            go.transform.SetParent(dynamicMap.mapImage.transform, false);

            RectTransform rect = go.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.pivot = mapImageRect.pivot;
            rect.localScale = Vector3.one;
            rect.localPosition = Vector3.zero;

            frontlineGraphic = go.GetComponent<FrontlineGraphic>();
            frontlineGraphic.raycastTarget = false;
            go.SetActive(false);
        }

        private void GetTextureSize(out int width, out int height)
        {
            float longest = sectorGrid.WorldSize;
            width = Math.Clamp((int)Math.Round(BaseTextureWidth * sectorGrid.WorldSizeX / longest), 1, BaseTextureWidth);
            height = Math.Clamp((int)Math.Round(BaseTextureWidth * sectorGrid.WorldSizeY / longest), 1, BaseTextureWidth);
        }

        private void UpdateSectorGrid(bool paintMap = true)
        {
            if (dynamicMap == null) return;

            try
            {
                FactionHQ localHq = dynamicMap.HQ;
                if (localHq != gridHq)
                {
                    gridHq = localHq;
                }
                if (overlayImage != null) overlayImage.enabled = localHq != null;
                if (localHq == null)
                {
                    if (frontlineGraphic != null) frontlineGraphic.SetSource(null);
                    return;
                }

                TacticalSectorGrid current = ModuleServices.TryGet(out ITerritoryIngress territory) ? territory.Read(localHq) : null;
                if (current == null)
                {
                    if (frontlineGraphic != null) frontlineGraphic.SetSource(null);
                    return;
                }
                sectorGrid = current;
                if (!paintMap) return;
                GetTextureSize(out int texW, out int texH);
                EnsureTexture(texW, texH);
                bool showSectors = ControlFieldVisible;
                bool showFrontlines = FrontLineVisible;
                float overlayAlpha = settings != null ? settings.OverlayOpacity.Value : 0.35f;

                if (overlayImage != null)
                {
                    overlayImage.enabled = localHq != null && showSectors;
                }

                bool bakeDirty = !hasBakedTexture
                    || (lastBakeDisplayHash != sectorGrid.DisplayHash && Time.unscaledTime - lastBakeTime >= BakeMinInterval)
                    || lastBakeShowSectors != showSectors
                    || !Mathf.Approximately(lastBakeOverlayAlpha, overlayAlpha)
                    || lastBakeTexW != texW
                    || lastBakeTexH != texH;

                bool clearOnly = !showSectors || !float.IsFinite(overlayAlpha) || overlayAlpha <= 0f;
                bool requested = false;
                if (bakeDirty && clearOnly)
                {
                    if (pendingBake != null) pendingBake.Discard = true;
                    ClearTexture(texW, texH);
                    requested = true;
                }

                else if (bakeDirty && pendingBake == null)
                {
                    StartBake(texW, texH, overlayAlpha);
                    requested = true;
                }

                if (requested)
                {
                    lastBakeDisplayHash = sectorGrid.DisplayHash;
                    lastBakeShowSectors = showSectors;
                    lastBakeOverlayAlpha = overlayAlpha;
                    lastBakeTexW = texW;
                    lastBakeTexH = texH;
                    hasBakedTexture = true;
                    lastBakeTime = Time.unscaledTime;
                }

                if (frontlineGraphic != null)
                {
                    Transform parent = frontlineGraphic.transform.parent;
                    if (parent != null && frontlineGraphic.transform.GetSiblingIndex() != parent.childCount - 1)
                        frontlineGraphic.transform.SetAsLastSibling();
                    frontlineGraphic.SetSource(showFrontlines ? sectorGrid : null);
                }
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning("[COM] Error updating tactical sector grid: " + ex.Message);
            }
        }

        private TacticalSectorGrid FreshGrid()
        {
            float cell = settings != null ? settings.GridCellSizeMetres.Value : 0f;
            return new TacticalSectorGrid(cell > 0f ? cell : TacticalSectorGrid.DefaultCellSize, 100000f);
        }
    }
}
