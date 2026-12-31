using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Core.Ai.Strategic;

/// <summary>A town or airbase as one side sees it. Sides are 1 (this side), -1 (its enemy) and 0 (nobody).</summary>
internal struct ControlTown
{
    public float X, Z;
    public sbyte Holder;
    /// <summary>Who is taking it right now, and how far along they are from 0 to 1.</summary>
    public sbyte Taker;
    public float Taken;
}

/// <summary>
/// The land cut into hexagon tiles, each belonging to the town it is nearest to by travel. Made once for a set of towns: who
/// holds a town only changes the colour of its tiles. Nothing in here changes afterwards, so a worker may read it.
/// </summary>
internal sealed class ControlTiles
{
    private const int Across = 40, PicturePx = 1024;
    private const float WaterCost = 5f, RowShare = 0.8660254f;
    /// <summary>In the picture: this pixel is not land.</summary>
    internal const byte Water = 63;

    public readonly float WorldX, WorldZ, TileM;
    /// <summary>Whether it was made with the coast known. Without it every tile counts as land.</summary>
    public readonly bool Charted;
    private readonly int columns, rows;
    private readonly ControlTown[] towns;
    private readonly Func<float, float, bool> isLand;
    private readonly short[] town;
    private readonly float[] travel;
    private readonly bool[] land;
    private ushort[] pixelTile;
    private byte[] pixelRim;

    public int Count => town.Length;
    public int Columns => columns;
    public int Rows => rows;
    public int TownCount => towns.Length;
    public (float X, float Z) TownPos(int index) => (towns[index].X, towns[index].Z);
    public bool IsLandPoint(float x, float z) => isLand == null || isLand(x, z);

    public ControlTiles(float worldX, float worldZ, ControlTown[] towns, Func<float, float, bool> isLand)
    {
        WorldX = worldX;
        WorldZ = worldZ;
        TileM = MathF.Max(worldX, worldZ) / Across;
        Charted = isLand != null;
        this.towns = towns;
        this.isLand = isLand;
        columns = (int)MathF.Ceiling(worldX / TileM) + 1;
        rows = (int)MathF.Ceiling(worldZ / (TileM * RowShare)) + 1;
        town = new short[columns * rows];
        travel = new float[town.Length];
        land = new bool[town.Length];
        Array.Fill(town, (short)-1);
        Array.Fill(travel, float.MaxValue);

        // Every town spreads outwards until it meets the next one. Water in the way counts several times over. Steps alone cannot
        // tell two towns apart that lie in nearly the same direction, so the straight way counts along with them.
        var open = new Queue<int>();
        var score = new float[town.Length];
        Array.Fill(score, float.MaxValue);
        for (int i = 0; i < towns.Length; i++)
        {
            int at = At(towns[i].X, towns[i].Z);
            if (at < 0) continue;
            float away = Straight(i, at);
            if (away >= travel[at]) continue;
            travel[at] = away;
            score[at] = away * 2f;
            town[at] = (short)i;
            open.Enqueue(at);
        }
        while (open.Count > 0)
        {
            int at = open.Dequeue();
            for (int side = 0; side < 6; side++)
            {
                int next = Next(at, side);
                if (next < 0) continue;
                float far = travel[at] + 1f, straight = Straight(town[at], next);
                if (far + straight >= score[next]) continue;
                far += WaterCost * Wet(at, next);
                if (far + straight >= score[next]) continue;
                score[next] = far + straight;
                travel[next] = far;
                town[next] = town[at];
                open.Enqueue(next);
            }
        }
        for (int i = 0; i < town.Length; i++) land[i] = town[i] >= 0 && HasLand(i);
    }

    /// <summary>The town a tile belongs to, over water too. -1 only on a map without towns.</summary>
    public int TownOf(int tile) => town[tile];

    public bool IsLand(int tile) => land[tile];

    /// <summary>How far a tile is from its town, in tiles.</summary>
    public float TravelTo(int tile) => travel[tile];

    /// <summary>Whether these are the towns it was made for, whoever holds them now.</summary>
    public bool IsFor(List<ControlTown> others)
    {
        if (others.Count != towns.Length) return false;
        for (int i = 0; i < towns.Length; i++)
            if (others[i].X != towns[i].X || others[i].Z != towns[i].Z) return false;
        return true;
    }

    public (float X, float Z) Centre(int tile)
    {
        int row = tile / columns;
        return ((tile % columns + 0.5f * (row & 1)) * TileM - WorldX * 0.5f, row * RowShare * TileM - WorldZ * 0.5f);
    }

    /// <summary>The tile at a place, or -1 off the map.</summary>
    public int At(float x, float z)
    {
        if (!(MathF.Abs(x) <= WorldX * 0.5f && MathF.Abs(z) <= WorldZ * 0.5f)) return -1;
        return Nearest((x + WorldX * 0.5f) / TileM, (z + WorldZ * 0.5f) / TileM, out _);
    }

    /// <summary>The tile on one of the six sides, or -1 off the map.</summary>
    public int Next(int tile, int side)
    {
        int row = tile / columns, column = tile % columns;
        if (side < 2) column += side * 2 - 1;
        else
        {
            column += (row & 1) - (side & 1);
            row += side < 4 ? -1 : 1;
        }
        return column >= 0 && column < columns && row >= 0 && row < rows ? row * columns + column : -1;
    }

    public static (int Width, int Height) PictureSize(float worldX, float worldZ)
    {
        float scale = PicturePx / MathF.Max(worldX, worldZ);
        return (System.Math.Max(1, (int)MathF.Round(worldX * scale)), System.Math.Max(1, (int)MathF.Round(worldZ * scale)));
    }

    /// <summary>For every pixel of the map: its tile, and how far out in it the pixel lies, from 0 in the middle to 62 at the edge.</summary>
    internal (ushort[] Tile, byte[] Rim) Picture()
    {
        if (pixelRim != null) return (pixelTile, pixelRim);
        (int width, int height) = PictureSize(WorldX, WorldZ);
        var tiles = new ushort[width * height];
        var rims = new byte[tiles.Length];
        for (int y = 0; y < height; y++)
        {
            float z = (y + 0.5f) / height * WorldZ;
            for (int x = 0; x < width; x++)
            {
                float at = (x + 0.5f) / width * WorldX;
                int i = y * width + x;
                tiles[i] = (ushort)Nearest(at / TileM, z / TileM, out float rim);
                rims[i] = isLand != null && !isLand(at - WorldX * 0.5f, z - WorldZ * 0.5f) ? Water
                    : (byte)System.Math.Min(Water - 1, (int)(rim * Water));
            }
        }
        pixelTile = tiles;
        pixelRim = rims;
        return (tiles, rims);
    }

    /// <summary>The tile nearest to a place given in tiles from the south-west corner, and how far out in it that place is (1 at its edge).</summary>
    private int Nearest(float x, float z, out float rim)
    {
        float least = float.MaxValue, dx = 0f, dz = 0f;
        int best = 0, low = (int)(z / RowShare);
        for (int row = low; row <= low + 1 && row < rows; row++)
        {
            float shift = 0.5f * (row & 1);
            int column = System.Math.Clamp((int)MathF.Round(x - shift), 0, columns - 1);
            float ax = x - column - shift, az = z - row * RowShare, away = ax * ax + az * az;
            if (away >= least) continue;
            least = away;
            best = row * columns + column;
            dx = MathF.Abs(ax);
            dz = MathF.Abs(az);
        }
        rim = 2f * MathF.Max(dx, 0.5f * dx + RowShare * dz);
        return best;
    }

    private bool HasLand(int tile)
    {
        if (isLand == null) return true;
        (float x, float z) = Centre(tile);
        for (int i = 0; i < 12; i++)
        {
            float angle = i * (MathF.PI / 6f), reach = TileM * ((i & 1) == 0 ? 0.3f : 0.48f);
            if (isLand(x + MathF.Cos(angle) * reach, z + MathF.Sin(angle) * reach)) return true;
        }
        return isLand(x, z);
    }

    private float Straight(int from, int tile)
    {
        (float x, float z) = Centre(tile);
        x -= towns[from].X;
        z -= towns[from].Z;
        return MathF.Sqrt(x * x + z * z) / TileM;
    }

    /// <summary>How much of the way between two tiles is water.</summary>
    private float Wet(int from, int to)
    {
        if (isLand == null) return 0f;
        (float ax, float az) = Centre(from);
        (float bx, float bz) = Centre(to);
        int wet = 0;
        for (int i = 1; i <= 3; i++)
            if (!isLand(ax + (bx - ax) * i * 0.25f, az + (bz - az) * i * 0.25f)) wet++;
        return wet / 3f;
    }
}

/// <summary>
/// Zones of control as one side sees them. A tile is held the more firmly the further it lies from the enemy's tiles, and while a
/// town is being taken its tiles go over one after the other from the enemy's side. No line is worked out between the sides.
/// </summary>
internal sealed class ControlZones
{
    // How firmly a tile is held when it is 0, 1, 2 or more tiles away from the enemy's.
    private static readonly float[] Firm = { 0.24f, 0.63f, 1f };
    private const int Grips = 16, Rims = 64;
    private const byte Far = byte.MaxValue;
    private static readonly Color32 Ours = new Color32(44, 158, 255, 255), Theirs = new Color32(255, 68, 58, 255);

    public readonly ControlTiles Tiles;
    public readonly ControlTown[] Towns;
    private readonly float[] hold;
    private readonly byte[] looks;
    private readonly short[] outposts;

    public ControlZones(ControlTiles tiles, ControlTown[] towns)
    {
        Tiles = tiles;
        Towns = towns;
        var side = new sbyte[tiles.Count];
        for (int i = 0; i < side.Length; i++)
            if (tiles.IsLand(i)) side[i] = towns[tiles.TownOf(i)].Holder;
        byte[] depth = Depth(side);
        if (HandOver(side, depth)) depth = Depth(side);

        hold = new float[side.Length];
        looks = new byte[side.Length];
        outposts = new short[towns.Length];
        Array.Fill(outposts, (short)-1);
        for (int i = 0; i < side.Length; i++)
        {
            if (side[i] == 0) continue;
            int near = System.Math.Min(depth[i], Firm.Length - 1), at = tiles.TownOf(i);
            hold[i] = side[i] * Firm[near];
            float grip = System.Math.Clamp(1f - (tiles.TravelTo(i) - 1.2f) / 4.4f, 0f, 1f) * (0.35f + 0.65f * Firm[near]);
            looks[i] = (byte)(1 + ((side[i] < 0 ? Firm.Length : 0) + near) * Grips + (int)(grip * (Grips - 1) + 0.5f));
            if (near == 0 && side[i] > 0 && towns[at].Holder > 0 && (outposts[at] < 0 || tiles.TravelTo(i) < tiles.TravelTo(outposts[at])))
                outposts[at] = (short)i;
        }
    }

    /// <summary>Whether this is still what these tiles and towns look like.</summary>
    public bool Shows(ControlTiles tiles, List<ControlTown> towns)
    {
        if (!ReferenceEquals(tiles, Tiles) || towns.Count != Towns.Length) return false;
        for (int i = 0; i < Towns.Length; i++)
            if (towns[i].Holder != Towns[i].Holder || towns[i].Taker != Towns[i].Taker || towns[i].Taken != Towns[i].Taken) return false;
        return true;
    }

    /// <summary>Who holds the ground here: 1 firmly this side, -1 firmly the enemy, 0 nobody.</summary>
    public float HoldAt(float x, float z)
    {
        int tile = Tiles.At(x, z);
        return tile < 0 ? 0f : hold[tile];
    }

    /// <summary>
    /// Where the enemy's ground comes nearest to one of our towns by road, with the direction it lies in. False for a town that is
    /// not ours or that nothing threatens.
    /// </summary>
    public bool TryOutpost(int town, out float x, out float z, out float toFoeX, out float toFoeZ)
    {
        x = z = toFoeX = toFoeZ = 0f;
        int tile = outposts[town];
        if (tile < 0) return false;
        (x, z) = Tiles.Centre(tile);
        for (int side = 0; side < 6; side++)
        {
            int next = Tiles.Next(tile, side);
            if (next < 0 || hold[next] >= 0f) continue;
            (float fx, float fz) = Tiles.Centre(next);
            toFoeX += (fx - x) / Tiles.TileM;
            toFoeZ += (fz - z) / Tiles.TileM;
        }
        float length = MathF.Sqrt(toFoeX * toFoeX + toFoeZ * toFoeZ);
        if (length < 0.1f) return false;
        toFoeX /= length;
        toFoeZ /= length;
        return true;
    }

    /// <summary>The nearest place at the edge of the map, on land or at sea, that lies on this side's part of it but not right next to the given one.</summary>
    public bool TryNearestEdge(float x, float z, out float edgeX, out float edgeZ)
    {
        const float inset = 1200f, nearest = 9000f;
        float halfX = Tiles.WorldX * 0.5f - inset, halfZ = Tiles.WorldZ * 0.5f - inset, best = float.MaxValue;
        edgeX = edgeZ = 0f;
        for (int i = 0; i < hold.Length; i++)
        {
            if (Tiles.TownOf(i) < 0 || Towns[Tiles.TownOf(i)].Holder <= 0) continue;
            (float cx, float cz) = Tiles.Centre(i);
            if (MathF.Abs(cx) < halfX - Tiles.TileM && MathF.Abs(cz) < halfZ - Tiles.TileM) continue;
            float away = (cx - x) * (cx - x) + (cz - z) * (cz - z);
            if (away < nearest * nearest || away >= best) continue;
            best = away;
            edgeX = System.Math.Clamp(cx, -halfX, halfX);
            edgeZ = System.Math.Clamp(cz, -halfZ, halfZ);
        }
        return best < float.MaxValue;
    }

    /// <summary>Paints the whole map, south row first. A tile is as big as the grip on it is firm; the enemy's are hollow.</summary>
    public void Paint(Color32[] pixels, float opacity, bool satellite)
    {
        (ushort[] tile, byte[] rim) = Tiles.Picture();
        Color32[] table = Table(opacity / 0.35f, satellite);
        for (int i = 0; i < pixels.Length; i++) pixels[i] = table[looks[tile[i]] * Rims + rim[i]];
    }

    internal Color32[] BuildHexLookup(float strength, bool satellite) => Table(strength, satellite);
    internal byte LookAt(int tileIndex) => tileIndex >= 0 && tileIndex < looks.Length ? looks[tileIndex] : (byte)0;

    private Color32[] Table(float strength, bool satellite)
    {
        var table = new Color32[(1 + 2 * Firm.Length * Grips) * Rims];
        float half = Tiles.TileM * 0.5f * ControlTiles.PictureSize(Tiles.WorldX, Tiles.WorldZ).Width / Tiles.WorldX;
        for (int look = 1; look < table.Length / Rims; look++)
        {
            int kind = (look - 1) / Grips;
            bool foe = kind >= Firm.Length;
            int near = kind % Firm.Length;
            bool frontline = near == 0;
            float grip = (look - 1) % Grips / (Grips - 1f), edge = 1f - Firm[near], size = 0.34f + 0.58f * grip;
            float fill = (satellite ? 0.13f + 0.17f * grip + 0.10f * edge : 0.05f + 0.10f * grip + 0.05f * edge) * strength;
            float line = (satellite ? 0.14f + 0.12f * grip + 0.15f * edge : 0.12f + 0.14f * grip + 0.13f * edge) * strength * (frontline ? 1.35f : 1f);
            Color32 ink = foe ? Theirs : Ours;
            for (int rim = 0; rim < ControlTiles.Water; rim++)
            {
                float at = (rim + 0.5f) / ControlTiles.Water, inside = (size - at) * half;
                float body = System.Math.Clamp(inside + 0.5f, 0f, 1f);
                if (foe) body *= 1f - System.Math.Clamp((size * 0.62f - at) * half + 0.5f, 0f, 1f);
                float a = fill * body + line * System.Math.Clamp(1.3f - MathF.Abs(inside - 1f), 0f, 1f);
                table[look * Rims + rim] = new Color32(ink.r, ink.g, ink.b, (byte)(System.Math.Min(a, 1f) * 255f));
            }
        }
        return table;
    }

    /// <summary>How many tiles each tile is away from the nearest one of the other side, over this side's own ground.</summary>
    private byte[] Depth(sbyte[] side)
    {
        var depth = new byte[side.Length];
        Array.Fill(depth, Far);
        var open = new Queue<int>();
        for (int i = 0; i < side.Length; i++)
        {
            for (int s = 0; side[i] != 0 && s < 6 && depth[i] != 0; s++)
            {
                int next = Tiles.Next(i, s);
                if (next < 0 || side[next] != -side[i]) continue;
                depth[i] = 0;
                open.Enqueue(i);
            }
        }
        while (open.Count > 0)
        {
            int at = open.Dequeue();
            for (int s = 0; s < 6; s++)
            {
                int next = Tiles.Next(at, s);
                if (next < 0 || side[next] != side[at] || depth[next] <= depth[at] + 1) continue;
                depth[next] = (byte)(depth[at] + 1);
                open.Enqueue(next);
            }
        }
        return depth;
    }

    /// <summary>Gives the taker of a town the share of its tiles it has earned so far, the ones nearest to the enemy first.</summary>
    private bool HandOver(sbyte[] side, byte[] depth)
    {
        bool any = false;
        for (int t = 0; t < Towns.Length; t++)
        {
            ControlTown town = Towns[t];
            if (town.Taker == 0 || town.Taker == town.Holder || town.Taken <= 0f) continue;
            int near = Far, far = 0;
            for (int i = 0; i < side.Length; i++)
            {
                if (Tiles.TownOf(i) != t || !Tiles.IsLand(i)) continue;
                near = System.Math.Min(near, depth[i]);
                far = System.Math.Max(far, depth[i]);
            }
            for (int i = 0; i < side.Length; i++)
            {
                if (Tiles.TownOf(i) != t || !Tiles.IsLand(i) || (depth[i] - near + 0.5f) / (far - near + 1f) >= town.Taken) continue;
                side[i] = town.Taker;
                any = true;
            }
        }
        return any;
    }
}
