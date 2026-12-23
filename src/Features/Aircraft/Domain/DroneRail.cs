using System;

namespace BoscaliSummer.Features.Airframes.Domain;

internal enum RailLoad : byte { Hammerhead, Remora, Manta, Saker }

// The DLV-2 Sokolnik's launch, as pure numbers: every peer plays the same launch from its start time alone. The constants
// are those of nomodkit mods/boscalisummer/vehicles/dlv2/tools/blueprints.py. Times are seconds from the order.
internal static class DroneRail
{
    public const float Lamp = 0.9f, Lamps = 2.1f;                                  // blackout, then the red lamps wake toward the mouth
    public const float Raise = 1.8f, Raised = 5.2f;                                // the box rises
    public const float Locks = 5.6f, Crack = 5.9f, Swing = 6.6f, Sealed = 8.0f;    // locks blow, a blade of light, the doors swing
    public const float Fire = 8.9f;                                                // one held beat under green lamps
    public const float Close = Fire + 4f, Closed = Close + 1.6f, Lowered = Closed + 4f;
    public const float ElevationDeg = 20f, CrackDeg = 5f, SealDeg = 112f;
    public const float RailAccel = 53f, BoostS = 2.2f, EndSpeed = 130f;            // m/s² on the rails, booster burn, speed at hand-over
    public const float Mouth = 2.95f;                                              // the seal, forward of the truck's middle
    public const float ReloadS = 120f;

    public const int LoadCount = 4;

    public static int Rounds(RailLoad load) => load == RailLoad.Remora ? 4 : load == RailLoad.Saker ? 2 : 1;

    // From the drone's origin back to its tail.
    public static float Tail(RailLoad load) => load switch
    {
        RailLoad.Hammerhead => 4.52f,
        RailLoad.Remora => 2.22f,
        RailLoad.Manta => 4.10f,
        _ => 1.77f,
    };

    // The pilot's eye in the box: up and forward of the drone's origin, over its back with the nose in view.
    public static (float Up, float Ahead) Eye(RailLoad load) => load switch
    {
        RailLoad.Hammerhead => (0.80f, 0.90f),
        RailLoad.Remora => (0.42f, 0.50f),
        RailLoad.Manta => (0.86f, 2.90f),
        _ => (0.72f, 0.40f),
    };

    public static string Name(RailLoad load) => load switch
    {
        RailLoad.Hammerhead => "HAMMERHEAD",
        RailLoad.Remora => "REMORA",
        RailLoad.Manta => "MANTA",
        _ => "SAKER",
    };

    // Degrees the box stands up.
    public static float Elevation(float t) =>
        ElevationDeg * (t < Closed ? Ease(t, Raise, Raised) : 1f - Ease(t, Closed, Lowered));

    // Degrees each door has swung out.
    public static float Seal(float t)
    {
        if (t >= Close) return SealDeg * (1f - Ease(t, Close, Closed));
        return t < Swing ? CrackDeg * Ease(t, Locks, Crack) : CrackDeg + (SealDeg - CrackDeg) * Ease(t, Swing, Sealed);
    }

    // Lamp row 0..rows-1 from the back wall to the mouth is lit.
    public static bool Lit(float t, int row, int rows) => t >= Lamp + (Lamps - Lamp) * row / rows && t < Lowered;

    public static bool Green(float t) => t >= Sealed && t < Close;

    // The daylight let into the box, 0..1.
    public static float Daylight(float t) => t >= Fire ? 1f : 0.06f * Ease(t, Locks, Crack) + 0.94f * Ease(t, Swing, Sealed);

    // Rail run of a slot: its tail to the mouth. slotForward is the drone's origin forward of the truck's middle.
    public static float Run(RailLoad load, float slotForward) => Math.Max(0.5f, Mouth - (slotForward - Tail(load)));

    public static float RailTime(float run) => (float)Math.Sqrt(2.0 * run / RailAccel);

    // When the pilot takes over: the end of the boost.
    public static float HandOver(float run) => Fire + RailTime(run) + BoostS;

    // Metres along the launch line and the speed there: hard on the rails, then the booster up to EndSpeed, then level.
    public static (float Distance, float Speed) Flight(float t, float run)
    {
        float s = t - Fire;
        if (s <= 0f) return (0f, 0f);
        float rail = RailTime(run), exit = RailAccel * rail;
        if (s < rail) return (0.5f * RailAccel * s * s, RailAccel * s);
        float free = s - rail, burn = Math.Min(free, BoostS), gain = (EndSpeed - exit) / BoostS;
        return (run + exit * burn + 0.5f * gain * burn * burn + EndSpeed * (free - burn), exit + gain * burn);
    }

    // How far the wings have opened, 0 folded .. 1 spread: they start once the tail is clear.
    public static float Unfold(float t, float run) => Ease(t, Fire + RailTime(run) + 0.15f, Fire + RailTime(run) + 1.2f);

    public static float Ease(float t, float from, float to)
    {
        float x = Math.Clamp((t - from) / (to - from), 0f, 1f);
        return x * x * (3f - 2f * x);
    }
}

// What one truck has in its box. The host owns it; peers only show it.
internal struct RailMagazine
{
    public RailLoad Load;
    public int Left;
    public float ReadyAt;    // seconds of level time the reload ends; 0 = nothing pending

    public static RailMagazine Full(RailLoad load) => new RailMagazine { Load = load, Left = DroneRail.Rounds(load) };

    public bool Reloading(float now) => ReadyAt > now;

    // Swapping a full box is quick; a box that has fired is out for the whole reload.
    public bool Swap(RailLoad load, float now)
    {
        if (Reloading(now)) return false;
        bool full = Left == DroneRail.Rounds(Load);
        Load = load;
        Left = DroneRail.Rounds(load);
        ReadyAt = full ? 0f : now + DroneRail.ReloadS;
        return true;
    }

    // Takes the next drone; gives its slot, or -1.
    public int Take(float now)
    {
        if (Reloading(now) || Left <= 0) return -1;
        int slot = DroneRail.Rounds(Load) - Left--;
        if (Left == 0)
        {
            Left = DroneRail.Rounds(Load);
            ReadyAt = now + DroneRail.ReloadS;
        }
        return slot;
    }
}
