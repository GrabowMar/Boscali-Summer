using System;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

/// <summary>The sums behind the general's decisions: what an attack is worth, what it takes and when it is over.</summary>
internal static class WarAttackRules
{
    /// <summary>A group this near the start line may be called into an attack.</summary>
    public const float ReachM = 12000f;
    /// <summary>No road is this far from a group that is sent to hold it; longer ways go from town to town.</summary>
    public const float MaxMarchM = 14000f;
    /// <summary>A group with no more than this left to go stands at its start line.</summary>
    public const float InPlaceM = 400f;

    public const float AssembledShare = 0.7f;
    public const float OrderedShare = 0.5f;
    /// <summary>Enough to go with when the time to assemble is up.</summary>
    public const float LateShare = 0.4f;
    public const float OrderedReadiness = 0.25f;
    /// <summary>What a quiet road keeps against the enemy on it, as odds, when it lends groups to an attack.</summary>
    public const float HoldingOdds = 0.6f;
    /// <summary>The odds a force is put together for, as far as groups can be spared.</summary>
    public const float MassOdds = 3f;
    /// <summary>How many times better the odds have to be to go in without the help that is on its way.</summary>
    public const float NoHelpFactor = 1.5f;

    /// <summary>An attack that stays below these odds for this long is broken off.</summary>
    public const float LostOdds = 0.7f;
    public const float LostOddsS = 20f;

    private const float WornShare = 0.45f;
    private const float FitShare = 0.75f;
    private const float ForgetAfterS = 300f;
    private const float ForgetOverS = 240f;

    public static bool IsCombat(WarGroupTemplate template) =>
        template is WarGroupTemplate.Armor or WarGroupTemplate.Mechanized or WarGroupTemplate.AssaultRecon;

    /// <summary>What a group is worth in a fight, on the scale of known enemy strength; a tired one counts for less.</summary>
    public static float Strength(BattleGroup group) =>
        (group.Power > 0f ? group.Power : group.AliveCount * 0.8f) * (0.6f + 0.4f * group.Readiness);

    /// <summary>
    /// The defenders a zone strength stands for, for towns nobody has looked at. The strength of a held zone is
    /// 0.25 + 0.75 * F / (F + 12). Vehicles bring six or seven points of F for each of fighting strength and the
    /// buildings count too, so ten are taken for one.
    /// </summary>
    public static float DefendersOf(Zone zone)
    {
        if (zone.Owner == 0) return 0f;
        float held = Math.Clamp((zone.Strength - 0.25f) / 0.75f, 0f, 0.97f);
        return 1.2f * held / (1f - held);
    }

    /// <summary>Odds to go with; a general who has to wait for them asks for a little less every minute.</summary>
    public static float NeededOdds(WarAggressiveness tempo, float waitedS)
    {
        (float start, float least) = tempo switch
        {
            WarAggressiveness.Careful => (1.8f, 1f),
            WarAggressiveness.Rush => (1.05f, 0.8f),
            _ => (1.35f, 0.9f),
        };
        return MathF.Max(least, start - waitedS / 600f);
    }

    public static float LeastOdds(WarAggressiveness tempo) => NeededOdds(tempo, float.MaxValue);

    public static float NeededReadiness(WarAggressiveness tempo) => tempo switch
    {
        WarAggressiveness.Careful => 0.75f,
        WarAggressiveness.Rush => 0.35f,
        _ => 0.55f,
    };

    /// <summary>What still keeps an attack that may run from crossing its start line; None = it goes.</summary>
    public static WarAttackWait Gate(
        float assembled, float neededShare, float readiness, float neededReadiness, float odds, float neededOdds) =>
        assembled < neededShare ? WarAttackWait.Assembling
        : readiness < neededReadiness ? WarAttackWait.Readiness
        : odds < neededOdds ? WarAttackWait.Odds
        : WarAttackWait.None;

    public static float Chance(float odds) => odds * odds / (1f + odds * odds);

    public static float Nearness(float metres) => 1f / (1f + metres / ReachM);

    /// <summary>What a zone is worth again this long after an attack on it failed: nothing for five minutes, all of it after nine.</summary>
    public static float Memory(float sinceFailureS) => Math.Clamp((sinceFailureS - ForgetAfterS) / ForgetOverS, 0f, 1f);

    /// <summary>Up to 5 % either way, the same for everyone who asks about this side and zone in the same five minutes.</summary>
    public static float Jitter(byte side, int zoneId, float gameTime)
    {
        uint hash = unchecked((uint)(side * 73856093) ^ (uint)(zoneId * 19349663) ^ (uint)((int)(gameTime / 300f) * 83492791));
        hash = unchecked((hash ^ (hash >> 13)) * 0x5bd1e995u);
        return 0.95f + 0.1f * ((hash >> 8) & 0xFFFF) / 65535f;
    }

    public static float AssembleLimitS(float longestM) => Math.Clamp(1.5f * longestM / 10f, 90f, 1500f);

    public static float AttackLimitS(float metres) => Math.Clamp(metres / 7f + 180f, 240f, 2700f);

    /// <summary>One attack for about six fighting groups; <paramref name="allowance"/> is the side's stat, 1 = nothing special.</summary>
    public static int AttacksAtATime(int fightingGroups, float allowance) =>
        Math.Clamp((int)MathF.Round(Math.Max(1, fightingGroups / 6) + allowance - 1f), 1, Math.Clamp(fightingGroups / 4, 1, 3));

    /// <summary>One fighting group in five waits in the rear.</summary>
    public static int ReserveOf(int fightingGroups) => (fightingGroups + 1) / 5;

    /// <summary>Whether a group is worn out, given that it was before: it goes at under half strength and is back at three quarters.</summary>
    public static bool IsWorn(bool worn, int alive, int full) => alive < (worn ? FitShare : WornShare) * full;
}
