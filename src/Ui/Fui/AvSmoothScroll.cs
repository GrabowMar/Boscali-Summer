using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Ui.Fui
{
    public sealed class AvSmoothScroll : ScrollRect
    {
        public const float Step = 56f;

        private const float Sharpness = 22f * AvFxPacking.AnimationSpeed;

        private Vector2 target, written;
        private RectTransform glideContent;
        private bool gliding;

        public override void OnScroll(PointerEventData data)
        {
            if (!IsActive() || content == null) return;
            Vector2 from = content.anchoredPosition;
            if (gliding && content == glideContent && from == written && !AvFxDriver.ReducedMotion)
            { content.anchoredPosition = target; UpdateBounds(); }
            base.OnScroll(data);
            target = content.anchoredPosition;
            StopMovement();
            if (AvFxDriver.ReducedMotion) return;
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
                    Vector2 p = AvFxDriver.ReducedMotion ? target :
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
}
