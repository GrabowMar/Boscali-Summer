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
            case VanguardRole.Blackout: return "BLACKOUT";
            case VanguardRole.BaitChute: return "BAIT-C";
            case VanguardRole.Drone: return "REMORA";
            case VanguardRole.Glider: return "HAWC-X";
            case VanguardRole.Scout: return "SAKER";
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
            case VanguardRole.Blackout: return "EMP";
            case VanguardRole.BaitChute: return "DECOY";
            case VanguardRole.Drone: return "ARCHER";
            case VanguardRole.Glider: return "SKIP";
            case VanguardRole.Scout: return "HUNTER";
            case VanguardRole.Lander: return "FREIGHT";
            default: return "";
        }
    }

    // What a steered drone can mark: aircraft and missiles for the AA airframes, ground units for the strikers, nothing for decoys and cargo.
    public static DroneQuarry Quarry(VanguardRole role, bool manta) => role switch
    {
        VanguardRole.Drone => manta ? DroneQuarry.Ground : DroneQuarry.Air,
        VanguardRole.Scout or VanguardRole.Glider => DroneQuarry.Ground,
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

internal static class GlaiveProfile
{
    public const float LaunchSeconds = 3f;
    public const float CruiseSpeed = 90f;
    public const float OrbitRadius = 450f;
    public const float OrbitHeight = 350f;
    public const float CaptureRange = 900f;
    public const float Lookahead = 250f;
    public const float SlideSpeed = 60f;
    public const float RetireHeight = 35f;

    public static float Height(float range) => Mathf.Clamp(range*.04f,OrbitHeight,1500f);
    public static bool Capture(float range,float agl,float age,float speed) =>
        age > LaunchSeconds+2f && range < CaptureRange && agl > 70f && speed > 45f && speed < 160f;

    public static bool Crashing(float agl,float age) => age > 5f && agl <= RetireHeight;
    public static float Throttle(float speed) => Mathf.Clamp(.4f+(CruiseSpeed-speed)*.025f,0f,1f);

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
}

internal enum KestrelPhase : byte { Transit, Station, Depart }

internal static class KestrelProfile
{
    public const string Name = "MQ-14 Saker";
    public const string ShortName = "MQ-14";
    public const string Description =
        "Cargo-deployable hunter-killer UCAV. Unfolds after ramp exit to orbit for 12 minutes, spotting and laser-designating ground targets out to 8.5 km while carrying 4 MGR-40 Wasp precision micro-rockets for autonomous or piloted strikes.";

    public const float Mass = 280f;
    public const float Thrust = 1850f;
    public const float Price = 2.4f;
    public const float RadarSize = 0.08f;
    public const float FallbackRange = 3000f;
    public const float CruiseSpeed = 95f;
    public const float DashSpeed = 125f;
    public const float OrbitRadius = 1200f;
    public const float OrbitHeight = 1500f;
    public const float MinAgl = 350f;
    public const float MaxDive = .2f, MaxClimb = .15f;
    public const float ClearSeconds = 2.5f;
    public const float StationSeconds = 720f;
    public const float HardCap = 1200f;
    public const float DepartSeconds = 8f;
    public const float SpotRadius = 8500f;
    public const float SpotInterval = 2f;
    public const int SpotCap = 48;

    // Armed Hunter-Killer payload (4x MGR-40 Wasp micro-rockets).
    public const int Rounds = 4;
    public const float FireRange = 6500f;
    public const float FireCone = 55f;
    public const float FireInterval = 2f;
    public const float LookSeconds = 12f;

    private const float Scale = GlaiveProfile.OrbitRadius / OrbitRadius;

    public static Vector3 OrbitOffset(Vector3 radial, Vector3 forward) => GlaiveProfile.OrbitOffset(radial * Scale, forward);

    public static bool Capture(float range, float agl, float age, float speed) => GlaiveProfile.Capture(range * Scale, agl, age, speed);

    public static float Throttle(float speed, bool dashing = false) =>
        GlaiveProfile.Throttle(speed + GlaiveProfile.CruiseSpeed - (dashing ? DashSpeed : CruiseSpeed));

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

    public static bool CanStrike(float range, float offNoseDeg, float sinceShot, int ammoLeft, bool tracked) =>
        tracked && ammoLeft > 0 && range <= FireRange && offNoseDeg <= FireCone && sinceShot >= FireInterval;

    public static float PriorityScore(bool isRadarOrSam, bool isVehicle, bool isShip, float range)
    {
        float weight = isRadarOrSam ? 3000f : isVehicle ? 1500f : isShip ? 1200f : 500f;
        return weight - Mathf.Clamp(range, 0f, SpotRadius) * 0.1f;
    }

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
        if (phase == KestrelPhase.Transit) return "SAKER INBOUND";
        if (phase == KestrelPhase.Depart) return "SAKER OFF STATION";
        int seconds = Mathf.Clamp(Mathf.CeilToInt(stationLeft), 0, OnStation.Length - 1);
        return OnStation[seconds] ??= "SAKER ON STATION " + seconds / 60 + ":" + (seconds % 60).ToString("00", CultureInfo.InvariantCulture);
    }

    public static string HudDetail(int spotted, string lased) => HudDetail(spotted, lased, -1);

    public static string HudDetail(int spotted, string lased, int ammo)
    {
        string head = ammo >= 0
            ? "WASP " + ammo.ToString(CultureInfo.InvariantCulture) + "  SPOT " + spotted.ToString(CultureInfo.InvariantCulture)
            : "SPOT " + spotted.ToString(CultureInfo.InvariantCulture);
        return lased != null ? head + "  LASE " + lased.ToUpperInvariant() : head;
    }
}

internal enum RemoraPhase : byte { Escort, Engage, Ram }

internal enum AirCue : byte { Missile, Locker, Designated, Nearest }

internal static class RemoraArcher
{
    public const string Description =
        "High-agility stealth loyal-wingman CCA fighter drone (18 G, Mach 0.95+ dash, 10 min endurance). Carries 2 conformal AAM-2 radar missiles (26 km / 24 deg), a 220-round 20 mm nose cannon, 8 flare bursts, and 4 radar-jam bursts.";

    public const float Mass = 480f;
    public const float Thrust = 6600f;
    public const float FinArea = 1.9f;
    public const float SupersonicDrag = 0.65f;
    public const float GLimit = 18f;
    public const float TurnRate = 46f;
    public const float BurnTime = 600f;
    public const float Lifetime = 600f;
    public const float RadarSize = 0.035f;
    public const float Price = 2.8f;

    public const int Rounds = 2;
    public const float FireRange = 26000f;
    public const float FireCone = 24f;
    public const float DefenceCone = 120f;
    public const float FireInterval = 1.5f;
    public const float LookSeconds = 6f;
    public const float DefendRange = 12000f;
    public const float GuardRange = 15000f;
    public const float AreaRange = 10000f;
    public const float LockerRange = 28000f;
    public const float AiLeash = 26000f;
    public const float SensorRange = 18000f;
    public const float SensorInterval = 2f;
    public const float ScanInterval = 0.5f;
    public const float RamFuseMin = 6f;
    public const float RamFuseMax = 12f;
    public const float RamHoming = 2500f;
    public const float HitRadius = 40f;
    public const float ElevonLimit = 35f;
    public const float LaunchTurn = 30f;
    public const int FlareBursts = 8;
    public const float FlareRange = 3000f;
    public const float FlareClosing = 80f;
    public const float FlareChance = 0.65f;
    public const float FlareInterval = 1f;

    public const int JamBursts = 4;
    public const float JamRange = 5000f;
    public const float JamChance = 0.5f;
    public const float JamInterval = 2.5f;

    public const float Boost = 1.65f;

    public const float RecoverSpeed = 165f, RecoveredSpeed = 215f;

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

    public static Vector3 Lead(Vector3 toTarget, Vector3 relativeVelocity, float muzzleVelocity, Vector3 gravity)
    {
        float t = Mathf.Clamp(toTarget.magnitude / Mathf.Max(muzzleVelocity, 1f), 0f, 1.5f);
        return toTarget + relativeVelocity * t - gravity * (.5f * t * t);
    }

    public const int GunRounds = 220;
    public const float GunRange = 1700f;
    public const float GunCone = 6f;
    public const float GunInterval = 0.065f;
    public const int GunBurst = 14;
    public const float GunPause = 0.65f;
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
    public const string Description =
        "Heavy stealth flying-wing bomber UCAV (12.8 m span, 20 min endurance, 0.015 RCS with bays closed). Dual internal bays carry 4x 250 kg glide bombs and 4x AGM-48 missiles auto-matched to target class; transitions to 22 km passive stealth recon when Winchester.";

    public const float Scale = 2.3f;
    public const float Length = 8.2f;
    public const float Span = 12.8f;
    public const float FoldedWidth = 4.35f;
    public const float Height = 1.35f;
    public const float Mass = 2900f;
    public const float Thrust = 38000f;
    public const float FinArea = 5.4f;
    public const float SupersonicDrag = 0.90f;
    public const float BurnTime = 1200f;
    public const float FuelFraction = 0.4f;
    public const float RadarSize = 0.015f;
    public const float BayOpenRadarSize = 0.18f;
    public const float BayOpenSeconds = 3.5f;
    public const float GLimit = 7.5f;
    public const float TurnRate = 22f;
    public const float CruiseSpeed = 265f;
    public const float BlastYield = 150f;
    public const float PierceDamage = 750f;
    public const float Lifetime = 1200f;
    public const float Price = 9.5f;
    public const int PrefabHash = 0x56474D54;

    // Dual internal bays: bits 0..3 = 4x 250 kg glide bombs (port bay), bits 4..7 = 4x AGM1 (starboard bay).
    public const int Rounds = 8;
    public const int GlideBayCount = 4;
    public const float FireRange = 16000f;
    public const float AgmFireRange = 10000f;
    public const float FireCone = 45f;
    public const float FireInterval = 1.5f;
    public const float LookSeconds = 10f;
    public const float ShooterRange = 22000f;
    public const float AreaRange = 6000f;
    public const float AiLeash = 28000f;
    public const int FlareBursts = 12;

    public const float SeductionRange = 9000f;
    public const float SeductionChance = 0.5f;

    public const float SensorRange = 22000f;
    public const float SensorInterval = 2f;
    public const float ScanInterval = 0.5f;

    // Option A Heavy Carriers Only: Groza, Darkreach, and heavy twin-engine jets >= 14,000 kg empty mass.
    public const float MinCarrierMassKg = 14000f;
    public const float CentreX = 0.6f;
    public const float MaxGap = 14f;

    public static int Left(int firedMask) => DroneRounds.Left(firedMask, Rounds);

    public static float EffectiveRadarSize(bool bayOpen) => bayOpen ? BayOpenRadarSize : RadarSize;

    public static bool IsGlideRound(int roundIndex) => roundIndex >= 0 && roundIndex < GlideBayCount;

    public static float RangeForRound(int roundIndex) => IsGlideRound(roundIndex) ? FireRange : AgmFireRange;

    // Auto-matches internal bay munition to target class: glide bombs for hardened structures/ships, AGMs for armor/SAMs.
    public static int PickRound(int firedMask, bool heavyTarget)
    {
        int startA = heavyTarget ? 0 : GlideBayCount;
        int endA = heavyTarget ? GlideBayCount : Rounds;
        for (int i = startA; i < endA; i++)
            if ((firedMask & (1 << i)) == 0) return i;
        int startB = heavyTarget ? GlideBayCount : 0;
        int endB = heavyTarget ? Rounds : GlideBayCount;
        for (int i = startB; i < endB; i++)
            if ((firedMask & (1 << i)) == 0) return i;
        return -1;
    }

    public static bool IsEligibleCarrier(string jsonKey, float emptyMassKg)
    {
        if (string.IsNullOrEmpty(jsonKey)) return false;
        if (jsonKey == "BS_Megaplane" || jsonKey == "FastBomber1" || jsonKey == "Darkreach") return true;
        return float.IsFinite(emptyMassKg) && emptyMassKg >= MinCarrierMassKg;
    }

    // Manta is a strategic stealth bomber — NEVER performs a suicide Ram dive when Winchester.
    public static RemoraPhase Decide(bool hasTarget, int left, bool designated)
    {
        _ = designated;
        if (!hasTarget || left <= 0) return RemoraPhase.Escort;
        return RemoraPhase.Engage;
    }

    public static bool CanFire(float range, float offNoseDeg, float sinceShot, int left, bool tracked) =>
        CanFire(range, offNoseDeg, sinceShot, left, tracked, FireRange);

    public static bool CanFire(float range, float offNoseDeg, float sinceShot, int left, bool tracked, float maxRange) =>
        tracked && left > 0 && range <= maxRange && offNoseDeg <= FireCone && sinceShot >= FireInterval;

    public static bool Seduces(string seekerType, float decoyRange, float roll) =>
        SeductionRule.IsRadarSeeker(seekerType) && decoyRange <= SeductionRange && roll < SeductionChance;

    public static string Status(int ready, int capacity, RemoraPhase worst)
    {
        if (worst == RemoraPhase.Engage) return "MANTA STRIKING " + ready + "/" + capacity;
        return ready > 0 ? "MANTA STEALTH " + ready + "/" + capacity : "MANTA RECON — WINCHESTER";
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
