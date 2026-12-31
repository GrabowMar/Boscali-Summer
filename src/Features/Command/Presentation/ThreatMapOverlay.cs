using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// Draws range rings on the 3D relief map for exclusion zones and the hovered or selected unit's sensors and weapons, never
/// for missiles or enemy aircraft; hides the stock zone circles.
/// </summary>
internal sealed class ThreatMapOverlay : ILateTickRunner, ISceneService
{
    private static ThreatMapOverlay active;
    private static readonly List<GameObject> nativeZones = new List<GameObject>(8);
    private static readonly Dictionary<int, float> sensorRangeCache = new Dictionary<int, float>(128);
    private static bool nativeZonesHidden;
    private readonly Sample[] samples = new Sample[9];
    private readonly CommandSettings settings;
    private int count;
    private float nextSample;
    private Unit lastUnit;
    private FactionHQ observer;

    private struct Sample
    {
        internal Vector3 Position;
        internal float Sensor, Weapon, Zone;
    }

    public ThreatMapOverlay(CommandSettings config) => settings = config;

    public void Bind() => active = this;

    public void Unbind()
    {
        ResetForScene();
        if (ReferenceEquals(active, this)) active = null;
    }

    public void ResetForScene()
    {
        ShowNative(true);
        count = 0; nextSample = 0f; lastUnit = null; observer = null;
        nativeZones.Clear(); sensorRangeCache.Clear();
        TheaterFrame.Invalidate();
    }

    public void LateTick(float dt)
    {
        ShowNative(!MfdTerrainRelief.IsDrawing);
    }

    internal static void AddNativeZone(GameObject circle)
    {
        if (circle == null) return;
        for (int i = nativeZones.Count - 1; i >= 0; i--)
            if (nativeZones[i] == null) nativeZones.RemoveAt(i);
        nativeZones.Add(circle);
        if (nativeZonesHidden) AvBind.Active(circle, false);
    }

    private static void ShowNative(bool visible)
    {
        if (nativeZonesHidden == !visible) return;
        nativeZonesHidden = !visible;
        foreach (GameObject zone in nativeZones) if (zone != null) AvBind.Active(zone, visible);
    }

    internal static float GetSensorRange(Unit unit) =>
        unit != null && !unit.disabled ? SensorRange(unit) : 0f;

    internal static float GetAaWeaponRange(Unit unit) =>
        unit != null && !unit.disabled ? AaWeaponRange(unit) : 0f;

    internal static void DrawSatellite(SatelliteInk target, bool includeSelected = false)
    {
        if (active == null || active.settings == null || !active.settings.Enabled.Value) return;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null) return;
        var track = SatelliteOverlay.Hovered as UnitMapIcon;
        if (track == null && includeSelected && map.selectedIcons.Count > 0) track = map.selectedIcons[0] as UnitMapIcon;
        Unit unit = track != null ? track.unit : null;
        if (Time.unscaledTime >= active.nextSample || unit != active.lastUnit || map.HQ != active.observer) active.Read(map, unit);
        for (int i = 0; i < active.count; i++)
        {
            Sample s = active.samples[i];
            target.Range(s.Position, s.Sensor, new Color32(72, 232, 245, 225), false);
            target.Range(s.Position, s.Weapon, new Color32(246, 84, 76, 225), false);
            target.Range(s.Position, s.Zone, new Color32(245, 130, 72, 200), true);
        }
    }

    private void Read(DynamicMap map, Unit unit)
    {
        nextSample = Time.unscaledTime + .45f; lastUnit = unit; count = 0;
        FactionHQ hq = map.HQ;
        observer = hq;
        if (unit != null && !unit.disabled && !(unit is Missile) &&
            (!(unit is Aircraft) || hq == null || unit.NetworkHQ == hq) && MapUiAccess.TryPosition(unit, hq, out Vector3 pos))
        {
            samples[count++] = new Sample { Position = pos, Sensor = SensorRange(unit), Weapon = WeaponRange(unit) };
        }
        if (hq == null) return;
        foreach (NuclearOption.ExclusionZone zone in hq.GetExclusionZones())
        {
            if (count >= samples.Length) break;
            if (UnitRegistry.TryGetUnit(zone.sourceId, out Unit emitter) && emitter != null && !emitter.disabled)
                samples[count++] = new Sample { Position = zone.position.AsVector3(), Zone = zone.radius };
        }
    }

    private static float SensorRange(Unit unit)
    {
        int id = unit.GetInstanceID();
        if (sensorRangeCache.TryGetValue(id, out float cached)) return cached;
        float best = 0f;
        if (unit.radar is Radar directRadar && directRadar != null)
        {
            float range = directRadar.RadarParameters.maxRange > 0f
                ? directRadar.RadarParameters.maxRange
                : directRadar.GetRadarRange();
            if (float.IsFinite(range) && range > best) best = range;
        }
        foreach (TargetDetector detector in AircraftParts.Find<TargetDetector>(unit, false))
        {
            // Prefer radar maxRange so jamming does not shrink the tactical ring.
            if (detector is Radar radar)
            {
                float range = radar.RadarParameters.maxRange > 0f
                    ? radar.RadarParameters.maxRange
                    : radar.GetRadarRange();
                if (float.IsFinite(range) && range > best) best = range;
            }
            else if (detector.GetVisualRange() > best) best = detector.GetVisualRange();
        }
        float result = float.IsFinite(best) ? best : 0f;
        if (sensorRangeCache.Count >= 512) sensorRangeCache.Clear();
        sensorRangeCache[id] = result;
        return result;
    }

    private static float WeaponRange(Unit unit)
    {
        if (unit is Aircraft aircraft)
        {
            WeaponInfo info = aircraft.weaponManager != null && aircraft.weaponManager.currentWeaponStation != null
                ? aircraft.weaponManager.currentWeaponStation.WeaponInfo
                : null;
            return info != null ? info.targetRequirements.maxRange : 0f;
        }
        return AaWeaponRange(unit);
    }

    private static float AaWeaponRange(Unit unit)
    {
        float best = 0f;
        if (unit.weaponStations == null) return best;
        foreach (WeaponStation station in unit.weaponStations)
        {
            WeaponInfo info = station != null ? station.WeaponInfo : null;
            if (info != null && (info.effectiveness.antiAir > 0f || info.effectiveness.antiMissile > 0f))
                best = Mathf.Max(best, info.targetRequirements.maxRange);
        }
        return float.IsFinite(best) ? best : 0f;
    }
}
