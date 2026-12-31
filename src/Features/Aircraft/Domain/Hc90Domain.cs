using System;

namespace BoscaliSummer.Features.Airframes.Domain;

internal enum Hc90LiveryKind : byte
{
    Bdf = 0,
    Pala = 1,
}

internal readonly struct Hc90PartSpec
{
    public readonly string Name;
    public readonly string ParentName;
    public readonly float MassKg;
    public readonly float WingArea;
    public readonly float DragArea;
    public readonly float PierceFactor;
    public readonly float BlastFactor;
    public readonly float FireFactor;
    public readonly bool Critical;

    public Hc90PartSpec(
        string name,
        string parentName,
        float massKg,
        float wingArea,
        float dragArea,
        float pierceFactor,
        float blastFactor,
        float fireFactor,
        bool critical = false)
    {
        Name = name;
        ParentName = parentName;
        MassKg = massKg;
        WingArea = wingArea;
        DragArea = dragArea;
        PierceFactor = pierceFactor;
        BlastFactor = blastFactor;
        FireFactor = fireFactor;
        Critical = critical;
    }
}

/// <summary>Pure-C# constants, mass/armor table, livery rules, and flight-envelope math for HC-90 Albatross.</summary>
/// <summary>A weapon mount: the part it stands on (its ring node is "Ring_" + Part) and where it rests, degrees right of the bow.</summary>
internal readonly struct Hc90Mount
{
    public readonly string Part;
    public readonly float RestYawDeg;

    public Hc90Mount(string part, float restYawDeg = 0f)
    {
        Part = part;
        RestYawDeg = restYawDeg;
    }
}

internal static class Hc90Domain
{
    public const string JsonKey = "BS_HC90Albatross";
    public const string DonorKey = "QuadVTOL1";
    public const string Subsystem = "hc90";
    public const string Code = "HC-90";
    public const string UnitName = "HC-90 Albatross";
    public const int PrefabHash = 0x42534839; // "BSH9"

    // Rest bearings match MOUNTS in the kit's hc90_spec.py.
    public static readonly Hc90Mount Ciws = new Hc90Mount("CIWS_StbdFwd", 14f), Laser = new Hc90Mount("HEL_PortFwd"),
        SamMount = new Hc90Mount("RAM_StbdAft", 145f), Cells = new Hc90Mount("VLS_Bridge3");
    public const int CellRounds = 12; // one per hatch on Bridge 3

    // Metres along its run of an unmanned deck shuttle: it drives there, waits, drives back, waits.
    public static float ShuttleAt(float time, float run, int index)
    {
        const float speed = 0.6f, waitS = 25f;
        float leg = run / speed;
        float t = (time + index * 37f) % (2f * (leg + waitS));
        if (t < leg) return t * speed;
        if (t < leg + waitS) return run;
        t -= leg + waitS;
        return t < leg ? run - t * speed : 0f;
    }

    public const float ArmorTier = 1.0f; // mandatory invariant; toughen via per-part ArmorProperties only
    public const float RadarSize = 3.0f;
    public const float ValueCredits = 360f;
    public const float LengthM = 180f;
    public const float WidthM = 178f;
    public const float HeightM = 39.7f;
    public const float EmptyMassKg = 748000f;
    public const float MtowKg = 1000000f;
    public const float MaxSpeedMs = 92f;
    public const float MinSpeedMs = 0f;
    public const float HoverTiltMinAltM = 30f;
    public const float CruiseTiltMaxDeg = 24f;
    public const float SpawnOffsetY = LegStowedM + LegStandM; // spawns standing on its legs
    public const float MaxBusMw = 464f;
    public const float TotalFuelKg = 234000f;
    public const float MaxFuelBurnKgPerSec = 22f; // full hover at 464 MW -> ~2.95 hr on 234 t
    public const float AirStartHeightM = 120f;
    public const float AirStartSpeedMs = 35f;
    public const float WaterlineHeightM = 12.7f;
    public const float MaxSpeedKmh = MaxSpeedMs * 3.6f;

    // Landing legs, from LEG in the kit's design.py. The model's origin is 12.7 m above the pontoon keels.
    public const float LegStowedM = 13.15f;     // origin to the sole of a stowed foot
    public const float LegStrokeM = 7.5f, LegStandM = 5.2f, LegKneelM = 0.8f;
    public const float LegRateMs = 0.9f;        // a free leg
    public const float JackRateMs = 0.3f;       // eight legs carrying the ship: 4 MW lifts 950 t at 0.34 m/s
    public const float TrapezeTravelM = 8f;     // deployed they reach 19.8 m below the origin, stowed 11.8 m
    public const float HoverFloorM = 20f;       // with the legs up the ship comes no lower: room to put them out
    private const float LegLeastM = 1f, BowHingeM = 11.75f, BowRampM = 5.1f, BowRampMaxDeg = 65f;

    /// <summary>True when legs of this stroke can stand the ship level between the lowest and the highest ground under its feet.</summary>
    public static bool LegsReach(float lowY, float highY) => highY - lowY <= 2f * Math.Min(LegStrokeM - LegStandM, LegStandM - LegLeastM);

    /// <summary>Origin height at which the ship stands, or kneels, on this ground.</summary>
    public static float StandAltitude(float lowY, float highY, bool kneel) =>
        LegStowedM + (kneel ? highY + LegKneelM : 0.5f * (lowY + highY) + LegStandM);

    /// <summary>Least climb rate allowed `height` metres above the floor: slows a descent in time, and lifts a ship that is under it.</summary>
    public static float FlareRate(float height) =>
        height <= 0f ? -0.6f * height : -Math.Min((float)Math.Sqrt(1.6f * height), 0.2f * height + 0.15f);

    /// <summary>How far a bow ramp swings down: onto the ground, or as far as it goes. `groundM` is the ground's depth below the origin.</summary>
    public static float BowRampDeg(float groundM)
    {
        float drop = (groundM - BowHingeM - 0.15f) / BowRampM; // its lip is that thick
        return drop >= 1f ? BowRampMaxDeg : Math.Min(BowRampMaxDeg, (float)(Math.Asin(Math.Max(0f, drop)) * 180.0 / Math.PI));
    }

    public static readonly string[] LiveryDisplayNames = { "BDF", "PALA" };
    public static readonly string[] PodNodeNames =
    {
        "Nacelle_L1", "Nacelle_L2", "Nacelle_L3", "Nacelle_L4",
        "Nacelle_R1", "Nacelle_R2", "Nacelle_R3", "Nacelle_R4",
    };

    /// <summary>Core structural AeroParts (masses sum to EmptyMassKg).</summary>
    public static readonly Hc90PartSpec[] ExteriorParts =
    {
        new Hc90PartSpec("BS_HC90Albatross", null, 0f, 0f, 0f, 1.5f, 1.5f, 1.5f, critical: true),
        new Hc90PartSpec("Hull_Mid_L", "BS_HC90Albatross", 65550f, 140f, 18f, 2.2f, 2.0f, 1.8f, critical: true),
        new Hc90PartSpec("Hull_Mid_R", "BS_HC90Albatross", 65550f, 140f, 18f, 2.2f, 2.0f, 1.8f, critical: true),
        new Hc90PartSpec("Hull_Fore_L", "Hull_Mid_L", 24000f, 45f, 8f, 1.6f, 1.6f, 1.4f),
        new Hc90PartSpec("Hull_Fore_R", "Hull_Mid_R", 24000f, 45f, 8f, 1.6f, 1.6f, 1.4f),
        new Hc90PartSpec("Hull_Aft_L", "Hull_Mid_L", 22000f, 40f, 8f, 1.6f, 1.6f, 1.4f),
        new Hc90PartSpec("Hull_Aft_R", "Hull_Mid_R", 22000f, 40f, 8f, 1.6f, 1.6f, 1.4f),
        new Hc90PartSpec("Pontoon_L", "Hull_Mid_L", 14000f, 20f, 6f, 1.8f, 1.8f, 1.4f),
        new Hc90PartSpec("Pontoon_R", "Hull_Mid_R", 14000f, 20f, 6f, 1.8f, 1.8f, 1.4f),
        new Hc90PartSpec("SpineDeck_L", "Hull_Mid_L", 23000f, 110f, 10f, 1.8f, 1.8f, 1.6f),
        new Hc90PartSpec("SpineDeck_R", "Hull_Mid_R", 23000f, 110f, 10f, 1.8f, 1.8f, 1.6f),
        new Hc90PartSpec("BayPad_L1", "Hull_Mid_L", 7000f, 32f, 4f, 1.4f, 1.5f, 1.3f),
        new Hc90PartSpec("BayPad_L2", "Hull_Mid_L", 7000f, 32f, 4f, 1.4f, 1.5f, 1.3f),
        new Hc90PartSpec("BayPad_L3", "Hull_Mid_L", 7000f, 32f, 4f, 1.4f, 1.5f, 1.3f),
        new Hc90PartSpec("BayPad_R1", "Hull_Mid_R", 7000f, 32f, 4f, 1.4f, 1.5f, 1.3f),
        new Hc90PartSpec("BayPad_R2", "Hull_Mid_R", 7000f, 32f, 4f, 1.4f, 1.5f, 1.3f),
        new Hc90PartSpec("BayPad_R3", "Hull_Mid_R", 7000f, 32f, 4f, 1.4f, 1.5f, 1.3f),
        new Hc90PartSpec("Bridge_1", "BS_HC90Albatross", 7250f, 16f, 6f, 1.6f, 1.6f, 1.4f),
        new Hc90PartSpec("Bridge_2", "BS_HC90Albatross", 7250f, 16f, 6f, 1.6f, 1.6f, 1.4f),
        new Hc90PartSpec("Bridge_3", "BS_HC90Albatross", 7250f, 16f, 6f, 1.6f, 1.6f, 1.4f),
        new Hc90PartSpec("Bridge_4", "BS_HC90Albatross", 7250f, 16f, 6f, 1.6f, 1.6f, 1.4f),
        new Hc90PartSpec("Outrigger_L1", "Hull_Mid_L", 10800f, 14f, 5f, 1.5f, 1.5f, 1.4f),
        new Hc90PartSpec("Outrigger_L2", "Hull_Mid_L", 10800f, 14f, 5f, 1.5f, 1.5f, 1.4f),
        new Hc90PartSpec("Outrigger_L3", "Hull_Mid_L", 10800f, 14f, 5f, 1.5f, 1.5f, 1.4f),
        new Hc90PartSpec("Outrigger_L4", "Hull_Mid_L", 10800f, 14f, 5f, 1.5f, 1.5f, 1.4f),
        new Hc90PartSpec("Outrigger_R1", "Hull_Mid_R", 10800f, 14f, 5f, 1.5f, 1.5f, 1.4f),
        new Hc90PartSpec("Outrigger_R2", "Hull_Mid_R", 10800f, 14f, 5f, 1.5f, 1.5f, 1.4f),
        new Hc90PartSpec("Outrigger_R3", "Hull_Mid_R", 10800f, 14f, 5f, 1.5f, 1.5f, 1.4f),
        new Hc90PartSpec("Outrigger_R4", "Hull_Mid_R", 10800f, 14f, 5f, 1.5f, 1.5f, 1.4f),
        new Hc90PartSpec("Nacelle_L1", "Outrigger_L1", 27000f, 8f, 6f, 1.8f, 1.6f, 1.5f),
        new Hc90PartSpec("Nacelle_L2", "Outrigger_L2", 27000f, 8f, 6f, 1.8f, 1.6f, 1.5f),
        new Hc90PartSpec("Nacelle_L3", "Outrigger_L3", 27000f, 8f, 6f, 1.8f, 1.6f, 1.5f),
        new Hc90PartSpec("Nacelle_L4", "Outrigger_L4", 27000f, 8f, 6f, 1.8f, 1.6f, 1.5f),
        new Hc90PartSpec("Nacelle_R1", "Outrigger_R1", 27000f, 8f, 6f, 1.8f, 1.6f, 1.5f),
        new Hc90PartSpec("Nacelle_R2", "Outrigger_R2", 27000f, 8f, 6f, 1.8f, 1.6f, 1.5f),
        new Hc90PartSpec("Nacelle_R3", "Outrigger_R3", 27000f, 8f, 6f, 1.8f, 1.6f, 1.5f),
        new Hc90PartSpec("Nacelle_R4", "Outrigger_R4", 27000f, 8f, 6f, 1.8f, 1.6f, 1.5f),
        new Hc90PartSpec("Island_Port", "Hull_Mid_L", 22000f, 10f, 8f, 2.5f, 2.2f, 2.0f, critical: true),
        new Hc90PartSpec("VentralHangar", "BS_HC90Albatross", 9400f, 18f, 6f, 1.8f, 1.8f, 1.5f),
        new Hc90PartSpec("VentralDoor_L", "VentralHangar", 1600f, 6f, 2f, 1.2f, 1.2f, 1.2f),
        new Hc90PartSpec("VentralDoor_R", "VentralHangar", 1600f, 6f, 2f, 1.2f, 1.2f, 1.2f),
        new Hc90PartSpec("LaunchRail_L", "Bridge_1", 1600f, 2f, 1f, 1.2f, 1.2f, 1.2f),
        new Hc90PartSpec("LaunchRail_R", "Bridge_1", 1600f, 2f, 1f, 1.2f, 1.2f, 1.2f),
        new Hc90PartSpec("Trapeze_L", "Hull_Mid_L", 1500f, 1f, 1f, 1.2f, 1.2f, 1.2f),
        new Hc90PartSpec("Trapeze_R", "Hull_Mid_R", 1500f, 1f, 1f, 1.2f, 1.2f, 1.2f),
        new Hc90PartSpec("DockBullet_Bridge4", "Bridge_4", 1200f, 1f, 1f, 1.2f, 1.2f, 1.2f),
        new Hc90PartSpec("BoardingRamp_Fwd_L", "Hull_Fore_L", 1500f, 2f, 1f, 1.2f, 1.2f, 1.2f),
        new Hc90PartSpec("BoardingRamp_Fwd_R", "Hull_Fore_R", 1500f, 2f, 1f, 1.2f, 1.2f, 1.2f),
        new Hc90PartSpec("BoardingRamp_Aft_L", "Hull_Aft_L", 1800f, 2f, 1f, 1.2f, 1.2f, 1.2f),
        new Hc90PartSpec("BoardingRamp_Aft_R", "Hull_Aft_R", 1800f, 2f, 1f, 1.2f, 1.2f, 1.2f),
        new Hc90PartSpec("CIWS_StbdFwd", "Hull_Fore_R", 6500f, 1f, 2f, 1.6f, 1.5f, 1.4f),
        new Hc90PartSpec("HEL_PortFwd", "Island_Port", 5200f, 1f, 2f, 1.5f, 1.4f, 1.4f),
        new Hc90PartSpec("RAM_StbdAft", "Hull_Aft_R", 4500f, 1f, 2f, 1.4f, 1.4f, 1.4f),
        new Hc90PartSpec("VLS_Bridge3", "Bridge_3", 8500f, 2f, 2f, 1.8f, 1.6f, 1.5f),
        new Hc90PartSpec("Crane_Bridge3", "Bridge_3", 4200f, 1f, 2f, 1.3f, 1.3f, 1.2f),
    };

    public static float TotalPartMassKg()
    {
        float sum = 0f;
        for (int i = 0; i < ExteriorParts.Length; i++) sum += ExteriorParts[i].MassKg;
        return sum;
    }

    /// <summary>Two-skin rule: strictly BDF or PALA exterior Basecolor sheets.</summary>
    public static Hc90LiveryKind ResolveLivery(string factionName, string liveryName)
    {
        if (!string.IsNullOrEmpty(liveryName))
        {
            if (liveryName.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0) return Hc90LiveryKind.Pala;
            if (liveryName.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0) return Hc90LiveryKind.Bdf;
        }
        if (!string.IsNullOrEmpty(factionName) &&
            factionName.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0)
            return Hc90LiveryKind.Pala;
        return Hc90LiveryKind.Bdf;
    }

    /// <summary>
    /// Forward tilt-rotor schedule: locked at 0 deg below 30 m AGL or in hover-lock; smoothly ramps
    /// 0 -> 24 deg between 18 m/s and 72 m/s horizontal airspeed.
    /// </summary>
    public static float ComputeTargetTiltDeg(float speedMs, float aglM, bool hoverLocked)
    {
        if (hoverLocked || aglM < HoverTiltMinAltM) return 0f;
        if (speedMs <= 18f) return 0f;
        float t = (speedMs - 18f) / (72f - 18f);
        if (t >= 1f) return CruiseTiltMaxDeg;
        // smoothstep
        return CruiseTiltMaxDeg * t * t * (3f - 2f * t);
    }

    /// <summary>OEI HVDC ring bus power fraction from the 8 coaxial pod health values (each 0..1).</summary>
    public static float ComputeBusPowerFraction(float[] podHealth)
    {
        if (podHealth == null || podHealth.Length == 0) return 1f;
        int count = podHealth.Length;
        float sum = 0f;
        for (int i = 0; i < count; i++)
        {
            float h = podHealth[i];
            if (h < 0f) h = 0f;
            else if (h > 1f) h = 1f;
            sum += h;
        }
        float avg = sum / count;
        return avg < 0.05f ? 0f : avg;
    }

    /// <summary>
    /// Turbine-electric fuel burn (kg/s) across the 8x58 MW HVDC ring bus:
    /// ~22 kg/s full hover (~2.95 hr on 234 t), ~11 kg/s compound cruise (~5.9 hr),
    /// ~2.2 kg/s idle afloat, 0 when busMw &lt;= 0.
    /// </summary>
    public static float ComputeFuelBurnKgPerSec(float busMw, float throttle01, float flatSpeedMs, bool afloat)
    {
        if (busMw <= 0f) return 0f;
        float busFrac = busMw / MaxBusMw;
        if (busFrac <= 0f) return 0f;
        if (busFrac > 1f) busFrac = 1f;
        float thr = throttle01 < 0f ? 0f : throttle01 > 1f ? 1f : throttle01;
        if (afloat && thr < 0.08f) return MaxFuelBurnKgPerSec * 0.10f * busFrac;

        // Induced rotor power drops smoothly from hover (1.0) to compound cruise (0.50 by 65 m/s).
        float speed01 = flatSpeedMs <= 0f ? 0f : flatSpeedMs >= 65f ? 1f : flatSpeedMs / 65f;
        float powerCurve = 1f - 0.50f * speed01 * speed01 * (3f - 2f * speed01);
        float demand = 0.30f + 0.70f * thr;
        return MaxFuelBurnKgPerSec * busFrac * demand * powerCurve;
    }

    /// <summary>
    /// Evaluates water vs terrain beneath the keel in global Y (sea level defaults to 0 m)
    /// so high-elevation land never reports Afloat or clamps hold altitude underground.
    /// </summary>
    public static void ComputeSurfaceEnvelope(
        float globalY,
        float radarAltM,
        float flatSpeedMs,
        out float groundY,
        out bool overWater,
        out float submergenceM,
        out bool afloat,
        out float minHoldAltM,
        float seaLevelGlobalY = 0f)
    {
        float agl = radarAltM > 0f ? radarAltM : 0f;
        groundY = globalY - agl;
        overWater = groundY <= seaLevelGlobalY + 0.5f;
        float hullDraftY = globalY - WaterlineHeightM;
        submergenceM = overWater ? (seaLevelGlobalY - hullDraftY) : 0f; // floats at 1.15 m draft, the hull form's own waterline
        afloat = overWater && submergenceM > 0f && flatSpeedMs < 22f;
        float waterMin = seaLevelGlobalY + WaterlineHeightM - 1.6f;
        float terrainMin = groundY + HoverFloorM;
        minHoldAltM = overWater ? waterMin : terrainMin;
    }

    /// <summary>Smooth clamped buoyant + damping upward acceleration (m/s^2) for amphibious ocean landings.</summary>
    public static float ComputeBuoyancyAccel(float submergenceM, float verticalVelMs)
    {
        if (submergenceM <= 0f) return 0f;
        float spring = submergenceM * 8.5f;
        float damp = -verticalVelMs * 3.8f;
        float net = spring + damp;
        if (net < 0f) return 0f;
        return net > 22f ? 22f : net;
    }

    /// <summary>Admit HC-90 on large land airbases hosting CargoJet1, Darkreach, or QuadVTOL1 (never ship hangars).</summary>
    public static bool IsHangarHostKey(string key) =>
        string.Equals(key, "CargoJet1", StringComparison.Ordinal) ||
        string.Equals(key, "Darkreach", StringComparison.Ordinal) ||
        string.Equals(key, "QuadVTOL1", StringComparison.Ordinal);

    // Captive deck. The box holds both spine decks and all six pads, in metres from the hull origin on the deck's centre.
    public const float ClampCloseThrottle = 0.1f, ClampReleaseThrottle = 0.3f, ClampMaxSlipMs = 4f, ClampSettleS = 0.2f; // at once, as RAST does: a headwind slides a light aircraft off its spot within a second

    public static bool OverDeck(float x, float y, float z) =>
        x > -55f && x < 55f && z > -84f && z < 76f && y > -1f && y < 10f;

    public const float RestockS = 60f, RestockRangeM = 4000f; // a new fighter comes up the bow ramp this often while kneeling at a friendly airfield

    // Embarked fighters, one on a carriage on each starboard pad. Layout as in the kit's hc90_deck_plan.py; metres in the ship's frame.
    public const int WingBerths = 3;
    public const string WingFighterKey = "SmallFighter1"; // FS-20 Vortex: fits the pads, and can come back to land upright
    public const float BerthSideM = 40f, LaneSideM = 24f, CatapultFromM = -62f, CatapultToM = 64f, CatapultAccel = 22f;
    private const float InboardS = 9f, TurnS = 5f, HoldS = 2f, BackMs = 5f, ReturnMs = 8f, BackAtBerthS = 6f;

    public static float CatapultS => (float)Math.Sqrt(2f * (CatapultToM - CatapultFromM) / CatapultAccel);
    public static float CatapultSpeedMs => CatapultAccel * CatapultS;
    /// <summary>Seconds from the order until the catapult fires, for a berth `berthFwd` metres ahead of the ship's origin.</summary>
    public static float WingFireS(float berthFwd) => InboardS + TurnS + Math.Abs(berthFwd - CatapultFromM) / BackMs + 1f + HoldS;
    public static float WingReleaseS(float berthFwd) => WingFireS(berthFwd) + CatapultS;
    public static float WingCycleS(float berthFwd) => WingReleaseS(berthFwd) + 1f + Math.Abs(CatapultToM - berthFwd) / ReturnMs + BackAtBerthS;

    /// <summary>Where a carriage is `t` seconds after the launch order: in along the pad track, round on the turntable, back down the
    /// lane, off the catapult, and home empty. `yaw` is the fighter's nose: -90 inboard, 0 forward.</summary>
    public static void WingRide(float t, float berthFwd, out float side, out float fwd, out float yaw)
    {
        float fire = WingFireS(berthFwd), release = WingReleaseS(berthFwd), backS = fire - HoldS - InboardS - TurnS;
        side = LaneSideM;
        fwd = berthFwd;
        yaw = 0f;
        if (t < InboardS + TurnS)
        {
            side = BerthSideM + (LaneSideM - BerthSideM) * Ease(t / InboardS);
            yaw = -90f + 90f * Ease((t - InboardS) / TurnS);
        }
        else if (t < fire) fwd = berthFwd + (CatapultFromM - berthFwd) * Ease((t - InboardS - TurnS) / backS);
        else if (t < release) fwd = CatapultFromM + 0.5f * CatapultAccel * (t - fire) * (t - fire);
        else
        {
            float home = Math.Abs(CatapultToM - berthFwd) / ReturnMs;
            fwd = CatapultToM + (berthFwd - CatapultToM) * Ease((t - release - 1f) / home);
            float last = Ease((t - release - 1f - home) / BackAtBerthS);
            side = LaneSideM + (BerthSideM - LaneSideM) * last;
            yaw = -90f * last;
        }
    }

    private static float Ease(float k) => k <= 0f ? 0f : k >= 1f ? 1f : k * k * (3f - 2f * k);

    public const float RotorKeepOutM = 17.5f;      // 16 m blades plus room for a missile and its fins
    public const float RotorHalfGapM = 5.75f;

    /// <summary>True when a shot from (x, y, z) along (dx, dy, dz), both in a pod's own frame, goes through one of its two rotors.</summary>
    public static bool CrossesRotor(float x, float y, float z, float dx, float dy, float dz)
    {
        for (int side = -1; side <= 1; side += 2)
        {
            float rise = side * RotorHalfGapM - y;
            if (dy * rise <= 0f) continue; // level with the disc, or going away from it
            float t = rise / dy, hx = x + dx * t, hz = z + dz * t;
            if (hx * hx + hz * hz < RotorKeepOutM * RotorKeepOutM) return true;
        }
        return false;
    }
}
