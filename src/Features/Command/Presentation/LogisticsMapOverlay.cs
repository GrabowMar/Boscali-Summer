using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Presentation.MapUi;

namespace BoscaliSummer.Features.Command.Presentation;

internal sealed class LogisticsMapOverlay : MapInkOverlay<LogisticsMapOverlay.LogisticsGraphic>
{
    private const int MaxSites = 256, MaxTrucks = 128;
    private const float RefreshInterval = 1f;

    internal enum SiteKind { Factory, Depot, Ammo }

    private struct Site
    {
        public Vector3 Position;
        public SiteKind Kind;
        public bool Friendly;

        public bool Damaged;
    }

    private struct Truck
    {
        public Vector3 Position;
        public Vector2 Heading;
        public bool Friendly;
    }

    private float nextRefresh;
    private FactionHQ observer;
    private byte side;
    private bool sampled, sampledSatellite;

    private readonly Site[] sites = new Site[MaxSites];
    private readonly Truck[] trucks = new Truck[MaxTrucks];
    private readonly Vector2[] routeEnds = new Vector2[MaxSites];
    private readonly bool[] routed = new bool[MaxSites];
    private int siteCount, truckCount, routeCount;
    private readonly (WarLinkView Link, WarPoint A, WarPoint B)[] supplyLinks = new (WarLinkView, WarPoint, WarPoint)[96];
    private int linkCount, visibleSites, visibleLinks;
    private bool ForCurrentObserver => sampled && dynamicMap != null && observer == dynamicMap.HQ && side == MapUiAccess.StrategicSide(dynamicMap);
    internal int VisibleSiteCount => sampledSatellite && ForCurrentObserver ? visibleSites : 0;
    internal int SupplyLinkCount => sampledSatellite && ForCurrentObserver ? visibleLinks : 0;

    private readonly FrontlineTracePoint[] front = new FrontlineTracePoint[FrontlineTraceLimits.MaximumPoints];
    private readonly int[] frontLengths = new int[FrontlineTraceLimits.MaximumTraces];
    private readonly float[] frontPressures = new float[FrontlineTraceLimits.MaximumTraces];

    internal static LogisticsMapOverlay Active { get; private set; }

    public new void Configure(CommandSettings config)
    {
        base.Configure(config);
        Active = this;
    }

    public bool IndustryVisible => settings != null && settings.MapIndustry.Value;
    public bool SupplyVisible => settings != null && settings.MapSupplyRoutes.Value;

    public int SiteCount => ForCurrentObserver ? siteCount : 0;

    public int TruckCount => ForCurrentObserver ? truckCount : 0;

    public int RouteCount => ForCurrentObserver ? routeCount : 0;

    public void SetIndustryVisible(bool visible)
    {
        if (settings == null || settings.MapIndustry.Value == visible) return;
        settings.MapIndustry.Value = visible;
        nextRefresh = 0f;
    }

    public void SetSupplyVisible(bool visible)
    {
        if (settings == null || settings.MapSupplyRoutes.Value == visible) return;
        settings.MapSupplyRoutes.Value = visible;
        nextRefresh = 0f;
    }

    protected override string RootName => "BoscaliLogistics";

    protected override bool Wanted => MfdTerrainRelief.IsDrawing ? SatelliteOverlay.Mode == SatelliteMode.Logistics : IndustryVisible || SupplyVisible;

    public override void ResetForScene()
    {
        base.ResetForScene();
        siteCount = truckCount = routeCount = linkCount = visibleSites = visibleLinks = 0;
        observer = null;
        sampled = false;
        nextRefresh = 0f;
    }

    private void OnDisable()
    {
        if (Active != this) return;
        Active = null;
        CommandOverlayState.IndustryVisible = false;
    }

    protected override void SetShown(bool visible)
    {
        base.SetShown(visible);
        CommandOverlayState.IndustryVisible = visible && (MfdTerrainRelief.IsDrawing || IndustryVisible);
    }

    protected override void Tick()
    {
        bool flat = !MfdTerrainRelief.IsDrawing;
        CommandOverlayState.IndustryVisible = !flat || IndustryVisible;
        if (graphic.enabled != flat) { graphic.enabled = flat; nextRefresh = 0f; }
        Sample(!flat);
    }

    private void Sample(bool satellite)
    {
        FactionHQ hq = dynamicMap.HQ;
        byte viewer = MapUiAccess.StrategicSide(dynamicMap);
        bool sameView = sampled && observer == hq && side == viewer && satellite == sampledSatellite;
        if (sameView && Time.unscaledTime < nextRefresh) return;
        if (!sameView) visibleSites = visibleLinks = 0;
        observer = hq;
        side = viewer;
        sampledSatellite = satellite;
        sampled = true;
        nextRefresh = Time.unscaledTime + RefreshInterval;
        siteCount = truckCount = routeCount = linkCount = 0;
        var icons = dynamicMap.mapIcons;
        if (icons != null)
            for (int i = 0; i < icons.Count; i++)
            {
                if (!(icons[i] is UnitMapIcon icon) || icon.unit == null || icon.unit.disabled) continue;
                if (satellite && (icon.iconImage == null || !icon.iconImage.isActiveAndEnabled || icon.iconImage.color.a < .02f ||
                    (hq != null && icon.unit.NetworkHQ != hq && (icon.trackingInfo == null || !icon.trackingInfo.Observed())))) continue;
                Unit unit = icon.unit;
                bool friendly = hq == null || unit.NetworkHQ == hq;
                if (unit is Building site && unit.definition is BuildingDefinition building &&
                    TryKind(building.buildingType, out SiteKind kind))
                {
                    Airbase airbase = site.GetAirbase();
                    FactionHQ owner = airbase != null && airbase.CurrentHQ != null ? airbase.CurrentHQ : unit.NetworkHQ;
                    if (owner != null && siteCount < MaxSites && MapUiAccess.TryPosition(unit, hq, out Vector3 at, owner))
                    {
                        bool own = hq == null || owner == hq;
                        sites[siteCount++] = new Site
                            { Position = at, Kind = kind, Friendly = own, Damaged = false };
                    }
                }
                else if (unit is GroundVehicle && unit.definition is VehicleDefinition vehicle &&
                    vehicle.vehicleType == VehicleType.TRUCK && truckCount < MaxTrucks &&
                    MapUiAccess.TryPosition(unit, hq, out Vector3 truckAt))
                {
                    Vector3 f = unit.transform.forward;
                    Vector2 heading = friendly ? new Vector2(f.x, f.z) : Vector2.zero;
                    trucks[truckCount++] = new Truck
                        { Position = truckAt, Heading = heading.sqrMagnitude > 1e-4f ? heading.normalized : Vector2.zero, Friendly = friendly };
                }
            }

        if (satellite) ReadSupplyLinks();
        else
        {
            ReadSupplyLinks();
            if (linkCount == 0) RouteToFront();
        }
        if (graphic != null && !satellite)
            graphic.SetSource(this, dynamicMap, IndustryVisible, SupplyVisible,
                settings != null ? settings.OverlayOpacity.Value : .35f);
    }

    internal void DrawSatellite(SatelliteInk target, DynamicMap owner)
    {
        visibleSites = visibleLinks = 0;
        if (dynamicMap != owner || dynamicMap == null || !Wanted) return;
        Sample(true);
        DrawSupplyLinks(target);
        for (int i = 0; i < siteCount && target.Segments < 1360; i++)
        {
            Site site = sites[i];
            if (!target.Project(site.Position.x, site.Position.z, out Vector2 at) || !target.InView(at)) continue;
            Color32 color = dynamicMap.HQ == null ? SatelliteOverlay.Neutral : site.Friendly ? SatelliteOverlay.Friendly : SatelliteOverlay.Hostile;
            if (site.Kind == SiteKind.Factory) target.Box(at, 5f, color);
            else if (site.Kind == SiteKind.Depot) target.Box(at, 3f, color);
            else target.Node(at, 4f, color);
            visibleSites++;
        }
    }

    internal static bool IsKnownTransport(UnitMapIcon icon, FactionHQ hq)
    {
        Unit u = icon.unit;
        if (u == null || u.disabled || (hq != null && u.NetworkHQ != hq && (icon.trackingInfo == null || !icon.trackingInfo.Observed()))) return false;
        if (u is GroundVehicle && u.definition is VehicleDefinition v) return v.vehicleType == VehicleType.TRUCK;
        // The first-party container feeder uses the stock frigate physics class.
        if (u is Ship && u.definition is ShipDefinition ship) return ship.shipType == ShipType.LC || ship.jsonKey == "BS_ContainerFeeder";
        if (!(u is Aircraft air) || hq == null || u.NetworkHQ != hq || air.weaponStations == null) return false;
        foreach (WeaponStation station in air.weaponStations)
            if (station != null && station.Cargo && station.Ammo > 0) return true;
        return false;
    }

    private void ReadSupplyLinks()
    {
        if (!WarState.Available || side == 0) return;
        var links = WarState.Snapshot.Links;
        for (int i = 0; i < links.Count && i < 1024 && linkCount < supplyLinks.Length; i++)
        {
            WarLinkView link = links[i];
            if (!WarState.TryGetZone(link.ZoneA, out WarZoneView a) || !WarState.TryGetZone(link.ZoneB, out WarZoneView b) ||
                (a.Owner != side && b.Owner != side)) continue;
            if (!link.IsSeaOrAirFallback && (link.RoadPath == null || link.RoadPath.Length < 2)) continue;
            supplyLinks[linkCount++] = (link, new WarPoint(a.X, a.Z), new WarPoint(b.X, b.Z));
        }
    }

    private void DrawSupplyLinks(SatelliteInk target)
    {
        // Road bends decide where a route runs, so keep every bend and merge only points that sit a few pixels apart.
        int budget = Mathf.Max(150, 1100 - target.Segments);
        float step = 2.5f * target.Pixel;
        for (int guard = 0; guard < 8; guard++, step *= 1.6f)
        {
            int count = 0;
            for (int i = 0; i < linkCount; i++)
                if (!supplyLinks[i].Link.IsSeaOrAirFallback) count += WalkRoad(target, supplyLinks[i].Link, step, default);
            if (count <= budget) break;
        }
        for (int i = 0; i < linkCount; i++)
        {
            var entry = supplyLinks[i];
            WarLinkView link = entry.Link;
            bool weak = link.SupplyFlow <= .30f;
            Color32 ink = weak ? new Color32(213, 163, 128, 199) : new Color32(157, 199, 193, 205);
            int before = target.Segments;
            if (!link.IsSeaOrAirFallback) WalkRoad(target, link, step, ink, true);
            else
            {
                Vector2 a = default;
                bool started = false;
                for (int j = 0; j <= 10; j++)
                {
                    float t = j / 10f;
                    if (!target.Project(Mathf.Lerp(entry.A.X, entry.B.X, t), Mathf.Lerp(entry.A.Z, entry.B.Z, t), out Vector2 b))
                    { started = false; continue; }
                    if (started && (j & 1) == 1) target.Add(a, b, 1.1f, ink);
                    a = b; started = true;
                }
            }
            if (target.Segments > before) visibleLinks++;
        }
    }

    private static int WalkRoad(SatelliteInk target, WarLinkView link, float step, Color32 ink, bool draw = false)
    {
        WarPoint[] road = link.RoadPath;
        float sq = step * step, width = 1.25f + .7f * Mathf.Clamp01(link.SupplyFlow);
        Vector2 a = default, last = default;
        bool started = false, pending = false;
        int segments = 0;
        for (int j = 0; j < road.Length; j++)
        {
            if (!target.Project(road[j].X, road[j].Z, out Vector2 b))
            {
                if (pending) { if (draw) target.Add(a, last, width, ink); segments++; }
                started = pending = false;
                continue;
            }
            if (!started) { a = last = b; started = true; pending = false; continue; }
            last = b;
            pending = true;
            if ((b - a).sqrMagnitude < sq && j != road.Length - 1) continue;
            if (draw) target.Add(a, b, width, ink);
            segments++;
            a = b;
            pending = false;
        }
        if (pending) { if (draw) target.Add(a, last, width, ink); segments++; }
        return segments;
    }
    internal static bool TryKind(BuildingType type, out SiteKind kind)
    {
        switch (type)
        {
            case BuildingType.FAC: kind = SiteKind.Factory; return true;
            case BuildingType.DEP: kind = SiteKind.Depot; return true;
            case BuildingType.AMMO: kind = SiteKind.Ammo; return true;
            default: kind = default; return false;
        }
    }

    private void RouteToFront()
    {
        for (int i = 0; i < siteCount; i++) routed[i] = false;
        ComMapOverlay control = ComMapOverlay.Active;
        if (control == null || control.Grid == null) return;
        int traces = control.Grid.CopyFrontlineTraces(front, frontLengths, frontPressures);
        int points = 0;
        for (int t = 0; t < traces; t++) points += frontLengths[t];
        if (points <= 0) return;

        for (int i = 0; i < siteCount; i++)
        {
            if (!sites[i].Friendly) continue;
            float bestSq = float.MaxValue;
            Vector2 best = default;
            for (int p = 0; p < points; p++)
            {
                float dx = front[p].X - sites[i].Position.x, dz = front[p].Z - sites[i].Position.z;
                float d = dx * dx + dz * dz;
                if (d < bestSq) { bestSq = d; best = new Vector2(front[p].X, front[p].Z); }
            }
            routeEnds[i] = best;
            routed[i] = true;
            routeCount++;
        }
    }

    [RequireComponent(typeof(CanvasRenderer))]
    [DefaultExecutionOrder(101)]
    internal sealed class LogisticsGraphic : MaskableGraphic
    {
        private LogisticsMapOverlay owner;
        private DynamicMap map;
        private bool industry, supply, projected;
        private float opacity, lastScale, lastFactor, lastSize;
        private int revision = -1;
        private bool hasSourceHash;
        private ulong sourceHash;

        internal void SetSource(LogisticsMapOverlay source, DynamicMap dynamicMap, bool showIndustry, bool showSupply, float alpha)
        {
            float clamped = Mathf.Clamp01(alpha);
            ulong hash = ComputeSourceHash(source, dynamicMap, showIndustry, showSupply, clamped);
            if (hasSourceHash && hash == sourceHash && owner == source && map == dynamicMap &&
                industry == showIndustry && supply == showSupply && Mathf.Abs(opacity - clamped) < 0.001f)
                return;
            owner = source; map = dynamicMap; industry = showIndustry; supply = showSupply;
            opacity = clamped;
            sourceHash = hash;
            hasSourceHash = true;
            SetVerticesDirty();
        }

        private static ulong ComputeSourceHash(LogisticsMapOverlay source, DynamicMap dynamicMap, bool showIndustry, bool showSupply, float alpha)
        {
            ulong h = 14695981039346656037UL;
            Mix(ref h, dynamicMap != null ? (ulong)dynamicMap.GetInstanceID() : 0UL);
            Mix(ref h, showIndustry ? 1UL : 0UL);
            Mix(ref h, showSupply ? 1UL : 0UL);
            Mix(ref h, (ulong)Mathf.RoundToInt(alpha * 1000f));
            if (source == null) return h;
            Mix(ref h, (ulong)source.siteCount);
            Mix(ref h, (ulong)source.truckCount);
            Mix(ref h, (ulong)source.routeCount);
            Mix(ref h, (ulong)source.linkCount);
            if (WarState.Available) Mix(ref h, (ulong)(uint)WarState.TopologyRevision);
            for (int i = 0; i < source.linkCount; i++)
            {
                WarLinkView lk = source.supplyLinks[i].Link;
                Mix(ref h, (ulong)(uint)lk.Id);
                Mix(ref h, (ulong)(uint)Mathf.RoundToInt(lk.SupplyFlow * 100f));
            }
            for (int i = 0; i < source.siteCount; i++)
            {
                Site s = source.sites[i];
                Mix(ref h, (ulong)(uint)Mathf.RoundToInt(s.Position.x));
                Mix(ref h, (ulong)(uint)Mathf.RoundToInt(s.Position.z));
                Mix(ref h, (ulong)s.Kind);
                Mix(ref h, (s.Friendly ? 1UL : 0UL) | (s.Damaged ? 2UL : 0UL));
                bool routed = source.routed[i];
                Mix(ref h, routed ? 1UL : 0UL);
                if (routed)
                {
                    Mix(ref h, (ulong)(uint)Mathf.RoundToInt(source.routeEnds[i].x));
                    Mix(ref h, (ulong)(uint)Mathf.RoundToInt(source.routeEnds[i].y));
                }
            }
            for (int i = 0; i < source.truckCount; i++)
            {
                Truck t = source.trucks[i];
                Mix(ref h, (ulong)(uint)Mathf.RoundToInt(t.Position.x));
                Mix(ref h, (ulong)(uint)Mathf.RoundToInt(t.Position.z));
                Mix(ref h, (ulong)(uint)Mathf.RoundToInt(t.Heading.x * 100f));
                Mix(ref h, (ulong)(uint)Mathf.RoundToInt(t.Heading.y * 100f));
                Mix(ref h, t.Friendly ? 1UL : 0UL);
            }
            return h;
        }

        private static void Mix(ref ulong h, ulong v)
        {
            h ^= v;
            h *= 1099511628211UL;
        }

        private void LateUpdate()
        {
            MfdMapProjection projection = MfdMapProjection.Instance;
            bool active = projection.IsActive;
            int view = active ? projection.Revision : 0;
            float scale = transform.lossyScale.x, factor = map != null ? map.mapDisplayFactor : 0f;
            float size = MapSymbology.SizeFactor();
            if (active == projected && view == revision && scale == lastScale && factor == lastFactor && size == lastSize) return;
            projected = active; revision = view; lastScale = scale; lastFactor = factor; lastSize = size;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (owner == null || map == null || !isActiveAndEnabled || !(map.mapDisplayFactor > 0f)) return;
            float px = 1f / Mathf.Max(.001f, Mathf.Abs(transform.lossyScale.x));
            MfdMapProjection projection = MfdMapProjection.Instance;
            bool active = projection.IsActive;
            float ink = Mathf.Clamp01(opacity * 2.4f);
            Color friendly = AvTheme.RailInfo.WithAlpha(ink), hostile = AvTheme.RailDanger.WithAlpha(ink);

            float r = 7f * MapSymbology.SizeFactor() * px;

            if (supply)
            {
                if (owner.linkCount > 0)
                {
                    Color weakCol = AvTheme.RailCaution.WithAlpha(ink * .92f);
                    Color strongCol = AvTheme.RailInfo.WithAlpha(ink * .86f);
                    for (int i = 0; i < owner.linkCount; i++)
                    {
                        var entry = owner.supplyLinks[i];
                        WarLinkView link = entry.Link;
                        Color linkCol = link.SupplyFlow <= .30f ? weakCol : strongCol;
                        float half = (.55f + .35f * Mathf.Clamp01(link.SupplyFlow)) * px;
                        if (!link.IsSeaOrAirFallback && link.RoadPath != null && link.RoadPath.Length >= 2)
                        {
                            WarPoint[] road = link.RoadPath;
                            float minStepSq = 12f * px * px;
                            bool hasPrev = false;
                            Vector2 prev = default;
                            for (int j = 0; j < road.Length; j++)
                            {
                                if (!Project(road[j].X, road[j].Z, projection, active, out Vector2 cur))
                                {
                                    hasPrev = false;
                                    continue;
                                }
                                if (!hasPrev)
                                {
                                    prev = cur;
                                    hasPrev = true;
                                    continue;
                                }
                                if (j != road.Length - 1 && (cur - prev).sqrMagnitude < minStepSq) continue;
                                MapStroke.Segment(vh, prev, cur, half, px, linkCol);
                                prev = cur;
                            }
                        }
                        else if (Project(entry.A.X, entry.A.Z, projection, active, out Vector2 a) &&
                                 Project(entry.B.X, entry.B.Z, projection, active, out Vector2 b))
                        {
                            Dashed(vh, a, b, 7f * px, 5f * px, .55f * px, px, linkCol);
                        }
                    }
                }
                else
                {
                    for (int i = 0; i < owner.siteCount; i++)
                    {
                        if (!owner.routed[i]) continue;
                        Vector3 s = owner.sites[i].Position;
                        Vector2 e = owner.routeEnds[i];
                        if (Project(s.x, s.z, projection, active, out Vector2 a) && Project(e.x, e.y, projection, active, out Vector2 b))
                            Dashed(vh, a, b, 6f * px, 4f * px, .55f * px, px, friendly.WithAlpha(ink * .8f));
                    }
                }
                for (int i = 0; i < owner.truckCount; i++)
                {
                    Truck t = owner.trucks[i];
                    if (!Project(t.Position.x, t.Position.z, projection, active, out Vector2 at)) continue;
                    Color c = t.Friendly ? friendly : hostile;
                    if (t.Heading == Vector2.zero) { Diamond(vh, at, r * .55f, px, c); continue; }

                    Vector2 dir = Project(t.Position.x + t.Heading.x * 50f, t.Position.z + t.Heading.y * 50f,
                        projection, active, out Vector2 ahead) && (ahead - at).sqrMagnitude > 1e-8f
                        ? (ahead - at).normalized : t.Heading;
                    Vector2 side = new Vector2(-dir.y, dir.x);
                    Vector2 tip = at + 1.1f * r * dir;
                    MapStroke.Segment(vh, tip, tip - dir * r + .7f * r * side, .7f * px, px, c);
                    MapStroke.Segment(vh, tip, tip - dir * r - .7f * r * side, .7f * px, px, c);
                }
            }

            if (industry)
                for (int i = 0; i < owner.siteCount; i++)
                {
                    Site s = owner.sites[i];
                    if (!Project(s.Position.x, s.Position.z, projection, active, out Vector2 at)) continue;
                    Color c = s.Friendly ? friendly : hostile;
                    if (s.Kind == SiteKind.Factory) Square(vh, at, r, px, s.Damaged ? AvTheme.RailCaution.WithAlpha(ink) : c);
                    else if (s.Kind == SiteKind.Depot) Diamond(vh, at, r * 1.25f, px, c);
                    else Triangle(vh, at, r * 1.2f, px, c);
                }
        }

        private static void Square(VertexHelper vh, Vector2 c, float r, float px, Color ink) =>
            Loop4(vh, px, ink, c + new Vector2(-r, -r), c + new Vector2(r, -r), c + new Vector2(r, r), c + new Vector2(-r, r));

        private static void Diamond(VertexHelper vh, Vector2 c, float r, float px, Color ink) =>
            Loop4(vh, px, ink, c + Vector2.left * r, c + Vector2.up * r, c + Vector2.right * r, c + Vector2.down * r);

        private static void Triangle(VertexHelper vh, Vector2 c, float r, float px, Color ink) =>
            Loop3(vh, px, ink, c + Vector2.up * r, c + new Vector2(.87f * r, -.5f * r), c + new Vector2(-.87f * r, -.5f * r));

        private static void Loop3(VertexHelper vh, float px, Color ink, Vector2 a, Vector2 b, Vector2 c)
        {
            float half = .8f * px;
            MapStroke.Segment(vh, a, b, half, px, ink);
            MapStroke.Segment(vh, b, c, half, px, ink);
            MapStroke.Segment(vh, c, a, half, px, ink);
        }

        private static void Loop4(VertexHelper vh, float px, Color ink, Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            float half = .8f * px;
            MapStroke.Segment(vh, a, b, half, px, ink);
            MapStroke.Segment(vh, b, c, half, px, ink);
            MapStroke.Segment(vh, c, d, half, px, ink);
            MapStroke.Segment(vh, d, a, half, px, ink);
        }

        private static void Dashed(VertexHelper vh, Vector2 a, Vector2 b, float dash, float gap, float half, float px, Color ink)
        {
            float length = Vector2.Distance(a, b);
            if (!(length > 0f)) return;
            Vector2 dir = (b - a) / length;

            float step = Mathf.Max(dash + gap, length / 200f);
            for (float t = 0f; t < length; t += step)
                MapStroke.Segment(vh, a + dir * t, a + dir * Mathf.Min(length, t + dash), half, px, ink);
        }

        private bool Project(float x, float z, MfdMapProjection projection, bool active, out Vector2 point)
        {
            if (active)
            {
                bool ok = projection.TryProject(x, z, out float mx, out float my);
                point = new Vector2(mx, my);
                return ok;
            }
            point = new Vector2(x * map.mapDisplayFactor, z * map.mapDisplayFactor);
            return float.IsFinite(point.x) && float.IsFinite(point.y);
        }
    }
}
