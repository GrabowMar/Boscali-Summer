using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Builds a vertical scrolling area with clipping and a slim scroll bar that hides when everything fits; used by panels,
/// windows and long lists.
/// </summary>
public sealed class AvScrollView
{
    private Image track, thumb;
    public ScrollRect Scroll { get; }
    public RectTransform Viewport { get; }
    public RectTransform Content { get; }
    public Scrollbar Bar { get; }

    public AvScrollView(RectTransform host, bool withContent)
    {
        Scroll = host.gameObject.AddComponent<AvSmoothScroll>();
        Scroll.horizontal = false;
        Scroll.movementType = ScrollRect.MovementType.Clamped;
        Scroll.scrollSensitivity = AvSmoothScroll.Step;
        Viewport = AvLay.Child(host, "Viewport");
        Viewport.gameObject.AddComponent<RectMask2D>();
        Viewport.gameObject.AddComponent<Image>().color = Color.clear;
        if (withContent)
        {
            Content = AvLay.Child(Viewport, "Content");
            Scroll.content = Content;
        }
        Scroll.viewport = Viewport;
        Bar = MakeScrollbar(host);
        Scroll.verticalScrollbar = Bar;
        Scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        AvInput.StripNavigation(Bar);
    }

    public void Place(float width, float height)
    {
        AvLay.Place(Viewport, 0f, 0f, width, height);
        AvLay.Place((RectTransform)Bar.transform, width - 12f, 2f, 12f, Mathf.Max(0f, height - 4f));
    }

    public void Restyle()
    {
        track.color = AvStyleHost.FuiColor("hairline", AvTheme.Hairline).WithAlpha(0.32f);
        thumb.color = AvStyleHost.FuiFill("scrollbar-thumb", AvTheme.Frame);
    }

    private Scrollbar MakeScrollbar(RectTransform parent)
    {
        RectTransform bar = AvLay.Child(parent, "Scrollbar");
        var hit = bar.gameObject.AddComponent<Image>();
        hit.color = Color.clear;
        hit.raycastTarget = true;
        track = Rail(bar, "Track", 2f, 7f);
        RectTransform area = AvLay.Child(bar, "Area"); AvLay.Fill(area);
        RectTransform handle = AvLay.Child(area, "Handle"); AvLay.Fill(handle);
        thumb = Rail(handle, "Thumb", 4f, 6f);
        var sb = bar.gameObject.AddComponent<Scrollbar>();
        sb.direction = Scrollbar.Direction.BottomToTop;
        sb.handleRect = handle;
        sb.targetGraphic = thumb;
        return sb;
    }

    private static Image Rail(RectTransform parent, string name, float width, float xOffset)
    {
        Image image = AvLay.Solid(parent, name, Color.clear);
        RectTransform r = image.rectTransform;
        r.anchorMin = Vector2.zero; r.anchorMax = new Vector2(0f, 1f);
        r.pivot = new Vector2(0f, 0.5f);
        r.sizeDelta = new Vector2(width, 0f); r.anchoredPosition = new Vector2(xOffset, 0f);
        return image;
    }
}

/// <summary>
/// Makes the mouse wheel glide a scrolling list to its new position instead of jumping; dragging stops the glide, and the
/// reduced motion setting turns it off.
/// </summary>
public sealed class AvSmoothScroll : ScrollRect
{
    public const float Step = 56f;
    private const float Sharpness = AvMotion.ScrollSharpness;

    private Vector2 target, written;
    private RectTransform glideContent;
    private bool gliding;

    public override void OnScroll(PointerEventData data)
    {
        if (!IsActive() || content == null) return;
        Vector2 from = content.anchoredPosition;
        if (gliding && content == glideContent && from == written && !AvMotion.ReducedMotion)
        { content.anchoredPosition = target; UpdateBounds(); }
        base.OnScroll(data);
        target = content.anchoredPosition;
        StopMovement();
        if (AvMotion.ReducedMotion) return;
        content.anchoredPosition = from; UpdateBounds();
        written = from;
        glideContent = content;
        gliding = target != from;
    }

    public override void StopMovement()
    {
        gliding = false;
        glideContent = null;
        base.StopMovement();
    }

    public override void OnBeginDrag(PointerEventData eventData)
    {
        StopMovement();
        base.OnBeginDrag(eventData);
    }

    protected override void LateUpdate()
    {
        if (gliding)
        {
            if (content == null || content != glideContent || content.anchoredPosition != written) StopMovement();
            else
            {
                Vector2 p = AvMotion.ReducedMotion ? target :
                    Vector2.Lerp(written, target, 1f - Mathf.Exp(-Sharpness * Time.unscaledDeltaTime));
                if ((p - target).sqrMagnitude < 0.25f) { p = target; gliding = false; }
                SetContentAnchoredPosition(p);
                written = content.anchoredPosition;
            }
        }
        base.LateUpdate();
    }

    protected override void OnDisable()
    {
        StopMovement();
        base.OnDisable();
    }
}
