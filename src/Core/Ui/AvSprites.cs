using UnityEngine;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Two sprites made in code: a plain white one to tint for bars and lamps, and the dark, faintly graded backdrop laid
/// behind the game's big map, in a fixed colour that ignores the theme.
/// </summary>
public static class AvSprites
{
    private static Sprite groundGradientSprite;
    private static Sprite whiteSprite;

    public static Sprite White
    {
        get
        {
            if (whiteSprite != null) return whiteSprite;
            whiteSprite = Sprite.Create(Texture2D.whiteTexture,
                new Rect(0f, 0f, Texture2D.whiteTexture.width, Texture2D.whiteTexture.height),
                new Vector2(0.5f, 0.5f), 100f, 0u, SpriteMeshType.FullRect);
            whiteSprite.hideFlags = HideFlags.HideAndDontSave;
            return whiteSprite;
        }
    }

    public static Sprite GroundGradient => groundGradientSprite != null ? groundGradientSprite : (groundGradientSprite = CreateGradientSprite("Avionics_GroundGradient", 64));

    private const float GradientOpaqueUntil = 0.20f;
    private const float GradientFloorFactor = 0.96f;

    private static Color FillAt(int y, int size)
    {
        float t = size <= 1 ? 1f : y / (float)(size - 1);
        Color ground = AvTheme.Ground;
        float fade = t >= GradientOpaqueUntil
            ? 1f
            : Mathf.Clamp01(t / GradientOpaqueUntil);
        ground.a *= Mathf.Lerp(GradientFloorFactor, 1f, fade);
        return ground;
    }

    private static Texture2D NewTexture(string name, int width, int height) =>
        new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false)
        {
            name = name,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
        };

    private static Sprite Bake(Texture2D texture)
    {
        texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
        Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height),
            new Vector2(0.5f, 0.5f), 100f, 0u, SpriteMeshType.FullRect);
        sprite.name = texture.name;
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }

    private static Sprite CreateGradientSprite(string name, int size)
    {
        Texture2D texture = NewTexture(name, 1, size);
        for (int y = 0; y < size; y++)
            texture.SetPixel(0, y, FillAt(y, size));
        return Bake(texture);
    }
}
