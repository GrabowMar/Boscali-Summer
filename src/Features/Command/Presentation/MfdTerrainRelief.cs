using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Core.Effects;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// The main part of the 3D relief map: swaps the flat map for satellite terrain seen from overhead or tilted, runs its
/// camera and rendering each frame, and gives the stock map back on close.
/// </summary>
internal static partial class MfdTerrainRelief
{
    private const string HeightResource = "BoscaliSummer.Command.terrain2_map.bmap";
    private const string StyleResource = "BoscaliSummer.Command.terrain2_intel.png";
    private const string SupportedMap = "terrain2_map";
    private const string NavalHeightResource = "BoscaliSummer.Command.terrain_naval_map.bmap";
    private const string NavalStyleResource = "BoscaliSummer.Command.terrain_naval_intel.png";
    private const string NavalMap = "terrain_naval_map";
    private const string InlandHeightResource = "BoscaliSummer.Command.terrain_inland_map.bmap";
    private const string InlandStyleResource = "BoscaliSummer.Command.terrain_inland_intel.png";
    private const string InlandMap = "terrain_inland_map";
    private const string OwnPrefix = "BoscaliSummer.Command.";

    private static bool OwnMap(string name) => name != null && name.StartsWith("bs_", StringComparison.Ordinal) &&
        name.EndsWith("_map", StringComparison.Ordinal) &&
        (AssetStore.Has(OwnPrefix + name + ".bmap") || MapBuilds.HasRelief(name));

    private const int Samples = 513;
    private const int TileCells = 128;
    private const int SurfaceStride = 2;
    private const int TerrainLayer = 31;
    private const int MaximumTextureEdge = 2560;
    private const int MaximumTerrainPixels = 3 * 1024 * 1024;
    private const float SeaLevel = -200f;
    private const float CutOutRimRise = 5f;
    private const float ModelWidth = 900f;
    private const float VerticalScale = 2.6f;
    private const float MaximumAirLift = 120f;

    private const float MovingRenderInterval = 0f, FollowRenderInterval = 1f / 60f;
    private const float SlowMovingRenderInterval = 1f / 30f;
    private const float SlowFrame = .033f;
    private const int MaximumIcons = 2048;

    private const float CameraRadius = 1122f;
    private const float SeaSurfaceLift = .012f;

    private const float SurfaceClearance = .035f;
    private const float SeaSurfaceAlpha = .30f;
    private const float LandFieldAlpha = .28f;

    private static DynamicMap owner;
    private static MapSettings source;
    private static Sprite sprite;
    private static string mapAssetName;
    private static float[] heights;
    private static bool[] land;
    private static bool[] dryLand;
    private static byte[] shore;
    private static float seaLevel = SeaLevel;

    private static float WaterModelHeight => -seaLevel * VerticalScale * ModelWidth / 81920f;
    private static float SeaSurfaceHeight => WaterModelHeight + SeaSurfaceLift;
    private static float highestModelPoint;
    private static float peakMeters;
    private static bool ready;
    private static bool unavailable;
    private static bool renderDirty = true;
    private static float nextMovingRender;
    private static int lastControlBakeRevision = -1;
    private static bool cameraWasMoving;
    private static float nextIconRefresh;
    // Bumped when anything every icon's placement depends on changes; a cached placement is only reused within one epoch.
    private static int placeEpoch;
    // Bumped by every full icon pass: between two, a zoom or pan keeps each icon's look and only moves it.
    private static int lookEpoch;
    private static Matrix4x4 lookToUi;
    private static float placedIconSize = -1f, nextPlaceRefresh;
    private static bool placedSymbols;
    private static GameObject sceneRoot;
    private static readonly List<Mesh> meshes = new List<Mesh>(18);
    private static readonly List<MeshCollider> colliders = new List<MeshCollider>(17);
    private static readonly List<MeshRenderer> controlRenderers = new List<MeshRenderer>(16);
    private static readonly Dictionary<GameObject, bool> nativeGrid = new Dictionary<GameObject, bool>();
    private static Transform nativeGridRoot;
    private static GameObject nativeMajor, nativeMinor;
    private static int nativeGridChildren = -1;
    private static Text nativeGridTip, nativeGridAircraft;
    private static float gridTipAlpha, gridAircraftAlpha;
    private sealed class HeadingMark { internal float Native, Projected; }
    private static readonly Dictionary<UnitMapIcon, HeadingMark> headings =
        new Dictionary<UnitMapIcon, HeadingMark>();
    private sealed class IconFix
    {
        internal float X, Z, Depth, Altitude;
        internal bool Airborne;
        internal Vector3 NativeScale;
        // What vanilla handed the last full placement and what it produced: a still icon only gets its transform back.
        internal int Epoch = -1;
        internal Vector3 KeyPosition, KeyScale, OutPosition, OutScale;
        internal Quaternion KeyRotation, OutRotation;
        internal Color KeyColor;
        internal bool KeyShown, KeySelected;
        // What a zoom or pan keeps of the last full placement: the glyph scale per unit of MapSymbology.Overview (zero
        // when the zoom never resizes it), that overview, whether a stem showed, and the look epoch Remember saw.
        internal Vector3 Unit;
        internal float Overview;
        internal int LookEpoch = -1;
    }

    private static GameObject mapImageSource;
    private static Image mapImageComponent;
    private static RectTransform mapImageRect;
    private static RectTransform canvasSource;
    private static Canvas canvasOfSource;

    private static void ResolveMapImage(GameObject go)
    {
        if (ReferenceEquals(go, mapImageSource) && mapImageSource != null) return;
        mapImageSource = go;
        mapImageComponent = go != null ? go.GetComponent<Image>() : null;
        mapImageRect = go != null ? go.GetComponent<RectTransform>() : null;
    }

    internal static Image MapImageComponent(GameObject go)
    {
        ResolveMapImage(go);
        return mapImageComponent;
    }

    internal static RectTransform MapImageRect(GameObject go)
    {
        ResolveMapImage(go);
        return mapImageRect;
    }

    private static Canvas ViewportCanvas(RectTransform viewport)
    {
        if (!ReferenceEquals(viewport, canvasSource) || canvasOfSource == null)
        {
            canvasSource = viewport;
            canvasOfSource = viewport.GetComponentInParent<Canvas>();
        }
        return canvasOfSource;
    }
    private static readonly Dictionary<MapIcon, IconFix> iconFixes =
        new Dictionary<MapIcon, IconFix>();
    private static readonly List<MapIcon> staleIconFixes = new List<MapIcon>(64);
    private static readonly Dictionary<Transform, Vector3> markerFixes =
        new Dictionary<Transform, Vector3>(256);
    private static readonly List<Transform> staleMarkers = new List<Transform>(16);
    private static readonly HashSet<MapIcon> selectedSet = new HashSet<MapIcon>();

    private static Matrix4x4 modelToUi, modelToImage, modelToParent, parentToWorld;
    private static Transform fastParent;

    private static Vector4 modelDepth;
    private static bool poseExact;
    private static bool cursorSampleValid;
    private static Vector2 cursorSampleViewport;
    private static GlobalPosition cursorSamplePosition;
    private static bool cursorSampleHit;
    private static Material groundMaterial;
    private static Material controlMaterial;
    private static Material seaControlMaterial;
    private static bool fieldInGround, fieldVisible;
    private static Material waterMaterial;
    private static Texture2D styleTexture;
    internal static Texture2D SatelliteImage => ready && owner != null && owner == SceneSingleton<DynamicMap>.i ? styleTexture : null;
    private static Camera camera;
    private static RenderTexture texture;
    private static RawImage view;
    // Minis have their own overlay, so a unit moving redraws a few thousand triangles, independently of the terrain.
    private static Image nativeImage;
    private static RawImage controlImage;
    private static bool controlWasEnabled;
    private static readonly ReliefRig rig = new ReliefRig();
    private static int viewRevision;
    private static Vector3 lastCameraPosition;
    private static Quaternion lastCameraRotation;
    private static float lastCameraSize;
    private static float lastCameraAspect;
    private static Matrix4x4 lastImageTransform, lastViewportTransform;
    private static readonly UniversalRenderPipeline.SingleCameraRequest renderRequest =
        new UniversalRenderPipeline.SingleCameraRequest();
    private static float ModelSpanX => ModelWidth * source.MapSize.x / 81920f;
    private static float ModelSpanZ => ModelWidth * source.MapSize.y / 81920f;

    private static bool cachedReliefPref;
    private static bool cachedTerrainPref = true;
    private static float cachedTerrainOpacity = 1f;
    private static float nextPrefPoll;
    private static bool prefHooked;
    private static DynamicMap lastFlatMap;
    private static RectTransform lastFlatVectorHost;
    private static RectTransform lastFlatViewportHost;
    private static bool lastFlatMaximized;
    private static bool flatHostSynced;

    private static void EnsurePrefHook()
    {
        if (prefHooked) return;
        prefHooked = true;
        CommandOverlayState.AppearanceChanged += InvalidatePrefCache;
    }

    private static void InvalidatePrefCache() => nextPrefPoll = 0f;

    private static bool ReliefPrefsEnabled()
    {
        EnsurePrefHook();
        float now = Time.unscaledTime;
        if (now >= nextPrefPoll)
        {
            nextPrefPoll = now + 0.5f;
            CommandSettings s = CommandSettings.Current;
            cachedReliefPref = s != null && s.MapRelief3D != null && s.MapRelief3D.Value;
            cachedTerrainPref = s != null && s.MapTerrainImage != null && s.MapTerrainImage.Value;
            cachedTerrainOpacity = s != null && s.MapTerrainOpacity != null ? Mathf.Clamp01(s.MapTerrainOpacity.Value) : 1f;
        }
        return cachedReliefPref && cachedTerrainPref;
    }

    private static bool Requested => DynamicMap.mapMaximized && MfdRailPatch.IsApplied && ReliefPrefsEnabled();

    internal static bool IsDrawing
    {
        get
        {
            int frame = Time.frameCount;
            if (frame != drawingFrame)
            {
                drawingFrame = frame;
                drawing = ready && camera != null && view != null && view.isActiveAndEnabled;
            }
            return drawing;
        }
    }
    private static int drawingFrame = -1;
    private static bool drawing;

    internal static bool TrySlopeDegrees(GlobalPosition position, out float degrees)
    {
        if (!ready || source == null || heights == null ||
            source.MapSize.x <= 0f || source.MapSize.y <= 0f ||
            !float.IsFinite(position.x) || !float.IsFinite(position.z) ||
            Mathf.Abs(position.x) > source.MapSize.x * 0.5f ||
            Mathf.Abs(position.z) > source.MapSize.y * 0.5f)
        {
            degrees = 0f;
            return false;
        }
        float halfX = source.MapSize.x * 0.5f;
        float halfZ = source.MapSize.y * 0.5f;
        float stepX = source.MapSize.x / (Samples - 1);
        float stepZ = source.MapSize.y / (Samples - 1);
        float x0 = Mathf.Max(-halfX, position.x - stepX);
        float x1 = Mathf.Min(halfX, position.x + stepX);
        float z0 = Mathf.Max(-halfZ, position.z - stepZ);
        float z1 = Mathf.Min(halfZ, position.z + stepZ);
        float metersPerUnit = 81920f / (VerticalScale * ModelWidth);
        float dhdx = (GroundHeight(x1, position.z) - GroundHeight(x0, position.z)) * metersPerUnit / Mathf.Max(1f, x1 - x0);
        float dhdz = (GroundHeight(position.x, z1) - GroundHeight(position.x, z0)) * metersPerUnit / Mathf.Max(1f, z1 - z0);
        degrees = Mathf.Atan(Mathf.Sqrt(dhdx * dhdx + dhdz * dhdz)) * Mathf.Rad2Deg;
        return true;
    }

    internal static ReliefRig Rig => rig;
    internal static float Yaw => rig.Yaw;
    internal static float Pitch => rig.Pitch;
    internal static float Zoom => rig.Zoom;
    internal static int ViewRevision => viewRevision;

    private static TerrainHeightField heightField;

    internal static bool TryGetHeightField(out TerrainHeightField field)
    {
        field = null;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        Image image = map != null && map.mapImage != null ? MapImageComponent(map.mapImage) : null;
        if (image == null || image.sprite == null) return false;
        DropIfMapChanged(map, image.sprite);
        if (!ready && !unavailable)
        {
            owner = map;
            sprite = image.sprite;
            if (!LoadHeightfield()) return false;
        }
        if (!ready) return false;
        if (heightField == null)
            heightField = new TerrainHeightField(heights, dryLand, Samples, source.MapSize.x / (Samples - 1), 0f, source.MapSize.y / (Samples - 1));
        field = heightField;
        return true;
    }

    internal static bool IsCurrent(TerrainHeightField field)
    {
        if (field == null) return false;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        Image image = map != null && map.mapImage != null ? MapImageComponent(map.mapImage) : null;

        if (image != null && image.sprite != null) DropIfMapChanged(map, image.sprite);
        return ReferenceEquals(field, heightField);
    }

    private static void DropIfMapChanged(DynamicMap map, Sprite shown)
    {
        // Game 0.35 shows GameWorld's map UI (same DynamicMap and sprite) before the map scene's MapSettings load.
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        MapSettings settings = level != null ? level.LoadedMapSettings : null;
        if ((ready || unavailable) && (!ReferenceEquals(owner, map) || !ReferenceEquals(sprite, shown) || !ReferenceEquals(source, settings))) Reset();
    }

    private static void PlaceCamera()
    {
        if (camera == null || sceneRoot == null) return;
        float angle = rig.Pitch * Mathf.Deg2Rad;
        Quaternion turn = Quaternion.Euler(0f, rig.Yaw, 0f);
        Vector3 focus = new Vector3(rig.FocusX, 0f, rig.FocusZ);
        camera.transform.localPosition = focus + turn *
            new Vector3(0f, Mathf.Sin(angle) * CameraRadius, -Mathf.Cos(angle) * CameraRadius);
        camera.transform.LookAt(sceneRoot.transform.position + focus,
            turn * new Vector3(0f, Mathf.Cos(angle), Mathf.Sin(angle)));
        camera.orthographicSize = rig.Size;
    }

    internal static float MetresPerViewportPixel()
    {
        if (!IsDrawing || owner == null || owner.mapBackground == null || source == null || ModelSpanX <= 0f) return 0f;
        float height = owner.mapBackground.rectTransform.rect.height;
        if (height <= 0f) return 0f;
        return 2f * camera.orthographicSize / height * source.MapSize.x / ModelSpanX;
    }

    internal static bool TryProjectModel(Vector3 modelPoint, out Vector2 viewportLocal)
    {
        viewportLocal = default;
        if (!IsDrawing || owner == null || owner.mapBackground == null) return false;
        Vector3 screen = camera.WorldToViewportPoint(sceneRoot.transform.position + modelPoint);
        if (screen.z <= 0f) return false;
        Rect bounds = owner.mapBackground.rectTransform.rect;
        viewportLocal = new Vector2(bounds.xMin + screen.x * bounds.width,
            bounds.yMin + screen.y * bounds.height);
        return true;
    }

    internal static bool ViewportPoint(Vector2 screen, out float vx, out float vy)
    {
        vx = vy = .5f;
        if (owner == null || owner.mapBackground == null) return false;
        RectTransform viewport = owner.mapBackground.rectTransform;
        Rect bounds = viewport.rect;
        if (bounds.width <= 0f || bounds.height <= 0f) return false;
        Canvas canvas = ViewportCanvas(viewport);
        Camera uiCamera = MapUiPointer.UiCamera(canvas);
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport, screen,
                uiCamera, out Vector2 local)) return false;
        vx = (local.x - bounds.xMin) / bounds.width;
        vy = (local.y - bounds.yMin) / bounds.height;
        return vx >= 0f && vx <= 1f && vy >= 0f && vy <= 1f;
    }

    internal static bool TryGround(float vx, float vy, out Vector3 ground)
    {
        ground = default;
        if (!ready || camera == null || sceneRoot == null) return false;
        Ray ray = camera.ViewportPointToRay(new Vector3(vx, vy, 0f));
        float nearest = float.MaxValue;
        bool found = false;
        foreach (MeshCollider collider in colliders)
        {
            if (collider == null || !collider.Raycast(ray, out RaycastHit hit, camera.farClipPlane) ||
                hit.distance >= nearest || !InsideSheet(hit.point)) continue;
            nearest = hit.distance;
            ground = hit.point - sceneRoot.transform.position;
            found = true;
        }
        return found;
    }

    internal static bool WorldToModel(GlobalPosition world, out float x, out float z)
    {
        x = z = 0f;
        if (source == null || source.MapSize.x <= 0f || source.MapSize.y <= 0f) return false;
        Vector3 model = ModelAt(world.x, 0f, world.z);
        x = model.x;
        z = model.z;
        return true;
    }

    private static Vector3 ModelAt(float worldX, float modelY, float worldZ) =>
        new Vector3(worldX / source.MapSize.x * ModelSpanX, modelY, worldZ / source.MapSize.y * ModelSpanZ);

    internal static void PinNative(DynamicMap map)
    {
        if (!IsDrawing || map != owner || map == null || map.mapImage == null) return;
        if (Mathf.Abs(map.GetZoomLevel() - 1f) > 1e-4f) map.SetZoomLevel(1f);
        if (map.mapImage.transform.localPosition != Vector3.zero)
            map.mapImage.transform.localPosition = Vector3.zero;
    }

    internal static void Tick()
    {
        poseExact = false;
        bool on = ReliefPrefsEnabled();
        if (!DynamicMap.mapMaximized || !MfdRailPatch.IsApplied || !on)
        {
            if (!on && sceneRoot != null) Release();
            else if (on && ((view != null && view.gameObject.activeSelf) || nativeImage != null)) Restore(park: true);
            else if (!on && (view != null || nativeImage != null)) Restore(park: false);
            BindFlatHosts();
            return;
        }

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || map.mapImage == null)
        {
            CommandOverlayState.MapProjection.ClearHosts();
            return;
        }
        Image image = MapImageComponent(map.mapImage);
        if (image == null || image.sprite == null)
        {
            Restore();
            BindFlatHosts();
            return;
        }
        DropIfMapChanged(map, image.sprite);
        owner = map;
        sprite = image.sprite;
        if (unavailable)
        {
            BindFlatHosts();
            return;
        }

        if (!ready && !LoadHeightfield())
        {
            BindFlatHosts();
            return;
        }
        bool opening = sceneRoot == null || !sceneRoot.activeSelf;

        if ((sceneRoot == null || tilesBuilt < TileCount || pendingBakes.Count > 0) && !BuildScene())
        {
            BindFlatHosts();
            return;
        }
        AvBind.Active(sceneRoot, true);
        if (view == null || view.transform.parent != map.mapBackground.transform)
        {
            if (view != null) Object.Destroy(view.gameObject);
            view = RawLayer("NOAvionics.IntelligenceTerrain", map.mapBackground.transform, texture);
        }
        AvBind.Active(view, true);
        view.enabled = true;
        if (view.texture != texture) view.texture = texture;
        SatelliteOverlay.Attach(view.rectTransform);
        flatHostSynced = false;
        CommandOverlayState.MapProjection.BindHosts(
            SatelliteOverlay.TheaterLayersHost,
            map.mapBackground != null ? map.mapBackground.rectTransform : null);

        nativeImage = image;
        if (image.color.a != 0f)
        {
            Color imageColor = image.color;
            imageColor.a = 0f;
            image.color = imageColor;
        }
        image.enabled = true;
        drawingFrame = -1;
        float intensity = cachedTerrainOpacity;
        AvBind.Color(view, Color.Lerp(Color.black, Color.white, intensity));

        int selectionCount = Mathf.Min(map.selectedIcons.Count, MaximumIcons);
        bool selectionChanged = selectionCount != selectedSet.Count;
        for (int i = 0; !selectionChanged && i < selectionCount; i++)
            selectionChanged = !selectedSet.Contains(map.selectedIcons[i]);
        if (selectionChanged)
        {
            selectedSet.Clear();
            for (int i = 0; i < selectionCount; i++) selectedSet.Add(map.selectedIcons[i]);
        }

        if (opening) renderDirty = true;
        bool cameraMoved = UpdateViewportCamera(map);
        HideNativeGrid();
        CaptureFieldLayers();
        bool throttleMoving = cameraMoved && cameraWasMoving && Time.unscaledTime < nextMovingRender;
        bool renderNow = renderDirty || (cameraMoved && !throttleMoving);
        cameraWasMoving = cameraMoved;
        if (renderNow)
        {
            renderDirty = false;
            cursorSampleValid = false;
            if (!RenderTerrain())
            {
                Release();
                Unavailable(MfdStrings.Map.RenderPipelineCannotRenderTheTerrainUsing);
                return;
            }

            float interval = Time.unscaledDeltaTime > SlowFrame ? SlowMovingRenderInterval
                : ReliefNavigator.Following ? FollowRenderInterval : MovingRenderInterval;
            nextMovingRender = Time.unscaledTime + interval;
            if (cameraMoved) viewRevision++;
            lastCameraPosition = camera.transform.localPosition;
            lastCameraRotation = camera.transform.localRotation;
            lastCameraSize = camera.orthographicSize;
            lastCameraAspect = camera.aspect;
        }
        else
        {
            if (cameraMoved)
            {
                camera.transform.SetLocalPositionAndRotation(lastCameraPosition, lastCameraRotation);
                camera.orthographicSize = lastCameraSize;
                camera.aspect = lastCameraAspect;
            }
        }
        Matrix4x4 imageTransform = map.mapImage.transform.localToWorldMatrix;
        Matrix4x4 viewportTransform = map.mapBackground.transform.localToWorldMatrix;
        bool hierarchyMoved = imageTransform != lastImageTransform || viewportTransform != lastViewportTransform;
        if (hierarchyMoved) viewRevision++;

        poseExact = BuildProjection();

        if (opening && map.mapIcons != null)
            foreach (MapIcon icon in map.mapIcons) ProjectIcon(icon, map.mapDisplayFactor);
        if (opening && map.airbaseIconLookup != null)
            foreach (AirbaseMapIcon icon in map.airbaseIconLookup.Values) ProjectIcon(icon, map.mapDisplayFactor);
        // Vanilla refreshes icons on a stagger. Reproject the entire set only when the view changes.
        bool viewChanged = opening || (renderNow && cameraMoved) || hierarchyMoved || selectionChanged;
        float iconSize = MapSymbology.SizeFactor();
        bool symbols = MapSymbology.Enabled;
        bool lookChanged = opening || iconSize != placedIconSize || symbols != placedSymbols;
        // The one-second refresh bounds how long an input the cache key misses could leave an icon stale.
        if (viewChanged || lookChanged || Time.unscaledTime >= nextPlaceRefresh)
        {
            placeEpoch++;
            placedIconSize = iconSize;
            placedSymbols = symbols;
            nextPlaceRefresh = Time.unscaledTime + 1f;
        }
        // A zoom or pan only scales and shifts the projection, so icons keep the look of their last full pass and move.
        bool move = viewChanged && poseExact && !lookChanged && !hierarchyMoved && !selectionChanged &&
            Scaled(modelToUi, lookToUi);
        if (lookChanged || (viewChanged && !move))
        {
            lookEpoch++;
            // A look change with the view still reaches icons only as vanilla re-sends them: the next move must be full.
            lookToUi = viewChanged && poseExact ? modelToUi : default;
        }
        if (viewChanged || Time.unscaledTime >= nextIconRefresh)
        {
            ReprojectCachedIcons(place: viewChanged, move);
            if (viewChanged) ReprojectCachedMarkers();
            nextIconRefresh = Time.unscaledTime + 1f;
        }
        lastImageTransform = imageTransform;
        lastViewportTransform = viewportTransform;
        ProjectCameraIndicator();
        ProjectWaypoints(map);
        SatelliteOverlay.Refresh(map, viewChanged || lookChanged);
    }

    private static void BindFlatHosts()
    {
        DynamicMap flat = SceneSingleton<DynamicMap>.i;
        bool maximized = DynamicMap.mapMaximized;
        RectTransform vecHost = maximized && flat != null && flat.mapImage != null ? flat.mapImage.transform as RectTransform : null;
        RectTransform vpHost = maximized && flat != null && flat.mapBackground != null ? flat.mapBackground.rectTransform : null;

        if (flatHostSynced &&
            maximized == lastFlatMaximized &&
            ReferenceEquals(flat, lastFlatMap) &&
            ReferenceEquals(vecHost, lastFlatVectorHost) &&
            ReferenceEquals(vpHost, lastFlatViewportHost) &&
            ReferenceEquals(CommandOverlayState.MapProjection.TheaterVectorHost, vecHost))
        {
            return;
        }

        flatHostSynced = true;
        lastFlatMaximized = maximized;
        lastFlatMap = flat;
        lastFlatVectorHost = vecHost;
        lastFlatViewportHost = vpHost;

        if (vecHost != null && vpHost != null)
            CommandOverlayState.MapProjection.BindHosts(vecHost, vpHost);
        else
            CommandOverlayState.MapProjection.ClearHosts();
    }

    private static RawImage RawLayer(string name, Transform parent, Texture content)
    {
        var ui = new GameObject(name, typeof(RectTransform), typeof(RawImage));
        ui.transform.SetParent(parent, false);
        var image = ui.GetComponent<RawImage>();
        AvLay.Fill(image.rectTransform);
        image.raycastTarget = false;
        image.texture = content;
        return image;
    }

    private static RenderTexture ReliefTarget(string name, int width, int height) =>
        new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { name = name, filterMode = FilterMode.Bilinear };

    private static bool RenderTerrain()
    {
        if (texture == null || camera == null) return false;
        SetHaze();
        if (!directBroken)
        {
            RenderTexture before = RenderTexture.active;
            try
            {
                if (!texture.IsCreated() && !texture.Create()) return false;
                DrawDirect();
                return true;
            }
            catch (Exception error)
            {
                directBroken = true;
                Plugin.Logger.LogWarning("[MAP] Direct relief draw failed, rendering through the camera: " + error.Message);
            }
            finally { RenderTexture.active = before; }
        }
        renderRequest.destination = texture;
        bool srp = GraphicsSettings.currentRenderPipeline != null;

        bool fog = RenderSettings.fog;
        RenderTexture active = RenderTexture.active;
        RenderSettings.fog = false;
        try
        {
            if (srp && !RenderPipeline.SupportsRenderRequest(camera, renderRequest)) return false;
            if (!texture.IsCreated() && !texture.Create()) return false;
            if (srp) RenderPipeline.SubmitRenderRequest(camera, renderRequest);
            else camera.Render();
            return true;
        }
        catch (Exception error)
        {
            Plugin.Logger.LogWarning("[MAP] Terrain render failed: " + error.Message);
            return false;
        }
        finally
        {
            RenderSettings.fog = fog;
            RenderTexture.active = active;
        }
    }

    private static readonly string[] FogKeywords = { "FOG_LINEAR", "FOG_EXP", "FOG_EXP2" };
    private static readonly bool[] fogWasOn = new bool[3];
    private static readonly List<Renderer> sceneRenderers = new List<Renderer>(64), drawOrder = new List<Renderer>(64);
    private static bool sceneRenderersDirty = true;
    private static readonly List<float> drawDepth = new List<float>(64);
    private static readonly List<int> drawQueue = new List<int>(64);
    private static readonly Plane[] drawPlanes = new Plane[6];
    private static readonly Dictionary<Material, int> drawPasses = new Dictionary<Material, int>(8);
    private static CommandBuffer drawCommands;
    private static bool directBroken;

    private static void DrawDirect()
    {
        drawCommands ??= new CommandBuffer { name = "NOAvionics.ReliefDraw" };
        CommandBuffer commands = drawCommands;
        commands.Clear();
        for (int i = 0; i < FogKeywords.Length; i++)
        {
            fogWasOn[i] = Shader.IsKeywordEnabled(FogKeywords[i]);
            if (fogWasOn[i]) commands.DisableShaderKeyword(FogKeywords[i]);
        }
        AppendTerrain(commands);
        for (int i = 0; i < FogKeywords.Length; i++)
            if (fogWasOn[i]) commands.EnableShaderKeyword(FogKeywords[i]);

        bool fog = RenderSettings.fog;
        RenderSettings.fog = false;
        try { Graphics.ExecuteCommandBuffer(commands); }
        finally { RenderSettings.fog = fog; }
    }

    private static int PassOf(Material material)
    {
        if (!drawPasses.TryGetValue(material, out int pass))
        {
            pass = Mathf.Max(0, material.FindPass("ForwardLit"));
            drawPasses.Add(material, pass);
        }
        return pass;
    }

    // The target clear and the ocean at all four terrain edges must contain the same render-space RGB.
    private static Color OceanClear => QualitySettings.activeColorSpace == ColorSpace.Linear
        ? camera.backgroundColor.linear : camera.backgroundColor;

    private static void AppendTerrain(CommandBuffer commands)
    {
        if (sceneRenderersDirty)
        {
            sceneRoot.GetComponentsInChildren(false, sceneRenderers);
            sceneRenderersDirty = false;
        }
        drawOrder.Clear();
        drawDepth.Clear();
        drawQueue.Clear();
        GeometryUtility.CalculateFrustumPlanes(camera, drawPlanes);
        Vector3 eye = camera.transform.position, ahead = camera.transform.forward;
        for (int i = 0; i < sceneRenderers.Count; i++)
        {
            Renderer renderer = sceneRenderers[i];
            if (renderer == null || !renderer.enabled || renderer.gameObject.layer != TerrainLayer) continue;
            Bounds bounds = renderer.bounds;
            if (!GeometryUtility.TestPlanesAABB(drawPlanes, bounds)) continue;
            Material material = renderer.sharedMaterial;
            if (material == null) continue;

            int queue = material.renderQueue;
            float depth = Vector3.Dot(bounds.center - eye, ahead) * (queue > 2500 ? 1f : -1f);
            int at = drawOrder.Count;
            while (at > 0 && (drawQueue[at - 1] > queue || (drawQueue[at - 1] == queue && drawDepth[at - 1] < depth))) at--;
            drawOrder.Insert(at, renderer);
            drawDepth.Insert(at, depth);
            drawQueue.Insert(at, queue);
        }
        commands.SetRenderTarget(texture);

        commands.ClearRenderTarget(true, true, OceanClear);
        commands.SetViewProjectionMatrices(camera.worldToCameraMatrix, camera.projectionMatrix);
        for (int i = 0; i < drawOrder.Count; i++)
        {
            Material material = drawOrder[i].sharedMaterial;
            commands.DrawRenderer(drawOrder[i], material, 0, PassOf(material));
        }
    }

    private static bool UpdateViewportCamera(DynamicMap map)
    {
        if (camera == null || map == null || map.mapBackground == null || map.mapImage == null)
            return false;
        RectTransform viewport = map.mapBackground.rectTransform;
        RectTransform imageRect = MapImageRect(map.mapImage);
        Rect bounds = viewport.rect;
        if (imageRect == null || bounds.width <= 0f || bounds.height <= 0f ||
            imageRect.rect.width <= 0f || imageRect.rect.height <= 0f) return false;

        float aspect = bounds.width / bounds.height;
        // A folded or high-DPI chart can fill most of the display. Match physical
        // pixels up to a bounded render area. Contact ink is always screen-resolution.
        float physicalW = bounds.width * Mathf.Abs(viewport.lossyScale.x);
        float physicalH = bounds.height * Mathf.Abs(viewport.lossyScale.y);
        float maxEdge = Mathf.Min(MaximumTextureEdge, SystemInfo.maxTextureSize);
        float scale = Mathf.Min(1f, Mathf.Min(maxEdge / Mathf.Max(1f, Mathf.Max(physicalW, physicalH)),
            Mathf.Sqrt(MaximumTerrainPixels / Mathf.Max(1f, physicalW * physicalH))));
        int renderWidth = Mathf.Max(1, Mathf.RoundToInt(physicalW * scale));
        int renderHeight = Mathf.Max(1, Mathf.RoundToInt(physicalH * scale));
        if (texture == null || texture.width != renderWidth || texture.height != renderHeight)
        {
            if (texture != null) { texture.Release(); Object.Destroy(texture); }
            texture = ReliefTarget("NOAvionics.IntelligenceTerrain", renderWidth, renderHeight);
            camera.targetTexture = texture;
            view.texture = texture;
            renderDirty = true;
        }
        else if (!texture.IsCreated()) renderDirty = true;
        camera.aspect = aspect;
        if (Mathf.Abs(aspect - lastCameraAspect) > .001f) renderDirty = true;

        rig.HalfX = ModelSpanX * .5f;
        rig.HalfZ = ModelSpanZ * .5f;
        rig.Top = highestModelPoint;
        rig.Aspect = aspect;
        ReliefNavigator.Tick(rig);
        PlaceCamera();

        bool changed = camera.transform.localPosition != lastCameraPosition ||
            camera.transform.localRotation != lastCameraRotation ||
            camera.orthographicSize != lastCameraSize || camera.aspect != lastCameraAspect;
        return changed;
    }

    internal static void Restore(bool park = false)
    {
        if (view != null)
        {
            view.enabled = false;
            if (park) AvBind.Active(view, false);
        }
        drawingFrame = -1;
        cursorSampleValid = false;
        MfdMapOrbitControls.Restore();

        if (owner != null)
        {
            foreach (KeyValuePair<MapIcon, IconFix> entry in iconFixes)
            {
                if (entry.Key == null || entry.Key.iconImage == null) continue;
                Transform symbol = entry.Key.iconImage.transform;
                IconFix fix = entry.Value;
                symbol.localPosition = new Vector3(fix.X * owner.mapDisplayFactor,
                    fix.Z * owner.mapDisplayFactor, fix.Depth);
                symbol.localScale = fix.NativeScale;
                if (entry.Key is UnitMapIcon unit && headings.TryGetValue(unit, out HeadingMark heading))
                    symbol.eulerAngles = new Vector3(0f, 0f, heading.Native);
            }
            foreach (KeyValuePair<Transform, Vector3> entry in markerFixes)
                if (entry.Key != null)
                    entry.Key.localPosition = new Vector3(entry.Value.x * owner.mapDisplayFactor,
                        entry.Value.y * owner.mapDisplayFactor, entry.Value.z);
            CameraStateManager main = SceneSingleton<CameraStateManager>.i;
            if (owner.viewIndicator != null && owner.mapImage != null && main != null)
                owner.viewIndicator.transform.eulerAngles = new Vector3(0f, 0f,
                    owner.mapImage.transform.eulerAngles.z - main.transform.eulerAngles.y);
        }
        SatelliteOverlay.Hide(park);
        symbolKinds.Clear();
        foreach (MapIcon icon in iconFixes.Keys)
            if (icon is UnitMapIcon unit) MapSymbology.Apply(unit, false);
        selectedSet.Clear();
        fastParent = null;
        headings.Clear();
        iconFixes.Clear();
        staleIconFixes.Clear();
        markerFixes.Clear();
        staleMarkers.Clear();
        foreach (KeyValuePair<GameObject, bool> entry in nativeGrid)
            if (entry.Key != null)
            {
                bool label = entry.Key == nativeMajor || entry.Key == nativeMinor;
                bool visible = !label || (DynamicMap.mapMaximized && owner != null && owner.gridLabels != null && owner.gridLabels.LabelEnabled);
                entry.Key.SetActive(visible && entry.Value);
            }
        nativeGrid.Clear();
        nativeGridRoot = null; nativeMajor = nativeMinor = null; nativeGridChildren = -1;
        SuppressReadout(ref nativeGridTip, ref gridTipAlpha, null);
        SuppressReadout(ref nativeGridAircraft, ref gridAircraftAlpha, null);
        if (controlImage != null)
            controlImage.enabled = controlWasEnabled &&
                (CommandSettings.Current?.FrontlinesOverlay?.Value ?? false);
        controlImage = null;
        if (nativeImage != null)
        {
            Color color = nativeImage.color;
            color.a = CommandSettings.Current?.MapTerrainOpacity?.Value ?? 1f;
            nativeImage.color = color;
            nativeImage.enabled = CommandSettings.Current?.MapTerrainImage?.Value ?? true;
        }
        nativeImage = null;
        if (!park)
        {
            if (view != null) Object.Destroy(view.gameObject);
            view = null;
        }
        renderDirty = true;
        nextMovingRender = 0f;
        lastControlBakeRevision = -1;
        cameraWasMoving = false;
        nextIconRefresh = 0f;
        ReliefNavigator.Release();
        lastCameraPosition = Vector3.zero;
        lastCameraRotation = Quaternion.identity;
        lastCameraSize = lastCameraAspect = 0f;
        lastImageTransform = lastViewportTransform = default;
        lastCamIndicatorValid = false;
        lastCamIndicatorMarker = null;

        if (sceneRoot != null) sceneRoot.SetActive(false);
        if (texture != null) texture.Release();
        flatHostSynced = false;
        BindFlatHosts();
    }

    internal static void Release()
    {
        Restore();
        WaitForBakes();
        if (sceneRoot != null) Object.Destroy(sceneRoot);
        sceneRoot = null;
        foreach (Mesh mesh in meshes) if (mesh != null) Object.Destroy(mesh);
        meshes.Clear();
        colliders.Clear();
        controlRenderers.Clear();
        if (groundMaterial != null) Object.Destroy(groundMaterial);
        if (controlMaterial != null) Object.Destroy(controlMaterial);
        if (seaControlMaterial != null) Object.Destroy(seaControlMaterial);
        if (waterMaterial != null) Object.Destroy(waterMaterial);
        groundMaterial = controlMaterial = seaControlMaterial = waterMaterial = null;
        fieldVisible = false;
        if (texture != null) { texture.Release(); Object.Destroy(texture); }
        texture = null;
        renderRequest.destination = null;
        camera = null;
        drawingFrame = -1;
        drawOrder.Clear();
        drawQueue.Clear();
        drawDepth.Clear();
        drawPasses.Clear();
        sceneRenderers.Clear();
        sceneRenderersDirty = true;
        if (drawCommands != null)
        {
            drawCommands.Dispose();
            drawCommands = null;
        }
    }

    internal static void Reset()
    {
        Release();
        CommandOverlayState.AppearanceChanged -= InvalidatePrefCache;
        prefHooked = false;
        mapImageSource = null;
        mapImageComponent = null;
        mapImageRect = null;
        canvasSource = null;
        canvasOfSource = null;
        anchoredWaypoint = null;
        waypointAnchor = default;
        flatHostSynced = false;
        lastFlatMap = null;
        lastFlatVectorHost = null;
        lastFlatViewportHost = null;
        lastFlatMaximized = false;
        nextPrefPoll = 0f;
        owner = null;
        source = null;
        sprite = null;
        mapAssetName = null;
        heights = null;
        land = null;
        seaLevel = SeaLevel;
        dryLand = null;
        heightField = null;
        highestModelPoint = 0f;
        peakMeters = 0f;
        shore = null;
        if (styleTexture != null) Object.Destroy(styleTexture);
        styleTexture = null;
        styleTried = false;
        ready = false;
        unavailable = false;
        objectiveText.Clear();
        rig.Reset();
        SatelliteOverlay.ResetViews();
        ReliefNavigator.Reset();
        CommandOverlayState.MapProjection.ClearHosts();
        viewRevision = 0;
        poseExact = false;
    }

    private static void HideNativeGrid()
    {
        if (owner == null || owner.gridLabels == null) return;
        Transform labels = owner.gridLabels.transform;
        int count = labels.childCount;
        if (labels == nativeGridRoot && count == nativeGridChildren &&
            (nativeMajor == null || !nativeMajor.activeSelf) && (nativeMinor == null || !nativeMinor.activeSelf)) return;
        nativeGridRoot = labels;
        nativeGridChildren = count;
        for (int i = 0; i < count; i++)
        {
            GameObject child = labels.GetChild(i).gameObject;
            if (!nativeGrid.ContainsKey(child))
            {
                string name = child.name;
                if (name == "MajorParent") nativeMajor = child;
                else if (name == "MinorParent") nativeMinor = child;
                else if (!name.StartsWith("mapGrid_", StringComparison.Ordinal)) continue;
                nativeGrid.Add(child, child.activeSelf);
            }
            if (child.activeSelf) child.SetActive(false);
        }
    }

    internal static bool UseChartGrid(GridLabels grid, Text tip, Text aircraft)
    {
        if (!DynamicMap.mapMaximized || !IsDrawing || owner == null || grid != owner.gridLabels) return false;
        // Coordinate queries remain available for picking without laying out hidden grid text.
        SuppressReadout(ref nativeGridTip, ref gridTipAlpha, tip);
        SuppressReadout(ref nativeGridAircraft, ref gridAircraftAlpha, aircraft);
        return true;
    }

    private static void SuppressReadout(ref Text cached, ref float previousAlpha, Text next)
    {
        if (ReferenceEquals(cached, next)) return;
        if (cached != null) cached.canvasRenderer.SetAlpha(previousAlpha);
        cached = next;
        if (next == null) return;
        previousAlpha = next.canvasRenderer.GetAlpha();
        next.canvasRenderer.SetAlpha(0f);
    }

    private static void CaptureFieldLayers()
    {
        if (owner == null || owner.mapImage == null) return;
        if (controlImage == null)
        {
            Transform child = owner.mapImage.transform.Find("ComSectorGridOverlay");
            if (child != null)
            {
                controlImage = child.GetComponent<RawImage>();
                if (controlImage != null) controlWasEnabled = controlImage.enabled;
            }
        }
        bool controlOn = owner.HQ != null && ComMapOverlay.Active != null && ComMapOverlay.Active.HasSatelliteField && controlImage != null && controlImage.texture != null &&
            controlImage.gameObject.activeInHierarchy && SatelliteOverlay.Mode == SatelliteMode.Tactical;
        if (fieldVisible != controlOn)
        {
            fieldVisible = controlOn;
            if (fieldInGround) groundMaterial.SetFloat(ControlOnId, controlOn ? 1f : 0f);
            else foreach (MeshRenderer renderer in controlRenderers) renderer.enabled = controlOn;
            renderDirty = true;
        }
        if (controlOn)
        {
            if (fieldInGround && groundMaterial.GetTexture(ControlTexId) != controlImage.texture)
            {
                groundMaterial.SetTexture(ControlTexId, controlImage.texture);
                renderDirty = true;
            }
            else if (!fieldInGround && controlMaterial.mainTexture != controlImage.texture)
            {
                controlMaterial.mainTexture = controlImage.texture;
                seaControlMaterial.mainTexture = controlImage.texture;
                renderDirty = true;
            }
            int bakeRevision = ComMapOverlay.ControlBakeRevision;
            if (bakeRevision != lastControlBakeRevision)
            {
                lastControlBakeRevision = bakeRevision;
                renderDirty = true;
            }
        }
        if (controlImage != null && controlImage.enabled) controlImage.enabled = false;
    }
}
