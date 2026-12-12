using System.Text;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Support.Domain;

/// <summary>
/// The wing pilot perks each SKILL-line building grants while it stands, to its owner's own aircraft and to the
/// owner's wing. A pure table: Support publishes the owner's mask through <see cref="BaseBenefitState"/>, and Wing
/// applies it where it already asks whether a pilot has a perk.
/// </summary>
internal static class OpsSkillPerks
{
    private static readonly uint[] ByLevel =
    {
        Bits(BasePerk.Toughness, BasePerk.Commando),
        Bits(BasePerk.FastLearner, BasePerk.WingmanInstinct, BasePerk.QuickDraw),
        Bits(BasePerk.Countermeasures, BasePerk.Ghost, BasePerk.EarlyWarning, BasePerk.BreakTurn),
    };

    /// <summary>The perks the module grants; 0 for anything that is not a skill module.</summary>
    public static uint Grants(OpsModule module)
    {
        ref readonly OpsModuleDef d = ref OpsDoctrine.Def(module);
        return d.IsSkill && d.Level >= 1 && d.Level <= ByLevel.Length ? ByLevel[d.Level - 1] : 0u;
    }

    /// <summary>Everything the skill line grants once its first <paramref name="standingLevel"/> buildings stand.</summary>
    public static uint GrantedAtLevel(int standingLevel)
    {
        uint mask = 0u;
        for (int level = 0; level < standingLevel && level < ByLevel.Length; level++) mask |= ByLevel[level];
        return mask;
    }

    public static bool Has(uint mask, BasePerk perk) => (mask & BaseBenefitState.Bit(perk)) != 0u;

    /// <summary>The perks as one line: "TOUGHNESS · COMMANDO".</summary>
    public static string Describe(uint mask)
    {
        var text = new StringBuilder(64);
        for (int i = 0; i < 32; i++)
        {
            if ((mask & (1u << i)) == 0u) continue;
            if (text.Length > 0) text.Append(" · ");
            text.Append(Name((BasePerk)i));
        }
        return text.ToString();
    }

    public static string Name(BasePerk perk) => perk switch
    {
        BasePerk.Toughness => "TOUGHNESS",
        BasePerk.Commando => "COMMANDO",
        BasePerk.NotchExpert => "NOTCH EXPERT",
        BasePerk.FastLearner => "FAST LEARNER",
        BasePerk.QuickDraw => "QUICK DRAW",
        BasePerk.Standoff => "STANDOFF",
        BasePerk.Countermeasures => "COUNTERMEASURES",
        BasePerk.Ghost => "GHOST",
        BasePerk.Talented => "TALENTED",
        BasePerk.Snapshot => "SNAPSHOT",
        BasePerk.HeadOnJoust => "HEAD-ON JOUST",
        BasePerk.EnergyFighter => "ENERGY FIGHTER",
        BasePerk.ApexHunter => "APEX HUNTER",
        BasePerk.SalvoSpecialist => "SALVO SPECIALIST",
        BasePerk.TargetMaster => "TARGET MASTER",
        BasePerk.WingmanInstinct => "WINGMAN INSTINCT",
        BasePerk.TerrainHugger => "TERRAIN HUGGER",
        BasePerk.BreakTurn => "BREAK TURN",
        BasePerk.EarlyWarning => "EARLY WARNING",
        _ => "UNKNOWN",
    };

    private static uint Bits(params BasePerk[] perks)
    {
        uint mask = 0u;
        for (int i = 0; i < perks.Length; i++) mask |= BaseBenefitState.Bit(perks[i]);
        return mask;
    }
}
