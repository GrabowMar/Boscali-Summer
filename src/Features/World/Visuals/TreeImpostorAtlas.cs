using System;
using BoscaliSummer.Features.World.Domain;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.World.Visuals;

/// <summary>A tree clump's mesh photographed from the upper half sphere (TreeImpostorViews), and the card material that
/// shows those pictures. Baked at run time from what the game has loaded; nothing of it is stored.</summary>
internal sealed class TreeImpostorAtlas
{
    private const int Cell = 128, Size = Cell * TreeImpostorViews.Grid;
    private const float Pad = 1.04f; // as TreeImpostor.shader
    // The game tree material's own values, which the card shader repeats.
    private static readonly string[] Colours = { "_ColorLush", "_ColorAltitude", "_BlastColor" };
    private static readonly string[] Vectors = { "_ValueVariation", "_HueVariation", "_ScaleMinMax" };
    private static readonly string[] Floats = { "_GlobalWeight", "_LeakMaskSensitivity", "_LeafMaskOffSet", "_Y_Offset" };

    private readonly Mesh mesh;
    private readonly Material bake;
    private RenderTexture albedo, surface;

    /// <summary>The cards within the shadows' reach, and those beyond it.</summary>
    internal readonly Material Card, Far;
    internal float Height => mesh.bounds.size.y;

    /// <summary>Whether this material is the game's tree material, whose look the card shader reproduces.</summary>
    internal static bool Fits(Material tree)
    {
        foreach (string name in Colours) if (!tree.HasProperty(name)) return false;
        foreach (string name in Vectors) if (!tree.HasProperty(name)) return false;
        return tree.HasProperty("_BaseMap") && tree.GetTexture("_BaseMap") != null;
    }

    internal TreeImpostorAtlas(Mesh mesh, Material tree, Shader card, Shader baker)
    {
        this.mesh = mesh;
        Card = new Material(card) { name = "BoscaliTreeImpostor" };
        foreach (string name in Colours) Card.SetVector(name, Shaded(tree, name));
        foreach (string name in Vectors) Card.SetVector(name, tree.GetVector(name));
        foreach (string name in Floats) Card.SetFloat(name, tree.GetFloat(name));
        Bounds bounds = mesh.bounds;
        Card.SetVector("_Center", bounds.center);
        Card.SetVector("_Extents", bounds.extents);

        // Beyond the shadows a card is a few pixels high: one picture, lit plainly, and no depth prepass (the ground lies
        // just behind it, so clouds, fog and occlusion read all but the same depth).
        Far = new Material(Card) { name = "BoscaliTreeImpostorFar" };
        Far.SetFloat("_Single", 1f);
        Far.EnableKeyword("_BOSCALI_FAR");
        Far.SetShaderPassEnabled("DepthOnly", false);
        Far.SetShaderPassEnabled("DepthNormals", false);

        bake = new Material(baker) { name = "BoscaliTreeImpostorBake" };
        Texture normal = tree.HasProperty("_BumpMap") ? tree.GetTexture("_BumpMap") : null;
        bake.SetTexture("_BaseMap", tree.GetTexture("_BaseMap"));
        bake.SetTexture("_BumpMap", normal != null ? normal : Texture2D.normalTexture);
        bake.SetVector("_BaseColor", Shaded(tree, "_BaseColor"));
        bake.SetFloat("_Cutoff", tree.GetFloat("_Cutoff"));
        Bake();
    }

    // The very numbers the tree's own shader gets: a Color property is converted to linear unless it is declared HDR (the
    // game's lush and altitude tints are), and the cards must tint by the same ones.
    private static Vector4 Shaded(Material tree, string name)
    {
        Color value = tree.GetColor(name);
        ShaderPropertyFlags flags = tree.shader.GetPropertyFlags(tree.shader.FindPropertyIndex(name));
        return (flags & ShaderPropertyFlags.HDR) != 0 ? value : value.linear;
    }

    /// <summary>Render textures can be lost with the graphics device (alt-tab); the pictures are made again then.</summary>
    internal void Refresh()
    {
        if (!albedo.IsCreated() || !surface.IsCreated()) Bake();
    }

    private void Bake()
    {
        Drop(ref albedo);
        Drop(ref surface);
        albedo = Keep(RenderTextureReadWrite.sRGB, "BoscaliTreeColour");
        surface = Keep(RenderTextureReadWrite.Linear, "BoscaliTreeSurface");
        // One sample a texel, not smoothed down: the card stays as grainy as the game's leaves drawn one sample a pixel.
        RenderTexture drawn = RenderTexture.GetTemporary(Size, Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        RenderTexture drawnSurface = RenderTexture.GetTemporary(Size, Size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        var cmd = new CommandBuffer { name = "BoscaliTreeImpostorBake" };
        try
        {
            cmd.SetRenderTarget(new RenderTargetIdentifier[] { drawn, drawnSurface }, drawn.depthBuffer);
            cmd.ClearRenderTarget(true, true, Color.clear);
            Bounds bounds = mesh.bounds;
            Vector3 extents = bounds.extents;
            cmd.SetGlobalVector("_BakeCenter", bounds.center);
            for (int row = 0; row < TreeImpostorViews.Grid; row++)
            for (int column = 0; column < TreeImpostorViews.Grid; column++)
            {
                var direction = TreeImpostorViews.Direction(column, row);
                var (right, up) = TreeImpostorViews.Basis(direction);
                var r = new Vector3(right.x, right.y, right.z);
                var u = new Vector3(up.x, up.y, up.z);
                cmd.SetGlobalVector("_BakeDir", new Vector4(direction.x, direction.y, direction.z));
                cmd.SetGlobalVector("_BakeRight", r);
                cmd.SetGlobalVector("_BakeUp", u);
                cmd.SetGlobalVector("_BakeHalf", new Vector4(Reach(r, extents), Reach(u, extents), extents.magnitude));
                cmd.SetGlobalVector("_BakeCell", new Vector4(column, row, 1f) / TreeImpostorViews.Grid);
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
        foreach (Material material in new[] { Card, Far })
        {
            material.SetTexture("_Albedo", albedo);
            material.SetTexture("_Surface", surface);
        }
    }

    private static float Reach(Vector3 axis, Vector3 extents) =>
        (Math.Abs(axis.x) * extents.x + Math.Abs(axis.y) * extents.y + Math.Abs(axis.z) * extents.z) * Pad;

    private static RenderTexture Keep(RenderTextureReadWrite space, string name)
    {
        var texture = new RenderTexture(Size, Size, 0, RenderTextureFormat.ARGB32, space)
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
        Drop(ref albedo);
        Drop(ref surface);
        Object.Destroy(Card);
        Object.Destroy(Far);
        Object.Destroy(bake);
    }
}
