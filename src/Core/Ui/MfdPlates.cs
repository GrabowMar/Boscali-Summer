using BoscaliSummer.Core.Effects;
using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Core.Ui;

public enum MfdPlate { Flight, Convoy, Airfield, Coast, Ridge, Cloud, Signals, Contours, Drone, Board, Ace, Radio, Satellite, Helicopter, Artillery, Camp }

/// <summary>
/// Puts small line drawings (jets, convoy, airfield, coast, clouds) on mission, job, drone and weather panels, cut from
/// one shared white-on-clear picture and tinted by the colour theme; hides the image if that picture is missing.
/// </summary>
public static class MfdPlates
{
    private const int Columns = 4, Rows = 4, Cell = 256;
    private const string Resource = "NOAvionics.art.mfd-plates.png";

    public static Rect Uv(MfdPlate plate) =>
        new((int)plate % Columns / (float)Columns, (Rows - 1 - (int)plate / Columns) / (float)Rows, 1f / Columns, 1f / Rows);

    public static Color Tint(bool background = false) =>
        AvStyleHost.FuiColor("ink-dim", AvTheme.Dim).WithAlpha(background ? .5f : .9f);

    /// <summary>Binds the shared GPU-only atlas. A missing drawing leaves the graphic hidden.</summary>
    public static bool Apply(RawImage image, MfdPlate plate)
    {
        if (image == null) return false;
        image.raycastTarget = false;
        // Mip levels keep the thin lines whole where a drawing is shown small.
        Texture2D atlas = AssetStore.Texture(Resource, mipChain: true, maxBytes: 1024 * 1024);
        bool available = atlas != null && atlas.width == Columns * Cell && atlas.height == Rows * Cell &&
            (uint)plate < Columns * Rows;
        image.enabled = available;
        image.texture = available ? atlas : null;
        if (!available) return false;
        image.uvRect = Uv(plate);
        image.color = Tint();
        return true;
    }
}

// Draws the whole square picture in the middle of whatever box it gets, never stretched or cropped.
internal sealed class MfdPlateArt : RawImage
{
    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        Rect box = GetPixelAdjustedRect(), uv = uvRect;
        float side = Mathf.Min(box.width, box.height);
        if (side <= 0f) return;
        float x = box.center.x - side * .5f, y = box.center.y - side * .5f;
        mesh.AddVert(new Vector3(x, y), color, new Vector2(uv.xMin, uv.yMin));
        mesh.AddVert(new Vector3(x, y + side), color, new Vector2(uv.xMin, uv.yMax));
        mesh.AddVert(new Vector3(x + side, y + side), color, new Vector2(uv.xMax, uv.yMax));
        mesh.AddVert(new Vector3(x + side, y), color, new Vector2(uv.xMax, uv.yMin));
        mesh.AddTriangle(0, 1, 2);
        mesh.AddTriangle(2, 3, 0);
    }
}
