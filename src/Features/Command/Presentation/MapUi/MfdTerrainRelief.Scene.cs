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

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static partial class MfdTerrainRelief
{
    private static bool LoadHeightfield()
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        source = level != null ? level.LoadedMapSettings : null;
        string textureName = sprite.texture != null ? sprite.texture.name : null;
        mapAssetName = string.Equals(textureName, SupportedMap, StringComparison.OrdinalIgnoreCase)
            ? SupportedMap : string.Equals(textureName, NavalMap, StringComparison.OrdinalIgnoreCase)
            ? NavalMap : SafeAssetName(sprite.name) ? sprite.name :
            SafeAssetName(textureName) ? textureName : null;
        if (source == null || source.MapSize.x <= 0f || source.MapSize.y <= 0f ||
            mapAssetName == null)
            return Unavailable("No matching baked terrain; using the native map.");
        string external = MapAssetPath(mapAssetName + ".bmap");
        bool custom = File.Exists(external);
        bool bundled = mapAssetName == SupportedMap || mapAssetName == NavalMap || OwnMap(mapAssetName);
        if (!custom && !bundled)
            return Unavailable("No matching baked terrain; using the native map.");
        try
        {
            string resource = OwnMap(mapAssetName) ? OwnPrefix + mapAssetName + ".bmap" :
                mapAssetName == NavalMap ? NavalHeightResource : HeightResource;
            using (Stream stream = custom ? File.OpenRead(external) :
                AssetStore.Open(resource))
            {
                if (stream == null || stream.Length < 16 + Samples * Samples * 2)
                    return Unavailable("Terrain asset missing or invalid; using the native map.");
                using (var input = new BinaryReader(stream))
                {
                    uint magic = input.ReadUInt32();
                    ushort version = input.ReadUInt16(), side = input.ReadUInt16();
                    float width = input.ReadSingle(), height = input.ReadSingle();
                    if (magic != 0x50414D42 || (version != 1 && version != 2) || side != Samples ||
                        !float.IsFinite(width) ||
                        !float.IsFinite(height) ||
                        Mathf.Abs(width - source.MapSize.x) > 1f ||
                        Mathf.Abs(height - source.MapSize.y) > 1f)
                        return Unavailable("Terrain asset map size differs; using the native map.");
                    seaLevel = version == 2 ? input.ReadSingle() : SeaLevel;
                    if (!float.IsFinite(seaLevel) ||
                        stream.Length != (version == 2 ? 20 : 16) + Samples * Samples * 2)
                        return Unavailable("Terrain asset header invalid; using the native map.");
                    heights = new float[Samples * Samples];
                    land = new bool[heights.Length];
                    int landCount = 0, dryCount = 0;
                    for (int i = 0; i < heights.Length; i++)
                    {
                        ushort encoded = input.ReadUInt16();
                        land[i] = encoded != 0;
                        heights[i] = encoded == 0 ? seaLevel : seaLevel + (encoded - 1) * 0.25f;
                        highestModelPoint = Mathf.Max(highestModelPoint,
                            (heights[i] - seaLevel) * VerticalScale * ModelWidth / 81920f);
                        if (land[i]) landCount++;
                        if (land[i] && heights[i] > 0f) dryCount++;
                    }

                    bool own = OwnMap(mapAssetName);
                    ownSeaStyle = own && dryCount < OwnSeaLandShare * heights.Length;
                    if (landCount < (own || mapAssetName == NavalMap ? 256 : 1024)) return Unavailable("Terrain asset has too little land.");
                    ReliefHoles.FillRaised(heights, land, Samples, seaLevel, CutOutRimRise);
                    dryLand = new bool[land.Length];
                    for (int i = 0; i < dryLand.Length; i++)
                        dryLand[i] = land[i] && heights[i] > 0f;
                    ShelveFlatSea();
                }
            }
        }
        catch (IOException error) { return Unavailable("Terrain asset could not be read: " + error.Message); }
        catch (UnauthorizedAccessException) { return Unavailable("Terrain asset access denied."); }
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

    private const int TileCount = 16, BuildSteps = TileCount + SurroundSides;
    private static int tilesBuilt;
    private static bool styleTried;
    private sealed class PendingBake { internal Task Bake; internal MeshCollider Collider; internal Mesh Mesh; }
    private static readonly List<PendingBake> pendingBakes = new List<PendingBake>(TileCount);

    internal static void Prewarm()
    {
        if (unavailable || (sceneRoot != null && tilesBuilt >= BuildSteps && pendingBakes.Count == 0)) return;
        if (CommandSettings.Current?.MapRelief3D?.Value != true ||
            CommandSettings.Current?.MapTerrainImage?.Value != true) return;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        Image image = map != null && map.mapImage != null ? MapImageComponent(map.mapImage) : null;
        if (image == null || image.sprite == null) return;
        DropIfMapChanged(map, image.sprite);
        owner = map;
        sprite = image.sprite;
        if (!ready) { LoadHeightfield(); return; }
        BuildScene();
    }

    private static bool BuildScene()
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null) return Unavailable("Display shader unavailable; using the native map.");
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
        if (tilesBuilt < BuildSteps)
        {
            if (tilesBuilt < TileCount) BuildTile(tilesBuilt % 4, tilesBuilt / 4);
            else BuildSurround(tilesBuilt - TileCount);
            tilesBuilt++;
        }
        return tilesBuilt >= BuildSteps;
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

        int meshId = mesh.GetInstanceID();
        var tile = new GameObject("Terrain", typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider));
        tile.layer = TerrainLayer;
        tile.transform.SetParent(sceneRoot.transform, false);
        tile.GetComponent<MeshFilter>().sharedMesh = mesh;
        tile.GetComponent<MeshRenderer>().sharedMaterial = groundMaterial;
        pendingBakes.Add(new PendingBake {
            Bake = Task.Run(() => Physics.BakeMesh(meshId, false)),
            Collider = tile.GetComponent<MeshCollider>(), Mesh = mesh });

        controlRenderers.Add(AddFieldTile(mesh, "Control", controlMaterial, 0f));
        sceneRenderersDirty = true;
    }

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
            color = SeaStyle
                ? new Color(1.93f, 2.00f, 2.00f, 1f)
                : new Color(1.44f, 1.46f, 1.42f, 1f) };
        if (ground != null)
        {
            groundMaterial.SetFloat("_MetersPerUnit", 81920f / (VerticalScale * ModelWidth));
            groundMaterial.SetFloat("_SeaLevel", seaLevel);
            groundMaterial.SetFloat("_PeakMeters", Mathf.Max(200f, peakMeters));
            groundMaterial.SetFloat("_ContourInk", .13f);
            groundMaterial.SetFloat("_IndexInk", .27f);

            groundMaterial.SetColor("_Deep", new Color(.035f, .095f, .145f, 1f));
            groundMaterial.SetColor("_Shallow", new Color(.11f, .30f, .35f, 1f));
            groundMaterial.SetColor("_Coast", new Color(.46f, .78f, .80f, 1f));

            float sampleMeters = Mathf.Max(source.MapSize.x, source.MapSize.y) / (Samples - 1);
            groundMaterial.SetFloat("_CoastCells", Mathf.Clamp(4f * 160f / sampleMeters, 1f, 4f));
            groundMaterial.renderQueue = 2000;
        }
        else if (opaque != null)
        {
            groundMaterial.SetFloat("_Cull", 0f);
            groundMaterial.renderQueue = 2000;
        }

        controlMaterial = new Material(shader) { color = new Color(LandFieldGain, LandFieldGain, LandFieldGain, LandFieldAlpha) };
        controlMaterial.renderQueue = 3100;

        seaControlMaterial = FieldMaterial(shader, 1f, 3101);
        gridMaterial = new Material(shader) { mainTexture = Texture2D.whiteTexture,
            color = Color.Lerp(Color.white, AvStyleHost.FuiColor("select", AvTheme.Accent), .35f).WithAlpha(1f) };

        Mesh grid = MakeGroundGrid();
        meshes.Add(grid);
        var lines = new GameObject("GroundGrid", typeof(MeshFilter), typeof(MeshRenderer));
        lines.layer = TerrainLayer;
        lines.transform.SetParent(sceneRoot.transform, false);
        lines.GetComponent<MeshFilter>().sharedMesh = grid;
        lines.GetComponent<MeshRenderer>().sharedMaterial = gridMaterial;

        Shader seaShader = shader;

        waterMaterial = new Material(seaShader) {
            mainTexture = Texture2D.whiteTexture,
            color = new Color(.08f, .18f, .23f, ground != null ? SeaSurfaceAlpha * .5f : SeaSurfaceAlpha) };
        if (waterMaterial.HasProperty("_Surface")) waterMaterial.SetFloat("_Surface", 1f);
        if (waterMaterial.HasProperty("_SrcBlend")) waterMaterial.SetFloat("_SrcBlend", 5f);
        if (waterMaterial.HasProperty("_DstBlend")) waterMaterial.SetFloat("_DstBlend", 10f);
        if (waterMaterial.HasProperty("_ZWrite")) waterMaterial.SetFloat("_ZWrite", 0f);
        if (waterMaterial.HasProperty("_Cull")) waterMaterial.SetFloat("_Cull", 0f);
        waterMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        waterMaterial.renderQueue = 2950;
        // The tint spans the open sea too; the collider and the control field keep to the map square.
        Mesh water = MakeSeaSurface(0f), openWater = MakeSeaSurface(SkirtReach * Mathf.Max(ModelSpanX, ModelSpanZ));
        meshes.Add(water);
        meshes.Add(openWater);
        var sea = new GameObject("SeaSurface", typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider));
        sea.layer = TerrainLayer;
        sea.transform.SetParent(sceneRoot.transform, false);
        sea.GetComponent<MeshFilter>().sharedMesh = openWater;
        sea.GetComponent<MeshRenderer>().sharedMaterial = waterMaterial;
        MeshCollider seaCollider = sea.GetComponent<MeshCollider>();
        seaCollider.sharedMesh = water;
        colliders.Add(seaCollider);

        controlRenderers.Add(AddFieldTile(water, "ControlSea", seaControlMaterial, .05f));

        var cameraObject = new GameObject("Camera", typeof(Camera));
        cameraObject.transform.SetParent(sceneRoot.transform, false);
        camera = cameraObject.GetComponent<Camera>();
        PlaceCamera();
        camera.enabled = false;
        camera.orthographic = true;
        camera.orthographicSize = 440f;
        camera.cullingMask = 1 << TerrainLayer;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = SeaStyle
            ? new Color(5f / 255f, 12f / 255f, 18f / 255f, 1f)
            : new Color(17f / 255f, 28f / 255f, 36f / 255f, 1f);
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

        if (ground != null) groundMaterial.SetColor("_Haze", camera.backgroundColor);
        // Vertex alpha carries the veil; the material colour, linearised by Unity, keeps it the exact background colour.
        veilMaterial = FieldMaterial(shader, 1f, 2960);
        veilMaterial.color = camera.backgroundColor;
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
        groundMaterial.SetVector("_HazeRange", new Vector4(start, start + Mathf.Max(1f, reach * 1.15f), amount, 0f));
    }

    private static Material FieldMaterial(Shader shader, float alpha, int queue)
    {
        var material = new Material(shader) { color = Color.white.WithAlpha(alpha) };
        if (material.HasProperty("_Surface")) material.SetFloat("_Surface", 1f);
        if (material.HasProperty("_SrcBlend")) material.SetFloat("_SrcBlend", 5f);
        if (material.HasProperty("_DstBlend")) material.SetFloat("_DstBlend", 10f);
        if (material.HasProperty("_ZWrite")) material.SetFloat("_ZWrite", 0f);
        if (material.HasProperty("_Cull")) material.SetFloat("_Cull", 0f);
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.renderQueue = queue;
        return material;
    }

    private static void LoadStyle()
    {
        string custom = mapAssetName != null ? MapAssetPath(mapAssetName + "_intel.png") : null;
        bool bundled = mapAssetName == SupportedMap || mapAssetName == NavalMap || OwnMap(mapAssetName);
        try
        {
            bool external = custom != null && File.Exists(custom);
            string resource = !bundled ? null :
                OwnMap(mapAssetName) ? OwnPrefix + mapAssetName.Substring(0, mapAssetName.Length - 4) + "_intel.png" :
                mapAssetName == NavalMap ? NavalStyleResource : StyleResource;
            if (!external && resource != null && LoadBakedStyle(Path.ChangeExtension(resource, ".bdxt"))) return;
            byte[] bytes = external ? File.ReadAllBytes(custom) :
                resource != null ? AssetStore.Bytes(resource, 32 * 1024 * 1024) : null;
            if (bytes == null) return;
            var loaded = new Texture2D(2, 2, TextureFormat.RGB24, true);
            if (!loaded.LoadImage(bytes, false) || loaded.width > 4096 || loaded.height > 4096)
            { Object.Destroy(loaded); return; }

            ReliefLandCover.Paint(loaded, mapAssetName, dryLand, Samples);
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

    // A .bdxt (kit tools/Build-ReliefStyles.py) is the chart already DXT1-compressed with mips, so it only uploads:
    // decoding and compressing the 4096 px PNG here held the main thread for ~640 ms.
    private static bool LoadBakedStyle(string resource)
    {
        if (!AssetStore.Has(resource)) return false;
        using Stream stream = AssetStore.Open(resource);
        if (stream == null) return false;
        using var input = new BinaryReader(stream);
        if (stream.Length < 20 || input.ReadUInt32() != 0x54584442 || input.ReadUInt16() != 1) return Rejected(resource);
        int mips = input.ReadUInt16(), width = input.ReadInt32(), height = input.ReadInt32();
        if (input.ReadInt32() != (int)TextureFormat.DXT1 || width < 4 || height < 4 || width > 4096 || height > 4096 ||
            mips < 1 || mips > 13 || stream.Length - 20 != Dxt1Bytes(width, height, mips)) return Rejected(resource);
        var loaded = new Texture2D(width, height, TextureFormat.DXT1, mips, false)
        {
            name = "NOAvionics.IntelligenceTerrainStyle",
            filterMode = FilterMode.Trilinear,
            anisoLevel = 4,
            wrapMode = TextureWrapMode.Clamp
        };
        loaded.LoadRawTextureData(input.ReadBytes((int)(stream.Length - 20)));
        loaded.Apply(false, true);
        styleTexture = loaded;
        return true;
    }

    private static long Dxt1Bytes(int width, int height, int mips)
    {
        long total = 0;
        for (int level = 0; level < mips; level++)
            total += (long)((Mathf.Max(1, width >> level) + 3) / 4) * ((Mathf.Max(1, height >> level) + 3) / 4) * 8;
        return total;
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
        const int side = TileCells + 1;
        float cellX = ModelSpanX / (Samples - 1);
        float cellZ = ModelSpanZ / (Samples - 1);
        float sampleXMetres = source.MapSize.x / (Samples - 1);
        float sampleZMetres = source.MapSize.y / (Samples - 1);
        Vector4 atlas = styleTexture != null ? new Vector4(0f, 0f, 1f, 1f) :
            DataUtility.GetOuterUV(sprite);
        var vertices = new Vector3[side * side];
        var uv = new Vector2[vertices.Length];

        var coastUv = new Vector2[vertices.Length];
        var colors = new Color32[vertices.Length];
        var triangles = new int[TileCells * TileCells * 6];
        Vector3 light = Sun;
        float metersPerModel = 81920f / (VerticalScale * ModelWidth);
        for (int z = 0; z < side; z++)
        for (int x = 0; x < side; x++)
        {
            int gx = tileX * TileCells + x, gz = tileZ * TileCells + z;
            int at = z * side + x;
            vertices[at] = new Vector3(-ModelSpanX * .5f + gx * cellX,
                ModelHeight(gx, gz), -ModelSpanZ * .5f + gz * cellZ);
            uv[at] = new Vector2(Mathf.Lerp(atlas.x, atlas.z, gx / (float)(Samples - 1)),
                Mathf.Lerp(atlas.y, atlas.w, gz / (float)(Samples - 1)));
            float west = ModelHeight(gx - 1, gz), east = ModelHeight(gx + 1, gz);
            float south = ModelHeight(gx, gz - 1), north = ModelHeight(gx, gz + 1);
            int sample = gz * Samples + gx;
            byte shade = SampleShade(gx, gz, light, out int coast);
            colors[at] = new Color32(shade, shade, shade, 255);

            float ridge = gx > 0 && gz > 0 && gx < Samples - 1 && gz < Samples - 1
                ? ReliefLight.Ridge(vertices[at].y * metersPerModel, west * metersPerModel, east * metersPerModel,
                    south * metersPerModel, north * metersPerModel, sampleXMetres, sampleZMetres, coast, dryLand[sample]) : 0f;
            coastUv[at] = new Vector2(coast, ridge);
            if (x == TileCells || z == TileCells) continue;
            int t = (z * TileCells + x) * 6;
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
        result.uv2 = coastUv;
        result.colors32 = colors;
        result.triangles = triangles;
        result.RecalculateBounds();
        return result;
    }

    // Baked light for heightfield sample (gx, gz): the terrain tiles and the open sea's inner ring share it, so they meet seamlessly.
    private static byte SampleShade(int gx, int gz, Vector3 light, out int coast)
    {
        float cellX = ModelSpanX / (Samples - 1), cellZ = ModelSpanZ / (Samples - 1);
        float metersPerModel = 81920f / (VerticalScale * ModelWidth);
        float riseX = ModelHeight(gx + 1, gz) - ModelHeight(gx - 1, gz);
        float riseZ = ModelHeight(gx, gz + 1) - ModelHeight(gx, gz - 1);
        Vector3 normal = new Vector3(-riseX / (2f * cellX), 1f, -riseZ / (2f * cellZ)).normalized;
        int sample = gz * Samples + gx;
        float slopeDrop = Mathf.Sqrt(riseX * riseX + riseZ * riseZ) * .5f * metersPerModel;
        coast = shore != null && shore.Length == heights.Length ? shore[sample] : ReliefLight.CoastReach;
        return ReliefLight.Shade(Vector3.Dot(normal, light), slopeDrop,
            Mathf.Max(heights[sample], 0f), peakMeters, coast, dryLand[sample]);
    }

    // Surround (2026-12-07): the map fills the screen, so the relief runs on past the square: land continues as land and
    // water as water, decided along the border. Where the edge is land, the heightfield is mirrored outward (height, texture
    // and coasts stay continuous), generalised more with distance through a blur pyramid so mirrored features never read as
    // copies, and from half a span out each ray settles on its border's broad level. Where the edge is sea, open sea runs
    // out instead (border depth blurred along the edge, easing within ApronEase spans to the deepest border water), so a sea
    // map never grows mirrored islands. A land share smoothed along the border blends the two where they meet. A veil in the
    // background colour dims everything outside the theatre. One mesh per side with its opening corner keeps 16-bit indices
    // and spreads the build over frames; ring 0 is the terrain border itself. No collider: clicks still end at the map edge.
    // Sun in the north-west (upper left in plan view), the cartographic convention: light from the south reads as inverted relief.
    private static readonly Vector3 Sun = new Vector3(-0.45f, 0.82f, 0.35f).normalized;
    private const int SurroundSides = 4, SurroundArc = 32, NearRings = 12, PyramidTop = 6, DryBlur = 16;
    private const float RingGrowth = .14f, BlurRate = .1f, ApronEase = .25f, DryRamp = 12f, SkirtReach = 8f, SeaBlur = .45f;
    private const float VeilNear = .30f, VeilFar = .62f, VeilLift = .05f;
    private static float[][] pyramid;
    private static float[] ringReach, borderDry;
    private static float[][] ringSea;
    private static float seaFloor;

    private static void BuildSurround(int side)
    {
        ringReach ??= RingReach();
        if (pyramid == null)
        {
            pyramid = BuildPyramid();
            ReadBorder();
        }
        Mesh ground = MakeSurround(side, out Mesh veil);
        meshes.Add(ground);
        meshes.Add(veil);
        AddFieldTile(ground, "Surround", groundMaterial, 0f).enabled = true;
        AddFieldTile(veil, "SurroundVeil", veilMaterial, VeilLift).enabled = true;
        sceneRenderersDirty = true;
        if (side != SurroundSides - 1) return;
        pyramid = null;
        borderDry = null;
        ringSea = null;
    }

    // Ring distances in samples: one sample apart near the edge, then growing; one ring on the mirror fold a span out (so no
    // strip interpolates its texture across the fold), a last detailed ring at two spans, and a flat skirt far beyond.
    private static float[] RingReach()
    {
        float span = Samples - 1, reach = 0f;
        var rings = new List<float>(64) { 0f };
        while (reach < 2f * span)
        {
            float next = reach < NearRings ? reach + 1f : reach * (1f + RingGrowth);
            if (reach < span && next > span) next = span;
            reach = Mathf.Min(next, 2f * span);
            rings.Add(reach);
        }
        rings.Add(SkirtReach * span);
        return rings.ToArray();
    }

    // Border samples counter-clockwise from the south-west corner: 4 * (Samples - 1), each corner opening its side.
    private static Vector2Int BorderSample(int p)
    {
        int last = Samples - 1, m = p % last;
        switch (p / last)
        {
            case 0: return new Vector2Int(m, 0);
            case 1: return new Vector2Int(last, m);
            case 2: return new Vector2Int(last - m, last);
            default: return new Vector2Int(0, last - m);
        }
    }

    // Per border sample: the dry share over DryBlur samples each way, and for each ring the border depth blurred along the edge
    // (land counts as the sea floor, so a coast on the edge drops straight to open sea). Three box passes make a near-Gaussian,
    // so depth contours off a shallow edge curve out smoothly instead of forming wedges (2026-12-07 Heartland capture).
    private static void ReadBorder()
    {
        int count = 4 * (Samples - 1);
        seaFloor = OpenSeaFloor();
        var dry = new float[count];
        var depth = new float[count];
        for (int p = 0; p < count; p++)
        {
            Vector2Int at = BorderSample(p);
            int sample = at.y * Samples + at.x;
            dry[p] = dryLand[sample] ? 1f : 0f;
            depth[p] = heights[sample] < 0f ? heights[sample] : seaFloor;
        }
        borderDry = BoxBlur(dry, DryBlur);
        ringSea = new float[ringReach.Length][];
        for (int j = 0; j < ringSea.Length; j++)
        {
            int half = Mathf.Min(count / 2 - 1, Mathf.RoundToInt(SeaBlur * ringReach[j]));
            ringSea[j] = BoxBlur(BoxBlur(BoxBlur(depth, half), half), half);
        }
    }

    // Average over half samples each way round the closed border.
    private static float[] BoxBlur(float[] values, int half)
    {
        int count = values.Length;
        if (half <= 0) return values;
        var result = new float[count];
        double sum = 0d;
        for (int o = -half; o <= half; o++) sum += values[(o + count) % count];
        for (int p = 0; p < count; p++)
        {
            result[p] = (float)(sum / (2 * half + 1));
            sum += values[(p + half + 1) % count] - values[(p - half + count) % count];
        }
        return result;
    }

    // The deepest water on the border (a map with none gets the flat-sea depth).
    private static float OpenSeaFloor()
    {
        float low = 0f;
        int side = Samples - 1;
        for (int i = 0; i <= side; i++)
            low = Mathf.Min(low, Mathf.Min(Mathf.Min(heights[i], heights[side * Samples + i]),
                Mathf.Min(heights[i * Samples], heights[i * Samples + side])));
        return low < 0f ? low : -FlatSeaDepth;
    }

    // Open sea off border sample p on ring j: the border depth blurred along the edge, easing to the floor.
    private static float OpenSea(int p, int j) =>
        Mathf.Lerp(Mathf.Min(ringSea[j][p], -2f), seaFloor, Mathf.SmoothStep(0f, 1f, ringReach[j] / (ApronEase * (Samples - 1))));

    private static Mesh MakeSurround(int side, out Mesh veil)
    {
        int last = Samples - 1, count = SurroundArc + 1 + last, rings = ringReach.Length, border = 4 * last;
        Vector2Int from = BorderSample(side * last), to = BorderSample((side + 1) % 4 * last);
        Vector2Int step = new Vector2Int(Math.Sign(to.x - from.x), Math.Sign(to.y - from.y));
        float opening = 180f + 90f * side;
        Vector2 outward = Direction(opening + 90f);
        var ox = new int[count];
        var oz = new int[count];
        var ray = new Vector2[count];
        var mark = new int[count];
        // Counter-clockwise: the corner fan, the edge, and the next corner's first ray (the next side's fan starts there too).
        for (int i = 0; i < count; i++)
        {
            Vector2Int at = i <= SurroundArc ? from : i < count - 1 ? from + step * (i - SurroundArc) : to;
            ox[i] = at.x;
            oz[i] = at.y;
            ray[i] = i <= SurroundArc ? Direction(opening + 90f * i / SurroundArc) : outward;
            mark[i] = i <= SurroundArc ? side * last : i < count - 1 ? side * last + i - SurroundArc : (side + 1) % 4 * last;
        }

        float cellX = ModelSpanX / last, cellZ = ModelSpanZ / last, span = last;
        float metersPerModel = 81920f / (VerticalScale * ModelWidth);
        float sampleXMetres = source.MapSize.x / last, sampleZMetres = source.MapSize.y / last;
        Vector3 light = Sun;
        Vector4 atlas = styleTexture != null ? new Vector4(0f, 0f, 1f, 1f) : DataUtility.GetOuterUV(sprite);
        bool shores = shore != null && shore.Length == heights.Length;
        var vertices = new Vector3[count * rings];
        var uv = new Vector2[vertices.Length];
        var coastUv = new Vector2[vertices.Length];
        var colors = new Color32[vertices.Length];
        var veiled = new Color32[vertices.Length];
        for (int i = 0; i < count; i++)
        {
            int origin = oz[i] * Samples + ox[i], p = mark[i] % border;
            float far = Generalised(ox[i], oz[i], PyramidTop), dryHere = dryLand[origin] ? 1f : 0f;
            int originCoast = shores ? shore[origin] : ReliefLight.CoastReach;
            for (int j = 0; j < rings; j++)
            {
                int at = j * count + i;
                float reach = ringReach[j], x = ox[i] + ray[i].x * reach, z = oz[i] + ray[i].y * reach;
                float h, coast, ridge = 0f;
                byte shade;
                if (j == 0)
                {
                    h = heights[origin];
                    shade = SampleShade(ox[i], oz[i], light, out int edge);
                    coast = edge;
                }
                else
                {
                    // Land weight: the origin's own medium at the edge (so ring 0 joins exactly), the smoothed share beyond.
                    float landShare = Mathf.Lerp(dryHere, borderDry[p], Mathf.SmoothStep(0f, 1f, reach / DryRamp));
                    float sea = OpenSea(p, j), seaCoast = Mathf.Min(ReliefLight.CoastReach, originCoast + reach);
                    if (landShare <= 0f)
                    {
                        h = sea;
                        coast = seaCoast;
                        shade = ReliefLight.Shade(light.y, 0f, 0f, peakMeters, (int)coast, false);
                    }
                    else
                    {
                        float level = Mathf.Clamp(Mathf.Log(Mathf.Max(1f, BlurRate * reach), 2f), 0f, PyramidTop);
                        float settle = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.5f * span, 2f * span, reach));
                        float delta = Mathf.Max(1f, Mathf.Pow(2f, level));
                        h = Height(x, z);
                        float slopeX = (Height(x + delta, z) - Height(x - delta, z)) / (2f * delta);
                        float slopeZ = (Height(x, z + delta) - Height(x, z - delta)) / (2f * delta);
                        Vector3 normal = new Vector3(-slopeX / (metersPerModel * cellX), 1f, -slopeZ / (metersPerModel * cellZ)).normalized;
                        int nearest = Mathf.RoundToInt(Fold(z)) * Samples + Mathf.RoundToInt(Fold(x));
                        float landCoast = Mathf.Min(ReliefLight.CoastReach, (shores ? shore[nearest] : ReliefLight.CoastReach) + 2f * level);
                        coast = Mathf.Lerp(seaCoast, landCoast, landShare);
                        bool dry = h > 0f;
                        shade = ReliefLight.Shade(Vector3.Dot(normal, light), Mathf.Sqrt(slopeX * slopeX + slopeZ * slopeZ),
                            Mathf.Max(h, 0f), peakMeters, (int)coast, dry);
                        if (level < 1f)
                            ridge = (1f - level) * landShare * ReliefLight.Ridge(h, Height(x - 1f, z), Height(x + 1f, z),
                                Height(x, z - 1f), Height(x, z + 1f), sampleXMetres, sampleZMetres, (int)coast, dry);

                        float Height(float px, float pz) =>
                            Mathf.Lerp(sea, Mathf.Lerp(Generalised(Fold(px), Fold(pz), level), far, settle), landShare);
                    }
                }
                vertices[at] = new Vector3(-ModelSpanX * .5f + x * cellX, (h - seaLevel) / metersPerModel, -ModelSpanZ * .5f + z * cellZ);
                uv[at] = new Vector2(Mathf.Lerp(atlas.x, atlas.z, Fold(x) / span), Mathf.Lerp(atlas.y, atlas.w, Fold(z) / span));
                coastUv[at] = new Vector2(coast, ridge);
                colors[at] = new Color32(shade, shade, shade, 255);
                float fade = reach / span;
                float dim = VeilNear * Mathf.SmoothStep(0f, 1f, fade / .12f) +
                    (VeilFar - VeilNear) * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.12f, 1.5f, fade));
                veiled[at] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * dim));
            }
        }

        var triangles = new int[(rings - 1) * (count - 1) * 6];
        for (int j = 0, t = 0; j < rings - 1; j++)
        for (int i = 0; i < count - 1; i++, t += 6)
        {
            int a = j * count + i, b = a + 1;
            triangles[t] = a;
            triangles[t + 1] = a + count;
            triangles[t + 2] = b;
            triangles[t + 3] = b;
            triangles[t + 4] = a + count;
            triangles[t + 5] = b + count;
        }
        var mesh = new Mesh { name = "NOAvionics.Surround" };
        mesh.vertices = vertices;
        mesh.uv = uv;
        mesh.uv2 = coastUv;
        mesh.colors32 = colors;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        veil = new Mesh { name = "NOAvionics.SurroundVeil" };
        veil.vertices = vertices;
        veil.colors32 = veiled;
        veil.triangles = triangles;
        veil.RecalculateBounds();
        return mesh;

        static Vector2 Direction(float degrees) =>
            new Vector2(Mathf.Cos(degrees * Mathf.Deg2Rad), Mathf.Sin(degrees * Mathf.Deg2Rad));
    }

    // Halving levels of the heightfield ([1 2 1] tent, mirrored at the edge); level k has (Samples - 1) / 2^k + 1 samples a side.
    private static float[][] BuildPyramid()
    {
        var levels = new float[PyramidTop + 1][];
        levels[0] = heights;
        for (int k = 1; k <= PyramidTop; k++)
        {
            float[] fine = levels[k - 1];
            int fineSide = ((Samples - 1) >> (k - 1)) + 1, side = ((Samples - 1) >> k) + 1;
            var coarse = new float[side * side];
            for (int z = 0; z < side; z++)
            for (int x = 0; x < side; x++)
            {
                float sum = 0f;
                for (int b = -1; b <= 1; b++)
                for (int a = -1; a <= 1; a++)
                    sum += (2 - Math.Abs(a)) * (2 - Math.Abs(b)) *
                        fine[Reflect(2 * z + b, fineSide) * fineSide + Reflect(2 * x + a, fineSide)];
                coarse[z * side + x] = sum / 16f;
            }
            levels[k] = coarse;
        }
        return levels;
    }

    // The heightfield at a fractional pyramid level, sampled bilinearly in level-0 sample coordinates (0..Samples - 1).
    private static float Generalised(float x, float z, float level)
    {
        int low = Mathf.Min((int)level, PyramidTop);
        float near = Bilinear(low, x, z);
        return low >= PyramidTop || level <= low ? near : Mathf.Lerp(near, Bilinear(low + 1, x, z), level - low);
    }

    private static float Bilinear(int k, float x, float z)
    {
        float[] grid = pyramid[k];
        int side = ((Samples - 1) >> k) + 1;
        x /= 1 << k;
        z /= 1 << k;
        int x0 = Mathf.Min((int)x, side - 2), z0 = Mathf.Min((int)z, side - 2), at = z0 * side + x0;
        float fx = x - x0, fz = z - z0;
        return Mathf.Lerp(Mathf.Lerp(grid[at], grid[at + 1], fx), Mathf.Lerp(grid[at + side], grid[at + side + 1], fx), fz);
    }

    // A sample coordinate mirrored into the heightfield at each edge, so the field repeats every two spans.
    private static float Fold(float s)
    {
        const float span = Samples - 1, period = 2f * span;
        s %= period;
        if (s < 0f) s += period;
        return s > span ? period - s : s;
    }

    private static int Reflect(int i, int side) => i < 0 ? -i : i >= side ? 2 * (side - 1) - i : i;

    private static Mesh MakeSeaSurface(float reach)
    {
        float x = ModelSpanX * .5f + reach, z = ModelSpanZ * .5f + reach;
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

    private static Mesh MakeGroundGrid()
    {
        var vertices = new List<Vector3>(45 * 2 * (Samples - 1));
        var indices = new List<int>(vertices.Capacity);
        var colors = new List<Color32>(vertices.Capacity);
        Color32 tone;
        for (int div = 1; div < 20; div++)
        {
            int fixedSample = Mathf.RoundToInt(div * (Samples - 1) / 20f);
            tone = (div & 1) == 0 ? MajorGrid : MinorGrid;
            for (int i = 0; i < Samples - 1; i++)
            {
                Add(fixedSample, i, fixedSample, i + 1);
                Add(i, fixedSample, i + 1, fixedSample);
            }
        }

        tone = BorderGrid;
        for (int i = 0; i < Samples - 1; i++)
        {
            Add(0, i, 0, i + 1);
            Add(Samples - 1, i, Samples - 1, i + 1);
            Add(i, 0, i + 1, 0);
            Add(i, Samples - 1, i + 1, Samples - 1);
        }

        // Crisp '+' range-cross fiducials at interior 10x10 major intersections.
        const int fiducialHalf = 3;
        for (int row = 1; row < 10; row++)
        {
            int mz = Mathf.RoundToInt(row * (Samples - 1) / 10f);
            for (int col = 1; col < 10; col++)
            {
                int mx = Mathf.RoundToInt(col * (Samples - 1) / 10f);
                Add(mx - fiducialHalf, mz, mx, mz, .02f);
                Add(mx, mz, mx + fiducialHalf, mz, .02f);
                Add(mx, mz - fiducialHalf, mx, mz, .02f);
                Add(mx, mz, mx, mz + fiducialHalf, .02f);
            }
        }

        // Outward survey graduation ticks along the theater border.
        for (int div = 1; div < 20; div++)
        {
            int s = Mathf.RoundToInt(div * (Samples - 1) / 20f);
            int tick = (div & 1) == 0 ? 7 : 4;
            Add(0, s, -tick, s);
            Add(Samples - 1, s, Samples - 1 + tick, s);
            Add(s, 0, s, -tick);
            Add(s, Samples - 1, s, Samples - 1 + tick);
        }

        var mesh = new Mesh { name = "NOAvionics.TerrainGrid" };
        mesh.SetVertices(vertices);
        var paint = new Color32[vertices.Count];
        colors.CopyTo(paint);
        mesh.colors32 = paint;
        mesh.SetIndices(indices.ToArray(), MeshTopology.Lines, 0);
        mesh.RecalculateBounds();
        return mesh;

        void Add(int x0, int z0, int x1, int z1, float lift = 0f)
        {
            indices.Add(vertices.Count);
            vertices.Add(GridPoint(x0, z0, lift));
            colors.Add(tone);
            indices.Add(vertices.Count);
            vertices.Add(GridPoint(x1, z1, lift));
            colors.Add(tone);
        }
    }

    private static Vector3 GridPoint(int x, int z, float extraLift = 0f)
    {
        int rx = Reflect(x, Samples), rz = Reflect(z, Samples);
        return new Vector3(
            (x / (float)(Samples - 1) - .5f) * ModelSpanX,
            Mathf.Max(land[rz * Samples + rx] ? ModelHeight(rx, rz) + .08f : 0f,
                SeaSurfaceHeight + .035f) + extraLift,
            (z / (float)(Samples - 1) - .5f) * ModelSpanZ);
    }

    // Mirrored past the edge, as the surround continues it, so border samples shade the same from either side.
    private static float ModelHeight(int x, int z) =>
        (heights[Reflect(z, Samples) * Samples + Reflect(x, Samples)] - seaLevel) *
        VerticalScale * ModelWidth / 81920f;

    private static float GroundHeight(float worldX, float worldZ)
    {
        float sx = Mathf.Clamp((worldX / source.MapSize.x + .5f) * (Samples - 1), 0f, Samples - 1f);
        float sz = Mathf.Clamp((worldZ / source.MapSize.y + .5f) * (Samples - 1), 0f, Samples - 1f);
        int x = Mathf.Min(Samples - 2, Mathf.FloorToInt(sx));
        int z = Mathf.Min(Samples - 2, Mathf.FloorToInt(sz));
        float fx = sx - x, fz = sz - z;
        float southWest = ModelHeight(x, z), southEast = ModelHeight(x + 1, z);
        float northWest = ModelHeight(x, z + 1), northEast = ModelHeight(x + 1, z + 1);

        float surface = fx + fz <= 1f
            ? southWest + (southEast - southWest) * fx + (northWest - southWest) * fz
            : northEast + (northWest - northEast) * (1f - fx) + (southEast - northEast) * (1f - fz);
        return Mathf.Max(WaterModelHeight, surface);
    }
}
