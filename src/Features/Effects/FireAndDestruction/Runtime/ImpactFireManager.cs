using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.FireAndDestruction.Configuration;
using BoscaliSummer.Features.FireAndDestruction.Domain;
using BoscaliSummer.Features.FireAndDestruction.Networking;

namespace BoscaliSummer.Features.FireAndDestruction.Runtime
{
    internal sealed class ImpactFireManager : MonoBehaviour, ISceneService, IFoliageCover, IFireStarter
    {
        private struct ImpactEvent
        {
            public GlobalPosition Position;
            public bool Explosive;
            public int Salt;
        }

        private struct VehicleExplosionEvent
        {
            public GlobalPosition Position;
            public int InstanceId;
            public int Generation;
        }

        private struct ScheduledCookoff
        {
            public GlobalPosition Position;
            public int InstanceId;
            public int Generation;
            public float DueAt;
        }

        private sealed class FireSite
        {
            public GlobalPosition Position;
            public float Expires;
            public float NextSpread;
            public int Generation;
            public int SpreadAttempts;
            public bool Forest;
            public Building BurningBuilding;
            public MapBuilding BurningMapBuilding;
            public FireFrontCell Cell;
            public int TriedEdges;
        }

        public static ImpactFireManager Instance { get; private set; }

        private const int MaximumImpacts = 256;

        private const int MaximumSpreadProbesPerTick = 24;

        private readonly Queue<ImpactEvent> impacts = new Queue<ImpactEvent>(MaximumImpacts);
        private readonly Queue<VehicleExplosionEvent> vehicleExplosions = new Queue<VehicleExplosionEvent>(32);
        private readonly List<ScheduledCookoff> scheduledCookoffs = new List<ScheduledCookoff>(CookoffPolicy.MaxScheduled);
        private readonly List<FireSite> fires = new List<FireSite>(32);
        private readonly Dictionary<long, float> cellCooldowns = new Dictionary<long, float>();
        private readonly Dictionary<int, float> vehicleCooldowns = new Dictionary<int, float>();
        private readonly List<long> expiredCooldownCells = new List<long>(128);
        private readonly Collider[] colliderBuffer = new Collider[256];
        private readonly RaycastHit[] roofHitBuffer = new RaycastHit[24];
        private ForestIndex forestIndex => ForestIndex.Shared;
        private Coroutine indexRoutine;
        private ServiceRegistry services;
        private float nextTick;
        private int impactSequence;
        private int spreadBudget;
        private int spreadCursor;
        private readonly Dictionary<long, float> forestCooldowns = new Dictionary<long, float>(256);
        private const int MaximumForestHistory = 4096;

        private FireAndDestructionSettings Fire;
        private DiagnosticSettings Diagnostics;

        private void Awake() => Instance = this;

        internal void Configure(ServiceRegistry serviceRegistry, FireAndDestructionSettings fire, DiagnosticSettings diagnostics)
        {
            services = serviceRegistry;
            Fire = fire;
            Diagnostics = diagnostics;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void ResetForScene()
        {
            impacts.Clear();
            vehicleExplosions.Clear();
            scheduledCookoffs.Clear();
            cellCooldowns.Clear();
            vehicleCooldowns.Clear();
            forestCooldowns.Clear();
            spreadCursor = 0;
            fires.Clear();
            TerrainProbeCache.Clear();
            impactSequence = 0;
            if (indexRoutine != null) StopCoroutine(indexRoutine);
            indexRoutine = StartCoroutine(RebuildIndexDelayed());
        }

        bool IFoliageCover.Ready => forestIndex.Ready;
        bool IFoliageCover.Contains(float x, float z) => forestIndex.Contains(x, z);

        public void SubmitImpact(GlobalPosition position, bool explosive, int salt)
        {
            if (Fire == null || !Fire.FiresEnabled.Value || !GameAccess.IsServer() || impacts.Count >= MaximumImpacts) return;
            impacts.Enqueue(new ImpactEvent
            {
                Position = position,
                Explosive = explosive,
                Salt = salt
            });
        }

        bool IFireStarter.Ignite(GlobalPosition at)
        {
            if (Fire == null || !Fire.FiresEnabled.Value || !GameAccess.IsServer() || fires.Count >= Fire.MaxActiveFires) return false;
            Vector3 local = at.ToLocalPosition();
            var origin = new Vector3(local.x, Mathf.Max(local.y, Datum.LocalSeaY) + 3000f, local.z);
            if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 8000f, PhysicsLayers.StaticsMask)) local = hit.point;
            if (local.y < Datum.LocalSeaY + 0.5f) return false;
            BuildingFootprint.FindBuildings(local, colliderBuffer, out Building networkBuilding, out MapBuilding mapBuilding);
            GlobalPosition anchor = local.ToGlobalPosition();
            bool forest = networkBuilding == null && mapBuilding == null && forestIndex.Contains(anchor);
            if (!forest && (networkBuilding != null || mapBuilding != null)) anchor = SnapBuildingFireToRoof(anchor, networkBuilding, mapBuilding);
            Ignite(anchor, Time.timeSinceLevelLoad, forest, 0, true, networkBuilding, mapBuilding);
            return true;
        }

        internal void SubmitVehicleExplosion(GlobalPosition position, int instanceId)
        {
            if (Fire == null || !Fire.FiresEnabled.Value || !GameAccess.IsServer() || vehicleExplosions.Count >= 32) return;
            float now = Time.timeSinceLevelLoad;
            if (vehicleCooldowns.TryGetValue(instanceId, out float retryAt) && now < retryAt) return;
            if (vehicleCooldowns.Count >= 128) vehicleCooldowns.Clear();
            vehicleCooldowns[instanceId] = now + 8f;
            vehicleExplosions.Enqueue(new VehicleExplosionEvent { Position = position, InstanceId = instanceId, Generation = 0 });
            ScheduleFollowUps(position, instanceId, now);
        }

        private void ScheduleFollowUps(GlobalPosition position, int instanceId, float born)
        {
            uint hash = CookoffPolicy.Hash(
                instanceId,
                Mathf.RoundToInt(position.x * 0.25f),
                Mathf.RoundToInt(position.z * 0.25f));
            int n = CookoffPolicy.FollowUps(hash);
            for (int g = 1; g <= n && scheduledCookoffs.Count < CookoffPolicy.MaxScheduled; g++)
            {
                scheduledCookoffs.Add(new ScheduledCookoff
                {
                    Position = position,
                    InstanceId = instanceId,
                    Generation = g,
                    DueAt = CookoffPolicy.DueAt(born, hash, g)
                });
            }
        }

        private IEnumerator RebuildIndexDelayed()
        {
            yield return null;
            yield return null;
            if (Fire != null) yield return ForestIndex.EnsureShared(Fire.ForestCellSize);
        }

        private void Update()
        {
            int budget = 8;
            while (budget-- > 0 && impacts.Count > 0) ProcessImpact(impacts.Dequeue());

            if (vehicleExplosions.Count > 0) ProcessVehicleExplosion(vehicleExplosions.Dequeue());
            else DrainScheduledCookoff();

            if (Time.unscaledTime < nextTick) return;
            nextTick = Time.unscaledTime + 0.25f;
            spreadBudget = MaximumSpreadProbesPerTick;
            UpdateFires();
        }

        internal ForestIndex Forest => forestIndex;
        internal int ActiveForestSites { get { int n = 0; for (int i = 0; i < fires.Count; i++) if (fires[i].Forest) n++; return n; } }

        private void ProcessImpact(ImpactEvent impact)
        {
            Vector3 local = impact.Position.ToLocalPosition();
            if (local.y < Datum.LocalSeaY + 0.5f) return;

            long cell = Deterministic.CellKey(impact.Position.x, impact.Position.z, 24f);
            float now = Time.timeSinceLevelLoad;
            if (cellCooldowns.TryGetValue(cell, out float retryAt) && now < retryAt) return;

            BuildingFootprint.FindBuildings(local, colliderBuffer, out Building networkBuilding, out MapBuilding mapBuilding);
            bool eligible = mapBuilding != null || networkBuilding != null || forestIndex.Contains(impact.Position);
            if (!eligible) return;

            float chance = impact.Explosive
                ? Fire.ExplosiveIgnitionChance
                : Fire.BulletIgnitionChance;
            int x = Mathf.RoundToInt(impact.Position.x * 0.25f);
            int y = Mathf.RoundToInt(impact.Position.y * 0.25f);
            int z = Mathf.RoundToInt(impact.Position.z * 0.25f);
            uint hash = Deterministic.Hash(x, y, z,
                impact.Salt ^ (impact.Explosive ? 0x51f15e : 0x18b7) ^ impactSequence++);
            if (Deterministic.UnitFloat(hash) >= chance) return;

            bool forest = mapBuilding == null && networkBuilding == null;
            GlobalPosition anchor;
            if (forest)
            {
                if (!TrySnapForestFireToGround(impact.Position, ImpactGroundSnapDrop, out anchor)) return;
            }
            else
            {
                anchor = SnapBuildingFireToRoof(impact.Position, networkBuilding, mapBuilding);
            }
            PruneCellCooldowns(now);
            cellCooldowns[cell] = now + Fire.FireCellCooldown;
            Ignite(anchor, now, forest,
                0, true, networkBuilding, mapBuilding);
        }

        private void DrainScheduledCookoff()
        {
            float now = Time.timeSinceLevelLoad;
            int pick = -1;
            for (int i = 0; i < scheduledCookoffs.Count; i++)
            {
                if (scheduledCookoffs[i].DueAt > now) continue;
                pick = i;
                break;
            }
            if (pick < 0) return;
            ScheduledCookoff due = scheduledCookoffs[pick];
            scheduledCookoffs.RemoveAt(pick);
            ProcessVehicleExplosion(new VehicleExplosionEvent
            {
                Position = due.Position,
                InstanceId = due.InstanceId,
                Generation = due.Generation
            });
        }

        private void ProcessVehicleExplosion(VehicleExplosionEvent explosion)
        {
            Vector3 local = explosion.Position.ToLocalPosition();
            if (local.y < Datum.LocalSeaY + 0.5f) return;

            const float radius = 78f;
            int count = Physics.OverlapSphereNonAlloc(local, radius, colliderBuffer, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
            Building nearestNetwork = null;
            MapBuilding nearestMap = null;
            float nearestSq = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                Collider collider = colliderBuffer[i];
                if (collider == null) continue;
                Building network = collider.GetComponentInParent<Building>();
                if (network != null && !network.disabled)
                {
                    BuildingDefinition definition = network.definition as BuildingDefinition;
                    if (definition != null && definition.buildingType == BuildingType.CIV)
                    {
                        float d = (ClosestBuildingPoint(collider, local) - local).sqrMagnitude;
                        if (d < nearestSq) { nearestSq = d; nearestNetwork = network; nearestMap = null; }
                        continue;
                    }
                }
                MapBuilding map = collider.GetComponentInParent<MapBuilding>();
                if (map != null)
                {
                    float d = (ClosestBuildingPoint(collider, local) - local).sqrMagnitude;
                    if (d < nearestSq) { nearestSq = d; nearestMap = map; nearestNetwork = null; }
                }
            }
            bool forest = false;
            GlobalPosition forestAnchor = explosion.Position;
            if (nearestNetwork == null && nearestMap == null)
            {
                uint forestSeed = Deterministic.Hash(
                    Mathf.RoundToInt(explosion.Position.x * 0.25f),
                    Mathf.RoundToInt(explosion.Position.z * 0.25f),
                    explosion.InstanceId, 0x4f7a2c11);
                if (forestIndex.Contains(explosion.Position)) forestAnchor = explosion.Position;
                else
                {
                    float startAngle = Deterministic.UnitFloat(forestSeed) * Mathf.PI * 2f;
                    for (int probe = 0; probe < 8; probe++)
                    {
                        float angle = startAngle + probe * (Mathf.PI * 2f / 8f);
                        float distance = probe < 4 ? 28f : 52f;
                        GlobalPosition candidate = explosion.Position +
                            new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * distance;
                        if (!forestIndex.Contains(candidate)) continue;
                        forestAnchor = candidate;
                        break;
                    }
                }
                forest = forestIndex.Contains(forestAnchor);
                if (!forest) return;
            }

            long cell = Deterministic.CellKey(explosion.Position.x, explosion.Position.z, 24f);
            float now = Time.timeSinceLevelLoad;
            bool followUp = explosion.Generation > 0;
            if (!followUp && cellCooldowns.TryGetValue(cell, out float retryAt) && now < retryAt) return;
            uint hash = Deterministic.Hash(
                Mathf.RoundToInt(explosion.Position.x * 0.25f),
                Mathf.RoundToInt(explosion.Position.z * 0.25f),
                explosion.InstanceId, 0x6f2e9a31);
            if (!followUp && Deterministic.UnitFloat(hash) >= Fire.VehicleExplosionIgnitionChance) return;

            GlobalPosition anchor;
            if (forest)
            {
                if (!TrySnapForestFireToGround(forestAnchor, ImpactGroundSnapDrop, out anchor)) return;
            }
            else
            {
                anchor = SnapBuildingFireToRoof(explosion.Position, nearestNetwork, nearestMap);
            }
            PruneCellCooldowns(now);
            cellCooldowns[cell] = now + Fire.FireCellCooldown;
            Ignite(anchor, now, forest, 0, true, nearestNetwork, nearestMap);
            if (Diagnostics != null && Diagnostics.VerboseLogging.Value)
                Plugin.Logger.LogInfo(forest
                    ? $"Vehicle destruction ignited nearby forest at {anchor}."
                    : $"Vehicle destruction ignited nearby building at {anchor}.");
        }

        private static Vector3 ClosestBuildingPoint(Collider collider, Vector3 position) =>

            collider is BoxCollider || collider is SphereCollider || collider is CapsuleCollider ||
            (collider is MeshCollider mesh && mesh.convex)
                ? collider.ClosestPoint(position) : collider.bounds.ClosestPoint(position);

        private void Ignite(GlobalPosition position, float now, bool forest, int generation = 0,
            bool mergeExisting = true, Building burningBuilding = null, MapBuilding burningMapBuilding = null)
        {
            long forestKey = 0;
            if (forest)
            {
                forestKey = FireFrontCell.Locate(position.x, position.z);
                FireFrontCell.Point seed = FireFrontCell.Seed((int)(forestKey >> 32), (int)forestKey);
                var candidate = new GlobalPosition(seed.X, position.y, seed.Z);
                if (!forestIndex.Contains(candidate) ||
                    !TrySnapForestFireToGround(candidate, ImpactGroundSnapDrop + FireFrontCell.Spacing, out position)) return;
            }
            if (mergeExisting || forest)
            {
                float mergeRadius = Fire.FireMergeRadius;
                float mergeSq = mergeRadius * mergeRadius;
                for (int i = 0; i < fires.Count; i++)
                {
                    if (fires[i].Forest != forest) continue;

                    if (burningBuilding != null && fires[i].BurningBuilding != null &&
                        fires[i].BurningBuilding != burningBuilding) continue;
                    if (burningMapBuilding != null && fires[i].BurningMapBuilding != null &&
                        fires[i].BurningMapBuilding != burningMapBuilding) continue;
                    if (forest ? fires[i].Cell?.Key == forestKey : (fires[i].Position - position).sqrMagnitude <= mergeSq)
                    {
                        fires[i].Expires = Mathf.Max(fires[i].Expires, now + Fire.FireLifetime * 0.65f);
                        if (forest)
                        {
                            forestCooldowns[forestKey] = fires[i].Expires + Fire.FireLifetime;
                            if (Diagnostics != null && Diagnostics.VerboseLogging.Value)
                                Plugin.Logger.LogInfo($"Merged forest ignition into fire front at {fires[i].Position}; " +
                                    $"cell={forestKey}.");
                        }
                        Announce(fires[i].Position, fires[i].Expires - now, forest);
                        if (burningBuilding != null) fires[i].BurningBuilding = burningBuilding;
                        if (burningMapBuilding != null)
                            fires[i].BurningMapBuilding = burningMapBuilding;
                        if (burningBuilding != null || burningMapBuilding != null) fires[i].Forest = false;
                        return;
                    }
                }
            }
            if (fires.Count >= Fire.MaxActiveFires) return;
            if (forest && forestCooldowns.TryGetValue(forestKey, out float burnedUntil) && now < burnedUntil) return;
            if (forest && forestCooldowns.Count >= MaximumForestHistory)
            {
                expiredCooldownCells.Clear();
                foreach (var entry in forestCooldowns) if (entry.Value <= now) expiredCooldownCells.Add(entry.Key);
                for (int i = 0; i < expiredCooldownCells.Count; i++) forestCooldowns.Remove(expiredCooldownCells[i]);
                if (forestCooldowns.Count >= MaximumForestHistory) return;
            }

            uint spreadSeed = Deterministic.Hash(
                Mathf.RoundToInt(position.x), Mathf.RoundToInt(position.z), generation, 0x2f6e2b1);
            float spreadJitter = 0.82f + Deterministic.UnitFloat(spreadSeed) * 0.36f;

            var site = new FireSite
            {
                Position = position,
                Expires = now + Fire.FireLifetime,
                NextSpread = now + Fire.FireSpreadInterval * spreadJitter,
                Generation = generation,
                SpreadAttempts = 0,
                Forest = forest,
                BurningBuilding = burningBuilding,
                BurningMapBuilding = burningMapBuilding
            };

            if (!forest && (site.BurningBuilding == null || site.BurningMapBuilding == null))
            {
                Vector3 local = position.ToLocalPosition();
                BuildingFootprint.FindBuildings(local, colliderBuffer, out Building nearbyBuilding, out MapBuilding nearbyMapBuilding);
                if (site.BurningBuilding == null) site.BurningBuilding = nearbyBuilding;
                if (site.BurningMapBuilding == null) site.BurningMapBuilding = nearbyMapBuilding;
            }
            fires.Add(site);
            if (forest)
            {
                site.Cell = FireFrontCell.FromKey(FireFrontCell.Locate(position.x, position.z));
                forestCooldowns[forestKey] = site.Expires + Fire.FireLifetime;
            }
            Announce(position, Fire.FireLifetime, forest);
            if (Diagnostics != null && Diagnostics.VerboseLogging.Value) Plugin.Logger.LogInfo("Ignited fire at " + position);
        }

        private void Announce(GlobalPosition position, float remainingLifetime, bool forest)
        {
            ModNet.BroadcastFire(position, remainingLifetime, forest, 1f);
            if (ModuleServices.TryGet(out IFireVisuals visuals))
                visuals.ShowFire(position, remainingLifetime, Fire.FireLifetime, forest, 1f);
        }

        internal void SendSnapshot(Mirage.INetworkPlayer player)
        {
            if (!GameAccess.IsServer() || player == null) return;
            float now = Time.timeSinceLevelLoad;
            for (int i = 0; i < fires.Count; i++)
                ModNet.SendFire(player, fires[i].Position, Mathf.Max(0f, fires[i].Expires - now),
                    fires[i].Forest, 1f);
        }

        private void UpdateFires()
        {
            if (fires.Count == 0) return;
            float now = Time.timeSinceLevelLoad;
            for (int i = fires.Count - 1; i >= 0; i--)
            {
                if (now < fires[i].Expires) continue;
                DemolishBurnedBuilding(fires[i]);
                fires.RemoveAt(i);
            }

            int count = fires.Count;
            if (count > 0)
            {
                Vector3 wind = NetworkSceneSingleton<LevelInfo>.i != null
                    ? NetworkSceneSingleton<LevelInfo>.i.GetWind()
                    : Vector3.zero;
                int start = spreadCursor % count, processed = 0;
                for (; processed < count && spreadBudget > 0; processed++)
                    TrySpread(fires[(start + processed) % count], now, wind);
                spreadCursor = (start + Mathf.Max(1, processed)) % count;
            }
        }

        private void TrySpread(FireSite source, float now, Vector3 wind)
        {
            if (source.Cell == null || !Fire.FireSpreadEnabled || !GameAccess.IsServer() ||
                fires.Count >= Fire.MaxActiveFires || source.Generation >= Fire.FireSpreadGenerations ||
                source.SpreadAttempts >= 3 || now < source.NextSpread || spreadBudget <= 0) return;

            for (int option = 0; option < source.Cell.Count && spreadBudget > 0; option++)
            {
                int best = -1; float score = float.MinValue;
                for (int edge = 0; edge < source.Cell.Count; edge++)
                {
                    if ((source.TriedEdges & (1 << edge)) != 0) continue;
                    float value = source.Cell.EdgeScore(edge, wind.x, wind.z, source.SpreadAttempts);
                    if (value > score) { best = edge; score = value; }
                }
                if (best < 0) { source.NextSpread = float.MaxValue; return; }
                long key = source.Cell.Neighbours[best];
                if (forestCooldowns.TryGetValue(key, out float burnedUntil) && now < burnedUntil)
                {
                    source.TriedEdges |= 1 << best;
                    continue;
                }
                spreadBudget--;

                if (!ForestSpreadPolicy.HasCrossingFuel(forestIndex, source.Cell, best))
                {
                    source.TriedEdges |= 1 << best;
                    continue;
                }
                FireFrontCell.Point seed = FireFrontCell.Seed((int)(key >> 32), (int)key);
                var candidate = new GlobalPosition(seed.X, source.Position.y, seed.Z);
                if (!TrySnapForestFireToGround(candidate, FireFrontCell.Spacing * 1.5f, out GlobalPosition grounded))
                {
                    source.NextSpread = now + Fire.FireSpreadInterval;
                    return;
                }
                float slope = (grounded.y - source.Position.y) / FireFrontCell.Spacing;
                if (Mathf.Abs(slope) > 1.2f)
                {
                    source.TriedEdges |= 1 << best;
                    continue;
                }
                int before = fires.Count;
                Ignite(grounded, now, true, source.Generation + 1, false);
                if (fires.Count == before)
                {
                    source.NextSpread = now + Fire.FireSpreadInterval;
                    return;
                }
                source.TriedEdges |= 1 << best;
                source.SpreadAttempts++;
                float uphill = Mathf.Clamp(slope, -0.6f, 0.6f);
                source.NextSpread = now + Fire.FireSpreadInterval * Mathf.Clamp(1f - score * 0.22f - uphill * 0.3f, 0.55f, 1.5f);
                return;
            }

            if (spreadBudget > 0) source.NextSpread = now + Fire.FireSpreadInterval;
        }

        private void PruneCellCooldowns(float now)
        {
            if (cellCooldowns.Count < 256) return;
            expiredCooldownCells.Clear();
            foreach (KeyValuePair<long, float> entry in cellCooldowns)
                if (entry.Value <= now) expiredCooldownCells.Add(entry.Key);
            for (int i = 0; i < expiredCooldownCells.Count; i++)
                cellCooldowns.Remove(expiredCooldownCells[i]);
        }

        private const float ImpactGroundSnapDrop = 30f;

        private static bool TrySnapForestFireToGround(
            GlobalPosition position, float maxDrop, out GlobalPosition grounded)
        {
            grounded = position;
            Vector3 local = position.ToLocalPosition();

            if (!TerrainProbeCache.TryProbe(position, out GlobalPosition point, out _))
                return false;
            if (!FireGroundSnapPolicy.CanAnchor(
                    point.ToLocalPosition().y, local.y, Datum.LocalSeaY, maxDrop)) return false;
            grounded = point + Vector3.up * 0.2f;
            return true;
        }

        private GlobalPosition SnapBuildingFireToRoof(
            GlobalPosition position, Building networkBuilding, MapBuilding mapBuilding)
        {
            GameObject shell = BuildingFootprint.Shell(networkBuilding, mapBuilding);
            if (shell == null) return position;

            Bounds bounds;
            if (!BuildingFootprint.TryVisibleBounds(shell, out bounds)) return position;

            Vector3 local = position.ToLocalPosition();
            float insetX = Mathf.Min(3f, bounds.extents.x * 0.28f);
            float insetZ = Mathf.Min(3f, bounds.extents.z * 0.28f);
            local.x = Mathf.Clamp(local.x, bounds.min.x + insetX, bounds.max.x - insetX);
            local.z = Mathf.Clamp(local.z, bounds.min.z + insetZ, bounds.max.z - insetZ);

            float roofY = float.NegativeInfinity;
            Vector3 origin = new Vector3(local.x, bounds.max.y + 8f, local.z);
            int hitCount = Physics.RaycastNonAlloc(
                origin, Vector3.down, roofHitBuffer, bounds.size.y + 24f,
                PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hitCount; i++)
            {
                Collider collider = roofHitBuffer[i].collider;
                if (collider == null) continue;
                Transform hitTransform = collider.transform;
                if (hitTransform != shell.transform && !hitTransform.IsChildOf(shell.transform)) continue;
                if (roofHitBuffer[i].point.y > roofY) roofY = roofHitBuffer[i].point.y;
            }
            // For multi-house MapBuilding blocks, the hit point might sit in an empty yard; keep hit y if no building collider sits there.
            if (float.IsNegativeInfinity(roofY)) return position;
            local.y = roofY + 0.06f;
            return local.ToGlobalPosition();
        }

        private void DemolishBurnedBuilding(FireSite site)
        {
            if (Fire == null || !Fire.DemolishUnoccupiedBuildings.Value || !GameAccess.IsServer()) return;

            Vector2 ruinExtents = BuildingFootprint.HalfExtents(
                site.BurningBuilding, site.BurningMapBuilding);
            GlobalPosition ruinAnchor = GetRuinAnchor(
                site.Position, site.BurningBuilding, site.BurningMapBuilding);
            bool demolishedNetwork = false;

            Building building = site.BurningBuilding;
            if (building != null && !building.disabled)
            {
                if (building.NetworkHQ != null)
                {
                    if (Diagnostics != null && Diagnostics.VerboseLogging.Value)
                        Plugin.Logger.LogInfo("Fire burned out in occupied building; preserving " + building.unitName + ".");
                }
                else
                {
                    building.Networkdisabled = true;
                    demolishedNetwork = true;
                    if (Diagnostics != null && Diagnostics.VerboseLogging.Value)
                        Plugin.Logger.LogInfo("Fire burned out; demolished unoccupied building " + building.unitName + ".");
                }
            }

            MapBuilding mapBuilding = site.BurningMapBuilding;
            bool occupied = mapBuilding != null && mapBuilding.gameObject &&
                services != null &&
                services.TryGet(out IBuildingOccupancy occupancy) &&
                occupancy.IsOccupied(mapBuilding.gameObject);
            if (mapBuilding != null && mapBuilding.gameObject && !occupied)
            {
                // HostBuildingDestructPatch records MapBuilding ruins on Destruct(); avoid double-recording here.
                mapBuilding.TakeDamage(0f, 0f, 0f, 0f, 100000f, PersistentID.None);
                if (Diagnostics != null && Diagnostics.VerboseLogging.Value)
                    Plugin.Logger.LogInfo("Fire burned out; demolished unoccupied map building " + mapBuilding.name + ".");
            }

            if (demolishedNetwork && RuinLedger.Instance != null)
                RuinLedger.Instance.Record(ruinAnchor, ruinExtents, true);
        }

        private static GlobalPosition GetRuinAnchor(
            GlobalPosition fallback, Building networkBuilding, MapBuilding mapBuilding)
        {
            if (!BuildingFootprint.TryVisibleBounds(BuildingFootprint.Shell(networkBuilding, mapBuilding), out Bounds bounds))
                return fallback;
            Vector3 local = fallback.ToLocalPosition();
            local.x = Mathf.Clamp(local.x, bounds.min.x, bounds.max.x);
            local.z = Mathf.Clamp(local.z, bounds.min.z, bounds.max.z);
            local.y = bounds.min.y + 0.5f;
            return local.ToGlobalPosition();
        }
    }
}
