using BoscaliSummer.Core.Math;
using System.Globalization;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Domain;

internal enum GlidePhase { Boost, Glide, Terminal }

internal readonly struct GlidePlan
{
    public readonly GlidePhase Phase;
    public readonly float Altitude;
    public readonly float Lateral;

    public GlidePlan(GlidePhase phase, float altitude, float lateral)
    {
        Phase = phase;
        Altitude = altitude;
        Lateral = lateral;
    }
}

internal static class GlideProfile
{
    public const float Ceiling = 24000f;
    public const float SkipAmplitude = 3000f;
    public const float SkipPeriod = 30f;
    public const int Skips = 3;
    public const float WeaveAmplitude = 2500f;
    public const float WeavePeriod = 23f;
    public const float BoostTime = 22f;
    // It falls clear and runs ahead of its carrier before it climbs: the bay it leaves is above it.
    public const float ClearTime = 3f;
    public const float ApexWindow = 6f;

    public const float PlasmaSpeed = 2000f;
    public const float PlasmaOffSpeed = 1900f;
    public const float PlasmaAltitude = 20000f;
    public const float NudgeReach = 30000f;

    public static float TerminalRange(float altitude) => Mathf.Max(15000f, altitude * 1.2f);

    public static GlidePlan Plan(float time, float groundRange, float altitude, float seed = 0f, bool terminal = false)
    {
        if (terminal || groundRange < TerminalRange(altitude)) return new GlidePlan(GlidePhase.Terminal, 0f, 0f);
        if (time < BoostTime) return new GlidePlan(GlidePhase.Boost, time < ClearTime ? altitude : Ceiling, 0f);
        float t = time - BoostTime;

        float skip = t < Skips * SkipPeriod ? SkipAmplitude * Mathf.Sin(2f * Mathf.PI * t / SkipPeriod) : 0f;
        float w = t + seed * 17.3f;

        float fade = Mathf.Clamp01((groundRange - TerminalRange(altitude)) / 30000f);
        return new GlidePlan(GlidePhase.Glide, Ceiling + skip,
            WeaveAmplitude * fade * Mathf.Sin(2f * Mathf.PI * w / WeavePeriod));
    }

    public static float ApexAge(int skip) => BoostTime + (skip - 0.75f) * SkipPeriod;

    public static int SkipAt(float age)
    {
        for (int k = 1; k <= Skips; k++)
            if (Mathf.Abs(age - ApexAge(k)) <= ApexWindow) return k;
        return 0;
    }

    public static bool Glow(GlidePhase phase, float age, float speed, float altitude, bool glowing = false) =>
        (phase == GlidePhase.Glide && SkipAt(age) > 0) ||
        (glowing ? speed > PlasmaOffSpeed && altitude > PlasmaAltitude - 500f : speed > PlasmaSpeed && altitude > PlasmaAltitude);

    public static float SheathGlow(float speed) => Mathf.Clamp01((speed - 1500f) / 1200f);

    public static bool CanNudge(float metersFromAim) => metersFromAim <= NudgeReach;

    public static float FlapAngle(GlidePhase phase, float age)
    {
        if (phase == GlidePhase.Terminal) return 18f;
        float t = age - BoostTime;
        if (phase == GlidePhase.Boost || t >= Skips * SkipPeriod) return 0f;
        return -10f * Mathf.Sin(2f * Mathf.PI * t / SkipPeriod);
    }

    public static string ShiftText(float meters) =>
        "SHIFTED +" + (meters / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " km";
}

internal enum HamilcarPhase : byte { Release, Glide, Final, Flare, Slide, Unload, Husk, Lost }

internal readonly struct HamilcarPose
{
    public readonly float Fold, Visor, Ramp, Roll, Spin;

    public HamilcarPose(float fold, float visor, float ramp, float roll, float spin)
    {
        Fold = fold;
        Visor = visor;
        Ramp = ramp;
        Roll = roll;
        Spin = spin;
    }
}

/// <summary>
/// Flight plan of the Hamilcar cargo glider: glide reach, landing-zone search, final, flare, slide and unloading of its
/// vehicle, with speed, height, nose pose and HUD text for each phase.
/// </summary>
internal static class HamilcarProfile
{
    public const float GlideRatio = 15f;
    public const float MaxReach = 45000f;
    public const float StandOff = 250f;
    public const float RingStep = 40f, RingMax = 240f;
    public const int RingPoints = 8;
    public const float BackStep = 150f, BackMax = 1500f;
    public const float GlideSpeed = 120f;
    public const float FinalSpeed = 60f;
    public const float TouchSpeed = 34f;
    public const float GateRange = 700f, GateHeight = 70f;
    public const float FlareRange = 160f, FlareHeight = 9f;
    public const float TouchSink = 1.5f;
    public const float SlideDecel = 12f;
    public const float MaxAccel = 25f;
    public const float MaxTurnRate = 12f;
    public const float DeployStart = 0.4f, DeployEnd = 1.6f;
    public const float UnloadSeconds = 3.2f;
    public const float RollOff = 6f;
    public const float HuskSeconds = 180f;
    public const float RestHeight = 0.03f;

    public const float SlideDistance = TouchSpeed * TouchSpeed / (2f * SlideDecel);
    public const float SlideSeconds = TouchSpeed / SlideDecel;
    public const float DropGain = 0.8f, MinSpeedCap = 35f;
    public const float LostHeight = 60f;
    public const float TouchSlack = 0.15f;
    public const float StopSpeed = 0.2f;
    public const float ArrestDecel = 12f;
    public const float FloorSink = 7f;
    public const float PropRpm = 1500f;
    public const float PropSpinUp = 1f;

    public const float VisorEnd = 1f, RampStart = 0.6f, RampEnd = 1.4f, RollStart = 1.4f;

    public const float OuterStow = -120f;
    public static readonly Vector3 OuterAxisR = new Vector3(-1f, -1f, 1f).normalized, OuterAxisL = new Vector3(-1f, 1f, -1f).normalized;

    private const int Rings = (int)(RingMax / RingStep + 0.5f);
    private const int BackSteps = (int)(BackMax / BackStep + 0.5f);
    public const int CandidateCount = 1 + Rings * RingPoints + BackSteps;

    private const float FlareLinear = TouchSink * FlareRange / (TouchSpeed * FlareHeight);

    public static float Reach(float heightAboveSpot) => Mathf.Clamp(GlideRatio * heightAboveSpot, 0f, MaxReach);

    public static Vector3 Centre(Vector3 launch, Vector3 target, float reach, out bool isShort) =>
        Centre(launch, target, reach, StandOff, out isShort);

    public static Vector3 Centre(Vector3 launch, Vector3 target, float reach, float standOff, out bool isShort)
    {
        Vector3 flat = new Vector3(target.x - launch.x, 0f, target.z - launch.z);
        float distance = flat.magnitude;
        Vector3 direction = distance > 1e-3f ? flat / distance : Vector3.forward;
        float along = Mathf.Max(0f, distance - Mathf.Max(0f, standOff));
        isShort = along > reach;
        if (isShort) along = reach;
        return new Vector3(launch.x + direction.x * along, target.y, launch.z + direction.z * along);
    }

    public static Vector2 Candidate(int i, float seed01)
    {
        if (i <= 0 || i >= CandidateCount) return Vector2.zero;
        i--;
        if (i >= Rings * RingPoints) return new Vector2(0f, -BackStep * (i - Rings * RingPoints + 1));
        float radius = RingStep * (1 + i / RingPoints);
        float angle = 2f * Mathf.PI * ((i % RingPoints) / (float)RingPoints + seed01);
        return new Vector2(Mathf.Sin(angle) * radius, Mathf.Cos(angle) * radius);
    }

    public static float SpeedCap(float releaseSpeed, float dropped) =>
        Mathf.Max(MinSpeedCap, Mathf.Sqrt(releaseSpeed * releaseSpeed + 2f * Scalar.Pull * DropGain * Mathf.Max(0f, dropped)));

    public static float PhaseSpeed(HamilcarPhase phase, float distToTouchdown)
    {
        switch (phase)
        {
            case HamilcarPhase.Final: return Mathf.Lerp(GlideSpeed, FinalSpeed, Mathf.InverseLerp(GateRange, FlareRange, distToTouchdown));
            case HamilcarPhase.Flare: return Mathf.Lerp(FinalSpeed, TouchSpeed, Mathf.InverseLerp(FlareRange, 0f, distToTouchdown));
            case HamilcarPhase.Slide: return Mathf.Sqrt(Mathf.Max(0f, TouchSpeed * TouchSpeed - 2f * SlideDecel * distToTouchdown));
            case HamilcarPhase.Unload:
            case HamilcarPhase.Husk: return 0f;
            default: return GlideSpeed;
        }
    }

    public static float PathHeight(HamilcarPhase phase, float distToTouchdown, float glideSlopeHeight)
    {
        switch (phase)
        {
            case HamilcarPhase.Final: return Mathf.Lerp(GateHeight, FlareHeight, Mathf.InverseLerp(GateRange, FlareRange, distToTouchdown));
            case HamilcarPhase.Flare: return FlareCurve(Mathf.Clamp01(distToTouchdown / FlareRange));
            case HamilcarPhase.Slide:
            case HamilcarPhase.Unload:
            case HamilcarPhase.Husk: return 0f;
            default: return Mathf.Max(GateHeight, glideSlopeHeight);
        }
    }

    private static float FlareCurve(float u) => FlareHeight * u * (FlareLinear + (1f - FlareLinear) * u);

    public static float SinkLimit(float aboveFloor) => FloorSink + Mathf.Sqrt(2f * ArrestDecel * Mathf.Max(0f, aboveFloor));

    public static HamilcarPhase Next(HamilcarPhase phase, float age, float distToTouchdown, float heightAboveGround, float speed, float phaseAge, bool hasLandingZone)
    {
        if (phase <= HamilcarPhase.Flare && !hasLandingZone && heightAboveGround <= LostHeight) return HamilcarPhase.Lost;
        switch (phase)
        {
            case HamilcarPhase.Release: return age >= DeployEnd ? HamilcarPhase.Glide : phase;
            case HamilcarPhase.Glide: return distToTouchdown <= GateRange ? HamilcarPhase.Final : phase;
            case HamilcarPhase.Final: return distToTouchdown <= FlareRange ? HamilcarPhase.Flare : phase;
            case HamilcarPhase.Flare: return heightAboveGround <= RestHeight + TouchSlack ? HamilcarPhase.Slide : phase;
            case HamilcarPhase.Slide: return speed <= StopSpeed ? HamilcarPhase.Unload : phase;
            case HamilcarPhase.Unload: return phaseAge >= UnloadSeconds ? HamilcarPhase.Husk : phase;
            default: return phase;
        }
    }

    public static HamilcarPose Pose(HamilcarPhase phase, float age, float phaseAge)
    {
        float fold = 1f - Ease(DeployStart, DeployEnd, age);
        float spin = phase <= HamilcarPhase.Flare ? Ease(DeployEnd, DeployEnd + PropSpinUp, age)
            : phase == HamilcarPhase.Slide ? 1f - Ease(0f, SlideSeconds, phaseAge) : 0f;
        if (phase != HamilcarPhase.Unload && phase != HamilcarPhase.Husk) return new HamilcarPose(fold, 0f, 0f, 0f, spin);
        float t = phase == HamilcarPhase.Husk ? UnloadSeconds : phaseAge;
        return new HamilcarPose(fold, Ease(0f, VisorEnd, t), Ease(RampStart, RampEnd, t), Ease(RollStart, UnloadSeconds, t), 0f);
    }

    private static float Ease(float from, float to, float t) => Mathf.Clamp01(Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, t)));

    public const string DownText = "HAMILCAR DOWN", DownDetail = "HEXHOUND OUT";
    public const string ShortText = "HAMILCAR SHORT";
    public const string LostText = "HAMILCAR LOST";

    public static string Km(float metres) => (metres / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " KM";

    private static readonly string[] Held = new string[1000];

    public static string HudText(float metres)
    {
        int tenths = Mathf.RoundToInt(metres / 100f);
        return tenths >= 0 && tenths < Held.Length ? Held[tenths] ??= "HAMILCAR " + Km(tenths * 100f) : "HAMILCAR " + Km(metres);
    }

    public static string HudDetail(HamilcarPhase phase)
    {
        switch (phase)
        {
            case HamilcarPhase.Release:
            case HamilcarPhase.Glide: return "GLIDE";
            case HamilcarPhase.Final: return "FINAL";
            case HamilcarPhase.Flare: return "FLARE";
            case HamilcarPhase.Slide:
            case HamilcarPhase.Unload: return "ROLLING OUT";
            default: return "";
        }
    }

    public static string ShortDetail(float metres) => "LZ " + Km(metres) + " FROM TARGET";

    public static string LostDetail(bool shotDown) => shotDown ? "SHOT DOWN" : "NO LANDING ZONE";

    public static float HudProgress(HamilcarPhase phase, float distToTouchdown, float startDist, float phaseAge)
    {
        switch (phase)
        {
            case HamilcarPhase.Release:
            case HamilcarPhase.Glide:
                if (startDist > GateRange)
                    return Mathf.Clamp01(1f - (distToTouchdown - GateRange) / (startDist - GateRange)) * 0.65f;
                return phase == HamilcarPhase.Release ? 0.05f : 0.35f;
            case HamilcarPhase.Final: return 0.65f + Mathf.InverseLerp(GateRange, FlareRange, distToTouchdown) * 0.15f;
            case HamilcarPhase.Flare: return 0.80f + Mathf.InverseLerp(FlareRange, 0f, distToTouchdown) * 0.10f;
            case HamilcarPhase.Slide: return 0.90f + Mathf.Clamp01(phaseAge / SlideSeconds) * 0.05f;
            case HamilcarPhase.Unload: return 0.95f + Mathf.Clamp01(phaseAge / UnloadSeconds) * 0.05f;
            case HamilcarPhase.Husk: return 1f;
            default: return 0f;
        }
    }
}

/// <summary>
/// Five-phase clip-on glide-wing + parachute drop sequence for Q-UGV-4 Fenrir (VG_Hadrian):
/// Release (wing unfold) -> Glide (10:1 stealth approach) -> Separate (flare, jettison wing kit, pop chute)
/// -> Chute (6.5 m/s vertical descent, legs extend to landing brace) -> Touchdown (0.8 s leg squat &amp; chute cut) -> Done.
/// </summary>
internal enum HadrianPhase : byte { Release, Glide, Separate, Chute, Touchdown, Done, Lost }

internal readonly struct HadrianPose
{
    public readonly float Fold;
    public readonly bool WingKitDetached;
    public readonly float ParachuteDeploy;
    public readonly float LegExtend;
    public readonly float Squat;
    public readonly bool ChuteCut;

    public HadrianPose(float fold, bool wingKitDetached, float parachuteDeploy, float legExtend, float squat, bool chuteCut)
    {
        Fold = fold;
        WingKitDetached = wingKitDetached;
        ParachuteDeploy = parachuteDeploy;
        LegExtend = legExtend;
        Squat = squat;
        ChuteCut = chuteCut;
    }
}

/// <summary>
/// Flight plan of the glide wing and parachute that deliver a Fenrir robot dog: reach, drop point, wing jettison, chute
/// descent and touchdown, with pose and HUD text for each phase.
/// </summary>
internal static class HadrianProfile
{
    public const float TotalMassKg = 420f;
    public const float FenrirMassKg = 340f;
    public const float WingKitMassKg = 80f;
    public const float RadarSize = 0.10f;
    public const float IrIntensity = 0.02f;

    public const float GlideRatio = 10f;
    public const float MaxReach = 24000f;
    public const float StandOff = 150f;
    public const float PackSpreadRadius = 35f;

    public const float RingStep = 35f, RingMax = 210f;
    public const int RingPoints = 8;
    public const float BackStep = 120f, BackMax = 960f;

    public const float GlideSpeed = 90f;
    public const float SeparateSpeed = 45f;
    public const float SeparateRange = 180f;
    public const float SeparateHeight = 120f;
    public const float ChuteSinkSpeed = 6.5f;
    public const float ChuteHorizontalSpeed = 8f;
    public const float MaxAccel = 26f;
    public const float MaxTurnRate = 22f;

    public const float DeployStart = 0.25f, DeployEnd = 0.90f;
    public const float SeparateFlareSeconds = 1.1f;
    public const float ParachuteOpenSeconds = 1.0f;
    public const float TouchdownSeconds = 0.8f;

    public const float RestHeight = 0.05f;
    public const float TouchSlack = 0.25f;
    public const float LostHeight = 45f;
    public const float MaxSlopeCos = 0.82f; // <= ~35 deg terrain slope (vertical leg drop needs no runway)

    public const float DropGain = 0.8f, MinSpeedCap = 30f;
    public const float ArrestDecel = 14f, FloorSink = 6f;

    private const int Rings = (int)(RingMax / RingStep + 0.5f);
    private const int BackSteps = (int)(BackMax / BackStep + 0.5f);
    public const int CandidateCount = 1 + Rings * RingPoints + BackSteps;

    public static float Reach(float heightAboveSpot) => Mathf.Clamp(GlideRatio * heightAboveSpot, 0f, MaxReach);

    public static Vector3 Centre(Vector3 launch, Vector3 target, float reach, out bool isShort) =>
        Centre(launch, target, reach, StandOff, out isShort);

    public static Vector3 Centre(Vector3 launch, Vector3 target, float reach, float standOff, out bool isShort) =>
        HamilcarProfile.Centre(launch, target, reach, standOff, out isShort);

    public static bool SlopeAccepted(float normalY) => float.IsFinite(normalY) && normalY >= MaxSlopeCos;

    /// <summary>
    /// Fans concurrent pack drops into a +/-35 m flanking semicircle around the drop centre so multiple Fenrirs never stack.
    /// Drop 0 lands on centre; drops 1+ alternate port/starboard along an arc with subtle radial jitter from seed01.
    /// </summary>
    public static Vector2 PackOffset(int dropIndex, float seed01)
    {
        if (dropIndex <= 0) return Vector2.zero;
        int ring = (dropIndex - 1) / 6;
        int slot = (dropIndex - 1) % 6;
        float side = (slot & 1) == 0 ? 1f : -1f;
        int pair = slot / 2; // 0 = flank, 1 = forward-flank, 2 = aft-flank
        float baseDeg = pair == 0 ? 90f : pair == 1 ? 45f : 135f;
        float jitterDeg = (Mathf.Clamp01(seed01) - 0.5f) * 16f;
        float rad = (side * baseDeg + jitterDeg) * Mathf.Deg2Rad;
        float radius = PackSpreadRadius * (1f + ring * 0.55f);
        return new Vector2(Mathf.Sin(rad) * radius, Mathf.Cos(rad) * radius);
    }

    public static Vector2 Candidate(int i, float seed01)
    {
        if (i <= 0 || i >= CandidateCount) return Vector2.zero;
        i--;
        if (i >= Rings * RingPoints) return new Vector2(0f, -BackStep * (i - Rings * RingPoints + 1));
        float radius = RingStep * (1 + i / RingPoints);
        float angle = 2f * Mathf.PI * ((i % RingPoints) / (float)RingPoints + seed01);
        return new Vector2(Mathf.Sin(angle) * radius, Mathf.Cos(angle) * radius);
    }

    public static float SpeedCap(float releaseSpeed, float dropped) =>
        Mathf.Max(MinSpeedCap, Mathf.Sqrt(releaseSpeed * releaseSpeed + 2f * Scalar.Pull * DropGain * Mathf.Max(0f, dropped)));

    public static float PhaseSpeed(HadrianPhase phase, float distToDrop, float phaseAge = 0f)
    {
        switch (phase)
        {
            case HadrianPhase.Separate:
                float u = Mathf.Clamp01(Mathf.Max(Mathf.InverseLerp(SeparateRange, 0f, distToDrop), phaseAge / SeparateFlareSeconds));
                return Mathf.Lerp(GlideSpeed, SeparateSpeed, u);
            case HadrianPhase.Chute:
                return Mathf.Lerp(0f, ChuteHorizontalSpeed, Mathf.Clamp01(distToDrop / 40f));
            case HadrianPhase.Touchdown:
            case HadrianPhase.Done:
                return 0f;
            default:
                return GlideSpeed;
        }
    }

    public static float PathHeight(HadrianPhase phase, float distToDrop, float glideSlopeHeight)
    {
        switch (phase)
        {
            case HadrianPhase.Separate:
                return SeparateHeight;
            case HadrianPhase.Chute:
            case HadrianPhase.Touchdown:
            case HadrianPhase.Done:
                return 0f;
            default:
                return Mathf.Max(SeparateHeight, glideSlopeHeight);
        }
    }

    public static float SinkLimit(float aboveFloor) => FloorSink + Mathf.Sqrt(2f * ArrestDecel * Mathf.Max(0f, aboveFloor));

    public static HadrianPhase Next(HadrianPhase phase, float age, float distToDrop, float heightAboveGround, float speed, float phaseAge, bool hasLandingZone)
    {
        if (phase <= HadrianPhase.Separate && !hasLandingZone && heightAboveGround <= LostHeight) return HadrianPhase.Lost;
        switch (phase)
        {
            case HadrianPhase.Release:
                return age >= DeployEnd ? HadrianPhase.Glide : phase;
            case HadrianPhase.Glide:
                return distToDrop <= SeparateRange || (hasLandingZone && heightAboveGround <= SeparateHeight)
                    ? HadrianPhase.Separate : phase;
            case HadrianPhase.Separate:
                return phaseAge >= SeparateFlareSeconds || speed <= SeparateSpeed + 2f || heightAboveGround <= SeparateHeight * 0.85f
                    ? HadrianPhase.Chute : phase;
            case HadrianPhase.Chute:
                return heightAboveGround <= RestHeight + TouchSlack ? HadrianPhase.Touchdown : phase;
            case HadrianPhase.Touchdown:
                return phaseAge >= TouchdownSeconds ? HadrianPhase.Done : phase;
            default:
                return phase;
        }
    }

    public static HadrianPose Pose(HadrianPhase phase, float age, float phaseAge)
    {
        float fold = 1f - Ease(DeployStart, DeployEnd, age);
        switch (phase)
        {
            case HadrianPhase.Release:
            case HadrianPhase.Glide:
            case HadrianPhase.Lost:
                return new HadrianPose(fold, wingKitDetached: false, parachuteDeploy: 0f, legExtend: 0f, squat: 0f, chuteCut: false);
            case HadrianPhase.Separate:
                return new HadrianPose(0f, wingKitDetached: false, parachuteDeploy: 0f, legExtend: 0f, squat: 0f, chuteCut: false);
            case HadrianPhase.Chute:
                float chute = Ease(0f, ParachuteOpenSeconds, phaseAge);
                float legs = Ease(0.35f, 1.85f, phaseAge);
                return new HadrianPose(0f, wingKitDetached: true, parachuteDeploy: chute, legExtend: legs, squat: 0f, chuteCut: false);
            case HadrianPhase.Touchdown:
                float squat = Mathf.Clamp01(phaseAge / TouchdownSeconds);
                return new HadrianPose(0f, wingKitDetached: true, parachuteDeploy: 1f, legExtend: 1f, squat: squat, chuteCut: phaseAge >= TouchdownSeconds * 0.45f);
            default:
                return new HadrianPose(0f, wingKitDetached: true, parachuteDeploy: 0f, legExtend: 1f, squat: 1f, chuteCut: true);
        }
    }

    private static float Ease(float from, float to, float t) => Mathf.Clamp01(Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, t)));

    public const string DownText = "FENRIR ON DECK", DownDetail = "ROBODOG ACTIVE";
    public const string ShortText = "FENRIR SHORT";
    public const string LostText = "FENRIR LOST";

    private static readonly string[] Held = new string[1000];

    public static string HudText(float metres)
    {
        int tenths = Mathf.RoundToInt(metres / 100f);
        return tenths >= 0 && tenths < Held.Length ? Held[tenths] ??= "FENRIR " + HamilcarProfile.Km(tenths * 100f) : "FENRIR " + HamilcarProfile.Km(metres);
    }

    public static string HudDetail(HadrianPhase phase)
    {
        switch (phase)
        {
            case HadrianPhase.Release:
            case HadrianPhase.Glide: return "GLIDE";
            case HadrianPhase.Separate: return "SEPARATE";
            case HadrianPhase.Chute: return "CHUTE";
            case HadrianPhase.Touchdown: return "TOUCHDOWN";
            default: return "";
        }
    }

    public static string ShortDetail(float metres) => "LZ " + HamilcarProfile.Km(metres) + " FROM TARGET";

    public static string LostDetail(bool shotDown) => shotDown ? "SHOT DOWN" : "NO DROP ZONE";

    public static float HudProgress(HadrianPhase phase, float distToDrop, float startDist, float phaseAge, float agl = SeparateHeight)
    {
        switch (phase)
        {
            case HadrianPhase.Release:
            case HadrianPhase.Glide:
                if (startDist > SeparateRange)
                    return Mathf.Clamp01(1f - (distToDrop - SeparateRange) / (startDist - SeparateRange)) * 0.65f;
                return phase == HadrianPhase.Release ? 0.05f : 0.35f;
            case HadrianPhase.Separate:
                return 0.65f + Mathf.Clamp01(phaseAge / SeparateFlareSeconds) * 0.10f;
            case HadrianPhase.Chute:
                return 0.75f + Mathf.Clamp01(1f - agl / SeparateHeight) * 0.20f;
            case HadrianPhase.Touchdown:
                return 0.95f + Mathf.Clamp01(phaseAge / TouchdownSeconds) * 0.05f;
            case HadrianPhase.Done:
                return 1f;
            default:
                return 0f;
        }
    }
}
