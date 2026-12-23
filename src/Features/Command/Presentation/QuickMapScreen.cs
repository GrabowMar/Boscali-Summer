using System;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>What the quick map's buttons do.</summary>
internal struct QuickMapActions
{
    public Action Recentre, ToggleNorth, ZoomIn, ZoomOut, Close, ClearSelection, ChooseAircraft;
}

/// <summary>
/// The V map's frame: the square the game's map sits in, a header above it, buttons below it, an info column each
/// side and the card that follows the pointer. Laid out by hand, only when the screen or the content changes.
/// </summary>
internal sealed partial class QuickMapScreen
{
    private const int SortOrder = 150; // above the flight HUD, below the mod's windows
    private const float Gap = 12f, CardGap = 8f, Margin = 8f, HeaderH = 34f, FooterH = 42f;
    private const float MinColumn = 240f, MaxColumn = 420f, MinScale = .92f, HoverW = 280f;

    private GameObject host;
    private Canvas canvas;
    private CanvasGroup group;
    private RectTransform root, header, footer, left, right, hover;
    private AvFrame leftBack, rightBack;
    private TMP_Text facts, hint, hoverName, hoverLine, hoverMore;
    private AvControl recentre, north, zoomOut, zoomIn, close;
    private float columnW, columnMax, shownAt;
    private int laidW, laidH;
    private float laidSize = -1f;

    internal RectTransform MapHost { get; private set; }
    internal RectTransform OverlayHost { get; private set; }
    internal RectTransform Root => root;
    /// <summary>The map square's side, in canvas units.</summary>
    internal float Side { get; private set; }
    /// <summary>Screen pixels per canvas unit.</summary>
    internal float Scale => canvas != null ? canvas.scaleFactor : 1f;
    internal bool Visible => host != null && host.activeSelf;

    internal void Ensure(Scene scene, QuickMapActions actions, string closeKey)
    {
        if (host == null) Build(actions);
        // With the map inside it, the screen must die with the map's scene and not outlive it.
        if (scene.IsValid() && host.scene != scene) SceneManager.MoveGameObjectToScene(host, scene);
        close.Label = closeKey.Length > 0 ? "Close · " + closeKey : "Close";
    }

    internal void Show(bool reducedMotion)
    {
        host.SetActive(true);
        shownAt = Time.unscaledTime;
        group.alpha = reducedMotion ? 1f : 0f;
        laidSize = -1f;
    }

    internal void Hide()
    {
        HideHover();
        if (host != null) host.SetActive(false);
    }

    internal void Destroy()
    {
        if (host != null) UnityEngine.Object.Destroy(host);
        host = null;
        laidSize = -1f;
    }

    /// <summary>Places the frame for this screen size; does nothing while neither changed.</summary>
    internal void Layout(float sizeSetting)
    {
        if (group.alpha < 1f)
            group.alpha = QuickMapMath.Ease((Time.unscaledTime - shownAt) / QuickMapMath.OpenSeconds, true);
        int screenW = Screen.width, screenH = Screen.height;
        if (screenW == laidW && screenH == laidH && Mathf.Approximately(sizeSetting, laidSize)) return;
        laidW = screenW;
        laidH = screenH;
        laidSize = sizeSetting;

        float scale = Mathf.Max(MinScale, screenH / 1080f);
        canvas.scaleFactor = scale;
        float width = screenW / scale, height = screenH / scale;
        float side = Mathf.Min(height * sizeSetting, height - HeaderH - FooterH - 2f * Margin,
            width - 2f * (MinColumn + 2f * Gap));
        Side = Mathf.Floor(Mathf.Max(200f, side));
        columnW = Mathf.Floor(Mathf.Clamp((width - Side) * .5f - 2f * Gap, MinColumn, MaxColumn));
        float mapLeft = Mathf.Floor((width - Side) * .5f);
        float top = Mathf.Floor(Mathf.Max(Margin, (height - HeaderH - Side - FooterH) * .5f));

        AvLay.Place(header, mapLeft, top, Side, HeaderH);
        AvLay.Place(facts.rectTransform, 130f, 0f, Side - 140f, HeaderH);
        Square(MapHost, mapLeft, top + HeaderH);
        Square(OverlayHost, mapLeft, top + HeaderH);
        AvLay.Place(footer, mapLeft, top + HeaderH + Side, Side, FooterH);
        LayoutFooter();

        columnMax = height - top - Margin;
        AvLay.Place(left, mapLeft - Gap - columnW, top, columnW, columnMax);
        AvLay.Place(right, mapLeft + Side + Gap, top, columnW, columnMax);
    }

    private void Square(RectTransform t, float x, float y)
    {
        t.sizeDelta = new Vector2(Side, Side);
        t.anchoredPosition = new Vector2(x + Side * .5f, -(y + Side * .5f));
    }

    private void LayoutFooter()
    {
        float x = 6f;
        x = Button(recentre, x, 122f);
        x = Button(north, x, 90f);
        x = Button(zoomOut, x, 34f);
        x = Button(zoomIn, x, 34f);
        x = Button(close, x, 100f);
        float room = Side - x - 6f;
        AvBind.Active(hint, room > 120f);
        AvLay.Place(hint.rectTransform, x, 0f, Mathf.Max(0f, room), FooterH);
    }

    private static float Button(AvControl button, float x, float width)
    {
        AvLay.Place(button.Rect, x, 5f, width, FooterH - 10f);
        return x + width + 6f;
    }

    internal void ShowHover(string name, string line, string more, Color tone)
    {
        AvText.Set(hoverName, name);
        AvText.Set(hoverLine, line);
        AvText.Set(hoverMore, more);
        hoverName.color = tone;
        float h = string.IsNullOrEmpty(more) ? 48f : 66f;
        hover.sizeDelta = new Vector2(HoverW, h);
        AvBind.Active(hoverMore, h > 50f);
        AvBind.Active(hover, true);
    }

    internal void MoveHover(Vector2 screenPoint)
    {
        if (hover == null || !RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screenPoint, null, out Vector2 at))
            return;
        Rect r = root.rect;
        float x = at.x - r.xMin, y = r.yMax - at.y;
        Vector2 size = hover.sizeDelta;
        float px = x + 18f + size.x > r.width - Margin ? x - 18f - size.x : x + 18f;
        float py = Mathf.Min(y + 14f, r.height - size.y - Margin);
        hover.anchoredPosition = new Vector2(px, -py);
    }

    internal void HideHover()
    {
        if (hover != null) AvBind.Active(hover, false);
    }

    private void Build(QuickMapActions actions)
    {
        host = new GameObject("BoscaliQuickMap", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
        canvas = host.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortOrder;
        group = host.AddComponent<CanvasGroup>();
        root = (RectTransform)host.transform;

        header = Panel(root, "Header");
        TMP_Text title = AvText.Make(header, "Title", AvTextRole.Title, "Quick map");
        AvLay.Place(title.rectTransform, 10f, 0f, 120f, HeaderH);
        facts = AvText.Make(header, "Facts", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineRight);
        AvText.Fit(facts, false);

        MapHost = Hosted("Map");
        MapHost.gameObject.AddComponent<RectMask2D>();
        // The game's icons must not answer the pointer themselves: the quick map does the clicking.
        CanvasGroup inert = MapHost.gameObject.AddComponent<CanvasGroup>();
        inert.blocksRaycasts = false;
        AvLay.Nest(MapHost, false); // the map moves every frame: only its own mesh is rebuilt
        OverlayHost = Hosted("Overlay");

        footer = Panel(root, "Footer");
        recentre = Key("Centre on me", actions.Recentre);
        north = Key("North up", actions.ToggleNorth);
        zoomOut = Key("−", actions.ZoomOut);
        zoomIn = Key("+", actions.ZoomIn);
        close = Key("Close", actions.Close);
        hint = AvText.Make(footer, "Hint", AvTextRole.ProseSmall,
            "Drag to move · wheel to zoom · click to select", TextAlignmentOptions.MidlineRight, true);
        AvText.Fit(hint, true);
        hint.color = AvInk.Dim;

        left = AvLay.Child(root, "Left");
        right = AvLay.Child(root, "Right");
        leftBack = Back(left);
        rightBack = Back(right);
        BuildCards(actions);

        hover = Panel(root, "Hover");
        AvLay.Nest(hover, false); // follows the pointer
        hoverName = AvText.Make(hover, "Name", AvTextRole.Head, "");
        AvText.Fit(hoverName, false);
        hoverLine = AvText.Make(hover, "Line", AvTextRole.DataStrong, "");
        hoverMore = AvText.Make(hover, "More", AvTextRole.Data, "");
        AvText.Fit(hoverLine, false);
        AvText.Fit(hoverMore, false);
        AvLay.Place(hoverName.rectTransform, 10f, 4f, HoverW - 20f, 22f);
        AvLay.Place(hoverLine.rectTransform, 10f, 26f, HoverW - 20f, 18f);
        AvLay.Place(hoverMore.rectTransform, 10f, 44f, HoverW - 20f, 18f);
        hover.gameObject.SetActive(false);
    }

    private RectTransform Hosted(string name)
    {
        RectTransform t = AvLay.Child(root, name);
        t.anchorMin = t.anchorMax = new Vector2(0f, 1f);
        t.pivot = new Vector2(.5f, .5f);
        return t;
    }

    private static RectTransform Panel(RectTransform parent, string name)
    {
        RectTransform t = AvLay.Child(parent, name);
        t.anchorMin = t.anchorMax = t.pivot = new Vector2(0f, 1f);
        AvFrame frame = Back(t);
        AvLay.Fill(frame.rectTransform);
        return t;
    }

    private static AvFrame Back(RectTransform parent)
    {
        AvFrame frame = AvFrame.Add(parent, "Back", default);
        frame.Radius = 0f;
        frame.Bracket = 0f;
        frame.Stroke = 1f;
        Color fill = AvInk.Ground;
        fill.a = .93f;
        frame.Paint(fill, AvInk.Hairline);
        frame.raycastTarget = false;
        return frame;
    }

    private AvControl Key(string label, Action act) =>
        AvControl.Make(footer, new AvControl.Spec(label, act, AvButtonStyle.Quiet));
}
