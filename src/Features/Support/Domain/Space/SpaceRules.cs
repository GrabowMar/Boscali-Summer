using System.Globalization;
using System;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;

namespace BoscaliSummer.Features.Support.Domain.Space;

internal enum BirdKind : byte { Optical, Radar, Kinetic }
internal enum BirdTask : byte { Scan, Mti, Camera, Rod }
internal enum SpaceFamilyState : byte { Normal, Degraded, Dark }
internal enum SpaceBirdRequirement : byte { None, Optical, Radar, Kinetic, OpticalOrRadar }

internal static class SpaceRules
{
    public const int BirdCount = 3, TaskCount = 4;
    public const float DamagedHealth = 0.5f, DamagedCooldownFactor = 1.25f, DarkGraceSeconds = 120f, PadAttackHoldSeconds = 20f;

    public static float Cooldown(BirdTask task) => task switch
    {
        BirdTask.Scan => 90f,
        BirdTask.Mti => 150f,
        BirdTask.Camera => 120f,
        BirdTask.Rod => 600f,
        _ => 0f
    };

    public static bool TryBird(BirdTask task, out BirdKind bird)
    {
        switch (task)
        {
            case BirdTask.Scan:
            case BirdTask.Mti: bird = BirdKind.Radar; return true;
            case BirdTask.Camera: bird = BirdKind.Optical; return true;
            case BirdTask.Rod: bird = BirdKind.Kinetic; return true;
            default: bird = default; return false;
        }
    }

    internal static bool MissionTime(float value) => float.IsFinite(value) && value >= 0f;

    internal static bool Coordinate(float value) => float.IsFinite(value) && System.Math.Abs(value) <= 10000000f;
}

internal readonly struct RodSchedule
{
    public readonly float WarnAt, LaunchAt, ImpactAt;
    public RodSchedule(float warnAt, float launchAt, float impactAt) { WarnAt = warnAt; LaunchAt = launchAt; ImpactAt = impactAt; }
    public float LeadSeconds => ImpactAt - WarnAt;
    public bool Valid => SpaceRules.MissionTime(WarnAt) && float.IsFinite(LaunchAt) && float.IsFinite(ImpactAt);
}

internal static class RodTiming
{
    public const float WarningSeconds = 15f;

    public const float ReleaseAltitude = 20000f, ReleaseSpeed = 2500f;

    public const float MinimumFlightSeconds = 5f;

    public const float FlightMarginSeconds = 1f;

    public static float Dwell(float flightSeconds) =>
        !float.IsFinite(flightSeconds) || flightSeconds <= 0f ? WarningSeconds : Math.Max(0f, WarningSeconds - flightSeconds);

    public static RodSchedule Plan(float now, float flightSeconds)
    {
        float estimate = !float.IsFinite(flightSeconds) || flightSeconds <= 0f ? 0f : flightSeconds;
        float flight = Math.Max(0f, estimate - FlightMarginSeconds);
        float launch = now + Dwell(flight);
        return new RodSchedule(now, launch, launch + flight);
    }
}

internal sealed class RodFlightEstimate
{
    public const int Window = 4;
    public const float ShortestPlausible = 3f, LongestPlausible = 60f;
    private readonly float[] samples = new float[Window];
    private int next;

    public int Count { get; private set; }

    public float Seconds
    {
        get
        {
            if (Count == 0) return RodTiming.MinimumFlightSeconds;
            float shortest = float.MaxValue;
            for (int i = 0; i < Count; i++) shortest = Math.Min(shortest, samples[i]);
            return shortest;
        }
    }

    public void Reset() { Count = 0; next = 0; }

    public bool Record(float seconds)
    {
        if (!float.IsFinite(seconds) || seconds < ShortestPlausible || seconds > LongestPlausible) return false;
        samples[next] = seconds;
        next = (next + 1) % Window;
        if (Count < Window) Count++;
        return true;
    }
}

internal readonly struct SpaceRevealWindow
{
    public const float ObservationSeconds = 20f;

    public const float BirdBusySeconds = ObservationSeconds + 1f;

    public const float AnySpeed = float.MaxValue;
    public readonly BirdKind Source;
    public readonly bool Booked;
    public readonly float X, Z, Radius, CreatedAt, ExpiresAt, MinimumSpeed, MaximumSpeed;

    private SpaceRevealWindow(BirdKind source, float x, float z, float radius, float now,
        float expiresAt, float minimumSpeed, float maximumSpeed, bool booked)
    {
        Source = source; X = x; Z = z; Radius = radius; CreatedAt = now; ExpiresAt = expiresAt;
        MinimumSpeed = minimumSpeed; MaximumSpeed = maximumSpeed; Booked = booked;
    }

    public static bool TryCreate(BirdKind source, float x, float z, float radius, float now,
        float seconds, float minimumSpeed, float maximumSpeed, out SpaceRevealWindow window, bool booked = false)
    {
        window = default;
        float expiresAt = now + seconds;
        if ((source != BirdKind.Optical && source != BirdKind.Radar) || !SpaceRules.Coordinate(x) || !SpaceRules.Coordinate(z) ||
            !float.IsFinite(radius) || radius <= 0 || radius > 100000 || !SpaceRules.MissionTime(now) ||
            !float.IsFinite(seconds) || seconds <= 0 || seconds > 300 || !float.IsFinite(expiresAt) ||
            expiresAt <= now || !float.IsFinite(minimumSpeed) || minimumSpeed < 0 ||
            !float.IsFinite(maximumSpeed) || maximumSpeed < minimumSpeed) return false;
        window = new SpaceRevealWindow(source, x, z, radius, now, expiresAt, minimumSpeed, maximumSpeed, booked);
        return true;
    }

    public bool Active(float now) => SpaceRules.MissionTime(now) && Radius > 0 && now >= CreatedAt && now < ExpiresAt;

    public bool Contains(float x, float z, float speed, float now)
    {
        if (!Active(now) || !SpaceRules.Coordinate(x) || !SpaceRules.Coordinate(z) || !float.IsFinite(speed) ||
            Math.Abs(speed) < MinimumSpeed || Math.Abs(speed) > MaximumSpeed) return false;
        double dx = (double)x - X, dz = (double)z - Z;
        return dx * dx + dz * dz <= (double)Radius * Radius;
    }

    public static bool NativeFresh(float nativeNow, float nativeSpotted)
    {
        if (!SpaceRules.MissionTime(nativeNow) ||
            !SpaceRules.MissionTime(nativeSpotted)) return false;
        float age = nativeNow - nativeSpotted;
        return age >= 0 && age < ObservationSeconds;
    }
}

internal readonly struct SpaceImpact
{
    public readonly float X, Z;
    public SpaceImpact(float x, float z) { X = x; Z = z; }
}

internal static class SpaceFireControl
{
    public const float StandardCep = 120f, OpticalRadius = 25f, SarRadius = 30f;

    public const float MarkSnapRadius = 300f;
    public const float UnguidedRodHitChance = .4f;
    private const float UnguidedHitRadius = 100f;
    // Keep a miss beyond the rod's 420 m blast radius, even with minor flight drift.
    private const float UnguidedMissMin = 550f, UnguidedMissMax = 800f;
    private const float LargestUnitSample = .99999994f;

    public static bool TrySample(float x, float z, bool confirmedMark, bool sarOnly,
        float angleSample, float radiusSample, out SpaceImpact impact)
    {
        impact = default;
        if (!SpaceRules.Coordinate(x) || !SpaceRules.Coordinate(z) || !float.IsFinite(angleSample) || !float.IsFinite(radiusSample)) return false;
        double angle = UnitSample(angleSample) * 2d * Math.PI;
        double sample = UnitSample(radiusSample);
        double maximum = sarOnly ? SarRadius : OpticalRadius;
        double radius = confirmedMark ? maximum * Math.Sqrt(sample) :
            StandardCep * Math.Sqrt(-Math.Log(1d - sample) / Math.Log(2d));
        double dx = Math.Cos(angle) * radius, dz = Math.Sin(angle) * radius;
        impact = new SpaceImpact((float)(x + dx), (float)(z + dz));
        if (confirmedMark && DistanceSquared(impact, x, z) > maximum * maximum)
        {
            double lower = 0, upper = 1;
            SpaceImpact inside = new SpaceImpact(x, z);
            for (int i = 0; i < 24; i++)
            {
                double scale = (lower + upper) * .5d;
                var candidate = new SpaceImpact((float)(x + dx * scale), (float)(z + dz * scale));
                if (DistanceSquared(candidate, x, z) <= maximum * maximum) { lower = scale; inside = candidate; }
                else upper = scale;
            }
            impact = inside;
        }
        return true;
    }

    public static bool TrySampleAim(in TaskedAim aim, float angleSample, float radiusSample, out SpaceImpact impact) =>
        TrySample(aim.X, aim.Z, aim.ConfirmedMark, aim.SarOnly, angleSample, radiusSample, out impact);

    public static bool TrySampleUnguidedRod(in TaskedAim aim, float hitSample, float angleSample, float radiusSample, out SpaceImpact impact)
    {
        impact = default;
        if (!SpaceRules.Coordinate(aim.X) || !SpaceRules.Coordinate(aim.Z) ||
            !float.IsFinite(hitSample) || !float.IsFinite(angleSample) || !float.IsFinite(radiusSample)) return false;

        bool hit = hitSample < UnguidedRodHitChance;
        if (hit && aim.ConfirmedMark) return TrySampleAim(aim, angleSample, radiusSample, out impact);

        double angle = UnitSample(angleSample) * 2d * Math.PI;
        double spread = UnitSample(radiusSample);
        double radius = hit ? UnguidedHitRadius * Math.Sqrt(spread)
            : UnguidedMissMin + spread * (UnguidedMissMax - UnguidedMissMin);
        impact = new SpaceImpact((float)(aim.X + Math.Cos(angle) * radius), (float)(aim.Z + Math.Sin(angle) * radius));
        return true;
    }

    public static bool TryNearestMark(System.Collections.Generic.IReadOnlyList<SpaceMark> marks, float x, float z, float now, out SpaceMark nearest)
    {
        nearest = default;
        double best = (double)MarkSnapRadius * MarkSnapRadius;
        bool found = false;
        for (int i = 0; marks != null && i < marks.Count; i++)
        {
            if (now >= marks[i].ExpiresAt) continue;
            double dx = (double)marks[i].X - x, dz = (double)marks[i].Z - z, d = dx * dx + dz * dz;
            if (d > best) continue;
            best = d; nearest = marks[i]; found = true;
        }
        return found;
    }

    private static double DistanceSquared(in SpaceImpact impact, float x, float z)
    {
        double dx = (double)impact.X - x, dz = (double)impact.Z - z;
        return dx * dx + dz * dz;
    }

    private static float UnitSample(float value) => Math.Clamp(value, 0, LargestUnitSample);
}

internal static class StarfallPlan
{
    public const float Spacing = 300f, ReleaseGap = 0.4f, BlastScale = 0.35f;
    public const int MinRods = 3, MaxRods = 5;

    public static int Count(float power)
    {
        if (!float.IsFinite(power)) power = 1f;
        float t = Math.Clamp((power - 0.6f) / 0.9f, 0f, 1f);
        return (int)Math.Round(MinRods + (MaxRods - MinRods) * t, MidpointRounding.AwayFromZero);
    }

    public static void Points(float aimX, float aimZ, float fromX, float fromZ, bool hasFrom, int count, SpaceImpact[] into)
    {
        double dx = 0d, dz = 1d;
        if (hasFrom)
        {
            double ax = (double)aimX - fromX, az = (double)aimZ - fromZ, len = Math.Sqrt(ax * ax + az * az);
            if (len > 1d) { dx = ax / len; dz = az / len; }
        }
        count = Math.Clamp(count, 0, into.Length);
        for (int i = 0; i < count; i++)
        {
            double along = Spacing * (i - (count - 1) * 0.5d);
            into[i] = new SpaceImpact((float)(aimX + dx * along), (float)(aimZ + dz * along));
        }
    }
}

internal static class SpaceStandoff
{
    public const float ReferenceDiagonal = 150000f, BaseMeters = 1500f, MinimumMeters = 800f, MaximumMeters = 3000f;

    public static float Scale(float mapDiagonal) =>
        !float.IsFinite(mapDiagonal) || mapDiagonal <= 0f ? 1f : Math.Clamp(mapDiagonal / ReferenceDiagonal, .4f, 2.5f);

    public static float Radius(float mapDiagonal) =>
        Math.Max(MinimumMeters, Math.Min(MaximumMeters, BaseMeters * Scale(mapDiagonal)));

    public static bool Violates(float impactX, float impactZ, float radius, float friendlyX, float friendlyZ)
    {
        if (!float.IsFinite(impactX) || !float.IsFinite(impactZ) || !float.IsFinite(radius) ||
            !float.IsFinite(friendlyX) || !float.IsFinite(friendlyZ)) return true;
        double dx = (double)friendlyX - impactX, dz = (double)friendlyZ - impactZ;
        return dx * dx + dz * dz <= (double)radius * radius;
    }
}

internal enum SatChip : byte { None, Queued, Launching, Ready, Busy, Recharge, Arming, Moving, Handover, DarkIn, Dark, Stranded, Spent, Asat }

/// <summary>OPS SPACE tab text (design §4): the client fleet mirror, step, chips, lock and refusal lines. Pure; time passed in.</summary>
internal static class SpaceTabText
{
    public static readonly string[] Steps = { "SITE", "DRIVE", "PAYLOAD", "LAUNCH", "OPERATE" };

    // Wizard order: cheapest drive and the recommended first payload come first.
    public static readonly SatelliteBus[] Drives = { SatelliteBus.Wideband, SatelliteBus.Balanced, SatelliteBus.Agile };
    public static readonly BirdKind[] Payloads = { BirdKind.Radar, BirdKind.Optical, BirdKind.Kinetic };

    private static string Clock(float seconds) => FrontRules.Clock(seconds);
    private static string Whole(float value) => ((int)Math.Round(value)).ToString(CultureInfo.InvariantCulture);

    /// <summary>Rebuilds <paramref name="f"/> from the mirrored OPS state so SpaceProgression and the checks read it like the host's.</summary>
    public static void Mirror(SpaceFleet f, OpsStateData ops, float now)
    {
        if (ops != null && ops.Active && ops.PadCap > 0 && ops.SatsPerPad > 0)
        {
            f.PadCap = ops.PadCap;
            f.SatsPerPad = ops.SatsPerPad;
            f.KineticCap = ops.KineticCap;
        }
        bool firstPadUsed = false;
        for (int p = 0; p < SpaceProgression.MaxPads; p++) f.Restore(p, new FleetPad { AutoRebuild = true });
        for (int i = 0; ops != null && i < ops.Sites.Count; i++)
        {
            OpsSiteRow s = ops.Sites[i];
            if (s.Slot >= SpaceProgression.MaxPads) continue;
            float h = s.Health / 100f, lostAt = s.CoolingEnd - SpaceProgression.RebuildCooling;
            var pad = new FleetPad
            {
                AutoRebuild = s.AutoRebuild, Upgrading = s.Upgrading, UnderAttack = s.UnderAttack,
                Tier = s.Tier > 0 ? s.Tier : (byte)(s.State == SiteState.Building ? 0 : 1),
                Phase = s.Phase, PhaseEnd = s.PhaseEnd, Placed = s.State != SiteState.Building
            };
            switch (s.State)
            {
                case SiteState.Up: pad.Health = Math.Max(h, SpaceRules.DamagedHealth + 0.01f); break;
                case SiteState.Damaged: pad.Health = Math.Clamp(h, 0.01f, SpaceRules.DamagedHealth); break;
                case SiteState.Down: pad.LostAt = lostAt; break;
                default: pad.Building = true; pad.LostAt = lostAt; break;
            }
            firstPadUsed |= s.Slot == 0 && pad.Placed;
            f.Restore(s.Slot, pad);
        }
        for (int i = 0; i < SpaceProgression.SlotCount; i++)
        {
            int bit = 1 << i;
            bool alive = ops != null && (ops.AliveMask & bit) != 0, launching = ops != null && (ops.LaunchingMask & bit) != 0;
            if (!alive && !launching) { f.Restore(i, default(FleetSat)); continue; }
            OpsSlotRow r = ops.Slots[i];
            bool dark = (ops.DarkMask & bit) != 0;
            GeoBird geo = alive ? ops.Geo[i] : default;
            f.Restore(i, new FleetSat
            {
                Phase = alive ? SatPhase.Orbit : float.IsFinite(r.OrbitAt) ? SatPhase.Launching : SatPhase.Queued,
                Kind = r.Kind, Bus = r.Bus, Serial = r.Serial, Rounds = r.Rounds, AutoEvade = r.AutoEvade,
                OrbitAt = r.OrbitAt, BusyUntil = r.BusyUntil, HandoverUntil = r.HandoverUntil,
                DarkAt = dark ? Math.Min(r.DarkAt, now) : r.DarkAt,
                // A dark slot's recharge is paused at the receive time (OpsSlotRow note).
                RechargeEnd = dark ? now + Math.Max(0f, r.RechargeEnd - ops.Now) : r.RechargeEnd,
                Geo = geo, Fuel = alive ? geo.Fuel : 100f,
            });
        }
        f.Restore(firstPadUsed, now);
    }

    /// <summary>SITE · DRIVE · PAYLOAD · LAUNCH · OPERATE index for the step strip.</summary>
    public static int Step(SpaceStage stage, SpaceFleet f, bool drivePicked, bool payloadPicked)
    {
        switch (stage)
        {
            case SpaceStage.Pad:
            case SpaceStage.Building: return 0;
            case SpaceStage.Launch: return !drivePicked ? 1 : !payloadPicked ? 2 : 3;
            case SpaceStage.Launching: return 3;
            default: return f.FirstSat(SatPhase.Orbit) >= 0 ? 4 : 3;
        }
    }

    public static string Name(SpaceFleet f, int slot)
    {
        FleetSat s = f.Sat(slot);
        return s.Phase == SatPhase.None ? "" : SpaceProgression.SatName(s.Kind, s.Serial);
    }

    public static float DodgeFuel(SatelliteBus bus) => 100f * SpaceProgression.DodgeDeltaV / SpaceProgression.Drive(bus).Tank;

    public static SatChip Chip(SpaceFleet f, int slot, float now, bool asat)
    {
        FleetSat s = f.Sat(slot);
        if (s.Phase == SatPhase.None) return SatChip.None;
        if (s.Phase == SatPhase.Queued) return SatChip.Queued;
        if (s.Phase == SatPhase.Launching) return SatChip.Launching;
        if (asat) return SatChip.Asat;
        if (f.Dark(slot, now)) return SatChip.Dark;
        if (f.InGrace(slot, now)) return SatChip.DarkIn;
        if (f.InHandover(slot, now)) return SatChip.Handover;
        if (s.Geo.Moving(now)) return SatChip.Moving;
        if (s.Fuel <= 0f) return SatChip.Stranded;
        if (now < s.BusyUntil) return SatChip.Busy;
        if (now < s.RechargeEnd)
            // Only an inherited recharge (deorbit-relaunch) runs on a kinetic that never fired.
            return s.Kind == BirdKind.Kinetic && s.Rounds >= SpaceProgression.Payload(s.Kind).Rounds ? SatChip.Arming : SatChip.Recharge;
        return !SpaceProgression.Payload(s.Kind).Unlimited && s.Rounds <= 0 ? SatChip.Spent : SatChip.Ready;
    }

    public static string ChipText(SpaceFleet f, int slot, float now, SatChip chip)
    {
        FleetSat s = f.Sat(slot);
        switch (chip)
        {
            case SatChip.Queued: return "QUEUED";
            case SatChip.Launching: return "LAUNCH " + Clock(s.OrbitAt - now);
            case SatChip.Ready: return "READY";
            case SatChip.Busy: return "BUSY " + Clock(s.BusyUntil - now);
            case SatChip.Recharge: return "RECHARGE " + Clock(s.RechargeEnd - now);
            case SatChip.Arming: return "ARMING " + Clock(s.RechargeEnd - now);
            case SatChip.Moving: return "MOVING " + Clock(s.Geo.Eta(now));
            case SatChip.Handover: return "HANDOVER " + Clock(s.HandoverUntil - now);
            case SatChip.DarkIn: return "DARK IN " + Clock(s.DarkAt - now);
            case SatChip.Dark: return "DARK";
            case SatChip.Stranded: return "STRANDED";
            case SatChip.Spent: return "NO ROUNDS";
            case SatChip.Asat: return "ASAT!";
            default: return "";
        }
    }

    /// <summary>Why the payload's actions cannot fire now ("" = they can, subject to the aim).</summary>
    public static string ActionLock(SpaceFleet f, int slot, float now)
    {
        SatChip c = Chip(f, slot, now, false);
        switch (c)
        {
            case SatChip.None:
            case SatChip.Queued:
            case SatChip.Launching: return "NOT IN ORBIT YET";
            case SatChip.Dark: return "DARK · RE-HOME OR REBUILD " + SpaceProgression.PadName(SpaceFleet.Home(slot));
            case SatChip.Handover:
            case SatChip.Busy:
            case SatChip.Recharge:
            case SatChip.Arming: return ChipText(f, slot, now, c);
            case SatChip.Spent: return "NO ROUNDS LEFT · DEORBIT TO REPLACE";
            default: return "";
        }
    }

    public static string MoveLock(SpaceFleet f, int slot, float now)
    {
        SatChip c = Chip(f, slot, now, false);
        if (c == SatChip.None || c == SatChip.Queued || c == SatChip.Launching) return "NOT IN ORBIT YET";
        if (c == SatChip.Dark) return "DARK · NO MOVE";
        if (c == SatChip.Handover || c == SatChip.Moving) return ChipText(f, slot, now, c);
        return c == SatChip.Stranded ? "STRANDED · NO FUEL" : "";
    }

    public static string DodgeLock(SpaceFleet f, int slot, float now)
    {
        SatChip c = Chip(f, slot, now, false);
        if (c == SatChip.None || c == SatChip.Queued || c == SatChip.Launching) return "NOT IN ORBIT YET";
        if (c == SatChip.Dark) return "DARK · NO DODGE";
        if (c == SatChip.Moving) return ChipText(f, slot, now, c);
        return f.Sat(slot).Fuel < DodgeFuel(f.Sat(slot).Bus) ? "NO FUEL FOR A DODGE" : "";
    }

    public static string DeorbitLock(SpaceFleet f, int slot, float now, bool asatInbound)
    {
        if (f.Sat(slot).Phase != SatPhase.Orbit) return "NOT IN ORBIT YET";
        if (f.Dark(slot, now)) return "DARK · CANNOT DEORBIT";
        return asatInbound ? "LOCKED · ASAT INBOUND" : "";
    }

    /// <summary>"" when a re-home is possible; <paramref name="onlyPad"/> is the single target pad, else -1 (pick one).</summary>
    public static string RehomeLock(SpaceFleet f, int slot, out int onlyPad)
    {
        onlyPad = -1;
        FleetSat s = f.Sat(slot);
        if (s.Phase == SatPhase.None) return "NO SATELLITE";
        if (s.Phase == SatPhase.Launching) return "LAUNCHING";
        int home = SpaceFleet.Home(slot), n = 0;
        for (int p = 0; p < SpaceProgression.MaxPads; p++)
            if (p != home && f.Room(p) > 0) { n++; onlyPad = p; }
        if (n == 0) return "NO LIVE PAD WITH ROOM";
        if (n > 1) onlyPad = -1;
        return "";
    }

    /// <summary>The wizard's refusal for (payload, drive, pad choice 0 = AUTO), naming the fix; "" when it can launch.</summary>
    public static string LaunchRefusal(SpaceFleet f, BirdKind kind, SatelliteBus bus, int padChoice, float scale)
    {
        FrontOutcome o = f.CanLaunch(kind, bus, padChoice, out _);
        switch (o)
        {
            case FrontOutcome.Ok: return "";
            case FrontOutcome.NoPad: return padChoice > 0 ? SpaceProgression.PadName(padChoice - 1) + " NOT LIVE" : SpaceProgression.RebuildPad(f) >= 0 ? RebuildFirst(f) : "BUILD A LAUNCH PAD FIRST";
            case FrontOutcome.PadFull: return padChoice > 0 ? SpaceProgression.PadName(padChoice - 1) + " FULL" : Full(f, scale);
            case FrontOutcome.BirdsUp: return OrbitFull(f);
            case FrontOutcome.KindUp: return SpaceProgression.KindText(f, kind);
            case FrontOutcome.DriverTooLight: return "NEEDS STANDARD OR HEAVY BUS";
            case FrontOutcome.NeedsTier2Pad: return "UPGRADE A PAD TO TIER 2 FIRST";
            case FrontOutcome.NeedsSensor: return "NEEDS A SENSOR UP";
            default: return o.ToString().ToUpperInvariant();
        }
    }

    /// <summary>"ALL PADS FULL · BUILD PAD-2 (350)" or, at the pad cap, "ORBIT FULL 9/9 · DEORBIT ONE TO REPLACE".</summary>
    public static string Full(SpaceFleet f, float scale)
    {
        int next = f.NextPadSlot();
        return next >= 0 ? "ALL PADS FULL · BUILD " + SpaceProgression.PadName(next) + " (" + Whole(f.PadPrice(next, scale)) + ")"
            : SpaceProgression.RebuildPad(f) >= 0 ? RebuildFirst(f) : OrbitFull(f);
    }

    /// <summary>Every pad slot used and one DOWN: the fix is its REBUILD row, not a new pad or a deorbit.</summary>
    public static string RebuildFirst(SpaceFleet f) => SpaceProgression.PadName(SpaceProgression.RebuildPad(f)) + " DOWN · REBUILD IT IN LAUNCH";

    private static string OrbitFull(SpaceFleet f) => "ORBIT FULL " + f.Occupied + "/" + f.Capacity + " · DEORBIT ONE TO REPLACE";

    /// <summary>Why a picked pad spot is refused before it is sent; "" when it looks legal.</summary>
    public static string PadMiss(string nearestBase, float outsideKm, int tooClosePad)
    {
        if (tooClosePad >= 0) return "TOO CLOSE TO " + SpaceProgression.PadName(tooClosePad);
        if (string.IsNullOrEmpty(nearestBase)) return "NO HELD AIRBASE";
        return outsideKm > 0f ? "OUTSIDE RING · NEAREST " + nearestBase + " " + outsideKm.ToString("0.0", CultureInfo.InvariantCulture) + " KM" : "";
    }

    /// <summary>"SATS 4/6 · DARK 0 · FUNDS 340 (+62/MIN)".</summary>
    public static string StatusText(SpaceFleet f, float now, int funds, int rate)
    {
        int up = 0, dark = 0;
        for (int i = 0; i < SpaceProgression.SlotCount; i++)
        {
            if (f.Sat(i).Phase != SatPhase.Orbit) continue;
            up++;
            if (f.Dark(i, now)) dark++;
        }
        return "SATS " + up + "/" + f.Capacity + " · DARK " + dark + " · FUNDS " + funds + " (+" + rate + "/MIN)";
    }

    /// <summary>The pad the PAD LOST alert is about: home of the satellite closest to going dark, else the first DOWN pad, else -1.</summary>
    public static int LostPad(SpaceFleet f, float now)
    {
        int s = f.GraceSlot(now);
        return s >= 0 ? SpaceFleet.Home(s) : f.FirstPad(PadState.Down);
    }

    /// <summary>"PAD-2 LOST · 2 DARK IN 1:43", "PAD-2 LOST · 2 DARK" or "PAD-2 LOST".</summary>
    public static string LostText(SpaceFleet f, int pad, float now)
    {
        int grace = 0, dark = 0;
        float soonest = float.PositiveInfinity;
        for (int i = 0; i < SpaceProgression.MaxSatsPerPad; i++)
        {
            int slot = pad * SpaceProgression.MaxSatsPerPad + i;
            if (f.InGrace(slot, now)) { grace++; soonest = Math.Min(soonest, f.Sat(slot).DarkAt); }
            else if (f.Dark(slot, now)) dark++;
        }
        string text = SpaceProgression.PadName(pad) + " LOST";
        if (grace > 0) return text + " · " + grace + " DARK IN " + Clock(soonest - now);
        return dark > 0 ? text + " · " + dark + " DARK" : text;
    }

    /// <summary>Rebuild button: "REBUILD 175", "COOLING 0:12", or "" when the pad is not DOWN.</summary>
    public static string RebuildText(SpaceFleet f, int pad, float now, float scale)
    {
        if (f.State(pad) != PadState.Down) return "";
        float cool = f.Pad(pad).CoolingEnd - now;
        return cool > 0f ? "COOLING " + Clock(cool) : "REBUILD " + Whole(SpaceProgression.RebuildPrice(pad, scale));
    }

    /// <summary>Pad row detail: "LIVE 82 % · COUNTDOWN 0:18 · 2/3".</summary>
    public static string PadText(SpaceFleet f, int pad, float now)
    {
        PadState s = f.State(pad);
        FleetPad p = f.Pad(pad);
        switch (s)
        {
            case PadState.None: return "EMPTY SLOT";
            case PadState.Building: return p.Placed ? "REBUILDING" : "BUILDING";
            case PadState.Down: return "DOWN · " + f.DarkOn(pad, now) + " DARK · " + f.Load(pad) + "/" + SpaceProgression.SatsForTier(Math.Max(1, f.PadTier(pad)), f.SatsPerPad);
        }
        int tier = Math.Max(1, f.PadTier(pad));
        string text = "T" + tier + " · " + (s == PadState.Damaged ? "DAMAGED " : "LIVE ") + Whole(p.Health * 100f) + " %";
        if (p.Upgrading) text += " · UPGRADING T" + Math.Min(SpaceProgression.MaxPadTier, tier + 1);
        else if (p.Phase != PadPhase.Idle && p.PhaseEnd > now) text += " · " + p.Phase.ToString().ToUpperInvariant() + " " + Clock(p.PhaseEnd - now);
        return text + " · " + f.Load(pad) + "/" + Math.Max(1, f.PadSatsCap(pad));
    }
}
