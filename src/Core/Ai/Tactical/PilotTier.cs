using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Ai.Tactical;

/// <summary>How good an AI pilot is. Wing ranks and ace careers map onto it by number, so the order is fixed.</summary>
internal enum PilotTier : byte { Novice, Pilot, Ace, Master, Legend }

/// <summary>The habits a tier has. A better tier is never worse at any of them.</summary>
internal readonly struct TierProfile
{
    /// <summary>Seconds from the missile warning to the first move.</summary>
    public readonly float Reaction;
    /// <summary>Share of the full turn across a heat seeker's path; the rest stays on the old course.</summary>
    public readonly float Beam;
    /// <summary>Seconds before impact from which a radar missile is notched in full.</summary>
    public readonly float NotchSeconds;
    /// <summary>Seconds before impact at which everything is pulled into a last break.</summary>
    public readonly float BreakSeconds;
    /// <summary>Metres above the ground they dare to hide at from a radar.</summary>
    public readonly float Low;
    /// <summary>How hard they trust themselves to pull out of the dive there, in g: it decides how steep the dive is.</summary>
    public readonly float Pull;
    /// <summary>Scales <see cref="AirTactics.ShotRange"/>: better pilots wait for a shot that hits.</summary>
    public readonly float ShotShare;
    /// <summary>Chance that a missile is thrown off by what the simulation does not fly out: chaff, decoys, a feint.</summary>
    public readonly float GuidanceMiss;

    public TierProfile(float reaction, float beam, float notchSeconds, float breakSeconds, float low, float pull, float shotShare, float guidanceMiss)
    {
        Reaction = reaction;
        Beam = beam;
        NotchSeconds = notchSeconds;
        BreakSeconds = breakSeconds;
        Low = low;
        Pull = pull;
        ShotShare = shotShare;
        GuidanceMiss = guidanceMiss;
    }
}

internal static class PilotTiers
{
    public const int Count = 5;

    private static readonly TierProfile[] Profiles =
    {
        //              react  beam   notch  break  low   pull  shot   miss
        new TierProfile(2.2f,  0.25f, 7f,    0.8f,  70f,  0.8f, 1f,    0f),
        new TierProfile(1.4f,  0.6f,  9f,    1.2f,  55f,  1.2f, 1f,    0f),
        new TierProfile(0.8f,  0.85f, 13f,   1.6f,  40f,  1.7f, 1f,    0.1f),
        new TierProfile(0.3f,  1f,    18f,   2f,    30f,  2.2f, 0.9f,  0.25f),
        new TierProfile(0.1f,  1f,    25f,   2.2f,  25f,  2.6f, 0.85f, 0.5f),
    };

    private static readonly string[] Names = { "Novice", "Pilot", "Ace", "Master", "Legend" };

    // Chance out of 100 of each tier, Novice first.
    private static readonly int[] LeaderOdds = { 0, 35, 40, 20, 5 };
    private static readonly int[] WingmanOdds = { 35, 45, 17, 3, 0 };

    public static ref readonly TierProfile Profile(PilotTier tier) => ref Profiles[(int)Of((int)tier)];

    public static string Name(PilotTier tier) => Names[(int)Of((int)tier)];

    public static PilotTier Of(int step) => (PilotTier)System.Math.Max(0, System.Math.Min(Count - 1, step));

    /// <summary>The tier an ordinary AI pilot turns out to be: the same one every time for the same aircraft id.</summary>
    public static PilotTier Roll(uint id, bool leader, float skill = 1f)
    {
        int roll = (int)(((id * 2654435761u) >> 16) * 100u >> 16);
        int[] odds = leader ? LeaderOdds : WingmanOdds;
        int tier = 0;
        while (tier < Count - 1 && roll >= odds[tier]) roll -= odds[tier++];
        // A mission that makes one side's pilots worse or better moves them a step.
        return Of(tier + (skill < 0.6f ? -1 : skill > 1.4f ? 1 : 0));
    }
}

/// <summary>What is coming at the aircraft and how both are moving.</summary>
internal struct EvadeInput
{
    public WingMissileSeeker Seeker;
    public Vec3 FromMissile;
    /// <summary>To us from whatever has to lose sight of us: the missile itself, or the radar guiding it.</summary>
    public Vec3 FromEye;
    public Vec3 OwnVel, MissileVel;
    /// <summary>Where the pilot would rather go; breaks the tie between two equally good sides.</summary>
    public Vec3 Home;
    /// <summary>A radar has us in its beam right now, going by the warning receiver.</summary>
    public bool Locked;
}

internal struct EvadeOrder
{
    /// <summary>Unit vector to fly along.</summary>
    public Vec3 Dir;
    /// <summary>How much of the turn to make; the rest stays on the old course.</summary>
    public float Weight;
    public float ImpactSeconds;
    public bool Break, Idle, Low, Countermeasures;
    public int Side;
}

/// <summary>
/// When to hold the flare trigger against a heat seeker. Every flare adds to the seeker's confusion for good, so they need
/// not come all at once: a burst while the missile is young and easily fooled, single ones on its way in, all of them at the end.
/// </summary>
internal struct FlarePacer
{
    private const float Burst = 0.6f, Pulse = 0.1f, LastSeconds = 2.5f;

    // Novice first. A novice never lets go of the trigger.
    private static readonly float[] Gaps = { 0f, 0.4f, 0.6f, 0.8f, 0.8f };
    // The share of the load kept for the last seconds before a hit.
    private static readonly float[] Reserves = { 0f, 0f, 0.15f, 0.25f, 0.25f };

    private int threat;
    private float since;

    /// <param name="left">The share of the flares still aboard.</param>
    public bool Open(PilotTier tier, int missile, float impactSeconds, float left, float now)
    {
        if (missile != threat)
        {
            threat = missile;
            since = now;
        }
        float gap = Gaps[(int)tier];
        if (gap <= 0f || impactSeconds < LastSeconds) return true;
        if (left <= Reserves[(int)tier]) return false;
        float held = now - since;
        return held < Burst || (held - Burst) % (gap + Pulse) >= gap;
    }
}

/// <summary>
/// Which way an AI pilot turns to dodge a missile or a gun attack: notch and dive against radar, idle and flares against
/// heat seekers, last-second break; scaled by pilot skill.
/// </summary>
internal static class MissileEvasion
{
    public const float GunRange = 1800f, GunConeCos = 0.966f;
    private const float EarlyWeight = 0.3f, BreakClimb = 1f, JamSeconds = 9f, JamAlignDeg = 30f;
    // A radar seeker that is jammed from its first look inside 5 km never locks on (the game's ARHSeeker).
    private const float JamFirstM = 6000f;
    private const float PullOutM = 40f, PullOutLag = 1f, SteepestDive = 0.77f, MostOffBeam = 0.5f;

    /// <summary>The family of a seeker as the game names it; "Other" is what no countermeasure works on.</summary>
    public static WingMissileSeeker SeekerOf(string type) => type == "IR" ? WingMissileSeeker.Infrared
        : type == "ARH" || type == "SARH" ? WingMissileSeeker.Radar : WingMissileSeeker.Other;

    public static float Impact(Vec3 fromMissile, Vec3 missileVelMinusOwn)
    {
        float range = System.Math.Max(fromMissile.Length, 1f);
        return range / System.Math.Max(Vec3.Dot(fromMissile / range, missileVelMinusOwn), 1f);
    }

    /// <summary>
    /// Heat seekers: across its path at idle, so it sees a cold engine side-on and the flares fall away to one side.
    /// Radar: across the radar's beam and low, where the ground hides us. A last hard pull when it is about to hit, but not
    /// out of the ground clutter as long as a radar missile cannot see us.
    /// </summary>
    public static EvadeOrder Plan(in TierProfile tier, in EvadeInput i, int side)
    {
        float impact = Impact(i.FromMissile, i.MissileVel - i.OwnVel);
        bool radar = i.Seeker == WingMissileSeeker.Radar;
        Vec3 eye = radar ? i.FromEye : i.FromMissile;
        Vec3 heading = i.OwnVel.Horizontal.SqrLength > 1f ? i.OwnVel.Horizontal.Normalized : Vec3.Forward;
        (float x, float z, int kept) = RadarDefenceGeometry.Notch(eye.X, eye.Z, heading.X, heading.Z, i.Home.X, i.Home.Z, true, side);
        var across = new Vec3(x, 0f, z);
        if (radar) across = Square(across, eye, i.OwnVel);

        var order = new EvadeOrder { Dir = across, ImpactSeconds = impact, Side = kept, Low = radar };
        if (impact < tier.BreakSeconds && (!radar || i.Locked))
        {
            order.Break = true;
            order.Low = false;
            order.Dir = (across + Vec3.Up * BreakClimb).Normalized;
            order.Weight = 1f;
        }
        else order.Weight = i.Seeker == WingMissileSeeker.Infrared ? tier.Beam : impact <= tier.NotchSeconds ? 1f : EarlyWeight;

        order.Idle = i.Seeker == WingMissileSeeker.Infrared;
        order.Countermeasures = order.Idle || radar && (!i.Locked && i.FromMissile.Length < JamFirstM ||
            impact < JamSeconds && Vec3.Dot(heading, across) >= (float)System.Math.Cos(JamAlignDeg * Scalar.Deg2Rad));
        return order;
    }

    /// <summary>A radar sees climbing and diving too: turns the course toward or away from it until the closing speed is nil.</summary>
    private static Vec3 Square(Vec3 across, Vec3 fromEye, Vec3 ownVel)
    {
        Vec3 flat = fromEye.Horizontal;
        float far = flat.Length, speed = ownVel.Horizontal.Length;
        if (far < 1f || speed < 1f) return across;
        float off = Scalar.Clamp(-ownVel.Y * fromEye.Y / (speed * far), -MostOffBeam, MostOffBeam);
        return across * (float)System.Math.Sqrt(1f - off * off) + flat * (off / far);
    }

    /// <summary>
    /// How far below its present height an aircraft <paramref name="above"/> its lowest height should aim, <paramref name="ahead"/>
    /// metres on: as steep as it can still pull out of, instead of easing down for half a minute.
    /// </summary>
    public static float DiveDrop(float above, float speed, float pullG, float ahead)
    {
        if (above <= PullOutM) return above;
        // Pulling out of a dive of angle t takes radius * (1 - cos t), after lag * sin t has gone by: the autopilot looks at the
        // ground only twice a second. Solved for t.
        double radius = System.Math.Max(speed * speed, 1f) / (pullG * Scalar.G), lag = speed * PullOutLag;
        double cos = (radius - (above - PullOutM)) / System.Math.Sqrt(radius * radius + lag * lag);
        double dive = System.Math.Acos(System.Math.Max(cos, -1.0)) - System.Math.Atan2(lag, radius);
        return System.Math.Max(PullOutM, ahead * (float)System.Math.Tan(System.Math.Min(dive, SteepestDive)));
    }

    /// <summary>
    /// How far off the nose a helicopter that high may turn. The game's autopilot banks a tenth of the tangent per degree, up to
    /// 63, and lets the height go in the turn.
    /// </summary>
    public static float HeloTurnDeg(float height) => 7f + 38f * Scalar.Clamp01((height - 30f) / 120f);

    /// <summary>An enemy fighter behind us with its nose on us, close enough for guns.</summary>
    public static bool OnOurSix(Vec3 usToThem, Vec3 ourForward, Vec3 theirForward)
    {
        float range = usToThem.Length;
        if (range < 1f || range > GunRange) return false;
        Vec3 dir = usToThem / range;
        return Vec3.Dot(dir, ourForward) < 0f && Vec3.Dot(theirForward, -dir) > GunConeCos;
    }

    /// <summary>Out of the shooter's plane: a hard turn toward the side he is on, climbing or diving as the dice say.</summary>
    public static Vec3 GunBreak(Vec3 usToThem, Vec3 ownVel, float climb)
    {
        Vec3 ahead = ownVel.Horizontal.SqrLength > 1f ? ownVel.Horizontal.Normalized : Vec3.Forward;
        var right = new Vec3(ahead.Z, 0f, -ahead.X);
        return (right * (Vec3.Dot(usToThem, right) >= 0f ? 1f : -1f) + ahead * 0.2f + Vec3.Up * climb).Normalized;
    }
}
