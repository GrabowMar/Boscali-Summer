using BoscaliSummer.Core.Math;
using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

// Takes a Fathom under water and back, launches her missiles, and moves everything on her that moves. The host steers her; the game
// sends her position, targets and ammunition to the others, and the rig on each machine reads the rest from those.
internal sealed class FathomRig : MonoBehaviour
{
    private const float DivedThrust = 1.14e6f, SurfacedThrust = 0.25e6f, TankTime = 8f, Deep = 1000f, TurnPerMetre = -64f, Unseen = 9000f;

    // The rams that lift a hatch, in the plane of its hinge: outboard of the tube's middle and over the deck (docs/design/fathom/tools/detail.py).
    private const float RamFootOut = 0.80f, RamFootUp = -1.10f, HingeOut = 1.12f, HingeUp = -0.03f, TipAlong = 0.25f, TipUnder = 0.16f, Deck = -0.85f;

    private Ship ship;
    private ShipPropulsion screw;
    private FathomLauncher tubes;
    private Turret turret;
    private Radar radar;
    private TargetDetector lookout;
    private Transform keel, masts, propeller, planePort, planeStarboard;
    private Vector3 mastsUp;
    private Renderer[] mastParts, inside;
    private readonly Transform[] rudders = new Transform[4];
    private Transform[] hatches, rams;
    private Renderer[] closures;
    private float[] open, firedAt;
    private bool driving, dived, hurt, surface, showing = true;
    private float tanks, target = -FathomLayout.Freeboard, water = Deep, whole = 1f, mastDown, climb, ahead, turn;
    private int ammo, opening = -1;
    private Vector3 lastPosition;
    private float lastHeading;

    internal float Depth => Datum.LocalSeaY - transform.position.y;
    internal float Target => target;
    internal float Whole => whole;
    internal bool Dived => dived;
    internal float Open(int cell) => open[cell];
    internal bool Started => open != null;
    internal bool GoesUp => driving ? target <= 0f : !dived;

    internal string Notice =>
        driving && target <= 0f && !surface && dived ? (hurt ? MfdStrings.Submarine.FloodedComingUp : MfdStrings.Submarine.ShallowAhead)
        : opening >= 0 && open[opening] < 1f ? MfdStrings.Submarine.HatchOpening
        : Time.timeSinceLevelLoad - tubes.RefusedAt < 2f ? MfdStrings.Submarine.NoTarget : null;

    // The player's order, on the host. It ends when nobody has the helm any more: then she dives by herself again.
    internal string Order(bool up)
    {
        if (!driving || ship.disabled) return string.Empty;
        surface = up;
        Look();
        return up ? MfdStrings.Submarine.Surfacing : target > 0f ? MfdStrings.Submarine.Diving : hurt ? MfdStrings.Submarine.Flooded : MfdStrings.Submarine.TooShallow;
    }

    internal bool Lost => FathomLayout.Lost(whole, Depth, transform.up.y);

    private void Start()
    {
        ship = GetComponent<Ship>();
        if (ship == null || ship.rb == null) { enabled = false; return; }
        screw = GetComponentInChildren<ShipPropulsion>(true);
        tubes = GetComponentInChildren<FathomLauncher>(true);
        turret = GetComponentInChildren<Turret>(true);
        radar = GetComponentInChildren<Radar>(true);
        lookout = transform.Find("bridge").GetComponent<TargetDetector>();
        keel = transform.Find("keel");
        Transform art = transform.Find("fathom");
        masts = art.Find("masts");
        mastsUp = masts.localPosition;
        mastParts = masts.GetComponentsInChildren<Renderer>(true);
        propeller = art.Find("propeller");
        planePort = art.Find("plane_port");
        planeStarboard = art.Find("plane_starboard");
        for (int i = 0; i < 4; i++) rudders[i] = art.Find("rudder_" + (i + 1));

        int cells = tubes.launchTransforms.Length;
        hatches = new Transform[cells];
        rams = new Transform[cells];
        closures = new Renderer[cells];
        open = new float[cells];
        firedAt = new float[cells];
        var unseen = new List<Renderer> { art.Find("tubes").GetComponent<Renderer>() };
        for (int i = 0; i < cells; i++)
        {
            string number = (i + 1).ToString("00");
            hatches[i] = art.Find("hatch_" + number);
            rams[i] = art.Find("ram_" + number);
            closures[i] = art.Find("closure_" + number).GetComponent<Renderer>();
            unseen.Add(rams[i].GetComponent<Renderer>());
            firedAt[i] = float.NegativeInfinity;
        }
        inside = unseen.ToArray();
        ammo = tubes.ammo;
        lastPosition = transform.position - Datum.originPosition;
        lastHeading = transform.eulerAngles.y;

        // The game has just put it in the middle of the collision shapes.
        ship.rb.centerOfMass = new Vector3(0f, FathomLayout.CentreOfMassY, FathomLayout.CentreOfMassZ);
        // No part of her breaks off, so the game would take every hole for a small one. She leaks like the stock carriers, whose parts go at -1000.
        foreach (ShipPart part in ship.parts)
            part.onApplyDamage += hit => part.leakRate = Mathf.Lerp(part.leakRateMax, part.leakRateMin, (hit.hitPoints + 1000f) / (part.leakThreshold + 1000f));
        driving = ship.LocalSim && GameManager.gameState != GameState.Editor && GameManager.gameState != GameState.Encyclopedia;
        if (Depth > 0f) { tanks = 1f; target = Mathf.Min(Depth, FathomLayout.LaunchDepth); } // a saved battle brings her back under water
        if (driving) InvokeRepeating(nameof(Look), 1f, 1f);
        Hatches(0f, force: true);
    }

    // What the captain decides once a second: how deep the sea is here and on the way she is going, and what depth that allows.
    private void Look()
    {
        if (ship.disabled) return;
        water = Deep;
        Vector3 course = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
        for (int i = 0; i <= 4; i++)
        {
            Vector3 from = transform.position + course * (i * 100f);
            from.y = Datum.LocalSeaY - 1f;
            if (Physics.Raycast(from, Vector3.down, out RaycastHit hit, Deep, PhysicsLayers.StaticsMask)) water = Mathf.Min(water, hit.distance + 1f);
        }
        float now = 0f, once = 0f;
        foreach (ShipPart part in ship.parts) { now += part.displacement; once += part.originalDisplacement; }
        whole = now / once;
        hurt = whole < (hurt ? 0.995f : 0.97f);
        if (surface && !UnitControlState.IsUnitPossessed(ship.persistentID)) surface = false;
        target = hurt || surface ? -FathomLayout.Freeboard : FathomLayout.Target(water, target > 0f);
    }

    private void FixedUpdate()
    {
        if (!driving) return;
        Vector3 at = keel.position;
        at.y = Datum.LocalSeaY - 10.45f + FathomLayout.Freeboard; // the game's helmsman looks for shoals from here, whatever her depth
        keel.position = at;

        Rigidbody rb = ship.rb;
        float dt = Time.fixedDeltaTime, depth = Depth, sinking = -rb.linearVelocity.y;
        // Dead, her tanks stay as they are and the water that comes in takes her down. Going up she keeps them until she breaks the surface; hurt she blows them.
        if (!ship.disabled) tanks = Mathf.MoveTowards(tanks, target > 0f || (depth > 0f && !hurt) ? 1f : 0f, dt / TankTime);
        if (screw.enabled && screw.thrust > 0f) screw.thrust = Mathf.Lerp(SurfacedThrust, DivedThrust, tanks);
        int next = FathomLayout.NextCell(open.Length, tubes.ammo);
        if (!ship.disabled && tubes.Waiting && FathomLayout.CanLaunch(depth, transform.up.y) && next < open.Length && open[next] >= 1f) tubes.Launch(next);
        if (tanks <= 0f) return;

        float lift = 0f, under = 0f;
        foreach (ShipPart part in ship.parts)
        {
            if (!part.JobFields.IsCreated) continue;
            float wet = part.JobFields.Ref().submergedAmount;
            lift += Mathf.Lerp(1.2f, 1000f, wet) * Scalar.Pull * part.originalDisplacement; // whole rooms: she cannot trim away the water in a flooded one
            under += wet / ship.parts.Count;
        }
        float down = ship.disabled ? 0f : FathomLayout.Trim(depth, target, sinking, under);
        rb.AddForce(Vector3.down * (tanks * (rb.mass * (down - Scalar.Pull) + lift)));
        if (ship.disabled) return;

        // The planes hold her level, or a few degrees up or down on the way to another depth.
        float wanted = Mathf.Clamp(sinking * 7f, -7f, 7f) * Mathf.Deg2Rad, nose = -Mathf.Asin(Mathf.Clamp(transform.forward.y, -1f, 1f));
        float rate = Vector3.Dot(rb.angularVelocity, transform.right);
        rb.AddTorque(transform.right * (tanks * ((wanted - nose) * 0.04f - rate * 0.35f)), ForceMode.Acceleration);

        // Fire control waits until she lies still, and water alone takes minutes to stop her.
        if (Mathf.Abs(ship.GetInputs().throttle) < 0.05f)
            rb.AddForce(Vector3.ClampMagnitude(Vector3.ProjectOnPlane(-rb.linearVelocity, Vector3.up) * 0.1f, 0.1f), ForceMode.Acceleration);
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        Motion(dt);
        Dive(dt);
        Hatches(dt, force: false);
    }

    // The same on every machine: her inputs stay on the host, her movement does not.
    private void Motion(float dt)
    {
        Vector3 position = transform.position - Datum.originPosition, step = (position - lastPosition) / dt;
        float heading = transform.eulerAngles.y, ease = 1f - Mathf.Exp(-dt * 2f);
        lastPosition = position;
        ahead = Mathf.Lerp(ahead, Mathf.Clamp(Vector3.Dot(step, transform.forward), -15f, 15f), ease);
        climb = Mathf.Lerp(climb, Mathf.Clamp(step.y, -3f, 3f), ease);
        turn = Mathf.Lerp(turn, Mathf.Clamp(Mathf.DeltaAngle(lastHeading, heading) / dt, -5f, 5f), ease);
        lastHeading = heading;

        propeller.Rotate(0f, 0f, TurnPerMetre * ahead * dt, Space.Self);
        float up = dived ? Mathf.Clamp(climb / FathomLayout.MostSpeed, -1f, 1f) : 0f, right = Mathf.Clamp(turn, -1f, 1f);
        planePort.localRotation = planeStarboard.localRotation = Quaternion.Euler(-FathomLayout.PlaneMost * up, 0f, 0f);
        for (int i = 0; i < 4; i++)
        {
            float a = (45f + 90f * i) * Mathf.Deg2Rad, x = Mathf.Cos(a), y = Mathf.Sin(a);
            float angle = Mathf.Clamp(Mathf.Sign(x) * up - Mathf.Sign(y) * right, -1f, 1f) * FathomLayout.RudderMost;
            rudders[i].localRotation = Quaternion.AngleAxis(angle, new Vector3(x, y, 0f));
        }
    }

    // Under water she neither sees nor is seen, and her masts are down.
    private void Dive(float dt)
    {
        bool now = Depth > (dived ? 2f : 3.5f) && !ship.disabled;
        if (now != dived)
        {
            dived = now;
            ship.ModifyVisibility(dived ? -Unseen : Unseen);
            radar.activated = lookout.activated = !dived;
        }
        float down = Mathf.MoveTowards(mastDown, dived ? 1f : 0f, dt / 6f);
        if (down == mastDown) return;
        mastDown = down;
        masts.localPosition = mastsUp + Vector3.down * (FathomLayout.MastTravel * mastDown);
        foreach (Renderer r in mastParts) r.enabled = mastDown < 1f;
    }

    private void Hatches(float dt, bool force)
    {
        int cells = open.Length, loaded = tubes.ammo;
        if (loaded == ammo - 1) firedAt[FathomLayout.NextCell(cells, ammo)] = Time.time;
        ammo = loaded;
        int next = FathomLayout.NextCell(cells, loaded);
        bool signal = !ship.disabled && (driving ? tubes.Waiting : turret.GetTarget() != null), any = false;
        opening = signal && next < cells ? next : -1;
        for (int i = 0; i < cells; i++)
        {
            float to = Mathf.MoveTowards(open[i], (signal && i == next) || Time.time - firedAt[i] < 4f ? 1f : 0f, dt / FathomLayout.HatchTime);
            any |= to > 0f;
            closures[i].enabled = to > 0f && FathomLayout.Loaded(i, cells, loaded);
            if (to == open[i] && !force) continue;
            open[i] = to;
            float side = hatches[i].localPosition.x > 0f ? 1f : -1f, angle = FathomLayout.HatchOpen * Mathf.SmoothStep(0f, 1f, to);
            hatches[i].localRotation = Quaternion.Euler(0f, 0f, -side * angle);
            Vector2 tip = RamTip(angle), rest = RamTip(0f);
            rams[i].localPosition = new Vector3(side * (Mathf.Abs(tubes.launchTransforms[i].localPosition.x) + tip.x), Deck + tip.y, rams[i].localPosition.z);
            rams[i].localRotation = Quaternion.Euler(0f, 0f, -side * (Lean(tip) - Lean(rest)));
        }
        if (any == showing && !force) return;
        showing = any;
        foreach (Renderer r in inside) r.enabled = any;
    }

    private static Vector2 RamTip(float angle)
    {
        float a = angle * Mathf.Deg2Rad, c = Mathf.Cos(a), s = Mathf.Sin(a);
        return new Vector2(HingeOut - TipAlong * c - TipUnder * s, HingeUp + TipAlong * s - TipUnder * c);
    }

    private static float Lean(Vector2 tip) => Mathf.Atan2(tip.x - RamFootOut, tip.y - RamFootUp) * Mathf.Rad2Deg;
}

// Her helm, for the player who takes her over.
internal sealed class FathomHelm : ISubmarinePort
{
    private const float KeelUnderOrigin = 10.45f;

    public bool Read(Unit unit, out SubmarineReading reading)
    {
        reading = default;
        if (!unit.TryGetComponent(out FathomRig rig) || !rig.Started) return false;
        reading = new SubmarineReading { KeelDepth = rig.Depth + KeelUnderOrigin, Dived = rig.Dived, GoesUp = rig.GoesUp, Notice = rig.Notice };
        return true;
    }

    public string Order(Unit unit, bool surface) => unit.TryGetComponent(out FathomRig rig) ? rig.Order(surface) : string.Empty;
}

// Her ten tubes. The game's fire control orders a launch as from any truck; the missile leaves when the rig has the hatch open.
internal class FathomLauncher : MissileLauncher
{
    private readonly List<(Unit Owner, Unit Target, WeaponStation Station)> orders = new List<(Unit, Unit, WeaponStation)>();
    private readonly PersistentID[] singleTarget = new PersistentID[1];
    [SerializeField] internal bool aimedByTurret; // the turret picks the targets, and tells the other machines itself
    private PersistentID shown = PersistentID.None;

    internal bool Waiting => orders.Count > 0;
    internal float RefusedAt { get; private set; } = float.NegativeInfinity; // when she was last told to fire at nothing

    public override void Fire(Unit owner, Unit target, Vector3 inheritedVelocity, WeaponStation station, GlobalPosition aimpoint)
    {
        if (target == null) RefusedAt = Time.timeSinceLevelLoad;
        if (target == null || orders.Count >= ammo) return;
        int same = 0;
        foreach (var order in orders) if (order.Target == target) same++;
        if (same >= Mathf.Max(1f, info.CalcAttacksNeeded(target))) return;
        orders.Add((owner, target, station));
        Show();
    }

    internal void Launch(int cell)
    {
        var (owner, target, station) = orders[0];
        currentCell = cell;
        int before = ammo;
        if (Valid(target)) Loose(owner, target, station);
        if (Valid(target) && ammo == before) return; // the last one has just left
        orders.RemoveAt(0);
        Show();
    }

    protected virtual void Loose(Unit owner, Unit target, WeaponStation station) => base.Fire(owner, target, owner.rb.linearVelocity, station, default);

    private bool Valid(Unit target) => target != null && !target.disabled && target.NetworkHQ != attachedUnit.NetworkHQ;

    // The station's target tells the other machines to open the next hatch.
    private void Show()
    {
        while (orders.Count > 0 && !Valid(orders[0].Target)) orders.RemoveAt(0);
        if (aimedByTurret) return;
        PersistentID next = orders.Count > 0 ? orders[0].Target.persistentID : PersistentID.None;
        if (next == shown) return;
        shown = next;
        GameRefs.NativeCore.UnitSetStationTargetsDelegate fn = GameRefs.NativeCore.UnitRpcSetStationTargetsFn;
        if (fn == null || attachedUnit == null) return;
        byte station = weaponStation != null ? weaponStation.Number : (byte)0;
        if (orders.Count > 0)
        {
            singleTarget[0] = next;
            fn(attachedUnit, station, singleTarget);
        }
        else fn(attachedUnit, station, ReadOnlySpan<PersistentID>.Empty);
    }
}

// A missile on its way up from a Fathom: gas and water carry it, its motor waits until it is in the air, and the game must not take the
// water for something it has flown into.
internal sealed class ColdLaunch : MonoBehaviour
{
    internal static readonly HashSet<Missile> Rising = new HashSet<Missile>();

    private Missile missile;
    private float time, height;
    private bool splashed;

    internal static void Begin(Missile missile)
    {
        if (missile.owner == null || !missile.owner.TryGetComponent(out FathomRig _) || missile.motors.Length == 0) return;
        missile.gameObject.AddComponent<ColdLaunch>().missile = missile;
        missile.motors[0].delayTimer = float.MaxValue;
        Rising.Add(missile);
        if (missile.LocalSim) missile.rb.freezeRotation = true;
    }

    private void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime, now = missile.transform.position.y - Datum.LocalSeaY, rising = (now - height) / dt;
        bool first = time == 0f;
        time += dt;
        height = now;
        if (missile.LocalSim)
        {
            missile.timeSinceSpawn = 0f; // the game blows a missile up that is slow four seconds after its launch
            rising = missile.rb.linearVelocity.y;
            if (now < 0f) missile.rb.AddForce(Vector3.up * FathomLayout.Lift, ForceMode.Acceleration);
        }
        if (first) return;
        if (!splashed && now > -FathomLayout.HalfMissile)
        {
            splashed = true;
            Vector3 at = missile.transform.position;
            at.y = Datum.LocalSeaY;
            if (GameManager.ShowEffects && GameAssets.i.splash_large != null) Destroy(Instantiate(GameAssets.i.splash_large, at, Quaternion.LookRotation(Vector3.up), Datum.origin), 20f);
        }
        if (FathomLayout.Lights(now, rising, time) || missile.disabled) Destroy(this);
    }

    private void OnDestroy()
    {
        Rising.Remove(missile);
        if (missile == null) return;
        missile.motors[0].delayTimer = 0f;
        missile.underwater = false;
        if (missile.LocalSim && missile.rb != null) missile.rb.freezeRotation = false;
    }
}
