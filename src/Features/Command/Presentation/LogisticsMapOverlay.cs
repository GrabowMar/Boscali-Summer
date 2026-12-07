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

    private readonly Site[] sites = new Site[MaxSites];
    private readonly Truck[] trucks = new Truck[MaxTrucks];
    private readonly Vector2[] routeEnds = new Vector2[MaxSites];
    private readonly bool[] routed = new bool[MaxSites];
    private int siteCount, truckCount, routeCount;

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

    public int SiteCount => siteCount;

    public int TruckCount => truckCount;

    public int RouteCount => routeCount;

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

    protected override bool Wanted => IndustryVisible || SupplyVisible;

    public override void ResetForScene()
    {
        base.ResetForScene();
        siteCount = truckCount = routeCount = 0;
        nextRefresh = 0f;
    }

    private void OnDisable()
    {
        if (Active == this) Active = null;
    }

    protected override void Tick()
    {
        if (Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + RefreshInterval;
        Refresh();
    }

    private void Refresh()
    {
        siteCount = truckCount = routeCount = 0;
        FactionHQ hq = dynamicMap.HQ;
        var icons = dynamicMap.mapIcons;
        if (icons != null)
            for (int i = 0; i < icons.Count; i++)
            {
                if (!(icons[i] is UnitMapIcon icon) || icon.unit == null || icon.unit.disabled) continue;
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

        RouteToFront();
        if (graphic != null)
            graphic.SetSource(this, dynamicMap, IndustryVisible, SupplyVisible,
                settings != null ? settings.OverlayOpacity.Value : .35f);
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
                for (int i = 0; i < owner.siteCount; i++)
                {
                    if (!owner.routed[i]) continue;
                    Vector3 s = owner.sites[i].Position;
                    Vector2 e = owner.routeEnds[i];
                    if (Project(s.x, s.z, projection, active, out Vector2 a) && Project(e.x, e.y, projection, active, out Vector2 b))
                        Dashed(vh, a, b, 6f * px, 4f * px, .55f * px, px, friendly.WithAlpha(ink * .8f));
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
