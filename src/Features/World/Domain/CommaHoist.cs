using System;

namespace BoscaliSummer.Features.World.Domain;

// The stern hoist of a Caret, which takes one Comma off its slip and sets it down on the water, or fetches one back, while the ramps stay
// shut: its drives, its order of moves and its interlocks. Every machine in a game runs its own from the same signals. The numbers are
// from its drawing (nomodkit docs/design/comma/tools/hoist.py). Metres, in the ship's axes: x to starboard, y up, z forward.
internal sealed class CommaHoist
{
    internal enum Drive { Lane, Out, Lower, Open, Count }
    private enum Move { Across, ToSlip, Shut, Up, Out, Wait, ToSea, Open, In }

    internal const int Slips = CaretLayout.Boats;
    internal const float LaneX = 3.85f, BeamOut = 8.37f, TrolleyOut = 4.43f, Drop = 4.895f, Lift = 0.51f, LatchDegrees = 40f;
    // Where a Comma's origin lies on its slip, and the head's wires when it is up.
    internal const float SlipY = -0.12f, SlipZ = -25.4f, Wire = 0.13f;

    private static readonly Move[]
        Sending = { Move.Across, Move.ToSlip, Move.Shut, Move.Up, Move.Out, Move.ToSea, Move.Open, Move.Up, Move.In },
        Fetching = { Move.Across, Move.Out, Move.Wait, Move.ToSea, Move.Shut, Move.Up, Move.In, Move.ToSlip, Move.Open, Move.Up },
        GivingUp = { Move.Up, Move.In };
    private static readonly float[] Seconds = { 13f, 17f, 12f, 2f };

    internal readonly float[] At = new float[(int)Drive.Count];
    internal readonly bool[] Aboard = { true, true, true };

    // Signals, set before each step.
    internal bool Send, Fetch;      // a drone is wanted on the water; one is coming home
    internal bool GateUp, Still;    // the gate is right up; the ship lies still at her usual draught with her ramps shut

    private Move[] plan;
    private int step;

    internal float this[Drive drive] => At[(int)drive];
    internal int Slip { get; private set; } = 1;
    internal bool Hanging { get; private set; }     // a drone hangs on the head
    internal bool Released { get; private set; }    // for one step: it has just been let go on the water
    internal bool Busy => plan != null;             // the gate must stay up and the ship must hold still
    internal bool Ready => plan != null && plan[step] == Move.Wait;
    internal int Held
    {
        get
        {
            int n = Hanging ? 1 : 0;
            foreach (bool there in Aboard) if (there) n++;
            return n;
        }
    }

    internal static float LaneOf(int slip) => slip - 1;

    // The drone lies under the head: it is hooked on next.
    internal void Take()
    {
        if (!Ready) return;
        Hanging = true;
        step++;
    }

    // Puts as many drones on the slips as the count that came with the game says.
    internal void Stock(int held)
    {
        for (int i = 0; i < Slips && Held < held; i++) if (!Busy || i != Slip) Aboard[i] = true;
        for (int i = 0; i < Slips && Held > held; i++) Aboard[i] = false;
        if (Held > held) Hanging = false;
    }

    internal void Step(float dt)
    {
        Released = false;
        if (plan == null)
        {
            Go(Drive.Open, 0f, dt);
            // The nearest free slip for one that comes home; the nearest full one for one that goes.
            int slip = Fetch ? Nearest(false) : Send ? Nearest(true) : -1;
            if (slip < 0) return;
            Slip = slip;
            plan = Fetch ? Fetching : Sending;
            step = 0;
        }
        if (!Done(plan[step], dt)) return;
        if (++step == plan.Length) plan = null;
    }

    private bool Done(Move move, float dt)
    {
        switch (move)
        {
            case Move.Across:
                bool open = Go(Drive.Open, 1f, dt), there = Go(Drive.Lane, LaneOf(Slip), dt);
                return open && there;
            case Move.ToSlip: return Go(Drive.Lower, Lift / Drop, dt);
            case Move.ToSea: return Go(Drive.Lower, 1f, dt);
            case Move.Up: return Go(Drive.Lower, 0f, dt);
            case Move.Out: return GateUp && Still && Go(Drive.Out, 1f, dt);
            case Move.In: return Go(Drive.Out, 0f, dt);
            case Move.Wait:
                if (!Fetch) { plan = GivingUp; step = -1; return true; } // it has been sunk, or has turned back to fight
                return false;
            case Move.Shut:
                if (!Go(Drive.Open, 0f, dt)) return false;
                if (plan == Sending)
                {
                    Hanging = Aboard[Slip];
                    Aboard[Slip] = false;
                }
                return true;
            default:
                if (!Go(Drive.Open, 1f, dt)) return false;
                Released = plan == Sending && Hanging;
                if (plan == Fetching) Aboard[Slip] = Hanging;
                Hanging = false;
                return true;
        }
    }

    private int Nearest(bool filled)
    {
        int best = -1;
        for (int i = 0; i < Slips; i++)
            if (Aboard[i] == filled && (best < 0 || Math.Abs(LaneOf(i) - this[Drive.Lane]) < Math.Abs(LaneOf(best) - this[Drive.Lane]))) best = i;
        return best;
    }

    private bool Go(Drive drive, float want, float dt)
    {
        float pace = dt / Seconds[(int)drive], gap = want - this[drive];
        At[(int)drive] = Math.Abs(gap) <= pace ? want : this[drive] + Math.Sign(gap) * pace;
        return this[drive] == want;
    }

    // How far the hoist has carried what hangs on it from its slip, up and aft.
    internal float CarriedY => Lift - Drop * this[Drive.Lower];
    internal float CarriedZ => -(BeamOut + TrolleyOut) * CaretLayout.Ease(this[Drive.Out]);
}

// Which drones a Caret sends out, and how.
internal static class CommaOrders
{
    internal const float Near = 8000f; // inside this her own drums do the work

    // Torpedoes still wanted at sea against a target: what it takes, less what is there already.
    internal static int Wanted(float needed, int atSea) => Math.Max(0, (int)Math.Ceiling(needed) - atSea);

    // All of them at once down the ramps, once the whole flight is needed and at home; else one at a time by the hoist.
    internal static bool ByRamp(int wanted, int held) => held == CommaHoist.Slips && wanted > 2 * CommaLayout.Tubes;
}
