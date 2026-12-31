using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Theater;
using BoscaliSummer.Features.Theater.Domain;
using BoscaliSummer.Features.Theater.Runtime;

namespace BoscaliSummer.Features.Theater.Visuals;

/// <summary>
/// Draws every trench line with GPU instancing and distance detail, settles the pieces onto the terrain a few per frame,
/// and on the host adds parapet colliders.
/// </summary>
internal sealed class TrenchInstancedRenderer : MonoBehaviour, ISceneService
{
    private const int MaxBatchSize = 1023;
    private const int SnapBatchSize = 32;
    private const int ParallelCullThreshold = 1024;
    private const int MaxCollidersPerLine = 20;
    private const float ShadowDistance = 350f;
    private const float SegmentBoundingRadius = 7.5f;

    private struct TrenchCullInput
    {
        public float3 GlobalPos;
        public float Radius;
        public int LineIndex;
        public int SegmentIndex;
    }

    private struct TrenchCullJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<TrenchCullInput> Inputs;
        [WriteOnly] public NativeArray<byte> Outputs;
        public float3 Origin;
        public float3 CamGlobal;
        public float NearSq;
        public float MidSq;
        public float FarSq;
        public float ShadowSq;
        public float4 P0;
        public float4 P1;
        public float4 P2;
        public float4 P3;
        public float4 P4;
        public float4 P5;

        public void Execute(int index)
        {
            TrenchCullInput input = Inputs[index];
            float3 d = input.GlobalPos - CamGlobal;
            float distSq = math.lengthsq(d);
            if (distSq > FarSq)
            {
                Outputs[index] = 0;
                return;
            }
            float3 localPos = input.GlobalPos + Origin;
            float negR = -input.Radius;
            if (math.dot(P0.xyz, localPos) + P0.w < negR ||
                math.dot(P1.xyz, localPos) + P1.w < negR ||
                math.dot(P2.xyz, localPos) + P2.w < negR ||
                math.dot(P3.xyz, localPos) + P3.w < negR ||
                math.dot(P4.xyz, localPos) + P4.w < negR ||
                math.dot(P5.xyz, localPos) + P5.w < negR)
            {
                Outputs[index] = 0;
                return;
            }
            int bucket;
            if (distSq < NearSq) bucket = distSq <= ShadowSq ? 0 : 1;
            else if (distSq < MidSq) bucket = 2;
            else bucket = 3;
            Outputs[index] = (byte)(bucket + 1);
        }
    }

    private struct SegmentInstance
    {
        public TrenchSegmentKind Kind;
        public TrenchTraceRole Role;
        public Vector3 GlobalPos;
        public Vector3 Forward;
        public Vector3 Scale;
        public Matrix4x4 LocalMatrix;
        public bool Snapped;
    }

    private sealed class LineVisual
    {
        public int Id;
        public TrenchLine Line;
        public Color EarthTint;
        public MaterialPropertyBlock EarthBlock;
        public Vector3 BoundsCenterGlobal;
        public float BoundsRadius;
        public SegmentInstance[] Segments = Array.Empty<SegmentInstance>();
        public int SegmentCount;
        public int NextSnapIndex;
        public GameObject ColliderRoot;
        public readonly List<BoxCollider> Colliders = new List<BoxCollider>(MaxCollidersPerLine);
        public readonly Dictionary<long, Vector4> GroundCache = new Dictionary<long, Vector4>(256);
    }

    private const int InitialLineCapacity = 8;
    private TrenchesSettings settings;
    private readonly List<LineVisual> lines = new List<LineVisual>(InitialLineCapacity);
    private readonly Dictionary<int, LineVisual> lineLookup = new Dictionary<int, LineVisual>(InitialLineCapacity);

    private PhysicsMaterial blastPass;
    private Vector3 lastOrigin;
    private bool hasOrigin;
    private float cachedNearDist = 600f;
    private float cachedFarDist = 12000f;

    // Preallocated segmentation scratch buffers (zero GC per rebuild)
    private readonly TrenchSegmentSpec[] segScratch = new TrenchSegmentSpec[TrenchCurveSegmenter.MaximumSegmentsPerLine];
    private readonly float[] traceX = new float[TrenchCurveSegmenter.MaximumResampledPoints];
    private readonly float[] traceY = new float[TrenchCurveSegmenter.MaximumResampledPoints];
    private readonly float[] traceZ = new float[TrenchCurveSegmenter.MaximumResampledPoints];
    private readonly float[] threatX = new float[TrenchCurveSegmenter.MaximumResampledPoints];
    private readonly float[] threatZ = new float[TrenchCurveSegmenter.MaximumResampledPoints];
    private readonly float[] nodeX = new float[TrenchTraceMath.MaximumNodes];
    private readonly float[] nodeZ = new float[TrenchTraceMath.MaximumNodes];
    private readonly float[] linkX = new float[TrenchTraceMath.MaximumLinkTraces + TrenchTraceMath.MaximumSpurTraces];
    private readonly float[] linkZ = new float[TrenchTraceMath.MaximumLinkTraces + TrenchTraceMath.MaximumSpurTraces];
    private readonly float[] sapHeadX = new float[TrenchTraceMath.MaximumSpurTraces];
    private readonly float[] sapHeadZ = new float[TrenchTraceMath.MaximumSpurTraces];

    // Preallocated GPU instancing batch buffers: [kind, bucket] where bucket: 0=LOD0-shadow, 1=LOD0-noshadow, 2=LOD1, 3=LOD2
    private const int BucketCount = 4;
    private readonly Matrix4x4[,][] sharedBatches = new Matrix4x4[TrenchCurveSegmenter.KindCount, BucketCount][];
    private readonly int[,] sharedCounts = new int[TrenchCurveSegmenter.KindCount, BucketCount];
    private readonly Matrix4x4[,][] earthBatches = new Matrix4x4[TrenchCurveSegmenter.KindCount, BucketCount][];
    private readonly int[,] earthCounts = new int[TrenchCurveSegmenter.KindCount, BucketCount];
    private readonly Plane[] frustumPlanes = new Plane[6];
    private readonly RaycastRequest[] snapRequests = new RaycastRequest[SnapBatchSize];
    private readonly RaycastHit[] snapHits = new RaycastHit[SnapBatchSize];
    private readonly int[] snapLineIdx = new int[SnapBatchSize];
    private readonly int[] snapSegIdx = new int[SnapBatchSize];
    private readonly List<int> visibleLinesScratch = new List<int>(InitialLineCapacity);
    private NativeArray<TrenchCullInput> cullInputs;
    private NativeArray<byte> cullOutputs;
    private JobHandle cullHandle;
    private bool hasPendingCull;
    private RenderParams cachedRenderParams;
    private bool hasRenderParams;
    private Bounds frameWorldBounds;

    public int DrawCallCount { get; private set; }
    public int VisibleSegmentCount { get; private set; }

    public void Configure(TrenchesSettings config)
    {
        UnsubscribeSettings();
        settings = config;
        if (settings != null)
        {
            settings.LODDistanceNear.SettingChanged += OnLodSettingChanged;
            settings.LODDistanceFar.SettingChanged += OnLodSettingChanged;
        }
        RefreshLodDistances();
    }

    private void OnLodSettingChanged(object sender, EventArgs args) => RefreshLodDistances();

    private void RefreshLodDistances()
    {
        cachedNearDist = settings != null ? settings.LODDistanceNear.Value : 600f;
        cachedFarDist = settings != null ? settings.LODDistanceFar.Value : 12000f;
    }

    private void UnsubscribeSettings()
    {
        if (settings == null) return;
        settings.LODDistanceNear.SettingChanged -= OnLodSettingChanged;
        settings.LODDistanceFar.SettingChanged -= OnLodSettingChanged;
    }

    public void ResetForScene()
    {
        DisposeCullBuffers();
        for (int i = 0; i < lines.Count; i++)
        {
            DestroyColliders(lines[i]);
        }
        lines.Clear();
        lineLookup.Clear();
        if (blastPass != null)
        {
            Destroy(blastPass);
            blastPass = null;
        }
        hasOrigin = false;
        lastOrigin = Vector3.zero;
        DrawCallCount = 0;
        VisibleSegmentCount = 0;
        TrenchKitAssets.ResetForScene();
    }

    private void CompletePendingCull()
    {
        if (!hasPendingCull) return;
        cullHandle.Complete();
        hasPendingCull = false;
    }

    private void EnsureCullCapacity(int needed)
    {
        if (cullInputs.IsCreated && cullOutputs.IsCreated &&
            cullInputs.Length >= needed && cullOutputs.Length >= needed)
            return;

        CompletePendingCull();
        int capacity = 256;
        while (capacity < needed && capacity < (1 << 20)) capacity <<= 1;
        if (cullInputs.IsCreated) cullInputs.Dispose();
        if (cullOutputs.IsCreated) cullOutputs.Dispose();
        cullInputs = new NativeArray<TrenchCullInput>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        cullOutputs = new NativeArray<byte>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
    }

    private void DisposeCullBuffers()
    {
        CompletePendingCull();
        if (cullInputs.IsCreated) cullInputs.Dispose();
        if (cullOutputs.IsCreated) cullOutputs.Dispose();
        cullInputs = default;
        cullOutputs = default;
        visibleLinesScratch.Clear();
    }

    private void OnDestroy()
    {
        UnsubscribeSettings();
        settings = null;
        ResetForScene();
    }

    public void SetLine(TrenchLine line, Color earthTint)
    {
        if (line == null || line.Curve == null || line.Curve.Length < 2) return;

        if (!lineLookup.TryGetValue(line.Id, out LineVisual visual))
        {
            visual = new LineVisual
            {
                Id = line.Id,
                EarthBlock = new MaterialPropertyBlock(),
            };
            lines.Add(visual);
            lineLookup.Add(line.Id, visual);
        }

        visual.Line = line;
        visual.EarthTint = earthTint;
        visual.EarthBlock.SetColor(Core.Effects.ShaderIds.BaseColor, earthTint);
        visual.EarthBlock.SetColor(Core.Effects.ShaderIds.Color, earthTint);
        visual.BoundsCenterGlobal = line.Center;
        visual.BoundsRadius = Mathf.Max(40f, line.Radius + 60f);

        int total = BuildSegments(line, visual);
        visual.SegmentCount = total;
        visual.NextSnapIndex = 0;

        Vector3 origin = Datum.origin != null ? Datum.originPosition : Vector3.zero;
        hasOrigin = true;
        lastOrigin = origin;

        if (visual.Segments.Length < total)
            visual.Segments = new SegmentInstance[Mathf.NextPowerOfTwo(Mathf.Max(32, total))];

        for (int i = 0; i < total; i++)
        {
            TrenchSegmentSpec spec = segScratch[i];
            var pos = new Vector3(spec.X, spec.Y, spec.Z);
            var fwd = new Vector3(spec.ForwardX, 0f, spec.ForwardZ);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            else fwd.Normalize();

            Vector3 normal = Vector3.up;
            bool snapped = false;
            if (TryCachedGround(visual.GroundCache, pos.x, pos.z, out float cachedY, out Vector3 cachedNormal))
            {
                pos.y = cachedY;
                normal = cachedNormal;
                snapped = true;
            }

            Quaternion rot = SlopeAlignedRotation(fwd, normal);
            var scale = new Vector3(1f, 1f, spec.LengthScale);
            var inst = new SegmentInstance
            {
                Kind = spec.Kind,
                Role = spec.Role,
                GlobalPos = pos,
                Forward = fwd,
                Scale = scale,
                LocalMatrix = Matrix4x4.TRS(pos + origin, rot, scale),
                Snapped = snapped,
            };
            visual.Segments[i] = inst;
        }

        RebuildColliders(visual);
    }

    public void SyncLineState(TrenchLine line)
    {
        if (line == null) return;
        if (!lineLookup.TryGetValue(line.Id, out LineVisual visual)) return;
        visual.Line = line;
        UpdateColliderStates(visual);
    }

    public void RemoveLine(int lineId)
    {
        if (!lineLookup.TryGetValue(lineId, out LineVisual visual)) return;
        lineLookup.Remove(lineId);
        lines.Remove(visual);
        DestroyColliders(visual);
    }

    private void LateUpdate()
    {
        DrawCallCount = 0;
        VisibleSegmentCount = 0;
        if (lines.Count == 0) return;

        if (Datum.origin == null) return;
        Vector3 origin = Datum.originPosition;
        if (!hasOrigin || origin != lastOrigin)
        {
            hasOrigin = true;
            lastOrigin = origin;
            UpdateAllLocalTranslations(origin);
        }

        SnapNextBatch(origin);

        if (Application.isBatchMode || GameManager.IsHeadless || !SystemInfo.supportsInstancing) return;
        if (!TrenchKitAssets.EnsureLoaded()) return;

        Camera cam = ViewCamera();
        if (cam == null) return;

        float nearDist = cachedNearDist;
        float farDist = cachedFarDist;
        float midDist = Mathf.Max(nearDist * 2f, farDist * 0.22f);

        float nearSq = nearDist * nearDist;
        float midSq = midDist * midDist;
        float farSq = farDist * farDist;
        float shadowSq = ShadowDistance * ShadowDistance;

        Vector3 camLocal = cam.transform.position;
        Vector3 camGlobal = camLocal - origin;
        frameWorldBounds = new Bounds(camLocal, Vector3.one * 200000f);
        GeometryUtility.CalculateFrustumPlanes(cam, frustumPlanes);

        ClearCountMatrix(sharedCounts);
        visibleLinesScratch.Clear();
        int totalSegments = 0;

        for (int l = 0; l < lines.Count; l++)
        {
            LineVisual visual = lines[l];
            if (visual.SegmentCount == 0) continue;

            float maxLineDist = farDist + visual.BoundsRadius;
            if ((visual.BoundsCenterGlobal - camGlobal).sqrMagnitude > maxLineDist * maxLineDist) continue;
            if (!SphereInFrustum(visual.BoundsCenterGlobal + origin, visual.BoundsRadius)) continue;

            visibleLinesScratch.Add(l);
            totalSegments += visual.SegmentCount;
        }

        if (totalSegments == 0) return;

        // Group visible lines by EarthTint so all lines sharing a faction tint batch into one earth flush.
        for (int a = 1; a < visibleLinesScratch.Count; a++)
        {
            int idx = visibleLinesScratch[a];
            uint key = TintKey(lines[idx].EarthTint);
            int b = a - 1;
            while (b >= 0 && TintKey(lines[visibleLinesScratch[b]].EarthTint) > key)
            {
                visibleLinesScratch[b + 1] = visibleLinesScratch[b];
                b--;
            }
            visibleLinesScratch[b + 1] = idx;
        }

        if (totalSegments >= ParallelCullThreshold)
        {
            EnsureCullCapacity(totalSegments);
            int write = 0;
            for (int v = 0; v < visibleLinesScratch.Count; v++)
            {
                int li = visibleLinesScratch[v];
                LineVisual visual = lines[li];
                for (int i = 0; i < visual.SegmentCount; i++)
                {
                    cullInputs[write++] = new TrenchCullInput
                    {
                        GlobalPos = visual.Segments[i].GlobalPos,
                        Radius = SegmentBoundingRadius,
                        LineIndex = li,
                        SegmentIndex = i,
                    };
                }
            }

            var job = new TrenchCullJob
            {
                Inputs = cullInputs.GetSubArray(0, write),
                Outputs = cullOutputs.GetSubArray(0, write),
                Origin = origin,
                CamGlobal = camGlobal,
                NearSq = nearSq,
                MidSq = midSq,
                FarSq = farSq,
                ShadowSq = shadowSq,
                P0 = PlaneToFloat4(frustumPlanes[0]),
                P1 = PlaneToFloat4(frustumPlanes[1]),
                P2 = PlaneToFloat4(frustumPlanes[2]),
                P3 = PlaneToFloat4(frustumPlanes[3]),
                P4 = PlaneToFloat4(frustumPlanes[4]),
                P5 = PlaneToFloat4(frustumPlanes[5]),
            };
            hasPendingCull = true;
            cullHandle = job.Schedule(write, 32);
            try { cullHandle.Complete(); }
            finally { hasPendingCull = false; }

            MaterialPropertyBlock currentEarthBlock = null;
            uint currentTintKey = 0u;
            for (int k = 0; k < write; k++)
            {
                byte outCode = cullOutputs[k];
                if (outCode == 0) continue;

                TrenchCullInput input = cullInputs[k];
                LineVisual visual = lines[input.LineIndex];
                uint key = TintKey(visual.EarthTint);
                if (currentEarthBlock == null)
                {
                    currentEarthBlock = visual.EarthBlock;
                    currentTintKey = key;
                    ClearCountMatrix(earthCounts);
                }
                else if (key != currentTintKey)
                {
                    FlushEarthForLine(currentEarthBlock);
                    currentEarthBlock = visual.EarthBlock;
                    currentTintKey = key;
                }

                int bucket = outCode - 1;
                ref SegmentInstance seg = ref visual.Segments[input.SegmentIndex];
                int kind = (int)seg.Kind;
                PushEarth(kind, bucket, ref seg.LocalMatrix, currentEarthBlock);
                PushShared(kind, bucket, ref seg.LocalMatrix);
                VisibleSegmentCount++;
            }
            if (currentEarthBlock != null) FlushEarthForLine(currentEarthBlock);
        }
        else
        {
            MaterialPropertyBlock currentEarthBlock = null;
            uint currentTintKey = 0u;
            for (int v = 0; v < visibleLinesScratch.Count; v++)
            {
                LineVisual visual = lines[visibleLinesScratch[v]];
                uint key = TintKey(visual.EarthTint);
                if (currentEarthBlock == null)
                {
                    currentEarthBlock = visual.EarthBlock;
                    currentTintKey = key;
                    ClearCountMatrix(earthCounts);
                }
                else if (key != currentTintKey)
                {
                    FlushEarthForLine(currentEarthBlock);
                    currentEarthBlock = visual.EarthBlock;
                    currentTintKey = key;
                }

                for (int i = 0; i < visual.SegmentCount; i++)
                {
                    ref SegmentInstance seg = ref visual.Segments[i];
                    float distSq = (seg.GlobalPos - camGlobal).sqrMagnitude;
                    if (distSq > farSq) continue;

                    Vector3 localPos = seg.GlobalPos + origin;
                    if (!SphereInFrustum(localPos, SegmentBoundingRadius)) continue;

                    int bucket;
                    if (distSq < nearSq) bucket = distSq <= shadowSq ? 0 : 1;
                    else if (distSq < midSq) bucket = 2;
                    else bucket = 3;

                    int k = (int)seg.Kind;
                    PushEarth(k, bucket, ref seg.LocalMatrix, currentEarthBlock);
                    PushShared(k, bucket, ref seg.LocalMatrix);
                    VisibleSegmentCount++;
                }
            }
            if (currentEarthBlock != null) FlushEarthForLine(currentEarthBlock);
        }

        FlushSharedAll();
    }

    private static uint TintKey(Color color)
    {
        Color32 c = color;
        return ((uint)c.r << 24) | ((uint)c.g << 16) | ((uint)c.b << 8) | c.a;
    }

    private static float4 PlaneToFloat4(Plane p) => new float4(p.normal.x, p.normal.y, p.normal.z, p.distance);

    private void SnapNextBatch(Vector3 origin)
    {
        PhysicsMaterial terrainMat = GameAssets.i != null ? GameAssets.i.terrainMaterial : null;
        int pending = 0;
        for (int l = 0; l < lines.Count && pending < SnapBatchSize; l++)
        {
            LineVisual visual = lines[l];
            while (visual.NextSnapIndex < visual.SegmentCount && pending < SnapBatchSize)
            {
                int idx = visual.NextSnapIndex++;
                ref SegmentInstance seg = ref visual.Segments[idx];
                if (seg.Snapped) continue;

                if (TryCachedGround(visual.GroundCache, seg.GlobalPos.x, seg.GlobalPos.z, out float cachedY, out Vector3 cachedN))
                {
                    seg.GlobalPos.y = cachedY;
                    seg.LocalMatrix = Matrix4x4.TRS(seg.GlobalPos + origin, SlopeAlignedRotation(seg.Forward, cachedN), seg.Scale);
                    seg.Snapped = true;
                    continue;
                }

                if (terrainMat == null)
                {
                    seg.Snapped = true;
                    continue;
                }

                Vector3 rayOrigin = new GlobalPosition(seg.GlobalPos.x, 5000f, seg.GlobalPos.z).ToLocalPosition();
                snapRequests[pending] = new RaycastRequest(
                    rayOrigin, Vector3.down, 6000f, (int)PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
                snapLineIdx[pending] = l;
                snapSegIdx[pending] = idx;
                pending++;
            }
        }

        if (pending == 0) return;

        int hitCount = BatchRaycastService.ExecuteBatch(snapRequests.AsSpan(0, pending), snapHits.AsSpan(0, pending));
        for (int r = 0; r < pending; r++)
        {
            LineVisual visual = lines[snapLineIdx[r]];
            ref SegmentInstance seg = ref visual.Segments[snapSegIdx[r]];
            if (r < hitCount)
            {
                RaycastHit hit = snapHits[r];
                if (hit.collider != null && hit.collider.sharedMaterial == terrainMat)
                {
                    Vector3 ground = hit.point.ToGlobalPosition().AsVector3();
                    Vector3 normal = hit.normal;
                    seg.GlobalPos.y = ground.y;
                    seg.LocalMatrix = Matrix4x4.TRS(seg.GlobalPos + origin, SlopeAlignedRotation(seg.Forward, normal), seg.Scale);
                    CacheGround(visual.GroundCache, seg.GlobalPos.x, seg.GlobalPos.z, ground.y, normal);
                }
            }
            seg.Snapped = true;
        }
    }

    private void UpdateAllLocalTranslations(Vector3 origin)
    {
        for (int l = 0; l < lines.Count; l++)
        {
            LineVisual visual = lines[l];
            for (int i = 0; i < visual.SegmentCount; i++)
            {
                ref SegmentInstance seg = ref visual.Segments[i];
                Vector3 local = seg.GlobalPos + origin;
                seg.LocalMatrix.m03 = local.x;
                seg.LocalMatrix.m13 = local.y;
                seg.LocalMatrix.m23 = local.z;
            }
        }
    }

    private void PushEarth(int kind, int bucket, ref Matrix4x4 matrix, MaterialPropertyBlock block)
    {
        Matrix4x4[] buf = earthBatches[kind, bucket];
        if (buf == null) buf = earthBatches[kind, bucket] = new Matrix4x4[MaxBatchSize];
        int count = earthCounts[kind, bucket];
        buf[count++] = matrix;
        earthCounts[kind, bucket] = count;
        if (count == MaxBatchSize)
        {
            DrawKindBucket((TrenchSegmentKind)kind, bucket, buf, count, earthOnly: true, block);
            earthCounts[kind, bucket] = 0;
        }
    }

    private void PushShared(int kind, int bucket, ref Matrix4x4 matrix)
    {
        Matrix4x4[] buf = sharedBatches[kind, bucket];
        if (buf == null) buf = sharedBatches[kind, bucket] = new Matrix4x4[MaxBatchSize];
        int count = sharedCounts[kind, bucket];
        buf[count++] = matrix;
        sharedCounts[kind, bucket] = count;
        if (count == MaxBatchSize)
        {
            DrawKindBucket((TrenchSegmentKind)kind, bucket, buf, count, earthOnly: false, null);
            sharedCounts[kind, bucket] = 0;
        }
    }

    private void FlushEarthForLine(MaterialPropertyBlock block)
    {
        for (int k = 0; k < TrenchCurveSegmenter.KindCount; k++)
        for (int b = 0; b < BucketCount; b++)
        {
            int count = earthCounts[k, b];
            if (count == 0) continue;
            DrawKindBucket((TrenchSegmentKind)k, b, earthBatches[k, b], count, earthOnly: true, block);
            earthCounts[k, b] = 0;
        }
    }

    private void FlushSharedAll()
    {
        for (int k = 0; k < TrenchCurveSegmenter.KindCount; k++)
        for (int b = 0; b < BucketCount; b++)
        {
            int count = sharedCounts[k, b];
            if (count == 0) continue;
            DrawKindBucket((TrenchSegmentKind)k, b, sharedBatches[k, b], count, earthOnly: false, null);
            sharedCounts[k, b] = 0;
        }
    }

    private void DrawKindBucket(TrenchSegmentKind kind, int bucket, Matrix4x4[] matrices, int count,
        bool earthOnly, MaterialPropertyBlock block)
    {
        int lod = bucket == 0 || bucket == 1 ? 0 : (bucket == 2 ? 1 : 2);
        if (!TrenchKitAssets.TryGet(kind, lod, out Mesh mesh, out Material[] mats, out bool[] earthFlags)) return;

        ShadowCastingMode shadows = bucket == 0 ? ShadowCastingMode.On : ShadowCastingMode.Off;
        if (!hasRenderParams)
        {
            cachedRenderParams = new RenderParams((Material)null)
            {
                receiveShadows = true,
                layer = 0,
                lightProbeUsage = LightProbeUsage.Off,
            };
            hasRenderParams = true;
        }
        RenderParams rp = cachedRenderParams;
        rp.shadowCastingMode = shadows;
        rp.matProps = block;
        rp.worldBounds = frameWorldBounds;
        int subCount = Math.Min(mesh.subMeshCount, mats.Length);
        for (int sub = 0; sub < subCount; sub++)
        {
            if (earthFlags[sub] != earthOnly) continue;
            Material mat = mats[sub];
            if (mat == null) continue;
            rp.material = mat;
            Graphics.RenderMeshInstanced(in rp, mesh, sub, matrices, count);
            DrawCallCount++;
        }
    }

    private int BuildSegments(TrenchLine line, LineVisual visual)
    {
        int seed = line.Id * 48611 ^ (line.OwnerHash != 0 ? line.OwnerHash : 17);
        int written = 0;

        int nodes = CopyPoints(line.Nodes, nodeX, nodeZ);
        int sapHeads = CollectSapHeads(line.Spurs, sapHeadX, sapHeadZ);
        int linkAttaches = CollectLinkAttachments(line.Links, line.Spurs, linkX, linkZ);

        int fireCount = CopyTrace(line.Curve, line.Threat, traceX, traceY, traceZ, threatX, threatZ);
        if (fireCount >= 2)
        {
            written += TrenchCurveSegmenter.SegmentTrace(
                traceX, traceY, traceZ, fireCount, threatX, threatZ, fireCount,
                TrenchTraceRole.Fire, line.Stage, seed,
                nodeX, nodeZ, nodes, linkX, linkZ, linkAttaches, sapHeadX, sapHeadZ, sapHeads,
                segScratch, written);

            if (line.Stage >= TrenchStage.FireTrench)
            {
                written += TrenchCurveSegmenter.SegmentTrace(
                    traceX, traceY, traceZ, fireCount, threatX, threatZ, fireCount,
                    TrenchTraceRole.Wire, line.Stage, seed + 19,
                    null, null, 0, null, null, 0, sapHeadX, sapHeadZ, sapHeads,
                    segScratch, written);
            }
        }

        if (line.Support != null && line.Support.Length >= 2)
        {
            int count = CopyTrace(line.Support, line.Threat, traceX, traceY, traceZ, threatX, threatZ);
            written += TrenchCurveSegmenter.SegmentTrace(
                traceX, traceY, traceZ, count, threatX, threatZ, count,
                TrenchTraceRole.Support, line.Stage, seed + 37,
                null, null, 0, null, null, 0, null, null, 0,
                segScratch, written);
        }

        if (line.Redoubt != null && line.Redoubt.Length >= 2)
        {
            int count = CopyTrace(line.Redoubt, line.Threat, traceX, traceY, traceZ, threatX, threatZ);
            written += TrenchCurveSegmenter.SegmentTrace(
                traceX, traceY, traceZ, count, threatX, threatZ, count,
                TrenchTraceRole.Redoubt, line.Stage, seed + 73,
                null, null, 0, null, null, 0, null, null, 0,
                segScratch, written);
        }

        if (line.Links != null)
        {
            for (int l = 0; l < line.Links.Length; l++)
            {
                int count = CopyTrace(line.Links[l], null, traceX, traceY, traceZ, threatX, threatZ);
                if (count < 2) continue;
                written += TrenchCurveSegmenter.SegmentTrace(
                    traceX, traceY, traceZ, count, null, null, 0,
                    TrenchTraceRole.Link, line.Stage, seed + 101 + l * 13,
                    null, null, 0, null, null, 0, null, null, 0,
                    segScratch, written);
            }
        }

        if (line.Spurs != null)
        {
            for (int s = 0; s < line.Spurs.Length; s++)
            {
                int count = CopyTrace(line.Spurs[s], null, traceX, traceY, traceZ, threatX, threatZ);
                if (count < 2) continue;
                written += TrenchCurveSegmenter.SegmentTrace(
                    traceX, traceY, traceZ, count, null, null, 0,
                    TrenchTraceRole.Sap, line.Stage, seed + 211 + s * 17,
                    null, null, 0, null, null, 0, sapHeadX, sapHeadZ, sapHeads,
                    segScratch, written);
            }
        }

        return written;
    }

    private void RebuildColliders(LineVisual visual)
    {
        DestroyColliders(visual);
        bool isServer = NetworkSceneSingleton<Spawner>.i != null && NetworkSceneSingleton<Spawner>.i.IsServer;
        if (!isServer || visual.Line == null || visual.SegmentCount == 0 || Datum.origin == null) return;

        if (blastPass == null) blastPass = new PhysicsMaterial("TrenchParapet");

        visual.ColliderRoot = new GameObject("TrenchColliders_" + visual.Id);
        visual.ColliderRoot.transform.SetParent(Datum.origin, false);

        // Count fire-line segments to space colliders cleanly within MaxCollidersPerLine
        int fireSegments = 0;
        for (int i = 0; i < visual.SegmentCount; i++)
            if (visual.Segments[i].Role == TrenchTraceRole.Fire) fireSegments++;
        if (fireSegments == 0) return;

        int stride = Mathf.Max(1, fireSegments / MaxCollidersPerLine);
        float wallHeight = visual.Line.Stage >= TrenchStage.Support ? 1.4f : 1.15f;
        int fireIdx = 0;

        for (int i = 0; i < visual.SegmentCount && visual.Colliders.Count < MaxCollidersPerLine; i++)
        {
            ref SegmentInstance seg = ref visual.Segments[i];
            if (seg.Role != TrenchTraceRole.Fire) continue;
            bool isBay = seg.Kind == TrenchSegmentKind.FiringBay;
            bool take = isBay || (fireIdx % stride == 0);
            fireIdx++;
            if (!take) continue;

            Vector3 side = Vector3.Cross(Vector3.up, seg.Forward).normalized;
            float parapetOffset = isBay ? 1.95f : 1.05f;
            Vector3 centerGlobal = seg.GlobalPos + side * parapetOffset + Vector3.up * (wallHeight * 0.5f);

            var colGo = new GameObject("Parapet_" + i) { layer = PhysicsLayers.IgnoreRaycast };
            colGo.transform.SetParent(visual.ColliderRoot.transform, false);
            colGo.transform.SetLocalPositionAndRotation(
                new GlobalPosition(centerGlobal).ToLocalPosition(),
                Quaternion.LookRotation(seg.Forward, Vector3.up));
            var box = colGo.AddComponent<BoxCollider>();
            box.size = new Vector3(0.95f, wallHeight, TrenchCurveSegmenter.SegmentLength * seg.Scale.z);
            box.sharedMaterial = blastPass;
            box.enabled = !visual.Line.Overrun;
            visual.Colliders.Add(box);
        }
    }

    private static void UpdateColliderStates(LineVisual visual)
    {
        bool active = NetworkSceneSingleton<Spawner>.i != null && NetworkSceneSingleton<Spawner>.i.IsServer &&
            visual.Line != null && !visual.Line.Overrun;
        for (int i = 0; i < visual.Colliders.Count; i++)
            if (visual.Colliders[i] != null && visual.Colliders[i].enabled != active)
                visual.Colliders[i].enabled = active;
    }

    private static void DestroyColliders(LineVisual visual)
    {
        visual.Colliders.Clear();
        if (visual.ColliderRoot != null)
        {
            Destroy(visual.ColliderRoot);
            visual.ColliderRoot = null;
        }
    }

    private static int CopyTrace(Vector3[] points, Vector3[] threat, float[] outX, float[] outY, float[] outZ,
        float[] outTX, float[] outTZ)
    {
        if (points == null || points.Length < 2) return 0;
        int n = Math.Min(points.Length, outX.Length);
        for (int i = 0; i < n; i++)
        {
            outX[i] = points[i].x;
            outY[i] = points[i].y;
            outZ[i] = points[i].z;
            if (threat != null && threat.Length > 0 && outTX != null && outTZ != null)
            {
                Vector3 t = threat[Math.Min(i, threat.Length - 1)];
                outTX[i] = t.x;
                outTZ[i] = t.z;
            }
        }
        return n;
    }

    private static int CopyPoints(Vector3[] points, float[] outX, float[] outZ)
    {
        if (points == null || points.Length == 0) return 0;
        int n = Math.Min(points.Length, outX.Length);
        for (int i = 0; i < n; i++)
        {
            outX[i] = points[i].x;
            outZ[i] = points[i].z;
        }
        return n;
    }

    private static int CollectSapHeads(Vector3[][] spurs, float[] outX, float[] outZ)
    {
        if (spurs == null) return 0;
        int count = 0;
        for (int i = 0; i < spurs.Length && count < outX.Length; i++)
        {
            Vector3[] spur = spurs[i];
            if (spur == null || spur.Length == 0) continue;
            Vector3 head = spur[spur.Length - 1];
            outX[count] = head.x;
            outZ[count] = head.z;
            count++;
        }
        return count;
    }

    private static int CollectLinkAttachments(Vector3[][] links, Vector3[][] spurs, float[] outX, float[] outZ)
    {
        int count = 0;
        if (links != null)
        {
            for (int i = 0; i < links.Length && count < outX.Length; i++)
            {
                Vector3[] link = links[i];
                if (link == null || link.Length == 0) continue;
                outX[count] = link[0].x;
                outZ[count] = link[0].z;
                count++;
            }
        }
        if (spurs != null)
        {
            for (int i = 0; i < spurs.Length && count < outX.Length; i++)
            {
                Vector3[] spur = spurs[i];
                if (spur == null || spur.Length == 0) continue;
                outX[count] = spur[0].x;
                outZ[count] = spur[0].z;
                count++;
            }
        }
        return count;
    }

    private static Quaternion SlopeAlignedRotation(Vector3 forward, Vector3 normal)
    {
        Quaternion yaw = Quaternion.LookRotation(forward, Vector3.up);
        if (normal.sqrMagnitude < 0.01f) return yaw;
        Vector3 blended = Vector3.Slerp(Vector3.up, normal.normalized, 0.7f);
        return Quaternion.FromToRotation(Vector3.up, blended) * yaw;
    }

    private static long GroundKey(float x, float z)
        => ((long)Mathf.RoundToInt(x * 0.5f) << 32) ^ (uint)Mathf.RoundToInt(z * 0.5f);

    private static bool TryCachedGround(Dictionary<long, Vector4> cache, float x, float z,
        out float y, out Vector3 normal)
    {
        if (cache.TryGetValue(GroundKey(x, z), out Vector4 v))
        {
            y = v.x;
            normal = new Vector3(v.y, v.z, v.w);
            return true;
        }
        y = 0f;
        normal = Vector3.up;
        return false;
    }

    private static void CacheGround(Dictionary<long, Vector4> cache, float x, float z, float y, Vector3 normal)
    {
        if (cache.Count >= 1024) return;
        cache[GroundKey(x, z)] = new Vector4(y, normal.x, normal.y, normal.z);
    }

    private bool SphereInFrustum(Vector3 localCenter, float radius)
    {
        for (int p = 0; p < frustumPlanes.Length; p++)
            if (frustumPlanes[p].GetDistanceToPoint(localCenter) < -radius)
                return false;
        return true;
    }

    private static void ClearCountMatrix(int[,] counts)
        => Array.Clear(counts, 0, counts.Length);

    private static Camera ViewCamera()
    {
        CameraStateManager view = SceneSingleton<CameraStateManager>.i;
        if (view != null && view.mainCamera != null) return view.mainCamera;
        return Camera.main;
    }
}
