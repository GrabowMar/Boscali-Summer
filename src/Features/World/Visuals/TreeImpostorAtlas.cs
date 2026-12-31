using System;
using System.Collections.Generic;
using BoscaliSummer.Features.World.Domain;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.World.Visuals;

/// <summary>A tree clump's mesh photographed from the upper half sphere (TreeImpostorViews), and the card material that
/// shows those pictures. Shared across renderers with identical (mesh, material) to save 11 MB VRAM per duplicate.</summary>
internal sealed class TreeImpostorAtlas
{
    private readonly struct CacheKey : IEquatable<CacheKey>
    {
        internal readonly int MeshId;
        internal readonly int MaterialId;
        internal CacheKey(Mesh mesh, Material material) { MeshId = mesh.GetInstanceID(); MaterialId = material.GetInstanceID(); }
        public bool Equals(CacheKey other) => MeshId == other.MeshId && MaterialId == other.MaterialId;
        public override bool Equals(object obj) => obj is CacheKey other && Equals(other);
        public override int GetHashCode() => MeshId * 397 ^ MaterialId;
    }

    private const float Pad = 1.04f; // as TreeImpostor.shader
    // The game tree material's own values, which the card and swaying mesh shaders repeat.
    private static readonly string[] Colours = { "_ColorLush", "_ColorAltitude", "_BlastColor" };
    private static readonly int[] ColourIds = { Shader.PropertyToID("_ColorLush"), Shader.PropertyToID("_ColorAltitude"), Shader.PropertyToID("_BlastColor") };
    private static readonly int[] VectorIds = { Shader.PropertyToID("_ValueVariation"), Shader.PropertyToID("_HueVariation"), Shader.PropertyToID("_ScaleMinMax") };
    private static readonly int[] FloatIds = { Shader.PropertyToID("_GlobalWeight"), Shader.PropertyToID("_LeakMaskSensitivity"), Shader.PropertyToID("_LeafMaskOffSet"), Shader.PropertyToID("_Y_Offset") };
    private static readonly int CutoffId = Shader.PropertyToID("_Cutoff");
    private static readonly int CenterId = Shader.PropertyToID("_Center");
    private static readonly int ExtentsId = Shader.PropertyToID("_Extents");
    private static readonly int SingleId = Shader.PropertyToID("_Single");
    private static readonly int TreeHeightId = Shader.PropertyToID("_TreeHeight");
    private static readonly int BakeCenterId = Shader.PropertyToID("_BakeCenter");
    private static readonly int BakeDirId = Shader.PropertyToID("_BakeDir");
    private static readonly int BakeRightId = Shader.PropertyToID("_BakeRight");
    private static readonly int BakeUpId = Shader.PropertyToID("_BakeUp");
    private static readonly int BakeHalfId = Shader.PropertyToID("_BakeHalf");
    private static readonly int BakeCellId = Shader.PropertyToID("_BakeCell");
    private static readonly int AlbedoId = Shader.PropertyToID("_Albedo");

    private static readonly Dictionary<CacheKey, TreeImpostorAtlas> sharedCache = new Dictionary<CacheKey, TreeImpostorAtlas>(8);

    private readonly CacheKey cacheKey;
    private readonly bool cached;
    private readonly Mesh mesh;
    private readonly Material bake;
    private RenderTexture albedo, surface;
    private int bakedCell;
    private int refCount = 1;
    private bool disposed;

    /// <summary>The cards within the shadows' reach, and those beyond it.</summary>
    internal readonly Material Card, Far;
    internal float Height => mesh.bounds.size.y;

    /// <summary>Acquires a reference-counted atlas shared by all TreeRenderers using the same (mesh, material).</summary>
    internal static TreeImpostorAtlas Acquire(Mesh mesh, Material tree, Shader card, Shader baker, out bool reused)
    {
        var key = new CacheKey(mesh, tree);
        if (sharedCache.TryGetValue(key, out TreeImpostorAtlas existing) && !existing.disposed && existing.mesh != null)
        {
            existing.refCount++;
            reused = true;
            return existing;
        }
        reused = false;
        var created = new TreeImpostorAtlas(mesh, tree, card, baker, key, cached: true);
        sharedCache[key] = created;
        return created;
    }

    /// <summary>Creates a cloned swaying-mesh material copying the game's tree material properties without mutating stock material.</summary>
    internal static Material CreateNearMaterial(Mesh mesh, Material tree, Shader treeMeshShader)
    {
        if (mesh == null || tree == null || treeMeshShader == null || !treeMeshShader.isSupported) return null;
        var mat = new Material(treeMeshShader) { name = "BoscaliTreeMesh", hideFlags = HideFlags.HideAndDontSave };
        Texture baseMap = tree.HasProperty(ShaderIds.BaseMap) ? tree.GetTexture(ShaderIds.BaseMap) : null;
        Texture bumpMap = tree.HasProperty(ShaderIds.BumpMap) ? tree.GetTexture(ShaderIds.BumpMap) : null;
        if (baseMap != null) mat.SetTexture(ShaderIds.BaseMap, baseMap);
        mat.SetTexture(ShaderIds.BumpMap, bumpMap != null ? bumpMap : Texture2D.normalTexture);
        if (tree.HasProperty(ShaderIds.BaseColor))
            mat.SetVector(ShaderIds.BaseColor, Shaded(tree, ShaderIds.BaseColor, "_BaseColor"));
        if (tree.HasProperty(CutoffId))
            mat.SetFloat(CutoffId, tree.GetFloat(CutoffId));
        for (int i = 0; i < ColourIds.Length; i++) mat.SetVector(ColourIds[i], Shaded(tree, ColourIds[i], Colours[i]));
        for (int i = 0; i < VectorIds.Length; i++) mat.SetVector(VectorIds[i], tree.GetVector(VectorIds[i]));
        for (int i = 0; i < FloatIds.Length; i++)
            if (tree.HasProperty(FloatIds[i])) mat.SetFloat(FloatIds[i], tree.GetFloat(FloatIds[i]));
        Bounds b = mesh.bounds;
        mat.SetVector(TreeHeightId, new Vector4(b.min.y, Mathf.Max(b.size.y, 1f), 0f, 0f));
        return mat;
    }

    internal static void ClearCache()
    {
        if (sharedCache.Count == 0) return;
        var snapshot = new List<TreeImpostorAtlas>(sharedCache.Values);
        sharedCache.Clear();
        for (int i = 0; i < snapshot.Count; i++) snapshot[i].DestroyOwned();
    }

    /// <summary>Whether this material is the game's tree material, whose look the card shader reproduces.</summary>
    internal static bool Fits(Material tree)
    {
        for (int i = 0; i < ColourIds.Length; i++) if (!tree.HasProperty(ColourIds[i])) return false;
        for (int i = 0; i < VectorIds.Length; i++) if (!tree.HasProperty(VectorIds[i])) return false;
        return tree.HasProperty(ShaderIds.BaseMap) && tree.GetTexture(ShaderIds.BaseMap) != null;
    }

    internal TreeImpostorAtlas(Mesh mesh, Material tree, Shader card, Shader baker)
        : this(mesh, tree, card, baker, default, cached: false)
    {
    }

    private TreeImpostorAtlas(Mesh mesh, Material tree, Shader card, Shader baker, CacheKey key, bool cached)
    {
        this.mesh = mesh;
        cacheKey = key;
        this.cached = cached;
        Card = new Material(card) { name = "BoscaliTreeImpostor" };
        for (int i = 0; i < ColourIds.Length; i++) Card.SetVector(ColourIds[i], Shaded(tree, ColourIds[i], Colours[i]));
        for (int i = 0; i < VectorIds.Length; i++) Card.SetVector(VectorIds[i], tree.GetVector(VectorIds[i]));
        for (int i = 0; i < FloatIds.Length; i++) Card.SetFloat(FloatIds[i], tree.GetFloat(FloatIds[i]));
        Bounds bounds = mesh.bounds;
        Card.SetVector(CenterId, bounds.center);
        Card.SetVector(ExtentsId, bounds.extents);

        // Beyond the shadows a card is a few pixels high: one picture, lit plainly, and no depth prepass (the ground lies
        // just behind it, so clouds, fog and occlusion read all but the same depth).
        Far = new Material(Card) { name = "BoscaliTreeImpostorFar" };
        Far.SetFloat(SingleId, 1f);
        Far.EnableKeyword("_BOSCALI_FAR");
        Far.SetShaderPassEnabled("DepthOnly", false);
        Far.SetShaderPassEnabled("DepthNormals", false);

        bake = new Material(baker) { name = "BoscaliTreeImpostorBake" };
        Texture normal = tree.HasProperty(ShaderIds.BumpMap) ? tree.GetTexture(ShaderIds.BumpMap) : null;
        bake.SetTexture(ShaderIds.BaseMap, tree.GetTexture(ShaderIds.BaseMap));
        bake.SetTexture(ShaderIds.BumpMap, normal != null ? normal : Texture2D.normalTexture);
        bake.SetVector(ShaderIds.BaseColor, Shaded(tree, ShaderIds.BaseColor, "_BaseColor"));
        bake.SetFloat(CutoffId, tree.GetFloat(CutoffId));
        Bake();
    }

    // The very numbers the tree's own shader gets: a Color property is converted to linear unless it is declared HDR (the
    // game's lush and altitude tints are), and the cards must tint by the same ones.
    private static Vector4 Shaded(Material tree, int propertyId, string name)
    {
        Color value = tree.GetColor(propertyId);
        ShaderPropertyFlags flags = tree.shader.GetPropertyFlags(tree.shader.FindPropertyIndex(name));
        return (flags & ShaderPropertyFlags.HDR) != 0 ? value : value.linear;
    }

    /// <summary>Render textures can be lost with the graphics device (alt-tab) or resized on FAST/Default switch.</summary>
    internal void Refresh()
    {
        int cell = TreeImpostorViews.AtlasCellSize(FxBus.Scales.RenderTargets);
        if (bakedCell != cell || albedo == null || surface == null || !albedo.IsCreated() || !surface.IsCreated()) Bake();
    }

    private void Bake()
    {
        int cell = TreeImpostorViews.AtlasCellSize(FxBus.Scales.RenderTargets);
        int size = cell * TreeImpostorViews.Grid;
        bakedCell = cell;
        Drop(ref albedo);
        Drop(ref surface);
        albedo = Keep(size, RenderTextureReadWrite.sRGB, "BoscaliTreeColour");
        surface = Keep(size, RenderTextureReadWrite.Linear, "BoscaliTreeSurface");
        // One sample a texel, not smoothed down: the card stays as grainy as the game's leaves drawn one sample a pixel.
        RenderTexture drawn = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        RenderTexture drawnSurface = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        var cmd = new CommandBuffer { name = "BoscaliTreeImpostorBake" };
        try
        {
            cmd.SetRenderTarget(new RenderTargetIdentifier[] { drawn, drawnSurface }, drawn.depthBuffer);
            cmd.ClearRenderTarget(true, true, Color.clear);
            Bounds bounds = mesh.bounds;
            Vector3 extents = bounds.extents;
            cmd.SetGlobalVector(BakeCenterId, bounds.center);
            for (int row = 0; row < TreeImpostorViews.Grid; row++)
            for (int column = 0; column < TreeImpostorViews.Grid; column++)
            {
                var direction = TreeImpostorViews.Direction(column, row);
                var (right, up) = TreeImpostorViews.Basis(direction);
                var r = new Vector3(right.x, right.y, right.z);
                var u = new Vector3(up.x, up.y, up.z);
                cmd.SetGlobalVector(BakeDirId, new Vector4(direction.x, direction.y, direction.z));
                cmd.SetGlobalVector(BakeRightId, r);
                cmd.SetGlobalVector(BakeUpId, u);
                cmd.SetGlobalVector(BakeHalfId, new Vector4(Reach(r, extents), Reach(u, extents), extents.magnitude));
                cmd.SetGlobalVector(BakeCellId, new Vector4(column, row, 1f) / TreeImpostorViews.Grid);
                cmd.DrawMesh(mesh, Matrix4x4.identity, bake, 0, 0);
            }
            cmd.Blit(drawn, albedo);
            cmd.Blit(drawnSurface, surface);
            cmd.GenerateMips(albedo);
            cmd.GenerateMips(surface);
            Graphics.ExecuteCommandBuffer(cmd);
        }
        finally
        {
            cmd.Release();
            RenderTexture.ReleaseTemporary(drawn);
            RenderTexture.ReleaseTemporary(drawnSurface);
        }
        Card.SetTexture(AlbedoId, albedo);
        Card.SetTexture(ShaderIds.Surface, surface);
        Far.SetTexture(AlbedoId, albedo);
        Far.SetTexture(ShaderIds.Surface, surface);
    }

    private static float Reach(Vector3 axis, Vector3 extents) =>
        (Math.Abs(axis.x) * extents.x + Math.Abs(axis.y) * extents.y + Math.Abs(axis.z) * extents.z) * Pad;

    private static RenderTexture Keep(int size, RenderTextureReadWrite space, string name)
    {
        var texture = new RenderTexture(size, size, 0, RenderTextureFormat.ARGB32, space)
        {
            name = name, useMipMap = true, autoGenerateMips = false,
            filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp,
        };
        texture.Create();
        return texture;
    }

    private static void Drop(ref RenderTexture texture)
    {
        if (texture == null) return;
        texture.Release();
        Object.Destroy(texture);
        texture = null;
    }

    internal void Dispose()
    {
        if (disposed) return;
        if (cached)
        {
            if (--refCount > 0) return;
            sharedCache.Remove(cacheKey);
        }
        DestroyOwned();
    }

    private void DestroyOwned()
    {
        if (disposed) return;
        disposed = true;
        Drop(ref albedo);
        Drop(ref surface);
        Object.Destroy(Card);
        Object.Destroy(Far);
        Object.Destroy(bake);
    }
}
