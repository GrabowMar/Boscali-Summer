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
    public float LifeS;               // tracers burn out, shells destroy themselves: past RangeM, drag counted in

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
        RoundKg = 0.19f, RoundCost = 0.0006f, ImpulseNs = 233f, TracerSize = 0.7f, LifeS = 5.2f,
    };

    public static readonly GroundGun At86Dp57 = new GroundGun
    {
        Key = "WI_BS_AT86_DP57", Name = "57mm Dual-Purpose Gun", ShortName = "57MM",
        Description = "Quick-firing 57 mm gun with airburst shells, 200 rounds a minute against aircraft, vehicles and buildings.",
        VelocityMs = 1025f, RangeM = 5500f, RateRpm = 200f, Rounds = 400, SpreadMs = 1f, Drag = 0.22f,
        Pierce = 75f, Blast = 9f, ArmorTier = 2.6f,
        AntiSurface = 0.55f, AntiAir = 0.65f, AntiMissile = 0.25f, MaxTargetSpeedMs = 480f,
        RoundKg = 6.1f, RoundCost = 0.004f, ImpulseNs = 3100f, TracerSize = 1f, LifeS = 12f,
    };

    public static readonly GroundGun Od14Auto30 = new GroundGun
    {
        Key = "WI_BS_OD14_Auto30", Name = "Twin 30mm Heavy Autocannon", ShortName = "30MM x2",
        Description = "Twin-barrel 30 mm pop-up bastion autocannon: 480 rounds at 300 rpm for beachhead defense and C-UAS.",
        VelocityMs = 835f, RangeM = 2800f, RateRpm = 300f, Rounds = 480, SpreadMs = 1.8f, Drag = 0.34f,
        Pierce = 42f, Blast = 3.8f, ArmorTier = 2.0f,
        AntiSurface = 0.55f, AntiAir = 0.65f, AntiMissile = 0.25f, MaxTargetSpeedMs = 380f,
        RoundKg = 0.242f, RoundCost = 0.0008f, ImpulseNs = 195f, TracerSize = 0.72f, LifeS = 6.8f,
    };

    public static readonly GroundGun Ex3Auto20 = new GroundGun
    {
        Key = "WI_BS_EX3_Auto20", Name = "20mm Rotary Autocannon", ShortName = "20MM",
        Description = "Compact 20x102 mm revolver autocannon: 500 linked rounds at 1200 rpm for nimble exo-mech fire support.",
        VelocityMs = 1010f, RangeM = 2500f, RateRpm = 1200f, Rounds = 500, SpreadMs = 1.6f, Drag = 0.36f,
        Pierce = 34f, Blast = 1.8f, ArmorTier = 1.6f,
        // Kept under 0.35 against missiles so unit control waits for the player's LMB trigger.
        AntiSurface = 0.45f, AntiAir = 0.50f, AntiMissile = 0.20f, MaxTargetSpeedMs = 360f,
        RoundKg = 0.26f, RoundCost = 0.0005f, ImpulseNs = 137.5f, TracerSize = 0.65f, LifeS = 4.6f,
    };
}

// The destroyer's railgun on one of our mounts, in the game's own terms: a slug that flies flat and fast.
internal sealed class GroundRailgun
{
    public string Key;                // name of its private WeaponInfo, one for all mounts of the kind
    public string Name, ShortName, Description;
    public float VelocityMs, RateRpm, MinRangeM, MaxRangeM, SpreadMs, LifeS, ImpulseNs;
    public int Rounds;                // a mount
    public float Drag;                // no more than this, whatever the donor's has
    public float Pierce, Blast, ArmorTier, AntiSurface; // and no less than this

    public float IntervalS => 60f / RateRpm;
}

internal static class GroundRailguns
{
    public static readonly GroundRailgun Kolos = new GroundRailgun
    {
        Key = "WI_BS_Kolos_Railgun155", Name = "Twin 155mm Railgun", ShortName = "155MM RAIL",
        Description = "Twin 155mm naval electromagnetic railgun turret derived from the Dynamo-class destroyer. " +
            "Fires Mach 7 hypersonic slugs out to 45 km capable of defeating the heaviest armor.",
        VelocityMs = 2380f, RateRpm = 24f, MinRangeM = 50f, MaxRangeM = 45000f, SpreadMs = 0.08f, LifeS = 35f,
        ImpulseNs = 150000f, Rounds = 120, Drag = 0.025f,
        Pierce = 3000f, Blast = 20f, ArmorTier = 9f, AntiSurface = 0.85f,
    };

    public static readonly GroundRailgun At86 = new GroundRailgun
    {
        Key = "WI_BS_AT86_Railgun155", Name = "155mm Railgun", ShortName = "155MM RAIL",
        Description = "Single 155mm electromagnetic railgun on its own car. Twelve Mach 7 slugs a minute, out to 45 km, on what it sees.",
        // No kick: it stands 20 m behind the unit's root, where the game would turn the whole train with it.
        VelocityMs = 2380f, RateRpm = 12f, MinRangeM = 50f, MaxRangeM = 45000f, SpreadMs = 0.08f, LifeS = 35f,
        ImpulseNs = 0f, Rounds = 60, Drag = 0.025f,
        Pierce = 3000f, Blast = 20f, ArmorTier = 9f, AntiSurface = 0.85f,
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
