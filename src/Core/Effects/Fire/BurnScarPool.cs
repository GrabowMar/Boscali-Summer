using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Effects.Buildings;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects.Fire;

internal static class BurnScarTopology
{
    internal static byte EdgeMidpointWeight(FireFrontCell cell, int edge, Func<long, bool> isBurned)
    {
        if (cell == null || isBurned == null || edge < 0 || edge >= cell.Count) return 0;
        return isBurned(cell.Neighbours[edge]) ? (byte)255 : (byte)0;
    }

    internal static byte CornerWeight(FireFrontCell cell, int corner, Func<long, bool> isBurned)
    {
        if (cell == null || isBurned == null || corner < 0 || corner >= cell.Count) return 0;
        int count = cell.Count;
        int prevEdge = (corner - 1 + count) % count;
        return isBurned(cell.Neighbours[prevEdge]) && isBurned(cell.Neighbours[corner])
            ? (byte)255
            : (byte)0;
    }

    internal static byte InnerMidpointWeight(FireFrontCell cell, int edge, Func<long, bool> isBurned)
    {
        if (cell == null || isBurned == null || edge < 0 || edge >= cell.Count) return 180;
        return isBurned(cell.Neighbours[edge]) ? (byte)255 : (byte)180;
    }

    internal static byte InnerCornerWeight(FireFrontCell cell, int corner, Func<long, bool> isBurned)
    {
        if (cell == null || isBurned == null || corner < 0 || corner >= cell.Count) return 185;
        int count = cell.Count;
        int prevEdge = (corner - 1 + count) % count;
        return isBurned(cell.Neighbours[prevEdge]) || isBurned(cell.Neighbours[corner])
            ? (byte)255
            : (byte)185;
    }

    internal static float SafeTreeClearRadius(float requestedRadius, float worldSizeToResolution, float radiusMultiplier)
    {
        if (requestedRadius <= 0f) return 0f;
        if (worldSizeToResolution <= 0f || radiusMultiplier <= 0f) return requestedRadius;
        float maxSafe = (worldSizeToResolution * 0.5f) / radiusMultiplier - 0.5f;
        if (maxSafe <= 0f) return 0f;
        return System.Math.Min(requestedRadius, maxSafe);
    }
}

/// <summary>
/// Leaves burnt ground behind fires: joined scorched forest cells with charred tree stumps as terrain-hugging meshes, and
/// round scorch decals for other fires; the oldest are recycled.
/// </summary>
internal sealed class BurnScarPool
{
    private const int MaximumScars = 64;
    private const int MaximumForestCells = 128;
    private const int MaximumSnagsPerCell = 5;
    private const int SeedSalt = 0x4b1d5c07;
    private const float ChunkSize = 512f;
    private const float GroundLift = 0.08f;
    private const float InnerRingT = 0.38f;
    private const float GroundProbeResolution = 0.5f;
    private const int MaximumGroundProbes = 8192;
    private const float ForestCullDistanceSq = 4500f * 4500f;
    private const float SnagCullDistanceSq = 2500f * 2500f;
    private const string ForestResource = "BoscaliSummer.Fire.forestfire.bundle";

    private struct GroundSample
    {
        public bool Ok;
        public float Y;
        public Vector3 Normal;
    }

    private struct SnagRecord
    {
        public long CellKey;
        public float GlobalX;
        public float GlobalY;
        public float GlobalZ;
        public float BornShaderTime;
        public float Life;
        public uint Seed;
    }

    private sealed class BurnedCell
    {
        public long Key;
        public long ChunkKey;
        public FireFrontCell Cell;
        public float BornShaderTime;
        public float Life;
        public byte SeedByte;
        public Vector3 CenterPos;
        public Vector3 CenterNormal;
        public Vector2 CenterWorld;
        public Vector3[] InnerPos;
        public Vector3[] InnerNormal;
        public Vector2[] InnerWorld;
        public Vector3[] OuterPos;
        public Vector3[] OuterNormal;
        public Vector2[] OuterWorld;
        public bool SnagsAdded;
    }

    private sealed class BurnChunk
    {
        public long Key;
        public float OriginX;
        public float OriginZ;
        public GameObject Root;
        public Transform RootTransform;
        public Mesh GroundMesh;
        public MeshRenderer GroundRenderer;
        public GameObject SnagObject;
        public Mesh SnagMesh;
        public MeshRenderer SnagRenderer;
        public Vector3 GroundCenterLocal;
        public Vector3 SnagCenterLocal;
        public bool HasGround;
        public bool HasSnags;
        public bool GroundDirty;
        public bool SnagsDirty;
        public readonly List<long> CellKeys = new List<long>(16);
        public readonly List<SnagRecord> Snags = new List<SnagRecord>(32);
    }

    private readonly List<GameObject> marks = new List<GameObject>(MaximumScars);
    private int ringHead;
    private bool warnedUnavailable;

    private readonly Dictionary<long, BurnedCell> burnedCells = new Dictionary<long, BurnedCell>(MaximumForestCells);
    private readonly Queue<long> cellRing = new Queue<long>(MaximumForestCells);
    private readonly Dictionary<long, BurnChunk> chunks = new Dictionary<long, BurnChunk>(16);
    private readonly List<BurnChunk> dirtyGroundChunks = new List<BurnChunk>(8);
    private readonly List<BurnChunk> dirtySnagChunks = new List<BurnChunk>(8);
    private readonly Dictionary<long, GroundSample> groundProbes = new Dictionary<long, GroundSample>(1024);
    private readonly RaycastHit[] raycastHits = new RaycastHit[8];
    private float[] probeX = new float[32];
    private float[] probeZ = new float[32];
    private long[] batchKeys = new long[32];
    private RaycastRequest[] batchRequests = new RaycastRequest[32];
    private RaycastHit[] batchHits = new RaycastHit[32];
    private readonly Func<long, bool> hasBurnedCell;

    private readonly List<Vector3> buildVertices = new List<Vector3>(512);
    private readonly List<Vector3> buildNormals = new List<Vector3>(512);
    private readonly List<Color32> buildColors = new List<Color32>(512);
    private readonly List<Vector2> buildUv0 = new List<Vector2>(512);
    private readonly List<Vector2> buildUv2 = new List<Vector2>(512);
    private readonly List<int> buildTriangles = new List<int>(1024);

    private Material forestMaterial;
    private Material snagMaterial;
    private bool forestShaderSearched;

    public BurnScarPool()
    {
        hasBurnedCell = burnedCells.ContainsKey;
    }

    public void UpdateCulling(Camera camera)
    {
        if (camera == null || chunks.Count == 0) return;
        Vector3 position = camera.transform.position;

        foreach (BurnChunk chunk in chunks.Values)
        {
            if (chunk.Root == null) continue;
            Transform rootTransform = chunk.RootTransform != null ? chunk.RootTransform : chunk.Root.transform;
            if (chunk.GroundRenderer != null && chunk.HasGround)
            {
                Vector3 center = rootTransform.TransformPoint(chunk.GroundCenterLocal);
                bool near = (center - position).sqrMagnitude < ForestCullDistanceSq;
                if (chunk.GroundRenderer.enabled != near) chunk.GroundRenderer.enabled = near;
            }
            if (chunk.SnagRenderer != null && chunk.HasSnags)
            {
                Vector3 center = rootTransform.TransformPoint(chunk.SnagCenterLocal);
                bool near = (center - position).sqrMagnitude < SnagCullDistanceSq;
                if (chunk.SnagRenderer.enabled != near) chunk.SnagRenderer.enabled = near;
            }
        }
    }

    public void StampForest(GlobalPosition position, FireFrontCell cell, float bornShaderTime = 0f, float life = 90f, bool deferFlush = false)
    {
        if (GameManager.IsHeadless || cell == null || burnedCells.ContainsKey(cell.Key)) return;
        EnsureForestMaterials();
        if (forestMaterial == null) return;

        int cap = Mathf.Clamp(FxBus.Profile.FireScarCap, 32, MaximumForestCells);
        while (cellRing.Count >= cap)
        {
            long oldestKey = cellRing.Dequeue();
            EvictCell(oldestKey);
        }

        long chunkKey = Deterministic.CellKey(cell.Center.X, cell.Center.Z, ChunkSize);
        BurnChunk chunk = GetOrCreateChunk(chunkKey);
        if (chunk == null) return;

        float refLocalY = position.ToLocalPosition().y;
        float refGlobalY = position.y;
        int n = cell.Count;
        int probeCount = 1 + n * 4;
        EnsureProbeCapacity(probeCount);
        probeX[0] = cell.Center.X;
        probeZ[0] = cell.Center.Z;
        int pi = 1;
        for (int k = 0; k < n; k++)
        {
            FireFrontCell.Point a = cell.Vertices[k];
            FireFrontCell.Point b = cell.Vertices[(k + 1) % n];
            float midX = (a.X + b.X) * 0.5f;
            float midZ = (a.Z + b.Z) * 0.5f;

            probeX[pi] = cell.Center.X + a.X * InnerRingT; probeZ[pi++] = cell.Center.Z + a.Z * InnerRingT;
            probeX[pi] = cell.Center.X + midX * InnerRingT; probeZ[pi++] = cell.Center.Z + midZ * InnerRingT;
            probeX[pi] = cell.Center.X + a.X; probeZ[pi++] = cell.Center.Z + a.Z;
            probeX[pi] = cell.Center.X + midX; probeZ[pi++] = cell.Center.Z + midZ;
        }
        PrefetchGroundProbes(probeCount, refLocalY);

        ProbeGroundPoint(cell.Center.X, cell.Center.Z, refLocalY, refGlobalY, out float centerY, out Vector3 centerNormal);

        var innerPos = new Vector3[n * 2];
        var innerNorm = new Vector3[n * 2];
        var innerWorld = new Vector2[n * 2];
        var outerPos = new Vector3[n * 2];
        var outerNorm = new Vector3[n * 2];
        var outerWorld = new Vector2[n * 2];

        for (int k = 0; k < n; k++)
        {
            FireFrontCell.Point a = cell.Vertices[k];
            FireFrontCell.Point b = cell.Vertices[(k + 1) % n];
            float midX = (a.X + b.X) * 0.5f;
            float midZ = (a.Z + b.Z) * 0.5f;

            SampleRingPoint(chunk, cell.Center.X + a.X * InnerRingT, cell.Center.Z + a.Z * InnerRingT,
                refLocalY, refGlobalY, out innerPos[k * 2], out innerNorm[k * 2], out innerWorld[k * 2]);
            SampleRingPoint(chunk, cell.Center.X + midX * InnerRingT, cell.Center.Z + midZ * InnerRingT,
                refLocalY, refGlobalY, out innerPos[k * 2 + 1], out innerNorm[k * 2 + 1], out innerWorld[k * 2 + 1]);

            SampleRingPoint(chunk, cell.Center.X + a.X, cell.Center.Z + a.Z,
                refLocalY, refGlobalY, out outerPos[k * 2], out outerNorm[k * 2], out outerWorld[k * 2]);
            SampleRingPoint(chunk, cell.Center.X + midX, cell.Center.Z + midZ,
                refLocalY, refGlobalY, out outerPos[k * 2 + 1], out outerNorm[k * 2 + 1], out outerWorld[k * 2 + 1]);
        }

        uint seed = Deterministic.Hash(cell.X, cell.Z, SeedSalt);
        var record = new BurnedCell
        {
            Key = cell.Key,
            ChunkKey = chunkKey,
            Cell = cell,
            BornShaderTime = bornShaderTime,
            Life = Mathf.Max(life, 1f),
            SeedByte = (byte)(seed & 0xFF),
            CenterPos = new Vector3(cell.Center.X - chunk.OriginX, centerY, cell.Center.Z - chunk.OriginZ) + centerNormal * GroundLift,
            CenterNormal = centerNormal,
            CenterWorld = new Vector2(cell.Center.X, cell.Center.Z),
            InnerPos = innerPos,
            InnerNormal = innerNorm,
            InnerWorld = innerWorld,
            OuterPos = outerPos,
            OuterNormal = outerNorm,
            OuterWorld = outerWorld
        };

        burnedCells[cell.Key] = record;
        cellRing.Enqueue(cell.Key);
        chunk.CellKeys.Add(cell.Key);
        MarkGroundDirty(chunk);
        MarkNeighbourGroundDirty(cell);

        if (!deferFlush) FlushDirtyChunks();
    }

    public void AddBurntSnags(long cellKey, float[] xyzBuffer, int pointCount)
    {
        if (GameManager.IsHeadless || xyzBuffer == null || pointCount <= 0) return;
        if (!burnedCells.TryGetValue(cellKey, out BurnedCell cell) || cell.SnagsAdded) return;
        EnsureForestMaterials();
        if (snagMaterial == null) return;
        if (!chunks.TryGetValue(cell.ChunkKey, out BurnChunk chunk)) return;

        cell.SnagsAdded = true;
        float refLocalY = new GlobalPosition(cell.CenterWorld.x, cell.CenterPos.y, cell.CenterWorld.y).ToLocalPosition().y;
        float refGlobalY = cell.CenterPos.y;

        Span<float> pickedX = stackalloc float[MaximumSnagsPerCell];
        Span<float> pickedZ = stackalloc float[MaximumSnagsPerCell];
        int picked = 0;

        int stride = System.Math.Max(1, pointCount / (MaximumSnagsPerCell * 2));
        int offset = (int)(Deterministic.Hash(cell.Cell.X, cell.Cell.Z, 0x3a71) % (uint)pointCount);
        for (int step = 0; step < pointCount && picked < MaximumSnagsPerCell; step++)
        {
            int idx = (offset + step * stride) % pointCount;
            float tx = xyzBuffer[idx * 3];
            float tz = xyzBuffer[idx * 3 + 2];
            if (FireFrontCell.Locate(tx, tz) != cellKey) continue;

            bool tooClose = false;
            for (int p = 0; p < picked; p++)
            {
                float dx = tx - pickedX[p];
                float dz = tz - pickedZ[p];
                if (dx * dx + dz * dz < 27f) { tooClose = true; break; }
            }
            if (tooClose) continue;

            pickedX[picked] = tx;
            pickedZ[picked] = tz;
            picked++;
        }

        if (picked > 0)
        {
            EnsureProbeCapacity(picked);
            for (int p = 0; p < picked; p++)
            {
                probeX[p] = pickedX[p];
                probeZ[p] = pickedZ[p];
            }
            PrefetchGroundProbes(picked, refLocalY);
            for (int p = 0; p < picked; p++)
            {
                float tx = pickedX[p];
                float tz = pickedZ[p];
                ProbeGroundPoint(tx, tz, refLocalY, refGlobalY, out float gy, out _);
                chunk.Snags.Add(new SnagRecord
                {
                    CellKey = cellKey,
                    GlobalX = tx,
                    GlobalY = gy,
                    GlobalZ = tz,
                    BornShaderTime = cell.BornShaderTime,
                    Life = cell.Life,
                    Seed = Deterministic.Hash(Mathf.RoundToInt(tx * 2f), Mathf.RoundToInt(tz * 2f), SeedSalt)
                });
            }
            MarkSnagDirty(chunk);
        }
    }

    public void FlushDirtyChunks()
    {
        if (dirtyGroundChunks.Count > 0)
        {
            for (int i = 0; i < dirtyGroundChunks.Count; i++)
            {
                BurnChunk chunk = dirtyGroundChunks[i];
                if (chunk == null || !chunk.GroundDirty) continue;
                chunk.GroundDirty = false;
                RebuildGroundChunk(chunk);
            }
            dirtyGroundChunks.Clear();
        }

        if (dirtySnagChunks.Count > 0)
        {
            for (int i = 0; i < dirtySnagChunks.Count; i++)
            {
                BurnChunk chunk = dirtySnagChunks[i];
                if (chunk == null || !chunk.SnagsDirty) continue;
                chunk.SnagsDirty = false;
                RebuildSnagChunk(chunk);
            }
            dirtySnagChunks.Clear();
        }
    }

    public void Stamp(GlobalPosition position, float diameter)
    {
        if (GameManager.IsHeadless || diameter <= 0f) return;

        if (!TerrainProbeCache.TryProbe(position, out GlobalPosition ground, out Vector3 normal)) return;

        GameObject mark = Acquire();
        if (mark == null) return;
        if (!mark.TryGetComponent<DecalProjector>(out var projector)) return;
        projector.enabled = true;

        Vector3 forward = -normal;
        Vector3 up = Vector3.ProjectOnPlane(Vector3.up, forward);
        if (up.sqrMagnitude < 0.01f) up = Vector3.ProjectOnPlane(Vector3.forward, forward);
        uint seed = Deterministic.Hash(
            Mathf.RoundToInt(ground.x), Mathf.RoundToInt(ground.y),
            Mathf.RoundToInt(ground.z), SeedSalt);
        float roll = Deterministic.UnitFloat(seed) * 360f;
        mark.transform.SetPositionAndRotation(ground.ToLocalPosition(),
            Quaternion.AngleAxis(roll, forward) * Quaternion.LookRotation(forward, up));
        float depth = Mathf.Clamp(diameter * 0.18f, 1.6f, 6f);
        projector.size = new Vector3(diameter, diameter, depth);
        projector.renderingLayerMask = ~0u;
        projector.startAngleFade = 45f;
        projector.endAngleFade = 70f;
        projector.fadeFactor = 1f;
        projector.drawDistance = 4000f;

        Material scorch = ScorchDecalMaterialResolver.Resolve();
        if (scorch != null) projector.material = scorch;
    }

    public void Clear()
    {
        for (int i = 0; i < marks.Count; i++)
            if (marks[i] != null) UnityEngine.Object.Destroy(marks[i]);
        marks.Clear();

        foreach (BurnChunk chunk in chunks.Values)
        {
            if (chunk.GroundMesh != null) UnityEngine.Object.Destroy(chunk.GroundMesh);
            if (chunk.SnagMesh != null) UnityEngine.Object.Destroy(chunk.SnagMesh);
            if (chunk.Root != null) UnityEngine.Object.Destroy(chunk.Root);
        }
        chunks.Clear();
        burnedCells.Clear();
        cellRing.Clear();
        dirtyGroundChunks.Clear();
        dirtySnagChunks.Clear();
        groundProbes.Clear();

        if (forestMaterial != null) UnityEngine.Object.Destroy(forestMaterial);
        forestMaterial = null;
        if (snagMaterial != null) UnityEngine.Object.Destroy(snagMaterial);
        snagMaterial = null;
        AssetStore.ReleaseBundle(ForestResource, true);
        forestShaderSearched = false;
        ringHead = 0;
        warnedUnavailable = false;
        ScorchDecalMaterialResolver.ResetForScene();
    }

    private void EnsureForestMaterials()
    {
        if (forestShaderSearched) return;
        forestShaderSearched = true;

        Shader surfaceShader = Shader.Find("Boscali/ForestBurnSurface");
        Shader snagShader = Shader.Find("Boscali/ForestBurnSnag");
        AssetBundle forestBundle = null;

        if (surfaceShader == null || snagShader == null)
            forestBundle = AssetStore.Bundle(ForestResource, 1024 * 1024);

        if (surfaceShader == null && forestBundle != null)
            surfaceShader = forestBundle.LoadAsset<Shader>("Assets/ForestBurnSurface.shader");
        if (snagShader == null && forestBundle != null)
            snagShader = forestBundle.LoadAsset<Shader>("Assets/ForestBurnSnag.shader");

        if (surfaceShader != null)
            forestMaterial = new Material(surfaceShader) { name = "Forest ash surface" };
        if (snagShader != null)
            snagMaterial = new Material(snagShader) { name = "Forest burnt snags" };
    }

    private BurnChunk GetOrCreateChunk(long chunkKey)
    {
        if (chunks.TryGetValue(chunkKey, out BurnChunk existing)) return existing;
        if (Datum.origin == null) return null;

        int cx = (int)(chunkKey >> 32);
        int cz = (int)chunkKey;
        float originX = (cx + 0.5f) * ChunkSize;
        float originZ = (cz + 0.5f) * ChunkSize;

        var root = new GameObject("BoscaliSummer.BurnChunk");
        root.transform.SetParent(Datum.origin, false);
        root.transform.localPosition = new Vector3(originX, 0f, originZ);
        root.transform.localRotation = Quaternion.identity;

        MeshFilter groundFilter = root.AddComponent<MeshFilter>();
        MeshRenderer groundRenderer = root.AddComponent<MeshRenderer>();
        var groundMesh = new Mesh { name = "Forest burn chunk" };
        groundFilter.sharedMesh = groundMesh;
        groundRenderer.sharedMaterial = forestMaterial;
        groundRenderer.shadowCastingMode = ShadowCastingMode.Off;
        groundRenderer.receiveShadows = true;
        groundRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        groundRenderer.enabled = false;

        GameObject snagObject = null;
        Mesh snagMesh = null;
        MeshRenderer snagRenderer = null;
        if (snagMaterial != null)
        {
            snagObject = new GameObject("Snags");
            snagObject.transform.SetParent(root.transform, false);
            snagObject.transform.localPosition = Vector3.zero;
            snagObject.transform.localRotation = Quaternion.identity;
            MeshFilter snagFilter = snagObject.AddComponent<MeshFilter>();
            snagRenderer = snagObject.AddComponent<MeshRenderer>();
            snagMesh = new Mesh { name = "Forest burnt snags" };
            snagFilter.sharedMesh = snagMesh;
            snagRenderer.sharedMaterial = snagMaterial;
            snagRenderer.shadowCastingMode = ShadowCastingMode.Off;
            snagRenderer.receiveShadows = true;
            snagRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            snagRenderer.enabled = false;
        }

        var chunk = new BurnChunk
        {
            Key = chunkKey,
            OriginX = originX,
            OriginZ = originZ,
            Root = root,
            RootTransform = root.transform,
            GroundMesh = groundMesh,
            GroundRenderer = groundRenderer,
            SnagObject = snagObject,
            SnagMesh = snagMesh,
            SnagRenderer = snagRenderer
        };
        chunks[chunkKey] = chunk;
        return chunk;
    }

    private void EvictCell(long cellKey)
    {
        if (!burnedCells.TryGetValue(cellKey, out BurnedCell cell)) return;
        burnedCells.Remove(cellKey);

        if (chunks.TryGetValue(cell.ChunkKey, out BurnChunk chunk))
        {
            chunk.CellKeys.Remove(cellKey);
            MarkGroundDirty(chunk);
            for (int i = chunk.Snags.Count - 1; i >= 0; i--)
            {
                if (chunk.Snags[i].CellKey != cellKey) continue;
                chunk.Snags.RemoveAt(i);
                MarkSnagDirty(chunk);
            }
        }
        MarkNeighbourGroundDirty(cell.Cell);
    }

    private void MarkNeighbourGroundDirty(FireFrontCell cell)
    {
        for (int e = 0; e < cell.Count; e++)
        {
            if (!burnedCells.TryGetValue(cell.Neighbours[e], out BurnedCell neighbour)) continue;
            if (chunks.TryGetValue(neighbour.ChunkKey, out BurnChunk neighbourChunk))
                MarkGroundDirty(neighbourChunk);
        }
    }

    private void MarkGroundDirty(BurnChunk chunk)
    {
        if (chunk.GroundDirty) return;
        chunk.GroundDirty = true;
        dirtyGroundChunks.Add(chunk);
    }

    private void MarkSnagDirty(BurnChunk chunk)
    {
        if (chunk.SnagsDirty) return;
        chunk.SnagsDirty = true;
        dirtySnagChunks.Add(chunk);
    }

    private void SampleRingPoint(
        BurnChunk chunk, float gx, float gz, float refLocalY, float refGlobalY,
        out Vector3 localPos, out Vector3 normal, out Vector2 worldXZ)
    {
        ProbeGroundPoint(gx, gz, refLocalY, refGlobalY, out float gy, out normal);
        localPos = new Vector3(gx - chunk.OriginX, gy, gz - chunk.OriginZ) + normal * GroundLift;
        worldXZ = new Vector2(gx, gz);
    }

    private void EnsureProbeCapacity(int needed)
    {
        if (probeX.Length >= needed) return;
        int next = probeX.Length;
        while (next < needed) next <<= 1;
        probeX = new float[next];
        probeZ = new float[next];
        batchKeys = new long[next];
        batchRequests = new RaycastRequest[next];
        batchHits = new RaycastHit[next];
    }

    private void PrefetchGroundProbes(int count, float refLocalY)
    {
        if (count <= 0) return;
        if (groundProbes.Count + count > MaximumGroundProbes) groundProbes.Clear();
        int pending = 0;
        for (int i = 0; i < count; i++)
        {
            float gx = probeX[i];
            float gz = probeZ[i];
            int qx = Mathf.RoundToInt(gx / GroundProbeResolution);
            int qz = Mathf.RoundToInt(gz / GroundProbeResolution);
            long probeKey = ((long)qx << 32) ^ (uint)qz;
            if (groundProbes.ContainsKey(probeKey)) continue;
            bool dup = false;
            for (int j = 0; j < pending; j++)
            {
                if (batchKeys[j] == probeKey) { dup = true; break; }
            }
            if (dup) continue;
            Vector3 local = new GlobalPosition(gx, 0f, gz).ToLocalPosition();
            local.y = refLocalY + 60f;
            batchKeys[pending] = probeKey;
            batchRequests[pending] = new RaycastRequest(
                local, Vector3.down, 140f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
            pending++;
        }
        if (pending == 0) return;

        BatchRaycastService.ExecuteBatch(batchRequests.AsSpan(0, pending), batchHits.AsSpan(0, pending));
        float seaFloor = Datum.LocalSeaY - 0.5f;
        for (int i = 0; i < pending; i++)
        {
            RaycastHit hit = batchHits[i];
            if (hit.collider == null)
            {
                groundProbes[batchKeys[i]] = default;
                continue;
            }
            if (!(hit.collider is TerrainCollider)) continue;
            float delta = hit.point.y - refLocalY;
            if (delta < -22f || delta > 14f || hit.normal.y < 0.3f || hit.point.y < seaFloor) continue;
            groundProbes[batchKeys[i]] = new GroundSample
            {
                Ok = true,
                Y = hit.point.ToGlobalPosition().y,
                Normal = hit.normal.normalized
            };
        }
    }

    private void ProbeGroundPoint(
        float gx, float gz, float refLocalY, float refGlobalY,
        out float gy, out Vector3 normal)
    {
        int qx = Mathf.RoundToInt(gx / GroundProbeResolution);
        int qz = Mathf.RoundToInt(gz / GroundProbeResolution);
        long probeKey = ((long)qx << 32) ^ (uint)qz;

        if (groundProbes.TryGetValue(probeKey, out GroundSample cached))
        {
            gy = cached.Ok ? cached.Y : refGlobalY;
            normal = cached.Ok ? cached.Normal : Vector3.up;
            return;
        }

        Vector3 local = new GlobalPosition(gx, 0f, gz).ToLocalPosition();
        local.y = refLocalY + 60f;
        int hitCount = Physics.RaycastNonAlloc(
            local, Vector3.down, raycastHits, 140f,
            PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);

        bool foundTerrain = false;
        float bestTerrainDist = float.MaxValue;
        float bestY = refGlobalY;
        Vector3 bestNormal = Vector3.up;
        bool foundFallback = false;
        float bestFallbackDist = float.MaxValue;
        float fallbackY = refGlobalY;
        Vector3 fallbackNormal = Vector3.up;

        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit hit = raycastHits[i];
            if (hit.collider == null) continue;
            float delta = hit.point.y - refLocalY;
            if (delta < -22f || delta > 14f || hit.normal.y < 0.3f) continue;
            if (hit.point.y < Datum.LocalSeaY - 0.5f) continue;

            float absDelta = Mathf.Abs(delta);
            if (hit.collider is TerrainCollider)
            {
                if (absDelta < bestTerrainDist)
                {
                    foundTerrain = true;
                    bestTerrainDist = absDelta;
                    bestY = hit.point.ToGlobalPosition().y;
                    bestNormal = hit.normal.normalized;
                }
            }
            else if (absDelta < bestFallbackDist)
            {
                foundFallback = true;
                bestFallbackDist = absDelta;
                fallbackY = hit.point.ToGlobalPosition().y;
                fallbackNormal = hit.normal.normalized;
            }
        }

        GroundSample sample = default;
        if (foundTerrain)
        {
            sample.Ok = true;
            sample.Y = bestY;
            sample.Normal = bestNormal;
        }
        else if (foundFallback)
        {
            sample.Ok = true;
            sample.Y = fallbackY;
            sample.Normal = fallbackNormal;
        }

        if (groundProbes.Count >= MaximumGroundProbes) groundProbes.Clear();
        groundProbes[probeKey] = sample;

        gy = sample.Ok ? sample.Y : refGlobalY;
        normal = sample.Ok ? sample.Normal : Vector3.up;
    }

    private void RebuildGroundChunk(BurnChunk chunk)
    {
        buildVertices.Clear();
        buildNormals.Clear();
        buildColors.Clear();
        buildUv0.Clear();
        buildUv2.Clear();
        buildTriangles.Clear();

        if (chunk.CellKeys.Count == 0)
        {
            chunk.GroundMesh.Clear();
            chunk.HasGround = false;
            if (chunk.GroundRenderer != null) chunk.GroundRenderer.enabled = false;
            return;
        }

        Vector3 boundsSum = Vector3.zero;
        for (int c = 0; c < chunk.CellKeys.Count; c++)
        {
            if (!burnedCells.TryGetValue(chunk.CellKeys[c], out BurnedCell cell)) continue;
            int n = cell.Cell.Count;
            int ringCount = n * 2;
            int baseVertex = buildVertices.Count;
            var clock = new Vector2(cell.BornShaderTime, cell.Life);

            buildVertices.Add(cell.CenterPos);
            buildNormals.Add(cell.CenterNormal);
            buildColors.Add(new Color32(255, cell.SeedByte, 0, 255));
            buildUv0.Add(cell.CenterWorld);
            buildUv2.Add(clock);
            boundsSum += cell.CenterPos;

            for (int k = 0; k < n; k++)
            {
                byte innerCornerWeight = BurnScarTopology.InnerCornerWeight(cell.Cell, k, hasBurnedCell);
                byte innerMidWeight = BurnScarTopology.InnerMidpointWeight(cell.Cell, k, hasBurnedCell);

                buildVertices.Add(cell.InnerPos[k * 2]);
                buildNormals.Add(cell.InnerNormal[k * 2]);
                buildColors.Add(new Color32(innerCornerWeight, cell.SeedByte, 0, 255));
                buildUv0.Add(cell.InnerWorld[k * 2]);
                buildUv2.Add(clock);

                buildVertices.Add(cell.InnerPos[k * 2 + 1]);
                buildNormals.Add(cell.InnerNormal[k * 2 + 1]);
                buildColors.Add(new Color32(innerMidWeight, cell.SeedByte, 0, 255));
                buildUv0.Add(cell.InnerWorld[k * 2 + 1]);
                buildUv2.Add(clock);
            }

            for (int k = 0; k < n; k++)
            {
                byte cornerWeight = BurnScarTopology.CornerWeight(cell.Cell, k, hasBurnedCell);
                byte midWeight = BurnScarTopology.EdgeMidpointWeight(cell.Cell, k, hasBurnedCell);

                buildVertices.Add(cell.OuterPos[k * 2]);
                buildNormals.Add(cell.OuterNormal[k * 2]);
                buildColors.Add(new Color32(cornerWeight, cell.SeedByte, 0, 255));
                buildUv0.Add(cell.OuterWorld[k * 2]);
                buildUv2.Add(clock);

                buildVertices.Add(cell.OuterPos[k * 2 + 1]);
                buildNormals.Add(cell.OuterNormal[k * 2 + 1]);
                buildColors.Add(new Color32(midWeight, cell.SeedByte, 0, 255));
                buildUv0.Add(cell.OuterWorld[k * 2 + 1]);
                buildUv2.Add(clock);
            }

            int innerStart = baseVertex + 1;
            int outerStart = innerStart + ringCount;
            for (int r = 0; r < ringCount; r++)
            {
                int nextR = (r + 1) % ringCount;
                buildTriangles.Add(baseVertex);
                buildTriangles.Add(innerStart + nextR);
                buildTriangles.Add(innerStart + r);

                buildTriangles.Add(innerStart + r);
                buildTriangles.Add(innerStart + nextR);
                buildTriangles.Add(outerStart + nextR);

                buildTriangles.Add(innerStart + r);
                buildTriangles.Add(outerStart + nextR);
                buildTriangles.Add(outerStart + r);
            }
        }

        chunk.GroundCenterLocal = boundsSum / Mathf.Max(1, chunk.CellKeys.Count);
        Mesh mesh = chunk.GroundMesh;
        mesh.Clear();
        mesh.SetVertices(buildVertices);
        mesh.SetNormals(buildNormals);
        mesh.SetColors(buildColors);
        mesh.SetUVs(0, buildUv0);
        mesh.SetUVs(1, buildUv2);
        mesh.SetTriangles(buildTriangles, 0, true);
        chunk.HasGround = buildVertices.Count > 0;
        if (chunk.GroundRenderer != null) chunk.GroundRenderer.enabled = chunk.HasGround;
    }

    private void RebuildSnagChunk(BurnChunk chunk)
    {
        if (chunk.SnagMesh == null) return;
        buildVertices.Clear();
        buildNormals.Clear();
        buildColors.Clear();
        buildUv0.Clear();
        buildUv2.Clear();
        buildTriangles.Clear();

        if (chunk.Snags.Count == 0)
        {
            chunk.SnagMesh.Clear();
            chunk.HasSnags = false;
            if (chunk.SnagRenderer != null) chunk.SnagRenderer.enabled = false;
            return;
        }

        Vector3 boundsSum = Vector3.zero;
        for (int i = 0; i < chunk.Snags.Count; i++)
        {
            SnagRecord snag = chunk.Snags[i];
            var basePos = new Vector3(snag.GlobalX - chunk.OriginX, snag.GlobalY - 0.18f, snag.GlobalZ - chunk.OriginZ);
            boundsSum += basePos + Vector3.up * 3f;
            AppendSnagGeometry(basePos, snag);
        }

        chunk.SnagCenterLocal = boundsSum / Mathf.Max(1, chunk.Snags.Count);
        Mesh mesh = chunk.SnagMesh;
        mesh.Clear();
        mesh.SetVertices(buildVertices);
        mesh.SetNormals(buildNormals);
        mesh.SetColors(buildColors);
        mesh.SetUVs(0, buildUv0);
        mesh.SetUVs(1, buildUv2);
        mesh.SetTriangles(buildTriangles, 0, true);
        chunk.HasSnags = buildVertices.Count > 0;
        if (chunk.SnagRenderer != null) chunk.SnagRenderer.enabled = chunk.HasSnags;
    }

    private void AppendSnagGeometry(Vector3 root, SnagRecord snag)
    {
        uint s = snag.Seed;
        float u0 = Deterministic.UnitFloat(s);
        float u1 = Deterministic.UnitFloat(s ^ 0x9e3779b9u);
        float u2 = Deterministic.UnitFloat(s ^ 0x85ebca6bu);
        float u3 = Deterministic.UnitFloat(s ^ 0xc2b2ae35u);

        float height = Mathf.Lerp(6.5f, 13.0f, u0);
        float baseRadius = Mathf.Lerp(0.26f, 0.42f, u1);
        float topRadius = Mathf.Lerp(0.07f, 0.14f, u2);
        float leanAngle = Mathf.Lerp(3f, 10f, u3) * Mathf.Deg2Rad;
        float leanYaw = u1 * Mathf.PI * 2f;
        Vector3 lean = new Vector3(Mathf.Cos(leanYaw) * Mathf.Sin(leanAngle), Mathf.Cos(leanAngle), Mathf.Sin(leanYaw) * Mathf.Sin(leanAngle));

        var worldXZ = new Vector2(snag.GlobalX, snag.GlobalZ);
        var clock = new Vector2(snag.BornShaderTime, snag.Life);

        const int Sides = 5;
        Vector3 midCenter = root + lean * (height * 0.45f);
        Vector3 topCenter = root + lean * height + new Vector3(lean.x * 0.2f, 0f, lean.z * 0.2f);
        float midRadius = Mathf.Lerp(baseRadius, topRadius, 0.48f);

        int baseStart = buildVertices.Count;
        AppendRing(root, baseRadius, leanYaw, Sides, new Color32(28, 25, 22, 255), worldXZ, clock);
        AppendRing(midCenter, midRadius, leanYaw + 0.18f, Sides, new Color32(34, 31, 29, 70), worldXZ, clock);
        AppendRing(topCenter, topRadius, leanYaw + 0.34f, Sides, new Color32(52, 48, 44, 0), worldXZ, clock);

        for (int r = 0; r < 2; r++)
        {
            int r0 = baseStart + r * Sides;
            int r1 = r0 + Sides;
            for (int k = 0; k < Sides; k++)
            {
                int nextK = (k + 1) % Sides;
                buildTriangles.Add(r0 + k);
                buildTriangles.Add(r1 + k);
                buildTriangles.Add(r1 + nextK);

                buildTriangles.Add(r0 + k);
                buildTriangles.Add(r1 + nextK);
                buildTriangles.Add(r0 + nextK);
            }
        }

        int branches = u2 > 0.45f ? 3 : 2;
        for (int b = 0; b < branches; b++)
        {
            float frac = 0.56f + b * 0.13f;
            Vector3 branchBase = Vector3.Lerp(root, topCenter, frac);
            float angle = leanYaw + b * 2.25f + u3 * 1.4f;
            Vector3 dir = new Vector3(Mathf.Cos(angle) * 0.82f, 0.57f, Mathf.Sin(angle) * 0.82f).normalized;
            float length = Mathf.Lerp(1.2f, 2.6f, Deterministic.UnitFloat(s ^ (uint)(b * 997 + 17)));
            AppendBranchStub(branchBase, dir, length, Mathf.Lerp(0.08f, 0.04f, frac), worldXZ, clock);
        }
    }

    private void AppendRing(
        Vector3 center, float radius, float phase, int sides, Color32 color, Vector2 worldXZ, Vector2 clock)
    {
        for (int k = 0; k < sides; k++)
        {
            float a = phase + k * (Mathf.PI * 2f / sides);
            var normal = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            buildVertices.Add(center + normal * radius);
            buildNormals.Add(normal);
            buildColors.Add(color);
            buildUv0.Add(worldXZ);
            buildUv2.Add(clock);
        }
    }

    private void AppendBranchStub(
        Vector3 origin, Vector3 dir, float length, float radius, Vector2 worldXZ, Vector2 clock)
    {
        Vector3 side = Vector3.Cross(dir, Vector3.up);
        if (side.sqrMagnitude < 0.01f) side = Vector3.right;
        side.Normalize();
        Vector3 up = Vector3.Cross(side, dir).normalized;

        int v0 = buildVertices.Count;
        var stubColor = new Color32(46, 43, 40, 0);
        Vector3 p0 = origin + side * radius;
        Vector3 p1 = origin - side * (radius * 0.6f) + up * (radius * 0.8f);
        Vector3 p2 = origin - side * (radius * 0.6f) - up * (radius * 0.8f);
        Vector3 tip = origin + dir * length;

        buildVertices.Add(p0); buildNormals.Add(side); buildColors.Add(stubColor); buildUv0.Add(worldXZ); buildUv2.Add(clock);
        buildVertices.Add(p1); buildNormals.Add(up); buildColors.Add(stubColor); buildUv0.Add(worldXZ); buildUv2.Add(clock);
        buildVertices.Add(p2); buildNormals.Add(-up); buildColors.Add(stubColor); buildUv0.Add(worldXZ); buildUv2.Add(clock);
        buildVertices.Add(tip); buildNormals.Add(dir); buildColors.Add(stubColor); buildUv0.Add(worldXZ); buildUv2.Add(clock);

        buildTriangles.Add(v0); buildTriangles.Add(v0 + 3); buildTriangles.Add(v0 + 1);
        buildTriangles.Add(v0 + 1); buildTriangles.Add(v0 + 3); buildTriangles.Add(v0 + 2);
        buildTriangles.Add(v0 + 2); buildTriangles.Add(v0 + 3); buildTriangles.Add(v0);
    }

    private GameObject Acquire()
    {
        int scarCap = Mathf.Clamp(FxBus.Profile.FireScarCap, 16, MaximumScars);
        if (marks.Count < scarCap)
        {
            GameObject prefab = GameAssets.i != null ? GameAssets.i.scorchMarkDecal : null;
            if (prefab == null)
            {
                if (!warnedUnavailable)
                {
                    warnedUnavailable = true;
                    Plugin.Logger.LogWarning(
                        "Ground burn scars unavailable: GameAssets.scorchMarkDecal is not loaded.");
                }
                return null;
            }
            GameObject created = UnityEngine.Object.Instantiate(prefab, Datum.origin, false);
            created.name = "BoscaliSummer.BurnScar";
            created.SetActive(true);
            marks.Add(created);
            return created;
        }
        GameObject oldest = marks[ringHead];
        ringHead = (ringHead + 1) % marks.Count;
        if (oldest != null) oldest.SetActive(true);
        return oldest;
    }
}
