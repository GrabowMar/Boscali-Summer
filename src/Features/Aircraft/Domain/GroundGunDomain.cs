using System;

namespace BoscaliSummer.Features.Airframes.Domain;

// A main gun of another calibre than the donor's, in the game's own terms (WeaponInfo and Gun). The donor's effects, sounds and
// icon stay. The robodog's 12.7 mm (pierce 24, blast 0.6, tier 0.6) and the stock 30 mm are its neighbours below and above.
internal sealed class GroundGun
{
    public string Key;                // name of its private WeaponInfo
    public string Name, ShortName, Description;
    public float VelocityMs, RangeM;
    public float RateRpm;             // of the whole mount; its barrels fire in turn
    public int Rounds;                // one belt, no reload: it rearms like every other vehicle
    public float SpreadMs;            // sideways, on top of the muzzle velocity: 1 m/s at 1000 m/s is a metre at a kilometre
    public float Drag;
    public float Pierce, Blast;
    public float ArmorTier;           // the armour tier up to which the AI thinks it worth firing
    public float AntiSurface, AntiAir, AntiMissile;
    public float MaxTargetSpeedMs;
    public float RoundKg, RoundCost;
    public float ImpulseNs;           // recoil of one round
    public float TracerSize;
    public float LifeS;               // tracers burn out, shells destroy themselves

    public float IntervalS => 60f / RateRpm;
}

internal static class GroundGuns
{
    public static readonly GroundGun Tk79Hmg = new GroundGun
    {
        Key = "WI_BS_TK79_HMG145", Name = "14.5mm Machine Gun", ShortName = "14.5MM",
        Description = "Heavy machine gun on a pedestal mount: 300 rounds against light vehicles, helicopters and drones.",
        VelocityMs = 976f, RangeM = 2000f, RateRpm = 600f, Rounds = 300, SpreadMs = 1.6f, Drag = 0.38f,
        Pierce = 36f, Blast = 0.8f, ArmorTier = 1.2f,
        AntiSurface = 0.40f, AntiAir = 0.35f, AntiMissile = 0.10f, MaxTargetSpeedMs = 240f,
        RoundKg = 0.064f, RoundCost = 0.0003f, ImpulseNs = 83f, TracerSize = 0.6f, LifeS = 3.2f,
    };

    public static readonly GroundGun Kr375Twin23 = new GroundGun
    {
        Key = "WI_BS_KR375_Twin23", Name = "Twin 23mm Autocannon", ShortName = "23MM x2",
        Description = "Two 23 mm guns side by side, 2000 rounds a minute between them: a wall of fire against anything that flies low.",
        VelocityMs = 970f, RangeM = 2500f, RateRpm = 2000f, Rounds = 1200, SpreadMs = 2.4f, Drag = 0.42f,
        Pierce = 42f, Blast = 2.4f, ArmorTier = 1.6f,
        // Under 0.35 against missiles: at that, unit control takes a fast short-ranged gun for point defence and fires it by itself.
        AntiSurface = 0.35f, AntiAir = 0.70f, AntiMissile = 0.25f, MaxTargetSpeedMs = 420f,
        RoundKg = 0.19f, RoundCost = 0.0006f, ImpulseNs = 233f, TracerSize = 0.7f, LifeS = 4.5f,
    };
}

// How low a gun may point where part of its own vehicle stands in the way (a cab, a leg): inside a sector it stops at the
// sector's own limit, and over a few degrees on either side it is led up to it, because a turret traverses faster than it elevates.
internal readonly struct GroundGunSector
{
    public const float LeadDeg = 12f;
    public readonly float CentreDeg, HalfDeg, MinElevationDeg;

    public GroundGunSector(float centreDeg, float halfDeg, float minElevationDeg)
    {
        CentreDeg = centreDeg;
        HalfDeg = halfDeg;
        MinElevationDeg = minElevationDeg;
    }

    // The lowest elevation at this traverse angle (0 = ahead, clockwise) for a gun that may reach `free` elsewhere.
    public static float Limit(float traverseDeg, float free, GroundGunSector[] sectors)
    {
        float lowest = free;
        if (sectors == null) return lowest;
        for (int i = 0; i < sectors.Length; i++)
        {
            float off = Math.Abs(traverseDeg - sectors[i].CentreDeg) % 360f;
            if (off > 180f) off = 360f - off;
            float inside = 1f - (off - sectors[i].HalfDeg) / LeadDeg;
            if (inside <= 0f) continue;
            float limit = inside >= 1f ? sectors[i].MinElevationDeg : free + (sectors[i].MinElevationDeg - free) * inside;
            if (limit > lowest) lowest = limit;
        }
        return lowest;
    }
}
