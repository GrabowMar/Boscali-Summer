using System;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Domain.Ops;

internal enum OpDomain : byte { Cyber = 0, Sof = 1 }

internal enum OpKind : byte { None = 0, Asat = 1, ZeroDay = 2, Fob = 3 }

internal enum OpState : byte { Idle = 0, Funding = 1, NeedsFunding = 2, Execute = 3, Done = 4, Broken = 5 }

internal enum OpPingPhase : byte { Half = 0, Execute = 1, Launch = 2, Loss = 3 }

internal static class OpsRules
{
    public const int MaxPings = 6;
    public const float CountdownSeconds = 60f, AsatFlightSeconds = 60f;
    public const float ZeroDaySeconds = 180f, ZeroDayHalvedSeconds = 90f, EwHalveMetres = 18000f, FobSeconds = 1200f;
    public const float LossPingSeconds = 45f;

    public static OpDomain DomainOf(OpKind kind) => kind == OpKind.Fob ? OpDomain.Sof : OpDomain.Cyber;

    public static float ZeroDayEffectSeconds(bool truckNear) => truckNear ? ZeroDayHalvedSeconds : ZeroDaySeconds;
}

internal static class OpsWords
{
    public const byte MaxOutcome = (byte)OpOutcome.Offline;

    public static string Short(OpKind kind) => kind == OpKind.Asat ? "ASAT" : kind == OpKind.ZeroDay ? "ZERO-DAY" : kind == OpKind.Fob ? "FOB" : "NONE";

    public static string Bird(int id) => id >= 0 && id < GeoSpace.Names.Length ? GeoSpace.Names[id] : "UNKNOWN";

    public static string Of(OpOutcome outcome, int detail = 0)
    {
        switch (outcome)
        {
            case OpOutcome.None: return "";
            case OpOutcome.NoTarget: return "NEGATIVE: NO SUCH TARGET — PICK ONE FROM THE LIST";
            case OpOutcome.RateLimited: return "NEGATIVE: RATE LIMITED — SLOW DOWN";
            case OpOutcome.Unavailable: return "NEGATIVE: OPERATIONS UNAVAILABLE — TRY AGAIN";
            default: return "NEGATIVE: OPERATIONS OFFLINE — NO CYBER OR SOF ASSETS";
        }
    }

    public static string Ping(OpKind kind, OpPingPhase phase, string name, int detail = 0)
    {
        string who = string.IsNullOrWhiteSpace(name) ? "ENEMY" : name.Trim().ToUpperInvariant();
        switch (kind)
        {
            case OpKind.Asat:
                return phase == OpPingPhase.Half ? who + " IS DECRYPTING YOUR SATELLITE TRACK" :
                    phase == OpPingPhase.Execute ? "ASAT STRIKE COUNTDOWN — " + who + " LAUNCHER IS UP" :
                    phase == OpPingPhase.Launch ? "ASAT LAUNCH DETECTED" : "SAT LOST: " + Bird(detail);
            case OpKind.ZeroDay:
                return phase == OpPingPhase.Half ? who + " IS PROBING YOUR SAM NET" : "SAM NET FAILURE IMMINENT — " + who + " ZERO-DAY";
            case OpKind.Fob:
                return phase == OpPingPhase.Half ? who + " IS PREPARING A FORWARD BASE" : who + " FORWARD BASE GOING LIVE";
            default:
                return "ENEMY OPERATION";
        }
    }

    public static string Event(OpEventKind kind, OpKind op)
    {
        string tag = Short(op);
        switch (kind)
        {
            case OpEventKind.Started: return tag + " OPERATION STARTED";
            case OpEventKind.Half: return tag + " BAR PAST 50 % — ENEMY MAY HAVE NOTICED";
            case OpEventKind.Execute: return tag + " EXECUTE T-60 — PROTECT THE ANCHOR";
            case OpEventKind.Fired: return tag + " EXECUTED";
            case OpEventKind.Broken: return tag + " BROKEN — HALF RETURNED, RESTART AT 50 %";
            case OpEventKind.CounterTrace: return tag + " COUNTER-TRACED — BAR -10 %";
            case OpEventKind.Stalled: return tag + " NEEDS FUNDING";
            case OpEventKind.Resumed: return tag + " FUNDING RESUMED";
            case OpEventKind.Cancelled: return tag + " CANCELLED";
            case OpEventKind.Retargeted: return tag + " TARGET CHANGED";
            default: return tag + " COMPLETE";
        }
    }
}

internal static class AsatRules
{
    public const float PlumeSeconds = 30f;
    public const int MissionCap = 4;
    public const int AirLaunchFloorMetres = 18000;
    public const float AutoEvadeLeadSeconds = 20f, LauncherLostRefund = 0.5f;
    private const float ConjunctionTolerance = 4f;
    private const float ForecastBandSeconds = 15f;
    private const int TrackSectors = 8;

    public static float TrackSector(float position) =>
        (Math.Min(TrackSectors - 1, (int)(Math.Clamp(position, 0f, 1f) * TrackSectors)) + 0.5f) / TrackSectors;

    public static float ForecastBand(float conjunctionAt) => MathF.Ceiling(conjunctionAt / ForecastBandSeconds) * ForecastBandSeconds;

    public static bool SameSatellite(SpaceState committed, SpaceState current, int instance) =>
        instance > 0 && current != null && ReferenceEquals(committed, current) && current.SlotOfInstance(instance) >= 0;

    public static bool TryForecast(in GeoBird bird, float launchAt, out float conjunctionAt)
    {
        conjunctionAt = 0f;
        float earliest = launchAt + OpsRules.AsatFlightSeconds;
        if (!bird.NextTheatrePass(earliest, out OrbitPass pass)) return false;
        if (pass.PeakAt < earliest && !bird.NextTheatrePass(pass.EndAt + 0.1f, out pass)) return false;
        if (!float.IsFinite(pass.PeakAt) || pass.PeakAt < earliest) return false;
        conjunctionAt = pass.PeakAt;
        return true;
    }

    public static bool OpportunityRemains(in GeoBird bird, float conjunctionAt)
    {
        float earliest = Math.Max(0f, conjunctionAt - ConjunctionTolerance);
        if (!bird.NextTheatrePass(earliest, out OrbitPass pass)) return false;
        if (pass.PeakAt < earliest && !bird.NextTheatrePass(pass.EndAt + 0.1f, out pass)) return false;
        return Math.Abs(pass.PeakAt - conjunctionAt) <= ConjunctionTolerance;
    }

    public static float RetimeShift(bool advance) => advance ? -GeoOrbit.RephaseStepSeconds : GeoOrbit.RephaseStepSeconds;

    public static bool TryDefenseRetime(in GeoBird bird, float now, float conjunctionAt, out bool advance)
    {
        advance = false;
        if (now >= conjunctionAt || !OpportunityRemains(bird, conjunctionAt)) return false;
        if (BreaksForecast(bird, now, conjunctionAt, false)) return true;
        advance = BreaksForecast(bird, now, conjunctionAt, true);
        return advance;
    }

    private static bool BreaksForecast(in GeoBird bird, float now, float conjunctionAt, bool advance) =>
        GeoSpace.PlanRephase(bird, now, RetimeShift(advance), out GeoBird planned) == GeoSpace.Refusal.None &&
            planned.ArrivalAt < conjunctionAt && !OpportunityRemains(planned, conjunctionAt);
}

internal readonly struct AsatAirCue
{
    public readonly bool HasTarget, AltOk, SpeedOk, PitchOk, RangeOk;
    public readonly int TargetSlot;
    public readonly string TargetName;
    public readonly float RangeKm, BearingDeg, AltM, SpeedMps, PitchDeg;

    public bool InEnvelope => HasTarget && AltOk && SpeedOk && PitchOk && RangeOk;

    public AsatAirCue(bool hasTarget, int targetSlot, string targetName,
        bool altOk, bool speedOk, bool pitchOk, bool rangeOk,
        float rangeKm, float bearingDeg, float altM, float speedMps, float pitchDeg)
    {
        HasTarget = hasTarget;
        TargetSlot = targetSlot;
        TargetName = targetName ?? "HOSTILE SAT";
        AltOk = altOk;
        SpeedOk = speedOk;
        PitchOk = pitchOk;
        RangeOk = rangeOk;
        RangeKm = rangeKm;
        BearingDeg = bearingDeg;
        AltM = altM;
        SpeedMps = speedMps;
        PitchDeg = pitchDeg;
    }

    public string FormatHudLine()
    {
        if (!HasTarget) return "ASAT-79 APOGEE · NO HOSTILE SATELLITE TRACK";
        string gates = (AltOk ? "[ALT OK]" : "[ALT >8.5KM]") + " " +
                       (SpeedOk ? "[SPD OK]" : "[M1.0+]") + " " +
                       (PitchOk ? "[CLIMB " + Math.Round(PitchDeg) + "DEG]" : "[PITCH 20-75DEG]") + " " +
                       "[RNG " + RangeKm.ToString("0.0") + "KM BRG " + ((int)Math.Round(BearingDeg) % 360).ToString("D3") + "]";
        string tail = InEnvelope ? "WEAPONS FREE" : (!RangeOk ? "CLOSING CORRIDOR" : "MANEUVER TO ENVELOPE");
        return "ASAT-79 vs " + TargetName + " · " + gates + " · " + tail;
    }
}

internal static class AsatAirEnvelope
{
    public const float MinAltitudeM = 8500f;
    public const float MinSpeedMps = 330f;
    public const float MinPitchDeg = 20f;
    public const float MaxPitchDeg = 75f;
    public const float MaxRangeM = 55000f;
    public const float AirAsatFlightSeconds = 35f;

    public static AsatAirCue Evaluate(float altM, float speedMps, float pitchDeg,
        float aircraftX, float aircraftZ, OpsStateData ops, float now,
        float theaterWidthM, float theaterHeightM, int preferredTrackId = 0)
    {
        bool altOk = altM >= MinAltitudeM;
        bool speedOk = speedMps >= MinSpeedMps;
        bool pitchOk = pitchDeg >= MinPitchDeg && pitchDeg <= MaxPitchDeg;

        if (ops == null || !ops.Active || ops.EnemyLive == 0 || theaterWidthM < 1000f || theaterHeightM < 1000f)
            return new AsatAirCue(false, -1, "", altOk, speedOk, pitchOk, false, 0f, 0f, altM, speedMps, pitchDeg);

        float au = GeoSpace.U(aircraftX, theaterWidthM);
        float av = GeoSpace.V(aircraftZ, theaterHeightM);

        int bestSlot = -1;
        float bestDist = float.MaxValue;
        float bestBearing = 0f;

        for (int s = 0; s < SpaceProgression.SlotCount; s++)
        {
            int trackId = ops.EnemyTrackIds[s];
            if (trackId == 0 || (ops.EnemyLive & (1 << s)) == 0) continue;
            GeoBird g = ops.Geo[OpsWire.SlotCount + s];
            g.Project(now, out float su, out float sv);
            float dx = (su - au) * theaterWidthM;
            float dz = (av - sv) * theaterHeightM;
            float dist = MathF.Sqrt(dx * dx + dz * dz);
            bool prefer = preferredTrackId != 0 && trackId == preferredTrackId;
            if (prefer || (bestSlot < 0 || dist < bestDist))
            {
                bestSlot = s;
                bestDist = dist;
                float deg = MathF.Atan2(dx, dz) * (180f / MathF.PI);
                if (deg < 0f) deg += 360f;
                bestBearing = deg;
                if (prefer) break;
            }
        }

        if (bestSlot < 0)
            return new AsatAirCue(false, -1, "", altOk, speedOk, pitchOk, false, 0f, 0f, altM, speedMps, pitchDeg);

        bool rangeOk = bestDist <= MaxRangeM;
        BirdKind kind = ops.Geo[OpsWire.SlotCount + bestSlot].Payload;
        string targetName = SpaceProgression.SatName(kind, ops.EnemyTrackIds[bestSlot]);
        return new AsatAirCue(true, bestSlot, targetName, altOk, speedOk, pitchOk, rangeOk,
            bestDist * 0.001f, bestBearing, altM, speedMps, pitchDeg);
    }
}
