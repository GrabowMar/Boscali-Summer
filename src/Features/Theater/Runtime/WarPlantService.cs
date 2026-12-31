using System;
using System.Collections.Generic;
using BepInEx.Logging;
using Newtonsoft.Json.Linq;
using RoadPathfinding;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>One plant per resource. The host spawns each as a stock building in a side's territory, hands it to
/// whoever holds that territory and rebuilds it after it is destroyed. Every peer reads the plants back from the
/// unit list into <see cref="WarResources.Plants"/> and dresses them with stock props, so nothing new goes on the wire.</summary>
internal sealed class WarPlantService : ISceneService
{
    internal const string Prefix = "BoscaliSummer:Plant:";
    internal const float PollS = 1f;
    private const float RebuildS = 600f, RetryS = 60f, ForestWaitS = 30f, MaxStepM = 6f, GapM = 20f,
        CullHeight = 0.003f;
    private const int ZonesTried = 8;
    private static readonly float[] Radii = { 0f, 700f, 1400f, 2200f, 3000f };

    // jsonKeys of the stock building at the heart of each plant, by WarResource, and of the stock props in a row beside it.
    private static readonly string[] CoreKeys = { "refinery_main", "factory_large", "factory_tall", "enrichmentPlant1" };
    private static readonly string[][] PropKeys =
    {
        new[] { "fuelTank1", "fuelTank1", "FlareStack1" },
        new[] { "Cylinder1", "Cylinder1", "FlareStack1" },
        new[] { "fuelTank1", "fuelTank1", "fuelTank1", "Cylinder2" },
        new[] { "coolingTower" },
    };

    private struct Prop
    {
        public GameObject Prefab;
        public Vector3 Local;
    }

    // Static copy of host rebuild countdowns (seconds remaining) so SectorEconomyModel can populate PlantRebuildSec cleanly.
    internal static readonly float[] RebuildLeftSeconds = new float[WarResources.Count];
    private readonly Building[] found = new Building[WarResources.Count];
    private readonly int[] foundZone = new int[WarResources.Count];
    private readonly Building[] dressed = new Building[WarResources.Count];
    private readonly List<Prop> props = new List<Prop>(4);
    // Host only: where each plant stands, and since when it has been down.
    private readonly bool[] placed = new bool[WarResources.Count];
    private readonly int[] zoneOf = new int[WarResources.Count];
    private readonly GlobalPosition[] pivotOf = new GlobalPosition[WarResources.Count];
    private readonly float[] downAt = new float[WarResources.Count];
    private readonly float[] retryAt = new float[WarResources.Count];
    private readonly List<int> candidates = new List<int>(64);
    private readonly HashSet<int> takenSectors = new HashSet<int>(WarResources.Count);
    private WarSpineService spine;
    private ManualLogSource log;
    private int restoredFrame = -1;
    private float lastSharedSweepAt = -10f;
    private int serial;

    internal void Configure(WarSpineService warSpine, ManualLogSource logger)
    {
        spine = warSpine;
        log = logger;
    }

    internal static bool IsPlant(Unit unit) => unit != null && unit.UniqueName != null &&
        unit.UniqueName.StartsWith(Prefix, StringComparison.Ordinal);

    public void ResetForScene()
    {
        Array.Clear(found, 0, found.Length);
        Array.Clear(foundZone, 0, foundZone.Length);
        Array.Clear(dressed, 0, dressed.Length);
        Array.Clear(placed, 0, placed.Length);
        Array.Clear(zoneOf, 0, zoneOf.Length);
        Array.Clear(pivotOf, 0, pivotOf.Length);
        Array.Clear(downAt, 0, downAt.Length);
        Array.Clear(retryAt, 0, retryAt.Length);
        Array.Clear(RebuildLeftSeconds, 0, RebuildLeftSeconds.Length);
        props.Clear();
        candidates.Clear();
        takenSectors.Clear();
        restoredFrame = -1;
        lastSharedSweepAt = -10f;
        WarResources.ClearPlants();
    }

    /// <summary>Battle save: where each plant stands and, for one that is down, how long its rebuild still takes.</summary>
    internal JArray CaptureSave()
    {
        Scan(UnitRegistry.allUnits);
        var saved = new JArray();
        for (int k = 0; k < WarResources.Count; k++)
        {
            if (!placed[k]) continue;
            float left = found[k] != null && !found[k].disabled ? 0f
                : downAt[k] == 0f ? RebuildS : Mathf.Max(0f, RebuildS - (Time.time - downAt[k]));
            saved.Add(new JObject
            {
                ["kind"] = k, ["zone"] = zoneOf[k], ["x"] = pivotOf[k].x, ["y"] = pivotOf[k].y, ["z"] = pivotOf[k].z, ["left"] = left,
            });
        }
        return saved;
    }

    internal void RestoreSave(JArray saved)
    {
        // Plants are never in the save file: any on the map was seeded after this load, whole and maybe elsewhere.
        var spawner = NetworkSceneSingleton<Spawner>.i;
        List<Unit> all = UnitRegistry.allUnits;
        for (int i = all.Count - 1; i >= 0; i--)
            if (all[i] is Building b && b != null && IsPlant(b) && spawner != null && spawner.IsServer && spawner.ServerObjectManager != null)
                spawner.ServerObjectManager.Destroy(b.gameObject);
        ResetForScene();
        // Destroyed objects stay listed, with colliders, to the end of this frame: no scan or spawn until then.
        restoredFrame = Time.frameCount;
        foreach (JToken row in saved)
        {
            if (row is not JObject item || item.Value<int?>("kind") is not int k || (uint)k >= WarResources.Count) continue;
            int zone = item.Value<int?>("zone") ?? 0;
            var pivot = new GlobalPosition(item.Value<float?>("x") ?? 0f, item.Value<float?>("y") ?? 0f, item.Value<float?>("z") ?? 0f);
            if (zone <= 0) continue;
            placed[k] = true;
            zoneOf[k] = zone;
            pivotOf[k] = pivot;
            // Host() raises it once this time is served; with nothing left that is the next poll.
            float left = Mathf.Clamp(item.Value<float?>("left") ?? 0f, 0f, RebuildS);
            downAt[k] = Time.time - (RebuildS - left);
            RebuildLeftSeconds[k] = left;
            WarResources.Plants[k] = new WarPlantView { Known = true, ZoneId = zone, X = pivot.x, Z = pivot.z };
        }
        WarResources.Revision++;
    }

    /// <summary>
    /// Fed by WarSpineService's single shared per-tick UnitRegistry sweep on server so WarPlantService
    /// never performs a duplicate full scan of UnitRegistry.allUnits.
    /// </summary>
    internal void ConsumeSharedSweep(IReadOnlyList<Unit> sharedUnits)
    {
        if (Time.frameCount == restoredFrame) return;
        lastSharedSweepAt = Time.time;
        Scan(sharedUnits);
        if (GameAccess.IsServer() && WarSpineService.Living) Host();
    }

    internal void Poll()
    {
        if (Time.frameCount == restoredFrame) return;
        // Skip duplicate scan on server when WarSpineService is feeding shared sweeps.
        if (GameAccess.IsServer() && (Time.time - lastSharedSweepAt) < 3.5f) return;
        Scan(UnitRegistry.allUnits);
        if (GameAccess.IsServer() && WarSpineService.Living) Host();
    }

    private void Scan(IReadOnlyList<Unit> all)
    {
        Array.Clear(found, 0, found.Length);
        for (int i = 0; all != null && i < all.Count; i++)
        {
            if (all[i] is not Building b || b == null || !TryParse(b.UniqueName, out int kind, out int zone)) continue;
            b.unitName = WarResources.PlantName((WarResource)kind); // the game does not sync unitName: each game names its own copy
            // A rebuilt plant wins over the wreck of the old one.
            if (found[kind] != null && !found[kind].disabled && b.disabled) continue;
            found[kind] = b;
            foundZone[kind] = zone;
        }

        bool changed = false;
        for (int k = 0; k < WarResources.Count; k++)
        {
            WarPlantView was = WarResources.Plants[k], now = was;
            Building b = found[k];
            if (b != null)
            {
                GlobalPosition at = b.GlobalPosition();
                now = new WarPlantView { Known = true, Standing = !b.disabled, ZoneId = foundZone[k], X = at.x, Z = at.z };
                if (!b.disabled && dressed[k] != b && !Application.isBatchMode)
                {
                    Dress(b, k);
                    dressed[k] = b;
                }
            }
            else now.Standing = false; // destroyed and gone: the map keeps showing where it stood
            if (now.Known == was.Known && now.Standing == was.Standing && now.ZoneId == was.ZoneId &&
                MathF.Abs(now.X - was.X) < 1f && MathF.Abs(now.Z - was.Z) < 1f) continue;
            WarResources.Plants[k] = now;
            changed = true;
        }
        if (changed) WarResources.Revision++;
    }

    // "BoscaliSummer:Plant:<kind>:<zone id>:<serial>"
    private static bool TryParse(string name, out int kind, out int zone)
    {
        kind = zone = 0;
        if (name == null || name.Length < Prefix.Length + 3 || !name.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        kind = name[Prefix.Length] - '0';
        if (kind < 0 || kind >= WarResources.Count || name[Prefix.Length + 1] != ':') return false;
        for (int i = Prefix.Length + 2; i < name.Length && name[i] != ':'; i++)
        {
            if (name[i] < '0' || name[i] > '9') return false;
            zone = zone * 10 + (name[i] - '0');
        }
        return zone > 0;
    }

    private void Host()
    {
        // Trees have no colliders, so open ground waits for the forest index like OPS does.
        if (!WarState.Available || (!ForestIndex.SharedCurrent && Time.timeSinceLevelLoad < ForestWaitS)) return;
        WarSnapshotView snap = WarState.Snapshot;
        // One territory has no front to fight over, and on an open-sea map a refinery would bury its only rock.
        if (snap.Zones == null || snap.Zones.Count < 2) return;
        for (int k = 0; k < WarResources.Count; k++)
        {
            Building b = found[k];
            if (b != null && !b.disabled)
            {
                if (!placed[k])
                {
                    placed[k] = true;
                    zoneOf[k] = foundZone[k];
                    pivotOf[k] = b.GlobalPosition();
                }
                downAt[k] = 0f;
                RebuildLeftSeconds[k] = 0f;
                HandOver(b, in snap, foundZone[k]);
                continue;
            }
            if (Time.time < retryAt[k]) continue;
            if (!placed[k])
            {
                if (!Seed(k, in snap)) retryAt[k] = Time.time + RetryS;
                continue;
            }
            // Negative is a real time here: a restored plant can have gone down before this run of the game began.
            if (downAt[k] == 0f) downAt[k] = Time.time;
            RebuildLeftSeconds[k] = Mathf.Max(0f, RebuildS - (Time.time - downAt[k]));
            if (Time.time - downAt[k] < RebuildS) continue;
            if (b != null)
            {
                // A repairable wreck lingers instead of being removed; clear it so the rebuild stands alone.
                var spawner = NetworkSceneSingleton<Spawner>.i;
                if (spawner != null && spawner.IsServer && spawner.ServerObjectManager != null)
                    spawner.ServerObjectManager.Destroy(b.gameObject);
                continue;
            }
            if (Spawn(k, zoneOf[k], pivotOf[k]))
            {
                downAt[k] = 0f;
                RebuildLeftSeconds[k] = 0f;
            }
            else retryAt[k] = Time.time + RetryS;
        }
    }

    // Capturing the territory captures the plant.
    private void HandOver(Building b, in WarSnapshotView snap, int zoneId)
    {
        if (spine == null || !WarMapRoute.TryZone(in snap, zoneId, out WarZoneView zone)) return;
        FactionHQ hq = spine.FindHqForSide(zone.Owner);
        if (b.NetworkHQ != hq) b.NetworkHQ = hq;
    }

    private bool Seed(int k, in WarSnapshotView snap)
    {
        if (!TryCore(k, out BuildingDefinition def, out Bounds core)) return false;
        float half = Lay(k, core, null);
        takenSectors.Clear();
        for (int j = 0; j < WarResources.Count; j++)
        {
            if (j != k && placed[j] && WarMapRoute.TryZone(in snap, zoneOf[j], out WarZoneView occupied) && occupied.SectorId > 0)
                takenSectors.Add(occupied.SectorId);
        }
        WarPlantSites.Candidates(snap.Zones, (WarResource)k, candidates, takenSectors);
        // Open, level ground first; failing that anywhere, the first dry spot regardless of trees and slope.
        for (int pass = 0; pass < 2; pass++)
        for (int c = 0; c < candidates.Count && c < ZonesTried; c++)
        {
            if (Taken(k, candidates[c]) || !WarMapRoute.TryZone(in snap, candidates[c], out WarZoneView zone) ||
                !TryFindSpot(zone.X, zone.Z, half, pass == 0, out Vector3 ground)) continue;
            GlobalPosition pivot = ground.ToGlobalPosition();
            pivot.y += def.spawnOffset.y;
            return Spawn(k, zone.Id, pivot);
        }
        log?.LogWarning("[War] No ground for the " + WarResources.PlantName((WarResource)k) + "; retrying.");
        return false;
    }

    private bool Taken(int k, int zoneId)
    {
        for (int j = 0; j < WarResources.Count; j++)
            if (j != k && placed[j] && zoneOf[j] == zoneId) return true;
        return false;
    }

    private static bool TryFindSpot(float x, float z, float half, bool open, out Vector3 ground)
    {
        ground = default;
        if (Datum.origin == null) return false;
        for (int r = 0; r < Radii.Length; r++)
        for (int a = 0; a < (r == 0 ? 1 : 12); a++)
        {
            float angle = a * (MathF.PI / 6f);
            var at = new GlobalPosition(x + MathF.Sin(angle) * Radii[r], 0f, z + MathF.Cos(angle) * Radii[r]);
            if (!PathfindingAgent.RaycastTerrain(at, out RaycastHit probe)) continue;
            if (open ? GroundPlacement.OpenGround(probe.point, half, MaxStepM, half, out ground)
                : GroundPlacement.DryGround(probe.point, out ground) && !GroundPlacement.ObstructsAirfield(ground, half))
                return true;
        }
        return false;
    }

    private bool Spawn(int k, int zoneId, GlobalPosition pivot)
    {
        var spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || !spawner.IsServer || !TryCore(k, out BuildingDefinition def, out _)) return false;
        WarSnapshotView snap = WarState.Snapshot;
        FactionHQ hq = spine != null && WarMapRoute.TryZone(in snap, zoneId, out WarZoneView zone)
            ? spine.FindHqForSide(zone.Owner) : null;
        Building b = spawner.SpawnBuilding(def.unitPrefab, pivot, Quaternion.identity, hq, null,
            Prefix + k + ":" + zoneId + ":" + (++serial), false, null);
        if (b == null) return false;
        b.unitName = WarResources.PlantName((WarResource)k);
        placed[k] = true;
        zoneOf[k] = zoneId;
        pivotOf[k] = pivot;
        log?.LogInfo("[War] " + b.unitName + " stands in zone " + zoneId + ".");
        return true;
    }

    private bool TryCore(int k, out BuildingDefinition def, out Bounds core)
    {
        def = null;
        core = default;
        if (Encyclopedia.Lookup == null || !Encyclopedia.Lookup.TryGetValue(CoreKeys[k], out UnitDefinition unit) ||
            unit is not BuildingDefinition building || building.unitPrefab == null ||
            !building.unitPrefab.TryGetComponent(out MeshFilter mesh) || mesh.sharedMesh == null)
        {
            log?.LogWarning("[War] Stock building " + CoreKeys[k] + " is missing; no " + WarResources.PlantName((WarResource)k) + ".");
            return false;
        }
        def = building;
        core = mesh.sharedMesh.bounds;
        return true;
    }

    /// <summary>Props stand in one row along the core's north side, centred on it. Fills <paramref name="row"/>
    /// with plant-local pivots when given; returns the half-size of the square that holds the whole plant.</summary>
    private static float Lay(int k, Bounds core, List<Prop> row)
    {
        row?.Clear();
        string[] keys = PropKeys[k];
        float width = -GapM, depth = 0f;
        for (int i = 0; i < keys.Length; i++)
        {
            if (!TryProp(keys[i], out _, out Mesh mesh)) continue;
            width += mesh.bounds.size.x + GapM;
            depth = Mathf.Max(depth, mesh.bounds.size.z);
        }
        width = Mathf.Max(0f, width);
        float x = core.center.x - width * 0.5f, z = core.max.z + GapM;
        for (int i = 0; i < keys.Length; i++)
        {
            if (!TryProp(keys[i], out GameObject prefab, out Mesh mesh)) continue;
            Bounds b = mesh.bounds;
            row?.Add(new Prop { Prefab = prefab, Local = new Vector3(x + b.extents.x - b.center.x, 0f, z + b.extents.z - b.center.z) });
            x += b.size.x + GapM;
        }
        float coreHalf = Mathf.Max(Mathf.Max(-core.min.x, core.max.x), -core.min.z);
        return Mathf.Max(Mathf.Max(coreHalf, z + depth), Mathf.Abs(core.center.x) + width * 0.5f) + 5f;
    }

    private static bool TryProp(string key, out GameObject prefab, out Mesh mesh)
    {
        prefab = null;
        mesh = null;
        if (Encyclopedia.Lookup == null || !Encyclopedia.Lookup.TryGetValue(key, out UnitDefinition def) ||
            def == null || def.unitPrefab == null || !def.unitPrefab.TryGetComponent(out MeshFilter filter) ||
            filter.sharedMesh == null) return false;
        prefab = def.unitPrefab;
        mesh = filter.sharedMesh;
        return true;
    }

    // Local dressing: renderers only, parented to the plant so they hide, sink and go with it when it is destroyed.
    // shortcut: props have no colliders, so units pass through them; add MeshColliders if players notice.
    private void Dress(Building plant, int k)
    {
        if (!plant.TryGetComponent(out MeshFilter core) || core.sharedMesh == null) return;
        Lay(k, core.sharedMesh.bounds, props);
        Transform t = plant.transform;
        // Nothing burns or billows where there is no air.
        if (WeatherState.Airless)
            foreach (ParticleSystem smoke in plant.GetComponentsInChildren<ParticleSystem>())
                smoke.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        for (int i = 0; i < props.Count; i++)
        {
            Prop p = props[i];
            if (!p.Prefab.TryGetComponent(out MeshFilter filter) || !p.Prefab.TryGetComponent(out MeshRenderer source)) continue;
            Vector3 at = t.TransformPoint(p.Local);
            if (Datum.origin != null && PathfindingAgent.RaycastTerrain(at.ToGlobalPosition(), out RaycastHit hit)) at.y = hit.point.y;
            var go = new GameObject("Plant prop " + p.Prefab.name);
            go.transform.SetParent(t, false);
            go.transform.SetPositionAndRotation(at, t.rotation);
            go.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = source.sharedMaterials;
            LODGroup lod = go.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(CullHeight, new Renderer[] { renderer }) });
            lod.RecalculateBounds();
            // The fuel refinery's flare burns; the munitions depot's stack is a cold chimney.
            Transform flame = k == (int)WarResource.Fuel && !WeatherState.Airless ? p.Prefab.transform.Find("effect") : null;
            if (flame != null) UnityEngine.Object.Instantiate(flame.gameObject, go.transform, false);
        }
    }
}
