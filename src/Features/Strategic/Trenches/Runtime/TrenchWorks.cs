using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.Trenches.Domain;

namespace BoscaliSummer.Features.Trenches.Runtime
{
    internal sealed class TrenchWorks
    {
        internal const string Prefix = "BoscaliSummer:TrenchWork:";
        internal const int MaximumWorks = 10;
        internal const int MaximumStructures = 2;
        private const int FireSlots = 4;
        private const int SupportSlots = 4;
        private const float MaximumFootprint = 6f;
        private const float StructureRange = 60f;
        private const int StructureScanCeiling = 4096;
        private const int CatalogCeiling = 6;
        private const int NearMissCeiling = 10;

        private static readonly string[] Keywords = { "hesco", "sandbag", "gabion", "dugout", "pillbox", "observation", "mortar" };
        private static readonly string[] Excluded = { "hulldown", "shelter", "concrete", "camonet", "wall" };

        private static List<UnitDefinition> catalog;
        private static Encyclopedia catalogSource;
        private static bool catalogReported;

        private readonly Scenery[] works = new Scenery[MaximumWorks];
        private readonly bool[] spawned = new bool[MaximumWorks];
        private readonly Scenery[] structures = new Scenery[MaximumStructures];
        private readonly Vector3[] structurePoints = new Vector3[MaximumStructures];
        private readonly float[] structureDistanceSq = new float[MaximumStructures];
        private readonly bool[] structureFound = new bool[MaximumStructures];
        private readonly List<Vector3> line = new List<Vector3>(32);
        private readonly TrenchLine position;
        private bool structuresScanned;

        internal int Count { get; private set; }

        internal TrenchWorks(TrenchLine trenchLine)
        {
            position = trenchLine;
        }

        internal int Deploy(TrenchStage stage, int spawnBudget = int.MaxValue)
        {
            if (position == null || position.Overrun) return 0;
            int target = TrenchTraceMath.WorksBudget(stage);
            if (target == 0) return 0;

            Spawner spawner = NetworkSceneSingleton<Spawner>.i;
            if (spawner == null || !spawner.IsServer) return 0;

            List<UnitDefinition> pieces = ResolveCatalog();
            if (pieces == null) return 0;
            if (pieces.Count == 0) return 0;

            spawnsLeft = spawnBudget;
            DeployStructures(spawner, pieces);
            for (int i = 0; i < target && i < MaximumWorks && spawnsLeft > 0; i++)
            {
                if (spawned[i]) continue;
                int before = Count;
                if (Spawn(i, spawner, pieces)) spawned[i] = true;
                if (Count != before) spawnsLeft--;
            }
            return spawnBudget - spawnsLeft;
        }

        private int spawnsLeft;

        private bool Spawn(int index, Spawner spawner, List<UnitDefinition> pieces)
        {
            if (index >= FireSlots + SupportSlots) return SpawnListeningPost(index, spawner, pieces);

            bool support = index >= FireSlots;
            CollectLine(support);
            if (line.Count == 0) return true;

            int rank = index % FireSlots;
            Vector3 anchor = line[Mathf.Clamp((rank + 1) * line.Count / (FireSlots + 1), 0, line.Count - 1)];
            Vector3 forward = position.ThreatAt(anchor);

            Vector3 desired = anchor + forward * (rank % 2 == 0 ? 1.1f : -2.6f);
            Vector3 ground = TrenchTerrain.TryGround(desired, out Vector3 sampled) ? sampled : anchor;
            return Place(index, pieces, spawner, ground, forward);
        }

        private bool SpawnListeningPost(int index, Spawner spawner, List<UnitDefinition> pieces)
        {
            int sap = index - (FireSlots + SupportSlots);
            Vector3[] spur = position.Spurs != null && sap < position.Spurs.Length ? position.Spurs[sap] : null;
            if (spur == null || spur.Length == 0) return true;
            Vector3 head = spur[spur.Length - 1];
            Vector3 forward = position.ThreatAt(head);
            Vector3 desired = head + forward * 1.5f;
            Vector3 ground = TrenchTerrain.TryGround(desired, out Vector3 sampled) ? sampled : head;
            return Place(index, pieces, spawner, ground, forward);
        }

        private bool Place(int index, List<UnitDefinition> pieces, Spawner spawner, Vector3 ground, Vector3 forward)
        {
            UnitDefinition piece = pieces[index % pieces.Count];
            Scenery scenery = spawner.SpawnScenery(piece.unitPrefab, new GlobalPosition(ground),
                Quaternion.LookRotation(forward), Prefix + position.Id + ":" + index);
            if (scenery == null) return false;
            works[index] = scenery;
            Count++;
            return true;
        }

        private void DeployStructures(Spawner spawner, List<UnitDefinition> pieces)
        {
            if (!structuresScanned && !ScanStructures()) return;
            for (int i = 0; i < MaximumStructures && spawnsLeft > 0; i++)
            {
                if (!structureFound[i] || structures[i] != null) continue;
                Vector3 anchor = structurePoints[i];
                Vector3 forward = position.ThreatAt(anchor);
                Vector3 desired = anchor + forward * 2.5f;
                Vector3 ground = TrenchTerrain.TryGround(desired, out Vector3 sampled) ? sampled : anchor;
                UnitDefinition piece = pieces[i % pieces.Count];
                Scenery scenery = spawner.SpawnScenery(piece.unitPrefab, new GlobalPosition(ground),
                    Quaternion.LookRotation(forward), Prefix + position.Id + ":B" + i);

                if (scenery != null) { structures[i] = scenery; structureFound[i] = false; spawnsLeft--; }
            }
        }

        private bool ScanStructures()
        {
            List<Unit> units = UnitRegistry.allUnits;
            if (units == null) return false;
            structuresScanned = true;
            int count = Math.Min(units.Count, StructureScanCeiling);
            for (int i = 0; i < count; i++)
            {
                Unit unit = units[i];
                if (unit == null || unit.disabled || !(unit is Building)) continue;
                if (unit.NetworkHQ == null || unit.NetworkHQ != position.OwnerHq) continue;
                Vector3 point = unit.GlobalPosition().AsVector3();
                float distanceSq = DistanceToCurveSq(point);
                if (distanceSq > StructureRange * StructureRange) continue;
                Remember(point, distanceSq);
            }
            return true;
        }

        private void Remember(Vector3 point, float distanceSq)
        {
            for (int i = 0; i < MaximumStructures; i++)
            {
                if (structureFound[i] && structureDistanceSq[i] <= distanceSq) continue;
                for (int j = MaximumStructures - 1; j > i; j--)
                {
                    structurePoints[j] = structurePoints[j - 1];
                    structureDistanceSq[j] = structureDistanceSq[j - 1];
                    structureFound[j] = structureFound[j - 1];
                }
                structurePoints[i] = point;
                structureDistanceSq[i] = distanceSq;
                structureFound[i] = true;
                return;
            }
        }

        private float DistanceToCurveSq(Vector3 point)
        {
            Vector3[] curve = position.Curve;
            if (curve == null || curve.Length == 0) return float.MaxValue;
            float best = float.MaxValue;
            for (int i = 0; i < curve.Length; i++)
            {
                float dx = curve[i].x - point.x, dz = curve[i].z - point.z;
                float sq = dx * dx + dz * dz;
                if (sq < best) best = sq;
            }
            return best;
        }

        private void CollectLine(bool support)
        {
            line.Clear();
            Vector3[] anchors = support ? position.SupportAnchors : position.Anchors;
            if (anchors == null) return;
            for (int i = 0; i < anchors.Length && line.Count < 32; i++) line.Add(anchors[i]);
        }

        private static List<UnitDefinition> ResolveCatalog()
        {
            Encyclopedia encyclopedia = Encyclopedia.i;
            if (encyclopedia == null) return null;
            if (catalog != null && ReferenceEquals(catalogSource, encyclopedia)) return catalog;

            catalogSource = encyclopedia;
            catalog = new List<UnitDefinition>(CatalogCeiling);
            var nearMiss = new List<string>(NearMissCeiling);
            int examined = Scan(encyclopedia.scenery, nearMiss, 0);
            Scan(encyclopedia.otherUnits, nearMiss, examined);
            catalog.Sort((a, b) => Footprint(a).CompareTo(Footprint(b)));
            if (catalog.Count > CatalogCeiling) catalog.RemoveRange(CatalogCeiling, catalog.Count - CatalogCeiling);
            if (!catalogReported)
            {
                catalogReported = true;
                if (catalog.Count == 0)
                    Debug.LogWarning("[TrenchWorks] No infantry-scale scenery pieces found; sectors stay ditch-only.");
                else
                    Debug.Log("[TrenchWorks] Infantry works: " + string.Join(", ",
                        catalog.ConvertAll(d => d.jsonKey + " (" + Footprint(d).ToString("0.0") + "m)").ToArray()));

                if (nearMiss.Count > 0)
                    Debug.LogWarning("[TrenchWorks] Scenery near-miss (keyword or exclusion rejected): " +
                        string.Join(", ", nearMiss.ToArray()));
            }
            return catalog;
        }

        private static int Scan(IReadOnlyList<UnitDefinition> source, List<string> nearMiss, int examined)
        {
            if (source == null) return examined;
            for (int i = 0; i < source.Count && examined < 4096; i++, examined++)
            {
                UnitDefinition definition = source[i];
                if (definition == null || definition.unitPrefab == null || definition.unitPrefab.GetComponent<Scenery>() == null) continue;
                if (Footprint(definition) > MaximumFootprint) continue;
                if (!IsInfantryPiece(definition))
                {
                    if (nearMiss.Count < NearMissCeiling)
                        nearMiss.Add((definition.jsonKey ?? "?") + " \"" + (definition.unitName ?? "?") + "\"");
                    continue;
                }
                catalog.Add(definition);
            }
            return examined;
        }

        private static bool IsInfantryPiece(UnitDefinition definition)
        {
            string key = definition.jsonKey?.ToLowerInvariant();
            string name = definition.unitName?.ToLowerInvariant();
            bool matched = false;
            for (int i = 0; i < Keywords.Length; i++)
                if (Has(key, Keywords[i]) || Has(name, Keywords[i])) { matched = true; break; }
            if (!matched) return false;
            for (int i = 0; i < Excluded.Length; i++)
                if (Has(key, Excluded[i]) || Has(name, Excluded[i])) return false;
            return true;
        }

        private static bool Has(string lowered, string token) => lowered != null && lowered.Contains(token);

        private static float Footprint(UnitDefinition definition)
            => Mathf.Max(Mathf.Abs(definition.width), Mathf.Max(Mathf.Abs(definition.length), Mathf.Abs(definition.height)));

        internal void Remove()
        {
            Spawner spawner = NetworkSceneSingleton<Spawner>.i;
            for (int i = 0; i < works.Length; i++)
            {
                Scenery work = works[i];
                if (work != null && spawner != null && spawner.IsServer)
                    spawner.ServerObjectManager.Destroy(work.gameObject);
                works[i] = null;
                spawned[i] = false;
            }
            for (int i = 0; i < structures.Length; i++)
            {
                Scenery structure = structures[i];
                if (structure != null && spawner != null && spawner.IsServer)
                    spawner.ServerObjectManager.Destroy(structure.gameObject);
                structures[i] = null;
            }
            Count = 0;
        }
    }
}
