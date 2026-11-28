namespace BoscaliSummer.Features.HighCommand.Domain
{
    internal static class CommandTier
    {
        public const int Theater = 0;
        public const int Component = 1;
        public const int Base = 2;

        public const int SlotCount = 6;

        public const int MaximumSlots = 8;

        public static int Weight(int tier) => tier == Theater ? 3 : tier == Component ? 2 : 1;

        public static string Rank(int tier) =>
            tier == Theater ? "GEN" : tier == Component ? "MAJ GEN" : "COL";
    }
}
