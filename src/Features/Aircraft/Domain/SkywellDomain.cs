using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>
/// Autopilot maths that flies an AI receiver to its place behind the Skywell tanker: turns position error into roll, pitch
/// and throttle, and starts from the current throttle.
/// </summary>
internal sealed class SkywellHold
{
    public struct FlightState
    {
        public Vector3 Pos, Vel;
        public float BankDeg;
        public float RollRateDeg;
        public float Nz;
        public float Dt;
    }

    public struct Command
    {
        public float Roll, Pitch, Throttle;
        public float BankTarget, VsTarget, SpeedTarget;
    }

    public const float BankGain = 0.035f, RollDamping = 0.012f, BankPerHeadingDeg = 2f;
    public const float NzFromVs = 0.02f, NzGain = 0.25f, NzIntegral = 0.1f, NzFeedforward = 1f / 7f;

    public const float SpeedGain = 0.12f, SpeedIntegral = 0.02f, BaseThrottle = 0.3f, MinTrim = 0.05f, MaxTrim = 0.95f, MaxStartTrim = 0.4f;

    public const float LateralTau = 8f, MaxLateralSpeed = 14f, MaxHeadingOffsetDeg = 25f;
    public const float VerticalTau = 8f, MaxClimbCorrection = 7f;

    public const float AlongGain = 0.08f, MaxCatchUp = 25f, MaxDropBack = 6f, Decel = 0.5f;
    public const float MaxBank = 30f, SlowBank = 15f;

    private float nzI, trim;
    private bool started;

    public Command Step(in FlightState s, Vector3 slot, Vector3 leaderVel, float startThrottle = BaseThrottle, float floorSpeed = 0f)
    {
        float speed = s.Vel.magnitude, leaderSpeed = leaderVel.magnitude;
        var leaderH = new Vector3(leaderVel.x, 0f, leaderVel.z);
        float leaderHSpeed = leaderH.magnitude;
        var velH = new Vector3(s.Vel.x, 0f, s.Vel.z);
        Vector3 trackH = leaderHSpeed > 1f ? leaderH / leaderHSpeed : velH.sqrMagnitude > 1f ? velH.normalized : Vector3.forward;
        float heading = Mathf.Atan2(velH.x, velH.z) * Mathf.Rad2Deg;
        float trackHeading = Mathf.Atan2(trackH.x, trackH.z) * Mathf.Rad2Deg;

        Vector3 err = slot - s.Pos;
        var errH = new Vector3(err.x, 0f, err.z);
        var right = new Vector3(trackH.z, 0f, -trackH.x);
        float along = Vector3.Dot(errH, trackH);
        float lateral = Vector3.Dot(errH, right);
        float tanG = leaderHSpeed > 1f ? leaderVel.y / leaderHSpeed : 0f;
        float vert = err.y - along * tanG;
        float v = Mathf.Max(speed, 60f);

        float closing = Mathf.Clamp(along * AlongGain, -MaxDropBack, MaxCatchUp);
        if (along > 0f) closing = Mathf.Min(closing, Mathf.Sqrt(2f * Decel * along));
        float wanted = Mathf.Max(leaderSpeed + closing, floorSpeed);
        float speedErr = wanted - speed;
        if (!started)
        {
            started = true;

            trim = Mathf.Clamp(startThrottle, MinTrim, MaxStartTrim);
        }
        float throttle = Mathf.Clamp01(trim + SpeedGain * speedErr);

        if (throttle > 0f && throttle < 1f) trim = Mathf.Clamp(trim + SpeedIntegral * speedErr * s.Dt, MinTrim, MaxTrim);

        float sideways = Mathf.Clamp(lateral / LateralTau, -MaxLateralSpeed, MaxLateralSpeed);
        float offset = Mathf.Clamp(Mathf.Atan2(sideways, v) * Mathf.Rad2Deg, -MaxHeadingOffsetDeg, MaxHeadingOffsetDeg);
        float headingError = Mathf.DeltaAngle(heading, trackHeading + offset);
        float bankLimit = speed < floorSpeed * 1.15f ? SlowBank : MaxBank;
        float bankTarget = Mathf.Clamp(BankPerHeadingDeg * headingError, -bankLimit, bankLimit);
        float roll = Mathf.Clamp(BankGain * Mathf.DeltaAngle(s.BankDeg, bankTarget) - RollDamping * s.RollRateDeg, -1f, 1f);

        float vsTarget = leaderVel.y + Mathf.Clamp(vert / VerticalTau, -MaxClimbCorrection, MaxClimbCorrection);
        float cosBank = Mathf.Max(0.3f, Mathf.Cos(bankTarget * Mathf.Deg2Rad));
        float nzCmd = Mathf.Clamp(1f / cosBank + NzFromVs * (vsTarget - s.Vel.y), -1f, 5f);
        float nzErr = nzCmd - s.Nz;
        nzI = Mathf.Clamp(nzI + NzIntegral * nzErr * s.Dt, -0.5f, 0.5f);
        float noseUp = Mathf.Clamp(NzFeedforward * (nzCmd - Mathf.Cos(s.BankDeg * Mathf.Deg2Rad)) + NzGain * nzErr + nzI, -1f, 1f);

        return new Command { Roll = roll, Pitch = -noseUp, Throttle = throttle, BankTarget = bankTarget, VsTarget = vsTarget, SpeedTarget = wanted };
    }
}

internal enum PitOrder : byte { Both = 0, Fuel = 1, Munitions = 2 }

internal enum PitJobKind : byte { None = 0, Fuel = 1, Handoff = 2, Cassette = 3 }

internal static class PitFlags
{
    public const ushort HotBreak = 1;
    public const ushort Nothing = 2;
    public const ushort FuelStockOut = 4;
    public const ushort MunitionStockOut = 8;
    public const ushort Capped = 16;
    public const ushort ZoneLost = 32;
    public const ushort OverSpeed = 64;
    public const ushort Refused = 128;
    public const ushort AutoReel = 256;
    public const ushort Paused = 512;
    public const ushort Unfilled = 1024;
}

internal static class PitRelease
{
    public const byte None = 0;
    public const byte Served = 1;
    public const byte ZoneLost = 2;
    public const byte HotBreak = 3;
    public const byte Aborted = 4;
}

internal struct PitStation
{
    public int Index, Missing, Full, GroupSize;
    public float MassPerRound, CostPerRound;
    public bool Skip, Belt;
}

internal struct PitJob
{
    public PitJobKind Kind;
    public int Station, Rounds;
    public float Seconds;
    public float Commit;
    // Handoff: the arm's own time, without travel. Fuel: seconds of flow.
    public float Work;
    // Fuel only: kilograms to transfer.
    public float Kg;
}

/// <summary>
/// Plans one Skywell mid-air service stop: order of fuel and weapon jobs, seconds for each, what the money covers and the
/// time limit, and the time to impact that forces a break-off.
/// </summary>
internal static class PitPlan
{
    // A boom-class transfer (a KC-46 boom passes about 60 kg/s). Plug = extend, latch, bond and pressure-check the
    // coupling; unplug = close the valves, unlatch, retract.
    public const float FuelFlowKgS = 60f, FuelPlug = 2f, FuelUnplug = 1.2f, FuelMinFlow = 1.2f, FuelFirstBelow = 0.35f;
    public const float TravelSeconds = 1.3f;
    public const float MaxSeconds = 90f, HotBreakTti = 7f, HotBreakClosing = 20f, FuelNeedFloorKg = 50f;
    public const int MaxJobs = 8;

    private static readonly List<PitStation> candidates = new List<PitStation>(16);
    private static readonly List<PitJob> munitions = new List<PitJob>(16);

    public static float FlowSeconds(float kg) => System.Math.Max(kg / FuelFlowKgS, FuelMinFlow);

    private static PitJob FuelJob(float kg)
    {
        float flow = FlowSeconds(kg), seconds = FuelPlug + flow + FuelUnplug;
        return new PitJob { Kind = PitJobKind.Fuel, Station = -1, Seconds = seconds, Commit = seconds - FuelUnplug, Work = flow, Kg = kg };
    }

    // The fuel flowed by the given time into the job: nothing during the plug, linear during the flow.
    public static float FuelDue(PitJob job, float elapsed)
    {
        float start = job.Seconds - job.Work - FuelUnplug;
        return job.Kg * System.Math.Clamp((elapsed - start) / System.Math.Max(job.Work, 0.1f), 0f, 1f);
    }

    public static bool FuelFirst(float fuelFraction) => fuelFraction < FuelFirstBelow;

    public static int Afford(PitStation s, int want, ref float funds, bool free)
    {
        if (s.Skip || want <= 0 || s.MassPerRound <= 0f) return 0;
        int rounds = System.Math.Min(s.Missing, want);
        if (!free && s.CostPerRound > 0f && funds < rounds * s.CostPerRound)
            rounds = (int)(funds / s.CostPerRound);
        if (rounds <= 0) return 0;
        // The game divides non-mounted reloads evenly between all members of a station.
        if (s.Belt && s.GroupSize > 1) rounds -= rounds % s.GroupSize;
        if (!free) funds -= rounds * s.CostPerRound;
        return rounds;
    }

    private static int Compare(PitStation a, PitStation b, int priority)
    {
        bool pa = a.Index == priority, pb = b.Index == priority;
        if (pa != pb) return pa ? -1 : 1;
        long loadedA = (long)(a.Full - a.Missing) * b.Full, loadedB = (long)(b.Full - b.Missing) * a.Full;
        if (a.Full > 0 && b.Full > 0 && loadedA != loadedB) return loadedA < loadedB ? -1 : 1;
        return a.Index.CompareTo(b.Index);
    }

    public static int Plan(PitOrder order, float fuelNeedKg, float fuelFraction, float fuelStockKg, IList<PitStation> stations,
        int priority, int magazineRounds, float funds, bool free, List<PitJob> into, out bool capped, int completed = 0)
    {
        // A priority change replaces pending jobs only. Completed jobs keep their travel
        // time and still count against this stop's budget.
        into.RemoveRange(completed, into.Count - completed);
        // Fuel flows progressively, so a short stock still gives what it has.
        float fuelKg = System.Math.Min(fuelNeedKg, fuelStockKg);
        bool wantFuel = order != PitOrder.Munitions && fuelNeedKg >= FuelNeedFloorKg && fuelKg >= FuelNeedFloorKg;
        PitJob fuel = FuelJob(fuelKg);

        munitions.Clear();
        if (order != PitOrder.Fuel)
        {
            candidates.Clear();
            for (int i = 0; i < stations.Count; i++)
            {
                PitStation s = stations[i];
                if (s.Skip || s.Missing <= 0 || s.MassPerRound <= 0f) continue;
                int at = candidates.Count;
                while (at > 0 && Compare(s, candidates[at - 1], priority) < 0) at--;
                candidates.Insert(at, s);
            }
            int slots = System.Math.Min(magazineRounds, SkywellMagazine.Rounds);
            float fundsLeft = funds;
            // Give each depleted station one turn before a large rack or belt takes another slot.
            int before;
            do
            {
                before = slots;
                for (int i = 0; i < candidates.Count && slots > 0; i++)
                {
                    PitStation s = candidates[i];
                    int take = Afford(s, SkywellMagazine.Payload(s), ref fundsLeft, free);
                    if (take <= 0) continue;
                    float work = SkywellHandoff.Seconds(take * s.MassPerRound);
                    munitions.Add(new PitJob
                    {
                        Kind = s.Belt ? PitJobKind.Cassette : PitJobKind.Handoff,
                        Station = s.Index, Rounds = take, Seconds = work, Commit = SkywellHandoff.CommitShare * work, Work = work,
                    });
                    s.Missing -= take;
                    candidates[i] = s;
                    slots--;
                }
            } while (slots > 0 && slots < before);
        }

        bool fuelFirst = order == PitOrder.Both && FuelFirst(fuelFraction);
        if (wantFuel && fuelFirst) into.Add(fuel);
        into.AddRange(munitions);
        if (wantFuel && !fuelFirst) into.Add(fuel);

        for (int i = System.Math.Max(1, completed); i < into.Count; i++)
        {
            PitJob previous = into[i - 1], job = into[i];
            if (previous.Station == job.Station) continue;
            job.Seconds += TravelSeconds;
            job.Commit += TravelSeconds;
            into[i] = job;
        }

        float total = 0f;
        int keep = 0;
        bool trimmed = false;
        while (keep < into.Count && keep < MaxJobs)
        {
            PitJob job = into[keep];
            if (keep >= completed && total + job.Seconds > MaxSeconds)
            {
                // A long top-up is cut to what fits rather than dropped; the receiver can fly the zone again.
                float flow = MaxSeconds - total - (job.Seconds - job.Work);
                if (job.Kind != PitJobKind.Fuel || flow < FuelMinFlow) break;
                job.Kg = System.Math.Min(job.Kg, flow * FuelFlowKgS);
                job.Seconds -= job.Work - flow;
                job.Commit = job.Seconds - FuelUnplug;
                job.Work = flow;
                into[keep] = job;
                trimmed = true;
            }
            total += into[keep++].Seconds;
        }
        capped = trimmed || keep < into.Count;
        into.RemoveRange(keep, into.Count - keep);
        return into.Count;
    }

    public static float TimeToImpact(Vector3 hostPos, Vector3 hostVel, Vector3 mslPos, Vector3 mslVel)
    {
        Vector3 rel = mslPos - hostPos;
        float range = rel.magnitude;
        if (range < 1e-3f) return 0f;
        float closing = -Vector3.Dot(mslVel - hostVel, rel) / range;
        return closing <= HotBreakClosing ? float.PositiveInfinity : range / closing;
    }
}

internal static class PitCopy
{
    public static string Pips(int done, int count)
    {
        const int cells = 5;
        int filled = count <= 0 ? 0 : Mathf.Clamp(done * cells / count, 0, cells);
        var s = new System.Text.StringBuilder("[", cells + 2);
        for (int i = 0; i < cells; i++) s.Append(i < filled ? '#' : i == filled ? '>' : '-');
        return s.Append(']').ToString();
    }

    public static string OrderLabel(PitOrder order) => order == PitOrder.Fuel ? "FUEL ONLY" : order == PitOrder.Munitions ? "MUNITIONS ONLY" : "BOTH";

    public static string Kg(float kg) => (Mathf.Round(kg / 10f) * 10f).ToString("N0", CultureInfo.InvariantCulture);

    public static string Rounds(int left) => "SLOTS " + Mathf.Clamp(left, 0, SkywellMagazine.Rounds) + "/" + SkywellMagazine.Rounds;
}

internal enum TenderState : byte { Stowed = 0, Deploying = 1, Tow = 2, Approach = 3, Station = 4, Service = 5, Return = 6, Stowing = 7 }

/// <summary>
/// Pure motion rules of the Skywell tender drone behind the tanker: unfolding, tow, approach and return, how fast it
/// follows the receiver, fan tilt and power, and the sag of its hose.
/// </summary>
internal static class SkywellTender
{
    public const float DeploySeconds = 9f;
    public const float DeckSlide = 3.2f;
    public const float RollOff = 1.6f;
    public const float Under = 3.5f;
    public const float BellyClear = 1.8f;
    public const float ArmClearance = 2.5f;
    public const float FuelClearance = 3.0f;
    public const float MaxRelSpeed = 12f;
    public const float SmoothSeconds = 0.45f;
    public const float TurnDegPerSecond = 90f;
    public const float ReturnSpeed = 14f;
    public const float HotSpeed = 28f;
    public const float ReachGap = 1.5f;
    public const float TargetSmoothSeconds = 0.1f;
    public const float StationSeconds = 0.8f;
    public const float DrumRadius = 0.2f;

    public static bool Flying(TenderState s) => s >= TenderState.Tow && s <= TenderState.Return;

    public static bool Serving(TenderState s) => s >= TenderState.Approach && s <= TenderState.Service;

    public static bool Moving(TenderState s) => s == TenderState.Deploying || s == TenderState.Stowing;

    public static float Progress(TenderState s, float elapsed)
    {
        switch (s)
        {
            case TenderState.Stowed: return 0f;
            case TenderState.Deploying: return Mathf.Clamp01(elapsed / DeploySeconds);
            case TenderState.Stowing: return 1f - Mathf.Clamp01(elapsed / DeploySeconds);
            default: return 1f;
        }
    }

    private static float S(float x) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(x));

    public static float DeckOut(float p) => S(p / 0.25f);

    public static float RollAft(float p) => S((p - 0.20f) / 0.15f);

    public static float Attach(float p) => 1f - S((p - 0.30f) / 0.10f);

    public static float TowBlend(float p) => S((p - 0.30f) / 0.45f);

    // Off the deck the tender runs aft at deck height (out past a ramp lip) before it sinks to the tow point.
    public static Vector3 LaunchPath(Vector3 deck, Vector3 tow, float t)
    {
        float along = 1f - (1f - t) * (1f - t), drop = t * t * t;
        return new Vector3(Mathf.Lerp(deck.x, tow.x, along), Mathf.Lerp(deck.y, tow.y, drop), Mathf.Lerp(deck.z, tow.z, along));
    }

    public static float Spread(float p) => S((p - 0.45f) / 0.25f);

    public static float NacelleOut(float p) => S((p - 0.55f) / 0.25f);

    public static float Spool(float p) => S((p - 0.60f) / 0.35f);

    public const float FoldedTilt = 90f;

    public static float FlightTilt(TenderState s, float speed)
    {
        switch (s)
        {
            case TenderState.Approach: return Mathf.Clamp01(speed / MaxRelSpeed) * 60f;
            case TenderState.Station:
            case TenderState.Service: return 0f;
            case TenderState.Return: return 60f;
            default: return 75f;
        }
    }

    public static float Tilt(TenderState s, float p, float speed) => Mathf.Lerp(FoldedTilt, FlightTilt(s, speed), NacelleOut(p));

    public static float FanPower(TenderState s, float p)
    {
        float level = s == TenderState.Approach ? 1f : s == TenderState.Return ? 0.8f : s == TenderState.Station || s == TenderState.Service ? 0.85f : 0.55f;
        return Spool(p) * level;
    }

    public static float ArrivalSeconds(float distance) => Mathf.Clamp(distance / MaxRelSpeed + 2f, 2.5f, 12f);

    public static float ReturnSeconds(Vector3 from) => Mathf.Clamp(Vector3.Distance(from, SkywellZone.Tow) / ReturnSpeed + 1f, 1.5f, 12f);

    public static Vector3 HomeEstimate(Vector3 from, float seconds) => Vector3.MoveTowards(from, SkywellZone.Tow, ReturnSpeed * Mathf.Max(0f, seconds));

    public static Vector3 LowPass(Vector3 previous, Vector3 now, float dt, float tau) =>
        dt <= 0f ? previous : tau <= 1e-4f ? now : Vector3.Lerp(previous, now, 1f - Mathf.Exp(-dt / tau));

    public static void Follow(ref Vector3 pos, ref Vector3 vel, Vector3 targetFrom, Vector3 targetTo, float dt, float smooth, float maxRel)
    {
        if (dt <= 1e-5f) return;
        smooth = Mathf.Max(1e-4f, smooth);
        Vector3 targetVel = (targetTo - targetFrom) / dt;
        Vector3 e = pos - targetFrom;
        Vector3 vr = vel - targetVel;
        float omega = 2f / smooth, x = omega * dt;
        float damp = 1f / (1f + x + 0.48f * x * x + 0.235f * x * x * x);
        Vector3 change = Vector3.ClampMagnitude(e, maxRel * smooth);
        Vector3 hold = e - change;
        Vector3 temp = (vr + omega * change) * dt;
        vr = (vr - omega * temp) * damp;
        Vector3 next = hold + (change + temp) * damp;
        if (Vector3.Dot(e, next) < 0f)
        {
            next = Vector3.zero;
            vr = Vector3.zero;
        }
        pos = targetTo + next;
        vel = targetVel + vr;
    }

    public static float WorkHeight(float targetY, float bellyY, float reach, float want) =>
        Mathf.Clamp(targetY - Mathf.Min(want, 0.8f * reach), bellyY - 5f, bellyY - BellyClear);

    public static Vector3 ClampTether(Vector3 winch, Vector3 pos, float max)
    {
        Vector3 d = pos - winch;
        return d.sqrMagnitude > max * max ? winch + d.normalized * max : pos;
    }

    public static float Sag(float length, float tension) => length * Mathf.Lerp(0.045f, 0.010f, Mathf.Clamp01(tension));

    public static Vector3 SagControl(Vector3 a, Vector3 b, float sag, Vector3 up) => (a + b) * 0.5f - up * (2f * sag);

    public static Vector3 TetherControl(Vector3 a, Vector3 b, float tension, float under, Vector3 up) =>
        SagControl(a, b, Mathf.Max(Sag(Vector3.Distance(a, b), tension), under * 0.25f * Vector3.Dot(a - b, up)), up);

    public static Vector3 Bezier(Vector3 a, Vector3 control, Vector3 b, float t) =>
        (1f - t) * (1f - t) * a + 2f * (1f - t) * t * control + t * t * b;
}

internal static class SkywellMagazine
{
    public const int Rounds = 6;
    public const int CassetteRounds = 120;
    public const float CassetteKg = 90f;

    public static int Payload(PitStation station)
    {
        if (!station.Belt) return 1;
        if (station.MassPerRound <= 0f) return 0;
        return (int)System.Math.Min(CassetteRounds, CassetteKg / station.MassPerRound);
    }

    public static int NextSlot(int roundsLeft) => Mathf.Clamp(Rounds - roundsLeft, 0, Rounds);

    public static bool Full(int slot, int roundsLeft) => slot >= Rounds - roundsLeft;
}

internal static class SkywellHandoff
{
    // Lift the store out of the drum and up into the sway braces; latch (hooks close on the lugs, braces tighten, the
    // connector mates, the pylon self-tests); lower the empty arm; index the drum. A heavier store moves slower.
    public const float LiftShare = 0.30f, LatchShare = 0.30f, LowerShare = 0.25f, IndexShare = 0.15f;
    public const float CommitShare = LiftShare + LatchShare;
    public const float BaseSeconds = 4f, SecondsPerKg = 0.01f, MaxSeconds = 9f;

    public static float Seconds(float kg) => Mathf.Clamp(BaseSeconds + SecondsPerKg * Mathf.Max(0f, kg), BaseSeconds, MaxSeconds);

    private static float S(float x) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(x));

    public static float Reach(float t, float total)
    {
        float lift = LiftShare * total, latch = LatchShare * total, lower = LowerShare * total;
        if (t < lift) return S(t / lift);
        if (t < lift + latch) return 1f;
        return 1f - S((t - lift - latch) / lower);
    }

    public static bool Carrying(float t, float total) => t < CommitShare * total;

    public static float IndexStep(float t, float total) => S((t - (1f - IndexShare) * total) / (IndexShare * total));

    public static float Boom(float t, float flowSeconds)
    {
        float held = PitPlan.FuelPlug + flowSeconds;
        return t < held ? S((t - 0.25f) / 0.65f) : 1f - S((t - held) / 0.40f);
    }
}

internal static class SkywellRig
{
    public const float WingFoldDeg = 90f;

    public const float NacelleStowedTilt = SkywellTender.FoldedTilt;

    public const float FanDegPerSecond = 1200f;
    public const float MagazineStepDeg = 60f;
    public const float TeleTravel = 1.4f;
    public const float DefaultUpper = 1.5f, DefaultLower = 1.4f;
}

/// <summary>
/// The Skywell refuelling zone behind the tanker: whether a receiver is inside, level and matching its speed, the DROP BACK
/// or CLOSE cue, the break-off slot, and the tanker's speed and height limits.
/// </summary>
internal static class SkywellZone
{
    public static readonly Vector3 Tow = new Vector3(0f, -15f, -40f);

    public static readonly Vector3 HoldSlot = new Vector3(0f, -15f, -75f);

    public const float Radius = 70f;
    public const float MaxRelSpeed = 10f;
    public const float MaxRollDeg = 20f;
    public const float MaxTether = 150f;
    public const float TailClearance = 25f;
    public const float Above = 4f;
    public const float HoldSeconds = 2f;

    // A heavy tanker's slow throttle and roll alone overshoot its station by hundreds of metres: near the station a damped
    // trim (critically damped spring, at most 1.5 m/s² on the whole airframe) settles it, fading in from 100 m to 50 m.
    public const float TrimRange = 100f, TrimFull = 50f, TrimMax = 1.5f, TrimOmega = 0.3f;

    public static Vector3 StationTrim(Vector3 error, Vector3 relVelocity)
    {
        float fade = Mathf.Clamp01((TrimRange - error.magnitude) / (TrimRange - TrimFull));
        return fade <= 0f ? Vector3.zero
            : Vector3.ClampMagnitude(error * (TrimOmega * TrimOmega) - relVelocity * (2f * TrimOmega), TrimMax) * fade;
    }
    public const float HoldGraceSeconds = 0.3f;
    public const float ExitSeconds = 2f;
    public const float SlotClearance = 35f;
    public const float BreakDistance = 150f, BreakVertical = 15f, BreakSeconds = 8f;

    public const float MaxTankerSpeed = 140f;
    public const float AutoReelSpeed = 160f;
    public const float ExteriorSpeedMargin = 30f;
    public const float DeployAltitude = 300f;
    public const float StowAltitude = 150f;

    public static bool Contains(Vector3 rel, float relSpeed, float rollDeg) =>
        relSpeed < MaxRelSpeed && Mathf.Abs(rollDeg) < MaxRollDeg &&
        (rel - Tow).magnitude <= Radius && rel.z <= -TailClearance && rel.y <= Above && rel.magnitude <= MaxTether - SkywellTender.Under;

    public static Vector3 BreakSlot(int lane) =>
        Tow + new Vector3((lane & 1) == 0 ? BreakDistance : -BreakDistance, (lane & 2) == 0 ? BreakVertical : -BreakVertical, 0f);

    public static float Roll(Vector3 tankerRight, Vector3 tankerUp, Vector3 tankerFwd, Vector3 rxFwd, Vector3 rxUp)
    {
        var f = new Vector3(Vector3.Dot(rxFwd, tankerRight), Vector3.Dot(rxFwd, tankerUp), Vector3.Dot(rxFwd, tankerFwd));
        var u = new Vector3(Vector3.Dot(rxUp, tankerRight), Vector3.Dot(rxUp, tankerUp), Vector3.Dot(rxUp, tankerFwd));
        Vector3 level = Vector3.up - f * Vector3.Dot(Vector3.up, f);
        if (level.sqrMagnitude < 1e-4f) return 0f;
        return Vector3.SignedAngle(level, u, f);
    }

    public static string Director(Vector3 rel, float relSpeed, float relForward, float rollDeg, System.Func<float, string> distance)
    {
        if (rel.z > -TailClearance) return "DROP BACK  ·  AFT " + distance(Mathf.CeilToInt(rel.z + TailClearance));
        var cue = new List<string>(4);
        if (rel.y > Above) cue.Add("DOWN " + distance(Mathf.CeilToInt(rel.y - Above)));
        Vector3 d = rel - Tow;
        float excess = d.magnitude - Radius;
        if (excess > 0f)
        {
            float ax = Mathf.Abs(d.x), ay = Mathf.Abs(d.y), az = Mathf.Abs(d.z);
            string by = " " + distance(Mathf.CeilToInt(excess));
            if (az >= ax && az >= ay) cue.Add(d.z > 0f ? "DROP BACK" + by : "CLOSE" + by);
            else if (ay >= ax) { if (rel.y <= Above) cue.Add(d.y < 0f ? "UP" + by : "DOWN" + by); }
            else cue.Add(d.x > 0f ? "LEFT" + by : "RIGHT" + by);
        }
        float tetherExcess = rel.magnitude - (MaxTether - SkywellTender.Under);
        if (tetherExcess > 0f && excess <= 0f) cue.Add("CLOSE " + distance(Mathf.CeilToInt(tetherExcess)));
        if (relSpeed >= MaxRelSpeed) cue.Add(relForward > 0f ? "SLOW" : "FAST");
        if (Mathf.Abs(rollDeg) >= MaxRollDeg) cue.Add("LEVEL WINGS");
        return cue.Count == 0 ? "HOLD STEADY" : string.Join("  ·  ", cue);
    }
}

// The SKYWELL kit as hold cargo (hold frame: x across, z forward).
internal static class SkywellPallet
{
    // The pallet rolls aft on the floor rollers in the first 2 s of a deploy, while the ramp opens and the deck slides.
    public static float Out(float p) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(p / 0.22f));

    // How far aft it rolls to where the kit sat as a store (its deck and roll-off end at the ramp hinge); never forward.
    public static float Roll(float palletZ, float launchZ) => Mathf.Max(0f, palletZ - launchZ);

    // Cargo aft of the pallet in its lane blocks the roll to the ramp.
    public static bool Blocks(float palletX, float palletZ, float palletWidth, float otherX, float otherZ, float otherWidth) =>
        otherZ < palletZ && Mathf.Abs(otherX - palletX) < 0.5f * (palletWidth + otherWidth);
}

internal struct ZoneHold
{
    public float Since, LastIn;
    public bool Active;

    public bool Update(bool inside, float now)
    {
        if (inside)
        {
            if (!Active)
            {
                Active = true;
                Since = now;
            }
            LastIn = now;
        }
        else if (Active && now - LastIn > SkywellZone.HoldGraceSeconds) Active = false;
        return inside && Active && now - Since >= SkywellZone.HoldSeconds;
    }
}

internal struct ZoneExit
{
    public float OutSince;

    public void Reset() => OutSince = 0f;

    public bool Update(bool inside, float now)
    {
        if (inside)
        {
            OutSince = 0f;
            return false;
        }
        if (OutSince == 0f) OutSince = Mathf.Max(now, 1e-3f);
        return now - OutSince > SkywellZone.ExitSeconds;
    }
}
