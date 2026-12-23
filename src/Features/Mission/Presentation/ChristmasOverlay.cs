using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Mission.Presentation;

// Screen layer for the Christmas anomaly: the dark closing in with the face, the blackout across the warp, the walker's prompt, the
// round banner and the flash of a pickup. It works with the flight HUD off, which the walker and the mech cameras both turn off.
internal sealed class ChristmasOverlay : MonoBehaviour
{
    private const int SortingOrder = 32000;

    private const float FlashSeconds = .7f;

    private RawImage gloom, flash;
    private Texture2D gloomTexture;
    private Color flashColour;
    private float flashAt;
    private Image veil;
    private TextMeshProUGUI prompt, title, detail;
    private float veilFrom, veilTo, veilStart, veilLength, bannerUntil;

    internal static ChristmasOverlay Create()
    {
        var go = new GameObject("BoscaliSummer.ChristmasOverlay", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        var view = go.AddComponent<ChristmasOverlay>();
        view.Build();
        return view;
    }

    private void Build()
    {
        Canvas canvas = GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;
        CanvasScaler scaler = GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        var root = (RectTransform)transform;

        var gloomGo = new GameObject("Gloom", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
        gloomGo.transform.SetParent(root, false);
        gloom = gloomGo.GetComponent<RawImage>();
        gloom.texture = gloomTexture = Edges();
        gloom.raycastTarget = false;
        AvLay.Fill(gloom.rectTransform);
        gloom.enabled = false;

        var flashGo = new GameObject("Flash", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
        flashGo.transform.SetParent(root, false);
        flash = flashGo.GetComponent<RawImage>();
        flash.texture = gloomTexture;
        flash.raycastTarget = false;
        AvLay.Fill(flash.rectTransform);
        flash.enabled = false;

        veil = AvLay.Solid(root, "Veil", new Color(0f, 0f, 0f, 0f));
        AvLay.Fill(veil.rectTransform);
        veil.raycastTarget = false;

        prompt = Text(root, "Prompt", AvTextRole.Head, 30f);
        Anchor(prompt.rectTransform, new Vector2(.5f, 0f), new Vector2(.5f, 0f), new Vector2(0f, 170f), new Vector2(1400f, 60f));
        title = Text(root, "Banner", AvTextRole.Headline, 64f);
        title.characterSpacing = 12f;
        Anchor(title.rectTransform, new Vector2(.5f, 1f), new Vector2(.5f, 1f), new Vector2(0f, -170f), new Vector2(1600f, 90f));
        detail = Text(root, "BannerDetail", AvTextRole.Prose, 26f);
        Anchor(detail.rectTransform, new Vector2(.5f, 1f), new Vector2(.5f, 1f), new Vector2(0f, -240f), new Vector2(1600f, 50f));
    }

    private static TextMeshProUGUI Text(RectTransform parent, string name, AvTextRole role, float size)
    {
        TextMeshProUGUI text = AvText.Make(parent, name, role, "", TextAlignmentOptions.Center, false);
        AvText.Size(text, size);
        text.richText = false;
        text.raycastTarget = false;
        text.color = new Color(.96f, .93f, .9f, 1f);
        text.outlineWidth = .18f;
        text.outlineColor = new Color32(0, 0, 0, 200);
        return text;
    }

    private static void Anchor(RectTransform rect, Vector2 min, Vector2 max, Vector2 position, Vector2 size)
    {
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    // Opaque at the screen's edges, clear in the middle; white, so each image tints it.
    private static Texture2D Edges()
    {
        const int size = 128;
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (x + .5f) / size * 2f - 1f, v = (y + .5f) / size * 2f - 1f;
                float edge = Mathf.SmoothStep(0f, 1f, (Mathf.Sqrt(u * u + v * v) - .35f) / .8f);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(edge * 255f));
            }
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Christmas gloom", wrapMode = TextureWrapMode.Clamp };
        texture.SetPixels32(px);
        texture.Apply(false, true);
        return texture;
    }

    private void OnDestroy()
    {
        if (gloomTexture != null) Destroy(gloomTexture);
    }

    internal void Gloom(float strength)
    {
        gloom.enabled = strength > .001f;
        gloom.color = new Color(0f, 0f, 0f, strength);
    }

    // A quick tint of the screen's edges that fades out.
    internal void Flash(Color colour)
    {
        flashColour = colour;
        flashAt = Time.unscaledTime;
        flash.color = colour;
        flash.enabled = true;
    }

    internal void Veil(Color color, float to, float seconds, float from = -1f)
    {
        veilFrom = from >= 0f ? from : veil.color.a;
        veilTo = to;
        veilStart = Time.unscaledTime;
        veilLength = Mathf.Max(.01f, seconds);
        veil.color = new Color(color.r, color.g, color.b, veilFrom);
    }

    internal void Prompt(string text) => prompt.text = text ?? "";

    internal void Banner(string head, string sub, float seconds)
    {
        title.text = head ?? "";
        detail.text = sub ?? "";
        bannerUntil = Time.unscaledTime + seconds;
    }

    private void Update()
    {
        float now = Time.unscaledTime;
        if (flash.enabled)
        {
            float k = 1f - (now - flashAt) / FlashSeconds;
            if (k <= 0f) flash.enabled = false;
            else flash.color = new Color(flashColour.r, flashColour.g, flashColour.b, flashColour.a * k);
        }
        if (veilLength > 0f)
        {
            float k = Mathf.Clamp01((now - veilStart) / veilLength);
            Color c = veil.color;
            c.a = Mathf.Lerp(veilFrom, veilTo, k);
            veil.color = c;
            if (k >= 1f) veilLength = 0f;
        }
        if (bannerUntil > 0f && now >= bannerUntil)
        {
            bannerUntil = 0f;
            title.text = detail.text = "";
        }
    }
}
