using System;

namespace BoscaliSummer.Features.Airframes.Domain;

// VX-77 Stargazer: a two-seat VTOL gunship. Two tilting pods, four engines on one cross-shaft, a tail fan that holds the
// nose up in the hover, a railgun under the belly, a 30 mm chin gun, a cannon in each sponson's nose and a twin tail gun.
// Numbers from the design (nomodkit mods/boscalisummer/docs/design/vx77-stargazer). Model origin: on the tilt axis.
internal static class Vx77Domain
{
    public const string JsonKey = "BS_VX77Stargazer";
    public const string Code = "VX-77";
    public const string UnitName = "VX-77 Stargazer";
    public const string Subsystem = "vx77";
    public const string DonorKey = "QuadVTOL1";
    public const string HangarHostKey = "CargoJet1"; // only hangar_large1 is high enough
    public const int PrefabHash = 0x42535637; // "BSV7"

    public const string BundleName = "BoscaliSummer.VX77Stargazer.vx77-stargazer.bundle";
    public const string InternalsBundleName = "BoscaliSummer.VX77Stargazer.internals.bundle";
    public const string MapIconAsset = "BoscaliSummer.VX77Stargazer.MapIcon";
    public const string StoresProfileAsset = "BoscaliSummer.VX77Stargazer.StoresProfile";
    public const string AirframeDiagramAsset = "BoscaliSummer.VX77Stargazer.AirframeDiagram";
    public const string AirframePrefabName = "BS_VX77Stargazer";

    public const string ChinMountKey = "BS_VX77_Chin30";
    public const string RailMountKey = "BS_VX77_Railgun";
    public const string NoseMountKey = "BS_VX77_Nose20";
    public const string TailMountKey = "BS_VX77_Tail20";
    public const string ChinDonorMountKey = "turret_30mm_chaingun";
    public const string ChinDonorFallbackKey = "turret_20mm_rotary";

    public const float LengthM = 26.36f;
    public const float SpanM = 21.69f;
    public const float HeightM = 8.18f;
    public const float SpawnOffsetY = 4.66f; // wheels to tilt axis

    public const float EmptyMassKg = 51170f;
    public const float MaxMassKg = 78500f; // short take-off
    public const float FuelInternalKg = 18500f;
    public const float DefaultFuelLevel = 0.55f;
    public const float MaxSpeedMs = 226f;
    public const float GLimit = 5f;
    public const float ValueCredits = 240f;
    public const float RadarSize = 2f;
    public const float ArmorTier = 1f;

    public const int EngineCount = 4;
    public const float EngineThrustN = 185000f;
    // The donor's fan pulls fully to 226 m/s and dies near 300; squeezed by this, its thrust meets drag at MaxSpeedMs.
    public const float FanSpeedScale = .76f;
    public const float FuelMinKgS = 0.3f;
    public const float FuelMaxKgS = 1.8f;
    public const float HoverThrottle = 0.73f;
    public const float RollThrustShare = 0.1f;
    public const float VaneMaxDeg = 16f;

    public const float TiltMinDeg = -20f;
    public const float TiltMaxDeg = 90f;
    public const float TiltRateDegPerSec = 12f;
    public const float TiltTransitionRate = TiltRateDegPerSec / (TiltMaxDeg - TiltMinDeg);
    // Lowest tilt command: 10 degrees aft in normal flight, 15 forward while a bay is open.
    public const float AftStopT = (-10f - TiltMinDeg) / (TiltMaxDeg - TiltMinDeg);
    public const float BaysOpenStopT = (15f - TiltMinDeg) / (TiltMaxDeg - TiltMinDeg);
    public const float UprightStopT = -TiltMinDeg / (TiltMaxDeg - TiltMinDeg);
    // The first metres off the ground go straight up: the nose dips as the long gear legs unload, and pods leaning
    // forward to follow it would drive the aircraft along the runway. On the ground itself the pods stay free: rolling on
    // leaning pods is how it leaves a hangar.
    public static bool HoldsPodsUpright(float radarAltM, float speedMs, bool gearDown) =>
        gearDown && radarAltM > .5f && radarAltM < 15f && speedMs < 40f;
    // Auto hover pins the pods upright and brakes with the nose up, which turns the vanes forward and cancels it: the pods
    // lean back instead while the aircraft is still moving forward.
    public static float HoverBrakeStopT(float forwardMs) => UprightStopT + (AftStopT - UprightStopT) * Clamp((forwardMs - 5f) / 20f, 0f, 1f);

    // Auto-tilt by airspeed: the tilt controller blends from the hover (thrust straight up, 0) to fully forward (1).
    public static readonly (float SpeedMs, float Command)[] TiltAtSpeed =
    {
        (0f, 0f), (26f, 0.18f), (51f, 0.31f), (77f, 0.52f), (90f, 0.69f), (103f, 0.83f), (118f, 1f),
    };

    public const float TailFanAftM = 7.05f;
    public const float TailFanMaxN = 70000f;
    public const float TailFanPitchN = 53000f;
    public const float TailFanStopDeg = 60f;

    public const float RailSlugKg = 3.5f;
    public const float RailMuzzleVelocity = 2000f;
    public const float RailIntervalSec = 6f;
    public const int RailRounds = 60;
    public const float RailRecoilImpulse = 7000f;
    // The launcher trains 40 degrees; lowered past 6.7 its breech rises between the sponsons and the arc narrows.
    public const float RailArcDeg = 40f;
    public const float RailNarrowArcDeg = 12.6f;
    public const float RailNarrowBelowDeg = 6.7f;
    public const float RailUpDeg = 3f;
    public const float RailDownDeg = 30f;
    public const float GunDropM = 1.05f;

    public const int ChinRounds = 600;
    public const float ChinRpm = 625f;
    public const float ChinMuzzleVelocity = 805f;
    public const float ChinArcDeg = 90f;
    public const float ChinUpDeg = 10f;
    public const float ChinDownDeg = 60f;

    // 20 mm rotary cannons, one in the flat nose of each sponson. They look ahead and only correct the aim by a few degrees.
    public const int NoseRounds = 500; // each
    public const float NoseRpm = 1800f;
    public const float NoseMuzzleVelocity = 1030f;
    public const float NoseArcDeg = 4f;
    public const float LightRoundPierce = .45f; // of the 30 mm round's
    public const float LightRoundBlast = .4f;

    // Twin 20 mm gun under the tail. Its angles count from straight aft.
    public const int TailRounds = 800;
    public const float TailRpm = 1400f;
    public const float TailMuzzleVelocity = 900f;
    public const float TailArcDeg = 80f;
    public const float TailUpDeg = 20f;
    public const float TailDownDeg = 45f;

    public const int ChinStation = 0;
    public const int RailStation = 1;
    public const int BayStation = 2;
    public const int InnerStation = 3;
    public const int MiddleStation = 4;
    public const int OuterStation = 5;
    public const int NoseStation = 6;
    public const int TailStation = 7;
    public const int StubStation = 8;
    public const int TipStation = 9;
    public const int StationCount = 10;

    // Exterior AeroParts, named like the model's nodes, parents first. Gear, guns, canopies and sensors are carried by the
    // part they hang from, so the masses add up to the design's empty weight.
    public static readonly Cb43Domain.PartSpec[] ExteriorParts =
    {
        new Cb43Domain.PartSpec("Fuselage_Mid", null, 12670f, true, 14f, 1.75f, 1.60f),
        new Cb43Domain.PartSpec("Cockpit", "Fuselage_Mid", 4100f, true, 18f, 2.00f, 1.90f),
        new Cb43Domain.PartSpec("Fuselage_Nose", "Cockpit", 3140f, false, 12f, 1.50f, 1.40f),
        new Cb43Domain.PartSpec("Radar_Dome", "Fuselage_Mid", 300f, false),
        new Cb43Domain.PartSpec("TailFan", "Fuselage_Mid", 1130f, false, 6f, 1.20f, 1.15f),
        new Cb43Domain.PartSpec("Sponson_L", "Fuselage_Mid", 2875f, false, 10f, 1.45f, 1.30f),
        new Cb43Domain.PartSpec("Sponson_R", "Fuselage_Mid", 2875f, false, 10f, 1.45f, 1.30f),
        new Cb43Domain.PartSpec("Wing_L", "Fuselage_Mid", 3300f, true, 8f, 1.35f, 1.25f),
        new Cb43Domain.PartSpec("Wing_R", "Fuselage_Mid", 3300f, true, 8f, 1.35f, 1.25f),
        new Cb43Domain.PartSpec("Pod_L", "Wing_L", 7420f, true, 12f, 1.65f, 1.50f),
        new Cb43Domain.PartSpec("Pod_R", "Wing_R", 7420f, true, 12f, 1.65f, 1.50f),
        new Cb43Domain.PartSpec("Flap_L", "Wing_L", 200f, false),
        new Cb43Domain.PartSpec("Flap_R", "Wing_R", 200f, false),
        new Cb43Domain.PartSpec("Aileron_L", "Wing_L", 180f, false),
        new Cb43Domain.PartSpec("Aileron_R", "Wing_R", 180f, false),
        new Cb43Domain.PartSpec("VTail_L", "Fuselage_Mid", 460f, false, 6f, 1.20f, 1.15f),
        new Cb43Domain.PartSpec("VTail_R", "Fuselage_Mid", 460f, false, 6f, 1.20f, 1.15f),
        new Cb43Domain.PartSpec("Ruddervator_L", "VTail_L", 125f, false),
        new Cb43Domain.PartSpec("Ruddervator_R", "VTail_R", 125f, false),
        new Cb43Domain.PartSpec("Ventral_L", "Fuselage_Mid", 100f, false),
        new Cb43Domain.PartSpec("Ventral_R", "Fuselage_Mid", 100f, false),
        new Cb43Domain.PartSpec("Stab_L", "Fuselage_Mid", 255f, false),
        new Cb43Domain.PartSpec("Stab_R", "Fuselage_Mid", 255f, false),
    };

    public static readonly Cb43Domain.TankSpec[] FuelTanks =
    {
        new Cb43Domain.TankSpec("Cockpit", 2400f),
        new Cb43Domain.TankSpec("Fuselage_Mid", 5900f),
        new Cb43Domain.TankSpec("Wing_L", 5100f),
        new Cb43Domain.TankSpec("Wing_R", 5100f),
    };

    public static readonly Cb43Domain.GearSpec NoseGear = new Cb43Domain.GearSpec(
        wheelRadius: 0.44f, loadShare: 0.23f, travel: 0.55f,
        springRate: 2500000f, dampingRate: 250000f, maxCompression: 0.48f,
        contactArea: 0.25f, foldDegrees: 83.5f);

    public static readonly Cb43Domain.GearSpec MainGear = new Cb43Domain.GearSpec(
        wheelRadius: 0.68f, loadShare: 0.385f, travel: 0.65f,
        springRate: 3000000f, dampingRate: 300000f, maxCompression: 0.58f,
        contactArea: 0.6f, foldDegrees: 35f);

    // Pylon and bay stations are left/right pairs: the anchor gets "_L" and "_R".
    public static readonly Cb43Domain.HardpointSetSpec[] Stations =
    {
        new Cb43Domain.HardpointSetSpec(ChinStation, "CHIN GUN (30 mm)", "Chin_Yaw", Array.Empty<byte>(), new[] { ChinMountKey }),
        new Cb43Domain.HardpointSetSpec(RailStation, "BELLY RAILGUN", "Gun_Train", Array.Empty<byte>(), new[] { RailMountKey }),
        new Cb43Domain.HardpointSetSpec(BayStation, "SPONSON BAYS", "Hardpoint_Bay", Array.Empty<byte>(), new[]
        {
            "AGM1_quad", "AGM_heavy_double", "AGM2_6Pod", "AAM4_double", "AAM3_double", "IRMS1_double",
            "ARM1_double", "bomb_250_glide_double", "bomb_500_glide_single", "bomb_500_single", "bomb_cluster1_single",
        }),
        new Cb43Domain.HardpointSetSpec(InnerStation, "INNER PYLONS", "Hardpoint_In", Array.Empty<byte>(), PylonKeys()),
        new Cb43Domain.HardpointSetSpec(MiddleStation, "MIDDLE PYLONS", "Hardpoint_Mid", Array.Empty<byte>(), PylonKeys()),
        new Cb43Domain.HardpointSetSpec(OuterStation, "OUTER PYLONS", "Hardpoint_Out", Array.Empty<byte>(), new[]
        {
            "AAM1_single", "AAM2_single", "AAM3_single", "IRMS1_single", "AAM1_double", "IRMS1_double", "AGM1_single", "AGM1_double",
        }),
        new Cb43Domain.HardpointSetSpec(NoseStation, "NOSE CANNONS (2 x 20 mm)", "Hardpoint_Nose", Array.Empty<byte>(), new[] { NoseMountKey }),
        new Cb43Domain.HardpointSetSpec(TailStation, "TAIL GUN (2 x 20 mm)", "Tail_Yaw", Array.Empty<byte>(), new[] { TailMountKey }),
        // Close beside the sponson: nothing wider than a single store fits between its wall and the inner pylon's load.
        new Cb43Domain.HardpointSetSpec(StubStation, "SPONSON STUBS", "Hardpoint_Stub", Array.Empty<byte>(), new[]
        {
            "RocketPod1_single", "Rocket2_4Pod", "RocketPod_70mm_x19", "AGM1_double", "AGM_heavy_single", "ARM1_single",
            "bomb_250_glide_single", "bomb_250_single", "ECMPod1",
        }),
        new Cb43Domain.HardpointSetSpec(TipStation, "WING TIP RAILS", "Hardpoint_Tip", Array.Empty<byte>(), new[]
        {
            "AAM1_single", "IRMS1_single", "AAM2_single",
        }),
    };

    private static string[] PylonKeys() => new[]
    {
        "AGM1_quad", "AGM_heavy_single", "AGM_heavy_double", "AGM2_6Pod", "AAM4_double", "AAM2_single", "IRMS1_double",
        "RocketPod1_triple", "Rocket2_4Pod", "bomb_250_glide_double", "bomb_500_single", "bomb_500_glide_single",
        "ARM1_single", "ARM2_single", "RocketPod_70mm_x19", "AShM1_single", "ECMPod1", "VG_DropTank_Heavy",
    };

    public static bool IsHangarHostKey(string jsonKey) => string.Equals(jsonKey, HangarHostKey, StringComparison.Ordinal);

    // 1 with the pods straight up (the controls act through them), 0 with them forward (the control surfaces take over).
    public static float Verticality(float jointDeg) => Clamp((float)Math.Cos(jointDeg * Math.PI / 180.0), 0f, 1f);

    // The engines drive one cross-shaft, so the pods always share what the live engines give; roll moves a little across.
    public static void MixPods(float totalThrust, float roll, float vertical, out float left, out float right)
    {
        float share = RollThrustShare * Clamp(roll, -1f, 1f) * vertical;
        left = totalThrust * 0.5f * (1f + share);
        right = totalThrust * 0.5f * (1f - share);
    }

    // How far each pod's exhaust vanes turn its thrust aft, in degrees. Nose down tilts both aft; nose right tilts the
    // left thrust forward and the right one aft.
    public static void VaneAngles(float pitch, float yaw, float vertical, out float leftAftDeg, out float rightAftDeg)
    {
        leftAftDeg = Clamp(VaneMaxDeg * pitch - 0.5f * VaneMaxDeg * yaw, -VaneMaxDeg, VaneMaxDeg) * vertical;
        rightAftDeg = Clamp(VaneMaxDeg * pitch + 0.5f * VaneMaxDeg * yaw, -VaneMaxDeg, VaneMaxDeg) * vertical;
    }

    // Lift of the tail fan: it balances the pods about a centre of gravity `cgAftM` behind and `cgBelowM` under the tilt axis
    // (their upward part acts ahead of it, their forward part above it), and pushes the
    // tail up further for nose down. `health` is 1, 0.5 when damaged, 0 when gone.
    public static float TailFanThrust(float jointDeg, float podThrust, float cgAftM, float cgBelowM, float pitch, float health)
    {
        if (jointDeg >= TailFanStopDeg) return 0f;
        double tilt = jointDeg * Math.PI / 180.0;
        float trim = podThrust * ((float)Math.Cos(tilt) * cgAftM - (float)Math.Sin(tilt) * cgBelowM) / Math.Max(1f, TailFanAftM - cgAftM);
        float power = Math.Min(TailFanPitchN, podThrust * .25f); // it hangs on the engines' shaft: with them dead it gives nothing
        return Clamp(trim + power * Clamp(pitch, -1f, 1f), 0f, TailFanMaxN) * health;
    }

    // The railgun draws its power from the engines: fewer engines, slower fire.
    public static float RailInterval(int enginesRunning) => enginesRunning <= 0
        ? float.PositiveInfinity
        : RailIntervalSec * EngineCount / Math.Min(enginesRunning, EngineCount);

    private static float Clamp(float value, float min, float max) => value < min ? min : value > max ? max : value;
}
