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

    internal readonly Material Card;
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
        foreach (string name in Colours) Card.SetColor(name, tree.GetColor(name));
        foreach (string name in Vectors) Card.SetVector(name, tree.GetVector(name));
        foreach (string name in Floats) Card.SetFloat(name, tree.GetFloat(name));
        Bounds bounds = mesh.bounds;
        Card.SetVector("_Center", bounds.center);
        Card.SetVector("_Extents", bounds.extents);

        bake = new Material(baker) { name = "BoscaliTreeImpostorBake" };
        Texture normal = tree.HasProperty("_BumpMap") ? tree.GetTexture("_BumpMap") : null;
        bake.SetTexture("_BaseMap", tree.GetTexture("_BaseMap"));
        bake.SetTexture("_BumpMap", normal != null ? normal : Texture2D.normalTexture);
        bake.SetVector("_BaseColor", tree.GetColor("_BaseColor").linear);
        bake.SetFloat("_Cutoff", tree.GetFloat("_Cutoff"));
        // Mip bias: the leaf texture is read as blurred as the game's mesh shows it at the hand-over, so both are as dense.
        float gameMetres = Height / TreeLodBands.MeshPixels;
        float bakeMetres = 2f * Math.Max(bounds.extents.x, bounds.extents.z) * Pad / (Cell * 2);
        bake.SetFloat("_BakeMip", Mathf.Max(0f, Mathf.Log(gameMetres / bakeMetres, 2f)));
        Bake();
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
        // Twice the size, scaled down: the leaf edges' coverage lands in the alpha channel.
        RenderTexture big = RenderTexture.GetTemporary(Size * 2, Size * 2, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        RenderTexture bigSurface = RenderTexture.GetTemporary(Size * 2, Size * 2, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        big.filterMode = bigSurface.filterMode = FilterMode.Bilinear;
        var cmd = new CommandBuffer { name = "BoscaliTreeImpostorBake" };
        try
        {
            cmd.SetRenderTarget(new RenderTargetIdentifier[] { big, bigSurface }, big.depthBuffer);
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
            cmd.Blit(big, albedo);
            cmd.Blit(bigSurface, surface);
            cmd.GenerateMips(albedo);
            cmd.GenerateMips(surface);
            Graphics.ExecuteCommandBuffer(cmd);
        }
        finally
        {
            cmd.Release();
            RenderTexture.ReleaseTemporary(big);
            RenderTexture.ReleaseTemporary(bigSurface);
        }
        Card.SetTexture("_Albedo", albedo);
        Card.SetTexture("_Surface", surface);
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
        Object.Destroy(bake);
    }
}
