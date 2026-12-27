using System;

namespace BoscaliSummer.Features.Airframes.Domain;

internal enum Tr59FlightRequestMode : byte
{
    Auto = 0,
    Hover = 1,
    Tilt = 2,
    Airplane = 3,
}

internal enum Tr59TiltPhase : byte
{
    VtolHover = 0,
    TiltTransition = 1,
    AirplaneCruise = 2,
}

/// <summary>TR-59 Thunderhead: an uncrewed tilt-rotor gunship. Two proprotors on tilting pods lift it, the outer wings turn with the
/// pods, and in fast flight four small pushers on the X-tail do the work. Numbers from the model (nomodkit
/// mods/boscalisummer/aircraft/tr59) and its dossier (docs/design/tr59-thunderhead).</summary>
internal static class Tr59Domain
{
    public const string JsonKey = "BS_TR59Thunderhead";
    public const string Code = "TR-59";
    public const string UnitName = "TR-59 Thunderhead";
    public const string Subsystem = "tr59";
    public const string DonorKey = "VTOLTrainer1";
    public const string HangarReferenceKey = "AttackHelo1";
    public const int PrefabHash = 0x42535435; // "BST5"

    public const string BundleName = "BoscaliSummer.TR59Thunderhead.tr59.bundle";
    public const string InternalsBundleName = "BoscaliSummer.TR59Thunderhead.internals.bundle";
    public const string MapIconAsset = "BoscaliSummer.TR59Thunderhead.MapIcon";
    public const string StoresProfileAsset = "BoscaliSummer.TR59Thunderhead.StoresProfile";
    public const string AirframeDiagramAsset = "BoscaliSummer.TR59Thunderhead.AirframeDiagram";
    public const string AirframePrefabName = "BS_TR59Thunderhead";

    public const string ChinMountKey = "BS_TR59_Chin30";
    public const string NoseIrmKey = "BS_TR59_NoseIrm4";
    public const string NoseAamKey = "BS_TR59_NoseAam4";
    public const string CellGuidedKey = "BS_TR59_CellGuided";
    public const string CellIrmKey = "BS_TR59_CellIrm";

    public const float LengthM = 13.8f;
    public const float SpanM = 18.4f;
    public const float HeightM = 5.44f;      // rotors up
    public const float SpawnOffsetY = 3.05f; // wheels at -3.02
    public const float RotorRadiusM = 3.64f;

    public const float EmptyMassKg = 6100f;
    public const float MaxMassKg = 10400f;
    public const float FuelCapacityKg = 1800f;
    public const float HoverMaxThrustN = 146000f;
    public const float FuelMinKgS = 0.036f;
    public const float FuelMaxKgS = 0.170f;
    public const float MaxSpeedMs = 172f;
    public const float GLimit = 5f;
    public const float ValueCredits = 68f;
    public const float RadarSize = 0.012f;
    public const float ArmorTier = 1f;
    public const int SupplyLimit = 3;

    public const float MinGroundTiltDeg = 45f; // lower than this the discs sweep below the belly

    public const float WheelbaseM = 3.30f;
    public const float GearTravelM = 0.42f;
    public const float NoseSpringRate = 420000f, MainSpringRate = 500000f;
    public const float NoseDampingRate = 42000f, MainDampingRate = 50000f;

    public const int ChinRounds = 420;
    public const float ChinRpm = 660f;
    public const float ChinMuzzleVelocity = 1080f;
    public const float ChinMassKg = 150f;
    public const int CellColumns = 6, CellRows = 3, CellsPerSide = CellColumns * CellRows;
    public const int NoseRounds = 4;
    public const int CellIrmRounds = 6;
    public const float CellMuzzleX = 1.32f;      // where a round appears: just outside the open door
    public const float CellLaunchYawDeg = 34f;   // outward, clear of the foreplanes: guided rounds only
    public const float NoseLaunchPitchDeg = 38f; // up and over the nose, clear of the lid

    /// <summary>Place of a cell in its wall: metres forward and up from the middle.</summary>
    public static (float Forward, float Up) CellOffset(int i) => ((i % CellColumns - 2.5f) * .29f, (1 - i / CellColumns % CellRows) * .24f);

    // Stations in this order; the side cells and the pylons are pairs, one entry a side.
    public const int GunStation = 0;
    public const int NoseStation = 1;
    public const int CellStationL = 2;
    public const int CellStationR = 3;
    public const int WingStationL = 4;
    public const int WingStationR = 5;
    public const int StationCount = 6;

    public static readonly string[] StationAnchors =
    {
        "GunPosition", "Hardpoint_NoseVLS", "Hardpoint_Bay_L", "Hardpoint_Bay_R", "Hardpoint_Wing_L", "Hardpoint_Wing_R",
    };

    // Dropped, never fired: the proprotor's disc is ahead of the pylon.
    public static readonly string[] WingKeys =
    {
        "bomb_250_glide_single", "bomb_250_glide_double", "bomb_500_glide_single", "bomb_500_single", "bomb_125_double", "bomb_cluster1_single",
    };

    // Doors of a bay by zone: 1 nose, 2 side cells. The gun (0) and the pylons (3) have none.
    public static int ZoneOfStation(int station) => station switch
    {
        GunStation => 0,
        NoseStation => 1,
        CellStationL or CellStationR => 2,
        _ => 3,
    };

    /// <summary>One damage part: the donor's part that plays it, whose child it is, and the model's node it wears.</summary>
    public readonly struct PartSpec
    {
        public readonly string Donor, Parent, Node;
        public readonly float Toughness, WingArea, DragArea, MassKg, BreakForce;

        public PartSpec(string donor, string parent, string node, float toughness, float wingArea, float dragArea, float massKg, float breakForce)
        {
            Donor = donor;
            Parent = parent;
            Node = node;
            Toughness = toughness;
            WingArea = wingArea;
            DragArea = dragArea;
            MassKg = massKg;
            BreakForce = breakForce;
        }
    }

    public const float RootMassKg = 2000f; // Fuselage_Center: wing box, magazines, tanks

    public static readonly PartSpec[] Parts =
    {
        new PartSpec("cockpit_F", null, "Fuselage_Fore", 1.40f, .30f, .11f, 480f, 800000f),
        new PartSpec("nose", "cockpit_F", "Fuselage_Nose", 1.00f, .30f, .08f, 420f, 600000f),
        new PartSpec("cockpit_R", null, "Fuselage_Spine", 1.10f, .10f, .14f, 640f, 700000f),
        new PartSpec("nozzle_main", null, "Fuselage_Tail", 1.30f, .60f, .15f, 620f, 800000f),
        new PartSpec("vstab1", "nozzle_main", "TailUp_L", .90f, 1.60f, .060f, 150f, 550000f),
        new PartSpec("vstab2", "nozzle_main", "TailUp_R", .90f, 1.60f, .060f, 150f, 550000f),
        new PartSpec("rudder", "vstab1", "RuddervatorUp_L", .55f, 2.00f, .015f, 20f, 340000f),
        new PartSpec("elevator_L", "vstab2", "RuddervatorUp_R", .55f, 2.00f, .015f, 20f, 340000f),
        new PartSpec("wing1_L", null, "Wing_L", 1.20f, 7.40f, .110f, 330f, 900000f),
        new PartSpec("flap_L", "wing1_L", "Flaperon_In_L", .55f, .70f, .015f, 25f, 340000f),
        new PartSpec("aileron_L", "wing1_L", "Flaperon_Out_L", .55f, .95f, .015f, 25f, 340000f),
        new PartSpec("wingtip_L", "wing1_L", "WingtipStub_L", .95f, .60f, .130f, 420f, 850000f),
        new PartSpec("wing1_R", null, "Wing_R", 1.20f, 7.40f, .110f, 330f, 900000f),
        new PartSpec("flap_R", "wing1_R", "Flaperon_In_R", .55f, .70f, .015f, 25f, 340000f),
        new PartSpec("aileron_R", "wing1_R", "Flaperon_Out_R", .55f, .95f, .015f, 25f, 340000f),
        new PartSpec("wingtip_R", "wing1_R", "WingtipStub_R", .95f, .60f, .130f, 420f, 850000f),
    };

    /// <summary>A turning part: the axis is in the aircraft's frame (x right, y up, z forward), the angle in the game's sense.</summary>
    public readonly struct HingeSpec
    {
        public readonly string Node;
        public readonly float X, Y, Z, Degrees;

        public HingeSpec(string node, float x, float y, float z, float degrees)
        {
            Node = node;
            X = x;
            Y = y;
            Z = z;
            Degrees = degrees;
        }
    }

    // As the build script stores them on the model (hinge, travel): from the pose of the model to the other stop.
    public static readonly HingeSpec NoseLeg = new HingeSpec("LG_Front_Strut", 1f, 0f, 0f, 90.1f);
    public static readonly HingeSpec RightLeg = new HingeSpec("LG_Right_Strut", .7106f, .7004f, .0675f, 105.9f);
    public static readonly HingeSpec LeftLeg = new HingeSpec("LG_Left_Strut", .7106f, -.7004f, -.0675f, 105.9f);

    // Built open: they stay open while the wheels are down, and this shuts them.
    public static readonly HingeSpec[] StandingDoors =
    {
        new HingeSpec("LG_Front_Door_L", 0f, 0f, 1f, 104f),
        new HingeSpec("LG_Front_Door_R", 0f, 0f, 1f, -104f),
        new HingeSpec("LG_Left_Door", .1170f, .0385f, -.9924f, -118f),
        new HingeSpec("LG_Right_Door", .1170f, -.0385f, .9924f, -118f),
    };

    // Built shut: open only while the leg passes, so that nothing hangs under the parked aircraft.
    public static readonly HingeSpec[] CyclingDoors =
    {
        new HingeSpec("LG_Front_DoorAft_L", 0f, 0f, -1f, 104f),
        new HingeSpec("LG_Front_DoorAft_R", 0f, 0f, 1f, 104f),
        new HingeSpec("LG_Left_DoorAft", .1160f, .1352f, -.9840f, 118f),
        new HingeSpec("LG_Right_DoorAft", .1160f, -.1352f, .9840f, 118f),
        new HingeSpec("LG_Left_DoorIn", 0f, .1079f, -.9942f, -82f),
        new HingeSpec("LG_Right_DoorIn", 0f, -.1079f, .9942f, -82f),
    };

    public static readonly HingeSpec NoseLid = new HingeSpec("NoseVlsDoor", -1f, 0f, 0f, 70f);
    public static readonly HingeSpec CellDoorL = new HingeSpec("BayDoor_L", 0f, 0f, -1f, 100f);
    public static readonly HingeSpec CellDoorR = new HingeSpec("BayDoor_R", 0f, 0f, 1f, 100f);

    public static readonly string[] LiveryNames = { "BDF", "PALA" }; // BDF first, as the paint sheets

    /// <summary>The skin to wear: the chosen one by name, else the side's; anything unknown is BDF.</summary>
    public static int LiveryIndex(string faction, string liveryName)
    {
        int i = liveryName == null ? -1 : Array.IndexOf(LiveryNames, liveryName);
        if (i >= 0) return i;
        return !string.IsNullOrEmpty(faction) &&
               (faction.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0 || faction.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0)
            ? 1 : 0;
    }
}

/// <summary>Who pushes: the proprotors while the pods point up, the four pushers on the tail once they lie flat. The two shares always
/// add up to one, so nothing is lost on the way.</summary>
internal static class Tr59Thrust
{
    public const float CruiseRotorShare = .12f; // flat, the proprotors only keep themselves turning
    public const float HandoverTiltDeg = 60f;   // from here down the pushers take over

    // Thrust over airspeed: the small pushers hold it longer than a big rotor would.
    public static readonly (float SpeedMs, float Share)[] AtSpeed = { (0f, 1f), (65f, .90f), (130f, .70f), (172f, .40f), (195f, 0f) };

    public static float RotorShare(float tiltDeg)
    {
        float t = Clamp01(tiltDeg / HandoverTiltDeg);
        return CruiseRotorShare + (1f - CruiseRotorShare) * t * t * (3f - 2f * t);
    }

    public static float PusherShare(float tiltDeg) => 1f - RotorShare(tiltDeg);

    /// <summary>What of the whole thrust carries weight at this tilt.</summary>
    public static float LiftShare(float tiltDeg) => RotorShare(tiltDeg) * (float)Math.Sin(Math.Min(tiltDeg, 90f) * Math.PI / 180.0);

    /// <summary>The flattest tilt whose lift share still reaches `needed`, at most `maxDeg`.</summary>
    public static float TiltForLift(float needed, float maxDeg)
    {
        if (needed <= 0f) return 0f;
        if (LiftShare(maxDeg) <= needed) return maxDeg;
        float low = 0f, high = maxDeg;
        for (int i = 0; i < 12; i++)
        {
            float mid = (low + high) * .5f;
            if (LiftShare(mid) < needed) low = mid;
            else high = mid;
        }
        return high;
    }

    private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
}

/// <summary>Tilt of the pods, speed of the rotors and pushers, droop of the flaperons.</summary>
internal sealed class Tr59TiltRotorState
{
    public const float HoverTiltDeg = 90f;
    public const float MaxBrakeTiltDeg = 95f; // the model's stop
    public const float CruiseRpmRatio = .62f;
    public const float TiltSlewDegPerSec = 18f;
    public const float RpmSpoolPerSec = .55f;
    public const float RpmBrakePerSec = .50f;
    public const float RotorDegPerSec = 1080f;
    public const float PusherDegPerSec = 2600f;
    public const float FlaperonMaxDroopDeg = 65f;
    public const float FlaperonDroopStartMs = 20.6f;
    public const float FlaperonDroopEndMs = 66.9f;

    public Tr59TiltPhase Phase { get; private set; } = Tr59TiltPhase.VtolHover;
    public float TiltDeg { get; private set; } = HoverTiltDeg;
    public float RotorRpmRatio { get; private set; }
    public float PusherRpmRatio { get; private set; }
    public float FlaperonDroop01 { get; private set; } = 1f;

    public void Reset(Tr59TiltPhase phase, bool powered)
    {
        Phase = phase;
        TiltDeg = phase == Tr59TiltPhase.AirplaneCruise ? 0f : HoverTiltDeg;
        FlaperonDroop01 = phase == Tr59TiltPhase.AirplaneCruise ? 0f : 1f;
        RotorRpmRatio = powered ? RotorGoal(TiltDeg) : 0f;
        PusherRpmRatio = powered ? PusherGoal(TiltDeg) : 0f;
    }

    public void Step(Tr59TiltPhase target, float dt, float speedMs, float hoverTiltDeg, float minForwardTiltDeg, bool onGround, bool powered)
    {
        if (dt <= 0f) return;
        float floor = Clamp(Math.Max(minForwardTiltDeg, onGround ? Tr59Domain.MinGroundTiltDeg : 0f), 0f, HoverTiltDeg);
        float goal = target == Tr59TiltPhase.VtolHover ? Clamp(hoverTiltDeg, Tr59Domain.MinGroundTiltDeg, MaxBrakeTiltDeg) : floor;
        TiltDeg = MoveTowards(TiltDeg, goal, TiltSlewDegPerSec * dt);
        if (target == Tr59TiltPhase.VtolHover) Phase = TiltDeg >= HoverTiltDeg - 8f ? Tr59TiltPhase.VtolHover : Tr59TiltPhase.TiltTransition;
        else if (target == Tr59TiltPhase.AirplaneCruise && TiltDeg <= .5f && floor <= .5f) Phase = Tr59TiltPhase.AirplaneCruise;
        else Phase = Tr59TiltPhase.TiltTransition;

        RotorRpmRatio = Spool(RotorRpmRatio, powered ? RotorGoal(TiltDeg) : 0f, dt);
        PusherRpmRatio = Spool(PusherRpmRatio, powered ? PusherGoal(TiltDeg) : 0f, dt);

        float bySpeed = 1f - Clamp((speedMs - FlaperonDroopStartMs) / (FlaperonDroopEndMs - FlaperonDroopStartMs), 0f, 1f);
        float byTilt = Clamp(TiltDeg / HoverTiltDeg * 1.25f, 0f, 1f);
        FlaperonDroop01 = MoveTowards(FlaperonDroop01, Math.Min(bySpeed, byTilt), .9f * dt);
    }

    private static float RotorGoal(float tilt) => CruiseRpmRatio + (1f - CruiseRpmRatio) * Clamp(tilt / HoverTiltDeg, 0f, 1f);
    private static float PusherGoal(float tilt) => .15f + .85f * Clamp(Tr59Thrust.PusherShare(tilt) / (1f - Tr59Thrust.CruiseRotorShare), 0f, 1f);
    private static float Spool(float now, float goal, float dt) => MoveTowards(now, goal, (goal > now ? RpmSpoolPerSec : RpmBrakePerSec) * dt);
    private static float Clamp(float v, float min, float max) => v < min ? min : v > max ? max : v;
    private static float MoveTowards(float now, float goal, float step) =>
        Math.Abs(goal - now) <= step ? goal : now + Math.Sign(goal - now) * step;
}

/// <summary>When it tilts: by airspeed, with a gap between the way in and the way out, so that it never hunts.</summary>
internal static class Tr59ModeScheduler
{
    public const float EnterTiltSpeedMs = 28.3f;
    public const float ExitTiltToHoverSpeedMs = 22f;
    public const float EnterAirplaneSpeedMs = 74.6f;
    public const float ExitAirplaneSpeedMs = 64f;
    public const float GearHoverAltM = 14f;

    // The game's autopilot taxis and takes off like a plane: pods half forward to roll, upright to lift, two thirds up to leave.
    public static float AiHoverTiltDeg(bool onGround, float throttle) => !onGround ? 65f : throttle > .6f ? 90f : 45f;

    /// <summary>How much of the weight the wing carries by now.</summary>
    public static float WingLift01(float speedMs)
    {
        float t = Math.Max(0f, Math.Min(1f, (speedMs - 26f) / 47f));
        return t * t * (3f - 2f * t);
    }

    /// <summary>The flattest the pods may lie while the wing does not yet carry the rest.</summary>
    public static float TiltFloorDeg(float speedMs, float weightN, float thrustN, bool onGround)
    {
        float ground = onGround ? Tr59Domain.MinGroundTiltDeg : 0f;
        float needed = (1f - WingLift01(speedMs)) * weightN / Math.Max(1f, thrustN);
        return Math.Max(ground, Tr59Thrust.TiltForLift(needed, 72f));
    }

    public static Tr59TiltPhase ResolveTarget(Tr59FlightRequestMode request, Tr59TiltPhase now, float speedMs, float radarAltM, bool gearDown, bool onGround)
    {
        switch (request)
        {
            case Tr59FlightRequestMode.Hover: return Tr59TiltPhase.VtolHover;
            case Tr59FlightRequestMode.Tilt: return Tr59TiltPhase.TiltTransition;
            case Tr59FlightRequestMode.Airplane: return onGround ? Tr59TiltPhase.TiltTransition : Tr59TiltPhase.AirplaneCruise;
        }
        if (speedMs < EnterTiltSpeedMs && (onGround || gearDown && radarAltM < GearHoverAltM)) return Tr59TiltPhase.VtolHover;
        if (now == Tr59TiltPhase.AirplaneCruise)
            return speedMs < ExitTiltToHoverSpeedMs ? Tr59TiltPhase.VtolHover
                : speedMs < ExitAirplaneSpeedMs ? Tr59TiltPhase.TiltTransition : Tr59TiltPhase.AirplaneCruise;
        if (speedMs >= EnterAirplaneSpeedMs && !onGround && (!gearDown || radarAltM > GearHoverAltM)) return Tr59TiltPhase.AirplaneCruise;
        if (now == Tr59TiltPhase.VtolHover) return speedMs >= EnterTiltSpeedMs ? Tr59TiltPhase.TiltTransition : Tr59TiltPhase.VtolHover;
        return speedMs <= ExitTiltToHoverSpeedMs ? Tr59TiltPhase.VtolHover : Tr59TiltPhase.TiltTransition;
    }
}

/// <summary>Lid of the nose cells and doors of the side cells: how far open, and up to what speed they may be.</summary>
internal sealed class Tr59BaysState
{
    public const float NoseMaxSpeedMs = 102.9f;  // 200 kt
    public const float NoseAutoCloseMs = 108f;
    public const float CellMaxSpeedMs = 113.2f;  // 220 kt
    public const float CellAutoCloseMs = 118.3f;
    public const float CycleSec = .55f;
    public const float Ready01 = .90f;

    public float Nose01 { get; private set; }
    public float Cells01 { get; private set; }

    public bool Ready(int zone) => zone switch { 1 => Nose01 >= Ready01, 2 => Cells01 >= Ready01, _ => true };

    public static bool CanOpen(int zone, float speedMs) => zone switch { 1 => speedMs <= NoseMaxSpeedMs, 2 => speedMs <= CellMaxSpeedMs, _ => true };

    public void Preview(bool open) => Nose01 = Cells01 = open ? 1f : 0f;

    public void Step(float dt, float speedMs, bool wantNose, bool wantCells, bool noseWhole, bool hullWhole)
    {
        bool nose = wantNose && noseWhole && speedMs <= (Nose01 > .05f ? NoseAutoCloseMs : NoseMaxSpeedMs);
        bool cells = wantCells && hullWhole && speedMs <= (Cells01 > .05f ? CellAutoCloseMs : CellMaxSpeedMs);
        Nose01 = Move(Nose01, nose, dt);
        Cells01 = Move(Cells01, cells, dt);
    }

    private static float Move(float now, bool open, float dt) => Math.Max(0f, Math.Min(1f, now + (open ? dt : -dt) / CycleSec));
}

/// <summary>Doors before legs: the leg stands still until its cycling doors are out of the way, and they shut only once it has arrived.</summary>
internal static class Tr59GearSequence
{
    public const float DoorSec = .45f;
    public const float LegSec = 2.6f;
    public const float Clear01 = .92f;

    public static bool DoorsWanted(bool legMoving, float fold01) => legMoving || fold01 > .02f && fold01 < .98f;

    public static float StepDoor(float open01, bool wanted, float dt) => Math.Max(0f, Math.Min(1f, open01 + (wanted ? dt : -dt) / DoorSec));

    /// <summary>Degrees a second the leg may turn now.</summary>
    public static float LegSpeed(float foldDegrees, float doorsOpen01) => doorsOpen01 >= Clear01 ? foldDegrees / LegSec : 0f;
}
