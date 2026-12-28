using System;
using System.Collections.Generic;
using NuclearOption.Effects;
using NuclearOption.Networking;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Features.World.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>
/// Draws the repeated rocks, trees and buildings of the mod's maps by GPU instancing with levels of detail, removes those a
/// blast clears, and falls back to merged meshes.
/// </summary>
[DefaultExecutionOrder(9)]
internal sealed class MapSceneryInstances : MonoBehaviour
{
    private static readonly int PositionsId = Shader.PropertyToID("_SceneryPositions");
    private static readonly int PosesId = Shader.PropertyToID("_SceneryPoses");
    private static readonly int VisibleId = Shader.PropertyToID("_SceneryVisible");
    private static readonly int WorldOffsetId = Shader.PropertyToID("_SceneryWorldOffset");
    private static readonly int CullVisible0Id = Shader.PropertyToID("_SceneryVisible0");
    private static readonly int CullVisible1Id = Shader.PropertyToID("_SceneryVisible1");
    private static readonly int CullVisible2Id = Shader.PropertyToID("_SceneryVisible2");
    private static readonly int FrustumPlanesId = Shader.PropertyToID("_FrustumPlanes");
    private static readonly int CamPosId = Shader.PropertyToID("_CamPos");
    private static readonly int CullWorldOffsetId = Shader.PropertyToID("_WorldOffset");
    private static readonly int InstanceCountId = Shader.PropertyToID("_InstanceCount");
    private static readonly int MeshRadiusId = Shader.PropertyToID("_MeshRadius");
    private static readonly int MaxDistanceSqId = Shader.PropertyToID("_MaxDistanceSq");
    private static readonly int NearBandSqId = Shader.PropertyToID("_NearBandSq");
    private static readonly int MidBandSqId = Shader.PropertyToID("_MidBandSq");
    private static readonly int ShadowPadId = Shader.PropertyToID("_ShadowPad");

    private const int IndirectArgsByteStride = 20;

    private sealed class Buffers : IDisposable
    {
        public GraphicsBuffer Positions;
        public GraphicsBuffer Poses;
        public GraphicsBuffer Visible0, Visible1, Visible2;
        public MaterialPropertyBlock Props0, Props1, Props2;
        public RenderParams Render0, Render1, Render2;
        public int ArgSlot0, ArgSlot1, ArgSlot2;
        public bool InView, Draw0, Draw1, Draw2;

        public void Dispose()
        {
            Positions?.Dispose();
            Poses?.Dispose();
            Visible0?.Dispose();
            Visible1?.Dispose();
            Visible2?.Dispose();
        }
    }

    private readonly List<MapScenery.PlacementBatch> batches = new List<MapScenery.PlacementBatch>();
    private readonly Plane[] planes = new Plane[6];
    private readonly Vector4[] planeVectors = new Vector4[6];
    private GraphicsBuffer arguments;
    private uint[] argumentData;
    private CommandBuffer commands;
    private Buffers[] uploaded;
    private ComputeShader cullShader;
    private int kernelSingle, kernelSplit, kernelLod3;
    private Vector3 lastOrigin = new Vector3(float.NaN, float.NaN, float.NaN);
    private bool fallback;
    private bool fallbackPending;
    private readonly List<Mesh> fallbackMeshes = new List<Mesh>();
    private Vector3[][] workingPositions;
    private bool[][] clearedInstances;
    private GameObject fallbackRoot;
    private bool subscribedBlast;

    internal static bool IsSupported => !GameManager.IsHeadless && DetailRenderer.IsSupported()
        && SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing
        && GameAssets.i != null && GameAssets.i.FrustumCullingCompute != null;

    internal int InstanceCount { get; private set; }
    internal bool Ready { get; private set; }

    internal void Configure(MapScenery.PlacementBatch batch)
    {
        if (batch.Mesh == null || batch.Material == null || batch.Positions.Length == 0 || batch.Positions.Length != batch.Poses.Length)
            throw new ArgumentException("An instanced scenery batch needs a mesh, material and matching positions and poses.");
        batches.Add(batch);
        if (!batch.Beyond) InstanceCount += batch.Positions.Length;
    }

    private void OnEnable()
    {
        if (!subscribedBlast)
        {
            Sa74ControlState.SceneryBlastCleared += OnSceneryBlastCleared;
            subscribedBlast = true;
        }
    }

    private void OnSceneryBlastCleared(Vector3 globalPos, float radiusM)
    {
        if (radiusM <= 0f || !float.IsFinite(radiusM) || !float.IsFinite(globalPos.x + globalPos.z)) return;
        float r2 = radiusM * radiusM;

        bool anyNew = false;
        if (clearedInstances == null || clearedInstances.Length != batches.Count)
        {
            clearedInstances = new bool[batches.Count][];
            workingPositions = new Vector3[batches.Count][];
        }

        for (int b = 0; b < batches.Count; b++)
        {
            MapScenery.PlacementBatch batch = batches[b];
            Bounds bounds = batch.Bounds;
            float dxB = Mathf.Max(0f, Mathf.Abs(globalPos.x - bounds.center.x) - bounds.extents.x);
            float dzB = Mathf.Max(0f, Mathf.Abs(globalPos.z - bounds.center.z) - bounds.extents.z);
            if (dxB * dxB + dzB * dzB > r2) continue;

            Vector3[] src = batch.Positions;
            bool[] flags = clearedInstances[b];
            Vector3[] work = workingPositions[b];
            bool dirty = false;

            for (int i = 0; i < src.Length; i++)
            {
                if (flags != null && flags[i]) continue;
                float dx = src[i].x - globalPos.x;
                float dz = src[i].z - globalPos.z;
                if (dx * dx + dz * dz > r2) continue;

                if (flags == null)
                {
                    flags = clearedInstances[b] = new bool[src.Length];
                    work = workingPositions[b] = (Vector3[])src.Clone();
                }
                flags[i] = true;
                work[i] = new Vector3(0f, -1e9f, 0f);
                dirty = true;
            }

            if (dirty)
            {
                anyNew = true;
                if (!fallback && uploaded != null && b < uploaded.Length && uploaded[b] != null && uploaded[b].Positions != null)
                    uploaded[b].Positions.SetData(work);
            }
        }

        if (anyNew && fallback && fallbackRoot != null)
        {
            Destroy(fallbackRoot);
            fallbackRoot = null;
            DestroyFallbackMeshes();
            fallbackPending = true;
        }
    }

    private void LateUpdate()
    {
        if (InstanceCount == 0 || GameManager.IsHeadless || NetworkManagerNuclearOption.IsLoadingScene) return;
        if (fallback)
        {
            if (fallbackPending)
            {
                fallbackPending = false;
                CreateFallback();
            }
            return;
        }
        CameraStateManager cameraState = SceneSingleton<CameraStateManager>.i;
        Camera camera = cameraState != null ? cameraState.mainCamera : null;
        if (camera == null) camera = Camera.main;
        if (camera == null || CaveView.Buried(camera)) return;

        try
        {
            if (uploaded == null) Upload();
            CullAndDraw(camera);
            Ready = true;
        }
        catch (Exception exception)
        {
            Release();
            fallback = true;
            fallbackPending = true;
            Debug.LogWarning("[Maps] GPU scenery fell back to merged meshes. " + exception.Message, this);
        }
    }

    private DetailRenderer.RendererOffsets Offsets(int index)
    {
        return new DetailRenderer.RendererOffsets((uint)(index * DetailRenderer.RendererOffsets.STRIDE_PER_RENDERER),
            argumentData, arguments);
    }

    private void Upload()
    {
        if (!IsSupported) throw new InvalidOperationException("The game's tree culler is unavailable.");
        cullShader = MapKitCatalog.InstanceCullShader;
        if (cullShader != null)
        {
            kernelSingle = cullShader.FindKernel("CSCullSingle");
            kernelSplit = cullShader.FindKernel("CSCullSplit");
            kernelLod3 = cullShader.FindKernel("CSCullLod3");
            UploadCustomCull();
        }
        else
        {
            UploadFallbackCull();
        }
        commands = new CommandBuffer { name = "Map scenery culling" };
        lastOrigin = new Vector3(float.NaN, float.NaN, float.NaN);
    }

    private void UploadCustomCull()
    {
        int totalSlots = 0;
        for (int i = 0; i < batches.Count; i++)
        {
            MapScenery.PlacementBatch b = batches[i];
            totalSlots += b.MidMesh != null && b.FarMesh != null ? 3 : b.FarMesh != null ? 2 : 1;
        }
        arguments = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, totalSlots, IndirectArgsByteStride)
        { name = "MapSceneryArguments" };
        var args = new GraphicsBuffer.IndirectDrawIndexedArgs[totalSlots];
        uploaded = new Buffers[batches.Count];
        int slot = 0;
        for (int i = 0; i < batches.Count; i++)
        {
            MapScenery.PlacementBatch batch = batches[i];
            if (batch.Material == null || !batch.Material.shader.isSupported)
                throw new InvalidOperationException("An instanced scenery shader is unavailable.");
            int count = batch.Positions.Length;
            var gpu = new Buffers();
            uploaded[i] = gpu;
            gpu.Positions = new GraphicsBuffer(GraphicsBuffer.Target.Structured, count, 12) { name = "MapSceneryPositions" };
            gpu.Poses = new GraphicsBuffer(GraphicsBuffer.Target.Structured, count, 16) { name = "MapSceneryPoses" };
            Vector3[] posData = workingPositions != null && i < workingPositions.Length && workingPositions[i] != null
                ? workingPositions[i] : batch.Positions;
            gpu.Positions.SetData(posData);
            gpu.Poses.SetData(batch.Poses);

            gpu.Visible0 = new GraphicsBuffer(GraphicsBuffer.Target.Structured | GraphicsBuffer.Target.Append, count, 4)
            { name = "MapSceneryVisible0" };
            gpu.ArgSlot0 = slot++;
            args[gpu.ArgSlot0] = DrawArgsFor(batch.Mesh);
            gpu.Props0 = CreateProps(gpu.Positions, gpu.Poses, gpu.Visible0);
            gpu.Render0 = CreateRenderParams(batch.Material, gpu.Props0, batch.CastShadows);

            if (batch.MidMesh != null && batch.FarMesh != null)
            {
                gpu.Visible1 = new GraphicsBuffer(GraphicsBuffer.Target.Structured | GraphicsBuffer.Target.Append, count, 4)
                { name = "MapSceneryVisible1" };
                gpu.ArgSlot1 = slot++;
                args[gpu.ArgSlot1] = DrawArgsFor(batch.MidMesh);
                gpu.Props1 = CreateProps(gpu.Positions, gpu.Poses, gpu.Visible1);
                gpu.Render1 = CreateRenderParams(batch.Material, gpu.Props1, false);

                gpu.Visible2 = new GraphicsBuffer(GraphicsBuffer.Target.Structured | GraphicsBuffer.Target.Append, count, 4)
                { name = "MapSceneryVisible2" };
                gpu.ArgSlot2 = slot++;
                args[gpu.ArgSlot2] = DrawArgsFor(batch.FarMesh);
                gpu.Props2 = CreateProps(gpu.Positions, gpu.Poses, gpu.Visible2);
                gpu.Render2 = CreateRenderParams(batch.Material, gpu.Props2, false);
            }
            else if (batch.FarMesh != null)
            {
                gpu.Visible1 = new GraphicsBuffer(GraphicsBuffer.Target.Structured | GraphicsBuffer.Target.Append, count, 4)
                { name = "MapSceneryVisible1" };
                gpu.ArgSlot1 = slot++;
                args[gpu.ArgSlot1] = DrawArgsFor(batch.FarMesh);
                gpu.Props1 = CreateProps(gpu.Positions, gpu.Poses, gpu.Visible1);
                gpu.Render1 = CreateRenderParams(batch.Material, gpu.Props1, false);
            }
        }
        arguments.SetData(args);
    }

    private void UploadFallbackCull()
    {
        int stride = DetailRenderer.RendererOffsets.BYTE_STRIDE;
        int records = batches.Count * DetailRenderer.RendererOffsets.STRIDE_PER_RENDERER;
        arguments = new GraphicsBuffer(GraphicsBuffer.Target.Structured | GraphicsBuffer.Target.IndirectArguments, records, stride)
        { name = "MapSceneryArguments" };
        argumentData = new uint[records * DetailRenderer.RendererOffsets.INT_STRIDE];
        uploaded = new Buffers[batches.Count];
        for (int i = 0; i < batches.Count; i++)
        {
            MapScenery.PlacementBatch batch = batches[i];
            if (batch.Material == null || !batch.Material.shader.isSupported)
                throw new InvalidOperationException("An instanced scenery shader is unavailable.");
            int count = batch.Positions.Length;
            var gpu = new Buffers();
            uploaded[i] = gpu;
            gpu.Positions = new GraphicsBuffer(GraphicsBuffer.Target.Structured, count, 12) { name = "MapSceneryPositions" };
            gpu.Poses = new GraphicsBuffer(GraphicsBuffer.Target.Structured, count, 16) { name = "MapSceneryPoses" };
            gpu.Visible0 = new GraphicsBuffer(GraphicsBuffer.Target.Structured | GraphicsBuffer.Target.Append, count, 4)
            { name = "MapSceneryVisible" };
            Vector3[] posData = workingPositions != null && i < workingPositions.Length && workingPositions[i] != null
                ? workingPositions[i] : batch.Positions;
            gpu.Positions.SetData(posData);
            gpu.Poses.SetData(batch.Poses);

            gpu.Props0 = CreateProps(gpu.Positions, gpu.Poses, gpu.Visible0);
            gpu.Render0 = CreateRenderParams(batch.Material, gpu.Props0, batch.CastShadows);

            DetailRenderer.RendererOffsets offsets = Offsets(i);
            offsets.Set(offsets.GroupCount_1().Stride, new GroupCount
            {
                groupX = ((uint)count + 63u) / 64u, groupY = 1u, groupZ = 1u, total = (uint)count,
            });
            offsets.Set(offsets.DrawArgs().Stride, DrawArgsFor(batch.Mesh));
        }
        arguments.SetData(argumentData);
    }

    private static GraphicsBuffer.IndirectDrawIndexedArgs DrawArgsFor(Mesh mesh) => new GraphicsBuffer.IndirectDrawIndexedArgs
    {
        indexCountPerInstance = mesh.GetIndexCount(0),
        startIndex = mesh.GetIndexStart(0),
        baseVertexIndex = mesh.GetBaseVertex(0),
    };

    private static MaterialPropertyBlock CreateProps(GraphicsBuffer positions, GraphicsBuffer poses, GraphicsBuffer visible)
    {
        var props = new MaterialPropertyBlock();
        props.SetBuffer(PositionsId, positions);
        props.SetBuffer(PosesId, poses);
        props.SetBuffer(VisibleId, visible);
        return props;
    }

    private RenderParams CreateRenderParams(Material material, MaterialPropertyBlock props, bool castShadows) => new RenderParams(material)
    {
        matProps = props,
        layer = gameObject.layer,
        camera = null,
        receiveShadows = true,
        shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off,
    };

    private void CullAndDraw(Camera camera)
    {
        Vector3 origin = Datum.originPosition;
        Vector3 cameraPosition = camera.transform.position;
        GeometryUtility.CalculateFrustumPlanes(camera, planes);
        for (int i = 0; i < planes.Length; i++)
        {
            Vector3 normal = planes[i].normal;
            planeVectors[i] = new Vector4(normal.x, normal.y, normal.z, planes[i].distance);
        }

        bool originChanged = origin != lastOrigin;
        if (originChanged)
        {
            lastOrigin = origin;
            for (int i = 0; i < uploaded.Length; i++)
            {
                Buffers gpu = uploaded[i];
                gpu.Props0.SetVector(WorldOffsetId, origin);
                gpu.Props1?.SetVector(WorldOffsetId, origin);
                gpu.Props2?.SetVector(WorldOffsetId, origin);
            }
        }

        if (cullShader != null) CullAndDrawCustom(origin, cameraPosition, SceneryCells.Zoom(camera.fieldOfView));
        else CullAndDrawFallback(origin, cameraPosition);
    }

    private void CullAndDrawCustom(Vector3 origin, Vector3 cameraPosition, float zoom)
    {
        commands.Clear();
        commands.SetComputeVectorArrayParam(cullShader, FrustumPlanesId, planeVectors);
        commands.SetComputeVectorParam(cullShader, CamPosId, cameraPosition);
        commands.SetComputeVectorParam(cullShader, CullWorldOffsetId, origin);

        for (int i = 0; i < batches.Count; i++)
        {
            MapScenery.PlacementBatch batch = batches[i];
            Buffers gpu = uploaded[i];
            Bounds bounds = batch.Bounds;
            bounds.center += origin;
            float horizon = batch.Horizon * zoom + batch.Radius;
            float maxDist = batch.Horizon > 0f && !batch.Beyond ? horizon : batch.Distance + batch.Radius;
            float nearBand = batch.Beyond ? horizon : batch.NearRange * zoom, nearBandSq = nearBand * nearBand;
            float sqrDist = bounds.SqrDistance(cameraPosition);
            gpu.InView = sqrDist <= maxDist * maxDist && GeometryUtility.TestPlanesAABB(planes, bounds);
            if (!gpu.InView) continue;

            int count = batch.Positions.Length;
            int groupsX = (count + 63) >> 6;
            float shadowPad = batch.CastShadows && sqrDist <= 2500f * 2500f ? 30f : 0f;
            commands.SetComputeIntParam(cullShader, InstanceCountId, count);
            commands.SetComputeFloatParam(cullShader, MeshRadiusId, batch.Radius);
            commands.SetComputeFloatParam(cullShader, MaxDistanceSqId, maxDist * maxDist);

            if (gpu.Visible2 != null)
            {
                float midBandSq = batch.MidRange * batch.MidRange * zoom * zoom;
                if (sqrDist <= nearBandSq)
                {
                    commands.SetComputeFloatParam(cullShader, ShadowPadId, shadowPad);
                    commands.SetComputeFloatParam(cullShader, NearBandSqId, nearBandSq);
                    commands.SetComputeFloatParam(cullShader, MidBandSqId, midBandSq);
                    commands.SetBufferCounterValue(gpu.Visible0, 0u);
                    commands.SetBufferCounterValue(gpu.Visible1, 0u);
                    commands.SetBufferCounterValue(gpu.Visible2, 0u);
                    commands.SetComputeBufferParam(cullShader, kernelLod3, PositionsId, gpu.Positions);
                    commands.SetComputeBufferParam(cullShader, kernelLod3, CullVisible0Id, gpu.Visible0);
                    commands.SetComputeBufferParam(cullShader, kernelLod3, CullVisible1Id, gpu.Visible1);
                    commands.SetComputeBufferParam(cullShader, kernelLod3, CullVisible2Id, gpu.Visible2);
                    commands.DispatchCompute(cullShader, kernelLod3, groupsX, 1, 1);
                    commands.CopyCounterValue(gpu.Visible0, arguments, (uint)(gpu.ArgSlot0 * IndirectArgsByteStride + 4));
                    commands.CopyCounterValue(gpu.Visible1, arguments, (uint)(gpu.ArgSlot1 * IndirectArgsByteStride + 4));
                    commands.CopyCounterValue(gpu.Visible2, arguments, (uint)(gpu.ArgSlot2 * IndirectArgsByteStride + 4));
                    gpu.Render0.worldBounds = bounds;
                    gpu.Render1.worldBounds = bounds;
                    gpu.Render2.worldBounds = bounds;
                    gpu.Draw0 = true;
                    gpu.Draw1 = true;
                    gpu.Draw2 = true;
                }
                else if (sqrDist <= midBandSq)
                {
                    DispatchSplit(gpu.Positions, gpu.Visible1, gpu.ArgSlot1, ref gpu.Render1,
                        gpu.Visible2, gpu.ArgSlot2, ref gpu.Render2, bounds, midBandSq, 0f, groupsX);
                    gpu.Draw0 = false;
                    gpu.Draw1 = true;
                    gpu.Draw2 = true;
                }
                else
                {
                    DispatchSingle(gpu.Positions, gpu.Visible2, gpu.ArgSlot2, ref gpu.Render2, bounds, 0f, groupsX);
                    gpu.Draw0 = false;
                    gpu.Draw1 = false;
                    gpu.Draw2 = true;
                }
            }
            else if (gpu.Visible1 != null)
            {
                if (sqrDist <= nearBandSq)
                {
                    DispatchSplit(gpu.Positions, gpu.Visible0, gpu.ArgSlot0, ref gpu.Render0,
                        gpu.Visible1, gpu.ArgSlot1, ref gpu.Render1, bounds, nearBandSq, shadowPad, groupsX);
                    gpu.Draw0 = !batch.Beyond;
                    gpu.Draw1 = true;
                    gpu.Draw2 = false;
                }
                else
                {
                    DispatchSingle(gpu.Positions, gpu.Visible1, gpu.ArgSlot1, ref gpu.Render1, bounds, 0f, groupsX);
                    gpu.Draw0 = false;
                    gpu.Draw1 = true;
                    gpu.Draw2 = false;
                }
            }
            else
            {
                DispatchSingle(gpu.Positions, gpu.Visible0, gpu.ArgSlot0, ref gpu.Render0, bounds, shadowPad, groupsX);
                gpu.Draw0 = true;
                gpu.Draw1 = false;
                gpu.Draw2 = false;
            }
        }
        Graphics.ExecuteCommandBuffer(commands);

        for (int i = 0; i < batches.Count; i++)
        {
            Buffers gpu = uploaded[i];
            if (!gpu.InView) continue;
            MapScenery.PlacementBatch batch = batches[i];
            if (gpu.Draw0) Graphics.RenderMeshIndirect(in gpu.Render0, batch.Mesh, arguments, 1, gpu.ArgSlot0);
            if (gpu.Draw1) Graphics.RenderMeshIndirect(in gpu.Render1, gpu.Visible2 != null ? batch.MidMesh : batch.FarMesh, arguments, 1, gpu.ArgSlot1);
            if (gpu.Draw2) Graphics.RenderMeshIndirect(in gpu.Render2, batch.FarMesh, arguments, 1, gpu.ArgSlot2);
        }
    }

    private void DispatchSingle(GraphicsBuffer positions, GraphicsBuffer visible, int argSlot,
        ref RenderParams render, Bounds bounds, float shadowPad, int groupsX)
    {
        commands.SetComputeFloatParam(cullShader, ShadowPadId, shadowPad);
        commands.SetBufferCounterValue(visible, 0u);
        commands.SetComputeBufferParam(cullShader, kernelSingle, PositionsId, positions);
        commands.SetComputeBufferParam(cullShader, kernelSingle, CullVisible0Id, visible);
        commands.DispatchCompute(cullShader, kernelSingle, groupsX, 1, 1);
        commands.CopyCounterValue(visible, arguments, (uint)(argSlot * IndirectArgsByteStride + 4));
        render.worldBounds = bounds;
    }

    private void DispatchSplit(GraphicsBuffer positions, GraphicsBuffer visible0, int argSlot0, ref RenderParams render0,
        GraphicsBuffer visible1, int argSlot1, ref RenderParams render1, Bounds bounds, float nearBandSq, float shadowPad, int groupsX)
    {
        commands.SetComputeFloatParam(cullShader, ShadowPadId, shadowPad);
        commands.SetComputeFloatParam(cullShader, NearBandSqId, nearBandSq);
        commands.SetBufferCounterValue(visible0, 0u);
        commands.SetBufferCounterValue(visible1, 0u);
        commands.SetComputeBufferParam(cullShader, kernelSplit, PositionsId, positions);
        commands.SetComputeBufferParam(cullShader, kernelSplit, CullVisible0Id, visible0);
        commands.SetComputeBufferParam(cullShader, kernelSplit, CullVisible1Id, visible1);
        commands.DispatchCompute(cullShader, kernelSplit, groupsX, 1, 1);
        commands.CopyCounterValue(visible0, arguments, (uint)(argSlot0 * IndirectArgsByteStride + 4));
        commands.CopyCounterValue(visible1, arguments, (uint)(argSlot1 * IndirectArgsByteStride + 4));
        render0.worldBounds = bounds;
        render1.worldBounds = bounds;
    }

    private void CullAndDrawFallback(Vector3 origin, Vector3 cameraPosition)
    {
        commands.Clear();
        commands.SetGlobalVectorArray(ShaderGlobalManager.ID_Global_FrustumPlanes, planeVectors);
        commands.SetGlobalVector(ShaderGlobalManager.ID_Global_CameraPosition, cameraPosition);
        for (int i = 0; i < batches.Count; i++)
        {
            MapScenery.PlacementBatch batch = batches[i];
            Buffers gpu = uploaded[i];
            Bounds bounds = batch.Bounds;
            bounds.center += origin;
            float maxDist = batch.Distance + batch.Radius;
            gpu.InView = !batch.Beyond && bounds.SqrDistance(cameraPosition) <= maxDist * maxDist   // here the first batch draws all of them
                && GeometryUtility.TestPlanesAABB(planes, bounds);
            if (!gpu.InView) continue;

            DetailRenderer.RendererOffsets offsets = Offsets(i);
            ComputeFrustumCulling.RunCull(commands,
                ComputeFrustumCulling.RunFlags.UseGlobal | ComputeFrustumCulling.RunFlags.UseIndex,
                offsets.GroupCount_1(), gpu.Positions, gpu.Visible0, batch.Radius, maxDist);
            commands.CopyCounterValue(gpu.Visible0, arguments, offsets.DrawArgs().InstanceCount().Byte);
            gpu.Render0.worldBounds = bounds;
        }
        Graphics.ExecuteCommandBuffer(commands);
        for (int i = 0; i < batches.Count; i++)
        {
            Buffers gpu = uploaded[i];
            if (gpu.InView)
                Graphics.RenderMeshIndirect(in gpu.Render0, batches[i].Mesh, arguments, 1, (int)Offsets(i).DrawArgs().Stride);
        }
    }

    private void CreateFallback()
    {
        const float cellSize = 2560f;
        var cells = new Dictionary<(int x, int z, char range, Material material), List<CombineInstance>>();
        for (int b = 0; b < batches.Count; b++)
        {
            MapScenery.PlacementBatch batch = batches[b];
            if (batch.Mesh == null || batch.Fallback == null) continue;
            bool[] flags = clearedInstances != null && b < clearedInstances.Length ? clearedInstances[b] : null;
            char range = batch.Distance <= 3500f ? 's' : batch.Distance <= 12000f ? 'm' : 'l';
            for (int i = 0; i < batch.Positions.Length; i++)
            {
                if (flags != null && flags[i]) continue;
                Vector3 position = batch.Positions[i];
                int x = Mathf.FloorToInt(position.x / cellSize), z = Mathf.FloorToInt(position.z / cellSize);
                Vector3 origin = new Vector3((x + .5f) * cellSize, 0f, (z + .5f) * cellSize);
                Vector4 pose = batch.Poses[i];
                Quaternion rotation = Quaternion.Euler(0f, Mathf.Atan2(pose.z, pose.y) * Mathf.Rad2Deg, 0f);
                var key = (x, z, range, batch.Fallback);
                if (!cells.TryGetValue(key, out List<CombineInstance> pieces)) cells.Add(key, pieces = new List<CombineInstance>());
                pieces.Add(new CombineInstance
                {
                    mesh = batch.Mesh,
                    transform = Matrix4x4.TRS(position - origin, rotation, Vector3.one * pose.x),
                });
            }
        }

        var parent = new GameObject("Scenery fallback");
        fallbackRoot = parent;
        parent.SetActive(false);
        parent.transform.SetParent(transform, false);
        try
        {
            foreach (var cell in cells)
            {
                var (x, z, range, material) = cell.Key;
                var child = new GameObject($"{range}_{x}_{z}");
                child.transform.SetParent(parent.transform, false);
                child.transform.localPosition = new Vector3((x + .5f) * cellSize, 0f, (z + .5f) * cellSize);
                var mesh = new Mesh { name = "Merged scenery fallback", indexFormat = IndexFormat.UInt32 };
                fallbackMeshes.Add(mesh);
                mesh.CombineMeshes(cell.Value.ToArray(), true, true);
                mesh.RecalculateBounds();
                mesh.UploadMeshData(true);
                child.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer mr = child.AddComponent<MeshRenderer>();
                mr.sharedMaterial = material;
                if (range == 's') mr.shadowCastingMode = ShadowCastingMode.Off;
            }
            parent.AddComponent<MapSceneryCuller>();
            parent.SetActive(true);
        }
        catch (Exception exception)
        {
            Object.Destroy(parent);
            if (fallbackRoot == parent) fallbackRoot = null;
            DestroyFallbackMeshes();
            Debug.LogWarning("[Maps] Scenery fallback could not be drawn. " + exception.Message, this);
        }
    }

    private void OnDisable()
    {
        if (subscribedBlast)
        {
            Sa74ControlState.SceneryBlastCleared -= OnSceneryBlastCleared;
            subscribedBlast = false;
        }
        Release();
    }

    private void Release()
    {
        Ready = false;
        commands?.Dispose();
        commands = null;
        arguments?.Dispose();
        arguments = null;
        argumentData = null;
        if (uploaded != null)
            foreach (Buffers gpu in uploaded) gpu?.Dispose();
        uploaded = null;
    }

    private void OnDestroy()
    {
        if (subscribedBlast)
        {
            Sa74ControlState.SceneryBlastCleared -= OnSceneryBlastCleared;
            subscribedBlast = false;
        }
        Release();
        DestroyFallbackMeshes();
    }

    private void DestroyFallbackMeshes()
    {
        foreach (Mesh mesh in fallbackMeshes)
            if (mesh != null) Object.Destroy(mesh);
        fallbackMeshes.Clear();
    }
}
