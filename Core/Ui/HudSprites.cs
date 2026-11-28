using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Core.Ui
{
    internal static class HudSprites
    {
        private static Sprite bandPlain, bandFaded, feather;

        public static readonly Color ShadeTint = new Color(18f / 255f, 30f / 255f, 42f / 255f, 1f);

        public static float Backdrop;

        public static Color BackdropColor => new Color(ShadeTint.r, ShadeTint.g, ShadeTint.b, Backdrop);

        public const int FeatherEdge = 40;

        public static Sprite Feather => feather != null ? feather : (feather = BakeFeather("BoscaliHud_Feather"));

        private static Sprite BakeFeather(string name)
        {
            const int edge = FeatherEdge, size = edge * 2 + 4;
            Texture2D texture = NewMask(name, size, size);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float ax = Profile(Mathf.Min(x + 0.5f, size - x - 0.5f) / edge), ay = Profile(Mathf.Min(y + 0.5f, size - y - 0.5f) / edge);
                    texture.SetPixel(x, y, new Color(1f, 1f, 1f, ax * ay));
                }
            return Finish(texture, new Vector4(edge, edge, edge, edge));
        }

        private static float Profile(float u)
        {
            u = Mathf.Clamp01(u);
            return 0.5f * u + 0.5f * u * u * (3f - 2f * u);
        }

        public const int BandRamp = 40;

        public static Sprite SunBand(float fadeShare) => fadeShare > 0f ? (bandFaded != null ? bandFaded : (bandFaded = BakeBand("BoscaliHud_SunBandFaded", fadeShare))) : (bandPlain != null ? bandPlain : (bandPlain = BakeBand("BoscaliHud_SunBand", 0f)));

        private static Sprite BakeBand(string name, float fadeShare)
        {
            const int core = 8, height = 48;
            int width = BandRamp * 2 + core;
            Texture2D texture = NewMask(name, width, height);
            for (int y = 0; y < height; y++)
            {
                float fromTop = 1f - (y + 0.5f) / height, v = 1f - fromTop;
                if (fadeShare > 0f) v *= Mathf.Clamp01(fromTop / fadeShare);
                for (int x = 0; x < width; x++)
                    texture.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Min(1f, Mathf.Min(x + 0.5f, width - x - 0.5f) / BandRamp) * v));
            }
            return Finish(texture, new Vector4(BandRamp, 0f, BandRamp, 0f));
        }

        private static Texture2D NewMask(string name, int width, int height) =>
            new Texture2D(width, height, TextureFormat.RGBA32, false) { name = name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };

        private static Sprite Finish(Texture2D texture, Vector4 border)
        {
            texture.Apply(false, false);
            Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f, 0u, SpriteMeshType.FullRect, border);
            sprite.name = texture.name;
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }

        public static void Slice(Image image, Sprite sprite)
        {
            image.sprite = sprite;
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = 1f;
        }

        public static Image Child(RectTransform parent, string name, Sprite sprite, bool sliced)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            Image image = go.GetComponent<Image>();
            image.raycastTarget = false;
            if (sliced) Slice(image, sprite);
            else image.sprite = sprite;
            return image;
        }
    }
}
