using System;

namespace BoscaliSummer.Features.Mission.Domain;

internal enum ChristmasStage : byte { Off, Sleigh, Chase, Caught, Workshop, Defense }

// Workers chew at the mech's legs, bombers burst, throwers lob ornaments from range, brutes swing hammers.
internal enum ElfKind : byte { Worker, Bomber, Thrower, Brute }

// The Christmas anomaly: the sleigh, the thing that climbs out of its wreck, and the endless elf rounds at the North Pole.
internal static class ChristmasRules
{
    public const string Title = "SANTA";
    public const string MechKey = "BS_TW7Volot";

    // The North Pole pocket uses the Hell warp's far corner at this radius.
    public const float PocketRadius = 1500f;
    public const float SleighOrbit = 1800f, SleighSpeed = 95f, SleighFloor = 300f;
    // m/s^2 the rail may turn the sleigh's velocity by: its orbit needs 5, a pilot dies above 20 g (196).
    public const float SleighMaxAccel = 40f;
    // The sleigh flies on rails, so it never stalls or crashes like a shot-up aircraft: it goes down at this hull instead.
    public const float SleighDownHull = 0.6f;
    public const float ChaseStartDistance = 3500f, ChaseRampSeconds = 75f, CatchRadius = 45f;
    // From here the face keeps pace with the pilot, drifts round ahead of the nose (degrees per second) and closes by a share
    // of the range left each second, so it slows as it nears; at StopDistance it fills the canopy and stops.
    public const float LoomDistance = 600f, LoomTurn = 12f, LoomShare = 0.12f, StopDistance = 24f;
    // Caught: the face leans in the last few metres while everything goes dark, then the North Pole.
    public const float TakenSeconds = 5.5f, BlackoutSeconds = 2.5f;

    public const float MechIntegrity = 100f, MechReach = 3.6f, StompSpeed = 1.5f;
    public const float ElfCatch = 1.1f; // an elf this close to the pilot on foot has caught them
    public const float FirstBreakSeconds = 8f, BreakSeconds = 12f;
    public const int MaxAlive = 48;
    public const float BomberBlast = 14f;
    // Clearing this round contains the anomaly; the best round is kept as well.
    public const int ContainRound = 5;

    // From about half the pilot's speed to 1.4 times it over the ramp, never under 50 m/s: the chase always ends in a catch.
    public static float SantaSpeed(float elapsed, float targetSpeed)
    {
        float t = Clamp01(elapsed / ChaseRampSeconds);
        return Math.Max(50f, Math.Max(targetSpeed, 90f) * (0.55f + 0.85f * t));
    }

    // The looming face's range after dt seconds.
    public static float Loom(float range, float dt) => Math.Max(StopDistance, range * (float)Math.Exp(-LoomShare * dt));

    // Share of the sleigh's part strength left since it spawned (1 until the spawn strength is known).
    public static float Hull(float strength, float strengthAtSpawn) => strengthAtSpawn > 0f ? Clamp01(strength / strengthAtSpawn) : 1f;

    public static bool SleighDown(float hull) => hull <= SleighDownHull;

    public static int ElvesInRound(int round) => round < 1 ? 0 : Math.Min(6 + 4 * (round - 1) + round * round / 4, 240);

    // Any hit takes one off; splash from the 30 mm HE rounds counts, so crowds go down together.
    public static int ElfHits(int round) => 1 + Math.Max(0, round - 1) / 3;

    public static float ElfSpeed(int round) => Math.Min(3.4f + 0.25f * round, 7.5f);

    // Integrity per second each elf takes off the mech while it is at the mech's legs.
    public static float ElfBite(int round) => 1.5f + 0.2f * round;

    public static int BombersInRound(int round) => round < 4 ? 0 : Math.Min((round - 2) / 2, ElvesInRound(round) / 4);

    // Throwers stop at ThrowRange and lob an ornament every ThrowSeconds; one landing within OrnamentRadius of the mech hurts.
    public const float ThrowRange = 32f, ThrowSeconds = 3.5f, OrnamentFlight = 1.3f, OrnamentRadius = 4f, OrnamentHit = 4f;
    public static int ThrowersInRound(int round) => round < 2 ? 0 : Math.Min(round, ElvesInRound(round) / 5);

    // Brutes are big, slow and can't be stomped; each hammer blow at the mech's legs takes BruteBlow.
    public const float BruteScale = 1.9f, BruteBlow = 6f, BruteSpeedShare = 0.65f;
    public static int BrutesInRound(int round) => round < 3 ? 0 : Math.Min(1 + (round - 3) / 2, 8);
    public static int BruteHits(int round) => 10 + 2 * Math.Max(1, round);

    // A shot bomber still bursts: the mech takes this share of the blast when it was within BomberShotRadius.
    public const float BomberShotShare = 0.5f, BomberShotRadius = 8f, BomberChainRadius = 6f;

    // Santa himself climbs out of the snow every ContainRound rounds. His health counts weighted hits (HitWeight) and scales
    // with what the mech's gun carries, so a full load always kills him with rounds to spare for the elves.
    public const float GiantScale = 3.75f, GiantSpeed = 4.5f, GiantReach = 7.5f, GiantSwipe = 18f, GiantRest = 1.2f;
    public static bool GiantInRound(int round) => round > 0 && round % ContainRound == 0;
    public static int GiantHits(int round, int gunRounds)
    {
        float load = gunRounds > 0 ? Math.Min(Math.Max(gunRounds * 0.4f, 120f), 500f) : 200f;
        int appearance = Math.Max(1, round / ContainRound);
        return (int)Math.Round(load * (1f + 0.35f * (appearance - 1)));
    }

    // How much one TakeDamage call counts against the giant: a round that strikes counts 1, a bullet's own HE splash a
    // quarter, a missile up to 10 (the game's blast damage reaches ~25000 at the centre, a bullet's pierce tens).
    public static float HitWeight(float pierce, float blast, float amountAffected)
    {
        if (pierce > 0.01f) return 1f;
        float net = blast * Clamp01(amountAffected);
        if (net <= 0.01f) return 0f;
        return net < 2000f ? 0.25f : 1f + 9f * Clamp01((net - 2000f) / 13000f);
    }

    public static bool Contained(int roundsCleared) => roundsCleared >= ContainRound;

    private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
}
