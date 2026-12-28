using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// Draws known factories, depots, ammo dumps, supply trucks and supply routes on the big map: the MAP page's INDUSTRY and
/// SUPPLY ROUTES layers and the relief's logistics view.
/// </summary>
internal sealed class LogisticsMapOverlay : TacticalMapLayerBase, ISceneService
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

    private CommandSettings settings;
    private DynamicMap dynamicMap;
    private float nextRefresh;
    private FactionHQ observer;
    private byte side;
    private bool sampled, sampledSatellite;
    private int sourceHash;
    private float lastSymbolSize = -1f;

    private readonly Site[] sites = new Site[MaxSites];
    private readonly Truck[] trucks = new Truck[MaxTrucks];
    private readonly Vector2[] routeEnds = new Vector2[MaxSites];
    private readonly bool[] routed = new bool[MaxSites];
    private int siteCount, truckCount, routeCount;
    private readonly (WarLinkView Link, WarPoint A, WarPoint B)[] supplyLinks = new (WarLinkView, WarPoint, WarPoint)[96];
    private int linkCount, visibleSites, visibleLinks;

    private readonly FrontlineTracePoint[] front = new FrontlineTracePoint[FrontlineTraceLimits.MaximumPoints];
    private readonly int[] frontLengths = new int[FrontlineTraceLimits.MaximumTraces];
    private readonly float[] frontPressures = new float[FrontlineTraceLimits.MaximumTraces];

    internal static LogisticsMapOverlay Active { get; private set; }

    protected override string LayerObjectName => "BoscaliLogistics";
    protected override int VectorCapacity => 3072;
    protected override bool FirstSibling => false;
    protected override bool LastSibling => false;
    protected override bool AllowInReliefProjection => false;
    protected override int MaxCallouts => 0;
    protected override int DataRevision => sourceHash;

    public bool Available => dynamicMap != null && dynamicMap.mapImage != null;
    public bool IndustryVisible => settings != null && settings.MapIndustry.Value;
    public bool SupplyVisible => settings != null && settings.MapSupplyRoutes.Value;

    private bool ForCurrentObserver =>
        sampled && dynamicMap != null && observer == dynamicMap.HQ && side == MapUiAccess.StrategicSide(dynamicMap);

    public int SiteCount => ForCurrentObserver ? siteCount : 0;
    public int TruckCount => ForCurrentObserver ? truckCount : 0;
    public int RouteCount => ForCurrentObserver ? routeCount : 0;
    internal int VisibleSiteCount => sampledSatellite && ForCurrentObserver ? visibleSites : 0;
    internal int SupplyLinkCount => sampledSatellite && ForCurrentObserver ? visibleLinks : 0;

    private bool Wanted =>
        MfdTerrainRelief.IsDrawing
            ? SatelliteOverlay.Mode == SatelliteMode.Logistics
            : IndustryVisible || SupplyVisible;

    public void Configure(CommandSettings config)
    {
        settings = config;
        Active = this;
    }

    public void SetIndustryVisible(bool visible)
    {
        if (settings == null || settings.MapIndustry.Value == visible) return;
        settings.MapIndustry.Value = visible;
        nextRefresh = 0f;
        MarkDirty();
    }

    public void SetSupplyVisible(bool visible)
    {
        if (settings == null || settings.MapSupplyRoutes.Value == visible) return;
        settings.MapSupplyRoutes.Value = visible;
        nextRefresh = 0f;
        MarkDirty();
    }

    public override void ResetForScene()
    {
        base.ResetForScene();
        dynamicMap = null;
        siteCount = truckCount = routeCount = linkCount = visibleSites = visibleLinks = 0;
        observer = null;
        sampled = sampledSatellite = false;
        nextRefresh = 0f;
        sourceHash = 0;
        lastSymbolSize = -1f;
        CommandOverlayState.IndustryVisible = false;
    }

    private void OnEnable() => Active = this;

    private void OnDisable() => CommandOverlayState.IndustryVisible = false;

    protected override void OnDestroy()
    {
        if (Active == this) Active = null;
        CommandOverlayState.IndustryVisible = false;
        base.OnDestroy();
    }

    protected override void LateUpdate()
    {
        bool moduleEnabled = settings != null && settings.Enabled.Value && MissionProfile.AllowsModule("command");
        if (moduleEnabled && DynamicMap.mapMaximized)
        {
            if (dynamicMap == null) dynamicMap = SceneSingleton<DynamicMap>.i;
            bool relief = MfdTerrainRelief.IsDrawing;
            bool wanted = Wanted;
            CommandOverlayState.IndustryVisible = wanted && (relief || IndustryVisible);
            if (relief && wanted && dynamicMap != null && dynamicMap.mapImage != null)
                Sample(true);
        }
        else
        {
            CommandOverlayState.IndustryVisible = false;
        }

        base.LateUpdate();

        if (MapRoot != null && dynamicMap != null && dynamicMap.mapImage != null &&
            MapRoot.parent == dynamicMap.mapImage.transform && dynamicMap.mapImage.transform.childCount > 1 &&
            MapRoot.GetSiblingIndex() != 1)
        {
            MapRoot.SetSiblingIndex(1);
        }
    }

    protected override bool ShouldDisplay(in TacticalMapViewport viewport)
    {
        if (settings == null || !settings.Enabled.Value || !MissionProfile.AllowsModule("command"))
            return false;
        if (MfdTerrainRelief.IsDrawing || (!IndustryVisible && !SupplyVisible))
            return false;
        if (dynamicMap == null) dynamicMap = SceneSingleton<DynamicMap>.i;
        if (dynamicMap == null || dynamicMap.mapImage == null)
            return false;

        Sample(false);
        return true;
    }

    protected override bool HasImmediateDirtyState(in TacticalMapViewport viewport)
    {
        float size = MapSymbology.SizeFactor();
        if (Mathf.Abs(size - lastSymbolSize) > 0.001f)
        {
            lastSymbolSize = size;
            return true;
        }
        return false;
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
        {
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
                        sites[siteCount++] = new Site { Position = at, Kind = kind, Friendly = own, Damaged = false };
                    }
                }
                else if (unit is GroundVehicle && unit.definition is VehicleDefinition vehicle &&
                    vehicle.vehicleType == VehicleType.TRUCK && truckCount < MaxTrucks &&
                    MapUiAccess.TryPosition(unit, hq, out Vector3 truckAt))
                {
                    Vector3 f = unit.transform.forward;
                    Vector2 heading = friendly ? new Vector2(f.x, f.z) : Vector2.zero;
                    trucks[truckCount++] = new Truck
                    {
                        Position = truckAt,
                        Heading = heading.sqrMagnitude > 1e-4f ? heading.normalized : Vector2.zero,
                        Friendly = friendly
                    };
                }
            }
        }

        ReadSupplyLinks();
        if (!satellite && linkCount == 0) RouteToFront();
        if (!satellite) sourceHash = ComputeSourceHash();
    }

    private int ComputeSourceHash()
    {
        float alpha = Mathf.Clamp01(settings != null ? settings.OverlayOpacity.Value : .35f);
        ulong h = 14695981039346656037UL;
        Mix(ref h, dynamicMap != null ? (ulong)dynamicMap.GetInstanceID() : 0UL);
        Mix(ref h, IndustryVisible ? 1UL : 0UL);
        Mix(ref h, SupplyVisible ? 1UL : 0UL);
        Mix(ref h, (ulong)Mathf.RoundToInt(alpha * 1000f));
        Mix(ref h, (ulong)siteCount);
        Mix(ref h, (ulong)truckCount);
        Mix(ref h, (ulong)routeCount);
        Mix(ref h, (ulong)linkCount);
        if (WarState.Available) Mix(ref h, (ulong)(uint)WarState.TopologyRevision);
        for (int i = 0; i < linkCount; i++)
        {
            WarLinkView lk = supplyLinks[i].Link;
            Mix(ref h, (ulong)(uint)lk.Id);
            Mix(ref h, (ulong)(uint)Mathf.RoundToInt(lk.SupplyFlow * 100f));
        }
        for (int i = 0; i < siteCount; i++)
        {
            Site s = sites[i];
            Mix(ref h, (ulong)(uint)Mathf.RoundToInt(s.Position.x));
            Mix(ref h, (ulong)(uint)Mathf.RoundToInt(s.Position.z));
            Mix(ref h, (ulong)s.Kind);
            Mix(ref h, (s.Friendly ? 1UL : 0UL) | (s.Damaged ? 2UL : 0UL));
            bool isRouted = routed[i];
            Mix(ref h, isRouted ? 1UL : 0UL);
            if (isRouted)
            {
                Mix(ref h, (ulong)(uint)Mathf.RoundToInt(routeEnds[i].x));
                Mix(ref h, (ulong)(uint)Mathf.RoundToInt(routeEnds[i].y));
            }
        }
        for (int i = 0; i < truckCount; i++)
        {
            Truck t = trucks[i];
            Mix(ref h, (ulong)(uint)Mathf.RoundToInt(t.Position.x));
            Mix(ref h, (ulong)(uint)Mathf.RoundToInt(t.Position.z));
            Mix(ref h, (ulong)(uint)Mathf.RoundToInt(t.Heading.x * 100f));
            Mix(ref h, (ulong)(uint)Mathf.RoundToInt(t.Heading.y * 100f));
            Mix(ref h, t.Friendly ? 1UL : 0UL);
        }
        return (int)(h ^ (h >> 32));
    }

    private static void Mix(ref ulong h, ulong v) => h = (h ^ v) * 1099511628211UL;

    protected override void Populate(in TacticalMapViewport viewport, AvQuadBuffer buf, float px)
    {
        lastSymbolSize = MapSymbology.SizeFactor();
        float opacity = Mathf.Clamp01(settings != null ? settings.OverlayOpacity.Value : .35f);
        float ink = Mathf.Clamp01(opacity * 2.4f);
        Rgba friendly = ToRgba(AvTheme.RailInfo, ink);
        Rgba hostile = ToRgba(AvTheme.RailDanger, ink);
        Rgba caution = ToRgba(AvTheme.RailCaution, ink);
        float r = 7f * lastSymbolSize * px;

        if (SupplyVisible)
        {
            if (linkCount > 0)
            {
                Rgba weakCol = caution.WithAlpha(ink * .92f);
                Rgba strongCol = friendly.WithAlpha(ink * .86f);
                for (int i = 0; i < linkCount; i++)
                {
                    var entry = supplyLinks[i];
                    WarLinkView link = entry.Link;
                    Rgba linkCol = link.SupplyFlow <= .30f ? weakCol : strongCol;
                    float width = (1.1f + .7f * Mathf.Clamp01(link.SupplyFlow)) * px;
                    if (!link.IsSeaOrAirFallback && link.RoadPath != null && link.RoadPath.Length >= 2)
                    {
                        WarPoint[] road = link.RoadPath;
                        float minStepSq = 12f * px * px;
                        bool hasPrev = false;
                        float px0 = 0f, py0 = 0f;
                        for (int j = 0; j < road.Length; j++)
                        {
                            if (!viewport.TryProject(road[j].X, road[j].Z, out float cx, out float cy))
                            {
                                hasPrev = false;
                                continue;
                            }
                            if (!hasPrev)
                            {
                                px0 = cx;
                                py0 = cy;
                                hasPrev = true;
                                continue;
                            }
                            float dx = cx - px0, dy = cy - py0;
                            if (j != road.Length - 1 && dx * dx + dy * dy < minStepSq) continue;
                            AvStrokes.Line(buf, px0, py0, cx, cy, width, linkCol);
                            px0 = cx;
                            py0 = cy;
                        }
                    }
                    else if (viewport.TryProject(entry.A.X, entry.A.Z, out float ax, out float ay) &&
                             viewport.TryProject(entry.B.X, entry.B.Z, out float bx, out float by))
                    {
                        AvStrokes.DashedLine(buf, ax, ay, bx, by, 7f * px, 5f * px, 1.1f * px, linkCol);
                    }
                }
            }
            else
            {
                Rgba routeCol = friendly.WithAlpha(ink * .8f);
                for (int i = 0; i < siteCount; i++)
                {
                    if (!routed[i]) continue;
                    Vector3 s = sites[i].Position;
                    Vector2 e = routeEnds[i];
                    if (viewport.TryProject(s.x, s.z, out float ax, out float ay) &&
                        viewport.TryProject(e.x, e.y, out float bx, out float by))
                    {
                        AvStrokes.DashedLine(buf, ax, ay, bx, by, 6f * px, 4f * px, 1.1f * px, routeCol);
                    }
                }
            }

            float chevW = 1.4f * px;
            for (int i = 0; i < truckCount; i++)
            {
                Truck t = trucks[i];
                if (!viewport.TryProject(t.Position.x, t.Position.z, out float ax, out float ay)) continue;
                Rgba c = t.Friendly ? friendly : hostile;
                if (t.Heading == Vector2.zero)
                {
                    AvStrokes.Diamond(buf, ax, ay, r * .55f, 1.6f * px, c);
                    continue;
                }

                Vector2 at = new Vector2(ax, ay);
                Vector2 dir = viewport.TryProject(t.Position.x + t.Heading.x * 50f, t.Position.z + t.Heading.y * 50f, out float hx, out float hy) &&
                              (new Vector2(hx, hy) - at).sqrMagnitude > 1e-8f
                    ? (new Vector2(hx, hy) - at).normalized
                    : t.Heading;
                Vector2 perp = new Vector2(-dir.y, dir.x);
                Vector2 tip = at + 1.1f * r * dir;
                Vector2 wingL = tip - dir * r + .7f * r * perp;
                Vector2 wingR = tip - dir * r - .7f * r * perp;
                AvStrokes.Line(buf, tip.x, tip.y, wingL.x, wingL.y, chevW, c);
                AvStrokes.Line(buf, tip.x, tip.y, wingR.x, wingR.y, chevW, c);
            }
        }

        if (!IndustryVisible) return;

        float siteW = 1.6f * px;
        for (int i = 0; i < siteCount; i++)
        {
            Site s = sites[i];
            if (!viewport.TryProject(s.Position.x, s.Position.z, out float ax, out float ay)) continue;
            Rgba c = s.Friendly ? friendly : hostile;
            if (s.Kind == SiteKind.Factory)
            {
                Rgba fc = s.Damaged ? caution : c;
                AvStrokes.Line(buf, ax - r, ay - r, ax + r, ay - r, siteW, fc);
                AvStrokes.Line(buf, ax + r, ay - r, ax + r, ay + r, siteW, fc);
                AvStrokes.Line(buf, ax + r, ay + r, ax - r, ay + r, siteW, fc);
                AvStrokes.Line(buf, ax - r, ay + r, ax - r, ay - r, siteW, fc);
            }
            else if (s.Kind == SiteKind.Depot)
            {
                AvStrokes.Diamond(buf, ax, ay, r * 1.25f, siteW, c);
            }
            else
            {
                float tr = r * 1.2f;
                float tx0 = ax, ty0 = ay + tr;
                float tx1 = ax + .87f * tr, ty1 = ay - .5f * tr;
                float tx2 = ax - .87f * tr, ty2 = ay - .5f * tr;
                AvStrokes.Line(buf, tx0, ty0, tx1, ty1, siteW, c);
                AvStrokes.Line(buf, tx1, ty1, tx2, ty2, siteW, c);
                AvStrokes.Line(buf, tx2, ty2, tx0, ty0, siteW, c);
            }
        }
    }

    internal void DrawSatellite(SatelliteInk target, DynamicMap owner)
    {
        visibleSites = visibleLinks = 0;
        if (dynamicMap == null) dynamicMap = SceneSingleton<DynamicMap>.i;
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

    private static Rgba ToRgba(Color c, float alpha) => new Rgba(c.r, c.g, c.b, alpha);
}
