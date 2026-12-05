using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Skylark
{
    internal enum DriveMode : byte { Auto, Ev, Hybrid }

    internal sealed class SkylarkDrive : MonoBehaviour
    {
        private const float EnterBelow = .55f, LeaveAbove = .62f, EnterCharge = .25f;

        internal const float Floor = .05f;

        internal const float ShotCharge = .001f;
        private const float Heat = .2f, FanNoise = .45f, TurbineNoise = .15f, EvThrust = .92f;
        private const float BoostGain = .15f, BoostIn = .35f, BoostOut = .1f, BoostDrain = .02f, BoostMaxSpeed = 100f;
        private const float LimitSink = -1f, LimitSeconds = 2f, HeavyRatio = 1.05f;

        private const float IntakeClosed = 37.5f, ShutterClosed = 72f, DoorSeconds = 1f;
        private static readonly HashSet<Unit> Silent = new HashSet<Unit>();
        private static readonly string[] Percent = new string[101], Words = { "AUTO EV", "AUTO HYB", "EV", "HYBRID", "CHARGING", "BOOST", "DRY EV", "HEAVY" };
        private static readonly string[] Texts = new string[Words.Length * 2];
        private static readonly float[] Ticks = { EnterCharge, Floor };
        private static Aircraft gaugeAircraft;
        private static SkylarkDrive gaugeDrive;

        [SerializeField] private Transform[] intakeDoors, exhaustShutters;
        [SerializeField] private Renderer[] exhaustGlows;
        private MaterialPropertyBlock exhaustBlock;
        private float shownGlow = -1f;
        private SkylarkHinge[] hinges;
        private UnitPart[] doorParts;
        private UnitPart tailPart;
        private Aircraft aircraft;
        private SkylarkDamage damage;
        private ControlInputs inputs;
        private Turbofan engine;
        private JetNozzle[] nozzles;
        private DuctedThrustSystem propulsion;
        private AudioSource turbine;
        private SkylarkMast mast;
        private float[] irMin, irMax, fanVolume, fanPitch, fanLoad;
        private float fuelMin, fuelMax, turbineVolume, thrust, loss, sinking, nextSlow, born, appliedFanCap = 1f;
        private int warned, gunAmmo = -1;
        private float nextGun;
        private bool heavyTold, dryTold, engineTold;

        internal float Charge { get; private set; } = 1f;
        internal bool Electric { get; private set; }
        internal bool Boost { get; private set; }
        internal float FanThrustScale => Electric ? EvThrust : Boost ? 1f + BoostGain : 1f;

        internal bool Dry { get; private set; }

        internal bool Heavy { get; private set; }
        internal float ThrustToWeight { get; private set; } = 2f;
        internal DriveMode Mode { get; private set; }

        internal int GunShots { get; private set; }
        internal float GunDrain { get; private set; }

        internal static bool IsSilent(Unit unit) => Silent.Contains(unit);

        internal static readonly List<SkylarkDrive> All = new List<SkylarkDrive>();

        internal void Configure(Dictionary<string, Transform> nodes)
        {
            Transform[] Pair(string name) => new[] { nodes.TryGetValue(name + "_L", out Transform l) ? l : null, nodes.TryGetValue(name + "_R", out Transform r) ? r : null };
            intakeDoors = Pair("Intake_Door");
            exhaustShutters = Pair("Exhaust_Shutter");
            exhaustGlows = new[]
            {
                nodes.TryGetValue("ExhaustGlow_L", out Transform gl) ? gl.GetComponent<Renderer>() : null,
                nodes.TryGetValue("ExhaustGlow_R", out Transform gr) ? gr.GetComponent<Renderer>() : null
            };
        }

        private void Awake()
        {
            aircraft = GetComponent<Aircraft>();
            damage = GetComponent<SkylarkDamage>();
            born = Time.time;
            inputs = aircraft.GetInputs();
            mast = GetComponent<SkylarkMast>();
            tailPart = exhaustShutters != null && exhaustShutters.Length > 0 && exhaustShutters[0] != null
                ? exhaustShutters[0].GetComponentInParent<UnitPart>(true) : null;
            All.Add(this);
            engine = GetComponentInChildren<Turbofan>();
            propulsion = GetComponent<DuctedThrustSystem>();
            nozzles = propulsion.nozzles;
            turbine = engine.turbineAudio;
            turbineVolume = turbine != null ? turbine.volume : 0f;
            fuelMin = engine.fuelConsumptionMin;
            fuelMax = engine.fuelConsumptionMax;
            loss = engine.parasiticThrustLoss;
            thrust = engine.staticThrust;
            irMin = new float[nozzles.Length]; irMax = new float[nozzles.Length]; fanVolume = new float[nozzles.Length];
            fanPitch = new float[nozzles.Length]; fanLoad = new float[nozzles.Length];
            for (int i = 0; i < nozzles.Length; i++)
            {
                irMin[i] = nozzles[i].IRMin;
                irMax[i] = nozzles[i].IRMax;
                fanVolume[i] = nozzles[i].thrustMaxVolume;
                fanPitch[i] = nozzles[i].thrustAudio != null ? nozzles[i].thrustAudio.pitch : 1f;
                fanLoad[i] = 1f;
            }
            var list = new List<SkylarkHinge>();
            var partList = new List<UnitPart>();
            for (int i = 0; i < 2; i++)
            {
                float side = i == 0 ? 1f : -1f;
                if (intakeDoors[i] != null)
                {
                    list.Add(new SkylarkHinge(transform, intakeDoors[i], Vector3.up, side * IntakeClosed));
                    partList.Add(intakeDoors[i].GetComponentInParent<UnitPart>(true));
                }
                if (exhaustShutters[i] != null)
                {
                    list.Add(new SkylarkHinge(transform, exhaustShutters[i], Vector3.up, side * ShutterClosed));
                    partList.Add(exhaustShutters[i].GetComponentInParent<UnitPart>(true));
                }
            }
            hinges = list.ToArray();
            doorParts = partList.ToArray();
        }

        internal void SetMode(DriveMode mode)
        {
            if (mode == Mode) return;
            Mode = mode;
            if (GameManager.IsLocalAircraft(aircraft)) SkylarkControl.Say("DRIVE: " + (mode == DriveMode.Auto ? "AUTO" : mode == DriveMode.Ev ? "EV, SILENT" : "HYBRID"));
        }

        private void Update()
        {
            bool local = GameManager.IsLocalAircraft(aircraft);
            if (Time.time >= nextSlow) Sample(local);
            float demand = Mathf.Clamp01(engine.GetThrustRatio());
            bool running = aircraft.Ignition && !aircraft.disabled;
            bool engineLost = damage != null && damage.EngineLost;
            bool noTurbine = Dry || engineLost;
            if (Mode == DriveMode.Ev && running && !noTurbine && GameAccess.IsServer())
            {
                bool limit = Electric && inputs.throttle > .95f && aircraft.speed < 30f && aircraft.rb.velocity.y < LimitSink;
                sinking = limit ? sinking + Time.deltaTime : 0f;

                if (Charge <= Floor || sinking > LimitSeconds)
                {
                    Mode = DriveMode.Hybrid;
                    if (local) SkylarkControl.Say(Charge <= Floor ? "BATTERY LOW, HYBRID" : "EV LIMIT: TOO HEAVY, HYBRID");
                    sinking = 0f;
                    SkylarkNet.Broadcast(aircraft);
                }
            }
            bool electric = running && (noTurbine ? Charge > 0f
                : Mode == DriveMode.Ev || Mode == DriveMode.Auto && (Electric ? demand < LeaveAbove && Charge > Floor : demand < EnterBelow && Charge > EnterCharge));
            bool boost = running && !electric && !noTurbine && aircraft.speed < BoostMaxSpeed
                && (Boost ? inputs.throttle > .85f && Charge > BoostOut : inputs.throttle > .95f && Charge > BoostIn);
            float fanCap = damage != null ? damage.FanThrustCapacity : 1f;
            if (electric != Electric || boost != Boost || Mathf.Abs(fanCap - appliedFanCap) > .02f) Apply(electric, boost, fanCap);
            float rate = Electric ? -(.0015f + .005f * demand) : Boost ? -BoostDrain : running && !noTurbine ? .012f : 0f;
            Charge = Mathf.Clamp01(Charge + rate * Time.deltaTime);
            if (GameAccess.IsServer() && Time.time >= nextGun) CountShots();
            if (local) Warn();
            FanSound(demand);
        }

        // Each fan sounds its own share of the thrust: a hard move pitches the loaded fans up and the unloaded ones down, and in
        // the hover the whole note follows power. Fades out with the nozzle angle, so PLANE cruise sounds as before.
        private void FanSound(float demand)
        {
            float hover = Mathf.Clamp01(Mathf.Sin(propulsion.angle * Mathf.Deg2Rad));
            float power = Mathf.Lerp(1f, Mathf.Lerp(.8f, 1.25f, demand), hover);
            float follow = 1f - Mathf.Exp(-14f * Time.deltaTime);
            for (int i = 0; i < nozzles.Length; i++)
            {
                JetNozzle nozzle = nozzles[i];
                if (nozzle == null || nozzle.thrustAudio == null) continue;
                if (damage != null && (damage.IsFanDetached(i) || damage.FanHealth(i) <= 0f))
                {
                    nozzle.thrustMaxVolume = 0f;
                    if (nozzle.thrustAudio.isPlaying) nozzle.thrustAudio.Stop();
                    continue;
                }
                float load = nozzle.thrustProportion > 0f ? Mathf.Clamp(nozzle.priority / nozzle.thrustProportion, .4f, 1.7f) : 1f;
                fanLoad[i] = Mathf.Lerp(fanLoad[i], Mathf.Lerp(1f, load, hover), follow);
                nozzle.thrustMaxVolume = fanVolume[i] * (Electric ? FanNoise : 1f) * Mathf.Lerp(.7f, 1.4f, Mathf.InverseLerp(.4f, 1.7f, fanLoad[i]));
                nozzle.thrustAudio.pitch = fanPitch[i] * power * (1f + .3f * (fanLoad[i] - 1f));
            }
        }

        private void CountShots()
        {
            nextGun = Time.time + .1f;
            if (aircraft.weaponStations.Count == 0 || aircraft.weaponStations[0].WeaponInfo != SkylarkWeapons.Halberd) return;
            int ammo = aircraft.weaponStations[0].Ammo;
            if (gunAmmo >= 0 && ammo < gunAmmo)
            {
                int shots = gunAmmo - ammo;
                float before = Charge;
                Charge = Mathf.Clamp01(Charge - shots * ShotCharge);
                GunShots += shots;
                GunDrain += before - Charge;
            }
            gunAmmo = ammo;
        }

        private void Sample(bool local)
        {
            nextSlow = Time.time + 1f;
            bool dry = aircraft.GetFuelQuantity() <= .5f;
            if (dry != Dry)
            {
                Dry = dry;
                if (dry && local && !dryTold) { dryTold = true; SkylarkControl.Say("FUEL OUT: BATTERY ONLY, " + Mathf.RoundToInt(Charge * 100f) + "%"); }
            }

            if (damage != null && damage.EngineLost && !engineTold)
            {
                engineTold = true;
                if (local) SkylarkControl.Say("ENGINE LOST: BATTERY ONLY, " + Mathf.RoundToInt(Charge * 100f) + "%");
            }
            if (!local || Time.time < born + 3f) return;
            ThrustToWeight = SkylarkTemplate.MaxThrust /(aircraft.GetMass() * 9.81f);
            Heavy = ThrustToWeight < HeavyRatio;
            if (Heavy && !heavyTold && aircraft.radarAlt < 2f)
            {
                heavyTold = true;
                SkylarkControl.Say("HEAVY: T/W " + ThrustToWeight.ToString("0.00") + ", SLOW CLIMB, BOOST AT FULL POWER");
            }
        }

        private void Warn()
        {
            if (Charge > .3f) { warned = 0; return; }
            int level = Dry && Charge <= 0f ? 3 : Charge < .1f ? 2 : Charge < EnterCharge ? 1 : 0;
            if (level <= warned || !(Electric || Boost || Dry)) return;
            warned = level;
            SkylarkControl.Say(level == 3 ? "BATTERY EMPTY: NO LIFT" : "BATTERY " + Mathf.RoundToInt(Charge * 100f) + "%", level == 1 ? 4f : 6f);
        }

        internal void SyncCharge(float charge) => Charge = Mathf.Clamp01(charge);

        private void LateUpdate()
        {
            for (int i = 0; i < hinges.Length; i++)
                if (doorParts[i] == null || !doorParts[i].IsDetached())
                    hinges[i].Step(Electric ? 1f : 0f, DoorSeconds, Time.deltaTime);
            if (exhaustGlows != null && exhaustGlows.Length > 0)
            {
                if (exhaustBlock == null) exhaustBlock = new MaterialPropertyBlock();
                bool hot = aircraft.Ignition && !aircraft.disabled && !Electric && !Dry
                    && (damage == null || !damage.EngineLost) && (tailPart == null || !tailPart.IsDetached());
                float level = hot ? (Boost ? 1f : Mathf.Lerp(.25f, .72f, Mathf.Clamp01(engine.GetThrustRatio()))) : 0f;
                if (Mathf.Abs(level - shownGlow) > .04f)
                {
                    shownGlow = level;
                    Color baseCol = Color.Lerp(new Color(.05f, .05f, .05f), new Color(.95f, .38f, .08f), level);
                    Color emitCol = new Color(1.4f, .46f, .08f) * level;
                    foreach (Renderer glow in exhaustGlows)
                        if (glow != null) SkylarkMeshKit.SetLamp(glow, exhaustBlock, baseCol, emitCol);
                }
            }
        }

        private void Apply(bool electric, bool boost, float fanCap)
        {
            Electric = electric;
            Boost = boost;
            appliedFanCap = fanCap;
            if (electric) Silent.Add(aircraft); else Silent.Remove(aircraft);
            for (int i = 0; i < nozzles.Length; i++)
            {
                if (nozzles[i] == null) continue;
                nozzles[i].IRMin = irMin[i] * (electric ? Heat : 1f);
                nozzles[i].IRMax = irMax[i] * (electric ? Heat : 1f);
            }
            engine.fuelConsumptionMin = electric ? 0f : fuelMin;
            engine.fuelConsumptionMax = electric ? 0f : fuelMax;

            float baseRatio = electric ? EvThrust * EvThrust : boost ? 1f + BoostGain : 1f;
            engine.staticThrust = electric ? thrust * EvThrust : thrust;
            engine.parasiticThrustLoss = loss + thrust * (electric ? EvThrust : 1f) - thrust * baseRatio * fanCap;
            if (turbine != null) turbine.volume = turbineVolume * (electric ? TurbineNoise : 1f);
        }

        private void OnDestroy()
        {
            Silent.Remove(aircraft);
            All.Remove(this);
        }

        internal static void ResetStatic()
        {
            gaugeAircraft = null;
            gaugeDrive = null;
            Silent.Clear();
            All.Clear();
        }

        private static SkylarkDrive LocalDrive()
        {
            if (!GameManager.GetLocalAircraft(out Aircraft mine) || mine == null || mine.disabled) return null;
            if (mine != gaugeAircraft) { gaugeAircraft = mine; gaugeDrive = mine.GetComponent<SkylarkDrive>(); }
            return gaugeDrive;
        }

        internal static bool ReadGauge(out GaugeSpec gauge)
        {
            gauge = default;
            SkylarkDrive drive = LocalDrive();
            if (drive == null) return false;
            int percent = Mathf.Clamp(Mathf.RoundToInt(drive.Charge * 100f), 0, 100);
            int word = drive.Dry ? 6 : drive.Boost ? 5 : drive.Heavy && !drive.Electric ? 7 : drive.Mode == DriveMode.Auto ? (drive.Electric ? 0 : 1)
                : drive.Electric ? 2 : drive.Charge < EnterCharge ? 4 : 3;
            bool c2 = drive.mast != null && drive.mast.Deployed;
            int key = word * 2 + (c2 ? 1 : 0);
            bool low = drive.Charge < .15f && (drive.Electric || drive.Boost);
            gauge = new GaugeSpec
            {
                Id = "drive", Label = "SKYLARK", Kind = GaugeKind.Bar, Value = drive.Charge,
                Text = Texts[key] ?? (Texts[key] = Words[word] + (c2 ? " C2" : "")),
                Sub = Percent[percent] ?? (Percent[percent] = "BAT " + percent),
                Tone = low || word >= 6 ? ScopeTone.Amber : ScopeTone.Ink, Flash = low,
                Ticks = Ticks, TickCount = Ticks.Length, TickTone = ScopeTone.Amber, Rank = 30
            };
            return true;
        }
    }

    [HarmonyPatch]
    internal static class SkylarkSilentRunningPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Unit), nameof(Unit.HasIRSignature));
        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(Unit __instance, ref bool __result)
        {
            try
            {
                if (__result && __instance != null && SkylarkDrive.IsSilent(__instance)) __result = false;
            }
            catch (Exception error) { PatchGuard.Report(nameof(SkylarkSilentRunningPatch), error); }
        }
    }

    [HarmonyPatch]
    internal static class SkylarkBatteryFuelPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Aircraft), nameof(Aircraft.UseFuel));
        private static bool Prepare() => TargetMethod() != null;

        [HarmonyAfter("com.marci.boscalisummer.module.ares")]
        private static bool Prefix(Aircraft __instance, float fuelDrawn, ref bool __result)
        {
            try
            {
                if (fuelDrawn > 0f || __instance == null || !SkylarkDrive.IsSilent(__instance)) return true;
                __result = true;
                return false;
            }
            catch (Exception error)
            {
                PatchGuard.Report(nameof(SkylarkBatteryFuelPatch), error);
                return true;
            }
        }
    }
}
