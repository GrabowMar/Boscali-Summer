using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

// The stern bay of a Caret: her three Commas on their slips, the hoist over them, and on the host their going and coming. A drone aboard is
// only a picture; it becomes a unit when it is let go on the water, and is taken out of the game when the hoist has hold of it. How many are
// aboard is the ammunition of a station of its own, which the game sends to the other machines, and refills like any other.
[DefaultExecutionOrder(10)] // after CaretRig has moved the ship's own joints
internal sealed class CommaBay : MonoBehaviour
{
    private const string Station = "commaStation";
    private const float CallRange = 1800f, Glide = 4f, Memory = 120f;

    private readonly CommaHoist hoist = new CommaHoist();
    private readonly List<CommaRig> mine = new List<CommaRig>(); // on the host: those she has sent out
    private readonly Transform[] boats = new Transform[CommaHoist.Slips], pictures = new Transform[CommaHoist.Slips];
    private readonly Vector3[] slips = new Vector3[CommaHoist.Slips];
    private Ship ship;
    private CaretWorks works;
    private Turret lookout, drums;
    private CommaHangar hangar;
    private FathomLauncher torpedoes;
    private Transform crane, carriage, beam, trolley, head, latchF, latchA, wires, berth;
    private Vector3 carriageRest, beamRest, trolleyRest, headRest, takenFrom;
    private Quaternion takenTurn;
    private CommaRig coming;
    private Unit quarry; // the last target of the station: the game forgets one seconds after a glimpse, and a launch takes a minute
    private float quarryUntil, comingUntil, nextLook, wrongSince = float.NegativeInfinity, glide;
    private int wanted;
    private bool driving;

    internal CommaHoist Hoist => hoist;
    internal CommaHangar Hangar => hangar;

    // On the template: a station that counts the drones, their pictures on the slips in place of the ship's own, and the hoist.
    internal static void Fit(GameObject ship)
    {
        Transform root = ship.transform, stern = ClauseNine.Named(root, "caret_boat_1").parent;
        Transform model = ClauseNine.Named(root, "orcaStation");
        GameObject counter = Object.Instantiate(model.gameObject, model.parent);
        counter.name = Station;
        FathomLauncher old = counter.GetComponentInChildren<FathomLauncher>(true);
        CommaHangar slip = old.gameObject.AddComponent<CommaHangar>();
        JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(old), slip);
        Object.DestroyImmediate(old);
        slip.ammo = CommaHoist.Slips;
        slip.launchTransforms = System.Array.Empty<Transform>();
        Turret turret = counter.GetComponent<Turret>();
        turret.weaponStations[0].Weapons = new List<Weapon> { slip };
        turret.criticalParts = new UnitPart[] { stern.GetComponent<ShipPart>() };
        for (int i = 0; i < CommaHoist.Slips; i++)
        {
            Transform boat = ClauseNine.Named(root, "caret_boat_" + (i + 1));
            boat.GetComponent<MeshFilter>().sharedMesh = null; // the ship was drawn before the drone was
            Transform picture = Comma.Picture("comma", boat, ship.layer);
            picture.SetPositionAndRotation(new Vector3(CommaHoist.LaneX * CommaHoist.LaneOf(i), CommaHoist.SlipY, CommaHoist.SlipZ), Quaternion.identity);
        }
        Transform hoist = Comma.Picture("hoist", stern, ship.layer);
        hoist.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        string[] chain = { "carriage", "beam", "trolley", "head" };
        for (int i = 1; i < chain.Length; i++) ClauseNine.Named(hoist, "hoist_" + chain[i]).SetParent(ClauseNine.Named(hoist, "hoist_" + chain[i - 1]), true);
        foreach (string latch in new[] { "latch_f", "latch_a" }) ClauseNine.Named(hoist, "hoist_" + latch).SetParent(ClauseNine.Named(hoist, "hoist_head"), true);
        ClauseNine.Named(hoist, "hoist_wires").SetParent(ClauseNine.Named(hoist, "hoist_trolley"), true);
        ship.AddComponent<CommaBay>();
    }

    // The station finds targets as far off as the drones can go, and tells the other machines of them like any gun.
    internal static void Load(GameObject ship)
    {
        Transform at = ClauseNine.Named(ship.transform, Station);
        var stock = (FathomLauncher)ClauseNine.Named(ship.transform, "orcaStation").GetComponent<Turret>().weaponStations[0].Weapons[0];
        Turret turret = at.GetComponent<Turret>();
        var slip = (CommaHangar)turret.weaponStations[0].Weapons[0];
        if (stock.info == null || slip.missile == stock.missile && slip.info != null && slip.info.weaponName == "Comma Drone Boat") return;
        WeaponInfo info = Object.Instantiate(stock.info);
        info.name = "WI_" + CaretLayout.Key + "_" + Station;
        info.weaponName = info.shortName = "Comma Drone Boat";
        info.targetRequirements.minRange = 3000f;
        info.targetRequirements.maxRange = 30000f;
        slip.missile = stock.missile;
        slip.info = turret.weaponStations[0].WeaponInfo = info;
    }

    private void Start()
    {
        ship = GetComponent<Ship>();
        if (ship == null || ship.rb == null) { enabled = false; return; }
        works = GetComponent<CaretRig>().Works;
        lookout = ClauseNine.Named(transform, Station).GetComponent<Turret>();
        drums = ClauseNine.Named(transform, "orcaStation").GetComponent<Turret>();
        hangar = (CommaHangar)lookout.weaponStations[0].Weapons[0];
        torpedoes = (FathomLauncher)drums.weaponStations[0].Weapons[0];
        lookout.weaponStations[0].TypeLookup = drums.weaponStations[0].TypeLookup;
        for (int i = 0; i < boats.Length; i++)
        {
            boats[i] = ClauseNine.Named(transform, "caret_boat_" + (i + 1));
            pictures[i] = ClauseNine.Named(boats[i], "comma_picture");
            slips[i] = boats[i].localPosition;
        }
        crane = ClauseNine.Named(transform, "hoist_picture");
        Transform Joint(string name) => ClauseNine.Named(crane, "hoist_" + name);
        (carriage, beam, trolley, head, latchF, latchA, wires) = (Joint("carriage"), Joint("beam"), Joint("trolley"), Joint("head"), Joint("latch_f"), Joint("latch_a"), Joint("wires"));
        (carriageRest, beamRest, trolleyRest, headRest) = (carriage.localPosition, beam.localPosition, trolley.localPosition, head.localPosition);
        driving = ship.LocalSim && GameManager.gameState != GameState.Editor && GameManager.gameState != GameState.Encyclopedia;
        berth = new GameObject("berth").transform;
        berth.SetParent(transform, false);
        hoist.Stock(hangar.ammo);
        Pose();
    }

    private void Update()
    {
        if (Time.deltaTime <= 0f || ship.disabled) return;
        if (boats[0] == null) { works.Hoist = works.Rush = false; works.Boats = 0; return; } // the stern is shot off, and all that hung on it
        if (Time.time >= nextLook)
        {
            nextLook = Time.time + 0.5f;
            Look();
        }
        hoist.GateUp = works[Drive.Gate] >= 1f;
        hoist.Still = works[Drive.Ramps] <= 0f && works[Drive.Kneel] <= 0f && ship.speed < 2f;
        bool slipsAtWork = works.Rush || works[Drive.Ramps] > 0f || works[Drive.Kneel] > 0f;
        works.Rush = !hoist.Busy && hoist.Held > 0 && torpedoes.ammo > 0 && (slipsAtWork ? wanted > 0 : CommaOrders.ByRamp(wanted, hoist.Held));
        hoist.Send = !works.Rush && !slipsAtWork && wanted > 0 && torpedoes.ammo > 0;
        hoist.Fetch = !works.Rush && !slipsAtWork && coming != null && Time.time < comingUntil;
        hoist.Step(Time.deltaTime);
        works.Hoist = hoist.Busy;
        works.Boats = hoist.Held;
        for (int i = 0; i < boats.Length; i++) works.Aboard[i] = hoist.Aboard[i];
        if (driving) Host();
        else Follow();
    }

    private void LateUpdate()
    {
        if (works != null && boats[0] != null) Pose();
    }

    // What the hoist and the slips are wanted for. The same on every machine: from the station's target and the drones in sight.
    private void Look()
    {
        Unit target = lookout.GetTarget();
        int atSea = 0;
        CommaRig nearest = null;
        float best = CallRange * CallRange;
        foreach (Unit unit in UnitRegistry.allUnits)
        {
            if (!(unit is Ship other) || other.disabled || other.definition.jsonKey != CommaLayout.Key || !other.TryGetComponent(out CommaRig rig) || rig.Home != ship || rig.Launcher == null) continue;
            atSea += rig.Launcher.ammo;
            float far = (other.transform.position - transform.position).sqrMagnitude;
            if (far >= best || (driving ? rig.Errand != CommaHelm.Errand.Home || rig.Ordered : !Inbound(other))) continue;
            best = far;
            nearest = rig;
        }
        if (target != null)
        {
            quarry = target;
            quarryUntil = Time.time + Memory;
        }
        if (quarry != null && !quarry.disabled && Time.time < quarryUntil)
        {
            bool far = (quarry.transform.position - transform.position).sqrMagnitude > CommaOrders.Near * CommaOrders.Near;
            wanted = far || torpedoes.ammo <= 2 * hoist.Held ? CommaOrders.Wanted(torpedoes.info.CalcAttacksNeeded(quarry), atSea) : 0;
        }
        else wanted = 0;
        if (coming == null || coming.Home != ship) coming = nearest;
        if (nearest != null) comingUntil = Time.time + (driving ? 2f : 90f);
        else if (driving) coming = null;
    }

    private bool Inbound(Ship other)
    {
        Vector3 to = transform.position - other.transform.position;
        return other.speed > 1f && Vector3.Dot(to.normalized, other.transform.forward) > 0.8f && Vector3.Dot(to, transform.forward) > 0f;
    }

    private void Host()
    {
        mine.RemoveAll(rig => rig == null || rig.GetComponent<Ship>().disabled);
        // One that has gone down the ramp or been let go by the hoist sails from now on by itself.
        for (int i = 0; i < boats.Length; i++)
            if (hoist.Aboard[i] && works[Drive.Boat1 + i] >= 1f && Send(i, pictures[i].position))
            {
                hoist.Aboard[i] = works.Aboard[i] = false;
                works.Set(Drive.Boat1 + i, 0f);
            }
        // CaretRig has just put the picture back on its slip.
        if (hoist.Released) Send(hoist.Slip, pictures[hoist.Slip].position + transform.TransformVector(0f, 0f, hoist.CarriedZ));

        if (coming != null)
        {
            berth.localPosition = new Vector3(CommaHoist.LaneX * CommaHoist.LaneOf(hoist.Slip), 0f, CommaHoist.SlipZ - CommaHoist.BeamOut - CommaHoist.TrolleyOut);
            coming.Berth = hoist.Ready ? berth : null;
            if (hoist.Ready && coming.Docked) Fetch(coming);
        }
        // A rearming fills every slip: those whose drone is still out stay empty.
        int room = CommaHoist.Slips - mine.Count;
        if (!hoist.Busy && !works.Rush && works[Drive.Ramps] <= 0f)
        {
            if (hangar.ammo > room) Count(room);
            else if (hangar.ammo != hoist.Held) hoist.Stock(hangar.ammo);
        }
    }

    private bool Send(int slip, Vector3 at)
    {
        if (!Encyclopedia.Lookup.TryGetValue(CommaLayout.Key, out UnitDefinition type)) return false;
        at.y = Datum.LocalSeaY + type.spawnOffset.y;
        Ship drone = NetworkSceneSingleton<Spawner>.i.SpawnShip(type.unitPrefab, at.ToGlobalPosition(), Quaternion.Euler(0f, transform.eulerAngles.y, 0f), ship.NetworkHQ, null, ship.skill, false);
        Physics.SyncTransforms(); // SpawnShip moves only the transform
        drone.rb.linearVelocity = Vector3.ProjectOnPlane(ship.rb.linearVelocity, Vector3.up);
        CommaRig rig = drone.GetComponent<CommaRig>();
        rig.Slip = slip;
        rig.Mother = ship;
        mine.Add(rig);
        int taken = Mathf.Min(CommaLayout.Tubes, torpedoes.ammo);
        rig.Load(taken);
        torpedoes.ammo -= taken;
        Tell(torpedoes);
        Count(hangar.ammo - 1);
        return true;
    }

    private void Fetch(CommaRig rig)
    {
        Remember(rig.transform);
        torpedoes.ammo = Mathf.Min(torpedoes.ammo + rig.Launcher.ammo, torpedoes.GetFullAmmo());
        Tell(torpedoes);
        mine.Remove(rig);
        coming = null;
        ship.ServerObjectManager.Destroy(rig.gameObject, true);
        hoist.Take();
        Count(hangar.ammo + 1);
    }

    private void Count(int aboard)
    {
        hangar.ammo = Mathf.Clamp(aboard, 0, CommaHoist.Slips);
        Tell(hangar);
    }

    private void Tell(Weapon weapon)
    {
        if (weapon.weaponStation == null) return;
        weapon.weaponStation.AccountAmmo();
        weapon.weaponStation.Updated();
        ship.SendRpcSyncAmmoCount(weapon.weaponStation.Number);
    }

    // On the other machines the count that the host sends says when a drone has left or come.
    private void Follow()
    {
        if (coming != null && hoist.Ready) Remember(coming.transform);
        if (hangar.ammo == hoist.Held) { wrongSince = Time.time; return; }
        if (hangar.ammo == hoist.Held + 1 && hoist.Ready) { hoist.Take(); return; }
        if (hangar.ammo < hoist.Held)
            for (int i = 0; i < boats.Length; i++)
                if (hoist.Aboard[i] && works[Drive.Boat1 + i] >= 1f)
                {
                    hoist.Aboard[i] = works.Aboard[i] = false;
                    works.Set(Drive.Boat1 + i, 0f);
                    return;
                }
        if (Time.time - wrongSince > 6f) hoist.Stock(hangar.ammo);
    }

    // The unit is gone from one moment to the next; its picture takes over where it was and drifts the last bit under the head.
    private void Remember(Transform drone)
    {
        takenFrom = boats[0].parent.InverseTransformPoint(drone.position);
        takenTurn = Quaternion.Inverse(boats[0].parent.rotation) * drone.rotation;
        glide = Time.time;
    }

    private void Pose()
    {
        bool open = works[Drive.Gate] > 0f || works[Drive.Ramps] > 0f;
        if (crane.gameObject.activeSelf != open) crane.gameObject.SetActive(open);
        float outward = CaretLayout.Ease(hoist[CommaHoist.Drive.Out]), lower = hoist[CommaHoist.Drive.Lower], latch = CommaHoist.LatchDegrees * CaretLayout.Ease(hoist[CommaHoist.Drive.Open]);
        carriage.localPosition = carriageRest + Vector3.right * (CommaHoist.LaneX * hoist[CommaHoist.Drive.Lane]);
        beam.localPosition = beamRest + Vector3.back * (CommaHoist.BeamOut * outward);
        trolley.localPosition = trolleyRest + Vector3.back * (CommaHoist.TrolleyOut * outward);
        head.localPosition = headRest + Vector3.down * (CommaHoist.Drop * lower);
        wires.localScale = new Vector3(1f, CommaHoist.Wire + CommaHoist.Drop * lower, 1f);
        latchF.localRotation = Quaternion.Euler(-latch, 0f, 0f);
        latchA.localRotation = Quaternion.Euler(latch, 0f, 0f);
        for (int i = 0; i < boats.Length; i++)
        {
            bool carried = hoist.Hanging && hoist.Slip == i, there = open && (carried || hoist.Aboard[i]);
            if (pictures[i].gameObject.activeSelf != there) pictures[i].gameObject.SetActive(there);
            if (!carried) continue;
            boats[i].SetLocalPositionAndRotation(slips[i] + new Vector3(0f, hoist.CarriedY, hoist.CarriedZ), Quaternion.identity);
            float t = (Time.time - glide) / Glide;
            if (t >= 1f || hoist[CommaHoist.Drive.Out] < 1f) continue;
            // The picture's own place in the bay's axes, under the head at the surface; the head comes down to it meanwhile.
            Transform stern = boats[i].parent;
            Vector3 under = stern.InverseTransformPoint(pictures[i].position) + Vector3.down * (CommaHoist.Drop * (1f - lower));
            t = CaretLayout.Ease(t);
            Vector3 middle = Vector3.Lerp(takenFrom, under, t), offset = boats[i].InverseTransformPoint(pictures[i].position);
            Quaternion turned = Quaternion.Slerp(takenTurn, Quaternion.identity, t);
            boats[i].SetLocalPositionAndRotation(middle - turned * offset, turned);
        }
    }
}

// The drones as a station of the ship: it has a target and a count like a gun, but never fires; CommaBay does what it calls for.
internal sealed class CommaHangar : MissileLauncher
{
    public override void Fire(Unit owner, Unit target, Vector3 inheritedVelocity, WeaponStation station, GlobalPosition aimpoint) { }
}
