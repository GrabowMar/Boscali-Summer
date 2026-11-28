using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Ui
{
    [RequireComponent(typeof(RawImage))]
    public sealed class AvFrost : MonoBehaviour
    {
        private RawImage img;
        private RawImage image => img != null ? img : img = GetComponent<RawImage>();
        private RectTransform rect => (RectTransform)transform;
        private readonly Vector3[] corners = new Vector3[4];
        private Image backdrop;
        private Color backdropTint;

        public static AvFrost Add(RectTransform parent, string name, float bleed, float inset = 0f)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            go.transform.SetParent(parent, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
            r.offsetMin = new Vector2(inset, inset); r.offsetMax = new Vector2(-inset, -inset);
            var frost = go.AddComponent<AvFrost>();
            frost.image.raycastTarget = false;
            frost.image.enabled = false;
            frost.Bleed = bleed;
            AvSurfaceGradient.Apply(frost.image, Color.white, new Color(.55f, .55f, .55f, 1f));
            return frost;
        }

        public RectTransform Rect => rect;

        public float Bleed { set => image.color = Color.white.WithAlpha(AvBundle.OverlayAlpha(value)); }

        public void SetBackdrop(Image surface, Color tint)
        {
            backdrop = surface;
            backdropTint = tint;
            SyncBackdrop(image.enabled && AvBlurSource.Enabled && AvBlurSource.Texture != null);
        }

        private void SyncBackdrop(bool hasBlur)
        {
            if (backdrop != null) backdrop.color = hasBlur ? backdropTint.WithAlpha(1f) : backdropTint;
        }

        private void OnEnable() => AvBlurSource.Acquire();
        private void OnDisable() { AvBlurSource.Release(); image.enabled = false; SyncBackdrop(false); }

        private void LateUpdate()
        {
            RenderTexture rt = AvBlurSource.Enabled ? AvBlurSource.Texture : null;
            if (image.texture != rt) image.texture = rt;
            if (image.enabled != (rt != null))
            {
                image.enabled = rt != null;
                SyncBackdrop(image.enabled);
            }
            if (rt == null || Screen.width < 1 || Screen.height < 1) return;
            rect.GetWorldCorners(corners);
            var uv = new Rect(corners[0].x / Screen.width, corners[0].y / Screen.height,
                (corners[2].x - corners[0].x) / Screen.width, (corners[2].y - corners[0].y) / Screen.height);
            if (uv != image.uvRect) image.uvRect = uv;
        }
    }
}
