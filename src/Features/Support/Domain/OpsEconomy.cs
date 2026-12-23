using System;
using System.Globalization;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Support.Domain;

/// <summary>
/// Pure-C# mirror of Nuclear Option's <c>ObjectiveType</c> ordinals so Support domain logic can price
/// vanilla mission objective OP rewards without referencing game assemblies.
/// </summary>
internal enum OpsObjectiveKind : byte
{
    None = 0,
    DestroyUnits = 1,
    ReachUnits = 2,
    ReachWaypoints = 3,
    WaitSeconds = 4,
    CaptureAirbase = 5,
    DialogueBox = 6,
    CompleteOtherObjective = 7,
    SpotUnit = 8,
    CrashAircraft = 9,
    SuccessfulSortie = 10,
    FactionScore = 11,
}

/// <summary>
/// Single source of truth for the two-resource Support/OPS economy:
/// <list type="bullet">
/// <item><description><b>Money ($M)</b>: paid from <c>Player.Allocation</c> (humans) or <c>FactionHQ.factionFunds</c> (AI) for FOB founding, modules, rebuilds, relocation and reinforcement only. Never scaled by Theater <c>ops_cost</c>.</description></item>
/// <item><description><b>Operation Points (OP)</b>: per-player ledger (and per-side AI ledger) earned passively from Rank + standing FOB buildings and actively from completed contracts/objectives; funds all 13 OPS abilities and satellite reposition burns.</description></item>
/// </list>
/// Pure C# with zero Unity, Mirage, or game-assembly dependencies.
/// </summary>
internal static class OpsEconomy
{
    // ---- Money ($M, matching Player.Allocation / FactionHQ.factionFunds) ----

    /// <summary>Founding a new FOB (Command Post L1), in millions of dollars ($M).</summary>
    public const float FoundCost = 15f;
    /// <summary>Relocating an existing FOB to new ground, in $M.</summary>
    public const float RelocateCost = 5f;
    /// <summary>Reinforcing lost perimeter defenders and repairing damaged field works, in $M.</summary>
    public const float ReinforceCost = 5f;
    /// <summary>A DLV-2 Sokolnik drone launcher driven up to the FOB, in $M.</summary>
    public const float DroneTruckCost = 20f;
    /// <summary>Fraction of a module's build cost paid to rebuild a destroyed truck/module.</summary>
    public const float RebuildFactor = 0.5f;

    public const float CoreCostL1 = FoundCost;
    public const float CoreCostL2 = 25f;
    public const float CoreCostL3 = 40f;

    public const float FortifyCostL1 = 8f;
    public const float FortifyCostL2 = 16f;
    public const float FortifyCostL3 = 28f;

    public const float SecurityCostL1 = 12f;
    public const float SecurityCostL2 = 22f;
    public const float SecurityCostL3 = 36f;

    public const float BranchCostL1 = 10f;
    public const float BranchCostL2 = 20f;
    public const float BranchCostL3 = 35f;

    /// <summary>Minimum faction treasury reserve ($M) AI commanders keep before spending on AI FOB growth.</summary>
    public const float AiTreasuryReserveM = 50f;

    // ---- Operation Points (OP) ----

    /// <summary>Initial OP granted when a player or AI OP ledger is created for a match.</summary>
    public const float StartingOp = 25f;

    /// <summary>Maximum Nuclear Option player rank (ranks run 0..5).</summary>
    public const int MaxRank = 5;

    /// <summary>Lower and upper clamp for combined OP ability cost factors (authority x theater).</summary>
    public const float MinCostFactor = 0.50f;
    public const float MaxCostFactor = 3.0f;

    /// <summary>FOB module build cost in millions of dollars ($M) for a branch line and level (1..3).</summary>
    public static float ModuleCostM(byte branch, byte level)
    {
        if (branch == OpsDoctrine.CoreBranch)
        {
            return level switch
            {
                1 => CoreCostL1,
                2 => CoreCostL2,
                3 => CoreCostL3,
                _ => 0f,
            };
        }
        if (branch == OpsDoctrine.FortifyBranch)
        {
            return level switch
            {
                1 => FortifyCostL1,
                2 => FortifyCostL2,
                3 => FortifyCostL3,
                _ => 0f,
            };
        }
        if (branch == OpsDoctrine.SecurityBranch)
        {
            return level switch
            {
                1 => SecurityCostL1,
                2 => SecurityCostL2,
                3 => SecurityCostL3,
                _ => 0f,
            };
        }
        if (branch >= OpsDoctrine.BranchCount) return 0f;
        return level switch
        {
            1 => BranchCostL1,
            2 => BranchCostL2,
            3 => BranchCostL3,
            _ => 0f,
        };
    }

    /// <summary>FOB module build cost in millions of dollars ($M).</summary>
    public static float ModuleCostM(OpsModule module)
    {
        if (!OpsDoctrine.IsValid((byte)module)) return 0f;
        return OpsDoctrine.Def(module).Cost;
    }

    /// <summary>FOB module rebuild cost in millions of dollars ($M).</summary>
    public static float RebuildCostM(OpsModule module) => ModuleCostM(module) * RebuildFactor;

    /// <summary>Whether an AI side can afford <paramref name="costM"/> while keeping <see cref="AiTreasuryReserveM"/>.</summary>
    public static bool CanAiSpendFunds(float factionFundsM, float costM) =>
        float.IsFinite(factionFundsM) && float.IsFinite(costM) && costM >= 0f && factionFundsM - costM >= AiTreasuryReserveM;

    /// <summary>Maximum OP a ledger can bank, based on standing FOB Core level (0..3).</summary>
    public static float OpCap(byte coreLevel) => coreLevel switch
    {
        0 => 100f,
        1 => 140f,
        2 => 180f,
        _ => 240f,
    };

    /// <summary>Maximum OP a ledger can bank, based on standing FOB Core level (0..3).</summary>
    public static float OpCap(int coreLevel) =>
        coreLevel <= 0 ? 100f : OpCap((byte)Math.Min(coreLevel, 255));

    /// <summary>Passive OP/min earned from player rank (clamped 0..5).</summary>
    public static float RankOpPerMin(int rank) => Math.Clamp(rank, 0, MaxRank) switch
    {
        0 => 2.0f,
        1 => 4.0f,
        2 => 6.5f,
        3 => 9.5f,
        4 => 13.0f,
        _ => 17.0f,
    };

    /// <summary>Passive OP/min granted by one standing FOB module on <paramref name="branch"/> at <paramref name="level"/>.</summary>
    public static float ModuleOpPerMin(byte branch, byte level)
    {
        if (branch == OpsDoctrine.CoreBranch)
        {
            return level switch
            {
                1 => 4.0f,
                2 => 6.0f,
                3 => 10.0f,
                _ => 0f,
            };
        }
        if (branch >= OpsDoctrine.BranchCount) return 0f;
        return level switch
        {
            1 => 1.0f,
            2 => 2.0f,
            3 => 4.5f,
            _ => 0f,
        };
    }

    /// <summary>Passive OP/min granted by one standing FOB module.</summary>
    public static float ModuleOpPerMin(OpsModule module)
    {
        if (!OpsDoctrine.IsValid((byte)module)) return 0f;
        ref readonly OpsModuleDef def = ref OpsDoctrine.Def(module);
        return ModuleOpPerMin(def.Branch, def.Level);
    }

    /// <summary>Cumulative passive OP/min for all standing levels 1..<paramref name="standingLevel"/> of one branch line.</summary>
    public static float LineOpPerMin(byte branch, byte standingLevel)
    {
        int top = Math.Clamp((int)standingLevel, 0, OpsDoctrine.MaxLevel);
        float sum = 0f;
        for (byte lvl = 1; lvl <= top; lvl++)
            sum += ModuleOpPerMin(branch, lvl);
        return sum;
    }

    /// <summary>
    /// Total passive OP/min from all standing modules in <paramref name="state"/>
    /// (Core + Fortify + Security + Fires + Space + Cyber + SOF + Skill).
    /// Damaged or en-route modules are excluded automatically when <paramref name="state"/> tracks standing levels.
    /// </summary>
    public static float FobOpPerMin(in OpsDoctrineState state) =>
        LineOpPerMin(OpsDoctrine.CoreBranch, state.Core)
        + LineOpPerMin(OpsDoctrine.FortifyBranch, state.Fortify)
        + LineOpPerMin(OpsDoctrine.SecurityBranch, state.Security)
        + LineOpPerMin((byte)WarOpsFamily.Fires, state.Fires)
        + LineOpPerMin((byte)WarOpsFamily.Space, state.Space)
        + LineOpPerMin((byte)WarOpsFamily.Cyber, state.Cyber)
        + LineOpPerMin((byte)WarOpsFamily.Sof, state.Sof)
        + LineOpPerMin(OpsDoctrine.SkillBranch, state.Skill);

    /// <summary>
    /// Total passive OP/min summed directly over an exact list of standing modules (deduplicated by module id).
    /// Useful when evaluating partial/non-contiguous standing module sets.
    /// </summary>
    public static float FobOpPerMin(ReadOnlySpan<OpsModule> standingModules)
    {
        uint seen = 0u;
        float sum = 0f;
        for (int i = 0; i < standingModules.Length; i++)
        {
            byte raw = (byte)standingModules[i];
            if (!OpsDoctrine.IsValid(raw)) continue;
            uint bit = 1u << raw;
            if ((seen & bit) != 0u) continue;
            seen |= bit;
            sum += ModuleOpPerMin(standingModules[i]);
        }
        return sum;
    }

    /// <summary>Total passive OP/min combining player rank and standing FOB buildings.</summary>
    public static float TotalOpPerMin(int rank, float fobPerMin) =>
        RankOpPerMin(rank) + (float.IsFinite(fobPerMin) && fobPerMin > 0f ? fobPerMin : 0f);

    /// <summary>Advances an OP balance by <paramref name="dtSeconds"/> at <paramref name="perMin"/>, up to the cap (see <see cref="GrantOp"/>).</summary>
    public static float AdvanceOp(float current, float cap, float perMin, float dtSeconds) =>
        GrantOp(current, cap, perMin > 0f && dtSeconds > 0f ? perMin * (dtSeconds / 60f) : 0f, out _);

    /// <summary>
    /// Adds OP up to the cap and reports the actual <paramref name="granted"/> delta. A cap that fell below the balance, as when
    /// the command centre is lost, stops the income and leaves what is in the bank.
    /// </summary>
    public static float GrantOp(float current, float cap, float amount, out float granted)
    {
        float cur = float.IsFinite(current) ? MathF.Max(0f, current) : 0f;
        float room = float.IsFinite(cap) ? MathF.Max(0f, cap - cur) : 0f;
        granted = float.IsFinite(amount) ? Math.Clamp(amount, 0f, room) : 0f;
        return cur + granted;
    }

    /// <summary>Baseline rank used for a faction's AI OP ledger, pacing the match's highest human rank within 1..4.</summary>
    public static int AiRankForMatch(int maxHumanRank) => Math.Clamp(maxHumanRank, 1, 4);

    // ---- Mission OP Rewards ----

    /// <summary>Primary OP award to the player who completes a Theater contract.</summary>
    public static float ContractOpReward(WarContractKind kind) => kind switch
    {
        WarContractKind.ConvoyEscort => 15f,
        WarContractKind.Sead => 20f,
        WarContractKind.ConvoyInterdict => 20f,
        WarContractKind.Cas => 20f,
        WarContractKind.HuntOps => 25f,
        WarContractKind.InterceptAsatSof => 25f,
        WarContractKind.SiegeSupport => 25f,
        WarContractKind.VipStrike => 35f,
        WarContractKind.StrikeHq => 35f,
        _ => 20f,
    };

    public const float MaxKillOp = 25f, OpsCoverBonus = 1.5f;

    /// <summary>
    /// OP a pilot earns for a kill: twice the score the game gives for it (share × √value in $M), and half as much again
    /// when the target sat inside one of the side's running OPS missions.
    /// </summary>
    public static float KillOpReward(float unitValueM, float share, bool underOps)
    {
        if (!float.IsFinite(unitValueM) || !float.IsFinite(share) || unitValueM <= 0f || share <= 0f) return 0f;
        return MathF.Min(MaxKillOp, 2f * MathF.Sqrt(unitValueM)) * MathF.Min(1f, share) * (underOps ? OpsCoverBonus : 1f);
    }

    /// <summary>Assist OP award for teammates on the same side when a contract completes (30%, min 5 OP).</summary>
    public static float ContractAssistReward(float primaryReward)
    {
        float p = float.IsFinite(primaryReward) && primaryReward > 0f ? primaryReward : 0f;
        return MathF.Max(5f, MathF.Round(p * 0.30f));
    }

    /// <summary>Fallback side-wide OP award when a contract completes with no single attributed human pilot (50%, min 10 OP).</summary>
    public static float ContractSideFallbackReward(float primaryReward)
    {
        float p = float.IsFinite(primaryReward) && primaryReward > 0f ? primaryReward : 0f;
        return MathF.Max(10f, MathF.Round(p * 0.50f));
    }

    /// <summary>OP award for completing a vanilla mission objective by <c>ObjectiveType</c> integer ordinal (0..11).</summary>
    public static float ObjectiveOpReward(int objectiveTypeKind) => (OpsObjectiveKind)objectiveTypeKind switch
    {
        OpsObjectiveKind.CaptureAirbase => 25f,
        OpsObjectiveKind.DestroyUnits => 20f,
        OpsObjectiveKind.FactionScore => 20f,
        OpsObjectiveKind.SuccessfulSortie => 15f,
        OpsObjectiveKind.ReachUnits => 15f,
        OpsObjectiveKind.ReachWaypoints => 15f,
        OpsObjectiveKind.SpotUnit => 15f,
        _ => 0f,
    };

    /// <summary>OP award for completing a vanilla mission objective.</summary>
    public static float ObjectiveOpReward(OpsObjectiveKind kind) => ObjectiveOpReward((int)kind);

    /// <summary>OP award for completing a vanilla mission objective by <c>ObjectiveType</c> enum name.</summary>
    public static float ObjectiveOpReward(string objectiveTypeName) => objectiveTypeName switch
    {
        "CaptureAirbase" => 25f,
        "DestroyUnits" or "FactionScore" => 20f,
        "SuccessfulSortie" or "ReachUnits" or "ReachWaypoints" or "SpotUnit" => 15f,
        _ => 0f,
    };

    // ---- Streamlined OP Ability Cost Formula ----

    /// <summary>
    /// Computes the integer-rounded effective OP cost for an OPS ability or satellite burn,
    /// clamping <paramref name="factor"/> into [<see cref="MinCostFactor"/>, <see cref="MaxCostFactor"/>].
    /// </summary>
    public static float EffectiveOpCost(float baseCost, float factor)
    {
        if (!float.IsFinite(baseCost) || baseCost <= 0f) return 1f;
        float clamped = float.IsFinite(factor) && factor > 0f
            ? Math.Clamp(factor, MinCostFactor, MaxCostFactor)
            : 1f;
        return MathF.Max(1f, MathF.Round(baseCost * clamped));
    }

    /// <summary>
    /// Computes the integer-rounded effective OP cost combining player authorization mastery
    /// and Theater doctrine/event cost factors before clamping into [<see cref="MinCostFactor"/>, <see cref="MaxCostFactor"/>].
    /// </summary>
    public static float EffectiveOpCost(float baseCost, float authCostFactor, float theaterCostFactor)
    {
        float auth = float.IsFinite(authCostFactor) && authCostFactor > 0f ? authCostFactor : 1f;
        float theater = float.IsFinite(theaterCostFactor) && theaterCostFactor > 0f ? theaterCostFactor : 1f;
        return EffectiveOpCost(baseCost, auth * theater);
    }

    // ---- Formatting (Invariant Culture) ----

    /// <summary>Formats a Nuclear Option money value in millions (e.g. 9994.3 -> "$9.99B", 15 -> "$15M", 7.5 -> "$7.5M", 0.5 -> "$500k", 0 -> "$0").</summary>
    public static string FormatMoney(float millions)
    {
        if (!float.IsFinite(millions) || millions <= 0f) return "$0";
        if (millions < 1f)
        {
            int k = (int)MathF.Round(millions * 1000f);
            if (k <= 0) return "$0";
            if (k >= 1000) return "$1M";
            return "$" + k.ToString(CultureInfo.InvariantCulture) + "k";
        }
        float rounded = MathF.Round(millions * 10f) / 10f;
        if (rounded >= 1000f) return "$" + (millions / 1000f).ToString("0.##", CultureInfo.InvariantCulture) + "B";
        return "$" + rounded.ToString("0.#", CultureInfo.InvariantCulture) + "M";
    }

    /// <summary>Formats an Operation Points quantity as an integer-rounded label (e.g. "20 OP").</summary>
    public static string FormatOp(float op)
    {
        int n = float.IsFinite(op) ? (int)MathF.Round(MathF.Max(0f, op)) : 0;
        return n.ToString(CultureInfo.InvariantCulture) + " OP";
    }

    /// <summary>Compact OP label alias (e.g. "20 OP").</summary>
    public static string FormatOpShort(float op) => FormatOp(op);

    /// <summary>Formats an OP income rate per minute (e.g. "+15.5/m", "+15/m").</summary>
    public static string FormatOpRate(float perMin)
    {
        if (!float.IsFinite(perMin)) return "+0/m";
        float rounded = MathF.Round(perMin * 10f) / 10f;
        if (MathF.Abs(rounded) < 0.05f) rounded = 0f;
        string sign = rounded >= 0f ? "+" : string.Empty;
        return sign + rounded.ToString("0.#", CultureInfo.InvariantCulture) + "/m";
    }
}
