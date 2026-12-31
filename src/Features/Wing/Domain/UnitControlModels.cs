using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Wing.Domain;

/// <summary>
/// Pure-domain unit category mirroring <c>BoscaliSummer.Core.State.UnitControlKind</c> byte values
/// without pulling Unity/game types into offline net8.0 domain tests.
/// </summary>
internal enum SurfaceUnitKind : byte
{
    None = 0,
    GroundVehicle = 1,
    Ship = 2,
    Emplacement = 3,
    Aircraft = 4,
}

internal enum SurfaceCameraMode : byte
{
    Orbit = 0,
    Optic = 1,
    Bridge = 2,
    Binoculars = 3,
    Cockpit = 4,
}

internal enum ViewLoss : byte
{
    /// <summary>The camera stays where it is.</summary>
    Keep,
    /// <summary>The game lets go of what it followed.</summary>
    LetGo,
    /// <summary>The camera lets go and goes back to the driven unit.</summary>
    Return,
}

/// <summary>What happens to the camera when the game tells it to follow nothing.</summary>
internal static class ViewLossRules
{
    /// <remarks>
    /// Only the unit's own view may keep the camera. In the game's views it hangs on the followed unit (a missile, say) and
    /// would be destroyed along with it.
    /// </remarks>
    public static ViewLoss Decide(bool unitView, bool onWreck, bool driving, bool gameMaster) =>
        unitView ? (onWreck || driving ? ViewLoss.Keep : ViewLoss.LetGo)
        : driving && !onWreck && !gameMaster ? ViewLoss.Return : ViewLoss.LetGo;
}

internal enum TurretAiStance : byte
{
    Defense = 0,
    Engage = 1,
    Hold = 2,
}

internal enum TelegraphOrder : byte
{
    FullAstern = 0,
    HalfAstern = 1,
    AllStop = 2,
    DeadSlow = 3,
    Slow = 4,
    Half = 5,
    Full = 6,
    Flank = 7,
}

internal enum WeaponGroupCategory : byte
{
    Cannon = 0,
    Autocannon = 1,
    Missile = 2,
    Rocket = 3,
    Laser = 4,
    Artillery = 5,
    PointDefense = 6,
}

internal enum BallisticStatus : byte
{
    None = 0,
    Ready = 1,
    LeadSolution = 2,
    Blocked = 3,
    OutOfRange = 4,
    ElevationLimit = 5,
    NoAmmo = 6,
    Reloading = 7,
    Stowed = 8,
}

internal enum HomeAircraftStatus : byte
{
    None = 0,
    Orbiting = 1,
    Hovering = 2,
    Destroyed = 3,
}

/// <summary>
/// Compact player input / Mirage client-to-server command packet for surface, naval, and emplacement possession.
/// Steering uses player convention: +1 = right / starboard, -1 = left / port.
/// </summary>
internal struct SurfaceControlInput
{
    public float Throttle;
    public float Steer;
    public float Brake;

    public float AimDirX;
    public float AimDirY;
    public float AimDirZ;

    public float AimPointX;
    public float AimPointY;
    public float AimPointZ;
    public bool HasAimPoint;

    public uint TargetPersistentId;
    public int SelectedGroupIndex;

    public bool FireHeld;
    public bool RippleFire;
    public bool CountermeasurePressed;
    public bool DeployToggle;
    public bool RadarToggle;
    public TurretAiStance TurretStance;
    public bool HeadingHoldActive;
    public uint Seq;

    public Vec3 AimDir
    {
        readonly get => new Vec3(AimDirX, AimDirY, AimDirZ);
        set
        {
            AimDirX = value.X;
            AimDirY = value.Y;
            AimDirZ = value.Z;
        }
    }

    public Vec3 AimPoint
    {
        readonly get => new Vec3(AimPointX, AimPointY, AimPointZ);
        set
        {
            AimPointX = value.X;
            AimPointY = value.Y;
            AimPointZ = value.Z;
        }
    }

    public readonly bool HasAimDir => AimDirX * AimDirX + AimDirY * AimDirY + AimDirZ * AimDirZ > 1e-6f;
}

/// <summary>
/// One weapon-group row in the surface/naval HUD weapon strip.
/// </summary>
internal struct WeaponGroupHudSlot
{
    public int GroupIndex;
    public string Name;
    public WeaponGroupCategory Category;
    public int Ammo;
    public int MaxAmmo;
    /// <summary>Normalized readiness in [0, 1] where 1 means loaded and ready to fire.</summary>
    public float Reload01;
    public bool Reloading;
    public bool Ready;
    public bool IsSelected;
    public bool IsAutonomousPd;
    public TurretAiStance Stance;
    public int StationCount;
    public bool RequiresRadar;
    public bool RadarLinked;
}

/// <summary>
/// Camera framing and optics telemetry shared between runtime camera rig and HUD presentation.
/// </summary>
internal struct UnitCameraTelemetry
{
    public SurfaceCameraMode Mode;
    public float ZoomFovDeg;
    public float DefaultFovDeg;
    public float ZoomMagnification;
    public string StationLabel;
    public float CameraYawDeg;
    public float CameraPitchDeg;
    public bool Stabilized;
    public bool NightVisionActive;
}

/// <summary>
/// Tactical map Fire Control Computer snapshot for artillery, MLRS, SAM, and >=90mm naval gun indirect fire.
/// </summary>
internal struct FireControlMapSnapshot
{
    public bool Active;
    public bool Supported;
    public bool HighArcSelected;
    public float MinRangeMeters;
    public float MaxRangeMeters;
    public Vec3 AimPoint;
    public bool HasAimPoint;
    public float RangeMeters;
    public float FlightTimeSeconds;
    public float ElevationDeg;
    public BallisticStatus Status;
    public string TargetLabel;
}

/// <summary>
/// Zero-allocation reusable presentation snapshot filled by runtime and read by surface/naval HUD & camera UI.
/// </summary>
internal sealed class UnitHudSnapshot
{
    public const int MaxWeaponSlots = 12;

    // Identity & health
    public bool Active;
    public uint UnitPersistentId;
    public string Callsign = string.Empty;
    public string UnitTypeName = string.Empty;
    public SurfaceUnitKind Kind;
    public float HullHealth01;
    public bool IsDisabled;

    // Kinematics, turret & helm
    public float SpeedMps;
    public float MaxSpeedMps;
    public float HeadingDeg;
    public float HullRelativeTurretAzimuthDeg;
    public float TurretElevationDeg;
    public bool HasTurret;
    /// <summary>Player-convention rudder in [-1, 1]: +1 = starboard/right, -1 = port/left.</summary>
    public float RudderNormalized;
    /// <summary>Vanilla Ship.AllowedSteerRate in [0, 1] (0.1 during carrier flight ops).</summary>
    public float AllowedSteerRate = 1f;
    /// <summary>Yaw rate in deg/s (+ = turning right/starboard).</summary>
    public float RateOfTurnDegPerSec;
    public TelegraphOrder Telegraph = TelegraphOrder.AllStop;
    public float NormalizedThrottle;
    public bool HeadingHoldActive;
    public float HeadingHoldTargetDeg;
    public bool CruiseControlActive;
    public bool BrakeActive;
    public bool AutoStopActive;

    // Deploy, sensors & assault carrier cargo
    public bool CanDeploy;
    public bool IsDeployed;
    public bool IsDeployTransitioning;
    public bool HasOnboardRadar;
    public bool HasLinkedRadar;
    public bool RadarActive;
    public bool RadarJammed;
    public int RadarGuidingCount;
    public bool CanDeployCargo;
    public int CargoCount;
    public bool CargoDeploying;
    public bool CanLaunchDrone;
    public bool CanDive;
    public bool IsDived;
    public bool GoesUp;
    public float KeelDepthMeters;

    // Camera & ballistics
    public UnitCameraTelemetry Camera;
    public BallisticStatus BallisticStatus;
    public Vec3 AimPoint;
    public bool HasAimPoint;
    public Vec3 BoreDirection;
    public Vec3 BorePoint;
    public bool HasBorePoint;
    public Vec3 LeadPoint;
    public bool HasLeadPoint;
    public float ImpactRangeMeters;
    public float FlightTimeSeconds;
    public float BlockedDistanceMeters;
    public float ReloadProgress01;

    // Locked target
    public bool HasLockedTarget;
    public uint LockedTargetId;
    public string LockedTargetName = string.Empty;
    public float LockedTargetRangeMeters;
    public float LockedTargetClosureMps;
    public float LockedTargetBearingDeg;
    public bool LockedTargetRadarTracked;

    // Weapon groups
    public readonly WeaponGroupHudSlot[] WeaponSlots = new WeaponGroupHudSlot[MaxWeaponSlots];
    public int WeaponSlotCount;
    public int SelectedGroupIndex = -1;
    public TurretAiStance UnselectedStance = TurretAiStance.Defense;
    public bool AutonomousPdEnabled = true;

    // Threats & combat feedback
    public int IncomingThreatCount;
    public float ClosestThreatBearingDeg;
    public float ClosestThreatRangeMeters;
    public bool HasThreatBearing;
    public float HitmarkerTimer;
    public bool HitmarkerIsKill;
    public float HitDirectionTimer;
    public float HitDirectionBearingDeg;
    public string StatusBanner = string.Empty;

    // Fire control map
    public FireControlMapSnapshot FireControlMap;

    // Possessor & home aircraft
    public string PossessorName = string.Empty;
    public HomeAircraftStatus HomeAircraft;
    public string HomeAircraftLabel = string.Empty;

    public void Clear()
    {
        Active = false;
        UnitPersistentId = 0u;
        Callsign = string.Empty;
        UnitTypeName = string.Empty;
        Kind = SurfaceUnitKind.None;
        HullHealth01 = 0f;
        IsDisabled = false;

        SpeedMps = 0f;
        MaxSpeedMps = 0f;
        HeadingDeg = 0f;
        HullRelativeTurretAzimuthDeg = 0f;
        TurretElevationDeg = 0f;
        HasTurret = false;
        RudderNormalized = 0f;
        AllowedSteerRate = 1f;
        RateOfTurnDegPerSec = 0f;
        Telegraph = TelegraphOrder.AllStop;
        NormalizedThrottle = 0f;
        HeadingHoldActive = false;
        HeadingHoldTargetDeg = 0f;
        CruiseControlActive = false;
        BrakeActive = false;
        AutoStopActive = false;

        CanDeploy = false;
        IsDeployed = false;
        IsDeployTransitioning = false;
        HasOnboardRadar = false;
        HasLinkedRadar = false;
        RadarActive = false;
        RadarJammed = false;
        RadarGuidingCount = 0;
        CanDeployCargo = false;
        CargoCount = 0;
        CargoDeploying = false;
        CanLaunchDrone = false;
        CanDive = false;
        IsDived = false;
        GoesUp = false;
        KeelDepthMeters = 0f;

        Camera = default;
        BallisticStatus = BallisticStatus.None;
        AimPoint = Vec3.Zero;
        HasAimPoint = false;
        BoreDirection = Vec3.Forward;
        BorePoint = Vec3.Zero;
        HasBorePoint = false;
        LeadPoint = Vec3.Zero;
        HasLeadPoint = false;
        ImpactRangeMeters = 0f;
        FlightTimeSeconds = 0f;
        BlockedDistanceMeters = 0f;
        ReloadProgress01 = 1f;

        HasLockedTarget = false;
        LockedTargetId = 0u;
        LockedTargetName = string.Empty;
        LockedTargetRangeMeters = 0f;
        LockedTargetClosureMps = 0f;
        LockedTargetBearingDeg = 0f;
        LockedTargetRadarTracked = false;

        Array.Clear(WeaponSlots, 0, WeaponSlots.Length);
        WeaponSlotCount = 0;
        SelectedGroupIndex = -1;
        UnselectedStance = TurretAiStance.Defense;
        AutonomousPdEnabled = true;

        IncomingThreatCount = 0;
        ClosestThreatBearingDeg = 0f;
        ClosestThreatRangeMeters = 0f;
        HasThreatBearing = false;
        HitmarkerTimer = 0f;
        HitmarkerIsKill = false;
        HitDirectionTimer = 0f;
        HitDirectionBearingDeg = 0f;
        StatusBanner = string.Empty;

        FireControlMap = default;

        PossessorName = string.Empty;
        HomeAircraft = HomeAircraftStatus.None;
        HomeAircraftLabel = string.Empty;
    }

    public static string FormatHomeAircraftLabel(HomeAircraftStatus status) => status switch
    {
        HomeAircraftStatus.Orbiting => "AIRCRAFT ORBITING",
        HomeAircraftStatus.Hovering => "AIRCRAFT HOVERING",
        HomeAircraftStatus.Destroyed => "AIRCRAFT LOST",
        _ => "NO AIRCRAFT",
    };

    public static string FormatCameraStationLabel(SurfaceCameraMode mode, bool isCarrierFlightDeck = false) => mode switch
    {
        SurfaceCameraMode.Optic => "GUNNER",
        SurfaceCameraMode.Bridge => isCarrierFlightDeck ? "FLIGHT DECK" : "BRIDGE",
        SurfaceCameraMode.Binoculars => "BINOCULARS",
        SurfaceCameraMode.Cockpit => "COCKPIT",
        _ => "EXTERNAL",
    };
}

/// <summary>
/// Pure-domain camera dimension, orbit distance, pivot height, and optic culling formulas shared by
/// <c>UnitControlCameraState</c> and offline tests across small IFVs, mechs (MW-9, QP-4), 16.5 m carriers (LDC-8),
/// 42 m land cruisers (Kolos), and naval warships.
/// </summary>
internal static class UnitCameraFraming
{
    public static void ComputeDimensions(
        SurfaceUnitKind kind,
        float unitMaxRadius,
        float defLength,
        float defWidth,
        float defHeight,
        out float radius,
        out float height,
        out float length)
    {
        if (kind == SurfaceUnitKind.Ship)
        {
            length = defLength > 8f ? defLength : MathF.Max(24f, unitMaxRadius * 1.8f);
            float geomR = (defLength > 8f || defWidth > 4f)
                ? 0.5f * MathF.Sqrt(defLength * defLength + defWidth * defWidth)
                : 0f;
            radius = MathF.Max(14f, MathF.Max(unitMaxRadius > 1f ? unitMaxRadius : length * 0.55f, geomR));
            height = defHeight > 4f ? defHeight : Scalar.Clamp(length * 0.18f, 8f, 34f);
            return;
        }

        if (kind == SurfaceUnitKind.Aircraft)
        {
            length = defLength > 4f ? defLength : MathF.Max(10f, unitMaxRadius * 1.5f);
            radius = MathF.Max(5f, unitMaxRadius);
            height = defHeight > 1.5f ? defHeight : 4f;
            return;
        }

        length = defLength > 2f ? defLength : MathF.Max(5f, unitMaxRadius * 1.4f);
        float groundGeomR = (defLength > 2f || defWidth > 2f)
            ? 0.5f * MathF.Sqrt(defLength * defLength + defWidth * defWidth)
            : 0f;
        // Tall vertical profiles (e.g. 6.6 m MW-9 walker) need vertical clearance factored into framing radius.
        float tallR = defHeight > 4f ? defHeight * 0.78f : 0f;
        float rawR = MathF.Max(unitMaxRadius > 1f ? unitMaxRadius : 5f, MathF.Max(groundGeomR, tallR));
        radius = Scalar.Clamp(rawR, 3.5f, 36f);
        height = defHeight > 1.2f ? defHeight : Scalar.Clamp(radius * 0.65f, 2.2f, 16f);
    }

    public static float BaseOrbitDistance(SurfaceUnitKind kind, float radius)
    {
        if (kind == SurfaceUnitKind.Ship)
            return Scalar.Clamp(radius * 1.65f, 32f, 220f);
        if (kind == SurfaceUnitKind.Emplacement)
            return Scalar.Clamp(radius * 2.4f, 10f, 36f);
        if (radius > 10f)
            return Scalar.Clamp(radius * 2.75f, 24f, 76f);
        return Scalar.Clamp(radius * 2.35f, 9.5f, 26f);
    }

    /// <summary>Height above the root that the outside view looks through: clear of the roof, so the reticle never rests on the own hull.</summary>
    public static float BaseOrbitPivotHeight(SurfaceUnitKind kind, float height, float spawnOffsetY, float length)
    {
        if (kind == SurfaceUnitKind.Ship)
            return Scalar.Clamp(height * 0.52f, 6.5f, 24f);
        float ride = spawnOffsetY > 0f ? spawnOffsetY : 0f;
        float aboveRoot = MathF.Max(height - ride, height * 0.45f);
        return aboveRoot + MathF.Max(0.7f, length * 0.14f);
    }

    /// <summary>A train: its root is its first bogie and the rest of it trails far behind, under the boom of the outside view.</summary>
    public static bool Trails(SurfaceUnitKind kind, float length, float unitMaxRadius) =>
        kind == SurfaceUnitKind.GroundVehicle && length > 30f && length > unitMaxRadius * 4f;

    /// <summary>
    /// How deep in front of the lens nothing is drawn when a grove stands in the way of the outside view: over half the boom,
    /// but never into the vehicle and never so deep that the ground at the foot of the picture is cut away.
    /// </summary>
    public static float WoodlandNearClip(float boom, float halfVehicle, float heightAboveGround, float lookDownDeg, float halfFovDeg)
    {
        float foot = (lookDownDeg + halfFovDeg) * (MathF.PI / 180f);
        float ground = foot > 0.01f
            ? heightAboveGround * MathF.Cos(halfFovDeg * (MathF.PI / 180f)) / MathF.Sin(foot)
            : float.MaxValue;
        return MathF.Min(MathF.Min(boom * 0.6f, boom - halfVehicle), ground * 0.9f);
    }

    /// <summary>The outside view stays over the waves with a ship and goes under them with a submarine, but never sits in the surface.</summary>
    public static float ClearOfSea(float cameraY, float seaY, float unitY)
    {
        float under = Math.Clamp((seaY - unitY - 4f) / 10f, 0f, 1f);
        under *= under * (3f - 2f * under);
        float above = Math.Max(cameraY, seaY + 1.15f);
        return above + (Math.Min(cameraY, seaY - 2f) - above) * under;
    }

    /// <summary>
    /// How far the outside view rises over a vehicle in a grove. The higher the lens, the more leaves can be cut before the
    /// ground goes with them; the vehicle stays in the lower half of the picture.
    /// </summary>
    public static float GroveLift(float boom) => MathF.Min(boom * 0.3f, 6f);

    /// <summary>The deepest cut from the sight or the binoculars: most of a grove seen from inside.</summary>
    public const float SightCutMetres = 20f;

    /// <summary>
    /// The same from the sight or the binoculars, given how far the nearest solid thing is along the middle and the foot of
    /// the picture: nothing solid is ever cut away.
    /// </summary>
    public static float SightNearClip(float solidAhead, float solidAtFoot, float halfFovDeg) =>
        MathF.Min(SightCutMetres, 0.9f * MathF.Min(solidAhead, solidAtFoot * MathF.Cos(halfFovDeg * (MathF.PI / 180f))));

    /// <summary>
    /// Tilt of the outside view when a unit is taken over: shallow enough that the crosshair lands where the gun can
    /// follow, not on the ground under its muzzle. Ships and very large units look down more.
    /// </summary>
    public static float DefaultOrbitPitchDeg(SurfaceUnitKind kind, float radius) =>
        kind == SurfaceUnitKind.Ship || radius > 10f ? -12f : -6f;

    /// <summary>Field of view of a sight with the given magnification over the plain view.</summary>
    public static float ZoomedFov(float plainFovDeg, float magnification) =>
        2f * MathF.Atan(MathF.Tan(plainFovDeg * 0.5f * Scalar.Deg2Rad) / MathF.Max(magnification, 1f)) / Scalar.Deg2Rad;

    /// <summary>How hard a shot throws the view, from its momentum: about 0.1 for a 25 mm round, 1 from a 155 mm shell on.</summary>
    public static float ShotKick(float roundMassKg, float muzzleVelocityMps) =>
        Scalar.Clamp(MathF.Sqrt(MathF.Max(roundMassKg * muzzleVelocityMps, 0f) / 24000f), 0.05f, 1f);

    public static float BinocularsEyeOffset(SurfaceUnitKind kind, float height, float spawnOffsetY)
    {
        if (kind == SurfaceUnitKind.Ship)
            return MathF.Max(8f, height + 4.0f);
        float ride = spawnOffsetY > 0f ? spawnOffsetY : 0f;
        float aboveRoot = MathF.Max(height - ride, height * 0.5f);
        return MathF.Max(3.2f, aboveRoot + 1.8f);
    }

    public static float OpticCullRadius(SurfaceUnitKind kind, float radius)
    {
        if (kind == SurfaceUnitKind.Ship) return 4.2f;
        return radius > 10f ? 3.8f : 2.1f;
    }

    public static bool SupportsBridgeView(SurfaceUnitKind kind, float length, float height) =>
        kind == SurfaceUnitKind.Ship || (kind == SurfaceUnitKind.GroundVehicle && length >= 25f && height >= 10f);
}
