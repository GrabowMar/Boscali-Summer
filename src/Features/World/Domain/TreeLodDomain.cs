using System;

namespace BoscaliSummer.Features.World.Domain;

/// <summary>How far each form of the forest reaches: the game's clump meshes, then baked pictures of them that still cast
/// shadows, then pictures alone out to the far edge.</summary>
internal readonly struct TreeLodBands
{
    /// <summary>A clump is drawn as its mesh while it stands taller than this on screen; smaller, its picture looks the same.</summary>
    internal const float MeshPixels = 45f;
    private const float FarFactor = 3f, FarCap = 20000f;
    /// <summary>Past <see cref="Full"/> the far forest keeps a shrinking share of its clumps, down to this, each drawn
    /// larger: the ground stays covered with far fewer cards.</summary>
    internal const float Kept = .35f;

    internal readonly float Near, Jitter, Shadow, Full, ThinFrom, Far;

    private TreeLodBands(float near, float shadow, float far)
    {
        Near = near;
        Jitter = near * .15f;
        Shadow = shadow;
        Full = shadow * 1.25f;
        ThinFrom = far * .65f;
        Far = far;
    }

    internal static TreeLodBands For(float pixelHeight, float verticalFov, float clumpHeight, float viewRadius,
        float rangeMultiplier, float shadowDistance)
    {
        float vanilla = viewRadius * rangeMultiplier;
        float near = clumpHeight * pixelHeight / (2f * (float)Math.Tan(verticalFov * Math.PI / 360.0) * MeshPixels);
        near = Math.Min(Math.Min(Math.Max(near, 400f), 2500f), vanilla);
        float far = Math.Max(Math.Min(vanilla * FarFactor, FarCap), vanilla);
        // The game pushes its shadows out to 12 km and more as the outside view zooms out; the buffer for the cards that
        // cast them holds what stands within the game's own tree radius.
        return new TreeLodBands(near, Math.Min(Math.Max(shadowDistance, near), vanilla), far);
    }
}

/// <summary>The directions the impostor atlas is baked from: a square grid over the upper half sphere (hemi-octahedron).
/// TreeImpostor.shader holds the same maps.</summary>
internal static class TreeImpostorViews
{
    internal const int Grid = 8;
    // Seen from above, the game's crossed planes all but vanish; a view no higher than 40° (this tangent) shows crowns.
    internal const float MaxRise = .839f;

    /// <summary>The unit direction towards the viewer for frame (column, row).</summary>
    internal static (float x, float y, float z) Direction(int column, int row)
    {
        float u = column / (Grid - 1f) * 2f - 1f, v = row / (Grid - 1f) * 2f - 1f;
        float x = (u + v) * .5f, z = (u - v) * .5f;
        float y = Math.Min(Math.Max(0f, 1f - Math.Abs(x) - Math.Abs(z)), MaxRise * (float)Math.Sqrt(x * x + z * z));
        float length = (float)Math.Sqrt(x * x + y * y + z * z);
        return (x / length, y / length, z / length);
    }

    /// <summary>Screen right and up of a view from <paramref name="d"/> towards the middle, north up when straight above.</summary>
    internal static ((float x, float y, float z) right, (float x, float y, float z) up) Basis((float x, float y, float z) d)
    {
        // right = cross(d, up) for a camera at d looking back along -d.
        (float x, float y, float z) right = (-d.z, 0f, d.x);
        float length = (float)Math.Sqrt(right.x * right.x + right.z * right.z);
        right = length < 1e-3f ? (1f, 0f, 0f) : (right.x / length, 0f, right.z / length);
        // up = cross(right, d)
        return (right, (right.y * d.z - right.z * d.y, right.z * d.x - right.x * d.z, right.x * d.y - right.y * d.x));
    }
}
