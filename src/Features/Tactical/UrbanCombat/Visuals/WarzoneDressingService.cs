using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.UrbanCombat.Configuration;
using BoscaliSummer.Features.UrbanCombat.Runtime;

namespace BoscaliSummer.Features.UrbanCombat.Visuals
{
    internal sealed class WarzoneDressingService : MonoBehaviour, ISceneService
    {
        private const float RebuildInterval = 3f;
        private const float SnapHeight = 12f;
        private const float SnapDistance = 260f;
        private const int ScanCap = 96;

        private struct ClusterRecord
        {
            public long Key;
            public Vector3 Global;
        }

        private float nextRebuild;
        private int membershipHash;
        private GameObject root;
        private readonly List<Mesh> meshes = new List<Mesh>(16);
        private readonly List<Building> scratch = new List<Building>(ScanCap);
        private readonly Dictionary<int, ZoneBatch> zoneBatches = new Dictionary<int, ZoneBatch>(16);
        private static readonly List<Vector3> coverPointsGlobal = new List<Vector3>(128);
        private static readonly List<Vector3> wreckPointsGlobal = new List<Vector3>(64);
        private static readonly List<ClusterRecord> placedClusters = new List<ClusterRecord>(128);
        private static readonly HashSet<long> wreckedClusters = new HashSet<long>(64);
        private static bool dirty;
        private static Material sandMaterial, concreteMaterial, charMaterial, scorchMaterial;
        private UrbanCombatSettings urban;

        internal static void CopyCoverPoints(List<Vector3> globals)
        {
            if (globals == null) return;
            for (int i = 0; i < coverPointsGlobal.Count; i++)
                globals.Add(coverPointsGlobal[i]);
        }

        internal static void CopyWreckPoints(List<Vector3> globals)
        {
            if (globals == null) return;
            for (int i = 0; i < wreckPointsGlobal.Count; i++)
                globals.Add(wreckPointsGlobal[i]);
        }

        internal static void NoteBlast(GlobalPosition at, float r)
        {
            if (placedClusters.Count == 0) return;
            Vector3 g = at.AsVector3();
            float reachSq = (r + 6f) * (r + 6f);
            for (int i = 0; i < placedClusters.Count; i++)
            {
                ClusterRecord rec = placedClusters[i];
                Vector3 d = rec.Global - g;
                if (d.x * d.x + d.y * d.y + d.z * d.z <= reachSq)
                {
                    if (wreckedClusters.Add(rec.Key))
                        dirty = true;
                }
            }
        }

        private sealed class ZoneBatch
        {
            public Vector3 OriginLocal;
            public int Count;
            public readonly MeshSoup Sand = new MeshSoup();
            public readonly MeshSoup Concrete = new MeshSoup();
            public readonly MeshSoup Charred = new MeshSoup();
            public readonly MeshSoup Scorch = new MeshSoup();
        }

        internal void Configure(UrbanCombatSettings settings) => urban = settings;

        public void ResetForScene()
        {
            Clear();
            wreckedClusters.Clear();
            dirty = false;
            nextRebuild = 0f;
            membershipHash = 0;
        }

        private void OnDestroy()
        {
            Clear();
            DestroyMaterial(ref sandMaterial);
            DestroyMaterial(ref concreteMaterial);
            DestroyMaterial(ref charMaterial);
            DestroyMaterial(ref scorchMaterial);
        }

        private static void DestroyMaterial(ref Material mat)
        {
            if (mat != null) { Destroy(mat); mat = null; }
        }

        private void Update()
        {
            if (Application.isBatchMode || Datum.origin == null) return;
            if (Time.unscaledTime < nextRebuild) return;
            nextRebuild = Time.unscaledTime + RebuildInterval;
            Rebuild();
        }

        private void Rebuild()
        {
            scratch.Clear();
            bool enabled = urban != null && urban.GarrisonsEnabled.Value;
            if (enabled)
            {
                NestRegistry.Prune();
                NestRegistry.CopyLiveNests(scratch, ScanCap);
                scratch.Sort((a, b) => string.CompareOrdinal(a.NetworkUniqueName, b.NetworkUniqueName));
            }
            int hash = 17;
            int clusters = Math.Min(scratch.Count, WarzoneDressingMath.MaxClusters);
            for (int i = 0; i < clusters; i++)
            {
                Building b = scratch[i];
                hash = hash * 31 + (int)Deterministic.HashString(b.NetworkUniqueName);
                int stage = b.TryGetComponent(out OccupiedBuildingMarking m) ? m.Stage : 0;
                hash = hash * 31 + stage;
            }
            hash = hash * 31 + wreckedClusters.Count;
            if (!dirty && hash == membershipHash) return;
            dirty = false;
            membershipHash = hash;
            Clear();
            if (!enabled || clusters == 0) return;
            Build(clusters);
        }

        private void Build(int clusters)
        {
            coverPointsGlobal.Clear();
            wreckPointsGlobal.Clear();
            placedClusters.Clear();
            zoneBatches.Clear();
            for (int i = 0; i < clusters; i++)
            {
                Building defense = scratch[i];
                if (defense == null) continue;
                string identity = defense.NetworkUniqueName;
                if (!GarrisonMarkerInfo.TryReadTier(identity, out int tier)) tier = 0;
                int clusterCount = WarzoneDressingMath.ClustersFor(tier);
                float buildingClearance = EstimateBuildingRadius(identity);
                Vector3 defensePos = defense.transform.position;

                for (int c = 0; c < clusterCount; c++)
                {
                    WarzoneDressingMath.ClusterLayout(identity, c, out float angle, out float radius, out int variant);
                    float offsetRadius = buildingClearance + radius;
                    Vector3 anchor = defensePos + new Vector3(
                        (float)Math.Cos(angle) * offsetRadius, 0f, (float)Math.Sin(angle) * offsetRadius);
                    if (!TrySnapGround(anchor, defensePos.y, out RaycastHit hit))
                        continue;

                    int zoneKey = defense.Networkairbase != null ? defense.Networkairbase.GetInstanceID() : 0;
                    ZoneBatch batch = GetOrCreateBatch(zoneKey, defense.Networkairbase, hit.point);
                    Vector3 groundLocal = hit.point - batch.OriginLocal;
                    Vector3 groundGlobal = hit.point.ToGlobalPosition().AsVector3();
                    coverPointsGlobal.Add(groundGlobal);
                    long clusterKey = ((long)Deterministic.HashString(identity) << 16) ^ (uint)c;
                    placedClusters.Add(new ClusterRecord { Key = clusterKey, Global = groundGlobal });

                    float yaw = -angle;
                    if (wreckedClusters.Contains(clusterKey))
                    {
                        EmitRubble(groundLocal, yaw, batch.Charred, (int)clusterKey);
                        EmitScorchPatch(groundLocal, yaw, 5.2f, batch.Scorch);
                        wreckPointsGlobal.Add(groundGlobal);
                    }
                    else
                    {
                        EmitVariant(variant, groundLocal, yaw, batch, (int)clusterKey);
                        if (variant == WarzoneDressingMath.VariantBurntCar)
                        {
                            EmitScorchPatch(groundLocal, yaw, 4.4f, batch.Scorch);
                            wreckPointsGlobal.Add(groundGlobal);
                        }
                        else if (variant == WarzoneDressingMath.VariantRubble)
                        {
                            EmitScorchPatch(groundLocal, yaw, 3.6f, batch.Scorch);
                        }
                    }
                    batch.Count++;
                }

                // In Tier 2/3 cities, add an extra burnt-out street wreck further along the block for CAS silhouette.
                if (tier >= 2)
                {
                    WarzoneDressingMath.ClusterLayout(identity, clusterCount, out float wAngle, out float wRadius, out _);
                    float wDist = buildingClearance + wRadius + 14f;
                    Vector3 wAnchor = defensePos + new Vector3(
                        (float)Math.Cos(wAngle) * wDist, 0f, (float)Math.Sin(wAngle) * wDist);
                    if (TrySnapGround(wAnchor, defensePos.y, out RaycastHit wHit))
                    {
                        int zoneKey = defense.Networkairbase != null ? defense.Networkairbase.GetInstanceID() : 0;
                        ZoneBatch batch = GetOrCreateBatch(zoneKey, defense.Networkairbase, wHit.point);
                        Vector3 groundLocal = wHit.point - batch.OriginLocal;
                        Vector3 groundGlobal = wHit.point.ToGlobalPosition().AsVector3();
                        coverPointsGlobal.Add(groundGlobal);
                        wreckPointsGlobal.Add(groundGlobal);
                        EmitBurntCar(groundLocal, -wAngle, batch.Charred, batch.Sand);
                        EmitScorchPatch(groundLocal, -wAngle, 4.8f, batch.Scorch);
                        batch.Count++;
                    }
                }

                // Damaged strongpoint shells also spill rubble around their base.
                if (defense.TryGetComponent(out OccupiedBuildingMarking marking) && marking.Stage >= 1)
                {
                    uint baseHash = Deterministic.HashString(identity);
                    float rubbleAngle = Deterministic.UnitFloat(Deterministic.Hash((int)baseHash, 41, 0)) * (float)(Math.PI * 2.0);
                    float rubbleDist = buildingClearance + 2.5f;
                    Vector3 anchor = defensePos + new Vector3(
                        (float)Math.Cos(rubbleAngle) * rubbleDist, 0f, (float)Math.Sin(rubbleAngle) * rubbleDist);
                    if (TrySnapGround(anchor, defensePos.y, out RaycastHit hit))
                    {
                        int zoneKey = defense.Networkairbase != null ? defense.Networkairbase.GetInstanceID() : 0;
                        ZoneBatch batch = GetOrCreateBatch(zoneKey, defense.Networkairbase, hit.point);
                        Vector3 groundLocal = hit.point - batch.OriginLocal;
                        coverPointsGlobal.Add(hit.point.ToGlobalPosition().AsVector3());
                        EmitRubble(groundLocal, -rubbleAngle, marking.Stage >= 2 ? batch.Charred : batch.Concrete, (int)baseHash);
                        EmitScorchPatch(groundLocal, -rubbleAngle, 5.5f, batch.Scorch);
                        if (marking.Stage >= 2) wreckPointsGlobal.Add(hit.point.ToGlobalPosition().AsVector3());
                        batch.Count++;
                    }
                }
            }

            if (zoneBatches.Count == 0) return;
            root = new GameObject("BoscaliSummer.WarzoneDressing");
            root.transform.SetParent(Datum.origin, false);
            Material sandMat = SandMaterial();
            Material concreteMat = ConcreteMaterial();
            Material charMat = CharMaterial();
            Material scorchMat = ScorchMaterial();

            foreach (KeyValuePair<int, ZoneBatch> pair in zoneBatches)
            {
                ZoneBatch batch = pair.Value;
                if (batch.Count == 0) continue;
                var zoneGo = new GameObject("Zone_" + pair.Key);
                zoneGo.transform.SetParent(root.transform, false);
                zoneGo.transform.position = batch.OriginLocal;
                EmitMesh(batch.Sand, sandMat, "Sand", zoneGo.transform);
                EmitMesh(batch.Concrete, concreteMat, "Concrete", zoneGo.transform);
                EmitMesh(batch.Charred, charMat, "Char", zoneGo.transform);
                EmitMesh(batch.Scorch, scorchMat, "Scorch", zoneGo.transform);
            }
            zoneBatches.Clear();
        }

        private static float EstimateBuildingRadius(string markerName)
        {
            if (GarrisonMarkerInfo.TryParse(markerName, out float minX, out float maxX, out float minZ, out float maxZ))
                return Mathf.Clamp(Mathf.Max(maxX - minX, maxZ - minZ) * 0.55f, 4f, 48f);
            return 6f;
        }

        private void EmitMesh(MeshSoup soup, Material material, string name, Transform parent)
        {
            if (soup.Count == 0 || material == null) return;
            Mesh mesh = soup.ToMesh();
            mesh.name = "BoscaliSummer.WarzoneDressing." + name;
            mesh.UploadMeshData(true);
            meshes.Add(mesh);
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private static bool TrySnapGround(Vector3 anchor, float refY, out RaycastHit hit)
        {
            if (!Physics.Raycast(new Vector3(anchor.x, refY + SnapHeight, anchor.z), Vector3.down,
                out hit, SnapDistance, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
                return false;
            if (hit.normal.y < 0.85f || hit.point.y <= Datum.LocalSeaY + 0.5f) return false;
            if (hit.collider != null && hit.collider.GetComponentInParent<MapBuilding>() != null) return false;
            return true;
        }

        private ZoneBatch GetOrCreateBatch(int zoneKey, Airbase airbase, Vector3 fallbackPoint)
        {
            if (!zoneBatches.TryGetValue(zoneKey, out ZoneBatch batch))
            {
                Vector3 zoneCenter = airbase != null
                    ? (airbase.center != null ? airbase.center.position : airbase.transform.position)
                    : fallbackPoint;
                batch = new ZoneBatch { OriginLocal = zoneCenter };
                zoneBatches[zoneKey] = batch;
            }
            return batch;
        }

        private static void EmitVariant(int variant, Vector3 groundLocal, float yaw, ZoneBatch batch, int seed)
        {
            switch (variant)
            {
                case WarzoneDressingMath.VariantBurntCar:
                    EmitBurntCar(groundLocal, yaw, batch.Charred, batch.Sand);
                    break;
                case WarzoneDressingMath.VariantChicane:
                    EmitChicane(groundLocal, yaw, batch.Concrete, batch.Sand);
                    break;
                case WarzoneDressingMath.VariantHedgehogs:
                    EmitHedgehogs(groundLocal, yaw, batch.Charred);
                    break;
                case WarzoneDressingMath.VariantRubble:
                    EmitRubble(groundLocal, yaw, batch.Concrete, seed);
                    break;
                case WarzoneDressingMath.VariantRoadblock:
                    EmitRoadblock(groundLocal, yaw, batch.Concrete, batch.Sand);
                    break;
                default:
                    EmitBarricade(groundLocal, yaw, batch.Sand, batch.Concrete);
                    break;
            }
        }

        private static void EmitScorchPatch(Vector3 ground, float yaw, float radius, MeshSoup scorch)
        {
            scorch.AddBox(ground + Vector3.up * 0.03f, new Vector3(radius * 1.6f, 0.05f, radius * 1.1f), yaw);
            scorch.AddBox(ground + Vector3.up * 0.035f, new Vector3(radius * 1.15f, 0.05f, radius * 1.55f), yaw + 0.78f);
        }

        private static void EmitHedgehogs(Vector3 ground, float yaw, MeshSoup charred)
        {
            Vector3 side = new Vector3(-(float)Math.Sin(yaw), 0f, (float)Math.Cos(yaw));
            for (int h = 0; h < 3; h++)
            {
                Vector3 center = ground + side * ((h - 1) * 2.1f) + Vector3.up * 0.52f;
                Quaternion baseYaw = Quaternion.Euler(0f, yaw * Mathf.Rad2Deg + h * 25f, 0f);
                charred.AddOrientedBox(center, new Vector3(1.5f, 0.14f, 0.14f), baseYaw * Quaternion.Euler(0f, 0f, 45f));
                charred.AddOrientedBox(center, new Vector3(1.5f, 0.14f, 0.14f), baseYaw * Quaternion.Euler(0f, 0f, -45f));
                charred.AddOrientedBox(center, new Vector3(0.14f, 0.14f, 1.5f), baseYaw * Quaternion.Euler(45f, 0f, 0f));
            }
        }

        private static void EmitRubble(Vector3 ground, float yaw, MeshSoup target, int seed)
        {
            int count = 6 + (int)(Deterministic.UnitFloat(Deterministic.Hash(seed, 3, 0)) * 4f) % 4;
            for (int i = 0; i < count; i++)
            {
                float a = Deterministic.UnitFloat(Deterministic.Hash(seed, i, 11)) * (float)(Math.PI * 2.0);
                float r = 0.6f + Deterministic.UnitFloat(Deterministic.Hash(seed, i, 17)) * 2.8f;
                float sx = 0.6f + Deterministic.UnitFloat(Deterministic.Hash(seed, i, 23)) * 1.3f;
                float sy = 0.25f + Deterministic.UnitFloat(Deterministic.Hash(seed, i, 29)) * 0.45f;
                float sz = 0.5f + Deterministic.UnitFloat(Deterministic.Hash(seed, i, 37)) * 1.1f;
                float tilt = (Deterministic.UnitFloat(Deterministic.Hash(seed, i, 43)) - 0.5f) * 24f;
                Vector3 pos = ground + new Vector3((float)Math.Cos(a) * r, sy * 0.45f, (float)Math.Sin(a) * r);
                target.AddOrientedBox(pos, new Vector3(sx, sy, sz),
                    Quaternion.Euler(tilt, (yaw + a) * Mathf.Rad2Deg, tilt * 0.5f));
            }
        }

        private static void EmitRoadblock(Vector3 ground, float yaw, MeshSoup concrete, MeshSoup sand)
        {
            Vector3 dir = new Vector3((float)Math.Cos(yaw), 0f, (float)Math.Sin(yaw));
            Vector3 side = new Vector3(-dir.z, 0f, dir.x);
            concrete.AddBox(ground + side * 1.6f + Vector3.up * 0.52f, new Vector3(2.8f, 1.04f, 0.6f), yaw);
            concrete.AddBox(ground - side * 1.6f + Vector3.up * 0.52f, new Vector3(2.8f, 1.04f, 0.6f), yaw);
            concrete.AddBox(ground + dir * 1.4f + Vector3.up * 0.48f, new Vector3(2.2f, 0.96f, 0.55f), yaw + 0.12f);
            sand.AddBox(ground - dir * 1.2f + side * 0.9f + Vector3.up * 0.4f, new Vector3(1.5f, 0.8f, 0.55f), yaw - 0.2f);
            sand.AddBox(ground - dir * 1.2f - side * 0.9f + Vector3.up * 0.4f, new Vector3(1.5f, 0.8f, 0.55f), yaw + 0.2f);
        }

        private static void EmitBarricade(Vector3 ground, float yaw, MeshSoup sand, MeshSoup concrete)
        {
            for (int k = 0; k < 5; k++)
            {
                float a = yaw + (k - 2) * 0.35f;
                Vector3 pos = ground + new Vector3((float)Math.Cos(a) * 2.2f, 0.425f, (float)Math.Sin(a) * 2.2f);
                sand.AddBox(pos, new Vector3(1.5f, 0.85f, 0.55f), a + (float)Math.PI / 2f);
            }
            Vector3 back = ground - new Vector3((float)Math.Cos(yaw) * 1.5f, 0f, (float)Math.Sin(yaw) * 1.5f);
            concrete.AddBox(back + Vector3.up * 0.5f, new Vector3(2f, 1f, 0.5f), yaw);
        }

        private static void EmitChicane(Vector3 ground, float yaw, MeshSoup concrete, MeshSoup sand)
        {
            Vector3 dir = new Vector3((float)Math.Cos(yaw), 0f, (float)Math.Sin(yaw));
            Vector3 side = new Vector3(-dir.z, 0f, dir.x);
            concrete.AddBox(ground + side * 1.9f + Vector3.up * 0.525f, new Vector3(2.4f, 1.05f, 0.55f), yaw + 0.35f);
            concrete.AddBox(ground - side * 1.9f + Vector3.up * 0.525f, new Vector3(2.4f, 1.05f, 0.55f), yaw - 0.35f);
            sand.AddBox(ground + side * 3.4f + Vector3.up * 0.4f, new Vector3(1.4f, 0.8f, 0.5f), yaw);
            sand.AddBox(ground - side * 3.4f + Vector3.up * 0.4f, new Vector3(1.4f, 0.8f, 0.5f), yaw);
        }

        private static void EmitBurntCar(Vector3 ground, float yaw, MeshSoup charred, MeshSoup sand)
        {
            Vector3 dir = new Vector3((float)Math.Cos(yaw), 0f, (float)Math.Sin(yaw));
            Vector3 side = new Vector3(-dir.z, 0f, dir.x);
            charred.AddBox(ground + Vector3.up * 0.56f, new Vector3(4.2f, 0.72f, 1.78f), yaw);
            charred.AddBox(ground - dir * 0.25f + Vector3.up * 1.15f, new Vector3(2.1f, 0.55f, 1.56f), yaw);
            charred.AddBox(ground + dir * 1.35f + side * 0.85f + Vector3.up * 0.28f, new Vector3(0.62f, 0.55f, 0.24f), yaw);
            charred.AddBox(ground + dir * 1.35f - side * 0.85f + Vector3.up * 0.28f, new Vector3(0.62f, 0.55f, 0.24f), yaw);
            charred.AddBox(ground - dir * 1.35f + side * 0.85f + Vector3.up * 0.28f, new Vector3(0.62f, 0.55f, 0.24f), yaw);
            charred.AddBox(ground - dir * 1.35f - side * 0.85f + Vector3.up * 0.28f, new Vector3(0.62f, 0.55f, 0.24f), yaw);
            sand.AddBox(ground + side * 3f + Vector3.up * 0.4f, new Vector3(1.4f, 0.8f, 0.5f), yaw + 0.2f);
            sand.AddBox(ground - side * 3f + Vector3.up * 0.4f, new Vector3(1.4f, 0.8f, 0.5f), yaw - 0.2f);
        }

        private static Material CreateLitMaterial(ref Material slot, Color color, string name)
        {
            if (slot != null) return slot;
            Shader shader = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null
                ? Shader.Find("Universal Render Pipeline/Lit")
                : null;
            if (shader == null) shader = Shader.Find("Standard");
            if (shader == null) return null;
            slot = new Material(shader)
            {
                name = name,
                color = color,
                enableInstancing = true,
                hideFlags = HideFlags.HideAndDontSave
            };
            if (slot.HasProperty("_Metallic")) slot.SetFloat("_Metallic", 0f);
            if (slot.HasProperty("_Smoothness")) slot.SetFloat("_Smoothness", 0.05f);
            if (slot.HasProperty("_Glossiness")) slot.SetFloat("_Glossiness", 0.05f);
            return slot;
        }

        private static Material SandMaterial() =>
            CreateLitMaterial(ref sandMaterial, new Color(0.50f, 0.44f, 0.31f, 1f), "BoscaliSummer.DressingSand");

        private static Material ConcreteMaterial() =>
            CreateLitMaterial(ref concreteMaterial, new Color(0.46f, 0.46f, 0.44f, 1f), "BoscaliSummer.DressingConcrete");

        private static Material CharMaterial() =>
            CreateLitMaterial(ref charMaterial, new Color(0.16f, 0.14f, 0.13f, 1f), "BoscaliSummer.DressingChar");

        private static Material ScorchMaterial() =>
            CreateLitMaterial(ref scorchMaterial, new Color(0.08f, 0.075f, 0.07f, 1f), "BoscaliSummer.DressingScorch");

        private void Clear()
        {
            for (int i = 0; i < meshes.Count; i++)
                if (meshes[i] != null) Destroy(meshes[i]);
            meshes.Clear();
            coverPointsGlobal.Clear();
            wreckPointsGlobal.Clear();
            placedClusters.Clear();
            if (root != null) Destroy(root);
            root = null;
        }

        private sealed class MeshSoup
        {
            private readonly List<Vector3> vertices = new List<Vector3>(1024);
            private readonly List<Vector3> normals = new List<Vector3>(1024);
            private readonly List<Vector2> uvs = new List<Vector2>(1024);
            private readonly List<int> triangles = new List<int>(1536);

            public int Count => triangles.Count;

            public Mesh ToMesh()
            {
                var mesh = new Mesh();
                mesh.SetVertices(vertices);
                mesh.SetNormals(normals);
                mesh.SetUVs(0, uvs);
                mesh.SetTriangles(triangles, 0);
                mesh.RecalculateBounds();
                return mesh;
            }

            public void AddBox(Vector3 center, Vector3 size, float yaw)
            {
                float hx = size.x / 2f;
                float hy = size.y / 2f;
                float hz = size.z / 2f;
                float cos = (float)Math.Cos(yaw);
                float sin = (float)Math.Sin(yaw);
                AddFace(center, hx, hy, hz, cos, sin, -1f, 1f, -1f, 1f, 1f, -1f, 1f, 1f, 1f, -1f, 1f, 1f, 0f, 1f, 0f);
                AddFace(center, hx, hy, hz, cos, sin, -1f, -1f, -1f, -1f, -1f, 1f, 1f, -1f, 1f, 1f, -1f, -1f, 0f, -1f, 0f);
                AddFace(center, hx, hy, hz, cos, sin, 1f, -1f, -1f, 1f, -1f, 1f, 1f, 1f, 1f, 1f, 1f, -1f, 1f, 0f, 0f);
                AddFace(center, hx, hy, hz, cos, sin, -1f, -1f, -1f, -1f, 1f, -1f, -1f, 1f, 1f, -1f, -1f, 1f, -1f, 0f, 0f);
                AddFace(center, hx, hy, hz, cos, sin, 1f, -1f, 1f, -1f, -1f, 1f, -1f, 1f, 1f, 1f, 1f, 1f, 0f, 0f, 1f);
                AddFace(center, hx, hy, hz, cos, sin, -1f, -1f, -1f, 1f, -1f, -1f, 1f, 1f, -1f, -1f, 1f, -1f, 0f, 0f, -1f);
            }

            public void AddOrientedBox(Vector3 center, Vector3 size, Quaternion rot)
            {
                Vector3 half = size * 0.5f;
                AddOrientedFace(center, rot, half, Vector3.up, Vector3.right, Vector3.forward);
                AddOrientedFace(center, rot, half, Vector3.down, Vector3.forward, Vector3.right);
                AddOrientedFace(center, rot, half, Vector3.right, Vector3.forward, Vector3.up);
                AddOrientedFace(center, rot, half, Vector3.left, Vector3.up, Vector3.forward);
                AddOrientedFace(center, rot, half, Vector3.forward, Vector3.up, Vector3.right);
                AddOrientedFace(center, rot, half, Vector3.back, Vector3.right, Vector3.up);
            }

            private void AddOrientedFace(Vector3 center, Quaternion rot, Vector3 half, Vector3 normal, Vector3 u, Vector3 v)
            {
                int baseIndex = vertices.Count;
                Vector3 wn = rot * normal;
                for (int i = 0; i < 4; i++)
                {
                    float su = (i == 1 || i == 2) ? 1f : -1f;
                    float sv = i >= 2 ? 1f : -1f;
                    vertices.Add(center + rot * Vector3.Scale(normal + u * su + v * sv, half));
                    normals.Add(wn);
                    uvs.Add(new Vector2(su * 0.5f + 0.5f, sv * 0.5f + 0.5f));
                }
                triangles.Add(baseIndex); triangles.Add(baseIndex + 3); triangles.Add(baseIndex + 2);
                triangles.Add(baseIndex); triangles.Add(baseIndex + 2); triangles.Add(baseIndex + 1);
            }

            private void AddFace(Vector3 center, float hx, float hy, float hz, float cos, float sin,
                float ax, float ay, float az, float bx, float by, float bz,
                float cx, float cy, float cz, float dx, float dy, float dz,
                float nx, float ny, float nz)
            {
                int baseIndex = vertices.Count;
                vertices.Add(Corner(center, hx, hy, hz, cos, sin, ax, ay, az));
                vertices.Add(Corner(center, hx, hy, hz, cos, sin, bx, by, bz));
                vertices.Add(Corner(center, hx, hy, hz, cos, sin, cx, cy, cz));
                vertices.Add(Corner(center, hx, hy, hz, cos, sin, dx, dy, dz));
                Vector3 normal = new Vector3(nx * cos - nz * sin, ny, nx * sin + nz * cos);
                normals.Add(normal);
                normals.Add(normal);
                normals.Add(normal);
                normals.Add(normal);
                uvs.Add(new Vector2(0f, 0f));
                uvs.Add(new Vector2(1f, 0f));
                uvs.Add(new Vector2(1f, 1f));
                uvs.Add(new Vector2(0f, 1f));
                triangles.Add(baseIndex);
                triangles.Add(baseIndex + 2);
                triangles.Add(baseIndex + 1);
                triangles.Add(baseIndex);
                triangles.Add(baseIndex + 3);
                triangles.Add(baseIndex + 2);
            }

            private static Vector3 Corner(Vector3 center, float hx, float hy, float hz, float cos, float sin,
                float sx, float sy, float sz)
            {
                float lx = sx * hx;
                float lz = sz * hz;
                WarzoneDressingMath.RotateXZ(lx, lz, cos, sin, out float wx, out float wz);
                return center + new Vector3(wx, sy * hy, wz);
            }
        }
    }
}
