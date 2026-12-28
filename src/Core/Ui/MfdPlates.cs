using BoscaliSummer.Core.Effects;
using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Core.Ui;

public enum MfdPlate { Flight, Convoy, Airfield, Coast, Ridge, Cloud, Signals, Contours }

/// <summary>
/// Puts small illustrations (convoy, airfield, coast, clouds) on mission, job, drone and weather panels, cut from one
/// shared picture; hides the image if that picture is missing.
/// </summary>
public static class MfdPlates
{
    private const int Columns = 4, Rows = 2, Cell = 128;
    private const string Resource = "NOAvionics.art.mfd-plates.png";
    private static readonly Rect[] tiles = BuildTiles();

    private static Rect[] BuildTiles()
    {
        var rects = new Rect[Columns * Rows];
        for (int i = 0; i < rects.Length; i++)
        {
            // Half a texel inside each edge keeps bilinear filtering out of the neighbouring tile.
            int row = Rows - 1 - i / Columns;
            rects[i] = new Rect((i % Columns + .5f / Cell) / Columns, (row + .5f / Cell) / Rows,
                (1f - 1f / Cell) / Columns, (1f - 1f / Cell) / Rows);
        }
        return rects;
    }

    /// <summary>Center-crops the square tile to the displayed width/height ratio.</summary>
    public static Rect Uv(MfdPlate plate, float aspect = 1f)
    {
        Rect uv = tiles[(int)plate];
        if (aspect > 1f)
        {
            float h = uv.height / aspect;
            return new Rect(uv.x, uv.y + (uv.height - h) * .5f, uv.width, h);
        }
        if (aspect > 0f && aspect < 1f)
        {
            float w = uv.width * aspect;
            return new Rect(uv.x + (uv.width - w) * .5f, uv.y, w, uv.height);
        }
        return uv;
    }

    public static Color Tint(bool background = false)
    {
        Color ink = AvStyleHost.FuiColor("ink-dim", AvTheme.Dim);
        Color tint = Color.Lerp(Color.white, ink, background ? .45f : .15f);
        return tint.WithAlpha(background ? AvBundle.OverlayAlpha(.70f) : 1f);
    }

    /// <summary>Binds the shared GPU-only atlas. A missing plate leaves the graphic hidden.</summary>
    public static bool Apply(RawImage image, MfdPlate plate, float aspect = 1f)
    {
        if (image == null) return false;
        image.raycastTarget = false;
        Texture2D atlas = AssetStore.Texture(Resource, mipChain: false, maxBytes: 512 * 1024);
        bool available = atlas != null && atlas.width == Columns * Cell && atlas.height == Rows * Cell &&
            (uint)plate < (uint)tiles.Length;
        image.enabled = available;
        image.texture = available ? atlas : null;
        if (!available) return false;
        image.uvRect = Uv(plate, aspect);
        image.color = Tint();
        return true;
    }
}

// Blends the edges of a decorative plate with the default UI material, in one canvas draw.
internal sealed class MfdPlateArt : RawImage
{
    private bool fadeRight;
    public bool FadeRight
    {
        get => fadeRight;
        set { if (fadeRight == value) return; fadeRight = value; SetVerticesDirty(); }
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        Rect bounds = GetPixelAdjustedRect();
        if (bounds.width <= 0f || bounds.height <= 0f) return;
        Rect uv = uvRect;
        Color32 ink = color;
        for (int row = 0; row < 4; row++)
        {
            float y = Stop(row);
            for (int col = 0; col < 4; col++)
            {
                float x = Stop(col);
                var vertex = new Vector3(bounds.x + x * bounds.width, bounds.y + y * bounds.height);
                var sample = new Vector2(uv.x + x * uv.width, uv.y + y * uv.height);
                int fromOuter = fadeRight ? col : 3 - col;
                float alpha = fromOuter == 0 ? .80f : fromOuter == 1 ? 1f : fromOuter == 2 ? .18f : 0f;
                Color32 shade = ink;
                shade.a = row == 0 || row == 3 ? (byte)0 : (byte)Mathf.RoundToInt(ink.a * alpha);
                mesh.AddVert(vertex, shade, sample);
                if (row == 0 || col == 0) continue;
                int corner = row * 4 + col;
                mesh.AddTriangle(corner - 5, corner - 1, corner);
                mesh.AddTriangle(corner, corner - 4, corner - 5);
            }
        }
    }

    private static float Stop(int index) => index switch { 0 => 0f, 1 => .16f, 2 => .84f, _ => 1f };
}
