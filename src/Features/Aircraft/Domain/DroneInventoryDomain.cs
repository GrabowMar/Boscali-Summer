namespace BoscaliSummer.Features.Airframes.Domain;

internal static partial class RemoraArcher
{
    // The visible left and right slots occupy bits 0 and 1. Bits 2 and 3 hold the hidden reserve.
    public const int ExternalRounds = 2;
    public const int Rounds = ExternalRounds + 2;

    public static bool IsInternal(int slot) => slot >= ExternalRounds && slot < Rounds;

    public static int Left(int firedMask) => DroneRounds.Left(firedMask, Rounds);
}

internal static class DroneRounds
{
    public static int Left(int firedMask, int rounds) => rounds - BitCount(firedMask & ((1 << rounds) - 1));

    public static int Next(int firedMask, int rounds)
    {
        for (int i = 0; i < rounds; i++) if ((firedMask & (1 << i)) == 0) return i;
        return -1;
    }

    public static int PylonOf(int round) => round & 1;

    public static bool RailSpent(int firedMask, int pylon, int rounds)
    {
        for (int round = pylon; round < rounds; round += 2) if ((firedMask & (1 << round)) == 0) return false;
        return true;
    }

    public static bool HoldForResult(bool roundInFlight, float sinceRound, float lookSeconds) => roundInFlight && sinceRound < lookSeconds;

    private static int BitCount(int value)
    {
        int n = 0;
        for (; value != 0; value &= value - 1) n++;
        return n;
    }
}
