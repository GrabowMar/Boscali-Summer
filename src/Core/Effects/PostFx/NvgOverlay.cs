using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Core.Effects.PostFx;

/// <summary>
/// Draws the eyelid blink when the night vision goggles go on or off, and the white specks on the picture, which multiply
/// near nuclear radiation.
/// </summary>
internal sealed class NvgOverlay
{
    private const float OpenSeconds = 0.45f, BlinkClose = 0.1f, BlinkOpen = 0.25f, WarmSeconds = 1f;
    private const int BaseSpecks = 6, Specks = 14;
    private static readonly Color SpeckColour = new Color(0.9f, 0.96f, 1f);

    private Canvas canvas;
    private RectTransform top, bottom;
    private Sprite lidSprite, dotSprite;
    private Texture2D lidTex, dotTex;
    private readonly Image[] specks = new Image[Specks];
    private bool wasOn, lidsShown;
    private float phaseStart = -10f, warmUntil, lastHalf = -1f, lastClosed = -1f;
    private bool blinking;

    public void Tick(bool on, Transform parent, float radiation01 = 0f, bool reducedFlashes = false)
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
        bool showLids = closed > 0f;
        if (showLids)
        {
            if (!lidsShown || Mathf.Abs(half - lastHalf) > 0.01f)
            {
                top.sizeDelta = bottom.sizeDelta = new Vector2(0f, half * 1.25f);
                lastHalf = half;
            }
            if (!lidsShown || Mathf.Abs(closed - lastClosed) > 0.0001f)
            {
                float travel = half * 1.25f * (1f - closed);
                top.anchoredPosition = new Vector2(0f, travel);
                bottom.anchoredPosition = new Vector2(0f, -travel);
                lastClosed = closed;
            }
            if (!lidsShown)
            {
                top.gameObject.SetActive(true);
                bottom.gameObject.SetActive(true);
                lidsShown = true;
            }
        }
        else if (lidsShown)
        {
            top.gameObject.SetActive(false);
            bottom.gameObject.SetActive(false);
            lidsShown = false;
            lastClosed = 0f;
        }

        bool warming = now < warmUntil;
        float rad = Mathf.Clamp01(radiation01);
        int activePool = rad > 0.01f ? Specks : BaseSpecks;
        float rate = (warming ? 16f : 2f) + rad * (reducedFlashes ? 24f : 72f);
        float chance = !specksOn ? 0f : rate * Mathf.Min(Time.unscaledDeltaTime, 0.1f) / activePool;
        for (int i = 0; i < Specks; i++)
        {
            Image speck = specks[i];
            bool lit = i < activePool && Random.value < chance;
            speck.enabled = lit;
            if (!lit) continue;
            speck.rectTransform.anchorMin = speck.rectTransform.anchorMax = new Vector2(Random.value, Random.value);
            Color c = Color.Lerp(SpeckColour, Color.white, rad);
            float baseAlpha = warming ? Random.Range(0.2f, 0.5f) : Random.Range(0.12f, 0.32f);
            c.a = Mathf.Clamp01(baseAlpha + rad * Random.Range(0.22f, 0.48f));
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
        if (lidSprite != null) Object.Destroy(lidSprite);
        if (dotSprite != null) Object.Destroy(dotSprite);
        if (lidTex != null) Object.Destroy(lidTex);
        if (dotTex != null) Object.Destroy(dotTex);
        lidSprite = dotSprite = null;
        lidTex = dotTex = null;
        top = bottom = null;
        wasOn = blinking = lidsShown = false;
        phaseStart = -10f;
        lastHalf = lastClosed = -1f;
    }

    private void Ensure(Transform parent)
    {
        if (canvas != null) return;
        if (lidSprite != null) { Object.Destroy(lidSprite.texture); Object.Destroy(lidSprite); lidSprite = null; }
        if (dotSprite != null) { Object.Destroy(dotSprite.texture); Object.Destroy(dotSprite); dotSprite = null; }
        lidsShown = false;
        lastHalf = lastClosed = -1f;
        var root = new GameObject("BoscaliNvgOverlay", typeof(Canvas), typeof(CanvasScaler));
        root.transform.SetParent(parent, false);
        canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = short.MaxValue - 1;
        lidSprite = LidSprite(out lidTex);
        dotSprite = DotSprite(out dotTex);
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

    private static Sprite LidSprite(out Texture2D texture)
    {
        const int h = 64;
        texture = TextureBake.Make("NvgLid", 1, h, (x, y) => new Color(0f, 0f, 0f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(y / (h * 0.2f)))));
        Sprite sprite = Sprite.Create(texture, new Rect(0, 0, 1, h), new Vector2(0.5f, 0.5f));
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }

    private static Sprite DotSprite(out Texture2D texture)
    {
        const int s = 8;
        texture = TextureBake.Make("NvgDot", s, s, (x, y) =>
        {
            float d = new Vector2(x - 3.5f, y - 3.5f).magnitude / 4f;
            return new Color(1f, 1f, 1f, Mathf.Clamp01(1f - d * d));
        });
        Sprite sprite = Sprite.Create(texture, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f));
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }
}
