using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

internal static class HellTerritory
{
    internal sealed class Zone
    {
        internal Airbase Base;
        internal GlobalPosition Center;
        internal GlobalPosition Position => Center;
        internal float Radius, Progress;
        internal bool Controlled;
        internal string Label;
        internal FactionHQ Original;
        internal float LastGarrison;
        internal GameObject Ground;
        internal Mesh Mesh;
        internal MeshRenderer Renderer;
        internal MaterialPropertyBlock Block;
        internal HellGrowth.Handle Growth;
        internal float BornAt;
        internal bool GroundFailed;
    }

    private const int MaxZones = 32, MaxDressed = 64, GridSide = 25;
    private const float GrowthDuration = 24f;
    private static readonly int AgeId = Shader.PropertyToID("_Age");
    private static readonly int DurationId = Shader.PropertyToID("_Duration");
    private static readonly int RadiusId = Shader.PropertyToID("_Radius");

    private static readonly List<Zone> Active = new List<Zone>();
    private static readonly Dictionary<Airbase, Zone> Bases = new Dictionary<Airbase, Zone>();
    private static readonly Dictionary<Airbase, FactionHQ> Owners = new Dictionary<Airbase, FactionHQ>();
    private static readonly Dictionary<Building, RadGhostLook.Handle> Dressed = new Dictionary<Building, RadGhostLook.Handle>();
    private static readonly List<Building> Released = new List<Building>();
    private static Zone breach;
    private static float next, previous;

    internal static IReadOnlyList<Zone> Zones => Active;
    internal static int Count { get; private set; }
    internal static int Captured { get; private set; }
    internal static int Liberated { get; private set; }
    internal static int Textured => Dressed.Count;

    internal static void Frame(float now)
    {
        if (!GameAccess.IsServer() || !HellGate.Alive || HellSide.Side.HQ == null) return;

        for (int i = 0; i < Active.Count; i++)
        {
            Zone zone = Active[i];
            if (zone.Renderer == null || zone.Block == null) continue;
            float age = Mathf.Max(0f, now - zone.BornAt);
            if (age > GrowthDuration + 2f) continue;
            zone.Block.SetFloat(AgeId, age);
            zone.Renderer.SetPropertyBlock(zone.Block);
        }

        if (now < next) return;
        float elapsed = previous > 0f ? Mathf.Clamp(now - previous, 0f, 2f) : 1f;
        previous = now;
        next = now + 1f;

        Breach();
        foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
        {
            if (airbase == null || airbase.center == null || airbase.AttachedAirbase) continue;
            if (!HellSide.Side.Owns(airbase.CurrentHQ)) Owners[airbase] = airbase.CurrentHQ;
            float radius = Mathf.Clamp(airbase.GetRadius(), 650f, 1600f);
            Presence(airbase.center.position, radius, out int attackers, out int defenders);
            if (!Bases.TryGetValue(airbase, out Zone zone))
            {
                if ((attackers == 0 && !HellSide.Side.Owns(airbase.CurrentHQ)) || Active.Count >= MaxZones) continue;
                Owners.TryGetValue(airbase, out FactionHQ original);
                zone = new Zone
                {
                    Base = airbase,
                    Original = original,
                    Label = airbase.name,
                    Radius = radius,
                    Center = airbase.center.position.ToGlobalPosition(),
                    LastGarrison = now
                };
                Bases.Add(airbase, zone);
                Active.Add(zone);
            }
            zone.Center = airbase.center.position.ToGlobalPosition();
            bool owned = HellSide.Side.Owns(airbase.CurrentHQ);
            if (zone.Controlled && !owned) Release(zone, false);
            if (owned && !zone.Controlled)
            {
                ReconcileDepots(zone);
                zone.Controlled = true;
                zone.Progress = 1f;
                zone.LastGarrison = now;
            }
            if (attackers > 0) zone.LastGarrison = now;
            zone.Progress = HellControl.Advance(zone.Progress, attackers, defenders, elapsed);
            if (!zone.Controlled && attackers > defenders && zone.Progress >= .999f)
            {
                zone.Original = airbase.CurrentHQ;
                try
                {
                    ((ICapturable)airbase).OnCapture(HellSide.Side.HQ);
                    ReconcileDepots(zone);
                }
                catch (Exception captureError)
                {
                    Plugin.Logger.LogError("[Spooktober] Hell capture " + zone.Label + ": " + captureError);
                    try { Restore(zone); }
                    catch (Exception rollback) { Plugin.Logger.LogError("[Spooktober] Hell capture rollback " + zone.Label + ": " + rollback); }
                    zone.Controlled = false;
                    zone.Progress = 0f;
                    continue;
                }
                if (HellSide.Side.Owns(airbase.CurrentHQ))
                {
                    zone.Controlled = true;
                    zone.Progress = 1f;
                    Captured++;
                    HellArmy.RecolourIcons();
                    FallenAce.Announce("HELL CLAIMS " + zone.Label.ToUpperInvariant());
                }
            }
            if (HellControl.Lost(zone.Controlled, attackers, defenders, now - zone.LastGarrison, zone.Progress))
                Release(zone, true);
            if (zone.Controlled) Ground(zone);
        }

        Count = 0;
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            Zone zone = Active[i];
            if (zone == breach) continue;
            if (zone.Base == null || (!zone.Controlled && zone.Progress <= 0f && now - zone.LastGarrison > 2f))
            {
                RemoveGround(zone);
                if (zone.Base != null) Bases.Remove(zone.Base);
                Active.RemoveAt(i);
                continue;
            }
            if (zone.Controlled) Count++;
        }
        DressStructures();
    }

    private static void Breach()
    {
        HellPortal portal = HellGate.Portal;
        if (portal == null) return;
        if (breach == null)
        {
            breach = new Zone { Label = "HELL BREACH", Controlled = true, Progress = 1f, Radius = 760f };
            Active.Add(breach);
        }
        breach.Center = portal.Root.transform.position.ToGlobalPosition();
        Ground(breach);
    }

    private static void Presence(Vector3 center, float radius, out int attackers, out int defenders)
    {
        attackers = defenders = 0;
        float square = radius * radius;
        if (UnitRegistry.allUnits == null) return;
        for (int i = 0; i < UnitRegistry.allUnits.Count; i++)
        {
            Unit unit = UnitRegistry.allUnits[i];
            if (!(unit is GroundVehicle) || unit.disabled || unit.NetworkHQ == null) continue;
            Vector3 delta = unit.transform.position - center;
            if (Mathf.Abs(delta.y) > 120f) continue;
            delta.y = 0f;
            if (delta.sqrMagnitude > square) continue;
            if (HellSide.Side.Owns(unit.NetworkHQ)) attackers++;
            else defenders++;
        }
    }

    private static void Release(Zone zone, bool restore)
    {
        if (restore)
        {
            try { Restore(zone); }
            catch (Exception error) { Plugin.Logger.LogError("[Spooktober] Hell territory release " + zone.Label + ": " + error); }
        }
        else
        {
            ReconcileDepots(zone);
        }
        if (zone.Controlled)
        {
            Liberated++;
            FallenAce.Announce("THE CORRUPTION RECEDES: " + zone.Label.ToUpperInvariant());
        }
        zone.Controlled = false;
        zone.Progress = 0f;
        zone.GroundFailed = false;
        RemoveGround(zone);
        HellArmy.RecolourIcons();
    }

    private static void Restore(Zone zone)
    {
        if (zone.Base == null) return;
        Exception failure = null;
        if (HellSide.Side.Owns(zone.Base.CurrentHQ))
            try { ((ICapturable)zone.Base).OnCapture(zone.Original); }
            catch (Exception error) { failure = error; }

        FactionHQ owner = zone.Base.CurrentHQ;
        if (HellSide.Side.Owns(owner)) owner = zone.Original;
        if (zone.Base.buildings != null)
            foreach (Building building in zone.Base.buildings)
                if (building != null && HellSide.Side.Owns(building.NetworkHQ))
                    try { RestoreBuilding(building, owner); }
                    catch (Exception error) { if (failure == null) failure = error; }
        try { ReconcileDepots(zone); }
        catch (Exception error) { if (failure == null) failure = error; }
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void RestoreBuilding(Building building, FactionHQ owner)
    {
        if (owner != null) { building.NetworkHQ = owner; return; }
        FactionHQ previousOwner = building.NetworkHQ;

        bool damaged = building.needsRepair;
        building.needsRepair = false;
        try { building.NetworkHQ = null; }
        finally { building.needsRepair = damaged; }
        if (building.NetworkHQ == null && previousOwner != null)
        {
            previousOwner.NotifyRepaired(building);
            foreach (Rearmer rearmer in building.GetComponentsInChildren<Rearmer>(true))
                if (previousOwner.RearmMissionController != null) previousOwner.RearmMissionController.DeregisterRearmer(rearmer);
        }
    }

    private static HashSet<FactionHQ> DepotOwners()
    {
        var owners = new HashSet<FactionHQ>();
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs()) if (hq != null) owners.Add(hq);
        if (HellSide.Side.HQ != null) owners.Add(HellSide.Side.HQ);
        if (GhostSide.Side.HQ != null) owners.Add(GhostSide.Side.HQ);
        for (int i = 0; i < Active.Count; i++)
        {
            Zone zone = Active[i];
            if (zone.Original != null) owners.Add(zone.Original);
            if (zone.Base == null || zone.Base.buildings == null) continue;
            foreach (Building building in zone.Base.buildings)
                if (building != null && building is VehicleDepot && building.NetworkHQ != null) owners.Add(building.NetworkHQ);
        }
        return owners;
    }

    private static void ReconcileDepots(Zone zone)
    {
        if (zone.Base == null || zone.Base.buildings == null) return;
        bool hasDepot = false;
        foreach (Building building in zone.Base.buildings) if (building is VehicleDepot) { hasDepot = true; break; }
        if (!hasDepot) return;

        var lists = new List<List<(VehicleDepot depot, float distance)>>();
        foreach (FactionHQ hq in DepotOwners())
            if (hq != null && hq.depotSorted != null) lists.Add(hq.depotSorted);
        foreach (Building building in zone.Base.buildings)
        {
            if (!(building is VehicleDepot depot) || depot == null) continue;
            for (int i = 0; i < lists.Count; i++) lists[i].RemoveAll(entry => entry.depot == depot);
            if (depot.NetworkHQ != null) depot.NetworkHQ.AddDepot(depot);
        }
    }

    private static void DressStructures()
    {
        Released.Clear();
        foreach (KeyValuePair<Building, RadGhostLook.Handle> pair in Dressed)
            if (pair.Key == null || pair.Key.disabled || !HellSide.Side.Owns(pair.Key.NetworkHQ) || !pair.Value.Alive)
                Released.Add(pair.Key);
        for (int i = 0; i < Released.Count; i++)
        {
            Building b = Released[i];
            Dressed[b].Remove();
            Dressed.Remove(b);
        }
        Released.Clear();

        if (UnitRegistry.allUnits == null) return;
        for (int i = 0; i < UnitRegistry.allUnits.Count; i++)
        {
            if (!(UnitRegistry.allUnits[i] is Building building) || building == null || building.disabled ||
                !HellSide.Side.Owns(building.NetworkHQ) || Dressed.ContainsKey(building)) continue;
            if (Dressed.Count >= MaxDressed) break;
            RadGhostLook.Handle look = RadGhostLook.Apply(building.gameObject, RadGhostLook.Profile.HellBuilding);
            if (look != null) Dressed.Add(building, look);
        }
    }

    private static void Ground(Zone zone)
    {
        if (zone.Ground != null || zone.GroundFailed) return;
        Material ground = SpookAssets.InfectionMaterial();
        if (ground == null || Datum.origin == null) return;

        if (zone.BornAt <= 0f) zone.BornAt = zone == breach ? HellGate.OpenedAt : Time.time;

        if (zone == breach && zone.Growth == null)
        {
            int seed = unchecked(Mathf.RoundToInt(zone.Center.x * .05f) * 73856093 ^ Mathf.RoundToInt(zone.Center.z * .05f) * 19349663);
            Vector3 centerLocal = Datum.origin.InverseTransformPoint(zone.Center.ToLocalPosition());
            zone.Growth = HellGrowth.CreateGateRing(Datum.origin, seed, centerLocal,
                HellRules.PortalRadius * 1.15f, HellRules.PortalRadius * 2.1f);
        }

        var vertices = new Vector3[GridSide * GridSide];
        var uv = new Vector2[vertices.Length];
        var valid = new bool[vertices.Length];
        var triangles = new List<int>((GridSide - 1) * (GridSide - 1) * 6);
        Vector3 center = zone.Center.ToLocalPosition();

        for (int z = 0; z < GridSide; z++)
            for (int x = 0; x < GridSide; x++)
            {
                int index = z * GridSide + x;
                float u = x / (float)(GridSide - 1);
                float v = z / (float)(GridSide - 1);
                float dx = (u * 2f - 1f) * zone.Radius;
                float dz = (v * 2f - 1f) * zone.Radius;
                uv[index] = new Vector2(zone.Center.x + dx, zone.Center.z + dz);
                if (dx * dx + dz * dz > zone.Radius * zone.Radius * 1.12f) continue;
                Vector3 origin = new Vector3(center.x + dx, center.y + 500f, center.z + dz);
                if (!Surface(origin, out RaycastHit hit, out _) || hit.point.y <= Datum.LocalSeaY + 0.5f || hit.normal.y < 0.45f)
                    continue;
                vertices[index] = hit.point - center + Vector3.up * 0.22f;
                valid[index] = true;
            }

        for (int z = 0; z < GridSide - 1; z++)
            for (int x = 0; x < GridSide - 1; x++)
            {
                int a = z * GridSide + x, b = a + GridSide;
                AddTri(a, b, a + 1);
                AddTri(a + 1, b, b + 1);
            }

        if (triangles.Count == 0)
        {
            zone.GroundFailed = true;
            return;
        }

        zone.Mesh = new Mesh { name = "Hell corruption disc" };
        zone.Mesh.vertices = vertices;
        zone.Mesh.uv = uv;
        zone.Mesh.SetTriangles(triangles, 0);
        zone.Mesh.RecalculateNormals();
        zone.Mesh.RecalculateBounds();

        zone.Ground = new GameObject("Hell territory: " + zone.Label, typeof(MeshFilter), typeof(MeshRenderer));
        zone.Ground.transform.SetParent(Datum.origin, false);
        zone.Ground.transform.position = center;
        zone.Ground.GetComponent<MeshFilter>().sharedMesh = zone.Mesh;

        MeshRenderer renderer = zone.Ground.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = ground;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = true;

        zone.Renderer = renderer;
        zone.Block = new MaterialPropertyBlock();
        zone.Block.SetFloat(AgeId, Mathf.Max(0f, Time.time - zone.BornAt));
        zone.Block.SetFloat(DurationId, GrowthDuration);
        zone.Block.SetFloat(RadiusId, zone.Radius);
        renderer.SetPropertyBlock(zone.Block);

        void AddTri(int a, int b, int c)
        {
            if (!valid[a] || !valid[b] || !valid[c]) return;
            float min = Mathf.Min(vertices[a].y, Mathf.Min(vertices[b].y, vertices[c].y));
            float max = Mathf.Max(vertices[a].y, Mathf.Max(vertices[b].y, vertices[c].y));
            if (max - min > 60f) return;
            triangles.Add(a); triangles.Add(b); triangles.Add(c);
        }
    }

    internal static bool Surface(Vector3 from, out RaycastHit hit, out bool paved)
    {
        hit = default;
        paved = false;
        for (int i = 0; i < 8 && Physics.Raycast(from, Vector3.down, out hit, 2000f, PhysicsLayers.StaticsMask,
                 QueryTriggerInteraction.Ignore); i++)
        {
            if (hit.collider != null)
            {
                if (GameAssets.i == null || hit.collider.sharedMaterial == GameAssets.i.terrainMaterial) return true;
                if (IsRoadSurface(hit.collider)) { paved = true; return true; }
            }
            from = hit.point + Vector3.down * .05f;
        }
        return false;
    }

    private static bool IsRoadSurface(Collider collider)
    {
        if (!(collider is MeshCollider road) || road.GetComponentInParent<Building>() != null) return false;
        string meshName = road.sharedMesh != null ? road.sharedMesh.name : "";
        if (meshName.Contains("_roads", StringComparison.OrdinalIgnoreCase) ||
            meshName.Contains("decalRoads", StringComparison.OrdinalIgnoreCase)) return true;
        if (!road.TryGetComponent<Renderer>(out var renderer)) return false;
        foreach (Material material in renderer.sharedMaterials)
            if (material != null && (material.name.StartsWith("road_", StringComparison.OrdinalIgnoreCase) ||
                material.name.StartsWith("asphalt", StringComparison.OrdinalIgnoreCase))) return true;
        return false;
    }

    private static void RemoveGround(Zone zone)
    {
        zone.Growth?.Dispose();
        zone.Growth = null;
        if (zone.Ground != null) UnityEngine.Object.Destroy(zone.Ground);
        if (zone.Mesh != null) UnityEngine.Object.Destroy(zone.Mesh);
        zone.Ground = null;
        zone.Mesh = null;
        zone.Renderer = null;
        zone.Block = null;
    }

    internal static void Clear(bool restoreOwnership = true)
    {
        for (int i = 0; i < Active.Count; i++)
        {
            Zone zone = Active[i];
            if (restoreOwnership)
                try { Restore(zone); }
                catch (Exception error) { Plugin.Logger.LogError("[Spooktober] Hell territory restore " + zone.Label + ": " + error); }
            RemoveGround(zone);
        }
        foreach (RadGhostLook.Handle handle in Dressed.Values) handle.Remove();
        Dressed.Clear();
        Released.Clear();
        Active.Clear();
        Bases.Clear();
        Owners.Clear();
        breach = null;
        next = previous = 0f;
        Count = Captured = Liberated = 0;
        HellArmy.RecolourIcons(force: true);
    }
}
