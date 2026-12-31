using System;
using System.Collections.Generic;
using System.Diagnostics;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.World.Domain;
using BoscaliSummer.Features.World.Visuals;
using NuclearOption.Effects;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>
/// Uploads global GPU wind sway, traveling gust wave, and 4-slot low-flying aircraft downwash bending uniforms once per
/// frame for TreeMesh, TreeImpostor, and MapSceneryInstanced shaders (zero CPU work per tree).
/// </summary>
internal static class TreeWindField
{
    private const int MaxGusts = 4;
    private const float GustSearchRadiusM = 1200f;

    private static readonly int TreeWindId = Shader.PropertyToID("_BS_TreeWind");
    private static readonly int TreeWind2Id = Shader.PropertyToID("_BS_TreeWind2");
    private static readonly int TreeGustPosId = Shader.PropertyToID("_BS_TreeGustPos");
    private static readonly int TreeGustMetaId = Shader.PropertyToID("_BS_TreeGustMeta");

    private static readonly Vector4[] gustPos = new Vector4[MaxGusts];
    private static readonly Vector4[] gustMeta = new Vector4[MaxGusts];
    private static readonly float[] gustDist2 = new float[MaxGusts];
    private static float phaseTime;
    private static bool gustsDirty = true;

    internal static void Tick(Vector3 windVelocity, float gustMps, float turbulence01, float dt)
    {
        if (Application.isBatchMode) return;
        byte tier = FxBus.Profile.TreeSwayTier;
        TreeWindParams p = TreeWindMath.Evaluate(windVelocity.x, windVelocity.z, gustMps, turbulence01, tier, phaseTime, dt);
        phaseTime = p.PhaseTime;
        Shader.SetGlobalVector(TreeWindId, new Vector4(p.DirX, p.DirZ, p.SwayAmpM, p.PhaseTime));
        Shader.SetGlobalVector(TreeWind2Id, new Vector4(p.GustAmp01, p.FlutterAmp01, p.ShadowSway, p.BacklitSss01));

        if (tier < 3)
        {
            if (gustsDirty)
            {
                for (int i = 0; i < MaxGusts; i++) { gustPos[i] = Vector4.zero; gustMeta[i] = Vector4.zero; }
                Shader.SetGlobalVectorArray(TreeGustPosId, gustPos);
                Shader.SetGlobalVectorArray(TreeGustMetaId, gustMeta);
                gustsDirty = false;
            }
            return;
        }

        int found = 0;
        if (FxFrame.TryGetCamera(out Vector3 eye, out _, out _))
        {
            List<Aircraft> aircraft = UnitRegistry.allAircraft;
            if (aircraft != null)
            {
                float maxD2 = GustSearchRadiusM * GustSearchRadiusM;
                for (int i = 0; i < aircraft.Count; i++)
                {
                    Aircraft plane = aircraft[i];
                    if (plane == null || plane.disabled || plane.rb == null) continue;
                    float agl = plane.radarAlt;
                    if (agl < 0.2f || agl >= 68f) continue;
                    Vector3 at = plane.transform.position;
                    float d2 = (at - eye).sqrMagnitude;
                    if (d2 > maxD2) continue;
                    if (!TreeWindMath.AircraftGust(agl, plane.speed, plane.maxRadius, out float rad, out float bend, out float turb))
                        continue;

                    int slot;
                    if (found < MaxGusts) slot = found++;
                    else
                    {
                        slot = 0;
                        for (int s = 1; s < MaxGusts; s++)
                            if (gustDist2[s] > gustDist2[slot]) slot = s;
                        if (gustDist2[slot] <= d2) continue;
                    }
                    gustDist2[slot] = d2;
                    // Anchor the gust sphere on the ground canopy directly below the aircraft.
                    Vector3 groundPt = new Vector3(at.x, at.y - agl + 6f, at.z);
                    Vector3 vel = plane.rb.linearVelocity;
                    Vector2 velXZ = new Vector2(vel.x, vel.z);
                    float vMag = velXZ.magnitude;
                    Vector2 pushDir = vMag > 4f ? (velXZ / vMag) * Mathf.Clamp(vMag * 0.015f, 0f, 2.2f) : Vector2.zero;
                    gustPos[slot] = new Vector4(groundPt.x, groundPt.y, groundPt.z, 1f / (rad * rad));
                    gustMeta[slot] = new Vector4(bend, turb, pushDir.x, pushDir.y);
                }
            }
        }
        for (int i = found; i < MaxGusts; i++) { gustPos[i] = Vector4.zero; gustMeta[i] = Vector4.zero; }
        Shader.SetGlobalVectorArray(TreeGustPosId, gustPos);
        Shader.SetGlobalVectorArray(TreeGustMetaId, gustMeta);
        gustsDirty = found > 0;
    }

    internal static void Clear()
    {
        phaseTime = 0f;
        gustsDirty = true;
        for (int i = 0; i < MaxGusts; i++) { gustPos[i] = Vector4.zero; gustMeta[i] = Vector4.zero; }
        Shader.SetGlobalVector(TreeWindId, Vector4.zero);
        Shader.SetGlobalVector(TreeWind2Id, Vector4.zero);
        Shader.SetGlobalVectorArray(TreeGustPosId, gustPos);
        Shader.SetGlobalVectorArray(TreeGustMetaId, gustMeta);
    }
}

/// <summary>Levels of detail for every forest renderer (the game's maps and the mod's): swaying near clump meshes via
/// Boscali/TreeMesh, then baked impostor cards out to the tier-scaled far edge. Never mutates vanilla TreeRenderer.material.</summary>
internal static class TreeLod
{
    private const int Lists = 2; // cards that cast shadows, then cards that do not; each takes the game's three records

    private sealed class Forest
    {
        internal TreeImpostorAtlas Atlas;
        internal Material NearMaterial;
        internal ComputeShader Split;
        internal int SplitKernel = -1, ColorKernel = -1;
        internal ComputeShader ColorCompute;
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
            if (NearMaterial != null) Object.Destroy(NearMaterial);
            NearMaterial = null;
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
        ref readonly VisualProfile profile = ref FxBus.Profile;
        TreeLodBands bands = TreeLodBands.For(camera.pixelHeight, camera.fieldOfView, forest.Atlas.Height,
            trees.viewRadius, trees.TreeRangeMultiplier, shadows,
            profile.TreeMeshPixels, profile.TreeFarFactor, profile.TreeFarKept);
        forest.MeshBand = new Vector4(bands.Near, bands.Jitter);
        forest.FarThin = new Vector4(bands.Full, bands.FarKept, bands.ThinFrom, bands.Far);

        GraphicsBuffer all = trees.treePositionBuffer, near = trees.visiblePositionBuffer;
        if (forest.SplitKernel < 0) forest.SplitKernel = forest.Split.FindKernel("Split");
        int kernel = forest.SplitKernel;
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
        Colour(trees, forest, cmd, near, trees.treeColorBuffer, args);
        for (int i = 0; i < Lists; i++) Colour(trees, forest, cmd, forest.Positions[i], forest.Colours[i], forest.List(i));
        return true;
    }

    // The game's own steps after its cull: how many survived, then each one's tint and burn.
    private static void Colour(TreeRenderer trees, Forest forest, CommandBuffer cmd, GraphicsBuffer visible, GraphicsBuffer colours,
        DetailRenderer.RendererOffsets list)
    {
        cmd.CopyCounterValue(visible, list.Buffer, list.GroupCount_2().Total().Byte);
        cmd.CopyCounterValue(visible, list.Buffer, list.DrawArgs().InstanceCount().Byte);
        ComputeGroupCount.Run(cmd, list.GroupCount_2());
        ComputeShader compute = trees.treeColorCompute;
        if (!ReferenceEquals(forest.ColorCompute, compute))
        {
            forest.ColorCompute = compute;
            forest.ColorKernel = compute.FindKernel("CSMain");
        }
        int kernel = forest.ColorKernel;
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

    /// <summary>Draws the near clump meshes with Boscali/TreeMesh (zero-cost sway skip at tier 0, consistent pinhole-free
    /// shading and fog matching across every tier); returns false only if shader/material failed to initialize.</summary>
    internal static bool DrawNear(TreeRenderer trees, DetailRenderer.RendererOffsets argHelper)
    {
        if (!forests.TryGetValue(trees, out Forest forest) || forest == null || forest.NearMaterial == null) return false;
        Mesh mesh = trees.mesh;
        MaterialPropertyBlock props = trees.treeMaterialProps;
        if (mesh == null || props == null || argHelper.Buffer == null) return false;
        bool msaa = GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp && urp.msaaSampleCount > 1;
        forest.NearMaterial.SetFloat(AlphaToCoverage, msaa ? 1f : 0f);
        var parameters = new RenderParams(forest.NearMaterial)
        {
            matProps = props,
            worldBounds = new Bounds(Vector3.zero, 16384f * Vector3.one),
            shadowCastingMode = ShadowCastingMode.On,
            receiveShadows = true,
        };
        Graphics.RenderMeshIndirect(in parameters, mesh, argHelper.Buffer, 1, (int)argHelper.DrawArgs().Stride);
        return true;
    }

    /// <summary>Draws the cards, after the near meshes.</summary>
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
            forest.Props[i].SetVector(MeshBand, forest.MeshBand); // per-renderer override so shared atlases keep each renderer's bands
            forest.Props[i].SetVector(FarThin, forest.FarThin);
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
        TreeImpostorAtlas atlas = TreeImpostorAtlas.Acquire(mesh, tree, cardShader, bake, out bool reusedAtlas);
        Material nearMat = TreeImpostorAtlas.CreateNearMaterial(mesh, tree, MapKitCatalog.TreeMeshShader);
        var forest = new Forest { Split = split, Atlas = atlas, NearMaterial = nearMat };
        forests[trees] = forest; // so that a failure below still frees what is made here
        // The shadow cards lie inside the game's own tree radius, so its visible capacity holds them; the others can be all.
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
        Plugin.Logger?.LogInfo($"[Trees] {trees.name}: {all.count} clumps with levels of detail ({(reusedAtlas ? "shared atlas" : $"baked in {watch.Elapsed.TotalMilliseconds:F0} ms")}, sway {(nearMat != null ? "on" : "off")})");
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
        TreeImpostorAtlas.ClearCache();
        TreeWindField.Clear();
        if (card != null) Object.Destroy(card);
        card = null;
    }
}
