using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Runtime;

// Stock (index 0) and tuned (index 1) totals of what the parts touch on one airframe.
internal struct TuningReadout
{
    public float Thrust0, Thrust1, Power0, Power1, Reheat0, Reheat1, G0, G1, Roll0, Roll1, Fuel0, Fuel1;
    public float Burn; // fuel-flow multiplier actually applied (1 = stock)
    public int Engines;

    // Extended aerospace telemetry (stock = 0, tuned = 1).
    public float Aoa0, Aoa1;
    public float AoaOverrideCeiling;
    public bool AoaPaddleUnlocked;
    public float Spool0, Spool1;
    public float GTolerance0, GTolerance1;
    public float Rcs0, Rcs1;
    public float PowerCap0, PowerCap1;
    public float PowerChargeRate;
    public bool HasFbw;
    public bool HasPilotGloc;
    public bool HasPowerSupply;

    public bool Has(TuningChannel channel) => channel switch
    {
        TuningChannel.Thrust => Thrust0 > 0f || Power0 > 0f,
        TuningChannel.Reheat => Reheat0 > 0f,
        TuningChannel.FuelBurn => Engines > 0,
        TuningChannel.GLimit => G0 > 0f,
        TuningChannel.RollRate => Roll0 > 0f,
        TuningChannel.FuelCapacity => Fuel0 > 0f,
        TuningChannel.AoaLimiter => HasFbw && Aoa0 > 0f,
        TuningChannel.SpoolRate => Engines > 0 && Spool0 > 0f,
        TuningChannel.GTolerance => HasPilotGloc,
        TuningChannel.Rcs => Rcs0 > 0f,
        TuningChannel.PowerCap => HasPowerSupply && PowerCap0 > 0f,
        _ => false,
    };

    // The first channel is the benefit. A trade-off channel alone cannot make a part compatible.
    public bool Affects(TuningPart part) => part != null && part.Channels.Length > 0 && Has(part.Channels[0]);
}

// Ace Combat style aircraft parts. Every effect scales a verified native field the owning client simulates
// (engines, fly-by-wire limits, fuel tanks, pilot G-LOC, RCS, electrical bus), idempotently from stock.
internal static class AircraftTuning
{
    internal const string ModuleId = "tuning";

    // Vanilla GLOC bloodPumpRate = 0.28f => 0.28 / 0.04 = 7.0G sustained tolerance floor.
    internal const float VanillaSustainedGlocG = 7.0f;

    private sealed class FloatSlot { public float Applied; }

    private static readonly ConditionalWeakTable<object, float[]> stock = new ConditionalWeakTable<object, float[]>();
    private static readonly ConditionalWeakTable<Aircraft, FloatSlot> rcsApplied = new ConditionalWeakTable<Aircraft, FloatSlot>();
    private static readonly ConditionalWeakTable<PowerSupply, FloatSlot> capApplied = new ConditionalWeakTable<PowerSupply, FloatSlot>();
    private static readonly ConditionalWeakTable<PowerSupply, FloatSlot> rateApplied = new ConditionalWeakTable<PowerSupply, FloatSlot>();
    private static readonly List<Turbojet> jetScratch = new List<Turbojet>(8);
    private static readonly List<Turbofan> fanScratch = new List<Turbofan>(8);
    private static readonly List<TurbineEngine> turbineScratch = new List<TurbineEngine>(8);
    private static readonly List<FuelTank> tankScratch = new List<FuelTank>(16);
    private static readonly List<Turbojet> partJetScratch = new List<Turbojet>(4);
    private static readonly List<Turbofan> partFanScratch = new List<Turbofan>(4);
    private static readonly List<TurbineEngine> partTurbineScratch = new List<TurbineEngine>(4);
    private static readonly List<FuelTank> partTankScratch = new List<FuelTank>(8);
    private static ConfigEntry<string> store;
    private static Dictionary<string, List<string>> setups = new Dictionary<string, List<string>>(StringComparer.Ordinal);

    public static int Revision { get; private set; }
    public static string AoaOverrideKeyLabel { get; internal set; } = "LALT";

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
        AoaOverrideKeyLabel = "LALT";
        Revision++;
    }

    // Single-player, the host's own session, or a Boscali host that leaves tuning on; never on a vanilla server.
    public static bool Allowed =>
        MissionProfile.AllowsModule(ModuleId) && (GameAccess.IsServer() || MissionProfile.HasRemoteBattlefieldOverrides);

    public static IReadOnlyList<string> Equipped(AircraftDefinition definition) =>
        definition != null && definition.jsonKey != null && setups.TryGetValue(definition.jsonKey, out List<string> ids)
            ? ids : (IReadOnlyList<string>)Array.Empty<string>();

    public static bool HasAoaLimiter(Aircraft aircraft) =>
        aircraft != null && Allowed && TuningRules.HasAoaLimiter(Equipped(aircraft.definition));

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

    // Shared stock accessor so AoaLimiterController/Patches and AircraftTuning read the exact same FBW baseline.
    internal static bool TryGetFbwStock(ControlsFilter.FlyByWire fbw,
        out float stockAlphaLimiter, out float stockAlphaStrength, out float stockMaxPitchVel)
    {
        if (fbw == null)
        {
            stockAlphaLimiter = AoaLimiterDomain.DefaultStockAlphaLimiterDeg;
            stockAlphaStrength = 0.05f;
            stockMaxPitchVel = 1f;
            return false;
        }
        float[] s = Stock(fbw, () => new[]
        {
            fbw.gLimitPositive,
            fbw.maxRollAngularVel,
            fbw.alphaLimiter,
            fbw.alphaLimiterStrength,
            fbw.maxPitchAngularVel,
        });
        stockAlphaLimiter = s[2];
        stockAlphaStrength = s[3];
        stockMaxPitchVel = s[4];
        return true;
    }

    // Sets every touched field to stock x multiplier (or idempotent additive delta for RCS/PowerSupply),
    // so it is safe to call repeatedly as parts change in the hangar or on spawn.
    public static TuningReadout Apply(Aircraft aircraft, IReadOnlyList<string> ids)
    {
        var r = new TuningReadout { Burn = 1f, PowerChargeRate = 1f };
        if (aircraft == null) return r;
        ids = TuningRules.ForPilot(ids, GameAccess.IsServer());

        float thrust = TuningRules.Multiplier(ids, TuningChannel.Thrust);
        float reheat = TuningRules.Multiplier(ids, TuningChannel.Reheat);
        float burn = r.Burn = TuningRules.Multiplier(ids, TuningChannel.FuelBurn);
        float spool = TuningRules.Multiplier(ids, TuningChannel.SpoolRate);
        bool hasSpool = false;

        try
        {
            CollectEngines(aircraft, jetScratch, fanScratch, turbineScratch);
            for (int i = 0; i < jetScratch.Count; i++)
            {
                Turbojet jet = jetScratch[i];
                float[] s = Stock(jet, () => new[] { jet.maxThrust, jet.fuelConsumptionMin, jet.fuelConsumptionMax, jet.spoolRate });
                jet.maxThrust = s[0] * thrust;
                jet.fuelConsumptionMin = s[1] * burn;
                jet.fuelConsumptionMax = s[2] * burn;
                if (s[3] > 0f)
                {
                    jet.spoolRate = s[3] * spool;
                    hasSpool = true;
                }
                r.Thrust0 += s[0];
                r.Thrust1 += jet.maxThrust;
                r.Engines++;
                ApplyAfterburners(jet.nozzles, reheat, burn, ref r);
            }

            for (int i = 0; i < fanScratch.Count; i++)
            {
                Turbofan fan = fanScratch[i];
                float[] s = Stock(fan, () => new[] { fan.staticThrust, fan.fuelConsumptionMin, fan.fuelConsumptionMax, fan.spoolRate });
                fan.staticThrust = s[0] * thrust;
                fan.fuelConsumptionMin = s[1] * burn;
                fan.fuelConsumptionMax = s[2] * burn;
                if (s[3] > 0f)
                {
                    fan.spoolRate = s[3] * spool;
                    hasSpool = true;
                }
                r.Thrust0 += s[0];
                r.Thrust1 += fan.staticThrust;
                r.Engines++;
                ApplyAfterburners(fan.nozzles, reheat, burn, ref r);
            }

            for (int i = 0; i < turbineScratch.Count; i++)
            {
                TurbineEngine turbine = turbineScratch[i];
                float[] s = Stock(turbine, () => new[] { turbine.maxPower, turbine.maxFuelConsumption, turbine.spoolUpTime });
                turbine.maxPower = s[0] * thrust;
                turbine.maxFuelConsumption = s[1] * burn;
                if (s[2] > 0f)
                {
                    // TurbineEngine.spoolUpTime is inverse (seconds to spool): divide by spool multiplier.
                    turbine.spoolUpTime = s[2] / Mathf.Max(0.25f, spool);
                    hasSpool = true;
                }
                r.Power0 += s[0];
                r.Power1 += turbine.maxPower;
                r.Engines++;
            }

            if (hasSpool)
            {
                r.Spool0 = 1f;
                r.Spool1 = spool;
            }

            ControlsFilter filter = aircraft.GetControlsFilter();
            ControlsFilter.FlyByWire fbw = filter != null ? filter.GetFlyByWire() : null;
            if (fbw != null && fbw.Enabled)
            {
                float[] s = Stock(fbw, () => new[]
                {
                    fbw.gLimitPositive,
                    fbw.maxRollAngularVel,
                    fbw.alphaLimiter,
                    fbw.alphaLimiterStrength,
                    fbw.maxPitchAngularVel,
                });
                bool aoaFitted = TuningRules.HasAoaLimiter(ids);
                fbw.gLimitPositive = s[0] * TuningRules.Multiplier(ids, TuningChannel.GLimit);
                fbw.maxRollAngularVel = s[1] * TuningRules.Multiplier(ids, TuningChannel.RollRate);
                if (aoaFitted)
                {
                    fbw.alphaLimiter = AoaLimiterDomain.CarefreeLimiterDeg(s[2]);
                    fbw.alphaLimiterStrength = AoaLimiterDomain.CarefreeLimiterStrength;
                    fbw.maxPitchAngularVel = s[4] * AoaLimiterDomain.CarefreePitchAuthority;
                }
                else
                {
                    fbw.alphaLimiter = s[2];
                    fbw.alphaLimiterStrength = s[3];
                    fbw.maxPitchAngularVel = s[4];
                }

                r.HasFbw = true;
                r.G0 = s[0];
                r.G1 = fbw.gLimitPositive;
                r.Roll0 = s[1] * Mathf.Rad2Deg;
                r.Roll1 = fbw.maxRollAngularVel * Mathf.Rad2Deg;
                r.Aoa0 = s[2] > 0f ? s[2] : AoaLimiterDomain.DefaultStockAlphaLimiterDeg;
                r.Aoa1 = aoaFitted ? fbw.alphaLimiter : r.Aoa0;
                r.AoaPaddleUnlocked = aoaFitted;
                r.AoaOverrideCeiling = aoaFitted ? AoaLimiterDomain.OverrideCeilingDeg : 0f;
            }

            float fuel = TuningRules.Multiplier(ids, TuningChannel.FuelCapacity);
            bool resized = false;
            CollectFuelTanks(aircraft, tankScratch);
            for (int i = 0; i < tankScratch.Count; i++)
            {
                FuelTank tank = tankScratch[i];
                float[] s = Stock(tank, () => new[] { tank.fuelCapacity });
                float before = tank.fuelCapacity;
                float ratio = before > 0f ? tank.fuelMass / before : 0f;
                tank.fuelCapacity = s[0] * fuel;
                r.Fuel0 += s[0];
                r.Fuel1 += tank.fuelCapacity;
                if (Mathf.Abs(tank.fuelCapacity - before) < 0.01f) continue;
                resized = true;
                // Keep the fill ratio; Refuel also moves the fuel mass onto the tank's part.
                if (tank.part != null && tank.leakRate <= 0f) tank.Refuel(ratio);
            }
            if (resized) aircraft.RecalcFuelCapacity();
        }
        finally
        {
            jetScratch.Clear();
            fanScratch.Clear();
            turbineScratch.Clear();
            tankScratch.Clear();
            partJetScratch.Clear();
            partFanScratch.Clear();
            partTurbineScratch.Clear();
            partTankScratch.Clear();
        }

        // Pilot G-LOC tolerance (CGS). GLOC is added later in PilotPlayerState.EnterState, so we also
        // apply it from TuningGlocPatch when the player enters the cockpit.
        float gTol = TuningRules.Multiplier(ids, TuningChannel.GTolerance);
        r.HasPilotGloc = aircraft.pilots != null && aircraft.pilots.Length > 0;
        if (r.HasPilotGloc)
        {
            r.GTolerance0 = VanillaSustainedGlocG;
            r.GTolerance1 = VanillaSustainedGlocG * gTol;
            for (int i = 0; i < aircraft.pilots.Length; i++)
            {
                Pilot pilot = aircraft.pilots[i];
                if (pilot != null && pilot.TryGetComponent(out GLOC gloc) && gloc != null)
                    ApplyGloc(gloc, ids);
            }
        }

        // RAM Surface Coating: additive delta on base airframe RCS via Unit.ModifyRCS so weapon swaps,
        // missile launches, and stealth systems (Nightjar/Skylark/SV-78) never conflict or invert RCS.
        float baseRcs = aircraft.definition != null ? aircraft.definition.radarSize : 0f;
        if (baseRcs > 0f)
        {
            FloatSlot rcsSlot = rcsApplied.GetOrCreateValue(aircraft);
            float rcsMult = TuningRules.Multiplier(ids, TuningChannel.Rcs);
            float targetDelta = baseRcs * (rcsMult - 1f);
            float diff = targetDelta - rcsSlot.Applied;
            if (Mathf.Abs(diff) > 1e-6f)
            {
                aircraft.ModifyRCS(diff);
                rcsSlot.Applied = targetDelta;
            }
            ReadLiveRcs(aircraft, out r.Rcs0, out r.Rcs1);
        }

        // High-Density Capacitor: additive delta via PowerSupply.ModifyCapacitance so jammer pods and
        // StormcellPod capacitance deltas compose cleanly, plus re-enabling PowerSupply when raised.
        PowerSupply powerSupply = aircraft.GetPowerSupply();
        if (powerSupply != null)
        {
            float[] s = Stock(powerSupply, () => new[] { powerSupply.maxCharge, powerSupply.chargePerRPM, powerSupply.maxPower });
            FloatSlot capSlot = capApplied.GetOrCreateValue(powerSupply);
            float capMult = TuningRules.Multiplier(ids, TuningChannel.PowerCap);
            float targetDelta = s[0] * (capMult - 1f);
            float diff = targetDelta - capSlot.Applied;
            if (Mathf.Abs(diff) > 1e-4f)
            {
                float prevCap = PowerSupplyCompat.Capacity(powerSupply);
                float fillRatio = prevCap > 0f ? Mathf.Clamp01(powerSupply.charge / prevCap) : 0f;
                powerSupply.ModifyCapacitance(diff);
                capSlot.Applied = targetDelta;
                float newCap = PowerSupplyCompat.Capacity(powerSupply);
                if (newCap > 0f)
                {
                    if (fillRatio >= 0.99f) powerSupply.charge = newCap;
                    else powerSupply.charge = Mathf.Clamp(powerSupply.charge, 0f, newCap);
                }
                if (diff > 0f && !powerSupply.enabled) powerSupply.enabled = true;
            }
            // 0.35 keeps recharge-rate modifiers additive (RadarJammer uses ModifyChargeRate too);
            // apply only the tuning delta so neither system overwrites the other.
            float rateTargetDelta = s[1] * (capMult - 1f);
            FloatSlot rateSlot = rateApplied.GetOrCreateValue(powerSupply);
            float rateDiff = rateTargetDelta - rateSlot.Applied;
            if (Mathf.Abs(rateDiff) > 1e-4f)
            {
                powerSupply.ModifyChargeRate(rateDiff);
                rateSlot.Applied = rateTargetDelta;
            }
            powerSupply.maxPower = s[2] * capMult;

            float totalCap = PowerSupplyCompat.Capacity(powerSupply);
            float baseCap = totalCap - capSlot.Applied;
            if (baseCap <= 0f) baseCap = s[0];
            r.HasPowerSupply = baseCap > 0f;
            r.PowerCap0 = Mathf.Max(0f, baseCap);
            r.PowerCap1 = Mathf.Max(0f, totalCap);
            r.PowerChargeRate = capMult;
        }

        return r;
    }

    public static void ApplyGloc(GLOC gloc, IReadOnlyList<string> ids)
    {
        if (gloc == null) return;
        float[] s = Stock(gloc, () => new[] { gloc.bloodPumpRate, gloc.staminaRecoveryRate });
        float gTol = TuningRules.Multiplier(ids, TuningChannel.GTolerance);
        float staminaMult = 1f + (gTol - 1f) * 1.25f;
        gloc.bloodPumpRate = s[0] * gTol;
        gloc.staminaRecoveryRate = s[1] * staminaMult;
    }

    public static void ApplyGlocForAircraft(Aircraft aircraft, GLOC gloc)
    {
        if (aircraft == null || gloc == null || !aircraft.LocalSim || !Allowed) return;
        ApplyGloc(gloc, Equipped(aircraft.definition));
    }

    // Zero-alloc live RCS readout so HangarConsole stays synchronized with native RCS after
    // Unity completes end-of-frame OnDestroy on swapped weapon mounts.
    public static bool ReadLiveRcs(Aircraft aircraft, out float rcs0, out float rcs1)
    {
        rcs0 = 0f;
        rcs1 = 0f;
        if (aircraft == null || aircraft.definition == null) return false;
        float baseRcs = aircraft.definition.radarSize;
        if (baseRcs <= 0f) return false;
        float applied = rcsApplied.TryGetValue(aircraft, out FloatSlot slot) ? slot.Applied : 0f;
        float baseline = aircraft.RCS - applied;
        if (baseline <= 0f) baseline = baseRcs;
        rcs0 = baseline;
        rcs1 = Mathf.Max(0.0001f, baseline + applied);
        return true;
    }

    public static bool SyncLiveRcs(Aircraft aircraft, ref TuningReadout readout)
    {
        if (!ReadLiveRcs(aircraft, out float rcs0, out float rcs1)) return false;
        if (Mathf.Abs(readout.Rcs0 - rcs0) <= 1e-4f && Mathf.Abs(readout.Rcs1 - rcs1) <= 1e-4f) return false;
        readout.Rcs0 = rcs0;
        readout.Rcs1 = rcs1;
        return true;
    }

    private static void ApplyAfterburners(JetNozzle[] nozzles, float reheat, float burn, ref TuningReadout r)
    {
        if (nozzles == null) return;
        for (int n = 0; n < nozzles.Length; n++)
        {
            JetNozzle nozzle = nozzles[n];
            if (nozzle == null || nozzle.afterburners == null) continue;
            for (int aIdx = 0; aIdx < nozzle.afterburners.Length; aIdx++)
            {
                JetNozzle.Afterburner stage = nozzle.afterburners[aIdx];
                if (stage == null) continue;
                float[] a = Stock(stage, () => new[] { stage.thrust, stage.fuelConsumption });
                stage.thrust = a[0] * reheat;
                stage.fuelConsumption = a[1] * burn;
                r.Reheat0 += a[0];
                r.Reheat1 += stage.thrust;
            }
        }
    }

    // Nuclear Option unparents wing/body UnitParts after spawn, so aircraft.GetComponentsInChildren
    // misses detached-hierarchy tanks and wing-mounted engines. Prefer the aircraft's own registries
    // (populated by FuelTank.Awake and Turbojet/Turbofan.Awake/TurbineEngine.OnEnable) with a
    // deduplicated hierarchy + GetAllParts() fallback if a registry is empty.
    internal static void CollectFuelTanks(Aircraft aircraft, List<FuelTank> dst)
    {
        dst.Clear();
        if (aircraft == null) return;

        List<FuelTank> registered = aircraft.GetFuelTanks();
        if (registered != null && registered.Count > 0)
        {
            for (int i = 0; i < registered.Count; i++)
            {
                FuelTank tank = registered[i];
                if (tank != null && !dst.Contains(tank)) dst.Add(tank);
            }
            if (dst.Count > 0) return;
        }

        partTankScratch.Clear();
        aircraft.GetComponentsInChildren(true, partTankScratch);
        AddUnique(partTankScratch, dst);
        List<UnitPart> parts = aircraft.GetAllParts();
        if (parts != null)
        {
            for (int i = 0; i < parts.Count; i++)
            {
                UnitPart part = parts[i];
                if (part == null) continue;
                partTankScratch.Clear();
                part.GetComponentsInChildren(true, partTankScratch);
                AddUnique(partTankScratch, dst);
            }
        }
        partTankScratch.Clear();
    }

    internal static void CollectEngines(Aircraft aircraft,
        List<Turbojet> jets, List<Turbofan> fans, List<TurbineEngine> turbines)
    {
        jets.Clear();
        fans.Clear();
        turbines.Clear();
        if (aircraft == null) return;

        List<IEngine> registered = aircraft.engineStates;
        if (registered != null && registered.Count > 0)
        {
            for (int i = 0; i < registered.Count; i++)
            {
                IEngine engine = registered[i];
                if (engine is Turbojet jet && jet != null)
                {
                    if (!jets.Contains(jet)) jets.Add(jet);
                }
                else if (engine is Turbofan fan && fan != null)
                {
                    if (!fans.Contains(fan)) fans.Add(fan);
                }
                else if (engine is TurbineEngine turbine && turbine != null)
                {
                    if (!turbines.Contains(turbine)) turbines.Add(turbine);
                }
            }
            if (jets.Count > 0 || fans.Count > 0 || turbines.Count > 0) return;
        }

        partJetScratch.Clear();
        aircraft.GetComponentsInChildren(true, partJetScratch);
        AddUnique(partJetScratch, jets);
        partFanScratch.Clear();
        aircraft.GetComponentsInChildren(true, partFanScratch);
        AddUnique(partFanScratch, fans);
        partTurbineScratch.Clear();
        aircraft.GetComponentsInChildren(true, partTurbineScratch);
        AddUnique(partTurbineScratch, turbines);

        List<UnitPart> parts = aircraft.GetAllParts();
        if (parts != null)
        {
            for (int i = 0; i < parts.Count; i++)
            {
                UnitPart part = parts[i];
                if (part == null) continue;
                partJetScratch.Clear();
                part.GetComponentsInChildren(true, partJetScratch);
                AddUnique(partJetScratch, jets);
                partFanScratch.Clear();
                part.GetComponentsInChildren(true, partFanScratch);
                AddUnique(partFanScratch, fans);
                partTurbineScratch.Clear();
                part.GetComponentsInChildren(true, partTurbineScratch);
                AddUnique(partTurbineScratch, turbines);
            }
        }
        partJetScratch.Clear();
        partFanScratch.Clear();
        partTurbineScratch.Clear();
    }

    private static void AddUnique<T>(List<T> src, List<T> dst) where T : UnityEngine.Object
    {
        for (int i = 0; i < src.Count; i++)
        {
            T item = src[i];
            if (item != null && !dst.Contains(item)) dst.Add(item);
        }
    }

    private static float[] Stock(object key, Func<float[]> read)
    {
        if (stock.TryGetValue(key, out float[] values)) return values;
        values = read();
        stock.Add(key, values);
        return values;
    }
}
