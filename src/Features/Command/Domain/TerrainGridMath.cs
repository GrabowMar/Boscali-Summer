using System;

namespace BoscaliSummer.Features.Command.Domain;

internal static class GhostCockpitMath
{
    internal const int PreferredLayer = 3;
    internal const float FarthestMetres = 16000f;
    internal const float TargetDepth = 4f;
    internal const float FarShare = .8f;

    internal static int Layer(int cullingMask)
    {
        if ((cullingMask & (1 << PreferredLayer)) != 0) return PreferredLayer;
        for (int layer = 0; layer < 32; layer++)
            if ((cullingMask & (1 << layer)) != 0) return layer;
        return -1;
    }

    internal static void Scales(float cockpitFov, float mainFov, float cockpitFar, out float lateral, out float depth)
    {
        float target = cockpitFar > 0f ? Math.Min(TargetDepth, cockpitFar * FarShare) : TargetDepth;
        depth = target / FarthestMetres;
        lateral = depth * LensRatio(cockpitFov, mainFov);
    }

    internal static float LensRatio(float cockpitFov, float mainFov)
    {
        if (!Usable(cockpitFov) || !Usable(mainFov)) return 1f;
        return MathF.Tan(cockpitFov * .5f * (MathF.PI / 180f)) / MathF.Tan(mainFov * .5f * (MathF.PI / 180f));
    }

    private static bool Usable(float fov) => fov > 1f && fov < 170f;
}

/// <summary>The sheet the terrain grid is drawn on, and the hexagon tiles on it. The shader TerrainGrid counts tiles the same way.</summary>
internal static class TerrainGridMath
{
    internal const int Cells = 192, Side = Cells + 1;
    internal const float CellMetres = 160f, Reach = Cells * CellMetres * .5f;

    /// <summary>Width of a tile, and how many of them the picture of who holds what is wide before it repeats.</summary>
    internal const float TileMetres = 1000f;
    internal const int HoldSide = 128;
    private const float RowShare = .8660254f;

    /// <summary>Tiles from the one under the aircraft to the farthest one drawn, with room for a second of flight.</summary>
    internal const int TilesOut = 33, RowsOut = 38;

    internal static int[] BuildIndices()
    {
        var indices = new int[Cells * Cells * 6];
        int at = 0;
        for (int z = 0; z < Cells; z++)
        for (int x = 0; x < Cells; x++)
        {
            int k = z * Side + x;
            indices[at++] = k; indices[at++] = k + Side; indices[at++] = k + 1;
            indices[at++] = k + 1; indices[at++] = k + Side; indices[at++] = k + Side + 1;
        }
        return indices;
    }

    internal static float Anchor(float global, float spread) => MathF.Floor(global / (CellMetres * spread) + .5f) * CellMetres * spread;

    /// <summary>How far the sheet is stretched at this height, 1 to MostSpread: from high up the near ground lies below the cockpit's edge.</summary>
    internal const float MostSpread = 2f;

    internal static float Spread(float height, float now)
    {
        float wanted = 1f + Math.Clamp((height - 1500f) / 2500f, 0f, 1f) * (MostSpread - 1f);
        // It moves in steps, so that the sheet does not swim in a climb.
        return MathF.Abs(wanted - now) > .2f || wanted == 1f || wanted == MostSpread ? wanted : now;
    }

    internal static void TileAt(float x, float z, out int column, out int row)
    {
        float px = x / TileMetres, pz = z / TileMetres, least = float.MaxValue;
        int low = (int)MathF.Floor(pz / RowShare);
        column = row = 0;
        for (int r = low; r <= low + 1; r++)
        {
            float dx = px - .5f * (r & 1), dz = pz - r * RowShare;
            int c = (int)MathF.Floor(dx + .5f);
            dx -= c;
            float away = dx * dx + dz * dz;
            if (away >= least) continue;
            least = away;
            column = c;
            row = r;
        }
    }

    internal static void TileCentre(int column, int row, out float x, out float z)
    {
        x = (column + .5f * (row & 1)) * TileMetres;
        z = row * RowShare * TileMetres;
    }

    /// <summary>The pixel of a tile in the picture of who holds what.</summary>
    internal static int HoldPixel(int column, int row) => (row & (HoldSide - 1)) * HoldSide + (column & (HoldSide - 1));

    /// <summary>Height and land of the whole map as pairs, south row first, no larger than the limit.</summary>
    internal static float[] Heights(TerrainHeightField field, int limit, out int side)
    {
        side = Math.Min(field.Side, limit);
        float spanX = (field.Side - 1) * field.MetresPerSample, spanZ = (field.Side - 1) * field.MetresPerSampleZ;
        var pairs = new float[side * side * 2];
        for (int j = 0, at = 0; j < side; j++)
        {
            float z = ((j + .5f) / side - .5f) * spanZ;
            for (int i = 0; i < side; i++)
            {
                float x = ((i + .5f) / side - .5f) * spanX;
                bool land = field.IsLand(x, z);
                pairs[at++] = land ? field.Sample(x, z) : field.SeaLevel;
                pairs[at++] = land ? 1f : 0f;
            }
        }
        return pairs;
    }
}
