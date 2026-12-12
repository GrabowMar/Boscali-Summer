using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Runtime;

// Stock (index 0) and tuned (index 1) totals of what the parts touch on one airframe.
internal struct TuningReadout
{
    public float Thrust0, Thrust1, Power0, Power1, Reheat0, Reheat1, G0, G1, Roll0, Roll1, Fuel0, Fuel1;
    public float Burn; // fuel-flow multiplier actually applied (1 = stock)
    public int Engines;

    public bool Has(TuningChannel channel) => channel switch
    {
        TuningChannel.Thrust => Thrust0 > 0f || Power0 > 0f,
        TuningChannel.Reheat => Reheat0 > 0f,
        TuningChannel.FuelBurn => Engines > 0,
        TuningChannel.GLimit => G0 > 0f,
        TuningChannel.RollRate => Roll0 > 0f,
        _ => Fuel0 > 0f,
    };

    // The first channel is the benefit. A fuel penalty alone cannot make a part compatible.
    public bool Affects(TuningPart part) => part != null && part.Channels.Length > 0 && Has(part.Channels[0]);
}

// Ace Combat style aircraft parts. Every effect scales a field the owning client simulates (engines,
// fly-by-wire limits, fuel tanks), so applying it to the local aircraft is enough in multiplayer too.
internal static class AircraftTuning
{
    internal const string ModuleId = "tuning";

    private static readonly ConditionalWeakTable<object, float[]> stock = new ConditionalWeakTable<object, float[]>();
    private static ConfigEntry<string> store;
    private static Dictionary<string, List<string>> setups = new Dictionary<string, List<string>>(StringComparer.Ordinal);

    public static int Revision { get; private set; }

    public static void Configure(ConfigEntry<string> entry)
    {
        store = entry;
        setups = TuningRules.Parse(entry != null ? entry.Value : null);
        Revision++;
    }

    public static void Reset()
    {
        store = null;
        setups.Clear();
        Revision++;
    }

    // Single-player, the host's own session, or a Boscali host that leaves tuning on; never on a vanilla server.
    public static bool Allowed =>
        MissionProfile.AllowsModule(ModuleId) && (GameAccess.IsServer() || MissionProfile.HasRemoteBattlefieldOverrides);

    public static IReadOnlyList<string> Equipped(AircraftDefinition definition) =>
        definition != null && definition.jsonKey != null && setups.TryGetValue(definition.jsonKey, out List<string> ids)
            ? ids : (IReadOnlyList<string>)Array.Empty<string>();

    public static bool Toggle(AircraftDefinition definition, string partId)
    {
        if (definition == null || string.IsNullOrEmpty(definition.jsonKey) || TuningCatalog.Find(partId) == null) return false;
        var ids = new List<string>(Equipped(definition));
        if (!ids.Remove(partId))
        {
            if (!TuningRules.CanEquip(ids, partId)) return false;
            ids.Add(partId);
        }
        Save(definition.jsonKey, ids);
        return true;
    }

    public static void Clear(AircraftDefinition definition)
    {
        if (definition != null && !string.IsNullOrEmpty(definition.jsonKey)) Save(definition.jsonKey, new List<string>());
    }

    public static void Restore(AircraftDefinition definition, IReadOnlyList<string> ids)
    {
        if (Allowed && definition != null && !string.IsNullOrEmpty(definition.jsonKey))
            Save(definition.jsonKey, new List<string>(ids));
    }

    private static void Save(string key, List<string> ids)
    {
        if (ids.Count == 0) setups.Remove(key);
        else setups[key] = TuningRules.Sanitize(ids);
        if (store != null) store.Value = TuningRules.Format(setups);
        Revision++;
    }

    // Sets every touched field to stock x multiplier, so it is safe to call again after the parts change.
    public static TuningReadout Apply(Aircraft aircraft, IReadOnlyList<string> ids)
    {
        var r = new TuningReadout { Burn = 1f };
        if (aircraft == null) return r;
        float thrust = TuningRules.Multiplier(ids, TuningChannel.Thrust);
        float reheat = TuningRules.Multiplier(ids, TuningChannel.Reheat);
        float burn = r.Burn = TuningRules.Multiplier(ids, TuningChannel.FuelBurn);

        foreach (Turbojet jet in aircraft.GetComponentsInChildren<Turbojet>(true))
        {
            float[] s = Stock(jet, () => new[] { jet.maxThrust, jet.fuelConsumptionMin, jet.fuelConsumptionMax });
            jet.maxThrust = s[0] * thrust;
            jet.fuelConsumptionMin = s[1] * burn;
            jet.fuelConsumptionMax = s[2] * burn;
            r.Thrust0 += s[0]; r.Thrust1 += jet.maxThrust; r.Engines++;
            if (jet.nozzles == null) continue;
            foreach (JetNozzle nozzle in jet.nozzles)
            {
                if (nozzle == null || nozzle.afterburners == null) continue;
                foreach (JetNozzle.Afterburner stage in nozzle.afterburners)
                {
                    if (stage == null) continue;
                    float[] a = Stock(stage, () => new[] { stage.thrust, stage.fuelConsumption });
                    stage.thrust = a[0] * reheat;
                    stage.fuelConsumption = a[1] * burn;
                    r.Reheat0 += a[0]; r.Reheat1 += stage.thrust;
                }
            }
        }

        foreach (Turbofan fan in aircraft.GetComponentsInChildren<Turbofan>(true))
        {
            float[] s = Stock(fan, () => new[] { fan.staticThrust, fan.fuelConsumptionMin, fan.fuelConsumptionMax });
            fan.staticThrust = s[0] * thrust;
            fan.fuelConsumptionMin = s[1] * burn;
            fan.fuelConsumptionMax = s[2] * burn;
            r.Thrust0 += s[0]; r.Thrust1 += fan.staticThrust; r.Engines++;
        }

        foreach (TurbineEngine turbine in aircraft.GetComponentsInChildren<TurbineEngine>(true))
        {
            float[] s = Stock(turbine, () => new[] { turbine.maxPower, turbine.maxFuelConsumption });
            turbine.maxPower = s[0] * thrust;
            turbine.maxFuelConsumption = s[1] * burn;
            r.Power0 += s[0]; r.Power1 += turbine.maxPower; r.Engines++;
        }

        ControlsFilter filter = aircraft.GetControlsFilter();
        ControlsFilter.FlyByWire fbw = filter != null ? filter.GetFlyByWire() : null;
        if (fbw != null && fbw.Enabled)
        {
            float[] s = Stock(fbw, () => new[] { fbw.gLimitPositive, fbw.maxRollAngularVel });
            fbw.gLimitPositive = s[0] * TuningRules.Multiplier(ids, TuningChannel.GLimit);
            fbw.maxRollAngularVel = s[1] * TuningRules.Multiplier(ids, TuningChannel.RollRate);
            r.G0 = s[0]; r.G1 = fbw.gLimitPositive;
            r.Roll0 = s[1] * Mathf.Rad2Deg; r.Roll1 = fbw.maxRollAngularVel * Mathf.Rad2Deg;
        }

        float fuel = TuningRules.Multiplier(ids, TuningChannel.FuelCapacity);
        bool resized = false;
        foreach (FuelTank tank in aircraft.GetComponentsInChildren<FuelTank>(true))
        {
            float[] s = Stock(tank, () => new[] { tank.fuelCapacity });
            float before = tank.fuelCapacity;
            float ratio = before > 0f ? tank.fuelMass / before : 0f;
            tank.fuelCapacity = s[0] * fuel;
            r.Fuel0 += s[0]; r.Fuel1 += tank.fuelCapacity;
            if (Mathf.Abs(tank.fuelCapacity - before) < 0.01f) continue;
            resized = true;
            // Keep the fill ratio; Refuel also moves the fuel mass onto the tank's part.
            if (tank.part != null && tank.leakRate <= 0f) tank.Refuel(ratio);
        }
        if (resized) aircraft.RecalcFuelCapacity();
        return r;
    }

    private static float[] Stock(object key, Func<float[]> read)
    {
        if (stock.TryGetValue(key, out float[] values)) return values;
        values = read();
        stock.Add(key, values);
        return values;
    }
}
