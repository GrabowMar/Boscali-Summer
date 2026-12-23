using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Builds a ground vehicle's model at load time from its BSMP v2 stream (aircraft/megaplane/tools/export_bsmp.py, read
// like MegaplaneSkywellPod.Load): one GameObject per node, meshes, and materials. "body"/"body2" clone the donor's
// URP/Lit skin with our <ArtPrefix>.<material>_b/_n/_m PNGs (DXT-compressed, non-readable), "track" is the donor's
// scrolling track material, anything else ("glass", "emit") is plain Lit from the BSMP colour.
internal static class GroundArt
{
    private const int Magic = 0x504D5342; // "BSMP"
    private const string LitShader = "Universal Render Pipeline/Lit";
    private const int MaxModelBytes = 32 * 1024 * 1024;
    private const int MaxTextureBytes = 32 * 1024 * 1024;
    private const int ReadyMagic = 0x33435342; // "BSC3"
    private const int ReadyHeader = 16;
    private const float CharredShade = 0.22f; // wreck paint and gloss, as a share of the live vehicle's

    private static readonly Dictionary<string, Material> materials = new Dictionary<string, Material>(StringComparer.Ordinal);
    private static readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
    private static readonly List<Object> owned = new List<Object>();

    // The model's anchor under the vehicle root (the caller places it at y = -ride height), or null when the model is
    // not shipped or unreadable: the template then keeps the donor's visuals.
    internal static GameObject Build(GroundSpec spec, GroundVehicle vehicle)
    {
        byte[] data = string.IsNullOrEmpty(spec.Model) ? null : AssetStore.Bytes(spec.Model, MaxModelBytes);
        if (data == null) return null;
        var anchor = new GameObject(spec.JsonKey + "_Art") { layer = vehicle.gameObject.layer };
        anchor.transform.SetParent(vehicle.transform, false);
        try
        {
            Read(spec, data, vehicle, anchor.transform);
            return anchor;
        }
        catch (Exception e)
        {
            Object.DestroyImmediate(anchor);
            ModLog.WarnOnce("ground.art." + spec.JsonKey, e);
            return null;
        }
    }

    internal static void Release()
    {
        foreach (Object o in owned)
            if (o != null) Object.Destroy(o);
        owned.Clear();
        materials.Clear();
        textures.Clear();
    }

    private static void Read(GroundSpec spec, byte[] data, GroundVehicle vehicle, Transform anchor)
    {
        Stream stream = new MemoryStream(data, false);
        if (data.Length > 2 && data[0] == 0x1f && data[1] == 0x8b) stream = new GZipStream(stream, CompressionMode.Decompress);
        using var input = new BinaryReader(stream);
        if (input.ReadInt32() != Magic || input.ReadInt32() != 2) throw new InvalidDataException(spec.Model + " is not a BSMP v2 model");

        Material skin = DonorSkin(vehicle);
        Material track = DonorTrack(vehicle);
        var palette = new Material[input.ReadInt32()];
        for (int i = 0; i < palette.Length; i++)
        {
            string name = input.ReadString();
            var linear = new Color(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
            float metallic = input.ReadSingle(), smoothness = input.ReadSingle();
            input.ReadSingle(); // alpha
            input.ReadBoolean(); // tiled
            palette[i] = name == "track" && track != null ? track : MaterialFor(spec, name, linear, metallic, smoothness, skin);
        }

        int layer = anchor.gameObject.layer;
        int count = input.ReadInt32();
        var nodes = new List<Transform>(count);
        for (int n = 0; n < count; n++)
        {
            var go = new GameObject(input.ReadString()) { layer = layer };
            int parent = input.ReadInt32();
            var position = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
            if (parent >= nodes.Count) throw new InvalidDataException(spec.Model + ": node " + go.name + " precedes its parent");
            go.transform.SetParent(parent < 0 ? anchor : nodes[parent], false);
            go.transform.localPosition = parent < 0 ? Vector3.zero : position; // roots sit on the anchor
            nodes.Add(go.transform);

            int vertices = input.ReadInt32();
            if (vertices <= 0) continue;
            var points = new Vector3[vertices];
            var normals = new Vector3[vertices];
            var uv = new Vector2[vertices];
            for (int i = 0; i < vertices; i++)
            {
                points[i] = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                normals[i] = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                uv[i] = new Vector2(input.ReadSingle(), input.ReadSingle());
            }
            var mesh = new Mesh
            {
                name = "BS_Ground_" + go.name,
                indexFormat = vertices <= ushort.MaxValue ? IndexFormat.UInt16 : IndexFormat.UInt32,
                vertices = points, normals = normals, uv = uv,
            };
            owned.Add(mesh);
            int submeshes = input.ReadInt32();
            mesh.subMeshCount = submeshes;
            var used = new Material[submeshes];
            for (int s = 0; s < submeshes; s++)
            {
                used[s] = palette[input.ReadInt32()];
                var triangles = new int[input.ReadInt32()];
                for (int i = 0; i < triangles.Length; i++) triangles[i] = input.ReadInt32();
                mesh.SetTriangles(triangles, s, false);
            }
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            // col_* proxies only give GroundBinding.ReplaceColliders their bounds; they are never drawn.
            if (!go.name.StartsWith("col_", StringComparison.Ordinal)) go.AddComponent<MeshRenderer>().sharedMaterials = used;
        }
    }

    private static Material MaterialFor(GroundSpec spec, string name, Color linear, float metallic, float smoothness, Material skin)
    {
        string key = spec.ArtPrefix + "." + name;
        if (materials.TryGetValue(key, out Material cached) && cached != null) return cached;
        Material material = name == "body" || name == "body2"
            ? Skin(key, linear, metallic, smoothness, skin)
            : Plain(key, linear, metallic, smoothness, skin);
        if (name == "emit")
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", linear.gamma * 2f);
        }
        owned.Add(material);
        materials[key] = material;
        return material;
    }

    // The donor skin keeps its shader keywords (so its compiled variant is used); only the maps change. A missing map
    // becomes a neutral one: white base tinted by the BSMP colour, flat normal, BSMP metallic/smoothness.
    private static Material Skin(string key, Color linear, float metallic, float smoothness, Material skin)
    {
        Material m = skin != null ? new Material(skin) : new Material(Shader.Find(LitShader));
        m.name = key;
        Texture2D baseMap = Texture(key + "_b", false);
        Texture2D normalMap = Texture(key + "_n", true);
        Texture2D maskMap = Texture(key + "_m", true);
        m.SetTexture("_BaseMap", baseMap != null ? baseMap : Texture2D.whiteTexture);
        m.SetColor("_BaseColor", baseMap != null ? Color.white : linear.gamma);
        m.SetTexture("_BumpMap", normalMap != null ? normalMap : Texture2D.normalTexture);
        m.SetFloat("_BumpScale", 1f);
        m.EnableKeyword("_NORMALMAP");
        m.SetTexture("_MetallicGlossMap", maskMap != null ? maskMap : Solid(key + "_m.flat", new Color(metallic, 0f, 0f, smoothness)));
        m.SetFloat("_Smoothness", 1f);
        m.SetFloat("_SmoothnessTextureChannel", 0f);
        m.EnableKeyword("_METALLICSPECGLOSSMAP");
        m.SetTexture("_OcclusionMap", Texture2D.whiteTexture); // AO is baked into _b
        m.SetTexture("_EmissionMap", null);
        m.SetColor("_EmissionColor", Color.black);
        return m;
    }

    // A burnt copy of one of our materials for the wreck (GroundBinding.SetWreck): same maps, near black, matte, no glow.
    internal static Material Charred(Material source)
    {
        if (source == null) return null;
        string key = source.name + ".charred";
        if (materials.TryGetValue(key, out Material cached) && cached != null) return cached;
        var m = new Material(source) { name = key };
        Color tint = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : Color.white;
        m.SetColor("_BaseColor", new Color(tint.r * CharredShade, tint.g * CharredShade, tint.b * CharredShade, tint.a));
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", m.GetFloat("_Smoothness") * CharredShade);
        m.DisableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", Color.black);
        owned.Add(m);
        materials[key] = m;
        return m;
    }

    private static Material Plain(string key, Color linear, float metallic, float smoothness, Material skin)
    {
        var m = new Material(skin != null ? skin.shader : Shader.Find(LitShader)) { name = key };
        m.SetColor("_BaseColor", linear.gamma);
        m.SetFloat("_Metallic", metallic);
        m.SetFloat("_Smoothness", smoothness);
        return m;
    }

    // The donor's URP/Lit paint, preferring one already compiled with normal and metallic maps.
    private static Material DonorSkin(GroundVehicle vehicle)
    {
        Material any = null;
        foreach (MeshRenderer r in vehicle.GetComponentsInChildren<MeshRenderer>(true))
        {
            foreach (Material m in r.sharedMaterials)
            {
                if (m == null || m.shader == null || m.shader.name != LitShader) continue;
                if (m.IsKeywordEnabled("_NORMALMAP") && m.IsKeywordEnabled("_METALLICSPECGLOSSMAP")) return m;
                if (any == null) any = m;
            }
        }
        return any;
    }

    private static Material DonorTrack(GroundVehicle vehicle)
    {
        var tracks = GameRefs.GroundRefs.VehicleTracks?.GetValue(vehicle) as Renderer;
        return tracks != null ? tracks.sharedMaterial : null;
    }

    // Our own decode (AssetStore.Texture hands out non-readable textures, which cannot be compressed), cached by name,
    // misses included.
    private static Texture2D Texture(string logicalName, bool linear)
    {
        if (textures.TryGetValue(logicalName, out Texture2D cached)) return cached;
        Texture2D texture = null;
        byte[] png = AssetStore.Bytes(logicalName, MaxTextureBytes);
        if (png != null && png.Length > ReadyHeader && BitConverter.ToInt32(png, 0) == ReadyMagic) texture = Ready(logicalName, png, linear);
        else if (png != null)
        {
            texture = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear)
            {
                name = logicalName,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
            };
            if (ImageConversion.LoadImage(texture, png, false))
            {
                texture.Apply(true, false);
                if ((texture.width & 3) == 0 && (texture.height & 3) == 0) texture.Compress(false);
                texture.Apply(false, true);
                owned.Add(texture);
            }
            else
            {
                Object.Destroy(texture);
                texture = null;
                ModLog.WarnOnce("ground.texture." + logicalName, logicalName + " is not a readable PNG");
            }
        }
        textures[logicalName] = texture;
        return texture;
    }

    // The pack step's finished DXT5 mip chain (nomodkit bsa "bc3"): copied as it is. Decoding and compressing the seven
    // vehicles' PNGs took 2.4 s of every start.
    private static Texture2D Ready(string logicalName, byte[] data, bool linear)
    {
        int width = BitConverter.ToInt32(data, 4), height = BitConverter.ToInt32(data, 8), mips = BitConverter.ToInt32(data, 12);
        var texture = new Texture2D(width, height, TextureFormat.DXT5, mips, linear)
        {
            name = logicalName,
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 4,
        };
        owned.Add(texture);
        for (int mip = 0, at = ReadyHeader; mip < mips; mip++)
        {
            texture.SetPixelData(data, mip, at);
            at += Math.Max(1, (width >> mip) / 4) * Math.Max(1, (height >> mip) / 4) * 16;
        }
        texture.Apply(false, true);
        return texture;
    }

    private static Texture2D Solid(string name, Color value)
    {
        if (textures.TryGetValue(name, out Texture2D cached) && cached != null) return cached;
        var texture = new Texture2D(4, 4, TextureFormat.RGBA32, false, true) { name = name };
        var pixels = new Color[16];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = value;
        texture.SetPixels(pixels);
        texture.Apply(false, true);
        owned.Add(texture);
        textures[name] = texture;
        return texture;
    }
}
