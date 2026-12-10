using System.Collections.Generic;
using BepInEx.Logging;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Multiplayer.Domain;
using BoscaliSummer.Features.Multiplayer.Runtime;

namespace BoscaliSummer.Features.Multiplayer.Presentation;

[DefaultExecutionOrder(101)]
internal sealed class CommsMapLayer : MonoBehaviour, ISceneService
{
    private const int MaxTags = 48;
    private const float TagRefreshSeconds = 0.25f;

    private CommsSettings settings;
    private CommsService manager;
    private ManualLogSource logger;

    private DynamicMap map;
    private GameObject root;
    private Canvas parentCanvas;
    private MapOverlayHost pulseHost;
    private CommsInkGraphic ink;
    private CommsPulseGraphic pulse;
    private readonly List<CommsMapTag> tags = new List<CommsMapTag>(MaxTags);
    private readonly List<Rect> glyphBounds = new List<Rect>(CommsBoard.MaxPerAudience);
    private readonly Rect[] captionBounds = new Rect[MaxTags];
    private int usedTags;

    private const float PulseRefreshSeconds = 1f / 15f;

    private int lastRevision = -1;
    private int lastBoardRevision = -1;
    private float lastZoom = -1f;
    private float nextTags;
    private float nextPulse;
    private bool lastProjectionActive;
    private int lastProjectionRevision;
    private bool lastZoned;
    private float lastZoneX, lastZoneZ;
    private bool lastHasMeasure;
    private float lastMeasureAX, lastMeasureAZ, lastMeasureBX, lastMeasureBZ;
    private bool lastPreviewActive;
    private Vector2 lastPan;
    private Vector2 lastViewportSize;
    private bool tagsDirty = true;
    private bool wasOpen;

    public void Configure(CommsSettings config, CommsService owner, ManualLogSource log)
    {
        settings = config;
        manager = owner;
        logger = log;
    }

    public void ResetForScene()
    {
        pulseHost?.Destroy();
        pulseHost = null;
        if (root != null) Destroy(root);
        root = null;
        parentCanvas = null;
        ink = null;
        pulse = null;
        map = null;
        tags.Clear();
        glyphBounds.Clear();
        usedTags = 0;
        lastRevision = lastBoardRevision = -1;
        lastZoom = -1f;
        nextTags = 0f;
        nextPulse = 0f;
        lastProjectionActive = false;
        lastProjectionRevision = 0;
        lastZoned = false;
        lastHasMeasure = false;
        lastMeasureAX = lastMeasureAZ = lastMeasureBX = lastMeasureBZ = 0f;
        lastPreviewActive = false;
        lastPan = Vector2.zero;
        lastViewportSize = Vector2.zero;
        tagsDirty = true;
        wasOpen = false;
    }

    private void OnDestroy() => ResetForScene();

    internal static bool TryLandingZone(out float x, out float z)
    {
        x = z = 0f;
        if (!LandingZoneState.TryGetLocal(out GlobalPosition at)) return false;
        x = at.x;
        z = at.z;
        return true;
    }

    private void LateUpdate()
    {
        if (settings == null || manager == null) return;
        bool wanted = settings.Enabled.Value && settings.ShowOnMap.Value &&
            MissionProfile.AllowsModule("comms") && !Application.isBatchMode;
        if (!wanted)
        {
            if (root != null && root.activeSelf) root.SetActive(false);
            return;
        }

        if (root == null && !TryBuild()) return;
        bool open = DynamicMap.mapMaximized && map != null && map.mapImage != null;
        if (root.activeSelf != open) root.SetActive(open);
        if (!open)
        {
            wasOpen = false;
            return;
        }
        bool opened = !wasOpen;
        wasOpen = true;

        var mapRt = (RectTransform)map.mapImage.transform;
        float zoom = Mathf.Abs(mapRt.localScale.x);
        float factor = map.mapDisplayFactor;
        if (!(zoom > 1e-4f) || !(factor > 1e-6f)) return;
        bool zoomed = Mathf.Abs(zoom - lastZoom) > Mathf.Max(0.0005f, lastZoom * 0.01f);

        Vector2 pan = mapRt.anchoredPosition;
        RectTransform viewport = map.mapBackground != null ? map.mapBackground.rectTransform : mapRt.parent as RectTransform;
        Vector2 viewSize = viewport != null ? viewport.rect.size : Vector2.zero;
        bool panned = (pan - lastPan).sqrMagnitude > 0.25f || (viewSize - lastViewportSize).sqrMagnitude > 0.25f;

        bool projected = CommandOverlayState.MapProjection.IsActive;
        int projectionRevision = projected ? CommandOverlayState.MapProjection.Revision : 0;
        if (projected != lastProjectionActive || projectionRevision != lastProjectionRevision)
        {
            lastProjectionActive = projected;
            lastProjectionRevision = projectionRevision;
            zoomed = true;
        }

        bool zoned = TryLandingZone(out float zoneX, out float zoneZ);
        if (zoned != lastZoned || zoneX != lastZoneX || zoneZ != lastZoneZ)
        {
            lastZoned = zoned;
            lastZoneX = zoneX;
            lastZoneZ = zoneZ;
            zoomed = true;
        }

        bool hasMeasure = manager.HasMeasure;
        bool measureChanged = hasMeasure != lastHasMeasure ||
            (hasMeasure && (manager.MeasureAX != lastMeasureAX || manager.MeasureAZ != lastMeasureAZ ||
                            manager.MeasureBX != lastMeasureBX || manager.MeasureBZ != lastMeasureBZ));
        if (measureChanged)
        {
            lastHasMeasure = hasMeasure;
            lastMeasureAX = manager.MeasureAX;
            lastMeasureAZ = manager.MeasureAZ;
            lastMeasureBX = manager.MeasureBX;
            lastMeasureBZ = manager.MeasureBZ;
        }

        bool previewChanged = manager.PreviewActive != lastPreviewActive;
        lastPreviewActive = manager.PreviewActive;

        CommsClientState state = manager.State;
        float now = Time.unscaledTime;
        bool boardDirty = zoomed || state.Revision != lastRevision || state.Board.Revision != lastBoardRevision;
        if (boardDirty)
        {
            lastRevision = state.Revision;
            lastBoardRevision = state.Board.Revision;
            lastZoom = zoom;
            ink.SetVerticesDirty();
        }
        if (boardDirty || measureChanged || previewChanged)
        {
            pulse.SetVerticesDirty();
            pulse.Animating(now);
            nextPulse = now + PulseRefreshSeconds;
        }
        else if (now >= nextPulse && pulse.Animating(now))
        {
            nextPulse = now + PulseRefreshSeconds;
            pulse.SetVerticesDirty();
        }

        if (opened || boardDirty || panned || measureChanged)
        {
            lastPan = pan;
            lastViewportSize = viewSize;
            tagsDirty = true;
        }
        if (tagsDirty || (now >= nextTags && TagsAnimating(state, now)))
        {
            tagsDirty = false;
            nextTags = now + TagRefreshSeconds;
            LayoutTags(state, factor, zoom);
        }
    }

    private static bool TagsAnimating(CommsClientState state, float now)
    {
        IReadOnlyList<CommsItem> items = state.Board.Items;
        for (int i = 0; i < items.Count; i++)
        {
            CommsItem item = items[i];
            if (item.Kind != CommsItemKind.Ping || item.Expires <= now || state.IsMuted(item.Author)) continue;
            if (item.IsCall || item.Expires - now < 5f) return true;
        }
        return false;
    }

    private bool TryBuild()
    {
        map = SceneSingleton<DynamicMap>.i;
        if (map == null || map.mapImage == null) return false;

        root = new GameObject("BoscaliComms.MapLayer", typeof(RectTransform));
        var rect = (RectTransform)root.transform;
        rect.SetParent(map.mapImage.transform, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.localScale = Vector3.one;

        ink = Layer<CommsInkGraphic>(rect, "Ink");
        ink.Bind(manager, map);
        pulseHost = MapOverlayHost.Create(rect, "PulseHost", interactive: false);
        pulse = Layer<CommsPulseGraphic>(pulseHost.Root, "Pulse");
        pulse.Bind(manager, map);
        parentCanvas = root.GetComponentInParent<Canvas>();

        root.transform.SetAsLastSibling();
        root.SetActive(DynamicMap.mapMaximized);
        logger?.LogInfo("[COMMS] Tactical map layer initialized.");
        return true;
    }

    private static T Layer<T>(RectTransform parent, string name) where T : MaskableGraphic
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(T));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0.5f);
        T graphic = go.GetComponent<T>();
        graphic.raycastTarget = false;
        return graphic;
    }

    private void LayoutTags(CommsClientState state, float factor, float zoom)
    {
        usedTags = 0;
        float inverse = 1f / zoom;
        float now = Time.unscaledTime;
        ulong self = manager.LocalId;
        int side = manager.LocalFaction;

        if (TryLandingZone(out float zoneX, out float zoneZ))
            Tag(CommsProjection.At(zoneX, zoneZ, factor), inverse, "LANDING ZONE", CommsMesh.Tone(CommsTone.Friendly),
                new Vector2(0f, -22f), 11f, bold: true);

        IReadOnlyList<CommsItem> items = state.Board.Items;
        for (int i = items.Count - 1; i >= 0 && usedTags < MaxTags; i--)
        {
            CommsItem item = items[i];
            if (state.IsMuted(item.Author)) continue;
            Vector2 at = CommsProjection.At(item.X, item.Z, factor);
            bool enemy = item.Faction != side;
            if (item.Kind == CommsItemKind.Label)
            {
                Tag(at, inverse, item.Text, CommsMesh.Tone(CommsTone.Info), new Vector2(0f, 12f), 13f, bold: true);
            }
            else if (item.Kind == CommsItemKind.Ping && CommsCatalog.ValidPing(item.Style))
            {
                float fade = Mathf.Clamp01((item.Expires - now) / 5f);
                string who = item.Author == self ? MfdStrings.Comms.You : item.AuthorName;
                string code = item.IsCall && !string.IsNullOrEmpty(item.Text) ? item.Text : CommsCatalog.Pings[item.Style].Code;
                string text = code + " · " + who + (enemy ? " (OTHER SIDE)" : "");
                Color32 colour = enemy ? CommsMesh.Tone(CommsTone.Caution) : CommsMesh.Tone(CommsCatalog.Pings[item.Style].Tone);
                Tag(at, inverse, text, CommsMesh.Fade(colour, fade), new Vector2(0f, -22f), 11f, bold: false);
            }
        }

        if (manager.HasMeasure && usedTags < MaxTags)
        {
            float metres = Scalar.Distance2D(manager.MeasureBX, manager.MeasureBZ, manager.MeasureAX, manager.MeasureAZ);
            int bearing = CommsText.Bearing(manager.MeasureAX, manager.MeasureAZ, manager.MeasureBX, manager.MeasureBZ);
            Vector2 mid = CommsProjection.At((manager.MeasureAX + manager.MeasureBX) * 0.5f,
                (manager.MeasureAZ + manager.MeasureBZ) * 0.5f, factor);
            Tag(mid, inverse, CommsText.Distance(metres, VanillaHudStyle.Metric) + " · " + AvNum.Fixed(bearing, 0).PadLeft(3, '0') + "°",
                CommsMesh.Tone(CommsTone.Caution), new Vector2(0f, 14f), 13f, bold: true);
        }

        PlaceTags(state, factor);
        for (int i = usedTags; i < tags.Count; i++) tags[i].SetVisible(false);
    }

    private void PlaceTags(CommsClientState state, float factor)
    {
        if (parentCanvas == null) parentCanvas = root.GetComponentInParent<Canvas>();
        Canvas canvas = parentCanvas;
        Camera camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        RectTransform viewport = map.mapBackground != null ? map.mapBackground.rectTransform : map.mapImage.transform.parent as RectTransform;
        if (viewport == null) return;
        Rect screen = CommsMapTag.ScreenRect(viewport, camera);
        screen.xMin += 6f; screen.xMax -= 6f; screen.yMin += 6f; screen.yMax -= 6f;
        glyphBounds.Clear();
        foreach (CommsItem item in state.Board.Items)
        {
            if (item.Kind == CommsItemKind.Stroke || state.IsMuted(item.Author)) continue;
            Vector2 at = RectTransformUtility.WorldToScreenPoint(camera,
                root.transform.TransformPoint(CommsProjection.At(item.X, item.Z, factor)));
            if (screen.Contains(at)) glyphBounds.Add(new Rect(at.x - 14f, at.y - 14f, 28f, 28f));
        }
        for (int i = 0; i < usedTags; i++)
        {
            Vector2 at = tags[i].AnchorScreen(camera);
            if (screen.Contains(at)) glyphBounds.Add(new Rect(at.x - 14f, at.y - 14f, 28f, 28f));
        }
        int placed = 0;
        for (int i = 0; i < usedTags; i++)
        {
            CommsMapTag tag = tags[i];
            Rect initial = tag.ScreenBounds(camera);
            Vector2 half = initial.size * .5f;
            bool found = false;
            if (screen.Contains(tag.AnchorScreen(camera)) && initial.width <= screen.width && initial.height <= screen.height)
                for (int step = 0; step < MaxTags * 3; step++)
                {
                    int row = step / 3;
                    row = row == 0 ? 0 : (row + 1) / 2 * (row % 2 == 1 ? 1 : -1);
                    int column = step % 3 == 0 ? 0 : step % 3 == 1 ? 1 : -1;
                    Vector2 at = initial.center + new Vector2(column * (initial.width + 8f), row * (initial.height + 6f));
                    at.x = Mathf.Clamp(at.x, screen.xMin + half.x, screen.xMax - half.x);
                    at.y = Mathf.Clamp(at.y, screen.yMin + half.y, screen.yMax - half.y);
                    Rect box = new Rect(at - half, initial.size);
                    Rect padded = new Rect(box.x - 3f, box.y - 3f, box.width + 6f, box.height + 6f);
                    bool clear = true;
                    for (int n = 0; n < glyphBounds.Count && clear; n++) if (padded.Overlaps(glyphBounds[n])) clear = false;
                    for (int n = 0; n < placed && clear; n++) if (padded.Overlaps(captionBounds[n])) clear = false;
                    if (!clear) continue;
                    tag.Place(at, camera);
                    captionBounds[placed++] = box;
                    found = true;
                    break;
                }
            tag.SetVisible(found);
        }
    }

    private void Tag(Vector2 at, float inverse, string text, Color colour, Vector2 offset, float size, bool bold)
    {
        if (string.IsNullOrEmpty(text) || root == null) return;
        if (usedTags >= tags.Count) tags.Add(new CommsMapTag((RectTransform)root.transform));
        CommsMapTag tag = tags[usedTags++];
        tag.Show(at, inverse, text, colour, offset, size, bold);
    }
}

internal sealed class CommsMapTag
{
    private const float Width = 260f;
    private const float Height = 18f;

    private readonly RectTransform root;
    private readonly AvFrame plate;
    private readonly TMP_Text label;
    private readonly Image leader;
    private Vector2 anchor;
    private string text;
    private readonly Vector3[] corners = new Vector3[4];

    public CommsMapTag(RectTransform parent)
    {
        var go = new GameObject("CommsTag", typeof(RectTransform));
        root = (RectTransform)go.transform;
        root.SetParent(parent, false);
        root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
        root.pivot = new Vector2(0.5f, 0.5f);
        root.sizeDelta = new Vector2(Width, Height);

        leader = AvLay.Solid(parent, "Caption leader", Color.clear);
        leader.raycastTarget = false;
        leader.rectTransform.anchorMin = leader.rectTransform.anchorMax = leader.rectTransform.pivot = new Vector2(.5f, .5f);
        leader.rectTransform.SetAsFirstSibling();
        leader.enabled = false;

        plate = AvFrame.Add(root, "Plate", AvChamfer.All(0f));
        plate.Stroke = 1f;
        plate.Bracket = 4f;
        plate.raycastTarget = false;

        plate.Paint(AvStyleHost.FuiColor("ground", AvTheme.Ground).WithAlpha(0.7f), AvTheme.Hairline.WithAlpha(0.45f));
        plate.rectTransform.anchorMin = plate.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        plate.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        plate.rectTransform.anchoredPosition = Vector2.zero;
        plate.rectTransform.sizeDelta = new Vector2(Width, Height);

        label = AvText.Make(root, "Label", AvTextRole.ProseSmall, "", TextAlignmentOptions.Center);
        label.rectTransform.anchorMin = label.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        label.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        label.rectTransform.anchoredPosition = Vector2.zero;
        label.rectTransform.sizeDelta = new Vector2(Width, Height);
        label.richText = false;
        label.raycastTarget = false;
        go.SetActive(false);
    }

    public void Show(Vector2 at, float inverse, string value, Color colour, Vector2 offset, float size, bool bold)
    {
        AvBind.Active(root, true);
        anchor = at;
        leader.enabled = false;
        Vector3 scale = new Vector3(inverse, inverse, 1f);
        if (root.localScale != scale) root.localScale = scale;
        Vector2 pos = at + offset * inverse;
        if (root.anchoredPosition != pos) root.anchoredPosition = pos;
        if (text != value)
        {
            text = value;
            AvTextRole role = bold ? AvTextRole.DataStrong : size >= 12.5f ? AvTextRole.Prose : AvTextRole.ProseSmall;
            AvType.Apply(label, role);
            AvBind.Text(label, value);
            float width = Mathf.Min(Width, Mathf.Ceil(label.GetPreferredValues(value).x) + 10f);
            plate.rectTransform.sizeDelta = new Vector2(width, AvTypeScale.Of(role).Size + 5f);
        }
        AvBind.Color(label, colour);
        if (plate.BracketColor != colour)
        {
            plate.BracketColor = colour;
            plate.SetVerticesDirty();
        }
    }

    public void SetVisible(bool visible)
    {
        AvBind.Active(root, visible);
        if (!visible) leader.enabled = false;
    }

    public Vector2 AnchorScreen(Camera camera) => RectTransformUtility.WorldToScreenPoint(camera, root.parent.TransformPoint(anchor));

    public Rect ScreenBounds(Camera camera)
    {
        plate.rectTransform.GetWorldCorners(corners);
        Vector2 min = RectTransformUtility.WorldToScreenPoint(camera, corners[0]);
        Vector2 max = min;
        for (int i = 1; i < corners.Length; i++)
        {
            Vector2 at = RectTransformUtility.WorldToScreenPoint(camera, corners[i]);
            min = Vector2.Min(min, at); max = Vector2.Max(max, at);
        }
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    internal static Rect ScreenRect(RectTransform rect, Camera camera)
    {
        Vector2 min = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.min));
        Vector2 max = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.max));
        return Rect.MinMaxRect(Mathf.Min(min.x, max.x), Mathf.Min(min.y, max.y), Mathf.Max(min.x, max.x), Mathf.Max(min.y, max.y));
    }

    public void Place(Vector2 center, Camera camera)
    {
        if (!RectTransformUtility.ScreenPointToWorldPointInRectangle(root, center, camera, out Vector3 at)) return;
        root.position = at;
        RectTransform parent = (RectTransform)root.parent;
        Rect box = ScreenBounds(camera);
        Vector2 start = AnchorScreen(camera);
        Vector2 end = new Vector2(Mathf.Clamp(start.x, box.xMin, box.xMax), Mathf.Clamp(start.y, box.yMin, box.yMax));
        Vector2 line = end - start;
        leader.enabled = line.sqrMagnitude > 400f;
        if (!leader.enabled) return;
        start += line.normalized * 14f;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, start, camera, out Vector2 localStart);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, end, camera, out Vector2 localEnd);
        Vector2 localLine = localEnd - localStart;
        Vector2 origin = RectTransformUtility.WorldToScreenPoint(camera, parent.TransformPoint(Vector2.zero));
        float pixelScale = Vector2.Distance(origin, RectTransformUtility.WorldToScreenPoint(camera, parent.TransformPoint(Vector2.up)));
        leader.rectTransform.anchoredPosition = (localStart + localEnd) * .5f;
        leader.rectTransform.sizeDelta = new Vector2(localLine.magnitude, 1f / Mathf.Max(.0001f, pixelScale));
        leader.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(localLine.y, localLine.x) * Mathf.Rad2Deg);
        Color ink = label.color; ink.a *= .6f; leader.color = ink;
    }
}

internal sealed class CommsInkGraphic : MaskableGraphic
{
    private const int MaxVertices = 60000;
    private const float UnderExtra = 1.1f;

    private CommsService manager;
    private DynamicMap map;

    public void Bind(CommsService owner, DynamicMap dynamicMap)
    {
        manager = owner;
        map = dynamicMap;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (manager == null || map == null || map.mapImage == null) return;
        float factor = map.mapDisplayFactor;
        float zoom = Mathf.Abs(map.mapImage.transform.localScale.x);
        if (!(factor > 1e-6f) || !(zoom > 1e-4f)) return;
        float px = 1f / zoom;

        CommsClientState state = manager.State;
        IReadOnlyList<CommsItem> items = state.Board.Items;

        if (CommsMapLayer.TryLandingZone(out float zoneX, out float zoneZ))
        {
            Vector2 zone = CommsProjection.At(zoneX, zoneZ, factor);
            Color32 friendly = CommsMesh.Tone(CommsTone.Friendly);
            AvMesh.Ring(vh, zone, 16f * px, 0.9f * px, CommsMesh.Fade(friendly, 0.55f), 28);
            CommsMesh.Glyph(vh, "lz", zone, 11f * px, 1.35f * px, friendly, under: true);
        }

        for (int i = items.Count - 1; i >= 0 && vh.currentVertCount < MaxVertices; i--)
        {
            CommsItem item = items[i];
            if (state.IsMuted(item.Author)) continue;
            Vector2 at = CommsProjection.At(item.X, item.Z, factor);
            if (item.Kind == CommsItemKind.Label)
            {
                AvMesh.Disc(vh, at, 3.2f * px, CommsMesh.Under);
                AvMesh.Disc(vh, at, 2.1f * px, CommsMesh.Tone(CommsTone.Info));
            }
        }

        for (int i = items.Count - 1; i >= 0 && vh.currentVertCount < MaxVertices; i--)
        {
            CommsItem item = items[i];
            if (item.Kind != CommsItemKind.Stroke || state.IsMuted(item.Author)) continue;
            float half = CommsCatalog.PenWidths[item.Size < CommsCatalog.PenWidths.Length ? item.Size : 0] * px;
            Stroke(vh, item.Points, factor, half + UnderExtra * px, CommsMesh.Under);
            Stroke(vh, item.Points, factor, half, CommsMesh.Ink(item.Style, 235));
        }
    }

    private static void Stroke(VertexHelper vh, int[] points, float factor, float halfWidth, Color32 ink)
    {
        if (points == null || points.Length < 4) return;
        Vector2 previous = Local(points, 0, factor);
        for (int i = 2; i + 1 < points.Length; i += 2)
        {
            Vector2 next = Local(points, i, factor);
            AvMesh.Segment(vh, previous, next, halfWidth, ink);
            previous = next;
        }
    }

    private static Vector2 Local(int[] points, int index, float factor) =>
        CommsProjection.At(StrokeCodec.Restore(points[index]),
            StrokeCodec.Restore(points[index + 1]), factor);
}

internal sealed class CommsPulseGraphic : MaskableGraphic
{
    private const int MaxVertices = 60000;
    private const float PulseSeconds = 8f;
    private const float PulsePeriod = 1.4f;
    private const float FadeSeconds = 5f;

    private CommsService manager;
    private DynamicMap map;
    private bool drewLastFrame;

    public void Bind(CommsService owner, DynamicMap dynamicMap)
    {
        manager = owner;
        map = dynamicMap;
        SetVerticesDirty();
    }

    public bool Animating(float now)
    {
        if (manager == null) return false;
        bool active = manager.PreviewActive || manager.HighlightUntil > now || AnimatingPing(now);
        bool rebuild = active || drewLastFrame;
        drewLastFrame = active;
        return rebuild;
    }

    private bool AnimatingPing(float now)
    {
        IReadOnlyList<CommsItem> items = manager.State.Board.Items;
        for (int i = 0; i < items.Count; i++)
        {
            CommsItem item = items[i];
            if (item.Kind != CommsItemKind.Ping || item.Expires <= now || manager.State.IsMuted(item.Author)) continue;
            if (item.IsCall || now - item.Created < PulseSeconds || item.Expires - now < FadeSeconds) return true;
        }
        return false;
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (manager == null || map == null || map.mapImage == null) return;
        float factor = map.mapDisplayFactor;
        float zoom = Mathf.Abs(map.mapImage.transform.localScale.x);
        if (!(factor > 1e-6f) || !(zoom > 1e-4f)) return;
        float px = 1f / zoom;
        float now = Time.unscaledTime;
        CommsClientState state = manager.State;

        IReadOnlyList<CommsItem> items = state.Board.Items;
        for (int i = items.Count - 1; i >= 0 && vh.currentVertCount < MaxVertices; i--)
        {
            CommsItem item = items[i];
            if (item.Kind != CommsItemKind.Ping || !CommsCatalog.ValidPing(item.Style) || state.IsMuted(item.Author)) continue;
            PingKind kind = CommsCatalog.Pings[item.Style];
            Vector2 at = CommsProjection.At(item.X, item.Z, factor);
            float fade = Mathf.Clamp01((item.Expires - now) / FadeSeconds);

            CommsTone ink = item.Faction != manager.LocalFaction ? CommsTone.Caution : kind.Tone;
            Color32 tone = CommsMesh.Fade(CommsMesh.Tone(ink), fade);
            float age = now - item.Created;
            if (age < PulseSeconds)
            {
                float phase = (age % PulsePeriod) / PulsePeriod;
                AvMesh.Ring(vh, at, Mathf.Lerp(10f, 38f, phase) * px, 1.2f * px,
                    CommsMesh.Fade(tone, (1f - phase) * 0.9f), 28);
            }
            if (kind.Ring) AvMesh.Ring(vh, at, 22f * px, 0.9f * px, CommsMesh.Fade(tone, 0.55f), 28);
            CommsMesh.Glyph(vh, kind.Glyph, at, 11f * px, 1.35f * px, tone, under: true);
        }

        if (manager.PreviewActive) Preview(vh, factor, px);

        if (manager.HasMeasure)
        {
            Vector2 a = CommsProjection.At(manager.MeasureAX, manager.MeasureAZ, factor);
            Vector2 b = CommsProjection.At(manager.MeasureBX, manager.MeasureBZ, factor);
            Color32 caution = CommsMesh.Tone(CommsTone.Caution);
            AvMesh.Segment(vh, a, b, 2.2f * px, CommsMesh.Under);
            AvMesh.Dashed(vh, a, b, 1.1f * px, 8f * px, 4f * px, caution);
            AvMesh.Disc(vh, a, 3f * px, caution);
            AvMesh.Disc(vh, b, 3f * px, caution);
        }

        if (manager.HighlightUntil > now)
        {
            float left = manager.HighlightUntil - now;
            float phase = (left % 0.9f) / 0.9f;
            Vector2 at = CommsProjection.At(manager.HighlightX, manager.HighlightZ, factor);
            AvMesh.Ring(vh, at, Mathf.Lerp(46f, 12f, phase) * px, 1.6f * px,
                CommsMesh.Tone(CommsTone.Caution, (byte)(255 * phase)), 32);
        }
    }

    private void Preview(VertexHelper vh, float factor, float px)
    {
        Color32 ink = CommsMesh.Ink(manager.PenInk, 210);
        float half = CommsCatalog.PenWidths[Mathf.Clamp(manager.PenWidth, 0, CommsCatalog.PenWidths.Length - 1)] * px;
        Vector2 a = CommsProjection.At(manager.PreviewAX, manager.PreviewAZ, factor);
        Vector2 b = CommsProjection.At(manager.PreviewBX, manager.PreviewBZ, factor);
        switch (manager.PreviewTool)
        {
            case CommsTool.Pen:
            {
                IReadOnlyList<float> pen = manager.PreviewPen;
                for (int i = 2; i + 1 < pen.Count; i += 2)
                    AvMesh.Segment(vh, CommsProjection.At(pen[i - 2], pen[i - 1], factor),
                        CommsProjection.At(pen[i], pen[i + 1], factor), half, ink);
                break;
            }
            case CommsTool.Measure:
                AvMesh.Dashed(vh, a, b, 1.1f * px, 8f * px, 4f * px, CommsMesh.Tone(CommsTone.Caution));
                break;
            default:
            {
                CommsShape shape = manager.PreviewTool == CommsTool.Arrow ? CommsShape.Arrow
                    : manager.PreviewTool == CommsTool.Circle ? CommsShape.Circle
                    : manager.PreviewTool == CommsTool.Box ? CommsShape.Box
                    : CommsShape.Line;
                float[][] strokes = CommsShapes.Build(shape, manager.PreviewAX, manager.PreviewAZ,
                    manager.PreviewBX, manager.PreviewBZ);
                for (int s = 0; s < strokes.Length; s++)
                {
                    float[] p = strokes[s];
                    for (int i = 2; i + 1 < p.Length; i += 2)
                        AvMesh.Segment(vh, CommsProjection.At(p[i - 2], p[i - 1], factor),
                            CommsProjection.At(p[i], p[i + 1], factor), half, ink);
                }
                break;
            }
        }
    }
}

internal static class CommsProjection
{
    internal static Vector2 At(float worldX, float worldZ, float mapFactor)
    {
        if (CommandOverlayState.MapProjection.TryProject(worldX, worldZ, out float x, out float y))
            return new Vector2(x, y);
        return new Vector2(worldX * mapFactor, worldZ * mapFactor);
    }
}
