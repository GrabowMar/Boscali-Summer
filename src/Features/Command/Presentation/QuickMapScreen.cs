using System;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using BoscaliSummer.Core.Effects.PostFx;
using BoscaliSummer.Core.Game;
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
/// The V map's frame: the rectangle the game's map sits in, from screen edge to screen edge, a row of words to click on
/// its bottom edge (with the spawn note above it while you are not flying) and the card that follows the pointer. In the
/// HUD's own lettering and light, without boxes. Laid out by hand, only when the screen or the buttons change.
/// </summary>
internal sealed class QuickMapScreen
{
    private const int SortOrder = 150; // above the flight HUD, below the mod's windows
    private const float Margin = 8f, ButtonH = 40f, Space = 4f, MinScale = .92f;
    private const float HoverW = 380f, NoteW = 900f, NoteH = 28f;
    private const float OpenFrom = .35f; // the HUD goes at once, so the map must not start from nothing
    private const float Yield = .3f; // how much of the map stays while a missile comes in and the HUD is back
    private const int Fade = 48; // how softly an edge ends that is not the screen's
    /// <summary>How much of the map's bottom edge the button row takes.</summary>
    internal const float Foot = ButtonH + 2f * Space;

    private GameObject host;
    private Canvas canvas;
    private CanvasGroup group;
    private RectTransform root, bar, note, hover;
    private TMP_Text noteText, hoverName, hoverLine, hoverMore;
    private RectMask2D mask;
    private AvVector hoverInk;
    private Key choose, clear, recentre, north, zoomOut, zoomIn, close;
    private int laidW, laidH, barShows;
    private float laidSize = -1f, shownAt, barMiddle, barTop;

    internal RectTransform MapHost { get; private set; }
    internal RectTransform OverlayHost { get; private set; }
    internal RectTransform Root => root;
    /// <summary>The map's width and height, in canvas units.</summary>
    internal Vector2 Size { get; private set; }
    /// <summary>How softly the map ends at its sides and at its top and bottom.</summary>
    internal Vector2Int Softness => mask.softness;
    /// <summary>Screen pixels per canvas unit.</summary>
    internal float Scale => canvas != null ? canvas.scaleFactor : 1f;
    internal bool Visible => host != null && host.activeSelf;

    internal void Ensure(Scene scene, QuickMapActions actions, string closeKey)
    {
        if (host == null) Build(actions);
        // With the map inside it, the screen must die with the map's scene and not outlive it.
        if (scene.IsValid() && host.scene != scene) SceneManager.MoveGameObjectToScene(host, scene);
        AvText.Set(close.Text, closeKey.Length > 0 ? MfdStrings.CommandOverlay.QuickCloseWithKey(closeKey) : MfdStrings.CommandOverlay.QuickClose);
        Dress();
    }

    internal void Show(bool reducedMotion)
    {
        host.SetActive(true);
        BackdropBlur.Set(true);
        shownAt = Time.unscaledTime;
        group.alpha = reducedMotion ? 1f : OpenFrom;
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
    internal void Layout(float sizeSetting, bool hunted)
    {
        float open = (Time.unscaledTime - shownAt) / QuickMapMath.OpenSeconds, full = hunted ? Yield : 1f;
        if (open < 1f && group.alpha < full) group.alpha = full * Mathf.Lerp(OpenFrom, 1f, QuickMapMath.Ease(open, true));
        else if (group.alpha != full) group.alpha = Mathf.MoveTowards(group.alpha, full, 5f * Time.unscaledDeltaTime);
        AvBind.Active(bar, !hunted); // the radio's words stand there; the key still closes the map
        int screenW = Screen.width, screenH = Screen.height;
        if (screenW == laidW && screenH == laidH && Mathf.Approximately(sizeSetting, laidSize)) return;
        laidW = screenW;
        laidH = screenH;
        laidSize = sizeSetting;

        float scale = Mathf.Max(MinScale, screenH / 1080f);
        canvas.scaleFactor = scale;
        float width = screenW / scale, height = screenH / scale;
        float tall = Mathf.Floor(Mathf.Max(200f, height * sizeSetting));
        float wide = Mathf.Floor(width * Mathf.Min(1f, sizeSetting));
        Size = new Vector2(wide, tall);
        float left = Mathf.Floor((width - wide) * .5f), top = Mathf.Floor(Mathf.Max(0f, (height - tall) * .5f));

        mask.softness = new Vector2Int(left > 0f ? Fade : 0, top > 0f ? Fade : 0);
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
        x = Put(choose, x);
        x = Put(clear, x);
        x = Put(recentre, x);
        x = Put(north, x);
        x = Put(zoomOut, x);
        x = Put(zoomIn, x);
        x = Put(close, x);
        AvLay.Place(bar, barMiddle - x * .5f, barTop, x, ButtonH + 2f * Space);
        AvLay.Place(note, barMiddle - NoteW * .5f, barTop - NoteH - Space, NoteW, NoteH);
    }

    private static float Put(Key button, float x)
    {
        if (!button.Rect.gameObject.activeSelf) return x;
        float width = Mathf.Max(ButtonH, Mathf.Ceil(button.Text.preferredWidth) + 32f);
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
        bool both = !string.IsNullOrEmpty(more);
        float h = both ? 88f : 64f;
        float w = Mathf.Min(HoverW, 28f + Mathf.Max(hoverName.preferredWidth, hoverLine.preferredWidth, both ? hoverMore.preferredWidth : 0f));
        hover.sizeDelta = new Vector2(w, h);
        // A line in the contact's colour and a shade that thins out to the right: words on glass, not a box.
        AvQuadBuffer b = hoverInk.Buffer;
        b.Clear();
        Rgba deep = Glass.WithAlpha(.88f), thin = Glass.WithAlpha(.5f);
        b.Add(0f, -h, w, -h, w, 0f, 0f, 0f, deep, thin, thin, deep);
        AvStrokes.Fill(b, 0f, -h, 2f, h, tone.ToRgba());
        hoverInk.Commit();
        AvBind.Active(hoverMore, both);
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
        mask = MapHost.gameObject.AddComponent<RectMask2D>();
        // The game's icons must not answer the pointer themselves: the quick map does the clicking.
        CanvasGroup inert = MapHost.gameObject.AddComponent<CanvasGroup>();
        inert.blocksRaycasts = false;
        AvLay.Nest(MapHost, false); // the map moves every frame: only its own mesh is rebuilt
        OverlayHost = Hosted("Overlay");

        note = AvLay.Child(root, "Note");
        noteText = AvText.Make(note, "Line", AvTextRole.DataStrong, "", TextAlignmentOptions.Center);
        AvLay.Fill(noteText.rectTransform);
        note.gameObject.SetActive(false);

        bar = AvLay.Child(root, "Bar");
        choose = new Key(bar, MfdStrings.CommandOverlay.QuickChooseAircraft, actions.ChooseAircraft) { Lit = true };
        clear = new Key(bar, MfdStrings.CommandOverlay.QuickClearSelection, actions.ClearSelection);
        recentre = new Key(bar, MfdStrings.CommandOverlay.QuickCentreOnMe, actions.Recentre);
        north = new Key(bar, MfdStrings.CommandOverlay.QuickNorthUp, actions.ToggleNorth);
        zoomOut = new Key(bar, "−", actions.ZoomOut);
        zoomIn = new Key(bar, "+", actions.ZoomIn);
        close = new Key(bar, MfdStrings.CommandOverlay.QuickClose, actions.Close);
        choose.Rect.gameObject.SetActive(false);
        clear.Rect.gameObject.SetActive(false);

        hover = AvLay.Child(root, "Hover");
        AvLay.Nest(hover, false); // follows the pointer
        RectTransform corner = AvLay.Child(hover, "Corner"); // a vector draws from its parent's origin
        corner.anchorMin = corner.anchorMax = new Vector2(0f, 1f);
        corner.anchoredPosition = corner.sizeDelta = Vector2.zero;
        hoverInk = AvVector.Create(corner, "Shade", 8);
        hoverInk.raycastTarget = false;
        hoverName = AvText.Make(hover, "Name", AvTextRole.Head, "");
        hoverLine = AvText.Make(hover, "Line", AvTextRole.DataStrong, "");
        hoverMore = AvText.Make(hover, "More", AvTextRole.Data, "");
        AvLay.Place(hoverName.rectTransform, 14f, 6f, HoverW - 28f, 28f);
        AvLay.Place(hoverLine.rectTransform, 14f, 34f, HoverW - 28f, 24f);
        AvLay.Place(hoverMore.rectTransform, 14f, 58f, HoverW - 28f, 24f);
        hover.gameObject.SetActive(false);
    }

    private RectTransform Hosted(string name)
    {
        RectTransform t = AvLay.Child(root, name);
        t.anchorMin = t.anchorMax = new Vector2(0f, 1f);
        t.pivot = new Vector2(.5f, .5f);
        return t;
    }

    /// <summary>The dark of the HUD's glass, for shades under words.</summary>
    internal static readonly Rgba Glass = new Rgba(.004f, .02f, .01f);

    /// <summary>Puts a text into the HUD's lettering. The font may only be there once an aircraft was flown, so every opening asks again.</summary>
    internal static void Dress(TMP_Text text, float size)
    {
        if (!VanillaHudStyle.TryHudFont(out TMP_FontAsset font, out Material material))
        {
            font = AvType.Face(AvFace.Mono);
            material = font != null ? font.material : null;
        }
        if (font != null)
        {
            text.font = font;
            if (material != null) text.fontSharedMaterial = material;
        }
        text.enableAutoSizing = false;
        text.fontSize = size;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Overflow;
        text.fontStyle = FontStyles.UpperCase;
    }

    private void Dress()
    {
        foreach (Key key in new[] { choose, clear, recentre, north, zoomOut, zoomIn, close }) { Dress(key.Text, GlassType.Label); key.Paint(); }
        Dress(noteText, GlassType.Body);
        Dress(hoverName, GlassType.Name);
        Dress(hoverLine, GlassType.Label);
        Dress(hoverMore, GlassType.Label);
        noteText.color = Color.white;
        hoverLine.color = hoverMore.color = Ink(1f);
        barShows = -1;
    }

    internal static Color Ink(float alpha)
    {
        Rgba c = VanillaHudStyle.Tokens.InkRgba;
        return new Color(c.R, c.G, c.B, c.A * alpha);
    }

    /// <summary>A word to click: the HUD's green, white under the pointer, white with a line below while it is on.</summary>
    private sealed class Key
    {
        public readonly RectTransform Rect;
        public readonly TMP_Text Text;
        private readonly Image line;
        private bool hot, latched;

        /// <summary>Always white: the one thing to do next.</summary>
        public bool Lit;

        public bool Latched { set { if (latched == value) return; latched = value; Paint(); } }

        public Key(RectTransform bar, string label, Action act)
        {
            Rect = AvLay.Child(bar, "Key " + label);
            Image area = AvLay.Solid(Rect, "Area", Color.clear);
            AvLay.Fill(area.rectTransform);
            AvHit hit = AvHit.On(area);
            hit.Hover = on => { hot = on; Paint(); };
            hit.FocusChanged = hit.Hover;
            hit.Click = _ => act?.Invoke();
            Text = AvText.Make(Rect, "Label", AvTextRole.Label, label, TextAlignmentOptions.Center);
            AvLay.Fill(Text.rectTransform);
            line = AvLay.Solid(Rect, "Line", Color.white);
            RectTransform t = line.rectTransform;
            t.anchorMin = Vector2.zero;
            t.anchorMax = new Vector2(1f, 0f);
            t.pivot = new Vector2(.5f, 0f);
            t.sizeDelta = new Vector2(-32f, GlassType.Line);
            t.anchoredPosition = new Vector2(0f, 4f);
        }

        public void Paint()
        {
            AvBind.Color(Text, hot || latched || Lit ? Color.white : Ink(1f));
            line.enabled = hot || latched;
        }
    }
}
