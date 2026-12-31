using System;

namespace BoscaliSummer.Features.World.Domain;

// The machinery of a Caret and its interlocks: what may move only after what. Every machine in a game runs its own from the same signals
// (which weapons have a target, how many rounds are left); only the host asks it when to fire.
internal sealed class CaretWorks
{
    internal readonly float[] At = new float[(int)Drive.Count];
    private readonly float[] want = new float[(int)Drive.Count];

    // Signals, set before each step.
    internal bool Drones, Shoot, Torpedoes, Swarm, Cells, Alert, Slow = true, Inbound; // Shoot: a drone has its order
    internal bool Rush, Hoist; // the drone boats go down the ramps, all that are aboard; the stern hoist needs the gate open and the ship still
    internal int Side = 1; // where the torpedoes' target lies: -1 to port, 1 to starboard

    // The six deck drones: four on the table, one on the feeder car in the breech, and one on the catapult, whose first stretch is the lift.
    internal const int Complement = CaretLayout.Stations + 2;
    internal bool OnCat = true, OnFeeder = true, Caught, Rolling;
    internal readonly bool[] OnTable = { true, true, true, true };
    internal int LeftP = CaretLayout.DrumTubes, LeftS = CaretLayout.DrumTubes, LeftBoats = CaretLayout.Boats * CaretLayout.BoatTubes;
    internal int Boats = CaretLayout.Boats; // drone boats aboard, each with two of her torpedoes as long as they last
    internal readonly bool[] Aboard = { true, true, true };

    internal bool Busy { get; private set; } // something heavy is moving, and can be heard

    internal float this[Drive drive] => At[(int)drive];

    internal int Held
    {
        get
        {
            int n = (OnCat ? 1 : 0) + (OnFeeder ? 1 : 0) + (Caught ? 1 : 0) + (Rolling ? 1 : 0);
            foreach (bool there in OnTable) if (there) n++;
            return n;
        }
    }

    internal int Torpedo => LeftP + LeftS + LeftBoats;
    internal int OnBoats(int torpedoes) => Math.Min(torpedoes, Boats * CaretLayout.BoatTubes);

    // For the ramps she has to stop and kneel, for the hoist only to stop.
    internal bool Kneeling => Rush || this[Drive.Kneel] > 0f;
    internal bool Stopping => Kneeling || Hoist;

    internal bool DroneReady => OnCat && this[Drive.Shot] >= 1f;
    internal bool SwarmReady => Swarm && this[Drive.Tip] >= 1f;
    internal bool CatchReady => Inbound && !Caught && this[Drive.Reach] >= 1f && this[Drive.Nets] >= 1f && this[Drive.Approach] <= 0f;
    internal bool DeckClear => !Drones && !OnCat && !Rolling && !Caught && this[Drive.Lift] <= 0f && this[Drive.Shot] <= 0f;
    internal bool ArmIn => this[Drive.Arm] <= 0f && this[Drive.Reach] <= 0f;

    // Which drum the next torpedo leaves from: 0 to port, 1 to starboard, -1 while none is ready.
    internal int TorpedoReady
    {
        get
        {
            if (!Torpedoes || LeftP + LeftS == 0) return -1;
            bool port = PortDrum;
            Drive index = port ? Drive.IndexP : Drive.IndexS;
            return this[port ? Drive.TorpedoP : Drive.TorpedoS] >= 1f && this[index] == want[(int)index] ? port ? 0 : 1 : -1;
        }
    }

    private bool PortDrum => LeftP > 0 && (Side < 0 || LeftS == 0);

    internal void DroneFired()
    {
        if (OnCat) OnCat = false;
        else TakeOne();
    }

    internal void TorpedoFired()
    {
        if (LeftP + LeftS == 0) return;
        if (PortDrum) { LeftP--; want[(int)Drive.IndexP]++; }
        else { LeftS--; want[(int)Drive.IndexS]++; }
    }

    // A drone has left the air for the catch rail; until it hangs there Approach carries it in.
    internal void Catch()
    {
        Caught = true;
        At[(int)Drive.Approach] = 0f;
    }

    // Sets her stock to what the ammunition says: rearmed, or joined in the middle of a battle.
    internal void Stock(int drones, int torpedoes)
    {
        for (int i = 0; i < CaretLayout.Stations && Held < drones; i++) OnTable[i] = true;
        if (Held < drones) OnFeeder = true;
        if (Held < drones) OnCat = true;
        while (Held > drones && TakeOne()) { }
        if (torpedoes == Torpedo && LeftBoats == OnBoats(torpedoes)) return;
        LeftBoats = OnBoats(torpedoes);
        LeftP = Math.Min(CaretLayout.DrumTubes, (torpedoes - LeftBoats + 1) / 2);
        LeftS = Math.Min(CaretLayout.DrumTubes, torpedoes - LeftBoats - LeftP);
    }

    private bool TakeOne()
    {
        for (int i = 0; i < CaretLayout.Stations; i++) if (OnTable[i]) { OnTable[i] = false; return true; }
        if (OnFeeder) return !(OnFeeder = false);
        if (OnCat) return !(OnCat = false);
        return false;
    }

    internal void Step(float dt)
    {
        Deck();
        Sides();
        Stern();
        Want(Drive.Swarm, (Swarm && !Moving(Drive.Arm)) || this[Drive.Tip] > 0f);
        Want(Drive.Tip, Swarm && this[Drive.Swarm] >= 1f);
        Want(Drive.Cells, Cells);
        Want(Drive.RunOut, Alert);
        Want(Drive.Mast, Alert || Slow);
        Busy = false;
        for (int i = 0; i < At.Length; i++)
        {
            Busy |= want[i] != At[i];
            float step = dt / CaretLayout.Seconds[i], gap = want[i] - At[i];
            At[i] = Math.Abs(gap) <= step ? want[i] : At[i] + Math.Sign(gap) * step;
        }
        if (this[Drive.Carousel] == want[(int)Drive.Carousel]) At[(int)Drive.Carousel] = want[(int)Drive.Carousel] %= 2f;
    }

    private void Deck()
    {
        // The shot, once begun, is finished, unless there is no order any more at the end of it.
        bool shooting = OnCat && this[Drive.Shot] > 0f && (Shoot || this[Drive.Shot] < 1f && want[(int)Drive.Shot] > 0f), armIn = ArmIn;
        bool strike = Drones || Shoot || (OnCat && this[Drive.Shot] > 0f); // or the shuttle brings a drone back whose order was taken away
        bool up = this[Drive.Lift] <= 0f, readied = OnCat && up && this[Drive.Spread] >= 1f, idle = !strike;
        Want(Drive.Nets, strike || Inbound || Caught || !armIn);
        Want(Drive.Flap, strike);
        Want(Drive.Deflector, readied && strike);
        Want(Drive.Shot, shooting || (Shoot && readied && armIn && this[Drive.Nets] >= 1f && this[Drive.Flap] >= 1f && this[Drive.Deflector] >= 1f));

        // Recovery: arm out abeam, the drone hooks on, arm in, and it rolls straight ahead onto the catapult.
        bool hung = Caught && this[Drive.Approach] >= 1f, free = this[Drive.Shot] <= 0f && this[Drive.Swarm] <= 0f;
        Want(Drive.Approach, Caught);
        Want(Drive.Arm, (this[Drive.Arm] > 0f || free) && ((Inbound && !hung) || (Caught && !hung) || this[Drive.Reach] > 0f));
        Want(Drive.Reach, ((Inbound && !Caught) || (Caught && !hung)) && this[Drive.Arm] >= 1f);
        if (hung && armIn && !OnCat && up)
        {
            Caught = Inbound = false;
            Rolling = true;
            At[(int)Drive.Return] = 0f;
        }
        if (Rolling && this[Drive.Return] >= 1f)
        {
            Rolling = false;
            OnCat = true;
        }
        Want(Drive.Return, Rolling);

        // The feeder car stands in the breech, abreast of the lift; Fetch takes it ahead under a drone on the table, on the inner lane or, after
        // Lane, on the outer one; Feed takes it sideways over the shuttle. In action a drone goes up as soon as the rail is free. At rest the rail is free for one coming home, unless all are aboard.
        bool raise = !idle || Held == Complement, landing = Inbound || Caught || Rolling;
        int full = Nearest(true), empty = Nearest(false);
        bool load = raise && OnFeeder && !OnCat && !landing, stow = !raise && !OnFeeder && OnCat;
        bool fetch = raise && !OnFeeder && full >= 0, put = !raise && OnFeeder && empty >= 0;
        bool turning = this[Drive.Carousel] != want[(int)Drive.Carousel], below = this[Drive.Lift] >= 1f;
        if (below && this[Drive.Feed] >= 1f)
        {
            if (load) { OnFeeder = false; OnCat = true; }
            else if (stow) { OnFeeder = true; OnCat = false; }
            load = stow = false;
        }
        int next = fetch ? full : put ? empty : 0, lane = next % CaretLayout.Lanes;
        bool turn = next >= CaretLayout.Lanes, there = !turn && !turning && this[Drive.Lane] == lane;
        if (this[Drive.Fetch] >= 1f && there && (fetch || put))
        {
            OnTable[Station(next)] = put;
            OnFeeder = fetch;
            fetch = put = false;
        }
        bool home = this[Drive.Fetch] <= 0f && this[Drive.Feed] <= 0f, open = raise && !OnCat && !landing && (OnFeeder || full >= 0);
        if (home && !turning && turn) want[(int)Drive.Carousel]++;
        Want(Drive.Fetch, (fetch || put) && there && this[Drive.Feed] <= 0f);
        if (this[Drive.Fetch] <= 0f) Want(Drive.Lane, (fetch || put) && lane > 0 && this[Drive.Feed] <= 0f);
        Want(Drive.Feed, (load || stow) && below && this[Drive.Fetch] <= 0f && this[Drive.Lane] <= 0f);
        Want(Drive.Lift, this[Drive.Feed] > 0f || ((load || stow || open) && this[Drive.Shot] <= 0f && this[Drive.Spread] <= 0f));
        if (OnCat) Want(Drive.Spread, up && !idle);
        else Set(Drive.Spread, 0f); // it has left with the drone
    }

    // The nearest station with, or without, a drone, counted from the inner lane: the first two are on the lanes, the others opposite them; -1 if
    // there is none.
    private int Nearest(bool filled)
    {
        for (int k = 0; k < CaretLayout.Stations; k++) if (OnTable[Station(k)] == filled) return k;
        return -1;
    }

    private int Station(int k) => ((int)Math.Round(want[(int)Drive.Carousel]) * CaretLayout.Lanes + k) % CaretLayout.Stations;

    private void Sides()
    {
        bool drums = Torpedoes && LeftP + LeftS > 0, port = drums && PortDrum, starboard = drums && !port;
        Want(Drive.DoorP, port || this[Drive.TorpedoP] > 0f);
        Want(Drive.DoorS, starboard || this[Drive.TorpedoS] > 0f);
        Want(Drive.TorpedoP, port && this[Drive.DoorP] >= 1f);
        Want(Drive.TorpedoS, starboard && this[Drive.DoorS] >= 1f);
    }

    private void Stern()
    {
        bool out1 = this[Drive.Boat1] > 0f, out2 = this[Drive.Boat2] > 0f, out3 = this[Drive.Boat3] > 0f, any = out1 || out2 || out3;
        bool go = Rush, first = true;
        Want(Drive.Kneel, (go && Slow) || any || this[Drive.Ramps] > 0f);
        Want(Drive.Gate, ((go || Hoist) && Slow) || any || this[Drive.Ramps] > 0f || (Hoist && this[Drive.Gate] > 0f));
        bool set = this[Drive.Kneel] >= 1f && this[Drive.Gate] >= 1f;
        Want(Drive.Ramps, (go && set) || any);
        for (int i = 0; i < CaretLayout.Boats; i++)
        {
            Drive boat = Drive.Boat1 + i;
            // One after another; once afloat a boat is gone, and CommaBay sets its drive back to 0.
            bool others = i != 0 && out1 || i != 1 && out2 || i != 2 && out3, mine = go && Aboard[i] && first;
            first &= !Aboard[i];
            Want(boat, Aboard[i] && ((mine && !others && this[Drive.Ramps] >= 1f) || this[boat] > 0f));
        }
    }

    private bool Moving(Drive drive) => this[drive] > 0f && this[drive] < 1f;

    private void Want(Drive drive, bool on) => want[(int)drive] = on ? 1f : 0f;

    // Drives the rig turns itself: radar, screws, fins.
    internal void Set(Drive drive, float at) => At[(int)drive] = want[(int)drive] = at;
}
