using System;

namespace BoscaliSummer.Features.Airframes.Domain;

internal static partial class RemoraArcher
{
    // The visible left and right slots occupy bits 0 and 1. Bits 2 and 3 hold the hidden reserve.
    public const int ExternalRounds = 2;
    public const int Rounds = ExternalRounds + 2;

    public static bool IsInternal(int slot) => slot >= ExternalRounds && slot < Rounds;

    public static int Left(int firedMask) => DroneRounds.Left(firedMask, Rounds);
}

/// <summary>
/// Counts a drone's missiles from the bit mask of fired rounds: rounds left, next round, empty rail, and the conversion
/// when the player flies the drone as a real aircraft.
/// </summary>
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

    // A drone flying as an airframe carries its rounds in the airframe's bays: as many as fit, or a share of them
    // when the bays hold fewer than the drone (the Manta's 8 in 6). Rounded up, so a last round still flies.
    public static int ToAirframe(int left, int rounds, int bays) =>
        bays <= 0 || rounds <= 0 ? 0 : bays >= rounds ? Math.Min(left, bays) : (left * bays + rounds - 1) / rounds;

    // Back to the drone's own count, never more than it had when the airframe took over.
    public static int FromAirframe(int baysLeft, int rounds, int bays, int leftAtSwap) =>
        bays <= 0 || rounds <= 0 ? leftAtSwap
            : Math.Min(leftAtSwap, bays >= rounds ? baysLeft : (baysLeft * rounds + bays - 1) / bays);

    private static int BitCount(int value)
    {
        int n = 0;
        for (; value != 0; value &= value - 1) n++;
        return n;
    }
}
