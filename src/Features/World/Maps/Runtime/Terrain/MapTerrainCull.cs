// Ported from Hollow-TerrainSystem (https://github.com/SanielX/Hollow-TerrainSystem @43ef217), MIT, Copyright (c) 2024 Alex K.
// PhotoTerrainRendering.Culling.cs's dispatch sequence, per camera, with no CPU node seeds (CSReset seeds the root).
using System;
using BoscaliSummer.Features.Maps.Domain;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Maps.Runtime.Terrain
{
    /// <summary>One camera's GPU cull state (kit R8.1.5): ping-pong work lists, visible list, split flags, LOD map, seams and
    /// the indirect draw arguments, plus the pixel-error feedback that keeps the patch count in budget.</summary>
    internal sealed class MapTerrainCull : IDisposable
    {
        internal const int VisibleCap = 16384, WorkCap = 65536;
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
        private RenderParams render;
        internal readonly Camera Camera;
        internal int LastFrame;
        internal float PixelError = 2f, MaxPixelError = 2f;
        internal int Visible = -1, Overflow, Frames;
        internal double CullMs, CullMaxMs;

        internal MapTerrainCull(MapTerrain terrain, Camera camera, Material material)
        {
            this.terrain = terrain;
            Camera = camera;
            PixelError = MaxPixelError = camera.cameraType == CameraType.Reflection ? 8f : 2f;
            const GraphicsBuffer.Target Structured = GraphicsBuffer.Target.Structured;
            state = new GraphicsBuffer(Structured, 1, 16) { name = "TerrainCullState" };
            dispatch = new GraphicsBuffer(Structured | GraphicsBuffer.Target.IndirectArguments, 1, 12) { name = "TerrainCullDispatch" };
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
                shadowCastingMode = ShadowCastingMode.On,
                receiveShadows = true,
                matProps = props,
            };
        }

        /// <summary>Queues this frame's cull on <paramref name="context"/>, ahead of the camera's own passes.</summary>
        internal void Cull(ScriptableRenderContext context, Vector3 origin, Vector3 sun, float shadowDistance)
        {
            ComputeShader cs = terrain.Kernels;
            Vector3 camera = Camera.transform.position - origin;   // map space
            GeometryUtility.CalculateFrustumPlanes(Camera, planes);
            for (int i = 0; i < 6; i++)
            {
                Vector3 n = planes[i].normal;
                planeVectors[i] = new Vector4(n.x, n.y, n.z, planes[i].distance + Vector3.Dot(n, origin));
            }
            float sinSun = -sun.y;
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
            commands.DispatchCompute(cs, k, VisibleCap / 64, 1, 1);
            commands.RequestAsyncReadback(state, Feedback);
            context.ExecuteCommandBuffer(commands);

            render.matProps.SetVector(OriginId, origin);
            render.matProps.SetVector(CullCameraId, new Vector4(camera.x, camera.y, camera.z, shadowDistance));
            render.worldBounds = new Bounds(origin + new Vector3(0f, terrain.MidHeight, 0f),
                new Vector3(terrain.MapMetres, terrain.HeightExtent, terrain.MapMetres));
        }

        internal void Draw() => Graphics.RenderPrimitivesIndexedIndirect(in render, MeshTopology.Triangles, terrain.Indices, args);

        // R8.1.2 budget: above 12,000 patches double the pixel error for the next frame, back down once under 6,000.
        private void Feedback(AsyncGPUReadbackRequest request)
        {
            if (request.hasError) return;
            var data = request.GetData<uint>();
            Visible = (int)data[2];
            Overflow = (int)data[3];
            float minError = Camera != null && Camera.cameraType == CameraType.Reflection ? 8f : 2f;
            if (Visible > 12000 && PixelError < 64f) PixelError *= 2f;
            else if (Visible < 6000 && PixelError > minError) PixelError = Math.Max(minError, PixelError * .5f);
            MaxPixelError = Math.Max(MaxPixelError, PixelError);
        }

        public void Dispose()
        {
            commands.Dispose();
            foreach (GraphicsBuffer buffer in new[] { state, dispatch, args, workA, workB, visible, split, lodMap, seams }) buffer?.Dispose();
        }
    }
}
