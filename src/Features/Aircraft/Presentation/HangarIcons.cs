using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Airframes.Presentation;

// The game's icons are white on black, many of them without transparency or smaller sizes. Its own menu adds them to
// the screen with a material that a scrolling list cannot clip. Cut out once, an icon scrolls, takes any colour and
// stays whole when it is drawn small.
internal static class HangarIcons
{
    // The icons' black is not quite black. Up to this brightness it is left out, or they would stand in a faint box.
    private const int Tallest = 128, Black = 26;
    private static readonly Dictionary<Sprite, Sprite> cutOuts = new();

    public static void Show(Image image, Sprite icon)
    {
        image.enabled = icon != null && icon.texture != null;
        if (!image.enabled) return;
        if (!cutOuts.TryGetValue(icon, out Sprite cutOut)) cutOuts[icon] = cutOut = CutOut(icon);
        image.sprite = cutOut;
    }

    // A picture keeps its shape round its pivot, so the pivot goes to the middle.
    public static void Place(Image image, float x, float y, float w, float h)
    {
        AvLay.Place(image.rectTransform, x, y, w, h);
        image.rectTransform.pivot = new Vector2(.5f, .5f);
        image.rectTransform.anchoredPosition = new Vector2(x + w * .5f, -y - h * .5f);
    }

    private static Sprite CutOut(Sprite icon)
    {
        // Such a sprite does not say where in its atlas it is.
        if (icon.packed && icon.packingMode == SpritePackingMode.Tight) return icon;
        Texture source = icon.texture;
        Rect part = icon.packed ? icon.textureRect : icon.rect;
        int width = Mathf.RoundToInt(part.width), height = Mathf.RoundToInt(part.height);
        RenderTexture before = RenderTexture.active, step = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
        Graphics.Blit(source, step, new Vector2(part.width / source.width, part.height / source.height),
            new Vector2(part.x / source.width, part.y / source.height));
        // Half the size each time is an exact average, so thin lines fade instead of breaking up.
        while (height > Tallest)
        {
            RenderTexture half = RenderTexture.GetTemporary(width = Mathf.Max(1, width / 2), height /= 2, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(step, half);
            RenderTexture.ReleaseTemporary(step);
            step = half;
        }
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, true)
        {
            name = "BoscaliHangar_" + icon.name, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave
        };
        RenderTexture.active = step;
        texture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
        RenderTexture.active = before;
        RenderTexture.ReleaseTemporary(step);

        Color32[] pixels = texture.GetPixels32();
        for (int i = 0; i < pixels.Length; i++)
        {
            Color32 p = pixels[i];
            int light = Mathf.Max(p.r, Mathf.Max(p.g, p.b)) * p.a / 255;
            pixels[i] = new Color32(255, 255, 255, (byte)(Mathf.Max(0, light - Black) * 255 / (255 - Black)));
        }
        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        Sprite made = Sprite.Create(texture, Drawn(pixels, width, height), new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
        made.hideFlags = HideFlags.HideAndDontSave;
        return made;
    }

    // Without the empty margin, which made most weapons a sliver.
    private static Rect Drawn(Color32[] pixels, int width, int height)
    {
        int left = width, right = -1, low = height, high = -1;
        for (int i = 0; i < pixels.Length; i++)
        {
            if (pixels[i].a < 8) continue;
            int x = i % width, y = i / width;
            left = Mathf.Min(left, x); right = Mathf.Max(right, x);
            low = Mathf.Min(low, y); high = Mathf.Max(high, y);
        }
        return right < 0 ? new Rect(0f, 0f, width, height) : new Rect(left, low, right - left + 1, high - low + 1);
    }

    public static void Clear()
    {
        foreach (KeyValuePair<Sprite, Sprite> entry in cutOuts)
        {
            if (entry.Value == null || entry.Value == entry.Key) continue;
            Object.Destroy(entry.Value.texture);
            Object.Destroy(entry.Value);
        }
        cutOuts.Clear();
    }
}
