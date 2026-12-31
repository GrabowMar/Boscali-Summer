using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// Unified sector-cached ground compositor for both flat 2D and 3D relief maps: smooth coastline-masked faction tint on
/// safe sectors (0 work when unchanged), live 40-across hex control grid on contested sectors, and NATO G2 contour/hatch
/// enemy ground density from <see cref="ThreatMap"/>.
/// </summary>
internal sealed class ComMapOverlay : MonoBehaviour, ISceneService
{
    private const float LookSeconds = 1f, ThreatSeconds = 5f;

    private CommandSettings settings;
    private bool cachedEnabled;
    private bool cachedFrontlines;
    private float cachedOpacity = 0.35f;
    private bool settingsHooked;
    private bool overlayHooked;
    private DynamicMap dynamicMap;
    private GameObject overlayObj;
    private RawImage overlayImage;
    private Texture2D overlayTexture;

    // A worker may be reading the threat and writing the pixels while a job is pending.
    private ThreatMap threat = new ThreatMap();
    private SectorControlCache sectorCache = new SectorControlCache();
    private readonly List<int> townSectorScratch = new List<int>(96);
    private Color32[] pixels;
    private Task pending;
    private volatile bool composeChanged;
    private bool usingSectorCache;
    private (FactionHQ Hq, ControlZones Zones, ulong Threat, bool Satellite, float Opacity, bool UseSectors, int SectorHash, int SelectedSectorId, byte LocalSide) asked, painted;
    private float nextLook, nextThreat;
    private bool faultLogged;

    internal static ComMapOverlay Active { get; private set; }
    internal static int ControlBakeRevision { get; private set; }

    internal int LastRepaintedSectors => sectorCache.LastRepaintedSectors;
    internal int LastSkippedSafeSectors => sectorCache.LastSkippedSafeSectors;
    internal int TotalTopologyRebuilds => sectorCache.TotalTopologyRebuilds;
    internal bool UsingSectorCache => usingSectorCache;

    public bool LayersAvailable => overlayObj != null && dynamicMap != null;

    public bool HasControlData => painted.Zones != null && dynamicMap != null && dynamicMap.HQ != null && dynamicMap.HQ == painted.Hq;
    internal bool HasSatelliteField => painted.Satellite && HasControlData;

    public bool ControlFieldVisible => cachedFrontlines;

    public void SetControlFieldVisible(bool visible)
    {
        if (settings != null) settings.FrontlinesOverlay.Value = visible;
    }

    public void Configure(CommandSettings config)
    {
        UnhookSettings();
        settings = config;
        HookSettings();
        Active = this;
    }

    private void HookSettings()
    {
        if (settings != null && !settingsHooked)
        {
            settingsHooked = true;
            cachedEnabled = settings.Enabled != null && settings.Enabled.Value;
            cachedFrontlines = settings.FrontlinesOverlay != null && settings.FrontlinesOverlay.Value;
            cachedOpacity = settings.OverlayOpacity != null ? settings.OverlayOpacity.Value : 0.35f;
            if (settings.Enabled != null) settings.Enabled.SettingChanged += OnSettingChanged;
            if (settings.FrontlinesOverlay != null) settings.FrontlinesOverlay.SettingChanged += OnSettingChanged;
            if (settings.OverlayOpacity != null) settings.OverlayOpacity.SettingChanged += OnSettingChanged;
        }
        if (!overlayHooked)
        {
            overlayHooked = true;
            CommandOverlayState.StrSelectionChanged += OnOverlayChanged;
            CommandOverlayState.WarLayersChanged += OnOverlayChanged;
        }
    }

    private void UnhookSettings()
    {
        if (settingsHooked && settings != null)
        {
            if (settings.Enabled != null) settings.Enabled.SettingChanged -= OnSettingChanged;
            if (settings.FrontlinesOverlay != null) settings.FrontlinesOverlay.SettingChanged -= OnSettingChanged;
            if (settings.OverlayOpacity != null) settings.OverlayOpacity.SettingChanged -= OnSettingChanged;
        }
        settingsHooked = false;
        if (overlayHooked)
        {
            overlayHooked = false;
            CommandOverlayState.StrSelectionChanged -= OnOverlayChanged;
            CommandOverlayState.WarLayersChanged -= OnOverlayChanged;
        }
    }

    private void OnSettingChanged(object sender, EventArgs args)
    {
        if (settings == null) return;
        cachedEnabled = settings.Enabled != null && settings.Enabled.Value;
        cachedFrontlines = settings.FrontlinesOverlay != null && settings.FrontlinesOverlay.Value;
        cachedOpacity = settings.OverlayOpacity != null ? settings.OverlayOpacity.Value : 0.35f;
        nextLook = 0f;
    }

    private void OnOverlayChanged()
    {
        nextLook = 0f;
    }

    public void ResetForScene()
    {
        if (overlayObj != null) Destroy(overlayObj);
        if (overlayTexture != null) Destroy(overlayTexture);
        overlayObj = null;
        overlayImage = null;
        overlayTexture = null;
        dynamicMap = null;
        threat = new ThreatMap();
        sectorCache = new SectorControlCache();
        townSectorScratch.Clear();
        pixels = null;
        pending = null;
        composeChanged = false;
        usingSectorCache = false;
        asked = painted = default;
        nextLook = nextThreat = 0f;
        faultLogged = false;
        TheaterFrame.Invalidate();
    }

    private void OnDestroy()
    {
        UnhookSettings();
        if (Active == this) Active = null;
        ResetForScene();
    }

    private void Update()
    {
        FinishPaint();
        bool enabledHere = cachedEnabled && MissionProfile.AllowsModule("command");
        if (enabledHere && dynamicMap == null) dynamicMap = SceneSingleton<DynamicMap>.i;
        bool quickMap = !DynamicMap.mapMaximized && MapHoldKey.ShowOverlays;
        bool shown = enabledHere && dynamicMap != null && dynamicMap.mapImage != null && (DynamicMap.mapMaximized || quickMap);
        if (shown) Attach(quickMap ? 0.65f : 1f);
        if (overlayObj != null && overlayObj.activeSelf != shown) overlayObj.SetActive(shown);
        if (!shown) return;

        bool satellite = MfdTerrainRelief.IsDrawing;
        bool showImage = !satellite && !painted.Satellite && HasControlData && ControlFieldVisible;
        if (overlayImage.enabled != showImage) overlayImage.enabled = showImage;
        if (pending != null || !(satellite ? SatelliteOverlay.Mode == SatelliteMode.Tactical : ControlFieldVisible)) return;

        bool useSectors = WarState.Available && CommandOverlayState.WarLayerEnabled;
        int selectedSectorId = useSectors ? CommandOverlayState.SelectedSectorId : 0;
        byte localSide = useSectors ? WarState.LocalSide : (byte)0;
        float opacity = cachedOpacity, now = Time.unscaledTime;
        bool turned = asked.Hq != dynamicMap.HQ || asked.Satellite != satellite || asked.Opacity != opacity ||
                      asked.UseSectors != useSectors || asked.SelectedSectorId != selectedSectorId || asked.LocalSide != localSide;
        if (!turned && now < nextLook) return;
        nextLook = now + LookSeconds;
        Look(dynamicMap.HQ, satellite, opacity, now, useSectors, selectedSectorId, localSide);
    }

    private void Attach(float alpha)
    {
        if (overlayObj == null)
        {
            overlayObj = new GameObject("ComSectorGridOverlay", typeof(RectTransform), typeof(RawImage));
            overlayImage = overlayObj.GetComponent<RawImage>();
            overlayImage.enabled = false;
            overlayImage.raycastTarget = false;
        }
        Transform map = dynamicMap.mapImage.transform;
        if (overlayObj.transform.parent != map)
        {
            overlayObj.transform.SetParent(map, false);
            overlayObj.transform.SetAsFirstSibling();
            AvLay.Fill((RectTransform)overlayObj.transform);
        }
        if (overlayImage.color.a != alpha) overlayImage.color = new Color(1f, 1f, 1f, alpha);
    }

    private void Look(FactionHQ hq, bool satellite, float opacity, float now, bool useSectors, int selectedSectorId, byte localSide)
    {
        ControlZones zones = hq != null ? TheaterState.TerritoryRead(hq) : null;
        if (zones == null || zones.Tiles == null) return;
        if (now >= nextThreat || asked.Hq != hq)
        {
            ThreatPictureService intel = ThreatPictureService.Active;
            if (intel != null && intel.ReadGround(hq.GetInstanceID(), threat)) nextThreat = now + ThreatSeconds;
            else threat.Clear();
        }

        WarSnapshotView snap = useSectors ? WarState.ViewerSnapshot : default;
        IReadOnlyList<WarSectorView> sectors = useSectors ? snap.Sectors : null;
        bool hasSectorList = sectors != null && sectors.Count > 0;
        int sectorHash = hasSectorList ? ComputeSectorHash(sectors, WarState.TopologyRevision, WarState.CountersRevision) : 0;

        var wanted = (hq, zones, threat.Hash, satellite, opacity, hasSectorList, sectorHash, selectedSectorId, localSide);
        if (wanted == asked) return;
        asked = wanted;
        usingSectorCache = hasSectorList;

        (int width, int height) = ControlTiles.PictureSize(zones.Tiles.WorldX, zones.Tiles.WorldZ);
        if (pixels == null || pixels.Length != width * height) pixels = new Color32[width * height];
        Color32[] into = pixels;
        ThreatMap over = threat;
        ControlTiles tiles = zones.Tiles;

        if (hasSectorList)
        {
            int maxSecId = 0;
            for (int i = 0; i < sectors.Count; i++)
                if (sectors[i].Id > maxSecId) maxSecId = sectors[i].Id;

            var ownersCopy = new byte[maxSecId + 1];
            var contestedCopy = new bool[maxSecId + 1];
            var stampsCopy = new int[maxSecId + 1];
            int countersRev = WarState.CountersRevision;
            for (int i = 0; i < sectors.Count; i++)
            {
                WarSectorView s = sectors[i];
                if (s.Id <= 0 || s.Id > maxSecId) continue;
                ownersCopy[s.Id] = s.Owner;
                contestedCopy[s.Id] = s.IsContested;
                stampsCopy[s.Id] = s.IsContested ? unchecked(countersRev * 31 + Mathf.RoundToInt(s.CaptureProgress01 * 50f)) : 0;
            }

            BuildTownSectorMap(tiles, snap.Zones, townSectorScratch);
            int[] townSectorsCopy = townSectorScratch.ToArray();
            SectorControlCache cache = sectorCache;
            composeChanged = false;

            pending = Task.Run(() =>
            {
                composeChanged = cache.Compose(
                    tiles,
                    townSectorsCopy,
                    ownersCopy,
                    contestedCopy,
                    stampsCopy,
                    localSide,
                    selectedSectorId,
                    opacity,
                    satellite,
                    zones,
                    over,
                    into,
                    width,
                    height);
            });
        }
        else
        {
            composeChanged = true;
            pending = Task.Run(() =>
            {
                zones.Paint(into, opacity, satellite);
                over.Paint(into, width, height, tiles.WorldX, tiles.WorldZ, opacity, satellite);
            });
        }
    }

    private void FinishPaint()
    {
        if (pending == null || !pending.IsCompleted) return;
        Exception error = pending.Exception != null ? pending.Exception.GetBaseException() : null;
        pending = null;
        if (error != null)
        {
            if (!faultLogged) Plugin.Logger?.LogWarning("[COM] The zones of control could not be painted: " + error.Message);
            faultLogged = true;
            return;
        }
        if (overlayImage == null) return;
        if (composeChanged)
        {
            (int width, int height) = ControlTiles.PictureSize(asked.Zones.Tiles.WorldX, asked.Zones.Tiles.WorldZ);
            if (overlayTexture == null || overlayTexture.width != width || overlayTexture.height != height)
            {
                if (overlayTexture != null) Destroy(overlayTexture);
                overlayTexture = new Texture2D(width, height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                overlayImage.texture = overlayTexture;
            }
            overlayTexture.SetPixelData(pixels, 0);
            overlayTexture.Apply(false);
            ControlBakeRevision++;
        }
        painted = asked;
    }

    private static void BuildTownSectorMap(ControlTiles tiles, IReadOnlyList<WarZoneView> zones, List<int> dest)
    {
        dest.Clear();
        int count = tiles.TownCount;
        for (int i = 0; i < count; i++)
        {
            (float tx, float tz) = tiles.TownPos(i);
            int bestSec = 0;
            float bestSq = 2500f * 2500f;
            if (zones != null)
            {
                for (int z = 0; z < zones.Count; z++)
                {
                    WarZoneView zv = zones[z];
                    if (zv.SectorId <= 0) continue;
                    float dx = zv.X - tx;
                    float dz = zv.Z - tz;
                    float dSq = dx * dx + dz * dz;
                    if (dSq < bestSq)
                    {
                        bestSq = dSq;
                        bestSec = zv.SectorId;
                    }
                }
            }
            dest.Add(bestSec);
        }
    }

    private static int ComputeSectorHash(IReadOnlyList<WarSectorView> sectors, int topoRev, int countersRev)
    {
        unchecked
        {
            int h = 17;
            h = h * 31 + topoRev;
            for (int i = 0; i < sectors.Count; i++)
            {
                WarSectorView s = sectors[i];
                h = h * 31 + s.Id;
                h = h * 31 + s.Owner;
                if (s.IsContested)
                {
                    h = h * 31 + 1;
                    h = h * 31 + countersRev;
                    h = h * 31 + Mathf.RoundToInt(s.CaptureProgress01 * 50f);
                }
            }
            return h;
        }
    }
}
