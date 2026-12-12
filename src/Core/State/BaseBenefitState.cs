using System;

namespace BoscaliSummer.Core.State;

/// <summary>
/// The wing pilot perks an OPS base can grant, in the order of the Wing feature's <c>PilotPerk</c> enum (a test keeps
/// the two in step), so a set of perks travels between features as one bit mask.
/// </summary>
internal enum BasePerk : byte
{
    Toughness, Commando, NotchExpert, FastLearner, QuickDraw, Standoff,
    Countermeasures, Ghost, Talented,
    Snapshot, HeadOnJoust, EnergyFighter, ApexHunter, SalvoSpecialist, TargetMaster,
    WingmanInstinct, TerrainHugger, BreakTurn, EarlyWarning,
}

/// <summary>
/// What players' OPS bases give the rest of the mod. Support computes it on the host from the buildings that stand;
/// Wing reads it where it already asks whether a pilot has a perk.
/// </summary>
internal static class BaseBenefitState
{
    public static Func<ulong, uint> PerkMaskProvider;

    /// <summary>Bumped whenever a published mask may have changed, so readers can refresh what they cached.</summary>
    public static int Revision { get; private set; }

    /// <summary>Whether any owner's base grants a perk right now: hot paths skip their lookups while it is false.</summary>
    public static bool AnyPerks { get; private set; }

    public static bool Available => PerkMaskProvider != null;

    public static uint Bit(BasePerk perk) => 1u << (int)perk;

    /// <summary>The perks the owner's base grants to their aircraft and their wing; 0 when none or unknown.</summary>
    public static uint PerkMask(ulong owner) =>
        PerkMaskProvider != null && owner != 0UL ? PerkMaskProvider(owner) : 0u;

    public static bool Has(ulong owner, BasePerk perk) => (PerkMask(owner) & Bit(perk)) != 0u;

    public static void Changed(bool anyPerks)
    {
        AnyPerks = anyPerks;
        Revision++;
    }

    public static void ResetForScene() => Changed(false);

    public static void ClearBindings()
    {
        PerkMaskProvider = null;
        Changed(false);
    }
}
