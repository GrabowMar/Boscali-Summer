namespace BoscaliSummer.Features.CombatAdjust.Domain
{
    internal enum Reporter { Networked, Missile, Eyes }

    internal static class LinkRules
    {
        public static bool Shares(Reporter reporter, float distanceM, float closeRangeM, float chance, float roll01) =>
            reporter == Reporter.Networked ||
            (reporter == Reporter.Eyes && (distanceM < closeRangeM || roll01 < chance));
    }
}
