using System;
using System.Collections.Generic;
using System.Globalization;

namespace BoscaliSummer.Features.World.Domain;

// Clause Nine's machinery in numbers: what runs, what it needs to run, and what gives out without it. One generator carries her at
// anchor. Her main engine wants the turning gear out, oil, water, methanol and air before it starts, and one generator more than usual
// once everything else runs too. Runtime/ClauseNineMachines shows and sounds it.
internal sealed class ClauseNinePlant
{
    internal enum Motor { Priming, FreshWater, SeaWater, Methanol, Compressor, Boiler, Evaporator, Purifier, Bilge, Sewage, Fire, SteeringOne, SteeringTwo, Rotor }

    internal const float SetRating = 250f, Idle = 320f, Gear = 8f, AirFull = 30f, AirLeast = 14f, WaterHot = 95f, Shackle = 27.5f;
    private const float Hotel = 105f, RunUp = 5f, RunDown = 9f, OverloadSeconds = 5f, CrankSeconds = 2.4f, AirPerStart = 5f, OilLeast = 1.5f, WaterTrip = 108f, BilgeHigh = .8f;
    private const float ChainLeast = 3f * Shackle, ChainMost = 7f * Shackle, HeaveRate = .4f, SlackRate = 4f;
    // Kilowatts, in the order of Motor.
    private static readonly float[] Draw = { 22f, 30f, 37f, 8f, 45f, 14f, 18f, 12f, 11f, 6f, 90f, 22f, 22f, 60f };

    internal sealed class Set
    {
        internal bool Wanted;
        internal float Speed;       // 0 to 1
        internal bool Up => Speed >= 1f;
    }

    internal readonly Set[] Sets = { new Set { Wanted = true, Speed = 1f }, new Set(), new Set() };
    private readonly bool[] on = new bool[Draw.Length];
    private readonly List<string> alarms = new List<string>();
    private readonly HashSet<string> silenced = new HashSet<string>();
    private float overload, cranking;
    private bool rescue;

    // The switchboard.
    internal bool BreakerShut { get; private set; } = true;
    internal string Blackout { get; private set; }  // why, null while there is power
    internal bool Live => BreakerShut && Running > 0;
    internal int Running { get; private set; } = 1;
    internal float Demand { get; private set; } = Hotel;    // kW
    internal float Load => Live ? Demand / (Running * SetRating) : 0f;
    // What the crew has at work just now, in kW: the lift, the lathe, the stove.
    internal float Crew;

    // The main engine.
    internal bool TurningGearIn = true, AirOpen = true, ShaftFree;
    internal bool Firing { get; private set; }
    internal bool Cranking => cranking > 0f;
    internal float Speed { get; private set; }              // rpm
    internal float ShaftSpeed { get; private set; }         // rpm
    internal float Oil { get; private set; }                // bar
    internal float Water { get; private set; } = 48f;       // degrees
    internal float Air { get; private set; } = 26f;         // bar
    internal string Trip { get; private set; }              // why it last stopped by itself

    // The rest, tanks from 0 to 1.
    internal float Bilge { get; private set; } = .28f;
    internal float FreshTank { get; private set; } = .61f;
    internal float HotWater { get; private set; } = 71f;
    internal float DayTank { get; private set; } = .84f;
    internal float FireMain { get; private set; }           // bar
    internal float RotorSpeed { get; private set; }         // rpm
    internal float Rudder { get; private set; }             // degrees, to starboard
    internal float RudderOrder;
    internal float Chain { get; private set; } = 5f * Shackle;  // metres outside the hawse pipe
    internal int Windlass { get; private set; }             // 1 heaves in, -1 lets go
    internal bool CanHeave => Chain - Shackle >= ChainLeast - 1f;
    internal bool CanSlack => Chain + Shackle <= ChainMost + 1f;
    private float chainStop;

    internal ClauseNinePlant()
    {
        Usual();
        Sum();
    }

    internal IReadOnlyList<string> Alarms => alarms;
    internal bool Sounding => alarms.Exists(a => !silenced.Contains(a));
    internal bool Wanted(Motor motor) => on[(int)motor];
    internal bool Runs(Motor motor) => on[(int)motor] && Live;
    internal void Switch(Motor motor) => on[(int)motor] = !on[(int)motor];
    internal void Silence() => silenced.UnionWith(alarms);
    internal float Exhaust(int cylinder) => 30f + Speed * (.86f + .035f * MathF.Sin(cylinder * 2.4f) + (cylinder == 2 ? .09f : 0f));    // the third has always run hot

    // What still keeps the main engine from starting; null when it is ready.
    internal string Hindrance =>
        TurningGearIn ? "THE TURNING GEAR IS IN"
        : !AirOpen ? "THE START AIR IS SHUT"
        : Air < AirLeast ? "THE START AIR IS LOW"
        : Oil < OilLeast ? "NO LUBE OIL PRESSURE"
        : !Runs(Motor.FreshWater) ? "NO COOLING WATER"
        : !Runs(Motor.SeaWater) ? "NO SEA WATER"
        : !Runs(Motor.Methanol) ? "NO METHANOL" : null;

    internal bool Start()
    {
        if (Firing || Cranking || Hindrance != null) return false;
        cranking = CrankSeconds;
        Air -= AirPerStart;
        Trip = null;
        return true;
    }

    internal void Stop(string why = null)
    {
        if (Firing && why != null) Trip = why;
        Firing = false;
        cranking = 0f;
    }

    // The engineers put it right by themselves: a generator, the breaker, and what always runs.
    internal void Rescue() => Sets[0].Wanted = rescue = true;

    internal void Breaker()
    {
        if (BreakerShut) Drop("SOMEBODY OPENED THE BREAKER");
        else if (Sets[0].Up || Sets[1].Up || Sets[2].Up)
        {
            BreakerShut = true;
            Blackout = null;
            overload = 0f;
        }
    }

    // One shackle in or out; asked again, it stops.
    internal void Anchor(int way)
    {
        if (Windlass != 0) Windlass = 0;
        else if (way < 0 ? CanSlack : CanHeave && Live)
        {
            Windlass = way;
            chainStop = Chain - way * Shackle;
        }
    }

    internal bool Shower(float seconds)
    {
        FreshTank = MathF.Max(0f, FreshTank - .0004f * seconds);
        HotWater = MathF.Max(18f, HotWater - .35f * seconds);
        return HotWater > 38f;
    }

    internal void Step(float dt)
    {
        Running = 0;
        foreach (Set set in Sets)
        {
            set.Speed = Toward(set.Speed, set.Wanted ? 1f : 0f, dt / (set.Wanted ? RunUp : RunDown));
            if (set.Up) Running++;
        }
        if (rescue && (BreakerShut || Sets[0].Up))
        {
            if (!BreakerShut)
            {
                Breaker();
                Usual();
            }
            rescue = false;
        }
        Sum();
        if (BreakerShut && Running == 0) Drop("NO GENERATOR ON THE BOARD");
        overload = Load > 1f ? overload + dt : MathF.Max(0f, overload - dt);
        if (overload > OverloadSeconds) Drop("TOO MUCH FOR THE GENERATORS");

        if (Cranking)
        {
            cranking -= dt;
            if (!Cranking) Firing = true;
        }
        if (Firing && !Runs(Motor.Methanol)) Stop("NO METHANOL");
        Speed = Toward(Speed, Firing ? Idle : Cranking ? Idle * .3f : TurningGearIn && Live ? 1.5f : 0f, dt * (Firing || Cranking ? 75f : 28f));
        ShaftSpeed = Toward(ShaftSpeed, ShaftFree && Speed > 100f ? Speed / Gear : 0f, dt * 7f);
        Oil = Toward(Oil, Speed > 200f ? 4.6f : Runs(Motor.Priming) ? 2.1f : 0f, dt * .45f);
        bool cooled = Runs(Motor.FreshWater) && Runs(Motor.SeaWater);
        Water = Toward(Water, Firing ? (cooled ? 78f : 125f) : 48f, dt * (Firing ? .9f : .12f));
        if (Firing && Water > WaterTrip) Stop("THE COOLING WATER BOILED");
        Air = Runs(Motor.Compressor) ? MathF.Min(AirFull, Air + .22f * dt) : MathF.Max(0f, Air - .0015f * dt);
        if (Air >= AirFull) on[(int)Motor.Compressor] = false;      // it looks after itself that far

        Bilge = Clamp(Bilge + dt * (Runs(Motor.Bilge) ? -.02f : .00025f));      // the patch in the stern weeps
        if (Bilge <= .02f) on[(int)Motor.Bilge] = false;
        FreshTank = Clamp(FreshTank + (Runs(Motor.Evaporator) ? .0004f : 0f) * dt);
        HotWater = Toward(HotWater, Runs(Motor.Boiler) ? 82f : 18f, dt * (Runs(Motor.Boiler) ? .5f : .03f));
        DayTank = Clamp(DayTank + dt * (Runs(Motor.Methanol) ? .0006f : -.000004f * Running));
        FireMain = Toward(FireMain, Runs(Motor.Fire) ? 8f : 0f, dt * 2.5f);
        RotorSpeed = Toward(RotorSpeed, Runs(Motor.Rotor) ? 180f : 0f, dt * 6f);
        int pumps = (Runs(Motor.SteeringOne) ? 1 : 0) + (Runs(Motor.SteeringTwo) ? 1 : 0);
        Rudder = Toward(Rudder, RudderOrder, dt * 2.4f * pumps);
        if (Windlass > 0 && !Live) Windlass = 0;
        if (Windlass != 0)
        {
            Chain = Toward(Chain, chainStop, dt * (Windlass > 0 ? HeaveRate : SlackRate));
            if (Chain == chainStop) Windlass = 0;
        }
        Watch();
    }

    private void Usual() => on[(int)Motor.Boiler] = on[(int)Motor.Purifier] = on[(int)Motor.SteeringOne] = true;

    private void Sum()
    {
        Demand = Hotel + Crew + (Windlass > 0 ? 110f : 0f) + (TurningGearIn && !Firing ? 5f : 0f);
        for (int i = 0; i < on.Length; i++)
            if (on[i]) Demand += Draw[i];
    }

    // The breaker falls, and every motor with it: they do not come back by themselves.
    private void Drop(string why)
    {
        BreakerShut = false;
        Blackout = why;
        overload = 0f;
        Array.Clear(on, 0, on.Length);
    }

    private void Watch()
    {
        alarms.Clear();
        if (!Live) alarms.Add("BLACKOUT");
        if (Trip != null) alarms.Add("MAIN ENGINE TRIPPED");
        if (Firing && Water > WaterHot) alarms.Add("MAIN ENGINE HOT");
        if (Load > .95f) alarms.Add("GENERATORS OVERLOADED");
        if (Air < AirLeast) alarms.Add("START AIR LOW");
        if (Bilge > BilgeHigh) alarms.Add("BILGE HIGH");
        silenced.RemoveWhere(a => !alarms.Contains(a));
    }

    // One line of a read-out: the name to the left, the value to the right.
    internal static string Row(string name, string value) => name.PadRight(Math.Max(name.Length + 1, 27 - value.Length)) + value;

    internal static string Row(string name, float value, string unit, string format = "0") => Row(name, value.ToString(format, CultureInfo.InvariantCulture) + " " + unit);

    private static float Toward(float x, float to, float by) => x < to ? MathF.Min(x + by, to) : MathF.Max(x - by, to);

    private static float Clamp(float x) => x < 0f ? 0f : x > 1f ? 1f : x;
}
