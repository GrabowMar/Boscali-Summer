namespace BoscaliSummer.Modules.Wing.Domain
{
    internal enum PilotFate : byte { Home, Released, Down }

    internal static class PilotFates
    {
        public static PilotFate Of(bool home, bool aircraftDisabled, bool pilotMissing, bool dead, bool ejected) =>
            home ? PilotFate.Home
            : !aircraftDisabled && !pilotMissing && !dead && !ejected ? PilotFate.Released
            : PilotFate.Down;
    }
}
