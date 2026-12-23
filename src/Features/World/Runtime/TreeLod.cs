using System.Collections.Generic;
using System.Diagnostics;
using BoscaliSummer.Features.World.Domain;
using BoscaliSummer.Features.World.Visuals;
using NuclearOption.Effects;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>Levels of detail for every forest renderer (the game's maps and the mod's): the clump mesh near the camera,
/// drawn by the game as before; beyond that a picture of it on one card, out to three times the game's tree range.
/// The game's own position and felling buffers stay the truth, so blasts, fire and fallout reach every band.</summary>
internal static class TreeLod
{
    private const int Lists = 2; // cards that cast shadows, then cards that do not; each takes the game's three records

    private sealed class Forest
    {
        internal TreeImpostorAtlas Atlas;
        internal ComputeShader Split;
        internal readonly GraphicsBuffer[] Positions = new GraphicsBuffer[Lists], Colours = new GraphicsBuffer[Lists];
        internal readonly MaterialPropertyBlock[] Props = new MaterialPropertyBlock[Lists];
        internal GraphicsBuffer Args;
        internal uint[] ArgData;
        internal Vector4 MeshBand, FarThin; // set by the cull; zero until then

        internal DetailRenderer.RendererOffsets List(int list) => new DetailRenderer.RendererOffsets((uint)(list * 3), ArgData, Args);

        internal void Dispose()
        {
            for (int i = 0; i < Lists; i++)
            {
                Positions[i]?.Release();
                Colours[i]?.Release();
            }
            Args?.Release();
            Atlas?.Dispose();
        }
    }

    private static readonly int Near = Shader.PropertyToID("_NearBuffer"),
        Shadowed = Shader.PropertyToID("_ShadowBuffer"), Distant = Shader.PropertyToID("_FarBuffer"),
        MeshRadius = Shader.PropertyToID("_MeshRadius"), Bands = Shader.PropertyToID("_Bands"),
        FarThin = Shader.PropertyToID("_FarThin"), AlphaToCoverage = Shader.PropertyToID("_AlphaToCoverage"),
        MeshBand = Shader.PropertyToID("_MeshBand");

    // A null entry is a renderer left to the game.
    private static readonly Dictionary<TreeRenderer, Forest> forests = new Dictionary<TreeRenderer, Forest>();
    private static Mesh card;

    /// <summary>Records the banded cull in place of the game's own; false leaves this renderer to the game.</summary>
    internal static bool Cull(TreeRenderer trees, CommandBuffer cmd, DetailRenderer.RendererOffsets args)
    {
        Camera camera = Camera.main;
        if (camera == null) return false;
        if (!forests.TryGetValue(trees, out Forest forest)) forests[trees] = forest = Create(trees);
        if (forest == null) return false;

        float shadows = GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp ? urp.shadowDistance : 0f;
        TreeLodBands bands = TreeLodBands.For(camera.pixelHeight, camera.fieldOfView, forest.Atlas.Height,
            trees.viewRadius, trees.TreeRangeMultiplier, shadows);
        forest.MeshBand = new Vector4(bands.Near, bands.Jitter);
        forest.FarThin = new Vector4(bands.Full, TreeLodBands.Kept, bands.ThinFrom, bands.Far);

        GraphicsBuffer all = trees.treePositionBuffer, near = trees.visiblePositionBuffer;
        int kernel = forest.Split.FindKernel("Split");
        cmd.SetBufferCounterValue(near, 0u);
        cmd.SetBufferCounterValue(forest.Positions[0], 0u);
        cmd.SetBufferCounterValue(forest.Positions[1], 0u);
        cmd.SetComputeBufferParam(forest.Split, kernel, ShaderIds.ID_PositionBuffer, all);
        cmd.SetComputeBufferParam(forest.Split, kernel, Near, near);
        cmd.SetComputeBufferParam(forest.Split, kernel, Shadowed, forest.Positions[0]);
        cmd.SetComputeBufferParam(forest.Split, kernel, Distant, forest.Positions[1]);
        cmd.SetCountBuffer(forest.Split, kernel, args.GroupCount_1());
        cmd.SetComputeFloatParam(forest.Split, MeshRadius, trees.meshRadius);
        cmd.SetComputeVectorParam(forest.Split, Bands, new Vector4(bands.Near, bands.Jitter, bands.Shadow, bands.Far));
        cmd.SetComputeVectorParam(forest.Split, FarThin, forest.FarThin);
        cmd.DispatchCompute(forest.Split, kernel, args.Buffer, args.GroupCount_1().Byte);

        // The meshes go on as the game does it, into its own draw arguments; the cards into ours.
        Colour(trees, cmd, near, trees.treeColorBuffer, args);
        for (int i = 0; i < Lists; i++) Colour(trees, cmd, forest.Positions[i], forest.Colours[i], forest.List(i));
        return true;
    }

    // The game's own steps after its cull: how many survived, then each one's tint and burn.
    private static void Colour(TreeRenderer trees, CommandBuffer cmd, GraphicsBuffer visible, GraphicsBuffer colours,
        DetailRenderer.RendererOffsets list)
    {
        cmd.CopyCounterValue(visible, list.Buffer, list.GroupCount_2().Total().Byte);
        cmd.CopyCounterValue(visible, list.Buffer, list.DrawArgs().InstanceCount().Byte);
        ComputeGroupCount.Run(cmd, list.GroupCount_2());
        ComputeShader compute = trees.treeColorCompute;
        int kernel = compute.FindKernel("CSMain");
        cmd.SetComputeBufferParam(compute, kernel, ShaderIds.ID_VisibleBuffer, visible);
        cmd.SetComputeBufferParam(compute, kernel, ShaderIds.ID_ColorDataBuffer, colours);
        cmd.SetCountBuffer(compute, kernel, list.GroupCount_2());
        cmd.SetComputeTextureParam(compute, kernel, ShaderIds.ID_LushMap, trees.LushMap);
        cmd.SetComputeVectorParam(compute, ShaderIds.ID_AltitudeRange, trees.AltitudeRange.ToVector4());
        cmd.SetComputeFloatParam(compute, ShaderIds.ID_AltIntensity, trees.AltIntensity);
        cmd.SetComputeFloatParam(compute, ShaderIds.ID_LushIntensity, trees.LushIntensity);
        cmd.SetComputeFloatParam(compute, ShaderIds.ID_LargeNoiseScale, trees.LargeNoiseScale);
        cmd.SetComputeFloatParam(compute, ShaderIds.ID_NoiseSmallScale, trees.NoiseSmallScale);
        cmd.SetComputeFloatParam(compute, ShaderIds.ID_BlastIntensity, trees.BlastIntensity);
        cmd.DispatchCompute(compute, kernel, list.Buffer, list.GroupCount_2().Byte);
    }

    /// <summary>Draws the cards, after the game drew the meshes.</summary>
    internal static void Draw(TreeRenderer trees)
    {
        Camera camera = Camera.main;
        if (camera == null || !forests.TryGetValue(trees, out Forest forest) || forest == null || forest.MeshBand.x <= 0f) return;
        forest.Atlas.Refresh();
        bool msaa = GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp && urp.msaaSampleCount > 1;
        // The game's own bounds for its trees, so the cards pick the same reflection probe and ambient light.
        var bounds = new Bounds(Vector3.zero, 16384f * Vector3.one);
        for (int i = 0; i < Lists; i++)
        {
            Material material = i == 0 ? forest.Atlas.Card : forest.Atlas.Far;
            material.SetFloat(AlphaToCoverage, msaa ? 1f : 0f);
            material.SetVector(MeshBand, forest.MeshBand); // the card shader hides near cards unless seen from above
            material.SetVector(FarThin, forest.FarThin);
            var parameters = new RenderParams(material)
            {
                matProps = forest.Props[i], worldBounds = bounds, receiveShadows = true,
                shadowCastingMode = i == 0 ? ShadowCastingMode.On : ShadowCastingMode.Off,
            };
            Graphics.RenderMeshIndirect(in parameters, Card(), forest.Args, 1, (int)forest.List(i).DrawArgs().Stride);
        }
    }

    private static Forest Create(TreeRenderer trees)
    {
        if (!MapKitCatalog.TreeShaders(out ComputeShader split, out Shader cardShader, out Shader bake)) return null;
        Mesh mesh = trees.mesh;
        Material tree = trees.material;
        GraphicsBuffer all = trees.treePositionBuffer, near = trees.visiblePositionBuffer;
        if (mesh == null || tree == null || all == null || near == null || !TreeImpostorAtlas.Fits(tree)) return null;

        var watch = Stopwatch.StartNew();
        var forest = new Forest { Split = split, Atlas = new TreeImpostorAtlas(mesh, tree, cardShader, bake) };
        forests[trees] = forest; // so that a failure below still frees what is made here
        // The shadow cards lie inside the game's own tree radius, so its visible capacity holds them; the others can be all.
        // shortcut: each renderer bakes its own pictures (11 MB); share them by material when a map has many renderers.
        for (int i = 0; i < Lists; i++)
        {
            int capacity = i == 0 ? near.count : all.count;
            forest.Positions[i] = new GraphicsBuffer(GraphicsBuffer.Target.Structured | GraphicsBuffer.Target.Append, capacity, 12);
            forest.Colours[i] = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, 8);
            forest.Props[i] = new MaterialPropertyBlock();
            forest.Props[i].SetBuffer(ShaderIds.ID_PositionBuffer, forest.Positions[i]);
            forest.Props[i].SetBuffer(ShaderIds.ID_ColorDataBuffer, forest.Colours[i]);
        }
        forest.Args = new GraphicsBuffer(GraphicsBuffer.Target.Structured | GraphicsBuffer.Target.IndirectArguments, Lists * 3, 20);
        forest.ArgData = new uint[Lists * 3 * 5];
        for (int i = 0; i < Lists; i++)
            forest.List(i).Set(forest.List(i).DrawArgs().Stride, new GraphicsBuffer.IndirectDrawIndexedArgs { indexCountPerInstance = 6 });
        forest.Args.SetData(forest.ArgData);
        Plugin.Logger?.LogInfo($"[Trees] {trees.name}: {all.count} clumps with levels of detail, pictures baked in {watch.Elapsed.TotalMilliseconds:F0} ms");
        return forest;
    }

    private static Mesh Card()
    {
        if (card != null) return card;
        card = new Mesh
        {
            name = "BoscaliTreeCard",
            vertices = new[] { new Vector3(-1f, -1f), new Vector3(1f, -1f), new Vector3(-1f, 1f), new Vector3(1f, 1f) },
            triangles = new[] { 0, 2, 1, 1, 2, 3 },
        };
        return card;
    }

    /// <summary>Gives this renderer back to the game, its buffers and pictures with it.</summary>
    internal static void Disable(TreeRenderer trees)
    {
        if (forests.TryGetValue(trees, out Forest forest)) forest?.Dispose();
        forests[trees] = null;
    }

    internal static void Release(TreeRenderer trees)
    {
        if (!forests.TryGetValue(trees, out Forest forest)) return;
        forest?.Dispose();
        forests.Remove(trees);
    }

    internal static void Clear()
    {
        foreach (Forest forest in forests.Values) forest?.Dispose();
        forests.Clear();
        if (card != null) Object.Destroy(card);
        card = null;
    }
}
