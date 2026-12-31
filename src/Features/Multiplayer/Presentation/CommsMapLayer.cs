using System;
using System.Collections.Generic;
using BepInEx.Logging;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Multiplayer.Domain;
using BoscaliSummer.Features.Multiplayer.Runtime;

namespace BoscaliSummer.Features.Multiplayer.Presentation;

/// <summary>
/// Draws shared comms on the open tactical map: pulsing pings, the drawing in progress, the range ruler and captions, and
/// hosts the graphic for finished strokes.
/// </summary>
[DefaultExecutionOrder(101)]
internal sealed class CommsMapLayer : TacticalMapLayerBase, ISceneService
{
    private const int MaxTags = 48;
    private const float TagRefreshSeconds = 0.25f;
    private const float PulseSeconds = 8f;
    private const float PulsePeriod = 1.4f;
    private const float FadeSeconds = 5f;

    private CommsSettings settings;
    private CommsService manager;
    private ManualLogSource logger;

    private Canvas parentCanvas;
    private CommsInkGraphic ink;
    private readonly List<CommsMapTag> tags = new List<CommsMapTag>(MaxTags);
    private readonly List<Rect> glyphBounds = new List<Rect>(CommsBoard.MaxPerAudience);
    private readonly Rect[] captionBounds = new Rect[MaxTags];
    private int usedTags;

    private struct CachedPingLabel
    {
        public bool IsSelf;
        public string AuthorName;
        public bool IsCall;
        public byte Style;
        public string ItemText;
        public bool Enemy;
        public string Formatted;
    }

    private readonly Dictionary<uint, CachedPingLabel> pingLabelCache = new Dictionary<uint, CachedPingLabel>(32);
    private string lastMeasureText;
    private float lastMeasureTagAX, lastMeasureTagAZ, lastMeasureTagBX, lastMeasureTagBZ;
    private bool lastMeasureTagMetric;

    private float nextTags;
    private bool lastHasMeasure;
    private float lastMeasureAX, lastMeasureAZ, lastMeasureBX, lastMeasureBZ;
    private bool lastPreviewActive;
    private CommsTool lastPreviewTool;
    private float lastPreviewAX, lastPreviewAZ, lastPreviewBX, lastPreviewBZ;
    private int lastPreviewPenCount, lastPenInk, lastPenWidth;
    private Vector2 lastPan;
    private Vector2 lastViewportSize;
    private TacticalMapViewport lastViewport;
    private float lastInversePx = 1f;
    private bool tagsDirty = true;
    private bool loggedInit;

    protected override string LayerObjectName => "BoscaliComms.MapLayer";
    protected override int VectorCapacity => 4096;
    protected override int MaxCallouts => 0;
    protected override bool AllowInReliefProjection => true;
    protected override float AnimatedRedrawIntervalSeconds => 1f / 15f;

    protected override int DataRevision
    {
        get
        {
            if (manager == null) return 0;
            CommsClientState state = manager.State;
            int rev = unchecked((state.Revision * 397) ^ state.Board.Revision);
            if (TryLandingZone(out float zx, out float zz))
            {
                rev = unchecked((rev * 397) ^ BitConverter.SingleToInt32Bits(zx));
                rev = unchecked((rev * 397) ^ BitConverter.SingleToInt32Bits(zz));
            }
            return rev;
        }
    }

    public void Configure(CommsSettings config, CommsService owner, ManualLogSource log)
    {
        settings = config;
        manager = owner;
        logger = log;
    }

    protected override bool ShouldDisplay(in TacticalMapViewport viewport) =>
        base.ShouldDisplay(in viewport) &&
        settings != null &&
        manager != null &&
        settings.Enabled.Value &&
        settings.ShowOnMap.Value &&
        MissionProfile.AllowsModule("comms");

    protected override bool HasImmediateDirtyState(in TacticalMapViewport viewport)
    {
        if (manager == null) return false;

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

        bool previewActive = manager.PreviewActive;
        int penCount = previewActive && manager.PreviewPen != null ? manager.PreviewPen.Count : 0;
        bool previewChanged = previewActive != lastPreviewActive ||
            (previewActive && (manager.PreviewTool != lastPreviewTool ||
                               manager.PreviewAX != lastPreviewAX || manager.PreviewAZ != lastPreviewAZ ||
                               manager.PreviewBX != lastPreviewBX || manager.PreviewBZ != lastPreviewBZ ||
                               penCount != lastPreviewPenCount ||
                               manager.PenInk != lastPenInk || manager.PenWidth != lastPenWidth));
        if (previewChanged)
        {
            lastPreviewActive = previewActive;
            lastPreviewTool = manager.PreviewTool;
            lastPreviewAX = manager.PreviewAX;
            lastPreviewAZ = manager.PreviewAZ;
            lastPreviewBX = manager.PreviewBX;
            lastPreviewBZ = manager.PreviewBZ;
            lastPreviewPenCount = penCount;
            lastPenInk = manager.PenInk;
            lastPenWidth = manager.PenWidth;
        }

        return measureChanged || previewChanged;
    }

    protected override void OnLayerHidden()
    {
        for (int i = 0; i < tags.Count; i++) tags[i].SetVisible(false);
        usedTags = 0;
        tagsDirty = true;
    }

    public override void ResetForScene()
    {
        base.ResetForScene();
        parentCanvas = null;
        ink = null;
        tags.Clear();
        glyphBounds.Clear();
        pingLabelCache.Clear();
        lastMeasureText = null;
        usedTags = 0;
        nextTags = 0f;
        lastHasMeasure = false;
        lastMeasureAX = lastMeasureAZ = lastMeasureBX = lastMeasureBZ = 0f;
        lastPreviewActive = false;
        lastPreviewPenCount = 0;
        lastPan = Vector2.zero;
        lastViewportSize = Vector2.zero;
        lastViewport = default;
        lastInversePx = 1f;
        tagsDirty = true;
        loggedInit = false;
    }

    internal static bool TryLandingZone(out float x, out float z)
    {
        x = z = 0f;
        if (!LandingZoneState.TryGetLocal(out GlobalPosition at)) return false;
        x = at.x;
        z = at.z;
        return true;
    }

    protected override void Populate(in TacticalMapViewport viewport, AvQuadBuffer buffer, float inverseScalePx)
    {
        if (manager == null || MapRoot == null) return;

        EnsureInkGraphic();
        if (ink != null)
            ink.Sync(manager, in viewport, inverseScalePx, DataRevision);

        float now = Time.unscaledTime;
        CommsClientState state = manager.State;
        IReadOnlyList<CommsItem> items = state.Board.Items;
        bool anyAnimating = manager.PreviewActive;

        for (int i = items.Count - 1; i >= 0 && !buffer.Overflowed; i--)
        {
            CommsItem item = items[i];
            if (item.Kind != CommsItemKind.Ping || !CommsCatalog.ValidPing(item.Style) || state.IsMuted(item.Author))
                continue;
            if (!Project(in viewport, item.X, item.Z, out Vector2 at))
                continue;

            PingKind kind = CommsCatalog.Pings[item.Style];
            float remaining = item.Expires - now;
            float fade = Mathf.Clamp01(remaining / FadeSeconds);
            if (remaining > 0f && (item.IsCall || now - item.Created < PulseSeconds || remaining < FadeSeconds))
                anyAnimating = true;

            CommsTone inkTone = item.Faction != manager.LocalFaction ? CommsTone.Caution : kind.Tone;
            Color32 tone = CommsMesh.Fade(CommsMesh.Tone(inkTone), fade);
            float age = now - item.Created;
            if (age < PulseSeconds)
            {
                float phase = (age % PulsePeriod) / PulsePeriod;
                AvStrokes.Ring(buffer, at.x, at.y, Mathf.Lerp(10f, 38f, phase) * inverseScalePx,
                    28, 2.4f * inverseScalePx, ToRgba(CommsMesh.Fade(tone, (1f - phase) * 0.9f)));
            }
            if (kind.Ring)
            {
                AvStrokes.Ring(buffer, at.x, at.y, 22f * inverseScalePx,
                    28, 1.8f * inverseScalePx, ToRgba(CommsMesh.Fade(tone, 0.55f)));
            }
            CommsMesh.Glyph(buffer, kind.Glyph, at, 11f * inverseScalePx, 2.7f * inverseScalePx, ToRgba(tone), under: true);
        }

        if (manager.PreviewActive)
            DrawPreview(buffer, in viewport, inverseScalePx);

        if (manager.HasMeasure &&
            Project(in viewport, manager.MeasureAX, manager.MeasureAZ, out Vector2 ma) &&
            Project(in viewport, manager.MeasureBX, manager.MeasureBZ, out Vector2 mb))
        {
            Rgba caution = ToRgba(CommsMesh.Tone(CommsTone.Caution));
            AvStrokes.Line(buffer, ma.x, ma.y, mb.x, mb.y, 4.4f * inverseScalePx, ToRgba(CommsMesh.Under));
            AvStrokes.DashedLine(buffer, ma.x, ma.y, mb.x, mb.y, 8f * inverseScalePx, 4f * inverseScalePx, 2.2f * inverseScalePx, caution);
            DrawDisc(buffer, ma, 3f * inverseScalePx, caution);
            DrawDisc(buffer, mb, 3f * inverseScalePx, caution);
        }

        if (manager.HighlightUntil > now)
        {
            anyAnimating = true;
            if (Project(in viewport, manager.HighlightX, manager.HighlightZ, out Vector2 hat))
            {
                float left = manager.HighlightUntil - now;
                float phase = (left % 0.9f) / 0.9f;
                AvStrokes.Ring(buffer, hat.x, hat.y, Mathf.Lerp(46f, 12f, phase) * inverseScalePx,
                    32, 3.2f * inverseScalePx, ToRgba(CommsMesh.Tone(CommsTone.Caution, (byte)(255 * phase))));
            }
        }

        HasAnimatedContent = anyAnimating;
        lastViewport = viewport;
        lastInversePx = inverseScalePx;
        tagsDirty = true;
    }

    protected override void LateUpdate()
    {
        base.LateUpdate();
        if (MapRoot == null || !MapRoot.gameObject.activeSelf || manager == null || lastViewport.MapImage == null)
            return;

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        RectTransform mapRt = lastViewport.MapImage;
        Vector2 pan = mapRt.anchoredPosition;
        RectTransform viewRt = map != null && map.mapBackground != null
            ? map.mapBackground.rectTransform
            : mapRt.parent as RectTransform;
        Vector2 viewSize = viewRt != null ? viewRt.rect.size : Vector2.zero;
        if ((pan - lastPan).sqrMagnitude > 0.25f || (viewSize - lastViewportSize).sqrMagnitude > 0.25f)
        {
            lastPan = pan;
            lastViewportSize = viewSize;
            tagsDirty = true;
        }

        float now = Time.unscaledTime;
        CommsClientState state = manager.State;
        if (tagsDirty || (now >= nextTags && TagsAnimating(state, now)))
        {
            tagsDirty = false;
            nextTags = now + TagRefreshSeconds;
            LayoutTags(state, in lastViewport, lastInversePx, viewRt);
        }
    }

    private void EnsureInkGraphic()
    {
        if (ink != null) return;
        var go = new GameObject("Ink", typeof(RectTransform), typeof(CanvasRenderer), typeof(CommsInkGraphic));
        var rect = (RectTransform)go.transform;
        rect.SetParent(MapRoot, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.SetAsFirstSibling();
        ink = go.GetComponent<CommsInkGraphic>();
        ink.raycastTarget = false;
        parentCanvas = MapRoot.GetComponentInParent<Canvas>();
        if (!loggedInit)
        {
            loggedInit = true;
            logger?.LogInfo("[COMMS] Tactical map layer initialized.");
        }
    }

    private void DrawPreview(AvQuadBuffer buf, in TacticalMapViewport vp, float px)
    {
        Rgba pen = ToRgba(CommsMesh.Ink(manager.PenInk, 210));
        float width = CommsCatalog.PenWidths[Mathf.Clamp(manager.PenWidth, 0, CommsCatalog.PenWidths.Length - 1)] * 2f * px;
        switch (manager.PreviewTool)
        {
            case CommsTool.Pen:
            {
                IReadOnlyList<float> pts = manager.PreviewPen;
                for (int i = 2; i + 1 < pts.Count; i += 2)
                {
                    if (Project(in vp, pts[i - 2], pts[i - 1], out Vector2 pa) &&
                        Project(in vp, pts[i], pts[i + 1], out Vector2 pb))
                        AvStrokes.Line(buf, pa.x, pa.y, pb.x, pb.y, width, pen);
                }
                break;
            }
            case CommsTool.Measure:
                if (Project(in vp, manager.PreviewAX, manager.PreviewAZ, out Vector2 ma) &&
                    Project(in vp, manager.PreviewBX, manager.PreviewBZ, out Vector2 mb))
                    AvStrokes.DashedLine(buf, ma.x, ma.y, mb.x, mb.y, 8f * px, 4f * px, 2.2f * px, ToRgba(CommsMesh.Tone(CommsTone.Caution)));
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
                    {
                        if (Project(in vp, p[i - 2], p[i - 1], out Vector2 sa) &&
                            Project(in vp, p[i], p[i + 1], out Vector2 sb))
                            AvStrokes.Line(buf, sa.x, sa.y, sb.x, sb.y, width, pen);
                    }
                }
                break;
            }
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

    private void LayoutTags(CommsClientState state, in TacticalMapViewport vp, float inverse, RectTransform viewRt)
    {
        usedTags = 0;
        float now = Time.unscaledTime;
        ulong self = manager.LocalId;
        int side = manager.LocalFaction;

        if (TryLandingZone(out float zoneX, out float zoneZ) && Project(in vp, zoneX, zoneZ, out Vector2 lzAt))
            Tag(lzAt, inverse, "LANDING ZONE", CommsMesh.Tone(CommsTone.Friendly),
                new Vector2(0f, -22f), 11f, bold: true);

        IReadOnlyList<CommsItem> items = state.Board.Items;
        if (pingLabelCache.Count > CommsBoard.MaxPerAudience * 2) pingLabelCache.Clear();
        for (int i = items.Count - 1; i >= 0 && usedTags < MaxTags; i--)
        {
            CommsItem item = items[i];
            if (state.IsMuted(item.Author) || !Project(in vp, item.X, item.Z, out Vector2 at)) continue;
            bool enemy = item.Faction != side;
            if (item.Kind == CommsItemKind.Label)
            {
                Tag(at, inverse, item.Text, CommsMesh.Tone(CommsTone.Info), new Vector2(0f, 12f), 13f, bold: true);
            }
            else if (item.Kind == CommsItemKind.Ping && CommsCatalog.ValidPing(item.Style))
            {
                float fade = Mathf.Clamp01((item.Expires - now) / 5f);
                bool isSelf = item.Author == self;
                string text;
                if (pingLabelCache.TryGetValue(item.Id, out CachedPingLabel cached) &&
                    cached.IsSelf == isSelf &&
                    cached.IsCall == item.IsCall &&
                    cached.Style == item.Style &&
                    cached.Enemy == enemy &&
                    string.Equals(cached.AuthorName, item.AuthorName, StringComparison.Ordinal) &&
                    string.Equals(cached.ItemText, item.Text, StringComparison.Ordinal))
                {
                    text = cached.Formatted;
                }
                else
                {
                    string who = isSelf ? MfdStrings.Comms.You : item.AuthorName;
                    string code = item.IsCall && !string.IsNullOrEmpty(item.Text) ? item.Text : CommsCatalog.Pings[item.Style].Code;
                    text = code + " · " + who + (enemy ? " · OTHER SIDE" : "");
                    pingLabelCache[item.Id] = new CachedPingLabel
                    {
                        IsSelf = isSelf,
                        AuthorName = item.AuthorName,
                        IsCall = item.IsCall,
                        Style = item.Style,
                        ItemText = item.Text,
                        Enemy = enemy,
                        Formatted = text,
                    };
                }
                Color32 colour = enemy ? CommsMesh.Tone(CommsTone.Caution) : CommsMesh.Tone(CommsCatalog.Pings[item.Style].Tone);
                Tag(at, inverse, text, CommsMesh.Fade(colour, fade), new Vector2(0f, -22f), 11f, bold: false);
            }
        }

        if (manager.HasMeasure && usedTags < MaxTags &&
            Project(in vp, (manager.MeasureAX + manager.MeasureBX) * 0.5f, (manager.MeasureAZ + manager.MeasureBZ) * 0.5f, out Vector2 mid))
        {
            bool metric = VanillaHudStyle.Metric;
            if (lastMeasureText == null || metric != lastMeasureTagMetric ||
                manager.MeasureAX != lastMeasureTagAX || manager.MeasureAZ != lastMeasureTagAZ ||
                manager.MeasureBX != lastMeasureTagBX || manager.MeasureBZ != lastMeasureTagBZ)
            {
                lastMeasureTagMetric = metric;
                lastMeasureTagAX = manager.MeasureAX;
                lastMeasureTagAZ = manager.MeasureAZ;
                lastMeasureTagBX = manager.MeasureBX;
                lastMeasureTagBZ = manager.MeasureBZ;
                float metres = Scalar.Distance2D(manager.MeasureBX, manager.MeasureBZ, manager.MeasureAX, manager.MeasureAZ);
                int bearing = CommsText.Bearing(manager.MeasureAX, manager.MeasureAZ, manager.MeasureBX, manager.MeasureBZ);
                lastMeasureText = CommsText.Distance(metres, metric) + " · " + AvNum.Fixed(bearing, 0).PadLeft(3, '0') + "°";
            }
            Tag(mid, inverse, lastMeasureText, CommsMesh.Tone(CommsTone.Caution), new Vector2(0f, 14f), 13f, bold: true);
        }

        PlaceTags(state, in vp, viewRt);
        for (int i = usedTags; i < tags.Count; i++) tags[i].SetVisible(false);
    }

    private void PlaceTags(CommsClientState state, in TacticalMapViewport vp, RectTransform viewport)
    {
        if (viewport == null || MapRoot == null) return;
        if (parentCanvas == null) parentCanvas = MapRoot.GetComponentInParent<Canvas>();
        Canvas canvas = parentCanvas;
        Camera camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;

        Rect screen = CommsMapTag.ScreenRect(viewport, camera);
        screen.xMin += 6f; screen.xMax -= 6f; screen.yMin += 6f; screen.yMax -= 6f;
        glyphBounds.Clear();

        IReadOnlyList<CommsItem> items = state.Board.Items;
        for (int i = 0; i < items.Count; i++)
        {
            CommsItem item = items[i];
            if (item.Kind == CommsItemKind.Stroke || state.IsMuted(item.Author)) continue;
            if (!Project(in vp, item.X, item.Z, out Vector2 local)) continue;
            Vector2 at = RectTransformUtility.WorldToScreenPoint(camera, MapRoot.TransformPoint(local));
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
            Vector2 half = initial.size * 0.5f;
            bool found = false;
            if (screen.Contains(tag.AnchorScreen(camera)) && initial.width <= screen.width && initial.height <= screen.height)
            {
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
            }
            tag.SetVisible(found);
        }
    }

    private void Tag(Vector2 at, float inverse, string text, Color colour, Vector2 offset, float size, bool bold)
    {
        if (string.IsNullOrEmpty(text) || MapRoot == null) return;
        if (usedTags >= tags.Count) tags.Add(new CommsMapTag(MapRoot));
        CommsMapTag tag = tags[usedTags++];
        tag.Show(at, inverse, text, colour, offset, size, bold);
    }

    internal static bool Project(in TacticalMapViewport vp, float worldX, float worldZ, out Vector2 local)
    {
        if (vp.TryProject(worldX, worldZ, out float x, out float y))
        {
            local = new Vector2(x, y);
            return true;
        }
        local = default;
        return false;
    }

    private static Rgba ToRgba(Color32 c) =>
        new Rgba(c.r * (1f / 255f), c.g * (1f / 255f), c.b * (1f / 255f), c.a * (1f / 255f));

    private static void DrawDisc(AvQuadBuffer buf, Vector2 c, float radius, Rgba col) =>
        AvStrokes.Ring(buf, c.x, c.y, radius * 0.5f, 12, radius, col);
}

/// <summary>
/// One caption on the tactical map, such as a ping's code and author or a text label, with a leader line back to its mark
/// when it was moved to avoid overlap.
/// </summary>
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
        leader.rectTransform.anchorMin = leader.rectTransform.anchorMax = leader.rectTransform.pivot = new Vector2(0.5f, 0.5f);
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
        var scale = new Vector3(inverse, inverse, 1f);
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
        var parent = (RectTransform)root.parent;
        Rect box = ScreenBounds(camera);
        Vector2 start = AnchorScreen(camera);
        var end = new Vector2(Mathf.Clamp(start.x, box.xMin, box.xMax), Mathf.Clamp(start.y, box.yMin, box.yMax));
        Vector2 line = end - start;
        bool showLeader = line.sqrMagnitude > 400f;
        if (leader.enabled != showLeader) leader.enabled = showLeader;
        if (!showLeader) return;
        start += line.normalized * 14f;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, start, camera, out Vector2 localStart);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, end, camera, out Vector2 localEnd);
        Vector2 localLine = localEnd - localStart;
        Vector2 origin = RectTransformUtility.WorldToScreenPoint(camera, parent.TransformPoint(Vector2.zero));
        float pixelScale = Vector2.Distance(origin, RectTransformUtility.WorldToScreenPoint(camera, parent.TransformPoint(Vector2.up)));
        Vector2 leaderPos = (localStart + localEnd) * 0.5f;
        Vector2 leaderSize = new Vector2(localLine.magnitude, 1f / Mathf.Max(0.0001f, pixelScale));
        Quaternion leaderRot = Quaternion.Euler(0f, 0f, Mathf.Atan2(localLine.y, localLine.x) * Mathf.Rad2Deg);
        if (leader.rectTransform.anchoredPosition != leaderPos) leader.rectTransform.anchoredPosition = leaderPos;
        if (leader.rectTransform.sizeDelta != leaderSize) leader.rectTransform.sizeDelta = leaderSize;
        if (leader.rectTransform.localRotation != leaderRot) leader.rectTransform.localRotation = leaderRot;
        Color ink = label.color; ink.a *= 0.6f;
        AvBind.Color(leader, ink);
    }
}

/// <summary>
/// The still part of the comms map drawing: finished pen strokes and shapes, label dots and the landing zone symbol,
/// rebuilt only when the board or map view changes.
/// </summary>
internal sealed class CommsInkGraphic : MaskableGraphic
{
    private const int MaxVertices = 60000;
    private const float UnderExtra = 1.1f;

    private CommsService manager;
    private TacticalMapViewport viewport;
    private float px = 1f;
    private int lastDataRev = int.MinValue;
    private int lastProjRev = -1;
    private int lastHostsRev = -1;
    private bool lastProjActive;
    private float lastPx = -1f;

    public void Sync(CommsService owner, in TacticalMapViewport vp, float inverseScalePx, int dataRev)
    {
        manager = owner;
        viewport = vp;
        px = inverseScalePx;
        int projRev = vp.ProjectionActive ? vp.ProjectionRevision : 0;
        bool scaleChanged = lastPx < 0f || Mathf.Abs(inverseScalePx - lastPx) > lastPx * 0.01f;
        if (dataRev == lastDataRev &&
            vp.ProjectionActive == lastProjActive &&
            projRev == lastProjRev &&
            vp.HostsRevision == lastHostsRev &&
            !scaleChanged)
            return;

        lastDataRev = dataRev;
        lastProjActive = vp.ProjectionActive;
        lastProjRev = projRev;
        lastHostsRev = vp.HostsRevision;
        lastPx = inverseScalePx;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (manager == null || viewport.MapImage == null || !(px > 1e-6f)) return;

        CommsClientState state = manager.State;
        IReadOnlyList<CommsItem> items = state.Board.Items;

        if (CommsMapLayer.TryLandingZone(out float zoneX, out float zoneZ) &&
            CommsMapLayer.Project(in viewport, zoneX, zoneZ, out Vector2 zone))
        {
            Color32 friendly = CommsMesh.Tone(CommsTone.Friendly);
            AvMesh.Ring(vh, zone, 16f * px, 0.9f * px, CommsMesh.Fade(friendly, 0.55f), 28);
            CommsMesh.Glyph(vh, "lz", zone, 11f * px, 1.35f * px, friendly, under: true);
        }

        for (int i = items.Count - 1; i >= 0 && vh.currentVertCount < MaxVertices; i--)
        {
            CommsItem item = items[i];
            if (item.Kind != CommsItemKind.Label || state.IsMuted(item.Author)) continue;
            if (!CommsMapLayer.Project(in viewport, item.X, item.Z, out Vector2 at)) continue;
            AvMesh.Disc(vh, at, 3.2f * px, CommsMesh.Under);
            AvMesh.Disc(vh, at, 2.1f * px, CommsMesh.Tone(CommsTone.Info));
        }

        for (int i = items.Count - 1; i >= 0 && vh.currentVertCount < MaxVertices; i--)
        {
            CommsItem item = items[i];
            if (item.Kind != CommsItemKind.Stroke || state.IsMuted(item.Author)) continue;
            float half = CommsCatalog.PenWidths[item.Size < CommsCatalog.PenWidths.Length ? item.Size : 0] * px;
            Stroke(vh, item.Points, half + UnderExtra * px, CommsMesh.Under);
            Stroke(vh, item.Points, half, CommsMesh.Ink(item.Style, 235));
        }
    }

    private void Stroke(VertexHelper vh, int[] points, float halfWidth, Color32 ink)
    {
        if (points == null || points.Length < 4) return;
        bool havePrev = CommsMapLayer.Project(in viewport, StrokeCodec.Restore(points[0]), StrokeCodec.Restore(points[1]), out Vector2 previous);
        for (int i = 2; i + 1 < points.Length; i += 2)
        {
            bool ok = CommsMapLayer.Project(in viewport, StrokeCodec.Restore(points[i]), StrokeCodec.Restore(points[i + 1]), out Vector2 next);
            if (havePrev && ok) AvMesh.Segment(vh, previous, next, halfWidth, ink);
            havePrev = ok;
            previous = next;
        }
    }
}
