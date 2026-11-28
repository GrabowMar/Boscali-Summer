using System;
using System.Text;

namespace BoscaliSummer.Features.HighCommand.Domain
{
    [Flags]
    internal enum CommandTrait
    {
        None = 0,
        Logistician = 1 << 0,
        Beloved = 1 << 1,
        Zealot = 1 << 2,
        Veteran = 1 << 3,
        Recluse = 1 << 4,
    }

    internal static class CommandTraits
    {
        public const int All = (1 << 5) - 1;
        public const int MinimumBonusBudget = 96;

        public const int MaximumStrikeLine = 64;

        public static bool Has(CommandTrait mask, CommandTrait trait) => (mask & trait) == trait;

        public static float WeightMultiplier(CommandTrait mask)
        {
            float value = 1f;
            if (Has(mask, CommandTrait.Beloved)) value += 0.25f;
            if (Has(mask, CommandTrait.Zealot)) value += 0.15f;
            return value;
        }

        public static float StipendMultiplier(CommandTrait mask) =>
            Has(mask, CommandTrait.Logistician) ? 1.15f : 1f;

        public static float BountyMultiplier(CommandTrait mask) =>
            Has(mask, CommandTrait.Veteran) ? 1.2f : 1f;

        public static float IntelRadiusMultiplier(CommandTrait mask) =>
            Has(mask, CommandTrait.Recluse) ? 0.7f : 1f;

        public static float DisruptionBonus(CommandTrait mask) =>
            Has(mask, CommandTrait.Beloved) ? 30f : 0f;

        public static string Label(CommandTrait trait)
        {
            switch (trait)
            {
                case CommandTrait.Logistician: return "LOGISTICS MIND";
                case CommandTrait.Beloved: return "BELOVED LEADER";
                case CommandTrait.Zealot: return "ZEALOT";
                case CommandTrait.Veteran: return "FIELD VETERAN";
                case CommandTrait.Recluse: return "RECLUSE";
                default: return "UNKNOWN";
            }
        }

        public static string Effect(CommandTrait trait)
        {
            switch (trait)
            {
                case CommandTrait.Logistician: return "+15% STIPEND";
                case CommandTrait.Beloved: return "+25% SHARE, COSTLIER LOSS";
                case CommandTrait.Zealot: return "+15% SHARE";
                case CommandTrait.Veteran: return "+20% KILL VALUE";
                case CommandTrait.Recluse: return "-30% PATROL SIGHT";
                default: return "";
            }
        }

        public static string BonusLine(CommandTrait mask)
        {
            var builder = new StringBuilder(MinimumBonusBudget);
            for (int bit = 0; bit < 5 && builder.Length < MinimumBonusBudget; bit++)
            {
                var trait = (CommandTrait)(1 << bit);
                if (!Has(mask, trait)) continue;
                if (builder.Length > 0) builder.Append(" · ");
                builder.Append(Label(trait)).Append(' ').Append(Effect(trait));
            }
            return builder.Length == 0 ? "NO STAFF BONUS" : builder.ToString();
        }

        public static string StrikeEffect(CommandTrait trait)
        {
            switch (trait)
            {
                case CommandTrait.Logistician: return "THEIR STIPEND +15%";
                case CommandTrait.Beloved: return "LOSS HURTS THEM 30 S LONGER";
                case CommandTrait.Zealot: return "+15% OF THEIR STAFF";
                case CommandTrait.Veteran: return "BOUNTY +20% TO YOU";
                case CommandTrait.Recluse: return "HARD TO SPOT (1.8 KM)";
                default: return "";
            }
        }

        public static string StrikeLine(CommandTrait mask)
        {
            var builder = new StringBuilder(MaximumStrikeLine);
            for (int bit = 0; bit < 5; bit++)
            {
                var trait = (CommandTrait)(1 << bit);
                if (!Has(mask, trait)) continue;
                string effect = StrikeEffect(trait);
                int separator = builder.Length > 0 ? 3 : 0;
                if (builder.Length + separator + effect.Length > MaximumStrikeLine) break;
                if (separator > 0) builder.Append(" · ");
                builder.Append(effect);
            }
            return builder.Length == 0 ? "NO STAFF BONUS" : builder.ToString();
        }
    }
}
