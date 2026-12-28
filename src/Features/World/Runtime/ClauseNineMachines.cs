using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.World.Domain;
using Motor = BoscaliSummer.Features.World.Domain.ClauseNinePlant.Motor;
using Zone = BoscaliSummer.Features.World.Runtime.ClauseNineLight.Zone;

namespace BoscaliSummer.Features.World.Runtime;

// The machinery of the company's ship as one meets it: what can be switched, and what turns, hums and burns for it. ClauseNinePlant
// reckons what comes of it, and lets the lamps go out when it is too much.
internal sealed class ClauseNineMachines : MonoBehaviour
{
    private const float RescueSeconds = 100f, LiftPower = 60f, Drum = .34f, Gypsy = .45f, TillerTurn = 35f, RunUp = 1.2f, SetTurns = 1800f;
    private const string EngineRoom = "engine machines gallery", Chief = "A. RAO";
    private static readonly Color Emergency = new Color(.16f, .045f, .03f), Red = new Color(.34f, .05f, .025f);
    private static readonly float[] Orders = { 0f, 10f, 20f, 35f, 0f, -10f, -20f, -35f };

    private sealed class Turning
    {
        internal Transform Body;
        internal Func<float> Wanted;    // turns a minute
        internal float Speed;
    }

    private readonly List<Turning> turning = new List<Turning>();
    private ClauseNineRooms rooms;
    private ClauseNinePlant plant;
    private Transform platform, tiller, tillerOver;
    private Vector3 tillerAt;
    private Quaternion tillerFacing;
    private float platformAt, platformSpeed, chainAt, chainSpeed, dark, unsteadyUntil, testUntil;
    private bool lampsBelow = true, lit = true;
    private int order;
    private string closedBy = Chief;

    internal void Fit(ClauseNineRooms owner)
    {
        rooms = owner;
        plant = owner.Plant;
        platform = owner.Fittings.Platform;
        platformAt = platform.localPosition.y;
        chainAt = plant.Chain;
        tiller = transform.Find("move/tiller");
        tillerOver = transform.Find("open/tiller");
        if (tiller != null) (tillerAt, tillerFacing) = (tiller.localPosition, tiller.localRotation);
        Engine();
        Power();
        Pumps();
        Steering();
        Bow();
        Turn("fan", () => plant.Live ? 70f : 0f);
        for (int i = 0; i < 4; i++) Turn("winch-" + i, () => platformSpeed / Drum * 9.55f);
        rooms.Sound.Hum("clause-motor", rooms.World(74f, 2f, 7.4f), "winches", () => Mathf.Abs(platformSpeed) > .02f ? .9f : 0f, null, 4f);
        rooms.Sound.Hum("clause-vent", null, null, () => !plant.Live ? 0f : Inside(.35f, .2f, .12f));
        rooms.Sound.Hum("clause-hull", null, null, () => Inside(.4f, .15f, 0f));
    }

    // ---- what the other classes use too ------------------------------------------------------------------------------------------

    internal void Turn(string name, Func<float> turnsAMinute)
    {
        Transform body = transform.Find("spin/" + name);
        if (body == null) ModLog.WarnOnce("ClauseNineMachines." + name, "the map's bundle has nothing that turns called " + name);
        else turning.Add(new Turning { Body = body, Wanted = turnsAMinute });
    }

    private static string Rows(params string[] rows) => string.Join("\n", rows);
    private static string Row(string name, string value) => ClauseNinePlant.Row(name, value);
    private static string Row(string name, float value, string unit, string format = "0") => ClauseNinePlant.Row(name, value, unit, format);

    // By where the camera is: below the main deck, on it, in the house.
    private float Inside(float below, float deck, float house)
    {
        Vector3 eye = rooms.View.Eye;
        return !rooms.View.Aboard ? 0f : eye.z < 10.5f ? below : eye.z < 18.6f ? deck : eye.x is > 112f and < 140f && eye.y is > 7.2f and < 16f ? house : 0f;
    }

    // ---- things to switch ------------------------------------------------------------------------------------------------------------

    private void Pump(string name, Motor motor, string what, Func<string> gauges, float pitch, float x, float y, float z, string clip = "clause-pump", string places = EngineRoom)
    {
        Switch(name, motor, what, gauges);
        rooms.Sound.Hum(clip, rooms.World(x, y, z), places, () => plant.Runs(motor) ? .7f : 0f, () => plant.Runs(motor) ? pitch : pitch * .4f);
    }

    private void Switch(string name, Motor motor, string what, Func<string> gauges) =>
        rooms.Work(name, () => !plant.Live ? "NO POWER" : (plant.Wanted(motor) ? "STOP " : "START ") + what, () =>
        {
            if (!plant.Live) return "STILL NO POWER";
            plant.Switch(motor);
            return null;
        }, gauges);

    private void Engine()
    {
        rooms.Work("me_remote", () => plant.Firing || plant.Cranking ? "STOP THE MAIN ENGINE" : "START THE MAIN ENGINE", () =>
        {
            if (plant.Firing || plant.Cranking) plant.Stop();
            else if (plant.Hindrance != null) return plant.Hindrance;
            else if (plant.Start()) rooms.Sound.Play("clause-start", rooms.World(140f, 0f, 4.5f), 1f, 6f);
            return null;
        }, () => plant.Firing || plant.Cranking ? Running() : Ready());
        Switch("me_panel", Motor.Priming, "THE PRIMING PUMP", Running);
        rooms.Sound.Hum("clause-pump", rooms.World(136.6f, .9f, 2.9f), EngineRoom, () => plant.Runs(Motor.Priming) ? .5f : 0f, () => plant.Runs(Motor.Priming) ? 1.25f : .5f);
        rooms.Work("turning_gear", () => plant.TurningGearIn ? "TAKE THE TURNING GEAR OUT" : "PUT THE TURNING GEAR IN", () =>
        {
            if (plant.Speed > 2f) return "NOT WHILE SHE TURNS";
            plant.TurningGearIn = !plant.TurningGearIn;
            return null;
        }, () => Rows(Row("Turning gear", plant.TurningGearIn ? "IN" : "OUT"), Row("Main engine", plant.Speed, "RPM", "0.0")), "clause-clang");
        rooms.Work("start_air", () => plant.AirOpen ? "SHUT THE START AIR" : "OPEN THE START AIR", () =>
        {
            plant.AirOpen = !plant.AirOpen;
            return null;
        }, () => Rows(Row("Start air", plant.Air, "BAR", "0.0"), Row("Valve", plant.AirOpen ? "OPEN" : "SHUT")), "clause-air");
        rooms.Work("shaft", () => plant.ShaftFree ? "HOLD THE SHAFT" : "LET THE SHAFT TURN", () =>
        {
            plant.ShaftFree = !plant.ShaftFree;
            return null;
        }, () => Rows(Row("Shaft", plant.ShaftSpeed, "RPM"), Row("Blades", "FEATHERED"), Row("Bearing", 29f + .3f * plant.ShaftSpeed, "C")), "clause-clang");

        Turn("engine", () => plant.Speed);
        Turn("shaft-0", () => plant.ShaftSpeed);
        Turn("shaft-1", () => plant.ShaftSpeed);
        rooms.Sound.Hum("clause-engine", rooms.World(142f, 0f, 4.5f), EngineRoom, () => plant.Speed > 20f ? Mathf.Clamp01(.3f + plant.Speed / ClauseNinePlant.Idle) : 0f, () => .4f + .6f * plant.Speed / ClauseNinePlant.Idle, 5f);
        rooms.Sound.Hum("clause-servo", rooms.World(146.1f, 4.2f, 3f), EngineRoom, () => plant.TurningGearIn && plant.Live ? .25f : 0f, () => .6f);
        rooms.Sound.Hum("clause-pump", rooms.World(168f, 0f, 3.4f), "tunnel", () => .6f * Mathf.Clamp01(plant.ShaftSpeed / 40f), () => .2f + .2f * plant.ShaftSpeed / 40f);
    }

    private string Ready() => Rows(
        plant.Trip != null ? "STOPPED, " + plant.Trip : "READY WHEN ALL OF THIS IS",
        Row("Turning gear", plant.TurningGearIn ? "IN" : "OUT"),
        plant.AirOpen ? Row("Start air", plant.Air, "BAR") : Row("Start air", "SHUT"),
        Row("Lube oil", plant.Oil, "BAR", "0.0"),
        Row("Fresh water", Runs(Motor.FreshWater)), Row("Sea water", Runs(Motor.SeaWater)), Row("Methanol", Runs(Motor.Methanol)),
        Row("Generators", plant.Running + " OF 3"));

    private string Running() => Rows(
        Row("Speed", plant.Speed, "RPM"), Row("Lube oil", plant.Oil, "BAR", "0.0"), Row("Cooling water", plant.Water, "C"),
        "Exhaust, C", Row(Hot(0, 4), Hot(4, 8)));

    private string Hot(int from, int to)
    {
        string all = "";
        for (int i = from; i < to; i++) all += (i > from ? " " : "") + Mathf.RoundToInt(plant.Exhaust(i));
        return all;
    }

    private string Runs(Motor motor) => plant.Runs(motor) ? "RUNS" : "STOPPED";

    private void Power()
    {
        for (int i = 0; i < plant.Sets.Length; i++)
        {
            ClauseNinePlant.Set set = plant.Sets[i];
            string called = " GENERATOR " + (i + 1);
            float own = .03f * i, y = -3.7f - 3.1f * i;
            rooms.Work("genset_" + (i + 1), () => (set.Wanted ? "STOP" : "START") + called, () =>
            {
                set.Wanted = !set.Wanted;
                return null;
            }, () => Rows(Row("Speed", SetTurns * set.Speed, "RPM"), Row("Carries", set.Up && plant.BreakerShut ? plant.Demand / plant.Running : 0f, "KW"), Row("Built for", ClauseNinePlant.SetRating, "KW")));
            rooms.Sound.Hum("clause-genset", rooms.World(131.5f, y, 3.4f), EngineRoom, () => .85f * set.Speed, () => .35f + .65f * set.Speed + own, 3f);
        }
        rooms.Work("switchboard", () => plant.BreakerShut ? "OPEN THE MAIN BREAKER" : "CLOSE THE MAIN BREAKER", () =>
        {
            plant.Breaker();
            if (plant.BreakerShut) closedBy = "YOU";
            return plant.BreakerShut || plant.Running > 0 ? null : "START A GENERATOR FIRST";
        }, () => Rows(plant.Blackout ?? Row("On the board", plant.Running + " OF 3"), Row("She asks for", plant.Demand, "KW"), Row("They can give", plant.Running * ClauseNinePlant.SetRating, "KW"),
            Row("Load", 100f * plant.Load, "%"), Row("Last closed by", closedBy)), "clause-breaker");
        rooms.Work("alarms", () => plant.Sounding ? "SILENCE THE ALARM" : "TEST THE ALARM", () =>
        {
            if (plant.Sounding) plant.Silence();
            else testUntil = Time.time + 1.5f;
            return null;
        }, () => plant.Alarms.Count > 0 ? string.Join("\n", plant.Alarms) : "NOTHING IS WRONG\nTHAT IT KNOWS OF");
        rooms.Sound.Hum("clause-alarm", rooms.World(136.4f, 8.3f, 7.6f), "control passage " + EngineRoom, () => plant.Sounding || Time.time < testUntil ? .5f : 0f);
        rooms.Work("lights", () => !plant.Live ? "NO POWER" : lampsBelow ? "SWITCH THE LIGHTS BELOW OFF" : "SWITCH THE LIGHTS BELOW ON", () =>
        {
            lampsBelow = !lampsBelow;
            return null;
        });
        rooms.Work("gas", () => "TEST THE GAS ALARM", () => "GAS ALARM\nIt works. Somebody aft shouts that it works.\nMethanol burns with a flame one cannot see. This box can.", () =>
        {
            float drift = Mathf.PerlinNoise(Time.time * .1f, 3f);
            return Rows(Row("Engine room", 1f + 2f * drift, "PPM"), Row("Methanol tank", 9f + 6f * drift, "PPM"), Row("It shouts at", "200 PPM"));
        }, "clause-beep");
    }

    private void Pumps()
    {
        Func<string> water = () => Rows(Row("Cooling water", plant.Water, "C"), Row("Fresh water pump", Runs(Motor.FreshWater)), Row("Sea water pump", Runs(Motor.SeaWater)));
        Pump("cooling", Motor.FreshWater, "THE COOLING WATER", water, 1f, 145f, 8.2f, 3.2f);
        Pump("seawater", Motor.SeaWater, "THE SEA WATER PUMP", water, .86f, 145f, -7f, 3.2f);
        Pump("methanol", Motor.Methanol, "THE METHANOL PUMP", () => Rows(Row("Day tank", 100f * plant.DayTank, "%"), Row("Pressure", plant.Runs(Motor.Methanol) ? 9.2f : 0f, "BAR", "0.0")), 1.4f, 134.8f, 9.3f, 3.6f);
        Pump("purifier", Motor.Purifier, "THE OIL PURIFIER", () => Rows(Row("Bowl", plant.Runs(Motor.Purifier) ? 7200f : 0f, "RPM"), "What it takes out of the oil", "is under the lid. Do not look."), 1.9f, 130.2f, 0f, 3.6f);
        Pump("bilge", Motor.Bilge, "THE BILGE PUMP", () => Rows(Row("Bilge well", 100f * plant.Bilge, "%"), Row("Patch in the stern", "WEEPS")), .75f, 155f, -1.8f, 3f);
        Pump("sewage", Motor.Sewage, "THE SEWAGE PUMP", () => Rows(Row("Holding tank", 41f, "%"), Row("Smell", "AS EXPECTED")), .7f, 153.8f, 4.6f, 3.2f);
        Pump("fire_pump", Motor.Fire, "THE FIRE PUMP", () => Rows(Row("Fire main", plant.FireMain, "BAR", "0.0"), Row("Takes", 90f, "KW"), Row("Load", 100f * plant.Load, "%")), .95f, 152.2f, -5.8f, 2.8f);
        Pump("evaporator", Motor.Evaporator, "THE EVAPORATOR", () => Rows(Row("Fresh water", 100f * plant.FreshTank, "%"), Row("Makes", plant.Runs(Motor.Evaporator) ? 18f : 0f, "T A DAY")), 1.5f, 143.5f, 11f, 7.2f);
        Pump("compressor", Motor.Compressor, "THE COMPRESSOR", () => Rows(Row("Start air", plant.Air, "BAR", "0.0"), Row("Stops by itself at", ClauseNinePlant.AirFull, "BAR")), 1f, 135.8f, -11.6f, 7f, "clause-compressor");
        Pump("boiler", Motor.Boiler, "THE BOILER", () => Rows(Row("Hot water", plant.HotWater, "C"), Row("Fresh water", 100f * plant.FreshTank, "%")), 1f, 152.7f, -7.2f, 7.2f, "clause-boiler");
        Switch("rotor", Motor.Rotor, "THE ROTOR SAIL", () =>
        {
            var (_, wind, from, _, _) = ClauseNineScreens.Weather();
            return Rows(Row("Rotor", plant.RotorSpeed, "RPM"), Row("Wind", 1.944f * wind, "KN"), Row("From", from, "DEG", "000"), "At anchor it only shows off.");
        });
        rooms.Sound.Hum("clause-vent", rooms.World(156.3f, 11f, 24f), "outside", () => .8f * plant.RotorSpeed / 180f, () => .5f + .3f * plant.RotorSpeed / 180f, 4f);
    }

    private void Steering()
    {
        rooms.Work("steer_pump", () => !plant.Live ? "NO POWER" : !plant.Wanted(Motor.SteeringOne) ? "START A STEERING PUMP" : !plant.Wanted(Motor.SteeringTwo) ? "START THE OTHER ONE TOO" : "STOP BOTH PUMPS", () =>
        {
            if (!plant.Live) return "STILL NO POWER";
            if (!plant.Wanted(Motor.SteeringOne)) plant.Switch(Motor.SteeringOne);
            else
            {
                if (plant.Wanted(Motor.SteeringTwo)) plant.Switch(Motor.SteeringOne);
                plant.Switch(Motor.SteeringTwo);
            }
            return null;
        }, () => Rows(Row("Pump 1", Runs(Motor.SteeringOne)), Row("Pump 2", Runs(Motor.SteeringTwo)), Row("Rudder", plant.Rudder, "DEG", "+0.0;-0.0;0.0")));
        rooms.Work("helm_aft", () => "TURN THE WHEEL, " + Helm(Orders[(order + 1) % Orders.Length]), () =>
        {
            order = (order + 1) % Orders.Length;
            plant.RudderOrder = Orders[order];
            return null;
        }, () => Rows(Row("Wheel", Helm(plant.RudderOrder)), Row("Rudder", plant.Rudder, "DEG", "+0.0;-0.0;0.0"),
            plant.Runs(Motor.SteeringOne) || plant.Runs(Motor.SteeringTwo) ? "She answers when she likes." : "No steering pump runs."), "clause-click");
        rooms.Sound.Hum("clause-pump", rooms.World(190.7f, -3.6f, 8.6f), "steering", () => plant.Runs(Motor.SteeringOne) || plant.Runs(Motor.SteeringTwo) ? .55f : 0f, () => plant.Runs(Motor.SteeringOne) && plant.Runs(Motor.SteeringTwo) ? 1.2f : 1.05f);
        rooms.Sound.Hum("clause-servo", rooms.World(191f, 0f, 8.6f), "steering", () => plant.Live && Mathf.Abs(plant.Rudder - plant.RudderOrder) > .05f ? .6f : 0f, () => .8f);
    }

    private static string Helm(float degrees) => degrees == 0f ? "AMIDSHIPS" : degrees > 0f ? "STARBOARD " + degrees : "PORT " + -degrees;

    private void Bow()
    {
        Func<string> lengths = () => Rows(Row("Outside", plant.Chain / ClauseNinePlant.Shackle, "SHACKLES", "0.0"), Row("In metres", plant.Chain, "M"), Row("Water under her", 41f, "M"));
        rooms.Work("windlass", () => plant.Windlass != 0 ? "STOP THE CHAIN" : !plant.Live ? "NO POWER" : "HEAVE IN A SHACKLE", () =>
        {
            if (plant.Windlass == 0 && !plant.CanHeave) return "THREE SHACKLES ARE THE LEAST";
            if (plant.Windlass == 0 && !plant.Live) return "STILL NO POWER";
            plant.Anchor(1);
            return null;
        }, lengths);
        rooms.Work("anchor", () => plant.Windlass != 0 ? "STOP THE CHAIN" : "LET GO A SHACKLE", () =>
        {
            if (plant.Windlass == 0 && !plant.CanSlack) return "SEVEN SHACKLES ARE ENOUGH";
            plant.Anchor(-1);
            return null;
        }, lengths, "clause-clang");
        rooms.Work("chain", () => "COUNT THE SHACKLES", () => "THE CHAIN LOCKER\n" + Mathf.RoundToInt(plant.Chain / ClauseNinePlant.Shackle) + " outside, " +
            Mathf.RoundToInt(11f - plant.Chain / ClauseNinePlant.Shackle) + " in here. One link in forty is painted white, and one is a different steel.\nNobody aboard was there when it changed.", null, "clause-clang");
        Turn("windlass_p", () => chainSpeed / Gypsy * 9.55f);
        rooms.Sound.Hum("clause-motor", rooms.World(16.6f, -2f, 15.2f), "mooring", () => plant.Windlass > 0 ? .9f : 0f, () => .8f, 4f);
        rooms.Sound.Hum("clause-chain", rooms.World(15f, -2f, 14.8f), "mooring bosun", () => plant.Windlass != 0 ? (plant.Windlass < 0 ? 1f : .5f) : 0f, () => plant.Windlass < 0 ? 1.15f : .55f, 5f);
    }

    // ---- frame by frame ------------------------------------------------------------------------------------------------------------------

    private void Update()
    {
        float dt = Mathf.Min(Time.deltaTime, .1f);
        if (rooms == null || dt <= 0f) return;
        float soon = 1f - Mathf.Exp(-dt * 6f), later = 1f - Mathf.Exp(-dt * RunUp);
        platformSpeed = Mathf.Lerp(platformSpeed, (platform.localPosition.y - platformAt) / dt, soon);
        platformAt = platform.localPosition.y;
        plant.Crew = rooms.Shops + rooms.Kitchen + (Mathf.Abs(platformSpeed) > .02f ? LiftPower : 0f);
        plant.Step(dt);
        chainSpeed = Mathf.Lerp(chainSpeed, (plant.Chain - chainAt) / dt, soon);
        chainAt = plant.Chain;

        dark = plant.Live ? 0f : dark + dt;
        if (dark > RescueSeconds)
        {
            dark = 0f;
            closedBy = Chief;
            plant.Rescue();
        }
        Lamps();
        foreach (Turning t in turning)
        {
            t.Speed = Mathf.Lerp(t.Speed, t.Wanted(), later);
            if (Mathf.Abs(t.Speed) > .01f) t.Body.Rotate(0f, t.Speed * 6f * dt, 0f, Space.Self);
        }
        if (tiller != null)
            tiller.SetLocalPositionAndRotation(Vector3.LerpUnclamped(tillerAt, tillerOver.localPosition, plant.Rudder / TillerTurn),
                Quaternion.SlerpUnclamped(tillerFacing, tillerOver.localRotation, plant.Rudder / TillerTurn));
    }

    private void Lamps()
    {
        if (plant.Live != lit)
        {
            Vector3 eye = rooms.View.Eye;
            lit = plant.Live;
            if (lit) unsteadyUntil = Time.time + .9f;
            if (rooms.View.Aboard) rooms.Sound.Play(lit ? "clause-breaker" : "clause-blackout", rooms.World(eye.x, eye.y, eye.z), .9f, 20f);
        }
        bool unsteady = lit && (Time.time < unsteadyUntil || plant.Load > 1f);
        for (int i = 0; i < 4; i++)
        {
            var zone = (Zone)i;
            Color lamps = !lit ? Emergency : zone == Zone.Below && !lampsBelow ? Color.white * .06f : zone == Zone.Bridge && ClauseNineRooms.Night ? Red : Color.white;
            if (unsteady) rooms.Light.Flicker(zone, lamps * (.45f + .55f * Mathf.PerlinNoise(Time.time * 5f, i * 7f)));      // they sag, they do not flash
            else rooms.Light.Set(zone, lamps);
        }
    }
}
