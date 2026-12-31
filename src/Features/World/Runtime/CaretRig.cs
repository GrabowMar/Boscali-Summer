using System.Collections.Generic;
using Mirage;
using UnityEngine;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

// Moves everything on a Caret that moves, and on the host stops her, kneels her and fires what CaretWorks has ready. The game sends her
// position, targets and ammunition to the other machines, and the rig on each reads the rest from those.
internal sealed class CaretRig : MonoBehaviour
{
    private const float Brake = 0.5f, Draught = CommaLayout.Draught, OldAge = 420f, HomeRange = 1500f;

    private struct Joint
    {
        internal Transform Part;
        internal Vector3 Rest;
        internal CaretLayout.Step[] Steps;
    }

    private struct Ram
    {
        internal Transform Barrel, Rod;
        internal Vector3 Out, Back;
    }

    private sealed class Gun
    {
        internal Turret Turret;
        internal FathomLauncher Launcher;
        internal float Hold, Until = float.NegativeInfinity;
        internal bool Signal => Time.time < Until;
        internal void Look(bool loaded)
        {
            if (Turret != null && loaded && Turret.GetTarget() != null) Until = Time.time + Hold;
        }
    }

    [SerializeField] internal AudioSource motor;
    private readonly CaretWorks works = new CaretWorks();
    private readonly Joint[] joints = new Joint[CaretLayout.Joints.Length];
    private readonly Ram[] rams = new Ram[CaretLayout.Rams.Length];
    private readonly Transform[] boats = new Transform[CaretLayout.Boats], table = new Transform[CaretLayout.Stations];
    private readonly Vector3[] slips = new Vector3[CaretLayout.Boats];
    private Ship ship;
    private ShipPropulsion screws;
    private Gun orca, drones, swarm, cells, gun;
    private HammerheadLauncher catapult;
    private Transform stern, scissorA, scissorB, barrel, rail, onFeeder, onCat, home;
    private Vector3 barrelRest;
    private bool driving, distant;
    private float thrust, steering, reach, alertUntil, ahead, turn, lastHeading, nextLook;
    private Vector3 lastPosition;

    private Aircraft homing;
    private Vector3 homeFrom, homeAlong;
    private float lostAt = float.NegativeInfinity;

    internal CaretWorks Works => works;

    private void Start()
    {
        ship = GetComponent<Ship>();
        if (ship == null || ship.rb == null) { enabled = false; return; }
        screws = GetComponentInChildren<ShipPropulsion>(true);
        thrust = screws.thrust;
        steering = screws.steeringThrust;
        Gun Station(string name, float hold)
        {
            Turret turret = ClauseNine.Named(transform, name).GetComponent<Turret>();
            return new Gun { Turret = turret, Launcher = turret.weaponStations[0].Weapons[0] as FathomLauncher, Hold = hold };
        }
        orca = Station("orcaStation", 20f);
        drones = Station("droneStation", 15f);
        catapult = (HammerheadLauncher)drones.Launcher;
        swarm = Station("swarmStation", 10f);
        cells = Station("missileStation1", 4f);
        gun = Station("turret_F", 10f);

        Transform Art(string name) => ClauseNine.Named(transform, "caret_" + name);
        for (int i = 0; i < joints.Length; i++)
        {
            Transform t = Art(CaretLayout.Joints[i].Name);
            joints[i] = new Joint { Part = t, Rest = t.localPosition, Steps = CaretLayout.Joints[i].Steps };
        }
        for (int i = 0; i < rams.Length; i++)
        {
            Transform a = Art(CaretLayout.Rams[i].Name + "_barrel"), b = Art(CaretLayout.Rams[i].Name + "_rod");
            rams[i] = new Ram { Barrel = a, Rod = b, Out = a.parent.InverseTransformPoint(b.position) - a.localPosition, Back = b.parent.InverseTransformPoint(a.position) - b.localPosition };
        }
        for (int i = 0; i < boats.Length; i++)
        {
            boats[i] = Art("boat_" + (i + 1));
            slips[i] = boats[i].localPosition;
        }
        stern = boats[0].parent;
        scissorA = Art("scissor_a");
        scissorB = Art("scissor_b");
        barrel = Art("barrel");
        barrelRest = barrel.localPosition;
        rail = Art("rail");
        for (int i = 0; i < table.Length; i++) table[i] = ClauseNine.Named(transform, "drone_" + i);
        onFeeder = ClauseNine.Named(transform, "drone_feeder");
        onCat = ClauseNine.Named(transform, "drone_cat");
        home = ClauseNine.Named(transform, "drone_home");
        lastPosition = transform.position - Datum.originPosition;
        lastHeading = transform.eulerAngles.y;

        // The game has just put it in the middle of the collision shapes. The legs lift evenly around the point under it.
        float z = 0f, legs = 0f;
        foreach (ShipPart part in ship.criticalParts)
        {
            z += transform.InverseTransformPoint(part.forceTransform.position).z;
            reach = part.height;
            legs++;
        }
        ship.rb.centerOfMass = new Vector3(0f, CaretLayout.CentreOfMassY, z / legs);
        // A torpedo is for ships only, whatever else its warhead could hurt.
        var types = new Dictionary<UnitDefinition, OpportunityThreat>();
        foreach (UnitDefinition type in Encyclopedia.Lookup.Values)
            if (type != null && !(type is ShipDefinition)) types[type] = default;
        orca.Turret.weaponStations[0].TypeLookup = types;

        motor.volume = 0f;
        driving = ship.LocalSim && GameManager.gameState != GameState.Editor && GameManager.gameState != GameState.Encyclopedia;
        works.Stock(drones.Launcher.ammo, orca.Launcher.ammo);
        Pose();
    }

    private void FixedUpdate()
    {
        if (!driving || ship.disabled) return;
        Rigidbody rb = ship.rb;
        bool stop = works.Stopping;
        if (screws.enabled)
        {
            screws.thrust = stop ? 1f : thrust; // at 0 the game takes the engine for dead
            screws.steeringThrust = stop ? 0f : steering;
        }
        if (stop) rb.AddForce(Vector3.ClampMagnitude(Vector3.ProjectOnPlane(-rb.linearVelocity, Vector3.up) * 0.3f, Brake), ForceMode.Acceleration);
        float kneel = CaretLayout.Ease(works[Drive.Kneel]);
        if (kneel > 0f) rb.AddForce(Vector3.down * (9.81f * kneel * CaretLayout.KneelLoad(reach)), ForceMode.Acceleration);

        if (orca.Launcher.Waiting && works.TorpedoReady is int mouth && mouth >= 0) orca.Launcher.Launch(mouth);
        if (drones.Launcher.Waiting && works.DroneReady) drones.Launcher.Launch(0);
        if (swarm.Launcher.Waiting && works.SwarmReady) swarm.Launcher.Launch(swarm.Launcher.ammo % 4);
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        Motion(dt);
        if (!ship.disabled)
        {
            Signals();
            Count();
            Homecoming();
            works.Step(dt);
        }
        Pose();
        Hum(dt);
    }

    private void Hum(float dt)
    {
        motor.volume = Mathf.MoveTowards(motor.volume, works.Busy && !ship.disabled ? 0.7f : 0f, dt * 2f);
        if (motor.volume > 0f != motor.isPlaying)
        {
            if (motor.isPlaying) motor.Stop();
            else motor.Play();
        }
    }

    // The same on every machine: her inputs stay on the host, her movement does not.
    private void Motion(float dt)
    {
        Vector3 position = transform.position - Datum.originPosition;
        float heading = transform.eulerAngles.y, ease = 1f - Mathf.Exp(-dt * 2f);
        ahead = Mathf.Lerp(ahead, Mathf.Clamp(Vector3.Dot((position - lastPosition) / dt, transform.forward), -20f, 20f), ease);
        turn = Mathf.Lerp(turn, Mathf.Clamp(Mathf.DeltaAngle(lastHeading, heading) / dt, -5f, 5f), ease);
        lastPosition = position;
        lastHeading = heading;
        float screw = Mathf.Repeat(works[Drive.ScrewP] + ahead * 0.25f * dt, 1f);
        works.Set(Drive.ScrewP, screw);
        works.Set(Drive.ScrewS, screw);
        works.Set(Drive.Fins, Mathf.Clamp(turn * 0.3f + 0.15f * Mathf.Sin(Time.time * 0.9f) * Mathf.Clamp01(ahead / 8f), -1f, 1f));
        if (!ship.disabled) works.Set(Drive.Radar, Mathf.Repeat(works[Drive.Radar] + dt / CaretLayout.Seconds[(int)Drive.Radar], 1f));
    }

    private void Signals()
    {
        orca.Look(orca.Launcher.ammo > 0);
        drones.Look(drones.Launcher.ammo > 0);
        swarm.Look(swarm.Launcher.ammo > 0);
        cells.Look(true);
        gun.Look(true);
        // At a target far off the drone boats go first, with torpedoes of the same stock.
        Unit target = orca.Turret != null ? orca.Turret.GetTarget() : null;
        if (target != null) distant = (target.transform.position - transform.position).sqrMagnitude > CommaOrders.Near * CommaOrders.Near;
        works.Torpedoes = !(distant && works.Boats > 0) && (orca.Signal || (driving && orca.Launcher.Waiting));
        works.Drones = drones.Signal || (driving && drones.Launcher.Waiting);
        works.Shoot = driving ? drones.Launcher.Waiting : drones.Signal;
        works.Swarm = swarm.Signal || (driving && swarm.Launcher.Waiting);
        works.Cells = cells.Signal;
        works.Slow = Mathf.Abs(ahead) < 6f;
        if (works.Torpedoes || works.Drones || works.Swarm || works.Cells || gun.Signal) alertUntil = Time.time + 60f;
        works.Alert = Time.time < alertUntil;
        if (target == null) return;
        Vector3 to = transform.InverseTransformPoint(target.transform.position);
        if (Mathf.Abs(to.x) > 0.15f * to.magnitude) works.Side = to.x < 0f ? -1 : 1; // one dead ahead or astern does not make her change sides
    }

    // What has left her, or come aboard, shows in the ammunition on every machine.
    private void Count()
    {
        int flying = drones.Launcher.ammo, swimming = orca.Launcher.ammo;
        if (flying == works.Held + 1 && Time.time - lostAt < 2f)
        {
            lostAt = float.NegativeInfinity;
            works.Catch();
        }
        if (flying == works.Held - 1) works.DroneFired();
        if (swimming == works.Torpedo - 1) works.TorpedoFired();
        if (flying != works.Held || swimming != works.Torpedo || works.LeftBoats != works.OnBoats(swimming)) works.Stock(flying, swimming);
    }

    // A Hammerhead with nothing left to do is called home if the deck is clear for it. With its wheels down on the way up her wake the arm
    // swings out on every machine, and what flies the last stretch is only its picture.
    private void Homecoming()
    {
        if (homing != null && !homing.disabled && homing.gearDeployed)
        {
            homeFrom = transform.InverseTransformPoint(homing.transform.position);
            homeAlong = transform.InverseTransformDirection(homing.transform.forward);
            if (driving && works.CatchReady && homeFrom.z < -80f && homeFrom.sqrMagnitude < HomeRange * HomeRange) TakeIn();
            return;
        }
        if (!ReferenceEquals(homing, null))
        {
            homing = null;
            lostAt = Time.time;
        }
        if (works.Inbound && !works.Caught && Time.time - lostAt > 2f) works.Inbound = false; // shot down, or gone elsewhere
        if (Time.time < nextLook) return;
        nextLook = Time.time + 2f;
        if (works.Inbound || !works.DeckClear || catapult.GetAmmoTotal() >= catapult.GetFullAmmo()) return;
        if (driving) Recall();
        foreach (Unit unit in UnitRegistry.allUnits)
        {
            if (!(unit is Aircraft drone) || drone.disabled || !drone.gearDeployed || drone.Player != null || drone.NetworkHQ != ship.NetworkHQ || drone.definition.jsonKey != CaretDrones.Key) continue;
            if ((drone.transform.position - transform.position).sqrMagnitude > 16f * HomeRange * HomeRange || (driving && !Returning(drone))) continue;
            homing = drone;
            works.Inbound = true;
            return;
        }
    }

    private bool Returning(Aircraft drone) => drone.pilots[0].currentState is CaretReturn state && state.Ship == ship;

    // The first that wants to land, or has been out long enough. Each is called once: if the deck then stays busy it lands ashore.
    private void Recall()
    {
        catapult.Flown.RemoveAll(f => f.Craft == null || f.Craft.disabled || f.Craft.Player != null);
        int i = catapult.Flown.FindIndex(f => f.Craft.pilots[0].currentState is AIPilotLandingState || Time.time - f.Since > OldAge);
        if (i < 0) return;
        Pilot pilot = catapult.Flown[i].Craft.pilots[0];
        catapult.Flown.RemoveAt(i);
        if (!pilot.dead) pilot.SwitchState(new CaretReturn(ship));
    }

    private void TakeIn()
    {
        Aircraft drone = homing;
        homing = null;
        lostAt = Time.time;
        ship.ServerObjectManager.Destroy(drone.gameObject, true);
        catapult.Count(1);
    }

    private float Shown(Drive drive) => CaretLayout.Shown(drive, works[drive]);

    // A part shot off keeps its joints until the game clears it away; from then on they are null.
    private void Pose()
    {
        foreach (Joint joint in joints)
        {
            if (joint.Part == null) continue;
            Vector3 at = joint.Rest;
            Quaternion turned = Quaternion.identity;
            foreach (CaretLayout.Step step in joint.Steps)
            {
                float amount = step.Amount * Shown(step.By);
                var axis = new Vector3(step.X, step.Y, step.Z);
                if (step.Turn) turned *= Quaternion.AngleAxis(amount, axis);
                else at += turned * (axis * amount);
            }
            joint.Part.SetLocalPositionAndRotation(at, turned);
        }
        if (barrel != null) barrel.localPosition = barrelRest + Vector3.forward * (2.3f * Shown(Drive.RunOut));
        Boats();
        if (scissorA != null)
        {
            float lift = Shown(Drive.Lift), open = CaretLayout.ScissorDegrees(lift) - CaretLayout.ScissorDegrees(0f);
            var middle = new Vector3(CaretLayout.CatX, CaretLayout.ScissorMiddle(lift), CaretLayout.CatZ);
            scissorA.SetLocalPositionAndRotation(middle, Quaternion.Euler(-open, 0f, 0f));
            scissorB.SetLocalPositionAndRotation(middle, Quaternion.Euler(open, 0f, 0f));
            Drones(lift);
        }
        foreach (Ram ram in rams)
        {
            if (ram.Barrel == null || ram.Rod == null) continue;
            ram.Barrel.localRotation = Quaternion.FromToRotation(ram.Out, ram.Barrel.parent.InverseTransformPoint(ram.Rod.position) - ram.Barrel.localPosition);
            ram.Rod.localRotation = Quaternion.FromToRotation(ram.Back, ram.Rod.parent.InverseTransformPoint(ram.Barrel.position) - ram.Rod.localPosition);
        }
    }

    // A drone boat rolls down its slip with the ramp and floats off astern, where CommaBay lets it go.
    private void Boats()
    {
        if (stern == null) return;
        float tilt = -CaretLayout.RampDrop * Shown(Drive.Ramps);
        for (int i = 0; i < boats.Length; i++)
        {
            float way = works[Drive.Boat1 + i], swim = Mathf.Max(0f, way - 0.5f) * 2f;
            Quaternion slip = Quaternion.Euler(tilt, 0f, 0f);
            Vector3 at = slips[i] + slip * new Vector3(0f, 0f, -CaretLayout.BoatSlide * CaretLayout.Ease(way * 2f));
            if (swim > 0f)
            {
                var middle = new Vector3(0f, CaretLayout.BoatKeel, CaretLayout.BoatMiddle);
                Vector3 keel = at + slip * middle, sea = stern.TransformPoint(keel);
                float level = CaretLayout.Ease(swim * 2.5f);
                sea.y = Datum.LocalSeaY - Draught;
                keel.y = Mathf.Lerp(keel.y, stern.InverseTransformPoint(sea).y, level);
                keel.z -= CaretLayout.BoatAstern * CaretLayout.Ease(swim);
                slip = Quaternion.Euler(tilt * (1f - level), 0f, 0f);
                at = keel - slip * middle;
            }
            boats[i].SetLocalPositionAndRotation(at, slip);
        }
    }

    // The Hammerheads about the ship: on the table, on the feeder and on the shuttle, which carry them, and coming home.
    private void Drones(float lift)
    {
        // Below deck they are drawn only while something is open to look in by.
        bool open = lift > 0f || works[Drive.Gate] > 0f || works[Drive.DoorP] > 0f || works[Drive.DoorS] > 0f;
        for (int i = 0; i < table.Length; i++) Show(table[i], open && works.OnTable[i]);
        Show(onFeeder, open && works.OnFeeder);
        if (Show(onCat, works.OnCat)) CaretDrones.Wings(onCat, 1f - Shown(Drive.Spread));
        const float deck = CaretLayout.Deck + CaretLayout.Stance;
        if (!Show(home, works.Caught || works.Rolling)) return;
        var spot = new Vector3(-7.4f, deck, -16f);
        if (works.Rolling)
        {
            float back = works[Drive.Return];
            home.SetLocalPositionAndRotation(Vector3.Lerp(spot, new Vector3(CaretLayout.CatX, deck, CaretLayout.CatZ), CaretLayout.Ease((back - 0.3f) / 0.7f)), Quaternion.identity);
            CaretDrones.Wings(home, CaretLayout.Ease(back / 0.3f));
            return;
        }
        Vector3 hook = rail != null ? home.parent.InverseTransformPoint(rail.TransformPoint(0f, -1.7f, 0f)) : spot;
        float t = works[Drive.Approach];
        CaretDrones.Wings(home, 0f);
        if (t < 1f)
        {
            Vector3 a = homeFrom, b = a + homeAlong * 150f, c = hook + new Vector3(-4f, 5f, -160f), before = Curve(a, b, c, hook, Mathf.Max(0f, t - 0.01f)), now = Curve(a, b, c, hook, t);
            Vector3 way = t > 0f ? now - before : homeAlong;
            home.SetLocalPositionAndRotation(now, Quaternion.LookRotation(way.sqrMagnitude > 1e-6f ? way : Vector3.forward));
            return;
        }
        // The arm swings the drone in and sets it down on the deck.
        float set = CaretLayout.Ease((0.75f - works[Drive.Arm]) / 0.5f);
        home.SetLocalPositionAndRotation(Vector3.Lerp(hook, spot, set) + Vector3.up * (2f * set * (1f - set)), Quaternion.identity);
    }

    private static Vector3 Curve(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    {
        float s = 1f - t;
        return s * s * s * a + 3f * s * s * t * b + 3f * s * t * t * c + t * t * t * d;
    }

    private static bool Show(Transform t, bool on)
    {
        if (t == null) return false;
        if (t.gameObject.activeSelf != on) t.gameObject.SetActive(on);
        return on;
    }
}
