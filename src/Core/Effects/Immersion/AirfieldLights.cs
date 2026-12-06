using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Core.Effects.Immersion;

internal sealed class AirfieldLights
{
    private const float Reach = 18000f, Drop = 22000f, EdgeStep = 60f, TaxiStep = 45f, BarSpacing = 30f;
    private const int MaxFields = 3, Barrettes = 15, MaxTaxiLights = 1500;
    private static readonly RaycastHit[] GroundHits = new RaycastHit[16];

    private static readonly Color32 Steady = new Color32(150, 140, 120, 255);
    private static readonly Color32 White = new Color32(255, 240, 210, 255), Blue = new Color32(25, 70, 190, 255),
        Green = new Color32(60, 255, 120, 255), Red = new Color32(255, 40, 25, 255), Off = new Color32(0, 0, 0, 0);

    private sealed class End
    {
        public Vector3 At, Out;
        public ParticleSystem Bar, Approach, Rabbit, Papi;
        public ParticleSystemRenderer ApproachRenderer, RabbitRenderer, PapiRenderer;
        public Vector3 PapiAt;
        public Color32[] BarColors, RabbitColors, PapiColors = new Color32[4];
        public int[] RabbitStations;
        public int PapiCount;
        public int Lit = -2, PapiMask = -1, BarState = -1;
    }

    private sealed class Strip { public End A, B; public bool AActive, Known; }

    private sealed class Field
    {
        public Airbase Base;
        public GameObject Root;
        public Vector3 Center;
        public ParticleSystem Beacon;
        public ParticleSystemRenderer[] Renderers;
        public bool Shown = true;
        public readonly List<Strip> Strips = new List<Strip>();
        public readonly Color32[] BeaconColor = new Color32[1];
        public int BeaconState = -1;
    }

    private readonly List<Field> fields = new List<Field>();
    private float nextScan;

    internal int Fields => fields.Count;

    internal void Tick(Vector3 eye, bool enabled, float night, float time)
    {
        bool show = enabled && night > .01f && Datum.origin != null;
        if (!enabled || Datum.origin == null) { Reset(); return; }
        if (Time.unscaledTime >= nextScan)
        {
            nextScan = Time.unscaledTime + 2f;
            Maintain(eye);
        }
        for (int i = 0; i < fields.Count; i++)
        {
            Field f = fields[i];
            if (f.Root == null) continue;

            if (f.Shown != show)
            {
                f.Shown = show;
                foreach (ParticleSystemRenderer r in f.Renderers) if (r != null) r.enabled = show;
                foreach (Strip s in f.Strips) { s.A.BarState = s.A.Lit = s.A.PapiMask = s.B.BarState = s.B.Lit = s.B.PapiMask = -2; }
            }
            if (!show) continue;
            foreach (Strip s in f.Strips) Step(s, eye, time);
            Beacon(f, time);
        }
    }

    private void Maintain(Vector3 eye)
    {
        for (int i = fields.Count - 1; i >= 0; i--)
        {
            Field f = fields[i];
            if (f.Root != null && f.Base != null && !f.Base.disabled && (f.Center - eye).sqrMagnitude < Drop * Drop) continue;
            if (f.Root != null) Object.Destroy(f.Root);
            fields.RemoveAt(i);
        }
        if (fields.Count >= MaxFields || FactionRegistry.airbaseLookup == null) return;
        Airbase best = null;
        float bestD = Reach * Reach;
        foreach (Airbase a in FactionRegistry.airbaseLookup.Values)
        {
            if (a == null || a.disabled || a.AttachedAirbase || a.center == null || a.runways == null || a.runways.Length == 0) continue;
            if (ContainsField(a)) continue;
            float d = (a.center.GlobalPosition().AsVector3() - eye).sqrMagnitude;
            if (d < bestD) { bestD = d; best = a; }
        }
        if (best == null) return;
        try { fields.Add(Build(best)); }
        catch (System.Exception e) { Plugin.Logger?.LogWarning("[Immersion] Airfield lights skipped " + best.name + ": " + e.Message); }
    }

    private bool ContainsField(Airbase airbase)
    {
        for (int i = 0; i < fields.Count; i++)
            if (fields[i].Base == airbase) return true;
        return false;
    }

    private static Field Build(Airbase a)
    {
        var f = new Field { Base = a, Center = a.center.GlobalPosition().AsVector3() };
        f.Root = new GameObject("BoscaliAirfieldLights " + a.name) { hideFlags = HideFlags.DontSave };
        f.Root.transform.SetParent(Datum.origin, false);
        f.Root.transform.localPosition = f.Center;
        Transform root = f.Root.transform;
        var pts = new List<Vector3>();
        var cols = new List<Color32>();
        try
        {
            foreach (Airbase.Runway r in a.runways)
            {
                if (r == null || r.Start == null || r.End == null) continue;
                Vector3 s = r.Start.GlobalPosition().AsVector3(), e = r.End.GlobalPosition().AsVector3();
                Vector3 along = e - s;
                float length = along.magnitude;
                if (length < 150f || length > 6000f) continue;
                along /= length;
                Vector3 flat = new Vector3(along.x, 0f, along.z).normalized;
                Vector3 side = Vector3.Cross(Vector3.up, flat);
                float half = Mathf.Clamp(r.GetWidth() * .5f, 6f, 40f);
                int steps = Mathf.Max(2, Mathf.CeilToInt(length / EdgeStep));
                for (int i = 0; i <= steps; i++)
                {
                    Vector3 p = Vector3.Lerp(s, e, i / (float)steps) + Vector3.up * .4f - f.Center;
                    Add(pts, cols, p + side * half, White);
                    Add(pts, cols, p - side * half, White);
                }
                f.Strips.Add(new Strip { A = BuildEnd(root, f.Center, s, -flat, side, half, length), B = BuildEnd(root, f.Center, e, flat, side, half, length) });
            }
            Taxiways(a, f.Center, pts, cols);
            LightPoints.Build(root, "Edges", pts, cols, 1.6f, .0022f, .007f);
            f.Beacon = LightPoints.Build(root, "Beacon", new List<Vector3> { BeaconPoint(a) - f.Center }, new List<Color32> { Off }, 6f, .0045f, .014f);
            f.Renderers = f.Root.GetComponentsInChildren<ParticleSystemRenderer>(true);
        }
        catch
        {
            Object.Destroy(f.Root);
            throw;
        }
        return f;
    }

    private static End BuildEnd(Transform root, Vector3 center, Vector3 threshold, Vector3 outward, Vector3 side, float half, float length)
    {
        var end = new End { At = threshold, Out = outward };
        var pts = new List<Vector3>();
        var cols = new List<Color32>();
        Vector3 local = threshold - center;

        for (float x = -half - 8f; x <= half + 8f; x += 3f)
        {
            Vector3 candidate = local + outward * 2f + side * x;
            if (Mathf.Abs(x) <= half + 1f) Add(pts, cols, candidate + Vector3.up * .5f, Green);
            else if (TryGround(center, candidate, .45f, out Vector3 grounded)) Add(pts, cols, grounded, Green);
        }
        end.Bar = LightPoints.Build(root, "Threshold", pts, cols, 1.6f, .0024f, .007f);
        end.BarColors = cols.ToArray();

        pts.Clear(); cols.Clear();
        var rabbitPts = new List<Vector3>(Barrettes);
        var rabbitCols = new List<Color32>(Barrettes);
        var rabbitStations = new List<int>(Barrettes);
        for (int i = 1; i <= Barrettes; i++)
        {
            Vector3 c = local + outward * (i * BarSpacing);
            for (int k = -2; k <= 2; k++)
                if (TryGround(center, c + side * k, .45f, out Vector3 g))
                {
                    Add(pts, cols, g, Steady);
                    if (k == 0) { rabbitPts.Add(g + Vector3.up * .15f); rabbitCols.Add(Off); rabbitStations.Add(i - 1); }
                }
            if (i == 10)
                for (int k = 3; k <= 15; k += 2)
                {
                    if (TryGround(center, c + side * k, .45f, out Vector3 gl)) Add(pts, cols, gl, Steady);
                    if (TryGround(center, c - side * k, .45f, out Vector3 gr)) Add(pts, cols, gr, Steady);
                }
        }
        end.Approach = LightPoints.Build(root, "Approach", pts, cols, 1f, .0015f, .004f);
        end.ApproachRenderer = end.Approach != null ? end.Approach.GetComponent<ParticleSystemRenderer>() : null;

        end.Rabbit = LightPoints.Build(root, "Flasher", rabbitPts, rabbitCols, 3f, .0035f, .012f);
        end.RabbitRenderer = end.Rabbit != null ? end.Rabbit.GetComponent<ParticleSystemRenderer>() : null;
        end.RabbitColors = rabbitCols.ToArray();
        end.RabbitStations = rabbitStations.ToArray();

        Vector3 left = Vector3.Cross(-outward, Vector3.up);
        Vector3 papiLocal = local - outward * Mathf.Min(300f, length * .25f) + left * (half + 15f);
        end.PapiAt = (TryGround(center, papiLocal, .6f, out Vector3 papiBase) ? papiBase : papiLocal + Vector3.up * .8f) + center;
        pts.Clear(); cols.Clear();
        for (int i = 0; i < 4; i++)
            if (TryGround(center, papiLocal + left * (i * 9f), .6f, out Vector3 box)) Add(pts, cols, box, Off);
        end.PapiCount = pts.Count;
        end.Papi = LightPoints.Build(root, "PAPI", pts, cols, 2.4f, .003f, .009f);
        end.PapiRenderer = end.Papi != null ? end.Papi.GetComponent<ParticleSystemRenderer>() : null;
        return end;
    }

    private static bool TryGround(Vector3 center, Vector3 localPoint, float lift, out Vector3 grounded)
    {
        grounded = default;
        Vector3 global = center + localPoint;
        Vector3 world = new GlobalPosition(global.x, global.y, global.z).ToLocalPosition();
        int n = Physics.RaycastNonAlloc(world + Vector3.up * 120f, Vector3.down, GroundHits, 300f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
        if (n <= 0 || n == GroundHits.Length) return false;
        float best = float.MaxValue;
        RaycastHit chosen = default;
        float seaFloor = Datum.LocalSeaY + .1f;
        for (int i = 0; i < n; i++)
        {
            RaycastHit hit = GroundHits[i];
            if (hit.collider == null || hit.normal.y < .65f || hit.point.y <= seaFloor) continue;
            if (!IsGroundSurface(hit.collider)) continue;
            float delta = Mathf.Abs(hit.point.y - world.y);
            if (delta < best) { best = delta; chosen = hit; }
        }
        if (best == float.MaxValue) return false;
        grounded = chosen.point.ToGlobalPosition().AsVector3() - center + Vector3.up * lift;
        return true;
    }

    internal static bool IsGroundColliderName(string name, bool isTerrain)
    {
        if (string.IsNullOrEmpty(name)) return isTerrain;
        if (ContainsIgnoreCase(name, "building") || ContainsIgnoreCase(name, "hangar") || ContainsIgnoreCase(name, "shelter") ||
            ContainsIgnoreCase(name, "warehouse") || ContainsIgnoreCase(name, "roof") || ContainsIgnoreCase(name, "tower"))
            return false;
        if (isTerrain) return true;
        return ContainsIgnoreCase(name, "terrain") || ContainsIgnoreCase(name, "runway") || ContainsIgnoreCase(name, "airfield") ||
            ContainsIgnoreCase(name, "helipad") || ContainsIgnoreCase(name, "road") || ContainsIgnoreCase(name, "ground") ||
            ContainsIgnoreCase(name, "pavement") || ContainsIgnoreCase(name, "asphalt");
    }

    private static bool IsGroundSurface(Collider collider) =>
        collider != null && IsGroundColliderName(collider.name, collider is TerrainCollider);

    private static bool ContainsIgnoreCase(string haystack, string needle) =>
        haystack.IndexOf(needle, System.StringComparison.OrdinalIgnoreCase) >= 0;

    private static void Taxiways(Airbase a, Vector3 center, List<Vector3> pts, List<Color32> cols)
    {
        var network = a.GetTaxiNetwork();
        if (network == null || network.roads == null) return;
        float limit = a.GetRadius() + 300f;
        int count = 0;
        foreach (var road in network.roads)
        {
            if (road == null || road.points == null) continue;
            for (int i = 1; i < road.points.Count && count < MaxTaxiLights; i++)
            {
                Vector3 p0 = road.points[i - 1].AsVector3() - center, p1 = road.points[i].AsVector3() - center;
                Vector3 d = p1 - p0;
                float len = d.magnitude;
                if (len < 1f || len > 1500f || ((p0 + p1) * .5f).sqrMagnitude > limit * limit) continue;
                Vector3 side = Vector3.Cross(Vector3.up, d / len).normalized * 7f;
                for (float t = 0f; t < len && count < MaxTaxiLights; t += TaxiStep)
                {
                    Vector3 p = p0 + d * (t / len);
                    if (TryGround(center, p + side, .3f, out Vector3 gl)) { Add(pts, cols, gl, Blue); count++; }
                    if (count < MaxTaxiLights && TryGround(center, p - side, .3f, out Vector3 gr)) { Add(pts, cols, gr, Blue); count++; }
                }
            }
        }
    }

    private static Vector3 BeaconPoint(Airbase a)
    {
        Building building = a.tower;
        Transform tower = building != null ? building.transform : null;
        Renderer body = tower != null ? tower.GetComponentInChildren<Renderer>() : null;
        if (body != null) return (body.bounds.center + Vector3.up * (body.bounds.extents.y + 3f)).ToGlobalPosition().AsVector3();
        return a.center.GlobalPosition().AsVector3() + Vector3.up * 20f;
    }

    private static void Add(List<Vector3> pts, List<Color32> cols, Vector3 p, Color32 c) { pts.Add(p); cols.Add(c); }

    private static void Step(Strip s, Vector3 eye, float time)
    {
        float outA = Vector3.Dot(eye - s.A.At, s.A.Out), outB = Vector3.Dot(eye - s.B.At, s.B.Out);

        if (!s.Known) { s.AActive = outA >= outB; s.Known = true; }
        else if (outA > 100f) s.AActive = true;
        else if (outB > 100f) s.AActive = false;
        Face(s.A, s.AActive, outA, eye, time);
        Face(s.B, !s.AActive, outB, eye, time);
    }

    private static void Face(End e, bool landing, float outside, Vector3 eye, float time)
    {
        int bar = landing ? 1 : 0;
        if (e.BarState != bar && e.Bar != null)
        {
            for (int i = 0; i < e.BarColors.Length; i++) e.BarColors[i] = landing ? Green : Red;
            LightPoints.Recolor(e.Bar, e.BarColors);
            e.BarState = bar;
        }
        bool approach = landing && outside > -50f;
        Show(e.ApproachRenderer, approach);
        Show(e.RabbitRenderer, approach);
        Show(e.PapiRenderer, approach);
        if (!approach) return;

        int lit = Barrettes - 1 - Mathf.FloorToInt(Mathf.Repeat(time * 2f, 1f) * Barrettes);
        if (lit != e.Lit && e.Rabbit != null && e.RabbitColors != null && e.RabbitColors.Length > 0)
        {
            for (int i = 0; i < e.RabbitColors.Length; i++) e.RabbitColors[i] = e.RabbitStations[i] == lit ? White : Off;
            LightPoints.Recolor(e.Rabbit, e.RabbitColors);
            e.Lit = lit;
        }

        if (e.Papi == null || e.PapiCount <= 0) return;
        Vector3 sight = eye - e.PapiAt;
        float along = Mathf.Max(1f, Vector3.Dot(sight, e.Out));
        float angle = Mathf.Atan2(sight.y, along) * Mathf.Rad2Deg;
        int mask = 0;
        for (int i = 0; i < e.PapiCount; i++) if (angle >= PapiSetting(i)) mask |= 1 << i;
        if (mask != e.PapiMask)
        {
            for (int i = 0; i < e.PapiCount; i++) e.PapiColors[i] = (mask & (1 << i)) != 0 ? White : Red;
            LightPoints.Recolor(e.Papi, e.PapiColors);
            e.PapiMask = mask;
        }
    }

    internal bool TryApproach(Vector3 eye, out Vector3 threshold, out Vector3 outward)
    {
        threshold = outward = Vector3.zero;
        float best = float.MaxValue;
        foreach (Field f in fields)
            foreach (Strip s in f.Strips)
                for (int k = 0; k < 2; k++)
                {
                    End e = k == 0 ? s.A : s.B;
                    Vector3 d = eye - e.At;
                    float along = Vector3.Dot(d, e.Out);
                    if (along < 300f || along > 12000f || along >= best) continue;
                    Vector3 flat = new Vector3(d.x, 0f, d.z) - e.Out * along;
                    if (flat.magnitude > 1200f + along * .1f) continue;
                    best = along; threshold = e.At; outward = e.Out;
                }
        return best < float.MaxValue;
    }

    internal static float PapiSetting(int box) => 3.5f - box / 3f;

    private static void Beacon(Field f, float time)
    {
        if (f.Beacon == null) return;
        float t = Mathf.Repeat(time, 2.4f);
        int state = t < .12f || (t > .3f && t < .42f) ? 1 : t > 1.2f && t < 1.5f ? 2 : 0;
        if (state == f.BeaconState) return;
        f.BeaconColor[0] = state == 1 ? White : state == 2 ? Green : Off;
        LightPoints.Recolor(f.Beacon, f.BeaconColor);
        f.BeaconState = state;
    }

    private static void Show(ParticleSystemRenderer r, bool on)
    {
        if (r != null && r.enabled != on) r.enabled = on;
    }

    internal void Reset()
    {
        foreach (Field f in fields) if (f.Root != null) Object.Destroy(f.Root);
        fields.Clear();
        nextScan = 0f;
    }
}
