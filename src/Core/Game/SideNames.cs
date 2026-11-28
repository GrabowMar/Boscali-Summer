namespace BoscaliSummer.Core.Game
{
    internal enum ScenarioSide : byte { Any, Bdf, Pala, Pmc, Pirates }

    internal static class SideNames
    {
        public const string Bdf = "Boscali", Pala = "Primeva", Pmc = "PMC", Pirates = "Pirates";

        public static string Of(ScenarioSide side) =>
            side == ScenarioSide.Bdf ? Bdf : side == ScenarioSide.Pala ? Pala : side == ScenarioSide.Pmc ? Pmc : side == ScenarioSide.Pirates ? Pirates : "";
    }
}
