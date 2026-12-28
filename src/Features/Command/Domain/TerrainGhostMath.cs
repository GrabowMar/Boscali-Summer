using System;
using System.Runtime.InteropServices;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Command.Domain;

internal static class GhostCockpitMath
{
    internal const int PreferredLayer = 3;
    internal const float FarthestMetres = 15000f;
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

[StructLayout(LayoutKind.Sequential)]
internal struct GhostVertex
{
    public float X, Y, Z;
    public byte R, G, B, A;
}

internal readonly struct GhostTint
{
    public readonly byte R, G, B;
    public GhostTint(byte r, byte g, byte b) { R = r; G = g; B = b; }
}

/// <summary>
/// Pure maths for the terrain ghost grid seen from the cockpit: line heights around the aircraft, fading by distance and
/// horizon, and the caution colour for ground near or above you.
/// </summary>
internal static class TerrainGhostGrid
{
    internal const int Cells = 64;
    internal const float CellMetres = 320f;
    internal const float Radius = Cells * CellMetres * .5f;
    internal const int Side = Cells + 1;
    internal const int Nodes = Side * Side;
    internal const int VertexCount = 2 * Nodes;
    internal const int IndexCount = 4 * Cells * Side;
    internal const float BaseAlpha = .16f;
    internal const float FadeStart = .6f;
    internal const float NearMetres = 300f;
    internal const float CautionClearance = 150f;
    internal const float CautionBoost = 2f;
    internal const float SeaStrength = .3f;
    internal const float HorizonFloor = .25f;
    internal const float ThinHalfFrom = 4000f, ThinHalfTo = 5000f, ThinQuarterFrom = 7000f, ThinQuarterTo = 8000f;
    internal const int SeaLineEvery = 4;
    private const float SeaTolerance = .01f;
    private const float HorizonFloorSlope = .0174551f, HorizonFullSlope = .1405408f;

    internal static int[] BuildIndices()
    {
        var indices = new int[IndexCount];
        int at = 0;
        for (int family = 0; family < 2; family++)
        for (int line = 0; line < Side; line++)
        for (int k = 0; k < Cells; k++)
        {
            int first = family * Nodes + line * Side + k;
            indices[at++] = first;
            indices[at++] = first + 1;
        }
        return indices;
    }

    internal static float HorizonFactor(float below, float flatMetres)
    {
        if (!(below > HorizonFloorSlope * flatMetres)) return HorizonFloor;
        if (below >= HorizonFullSlope * flatMetres) return 1f;
        float t = (below / flatMetres - HorizonFloorSlope) / (HorizonFullSlope - HorizonFloorSlope);
        return HorizonFloor + (1f - HorizonFloor) * t;
    }

    internal static float LineThinning(int number, float metres)
    {
        int mod = ((number % 4) + 4) % 4;
        if (mod == 0) return 1f;
        return mod == 2 ? 1f - Smooth((metres - ThinQuarterFrom) / (ThinQuarterTo - ThinQuarterFrom)) : 1f - Smooth((metres - ThinHalfFrom) / (ThinHalfTo - ThinHalfFrom));
    }

    internal static void Snap(float globalX, float globalZ, out int cellX, out int cellZ)
    {
        cellX = (int)MathF.Floor(globalX / CellMetres + .5f);
        cellZ = (int)MathF.Floor(globalZ / CellMetres + .5f);
    }

    internal static float Anchor(int cell) => cell * CellMetres;

    internal static void FillHeights(TerrainHeightField field, int cellX, int cellZ, GhostVertex[] vertices)
    {
        float anchorX = Anchor(cellX), anchorZ = Anchor(cellZ);
        for (int j = 0; j < Side; j++)
        for (int i = 0; i < Side; i++)
        {
            float x = (i - Cells / 2) * CellMetres, z = (j - Cells / 2) * CellMetres;
            float y = field.IsLand(anchorX + x, anchorZ + z) ? field.Sample(anchorX + x, anchorZ + z) : field.SeaLevel;
            ref GhostVertex along = ref vertices[j * Side + i];
            ref GhostVertex across = ref vertices[Nodes + i * Side + j];
            along.X = across.X = x;
            along.Y = across.Y = y;
            along.Z = across.Z = z;
        }
    }

    internal static int FillColours(int cellX, int cellZ, float planeX, float planeY, float planeZ, float strength,
        GhostTint ink, GhostTint caution, float seaLevel, GhostVertex[] vertices)
    {
        float eyeX = planeX - Anchor(cellX), eyeZ = planeZ - Anchor(cellZ);
        float level = Math.Min(Math.Max(strength, 0f), 1f) * BaseAlpha;
        float glowAbove = planeY - CautionClearance, radiusSquared = Radius * Radius, seaTop = seaLevel + SeaTolerance;
        int glowing = 0;

        for (int j = 0; j < Side; j++)
        {
            int numberZ = cellZ + j - Cells / 2;
            float seaZ = SeaShare(numberZ);
            for (int i = 0; i < Side; i++)
            {
                ref GhostVertex along = ref vertices[j * Side + i];
                ref GhostVertex across = ref vertices[Nodes + i * Side + j];
                int numberX = cellX + i - Cells / 2;
                float dx = along.X - eyeX, dz = along.Z - eyeZ, flat = dx * dx + dz * dz, alphaZ = 0f, alphaX = 0f;
                bool glow = along.Y > glowAbove;
                if (flat < radiusSquared)
                {
                    bool sea = along.Y <= seaTop;
                    float keepZ = sea ? seaZ : 1f, keepX = sea ? SeaShare(numberX) : 1f;
                    if (keepZ > 0f || keepX > 0f)
                    {
                        float dy = along.Y - planeY, away = MathF.Sqrt(flat);
                        float edge = 1f - Smooth((away / Radius - FadeStart) / (1f - FadeStart));
                        float near = Smooth(MathF.Sqrt(flat + dy * dy) / NearMetres);
                        float horizon = glow ? 0f : HorizonFactor(-dy, away);
                        alphaZ = level * edge * near * keepZ * (glow ? CautionBoost : horizon * LineThinning(numberZ, away));
                        alphaX = level * edge * near * keepX * (glow ? CautionBoost : horizon * LineThinning(numberX, away));
                    }
                }
                GhostTint tint = glow ? caution : ink;
                along.R = across.R = tint.R;
                along.G = across.G = tint.G;
                along.B = across.B = tint.B;
                along.A = (byte)(Math.Min(alphaZ, 1f) * 255f + .5f);
                across.A = (byte)(Math.Min(alphaX, 1f) * 255f + .5f);
                if (glow) glowing += (along.A > 0 ? 1 : 0) + (across.A > 0 ? 1 : 0);
            }
        }
        return glowing;
    }

    private static float SeaShare(int number) => ((number % SeaLineEvery) + SeaLineEvery) % SeaLineEvery == 0 ? SeaStrength : 0f;

    private static float Smooth(float t) => Scalar.SmoothStep(0f, 1f, t);
}
