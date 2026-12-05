using System.Collections;
using System.Collections.Generic;
using NuclearOption.Effects;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Effects.Buildings;

namespace BoscaliSummer.Features.Effects.Fire
{
    internal sealed class FireVisualsManager : MonoBehaviour, ISceneService, IFireVisuals, IClientEffect
    {
        private struct ScorchMark
        {
            public GlobalPosition Position;
            public float MarkRadius;
            public float TreeClearBlastRadius;
            public float ScarDiameter;
            public FireFrontCell Cell;
            public float Born, Life;
        }

        private sealed class FireSite
        {
            public GlobalPosition Position;
            public float Born;
            public float Expires;
            public float FullLifetime;
            public float NextSmoke;
            public bool Forest;
            public float ClusterScale;
            public Building BurningBuilding;
            public MapBuilding BurningMapBuilding;
            public FireVisualPool.Visual Visual;
            public FuelDepotSmokePool.Visual BuildingSmoke;
            public FireFrontCell Cell;
            public int JoinedEdges;
            public bool TreesCleared;
            public bool SmokeOwner = true;
            public GlobalPosition SmokePosition;
            public Vector2 SmokeExtents;
        }

        private struct PendingCellClear
        {
            public GlobalPosition Center;
            public float Radius;
            public int TreeCount;
        }

        private const int MaximumFireSites = 32;
        private const int MaximumScorchQueue = 128;
        private const float ForestCellSize = 32f;
        private const int MaximumPendingCellClears = 64;
        private const float CellTreeClearRadius = 17.5f;

        private readonly Queue<ScorchMark> scorches = new Queue<ScorchMark>(MaximumScorchQueue);
        private readonly List<FireSite> fires = new List<FireSite>(32);
        private readonly Collider[] colliderBuffer = new Collider[32];
        private ForestIndex forestIndex => ForestIndex.Shared;
        private readonly FireVisualPool visualPool = new FireVisualPool();
        private float nextVisualWarm;
        private readonly FuelDepotSmokePool fuelDepotSmokePool = new FuelDepotSmokePool(32);
        private readonly BurnScarPool burnScars = new BurnScarPool();
        private Coroutine indexRoutine;
        private CommandBuffer burnMarkCommands;
        private float nextTick;
        private bool topologyDirty;
        private readonly int[] componentRoots = new int[MaximumFireSites];
        private readonly Dictionary<long, int> activeForestCells = new Dictionary<long, int>(MaximumFireSites);
        private readonly Queue<PendingCellClear> pendingTreeClears = new Queue<PendingCellClear>(64);
        private readonly float[] clumpBuffer = new float[3 * 48];
        private readonly FireVisualPool.Visual[] litVisuals = new FireVisualPool.Visual[3];
        private int clearedClumps;

        public string EffectId => "fire";

        public void DescribeFx(IDictionary<string, object> state)
        {
            state["fireVisualSites"] = fires.Count;
            state["clearedClumps"] = clearedClumps;
        }

        public void ReleaseFx()
        {
            for (int i = 0; i < fires.Count; i++)
            {
                visualPool.Release(fires[i].Visual);
                fuelDepotSmokePool.Release(fires[i].BuildingSmoke);
            }
            fires.Clear();
            System.Array.Clear(litVisuals, 0, litVisuals.Length);
            visualPool.Clear();
            fuelDepotSmokePool.Clear();
            burnScars.Clear();
            if (burnMarkCommands != null)
            {
                burnMarkCommands.Dispose();
                burnMarkCommands = null;
            }
        }

        private void OnDestroy() => ReleaseFx();

        public void ResetForScene()
        {
            ReleaseFx();
            scorches.Clear();
            activeForestCells.Clear();
            topologyDirty = false;
            pendingTreeClears.Clear();
            TerrainProbeCache.Clear();
            if (indexRoutine != null) StopCoroutine(indexRoutine);
            indexRoutine = StartCoroutine(RebuildIndexDelayed());
        }

        private IEnumerator RebuildIndexDelayed()
        {
            yield return null;
            yield return null;
            yield return ForestIndex.EnsureShared(ForestCellSize);
        }

        public void ShowFire(GlobalPosition position, float remainingLifetime, float fullLifetime, bool forest, float clusterScale)
        {
            if (remainingLifetime <= 0f || fullLifetime <= 0f) return;
            float now = Time.timeSinceLevelLoad;
            for (int i = 0; i < fires.Count; i++)
            {
                if (fires[i].Forest != forest || (forest
                    ? fires[i].Cell?.Key != FireFrontCell.Locate(position.x, position.z)
                    : (fires[i].Position - position).sqrMagnitude >= 16f)) continue;
                fires[i].Expires = Mathf.Max(fires[i].Expires, now + remainingLifetime);
                fires[i].ClusterScale = Mathf.Max(fires[i].ClusterScale, clusterScale);
                fires[i].Visual?.SetClusterScale(fires[i].ClusterScale);
                fires[i].BuildingSmoke?.SetForestClusterScale(fires[i].ClusterScale);
                return;
            }

            if (fires.Count >= MaximumFireSites) return;
            var site = new FireSite
            {
                Position = position,
                Born = now - Mathf.Clamp(fullLifetime - remainingLifetime, 0f, fullLifetime),
                Expires = now + Mathf.Min(remainingLifetime, fullLifetime),
                FullLifetime = fullLifetime,
                NextSmoke = now,
                Forest = forest,
                ClusterScale = Mathf.Clamp(clusterScale, 1f, 3f),
                Visual = GameManager.IsHeadless ? null : visualPool.Acquire(position, forest)
            };
            site.Visual?.SetClusterScale(site.ClusterScale);
            fires.Add(site);
            if (forest) { SetupForestCell(site); QueueForestScorch(site); }
            else QueueScorch(position, 1f);
        }

        public void ShowRuin(GlobalPosition at, Vector2 halfExtents, float ageSeconds)
        {
            if (BuildingDamage.Active != null) BuildingDamage.Active.AddRuin(at, halfExtents, ageSeconds, true);
        }

        private void Update()
        {
            if (!GameManager.IsHeadless && Datum.origin != null && Time.unscaledTime >= nextVisualWarm)
            {
                nextVisualWarm = Time.unscaledTime + 1f;
                if (!visualPool.Warm(2)) fuelDepotSmokePool.Warm();
            }

            int scorchBudget = scorches.Count > 8 ? 2 : 1;
            bool burnMarks = false;
            while (scorchBudget-- > 0 && scorches.Count > 0)
            {
                ScorchMark scorch = scorches.Dequeue();
                burnMarks |= QueueBurnMark(scorch);

                if (scorch.Cell != null) burnScars.StampForest(scorch.Position, scorch.Cell,
                    scorch.Born + Time.time - Time.timeSinceLevelLoad, scorch.Life, true);
                else if (scorch.ScarDiameter > 0f)
                    burnScars.Stamp(scorch.Position, scorch.ScarDiameter);
            }
            if (burnMarks) FlushBurnMarks();
            if (pendingTreeClears.Count > 0) FlushTreeClears();

            for (int i = 0; i < litVisuals.Length; i++)
                if (litVisuals[i] != null && litVisuals[i].Active && !litVisuals[i].Sleeping) litVisuals[i].SetLight(true);

            if (Time.unscaledTime >= nextTick)
            {
                nextTick = Time.unscaledTime + 0.25f;
                UpdateFires();
            }
            burnScars.FlushDirtyChunks();
        }

        private bool QueueBurnMark(ScorchMark scorch)
        {
            BlastManager blast = SceneSingleton<BlastManager>.i;
            if (GameManager.IsHeadless || blast == null || blast.Texture == null || scorch.MarkRadius <= 0f) return false;
            float radius = Mathf.Max(scorch.MarkRadius, blast.worldSizeToResolution * 0.5f);
            if (burnMarkCommands == null)
                burnMarkCommands = new CommandBuffer { name = "BoscaliSummer.BurnMark" };
            blast.DrawBlast(burnMarkCommands, new BlastManager.DetailBlast(scorch.Position, radius));
            if (scorch.TreeClearBlastRadius > 0f)
                blast.AddBlast(scorch.Position, scorch.TreeClearBlastRadius);
            return true;
        }

        private void QueueCellTreeClear(FireSite site)
        {
            if (GameManager.IsHeadless || site.Cell == null || pendingTreeClears.Count >= MaximumPendingCellClears) return;
            long key = site.Cell.Key;
            int n = forestIndex.CopyNear(site.Position.x, site.Position.z, FireFrontCell.Spacing * 1.15f, clumpBuffer);
            burnScars.AddBurntSnags(key, clumpBuffer, n);

            int cellTrees = 0;
            float clearSq = CellTreeClearRadius * CellTreeClearRadius;
            for (int i = 0; i < n; i++)
            {
                float dx = clumpBuffer[i * 3] - site.Position.x;
                float dz = clumpBuffer[i * 3 + 2] - site.Position.z;
                if (dx * dx + dz * dz <= clearSq) cellTrees++;
            }
            if (cellTrees == 0 && n == 0) return;
            pendingTreeClears.Enqueue(new PendingCellClear
            {
                Center = site.Position,
                Radius = CellTreeClearRadius,
                TreeCount = Mathf.Max(1, cellTrees)
            });
        }

        private void FlushTreeClears()
        {
            if (pendingTreeClears.Count == 0) return;
            PendingCellClear clear = pendingTreeClears.Dequeue();
            BlastManager blast = SceneSingleton<BlastManager>.i;
            if (blast != null)
            {
                float radius = BurnScarTopology.SafeTreeClearRadius(
                    clear.Radius, blast.worldSizeToResolution, blast.radiusMultiplier);
                if (radius > 0f) blast.AddBlast(clear.Center, radius);
                clearedClumps += clear.TreeCount;
            }
        }

        private void FlushBurnMarks()
        {
            if (burnMarkCommands == null) return;
            Graphics.ExecuteCommandBuffer(burnMarkCommands);
            burnMarkCommands.Clear();
        }

        private void SetupForestCell(FireSite site)
        {
            site.Cell = FireFrontCell.FromKey(FireFrontCell.Locate(site.Position.x, site.Position.z));
            TerrainProbeCache.TryProbe(site.Position, out _, out Vector3 normal);
            site.Visual?.SetForestCell(site.Cell, normal);
            site.SmokePosition = site.Position;
            site.SmokeExtents = 0.5f * FireFrontCell.Spacing * Vector2.one;
            topologyDirty = true;
        }

        private void UpdateFires()
        {
            Camera camera = null;
            if (!GameManager.IsHeadless)
            {
                CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
                if (cameras != null) camera = cameras.mainCamera;
                if (camera == null) camera = Camera.main;
            }
            burnScars.UpdateCulling(camera);
            if (fires.Count == 0) return;
            if (topologyDirty) RefreshForestTopology();
            float now = Time.timeSinceLevelLoad;
            Vector3 wind = NetworkSceneSingleton<LevelInfo>.i != null
                ? NetworkSceneSingleton<LevelInfo>.i.GetWind()
                : Vector3.zero;
            Vector3 camPos = camera != null ? camera.transform.position : Vector3.zero;
            FireVisualPool.Visual nearestA = null, nearestB = null, nearestC = null;
            float distA = float.MaxValue, distB = float.MaxValue, distC = float.MaxValue;
            int smokeAcquireBudget = 1;

            const float FireCullDistanceSq = 12500f * 12500f;
            const float FireWakeDistanceSq = 11500f * 11500f;
            const float FlameCullDistanceSq = 5500f * 5500f;
            const float FlameWakeDistanceSq = 4800f * 4800f;
            const float LightDistanceSq = 1200f * 1200f;

            for (int i = fires.Count - 1; i >= 0; i--)
            {
                FireSite site = fires[i];
                if (now >= site.Expires)
                {
                    if (site.Forest && !site.TreesCleared) QueueCellTreeClear(site);
                    visualPool.Release(site.Visual);
                    fuelDepotSmokePool.Release(site.BuildingSmoke);
                    fires.RemoveAt(i);
                    topologyDirty = true;
                    continue;
                }

                if (site.Forest && !site.TreesCleared && site.Expires - now <= site.FullLifetime * 0.27f)
                {
                    site.TreesCleared = true;
                    QueueCellTreeClear(site);
                }

                float distToCamSq = camera != null
                    ? (camPos - site.Position.ToLocalPosition()).sqrMagnitude
                    : 0f;

                bool flameSleep = camera != null && distToCamSq >
                    (site.Visual?.Sleeping == true ? FlameWakeDistanceSq : FlameCullDistanceSq);
                bool shouldSleep = camera != null && distToCamSq >
                    (site.BuildingSmoke?.Sleeping == true ? FireWakeDistanceSq : FireCullDistanceSq);

                site.Visual?.SetSleeping(flameSleep);
                site.BuildingSmoke?.SetSleeping(shouldSleep);

                float distMeters = (!flameSleep || !shouldSleep) && camera != null
                    ? Mathf.Sqrt(distToCamSq)
                    : 0f;

                if (!flameSleep && site.Visual != null)
                {
                    site.Visual.SetPosition(site.Position);
                    site.Visual.SetClusterScale(site.ClusterScale);
                    site.Visual.CameraDistance = distMeters;
                    site.Visual.LodScale = Mathf.Lerp(1f, 0.28f, Mathf.InverseLerp(500f, 4500f, distMeters));
                    site.Visual.SetPhase(
                        Mathf.Max(0f, now - site.Born),
                        Mathf.Clamp01((site.Expires - now) / site.FullLifetime),
                        wind);
                }
                if (!shouldSleep)
                {
                    if (site.BuildingSmoke != null)
                    {
                        site.BuildingSmoke.SetPosition(site.Forest ? site.SmokePosition : site.Position);
                        site.BuildingSmoke.SetForestClusterScale(site.ClusterScale);
                        site.BuildingSmoke.CameraDistance = distMeters;
                        site.BuildingSmoke.SetPhase(
                            Mathf.Max(0f, now - site.Born),
                            Mathf.Clamp01((site.Expires - now) / site.FullLifetime),
                            wind);
                    }
                }
                if (site.SmokeOwner && now >= site.NextSmoke)
                {
                    if (!site.Forest && site.BurningBuilding == null && site.BurningMapBuilding == null)
                    {
                        Vector3 local = site.Position.ToLocalPosition();
                        BuildingFootprint.FindBuildings(local, colliderBuffer, out site.BurningBuilding, out site.BurningMapBuilding);
                    }
                    bool buildingFire = site.BurningBuilding != null || site.BurningMapBuilding != null;
                    if (site.BuildingSmoke == null && !GameManager.IsHeadless && smokeAcquireBudget > 0 && !shouldSleep)
                    {
                        Vector2 halfExtents = buildingFire
                            ? BuildingFootprint.HalfExtents(site.BurningBuilding, site.BurningMapBuilding)
                            : site.SmokeExtents;
                        site.BuildingSmoke = fuelDepotSmokePool.Acquire(
                            site.Forest ? site.SmokePosition : site.Position, halfExtents,
                            site.Forest
                                ? FuelDepotSmokePool.SmokeProfile.Forest
                                : FuelDepotSmokePool.SmokeProfile.Building);
                        if (site.BuildingSmoke != null) smokeAcquireBudget--;
                        if (buildingFire && site.BuildingSmoke != null)
                            BoscaliSummer.Core.Fx.ParticleFx.Spawn("fx-fuel-fireball", site.Position.ToLocalPosition(), Quaternion.identity, Mathf.Clamp(halfExtents.magnitude / 30f, 0.5f, 2.5f));
                        site.BuildingSmoke?.SetForestClusterScale(site.ClusterScale);
                    }
                    site.NextSmoke = site.BuildingSmoke == null ? now + 2.4f : float.MaxValue;
                }
                if (camera == null || site.Visual == null || flameSleep || distToCamSq >= LightDistanceSq || !site.Visual.HasExposedEdges) continue;
                float d = distToCamSq;
                if (d < distA)
                {
                    distC = distB; nearestC = nearestB;
                    distB = distA; nearestB = nearestA;
                    distA = d; nearestA = site.Visual;
                }
                else if (d < distB)
                {
                    distC = distB; nearestC = nearestB;
                    distB = d; nearestB = site.Visual;
                }
                else if (d < distC) { distC = d; nearestC = site.Visual; }
            }

            litVisuals[0] = nearestA; litVisuals[1] = nearestB; litVisuals[2] = nearestC;
            for (int i = 0; i < fires.Count; i++)
            {
                FireVisualPool.Visual visual = fires[i].Visual;
                visual?.SetLight(visual == litVisuals[0] || visual == litVisuals[1] || visual == litVisuals[2]);
            }
            if (topologyDirty) RefreshForestTopology();
        }

        private void RefreshForestTopology()
        {
            topologyDirty = false;
            activeForestCells.Clear();
            for (int i = 0; i < fires.Count; i++)
            {
                componentRoots[i] = i;
                if (fires[i].Cell != null) activeForestCells[fires[i].Cell.Key] = i;
            }
            for (int i = 0; i < fires.Count; i++)
            {
                FireSite site = fires[i];
                if (site.Cell == null) continue;
                int mask = 0;
                for (int edge = 0; edge < site.Cell.Count; edge++)
                {
                    if (!activeForestCells.TryGetValue(site.Cell.Neighbours[edge], out int j)) continue;
                    mask |= 1 << edge;
                    int a = ComponentRoot(i), b = ComponentRoot(j);
                    if (a != b) componentRoots[Mathf.Max(a, b)] = Mathf.Min(a, b);
                }

                site.JoinedEdges |= mask;
                site.Visual?.SetFrontEdges(site.JoinedEdges);
            }
            for (int i = 0; i < fires.Count; i++)
            {
                FireSite site = fires[i];
                if (site.Cell == null) continue;
                site.SmokeOwner = ComponentRoot(i) == i;
                if (!site.SmokeOwner)
                {
                    fuelDepotSmokePool.Release(site.BuildingSmoke); site.BuildingSmoke = null;
                    continue;
                }
                Vector3 sum = Vector3.zero;
                float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
                int members = 0;
                for (int j = 0; j < fires.Count; j++)
                {
                    if (ComponentRoot(j) != i || fires[j].Cell == null) continue;
                    FireSite member = fires[j]; sum += member.Position.ToLocalPosition(); members++;
                    for (int v = 0; v < member.Cell.Count; v++)
                    {
                        float x = member.Position.x + member.Cell.Vertices[v].X;
                        float z = member.Position.z + member.Cell.Vertices[v].Z;
                        minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x);
                        minZ = Mathf.Min(minZ, z); maxZ = Mathf.Max(maxZ, z);
                    }
                }
                site.SmokePosition = (sum / Mathf.Max(1, members)).ToGlobalPosition();
                site.SmokeExtents = new Vector2((maxX - minX) * 0.5f, (maxZ - minZ) * 0.5f);
                site.ClusterScale = Mathf.Clamp(1f + Mathf.Sqrt(members - 1) * 0.35f, 1f, 3f);
                site.BuildingSmoke?.SetForestClusterScale(site.ClusterScale);
                site.BuildingSmoke?.SetForestFootprint(site.SmokeExtents);
                if (site.BuildingSmoke == null) site.NextSmoke = Time.timeSinceLevelLoad;
            }
        }

        private int ComponentRoot(int index)
        {
            while (componentRoots[index] != index) index = componentRoots[index];
            return index;
        }

        private void QueueScorch(GlobalPosition position, float clusterScale)
        {
            if (scorches.Count >= MaximumScorchQueue) return;
            float scale = Mathf.Clamp(clusterScale, 1f, 3f);
            scorches.Enqueue(new ScorchMark
            {
                Position = position,
                MarkRadius = FireScorchPolicy.BurnMarkRadius(scale),
                TreeClearBlastRadius = FireScorchPolicy.TreeClearBlastRadius(scale),
                ScarDiameter = FireScorchPolicy.ScarDiameter(scale)
            });
        }

        private void QueueForestScorch(FireSite site)
        {
            if (scorches.Count >= MaximumScorchQueue || site.Cell == null) return;

            scorches.Enqueue(new ScorchMark { Position = site.Position, Cell = site.Cell, Born = site.Born, Life = site.Expires - site.Born });
        }
    }
}
