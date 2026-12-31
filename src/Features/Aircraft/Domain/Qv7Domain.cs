using System;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>What the QV-7 is doing between the pad and level flight. Upright forward is the belly side.</summary>
internal enum Qv7Phase : byte { Stand, Rise, TipOver, Cruise, PitchUp, Descend }

// QV-7 Lancehead: an uncrewed interceptor that stands on its tail. Four propellers at the tips of an X of pylons lift it, tip it
// over and push it on; a turbine in the tail feeds their motors and leaves its exhaust at the end of the boom.
// Numbers from the design (nomodkit mods/boscalisummer/docs/design/qv7-lancehead). Model origin: in the hull's axis; nose +Z in flight.
internal static class Qv7Domain
{
    public const string JsonKey = "BS_QV7Lancehead";
    public const string Code = "QV-7";
    public const string UnitName = "QV-7 Lancehead";
    public const string Subsystem = "qv7";
    public const string DonorKey = "UCAV1";
    public const string EngineDonorKey = "CargoJet1";
    public const string HangarHostKey = "CargoJet1"; // it starts on the apron in front of a large hangar: upright it fits in none
    public const int PrefabHash = 0x42535137; // "BSQ7"

    public const string BundleName = "BoscaliSummer.QV7Lancehead.qv7.bundle";
    public const string InternalsBundleName = "BoscaliSummer.QV7Lancehead.internals.bundle";
    public const string MapIconAsset = "BoscaliSummer.QV7Lancehead.MapIcon";
    public const string StoresProfileAsset = "BoscaliSummer.QV7Lancehead.StoresProfile";
    public const string AirframeDiagramAsset = "BoscaliSummer.QV7Lancehead.AirframeDiagram";
    public const string AirframePrefabName = "BS_QV7Lancehead";

    public const float LengthM = 9.6f, SpanM = 5.35f, HeightM = 10.5f; // height as it stands
    public const float SoleM = 5.45f; // origin to the soles, along the hull
    public const float RestPitchDeg = -90f;
    public const float ApronM = 26f; // from the hangar's spawn point out onto the apron

    public const float EmptyMassKg = 4300f;
    public const float FuelInternalKg = 1100f;
    public const float MaxMassKg = 6100f;
    public const float DefaultFuelLevel = 1f;
    public const float MaxSpeedMs = 250f;
    public const float GLimit = 8f;
    public const float FlyByWireG = 6f; // what full stick asks for: about what the wings give at full speed
    public const float ValueCredits = 38f;
    public const float RadarSize = .06f;
    public const float ArmorTier = 0f;

    // ---- thrust ----

    public const float PropStaticN = 84000f; // all four together
    public const float ShaftW = 5200000f, PropEfficiency = .8f;
    public const float ExhaustN = 9000f;
    public const float FuelMinKgS = .06f, FuelMaxKgS = .42f;
    public const float PodArmM = 1.556f; // each pod sits this far right or left and above or below the axis
    public const float VaneN = 5000f, VaneArmM = 4.15f; // the exhaust's petals steer too
    public const float HeadingNm = 7000f; // what the propellers' torque can turn it round its own axis
    public const float InertiaTilt = 38000f, InertiaHeading = 9000f;

    /// <summary>Full thrust of the four propellers: static thrust, then what the shaft power gives at this speed.</summary>
    public static float PropThrust(float speedMs) => Math.Min(PropStaticN, PropEfficiency * ShaftW / Math.Max(1f, speedMs));

    public const float PropBrakeN = 22000f;

    /// <summary>Drag of the four propellers when they windmill and feed the batteries: the way down from cruise to standing-up speed.</summary>
    public static float PropBrake(float speedMs) => PropBrakeN * Clamp(speedMs * speedMs / (PitchUpMs * PitchUpMs), 0f, 1f);

    /// <summary>Shares <paramref name="total"/> among the propellers (upper right, upper left, lower right, lower left) so that they also give
    /// the wanted moments about the aircraft's right (nose down) and up (nose right) axes. A lost propeller takes its opposite along: the
    /// other pair then carries what it can without tumbling. Returns what is left of the moments for the exhaust.</summary>
    public static (float right, float up) Mix(float total, float momentRight, float momentUp, bool[] alive, float[] thrust)
    {
        const float per = 1f / (4f * PodArmM * PodArmM);
        float most = PropStaticN / 4f;
        bool first = alive[0] && alive[3], second = alive[1] && alive[2];
        int live = (first ? 2 : 0) + (second ? 2 : 0);
        for (int i = 0; i < 4; i++) thrust[i] = 0f;
        if (live == 0) return (momentRight, momentUp);
        float share = Math.Min(Math.Max(total, 0f) / live, most), room = Math.Min(share, most - share);
        float want = 0f;
        for (int i = 0; i < 4; i++) want = Math.Max(want, Math.Abs((momentRight * Y(i) - momentUp * X(i)) * per));
        float scale = want > room ? room / Math.Max(want, 1e-6f) : 1f;
        float gotRight = 0f, gotUp = 0f;
        for (int i = 0; i < 4; i++)
        {
            if (!(i == 0 || i == 3 ? first : second)) continue;
            thrust[i] = share + (momentRight * Y(i) - momentUp * X(i)) * per * scale;
            gotRight += Y(i) * thrust[i];
            gotUp -= X(i) * thrust[i];
        }
        return (momentRight - gotRight, momentUp - gotUp);
    }

    /// <summary>Place of a propeller, right and up of the axis.</summary>
    public static float X(int corner) => corner % 2 == 0 ? PodArmM : -PodArmM;
    public static float Y(int corner) => corner < 2 ? PodArmM : -PodArmM;

    // Seen from behind; neighbours turn against each other, so equal thrust turns the hull nowhere.
    public static int SpinSense(int corner) => corner == 0 || corner == 3 ? 1 : -1;

    // ---- phases ----

    public const float SafeTipHeightM = 35f;
    public const float LandedHeightM = .5f;
    public const float CruiseMs = 95f; // the wings carry it from here on
    public const float PitchUpMs = 110f; // slower than this it may stand up again

    // How high the nose points while it changes from one way of flying to the other, by speed. Both ways use the same table.
    private static readonly (float Ms, float Deg)[] NoseAtSpeed = { (0f, 90f), (15f, 78f), (30f, 62f), (50f, 46f), (70f, 36f), (CruiseMs, 20f) };
    // On the way back the nose is held higher and keeps rising with time: by speed alone it would settle at 42 degrees and glide into the ground.
    public const float BrakeNoseDeg = 12f, StandUpFromDeg = 20f, StandUpRate = 8f;
    public const float StandUpHeightM = 150f; // standing up costs about 110 m
    public const float PowerAgainMs = 75f; // slower than this the propellers push again instead of braking

    public static float NoseFor(Qv7Phase phase, float speedMs, float seconds = 0f)
    {
        float deg = NoseAtSpeed[NoseAtSpeed.Length - 1].Deg;
        for (int i = 1; i < NoseAtSpeed.Length; i++)
        {
            if (speedMs >= NoseAtSpeed[i].Ms) continue;
            (float a, float from) = NoseAtSpeed[i - 1];
            (float b, float to) = NoseAtSpeed[i];
            deg = from + (to - from) * Clamp((speedMs - a) / (b - a), 0f, 1f);
            break;
        }
        return phase == Qv7Phase.TipOver ? deg : phase == Qv7Phase.PitchUp
            ? Math.Min(90f, Math.Max(deg + BrakeNoseDeg, StandUpFromDeg + StandUpRate * seconds)) : 90f;
    }

    /// <summary>Whether the propellers windmill as a brake instead of pushing.</summary>
    public static bool Brakes(Qv7Phase phase, bool wantsCruise, float speedMs) =>
        phase == Qv7Phase.Cruise ? !wantsCruise : phase == Qv7Phase.PitchUp && speedMs > PowerAgainMs;

    /// <summary>The next phase. Nothing tips over near the ground, and too fast or too low a wish to hover waits.</summary>
    public static Qv7Phase Next(Qv7Phase phase, bool wantsCruise, bool landed, float heightM, float climbMs, float speedMs, float noseDeg)
    {
        if (landed && phase != Qv7Phase.Cruise) return Qv7Phase.Stand;
        switch (phase)
        {
            case Qv7Phase.Stand:
                return heightM > LandedHeightM ? Qv7Phase.Rise : Qv7Phase.Stand;
            case Qv7Phase.Rise:
            case Qv7Phase.Descend:
                return wantsCruise && heightM >= SafeTipHeightM && climbMs > -3f ? Qv7Phase.TipOver : phase;
            case Qv7Phase.TipOver:
                if (!wantsCruise || heightM < SafeTipHeightM * .5f) return Qv7Phase.PitchUp;
                return speedMs >= CruiseMs && noseDeg <= 25f ? Qv7Phase.Cruise : phase;
            case Qv7Phase.Cruise:
                return !wantsCruise && speedMs <= PitchUpMs && heightM >= StandUpHeightM ? Qv7Phase.PitchUp : phase;
            default:
                if (wantsCruise && heightM >= SafeTipHeightM) return Qv7Phase.TipOver;
                return noseDeg >= 72f && speedMs <= 25f ? Qv7Phase.Descend : phase;
        }
    }

    /// <summary>True while the hover law flies it instead of the game's fly-by-wire.</summary>
    public static bool Hovers(Qv7Phase phase) => phase != Qv7Phase.Cruise;

    // ---- legs, bay, eyes ----

    public const float LegSeconds = 5f;
    public const float SplayDeg = 38f; // a leg's angle from the hull's axis
    public const float FootSlideShare = .25f; // of the time: the foot slides in and turns flat before the leg moves

    /// <summary>How far the foot is in (0 out, 1 in and flat) and how far the leg is folded, for the game's fold of 0 to 1.</summary>
    public static (float foot, float leg) LegPose(float fold)
    {
        float leg = Clamp((fold - FootSlideShare) / (1f - FootSlideShare), 0f, 1f);
        return (Clamp(fold / FootSlideShare, 0f, 1f), leg * leg * (3f - 2f * leg));
    }

    /// <summary>Whether the legs should be out. They never move on the ground.</summary>
    public static bool LegsOut(Qv7Phase phase, bool landed, float speedMs, bool outNow) => landed || phase switch
    {
        Qv7Phase.Stand or Qv7Phase.Descend => true,
        Qv7Phase.Cruise => false,
        Qv7Phase.TipOver => outNow && speedMs < 25f,
        _ => outNow,
    };

    /// <summary>The bay opens downward: a store leaves it only in level flight.</summary>
    public static bool MayRelease(Qv7Phase phase, float noseDeg, float bankDeg) =>
        phase == Qv7Phase.Cruise && Math.Abs(noseDeg) <= 45f && Math.Abs(bankDeg) <= 100f;

    /// <summary>Upright the eye on the back would look into the hull; the one on the belly side sees ahead. The gap between the limits stops flicker.</summary>
    public static bool HoverEye(float noseDeg, bool now) => noseDeg > (now ? 32f : 42f);

    // ---- stores ----

    public const int RailSet = 0, CentreSet = 1;
    public const float BayLengthM = 3f, BayDepthM = .46f, RailWidthM = .38f, CentreWidthM = .80f;
    public const float BayDoorSeconds = .5f, BayDoorHoldSec = 3f, BayDoorDeg = 105f;

    public static readonly Fs76Domain.Store[] RailStores = { new("AAM3_single_internal", 90f, .23f, .23f, 2.55f) };
    public static readonly Fs76Domain.Store[] CentreStores =
    {
        new("AAM1_double_internal", 200f, .65f, .35f, 2.87f),
        new("bomb_250_glide_internalx2", 540f, .64f, .34f, 2.25f),
    };

    public static bool Fits(Fs76Domain.Store store, bool centre) =>
        store.L <= BayLengthM - .1f && store.H <= BayDepthM && store.W <= (centre ? CentreWidthM : RailWidthM);

    internal readonly struct Preset
    {
        public readonly string Name, Rail, Centre;
        public Preset(string name, string rail, string centre) { Name = name; Rail = rail; Centre = centre; }
    }

    // The first one is what a new pilot finds loaded.
    public static readonly Preset[] Presets =
    {
        new("INTERCEPT", "AAM3_single_internal", null),
        new("CLOSE IN", null, "AAM1_double_internal"),
        new("GLIDE", null, "bomb_250_glide_internalx2"),
    };

    // ---- parts ----

    public static readonly string[] Corners = { "Up_R", "Up_L", "Low_R", "Low_L" };
    public static readonly string[] Legs = { "Top", "Bottom", "Left", "Right" };

    // AeroParts, named like the model's nodes, parents first. Legs and turbine are carried by the tail, rack and doors by the middle.
    public static readonly Cb43Domain.PartSpec[] ExteriorParts =
    {
        new("Fuselage_Center", null, 900f, true, 5f, 1.30f, 1.20f),
        new("Fuselage_Nose", "Fuselage_Center", 620f, true, 4f, 1.20f, 1.15f),
        new("Fuselage_Tail", "Fuselage_Center", 880f, true, 5f, 1.30f, 1.20f),
        new("PylonUp_R", "Fuselage_Tail", 130f, true, 4f, 1.20f, 1.15f),
        new("PylonUp_L", "Fuselage_Tail", 130f, true, 4f, 1.20f, 1.15f),
        new("PylonLow_R", "Fuselage_Tail", 130f, true, 4f, 1.20f, 1.15f),
        new("PylonLow_L", "Fuselage_Tail", 130f, true, 4f, 1.20f, 1.15f),
        new("PodUp_R", "PylonUp_R", 320f, false, 4f, 1.20f, 1.15f),
        new("PodUp_L", "PylonUp_L", 320f, false, 4f, 1.20f, 1.15f),
        new("PodLow_R", "PylonLow_R", 320f, false, 4f, 1.20f, 1.15f),
        new("PodLow_L", "PylonLow_L", 320f, false, 4f, 1.20f, 1.15f),
        new("ElevonUp_R", "PylonUp_R", 25f, false),
        new("ElevonUp_L", "PylonUp_L", 25f, false),
        new("ElevonLow_R", "PylonLow_R", 25f, false),
        new("ElevonLow_L", "PylonLow_L", 25f, false),
    };

    public static readonly Cb43Domain.TankSpec[] FuelTanks =
    {
        new Cb43Domain.TankSpec("Fuselage_Center", 700f),
        new Cb43Domain.TankSpec("Fuselage_Tail", 400f), // beside the turbine: little shift as it burns
    };

    public const float PylonWingArea = 3f, ElevonWingArea = .55f, BodyWingArea = 3f, NoseWingArea = 1.6f; // the chines of the forebody: without their lift the elevons only hold the nose up 6 degrees
    public const float ElevonPitchDeg = 16f, ElevonYawDeg = 12f, ElevonRollDeg = 12f;

    // A foot is a wheel that never rolls: a small radius, always braked, a pad for a tyre. The fold belongs to an unseen frame;
    // Qv7Systems moves the leg one sees.
    public static readonly Cb43Domain.GearSpec Foot = new Cb43Domain.GearSpec(
        wheelRadius: .05f, loadShare: .25f, travel: .35f,
        springRate: 330000f, dampingRate: 32000f, maxCompression: .28f,
        contactArea: .10f, foldDegrees: 90f);

    // How the four elevons answer: + lifts the trailing edge along the pylon's normal that points up.
    public static (float pitch, float yaw, float roll) ElevonRanges(int corner)
    {
        bool up = corner < 2, right = corner % 2 == 0;
        return (-ElevonPitchDeg, up == right ? -ElevonYawDeg : ElevonYawDeg, right ? ElevonRollDeg : -ElevonRollDeg);
    }

    public static bool IsHangarHostKey(string jsonKey) => string.Equals(jsonKey, HangarHostKey, StringComparison.Ordinal);

    public static float Clamp(float value, float min, float max) => value < min ? min : value > max ? max : value;
}
