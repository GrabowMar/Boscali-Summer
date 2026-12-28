using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// The ground on the map: zones of control, and over them where the enemy is known to be strong. Painted on a worker, and only when
/// one of the two has changed. The relief view takes the picture from here and lays it on its terrain.
/// </summary>
internal sealed class ComMapOverlay : MonoBehaviour, ISceneService
{
    private const float LookSeconds = 1f, ThreatSeconds = 5f;

    private CommandSettings settings;
    private DynamicMap dynamicMap;
    private GameObject overlayObj;
    private RawImage overlayImage;
    private Texture2D overlayTexture;

    // A worker may be reading the threat and writing the pixels while a job is pending.
    private ThreatMap threat = new ThreatMap();
    private Color32[] pixels;
    private Task pending;
    private (FactionHQ Hq, ControlZones Zones, ulong Threat, bool Satellite, float Opacity) asked, painted;
    private float nextLook, nextThreat;
    private bool faultLogged;

    internal static ComMapOverlay Active { get; private set; }
    internal static int ControlBakeRevision { get; private set; }

    public bool LayersAvailable => overlayObj != null && dynamicMap != null;

    public bool HasControlData => painted.Zones != null && dynamicMap != null && dynamicMap.HQ != null && dynamicMap.HQ == painted.Hq;
    internal bool HasSatelliteField => painted.Satellite && HasControlData;

    public bool ControlFieldVisible => settings != null && settings.FrontlinesOverlay.Value;

    public void SetControlFieldVisible(bool visible)
    {
        if (settings != null) settings.FrontlinesOverlay.Value = visible;
    }

    public void Configure(CommandSettings config)
    {
        settings = config;
        Active = this;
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
        pixels = null;
        pending = null;
        asked = painted = default;
        nextLook = nextThreat = 0f;
        faultLogged = false;
        TheaterFrame.Invalidate();
    }

    private void OnDestroy()
    {
        if (Active == this) Active = null;
        ResetForScene();
    }

    private void Update()
    {
        FinishPaint();
        bool enabledHere = settings != null && settings.Enabled.Value && MissionProfile.AllowsModule("command");
        if (enabledHere && dynamicMap == null) dynamicMap = SceneSingleton<DynamicMap>.i;
        bool quickMap = !DynamicMap.mapMaximized && MapHoldKey.ShowOverlays;
        bool shown = enabledHere && dynamicMap != null && dynamicMap.mapImage != null && (DynamicMap.mapMaximized || quickMap);
        if (shown) Attach(quickMap ? 0.65f : 1f);
        if (overlayObj != null && overlayObj.activeSelf != shown) overlayObj.SetActive(shown);
        if (!shown) return;

        bool satellite = MfdTerrainRelief.IsDrawing;
        overlayImage.enabled = !satellite && !painted.Satellite && HasControlData && ControlFieldVisible;
        if (pending != null || !(satellite ? SatelliteOverlay.Mode == SatelliteMode.Tactical : ControlFieldVisible)) return;
        float opacity = settings.OverlayOpacity.Value, now = Time.unscaledTime;
        bool turned = asked.Hq != dynamicMap.HQ || asked.Satellite != satellite || asked.Opacity != opacity;
        if (!turned && now < nextLook) return;
        nextLook = now + LookSeconds;
        Look(dynamicMap.HQ, satellite, opacity, now);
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

    private void Look(FactionHQ hq, bool satellite, float opacity, float now)
    {
        ControlZones zones = hq != null ? TheaterState.TerritoryRead(hq) : null;
        if (zones == null) return;
        if (now >= nextThreat || asked.Hq != hq)
        {
            ThreatPictureService intel = ThreatPictureService.Active;
            if (intel != null && intel.ReadGround(hq.GetInstanceID(), threat)) nextThreat = now + ThreatSeconds;
            else threat.Clear();
        }
        var wanted = (hq, zones, threat.Hash, satellite, opacity);
        if (wanted == asked) return;
        asked = wanted;

        (int width, int height) = ControlTiles.PictureSize(zones.Tiles.WorldX, zones.Tiles.WorldZ);
        if (pixels == null || pixels.Length != width * height) pixels = new Color32[width * height];
        Color32[] into = pixels;
        ThreatMap over = threat;
        pending = Task.Run(() =>
        {
            zones.Paint(into, opacity, satellite);
            over.Paint(into, width, height, zones.Tiles.WorldX, zones.Tiles.WorldZ, opacity, satellite);
        });
    }

    private void FinishPaint()
    {
        if (pending == null || !pending.IsCompleted) return;
        Exception error = pending.Exception?.GetBaseException();
        pending = null;
        if (error != null)
        {
            if (!faultLogged) Plugin.Logger?.LogWarning("[COM] The zones of control could not be painted: " + error.Message);
            faultLogged = true;
            return;
        }
        if (overlayImage == null) return;
        (int width, int height) = ControlTiles.PictureSize(asked.Zones.Tiles.WorldX, asked.Zones.Tiles.WorldZ);
        if (overlayTexture == null || overlayTexture.width != width || overlayTexture.height != height)
        {
            if (overlayTexture != null) Destroy(overlayTexture);
            overlayTexture = new Texture2D(width, height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            overlayImage.texture = overlayTexture;
        }
        overlayTexture.SetPixelData(pixels, 0);
        overlayTexture.Apply(false);
        painted = asked;
        ControlBakeRevision++;
    }
}
