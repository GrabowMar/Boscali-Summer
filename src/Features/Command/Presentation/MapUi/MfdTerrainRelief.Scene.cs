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
    }

    private static void BuildShell(Shader shader)
    {
        peakMeters = highestModelPoint * 81920f / (VerticalScale * ModelWidth) + seaLevel;
        tilesBuilt = 0;
        sceneRoot = new GameObject("NOAvionics.IntelligenceTerrainScene");
        sceneRoot.SetActive(false);
        sceneRoot.transform.position = new Vector3(0f, -100000f, 0f);
        sceneRoot.layer = TerrainLayer;

        Shader opaque = Shader.Find("Universal Render Pipeline/Particles/Unlit");

        Shader ground = GroundShader();
        groundMaterial = new Material(ground != null ? ground : opaque != null ? opaque : shader) {
            mainTexture = styleTexture != null ? styleTexture : sprite.texture,
            color = SeaStyle
                ? new Color(1.93f, 2.00f, 2.00f, 1f)
                : new Color(1.52f, 1.50f, 1.43f, 1f) };
        if (ground != null)
        {
            groundMaterial.SetFloat("_MetersPerUnit", 81920f / (VerticalScale * ModelWidth));
            groundMaterial.SetFloat("_SeaLevel", seaLevel);
            groundMaterial.SetFloat("_PeakMeters", Mathf.Max(200f, peakMeters));
            groundMaterial.SetFloat("_ContourInk", .12f);
            groundMaterial.SetFloat("_IndexInk", .24f);

            groundMaterial.SetColor("_Deep", new Color(.055f, .145f, .195f, 1f));
            groundMaterial.SetColor("_Shallow", new Color(.14f, .34f, .36f, 1f));
            groundMaterial.SetColor("_Coast", new Color(.50f, .76f, .72f, 1f));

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
        Mesh water = MakeSeaSurface();
        meshes.Add(water);
        var sea = new GameObject("SeaSurface", typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider));
        sea.layer = TerrainLayer;
        sea.transform.SetParent(sceneRoot.transform, false);
        sea.GetComponent<MeshFilter>().sharedMesh = water;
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
        Vector3 light = new Vector3(-0.45f, 0.82f, -0.35f).normalized;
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
            float riseX = east - west;
            float dx = riseX / (2f * cellX);
            float riseZ = north - south;
            float dz = riseZ / (2f * cellZ);
            Vector3 normal = new Vector3(-dx, 1f, -dz).normalized;
            int sample = gz * Samples + gx;
            float slopeDrop = Mathf.Sqrt(riseX * riseX + riseZ * riseZ) * .5f * metersPerModel;
            int coast = shore != null && shore.Length == heights.Length
                ? shore[sample] : ReliefLight.CoastReach;
            byte shade = ReliefLight.Shade(Vector3.Dot(normal, light), slopeDrop,
                Mathf.Max(heights[sample], 0f), peakMeters, coast, dryLand[sample]);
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

    private static Mesh MakeGroundGrid()
    {
        var vertices = new List<Vector3>(18 * 2 * (Samples - 1));
        var indices = new List<int>(vertices.Capacity);
        var colors = new List<Color32>(vertices.Capacity);
        Color32 tone;
        for (int grid = -4; grid <= 4; grid++)
        {
            int fixedSample = Mathf.Clamp(Samples / 2 + grid * 56, 0, Samples - 1);
            tone = grid % 4 == 0 ? MajorGrid : MinorGrid;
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
        var mesh = new Mesh { name = "NOAvionics.TerrainGrid" };
        mesh.SetVertices(vertices);
        var paint = new Color32[vertices.Count];
        colors.CopyTo(paint);
        mesh.colors32 = paint;
        mesh.SetIndices(indices.ToArray(), MeshTopology.Lines, 0);
        mesh.RecalculateBounds();
        return mesh;

        void Add(int x0, int z0, int x1, int z1)
        {
            indices.Add(vertices.Count);
            vertices.Add(GridPoint(x0, z0));
            colors.Add(tone);
            indices.Add(vertices.Count);
            vertices.Add(GridPoint(x1, z1));
            colors.Add(tone);
        }
    }

    private static Vector3 GridPoint(int x, int z) => new Vector3(
        (x / (float)(Samples - 1) - .5f) * ModelSpanX,
        Mathf.Max(land[z * Samples + x] ? ModelHeight(x, z) + .08f : 0f,
            SeaSurfaceHeight + .035f),
        (z / (float)(Samples - 1) - .5f) * ModelSpanZ);

    private static float ModelHeight(int x, int z) =>
        (heights[Mathf.Clamp(z, 0, Samples - 1) * Samples +
            Mathf.Clamp(x, 0, Samples - 1)] - seaLevel) *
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
