using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage.Serialization;
using Mirage;
using NuclearOption.Networking;

namespace BoscaliSummer.Features.Airframes.Runtime;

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
    [SerializeField] private Transform[] ductAnchors;
    [SerializeField] private Transform[] exhaustAnchors;
    private AircraftThrustFx thrustFx;
    private bool thrustFxReady;
    private SkylarkHinge[] hinges;
    private UnitPart[] doorParts;
    private UnitPart tailPart;
    private Aircraft aircraft;
    private SkylarkDamage damage;
    private ControlInputs inputs;
    private Turbofan engine;
    private JetNozzle[] nozzles;
    private DuctedThrustSystem propulsion;
    private SkylarkMast mast;
    private float[] irMin, irMax;
    private float fuelMin, fuelMax, turbineVolume, flightVolume, thrust, loss, sinking, nextSlow, born, appliedFanCap = 1f;
    private int warned, gunAmmo = -1;
    private float nextGun;
    private bool heavyTold, dryTold, engineTold;

    internal Aircraft Owner => aircraft;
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
    internal float ThrustDemand => engine != null ? Mathf.Clamp01(engine.GetThrustRatio()) : 0f;
    internal float RpmRatio => engine != null ? Mathf.Clamp01(engine.GetRPMRatio()) : 0f;
    internal float MastDeployAmount => mast != null ? mast.DeployAmount : 0f;
    internal bool MastDeployed => mast != null && mast.Deployed;
    internal bool TailLost => (damage != null && damage.TailLost) || (tailPart != null && tailPart.IsDetached());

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
        exhaustAnchors = new[]
        {
            nodes.TryGetValue("ExhaustGlow_L", out Transform eal) ? eal : null,
            nodes.TryGetValue("ExhaustGlow_R", out Transform ear) ? ear : null
        };
        ductAnchors = new[]
        {
            nodes.TryGetValue("Duct_FL", out Transform dfl) ? dfl : null,
            nodes.TryGetValue("Duct_FR", out Transform dfr) ? dfr : null,
            nodes.TryGetValue("Duct_RL", out Transform drl) ? drl : null,
            nodes.TryGetValue("Duct_RR", out Transform drr) ? drr : null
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
        turbineVolume = engine.turbineAudioVolume;
        flightVolume = aircraft.flightSoundVolume;
        fuelMin = engine.fuelConsumptionMin;
        fuelMax = engine.fuelConsumptionMax;
        loss = engine.parasiticThrustLoss;
        thrust = engine.staticThrust;
        irMin = new float[nozzles.Length]; irMax = new float[nozzles.Length];
        for (int i = 0; i < nozzles.Length; i++)
        {
            irMin[i] = nozzles[i].IRMin;
            irMax[i] = nozzles[i].IRMax;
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
        InitThrustFx();
    }

    private void InitThrustFx()
    {
        if (Application.isBatchMode || GameManager.IsHeadless || aircraft == null) return;
        int ductCount = ductAnchors != null ? ductAnchors.Length : 0;
        int exhCount = exhaustAnchors != null ? exhaustAnchors.Length : 0;
        int valid = 0;
        for (int i = 0; i < ductCount; i++)
            if (ductAnchors[i] != null) valid++;
        for (int i = 0; i < exhCount; i++)
            if (exhaustAnchors[i] != null) valid++;
        if (valid == 0) return;

        // Quad electric tilt-ducts emit cool cyan helical wash rings along duct local -Z (radius matched to TeIn = 1.10 m).
        AircraftThrustProfile ductProfile = AircraftThrustProfile.ForPreset(AircraftThrustPreset.ElectricTiltDuct)
            .WithPlumeEnabled(core: false, outer: false, glow: false, shimmer: false)
            .WithWashRing(true, washRadius: 1.25f);
        // Shuttered tail turbogenerator exhausts drive smooth HDR _EmissionColor on ExhaustGlow_L/R (no flame plumes).
        AircraftThrustProfile exhaustProfile = AircraftThrustProfile.ForPreset(AircraftThrustPreset.ElectricTiltDuct)
            .WithPlumeEnabled(core: false, outer: false, glow: true, shimmer: false)
            .WithWashRing(false)
            .WithLowIrFloor(0f);

        var specs = new AircraftThrustEmitterSpec[valid];
        int idx = 0;
        for (int i = 0; i < ductCount; i++)
        {
            if (ductAnchors[i] == null) continue;
            specs[idx++] = AircraftThrustEmitterSpec.Create(
                ductAnchors[i],
                ductProfile,
                groupId: i,
                scale: 0.86f,
                localOffset: new Vector3(0f, 0f, -0.275f));
        }
        for (int i = 0; i < exhCount; i++)
        {
            if (exhaustAnchors[i] == null) continue;
            Renderer glowR = exhaustGlows != null && i < exhaustGlows.Length ? exhaustGlows[i] : null;
            specs[idx++] = AircraftThrustEmitterSpec.Create(
                exhaustAnchors[i],
                exhaustProfile,
                groupId: 4,
                scale: 0.28f,
                localOffset: new Vector3(0f, 0f, -0.08f),
                externalGlowRenderer: glowR);
        }
        thrustFx = AircraftThrustFx.Install(aircraft, specs, autoSampleThrottle: false);
        thrustFxReady = thrustFx != null;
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
            bool limit = Electric && inputs.throttle > .95f && aircraft.speed < 30f && aircraft.rb.linearVelocity.y < LimitSink;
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
            if (dry && local && !dryTold) { dryTold = true; SkylarkControl.Say("FUEL OUT. BATTERY ONLY, " + Mathf.RoundToInt(Charge * 100f) + "%"); }
        }

        if (damage != null && damage.EngineLost && !engineTold)
        {
            engineTold = true;
            if (local) SkylarkControl.Say("ENGINE LOST. BATTERY ONLY, " + Mathf.RoundToInt(Charge * 100f) + "%");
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
        SkylarkControl.Say(level == 3 ? "BATTERY EMPTY. NO LIFT" : "BATTERY " + Mathf.RoundToInt(Charge * 100f) + "%", level == 1 ? 4f : 6f);
    }

    internal void SyncCharge(float charge) => Charge = Mathf.Clamp01(charge);

    private void LateUpdate()
    {
        for (int i = 0; i < hinges.Length; i++)
            if (doorParts[i] == null || !doorParts[i].IsDetached())
                hinges[i].Step(Electric ? 1f : 0f, DoorSeconds, Time.deltaTime);
        if (thrustFxReady && thrustFx != null)
        {
            bool running = aircraft.Ignition && !aircraft.disabled;
            bool engineLost = damage != null && damage.EngineLost;
            bool noTurbine = Dry || engineLost;
            bool tailLost = (damage != null && damage.TailLost) || (tailPart != null && tailPart.IsDetached());
            float demand = engine != null ? Mathf.Clamp01(engine.GetThrustRatio()) : 0f;
            float rpm = engine != null ? Mathf.Clamp01(engine.GetRPMRatio()) : 0f;
            float ductSuppression = Electric ? 0.42f : Boost ? 1.0f : 0.85f;
            float ductDemand = Boost ? Mathf.Clamp01(demand * 1.15f) : demand;
            bool powerDead = !running || (Dry && Charge <= 0f);
            for (int i = 0; i < 4; i++)
            {
                float fanHp = damage != null ? damage.FanHealth(i) : 1f;
                bool fanDead = powerDead || (damage != null && damage.IsFanDetached(i)) || fanHp <= 0f;
                var ductInput = AircraftThrustInput.FromThrottle(
                    throttle: ductDemand,
                    rpmRatio: fanDead ? 0f : rpm,
                    abThreshold: 0.88f,
                    airDensity: 0f,
                    suppression: ductSuppression,
                    powerFactor: fanDead ? 0f : fanHp,
                    isShutDown: fanDead);
                thrustFx.SetGroup(i, in ductInput);
            }

            bool tailHot = running && !Electric && !noTurbine && !tailLost;
            float tailThrottle = tailHot ? (Boost ? 1f : Mathf.Lerp(0.30f, 0.88f, demand)) : 0f;
            var tailInput = AircraftThrustInput.FromThrottle(
                throttle: tailThrottle,
                rpmRatio: tailHot ? rpm : 0f,
                abThreshold: 0.85f,
                airDensity: 0f,
                suppression: tailHot ? 1f : 0f,
                powerFactor: tailHot ? 1f : 0f,
                isShutDown: !tailHot);
            thrustFx.SetGroup(4, in tailInput);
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
        // The turbofan rescales its spool loop from turbineAudioVolume every frame.
        engine.turbineAudioVolume = turbineVolume * (electric ? TurbineNoise : 1f);
        // shortcut: 0.35 has one flight roar per aircraft instead of a loop per fan, so the fans' load pitch and the dead-fan
        // cut-out are gone and EV only quiets that roar; give each fan its own AudioSource if the per-fan note is missed.
        aircraft.flightSoundVolume = flightVolume * (electric ? FanNoise : 1f);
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
        if (!MissionProfile.AllowsModule("skylark")) return false;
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

internal sealed class SkylarkMast : MonoBehaviour
{
    private const float Travel = .45f, FoldSeconds = 1.5f, RetractSpeed = 70f;
    internal const float Signature = .05f;
    [SerializeField] private Transform mast;
    [SerializeField] private Renderer beacon;
    private SkylarkHinge hinge;
    private MaterialPropertyBlock beaconBlock;
    private Aircraft aircraft;
    private UnitPart mastPart;
    private bool signed, beaconLit;

    internal bool Deployed { get; private set; }
    internal float DeployAmount { get; private set; }

    internal void Configure(Dictionary<string, Transform> nodes)
    {
        nodes.TryGetValue("C2_Mast", out mast);
        beacon = nodes.TryGetValue("C2_Mast_Beacon", out Transform b) ? b.GetComponent<Renderer>() : null;
    }

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        beaconBlock = new MaterialPropertyBlock();
        if (mast != null)
        {
            mastPart = mast.GetComponentInParent<UnitPart>(true);
            hinge = new SkylarkHinge(transform, mast, Vector3.up, 0f, Vector3.up * Travel);
        }
    }

    private bool MastInoperable => mastPart != null && (mastPart.IsDetached() || mastPart.hitPoints <= 25f);

    internal void Request(bool deploy)
    {
        if (deploy && MastInoperable) { SkylarkControl.Say("C2 MAST: DAMAGED"); return; }
        if (deploy && aircraft.speed > RetractSpeed) { SkylarkControl.Say("C2 MAST: TOO FAST TO RAISE"); return; }
        SkylarkNet.Request(aircraft, SkylarkNet.MastAction, (byte)(deploy ? 1 : 0));
    }

    internal void SetRequested(bool deployed)
    {
        if (deployed && (aircraft.disabled || MastInoperable || aircraft.speed > RetractSpeed)) return;
        ApplyState(deployed);
    }

    internal void ApplyState(bool deployed) => Flip(deployed, false);

    private void Flip(bool deployed, bool tooFast)
    {
        if (deployed == Deployed) return;
        Deployed = deployed;
        Sign(deployed);
        if (GameManager.IsLocalAircraft(aircraft))
            SkylarkControl.Say(deployed ? "C2 ONLINE. STRIKE REACH X1.5, CALLS CHEAPER" : tooFast ? "C2 MAST STOWED. TOO FAST" : "C2 OFFLINE");
    }

    private void Sign(bool on)
    {
        if (on == signed || aircraft == null) return;
        signed = on;
        aircraft.ModifyRCS(on ? Signature : -Signature);
    }

    private void LateUpdate()
    {
        bool inoperable = MastInoperable;
        if (Deployed && (aircraft.disabled || inoperable || aircraft.speed > RetractSpeed) && GameAccess.IsServer())
        {
            Flip(false, !aircraft.disabled && !inoperable);
            SkylarkNet.Broadcast(aircraft);
        }
        if (mastPart == null || !mastPart.IsDetached())
        {
            if (hinge != null) hinge.Step(Deployed ? 1f : 0f, FoldSeconds, Time.deltaTime);
            DeployAmount = Mathf.MoveTowards(DeployAmount, Deployed ? 1f : 0f, Time.deltaTime / FoldSeconds);
        }
        if (beacon != null)
        {
            bool on = Deployed && !aircraft.disabled && !inoperable && aircraft.Ignition && Mathf.FloorToInt(Time.time * 2.5f) % 2 == 0;
            if (on != beaconLit)
            {
                beaconLit = on;
                SkylarkMeshKit.SetLamp(beacon, beaconBlock,
                    on ? new Color(.95f, .58f, .10f) : new Color(.08f, .07f, .06f),
                    on ? new Color(1.4f, .80f, .12f) : Color.black);
            }
        }
    }

    private void OnDestroy() => Sign(false);
}

// Runtime structural damage state for the VS-4 Skylark:
// - Tracks the four lift-fan booms/ducts, turbogenerator fuselage, nose/radome, tail and C2 mast.
// - Exposes fan health, thrust capacity and hover stability to SkylarkDrive / SkylarkFlightMode / SkylarkAnimation.
// - Shuts down detached fan nozzles, triggers server-side detachment in simplePhysics or overkill hits,
//   reveals seam fracture bulkheads + enclosed internal hardware, scorches fittings and syncs repairs.
// Note: all serialized fields use flat arrays of UnityEngine.Object / primitives so Unity's native Object.Instantiate
// clones every reference from the template prefab cleanly.
internal sealed class SkylarkDamage : MonoBehaviour
{
    private static readonly int BaseColorId = ShaderIds.BaseColor;
    private static readonly int ColorId = ShaderIds.Color;

    internal sealed class SeamCap
    {
        public GameObject Visual;
        public UnitPart Owner;
        public UnitPart Neighbor;
        public Vector3 OwnerAnchor;
        public Vector3 NeighborAnchor;
    }

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private AeroPart[] parts;
    [SerializeField] private AeroPart[] fanParts;
    [SerializeField] private AeroPart nosePart, enginePart, tailPart, mastPart, radomePart;

    [SerializeField] private GameObject[] seamVisuals;
    [SerializeField] private UnitPart[] seamOwners, seamNeighbors;
    [SerializeField] private Vector3[] seamOwnerAnchors, seamNeighborAnchors;

    [SerializeField] private GameObject[] internalVisuals;
    [SerializeField] private UnitPart[] internalHosts, internalNeighbors;
    [SerializeField] private int[] internalNeighborStarts, internalNeighborCounts;

    [SerializeField] private GameObject[] ductScorch;

    [SerializeField] private UnitPart[] fittingOwners;
    [SerializeField] private Renderer[] fittingRenderers;
    [SerializeField] private Color[] fittingBaseColors;
    [SerializeField] private int[] fittingStarts, fittingCounts;

    private DuctedThrustSystem propulsion;
    private JetNozzle[] nozzles;
    private readonly float[] baseProportions = new float[4];
    private readonly bool[] failedNozzles = new bool[4];
    private float[] lastHp;
    private SkylarkPartMaterials[] partMaterials;
    private readonly HashSet<AeroPart> detachedSent = new HashSet<AeroPart>();
    private MaterialPropertyBlock scorchBlock;
    private bool visualsDirty = true;

    internal float FanThrustCapacity { get; private set; } = 1f;
    internal float HoverStability { get; private set; } = 1f;
    internal bool EngineLost => enginePart == null || enginePart.IsDetached() || enginePart.hitPoints <= 0f;
    internal bool NoseLost => nosePart == null || nosePart.IsDetached();
    internal bool TailLost => tailPart == null || tailPart.IsDetached();
    internal bool MastLost => mastPart == null || mastPart.IsDetached() || mastPart.hitPoints <= 25f;
    internal int ActiveFractureCaps { get; private set; }
    internal int RevealedInternals { get; private set; }

    internal void Configure(Aircraft owner, Dictionary<string, Transform> nodes, SkylarkWreckArt.Result wreck)
    {
        aircraft = owner;
        AeroPart PartOf(string nodeName) =>
            nodes.TryGetValue(nodeName, out Transform t) && t != null ? t.GetComponentInParent<AeroPart>(true) : null;

        parts = owner.GetComponentsInChildren<AeroPart>(true);
        fanParts = new[]
        {
            PartOf("Duct_FL"), PartOf("Duct_FR"), PartOf("Duct_RL"), PartOf("Duct_RR")
        };
        nosePart = PartOf("Fuselage_Nose");
        radomePart = PartOf("Fuselage_Radome");
        enginePart = PartOf("Fuselage_Engine");
        tailPart = PartOf("Fuselage_Tail");
        mastPart = PartOf("C2_Mast");
        AeroPart cockpitPart = PartOf("Fuselage_Cockpit");
        AeroPart rootPart = owner.GetComponent<AeroPart>();

        List<SeamCap> seams = wreck != null ? wreck.Seams : new List<SeamCap>();
        seamVisuals = new GameObject[seams.Count];
        seamOwners = new UnitPart[seams.Count];
        seamNeighbors = new UnitPart[seams.Count];
        seamOwnerAnchors = new Vector3[seams.Count];
        seamNeighborAnchors = new Vector3[seams.Count];
        for (int i = 0; i < seams.Count; i++)
        {
            seamVisuals[i] = seams[i].Visual;
            seamOwners[i] = seams[i].Owner;
            seamNeighbors[i] = seams[i].Neighbor;
            seamOwnerAnchors[i] = seams[i].OwnerAnchor;
            seamNeighborAnchors[i] = seams[i].NeighborAnchor;
        }
        ductScorch = wreck != null ? wreck.DuctScorch : Array.Empty<GameObject>();

        var intVis = new List<GameObject>();
        var intHost = new List<UnitPart>();
        var intNeigh = new List<UnitPart>();
        var intStart = new List<int>();
        var intCount = new List<int>();
        void AddInternal(string name, AeroPart host, params AeroPart[] neighbors)
        {
            if (!nodes.TryGetValue(name, out Transform node) || node == null || host == null) return;
            node.gameObject.SetActive(false);
            intVis.Add(node.gameObject);
            intHost.Add(host);
            intStart.Add(intNeigh.Count);
            int added = 0;
            for (int i = 0; i < neighbors.Length; i++)
                if (neighbors[i] != null) { intNeigh.Add(neighbors[i]); added++; }
            intCount.Add(added);
        }
        AddInternal("Internal_Radar", nosePart, radomePart);
        AddInternal("Internal_Avionics", nosePart, cockpitPart, radomePart);
        AddInternal("Internal_Battery", cockpitPart, nosePart, rootPart);
        AddInternal("Internal_Harness", cockpitPart, nosePart, rootPart);
        AddInternal("Internal_Center", rootPart, cockpitPart, enginePart, PartOf("Wing_L"), PartOf("Wing_R"),
            PartOf("Sidepod_L"), PartOf("Sidepod_R"), PartOf("Intake_L"), PartOf("Intake_R"));
        AddInternal("Internal_Turbogenerator", enginePart, tailPart, rootPart, PartOf("Arm_RL"), PartOf("Arm_RR"));
        internalVisuals = intVis.ToArray();
        internalHosts = intHost.ToArray();
        internalNeighbors = intNeigh.ToArray();
        internalNeighborStarts = intStart.ToArray();
        internalNeighborCounts = intCount.ToArray();

        var fitOwners = new List<UnitPart>();
        var fitRenderers = new List<Renderer>();
        var fitColors = new List<Color>();
        var fitStarts = new List<int>();
        var fitCounts = new List<int>();
        var partRenderers = new List<Renderer>();
        foreach (AeroPart part in parts)
        {
            partRenderers.Clear();
            foreach (Renderer r in part.GetComponentsInChildren<Renderer>(true))
                if (r != null && r.GetComponentInParent<AeroPart>(true) == part && IsScorchableFitting(r))
                    partRenderers.Add(r);
            if (partRenderers.Count == 0) continue;
            fitOwners.Add(part);
            fitStarts.Add(fitRenderers.Count);
            fitCounts.Add(partRenderers.Count);
            for (int i = 0; i < partRenderers.Count; i++)
            {
                Renderer r = partRenderers[i];
                fitRenderers.Add(r);
                fitColors.Add(r.sharedMaterial.HasProperty(BaseColorId) ? r.sharedMaterial.GetColor(BaseColorId)
                    : r.sharedMaterial.HasProperty(ColorId) ? r.sharedMaterial.color : Color.white);
            }
        }
        fittingOwners = fitOwners.ToArray();
        fittingRenderers = fitRenderers.ToArray();
        fittingBaseColors = fitColors.ToArray();
        fittingStarts = fitStarts.ToArray();
        fittingCounts = fitCounts.ToArray();
    }

    private static bool IsScorchableFitting(Renderer renderer)
    {
        Material mat = renderer.sharedMaterial;
        if (mat == null || !mat.name.StartsWith("BS_Skylark_", StringComparison.Ordinal)) return false;
        if (mat.name.StartsWith("BS_Skylark_Skin", StringComparison.Ordinal) || mat.shader.name == "Shader Graphs/AircraftSkin")
            return false;
        string n = renderer.name;
        if (n.StartsWith("Wreck_", StringComparison.Ordinal) || n.StartsWith("Internal_", StringComparison.Ordinal)
            || n.StartsWith("Rotor_", StringComparison.Ordinal) || n.StartsWith("Strobe_", StringComparison.Ordinal)
            || n.StartsWith("SkylarkLamp_", StringComparison.Ordinal) || n.StartsWith("ExhaustGlow_", StringComparison.Ordinal)
            || n.StartsWith("GunCoil", StringComparison.Ordinal) || n == "GunGlow" || n == "C2_Mast_Beacon"
            || n.StartsWith("SkylarkCockpit", StringComparison.Ordinal) || n.StartsWith("Cockpit_", StringComparison.Ordinal))
            return false;
        return mat.HasProperty(BaseColorId) || mat.HasProperty(ColorId);
    }

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        propulsion = GetComponent<DuctedThrustSystem>();
        nozzles = propulsion != null ? propulsion.nozzles : Array.Empty<JetNozzle>();
        for (int i = 0; i < 4 && i < nozzles.Length; i++)
            if (nozzles[i] != null) baseProportions[i] = nozzles[i].thrustProportion;

        if (parts != null)
        {
            lastHp = new float[parts.Length];
            partMaterials = new SkylarkPartMaterials[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                AeroPart part = parts[i];
                if (part == null) continue;
                lastHp[i] = part.hitPoints;
                partMaterials[i] = part.GetComponent<SkylarkPartMaterials>();
                part.onApplyDamage += _ => OnPartDamaged(part);
                AudioClip tear = part.Joints != null && part.Joints.Length > 0 ? part.Joints[0].breakSound : null;
                // OnDetach also fires when a part further up breaks; only the part's own break tears.
                part.OnDetach += _ => { if (part.attachInfo.Broken) AirframeEffects.PlayBreakSound(part, tear); OnPartDetached(); };
            }
        }
    }

    private void OnEnable() => InvokeRepeating(nameof(Refresh), 0f, .15f);
    private void OnDisable() => CancelInvoke(nameof(Refresh));

    internal bool IsFanDetached(int index) =>
        fanParts == null || index < 0 || index >= fanParts.Length || fanParts[index] == null || fanParts[index].IsDetached();

    internal float FanHealth(int index)
    {
        if (IsFanDetached(index)) return 0f;
        float hp = fanParts[index].hitPoints;
        if (hp <= 0f) return 0f;
        return Mathf.Lerp(.45f, 1f, Mathf.Clamp01(hp * .01f));
    }

    private void OnPartDamaged(AeroPart part)
    {
        visualsDirty = true;
        // Client-owned Skylarks break off the stock way on their owner (CheckAttachment); forcing it here would race that and
        // send a second RpcBreakPart, which re-runs Break on the host.
        if (aircraft == null || !aircraft.IsServer || !aircraft.LocalSim || part == null || part.IsDetached() || part.gameObject == aircraft.gameObject) return;
        if (detachedSent.Contains(part)) return;
        // Critical cockpit stays attached until disintegrated so ejection / fatal descent remains intact.
        if (part == aircraft.cockpit && part.hitPoints > part.integrityThreshold) return;

        float threshold = part.GetStructuralThreshold();
        bool shouldDetach = part.hitPoints <= 0f || (part.simplePhysics && part.hitPoints <= threshold) || part.hitPoints <= part.integrityThreshold;
        if (!shouldDetach) return;

        detachedSent.Add(part);
        // Stock adds a part's streamlining to its parent only in CheckAttachment, which this forced detach skips.
        UnitPart.AttachInfo attachment = part.attachInfo;
        if (part.streamlining > 0f && attachment.Valid && !attachment.Broken && attachment.ParentPart != null)
            attachment.ParentPart.ModifyDrag(part.streamlining);
        Vector3 velocity = part.rb != null ? part.rb.GetPointVelocity(part.transform.position)
            : aircraft.rb != null ? aircraft.rb.GetPointVelocity(part.transform.position) : Vector3.zero;
        aircraft.BreakPart(part.id, velocity, part.transform.position - aircraft.transform.position);
    }

    private void OnPartDetached()
    {
        visualsDirty = true;
        UpdateFans();
    }

    private void Refresh()
    {
        if (aircraft == null) return;
        UpdateFans();
        CheckHpChanges();
        RefreshSeamCaps();
        RefreshInternals();
        if (!visualsDirty) return;
        visualsDirty = false;
        RefreshDuctScorch();
        RefreshFittings();
    }

    private void UpdateFans()
    {
        float total = 0f;
        int alive = 0;
        bool leftAlive = false, rightAlive = false, frontAlive = false, rearAlive = false;
        for (int i = 0; i < 4; i++)
        {
            float h = FanHealth(i);
            total += h;
            bool detached = IsFanDetached(i) || h <= 0f;
            if (!detached)
            {
                alive++;
                if (i % 2 == 0) leftAlive = true; else rightAlive = true;
                if (i < 2) frontAlive = true; else rearAlive = true;
            }
            if (i < nozzles.Length && nozzles[i] != null)
            {
                if (detached)
                {
                    nozzles[i].thrustProportion = 0f;
                    nozzles[i].pitchThrust = 0f;
                    nozzles[i].rollThrust = 0f;
                    if (!failedNozzles[i])
                    {
                        failedNozzles[i] = true;
                        if (nozzles[i].failureEffect != null) nozzles[i].FailureEffect();
                    }
                }
                else if (failedNozzles[i])
                {
                    failedNozzles[i] = false;
                    if (baseProportions[i] > 0f) nozzles[i].thrustProportion = baseProportions[i];
                }
            }
        }
        FanThrustCapacity = total * .25f;
        if (alive >= 4) HoverStability = 1f;
        else if (alive == 3) HoverStability = .38f;
        else if (alive == 2 && leftAlive && rightAlive && frontAlive && rearAlive) HoverStability = .25f;
        else HoverStability = 0f;
    }

    private void CheckHpChanges()
    {
        if (parts == null) return;
        for (int i = 0; i < parts.Length; i++)
        {
            AeroPart part = parts[i];
            if (part == null) continue;
            float hp = part.hitPoints;
            if (Mathf.Abs(hp - lastHp[i]) <= .5f) continue;

            // Heal sync (ARES, FallenAce): stock writes _HitPoints only on damage and never clears server detach tracking.
            if (hp > lastHp[i])
            {
                if (partMaterials[i] != null) partMaterials[i].SyncHitPoints(hp);
                if (!part.IsDetached())
                {
                    detachedSent.Remove(part);
                    // disintegrateObjects is empty, so SpawnFragments hid nothing; clearing the flag re-arms the debris burst.
                    if (part.fragmented && hp > part.integrityThreshold) part.fragmented = false;
                }
            }
            lastHp[i] = hp;
            visualsDirty = true;
        }
    }

    private bool SeamExposed(int i)
    {
        GameObject visual = seamVisuals[i];
        UnitPart owner = seamOwners[i];
        if (visual == null || owner == null) return false;
        UnitPart neighbor = seamNeighbors[i];
        if (neighbor == null) return owner.IsDetached();
        if (!owner.IsDetached() && !neighbor.IsDetached()) return false;
        Vector3 a = owner.transform.TransformPoint(seamOwnerAnchors[i]);
        Vector3 b = neighbor.transform.TransformPoint(seamNeighborAnchors[i]);
        return (a - b).sqrMagnitude > .025f * .025f;
    }

    private void RefreshSeamCaps()
    {
        if (seamVisuals == null) return;
        int active = 0;
        for (int i = 0; i < seamVisuals.Length; i++)
        {
            GameObject visual = seamVisuals[i];
            if (visual == null) continue;
            bool show = SeamExposed(i);
            if (visual.activeSelf != show) visual.SetActive(show);
            if (show) active++;
        }
        ActiveFractureCaps = active;
    }

    private bool InternalExposed(int i)
    {
        UnitPart host = internalHosts[i];
        if (host == null) return false;
        if (host.hitPoints < 75f) return true;
        int start = internalNeighborStarts[i], count = internalNeighborCounts[i];
        for (int n = 0; n < count; n++)
        {
            UnitPart neighbor = internalNeighbors[start + n];
            if (neighbor == null || neighbor.IsDetached() != host.IsDetached()) return true;
        }
        return false;
    }

    private void RefreshInternals()
    {
        if (internalVisuals == null) return;
        int active = 0;
        for (int i = 0; i < internalVisuals.Length; i++)
        {
            GameObject visual = internalVisuals[i];
            if (visual == null) continue;
            bool show = InternalExposed(i);
            if (visual.activeSelf != show) visual.SetActive(show);
            if (show) active++;
        }
        RevealedInternals = active;
    }

    private void RefreshDuctScorch()
    {
        if (ductScorch == null || fanParts == null) return;
        for (int i = 0; i < ductScorch.Length && i < fanParts.Length; i++)
        {
            GameObject scorch = ductScorch[i];
            if (scorch == null || fanParts[i] == null) continue;
            bool show = fanParts[i].hitPoints <= 60f;
            if (scorch.activeSelf != show) scorch.SetActive(show);
        }
    }

    private void RefreshFittings()
    {
        if (fittingOwners == null || fittingRenderers == null) return;
        if (scorchBlock == null) scorchBlock = new MaterialPropertyBlock();
        for (int i = 0; i < fittingOwners.Length; i++)
        {
            UnitPart owner = fittingOwners[i];
            if (owner == null) continue;
            float hp = owner.hitPoints;
            bool scorched = hp < 75f;
            float shade = scorched ? Mathf.Lerp(.35f, 1f, Mathf.Clamp01(hp / 75f)) : 1f;
            int start = fittingStarts[i], count = fittingCounts[i];
            for (int k = 0; k < count; k++)
            {
                int idx = start + k;
                Renderer renderer = fittingRenderers[idx];
                if (renderer == null) continue;
                if (!scorched)
                {
                    scorchBlock.Clear();
                    renderer.SetPropertyBlock(scorchBlock);
                }
                else
                {
                    Color c = fittingBaseColors[idx] * shade;
                    c.a = fittingBaseColors[idx].a;
                    renderer.GetPropertyBlock(scorchBlock);
                    scorchBlock.SetColor(BaseColorId, c);
                    scorchBlock.SetColor(ColorId, c);
                    renderer.SetPropertyBlock(scorchBlock);
                }
            }
        }
    }
}

[NetworkMessage]
internal struct SkylarkIntent
{
    public byte Protocol;
    public byte Action;
    public byte Value;
}

[NetworkMessage]
internal struct SkylarkState
{
    public byte Protocol;
    public uint Aircraft;
    public byte Drive;
    public byte Mast;
    public byte Charge;
    public byte SwivelLimit;
}

internal sealed class SkylarkNet : MonoBehaviour, ISceneService
{
    internal const byte ProtocolVersion = 3, DriveAction = 0, MastAction = 1, SwivelAction = 2;
    private const float IntentInterval = .4f, SwivelInterval = .08f, ResendInterval = 5f;

    private static readonly SenderThrottle Throttle = new SenderThrottle();
    private static SkylarkNet instance;
    private float nextResend;

    private void Awake() => instance = this;
    private void OnDestroy()
    {
        ResetForScene();
        if (instance == this) instance = null;
    }

    internal static void WriteIntent(NetworkWriter w, SkylarkIntent v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Action);
        w.WriteByte(v.Value);
    }

    internal static SkylarkIntent ReadIntent(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        return protocol != ProtocolVersion ? new SkylarkIntent { Protocol = protocol }
            : new SkylarkIntent { Protocol = protocol, Action = r.ReadByte(), Value = r.ReadByte() };
    }

    internal static void WriteState(NetworkWriter w, SkylarkState v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.Aircraft);
        w.WriteByte(v.Drive);
        w.WriteByte(v.Mast);
        w.WriteByte(v.Charge);
        w.WriteByte(v.SwivelLimit);
    }

    internal static SkylarkState ReadState(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        return protocol != ProtocolVersion ? new SkylarkState { Protocol = protocol }
            : new SkylarkState { Protocol = protocol, Aircraft = r.ReadPackedUInt32(), Drive = r.ReadByte(), Mast = r.ReadByte(), Charge = r.ReadByte(), SwivelLimit = r.ReadByte() };
    }

    public void ResetForScene()
    {
        Throttle.Clear();
        nextResend = 0f;
    }

    internal static void Request(Aircraft aircraft, byte action, byte value)
    {
        if (GameAccess.IsServer()) Apply(aircraft, action, value);
        else if (NetHub.Live != null) NetHub.Live.SendToServer(new SkylarkIntent { Protocol = ProtocolVersion, Action = action, Value = value });
    }

    private static void Apply(Aircraft aircraft, byte action, byte value)
    {
        if (aircraft == null) return;
        if (action == DriveAction && value <= (byte)DriveMode.Hybrid && aircraft.TryGetComponent(out SkylarkDrive drive)) drive.SetMode((DriveMode)value);
        else if (action == MastAction && value <= 1 && aircraft.TryGetComponent(out SkylarkMast mast)) mast.SetRequested(value == 1);
        else if (action == SwivelAction && value >= (byte)SkylarkFlightMode.CruiseSwivelLimit &&
            value <= (byte)SkylarkFlightMode.BrakeSwivelLimit && aircraft.TryGetComponent(out SkylarkFlightMode flight))
            flight.SetRemoteSwivelLimit(value);
        else return;
        Broadcast(aircraft);
    }

    private static bool BuildState(Aircraft aircraft, out SkylarkState state)
    {
        state = default;
        if (aircraft == null || !aircraft.persistentID.IsValid) return false;
        SkylarkDrive drive = aircraft.GetComponent<SkylarkDrive>();
        if (drive == null) return false;
        SkylarkMast mast = aircraft.GetComponent<SkylarkMast>();
        SkylarkFlightMode flight = aircraft.GetComponent<SkylarkFlightMode>();
        state = new SkylarkState
        {
            Protocol = ProtocolVersion,
            Aircraft = aircraft.persistentID.Id,
            Drive = (byte)drive.Mode,
            Mast = (byte)(mast != null && mast.Deployed ? 1 : 0),
            Charge = (byte)Mathf.RoundToInt(drive.Charge * 255f),
            SwivelLimit = (byte)Mathf.RoundToInt(flight != null ? flight.MirroredSwivelLimit : SkylarkFlightMode.CruiseSwivelLimit)
        };
        return true;
    }

    internal static void Broadcast(Aircraft aircraft)
    {
        if (NetHub.Live != null && BuildState(aircraft, out SkylarkState state))
            NetHub.Live.Broadcast(state, excludeLocalPlayer: true);
    }

    internal static void OnClientAuthenticated(INetworkPlayer player)
    {
        if (!MissionProfile.AllowsModule("skylark") || NetHub.Live == null) return;
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = manager != null ? manager.Server : null;
        if (server == null || !server.Active || player == null || player == server.LocalPlayer ||
            !player.IsAuthenticated || !player.IsConnected) return;
        if (instance != null) instance.nextResend = Mathf.Min(instance.nextResend, Time.unscaledTime + 1.5f);
        for (int i = SkylarkDrive.All.Count - 1; i >= 0; i--)
        {
            SkylarkDrive drive = SkylarkDrive.All[i];
            if (drive == null) { SkylarkDrive.All.RemoveAt(i); continue; }
            if (BuildState(drive.Owner, out SkylarkState state)) NetHub.Live.SendTo(player, state);
        }
    }

    private void Update()
    {
        if (!MissionProfile.AllowsModule("skylark") || GameAccess.NetworkManagerOrNull == null) return;
        Throttle.Prune(Time.unscaledTime);
        if (Time.unscaledTime < nextResend || !GameAccess.IsServer()) return;
        nextResend = Time.unscaledTime + ResendInterval;
        for (int i = SkylarkDrive.All.Count - 1; i >= 0; i--)
        {
            SkylarkDrive drive = SkylarkDrive.All[i];
            if (drive == null) { SkylarkDrive.All.RemoveAt(i); continue; }
            Aircraft owner = drive.Owner;
            if (owner != null) Broadcast(owner);
        }
    }

    internal static void ReceiveIntent(INetworkPlayer sender, SkylarkIntent message)
    {
        if (!GameAccess.IsServer() || !MissionProfile.AllowsModule("skylark") || message.Protocol != ProtocolVersion ||
            sender == null || !sender.IsAuthenticated || !sender.IsConnected ||
            !sender.TryGetPlayer<Player>(out Player player) || player == null) return;
        bool valid = (message.Action == DriveAction && message.Value <= (byte)DriveMode.Hybrid) ||
            (message.Action == MastAction && message.Value <= 1) ||
            (message.Action == SwivelAction && message.Value >= (byte)SkylarkFlightMode.CruiseSwivelLimit &&
                message.Value <= (byte)SkylarkFlightMode.BrakeSwivelLimit);
        if (!valid) return;
        Aircraft aircraft = player.Aircraft;
        if (aircraft == null || aircraft.disabled || aircraft.Owner != sender || aircraft.Player != player ||
            player.HQ != aircraft.NetworkHQ || aircraft.definition == null || aircraft.definition.jsonKey != SkylarkTemplate.Key) return;
        float interval = message.Action == SwivelAction ? SwivelInterval : IntentInterval;
        if (!Throttle.Allow(((ulong)aircraft.persistentID.Id << 8) | message.Action, Time.unscaledTime, interval)) return;
        Apply(aircraft, message.Action, message.Value);
    }

    internal static void ReceiveState(INetworkPlayer sender, SkylarkState message)
    {
        if (!MissionProfile.AllowsModule("skylark") || message.Protocol != ProtocolVersion || GameAccess.IsServer()) return;
        if (!UnitRegistry.TryGetUnit(new PersistentID { Id = message.Aircraft }, out Unit unit) || !(unit is Aircraft aircraft)) return;
        if (aircraft.TryGetComponent(out SkylarkDrive drive))
        {
            drive.SyncCharge(message.Charge / 255f);
            if (message.Drive <= (byte)DriveMode.Hybrid) drive.SetMode((DriveMode)message.Drive);
        }
        if (message.Mast <= 1 && aircraft.TryGetComponent(out SkylarkMast mast)) mast.ApplyState(message.Mast == 1);
        if (!GameManager.IsLocalAircraft(aircraft) &&
            message.SwivelLimit >= (byte)SkylarkFlightMode.CruiseSwivelLimit &&
            message.SwivelLimit <= (byte)SkylarkFlightMode.BrakeSwivelLimit &&
            aircraft.TryGetComponent(out SkylarkFlightMode flight))
            flight.SetRemoteSwivelLimit(message.SwivelLimit);
    }
}
