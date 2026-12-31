using System.Collections.Generic;
using UnityEngine;
using NuclearOption.SavedMission;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

// Moves everything on a Comma that moves, and on the host decides where she goes and fires what CommaWorks has ready. The game sends her
// position, targets and ammunition to the other machines, and the rig on each reads the rest from those.
[DefaultExecutionOrder(-50)] // before the engine reads the helm
internal sealed class CommaRig : MonoBehaviour
{
    private const float SeeRange = 40000f, HomeRange = 60000f, DockRange = 1800f, WaitAstern = 260f, CastOff = 95f;

    private struct Joint
    {
        internal Transform Part;
        internal Vector3 Rest;
        internal CommaLayout.Step Move;
    }

    private readonly CommaWorks works = new CommaWorks();
    private readonly Joint[] joints = new Joint[CommaLayout.Joints.Length];
    private Ship ship, home;
    private ShipAI pilot;
    private Turret gunner, torpedoes;
    private Gun gun;
    private FathomLauncher launcher;
    private Transform mount;
    private Renderer[] loaded;
    private Vector3 mountRest, lastPosition, goal;
    private float ahead, turn, slowing, lastHeading, gunUntil, torpedoUntil, nextThought, lastOrder = float.NegativeInfinity, nextLook;
    private bool driving, lined, ordered, docking, away;
    private CommaHelm.Errand errand;

    internal CommaWorks Works => works;
    internal CommaHelm.Errand Errand => errand;
    internal FathomLauncher Launcher => launcher;
    internal Ship Home => home;
    internal bool Lined => lined;
    internal bool Ordered => ordered;

    // Which way round the enemy she goes, and where she is to come alongside, facing as she must come in; both from her ship, on the host.
    internal int Slip = 1;
    internal Ship Mother;
    internal Transform Berth;
    internal bool Docked { get; private set; }
    private int? given;

    // How many torpedoes she leaves with; the game fills her tubes when she is made.
    internal void Load(int count) => given = count;

    private void Start()
    {
        ship = GetComponent<Ship>();
        if (ship == null || ship.rb == null) { enabled = false; return; }
        pilot = GetComponent<ShipAI>();
        mount = ClauseNine.Named(transform, "turret_F");
        mountRest = mount.localPosition;
        gunner = mount.GetComponent<Turret>();
        gun = mount.GetComponentInChildren<Gun>(true);
        torpedoes = ClauseNine.Named(transform, "orcaStation").GetComponent<Turret>();
        launcher = (FathomLauncher)torpedoes.weaponStations[0].Weapons[0];
        Transform Art(string name) => ClauseNine.Named(transform, "comma_" + name);
        for (int i = 0; i < joints.Length; i++)
        {
            Transform t = Art(CommaLayout.Joints[i].Name);
            joints[i] = new Joint { Part = t, Rest = t.localPosition, Move = CommaLayout.Joints[i].Move };
        }
        loaded = new[] { Art("orca_p").GetComponent<Renderer>(), Art("orca_s").GetComponent<Renderer>() };
        lastPosition = transform.position - Datum.originPosition;
        lastHeading = transform.eulerAngles.y;

        // The game has just put it in the middle of the collision shapes. Her hull lifts evenly around the point over it.
        float z = 0f;
        foreach (var plan in CommaLayout.Parts)
            if (plan.Lift > 0f) z += plan.Lift * transform.InverseTransformPoint((plan.Donor.Length == 0 ? transform : ClauseNine.Named(transform, plan.Donor)).GetComponent<ShipPart>().forceTransform.position).z;
        ship.rb.centerOfMass = new Vector3(0f, CommaLayout.CentreOfMassY, z);
        ship.rb.angularDamping = 1f;
        // A torpedo is for ships only, whatever else its warhead could hurt.
        var types = new Dictionary<UnitDefinition, OpportunityThreat>();
        foreach (UnitDefinition type in Encyclopedia.Lookup.Values)
            if (type != null && !(type is ShipDefinition)) types[type] = default;
        torpedoes.weaponStations[0].TypeLookup = types;

        driving = ship.LocalSim && GameManager.gameState != GameState.Editor && GameManager.gameState != GameState.Encyclopedia;
        if (driving) ship.UnitCommand.ProcessSetDestination += Order;
        Pose();
    }

    private void OnDestroy()
    {
        if (driving && ship != null) ship.UnitCommand.ProcessSetDestination -= Order;
    }

    // A player's order goes before her own errand, until she has been there and waited.
    private void Order(ref UnitCommand.Command command)
    {
        if (command.FromPlayer) ordered = true;
    }

    private void FixedUpdate()
    {
        if (!driving || ship.disabled) return;
        Rigidbody rb = ship.rb;
        // At speed the water lifts her bow, and she leans into a turn.
        float way = Vector3.Dot(rb.linearVelocity, transform.forward), plane = Mathf.Clamp01(way * way / 420f);
        rb.AddForceAtPosition(Vector3.up * (0.25f * 9.81f * plane * CommaLayout.Mass), rb.worldCenterOfMass + transform.forward * 3.5f);
        // The game lifts her along her middle line only: the width of her hull, which holds her upright, is this spring.
        float lean = Mathf.Clamp(-0.05f * way * rb.angularVelocity.y, -0.25f, 0.25f) - Mathf.DeltaAngle(0f, transform.eulerAngles.z) * Mathf.Deg2Rad;
        rb.AddTorque(transform.forward * (CommaLayout.Mass * (10f * lean - 3.4f * Vector3.Dot(rb.angularVelocity, transform.forward))));
        gun.Safety = !works.GunReady;
        if (given is int count && launcher.weaponStation != null)
        {
            given = null;
            launcher.ammo = Mathf.Min(launcher.ammo, count);
            launcher.weaponStation.AccountAmmo();
            ship.SendRpcSyncAmmoCount(launcher.weaponStation.Number);
        }
        if (launcher.Waiting && works.TorpedoReady) launcher.Launch(CommaLayout.Tubes - launcher.ammo);
        Dock(way);
    }

    private void Dock(float way)
    {
        docking = Berth != null && errand == CommaHelm.Errand.Home && !ordered && (transform.position - Berth.position).sqrMagnitude < DockRange * DockRange;
        if (!docking)
        {
            lined = Docked = false;
            if (away || home == null) return;
            // Let go behind her ship, she has it right ahead: she backs off before anything else.
            Vector3 to = home.transform.position - transform.position;
            if (to.sqrMagnitude > CastOff * CastOff || Vector3.Dot(to, transform.forward) < 0f) away = true;
            else (ship.GetInputs().throttle, ship.GetInputs().steering) = (-1f, 0f);
            return;
        }
        Vector3 at = Berth.InverseTransformPoint(transform.position);
        float off = Mathf.DeltaAngle(Berth.eulerAngles.y, transform.eulerAngles.y);
        Docked = CommaHelm.Docked(at.x, at.z, off, way);
        ShipInputs helm = ship.GetInputs();
        (helm.throttle, helm.steering) = CommaHelm.Dock(at.x, at.z, off, way, ref lined);
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        Motion(dt);
        if (!ship.disabled)
        {
            Look();
            if (driving) Think();
            Signals(dt);
            works.Step(dt);
        }
        Pose();
    }

    // The same on every machine: her helm stays on the host, her movement does not.
    private void Motion(float dt)
    {
        Vector3 position = transform.position - Datum.originPosition;
        float heading = transform.eulerAngles.y, ease = 1f - Mathf.Exp(-dt * 3f), was = ahead;
        ahead = Mathf.Lerp(ahead, Mathf.Clamp(Vector3.Dot((position - lastPosition) / dt, transform.forward), -10f, 40f), ease);
        turn = Mathf.Lerp(turn, Mathf.Clamp(Mathf.DeltaAngle(lastHeading, heading) / dt, -60f, 60f), ease);
        slowing = Mathf.Lerp(slowing, (was - ahead) / dt, ease * 0.5f);
        lastPosition = position;
        lastHeading = heading;
    }

    // Her ship: the nearest Caret of her side.
    private void Look()
    {
        if (home != null && home.disabled) home = null;
        if (Mother != null && !Mother.disabled) { home = Mother; return; }
        if (Time.time < nextLook) return;
        nextLook = Time.time + 2f;
        float best = HomeRange * HomeRange;
        home = null;
        foreach (Unit unit in UnitRegistry.allUnits)
        {
            if (!(unit is Ship other) || other.disabled || other.NetworkHQ != ship.NetworkHQ || other.definition.jsonKey != CaretLayout.Key) continue;
            float far = (other.transform.position - transform.position).sqrMagnitude;
            if (far >= best) continue;
            best = far;
            home = other;
        }
    }

    private void Signals(float dt)
    {
        Vector3 to = home != null ? home.transform.position - transform.position : Vector3.zero;
        float far = home != null ? to.magnitude : float.PositiveInfinity;
        works.Clear = far > 75f;
        works.Homing = far < 160f && Vector3.Dot(to.normalized, transform.forward) > 0.8f;
        works.Knots = ahead * 1.94384f;
        works.Helm = -turn / 20f;
        works.Braking = slowing > 0.7f && ahead > 0.5f;
        if ((launcher.ammo > 0 && torpedoes.GetTarget() != null) || (driving && launcher.Waiting)) torpedoUntil = Time.time + 6f;
        works.Torpedo = Time.time < torpedoUntil;
        if (gunner.GetTarget() != null && gun.ammo > 0) gunUntil = Time.time + 10f;
        // Before it goes down it turns to the front, over the slot for its barrel.
        bool shoot = Time.time < gunUntil;
        if (!shoot && gunner.GetTarget() == null)
        {
            gunner.traverseAngle = Mathf.MoveTowards(Mathf.DeltaAngle(0f, gunner.traverseAngle), 0f, gunner.traverseRate * dt);
            gunner.elevationAngle = Mathf.MoveTowards(gunner.elevationAngle, 0f, gunner.elevationRate * dt);
            mount.localEulerAngles = new Vector3(0f, gunner.traverseAngle, 0f);
            gunner.elevationTransform.localEulerAngles = new Vector3(gunner.elevationAngle, 0f, 0f);
        }
        works.Shoot = shoot || Mathf.Abs(gunner.traverseAngle) > 0.5f || Mathf.Abs(gunner.elevationAngle) > 0.5f;
    }

    private void Think()
    {
        if (Time.time < nextThought || ship.NetworkHQ == null) return;
        nextThought = Time.time + 1f;
        if (ordered && !pilot.commandedDestination) ordered = false;
        if (ordered) return;
        Unit enemy = launcher.ammo > 0 ? Enemy() : null;
        errand = CommaHelm.Next(launcher.ammo, enemy != null, home != null);
        if (docking) return;
        if (errand == CommaHelm.Errand.Attack)
        {
            Vector3 at = ship.NetworkHQ.GetKnownPosition(enemy).Value.AsVector3(), from = (home != null ? home : ship).GlobalPosition().AsVector3();
            var (x, z) = CommaHelm.FiringPoint(at.x, at.z, from.x, from.z, home != null ? Slip : 1);
            var to = new Vector3(x, 0f, z);
            if (home != null)
            {
                // With her ship between her and the enemy she goes out to the side first.
                Vector3 mine = home.transform.InverseTransformPoint(transform.position), there = home.transform.InverseTransformPoint(new GlobalPosition(to).ToLocalPosition());
                if (Mathf.Abs(mine.x) < 160f && mine.z < 60f && mine.z > -600f && there.z > mine.z) to = (home.transform.position + home.transform.right * (there.x < 0f ? -3000f : 3000f)).ToGlobalPosition().AsVector3();
            }
            Go(to);
        }
        else if (errand == CommaHelm.Errand.Home) Go((home.transform.position - home.transform.forward * (WaitAstern + 60f * Slip)).ToGlobalPosition().AsVector3());
    }

    private void Go(Vector3 to)
    {
        if ((to - goal).sqrMagnitude < 150f * 150f && Time.time - lastOrder < 30f) return;
        goal = to;
        lastOrder = Time.time;
        ship.UnitCommand.SetDestination(new GlobalPosition(to), false);
    }

    // The nearest enemy ship her side knows of.
    private Unit Enemy()
    {
        Unit nearest = null;
        float best = SeeRange * SeeRange;
        foreach (PersistentID id in ship.NetworkHQ.trackingDatabase.Keys)
        {
            if (!UnitRegistry.TryGetUnit(id, out Unit unit) || !(unit is Ship other) || other.disabled || other.NetworkHQ == null || other.NetworkHQ == ship.NetworkHQ) continue;
            if (((ShipDefinition)other.definition).shipType == SeaFacility.PlatformType || !ship.NetworkHQ.TryGetKnownPosition(other, out GlobalPosition at)) continue;
            float far = (at - ship.GlobalPosition()).sqrMagnitude;
            if (far >= best) continue;
            best = far;
            nearest = other;
        }
        return nearest;
    }

    // A part shot off keeps its joints until the game clears it away; from then on they are null.
    private void Pose()
    {
        foreach (Joint joint in joints)
        {
            if (joint.Part == null) continue;
            CommaLayout.Step move = joint.Move;
            var axis = new Vector3(move.X, move.Y, move.Z);
            float amount = move.Amount * CommaLayout.Shown(move.By, works[move.By]);
            if (move.Turn) joint.Part.localRotation = Quaternion.AngleAxis(amount, axis);
            else joint.Part.localPosition = joint.Rest + axis * amount;
        }
        if (mount != null) mount.localPosition = mountRest + Vector3.up * (0.46f * CommaLayout.Shown(CommaDrive.Gun, works[CommaDrive.Gun]));
        for (int i = 0; i < loaded.Length; i++) if (loaded[i] != null) loaded[i].enabled = launcher.ammo > (i == 0 ? 1 : 0);
    }
}
