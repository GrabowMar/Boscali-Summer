// Ported from Hollow-TerrainSystem (https://github.com/SanielX/Hollow-TerrainSystem @43ef217), MIT, Copyright (c) 2024 Alex K.
using System;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

internal sealed class MapTerrainCull : IDisposable
{
    internal const int VisibleCap = 16384, WorkCap = 65536, Budget = 1800;
    private static readonly int StateId = Shader.PropertyToID("_State"), DispatchId = Shader.PropertyToID("_Dispatch"),
        ArgsId = Shader.PropertyToID("_Args"), WorkInId = Shader.PropertyToID("_WorkIn"), WorkOutId = Shader.PropertyToID("_WorkOut"),
        VisibleId = Shader.PropertyToID("_Visible"), SplitId = Shader.PropertyToID("_Split"), LodMapId = Shader.PropertyToID("_LodMap"),
        SeamsId = Shader.PropertyToID("_Seams"), DepthId = Shader.PropertyToID("_Depth"), WorkCapId = Shader.PropertyToID("_WorkCap"),
        VisibleCapId = Shader.PropertyToID("_VisibleCap"), CamPosId = Shader.PropertyToID("_CamPos"), SplitKId = Shader.PropertyToID("_SplitK"),
        PlanesId = Shader.PropertyToID("_Planes"), SunId = Shader.PropertyToID("_Sun"), SweepId = Shader.PropertyToID("_Sweep"),
        TreeId = Shader.PropertyToID("_BS_Tree"), NodesId = Shader.PropertyToID("_BS_Nodes"),
        DrawVisibleId = Shader.PropertyToID("_BS_Visible"), DrawSeamsId = Shader.PropertyToID("_BS_Seams"),
        OriginId = Shader.PropertyToID("_BS_Origin"), CullCameraId = Shader.PropertyToID("_BS_CullCamera");

    private readonly MapTerrain terrain;
    private readonly GraphicsBuffer state, dispatch, args, workA, workB, visible, split, lodMap, seams;
    private readonly CommandBuffer commands = new CommandBuffer { name = "Map terrain cull" };
    private readonly Plane[] planes = new Plane[6];
    private readonly Vector4[] planeVectors = new Vector4[6];
    private readonly Action<AsyncGPUReadbackRequest> feedbackHandler;
    private readonly bool isReflection;
    private readonly MapTerrainCull casters;   // the same ground once more for the shadow passes, only as far as shadows go
    private RenderParams render;
    internal readonly Camera Camera;
    internal int LastFrame;
    internal float PixelError = 2f, MaxPixelError = 2f;
    internal int Visible = -1, Overflow, Frames;
    internal double CullMs, CullMaxMs;

    internal MapTerrainCull(MapTerrain terrain, Camera camera, Material material, bool shadowsOnly = false)
    {
        this.terrain = terrain;
        Camera = camera;
        isReflection = camera.cameraType == CameraType.Reflection;
        feedbackHandler = Feedback;
        PixelError = MaxPixelError = isReflection ? 8f : 2f;
        const GraphicsBuffer.Target Structured = GraphicsBuffer.Target.Structured;
        state = new GraphicsBuffer(Structured, 1, 16) { name = "TerrainCullState" };
        dispatch = new GraphicsBuffer(Structured | GraphicsBuffer.Target.IndirectArguments, 2, 12) { name = "TerrainCullDispatch" };
        args = new GraphicsBuffer(Structured | GraphicsBuffer.Target.IndirectArguments, 1, GraphicsBuffer.IndirectDrawIndexedArgs.size) { name = "TerrainDrawArgs" };
        workA = new GraphicsBuffer(Structured, WorkCap, 8) { name = "TerrainWorkA" };
        workB = new GraphicsBuffer(Structured, WorkCap, 8) { name = "TerrainWorkB" };
        visible = new GraphicsBuffer(Structured, VisibleCap, 4) { name = "TerrainVisible" };
        split = new GraphicsBuffer(Structured, terrain.NodeCount, 4) { name = "TerrainSplit" };
        int side = 1 << terrain.MaxDepth;
        lodMap = new GraphicsBuffer(Structured, side * side, 4) { name = "TerrainLodMap" };
        seams = new GraphicsBuffer(Structured, VisibleCap, 4) { name = "TerrainSeams" };
        var props = new MaterialPropertyBlock();
        terrain.Bind(props);
        props.SetBuffer(DrawVisibleId, visible);
        props.SetBuffer(DrawSeamsId, seams);
        render = new RenderParams(material)
        {
            camera = camera,
            layer = PhysicsLayers.Statics,
            renderingLayerMask = 3,
            shadowCastingMode = shadowsOnly ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.Off,
            receiveShadows = true,
            matProps = props,
        };
        if (!isReflection && !shadowsOnly) casters = new MapTerrainCull(terrain, camera, material, true);
    }

    internal void Cull(ScriptableRenderContext context, Vector3 origin, Vector3 sun, float shadowDistance)
    {
        ComputeShader cs = terrain.Kernels;
        Vector3 camera = Camera.transform.position - origin;
        GeometryUtility.CalculateFrustumPlanes(Camera, planes);
        if (render.shadowCastingMode == ShadowCastingMode.ShadowsOnly)
            planes[5] = new Plane(-Camera.transform.forward, Camera.transform.position + Camera.transform.forward * shadowDistance);
        for (int i = 0; i < 6; i++)
        {
            Vector3 n = planes[i].normal;
            planeVectors[i] = new Vector4(n.x, n.y, n.z, planes[i].distance + Vector3.Dot(n, origin));
        }
        float sinSun = render.shadowCastingMode == ShadowCastingMode.Off ? 0f : -sun.y;   // what only throws a shadow into the picture is not drawn in it
        float splitK = TerrainQuadtree.SplitFactor(Camera.pixelHeight, Camera.fieldOfView, PixelError);

        commands.Clear();
        commands.SetComputeVectorParam(cs, TreeId, terrain.Tree);
        commands.SetComputeVectorParam(cs, CamPosId, camera);
        commands.SetComputeFloatParam(cs, SplitKId, splitK);
        commands.SetComputeVectorArrayParam(cs, PlanesId, planeVectors);
        commands.SetComputeVectorParam(cs, SunId, sinSun > .05f ? new Vector4(sun.x, sun.y, sun.z, 1f / sinSun) : Vector4.zero);
        commands.SetComputeVectorParam(cs, SweepId, new Vector4(terrain.LowestHeight, shadowDistance, 0f, 0f));
        commands.SetComputeIntParam(cs, WorkCapId, WorkCap);
        commands.SetComputeIntParam(cs, VisibleCapId, VisibleCap);

        int k = terrain.KernelReset;
        commands.SetComputeBufferParam(cs, k, StateId, state);
        commands.SetComputeBufferParam(cs, k, WorkOutId, workA);
        commands.SetComputeBufferParam(cs, k, DispatchId, dispatch);
        commands.SetComputeBufferParam(cs, k, ArgsId, args);
        commands.DispatchCompute(cs, k, 1, 1, 1);
        for (int d = 0; d <= terrain.MaxDepth; d++)
        {
            k = terrain.KernelSelect;
            commands.SetComputeIntParam(cs, DepthId, d);
            commands.SetComputeBufferParam(cs, k, StateId, state);
            commands.SetComputeBufferParam(cs, k, WorkInId, d % 2 == 0 ? workA : workB);
            commands.SetComputeBufferParam(cs, k, WorkOutId, d % 2 == 0 ? workB : workA);
            commands.SetComputeBufferParam(cs, k, VisibleId, visible);
            commands.SetComputeBufferParam(cs, k, SplitId, split);
            commands.SetComputeBufferParam(cs, k, NodesId, terrain.Nodes);
            commands.DispatchCompute(cs, k, dispatch, 0);
            k = terrain.KernelNext;
            commands.SetComputeBufferParam(cs, k, StateId, state);
            commands.SetComputeBufferParam(cs, k, DispatchId, dispatch);
            commands.SetComputeBufferParam(cs, k, ArgsId, args);
            commands.DispatchCompute(cs, k, 1, 1, 1);
        }
        k = terrain.KernelLodMap;
        commands.SetComputeBufferParam(cs, k, SplitId, split);
        commands.SetComputeBufferParam(cs, k, LodMapId, lodMap);
        int groups = Math.Max(1, (1 << terrain.MaxDepth) / 8);
        commands.DispatchCompute(cs, k, groups, groups, 1);
        k = terrain.KernelSeams;
        commands.SetComputeBufferParam(cs, k, StateId, state);
        commands.SetComputeBufferParam(cs, k, VisibleId, visible);
        commands.SetComputeBufferParam(cs, k, LodMapId, lodMap);
        commands.SetComputeBufferParam(cs, k, SeamsId, seams);
        commands.DispatchCompute(cs, k, dispatch, 12);
        if (casters != null) commands.RequestAsyncReadback(state, feedbackHandler);
        context.ExecuteCommandBuffer(commands);

        render.matProps.SetVector(OriginId, origin);
        render.matProps.SetVector(CullCameraId, new Vector4(camera.x, camera.y, camera.z, shadowDistance));
        render.worldBounds = new Bounds(origin + new Vector3(0f, terrain.MidHeight, 0f),
            new Vector3(terrain.MapMetres, terrain.HeightExtent, terrain.MapMetres));
        if (casters == null) return;
        casters.PixelError = PixelError;   // the shadow of the very triangles that are drawn
        casters.Cull(context, origin, sun, shadowDistance);
    }

    internal void Draw()
    {
        Graphics.RenderPrimitivesIndexedIndirect(in render, MeshTopology.Triangles, terrain.Indices, args);
        casters?.Draw();
    }

    private void Feedback(AsyncGPUReadbackRequest request)
    {
        if (request.hasError) return;
        var data = request.GetData<uint>();
        Visible = (int)data[2];
        Overflow = (int)data[3];
        // Rugged ground gets up to 4 pixels of error to stay near the budget, gliding so no hillside jumps; the doubling only guards the buffers.
        if (Visible > 12000 && PixelError < 64f) PixelError *= 2f;
        else if (Visible > Budget && PixelError < 4f) PixelError = Math.Min(4f, PixelError * 1.01f);
        else if (Visible < Budget * 4 / 5 && PixelError > 2f) PixelError = Math.Max(2f, PixelError / 1.01f);
        MaxPixelError = Math.Max(MaxPixelError, PixelError);
    }

    public void Dispose()
    {
        casters?.Dispose();
        commands.Dispose();
        foreach (GraphicsBuffer buffer in new[] { state, dispatch, args, workA, workB, visible, split, lodMap, seams }) buffer?.Dispose();
    }
}
