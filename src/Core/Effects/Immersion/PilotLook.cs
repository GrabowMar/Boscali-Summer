using System;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Core.Effects.Immersion;

// Which suit a pilot wears. Meridian's four people share one suit and differ in its paint. Decided from what every PC already
// knows about the aircraft, so joined players see the same without a message.
internal static class PilotLook
{
    internal const int Bdf = 0, Pala = 1, Ronin = 2, Widow = 3, Pickle = 4, Second = 5, Count = 6;

    internal static int Of(string faction, int seat, string unit, bool player, uint id)
    {
        if (faction == SideNames.Pala) return Pala;
        if (faction != SideNames.Pmc) return Bdf;
        if (seat > 0) return Second;
        if (player) return Ronin;
        if (unit != null && unit.StartsWith("widow", StringComparison.OrdinalIgnoreCase)) return Widow;
        if (unit != null && unit.StartsWith("pickle", StringComparison.OrdinalIgnoreCase)) return Pickle;
        return id % 2 == 0 ? Widow : Pickle;
    }

    internal static string Mesh(int look) => look == Bdf ? "" : look == Pala ? "-pala" : "-meridian";
    internal static string Maps(int look) => look == Bdf ? "" : look == Pala ? "_pala" : "_meridian";
    internal static string Paint(int look) => Maps(look) + (look == Widow ? "_widow" : look == Pickle ? "_pickle" : look == Second ? "_second" : "");
}
