using System.Collections.Generic;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>Flies a spacecraft by <see cref="SpaceflightLaw"/>. The simulating machine pushes; everyone else works out the same burn for the flames.
/// The main engines are the game's own jets, held to the share the law wants, so that gauges, sound and damage stay theirs.</summary>
[DefaultExecutionOrder(-100)]
internal sealed class SpaceFlight : MonoBehaviour, ICockpitGlassFeed
{
    private const float LiftOffHeight = 14f, LiftOffMs = 4f;
    private static bool hinted;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private AeroPart[] parts;
    [SerializeField] private AeroPart body;
    [SerializeField] private Turbojet[] jets;
    [SerializeField] private LandingGear[] legs; // that carry it; none for a ship that never lands
    [SerializeField] private float burnKgS, exhaustMs; // of one engine

    private readonly HashSet<Rigidbody> bodies = new();
    private ControlInputs inputs;
    private SpaceHull hull; // looked up on waking: Unity does not carry the mod's own structs over from the prefab
    private bool liftOff, assist = true;

    internal SpacePhase Phase { get; private set; } = SpacePhase.Rest;
    internal bool Assist => assist;
    /// <summary>What the engines and jets do now: share of the main thrust, and the jets' push and turn in the ship's own axes.</summary>
    internal float MainShare { get; private set; }
    internal Vector3 JetPush { get; private set; }
    internal Vector3 JetTurn { get; private set; }

    internal void Bind(Aircraft owner, IEnumerable<AeroPart> hullParts, AeroPart middle, Turbojet[] engines, LandingGear[] carrying, in SpaceHull figures, float burn, float exhaust)
    {
        aircraft = owner;
        parts = new List<AeroPart>(hullParts).ToArray();
        body = middle;
        jets = engines;
        legs = carrying;
        burnKgS = burn;
        exhaustMs = exhaust;
        foreach (Turbojet jet in engines)
        {
            jet.maxThrust = figures.MainN / engines.Length;
            jet.maxSpeed = 1e6f;          // a rocket does not care how fast it goes
            jet.minDensity = -1f;
            jet.altitudeThrust = AnimationCurve.Constant(0f, 1f, 1f);
            jet.spoolRate = jet.startupRate = jet.maxRPM * 1.2f;
            jet.splitThrustFactor = 0f;
            jet.thrustVectoring = Vector3.zero; // the law turns the ship; the bells only show it
        }
    }

    private void Awake()
    {
        inputs = aircraft.GetInputs();
        hull = aircraft.definition.jsonKey == Ff12Domain.JsonKey ? Ff12Domain.Hull : Sf92Domain.Hull;
        aircraft.onSetPhysicsLod += OnPhysicsMode;
        if (legs.Length == 0) Phase = SpacePhase.Flight; // it never stands anywhere
    }

    private void OnDestroy()
    {
        if (aircraft != null) aircraft.onSetPhysicsLod -= OnPhysicsMode;
    }

    // The game lets the hull meshes place the body's centre of mass whenever it takes the ship apart for full physics.
    private void OnPhysicsMode()
    {
        if (!aircraft.simplePhysics) aircraft.rb.centerOfMass = transform.InverseTransformPoint(body.CenterOfMass.position);
    }

    /// <summary>The mode button: straight up from the ground, flight assist on and off above it.</summary>
    internal void Toggle()
    {
        if (Phase == SpacePhase.Rest)
        {
            liftOff = true;
            Say("LIFT-OFF: JETS CARRY IT TO " + Mathf.RoundToInt(LiftOffHeight) + " M");
            return;
        }
        liftOff = false;
        assist = !assist;
        Say(assist ? "FLIGHT ASSIST: THE SHIP FOLLOWS ITS NOSE" : "DRIFT: ENGINES PUSH, NOTHING STOPS");
    }

    private static void Say(string text) => SceneSingleton<AircraftActionsReport>.i.ReportText(text, 4f);

    private bool WheelsDown()
    {
        foreach (LandingGear leg in legs)
            if (leg != null && leg.compressionDistance > 0f) return true;
        return false;
    }

    private void FixedUpdate()
    {
        MainShare = 0f;
        JetPush = JetTurn = Vector3.zero;
        Rigidbody seat = aircraft.CockpitRB();
        if (aircraft.disabled || !aircraft.networked || !aircraft.Ignition || seat == null)
        {
            Throttle();
            return;
        }
        bool landing = legs.Length > 0 && aircraft.gearState == LandingGear.GearState.LockedExtended;
        Vector3 velocity = seat.linearVelocity, local = transform.InverseTransformDirection(velocity);
        bool player = aircraft.pilots.Length > 0 && aircraft.pilots[0].currentState is PilotPlayerState;
        if (!player && aircraft.LocalSim) assist = true;
        Phase = SpaceflightLaw.Next(Phase, hull, WheelsDown(), landing, aircraft.speed, velocity.y, -inputs.pitch, liftOff);
        if (Phase == SpacePhase.Flight && player && !hinted && GameManager.IsLocalAircraft(aircraft))
        {
            hinted = true;
            Say("THROTTLE SETS THE SPEED. AUTO HOVER KEY: DRIFT." + (legs.Length > 0 ? " LEGS OUT AND BRAKE: LET DOWN" : ""));
        }

        float kg = Mathf.Max(1f, aircraft.GetMass()), brake = inputs.brake;
        if (Phase == SpacePhase.Rest)
        {
            (MainShare, _) = SpaceflightLaw.Drive(hull, false, inputs.throttle, brake, local.z, kg);
            if (brake > .1f && Mathf.Abs(local.z) > 1f) JetPush = new Vector3(0f, 0f, -Mathf.Sign(local.z) * hull.RetroMs2 * brake);
        }
        else
        {
            bool settling = SpaceflightLaw.Settling(landing, brake, aircraft.speed);
            if (liftOff && (aircraft.radarAlt > LiftOffHeight || aircraft.speed > hull.LiftMs)) liftOff = false;
            if (liftOff || settling)
            {
                Vector3 wish = Vector3.up * (liftOff ? LiftOffMs : SpaceflightLaw.Settle(aircraft.radarAlt));
                JetPush = transform.InverseTransformDirection(Vector3.ClampMagnitude((wish - velocity) * 1.5f, hull.SideMs2));
            }
            else
            {
                (MainShare, float retro) = SpaceflightLaw.Drive(hull, assist, inputs.throttle, brake, local.z, kg);
                float hold = assist ? 1f : brake;
                JetPush = new Vector3(SpaceflightLaw.Slip(local.x, hull.SideMs2) * hold, SpaceflightLaw.Slip(local.y, hull.SideMs2) * hold, -retro);
            }
            Vector3 rate = transform.InverseTransformDirection(seat.angularVelocity);
            JetTurn = new Vector3(
                SpaceflightLaw.Turn(inputs.pitch, hull.PitchRate, rate.x, hull.TurnMs2),
                SpaceflightLaw.Turn(inputs.yaw, hull.YawRate, rate.y, hull.TurnMs2),
                SpaceflightLaw.Turn(-inputs.roll, hull.RollRate, rate.z, hull.TurnMs2));
        }
        Throttle();
        if (!aircraft.LocalSim) return;
        Vector3 push = transform.TransformDirection(JetPush);
        if (Phase == SpacePhase.Flight) push -= Physics.gravity; // the map keeps the game's gravity: a ship on its jets does not feel it
        Move(push, transform.TransformDirection(JetTurn));
    }

    // The game holds an engine to its lever. The law decides the thrust: the difference is taken off, or added when it wants more than the lever.
    private void Throttle()
    {
        foreach (Turbojet jet in jets)
        {
            if (jet == null) continue;
            float open = jet.thrustRatio;
            bool runs = open > .001f;
            jet.SetParasiticLoss(runs ? jet.maxThrust * (1f - MainShare / open) : 0f);
            jet.fuelConsumptionMin = jet.fuelConsumptionMax = runs ? burnKgS * MainShare : 0f;
        }
    }

    // The same motion for every body of the ship: nothing pulls at its joints, whichever way the game splits it up.
    private void Move(Vector3 push, Vector3 turn)
    {
        bodies.Clear();
        Vector3 centre = Vector3.zero;
        float kg = 0f;
        foreach (AeroPart part in parts)
        {
            if (part == null || part.IsDetached() || part.rb == null || !bodies.Add(part.rb)) continue;
            centre += part.rb.worldCenterOfMass * part.rb.mass;
            kg += part.rb.mass;
        }
        if (kg <= 0f) return;
        centre /= kg;
        foreach (Rigidbody rb in bodies)
        {
            rb.AddForce(push + Vector3.Cross(turn, rb.worldCenterOfMass - centre), ForceMode.Acceleration);
            rb.AddTorque(turn, ForceMode.Acceleration);
        }
    }

    public void Feed(GlassData data)
    {
        data.Row("MODE", Phase == SpacePhase.Rest ? "ON LEGS" : liftOff ? "LIFT-OFF" : assist ? "ASSIST" : "DRIFT",
            Phase == SpacePhase.Flight && !assist ? GlassLevel.Caution : GlassLevel.Normal);
        Vector3 local = aircraft.rb != null ? transform.InverseTransformDirection(aircraft.rb.linearVelocity) : Vector3.zero;
        data.Row("SIDE DRIFT", new Vector2(local.x, local.y).magnitude, "M/S");
        data.Row("BURN", MainShare * 100f, "%", bar: MainShare);
        data.Row("DELTA-V", SpaceflightLaw.DeltaV(exhaustMs, aircraft.GetMass(), aircraft.GetFuelLevel() * aircraft.fuelCapacity), "M/S");
    }
}
