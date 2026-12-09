using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Presentation.MapUi;

namespace BoscaliSummer.Features.Command.Presentation;

internal sealed class ThreatMapOverlay : MapInkOverlay<ThreatMapOverlay.ThreatEnvelopeGraphic>
{
    private const int MaxZones = 8;
    private const int MaxEmitters = 1 + MaxZones;
    private const float MinimumDrawableRadius = 1f;

    private static readonly System.Collections.Generic.List<GameObject> nativeZones = new System.Collections.Generic.List<GameObject>(4);
    private static readonly System.Collections.Generic.Dictionary<int, float> sensorRangeCache = new System.Collections.Generic.Dictionary<int, float>(128);
    private static bool nativeZonesHidden;

    internal struct Sample
    {
        public Vector3 Position;
        public float RadarRadius;
        public float OpticalRadius;
        public float ZoneRadius;
    }


    private readonly Sample[] samples = new Sample[MaxEmitters];

    public float HoverSensorKm { get; private set; }

    protected override string RootName => "BoscaliHoverRanges";

    protected override bool Wanted => MfdTerrainRelief.IsDrawing;

    public override void ResetForScene()
    {
        base.ResetForScene();
        HoverSensorKm = 0f;
        nativeZones.Clear();
        sensorRangeCache.Clear();
        nativeZonesHidden = false;
        TheaterFrame.Invalidate();
    }

    protected override void Tick() => Refresh();

    private void LateUpdate()
    {
        if (graphic == null || !graphic.gameObject.activeSelf || !settings.ThreatHeat.Value) return;
        MapToolTip tip = dynamicMap.toolTip;
        if (tip == null) return;
        HideRangeCircle(tip.circle1);
        HideRangeCircle(tip.circle2);
    }

    private static void HideRangeCircle(Image circle)
    {
        if (circle != null && circle.enabled && circle.rectTransform.sizeDelta == Vector2.one) circle.enabled = false;
    }

    private static void PruneNativeZones()
    {
        for (int i = nativeZones.Count - 1; i >= 0; i--)
            if (nativeZones[i] == null) nativeZones.RemoveAt(i);
    }

    internal static void AddNativeZone(GameObject circle)
    {
        if (circle == null) return;
        PruneNativeZones();
        nativeZones.Add(circle);
        if (nativeZonesHidden) AvBind.Active(circle, false);
    }

    private static void HideNativeZones(bool hide)
    {
        if (nativeZonesHidden == hide) return;
        nativeZonesHidden = hide;
        PruneNativeZones();
        foreach (GameObject zone in nativeZones) AvBind.Active(zone, !hide);
    }

    protected override void SetShown(bool visible)
    {
        HideNativeZones(visible);
        if (!visible) HoverSensorKm = 0f;
        base.SetShown(visible);
    }

    private void Refresh()
    {
        int used = 0;
        HoverSensorKm = 0f;
        MapToolTip tip = dynamicMap.toolTip;
        Unit unit = tip != null && tip.isActiveAndEnabled && tip.icon is UnitMapIcon icon ? icon.unit : null;

        FactionHQ hq = dynamicMap.HQ;
        if (settings.ThreatHeat.Value && unit != null && !unit.disabled && !(unit is Missile) &&
            (!(unit is Aircraft) || hq == null || unit.NetworkHQ == hq) && MapUiAccess.TryPosition(unit, dynamicMap.HQ, out Vector3 position))
        {
            float sensor = SensorRange(unit), weapon = WeaponRange(unit);
            if (sensor >= MinimumDrawableRadius || weapon >= MinimumDrawableRadius)
            {
                samples[0] = new Sample { Position = position, RadarRadius = sensor, OpticalRadius = weapon };
                used = 1;
                HoverSensorKm = sensor * 0.001f;
            }
        }

        if (hq != null)
            foreach (NuclearOption.ExclusionZone zone in hq.GetExclusionZones())
            {
                if (used >= MaxEmitters) break;
                if (!UnitRegistry.TryGetUnit(zone.sourceId, out Unit source) || source == null || source.disabled) continue;
                samples[used++] = new Sample { Position = zone.position.AsVector3(), ZoneRadius = zone.radius };
            }
        if (graphic != null)
            graphic.SetSource(samples, used, dynamicMap, settings != null ? settings.OverlayOpacity.Value : .65f);
    }

    private static float SensorRange(Unit unit)
    {
        int id = unit.GetInstanceID();
        if (sensorRangeCache.TryGetValue(id, out float cached)) return cached;
        float best = 0f;
        foreach (TargetDetector detector in unit.GetComponentsInChildren<TargetDetector>())
        {
            if (detector is Radar && detector.GetRadarRange() > best) best = detector.GetRadarRange();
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
            WeaponInfo info = aircraft.weaponManager != null ? aircraft.weaponManager.currentWeaponStation?.WeaponInfo : null;
            return info != null ? info.targetRequirements.maxRange : 0f;
        }
        float best = 0f;
        foreach (WeaponStation station in unit.weaponStations)
        {
            WeaponInfo info = station?.WeaponInfo;
            if (info != null && (info.effectiveness.antiAir > 0f || info.effectiveness.antiMissile > 0f))
                best = Mathf.Max(best, info.targetRequirements.maxRange);
        }
        return best;
    }

    [RequireComponent(typeof(CanvasRenderer))]
    [DefaultExecutionOrder(101)]
    internal sealed class ThreatEnvelopeGraphic : MaskableGraphic
    {
        private readonly Vector2[] points = new Vector2[161];
        private readonly Sample[] sites = new Sample[MaxEmitters];
        private int count, revision = -1;
        private float opacity, lastScale, lastFactor;
        private DynamicMap map;
        private bool projected;
        private Color lastRadarInk, lastOpticalInk;

        internal void SetSource(Sample[] source, int length, DynamicMap owner, float alpha)
        {
            bool changed = count != length || map != owner || opacity != alpha;
            count = length; map = owner; opacity = Mathf.Clamp01(alpha);
            for (int i = 0; i < count; i++)
            {
                changed |= sites[i].Position != source[i].Position || sites[i].ZoneRadius != source[i].ZoneRadius ||
                    sites[i].RadarRadius != source[i].RadarRadius || sites[i].OpticalRadius != source[i].OpticalRadius;
                sites[i] = source[i];
            }
            if (changed) SetVerticesDirty();
        }

        private void LateUpdate()
        {
            MfdMapProjection projection = MfdMapProjection.Instance;
            bool active = projection.IsActive;
            int view = active ? projection.Revision : 0;
            float scale = transform.lossyScale.x;
            float factor = map != null ? map.mapDisplayFactor : 0f;
            Color radarInk = AvTheme.RailDanger, opticalInk = AvTheme.RailCaution;
            if (active == projected && view == revision && scale == lastScale && factor == lastFactor &&
                radarInk == lastRadarInk && opticalInk == lastOpticalInk) return;
            projected = active; revision = view; lastScale = scale; lastFactor = factor;
            lastRadarInk = radarInk; lastOpticalInk = opticalInk;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (map == null || !isActiveAndEnabled || !(map.mapDisplayFactor > 0f)) return;
            float scale = Mathf.Max(.001f, Mathf.Abs(transform.lossyScale.x));
            MfdMapProjection projection = MfdMapProjection.Instance;
            bool active = projection.IsActive;
            Color radar = AvTheme.RailDanger.WithAlpha(Mathf.Clamp01(opacity * 1.8f));
            Color optical = AvTheme.RailCaution.WithAlpha(Mathf.Clamp01(opacity * 1.6f));
            Color casing = new Color(0.02f, 0.04f, 0.06f, Mathf.Clamp01(opacity * 1.65f));
            for (int i = 0; i < count; i++)
            {
                Sample site = sites[i];
                if (site.ZoneRadius > 0f)
                {
                    Ring(vh, site.Position, site.ZoneRadius, false, casing, projection, active, scale, 3.4f);
                    Ring(vh, site.Position, site.ZoneRadius * .92f, true, casing, projection, active, scale, 2.0f);
                    Ring(vh, site.Position, site.ZoneRadius, false, radar, projection, active, scale, 2.2f);
                    Ring(vh, site.Position, site.ZoneRadius * .92f, true, radar, projection, active, scale);
                    DrawRingTicks(vh, site.Position, site.ZoneRadius, 15, 4.5f, true, radar, casing, projection, active, scale);
                    continue;
                }
                Ring(vh, site.Position, site.RadarRadius, false, casing, projection, active, scale, 2.2f);
                Ring(vh, site.Position, site.OpticalRadius, true, casing, projection, active, scale, 2.0f);
                Ring(vh, site.Position, site.RadarRadius, false, radar, projection, active, scale);
                Ring(vh, site.Position, site.OpticalRadius, true, optical, projection, active, scale);
                DrawRingTicks(vh, site.Position, site.RadarRadius, 30, 4.5f, false, radar, casing, projection, active, scale);
                if (Project(site.Position.x, site.Position.z, projection, active, out Vector2 at))
                {
                    float r = 4f / scale;
                    Color ink = site.RadarRadius > 0f ? radar : optical;
                    MapStroke.Segment(vh, at + Vector2.left*r, at + Vector2.up*r, 1.25f/scale, 1f/scale, casing);
                    MapStroke.Segment(vh, at + Vector2.up*r, at + Vector2.right*r, 1.25f/scale, 1f/scale, casing);
                    MapStroke.Segment(vh, at + Vector2.right*r, at + Vector2.down*r, 1.25f/scale, 1f/scale, casing);
                    MapStroke.Segment(vh, at + Vector2.down*r, at + Vector2.left*r, 1.25f/scale, 1f/scale, casing);
                    MapStroke.Segment(vh, at + Vector2.left*r, at + Vector2.up*r, .65f/scale, 1f/scale, ink);
                    MapStroke.Segment(vh, at + Vector2.up*r, at + Vector2.right*r, .65f/scale, 1f/scale, ink);
                    MapStroke.Segment(vh, at + Vector2.right*r, at + Vector2.down*r, .65f/scale, 1f/scale, ink);
                    MapStroke.Segment(vh, at + Vector2.down*r, at + Vector2.left*r, .65f/scale, 1f/scale, ink);
                }
            }
        }

        private void DrawRingTicks(VertexHelper vh, Vector3 centre, float radius, int stepDeg, float toothPx,
            bool sawtooth, Color ink, Color casing, MfdMapProjection projection, bool active, float scale)
        {
            if (!float.IsFinite(radius) || radius < MinimumDrawableRadius) return;
            float probeR = Mathf.Max(0f, radius * 0.94f);
            float toothLocal = toothPx / scale;
            float halfBaseLocal = 1.65f / scale;
            float casingHalf = 1.15f / scale;
            float coreHalf = 0.58f / scale;
            float feather = 0.85f / scale;
            for (int deg = 0; deg < 360; deg += stepDeg)
            {
                float rad = deg * Mathf.Deg2Rad;
                float cos = Mathf.Cos(rad), sin = Mathf.Sin(rad);
                if (!Project(centre.x + cos * radius, centre.z + sin * radius, projection, active, out Vector2 outer) ||
                    !Project(centre.x + cos * probeR, centre.z + sin * probeR, projection, active, out Vector2 probe))
                    continue;
                Vector2 inward = probe - outer;
                float len = inward.magnitude;
                if (len * scale < 0.45f) continue;
                Vector2 dir = inward / len;
                Vector2 tip = outer + dir * toothLocal;
                if (sawtooth && len * scale >= 1.1f)
                {
                    Vector2 tang = new Vector2(-dir.y, dir.x) * halfBaseLocal;
                    Vector2 a = outer - tang, b = outer + tang;
                    MapStroke.Segment(vh, a, tip, casingHalf, feather, casing);
                    MapStroke.Segment(vh, b, tip, casingHalf, feather, casing);
                    MapStroke.Segment(vh, a, tip, coreHalf, feather, ink);
                    MapStroke.Segment(vh, b, tip, coreHalf, feather, ink);
                }
                else
                {
                    MapStroke.Segment(vh, outer, tip, casingHalf, feather, casing);
                    MapStroke.Segment(vh, outer, tip, coreHalf, feather, ink);
                }
            }
        }

        private void Ring(VertexHelper vh, Vector3 centre, float radius, bool dashed, Color ink,
            MfdMapProjection projection, bool active, float scale, float width = 1f)
        {
            if (!float.IsFinite(radius) || radius < MinimumDrawableRadius) return;

            int segments = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(radius * map.mapDisplayFactor * scale) * 6f), 48, 160);
            int run = 0;
            for (int i = 0; i <= segments; i++)
            {
                float angle = i * (2f * Mathf.PI / segments);
                bool visible = Project(centre.x + Mathf.Cos(angle)*radius, centre.z + Mathf.Sin(angle)*radius,
                    projection, active, out Vector2 point);
                if (visible) points[run++] = point * scale;
                if (!visible || i == segments || dashed && i % 4 == 3)
                {
                    MapStroke.Ribbon(vh, points, 0, run, 1f/scale, .7f * width, 1f, ink);
                    run = 0;
                }
            }
        }

        private bool Project(float x, float z, MfdMapProjection projection, bool active, out Vector2 point)
        {
            if (active)
            {
                bool ok = projection.TryProject(x, z, out float px, out float py);
                point = new Vector2(px, py); return ok;
            }
            point = new Vector2(x * map.mapDisplayFactor, z * map.mapDisplayFactor);
            return float.IsFinite(point.x) && float.IsFinite(point.y);
        }
    }
}
