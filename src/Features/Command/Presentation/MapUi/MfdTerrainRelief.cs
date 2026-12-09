using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Core.Effects;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static partial class MfdTerrainRelief
{
    private const string HeightResource = "BoscaliSummer.Command.terrain2_map.bmap";
    private const string StyleResource = "BoscaliSummer.Command.terrain2_intel.png";
    private const string SupportedMap = "terrain2_map";
    private const string NavalHeightResource = "BoscaliSummer.Command.terrain_naval_map.bmap";
    private const string NavalStyleResource = "BoscaliSummer.Command.terrain_naval_intel.png";
    private const string NavalMap = "terrain_naval_map";
    private const string OwnPrefix = "BoscaliSummer.Command.";

    private static bool OwnMap(string name) => name != null && name.StartsWith("bs_", StringComparison.Ordinal) &&
        name.EndsWith("_map", StringComparison.Ordinal) &&
        AssetStore.Has(OwnPrefix + name + ".bmap");

    private static bool ownSeaStyle;
    private const float OwnSeaLandShare = .15f;
    private static bool SeaStyle => mapAssetName == NavalMap || ownSeaStyle;
    private const int Samples = 513;
    private const int TileCells = 128;
    private const int TerrainLayer = 31;
    private const int TextureSize = 1536;
    private const float SeaLevel = -200f;
    private const float CutOutRimRise = 5f;
    private const float ModelWidth = 900f;
    private const float VerticalScale = 2.6f;
    private const float MaximumAirLift = 120f;

    private const float MovingRenderInterval = 0f, FollowRenderInterval = 1f / 60f;
    private const float SlowMovingRenderInterval = 1f / 30f;
    private const float SlowFrame = .022f;
    private const int MaximumStems = 64;
    private const int MaximumIcons = 2048;

    private const float CameraRadius = 1122f;
    private const float SeaSurfaceLift = .012f;

    private const float SurfaceClearance = .035f;
    private const float SeaSurfaceAlpha = .30f;
    private const float LandFieldGain = 1.85f;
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
    private static readonly HashSet<GameObject> otherLabels = new HashSet<GameObject>();
    private sealed class StemMark { internal Image Line, Foot; }
    private static readonly Dictionary<MapIcon, StemMark> stems = new Dictionary<MapIcon, StemMark>();
    private sealed class AirbaseMark { internal Image Image; }
    private static readonly Dictionary<AirbaseMapIcon, AirbaseMark> airbaseMarks =
        new Dictionary<AirbaseMapIcon, AirbaseMark>(64);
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
        internal bool Stem;
        internal int LookEpoch = -1;
    }

    private static GameObject mapImageSource;
    private static Image mapImageComponent;
    private static RectTransform mapImageRect;
    private static RectTransform canvasSource;
    private static Canvas canvasOfSource;
    private static readonly Dictionary<TargetMarker, Canvas> markerCanvases =
        new Dictionary<TargetMarker, Canvas>(16);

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
    private static readonly List<TargetMarker> staleSelectedMarkers = new List<TargetMarker>(16);
    private static readonly HashSet<MapIcon> selectedSet = new HashSet<MapIcon>();
    private static int selectedSeen = -1;

    private static Matrix4x4 modelToUi, modelToImage, modelToParent, parentToWorld;
    private static Transform fastParent;

    private static Vector4 modelDepth;
    private static bool poseExact;
    private static bool cursorSampleValid;
    private static Vector2 cursorSampleViewport;
    private static GlobalPosition cursorSamplePosition;
    private static bool cursorSampleHit;
    private sealed class MarkerLabels
    {
        internal TMP_Text[] Text;
        internal bool[] InitiallyEnabled;
    }
    private static readonly Dictionary<TargetMarker, MarkerLabels> markerLabels =
        new Dictionary<TargetMarker, MarkerLabels>(256);
    private static readonly List<Rect> labelSpaces = new List<Rect>(16);
    private static int labelFrame = -1;
    private static Material groundMaterial;
    private static Material controlMaterial;
    private static Material seaControlMaterial;
    private static Material gridMaterial;
    private static readonly Color32 MinorGrid = new Color32(88, 125, 132, 28);
    private static readonly Color32 MajorGrid = new Color32(112, 150, 158, 78);
    // The relief runs on past the edge under a veil; a crisp, light line marks where the data ends (2026-12-07).
    private static readonly Color32 BorderGrid = new Color32(132, 176, 184, 145);
    private static Material waterMaterial;
    private static Material veilMaterial;
    private static Texture2D styleTexture;
    private static Camera camera;
    private static RenderTexture texture;
    private static RawImage view;
    // Minis have their own overlay, so a unit moving redraws a few thousand triangles, not the 1.5M-triangle relief.
    private static RenderTexture minisTexture;
    private static RawImage minisView;
    private static AircraftTrailGraphic aircraftTrails;
    private static float nextTrailSample;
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

    private static bool Requested => DynamicMap.mapMaximized && MfdRailPatch.IsApplied &&
        CommandSettings.Current?.MapRelief3D?.Value == true &&
        CommandSettings.Current?.MapTerrainImage?.Value == true;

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
    internal static float PeakElevationMeters => peakMeters;

    private static string cachedMapLabelName;
    private static string cachedMapLabel = "THEATER";

    internal static string ActiveMapLabel
    {
        get
        {
            if (string.IsNullOrEmpty(mapAssetName)) return "THEATER";
            if (ReferenceEquals(cachedMapLabelName, mapAssetName)) return cachedMapLabel;
            cachedMapLabelName = mapAssetName;
            if (string.Equals(mapAssetName, SupportedMap, StringComparison.OrdinalIgnoreCase))
                cachedMapLabel = "HEARTLAND";
            else if (string.Equals(mapAssetName, NavalMap, StringComparison.OrdinalIgnoreCase))
                cachedMapLabel = "ARCHIPELAGO";
            else
            {
                string cleaned = mapAssetName;
                if (cleaned.StartsWith("bs_", StringComparison.OrdinalIgnoreCase))
                    cleaned = cleaned.Substring(3);
                if (cleaned.EndsWith("_map", StringComparison.OrdinalIgnoreCase))
                    cleaned = cleaned.Substring(0, cleaned.Length - 4);
                cleaned = cleaned.Replace('_', ' ').Replace('-', ' ').Trim().ToUpperInvariant();
                cachedMapLabel = cleaned.Length > 0 ? cleaned : "THEATER";
            }
            return cachedMapLabel;
        }
    }

    internal static bool TryMapSpanMeters(out float sizeX, out float sizeZ)
    {
        if (!ready || source == null || source.MapSize.x <= 0f || source.MapSize.y <= 0f)
        {
            sizeX = sizeZ = 0f;
            return false;
        }
        sizeX = source.MapSize.x;
        sizeZ = source.MapSize.y;
        return true;
    }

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
        if ((ready || unavailable) && (!ReferenceEquals(owner, map) || !ReferenceEquals(sprite, shown))) Reset();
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
        if (!Requested)
        {
            bool on = CommandSettings.Current?.MapRelief3D?.Value == true &&
                CommandSettings.Current?.MapTerrainImage?.Value == true;
            if (!on && sceneRoot != null) Release();
            else if (on && ((view != null && view.gameObject.activeSelf) || nativeImage != null)) Restore(park: true);
            else if (!on && (view != null || nativeImage != null)) Restore(park: false);
            return;
        }

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || map.mapImage == null) return;
        Image image = MapImageComponent(map.mapImage);
        if (image == null || image.sprite == null)
        {
            Restore();
            return;
        }
        DropIfMapChanged(map, image.sprite);
        owner = map;
        sprite = image.sprite;
        if (unavailable) return;

        if (!ready && !LoadHeightfield()) return;
        bool opening = sceneRoot == null || !sceneRoot.activeSelf;

        if ((sceneRoot == null || tilesBuilt < BuildSteps || pendingBakes.Count > 0) && !BuildScene()) return;
        AvBind.Active(sceneRoot, true);
        if (view == null || minisView == null || view.transform.parent != map.mapBackground.transform)
        {
            if (view != null) Object.Destroy(view.gameObject);
            if (minisView != null) Object.Destroy(minisView.gameObject);
            view = RawLayer("NOAvionics.IntelligenceTerrain", map.mapBackground.transform, texture);
            minisView = RawLayer("NOAvionics.MapMinisLayer", map.mapBackground.transform, minisTexture);
            view.transform.SetAsFirstSibling();
            minisView.transform.SetSiblingIndex(1);
        }
        else
        {
            AvBind.Active(view, true);
            AvBind.Active(minisView, true);
            view.enabled = true;
            if (view.texture != texture) view.texture = texture;
            if (minisView.texture != minisTexture) minisView.texture = minisTexture;
        }
        if (aircraftTrails == null || aircraftTrails.transform.parent != map.mapBackground.transform)
        {
            if (aircraftTrails != null) Object.Destroy(aircraftTrails.gameObject);
            var overlay = new GameObject("NOAvionics.ObservedAircraftTrails",
                typeof(RectTransform), typeof(CanvasRenderer), typeof(AircraftTrailGraphic));
            overlay.transform.SetParent(map.mapBackground.transform, false);
            aircraftTrails = overlay.GetComponent<AircraftTrailGraphic>();
            AvLay.Fill(aircraftTrails.rectTransform);
            AvLay.Nest(aircraftTrails.rectTransform, false);
            nextTrailSample = 0f;
        }
        else
        {
            AvBind.Active(aircraftTrails, true);
        }

        nativeImage = image;
        if (image.color.a != 0f)
        {
            Color imageColor = image.color;
            imageColor.a = 0f;
            image.color = imageColor;
        }
        image.enabled = true;
        drawingFrame = -1;
        Color reliefTint = Color.white.WithAlpha(Mathf.Clamp01(CommandSettings.Current.MapTerrainOpacity.Value));
        AvBind.Color(view, reliefTint);
        AvBind.Color(minisView, reliefTint);
        if (view.transform.GetSiblingIndex() != 0) view.transform.SetAsFirstSibling();
        if (minisView.transform.GetSiblingIndex() != 1) minisView.transform.SetSiblingIndex(1);

        selectedSet.Clear();
        for (int i = 0; i < map.selectedIcons.Count && i < MaximumIcons; i++)
            if (map.selectedIcons[i] != null) selectedSet.Add(map.selectedIcons[i]);
        bool selectionChanged = map.selectedIcons.Count != selectedSeen;
        selectedSeen = map.selectedIcons.Count;
        if (selectionChanged) RedrawMinis();

        if (opening) renderDirty = true;
        bool cameraMoved = UpdateViewportCamera(map);
        HideNativeGrid();
        CaptureFieldLayers();
        // Only the camera fallback still bakes the minis into the terrain; the direct path redraws just their overlay.
        bool minisChanged = UpdateMinis();
        if (minisChanged && directBroken) renderDirty = true;
        bool minisOn = minisShown && !directBroken;
        if (minisView.enabled != minisOn) minisView.enabled = minisOn;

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
                Unavailable("Render pipeline cannot render the terrain; using the native map.");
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
            if (minisChanged) DrawMinis();
        }
        Matrix4x4 imageTransform = map.mapImage.transform.localToWorldMatrix;
        Matrix4x4 viewportTransform = map.mapBackground.transform.localToWorldMatrix;
        bool hierarchyMoved = imageTransform != lastImageTransform || viewportTransform != lastViewportTransform;
        if (hierarchyMoved) viewRevision++;

        poseExact = BuildProjection();

        if (opening && map.mapIcons != null)
            foreach (MapIcon icon in map.mapIcons) ProjectIcon(icon, map.mapDisplayFactor);
        // Vanilla re-places every icon within five frames and every objective marker each second, so a still view only
        // needs the sweep that drops destroyed icons' stems; the full pass (about a millisecond) waits for the view to move.
        bool viewChanged = renderNow || hierarchyMoved || selectionChanged;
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
            nextIconRefresh = Time.unscaledTime + .2f;
        }
        lastImageTransform = imageTransform;
        lastViewportTransform = viewportTransform;
        ProjectCameraIndicator();
        ProjectWaypoints(map);
        RefreshSelectedMarkers();
        UpdateAircraftTrails();
        MfdMapOrbitControls.Tick(map);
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

    private static void DrawMinis()
    {
        RenderTexture before = RenderTexture.active;
        try
        {
            if (minisTexture == null || camera == null || (!minisTexture.IsCreated() && !minisTexture.Create())) return;
            DrawDirect(terrain: false);
        }
        catch (Exception error)
        {
            directBroken = true;
            renderDirty = true;
            Plugin.Logger.LogWarning("[MAP] Direct minis draw failed, rendering through the camera: " + error.Message);
        }
        finally { RenderTexture.active = before; }
    }

    private static bool RenderTerrain()
    {
        if (texture == null || minisTexture == null || camera == null) return false;
        SetHaze();
        if (!directBroken)
        {
            RenderTexture before = RenderTexture.active;
            try
            {
                if (!texture.IsCreated() && !texture.Create()) return false;
                if (!minisTexture.IsCreated() && !minisTexture.Create()) return false;
                DrawDirect(terrain: true);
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
    private static Renderer cachedMinisRenderer;
    private static readonly List<float> drawDepth = new List<float>(64);
    private static readonly List<int> drawQueue = new List<int>(64);
    private static readonly Plane[] drawPlanes = new Plane[6];
    private static readonly Dictionary<Material, int> drawPasses = new Dictionary<Material, int>(8);
    private static CommandBuffer drawCommands;
    private static bool directBroken;

    internal static bool DirectDrawOff
    {
        get => directBroken;
        set { directBroken = value; renderDirty = true; }
    }

    private static void DrawDirect(bool terrain)
    {
        drawCommands ??= new CommandBuffer { name = "NOAvionics.ReliefDraw" };
        CommandBuffer commands = drawCommands;
        commands.Clear();
        for (int i = 0; i < FogKeywords.Length; i++)
        {
            fogWasOn[i] = Shader.IsKeywordEnabled(FogKeywords[i]);
            if (fogWasOn[i]) commands.DisableShaderKeyword(FogKeywords[i]);
        }
        Renderer minis = MapMinis.Renderer;
        if (terrain) AppendTerrain(commands, minis);

        commands.SetRenderTarget(minisTexture);
        commands.ClearRenderTarget(true, true, Color.clear);
        if (minis != null && !MapMinis.Empty)
        {
            commands.SetViewProjectionMatrices(camera.worldToCameraMatrix, camera.projectionMatrix);
            commands.DrawRenderer(minis, minis.sharedMaterial, 0, PassOf(minis.sharedMaterial));
        }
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

    private static void AppendTerrain(CommandBuffer commands, Renderer minis)
    {
        if (sceneRenderersDirty || !ReferenceEquals(minis, cachedMinisRenderer))
        {
            sceneRoot.GetComponentsInChildren(false, sceneRenderers);
            cachedMinisRenderer = minis;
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
            if (renderer == null || !renderer.enabled || renderer.gameObject.layer != TerrainLayer || ReferenceEquals(renderer, minis)) continue;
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

        Color clear = QualitySettings.activeColorSpace == ColorSpace.Linear ? camera.backgroundColor.linear : camera.backgroundColor;
        commands.ClearRenderTarget(true, true, clear);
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
        int widthLimit = aspect > 1.6f ? 2048 : TextureSize;
        int displayWidth = Mathf.CeilToInt(bounds.width *
            Mathf.Max(.01f, Mathf.Abs(viewport.lossyScale.x)) / 64f) * 64;
        int renderWidth = Mathf.Clamp(displayWidth, 768, widthLimit);
        int renderHeight = Mathf.RoundToInt(renderWidth / aspect);
        if (renderHeight > 2048)
        {
            renderHeight = 2048;
            renderWidth = Mathf.RoundToInt(renderHeight * aspect);
        }
        else if (renderHeight < 640)
        {
            renderWidth = Mathf.Min(widthLimit, Mathf.RoundToInt(640f * aspect));
            renderHeight = Mathf.RoundToInt(renderWidth / aspect);
        }
        if (texture == null || minisTexture == null || texture.width != renderWidth || texture.height != renderHeight)
        {
            if (texture != null) { texture.Release(); Object.Destroy(texture); }
            if (minisTexture != null) { minisTexture.Release(); Object.Destroy(minisTexture); }
            texture = ReliefTarget("NOAvionics.IntelligenceTerrain", renderWidth, renderHeight);
            minisTexture = ReliefTarget("NOAvionics.MapMinis", renderWidth, renderHeight);
            camera.targetTexture = texture;
            view.texture = texture;
            minisView.texture = minisTexture;
            renderDirty = true;
        }
        else if (!texture.IsCreated() || !minisTexture.IsCreated()) renderDirty = true;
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
        if (minisView != null)
        {
            minisView.enabled = false;
            if (park) AvBind.Active(minisView, false);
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
        foreach (KeyValuePair<TargetMarker, MarkerLabels> entry in markerLabels)
            for (int i = 0; i < entry.Value.Text.Length; i++)
                if (entry.Value.Text[i] != null)
                    entry.Value.Text[i].enabled = entry.Value.InitiallyEnabled[i];
        markerLabels.Clear();
        labelSpaces.Clear();
        labelFrame = -1;
        RestoreGlyphs();
        miniKinds.Clear();
        foreach (MapIcon icon in iconFixes.Keys)
            if (icon is UnitMapIcon unit) MapSymbology.Apply(unit, false);
        selectedSet.Clear();
        selectedSeen = -1;
        fastParent = null;
        headings.Clear();
        iconFixes.Clear();
        staleIconFixes.Clear();
        markerFixes.Clear();
        staleMarkers.Clear();
        staleSelectedMarkers.Clear();
        if (park)
        {
            foreach (StemMark mark in stems.Values)
            {
                AvBind.Active(mark.Line, false);
                AvBind.Active(mark.Foot, false);
            }
            foreach (KeyValuePair<AirbaseMapIcon, AirbaseMark> entry in airbaseMarks)
                AvBind.Active(entry.Value.Image, false);
        }
        else
        {
            foreach (StemMark mark in stems.Values)
            {
                if (mark.Line != null) Object.Destroy(mark.Line.gameObject);
                if (mark.Foot != null) Object.Destroy(mark.Foot.gameObject);
            }
            stems.Clear();
            foreach (KeyValuePair<AirbaseMapIcon, AirbaseMark> entry in airbaseMarks)
            {
                if (entry.Value.Image != null) Object.Destroy(entry.Value.Image.gameObject);
            }
            airbaseMarks.Clear();
        }
        foreach (KeyValuePair<GameObject, bool> entry in nativeGrid)
            if (entry.Key != null) entry.Key.SetActive(entry.Value);
        nativeGrid.Clear();
        otherLabels.Clear();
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
        if (park)
        {
            AvBind.Active(aircraftTrails, false);
        }
        else
        {
            if (view != null) Object.Destroy(view.gameObject);
            view = null;
            if (minisView != null) Object.Destroy(minisView.gameObject);
            minisView = null;
            if (aircraftTrails != null) Object.Destroy(aircraftTrails.gameObject);
            aircraftTrails = null;
        }
        nextTrailSample = 0f;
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

        if (sceneRoot != null) sceneRoot.SetActive(false);
        if (texture != null) texture.Release();
        if (minisTexture != null) minisTexture.Release();
    }

    internal static void Release()
    {
        Restore();
        WaitForBakes();
        if (sceneRoot != null) Object.Destroy(sceneRoot);
        sceneRoot = null;
        foreach (Mesh mesh in meshes) if (mesh != null) Object.Destroy(mesh);
        meshes.Clear();
        pyramid = null;
        ringSea = null;
        borderDry = null;
        colliders.Clear();
        controlRenderers.Clear();
        if (groundMaterial != null) Object.Destroy(groundMaterial);
        if (controlMaterial != null) Object.Destroy(controlMaterial);
        if (seaControlMaterial != null) Object.Destroy(seaControlMaterial);
        if (gridMaterial != null) Object.Destroy(gridMaterial);
        if (waterMaterial != null) Object.Destroy(waterMaterial);
        if (veilMaterial != null) Object.Destroy(veilMaterial);
        groundMaterial = controlMaterial = seaControlMaterial = gridMaterial = waterMaterial = veilMaterial = null;
        if (texture != null) { texture.Release(); Object.Destroy(texture); }
        if (minisTexture != null) { minisTexture.Release(); Object.Destroy(minisTexture); }
        texture = minisTexture = null;
        renderRequest.destination = null;
        camera = null;
        drawingFrame = -1;
        drawOrder.Clear();
        drawQueue.Clear();
        drawDepth.Clear();
        drawPasses.Clear();
        sceneRenderers.Clear();
        sceneRenderersDirty = true;
        cachedMinisRenderer = null;
        drawCommands?.Clear();
    }

    internal static void Reset()
    {
        Release();
        markerCanvases.Clear();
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
        rig.Reset();
        ReliefNavigator.Reset();
        viewRevision = 0;
        poseExact = false;
    }

    private static void HideNativeGrid()
    {
        if (owner == null || owner.gridLabels == null) return;
        Transform labels = owner.gridLabels.transform;
        for (int i = 0; i < labels.childCount; i++)
        {
            GameObject child = labels.GetChild(i).gameObject;
            if (!nativeGrid.ContainsKey(child))
            {
                if (otherLabels.Contains(child)) continue;
                if (!child.name.StartsWith("mapGrid_", StringComparison.Ordinal) &&
                    child.name != "MajorParent" && child.name != "MinorParent")
                {
                    otherLabels.Add(child);
                    continue;
                }
                nativeGrid.Add(child, child.activeSelf);
            }
            if (child.activeSelf) child.SetActive(false);
        }
    }

    internal static void RehideNativeGrid()
    {
        if (IsDrawing) HideNativeGrid();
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
        bool controlOn = controlImage != null && controlImage.texture != null &&
            controlImage.gameObject.activeInHierarchy && CommandSettings.Current?.FrontlinesOverlay.Value == true;
        foreach (MeshRenderer renderer in controlRenderers)
            if (renderer.enabled != controlOn) { renderer.enabled = controlOn; renderDirty = true; }
        if (controlOn)
        {
            if (controlMaterial.mainTexture != controlImage.texture)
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
