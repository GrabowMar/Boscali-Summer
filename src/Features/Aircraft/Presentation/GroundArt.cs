using System;
using System.Collections.Generic;
using System.IO;
using BoscaliSummer.Core.Assets;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

// The meshes, materials and textures of one or more models, released together.
internal sealed class GroundArtSet
{
    internal readonly bool Interior; // "body" is a room lit by its own glow, not paint in the sun

    internal GroundArtSet(bool interior = false)
    {
        Interior = interior;
    }

    internal readonly Dictionary<string, Material> Materials = new Dictionary<string, Material>(StringComparer.Ordinal);
    internal readonly Dictionary<string, Texture2D> Textures = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
    internal readonly List<Object> Owned = new List<Object>();

    internal void Release()
    {
        foreach (Object o in Owned)
            if (o != null) Object.Destroy(o);
        Owned.Clear();
        Materials.Clear();
        Textures.Clear();
    }
}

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
    private const float CharredShade = 0.22f; // wreck paint and gloss, as a share of the live vehicle's

    private static readonly int MetallicGlossMapId = ShaderIds.MetallicGlossMap;
    private static readonly int OcclusionMapId = ShaderIds.OcclusionMap;

    private const float RoomShare = 0.3f, RoomGloss = 0.2f; // how much of the sun and the sky an interior takes, as a colour; its sheen

    private sealed class DeferredSkin
    {
        internal string ArtPrefix;
        internal string Key;
        internal Material Material;
        internal Material CharredMaterial;
        internal Color FallbackBaseColor;
        internal Texture2D FlatMask;
        internal bool Loaded;
    }

    // The vehicles' own, for as long as their prefabs live.
    private static readonly GroundArtSet vehicles = new GroundArtSet();
    private static readonly Dictionary<string, List<DeferredSkin>> deferredByPrefix = new Dictionary<string, List<DeferredSkin>>(StringComparer.Ordinal);
    private static readonly Dictionary<Material, DeferredSkin> deferredByMaterial = new Dictionary<Material, DeferredSkin>();
    private static readonly HashSet<string> loadedPrefixes = new HashSet<string>(StringComparer.Ordinal);
    private static readonly HashSet<string> deferredTextureKeys = new HashSet<string>(StringComparer.Ordinal);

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
            Read(spec.Model, spec.ArtPrefix, data, vehicle, anchor.transform, vehicles, deferTextures: true);
            if (!string.IsNullOrEmpty(spec.ArtPrefix) && deferredByPrefix.ContainsKey(spec.ArtPrefix))
            {
                if (!vehicle.gameObject.TryGetComponent(out LazyGroundTextureBinder binder))
                    binder = vehicle.gameObject.AddComponent<LazyGroundTextureBinder>();
                binder.Configure(spec.ArtPrefix);
            }
            return anchor;
        }
        catch (Exception e)
        {
            Object.DestroyImmediate(anchor);
            ModLog.WarnOnce("ground.art." + spec.JsonKey, e);
            return null;
        }
    }

    // An interior under the vehicle, switched off, or null. Everything it loads goes into the caller's set.
    internal static GameObject BuildInterior(GroundCockpit cockpit, GroundVehicle vehicle, GroundArtSet set)
    {
        byte[] data = AssetStore.Bytes(cockpit.Model, MaxModelBytes);
        if (data == null) return null;
        var root = new GameObject("BoscaliCockpit") { layer = vehicle.gameObject.layer };
        root.SetActive(false);
        root.transform.SetParent(vehicle.transform, false);
        try
        {
            Read(cockpit.Model, cockpit.Art, data, vehicle, root.transform, set);
        }
        catch (Exception e)
        {
            Object.DestroyImmediate(root);
            ModLog.WarnOnce("ground.art." + cockpit.Art, e);
            return null;
        }
        foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
        return root;
    }

    // The panel of a track that a train lays (one straight mesh, its middle at the anchor) in every bend of TrainWay, from the
    // sharpest to the left to the sharpest to the right, or null when it is not shipped. Released with the vehicles.
    internal static Mesh[] TrackPanels(string art, GroundVehicle vehicle, out Material material)
    {
        material = null;
        byte[] data = AssetStore.Bytes(art + ".model", MaxModelBytes);
        if (data == null) return null;
        var anchor = new GameObject(art) { layer = vehicle.gameObject.layer };
        anchor.transform.SetParent(vehicle.transform, false);
        try
        {
            Read(art + ".model", art, data, vehicle, anchor.transform, vehicles, uploadVisualMeshes: false);
            MeshRenderer panel = anchor.GetComponentInChildren<MeshRenderer>(true);
            if (panel == null) throw new InvalidDataException(art + " has no mesh");
            Mesh straight = panel.GetComponent<MeshFilter>().sharedMesh;
            var bent = new Mesh[2 * TrainWay.MostBent + 1];
            for (int i = 0; i < bent.Length; i++) bent[i] = i == TrainWay.MostBent ? straight : Bent(straight, i - TrainWay.MostBent);
            if (straight != null && straight.isReadable) straight.UploadMeshData(true);
            material = panel.sharedMaterial;
            return bent;
        }
        catch (Exception e)
        {
            ModLog.WarnOnce("ground.art." + art, e);
            return null;
        }
        finally
        {
            Object.DestroyImmediate(anchor);
        }
    }

    private static Mesh Bent(Mesh straight, int step)
    {
        Mesh mesh = Object.Instantiate(straight);
        vehicles.Owned.Add(mesh);
        mesh.name = straight.name + "_" + step;
        Vector3[] points = mesh.vertices, normals = mesh.normals;
        for (int i = 0; i < points.Length; i++)
        {
            normals[i] = Quaternion.AngleAxis(step * TrainWay.BendStep * points[i].z * Mathf.Rad2Deg, Vector3.up) * normals[i];
            TrainWay.Bend(step, ref points[i].x, ref points[i].z);
        }
        mesh.vertices = points;
        mesh.normals = normals;
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        mesh.UploadMeshData(true);
        return mesh;
    }

    internal static void Release()
    {
        deferredByPrefix.Clear();
        deferredByMaterial.Clear();
        loadedPrefixes.Clear();
        deferredTextureKeys.Clear();
        vehicles.Release();
    }

    internal static void EnsureTexturesForPrefab(GameObject unitPrefab)
    {
        if (unitPrefab != null && unitPrefab.TryGetComponent(out LazyGroundTextureBinder binder))
            binder.EnsureBound();
    }

    // Loads and binds the deferred BSC3 textures for one vehicle art prefix (both live and .charred materials).
    internal static void EnsureTextures(string artPrefix)
    {
        if (string.IsNullOrEmpty(artPrefix) || loadedPrefixes.Contains(artPrefix)) return;
        if (!deferredByPrefix.TryGetValue(artPrefix, out List<DeferredSkin> skins)) return;
        loadedPrefixes.Add(artPrefix);
        for (int i = 0; i < skins.Count; i++)
        {
            DeferredSkin skin = skins[i];
            if (skin.Material == null) continue;
            Texture2D baseMap = Texture(skin.Key + "_b", false, vehicles, trackDeferred: true);
            Texture2D normalMap = Texture(skin.Key + "_n", true, vehicles, trackDeferred: true);
            Texture2D maskMap = Texture(skin.Key + "_m", true, vehicles, trackDeferred: true);
            Color liveTint = baseMap != null ? Color.white : skin.FallbackBaseColor;
            ApplySkinMaps(skin.Material, baseMap, normalMap, maskMap, skin.FlatMask, liveTint);
            if (skin.CharredMaterial != null)
                ApplySkinMaps(skin.CharredMaterial, baseMap, normalMap, maskMap, skin.FlatMask, ScaleRgb(liveTint, CharredShade));
            skin.Loaded = true;
        }
    }

    // Evicts ONLY deferred vehicle BSC3 textures on Menu return, restoring fallback maps and colors on both live
    // and .charred template materials so TrackPanels, Solid flat masks, and BuildInterior stay untouched.
    internal static void ReleaseTextures()
    {
        if (loadedPrefixes.Count == 0 && deferredTextureKeys.Count == 0) return;
        foreach (List<DeferredSkin> skins in deferredByPrefix.Values)
        {
            for (int i = 0; i < skins.Count; i++)
            {
                DeferredSkin skin = skins[i];
                if (skin.Material != null)
                    ApplySkinMaps(skin.Material, null, null, null, skin.FlatMask, skin.FallbackBaseColor);
                if (skin.CharredMaterial != null)
                    ApplySkinMaps(skin.CharredMaterial, null, null, null, skin.FlatMask, ScaleRgb(skin.FallbackBaseColor, CharredShade));
                skin.Loaded = false;
            }
        }
        var doomed = new HashSet<Object>();
        foreach (string texKey in deferredTextureKeys)
        {
            if (vehicles.Textures.TryGetValue(texKey, out Texture2D tex))
            {
                vehicles.Textures.Remove(texKey);
                if (tex != null)
                {
                    doomed.Add(tex);
                    Object.Destroy(tex);
                }
            }
        }
        if (doomed.Count > 0) vehicles.Owned.RemoveAll(o => o == null || doomed.Contains(o));
        deferredTextureKeys.Clear();
        loadedPrefixes.Clear();
    }

    private static void ApplySkinMaps(Material mat, Texture2D baseMap, Texture2D normalMap, Texture2D maskMap, Texture2D flatMask, Color baseColor)
    {
        mat.SetTexture(ShaderIds.BaseMap, baseMap != null ? baseMap : Texture2D.whiteTexture);
        mat.SetColor(ShaderIds.BaseColor, baseColor);
        mat.SetTexture(ShaderIds.BumpMap, normalMap != null ? normalMap : Texture2D.normalTexture);
        mat.SetTexture(MetallicGlossMapId, maskMap != null ? maskMap : flatMask);
    }

    private static Color ScaleRgb(Color tint, float factor) =>
        new Color(tint.r * factor, tint.g * factor, tint.b * factor, tint.a);

    private static void Read(string model, string art, byte[] data, GroundVehicle vehicle, Transform anchor, GroundArtSet set, bool uploadVisualMeshes = true, bool deferTextures = false)
    {
        using var input = new BinaryReader(FastCodec.OpenCompressedReadStream(data, 0, data.Length, MaxModelBytes));
        if (input.ReadInt32() != Magic || input.ReadInt32() != 2) throw new InvalidDataException(model + " is not a BSMP v2 model");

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
            palette[i] = name == "track" && track != null ? track : MaterialFor(art, art + "." + name, name, linear, metallic, smoothness, skin, set, deferTextures);
        }

        int layer = anchor.gameObject.layer;
        int count = input.ReadInt32();
        var nodes = new List<Transform>(count);
        for (int n = 0; n < count; n++)
        {
            var go = new GameObject(input.ReadString()) { layer = layer };
            int parent = input.ReadInt32();
            var position = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
            if (parent >= nodes.Count) throw new InvalidDataException(model + ": node " + go.name + " precedes its parent");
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
            set.Owned.Add(mesh);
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
            // col_* proxies only give GroundBinding.ReplaceColliders their bounds; keep them readable and never draw them.
            bool isColliderProxy = go.name.StartsWith("col_", StringComparison.Ordinal);
            if (uploadVisualMeshes && !isColliderProxy) mesh.UploadMeshData(true);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            if (!isColliderProxy) go.AddComponent<MeshRenderer>().sharedMaterials = used;
        }
    }

    private static Material MaterialFor(string artPrefix, string key, string name, Color linear, float metallic, float smoothness, Material skin, GroundArtSet set, bool deferTextures)
    {
        if (set.Materials.TryGetValue(key, out Material cached) && cached != null) return cached;
        Material material;
        if (name != "body" && name != "body2") material = Plain(key, linear, metallic, smoothness, skin);
        else if (set.Interior) material = Room(key, linear, skin, set);
        else material = Skin(artPrefix, key, linear, metallic, smoothness, skin, set, deferTextures);
        if (name == "emit")
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor(ShaderIds.EmissionColor, linear.gamma * 2f);
        }
        set.Owned.Add(material);
        set.Materials[key] = material;
        return material;
    }

    // The donor skin keeps its shader keywords (so its compiled variant is used); only the maps change. A missing map
    // becomes a neutral one: white base tinted by the BSMP colour, flat normal, BSMP metallic/smoothness.
    private static Material Skin(string artPrefix, string key, Color linear, float metallic, float smoothness, Material skin, GroundArtSet set, bool deferTextures)
    {
        Material m = skin != null ? new Material(skin) : new Material(Shader.Find(LitShader));
        m.name = key;
        Color fallbackColor = linear.gamma;
        Texture2D flatMask = null;
        Texture2D baseMap = null;
        Texture2D normalMap = null;
        Texture2D maskMap = null;
        if (deferTextures && ReferenceEquals(set, vehicles))
        {
            flatMask = Solid(key + "_m.flat", new Color(metallic, 0f, 0f, smoothness), set);
        }
        else
        {
            baseMap = Texture(key + "_b", false, set);
            normalMap = Texture(key + "_n", true, set);
            maskMap = Texture(key + "_m", true, set);
            if (maskMap == null) flatMask = Solid(key + "_m.flat", new Color(metallic, 0f, 0f, smoothness), set);
        }
        m.SetTexture(ShaderIds.BaseMap, baseMap != null ? baseMap : Texture2D.whiteTexture);
        m.SetColor(ShaderIds.BaseColor, baseMap != null ? Color.white : fallbackColor);
        m.SetTexture(ShaderIds.BumpMap, normalMap != null ? normalMap : Texture2D.normalTexture);
        m.SetFloat(ShaderIds.BumpScale, 1f);
        m.EnableKeyword("_NORMALMAP");
        m.SetTexture(MetallicGlossMapId, maskMap != null ? maskMap : flatMask);
        m.SetFloat(ShaderIds.Smoothness, 1f);
        m.SetFloat(ShaderIds.SmoothnessTextureChannel, 0f);
        m.EnableKeyword("_METALLICSPECGLOSSMAP");
        m.SetTexture(OcclusionMapId, Texture2D.whiteTexture); // AO is baked into _b
        m.SetTexture(ShaderIds.EmissionMap, null);
        m.SetColor(ShaderIds.EmissionColor, Color.black);
        if (deferTextures && ReferenceEquals(set, vehicles) && !string.IsNullOrEmpty(artPrefix))
        {
            var deferred = new DeferredSkin
            {
                ArtPrefix = artPrefix,
                Key = key,
                Material = m,
                FallbackBaseColor = fallbackColor,
                FlatMask = flatMask,
            };
            if (!deferredByPrefix.TryGetValue(artPrefix, out List<DeferredSkin> list))
                deferredByPrefix[artPrefix] = list = new List<DeferredSkin>(2);
            list.Add(deferred);
            deferredByMaterial[m] = deferred;
        }
        return m;
    }

    // The inside of a cockpit. Its walls shut out neither sun nor sky (the game's shadows are too coarse for a room this
    // small), so it takes little of either and glows by itself, as brightly as GroundCockpitRoom says; the light that falls
    // in through the windows is painted into its one map. No normal map: the game's build has no URP/Lit variant for it
    // together with emission, and such a material draws black.
    private static Material Room(string key, Color linear, Material skin, GroundArtSet set)
    {
        Material m = Plain(key, linear, 0f, RoomGloss, skin);
        Texture2D map = Texture(key + "_b", false, set);
        if (map == null) return m;
        m.SetTexture(ShaderIds.BaseMap, map);
        m.SetColor(ShaderIds.BaseColor, new Color(RoomShare, RoomShare, RoomShare, 1f));
        m.SetTexture(ShaderIds.EmissionMap, map);
        m.SetColor(ShaderIds.EmissionColor, Color.black);
        m.EnableKeyword("_EMISSION");
        return m;
    }

    // A burnt copy of one of our materials for the wreck (GroundBinding.SetWreck): same maps, near black, matte, no glow.
    internal static Material Charred(Material source)
    {
        if (source == null) return null;
        string key = source.name + ".charred";
        if (vehicles.Materials.TryGetValue(key, out Material cached) && cached != null) return cached;
        var m = new Material(source) { name = key };
        Color tint = m.HasProperty(ShaderIds.BaseColor) ? m.GetColor(ShaderIds.BaseColor) : Color.white;
        m.SetColor(ShaderIds.BaseColor, new Color(tint.r * CharredShade, tint.g * CharredShade, tint.b * CharredShade, tint.a));
        if (m.HasProperty(ShaderIds.Smoothness)) m.SetFloat(ShaderIds.Smoothness, m.GetFloat(ShaderIds.Smoothness) * CharredShade);
        m.DisableKeyword("_EMISSION");
        m.SetColor(ShaderIds.EmissionColor, Color.black);
        vehicles.Owned.Add(m);
        vehicles.Materials[key] = m;
        if (deferredByMaterial.TryGetValue(source, out DeferredSkin deferred))
            deferred.CharredMaterial = m;
        return m;
    }

    private static Material Plain(string key, Color linear, float metallic, float smoothness, Material skin)
    {
        var m = new Material(skin != null ? skin.shader : Shader.Find(LitShader)) { name = key };
        m.SetColor(ShaderIds.BaseColor, linear.gamma);
        m.SetFloat(ShaderIds.Metallic, metallic);
        m.SetFloat(ShaderIds.Smoothness, smoothness);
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

    // The donor's belt material; a wheeled donor has none, so the stock battle tank lends its.
    private static Material DonorTrack(GroundVehicle vehicle)
    {
        Material own = Belt(vehicle);
        if (own != null || !Encyclopedia.Lookup.TryGetValue("MBT", out UnitDefinition tank) || tank == null || tank.unitPrefab == null) return own;
        return Belt(tank.unitPrefab.GetComponent<GroundVehicle>());
    }

    private static Material Belt(GroundVehicle vehicle)
    {
        if (vehicle == null || GameRefs.GroundPathingRefs.GroundVehicleTracksRef == null) return null;
        Renderer tracks = GameRefs.GroundPathingRefs.GroundVehicleTracksRef(vehicle);
        return tracks != null ? tracks.sharedMaterial : null;
    }

    // Our own decode (AssetStore.Texture hands out non-readable textures, which cannot be compressed), cached by name,
    // misses included.
    private static Texture2D Texture(string logicalName, bool linear, GroundArtSet set, bool trackDeferred = false)
    {
        if (set.Textures.TryGetValue(logicalName, out Texture2D cached)) return cached;
        Texture2D texture = null;
        byte[] png = AssetStore.Bytes(logicalName, MaxTextureBytes);
        if (png != null && AssetStore.TryLoadBsc3(png, logicalName, linear, out Texture2D bsc3, TextureWrapMode.Repeat, FilterMode.Trilinear, 4))
        {
            texture = bsc3;
            set.Owned.Add(texture);
        }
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
                set.Owned.Add(texture);
            }
            else
            {
                Object.Destroy(texture);
                texture = null;
                ModLog.WarnOnce("ground.texture." + logicalName, logicalName + " is not a readable PNG");
            }
        }
        set.Textures[logicalName] = texture;
        if (trackDeferred) deferredTextureKeys.Add(logicalName);
        return texture;
    }

    private static Texture2D Solid(string name, Color value, GroundArtSet set)
    {
        if (set.Textures.TryGetValue(name, out Texture2D cached) && cached != null) return cached;
        var texture = new Texture2D(4, 4, TextureFormat.RGBA32, false, true) { name = name };
        var pixels = new Color[16];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = value;
        texture.SetPixels(pixels);
        texture.Apply(false, true);
        set.Owned.Add(texture);
        set.Textures[name] = texture;
        return texture;
    }
}

// Binds a ground vehicle's deferred BSC3 skin textures on first live spawn or Encyclopedia/Hangar preview.
internal sealed class LazyGroundTextureBinder : MonoBehaviour
{
    [SerializeField] private string artPrefix;

    internal void Configure(string prefix) => artPrefix = prefix;

    internal void EnsureBound()
    {
        if (!string.IsNullOrEmpty(artPrefix)) GroundArt.EnsureTextures(artPrefix);
    }

    private void Awake() => EnsureBound();

    private void OnEnable() => EnsureBound();
}
