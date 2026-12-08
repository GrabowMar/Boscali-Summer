using System.Collections.Generic;
using System.Globalization;
using System;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Domain;

internal enum DroneWeapon : byte { None, Gun, Guided }

internal enum DroneQuarry : byte { None, Air, Ground }

internal static class DroneLink
{
    public const float FullRangeM = 12000f, MaxRangeM = 40000f;

    public const float ForwardDeg = 8f, StareDeg = 25f;

    public static float Quality(float rangeM, float scale = 1f) => Mathf.Clamp01((MaxRangeM * scale - rangeM) / ((MaxRangeM - FullRangeM) * scale));

    public static bool InRange(float rangeM, float scale = 1f) => rangeM < MaxRangeM * scale;

    public static int Bars(float quality) => quality <= 0f ? 0 : Mathf.Clamp(Mathf.CeilToInt(quality * 5f), 1, 5);

    public static string Type(VanguardRole role)
    {
        switch (role)
        {
            case VanguardRole.Decoy: return "MALD-X";
            case VanguardRole.Jammer: return "MALD-J";
            case VanguardRole.Drone: return "REMORA";
            case VanguardRole.Glider: return "HAWC-X";
            case VanguardRole.Sentinel: return "GLAIVE-2A";
            case VanguardRole.Gunship: return "GLAIVE-2S";
            case VanguardRole.Scout: return "KESTREL";
            case VanguardRole.Lander: return "HAMILCAR";
            default: return "VANGUARD";
        }
    }

    public static string Job(VanguardRole role)
    {
        switch (role)
        {
            case VanguardRole.Decoy: return "BAIT";
            case VanguardRole.Jammer: return "SHADOW";
            case VanguardRole.Drone: return "ARCHER";
            case VanguardRole.Glider: return "SKIP";
            case VanguardRole.Sentinel: return "SENTINEL";
            case VanguardRole.Gunship: return "SPECTRE";
            case VanguardRole.Scout: return "SPOTTER";
            case VanguardRole.Lander: return "FREIGHT";
            default: return "";
        }
    }

    // What a steered drone can mark: aircraft and missiles for the AA airframes, ground units for the strikers, nothing for decoys and cargo.
    public static DroneQuarry Quarry(VanguardRole role, bool manta) => role switch
    {
        VanguardRole.Drone => manta ? DroneQuarry.Ground : DroneQuarry.Air,
        VanguardRole.Sentinel => DroneQuarry.Air,
        VanguardRole.Gunship or VanguardRole.Scout or VanguardRole.Glider => DroneQuarry.Ground,
        _ => DroneQuarry.None,
    };

    public static string Callsign(VanguardRole role, int ordinal) => Type(role) + " " + Mathf.Max(1, ordinal);

    public static string Callsign(string jsonKey, VanguardRole role, int ordinal) =>
        jsonKey == VanguardKeys.Manta ? "MANTA " + Mathf.Max(1, ordinal) : Callsign(role, ordinal);

    public static float Bearing(Vector3 from, Vector3 to)
    {
        float deg = Mathf.Atan2(to.x - from.x, to.z - from.z) * Mathf.Rad2Deg;
        return deg < 0f ? deg + 360f : deg;
    }

    public static float HorizonLift(float elevationDeg, float fovDeg) =>
        Mathf.Tan(-elevationDeg * Mathf.Deg2Rad) / Mathf.Tan(Mathf.Max(fovDeg, 0.1f) * 0.5f * Mathf.Deg2Rad);

    public static string Grid(float x, float z) => Digits(x) + " " + Digits(z);

    private static string Digits(float metres) => (((int)Mathf.Floor(metres / 10f) % 10000 + 10000) % 10000).ToString("0000");

    public static int LatencyMs(float quality) => Mathf.RoundToInt(40f + (1f - Mathf.Clamp01(quality)) * 560f);

    public static string Clock(float seconds)
    {
        int s = Mathf.Max(0, Mathf.FloorToInt(seconds));
        return (s / 60).ToString("00") + ":" + (s % 60).ToString("00");
    }
}

internal static class FormationSlot
{
    public static Vector3 Local(int slot)
    {
        int rank = slot / 2;
        float side = slot % 2 == 0 ? 1f : -1f;
        return new Vector3(side * (45f + 30f * rank), 5f * rank, -55f - 35f * rank);
    }

    public static Vector3 BigLocal(int slot)
    {
        int rank = slot / 2;
        float side = slot % 2 == 0 ? 1f : -1f;
        return new Vector3(side * (120f + 60f * rank), 12f + 6f * rank, -80f - 50f * rank);
    }

    public static int FirstFree(System.Collections.Generic.ICollection<int> used)
    {
        int slot = 0;
        while (used.Contains(slot)) slot++;
        return slot;
    }

    public static Vector3 World(Vector3 position, Vector3 forward, Vector3 right, Vector3 up, int slot, bool big, float span = 0f)
    {
        Vector3 local = big ? BigLocal(slot) : Local(slot);
        float clear = Mathf.Max(0f, span * 0.5f - 30f);
        local += new Vector3(Mathf.Sign(local.x) * clear, 0f, -clear * 0.5f);
        return position + right * local.x + up * local.y + forward * local.z;
    }
}

internal static class ArmIK
{
    public static Vector3 Elbow(Vector3 shoulder, Vector3 target, Vector3 pole, float upper, float lower, out Vector3 end)
    {
        Vector3 d = target - shoulder;
        float dist = d.magnitude;
        Vector3 dir = dist > 1e-4f ? d / dist : pole.sqrMagnitude > 1e-6f ? pole.normalized : Vector3.up;
        dist = Mathf.Clamp(dist, Mathf.Abs(upper - lower) + 1e-3f, upper + lower - 1e-3f);
        end = shoulder + dir * dist;
        float along = (upper * upper - lower * lower + dist * dist) / (2f * dist);
        float height = Mathf.Sqrt(Mathf.Max(0f, upper * upper - along * along));
        Vector3 perp = pole - dir * Vector3.Dot(pole, dir);
        if (perp.sqrMagnitude < 1e-6f) perp = Vector3.Cross(dir, Mathf.Abs(dir.y) < 0.9f ? Vector3.up : Vector3.right);
        return shoulder + dir * along + perp.normalized * height;
    }
}

internal enum GlaivePhase : byte { Launch, Ingress, Orbit, Depart }

internal static class GlaiveProfile
{
    public const float LaunchSeconds = 3f;
    public const float CruiseSpeed = 90f;
    public const float OrbitRadius = 450f;
    public const float OrbitHeight = 350f;
    public const float MinOrbitAgl = 150f;
    public const float CaptureRange = 900f;
    public const float Lookahead = 250f;
    public const float SlideSpeed = 60f;
    public const float HandOffShown = 50f;
    public const float Reach = 350f;
    public const float GunRange = 900f;
    public const float RetireHeight = 35f;
    public const float Endurance = 210f;
    public const float SurveyRadius = 3800f;
    public const float SurveyInterval = 1.5f;
    public const int SurveyCap = 24;
    public const float DesignationRange = 2200f;
    public const float ShotInterval = .2f;
    public const float BurstPeriod = 3f;
    public const float BurstLength = 1f;
    public const int Rounds = 240;
    public const float RecoilImpulse = 12f;
    public const float AimRate = 55f;
    public const float OrbitBank = 30f;
    public const float BankRate = 25f;
    public const float YawMin = -170f, YawMax = -10f;
    public const float PitchMin = -30f, PitchMax = 80f;

    public static float Height(float range) => Mathf.Clamp(range*.04f,OrbitHeight,1500f);
    public static bool Capture(float range,float agl,float age,float speed) =>
        age > LaunchSeconds+2f && range < CaptureRange && agl > 70f && speed > 45f && speed < 160f;

    public static bool Burst(float onStation) => onStation >= 1f && (onStation-1f)%BurstPeriod < BurstLength;

    public static bool CanFire(float distance,float heightBelow,float speed,float alignment) =>
        distance > 20f && distance <= GunRange && heightBelow > 30f && speed >= 45f && speed <= 150f && alignment >= .998f;
    public static bool Retire(float onStation) => onStation >= Endurance;
    public static bool MaySurvey(float flatRangeSquared, bool vehicle, bool ship) =>
        (vehicle || ship) && flatRangeSquared <= SurveyRadius * SurveyRadius;
    public static bool Crashing(float agl,float age) => age > 5f && agl <= RetireHeight;
    public static float Throttle(float speed) => Mathf.Clamp(.4f+(CruiseSpeed-speed)*.025f,0f,1f);
    public static float Bank(GlaivePhase phase) => phase == GlaivePhase.Orbit ? OrbitBank : 0f;

    public static Vector3 OrbitOffset(Vector3 radial,Vector3 forward)
    {
        radial.y=0f; forward.y=0f;
        float radius=radial.magnitude;
        Vector3 normal=radius > 1f ? radial/radius : (forward.sqrMagnitude > .01f ? forward.normalized : Vector3.forward);
        Vector3 tangent=new Vector3(-normal.z,0f,normal.x);
        float correction=Mathf.Clamp((OrbitRadius-radius)/OrbitRadius,-1f,1f);
        return (tangent+normal*correction).normalized*Lookahead;
    }

    public static Vector3 SlideStep(Vector3 toObjective,float dt)
    {
        Vector3 flat=Vector3.ClampMagnitude(new Vector3(toObjective.x,0f,toObjective.z),SlideSpeed*dt);
        return new Vector3(flat.x,toObjective.y,flat.z);
    }

    public static Vector2 GunAngles(Vector3 local) => new Vector2(Mathf.Atan2(local.x,local.z)*Mathf.Rad2Deg,
        Mathf.Atan2(-local.y,new Vector2(local.x,local.z).magnitude)*Mathf.Rad2Deg);

    public static Vector3 Barrel(float yaw,float pitch)
    {
        float y=yaw*Mathf.Deg2Rad, p=pitch*Mathf.Deg2Rad;
        return new Vector3(Mathf.Cos(p)*Mathf.Sin(y),-Mathf.Sin(p),Mathf.Cos(p)*Mathf.Cos(y));
    }
    public static Vector2 ClampGun(Vector2 angles) =>
        new Vector2(Mathf.Clamp(angles.x,YawMin,YawMax),Mathf.Clamp(angles.y,PitchMin,PitchMax));

    public static string HudText(GlaivePhase phase,int roundsLeft,float slide)
    {
        switch (phase)
        {
            case GlaivePhase.Depart: return roundsLeft <= 0 ? "SPECTRE WINCHESTER" : "SPECTRE OFF STATION";
            case GlaivePhase.Orbit: return slide >= HandOffShown ? HandOffText(slide) : "SPECTRE IN ORBIT";
            default: return "SPECTRE INBOUND";
        }
    }

    private static readonly string[] HandOff = new string[1000];
    private static string HandOffText(float slide)
    {
        int tenths = Mathf.RoundToInt(slide / 100f);
        return tenths >= 0 && tenths < HandOff.Length ? HandOff[tenths] ??= "HAND-OFF " + Km(tenths * 100f) : "HAND-OFF " + Km(slide);
    }

    public static string Km(float metres) => (metres/1000f).ToString("0.0",CultureInfo.InvariantCulture) + " km";
}

internal enum SentinelPhase : byte { Launch, Ingress, Brake, Hover, Drop }

internal static class SentinelProfile
{
    public const float BoostSeconds = 3f;
    public const float CruiseSpeed = 110f;
    public const float BrakeRange = 1200f;
    public const float MaxReach = 8000f;
    public const float FallbackRange = 3000f;
    public const float HoverHeight = 220f;
    public const float HoverSeconds = 210f;
    public const float SlideSpeed = 40f;
    public const float ParkRange = 150f, ParkSpeed = 6f, ParkDwell = 1f;

    public const float ReachGain = .35f, MaxClosure = 40f, ClimbGain = .5f, MaxClimb = 40f, VertBrake = 3f;
    public const float AccelGain = .8f, MaxHorizAccel = 6f, MaxVertAccel = 6f;

    public const float GunRange = 1500f, GunMinRange = 30f, GuardRadius = 1500f;
    public const float SlowAircraft = 140f, MinAirAgl = 10f, MinClosing = 20f;
    public const float PitchMin = -90f, PitchMax = 20f;
    public const float YawRate = 160f, PitchRate = 120f, AlignCos = .995f, SpinGate = .9f;
    public const int Rounds = 300, BurstRounds = 12;
    public const float ShotInterval = .05f, BurstCooldown = 1.1f, Spread = .5f, BulletLife = 1.4f;
    public const float UnfoldSeconds = 1.2f, SpinUpSeconds = 1.5f, SpinDownSeconds = 2f, RotorRate = 2400f;
    public const float DropFuse = 8f, GazeRate = 6f;

    public static SentinelPhase Next(SentinelPhase phase, float age, float flatRange, float dwell, int rounds, float hoverTime)
    {
        switch (phase)
        {
            case SentinelPhase.Launch: return age >= BoostSeconds ? SentinelPhase.Ingress : phase;
            case SentinelPhase.Ingress: return flatRange <= BrakeRange ? SentinelPhase.Brake : phase;
            case SentinelPhase.Brake: return dwell >= ParkDwell ? SentinelPhase.Hover : phase;
            case SentinelPhase.Hover: return rounds <= 0 || hoverTime >= HoverSeconds ? SentinelPhase.Drop : phase;
            default: return phase;
        }
    }

    public static float NextDwell(float dwell, float flatError, float relativeSpeed, float dt) =>
        flatError <= ParkRange && relativeSpeed <= ParkSpeed ? dwell + dt : 0f;

    public static Vector3 HoldAccel(Vector3 toHold, Vector3 velocity)
    {
        Vector3 want = Vector3.ClampMagnitude(new Vector3(toHold.x, 0f, toHold.z) * ReachGain, MaxClosure);
        float error = Mathf.Abs(toHold.y);
        want.y = Mathf.Sign(toHold.y) * Mathf.Min(error * ClimbGain, Mathf.Sqrt(2f * VertBrake * error), MaxClimb);
        Vector3 accel = (want - velocity) * AccelGain;
        Vector3 result = Vector3.ClampMagnitude(new Vector3(accel.x, 0f, accel.z), MaxHorizAccel);
        result.y = Mathf.Clamp(accel.y, -MaxVertAccel, MaxVertAccel);
        return result;
    }

    public static Vector3 Slide(Vector3 toDesired, float dt) =>
        Vector3.ClampMagnitude(new Vector3(toDesired.x, 0f, toDesired.z), SlideSpeed * dt);

    public static Vector3 ParkOffset(Vector3 toTarget, bool hasTarget, Vector3 bearing) =>
        hasTarget ? Vector3.ClampMagnitude(new Vector3(toTarget.x, 0f, toTarget.z), MaxReach) : bearing * FallbackRange;

    public static float Throttle(float speed) => Mathf.Clamp(.4f + (CruiseSpeed - speed) * .025f, 0f, 1f);

    public static bool Engageable(bool aircraft, float speed, float agl, bool missile, float guardedRange) =>
        aircraft ? speed < SlowAircraft && agl >= MinAirAgl : missile && guardedRange <= GuardRadius;

    public static float TimeToImpact(float distance, float closingSpeed) => distance / Mathf.Max(closingSpeed, MinClosing);

    public static bool Replaces(float currentTti, float candidateTti) => candidateTti < currentTti * .8f;

    public static bool InArc(float pitchDeg) => pitchDeg >= PitchMin && pitchDeg <= PitchMax;

    public static bool CanFire(float distance, float pitchDeg, float alignmentCos, bool visible, float spin, int rounds) =>
        distance >= GunMinRange && distance <= GunRange && InArc(pitchDeg) && alignmentCos >= AlignCos &&
        visible && spin >= SpinGate && rounds > 0;

    public static float ShotDelay(uint shotsFired) => shotsFired % BurstRounds == 0 ? BurstCooldown : ShotInterval;

    public static Vector3 Lead(Vector3 toTarget, Vector3 relativeVelocity, float muzzleVelocity, Vector3 gravity)
    {
        float t = Mathf.Clamp(toTarget.magnitude / Mathf.Max(muzzleVelocity, 1f), 0f, 1.5f);
        return toTarget + relativeVelocity * t - gravity * (.5f * t * t);
    }

    public static Vector2 Angles(Vector3 local) => new Vector2(
        Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg,
        Mathf.Atan2(local.y, new Vector2(local.x, local.z).magnitude) * Mathf.Rad2Deg);

    public static float Unfold(float t) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / UnfoldSeconds));

    public static float Spin(float sinceDeploy) => Mathf.Clamp01((sinceDeploy - UnfoldSeconds) / SpinUpSeconds);
}

internal enum KestrelPhase : byte { Transit, Station, Depart }

internal static class KestrelProfile
{
    public const float CruiseSpeed = 80f;
    public const float OrbitRadius = 800f;
    public const float OrbitHeight = 1000f;
    public const float MinAgl = 300f;
    public const float MaxDive = .2f, MaxClimb = .15f;
    public const float ClearSeconds = 2.5f;
    public const float StationSeconds = 420f;
    public const float HardCap = 900f;
    public const float DepartSeconds = 8f;
    public const float SpotRadius = 6500f;
    public const float SpotInterval = 2f;
    public const int SpotCap = 48;

    private const float Scale = GlaiveProfile.OrbitRadius / OrbitRadius;

    public static Vector3 OrbitOffset(Vector3 radial, Vector3 forward) => GlaiveProfile.OrbitOffset(radial * Scale, forward);

    public static bool Capture(float range, float agl, float age, float speed) => GlaiveProfile.Capture(range * Scale, agl, age, speed);

    public static float Throttle(float speed) => GlaiveProfile.Throttle(speed + GlaiveProfile.CruiseSpeed - CruiseSpeed);

    public static float AimHeight(float targetY, float groundY, float hereY) => Mathf.Clamp(
        Mathf.Max(targetY + OrbitHeight, groundY + MinAgl),
        hereY - GlaiveProfile.Lookahead * MaxDive, hereY + GlaiveProfile.Lookahead * MaxClimb);

    public static KestrelPhase Next(KestrelPhase phase, bool captured, float onStation, float age)
    {
        if (phase == KestrelPhase.Depart || age >= HardCap - DepartSeconds) return KestrelPhase.Depart;
        if (phase == KestrelPhase.Station) return onStation >= StationSeconds ? KestrelPhase.Depart : phase;
        return captured ? KestrelPhase.Station : phase;
    }

    public static float StationLeft(KestrelPhase phase, float onStation, float age) => phase == KestrelPhase.Depart ? 0f
        : Mathf.Max(0f, Mathf.Min(StationSeconds - (phase == KestrelPhase.Station ? onStation : 0f), HardCap - DepartSeconds - age));

    public static bool MaySpot(float flatRange, bool vehicle, bool ship) => (vehicle || ship) && flatRange <= SpotRadius;

    public static int LasePick(int current, List<float> ranges)
    {
        if (current >= 0 && current < ranges.Count) return current;
        int best = -1;
        for (int i = 0; i < ranges.Count; i++)
            if (best < 0 || ranges[i] < ranges[best]) best = i;
        return best;
    }

    private static readonly string[] OnStation = new string[(int)StationSeconds + 1];

    public static string HudText(KestrelPhase phase, float stationLeft)
    {
        if (phase == KestrelPhase.Transit) return "KESTREL INBOUND";
        if (phase == KestrelPhase.Depart) return "KESTREL OFF STATION";
        int seconds = Mathf.Clamp(Mathf.CeilToInt(stationLeft), 0, OnStation.Length - 1);
        return OnStation[seconds] ??= "KESTREL ON STATION " + seconds / 60 + ":" + (seconds % 60).ToString("00", CultureInfo.InvariantCulture);
    }

    public static string HudDetail(int spotted, string lased) =>
        "SPOT " + spotted.ToString(CultureInfo.InvariantCulture) + (lased != null ? "  LASE " + lased.ToUpperInvariant() : "");
}

internal enum RemoraPhase : byte { Escort, Engage, Ram }

internal enum AirCue : byte { Missile, Locker, Designated, Nearest }

internal static class RemoraArcher
{
    public const int Rounds = 2;
    public const float FireRange = 12000f;
    public const float FireCone = 60f;
    public const float DefenceCone = 120f;
    public const float FireInterval = 1.5f;
    public const float LookSeconds = 6f;
    public const float DefendRange = 9000f;
    public const float GuardRange = 12000f;
    public const float AreaRange = 8000f;
    public const float LockerRange = 25000f;
    public const float AiLeash = 20000f;
    public const float SensorRange = 15000f;
    public const float SensorInterval = 2f;
    public const float ScanInterval = 0.5f;
    public const float RamFuseMin = 6f;
    public const float RamFuseMax = 12f;
    public const float RamHoming = 2500f;
    public const float HitRadius = 40f;
    public const float ElevonLimit = 35f;
    public const float LaunchTurn = 30f;
    public const int FlareBursts = 6;
    public const float FlareRange = 3000f;
    public const float FlareClosing = 80f;
    public const float FlareChance = 0.65f;
    public const float FlareInterval = 1f;

    public const int JamBursts = 3;
    public const float JamRange = 5000f;
    public const float JamChance = 0.5f;
    public const float JamInterval = 2.5f;

    public const float Boost = 2f;

    public const float RecoverSpeed = 110f, RecoveredSpeed = 200f;

    public static int Left(int firedMask) => DroneRounds.Left(firedMask, Rounds);

    public static RemoraPhase Decide(bool hasTarget, int left, bool designated, bool cueSpent, bool ramMode = false, bool gunReady = false)
    {
        if (!hasTarget) return RemoraPhase.Escort;
        if (ramMode) return RemoraPhase.Ram;
        if (left > 0 || gunReady) return RemoraPhase.Engage;
        return designated && !cueSpent ? RemoraPhase.Ram : RemoraPhase.Escort;
    }

    public static float FuseRadius(float closingSpeed, float step) =>
        Mathf.Clamp(Mathf.Max(closingSpeed, 0f) * step * 0.6f, RamFuseMin, RamFuseMax);

    public static bool CanFire(float range, float offNoseDeg, float sinceShot, int left, bool tracked, float coneDeg) =>
        tracked && left > 0 && range <= FireRange && offNoseDeg <= coneDeg && sinceShot >= FireInterval;

    public static bool ShouldFlare(float range, float closing, int burstsLeft, float sincePop) =>
        burstsLeft > 0 && range <= FlareRange && closing >= FlareClosing && sincePop >= FlareInterval;

    public const int GunRounds = 150;
    public const float GunRange = 1500f;
    public const float GunCone = 4f;
    public const float GunInterval = 0.05f;
    public const int GunBurst = 12;
    public const float GunPause = 0.7f;
    public const float GunSpread = 0.35f;

    public static bool CanGun(bool aircraft, float range, float offDeg, int ammo, float sinceShot, int burstShots) =>
        aircraft && ammo > 0 && range <= GunRange && offDeg <= GunCone &&
        sinceShot >= (burstShots > 0 && burstShots % GunBurst == 0 ? GunPause : GunInterval);

    public static bool ShouldJam(bool radarSeeker, float range, float closing, int burstsLeft, float sinceJam) =>
        radarSeeker && burstsLeft > 0 && range <= JamRange && closing >= FlareClosing && sinceJam >= JamInterval;

    public static string Status(int ready, int capacity, RemoraPhase worst)
    {
        switch (worst)
        {
            case RemoraPhase.Ram: return "REMORA RAMMING — INBOUND";
            case RemoraPhase.Engage: return "ARCHER ENGAGING " + ready + "/" + capacity;
            default: return ready > 0 ? "ARCHER " + ready + "/" + capacity + " READY" : "REMORA WINCHESTER";
        }
    }

    public static void Elevons(float bankDeg, float rollRateDeg, out float left, out float right)
    {
        float pull = Mathf.Min(Mathf.Abs(bankDeg) * 0.22f, 14f);
        float roll = Mathf.Clamp(rollRateDeg * 0.35f, -21f, 21f);
        left = Mathf.Clamp(pull - roll, -ElevonLimit, ElevonLimit);
        right = Mathf.Clamp(pull + roll, -ElevonLimit, ElevonLimit);
    }
}

internal static class DroneRounds
{
    public static int Left(int firedMask, int rounds) => rounds - BitCount(firedMask & ((1 << rounds) - 1));

    public static int Next(int firedMask, int rounds)
    {
        for (int i = 0; i < rounds; i++) if ((firedMask & (1 << i)) == 0) return i;
        return -1;
    }

    public static int PylonOf(int round) => round & 1;

    public static bool RailSpent(int firedMask, int pylon, int rounds)
    {
        for (int round = pylon; round < rounds; round += 2) if ((firedMask & (1 << round)) == 0) return false;
        return true;
    }

    public static bool HoldForResult(bool roundInFlight, float sinceRound, float lookSeconds) => roundInFlight && sinceRound < lookSeconds;

    private static int BitCount(int value)
    {
        int n = 0;
        for (; value != 0; value &= value - 1) n++;
        return n;
    }
}

internal enum GroundCue : byte { Designated, Shooter, Area }

internal static class MantaRules
{
    public const float Scale = 2.3f;
    public const float Mass = 1500f;
    public const float Thrust = 22200f;
    public const float BurnTime = 900f;
    public const float FuelFraction = 0.4f;
    public const float RadarSize = 0.2f;
    public const float GLimit = 9f;
    public const float TurnRate = 24f;
    public const float BlastYield = 150f;
    public const float PierceDamage = 750f;
    public const float Lifetime = 900f;
    public const int PrefabHash = 0x56474D54;

    public const int Rounds = 4;
    public const float FireRange = 9000f;
    public const float FireCone = 60f;
    public const float FireInterval = 1.5f;
    public const float LookSeconds = 10f;
    public const float ShooterRange = 20000f;
    public const float AreaRange = 4000f;
    public const float AiLeash = 25000f;
    public const int FlareBursts = 12;

    public const float SeductionRange = 9000f;
    public const float SeductionChance = 0.5f;

    public const float SensorRange = 10000f;
    public const float SensorInterval = 2f;
    public const float ScanInterval = 0.5f;

    public const float CentreX = 0.6f;
    public const float MaxGap = 14f;

    public static int Left(int firedMask) => DroneRounds.Left(firedMask, Rounds);

    public static RemoraPhase Decide(bool hasTarget, int left, bool designated)
    {
        if (!hasTarget) return RemoraPhase.Escort;
        if (left > 0) return RemoraPhase.Engage;
        return designated ? RemoraPhase.Ram : RemoraPhase.Escort;
    }

    public static bool CanFire(float range, float offNoseDeg, float sinceShot, int left, bool tracked) =>
        tracked && left > 0 && range <= FireRange && offNoseDeg <= FireCone && sinceShot >= FireInterval;

    public static bool Seduces(string seekerType, float decoyRange, float roll) =>
        SeductionRule.IsRadarSeeker(seekerType) && decoyRange <= SeductionRange && roll < SeductionChance;

    public static string Status(int ready, int capacity, RemoraPhase worst)
    {
        switch (worst)
        {
            case RemoraPhase.Ram: return "MANTA GUIDED BOMB — INBOUND";
            case RemoraPhase.Engage: return "MANTA STRIKING " + ready + "/" + capacity;
            default: return ready > 0 ? "MANTA " + ready + "/" + capacity + " READY" : "MANTA WINCHESTER";
        }
    }

    public static int Partner(int lead, Vector3[][] sets, ICollection<int> taken)
    {
        if (lead < 0 || lead >= sets.Length || sets[lead].Length == 0 || OnCentreline(sets[lead])) return -1;
        int best = -1;
        float bestCost = float.MaxValue;
        for (int i = 0; i < sets.Length; i++)
        {
            if (i == lead || (taken != null && taken.Contains(i)) || sets[i].Length == 0 || OnCentreline(sets[i])) continue;
            float cost = 0f;
            bool reach = true;
            foreach (Vector3 point in sets[lead])
            {
                float near = Nearest(point, sets[i]);
                if (near > MaxGap) { reach = false; break; }
                cost += near;
            }
            if (reach && cost < bestCost) { best = i; bestCost = cost; }
        }
        return best;
    }

    public static bool OnCentreline(Vector3[] points)
    {
        foreach (Vector3 point in points) if (Mathf.Abs(point.x) < CentreX) return true;
        return false;
    }

    private static float Nearest(Vector3 from, Vector3[] others)
    {
        float best = float.MaxValue;
        foreach (Vector3 other in others)
            if (other.x * from.x > 0f) best = Mathf.Min(best, Vector3.Distance(from, other));
        return best;
    }
}
