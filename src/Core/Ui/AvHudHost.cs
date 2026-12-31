using UnityEngine;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Creates a click-through canvas for HUD drawings, over the whole screen or inside another canvas, with layers for static,
/// data, moving and alert elements, scaled to screen size.
/// </summary>
public sealed class AvHudHost
{
    private int lastScreenWidth = -1;
    private int lastScreenHeight = -1;
    private Rect lastSafeArea;
    private float lastSizeStep = float.NaN;

    private AvHudHost() { }

    public GameObject Root { get; private set; }
    public Canvas Canvas { get; private set; }
    public CanvasGroup Group { get; private set; }

    public RectTransform Static { get; private set; }
    public RectTransform Data { get; private set; }
    public RectTransform Motion { get; private set; }
    public RectTransform Alerts { get; private set; }

    public float ScaleFactor { get; private set; }

    public static AvHudHost Create(string name, Transform parent, int sortingOrder, bool tmpChannels = true)
    {
        var root = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
        root.transform.SetParent(parent, worldPositionStays: false);

        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;
        return Build(root, canvas, tmpChannels);
    }

    public static AvHudHost Nested(RectTransform parent, string name, bool tmpChannels = true)
    {
        var root = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
        var rt = (RectTransform)root.transform;
        rt.SetParent(parent, worldPositionStays: false);
        root.layer = parent.gameObject.layer;
        Stretch(rt);
        var canvas = root.GetComponent<Canvas>();
        canvas.overrideSorting = false;
        return Build(root, canvas, tmpChannels);
    }

    private static AvHudHost Build(GameObject root, Canvas canvas, bool tmpChannels)
    {
        if (tmpChannels)
            canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.TexCoord2;

        var group = root.GetComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;

        var rootRt = (RectTransform)root.transform;

        return new AvHudHost
        {
            Root = root,
            Canvas = canvas,
            Group = group,
            Static = CreateLayer(rootRt, "Static", tmpChannels),
            Data = CreateLayer(rootRt, "Data", tmpChannels),
            Motion = CreateLayer(rootRt, "Motion", tmpChannels),
            Alerts = CreateLayer(rootRt, "Alerts", tmpChannels),
        };
    }

    private static RectTransform CreateLayer(RectTransform parent, string name, bool tmpChannels = true)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, worldPositionStays: false);
        go.layer = parent.gameObject.layer;
        Stretch(rt);

        var canvas = go.GetComponent<Canvas>();
        canvas.overrideSorting = false;
        if (tmpChannels)
            canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.TexCoord2;
        return rt;
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        rt.localScale = Vector3.one;
    }

    public bool Refresh(float sizeStep)
    {
        int w = Screen.width;
        int h = Screen.height;
        Rect safeArea = Screen.safeArea;

        if (w == lastScreenWidth && h == lastScreenHeight && safeArea == lastSafeArea && sizeStep == lastSizeStep)
            return false;

        lastScreenWidth = w;
        lastScreenHeight = h;
        lastSafeArea = safeArea;
        lastSizeStep = sizeStep;

        float scale = Mathf.Max(0.1f, Mathf.Min(w / 1920f, h / 1080f) * sizeStep);
        ScaleFactor = scale;
        Canvas.scaleFactor = scale;
        return true;
    }

    /// <summary>Makes one canvas unit one pixel at 1080p on every screen, like on the 3D HUD.</summary>
    public void RefreshLikeGlass() => Refresh(Screen.height / 1080f / Mathf.Min(Screen.width / 1920f, Screen.height / 1080f));

    public void SetVisible(bool visible)
    {
        if (Canvas.enabled != visible) Canvas.enabled = visible;
    }

    public static void Place(RectTransform rt, float x, float y, float w, float h)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.zero;
        rt.pivot = Vector2.zero;
        rt.anchoredPosition = new Vector2(x, y);
        rt.sizeDelta = new Vector2(w, h);
    }

    public void Destroy()
    {
        if (Root != null) Object.Destroy(Root);
    }
}
