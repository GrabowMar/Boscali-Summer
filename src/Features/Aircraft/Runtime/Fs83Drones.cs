using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>The drones of one FS-83. Joined, they are stores on its docks and one aircraft with it: they push with its throttle, on its fuel, and
/// fire with it. Let go, all in the same instant, each is an aircraft of its own, which the host flies clear of the fighter, leaves to fight, and on the pilot's word flies home to a wing tip. Everybody's game keeps the docks as
/// the host says, and draws a drone near the fighter where it stands against the fighter, not where the network last saw it.</summary>
[DefaultExecutionOrder(5000)]
internal sealed class Fs83Drones : MonoBehaviour
{
    internal const int Docks = 4, Tips = 2; // docks: top left, top right, left tip, right tip
    private const float NearM = 150f, FarM = 350f, HoldSeconds = .5f, Patience = 5f, HideAfter = .5f;

    internal static readonly List<Fs83Drones> Active = new();
    private static readonly HashSet<Aircraft> guided = new();

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private ControlsFilter filter;
    [SerializeField] private Fs83Systems systems;
    [SerializeField] private Vector3[] dockAt;
    [SerializeField] private Quaternion[] dockTurn;

    internal sealed class Drone
    {
        internal uint Id;
        internal int Dock; // the one it left, or is bound for
        internal DroneStage Stage;
        internal DroneStage? Passed; // the last stage at which it was told not to touch the fighter
        internal Aircraft Craft;
        internal Fs83dSystems Systems;

        // As the host flies it.
        internal Pilot Pilot;
        internal PilotBaseState Before;
        internal MegaplaneCapture.DatalinkPilot Datalink;
        internal Vector3 Command, Flown, LastDrive, Disturbance;
        internal bool Driven, Fresh; // fresh: it has not been let go since it left the dock
        internal float Since, StageSince;

        // As others draw it: place against the fighter, as sent and as shown now.
        internal Vector3 To, Shown;
        internal Quaternion ToTurn, ShownTurn;
        internal float FedAt;
        internal bool Fed, Cut; // cut: seen to part from the fighter
    }

    private readonly List<Drone> away = new(Docks);
    private readonly bool[] aboard = new bool[Docks];
    private readonly float[] hideAt = new float[Docks];
    private bool parting;
    private float held, refusedSince, nextLook, splitAt, fuelOwed, heardAt = -10f;
    private Fs83BareRail bare;
    private Vector3 lastVelocity, acceleration;
    private int step;

    internal Aircraft Owner => aircraft;

    /// <summary>Whether the host is flying this drone to or from its fighter.</summary>
    internal static bool Guides(Aircraft craft) => guided.Contains(craft);

    // ---- for the fighter's displays and moving parts ----

    internal bool BackFitted
    {
        get
        {
            List<Loadout.Mount> loaded = aircraft.loadout?.mounts;
            return loaded != null && loaded.Count > Fs83Domain.BackSet && loaded[Fs83Domain.BackSet].MountType != MountType.Empty;
        }
    }

    /// <summary>Whether a drone comes in for the last metres.</summary>
    internal bool Docking => Count(DroneStage.Beside) + Count(DroneStage.Closing) > 0;

    /// <summary>The light of a dock on the panel: on while its drone is aboard, blinking while one closes in on it.</summary>
    internal bool Lit(int dock)
    {
        if (aboard[dock]) return true;
        foreach (Drone d in away)
            if (d.Dock == dock && d.Stage is DroneStage.Beside or DroneStage.Closing) return Time.time % .5f < .25f;
        return false;
    }

    internal bool TipTaken(int side)
    {
        if (aboard[Tips + side]) return true;
        foreach (Drone d in away)
            if (d.Dock == Tips + side && d.Stage >= DroneStage.Beside) return true;
        return false;
    }

    internal (string said, bool busy) Report()
    {
        int joined = Joined(), fighting = Count(DroneStage.Fighting), homing = Homing();
        if (homing > 0) return (HomeRefusal(true) ?? "COMING HOME " + homing, true);
        if (Count(DroneStage.Leaving) > 0) return ("LEAVING", true);
        if (joined + fighting == 0) return ("NONE", false);
        return (fighting == 0 ? joined + " ABOARD" : joined == 0 ? fighting + " AWAY" : joined + " ABOARD, " + fighting + " AWAY", false);
    }

    private int Joined()
    {
        int n = 0;
        foreach (bool one in aboard) if (one) n++;
        return n;
    }

    private int Count(DroneStage stage)
    {
        int n = 0;
        foreach (Drone d in away) if (d.Stage == stage) n++;
        return n;
    }

    private int Homing() => Count(DroneStage.Gate) + Count(DroneStage.Beside) + Count(DroneStage.Closing);

    // ---- set up ----

    internal void Bind(Aircraft owner)
    {
        aircraft = owner;
        filter = owner.GetComponentInChildren<ControlsFilter>(true);
        systems = owner.GetComponent<Fs83Systems>();
        dockAt = new Vector3[Docks];
        dockTurn = new Quaternion[Docks];
        for (int i = 0; i < Docks; i++)
        {
            Transform dock = Point(i).transform;
            dockAt[i] = owner.transform.InverseTransformPoint(dock.position);
            dockTurn[i] = Quaternion.Inverse(owner.transform.rotation) * dock.rotation;
        }
    }

    private HardpointSet Set(int dock) => aircraft.weaponManager.hardpointSets[dock < Tips ? Fs83Domain.BackSet : Fs83Domain.TipSet];
    private Hardpoint Point(int dock) => Set(dock).hardpoints[dock % 2];

    /// <summary>The drone hanging on a dock, or null.</summary>
    internal Fs83Docked Docked(int dock)
    {
        GameObject hung = aboard[dock] ? Point(dock).GetSpawnedPrefab() : null;
        return hung != null ? hung.GetComponent<Fs83Docked>() : null;
    }

    private void Awake()
    {
        aircraft.weaponManager.OnWeaponsLoaded += OnLoaded;
        aircraft.weaponManager.OnStationFiring += Salvo;
    }

    private void OnEnable() => Active.Add(this);

    private void OnDisable()
    {
        Active.Remove(this);
        LetAllGo();
    }

    private void OnDestroy()
    {
        if (aircraft == null || aircraft.weaponManager == null) return;
        aircraft.weaponManager.OnWeaponsLoaded -= OnLoaded;
        aircraft.weaponManager.OnStationFiring -= Salvo;
    }

    // A fresh load of stores: what is on the docks now is all there is. Drones still in the air stay there on their own.
    private void OnLoaded()
    {
        LetAllGo();
        for (int i = 0; i < Docks; i++)
        {
            aboard[i] = Point(i).GetMount().MountType != MountType.Empty;
            hideAt[i] = 0f;
        }
        parting = false;
        SortRails();
        Changed();
    }

    private void Changed()
    {
        filter.flyByWire.SetGLimit(Fs83Domain.GLimitWith(aboard[0] || aboard[1], aboard[2] || aboard[3]));
        if (aircraft.networked && aircraft.IsServer) Fs83Net.Broadcast(aircraft);
    }

    private void Hang(int dock, bool on, int missiles = Fs83dDomain.Rails)
    {
        aboard[dock] = on;
        hideAt[dock] = 0f;
        HardpointSet set = Set(dock);
        Hardpoint point = Point(dock);
        Loadout.Mount store = Loadout.Mount.FromWeaponMountSafe(Fs83dTemplate.Pair);
        if (on == (point.GetMount().MountType == MountType.Empty))
        {
            if (on)
            {
                point.SpawnMount(aircraft, store, set);
                MountedMissile[] rounds = Rounds(dock);
                for (int i = missiles; i < rounds.Length; i++) rounds[i].ForceRemoval();
                foreach (Drone d in away)
                    if (d.Dock == dock && d.Craft != null) PassThrough(d.Craft);
            }
            else
            {
                WeaponStation station = Rails();
                foreach (MountedMissile round in Rounds(dock)) station?.Weapons.Remove(round);
                point.RemoveMount();
            }
            SortRails();
        }
        // By this the game weighs, prices and clears the station.
        // shortcut: it counts both docks while one drone is aboard, so rearming then brings the other back for free; split the set in two if that matters.
        set.mount = on || aboard[dock ^ 1] ? store : Loadout.Mount.Empty;
    }

    // ---- the missiles of the formation ----

    /// <summary>The station that holds the drones' missiles, and any of the same kind in the fighter's bay.</summary>
    private WeaponStation Rails()
    {
        WeaponInfo kind = Fs83dTemplate.Pair != null ? Fs83dTemplate.Pair.info : null;
        return kind == null ? null : aircraft.weaponStations.Find(s => !s.Cargo && s.WeaponInfo == kind);
    }

    private MountedMissile[] Rounds(int dock) => Point(dock).transform.GetComponentsInChildren<MountedMissile>(true);

    private int MissilesOn(int dock)
    {
        int n = 0;
        foreach (MountedMissile round in Rounds(dock)) n += round.GetAmmoLoaded();
        return n;
    }

    /// <summary>The dock a weapon hangs on, or one more than the last for the fighter's own.</summary>
    private int Carrier(Weapon w)
    {
        int dock = 0;
        while (dock < Docks && !w.transform.IsChildOf(Point(dock).transform)) dock++;
        return dock;
    }

    // Everybody's game sorts them alike: a launch goes over the network as "the next one of that station".
    private void SortRails()
    {
        WeaponStation station = Rails();
        if (station == null) return;
        station.Weapons.RemoveAll(w => w == null || w is Fs83BareRail);
        var order = new Dictionary<Weapon, int>();
        var nth = new int[Docks + 1];
        int empty = 0;
        foreach (Weapon w in station.Weapons)
        {
            int carrier = Carrier(w);
            bool full = w.GetAmmoLoaded() > 0;
            order[w] = Fs83Domain.FiringOrder(full, carrier, full ? nth[carrier]++ : empty++);
        }
        station.Weapons.Sort((a, b) => order[a].CompareTo(order[b]));
        if (station.Weapons.Count == 0)
        {
            if (bare == null) bare = gameObject.AddComponent<Fs83BareRail>();
            (bare.info, bare.Rearmable) = (station.WeaponInfo, false);
            station.Weapons.Add(bare);
        }
        station.weaponIndex = empty;
        station.AccountAmmo();
        station.Updated();
    }

    // One pull of the trigger fires from the whole formation. With the drones' own missiles chosen every aircraft that has one lets one go; with
    // others chosen the drones join in on whatever flies within their reach. The game then finds that station just fired and adds nothing.
    private void Salvo()
    {
        WeaponStation chosen = aircraft.weaponManager.currentWeaponStation, rails = Rails();
        if (!aircraft.LocalSim || rails == null || Joined() == 0 || parting || Array.Exists(hideAt, t => t > 0f)) return;
        if (chosen.WeaponInfo.gun || chosen.SalvoInProgress || !chosen.Ready() || !rails.Ready() || rails.SafetyIsOn(aircraft)) return;
        List<Unit> targets = aircraft.weaponManager.GetTargetList().FindAll(t => t != null && !t.disabled && (chosen == rails || InReach(t, rails.WeaponInfo)));
        if (chosen != rails && targets.Count == 0) return;
        var armed = new HashSet<int>();
        foreach (Weapon w in rails.Weapons)
            if (w.GetAmmoLoaded() > 0) armed.Add(Carrier(w));
        int shots = armed.Count;
        GlobalPosition ahead = aircraft.GlobalPosition() + aircraft.transform.forward * 50000f;
        for (int i = 0; i < shots; i++) rails.LaunchMount(aircraft, targets.Count == 0 ? null : targets[i % targets.Count], ahead);
        aircraft.ShakeAircraft(.12f * shots, .15f * shots);
        Say("FORMATION SALVO " + shots);
    }

    private bool InReach(Unit target, WeaponInfo missile) =>
        target is Aircraft && aircraft.NetworkHQ != null && aircraft.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition at)
        && FastMath.InRange(at, aircraft.GlobalPosition(), missile.targetRequirements.maxRange);

    private void Say(string text)
    {
        AircraftActionsReport report = SceneSingleton<AircraftActionsReport>.i;
        if (report != null && GameManager.IsLocalAircraft(aircraft)) report.ReportText(text, 3f);
    }

    // ---- the pilot's word ----

    private void Update()
    {
        if (!GameManager.IsLocalAircraft(aircraft)) return;
        KeyCode key = Fs83Settings.Current != null ? Fs83Settings.Current.DroneKey.Value : KeyCode.None;
        if (key == KeyCode.None || !Input.GetKey(key) || !AoaLimiterController.CanReadPilotInput(aircraft))
        {
            held = 0f;
            return;
        }
        float before = held;
        held += Time.deltaTime;
        if (before < HoldSeconds && held >= HoldSeconds) Ask();
    }

    /// <summary>What the pilot's key does: lets the drones go, calls them home, or waves them off.</summary>
    internal string Ask()
    {
        DroneOrder order = Order();
        string said = Refusal(order);
        if (said == null)
        {
            said = order == DroneOrder.Launch ? "BREAKING OFF" : order == DroneOrder.Recall ? "COMING HOME, FLY STEADY" : "WAVED OFF";
            Fs83Net.SendIntent(aircraft);
        }
        Say("DRONES " + said);
        return said;
    }

    private DroneOrder Order() => Fs83Domain.Order(Joined(), Homing(), Count(DroneStage.Fighting));

    private string Refusal(DroneOrder order) => order switch
    {
        DroneOrder.Launch => Fs83Domain.LaunchRefusal(aircraft.speed, aircraft.radarAlt, Load, aircraft.gearDeployed),
        DroneOrder.Recall => HomeRefusal(),
        DroneOrder.WaveOff => null,
        _ => "NONE LEFT",
    };

    // What the wing bears, in g: the game's own gForce leaves gravity out, and only the machine that flies the aircraft knows it.
    private float Load => aircraft.LocalSim ? Vector3.Dot(aircraft.accel + Vector3.up, aircraft.transform.up) : 1f;

    private string HomeRefusal(bool coming = false) => Fs83Domain.RejoinRefusal(aircraft.speed, aircraft.transform.GlobalPosition().y, aircraft.gearDeployed, coming);

    /// <summary>The host does what the pilot asked, if it still can.</summary>
    internal void Obey()
    {
        DroneOrder order = Order();
        if (Refusal(order) != null) return;
        if (order == DroneOrder.Launch) parting = true;
        else if (order == DroneOrder.Recall) CallHome();
        else WaveOff();
    }

    private void CallHome()
    {
        var near = new List<Drone>(Docks);
        foreach (Drone d in away)
            if (d.Stage == DroneStage.Fighting && MegaplaneCapture.CanGuide(d.Craft) && Off(d).sqrMagnitude < Fs83Domain.RejoinReachM * Fs83Domain.RejoinReachM) near.Add(d);
        near.Sort((a, b) => Off(a).sqrMagnitude.CompareTo(Off(b).sqrMagnitude));
        var bound = new List<Drone>(Tips);
        foreach (Drone d in near)
            if (bound.Count < Free()) bound.Add(d);
        // The one further to port goes to the port tip.
        bound.Sort((a, b) => aircraft.transform.InverseTransformDirection(Off(a)).x.CompareTo(aircraft.transform.InverseTransformDirection(Off(b)).x));
        for (int i = 0; i < bound.Count; i++)
        {
            Drone d = bound[i];
            int side = bound.Count == 2 ? i : !Open(0) ? 1 : !Open(1) ? 0 : aircraft.transform.InverseTransformDirection(Off(d)).x < 0f ? 0 : 1;
            WingRosterState.ReleaseFighter?.Invoke(d.Craft);
            d.Dock = Tips + side;
            d.Since = Time.time;
            d.Command = Vector3.zero;
            d.Driven = false;
            guided.Add(d.Craft);
            Turn(d, DroneStage.Gate);
        }
        refusedSince = 0f;

        int Free() => (Open(0) ? 1 : 0) + (Open(1) ? 1 : 0);
        bool Open(int side) => !aboard[Tips + side] && !Point(Tips + side).part.IsDetached();
    }

    private Vector3 Off(Drone d) => d.Craft.transform.position - aircraft.transform.position;

    private void WaveOff()
    {
        for (int i = away.Count - 1; i >= 0; i--)
            if (away[i].Stage > DroneStage.Fighting) Turn(away[i], DroneStage.Leaving);
    }

    private void Turn(Drone d, DroneStage stage)
    {
        d.Stage = stage;
        d.StageSince = Time.time;
        Fs83Net.Broadcast(aircraft);
    }

    // ---- the host flies them ----

    private void FixedUpdate()
    {
        Push();
        if (!aircraft.networked || !aircraft.IsServer || aircraft.rb == null) return;
        if (aircraft.disabled)
        {
            LetAllGo();
            return;
        }
        Vector3 v = aircraft.rb.linearVelocity;
        if (lastVelocity != Vector3.zero) acceleration = Vector3.Lerp(acceleration, (v - lastVelocity) / Time.fixedDeltaTime, .5f);
        lastVelocity = v;

        // One that nobody flies lets its drones go as soon as it has somebody to fight.
        if (aircraft.Player == null && Time.time > nextLook)
        {
            nextLook = Time.time + 2f;
            if (Joined() > 0 && Order() == DroneOrder.Launch && aircraft.weaponManager.GetTargetList().Count > 0) Obey();
        }
        if (parting) Part();
        for (int i = away.Count - 1; i >= 0; i--)
        {
            Drone d = away[i];
            if (d.Craft != null && !d.Craft.disabled)
            {
                if (d.Stage != DroneStage.Fighting) Fly(d);
                continue;
            }
            guided.Remove(d.Craft);
            away.RemoveAt(i);
            Fs83Net.Broadcast(aircraft);
        }
        if (Homing() == 0) refusedSince = 0f;
        else if (HomeRefusal(true) == null) refusedSince = Time.time;
        else if (Time.time - refusedSince > Patience) WaveOff();

        if (away.Count == 0 || ++step % 3 != 0) return;
        Quaternion level = Quaternion.Inverse(aircraft.rb.rotation);
        foreach (Drone d in away)
        {
            Vector3 at = level * (d.Craft.rb.position - aircraft.rb.position);
            if (at.sqrMagnitude < FarM * FarM) Fs83Net.BroadcastPose(aircraft, d.Id, at, level * d.Craft.rb.rotation);
        }
    }

    // The drones aboard pull with the fighter, on its fuel, and one alone carries itself; the fighter's wing then gives that much less.
    // Whoever simulates the aircraft pushes, as with its own engines.
    private void Push()
    {
        if (!aircraft.LocalSim || aircraft.rb == null || Joined() == 0) return;
        (_, _, float thrust, float fuel) = systems.Running();
        for (int i = 0; i < Docks; i++)
        {
            Hardpoint point = Point(i);
            if (!aboard[i] || point.part.IsDetached() || point.part.rb == null) continue;
            float push = Fs83Domain.JoinedThrust(thrust, aboard[i ^ 1]);
            point.part.rb.AddForceAtPosition(point.transform.forward * push, point.transform.position);
            Vector3 lift = aircraft.transform.up * Fs83Domain.LoneLift(aircraft.speed, Load, aboard[i ^ 1]);
            point.part.rb.AddForceAtPosition(lift, point.transform.position);
            aircraft.rb.AddForce(-lift);
            if (thrust > 0f) fuelOwed += fuel * push / thrust * Time.fixedDeltaTime;
        }
        if (fuelOwed < 1f) return;
        aircraft.UseFuel(fuelOwed);
        fuelOwed = 0f;
    }

    // The real drones take the places of the pictures one a step, as making four at once would halt the game for a moment. Each holds still in
    // its dock until the last is there, and then all go.
    private void Part()
    {
        WeaponStation rails = Rails();
        if (rails != null && Time.timeSinceLevelLoad - rails.LastFiredTime < .4f) return; // a missile is still on its rail
        for (int i = 0; i < Docks; i++)
        {
            if (!aboard[i]) continue;
            splitAt = Time.time + .1f;
            if (Release(i)) return;
        }
        parting = false;
    }

    private Vector3 PointVelocity(Vector3 at) => aircraft.rb.linearVelocity + Vector3.Cross(aircraft.rb.angularVelocity, at - aircraft.rb.worldCenterOfMass);

    private bool Release(int dock)
    {
        AircraftDefinition type = Fs83dTemplate.Definition;
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (!aboard[dock] || type == null || spawner == null || !spawner.IsServer || Point(dock).part.IsDetached()) return false;
        Rigidbody mother = aircraft.rb;
        Vector3 at = mother.position + mother.rotation * dockAt[dock];
        Aircraft craft = spawner.SpawnAircraft(null, type.unitPrefab, Fs83dTemplate.Armed(MissilesOn(dock)), 1f, MegaplaneBay.SelectFighterLivery(type, aircraft.NetworkHQ),
            at.ToGlobalPosition(), mother.rotation * dockTurn[dock], PointVelocity(at), null, aircraft.NetworkHQ, null, .85f, .85f);
        if (craft == null) return false;
        Hang(dock, false);
        var d = new Drone { Id = craft.persistentID.Id, Dock = dock, Craft = craft, Since = Time.time, Fresh = true };
        away.Add(d);
        guided.Add(craft);
        try
        {
            craft.SetGear(LandingGear.GearState.LockedRetracted);
            if (!craft.Ignition) craft.CmdToggleIgnition();
            // The hit shapes are rougher than the skins: joined they overlap where the skins do not.
            PassThrough(craft);
        }
        catch (Exception ex) { ModLog.WarnOnce("Fs83Drones.Release", ex); }
        Turn(d, DroneStage.Leaving);
        Changed();
        return true;
    }

    private bool TakePilot(Drone d)
    {
        if (!MegaplaneCapture.CanGuide(d.Craft)) return false;
        if (d.Pilot == null) d.Pilot = Array.Find(d.Craft.pilots, p => p != null && !p.dead);
        if (d.Pilot == null || d.Pilot.currentState == null) return false;
        if (d.Datalink == null || d.Pilot.currentState != d.Datalink)
        {
            if (d.Datalink == null) d.Before = d.Pilot.currentState;
            d.Datalink ??= new MegaplaneCapture.DatalinkPilot("Starling datalink");
            d.Pilot.SwitchState(d.Datalink);
        }
        if (!d.Craft.simplePhysics) d.Craft.SetSimplePhysics();
        return true;
    }

    // Speed is set, not pushed for: what the air did to the body since the last step is taken off again. Close by a drone moves in the
    // fighter's own frame, turns and all; far off only along its course.
    private void Fly(Drone d)
    {
        if (!TakePilot(d)) return;
        float dt = Time.fixedDeltaTime, side = d.Dock % 2 == 0 ? -1f : 1f;
        Rigidbody mother = aircraft.rb, body = d.Craft.rb;
        Vector3 off = body.position - mother.position;
        float near = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(NearM, FarM, off.magnitude));
        Quaternion frame = Quaternion.Slerp(Quaternion.LookRotation(mother.linearVelocity, Vector3.up), mother.rotation, near);
        Vector3 at = Quaternion.Inverse(frame) * off, dock = dockAt[d.Dock];

        Vector3 aim = dock;
        float gain = 1.6f, speed = 2.2f, push = 4f; // the last metres
        if (d.Stage == DroneStage.Leaving)
        {
            aim += d.Dock < Tips ? new Vector3(side * 8f, 40f, -10f) : new Vector3(side * 40f, 0f, -8f);
            (gain, speed, push) = (1f, 14f, 14f);
        }
        else if (d.Stage == DroneStage.Gate)
        {
            aim += new Vector3(side * 30f, 4f, -60f);
            (gain, speed, push) = (.5f, Mathf.Clamp((aim - at).magnitude * .04f, 45f, 110f), 15f);
        }
        else if (d.Stage == DroneStage.Beside)
        {
            aim += new Vector3(side * 5f, 0f, -2f);
            (gain, speed, push) = (.9f, 20f, 12f);
        }
        Vector3 error = aim - at;
        float gap = error.magnitude;
        Vector3 wish = Vector3.ClampMagnitude(error * gain, Mathf.Min(speed, Mathf.Sqrt(.8f * push * gap))); // can still stop in the distance left
        // One ahead of the fighter slows down and lets it catch up, but still flies.
        wish.z = Mathf.Clamp(wish.z, Mathf.Min(0f, 80f - aircraft.speed), Mathf.Max(0f, Fs83dDomain.MaxSpeedMs - aircraft.speed));
        // The split: held until all are out, shoved off together, then past the nose in reheat with a roll outward.
        float left = (at - dock).magnitude, since = Time.time - splitAt;
        bool fresh = d.Fresh && d.Stage == DroneStage.Leaving, top = d.Dock < Tips;
        if (fresh)
        {
            if (since < 0f) (wish, push) = (Vector3.zero, 80f);
            else if (left < Fs83Domain.ClearM) (wish, push) = ((top ? new Vector3(side * .2f, 1f, 0f) : new Vector3(side, .1f, 0f)) * Fs83Domain.EjectMs, 80f);
            else (wish, push) = (top ? new Vector3(side * 10f, 20f, 45f) : new Vector3(side * 32f, 6f, 45f), 22f);
            wish.z = Mathf.Min(wish.z, Mathf.Max(0f, Fs83dDomain.MaxSpeedMs - aircraft.speed));
        }
        Vector3 command = Vector3.MoveTowards(d.Command, wish, push * dt);
        d.Command = command;
        Vector3 turning = near * Vector3.Cross(mother.angularVelocity, body.position - mother.worldCenterOfMass);
        Vector3 world = mother.linearVelocity + turning + frame * command + acceleration * dt;
        // One called out of a fight flies any way it likes: it turns in at what it bears, as the game kills whoever is thrown about harder.
        if (!fresh) world = Vector3.RotateTowards(d.Driven ? d.Flown : body.linearVelocity, world, Fs83Domain.TurnInMs2 * dt / Mathf.Max(body.linearVelocity.magnitude, 1f), Fs83Domain.TurnInMs2 * dt);
        d.Flown = world;
        if (d.Driven) d.Disturbance = Vector3.Lerp(d.Disturbance, Vector3.ClampMagnitude(body.linearVelocity - d.LastDrive, 4f), Mathf.Clamp01(dt * 12f));
        d.Driven = true;
        d.LastDrive = body.linearVelocity = world - d.Disturbance;
        body.angularVelocity = Vector3.zero;

        bool lined = d.Stage == DroneStage.Closing || d.Stage == DroneStage.Beside && gap < 25f || d.Stage == DroneStage.Leaving && left < 6f;
        Quaternion docked = mother.rotation * dockTurn[d.Dock];
        Quaternion heading = lined ? docked : Quaternion.LookRotation(world, Vector3.Slerp(Vector3.up, mother.rotation * Vector3.up, near));
        Quaternion spin = lined ? Quaternion.Euler(mother.angularVelocity * (Mathf.Rad2Deg * dt)) : Quaternion.identity;
        if (fresh)
        {
            // Over by the way it leans out of its dock, and once more round.
            float bank = Mathf.DeltaAngle(0f, dockTurn[d.Dock].eulerAngles.z), roll = Mathf.SmoothStep(0f, 1f, (since - .4f) / Fs83Domain.RollSeconds);
            Quaternion open = Quaternion.LookRotation(world, mother.rotation * Vector3.up) * Quaternion.Euler(0f, 0f, bank);
            body.MoveRotation(Quaternion.Slerp(docked, open, roll * 3f) * Quaternion.Euler(0f, 0f, -side * (360f + Mathf.Abs(bank)) * roll));
        }
        else body.MoveRotation(Quaternion.RotateTowards(spin * body.rotation, spin * heading, 45f * dt));

        float angle = Quaternion.Angle(body.rotation, docked);
        if (d.Stage == DroneStage.Leaving) { if (left > 30f && (!fresh || since > Fs83Domain.SplitSeconds)) LetGo(d); }
        else if (Time.time - d.Since > Fs83Domain.RejoinSeconds) Turn(d, DroneStage.Leaving);
        else if (d.Stage == DroneStage.Gate) { if (gap < 15f && command.magnitude < 12f) Turn(d, DroneStage.Beside); }
        else if (d.Stage == DroneStage.Beside) { if (gap < .8f && command.magnitude < 1.5f && angle < 5f) Turn(d, DroneStage.Closing); }
        else if (gap < Fs83Domain.LatchM && angle < Fs83Domain.LatchDeg) Latch(d);
        else if (Time.time - d.StageSince > 30f) Turn(d, DroneStage.Gate);
    }

    // A drone lies against the fighter in its dock, and the copy that takes its place appears inside it. The engine forgets a pair whenever
    // one of the two was off, as in every change of physics mode, so everybody's game says it again at each stage and for each new copy.
    private void PassThrough(Aircraft craft)
    {
        List<Collider> hers = AircraftParts.Find<Collider>(aircraft);
        foreach (Collider mine in AircraftParts.Find<Collider>(craft))
            foreach (Collider one in hers) Physics.IgnoreCollision(mine, one, true);
    }

    // shortcut: a drone that comes home hurt is whole again, and full of fuel, when it next leaves; carry its damage over if that is ever unfair.
    private void Latch(Drone d)
    {
        int left = 0;
        foreach (WeaponStation station in d.Craft.weaponStations) left += station.Ammo;
        guided.Remove(d.Craft);
        Hang(d.Dock, true, left);
        away.Remove(d);
        Changed();
        NetworkSceneSingleton<Spawner>.i.ServerObjectManager.Destroy(d.Craft.gameObject);
    }

    // Back to its own pilot, with the fighter's targets; the host's own drones join the wing.
    private void LetGo(Drone d)
    {
        d.Stage = DroneStage.Fighting;
        d.Fresh = false;
        guided.Remove(d.Craft);
        MegaplaneCapture.DatalinkPilot flown = d.Datalink;
        d.Datalink = null;
        if (!MegaplaneCapture.CanGuide(d.Craft)) return;
        if (d.Pilot != null && !d.Pilot.dead && flown != null && d.Pilot.currentState == flown) d.Pilot.SwitchState(d.Before);
        if (aircraft == null || aircraft.disabled) return;
        MegaplaneBay.AssignHostileTargets(d.Craft, aircraft.weaponManager.GetTargetList(), aircraft.NetworkHQ);
        if (GameManager.IsLocalAircraft(aircraft)) WingRosterState.AutoAdoptFighter?.Invoke(d.Craft);
        Fs83Net.Broadcast(aircraft);
    }

    private void LetAllGo()
    {
        foreach (Drone d in away)
            if (d.Stage != DroneStage.Fighting) LetGo(d);
        away.Clear();
    }

    // ---- everybody else sees them ----

    internal Fs83State State()
    {
        var state = new Fs83State { Protocol = Fs83Net.ProtocolVersion, Aircraft = aircraft.persistentID.Id, Drones = new Fs83State.Drone[away.Count] };
        for (int i = 0; i < Docks; i++)
            if (aboard[i]) (state.Aboard, state.Missiles) = ((byte)(state.Aboard | 1 << i), (byte)(state.Missiles | MissilesOn(i) << 2 * i));
        for (int i = 0; i < away.Count; i++)
            state.Drones[i] = new Fs83State.Drone { Id = away[i].Id, Dock = (byte)away[i].Dock, Stage = (byte)away[i].Stage };
        return state;
    }

    internal void Apply(Fs83State state)
    {
        for (int i = 0; i < Docks; i++)
        {
            bool on = (state.Aboard >> i & 1) != 0;
            if (on) Hang(i, true, state.Missiles >> 2 * i & 3);
            else if (aboard[i] && hideAt[i] <= 0f) hideAt[i] = Time.time + HideAfter; // stays until the real one arrives
        }
        away.RemoveAll(d => !Array.Exists(state.Drones, s => s.Id == d.Id));
        foreach (Fs83State.Drone s in state.Drones)
        {
            Drone d = away.Find(known => known.Id == s.Id);
            if (d == null) away.Add(d = new Drone { Id = s.Id });
            d.Dock = s.Dock;
            d.Stage = (DroneStage)s.Stage;
        }
        Changed();
    }

    internal void Feed(uint id, Vector3 at, Quaternion turn)
    {
        Drone d = away.Find(known => known.Id == id);
        if (d == null) return;
        d.To = at;
        d.ToTurn = turn;
        d.FedAt = Time.time;
        if (d.Fed) return;
        d.Shown = at;
        d.ShownTurn = turn;
        d.Fed = true;
    }

    // After the game has placed everything for this frame.
    private void LateUpdate()
    {
        (float heat, float reheat, _, _) = systems.Running();
        CameraStateManager cam = GameManager.IsHeadless ? null : SceneSingleton<CameraStateManager>.i;
        bool inside = cam != null && cam.followingUnit == aircraft && cam.currentState == cam.cockpitState;
        for (int i = 0; i < Docks; i++)
        {
            Fs83Docked hung = Docked(i);
            if (hung == null) continue;
            (float warm, float lit) = aboard[i ^ 1] ? (heat, reheat) : (Mathf.Min(heat, .2f), 0f); // alone it only idles
            hung.Move(aircraft.gearDeployed, i < Tips, aircraft.GetInputs(), warm, lit);
            if (cam != null) hung.Hear(.93f + i * .045f, warm, lit, inside);
        }
        foreach (Drone d in away)
        {
            if (d.Craft == null && UnitRegistry.TryGetUnit(new PersistentID { Id = d.Id }, out Unit unit)) d.Craft = unit as Aircraft;
            if (d.Craft == null) continue;
            if (d.Passed != d.Stage) PassThrough(d.Craft);
            d.Passed = d.Stage;
            if (d.Systems == null && d.Craft.TryGetComponent(out d.Systems) && d.Stage == DroneStage.Leaving) d.Systems.BreakOff(d.Dock < Tips);
            if (d.Systems != null) d.Systems.Boost = d.Stage == DroneStage.Leaving;
            // The host says no more of one that has flown off: its last word would drag that one along behind the fighter.
            if (d.Fed && Time.time - d.FedAt > .5f && d.Shown.sqrMagnitude > NearM * NearM) d.Fed = false;
            if (!aircraft.IsServer && d.Fed) Place(d);
            if (!d.Cut && d.Stage == DroneStage.Leaving) SeeOff(d);
        }
        for (int i = 0; i < Docks; i++)
        {
            if (hideAt[i] <= 0f) continue;
            if (Time.time < hideAt[i] && !away.Exists(d => d.Dock == i && d.Craft != null && d.Fed)) continue;
            Hang(i, false);
            Changed();
        }
    }

    // The bolts of a dock blow as its drone parts, in everybody's own picture of it; the bang is one for all.
    private void SeeOff(Drone d)
    {
        Vector3 dock = aircraft.transform.TransformPoint(dockAt[d.Dock]);
        if ((d.Craft.transform.position - dock).sqrMagnitude < .04f) return;
        d.Cut = true;
        if (GameManager.IsHeadless) return;
        GameObject pop = ParticleFx.Spawn("fx-hit-sparks", dock, aircraft.transform.rotation, 1.4f, aircraft.transform);
        if (pop != null)
            foreach (ParticleSystem gas in pop.GetComponentsInChildren<ParticleSystem>())
                if (gas.name == "SmokePuff") Vent(gas);
        if (Time.time - heardAt < 1f) return;
        heardAt = Time.time;
        aircraft.ShakeAircraft(.7f, .6f);
        AudioClip bang = SfxClips.Get("sa74-stage-sep");
        if (bang == null || SoundManager.i == null) return;
        AudioSource audio = gameObject.AddComponent<AudioSource>();
        AudioKit.Route(audio, AudioMixerKind.Effects);
        audio.clip = bang;
        audio.spatialBlend = 1f;
        audio.dopplerLevel = 0f;
        audio.minDistance = 12f;
        audio.maxDistance = 2500f;
        audio.Play();
        Destroy(audio, bang.length + .1f);
    }

    // The pistons' gas is white and the wind takes it off at once; the stock puff is the smoke of a hit.
    private static void Vent(ParticleSystem gas)
    {
        ParticleSystem.MainModule main = gas.main;
        main.startColor = new Color(1f, 1f, 1f, .7f);
        main.startLifetime = .35f;
        ParticleSystem.VelocityOverLifetimeModule wind = gas.velocityOverLifetime;
        wind.enabled = true;
        (wind.x, wind.y, wind.z) = (0f, 0f, -45f);
        ParticleSystem.ColorOverLifetimeModule fade = gas.colorOverLifetime;
        var clear = new Gradient();
        clear.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) }, new[] { new GradientAlphaKey(.9f, 0f), new GradientAlphaKey(0f, 1f) });
        fade.color = clear;
    }

    // Near the fighter by its place against the fighter, far off by the game's own world position, blended between.
    private void Place(Drone d)
    {
        float ease = 1f - Mathf.Exp(-20f * Time.deltaTime);
        d.Shown = Vector3.Lerp(d.Shown, d.To, ease);
        d.ShownTurn = Quaternion.Slerp(d.ShownTurn, d.ToTurn, ease);
        float near = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(NearM, FarM, d.Shown.magnitude));
        Transform it = d.Craft.transform, her = aircraft.transform;
        it.SetPositionAndRotation(Vector3.Lerp(it.position, her.TransformPoint(d.Shown), near), Quaternion.Slerp(it.rotation, her.rotation * d.ShownTurn, near));
    }
}
