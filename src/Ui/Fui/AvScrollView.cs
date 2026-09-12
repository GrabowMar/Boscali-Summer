using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Ui.Fui
{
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
            Scroll.horizontal = false; Scroll.movementType = ScrollRect.MovementType.Clamped; Scroll.scrollSensitivity = AvSmoothScroll.Step;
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
            track.color = AvStyleHost.FuiFill("scrollbar", AvTheme.Hairline).WithAlpha(.12f);
            thumb.color = AvStyleHost.FuiFill("scrollbar-thumb", AvTheme.Frame);
        }

        private Scrollbar MakeScrollbar(RectTransform parent)
        {
            RectTransform bar = AvLay.Child(parent, "Scrollbar");
            var hit = bar.gameObject.AddComponent<Image>();
            hit.color = Color.clear;
            hit.raycastTarget = true;
            track = Rail(bar, "Track");
            RectTransform area = AvLay.Child(bar, "Area"); AvLay.Fill(area);
            RectTransform handle = AvLay.Child(area, "Handle"); AvLay.Fill(handle);
            thumb = Rail(handle, "Thumb");
            var sb = bar.gameObject.AddComponent<Scrollbar>();
            sb.direction = Scrollbar.Direction.BottomToTop;
            sb.handleRect = handle;
            sb.targetGraphic = thumb;
            return sb;
        }

        private static Image Rail(RectTransform parent, string name)
        {
            Image image = AvLay.Solid(parent, name, Color.clear);
            RectTransform r = image.rectTransform;
            r.anchorMin = Vector2.zero; r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 0.5f);
            r.sizeDelta = new Vector2(3f, 0f); r.anchoredPosition = new Vector2(7f, 0f);
            return image;
        }
    }
}
