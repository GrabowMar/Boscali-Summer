using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using BepInEx;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.Sprites;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// The part of the 3D relief map that loads the baked height file and satellite picture and builds the hidden terrain
/// meshes, colliders, sea and materials in steps over several frames.
/// </summary>
internal static partial class MfdTerrainRelief
{
    private static bool LoadHeightfield()
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        source = level != null ? level.LoadedMapSettings : null;
        string textureName = sprite.texture != null ? sprite.texture.name : null;
        mapAssetName = string.Equals(textureName, SupportedMap, StringComparison.OrdinalIgnoreCase)
            ? SupportedMap : string.Equals(textureName, NavalMap, StringComparison.OrdinalIgnoreCase)
            ? NavalMap : string.Equals(textureName, InlandMap, StringComparison.OrdinalIgnoreCase)
            ? InlandMap : SafeAssetName(sprite.name) ? sprite.name :
            SafeAssetName(textureName) ? textureName : null;
        if (source == null || source.MapSize.x <= 0f || source.MapSize.y <= 0f ||
            mapAssetName == null)
            return Unavailable(MfdStrings.Map.NoMatchingBakedTerrainUsingTheNative);
        string external = MapAssetPath(mapAssetName + ".bmap");
        bool custom = File.Exists(external);
        bool bundled = mapAssetName == SupportedMap || mapAssetName == NavalMap || mapAssetName == InlandMap || OwnMap(mapAssetName);
        if (!custom && !bundled)
            return Unavailable(MfdStrings.Map.NoMatchingBakedTerrainUsingTheNative);
        try
        {
            ushort[] encoded = null;
            float width = 0f, height = 0f;
            bool own = OwnMap(mapAssetName);
            string ownResource = OwnPrefix + mapAssetName + ".bmap";
            if (!custom && own && !AssetStore.Has(ownResource))
            {
                var derived = MapBuilds.ReliefGrid(mapAssetName);
                if (!derived.HasValue || derived.Value.side != Samples || derived.Value.encoded == null ||
                    derived.Value.encoded.Length != Samples * Samples)
                    return Unavailable(MfdStrings.Map.TerrainAssetMissingOrInvalidUsingThe);
                width = derived.Value.width;
                height = derived.Value.height;
                seaLevel = derived.Value.seaLevel;
                encoded = derived.Value.encoded;
            }
            else
            {
                string resource = own ? ownResource :
                    mapAssetName == NavalMap ? NavalHeightResource :
                    mapAssetName == InlandMap ? InlandHeightResource : HeightResource;
                using Stream stream = custom ? File.OpenRead(external) : AssetStore.Open(resource);
                if (stream == null)
                    return Unavailable(MfdStrings.Map.TerrainAssetMissingOrInvalidUsingThe);
                if (!ReliefCodec.DecodeBmap(stream, Samples, SeaLevel, out width, out height, out seaLevel, out encoded))
                    return Unavailable(MfdStrings.Map.TerrainAssetHeaderInvalidUsingTheNative);
            }
            if (!float.IsFinite(width) || !float.IsFinite(height) || !float.IsFinite(seaLevel) ||
                Mathf.Abs(width - source.MapSize.x) > 1f || Mathf.Abs(height - source.MapSize.y) > 1f)
                return Unavailable(MfdStrings.Map.TerrainAssetMapSizeDiffersUsingThe);

            heights = new float[Samples * Samples];
            land = new bool[heights.Length];
            int landCount = 0;
            for (int i = 0; i < heights.Length; i++)
            {
                ushort sample = encoded[i];
                land[i] = sample != 0;
                heights[i] = sample == 0 ? seaLevel : seaLevel + (sample - 1) * 0.25f;
                highestModelPoint = Mathf.Max(highestModelPoint,
                    (heights[i] - seaLevel) * VerticalScale * ModelWidth / 81920f);
                if (land[i]) landCount++;
            }

            if (landCount < (own || mapAssetName == NavalMap ? 256 : 1024)) return Unavailable(MfdStrings.Map.TerrainAssetHasTooLittleLand);
            ReliefHoles.FillRaised(heights, land, Samples, seaLevel, CutOutRimRise);
            dryLand = new bool[land.Length];
            for (int i = 0; i < dryLand.Length; i++)
                dryLand[i] = land[i] && heights[i] > 0f;
            ShelveFlatSea();
        }
        catch (IOException error) { return Unavailable(MfdStrings.Map.TerrainAssetCouldNotBeRead(error.Message)); }
        catch (UnauthorizedAccessException) { return Unavailable(MfdStrings.Map.TerrainAssetAccessDenied); }
        ready = true;
        return true;
    }

    private static void ShelveFlatSea()
    {
        for (int i = 0; i < heights.Length; i++)
            if (heights[i] < 0f) return;
        for (int i = 0; i < heights.Length; i++)
            if (!dryLand[i]) heights[i] = -FlatSeaDepth;
    }

    private const float FlatSeaDepth = 60f;

    private static bool SafeAssetName(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 64) return false;
        foreach (char c in name)
            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                (c >= '0' && c <= '9') || c == '_' || c == '-')) return false;
        return true;
    }

    private static string MapAssetPath(string file) =>
        Path.Combine(Paths.ConfigPath, "BoscaliSummer", "Maps", file);

    private static bool Unavailable(string reason)
    {
        unavailable = true;
        Plugin.Logger.LogWarning("[MAP] " + reason);
        return false;
    }

    private const int TileCount = 16;
    private static int tilesBuilt;
    private static bool styleTried;
    private sealed class PendingBake { internal Task Bake; internal MeshCollider Collider; internal Mesh Mesh; }
    private static readonly List<PendingBake> pendingBakes = new List<PendingBake>(TileCount);

    internal static void Prewarm()
    {
        if (unavailable || (sceneRoot != null && tilesBuilt >= TileCount && pendingBakes.Count == 0)) return;
        if (CommandSettings.Current?.MapRelief3D?.Value != true ||
            CommandSettings.Current?.MapTerrainImage?.Value != true) return;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        Image image = map != null && map.mapImage != null ? MapImageComponent(map.mapImage) : null;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        if (image == null || image.sprite == null || level == null || level.LoadedMapSettings == null) return;   // the map is still loading
        DropIfMapChanged(map, image.sprite);
        owner = map;
        sprite = image.sprite;
        if (!ready) { LoadHeightfield(); return; }
        BuildScene();
    }

    private static bool BuildScene()
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null) return Unavailable(MfdStrings.Map.DisplayShaderUnavailableUsingTheNativeMap);
        if (sceneRoot == null)
        {
            if (!styleTried)
            {
                styleTried = true;
                LoadStyle();
                return false;
            }
            if (shore == null || shore.Length != land.Length)
            {
                shore = ReliefLight.CoastDistance(dryLand, Samples);
                return false;
            }
            BuildShell(shader);
            return false;
        }
        AttachBakedColliders();
        if (tilesBuilt < TileCount)
        {
            BuildTile(tilesBuilt % 4, tilesBuilt / 4);
            tilesBuilt++;
        }
        return tilesBuilt >= TileCount;
    }

    // A collider only takes its mesh once the worker bake is done; assigning it earlier bakes on the main thread.
    private static void AttachBakedColliders()
    {
        for (int i = pendingBakes.Count - 1; i >= 0; i--)
        {
            PendingBake pending = pendingBakes[i];
            if (!pending.Bake.IsCompleted) continue;
            pendingBakes.RemoveAt(i);
            if (pending.Bake.IsFaulted)
                ModLog.WarnOnce("relief.bake", pending.Bake.Exception?.GetBaseException());
            if (pending.Collider == null || pending.Mesh == null) continue;
            pending.Collider.sharedMesh = pending.Mesh;
            colliders.Add(pending.Collider);
        }
    }

    private static void WaitForBakes()
    {
        foreach (PendingBake pending in pendingBakes)
            if (!pending.Bake.IsCompleted) pending.Bake.Wait();
        pendingBakes.Clear();
    }

    private static void BuildTile(int tx, int tz)
    {
        Mesh mesh = MakeTile(tx, tz);
        meshes.Add(mesh);

        EntityId meshId = mesh.GetEntityId();
        var tile = new GameObject("Terrain", typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider));
        tile.layer = TerrainLayer;
        tile.transform.SetParent(sceneRoot.transform, false);
        tile.GetComponent<MeshFilter>().sharedMesh = mesh;
        tile.GetComponent<MeshRenderer>().sharedMaterial = groundMaterial;
        pendingBakes.Add(new PendingBake {
            Bake = Task.Run(() => Physics.BakeMesh(meshId, false, MeshColliderCookingOptions.CookForFasterSimulation | MeshColliderCookingOptions.EnableMeshCleaning | MeshColliderCookingOptions.WeldColocatedVertices | MeshColliderCookingOptions.UseFastMidphase)),
            Collider = tile.GetComponent<MeshCollider>(), Mesh = mesh });

        if (!fieldInGround) controlRenderers.Add(AddFieldTile(mesh, "Control", controlMaterial, 0f));
        sceneRenderersDirty = true;
    }

    private static readonly int ControlOnId = Shader.PropertyToID("_ControlOn");
    private static readonly int ControlTexId = Shader.PropertyToID("_ControlTex");
    private static readonly int PhotoBiasId = Shader.PropertyToID("_PhotoBias");
    private static readonly int PhotoScaleId = Shader.PropertyToID("_PhotoScale");
    private static readonly int MetersPerUnitId = Shader.PropertyToID("_MetersPerUnit");
    private static readonly int SeaLevelId = Shader.PropertyToID("_SeaLevel");
    private static readonly int LinearInputId = Shader.PropertyToID("_LinearInput");
    private static readonly int MapInvSpanId = Shader.PropertyToID("_MapInvSpan");
    private static readonly int HazeId = Shader.PropertyToID("_Haze");
    private static readonly int HazeRangeId = Shader.PropertyToID("_HazeRange");

    private static void BuildShell(Shader shader)
    {
        peakMeters = highestModelPoint * 81920f / (VerticalScale * ModelWidth) + seaLevel;
        tilesBuilt = 0;
        sceneRoot = new GameObject("NOAvionics.IntelligenceTerrainScene");
        sceneRoot.SetActive(false);
        sceneRoot.transform.position = new Vector3(0f, -100000f, 0f);
        sceneRoot.layer = TerrainLayer;
        sceneRenderersDirty = true;

        Shader opaque = Shader.Find("Universal Render Pipeline/Particles/Unlit");

        Shader ground = GroundShader();
        groundMaterial = new Material(ground != null ? ground : opaque != null ? opaque : shader) {
            mainTexture = styleTexture != null ? styleTexture : sprite.texture,
            color = ground != null ? Color.white : new Color32(178, 191, 181, 255) };
        fieldInGround = groundMaterial.HasProperty(ControlTexId);
        if (ground != null)
        {
            groundMaterial.SetVector(PhotoBiasId, photoBias);
            groundMaterial.SetVector(PhotoScaleId, photoScale);
            groundMaterial.SetFloat(MetersPerUnitId, 81920f / (VerticalScale * ModelWidth));
            groundMaterial.SetFloat(SeaLevelId, seaLevel);
            groundMaterial.SetFloat(LinearInputId, QualitySettings.activeColorSpace == ColorSpace.Linear ? 1f : 0f);
            if (fieldInGround)
                groundMaterial.SetVector(MapInvSpanId, new Vector4(1f / ModelSpanX, 1f / ModelSpanZ, 0f, 0f));
            groundMaterial.renderQueue = 2000;
        }
        else if (opaque != null)
        {
            groundMaterial.SetFloat(ShaderIds.Cull, 0f);
            groundMaterial.renderQueue = 2000;
        }

        if (!fieldInGround)
        {
            controlMaterial = FieldMaterial(shader, LandFieldAlpha, 3100);
            seaControlMaterial = FieldMaterial(shader, LandFieldAlpha, 3101);
        }
        Mesh water = MakeSeaSurface();
        meshes.Add(water);
        var sea = new GameObject("SeaSurface", typeof(MeshCollider));
        sea.layer = TerrainLayer;
        sea.transform.SetParent(sceneRoot.transform, false);
        MeshCollider seaCollider = sea.GetComponent<MeshCollider>();
        seaCollider.sharedMesh = water;
        colliders.Add(seaCollider);
        if (!fieldInGround)
        {
            waterMaterial = FieldMaterial(shader, SeaSurfaceAlpha, 2950);
            waterMaterial.color = new Color32(28, 57, 67, 82);
            sea.AddComponent<MeshFilter>().sharedMesh = water;
            sea.AddComponent<MeshRenderer>().sharedMaterial = waterMaterial;
            controlRenderers.Add(AddFieldTile(water, "ControlSea", seaControlMaterial, .05f));
        }

        var cameraObject = new GameObject("Camera", typeof(Camera));
        cameraObject.transform.SetParent(sceneRoot.transform, false);
        camera = cameraObject.GetComponent<Camera>();
        PlaceCamera();
        camera.enabled = false;
        camera.orthographic = true;
        camera.orthographicSize = 440f;
        camera.cullingMask = 1 << TerrainLayer;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color32(9, 22, 37, 255);
        camera.nearClipPlane = 0.3f;
        camera.farClipPlane = 10000f;
        camera.allowHDR = false;
        camera.allowMSAA = false;
        UniversalAdditionalCameraData data = camera.GetUniversalAdditionalCameraData();
        data.renderType = CameraRenderType.Base;
        data.renderPostProcessing = false;
        data.renderShadows = false;
        data.requiresColorTexture = false;
        data.requiresDepthTexture = false;
        data.antialiasing = AntialiasingMode.None;
        data.volumeLayerMask = 0;

        if (ground != null) groundMaterial.SetVector(HazeId, OceanClear);
    }

    private static Shader groundShader;
    private static bool groundTried;

    private static Shader GroundShader()
    {
        if (groundTried) return groundShader;
        groundTried = true;
        try
        {
            AssetBundle groundBundle = AssetStore.Bundle("BoscaliSummer.Command.relief.bundle", 256 * 1024);
            if (groundBundle == null)
            {
                Plugin.Logger.LogWarning("[MAP] relief.bundle is not embedded or did not load; the relief keeps its plain look.");
                return null;
            }
            foreach (Shader candidate in groundBundle.LoadAllAssets<Shader>())
                if (candidate.name == "Boscali/ReliefGround" && candidate.isSupported) groundShader = candidate;
            if (groundShader == null) Plugin.Logger.LogWarning("[MAP] Boscali/ReliefGround is missing or unsupported here; the relief keeps its plain look.");
        }
        catch (Exception error)
        {
            Plugin.Logger.LogWarning("[MAP] Relief ground shader unavailable, plain look: " + error.Message);
            groundShader = null;
        }
        return groundShader;
    }

    private static void SetHaze()
    {
        if (groundShader == null || groundMaterial == null || groundMaterial.shader != groundShader) return;
        Transform eye = camera.transform;
        Vector3 focus = sceneRoot.transform.position + new Vector3(rig.FocusX, WaterModelHeight, rig.FocusZ);
        float start = Vector3.Dot(focus - eye.position, eye.forward);
        float pitch = Mathf.Clamp(rig.Pitch, 5f, 89f);
        float reach = camera.orthographicSize / Mathf.Tan(pitch * Mathf.Deg2Rad);
        float amount = .26f * Mathf.Clamp01((70f - pitch) / 45f);
        groundMaterial.SetVector(HazeRangeId, new Vector4(start, start + Mathf.Max(1f, reach * 1.15f), amount, 0f));
    }

    private static Material FieldMaterial(Shader shader, float alpha, int queue)
    {
        var material = new Material(shader) { color = Color.white.WithAlpha(alpha) };
        MaterialPool.ConfigureTransparent(material, zWrite: false);
        material.renderQueue = queue;
        return material;
    }

    private static Vector4 photoBias;
    private static readonly Vector4 OriginalPhotoScale = new Vector4(1f, 1f, 1f, 0f);
    private static Vector4 photoScale = OriginalPhotoScale;

    private static void LoadStyle()
    {
        photoBias = Vector4.zero;
        photoScale = OriginalPhotoScale;
        string custom = mapAssetName != null ? MapAssetPath(mapAssetName + "_intel.png") : null;
        bool bundled = mapAssetName == SupportedMap || mapAssetName == NavalMap || mapAssetName == InlandMap || OwnMap(mapAssetName);
        try
        {
            bool external = custom != null && File.Exists(custom);
            string resource = !bundled ? null :
                OwnMap(mapAssetName) ? OwnPrefix + mapAssetName.Substring(0, mapAssetName.Length - 4) + "_intel.png" :
                mapAssetName == NavalMap ? NavalStyleResource :
                mapAssetName == InlandMap ? InlandStyleResource : StyleResource;
            if (!external && resource != null && LoadBakedStyle(Path.ChangeExtension(resource, ".bdxt"))) return;
            byte[] bytes = external ? File.ReadAllBytes(custom) :
                resource != null ? AssetStore.Bytes(resource, 32 * 1024 * 1024) : null;
            if (bytes == null) return;
            var loaded = new Texture2D(2, 2, TextureFormat.RGB24, true);
            if (!loaded.LoadImage(bytes, false) || loaded.width > 4096 || loaded.height > 4096)
            { Object.Destroy(loaded); return; }

            loaded.Apply(true, false);

            if (SystemInfo.SupportsTextureFormat(TextureFormat.DXT5)) loaded.Compress(false);
            loaded.Apply(false, true);
            loaded.name = "NOAvionics.IntelligenceTerrainStyle";
            loaded.filterMode = FilterMode.Trilinear;
            loaded.anisoLevel = 4;
            loaded.wrapMode = TextureWrapMode.Clamp;
            styleTexture = loaded;
        }
        catch (IOException error) { Plugin.Logger.LogWarning("[MAP] Style asset could not be read: " + error.Message); }
        catch (UnauthorizedAccessException) { Plugin.Logger.LogWarning("[MAP] Style asset access denied."); }
    }

    // A .bdxt (kit tools/Build-ReliefStyles.py) is the chart already DXT1-compressed with mips (raw BDXT or split-gzip
    // BDX2), so it only decompresses and uploads: decoding and compressing the 4096 px PNG held the main thread ~640 ms.
    private static bool LoadBakedStyle(string resource)
    {
        if (!AssetStore.Has(resource)) return false;
        using Stream stream = AssetStore.Open(resource);
        if (stream == null) return false;
        if (!ReliefCodec.DecodeBdxt(stream, (int)TextureFormat.DXT1, out int version, out int mips,
            out int width, out int height, out byte[] rangeBytes, out byte[] rawDxt1))
            return Rejected(resource);
        bool ranged = version == 2;
        Vector4 bias = Vector4.zero, scale = OriginalPhotoScale;
        if (ranged)
        {
            // A plain fallback material needs the original satellite colors.
            Shader ground = GroundShader();
            if (ground == null || ground.FindPropertyIndex("_PhotoScale") < 0) return false;
            if (rangeBytes == null || rangeBytes.Length != 6) return Rejected(resource);
            for (int c = 0; c < 3; c++) bias[c] = rangeBytes[c] / 255f;
            for (int c = 0; c < 3; c++)
            {
                scale[c] = rangeBytes[3 + c] / 255f - bias[c];
                if (scale[c] < 0f) return Rejected(resource);
            }
            scale.w = 1f;
        }
        var loaded = new Texture2D(width, height, TextureFormat.DXT1, mips, ranged)
        {
            name = "NOAvionics.IntelligenceTerrainStyle",
            filterMode = FilterMode.Trilinear,
            anisoLevel = 4,
            wrapMode = TextureWrapMode.Clamp
        };
        loaded.LoadRawTextureData(rawDxt1);
        loaded.Apply(false, true);
        styleTexture = loaded;
        photoBias = bias;
        photoScale = scale;
        return true;
    }

    private static bool Rejected(string resource)
    {
        Plugin.Logger.LogWarning("[MAP] " + resource + " is not a valid baked chart; decoding the PNG instead.");
        return false;
    }

    private static MeshRenderer AddFieldTile(Mesh mesh, string name, Material material, float lift)
    {
        var field = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        field.layer = TerrainLayer;
        field.transform.SetParent(sceneRoot.transform, false);
        field.transform.localPosition = Vector3.up * lift;
        field.GetComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = field.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.enabled = false;
        sceneRenderersDirty = true;
        return renderer;
    }

    private static Mesh MakeTile(int tileX, int tileZ)
    {
        const int cells = TileCells / SurfaceStride;
        const int side = cells + 1;
        float cellX = ModelSpanX / (Samples - 1);
        float cellZ = ModelSpanZ / (Samples - 1);
        Vector4 atlas = styleTexture != null ? new Vector4(0f, 0f, 1f, 1f) :
            DataUtility.GetOuterUV(sprite);
        var vertices = new Vector3[side * side];
        var uv = new Vector2[vertices.Length];

        var colors = new Color32[vertices.Length];
        var triangles = new int[cells * cells * 6];
        const float metersPerModel = 81920f / (VerticalScale * ModelWidth);
        for (int z = 0; z < side; z++)
        for (int x = 0; x < side; x++)
        {
            int gx = tileX * TileCells + x * SurfaceStride, gz = tileZ * TileCells + z * SurfaceStride;
            int at = z * side + x;
            vertices[at] = new Vector3(-ModelSpanX * .5f + gx * cellX,
                ModelHeight(gx, gz), -ModelSpanZ * .5f + gz * cellZ);
            uv[at] = new Vector2(Mathf.Lerp(atlas.x, atlas.z, gx / (float)(Samples - 1)),
                Mathf.Lerp(atlas.y, atlas.w, gz / (float)(Samples - 1)));
            float west = ModelHeight(gx - 1, gz), east = ModelHeight(gx + 1, gz);
            float south = ModelHeight(gx, gz - 1), north = ModelHeight(gx, gz + 1);
            int sample = gz * Samples + gx;
            float dx = east - west, dz = north - south;
            Vector3 normal = new Vector3(-dx / (2f * cellX), 1f, -dz / (2f * cellZ)).normalized;
            float slope = Mathf.Sqrt(dx * dx + dz * dz) * .5f * metersPerModel;
            int coast = shore[sample];
            byte shade = ReliefLight.Shade(Vector3.Dot(normal, Sun), slope, Mathf.Max(0f, heights[sample]),
                peakMeters, coast, dryLand[sample]);
            colors[at] = new Color32(shade, shade, shade, 255);
            if (x == cells || z == cells) continue;
            int t = (z * cells + x) * 6;
            triangles[t] = at;
            triangles[t + 1] = at + side;
            triangles[t + 2] = at + 1;
            triangles[t + 3] = at + 1;
            triangles[t + 4] = at + side;
            triangles[t + 5] = at + side + 1;
        }
        var result = new Mesh { name = "NOAvionics.TerrainTile" };
        result.vertices = vertices;
        result.uv = uv;
        result.colors32 = colors;
        result.triangles = triangles;
        result.RecalculateBounds();
        return result;
    }

    private static readonly Vector3 Sun = new Vector3(-.45f, .82f, .35f).normalized;

    private static int Reflect(int i, int side) => i < 0 ? -i : i >= side ? 2 * (side - 1) - i : i;

    private static Mesh MakeSeaSurface()
    {
        float x = ModelSpanX * .5f, z = ModelSpanZ * .5f;
        var mesh = new Mesh { name = "NOAvionics.SeaSurface" };
        mesh.vertices = new[] {
            new Vector3(-x, SeaSurfaceHeight, -z), new Vector3(-x, SeaSurfaceHeight, z),
            new Vector3(x, SeaSurfaceHeight, -z), new Vector3(x, SeaSurfaceHeight, z) };
        mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f),
            new Vector2(1f, 0f), new Vector2(1f, 1f) };
        mesh.triangles = new[] { 0, 1, 2, 2, 1, 3 };
        mesh.RecalculateBounds();
        return mesh;
    }

    private static bool InsideSheet(Vector3 world)
    {
        Vector3 point = world - sceneRoot.transform.position;
        return Mathf.Abs(point.x) <= ModelSpanX * .5f &&
            Mathf.Abs(point.z) <= ModelSpanZ * .5f;
    }

    private static float ModelHeight(int x, int z) =>
        (heights[Reflect(z, Samples) * Samples + Reflect(x, Samples)] - seaLevel) *
        VerticalScale * ModelWidth / 81920f;

    // Sample at a quarter of a displayed terrain cell when locating a shoreline crossing.
    internal static float ShoreProbeSpacing => Mathf.Min(source.MapSize.x, source.MapSize.y) * SurfaceStride / (4f * (Samples - 1));

    internal static bool IsDryOnChart(Vector2 point) =>
        Mathf.Abs(point.x) <= source.MapSize.x * .5f && Mathf.Abs(point.y) <= source.MapSize.y * .5f &&
        GroundHeight(point.x, point.y) > WaterModelHeight + .5f * VerticalScale * ModelWidth / 81920f;

    private static float GroundHeight(float worldX, float worldZ)
    {
        float sx = Mathf.Clamp((worldX / source.MapSize.x + .5f) * (Samples - 1), 0f, Samples - 1f);
        float sz = Mathf.Clamp((worldZ / source.MapSize.y + .5f) * (Samples - 1), 0f, Samples - 1f);
        int x = Mathf.Min(Samples - 1 - SurfaceStride, Mathf.FloorToInt(sx / SurfaceStride) * SurfaceStride);
        int z = Mathf.Min(Samples - 1 - SurfaceStride, Mathf.FloorToInt(sz / SurfaceStride) * SurfaceStride);
        float fx = (sx - x) / SurfaceStride, fz = (sz - z) / SurfaceStride;
        float southWest = ModelHeight(x, z), southEast = ModelHeight(x + SurfaceStride, z);
        float northWest = ModelHeight(x, z + SurfaceStride), northEast = ModelHeight(x + SurfaceStride, z + SurfaceStride);

        float surface = fx + fz <= 1f
            ? southWest + (southEast - southWest) * fx + (northWest - southWest) * fz
            : northEast + (northWest - northEast) * (1f - fx) + (southEast - northEast) * (1f - fz);
        return Mathf.Max(WaterModelHeight, surface);
    }
}
