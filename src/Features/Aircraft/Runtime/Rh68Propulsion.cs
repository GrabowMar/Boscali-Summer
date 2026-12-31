using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal struct Rh68RotorToken
{
    public Rh68Propulsion Drive;
    public ControlInputs Inputs;
    public float SavedThrottle;
}

/// <summary>
/// Two turbines, one gearbox, one rotor, two pusher propellers. The donor turns two rotors against each other; here one is left, and the
/// propellers hold its torque. The game knows nothing of that, so this gives back the share of the torque that they and the tail hold.
/// </summary>
[DefaultExecutionOrder(-100)]
internal sealed class Rh68Propulsion : MonoBehaviour
{
    private const float PedalNm = 14000f;                   // 3 kN more on one side than on the other (est.)
    private const float DonorLoadKg = 3650f;                // half a UH-90 on each of its rotors
    private const float BlurFrom = .35f, BlurFull = .75f;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private RotorShaft shaft;
    [SerializeField] private TurbineEngine[] engines;
    [SerializeField] private AeroPart[] pods;               // these four: left, right
    [SerializeField] private Transform[] pushAt, blades;
    [SerializeField] private Renderer rotorBlur;
    [SerializeField] private Renderer[] propBlurs, propBlades;

    private readonly float[] angles = new float[2];
    private float pitch;                                    // of the propeller blades: -1 full reverse to 1
    private Quaternion[] rest;
    private MaterialPropertyBlock block;
    private Rh68Damage damage;
    private Rh68StealthSystems stealth;
    private ControlInputs inputs;

    internal Aircraft Owner => aircraft;
    internal float RotorRatio => shaft != null && !shaft.detached ? shaft.GetRPMRatio() : 0f;
    internal float Asked => aircraft != null && aircraft.Ignition && inputs != null ? Mathf.Clamp(inputs.customAxis1 * 2f - 1f, -1f, 1f) : 0f;

    // ---- building the prefab ----

    internal void Fit(Aircraft owner, Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        aircraft = owner;
        AeroPart deck = parts["Fuselage_Engines"], hub = parts["RotorHub"];
        Transmission gearbox = owner.GetComponentInChildren<Transmission>(true);
        FitEngines(deck, gearbox, nodes);
        FitRotor(hub, gearbox, nodes);
        FitPushers(parts, nodes);
        FitControls();

        Downwash wash = owner.GetComponentInChildren<Downwash>(true);
        if (wash != null)
        {
            // On the hull: a rotor torn off is destroyed, and the game goes on asking where it blows.
            Transform cast = Fs76Template.Pivot("Rh68DownwashCast", wash.transform, shaft.transform.position,
                owner.transform.rotation * Quaternion.Euler(90f, 0f, 0f));
            wash.downwashSources = new[] { new Downwash.DownwashSource { thrustSourceObject = shaft.gameObject, castTransform = cast, maxThrust = 60000f } };
        }
    }

    private void FitEngines(AeroPart deck, Transmission gearbox, Dictionary<string, Transform> nodes)
    {
        var found = new List<TurbineEngine>(aircraft.GetComponentsInChildren<TurbineEngine>(true));
        if (found.Count == 0 || gearbox == null) throw new InvalidOperationException("RH-68 donor has no turbine or no gearbox.");
        if (found.Count == 1) found.Add(Object.Instantiate(found[0].gameObject, deck.transform, false).GetComponent<TurbineEngine>());
        for (int i = 2; i < found.Count; i++) Object.DestroyImmediate(found[i]);
        engines = new[] { found[0], found[1] };
        for (int i = 0; i < 2; i++)
        {
            TurbineEngine engine = engines[i];
            Transform exhaust = nodes[i == 0 ? "Nozzle_Exhaust_L" : "Nozzle_Exhaust_R"];
            engine.transform.SetParent(deck.transform, false);
            engine.transform.SetPositionAndRotation(exhaust.position, aircraft.transform.rotation);
            engine.aircraft = aircraft;
            engine.maxPower = engine.altAdjustedMaxPower = Rh68Specs.EngineKw * 1000f;     // the game counts in watts
            engine.maxFuelConsumption = Rh68Specs.EngineKw * Rh68Specs.SfcKgPerKwh / 3600f;
            engine.IRSourceTransform = exhaust;
            engine.failureTransform = exhaust;
            engine.criticalParts = new UnitPart[] { deck };
        }
        gearbox.powerSources = new[] { engines[0].gameObject, engines[1].gameObject };
        gearbox.transform.SetParent(deck.transform, false);
    }

    private void FitRotor(AeroPart hub, Transmission gearbox, Dictionary<string, Transform> nodes)
    {
        RotorShaft[] all = aircraft.GetComponentsInChildren<RotorShaft>(true);
        if (all.Length == 0) throw new InvalidOperationException("RH-68 donor has no rotor.");
        shaft = all[0];
        float lift = shaft.liftNumber;
        for (int i = 1; i < all.Length; i++) lift = Mathf.Max(lift, all[i].liftNumber);
        float donorTip = shaft.nominalRPM * Mathf.PI / 30f * shaft.bladeLength;
        RotorShaft.TurnDirection donorTurn = shaft.turnDirection;
        for (int i = 1; i < all.Length; i++)
        {
            foreach (SwashRotor blade in all[i].GetComponentsInChildren<SwashRotor>(true))
                if (Array.IndexOf(shaft.rotors, blade) < 0) Object.DestroyImmediate(blade);
            Object.DestroyImmediate(all[i]);
        }

        Transform root = aircraft.transform, mast = nodes["BS_RH68_Mast"], art = nodes["BS_RH68_RotorHub"];
        shaft.transform.SetParent(hub.transform, false);
        shaft.transform.localScale = Vector3.one;
        shaft.transform.SetPositionAndRotation(mast.position + root.up * .36f, root.rotation); // the plane of the blades
        shaft.aircraft = aircraft;
        shaft.unitPart = hub;
        shaft.transmission = gearbox;
        shaft.turnDirection = RotorShaft.TurnDirection.anticlockwise;
        if (donorTurn != shaft.turnDirection) shaft.phaseLag = -shaft.phaseLag; // the game does not turn it round itself
        shaft.bladeLength = Rh68Specs.RotorRadiusM;
        shaft.nominalRPM = Rh68Specs.RotorRpm;
        shaft.nominalPower = Rh68Specs.RotorKw * 1000f;
        shaft.liftNumber = lift * Rh68Math.LiftScale(DonorLoadKg, donorTip);
        // The donor's 6 degrees cannot hold the nose down in a climb once the missiles in it are gone.
        shaft.cyclicTravel = 12f;
        shaft.yawCollective = 0f;                           // with one rotor the pedals must not touch the lift
        shaft.rotorHinges = Array.Empty<RotorShaft.RotorHinge>();
        shaft.pitch = .975f;                                // 31 blades a second go by, 31.8 in the recording
        foreach (SwashRotor blade in shaft.rotors)
        {
            if (blade == null) continue;
            blade.aircraft = aircraft;
            foreach (Renderer r in blade.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
        }
        if (shaft.hubRotator == null) throw new InvalidOperationException("RH-68 donor's rotor has no hub that turns.");
        foreach (Renderer r in shaft.hubRotator.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
        shaft.hubRotator.localScale = Vector3.one;
        art.SetParent(shaft.hubRotator, true);
        Debug.Log("[RH68] Rotor: donor lift " + lift + ", tip " + donorTip.ToString("0") + " m/s, " + shaft.rotors.Length + " blades, turned " + donorTurn +
                  " -> lift " + shaft.liftNumber + ".");

        if (nodes.TryGetValue("BS_RH68_RotorBlur", out Transform blur) && blur.TryGetComponent(out rotorBlur))
        {
            blur.SetParent(shaft.transform, true);
            rotorBlur.enabled = false;
        }
    }

    // Nobody has proven a member of the game's own propeller drive, so both of its parts go, as on the CH-56, and the push comes from Push below.
    private void FitPushers(Dictionary<string, AeroPart> parts, Dictionary<string, Transform> nodes)
    {
        foreach (CompoundHeloController old in aircraft.GetComponentsInChildren<CompoundHeloController>(true)) Object.DestroyImmediate(old);
        foreach (DuctedFan old in aircraft.GetComponentsInChildren<DuctedFan>(true)) Object.DestroyImmediate(old);
        pods = new[] { parts["Pod_L"], parts["Pod_R"] };
        pushAt = new[] { nodes["thrust_direction_L"], nodes["thrust_direction_R"] };
        blades = new[] { nodes["BS_RH68_Prop_L"], nodes["BS_RH68_Prop_R"] };
        propBlurs = new[] { nodes["BS_RH68_PropBlur_L"].GetComponent<Renderer>(), nodes["BS_RH68_PropBlur_R"].GetComponent<Renderer>() };
        propBlades = new[] { nodes["BS_RH68_PropBlades_L"].GetComponent<Renderer>(), nodes["BS_RH68_PropBlades_R"].GetComponent<Renderer>() };
        foreach (Renderer disc in propBlurs) disc.enabled = false;
    }

    private void FitControls()
    {
        HeloControlsFilter filter = aircraft.GetComponentInChildren<HeloControlsFilter>(true);
        if (filter != null)
        {
            filter.tailRotor = null;
            filter.rotorShaft = shaft;
            if (filter.heloFlyByWire != null)
            {
                filter.heloFlyByWire.Enabled = true;
                filter.heloFlyByWire.gLimit = Rh68Specs.AircraftGLimit;
                filter.heloFlyByWire.maxAngularVel = new Vector3(1.1f, 1.1f, 1.8f); // pitch, yaw, roll: light, stiff rotor (est.)
                // The donor is two and a half times as heavy: its gains make this one rock in the hover. Less hold in pitch, more damping.
                filter.heloFlyByWire.pFactor = new Vector3(4f, .3f, 1.2f);
                filter.heloFlyByWire.directControlFactor = new Vector3(3.5f, .8f, 3.5f);
                filter.heloFlyByWire.dFactor = new Vector3(.12f, .03f, .12f);
            }
        }
        AutopilotHelo pilot = aircraft.GetComponentInChildren<AutopilotHelo>(true);
        if (pilot == null) return;
        pilot.compoundHelo = true;
        pilot.tailRotor = null;
        pilot.rotorShafts = new[] { shaft };
    }

    // ---- in flight ----

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        damage = GetComponent<Rh68Damage>();
        stealth = GetComponent<Rh68StealthSystems>();
        block = new MaterialPropertyBlock();
        rest = blades == null ? Array.Empty<Quaternion>() : Array.ConvertAll(blades, b => b != null ? b.localRotation : Quaternion.identity);
    }

    private void OnEnable()
    {
        if (!Rh68Net.Active.Contains(this)) Rh68Net.Active.Add(this);
        if (aircraft != null) inputs = aircraft.GetInputs();
    }

    private void OnDisable() => Rh68Net.Active.Remove(this);
    private void OnDestroy() => Rh68Net.Active.Remove(this);

    internal bool Lost(bool left) => damage != null && damage.PropHealth(left) <= 0f;

    /// <summary>What a propeller gives as a share of its full thrust, with what it does to hold the rotor. Negative pulls back.</summary>
    internal float Push(bool left)
    {
        if (Lost(left) || aircraft == null) return 0f;
        float hold = shaft != null && !shaft.detached ? Rh68Math.HoldingThrust(shaft.GetTorque(), Rh68Specs.PropArmM, Rh68Specs.PropThrustN) : 0f;
        return Mathf.Clamp(Thrust(left) / Rh68Specs.PropThrustN + (left ? -hold : hold), -1f, 1f);
    }

    private float Thrust(bool left) =>
        Rh68Math.PropThrust(pitch, RotorRatio, damage != null ? damage.PropHealth(left) : 1f, .5f * (Engine(0) + Engine(1)), aircraft.speed);

    // The pilot sets the pitch of both propellers with the game's own lever for pushers: .5 is flat, below it they brake.
    private void FixedUpdate()
    {
        if (aircraft == null || aircraft.disabled || pods == null) return;
        if (inputs == null) inputs = aircraft.GetInputs();
        pitch = Mathf.MoveTowards(pitch, Asked, 1.2f * Time.fixedDeltaTime);
        if (!aircraft.LocalSim) return;
        for (int i = 0; i < 2; i++)
        {
            if (Lost(i == 0) || pods[i].rb == null) continue;
            pods[i].rb.AddForceAtPosition(pushAt[i].parent.TransformDirection(Vector3.forward) * Thrust(i == 0), pushAt[i].position);
        }
    }

    /// <summary>Speed of an engine as a share of its full one; 0 when it is out.</summary>
    internal float Engine(int i) => engines != null && engines[i] != null && engines[i].operable ? Mathf.Clamp01(((IEngine)engines[i]).GetRPMRatio()) : 0f;

    internal Rh68RotorToken BeginRotorStep(RotorShaft turning)
    {
        var token = new Rh68RotorToken { Drive = this };
        if (turning != shaft || aircraft == null || aircraft.disabled || !aircraft.LocalSim) return token;
        if (stealth == null || !stealth.TfrNoe || aircraft.gearDeployed || aircraft.speed < Rh68StealthSuiteState.TfrMinSpeedMs || aircraft.rb == null) return token;
        ControlInputs lever = shaft.inputs != null ? shaft.inputs : aircraft.GetInputs();
        if (lever == null) return token;
        token.Inputs = lever;
        token.SavedThrottle = lever.throttle;
        lever.throttle = Mathf.Clamp01(lever.throttle + Rh68Math.TerrainCollective(aircraft.radarAlt, stealth.TerrainAheadClearanceM,
            aircraft.rb.linearVelocity.y, Rh68StealthSuiteState.TfrTargetAglM));
        return token;
    }

    internal void EndRotorStep(RotorShaft turning, in Rh68RotorToken token)
    {
        if (token.Inputs != null) token.Inputs.throttle = token.SavedThrottle;
        if (turning != shaft || aircraft == null || aircraft.disabled || !aircraft.LocalSim || shaft.detached) return;
        if (shaft.unitPart == null || shaft.unitPart.rb == null || aircraft.rb == null) return;

        // The game has just turned the hull by the full torque of this rotor.
        float left = damage != null ? damage.PropHealth(true) : 1f, right = damage != null ? damage.PropHealth(false) : 1f;
        float torque = shaft.GetTorque() * (shaft.turnDirection == RotorShaft.TurnDirection.anticlockwise ? -1f : 1f);
        shaft.unitPart.rb.AddTorque(shaft.transform.up * (torque * Rh68Math.TorqueHeld(left, right, aircraft.speed)), ForceMode.Force);
        if (inputs != null)
            aircraft.rb.AddTorque(aircraft.transform.up * (Mathf.Clamp(inputs.yaw, -1f, 1f) * PedalNm * .5f * (left + right) * Mathf.Clamp01(RotorRatio)), ForceMode.Force);

        // Far away the game joins all parts into one body and leaves out that the rotor pulls above it (as for the CH-56).
        if (shaft.unitPart.rb != aircraft.rb) return;
        Vector3 arm = shaft.transform.position - aircraft.rb.worldCenterOfMass;
        aircraft.rb.AddTorque(Vector3.Cross(arm, shaft.transform.up * shaft.currentThrust), ForceMode.Force);
    }

    private void Update()
    {
        if (aircraft == null || GameManager.IsHeadless) return;
        if (inputs == null) inputs = aircraft.GetInputs();
        Blur(rotorBlur, RotorRatio);
        for (int i = 0; i < blades.Length; i++)
        {
            if (blades[i] == null) continue;
            bool lost = Lost(i == 0);
            // One gearbox: they turn with the rotor, against each other.
            float ratio = lost ? 0f : RotorRatio;
            angles[i] = Mathf.Repeat(angles[i] + (i == 0 ? 1f : -1f) * ratio * Rh68Specs.RotorRpm * Rh68Specs.PropGear * 6f * Time.deltaTime, 360f);
            blades[i].localRotation = rest[i] * Quaternion.Euler(0f, 0f, angles[i]);
            Blur(propBlurs[i], ratio);
            // At 1,786 turns a minute the blades themselves would only flicker in their disc.
            bool drawn = Mathf.InverseLerp(BlurFrom, BlurFull, Time.timeScale > .01f ? ratio * Mathf.Clamp01(Time.timeScale) : ratio) < .9f;
            if (propBlades[i] != null && propBlades[i].enabled != drawn) propBlades[i].enabled = drawn;
        }
    }

    private void Blur(Renderer disc, float ratio)
    {
        if (disc == null) return;
        if (Time.timeScale > .01f) ratio *= Mathf.Clamp01(Time.timeScale);
        float seen = Mathf.InverseLerp(BlurFrom, BlurFull, ratio);
        if (disc.enabled != seen > .01f) disc.enabled = seen > .01f;
        if (!disc.enabled) return;
        Material glass = disc.sharedMaterial;
        if (glass == null || !glass.HasProperty(ShaderIds.BaseColor)) return;
        Color colour = glass.GetColor(ShaderIds.BaseColor);
        colour.a *= seen;
        disc.GetPropertyBlock(block);
        block.SetColor(ShaderIds.BaseColor, colour);
        disc.SetPropertyBlock(block);
    }
}
