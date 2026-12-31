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

/// <summary>
/// Server-side spawner and lifecycle owner for dynamic sector anchor Fortresses:
/// places a core bunker/depot/radar/factory plus a 6-emplacement defense ring (2x 23mm AAA, 2x ATGM,
/// 1x MANPADS, 1x MG) at every Fortress-anchored sector, hands ownership over on capture,
/// rebuilds destroyed Fortresses after 600s, and persists state in BattleSaves "war" v2.
/// </summary>
internal sealed class WarFortressService : ISceneService
{
    internal const string Prefix = "BoscaliSummer:Fortress:";
    internal const float PollS = 0.5f;
    internal const float RebuildS = 600f;
    internal const float RetryS = 45f;

    private const float ForestWaitS = 30f;
    private const float MaxStepM = 6f;
    private const float AirfieldClearanceM = 95f;
    private const int DefSlotCount = 6;
    private static readonly float[] SearchRadii = { 0f, 350f, 700f, 1200f, 1800f };

    private static readonly string[] CorePreferredKeys =
    {
        "MunitionsBunker", "Bunker1", "RadarStation", "VehicleDepot", "factory_large",
    };

    private struct DefSpec
    {
        public readonly string Key;
        public readonly string Keyword;
        public readonly float AzimuthOffsetDeg;
        public readonly float RadiusM;

        public DefSpec(string key, string keyword, float azimuthOffsetDeg, float radiusM)
        {
            Key = key;
            Keyword = keyword;
            AzimuthOffsetDeg = azimuthOffsetDeg;
            RadiusM = radiusM;
        }
    }

    private static readonly DefSpec[] RingSpecs =
    {
        new DefSpec("Emplacement1_23mm", "23mm", 0f, 68f),
        new DefSpec("Emplacement1_23mm", "23mm", 180f, 68f),
        new DefSpec("Emplacement1_ATGM", "ATGM", -38f, 58f),
        new DefSpec("Emplacement1_ATGM", "ATGM", 38f, 58f),
        new DefSpec("Emplacement1_MANPADS", "MANPADS", -115f, 84f),
        new DefSpec("Emplacement1_MG", "MG", 115f, 56f),
    };

    private sealed class FortressEntry
    {
        public int SectorId;
        public bool Placed;
        public GlobalPosition Pivot;
        public float FacingDeg;
        public float DownAt;
        public float RetryAt;
        public bool Intact;
        public short RebuildLeftSec;
        public Building Core;
        public readonly Building[] Defs = new Building[DefSlotCount];
    }

    private readonly Dictionary<int, FortressEntry> entries = new Dictionary<int, FortressEntry>(16);
    private readonly List<int> sectorIdScratch = new List<int>(20);
    private readonly Dictionary<string, BuildingDefinition> defDefs =
        new Dictionary<string, BuildingDefinition>(StringComparer.OrdinalIgnoreCase);
    private WarSpineService spine;
    private ManualLogSource log;
    private bool defCatalogBuilt;
    private int restoredFrame = -1;
    private float lastSharedSweepAt = -10f;
    private int serial;

    public int SpawnedFortressCount { get; private set; }
    public int StandingFortressCount { get; private set; }

    internal void Configure(WarSpineService warSpine, ManualLogSource logger)
    {
        spine = warSpine;
        log = logger;
    }

    internal static bool IsFortress(Unit unit) =>
        unit != null && unit.UniqueName != null && unit.UniqueName.StartsWith(Prefix, StringComparison.Ordinal);

    public void ResetForScene()
    {
        entries.Clear();
        sectorIdScratch.Clear();
        defDefs.Clear();
        defCatalogBuilt = false;
        restoredFrame = -1;
        lastSharedSweepAt = -10f;
        SpawnedFortressCount = 0;
        StandingFortressCount = 0;
    }

    internal bool GetFortressState(int sectorId, out bool intact, out float x, out float z, out short rebuildSec)
    {
        if (entries.TryGetValue(sectorId, out FortressEntry e) && e.Placed)
        {
            intact = e.Intact;
            x = e.Pivot.x;
            z = e.Pivot.z;
            rebuildSec = e.RebuildLeftSec;
            return true;
        }
        intact = false;
        x = 0f;
        z = 0f;
        rebuildSec = 0;
        return false;
    }

    internal JArray CaptureSave()
    {
        Scan(UnitRegistry.allUnits);
        var saved = new JArray();
        sectorIdScratch.Clear();
        foreach (int sid in entries.Keys) sectorIdScratch.Add(sid);
        sectorIdScratch.Sort();
        for (int i = 0; i < sectorIdScratch.Count; i++)
        {
            FortressEntry e = entries[sectorIdScratch[i]];
            if (!e.Placed) continue;
            float left = e.Core != null && !e.Core.disabled ? 0f
                : e.DownAt == 0f ? RebuildS : Mathf.Max(0f, RebuildS - (Time.time - e.DownAt));
            saved.Add(new JObject
            {
                ["sectorId"] = e.SectorId,
                ["x"] = e.Pivot.x,
                ["y"] = e.Pivot.y,
                ["z"] = e.Pivot.z,
                ["facing"] = e.FacingDeg,
                ["left"] = left,
            });
        }
        return saved;
    }

    internal void RestoreSave(JArray saved)
    {
        var spawner = NetworkSceneSingleton<Spawner>.i;
        List<Unit> all = UnitRegistry.allUnits;
        if (all != null)
        {
            for (int i = all.Count - 1; i >= 0; i--)
            {
                if (all[i] is Building b && b != null && IsFortress(b) &&
                    spawner != null && spawner.IsServer && spawner.ServerObjectManager != null)
                {
                    spawner.ServerObjectManager.Destroy(b.gameObject);
                }
            }
        }
        ResetForScene();
        restoredFrame = Time.frameCount;
        if (saved == null) return;

        for (int i = 0; i < saved.Count; i++)
        {
            if (saved[i] is not JObject row) continue;
            int sid = row.Value<int?>("sectorId") ?? 0;
            if (sid <= 0) continue;
            var pivot = new GlobalPosition(
                row.Value<float?>("x") ?? 0f,
                row.Value<float?>("y") ?? 0f,
                row.Value<float?>("z") ?? 0f);
            float facing = row.Value<float?>("facing") ?? 0f;
            float left = Mathf.Clamp(row.Value<float?>("left") ?? 0f, 0f, RebuildS);
            var e = GetOrCreateEntry(sid);
            e.Placed = true;
            e.Pivot = pivot;
            e.FacingDeg = float.IsFinite(facing) ? facing : 0f;
            e.DownAt = Time.time - (RebuildS - left);
            e.Intact = left <= 0f;
            e.RebuildLeftSec = left > 0f ? (short)Math.Clamp((int)MathF.Ceiling(left), 0, short.MaxValue) : (short)0;
        }
    }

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
        if (GameAccess.IsServer() && (Time.time - lastSharedSweepAt) < 3.5f) return;
        Scan(UnitRegistry.allUnits);
        if (GameAccess.IsServer() && WarSpineService.Living) Host();
    }

    private void Scan(IReadOnlyList<Unit> all)
    {
        foreach (FortressEntry e in entries.Values)
        {
            e.Core = null;
            Array.Clear(e.Defs, 0, e.Defs.Length);
        }

        if (all != null)
        {
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] is not Building b || b == null) continue;
                if (!TryParse(b.UniqueName, out int sid, out int defSlot)) continue;
                FortressEntry e = GetOrCreateEntry(sid);
                if (defSlot < 0)
                {
                    if (spine != null && spine.Model.TryGetSector(sid, out Sector sec))
                        b.unitName = sec.Name + " Fortress";
                    if (e.Core != null && !e.Core.disabled && b.disabled) continue;
                    e.Core = b;
                    if (!e.Placed)
                    {
                        e.Placed = true;
                        e.Pivot = b.GlobalPosition();
                    }
                }
                else if (defSlot < DefSlotCount)
                {
                    if (e.Defs[defSlot] != null && !e.Defs[defSlot].disabled && b.disabled) continue;
                    e.Defs[defSlot] = b;
                }
            }
        }

        int spawned = 0, standing = 0;
        foreach (FortressEntry e in entries.Values)
        {
            if (e.Placed) spawned++;
            if (e.Core != null && !e.Core.disabled)
            {
                e.Intact = true;
                e.RebuildLeftSec = 0;
                standing++;
            }
            else if (e.Placed)
            {
                e.Intact = false;
            }
        }
        SpawnedFortressCount = spawned;
        StandingFortressCount = standing;
    }

    private void Host()
    {
        if (spine == null || !BoscaliMission.FortificationsAllowed) return;
        if (!ForestIndex.SharedCurrent && Time.timeSinceLevelLoad < ForestWaitS) return;
        if (Datum.origin == null) return;
        WarModel model = spine.Model;
        if (!model.HasGraph || model.Sectors.Count == 0) return;

        bool spawnedThisTick = false;
        IReadOnlyList<Sector> sectors = model.Sectors;
        for (int i = 0; i < sectors.Count; i++)
        {
            Sector sec = sectors[i];
            if (sec == null || sec.AnchorKind != WarSectorAnchorKind.Fortress) continue;

            FortressEntry e = GetOrCreateEntry(sec.Id);
            if (e.Core != null && !e.Core.disabled)
            {
                e.DownAt = 0f;
                e.RebuildLeftSec = 0;
                e.Intact = true;
                HandOver(e, sec.Owner);
                continue;
            }

            if (Time.time < e.RetryAt) continue;

            if (!e.Placed)
            {
                if (spawnedThisTick) continue;
                if (TrySeedSector(model, sec, e))
                {
                    spawnedThisTick = true;
                }
                else
                {
                    e.RetryAt = Time.time + RetryS;
                }
                continue;
            }

            if (e.DownAt == 0f) e.DownAt = Time.time;
            float left = Mathf.Max(0f, RebuildS - (Time.time - e.DownAt));
            e.RebuildLeftSec = left > 0f ? (short)Math.Clamp((int)MathF.Ceiling(left), 0, short.MaxValue) : (short)0;
            e.Intact = false;
            if (left > 0f) continue;

            if (e.Core != null)
            {
                var spawner = NetworkSceneSingleton<Spawner>.i;
                if (spawner != null && spawner.IsServer && spawner.ServerObjectManager != null)
                    spawner.ServerObjectManager.Destroy(e.Core.gameObject);
                continue;
            }

            if (spawnedThisTick) continue;
            if (SpawnAt(sec, e, e.Pivot, e.FacingDeg))
            {
                e.DownAt = 0f;
                e.RebuildLeftSec = 0;
                e.Intact = true;
                spawnedThisTick = true;
            }
            else
            {
                e.RetryAt = Time.time + RetryS;
            }
        }
    }

    private void HandOver(FortressEntry e, byte ownerSide)
    {
        if (spine == null) return;
        FactionHQ hq = spine.FindHqForSide(ownerSide);
        if (e.Core != null && !e.Core.disabled && e.Core.NetworkHQ != hq)
            e.Core.NetworkHQ = hq;
        for (int i = 0; i < e.Defs.Length; i++)
        {
            Building def = e.Defs[i];
            if (def != null && !def.disabled && def.NetworkHQ != hq)
                def.NetworkHQ = hq;
        }
    }

    private bool TrySeedSector(WarModel model, Sector sec, FortressEntry e)
    {
        if (!TryResolveCore(out BuildingDefinition coreDef, out float coreHalf)) return false;

        float seedX = sec.CenterX, seedZ = sec.CenterZ;
        if (model.TryGetZone(sec.AnchorZoneId, out Zone anchor))
        {
            seedX = anchor.X;
            seedZ = anchor.Z;
        }

        Vector3 ground = default;
        bool foundSpot = false;
        for (int pass = 0; pass < 2 && !foundSpot; pass++)
        {
            foundSpot = TryFindSpot(seedX, seedZ, coreHalf, pass == 0, out ground);
        }
        if (!foundSpot)
        {
            log?.LogWarning("[War] No dry ground for Fortress in sector " + sec.Name + "; retrying.");
            return false;
        }

        GlobalPosition pivot = ground.ToGlobalPosition();
        pivot.y += coreDef.spawnOffset.y;
        float facingDeg = ComputeFacingTowardEnemy(model, sec, pivot.x, pivot.z);
        return SpawnAt(sec, e, pivot, facingDeg);
    }

    private bool SpawnAt(Sector sec, FortressEntry e, GlobalPosition pivot, float facingDeg)
    {
        var spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || !spawner.IsServer || !TryResolveCore(out BuildingDefinition coreDef, out _))
            return false;

        FactionHQ hq = spine != null ? spine.FindHqForSide(sec.Owner) : null;
        Quaternion coreRot = Quaternion.Euler(0f, facingDeg, 0f);
        Building core = spawner.SpawnBuilding(
            coreDef.unitPrefab, pivot, coreRot, hq, null,
            Prefix + sec.Id + ":core:" + (++serial), false, null);
        if (core == null) return false;

        core.unitName = sec.Name + " Fortress";
        e.Core = core;
        e.Placed = true;
        e.Pivot = pivot;
        e.FacingDeg = facingDeg;
        e.Intact = true;
        e.RebuildLeftSec = 0;

        SpawnDefenseRing(spawner, sec, e, hq, pivot, facingDeg);
        log?.LogInfo("[War] Fortress spawned at " + sec.Name + " (sector " + sec.Id + ").");
        return true;
    }

    private void SpawnDefenseRing(
        Spawner spawner, Sector sec, FortressEntry e, FactionHQ hq, GlobalPosition center, float facingDeg)
    {
        if (Datum.origin == null) return;
        EnsureDefCatalog();
        for (int slot = 0; slot < RingSpecs.Length; slot++)
        {
            if (e.Defs[slot] != null && !e.Defs[slot].disabled) continue;
            DefSpec spec = RingSpecs[slot];
            BuildingDefinition def = ResolveDef(spec.Key, spec.Keyword);
            if (def == null || def.unitPrefab == null) continue;

            float angleDeg = facingDeg + spec.AzimuthOffsetDeg;
            float rad = angleDeg * Mathf.Deg2Rad;
            Quaternion rot = Quaternion.Euler(0f, angleDeg, 0f);
            var desiredGlobal = new GlobalPosition(
                center.x + Mathf.Sin(rad) * spec.RadiusM,
                center.y,
                center.z + Mathf.Cos(rad) * spec.RadiusM);
            Vector3 desiredLocal = desiredGlobal.ToLocalPosition();

            Vector3 placedLocal;
            if (!GroundPlacement.TryPlace(def, desiredLocal, rot, out placedLocal))
            {
                if (!GroundPlacement.DryGround(desiredLocal, out Vector3 dry) ||
                    GroundPlacement.ObstructsAirfield(dry, 16f))
                    continue;
                placedLocal = dry + Vector3.up * (def.spawnOffset.y + 0.15f);
            }

            Building spawned = spawner.SpawnBuilding(
                def.unitPrefab, placedLocal.ToGlobalPosition(), rot, hq, null,
                Prefix + sec.Id + ":def" + slot + ":" + (++serial), false, null);
            if (spawned != null) e.Defs[slot] = spawned;
        }
    }

    private static float ComputeFacingTowardEnemy(WarModel model, Sector sec, float x, float z)
    {
        float bestD2 = float.MaxValue;
        float tx = 0f, tz = 0f;
        bool found = false;
        IReadOnlyList<Sector> sectors = model.Sectors;
        for (int i = 0; i < sectors.Count; i++)
        {
            Sector other = sectors[i];
            if (other == null || other.Id == sec.Id) continue;
            if (sec.Owner != 0 && other.Owner == sec.Owner) continue;
            if (other.Owner == 0 && found) continue;
            float dx = other.CenterX - x, dz = other.CenterZ - z;
            float d2 = dx * dx + dz * dz;
            if (d2 < bestD2)
            {
                bestD2 = d2;
                tx = other.CenterX;
                tz = other.CenterZ;
                found = true;
            }
        }
        if (!found) return 0f;
        float deg = Mathf.Atan2(tx - x, tz - z) * Mathf.Rad2Deg;
        return float.IsFinite(deg) ? deg : 0f;
    }

    private static bool TryFindSpot(float x, float z, float half, bool open, out Vector3 ground)
    {
        ground = default;
        if (Datum.origin == null) return false;
        float clearance = Mathf.Max(half, AirfieldClearanceM);
        for (int r = 0; r < SearchRadii.Length; r++)
        {
            int steps = r == 0 ? 1 : 12;
            for (int a = 0; a < steps; a++)
            {
                float angle = a * (MathF.PI / 6f);
                var at = new GlobalPosition(x + MathF.Sin(angle) * SearchRadii[r], 0f, z + MathF.Cos(angle) * SearchRadii[r]);
                if (!PathfindingAgent.RaycastTerrain(at, out RaycastHit probe)) continue;
                if (open)
                {
                    if (GroundPlacement.OpenGround(probe.point, half, MaxStepM, half, out ground) &&
                        !GroundPlacement.ObstructsAirfield(ground, clearance))
                        return true;
                }
                else
                {
                    if (GroundPlacement.DryGround(probe.point, out ground) &&
                        !GroundPlacement.ObstructsAirfield(ground, clearance))
                        return true;
                }
            }
        }
        return false;
    }

    private bool TryResolveCore(out BuildingDefinition coreDef, out float coreHalf)
    {
        coreDef = null;
        coreHalf = 35f;
        if (Encyclopedia.Lookup != null)
        {
            for (int i = 0; i < CorePreferredKeys.Length; i++)
            {
                if (Encyclopedia.Lookup.TryGetValue(CorePreferredKeys[i], out UnitDefinition u) &&
                    u is BuildingDefinition b && IsUsableCore(b, out float half))
                {
                    coreDef = b;
                    coreHalf = half;
                    return true;
                }
            }
        }
        if (Encyclopedia.i != null && Encyclopedia.i.buildings != null)
        {
            for (int i = 0; i < Encyclopedia.i.buildings.Count; i++)
            {
                BuildingDefinition b = Encyclopedia.i.buildings[i];
                if (b == null) continue;
                if (b.buildingType != BuildingType.DEP && b.buildingType != BuildingType.FAC && b.buildingType != BuildingType.DEF)
                    continue;
                if (IsUsableCore(b, out float half))
                {
                    coreDef = b;
                    coreHalf = half;
                    return true;
                }
            }
        }
        return false;
    }

    private static bool IsUsableCore(BuildingDefinition b, out float half)
    {
        half = 35f;
        if (b == null || b.unitPrefab == null) return false;
        if (b.unitPrefab.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null)
        {
            Bounds bd = mf.sharedMesh.bounds;
            half = Mathf.Clamp(Mathf.Max(bd.extents.x, bd.extents.z) + 5f, 15f, 65f);
            return true;
        }
        return false;
    }

    private void EnsureDefCatalog()
    {
        if (defCatalogBuilt && defDefs.Count > 0) return;
        defCatalogBuilt = true;
        defDefs.Clear();
        if (Encyclopedia.i == null || Encyclopedia.i.buildings == null) return;
        for (int i = 0; i < Encyclopedia.i.buildings.Count; i++)
        {
            BuildingDefinition d = Encyclopedia.i.buildings[i];
            if (d == null || d.unitPrefab == null || d.buildingType != BuildingType.DEF) continue;
            string key = d.jsonKey ?? string.Empty;
            if (key.Length > 0 && !defDefs.ContainsKey(key)) defDefs[key] = d;
        }
    }

    private BuildingDefinition ResolveDef(string preferredKey, string keyword)
    {
        if (!string.IsNullOrEmpty(preferredKey) && defDefs.TryGetValue(preferredKey, out BuildingDefinition exact))
            return exact;
        foreach (KeyValuePair<string, BuildingDefinition> kv in defDefs)
        {
            if (kv.Key.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0 ||
                (kv.Value.unitName != null && kv.Value.unitName.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0))
                return kv.Value;
        }
        return null;
    }

    private FortressEntry GetOrCreateEntry(int sectorId)
    {
        if (!entries.TryGetValue(sectorId, out FortressEntry e))
        {
            e = new FortressEntry { SectorId = sectorId };
            entries[sectorId] = e;
        }
        return e;
    }

    // "BoscaliSummer:Fortress:<sectorId>:core:<serial>" or "...:<sectorId>:def<0..5>:<serial>"
    private static bool TryParse(string name, out int sectorId, out int defSlot)
    {
        sectorId = 0;
        defSlot = -1;
        if (name == null || name.Length < Prefix.Length + 6 || !name.StartsWith(Prefix, StringComparison.Ordinal))
            return false;
        int idx = Prefix.Length;
        while (idx < name.Length && name[idx] >= '0' && name[idx] <= '9')
        {
            sectorId = sectorId * 10 + (name[idx] - '0');
            idx++;
        }
        if (sectorId <= 0 || idx >= name.Length || name[idx] != ':') return false;
        idx++;
        if (string.Compare(name, idx, "core:", 0, 5, StringComparison.Ordinal) == 0)
        {
            defSlot = -1;
            return true;
        }
        if (string.Compare(name, idx, "def", 0, 3, StringComparison.Ordinal) == 0 &&
            idx + 4 < name.Length && name[idx + 4] == ':')
        {
            int slot = name[idx + 3] - '0';
            if (slot >= 0 && slot < DefSlotCount)
            {
                defSlot = slot;
                return true;
            }
        }
        return false;
    }
}
