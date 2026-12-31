using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Core.Effects.Immersion;

// The player's own pick in the settings; the numbers after Auto follow PilotLook.
internal enum PilotModel { Auto, Bdf, Pala, Meridian }

// Which pilot sits there: one model per side. Every PC knows the side, so joined players see the same without a message.
// Only the player's own pick (Pick) stays on his own PC.
internal static class PilotLook
{
    internal const int Bdf = 0, Pala = 1, Meridian = 2, Count = 3;

    internal static int Of(string faction) => faction == SideNames.Pala ? Pala : faction == SideNames.Pmc ? Meridian : Bdf;

    internal static int Pick(PilotModel model, int look) => model == PilotModel.Auto ? look : (int)model - 1;

    private static readonly string[] Names = { "", "pala", "meridian" };
    internal static string Mesh(int look) => look == Bdf ? "" : "-" + Names[look];
    internal static string Maps(int look) => look == Bdf ? "" : "_" + Names[look];
}
