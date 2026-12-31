using System.Globalization;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public delegate bool TacticalMapProjector(float worldX, float worldZ, out float mapX, out float mapY);

/// <summary>
/// Engine-agnostic snapshot of the active tactical map viewport and 2D/3D relief projection state.
/// </summary>
public readonly struct TacticalMapViewport
{
    public readonly RectTransform MapImage;
    public readonly float DisplayFactor;
    public readonly bool Maximized;
    public readonly bool ProjectionActive;
    public readonly int ProjectionRevision;
    public readonly byte ReliefMode;
    public readonly TacticalMapProjector CustomProject;
    public readonly RectTransform VectorHost;
    public readonly int HostsRevision;
    public readonly bool UseSurfaceMatrix;
    public readonly Matrix4x4 ImageToSurface;

    public TacticalMapViewport(
        RectTransform mapImage,
        float displayFactor,
        bool maximized,
        bool projectionActive = false,
        int projectionRevision = 0,
        byte reliefMode = 0,
        TacticalMapProjector customProject = null,
        RectTransform vectorHost = null,
        int hostsRevision = 0,
        bool useSurfaceMatrix = false,
        Matrix4x4 imageToSurface = default)
    {
        MapImage = mapImage;
        DisplayFactor = displayFactor;
        Maximized = maximized;
        ProjectionActive = projectionActive;
        ProjectionRevision = projectionRevision;
        ReliefMode = reliefMode;
        CustomProject = customProject;
        VectorHost = vectorHost;
        HostsRevision = hostsRevision;
        UseSurfaceMatrix = useSurfaceMatrix;
        ImageToSurface = imageToSurface;
    }

    internal TacticalMapViewport WithSurfaceMatrix(bool useSurface, Matrix4x4 imageToSurface) =>
        new TacticalMapViewport(
            MapImage,
            DisplayFactor,
            Maximized,
            ProjectionActive,
            ProjectionRevision,
            ReliefMode,
            CustomProject,
            VectorHost,
            HostsRevision,
            useSurface,
            imageToSurface);

    public bool TryProject(float worldX, float worldZ, out float localX, out float localY)
    {
        if (ProjectionActive && CustomProject != null)
        {
            if (!CustomProject(worldX, worldZ, out localX, out localY))
                return false;
        }
        else
        {
            localX = worldX * DisplayFactor;
            localY = worldZ * DisplayFactor;
        }

        if (UseSurfaceMatrix)
        {
            Vector3 mapped = ImageToSurface.MultiplyPoint3x4(new Vector3(localX, localY, 0f));
            localX = mapped.x;
            localY = mapped.y;
        }
        return float.IsFinite(localX) && float.IsFinite(localY);
    }

    public float WorldRadiusPx(float radiusMeters) => radiusMeters * DisplayFactor;

    public void DrawWorldRing(
        AvQuadBuffer buf,
        float worldX,
        float worldZ,
        float radiusM,
        float strokePx,
        Color32 color,
        int segments = 48) =>
        DrawWorldRing(
            buf,
            worldX,
            worldZ,
            radiusM,
            strokePx,
            new Rgba(color.r * (1f / 255f), color.g * (1f / 255f), color.b * (1f / 255f), color.a * (1f / 255f)),
            segments);

    public void DrawWorldRing(
        AvQuadBuffer buf,
        float worldX,
        float worldZ,
        float radiusM,
        float strokePx,
        Rgba color,
        int segments = 48)
    {
        if (buf == null || radiusM <= 0f || strokePx <= 0f || segments < 3) return;
        float step = (float)(2.0 * System.Math.PI / segments);
        bool havePrev = TryProject(worldX + radiusM, worldZ, out float prevX, out float prevY);
        float firstX = prevX, firstY = prevY;
        bool haveFirst = havePrev;

        for (int i = 1; i < segments; i++)
        {
            float angle = i * step;
            float wx = worldX + (float)System.Math.Cos(angle) * radiusM;
            float wz = worldZ + (float)System.Math.Sin(angle) * radiusM;
            bool ok = TryProject(wx, wz, out float curX, out float curY);
            if (havePrev && ok)
                AvStrokes.Line(buf, prevX, prevY, curX, curY, strokePx, color);
            havePrev = ok;
            prevX = curX;
            prevY = curY;
        }

        if (havePrev && haveFirst)
            AvStrokes.Line(buf, prevX, prevY, firstX, firstY, strokePx, color);
    }
}

/// <summary>
/// Host bridge supplying live tactical map viewport snapshots without coupling <c>AvionicsLib</c> to game singletons.
/// </summary>
public static class TacticalMapHost
{
    public delegate bool ViewportReader(out TacticalMapViewport viewport);

    public static ViewportReader ReadViewport { get; set; }

    public static bool TryRead(out TacticalMapViewport viewport)
    {
        ViewportReader reader = ReadViewport;
        if (reader != null) return reader(out viewport);
        viewport = default;
        return false;
    }
}

/// <summary>
/// Reusable base <see cref="MonoBehaviour"/> for tactical map vector layers: handles batch-mode &amp; maximized-map guards,
/// lazy parenting under <c>MapImage</c>, 2D/3D relief projection &amp; theme dirty-tracking, zoom debounce,
/// <see cref="AvQuadBuffer"/> clear/commit, and pooled <see cref="TMP_Text"/> callout badges.
/// </summary>
public abstract class TacticalMapLayerBase : MonoBehaviour
{
    private sealed class CalloutBadge
    {
        public RectTransform Root;
        public AvFrame Frame;
        public TMP_Text Label;
        public bool Active;
    }

    private RectTransform mapRoot;
    private RectTransform calloutRoot;
    private MapOverlayHost host;
    private CalloutBadge[] callouts;
    private int activeCallouts;

    private float nextRedrawAt;
    private float nextZoomAt;
    private float lastScale = -1f;
    private float lastFactor = -1f;
    private int lastDataRev = int.MinValue;
    private int lastThemeGen = -1;
    private int lastProjRev = -1;
    private int lastHostsRev = -1;
    private int lastSiblingCount = -1;
    private bool lastProjActive;
    private bool lastOnMapImage = true;
    private bool layerShown;
    private byte lastReliefMode;
    private bool hasAnimatedContent;

    protected RectTransform MapRoot => mapRoot;
    protected MapOverlayHost Host => host;

    protected virtual string LayerObjectName => GetType().Name;
    protected virtual int VectorCapacity => 4096;
    protected virtual float VectorGlow => 0f;
    protected virtual float VectorGlowAlpha => 0.3f;
    protected virtual bool Interactive => false;
    protected virtual bool LastSibling => true;
    /// <summary>How many layers may lie under it on the flat map, for one that is not the last: the threat map is 0, the war 1.</summary>
    protected virtual int FlatMapPlace => int.MaxValue;
    protected virtual bool AllowInReliefProjection => false;
    protected virtual float ZoomDebounceSeconds => 0.05f;
    protected virtual float ZoomScaleThreshold => 0.02f;
    protected virtual float AnimatedRedrawIntervalSeconds => 0.08f;
    protected virtual int MaxCallouts => 16;

    /// <summary>Monotonic revision or hash representing the layer's domain inputs.</summary>
    protected virtual int DataRevision => 0;

    /// <summary>Set during <see cref="Populate"/> when active animations require periodic redraws while idle data is unchanged.</summary>
    protected bool HasAnimatedContent
    {
        get => hasAnimatedContent;
        set => hasAnimatedContent = value;
    }

    protected virtual bool ShouldDisplay(in TacticalMapViewport viewport) =>
        AllowInReliefProjection || !viewport.ProjectionActive;

    protected virtual bool HasImmediateDirtyState(in TacticalMapViewport viewport) => false;

    protected virtual void OnThemeChanged(int fuiGeneration) { }

    protected virtual void OnLayerHidden() { }

    protected abstract void Populate(in TacticalMapViewport viewport, AvQuadBuffer buffer, float inverseScalePx);

    public virtual void ResetForScene()
    {
        if (host != null)
        {
            host.Destroy();
            host = null;
        }
        if (calloutRoot != null)
        {
            Destroy(calloutRoot.gameObject);
            calloutRoot = null;
        }
        callouts = null;
        activeCallouts = 0;
        if (mapRoot != null)
        {
            Destroy(mapRoot.gameObject);
            mapRoot = null;
        }
        nextRedrawAt = 0f;
        nextZoomAt = 0f;
        lastScale = -1f;
        lastFactor = -1f;
        lastDataRev = int.MinValue;
        lastThemeGen = -1;
        lastProjRev = -1;
        lastHostsRev = -1;
        lastSiblingCount = -1;
        lastProjActive = false;
        lastOnMapImage = true;
        layerShown = false;
        lastReliefMode = 0;
        hasAnimatedContent = false;
    }

    protected virtual void OnDestroy() => ResetForScene();

    protected void MarkDirty() => lastDataRev = int.MinValue;

    protected virtual void LateUpdate()
    {
        if (Application.isBatchMode) return;
        if (!TacticalMapHost.TryRead(out TacticalMapViewport vp) ||
            !vp.Maximized ||
            vp.MapImage == null ||
            !ShouldDisplay(in vp))
        {
            if (mapRoot != null && layerShown) AvBind.Active(mapRoot, false);
            layerShown = false;
            HideCallouts();
            lastDataRev = int.MinValue;
            hasAnimatedContent = false;
            OnLayerHidden();
            return;
        }

        RectTransform targetHost = AllowInReliefProjection && vp.VectorHost != null ? vp.VectorHost : vp.MapImage;
        bool onMapImage = targetHost == vp.MapImage;

        if (mapRoot == null && !EnsureLayer(targetHost, onMapImage, vp.HostsRevision)) return;
        if (!layerShown)
        {
            AvBind.Active(mapRoot, true);
            layerShown = true;
        }

        bool hostChanged = mapRoot.parent != targetHost || vp.HostsRevision != lastHostsRev || onMapImage != lastOnMapImage;
        if (hostChanged)
        {
            AttachToHost(targetHost, onMapImage);
            lastHostsRev = vp.HostsRevision;
            lastOnMapImage = onMapImage;
            lastSiblingCount = -1;
        }
        int childCount = targetHost != null ? targetHost.childCount : -1;
        if (hostChanged || childCount != lastSiblingCount)
        {
            if (LastSibling) AvBind.SiblingLast(mapRoot);
            else if (onMapImage) AvBind.SiblingAtMost(mapRoot, FlatMapPlace);
            lastSiblingCount = childCount;
        }

        float factor = vp.DisplayFactor;
        float scale = Mathf.Abs(mapRoot.lossyScale.x);
        if ((!vp.ProjectionActive && (!float.IsFinite(factor) || factor <= 0f)) ||
            !float.IsFinite(scale) || scale < 0.001f)
            return;

        float now = Time.unscaledTime;
        int themeGen = AvStyleHost.FuiGeneration;
        int dataRev = DataRevision;
        int projRev = vp.ProjectionActive ? vp.ProjectionRevision : 0;

        bool dataDirty =
            hostChanged ||
            dataRev != lastDataRev ||
            themeGen != lastThemeGen ||
            vp.ProjectionActive != lastProjActive ||
            projRev != lastProjRev ||
            vp.ReliefMode != lastReliefMode ||
            HasImmediateDirtyState(in vp);

        float zoomThreshold = ZoomScaleThreshold;
        bool zoomDirty =
            lastScale < 0f ||
            Mathf.Abs(scale - lastScale) > lastScale * zoomThreshold ||
            Mathf.Abs(factor - lastFactor) > lastFactor * zoomThreshold;

        if (!dataDirty &&
            !(zoomDirty && now >= nextZoomAt) &&
            !(hasAnimatedContent && now >= nextRedrawAt))
            return;

        if (themeGen != lastThemeGen)
        {
            lastThemeGen = themeGen;
            OnThemeChanged(themeGen);
        }

        nextRedrawAt = now + AnimatedRedrawIntervalSeconds;
        nextZoomAt = now + ZoomDebounceSeconds;
        lastDataRev = dataRev;
        lastProjActive = vp.ProjectionActive;
        lastProjRev = projRev;
        lastReliefMode = vp.ReliefMode;
        lastScale = scale;
        lastFactor = factor;

        if (host == null || host.Vector == null) return;
        TacticalMapViewport effectiveVp = onMapImage
            ? vp
            : vp.WithSurfaceMatrix(true, mapRoot.worldToLocalMatrix * vp.MapImage.localToWorldMatrix);

        hasAnimatedContent = false;
        AvQuadBuffer buffer = host.Vector.Buffer;
        buffer.Clear();
        BeginCallouts();
        Populate(in effectiveVp, buffer, 1f / scale);
        EndCallouts();
        host.Vector.Commit();
    }

    protected void AddCallout(float localX, float localY, float inverseScalePx, string text, Rgba accent)
    {
        int cap = MaxCallouts;
        if (cap <= 0 || mapRoot == null || activeCallouts >= cap || string.IsNullOrEmpty(text)) return;
        EnsureCalloutPool(cap);
        if (calloutRoot != null) AvBind.Active(calloutRoot, true);

        CalloutBadge badge = callouts[activeCallouts++];
        if (badge == null) return;
        if (!badge.Active)
        {
            badge.Active = true;
            AvBind.Active(badge.Root, true);
        }

        AvText.Set(badge.Label, text);
        float w = Mathf.Clamp(AvText.Width(badge.Label) + 14f, 48f, 300f);
        localY = AvGridMath.FreeRow(callouts, activeCallouts - 1,
            static b => (b.Root.anchoredPosition.x, b.Root.anchoredPosition.y, b.Root.sizeDelta.x * b.Root.localScale.x),
            localX, localY, w * inverseScalePx, 20f * inverseScalePx);
        badge.Root.localScale = new Vector3(inverseScalePx, inverseScalePx, 1f);
        badge.Root.anchoredPosition = new Vector2(localX, localY);
        badge.Root.sizeDelta = new Vector2(w, 18f);
        Color col = AvTheme.Unity(accent.WithAlpha(1f));
        badge.Frame.Paint(AvInk.Ground.WithAlpha(0.92f), col);
        badge.Frame.SetLeftBar(2f, col);
        AvBind.Color(badge.Label, AvInk.Ink);
    }

    private void BeginCallouts()
    {
        activeCallouts = 0;
    }

    private void EndCallouts()
    {
        if (callouts == null) return;
        if (activeCallouts == 0)
        {
            if (calloutRoot != null) AvBind.Active(calloutRoot, false);
            return;
        }
        for (int i = activeCallouts; i < callouts.Length; i++)
        {
            CalloutBadge badge = callouts[i];
            if (badge != null && badge.Active)
            {
                badge.Active = false;
                AvBind.Active(badge.Root, false);
            }
        }
    }

    private void HideCallouts()
    {
        activeCallouts = 0;
        if (calloutRoot != null) AvBind.Active(calloutRoot, false);
    }

    private bool EnsureLayer(RectTransform targetHost, bool onMapImage, int hostsRevision)
    {
        string baseName = LayerObjectName;
        var rootGo = new GameObject(baseName, typeof(RectTransform));
        mapRoot = (RectTransform)rootGo.transform;
        AttachToHost(targetHost, onMapImage);
        lastHostsRev = hostsRevision;
        lastOnMapImage = onMapImage;

        if (!Interactive)
        {
            CanvasGroup group = rootGo.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;
        }

        host = MapOverlayHost.Create(
            mapRoot,
            baseName + "Canvas",
            interactive: Interactive,
            vectorCapacity: VectorCapacity,
            glow: VectorGlow,
            glowAlpha: VectorGlowAlpha);
        // Points are measured from the middle of the root. On the relief the root fills the panel, so its corner is not the middle.
        if (host?.Vector != null) host.Vector.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        return host != null;
    }

    private void EnsureCalloutPool(int capacity)
    {
        if (callouts != null && calloutRoot != null) return; // the labels die with a map the game replaces
        calloutRoot = AvLay.Child(mapRoot, LayerObjectName + "Callouts");
        AvLay.Fill(calloutRoot);
        callouts = new CalloutBadge[capacity];
        for (int i = 0; i < capacity; i++)
        {
            RectTransform rt = AvLay.Child(calloutRoot, "Callout" + i.ToString(CultureInfo.InvariantCulture));
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0f, 0.5f);
            AvFrame frame = AvFrame.Add(rt, "Frame", default);
            frame.TacticalCut = 0f;
            frame.Radius = 0f;
            frame.Stroke = 1f;
            AvLay.Fill(frame.rectTransform);

            TMP_Text label = AvText.Make(rt, "Label", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineLeft, false);
            label.raycastTarget = false;
            label.enableAutoSizing = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            RectTransform lr = label.rectTransform;
            lr.anchorMin = Vector2.zero;
            lr.anchorMax = Vector2.one;
            lr.offsetMin = new Vector2(7f, 0f);
            lr.offsetMax = new Vector2(-5f, 0f);
            AvBind.Active(rt, false);
            callouts[i] = new CalloutBadge { Root = rt, Frame = frame, Label = label };
        }
    }

    private void AttachToHost(RectTransform targetHost, bool onMapImage)
    {
        mapRoot.SetParent(targetHost, false);
        if (onMapImage)
        {
            mapRoot.anchorMin = mapRoot.anchorMax = mapRoot.pivot = new Vector2(0.5f, 0.5f);
            mapRoot.sizeDelta = mapRoot.anchoredPosition = Vector2.zero;
        }
        else
        {
            AvLay.Fill(mapRoot);
            mapRoot.pivot = new Vector2(0.5f, 0.5f);
        }
        mapRoot.localScale = Vector3.one;
        mapRoot.localPosition = Vector3.zero;
    }
}
