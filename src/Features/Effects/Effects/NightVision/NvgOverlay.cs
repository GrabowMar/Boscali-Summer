using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Features.Effects.NightVision
{
    internal sealed class NvgOverlay
    {
        private const float OpenSeconds = 0.45f, BlinkClose = 0.1f, BlinkOpen = 0.25f, WarmSeconds = 1f;
        private const int Specks = 6;
        private static readonly Color SpeckColour = new Color(0.9f, 0.96f, 1f);

        private Canvas canvas;
        private RectTransform top, bottom;
        private Sprite lidSprite, dotSprite;
        private readonly Image[] specks = new Image[Specks];
        private bool wasOn;
        private float phaseStart = -10f, warmUntil;
        private bool blinking;

        public void Tick(bool on, Transform parent)
        {
            float now = Time.unscaledTime;
            if (on != wasOn)
            {
                wasOn = on;
                blinking = !on;
                phaseStart = now;
                if (on) warmUntil = now + WarmSeconds;
            }
            float closed = Lids(now);
            bool specksOn = on;
            if (closed <= 0f && !specksOn)
            {
                if (canvas != null) canvas.enabled = false;
                return;
            }
            Ensure(parent);
            canvas.enabled = true;
            float half = ((RectTransform)canvas.transform).rect.height * 0.5f;

            top.sizeDelta = bottom.sizeDelta = new Vector2(0f, half * 1.25f);
            float travel = half * 1.25f * (1f - closed);
            top.anchoredPosition = new Vector2(0f, travel);
            bottom.anchoredPosition = new Vector2(0f, -travel);
            top.gameObject.SetActive(closed > 0f);
            bottom.gameObject.SetActive(closed > 0f);

            bool warming = now < warmUntil;

            float chance = !specksOn ? 0f : (warming ? 16f : 2f) * Mathf.Min(Time.unscaledDeltaTime, 0.1f) / Specks;
            for (int i = 0; i < Specks; i++)
            {
                Image speck = specks[i];
                bool lit = Random.value < chance;
                speck.enabled = lit;
                if (!lit) continue;
                speck.rectTransform.anchorMin = speck.rectTransform.anchorMax = new Vector2(Random.value, Random.value);
                Color c = SpeckColour;
                c.a = warming ? Random.Range(0.2f, 0.5f) : Random.Range(0.12f, 0.32f);
                speck.color = c;
            }
        }

        private float Lids(float now)
        {
            float t = now - phaseStart;
            if (blinking)
            {
                if (t < BlinkClose) return t / BlinkClose;
                t -= BlinkClose;
                return t < BlinkOpen ? 1f - Mathf.SmoothStep(0f, 1f, t / BlinkOpen) : 0f;
            }
            return t < OpenSeconds ? 1f - Mathf.SmoothStep(0f, 1f, t / OpenSeconds) : 0f;
        }

        public void Release()
        {
            if (canvas != null) Object.Destroy(canvas.gameObject);
            canvas = null;
            if (lidSprite != null) { Object.Destroy(lidSprite.texture); Object.Destroy(lidSprite); }
            if (dotSprite != null) { Object.Destroy(dotSprite.texture); Object.Destroy(dotSprite); }
            lidSprite = dotSprite = null;
            top = bottom = null;
            wasOn = blinking = false;
            phaseStart = -10f;
        }

        private void Ensure(Transform parent)
        {
            if (canvas != null) return;
            var root = new GameObject("BoscaliNvgOverlay", typeof(Canvas), typeof(CanvasScaler));
            root.transform.SetParent(parent, false);
            canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue - 1;
            lidSprite = LidSprite();
            dotSprite = DotSprite();
            top = Lid("TopLid", new Vector2(0.5f, 1f), lidSprite, false);
            bottom = Lid("BottomLid", new Vector2(0.5f, 0f), lidSprite, true);
            for (int i = 0; i < Specks; i++)
            {
                var go = new GameObject("Speck", typeof(RectTransform), typeof(Image));
                go.transform.SetParent(root.transform, false);
                Image image = go.GetComponent<Image>();
                image.sprite = dotSprite;
                image.raycastTarget = false;
                image.enabled = false;
                image.rectTransform.sizeDelta = new Vector2(2f, 2f);
                specks[i] = image;
            }
        }

        private RectTransform Lid(string name, Vector2 anchor, Sprite sprite, bool flip)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(canvas.transform, false);
            Image image = go.GetComponent<Image>();
            image.sprite = sprite;
            image.color = Color.black;
            image.raycastTarget = false;
            RectTransform rect = image.rectTransform;
            rect.anchorMin = new Vector2(0f, anchor.y);
            rect.anchorMax = new Vector2(1f, anchor.y);
            rect.pivot = anchor;

            rect.sizeDelta = new Vector2(0f, Screen.height * 0.625f);
            rect.localScale = flip ? new Vector3(1f, -1f, 1f) : Vector3.one;
            return rect;
        }

        private static Sprite LidSprite()
        {
            const int h = 64;
            var texture = new Texture2D(1, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < h; y++)
                texture.SetPixel(0, y, new Color(0f, 0f, 0f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(y / (h * 0.2f)))));
            texture.Apply(false, true);
            return Sprite.Create(texture, new Rect(0, 0, 1, h), new Vector2(0.5f, 0.5f));
        }

        private static Sprite DotSprite()
        {
            const int s = 8;
            var texture = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float d = new Vector2(x - 3.5f, y - 3.5f).magnitude / 4f;
                    texture.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(1f - d * d)));
                }
            texture.Apply(false, true);
            return Sprite.Create(texture, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f));
        }
    }
}
