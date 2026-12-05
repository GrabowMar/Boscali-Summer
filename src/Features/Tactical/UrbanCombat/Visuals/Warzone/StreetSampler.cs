using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.UrbanCombat.Runtime;

namespace BoscaliSummer.Features.UrbanCombat.Visuals.Warzone
{
    internal sealed class StreetSampler
    {
        public struct GroundPoint
        {
            public Vector3 Global;
            public bool HasCover;
            public bool NearBuilding;
            public int NestId;
        }

        public sealed class OccupiedBuilding
        {
            public Vector3 CenterGlobal;
            public Vector3 RoofPointGlobal;
            public bool HasRoof;
            public readonly Vector3[] WindowPointsGlobal = new Vector3[6];
            public int WindowCount;
            public float Height;
        }

        public sealed class ZoneSamples
        {
            public int ZoneKey;
            public readonly List<GroundPoint> Ground = new List<GroundPoint>(MaxGroundPoints);
            public readonly Dictionary<int, Vector3> DoorPoints = new Dictionary<int, Vector3>(8);
            public readonly List<OccupiedBuilding> Buildings = new List<OccupiedBuilding>(10);
            public readonly List<Vector3> UrbanFootprintsGlobal = new List<Vector3>(64);

            // Incremental build state.
            public bool Started;
            public bool Complete;
            public int NestIndex;
            public int RingIndex;
            public int AngleIndex;
            public bool BuildingsEnumerated;
            public int BuildingIndex;
            public int BuildingSubStep; // 0 = roof, 1..6 = windows
            public Vector3 AttackDir;
            public int Tier;
            public readonly List<Building> Nests = new List<Building>(8);
            public readonly List<CandidateBuilding> Candidates = new List<CandidateBuilding>(16);
        }

        public struct CandidateBuilding
        {
            public MapBuilding Map;
            public Bounds LocalBounds;
            public uint Hash;
        }

        public const int MaxGroundPoints = 256;
        private const int RaycastsPerFrame = 24;
        private static readonly float[] RingOffsets = { 6f, 14f, 24f, 36f, 52f, 75f };
        private const int AnglesPerRing = 16;

        private readonly Dictionary<int, ZoneSamples> cache = new Dictionary<int, ZoneSamples>(16);
        private readonly List<Vector3> coverScratch = new List<Vector3>(128);
        private readonly List<GameObject> shellScratch = new List<GameObject>(128);
        private readonly List<Renderer> boundsRendererScratch = new List<Renderer>(16);
        private readonly HashSet<int> seenBuildingIds = new HashSet<int>(64);
        private MapBuilding[] fallbackSceneBuildings;

        public void Clear()
        {
            cache.Clear();
            coverScratch.Clear();
            shellScratch.Clear();
            seenBuildingIds.Clear();
            fallbackSceneBuildings = null;
        }

        public ZoneSamples GetOrBegin(int zoneKey, int tier, Vector3 attackDir, List<Building> nests)
        {
            if (!cache.TryGetValue(zoneKey, out ZoneSamples z))
            {
                z = new ZoneSamples
                {
                    ZoneKey = zoneKey,
                    Tier = tier,
                    AttackDir = attackDir.sqrMagnitude > 0.1f ? attackDir.normalized : Vector3.forward
                };
                for (int i = 0; i < nests.Count; i++)
                    if (nests[i] != null) z.Nests.Add(nests[i]);
                z.Started = true;
                cache[zoneKey] = z;
            }
            else if (z.Nests.Count < nests.Count)
            {
                // Pick up newly fortified nests without restarting completed sampling.
                for (int i = 0; i < nests.Count; i++)
                {
                    Building n = nests[i];
                    if (n != null && !z.Nests.Contains(n))
                    {
                        z.Nests.Add(n);
                        z.Complete = false;
                    }
                }
            }
            return z;
        }

        public bool TryGetSamples(int zoneKey, out ZoneSamples samples) =>
            cache.TryGetValue(zoneKey, out samples);

        public void Step(List<int> activeZoneKeys)
        {
            if (activeZoneKeys == null || activeZoneKeys.Count == 0) return;

            coverScratch.Clear();
            WarzoneDressingService.CopyCoverPoints(coverScratch);

            int budget = RaycastsPerFrame;
            for (int zi = 0; zi < activeZoneKeys.Count && budget > 0; zi++)
            {
                if (!cache.TryGetValue(activeZoneKeys[zi], out ZoneSamples z) || z.Complete)
                    continue;
                StepZone(z, ref budget);
            }
            coverScratch.Clear();
        }

        private void StepZone(ZoneSamples z, ref int budget)
        {
            if (!z.BuildingsEnumerated)
            {
                EnumerateBuildings(z);
                z.BuildingsEnumerated = true;
            }

            while (budget > 0 && z.NestIndex < z.Nests.Count && z.Ground.Count < MaxGroundPoints)
            {
                Building nest = z.Nests[z.NestIndex];
                if (nest == null || nest.disabled)
                {
                    z.NestIndex++;
                    z.RingIndex = 0;
                    z.AngleIndex = 0;
                    continue;
                }

                float radius = EstimateRadius(nest.NetworkUniqueName) + RingOffsets[z.RingIndex];
                float angle = z.AngleIndex * (Mathf.PI * 2f / AnglesPerRing);
                Vector3 nestPos = nest.transform.position;
                Vector3 probeXZ = nestPos + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);

                budget--;
                if (Physics.Raycast(new Vector3(probeXZ.x, nestPos.y + 30f, probeXZ.z), Vector3.down,
                    out RaycastHit hit, 90f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
                {
                    if (hit.normal.y > 0.85f &&
                        hit.point.y > Datum.LocalSeaY + 0.5f &&
                        hit.collider != null &&
                        hit.collider.GetComponentInParent<MapBuilding>() == null &&
                        !Physics.CheckSphere(hit.point + Vector3.up * 1.1f, 0.5f,
                            PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
                    {
                        Vector3 global = hit.point.ToGlobalPosition().AsVector3();
                        bool cover = HasNearbyCover(global);
                        int nestId = nest.GetInstanceID();
                        Vector3 nestGlobal = nestPos.ToGlobalPosition().AsVector3();
                        bool nearBld = z.RingIndex <= 2 || IsNearUrbanFabric(z, global, nestGlobal);
                        z.Ground.Add(new GroundPoint
                        {
                            Global = global,
                            HasCover = cover,
                            NearBuilding = nearBld,
                            NestId = nestId
                        });

                        if (!z.DoorPoints.TryGetValue(nestId, out Vector3 curDoor) ||
                            HorizontalDistSq(global, nestGlobal) < HorizontalDistSq(curDoor, nestGlobal))
                        {
                            z.DoorPoints[nestId] = global;
                        }
                    }
                }

                z.AngleIndex++;
                if (z.AngleIndex >= AnglesPerRing)
                {
                    z.AngleIndex = 0;
                    z.RingIndex++;
                    if (z.RingIndex >= RingOffsets.Length)
                    {
                        z.RingIndex = 0;
                        z.NestIndex++;
                    }
                }
            }

            if (budget <= 0) return;

            while (budget > 0 && z.BuildingIndex < z.Candidates.Count)
            {
                CandidateBuilding cand = z.Candidates[z.BuildingIndex];
                if (cand.Map == null || cand.Map.gameObject == null)
                {
                    z.BuildingIndex++;
                    z.BuildingSubStep = 0;
                    continue;
                }

                Bounds b = ComputeColliderBounds(cand.Map);
                while (z.Buildings.Count <= z.BuildingIndex)
                {
                    z.Buildings.Add(new OccupiedBuilding
                    {
                        CenterGlobal = b.center.ToGlobalPosition().AsVector3(),
                        Height = b.size.y
                    });
                }
                OccupiedBuilding ob = z.Buildings[z.BuildingIndex];

                if (z.BuildingSubStep == 0)
                {
                    // Probe center + 4 quarter offsets so L-shaped/courtyard buildings reliably find solid roof.
                    for (int p = 0; p < 5 && !ob.HasRoof && budget > 0; p++)
                    {
                        budget--;
                        float ox = p == 0 ? 0f : ((p & 1) == 0 ? 1f : -1f) * b.extents.x * 0.45f;
                        float oz = p == 0 ? 0f : (p <= 2 ? 1f : -1f) * b.extents.z * 0.45f;
                        Vector3 top = new Vector3(b.center.x + ox, b.max.y + 8f, b.center.z + oz);
                        if (Physics.Raycast(top, Vector3.down, out RaycastHit hit, b.size.y + 16f,
                            ~0, QueryTriggerInteraction.Ignore) &&
                            hit.normal.y > 0.85f &&
                            hit.collider != null &&
                            hit.collider.GetComponentInParent<MapBuilding>() == cand.Map)
                        {
                            ob.RoofPointGlobal = hit.point.ToGlobalPosition().AsVector3();
                            ob.HasRoof = true;
                        }
                    }
                    z.BuildingSubStep = 1;
                }
                else if (z.BuildingSubStep <= 6)
                {
                    int wIdx = z.BuildingSubStep - 1;
                    z.BuildingSubStep++;
                    float h = 3.5f + (wIdx % 4) * 3.2f;
                    if (h < b.size.y - 1f && ob.WindowCount < ob.WindowPointsGlobal.Length)
                    {
                        budget--;
                        Vector3 faceDir = wIdx < 4 ? z.AttackDir : Vector3.Cross(Vector3.up, z.AttackDir).normalized;
                        Vector3 side = Vector3.Cross(Vector3.up, faceDir).normalized;
                        float lateral = ((wIdx % 4) - 1.5f) * Mathf.Min(2.8f, Mathf.Max(b.extents.x, b.extents.z) * 0.35f);
                        float maxExt = Mathf.Max(b.extents.x, b.extents.z);
                        Vector3 target = new Vector3(b.center.x, b.min.y + h, b.center.z) + side * lateral;
                        Vector3 origin = target + faceDir * (maxExt + 10f);
                        if (Physics.Raycast(origin, -faceDir, out RaycastHit hit, maxExt + 16f,
                            ~0, QueryTriggerInteraction.Ignore) &&
                            hit.collider != null &&
                            hit.collider.GetComponentInParent<MapBuilding>() == cand.Map)
                        {
                            ob.WindowPointsGlobal[ob.WindowCount++] =
                                (hit.point + hit.normal * 0.25f).ToGlobalPosition().AsVector3();
                        }
                    }
                }
                else
                {
                    z.BuildingIndex++;
                    z.BuildingSubStep = 0;
                }
            }

            if (z.BuildingIndex >= z.Candidates.Count &&
                (z.NestIndex >= z.Nests.Count || z.Ground.Count >= MaxGroundPoints))
            {
                z.Complete = true;
            }
        }

        private void EnumerateBuildings(ZoneSamples z)
        {
            z.Candidates.Clear();
            z.UrbanFootprintsGlobal.Clear();
            seenBuildingIds.Clear();
            int maxBuildings = Mathf.Min(10, 3 + 2 * Mathf.Clamp(z.Tier, 0, 3));

            for (int n = 0; n < z.Nests.Count; n++)
            {
                Building nest = z.Nests[n];
                if (nest == null) continue;
                shellScratch.Clear();
                ZoneGarrisonManager.CopyNearbyShells(nest.transform.position, 220f, shellScratch, 64);

                if (shellScratch.Count > 0)
                {
                    for (int i = 0; i < shellScratch.Count; i++)
                    {
                        GameObject go = shellScratch[i];
                        if (go == null) continue;
                        MapBuilding mb = go.GetComponent<MapBuilding>();
                        if (mb == null) mb = go.GetComponentInParent<MapBuilding>();
                        ConsiderBuildingCandidate(z, mb);
                    }
                    shellScratch.Clear();
                }
                else
                {
                    if (fallbackSceneBuildings == null)
                        fallbackSceneBuildings = UnityEngine.Object.FindObjectsByType<MapBuilding>(FindObjectsSortMode.None);
                    Vector3 nestPos = nest.transform.position;
                    for (int i = 0; i < fallbackSceneBuildings.Length; i++)
                    {
                        MapBuilding mb = fallbackSceneBuildings[i];
                        if (mb == null || !mb.gameObject.activeInHierarchy) continue;
                        Vector3 d = mb.transform.position - nestPos;
                        d.y = 0f;
                        if (d.sqrMagnitude <= 220f * 220f)
                            ConsiderBuildingCandidate(z, mb);
                    }
                }
            }

            // Deterministic sort by hash.
            z.Candidates.Sort((a, b) => a.Hash.CompareTo(b.Hash));
            if (z.Candidates.Count > maxBuildings)
                z.Candidates.RemoveRange(maxBuildings, z.Candidates.Count - maxBuildings);
        }

        private void ConsiderBuildingCandidate(ZoneSamples z, MapBuilding mb)
        {
            if (mb == null || mb.gameObject == null) return;
            int id = mb.GetInstanceID();
            if (!seenBuildingIds.Add(id)) return;
            if (ZoneGarrisonManager.IsCriticalName(mb.gameObject.name)) return;

            Bounds b = ComputeColliderBounds(mb);
            if (b.size.x < 6f || b.size.z < 6f || b.size.y < 4f) return;

            Vector3 gp = b.center.ToGlobalPosition().AsVector3();
            if (z.UrbanFootprintsGlobal.Count < 64)
                z.UrbanFootprintsGlobal.Add(gp);

            if (NestRegistry.IsStrongpointShell(mb)) return;
            if (b.size.x < 7f || b.size.z < 7f || b.size.y < 4.5f) return;

            uint hash = Deterministic.Hash(Mathf.RoundToInt(gp.x), Mathf.RoundToInt(gp.z), 91);
            z.Candidates.Add(new CandidateBuilding { Map = mb, LocalBounds = b, Hash = hash });
        }

        private static bool IsNearUrbanFabric(ZoneSamples z, Vector3 globalPos, Vector3 nestGlobal)
        {
            if (HorizontalDistSq(globalPos, nestGlobal) <= 32f * 32f)
                return true;
            for (int i = 0; i < z.UrbanFootprintsGlobal.Count; i++)
            {
                if (HorizontalDistSq(globalPos, z.UrbanFootprintsGlobal[i]) <= 36f * 36f)
                    return true;
            }
            return false;
        }

        private Bounds ComputeColliderBounds(MapBuilding mb)
        {
            boundsRendererScratch.Clear();
            mb.GetComponentsInChildren(true, boundsRendererScratch);
            Bounds b = new Bounds(mb.transform.position, Vector3.zero);
            bool any = false;
            for (int i = 0; i < boundsRendererScratch.Count; i++)
            {
                Renderer r = boundsRendererScratch[i];
                if (r == null || r is ParticleSystemRenderer || !r.gameObject.activeInHierarchy) continue;
                if (!any) { b = r.bounds; any = true; }
                else b.Encapsulate(r.bounds);
            }
            boundsRendererScratch.Clear();
            return b;
        }

        private bool HasNearbyCover(Vector3 global)
        {
            for (int i = 0; i < coverScratch.Count; i++)
            {
                Vector3 d = coverScratch[i] - global;
                if (d.x * d.x + d.y * d.y + d.z * d.z <= 9f)
                    return true;
            }
            return false;
        }

        private static float EstimateRadius(string markerName)
        {
            if (GarrisonMarkerInfo.TryParse(markerName, out float minX, out float maxX, out float minZ, out float maxZ))
                return Mathf.Clamp(Mathf.Max(maxX - minX, maxZ - minZ) * 0.55f, 4f, 48f);
            return 8f;
        }

        private static float HorizontalDistSq(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return dx * dx + dz * dz;
        }
    }
}
