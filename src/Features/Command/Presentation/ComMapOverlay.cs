using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// Paints territory control over the map, friendly and hostile sectors, from a texture baked on a worker thread, and shows
/// the front line trace while the theatre war is off.
/// </summary>
internal sealed class ComMapOverlay : MonoBehaviour, ISceneService
{
    private const int BaseTextureWidth = TacticalSectorGrid.MaximumTextureSize;

    private CommandSettings settings;
    private bool lastSatelliteField, lastSatelliteView;

    private DynamicMap dynamicMap;
    private GameObject overlayObj;
    private RectTransform overlayRect;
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
    private bool lastBakeShowSectors, lastBakeSatellite;
    private FactionHQ lastBakeHq;
    private float lastBakeOverlayAlpha = -1f;
    private int lastBakeTexW;
    private int lastBakeTexH;
    private bool hasBakedTexture;
    private int lastWarTopoRev = -1;
    private bool lastWarAvailable;
    private float nextWarRetry;

    private sealed class BakeJob
    {
        internal Task Task;
        internal Color32[] Pixels;
        internal int Width;
        internal int Height;
        internal Exception Error;
        internal bool Discard, Satellite, Staged;
        internal FactionHQ Observer;
        internal float Opacity;
    }

    private TacticalSectorGrid bakeGrid;
    private BakeJob pendingBake;
    private bool bakeFaultLogged;
    private bool textureClear, textureSatellite;
    private FactionHQ textureHq;

    internal static ComMapOverlay Active { get; private set; }
    internal static int ControlBakeRevision { get; private set; }

    public TacticalSectorGrid Grid => sectorGrid;

    public bool LayersAvailable => initialized && dynamicMap != null;

    public bool HasControlData => gridHq != null && dynamicMap != null && dynamicMap.HQ == gridHq;
    internal bool HasSatelliteField => textureSatellite && !textureClear && HasControlData && gridHq == textureHq &&
        settings != null && settings.OverlayOpacity.Value > 0f;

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
        Active = this;

        float cell = settings.GridCellSizeMetres.Value;
        sectorGrid = new TacticalSectorGrid(cell > 0f ? cell : TacticalSectorGrid.DefaultCellSize, 100000f);

        MfdRailPatch.OnMaximized += HandleMapMaximized;
        MfdRailPatch.OnMinimized += HandleMapMinimized;
    }

    public void ResetForScene()
    {
        if (overlayObj != null)
        {
            Destroy(overlayObj);
            overlayObj = null;
        }
        overlayRect = null;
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
        textureSatellite = lastSatelliteView = lastSatelliteField = false;
        lastBakeHq = textureHq = null;

        dynamicMap = null;
        initialized = false;
        isMapMaximized = false;
        nextGridUpdate = 0f;
        gridHq = null;
        hasBakedTexture = false;
        lastBakeDisplayHash = 0UL;
        lastWarTopoRev = -1;
        lastWarAvailable = false;
        nextWarRetry = 0f;
        TheaterFrame.Invalidate();
    }

    public void SyncSettings()
    {
        nextGridUpdate = 0f;
        lastWarTopoRev = -1;
        if (initialized && isMapMaximized)
        {
            UpdateSectorGrid();
        }
    }

    private void OnDestroy()
    {
        if (Active == this) Active = null;
        MfdRailPatch.OnMaximized -= HandleMapMaximized;
        MfdRailPatch.OnMinimized -= HandleMapMinimized;
        ResetForScene();
    }

    private void HandleMapMaximized()
    {
        isMapMaximized = true;
        nextGridUpdate = 0f;
        lastBakeTime = -999f;
        lastWarTopoRev = -1;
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
        if (frontlineGraphic != null)
        {
            bool showFront = visible && !WarState.Available;
            frontlineGraphic.gameObject.SetActive(showFront);
            if (!showFront) frontlineGraphic.SetSource(null);
        }
    }

    private void Update()
    {
        PollBake();

        if (settings == null || !settings.Enabled.Value || !MissionProfile.AllowsModule("command"))
        {
            SetOverlayVisible(false);
            return;
        }

        if (dynamicMap == null) dynamicMap = SceneSingleton<DynamicMap>.i;
        if (dynamicMap == null) return;
        isMapMaximized = DynamicMap.mapMaximized;
        bool quickMap = !isMapMaximized && MapHoldKey.ShowOverlays;
        bool showOverlay = isMapMaximized || quickMap;

        if (showOverlay && !initialized) TryInitialize();

        if (overlayObj != null && overlayObj.activeSelf != showOverlay)
        {
            SetOverlayVisible(showOverlay);
        }
        else if (frontlineGraphic != null)
        {
            bool showFront = showOverlay && !WarState.Available && !MfdTerrainRelief.IsDrawing;
            if (frontlineGraphic.gameObject.activeSelf != showFront)
                frontlineGraphic.gameObject.SetActive(showFront);
            if (!showFront) frontlineGraphic.SetSource(null);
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
            if (overlayRect == null) overlayRect = overlayObj.GetComponent<RectTransform>();
            if (overlayRect != null)
            {
                overlayRect.anchorMin = Vector2.zero;
                overlayRect.anchorMax = Vector2.one;
                overlayRect.offsetMin = Vector2.zero;
                overlayRect.offsetMax = Vector2.zero;
                overlayRect.localScale = Vector3.one;
                overlayRect.localPosition = Vector3.zero;
            }
        }

        float now = Time.unscaledTime;

        bool satellite = MfdTerrainRelief.IsDrawing;
        bool satelliteField = satellite && SatelliteOverlay.Mode == SatelliteMode.Tactical;
        if (lastSatelliteField != satelliteField || lastSatelliteView != satellite)
        {
            lastSatelliteField = satelliteField;
            lastSatelliteView = satellite;
            nextGridUpdate = 0f;
            lastWarTopoRev = -1;
        }

        bool warActive = WarState.Available;
        if (warActive != lastWarAvailable)
        {
            lastWarAvailable = warActive;
            lastWarTopoRev = -1;
            nextGridUpdate = 0f;
        }

        if (warActive)
        {
            // When the theater war system is active, territory shading only updates on WarState.TopologyRevision
            // changes (or lens/HQ/opacity changes) while the map is visible — zero idle polling.
            if (!showOverlay || !initialized) return;
            bool wantPaint = !satellite || satelliteField;
            bool wantSectors = satellite ? satelliteField : ControlFieldVisible;
            int topoRev = WarState.TopologyRevision;
            float alpha = settings != null ? settings.OverlayOpacity.Value : 0.35f;
            bool warDirty = topoRev != lastWarTopoRev
                || nextGridUpdate <= 0f
                || !hasBakedTexture
                || lastBakeHq != dynamicMap.HQ
                || lastBakeSatellite != satellite
                || lastBakeShowSectors != wantSectors
                || !Mathf.Approximately(lastBakeOverlayAlpha, alpha);
            if (warDirty && pendingBake == null && now >= nextWarRetry)
            {
                nextGridUpdate = float.PositiveInfinity;
                UpdateSectorGrid(wantPaint);
            }
            return;
        }

        if (now >= nextGridUpdate)
        {
            float baseInterval = Math.Max(0.2f, settings.GridRefreshInterval.Value);
            nextGridUpdate = now + baseInterval;
            UpdateSectorGrid(showOverlay && initialized && (!satellite || satelliteField));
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
        Unity.Collections.NativeArray<uint> raw = overlayTexture.GetRawTextureData<uint>();
        for (int i = 0; i < raw.Length; i++)
            raw[i] = 0u;
        overlayTexture.Apply(false);
        textureClear = true;
        ControlBakeRevision++;
    }

    private void PollBake()
    {
        BakeJob job = pendingBake;
        if (job == null || !job.Task.IsCompleted) return;
        pendingBake = null;

        float gridDue = nextGridUpdate;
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
        // The worker may finish after a lens change or a faction/opacity switch.
        if (dynamicMap == null || dynamicMap.HQ != job.Observer || settings == null ||
            !Mathf.Approximately(settings.OverlayOpacity.Value, job.Opacity) ||
            job.Satellite != MfdTerrainRelief.IsDrawing || (job.Satellite && SatelliteOverlay.Mode != SatelliteMode.Tactical) ||
            overlayTexture == null || overlayTexture.width != job.Width || overlayTexture.height != job.Height)
        {
            hasBakedTexture = false;
            return;
        }
        // At 2048 px the copy into the texture and its upload each cost milliseconds: one per frame.
        // The job stays pending in between, so no bake starts, and every check above runs again (a clear discards it).
        if (!job.Staged)
        {
            overlayTexture.SetPixels32(job.Pixels);
            job.Staged = true;
            pendingBake = job;
            nextGridUpdate = gridDue;
            return;
        }
        textureSatellite = job.Satellite;
        textureHq = job.Observer;
        overlayTexture.Apply(false);
        textureClear = false;
        ControlBakeRevision++;
    }

    private void StartBake(int texW, int texH, float overlayAlpha, bool satellite)
    {
        if (bakeGrid == null || !bakeGrid.SharesBakeLayout(sectorGrid)) bakeGrid = sectorGrid.NewBakeTwin();
        bakeGrid.CopyBakeStateFrom(sectorGrid);
        TacticalSectorGrid grid = bakeGrid;
        var job = new BakeJob { Width = texW, Height = texH, Observer = gridHq, Opacity = overlayAlpha, Satellite = satellite };
        job.Task = Task.Run(() =>
        {
            try { job.Pixels = grid.BakeTexture(texW, texH, true, overlayAlpha, satellite); }
            catch (Exception ex) { job.Error = ex; }
        });
        pendingBake = job;
    }

    private void TryInitialize()
    {
        dynamicMap = SceneSingleton<DynamicMap>.i;
        if (dynamicMap == null || dynamicMap.mapImage == null) return;

        if (!dynamicMap.mapImage.TryGetComponent<RectTransform>(out var mapImageRect)) return;

        Vector2 mapSize = TheaterFrame.Resolve(dynamicMap);
        overlayObj = new GameObject("ComSectorGridOverlay", typeof(RectTransform), typeof(RawImage));
        overlayObj.transform.SetParent(dynamicMap.mapImage.transform, false);

        overlayRect = overlayObj.GetComponent<RectTransform>();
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
        if (!WarState.Available) EnsureFrontlineGraphic(mapImageRect);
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
            bool satellite = MfdTerrainRelief.IsDrawing;
            if (overlayImage != null)
                overlayImage.enabled = localHq != null && textureHq == localHq && !satellite && !textureSatellite && ControlFieldVisible;
            if (localHq == null)
            {
                gridHq = null;
                nextWarRetry = Time.unscaledTime + 0.5f;
                if (frontlineGraphic != null) frontlineGraphic.SetSource(null);
                return;
            }

            TacticalSectorGrid current = TheaterState.TerritoryRead(localHq);
            if (current == null)
            {
                gridHq = null;
                nextWarRetry = Time.unscaledTime + 0.5f;
                if (overlayImage != null) overlayImage.enabled = false;
                if (frontlineGraphic != null) frontlineGraphic.SetSource(null);
                return;
            }
            gridHq = localHq;
            sectorGrid = current;
            if (!paintMap)
            {
                if (WarState.Available)
                {
                    lastWarTopoRev = WarState.TopologyRevision;
                    lastBakeHq = localHq;
                    lastBakeSatellite = satellite;
                    lastBakeShowSectors = false;
                    if (settings != null) lastBakeOverlayAlpha = settings.OverlayOpacity.Value;
                    hasBakedTexture = true;
                }
                return;
            }
            GetTextureSize(out int texW, out int texH);
            EnsureTexture(texW, texH);
            bool showSectors = satellite ? SatelliteOverlay.Mode == SatelliteMode.Tactical : ControlFieldVisible;
            bool showFrontlines = FrontLineVisible;
            float overlayAlpha = settings != null ? settings.OverlayOpacity.Value : 0.35f;

            bool warActive = WarState.Available;
            int warTopoRev = warActive ? WarState.TopologyRevision : -1;
            bool topoChanged = warActive && warTopoRev != lastWarTopoRev;
            bool bakeDirty = !hasBakedTexture
                || topoChanged
                || (!warActive && lastBakeDisplayHash != sectorGrid.DisplayHash && Time.unscaledTime - lastBakeTime >= BakeMinInterval)
                || lastBakeHq != localHq || lastBakeSatellite != satellite || lastBakeShowSectors != showSectors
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
                StartBake(texW, texH, overlayAlpha, satellite);
                requested = true;
            }

            if (requested)
            {
                lastBakeDisplayHash = sectorGrid.DisplayHash;
                lastBakeHq = localHq;
                lastBakeSatellite = satellite;
                lastBakeShowSectors = showSectors;
                lastBakeOverlayAlpha = overlayAlpha;
                lastBakeTexW = texW;
                lastBakeTexH = texH;
                hasBakedTexture = true;
                lastBakeTime = Time.unscaledTime;
                if (warActive) lastWarTopoRev = warTopoRev;
            }
            else if (warActive && !bakeDirty)
            {
                lastWarTopoRev = warTopoRev;
            }

            bool allowFrontGraphic = showFrontlines && !WarState.Available && !MfdTerrainRelief.IsDrawing;
            if (allowFrontGraphic && frontlineGraphic == null && dynamicMap != null && dynamicMap.mapImage != null)
                EnsureFrontlineGraphic(dynamicMap.mapImage.transform as RectTransform);
            if (frontlineGraphic != null)
            {
                if (frontlineGraphic.gameObject.activeSelf != (allowFrontGraphic && overlayObj != null && overlayObj.activeSelf))
                    frontlineGraphic.gameObject.SetActive(allowFrontGraphic && overlayObj != null && overlayObj.activeSelf);
                Transform parent = frontlineGraphic.transform.parent;
                if (allowFrontGraphic && parent != null && frontlineGraphic.transform.GetSiblingIndex() != parent.childCount - 1)
                    frontlineGraphic.transform.SetAsLastSibling();
                frontlineGraphic.SetSource(allowFrontGraphic ? sectorGrid : null);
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
