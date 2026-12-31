using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.World.Domain;

/// <summary>One funnel hanging under a severe storm; X and Z are world metres, Grown runs 0..1..0 over its life.</summary>
internal struct Tornado
{
    public float X, Z, Base;
    public float TopRadius, FootRadius;
    public float Grown, Seed;

    // Reaches the ground halfway through its growth; only then does it raise dust or spray.
    public float Tip => 1f - WeatherMath.Smoothstep(0f, 0.5f, Grown);
    public float Debris => WeatherMath.Smoothstep(0.45f, 0.85f, Grown);
}

/// <summary>
/// Says which severe storms carry a tornado right now, and where. It follows from the storm and the mission clock alone,
/// so every player sees the same one with nothing sent.
/// </summary>
internal static class Tornadoes
{
    public const float Period = 900f, Growth = 80f, RopeOut = 110f;
    private const float LatticeChance = 0.4f, MinStrength = 0.75f;

    /// <summary>The tornado under <paramref name="cell"/>, if it has one. The downwind vector is the prevailing wind's.</summary>
    public static bool TryCell(in StormCell cell, in TapeFrame frame, float downwindX, float downwindZ, float time, out Tornado tornado)
    {
        tornado = default;
        if (!cell.Severe || cell.Strength < MinStrength) return false;
        bool setPiece = cell.Gx == int.MaxValue;
        // Storms scattered by the lattice carry one now and then; a set-piece supercell always does.
        if (!setPiece && WeatherMath.Hash01(cell.Seed, 51) >= LatticeChance) return false;

        // A set-piece starts mature: whoever calls one up sees its tornado, not a quarter hour of waiting.
        float clock = time + (setPiece ? 0.2f : WeatherMath.Hash01(cell.Seed, 52)) * Period;
        int cycle = (int)Math.Floor(clock / Period);
        float age = clock - cycle * Period;
        float life = Period * WeatherMath.HashRange(cell.Seed, 53, cycle, 0, 0.6f, 0.85f);
        if (age >= life) return false;
        float grown = WeatherMath.Smoothstep(0f, Growth, age) * (1f - WeatherMath.Smoothstep(life - RopeOut, life, age));
        if (grown <= 0.01f) return false;

        // Under the updraught on the storm's rear right flank, out of its rain, wandering a little.
        float back = cell.Radius * WeatherMath.HashRange(cell.Seed, 54, cycle, 0, 1.45f, 1.8f);
        float side = cell.Radius * WeatherMath.HashRange(cell.Seed, 55, cycle, 0, 0.55f, 0.95f);
        float phase = cell.Seed % 628u * 0.01f;
        back += 260f * (float)Math.Sin(time * 0.011f + phase);
        side += 260f * (float)Math.Sin(time * 0.0083f + 2f * phase);
        frame.FromTape(cell.X, cell.Z, out float x, out float z);
        tornado.X = x - downwindX * back - downwindZ * side;
        tornado.Z = z - downwindZ * back + downwindX * side;
        tornado.Base = cell.Base;
        // From a thin rope to a wedge.
        float girth = WeatherMath.HashRange(cell.Seed, 56, cycle, 0, 0f, 1f);
        tornado.TopRadius = Scalar.Lerp(170f, 420f, girth);
        tornado.FootRadius = Scalar.Lerp(26f, 110f, girth);
        tornado.Grown = grown;
        tornado.Seed = phase;
        return true;
    }
}
