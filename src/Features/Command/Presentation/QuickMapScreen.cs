using System;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using BoscaliSummer.Core.Effects.PostFx;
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
/// The V map's frame: the rectangle the game's map sits in, nearly the height of the screen and wider than tall, a slim
/// row of buttons on its bottom edge (with the spawn note above it while you are not flying) and the card that follows
/// the pointer. Laid out by hand, only when the screen or the buttons change.
/// </summary>
internal sealed class QuickMapScreen
{
    private const int SortOrder = 150; // above the flight HUD, below the mod's windows
    private const float Margin = 8f, Aspect = 1.8f, ButtonH = 28f, Space = 4f, MinScale = .92f;
    private const float HoverW = 280f, NoteW = 440f, NoteH = 24f;
    /// <summary>How much of the map's bottom edge the button row takes.</summary>
    internal const float Foot = ButtonH + 2f * Space + Margin;

    private GameObject host;
    private Canvas canvas;
    private CanvasGroup group;
    private RectTransform root, bar, note, hover;
    private TMP_Text noteText, hoverName, hoverLine, hoverMore;
    private AvControl choose, clear, recentre, north, zoomOut, zoomIn, close;
    private int laidW, laidH, barShows;
    private float laidSize = -1f, shownAt, barMiddle, barTop;

    internal RectTransform MapHost { get; private set; }
    internal RectTransform OverlayHost { get; private set; }
    internal RectTransform Root => root;
    /// <summary>The map's width and height, in canvas units.</summary>
    internal Vector2 Size { get; private set; }
    /// <summary>Screen pixels per canvas unit.</summary>
    internal float Scale => canvas != null ? canvas.scaleFactor : 1f;
    internal bool Visible => host != null && host.activeSelf;

    internal void Ensure(Scene scene, QuickMapActions actions, string closeKey)
    {
        if (host == null) Build(actions);
        // With the map inside it, the screen must die with the map's scene and not outlive it.
        if (scene.IsValid() && host.scene != scene) SceneManager.MoveGameObjectToScene(host, scene);
        close.Label = closeKey.Length > 0 ? MfdStrings.CommandOverlay.QuickCloseWithKey(closeKey) : MfdStrings.CommandOverlay.QuickClose;
    }

    internal void Show(bool reducedMotion)
    {
        host.SetActive(true);
        BackdropBlur.Set(true);
        shownAt = Time.unscaledTime;
        group.alpha = reducedMotion ? 1f : 0f;
        laidSize = -1f;
    }

    internal void Hide()
    {
        HideHover();
        BackdropBlur.Set(false);
        if (host != null) host.SetActive(false);
    }

    internal void Destroy()
    {
        BackdropBlur.Set(false);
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
        float tall = Mathf.Floor(Mathf.Max(200f, Mathf.Min(height * sizeSetting, height - 2f * Margin)));
        float wide = Mathf.Floor(Mathf.Min(width - 2f * Margin, tall * Aspect));
        Size = new Vector2(wide, tall);
        float left = Mathf.Floor((width - wide) * .5f), top = Mathf.Floor(Mathf.Max(0f, (height - tall) * .5f));

        Place(MapHost, left, top);
        Place(OverlayHost, left, top);
        barMiddle = left + wide * .5f;
        barTop = top + tall - Foot;
        barShows = -1;
        LayoutBar();
    }

    /// <summary>What the buttons and the note say. <paramref name="spawnNote"/> is null while you fly.</summary>
    internal void Present(bool northUp, string spawnNote, bool canChoose, bool canClear)
    {
        north.Latched = northUp;
        AvBind.Active(choose.Rect, canChoose);
        AvBind.Active(clear.Rect, canClear);
        AvBind.Active(note, spawnNote != null);
        if (spawnNote != null) AvText.Set(noteText, spawnNote);
        LayoutBar();
    }

    // The buttons in a row, centred; the two that are not always there move the others only when they appear.
    private void LayoutBar()
    {
        int shows = (choose.Rect.gameObject.activeSelf ? 1 : 0) | (clear.Rect.gameObject.activeSelf ? 2 : 0);
        if (shows == barShows) return;
        barShows = shows;
        float x = Space;
        x = Put(choose, x, 160f);
        x = Put(clear, x, 130f);
        x = Put(recentre, x, 120f);
        x = Put(north, x, 90f);
        x = Put(zoomOut, x, 40f);
        x = Put(zoomIn, x, 40f);
        x = Put(close, x, 100f);
        AvLay.Place(bar, barMiddle - x * .5f, barTop, x, ButtonH + 2f * Space);
        AvLay.Place(note, barMiddle - NoteW * .5f, barTop - NoteH - Space, NoteW, NoteH);
    }

    private static float Put(AvControl button, float x, float width)
    {
        if (!button.Rect.gameObject.activeSelf) return x;
        AvLay.Place(button.Rect, x, Space, width, ButtonH);
        return x + width + Space;
    }

    private void Place(RectTransform t, float x, float y)
    {
        t.sizeDelta = Size;
        t.anchoredPosition = new Vector2(x + Size.x * .5f, -(y + Size.y * .5f));
    }

    /// <summary>Whether a screen point is on the buttons or the note, which sit over the map.</summary>
    internal bool Covers(Vector2 point) =>
        bar != null && (RectTransformUtility.RectangleContainsScreenPoint(bar, point, null) ||
        note.gameObject.activeSelf && RectTransformUtility.RectangleContainsScreenPoint(note, point, null));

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

        MapHost = Hosted("Map");
        MapHost.gameObject.AddComponent<RectMask2D>();
        // The game's icons must not answer the pointer themselves: the quick map does the clicking.
        CanvasGroup inert = MapHost.gameObject.AddComponent<CanvasGroup>();
        inert.blocksRaycasts = false;
        AvLay.Nest(MapHost, false); // the map moves every frame: only its own mesh is rebuilt
        OverlayHost = Hosted("Overlay");

        note = Panel("Note", .86f);
        noteText = AvText.Make(note, "Line", AvTextRole.DataStrong, "", TextAlignmentOptions.Center);
        AvText.Fit(noteText, false);
        AvLay.Fill(noteText.rectTransform);
        note.gameObject.SetActive(false);

        bar = Panel("Bar", .9f); // over cockpit screens and sky alike
        choose = AvControl.Make(bar, new AvControl.Spec(MfdStrings.CommandOverlay.QuickChooseAircraft, actions.ChooseAircraft, AvButtonStyle.Primary));
        clear = Key(MfdStrings.CommandOverlay.QuickClearSelection, actions.ClearSelection);
        recentre = Key(MfdStrings.CommandOverlay.QuickCentreOnMe, actions.Recentre);
        north = Key(MfdStrings.CommandOverlay.QuickNorthUp, actions.ToggleNorth);
        zoomOut = Key("−", actions.ZoomOut);
        zoomIn = Key("+", actions.ZoomIn);
        close = Key(MfdStrings.CommandOverlay.QuickClose, actions.Close);
        choose.Rect.gameObject.SetActive(false);
        clear.Rect.gameObject.SetActive(false);

        hover = Panel("Hover", .94f); // over the map: it has to read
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

    private RectTransform Panel(string name, float alpha)
    {
        RectTransform t = AvLay.Child(root, name);
        AvFrame frame = AvFrame.Add(t, "Back", default);
        frame.Radius = 0f;
        frame.Bracket = 0f;
        frame.Stroke = 1f;
        Color fill = AvInk.Ground;
        fill.a = alpha;
        frame.Paint(fill, AvInk.Hairline);
        frame.raycastTarget = false;
        AvLay.Fill(frame.rectTransform);
        return t;
    }

    private AvControl Key(string label, Action act) =>
        AvControl.Make(bar, new AvControl.Spec(label, act, AvButtonStyle.Quiet));
}
