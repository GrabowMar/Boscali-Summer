using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

// AT-86 Bulwark armoured train on the MBT (Type-12). Its front bogie stands where the tank stood; GroundTrain lines the five cars
// up behind that, on a track they lay themselves. Weapons of stock units:
//   car 1: a 57 mm gun turret (the AFV8's in our calibre) with 4 of the light truck's anti-aircraft missiles
//   car 2: the destroyer's railgun, all round
//   car 3, the locomotive: the frigate's 60 km radar on a mast that rises, the destroyer's lookout, the small carrier's laser
//   car 4: under two doors 16 launch cells against aircraft (frigate) and 8 against the ground (corvette)
//   car 5: a 30 mm CIWS (destroyer) with 8 more of the light truck's missiles
// Every car, every turret and the mast take hits by themselves; a car shot to pieces has no weapons left, and without its mast the
// train has no radar. It is lost with the first car, which is where the unit stands and what missiles and guns aim at, or with
// the locomotive.
// Art contract: nomodkit mods/boscalisummer/vehicles/at86/art/SPEC.md. Without our model it stays the tank it is made from.
internal sealed class GroundAt86 : GroundTemplate
{
    private const string TrackArt = "BoscaliSummer.Ground.At86Track", MissileKey = "LightTruck1_AA";
    private const int Locomotive = 2;
    private const float CarTougher = 3f, NeverTorn = -1e9f;
    private const float TreadM = 0.54f, RadarDegPerS = 180f;
    private const float LookoutRangeM = 9000f, SightRangeM = 5000f;
    private const float BoxHighestDeg = 40f, OverHouseDeg = 18f;
    private const float SiloEyeM = 5.1f; // a player at the cells looks from here, above the open doors

    private static readonly float[] CarKg = { 82000f, 132000f, 144000f, 120000f, 80000f };

    private Transform[] cars;

    internal GroundAt86() : base(GroundSpecs.At86) { }

    protected override void Configure(GroundBuild build) => build.Definition.CanSlingLoad = false;

    protected override void BindArt(GroundBuild build)
    {
        build.Definition.roleIdentity = new RoleIdentity { antiSurface = 0.9f, antiAir = 0.8f, antiMissile = 0.6f };
        cars = LineUp(build);
        var hull = new GroundPartArmor(build.Prefab.GetComponent<UnitPart>(), CarTougher);
        GroundPartArmor turret = GroundGrafts.StripTank(build);
        var parts = new UnitPart[cars.Length];
        for (int i = 0; i < cars.Length; i++) parts[i] = AddCar(build, i, hull);

        Transform engine = cars[Locomotive];
        TargetDetector lookout = GroundGrafts.AddLookout(build, engine, Vector3.zero, parts[Locomotive], LookoutRangeM);
        GroundBinding.MoveScanner(lookout, build.Node("sensor"));
        UnitPart mast = AddMast(build, turret);
        Radar radar = GroundGrafts.AddRadar(build, engine, Vector3.zero, mast != null ? mast : parts[Locomotive]);
        GroundGrafts.BindRadar(radar, build.Node("radar_spin"), RadarDegPerS);
        var eyes = new List<TargetDetector>(2);
        if (lookout != null) eyes.Add(lookout); // first: a player at the sight of a turret looks from there
        if (radar != null) eyes.Add(radar);

        AddFrontTurret(build, parts[0], turret, radar);
        AddRailgun(build, parts[1], turret);
        AddLaser(build, parts[Locomotive], turret, eyes);
        AddCells(build, parts[3]);
        AddCiws(build, parts[4], turret, eyes);

        GroundBinding.HideDonor(build);
        GroundBinding.RemoveLods(build.Prefab);
        BindGear(build);
        GroundBinding.ReplaceColliders(build); // last: every box goes to the part it is under
    }

    protected override void AddBehaviour(GroundBuild build)
    {
        if (cars != null) GroundTrain.Attach(build, cars, TrackArt);
        GroundGrafts.RefreshGlobalParticles(build.Prefab);
        cars = null;
    }

    protected override void OnReset() => cars = null;

    // ---- cars ----

    // The front bogie at the unit's root, at the height of our rails, and the cars right under the root: they do not follow it.
    private static Transform[] LineUp(GroundBuild build)
    {
        Transform art = build.Art.transform, root = build.Prefab.transform;
        var found = new Transform[TrainCar.All.Length];
        for (int i = 0; i < found.Length; i++)
        {
            found[i] = build.Node("car" + (i + 1));
            if (found[i] == null) throw new System.InvalidOperationException("the train's model lacks car" + (i + 1));
        }
        float front = found[0].localPosition.z + 0.5f * (TrainCar.All[0].Rear - TrainCar.All[0].Front);
        art.localPosition = new Vector3(0f, GroundTrain.RailM - build.Spec.RideHeightM, -front);
        foreach (Transform car in found) car.SetParent(root, true);
        return found;
    }

    private UnitPart AddCar(GroundBuild build, int index, in GroundPartArmor armor)
    {
        GameObject car = cars[index].gameObject;
        if (index > 0) car.AddComponent<Rigidbody>().isKinematic = true; // the first is part of the unit's own body
        UnitPart part = GroundGrafts.AddPart(car, build.Vehicle, armor, CarKg[index]);
        part.structuralThreshold = NeverTorn;
        part.criticalPart = index == 0 || index == Locomotive;
        return part;
    }

    private void BindGear(GroundBuild build)
    {
        List<Transform> axles = build.Prefixed("axle");
        GroundBinding.SetWheels(build.Vehicle, axles);
        if (GameRefs.GroundRefs.VehicleWheelRadiusRef != null) GameRefs.GroundRefs.VehicleWheelRadiusRef(build.Vehicle) = TreadM; // not the flange
        if (GameRefs.GroundRefs.VehicleTracksRef != null) GameRefs.GroundRefs.VehicleTracksRef(build.Vehicle) = null;
        foreach (Transform leg in build.Prefixed("deploy_outrigger_"))
            GroundBinding.AddDeployable(build.Vehicle, leg, new Vector3(0f, -0.75f, 0f), Vector3.zero, 6.5f);
        GroundBinding.AddDeployable(build.Vehicle, build.Node("deploy_mast"), new Vector3(0f, 1.45f, 0f), Vector3.zero, 5.5f);
    }

    // ---- weapons ----

    private void AddFrontTurret(GroundBuild build, UnitPart car, in GroundPartArmor armor, Radar radar)
    {
        GameObject clone = GroundGrafts.Clone(build, GroundDonor.IfvTurret, car.transform, "at86_turret_57");
        if (!GroundGrafts.Find(clone, out Turret turret, out Gun gun)) return;
        UnitPart part = GroundGrafts.AddPart(turret.gameObject, build.Vehicle, armor, 4000f);
        var eyes = new List<TargetDetector>(2);
        TargetDetector sight = GroundGrafts.KeepSight(build, turret, new Vector3(-0.45f, 1.05f, 0.6f), part, SightRangeM);
        if (sight != null) eyes.Add(sight);
        if (radar != null) eyes.Add(radar);
        GroundArms.SetGun(turret, gun, Spec.Gun);
        GroundGrafts.SetGun(build.Vehicle, turret, gun, new GroundMount
        {
            Detectors = eyes, Parts = new[] { part, car },
            TraverseRate = 90f, TraverseRange = 170f, ElevationRate = 54f, MinElevation = -7f, MaxElevation = 78f,
            LockS = 0.25f, AssessS = 0.5f,
        });
        GroundBinding.TakeTurret(build, turret, "turret_57");
        GroundBinding.TakePivot(gun.transform, build.Node("gun_57"));
        SetMuzzle(build, gun, "muzzle_57");
        AddMissiles(build, turret, gun, clone.GetComponentInChildren<MissileLauncher>(true), 4, "launcher_front", "cell_front_", 6f);
    }

    private static void AddRailgun(GroundBuild build, UnitPart car, in GroundPartArmor armor)
    {
        GameObject clone = GroundGrafts.Clone(build, GroundDonor.Railgun, car.transform, "at86_turret_rail");
        if (!GroundGrafts.Find(clone, out Turret turret, out Gun gun)) return;
        UnitPart part = GroundGrafts.AddPart(turret.gameObject, build.Vehicle, armor, 14000f);
        GroundGrafts.SetRailgun(build, turret, gun, GroundRailguns.At86, new GroundMount
        {
            Parts = new[] { part, car },
            TraverseRate = 22f, ElevationRate = 17f, MinElevation = -2f, MaxElevation = 62f,
            LockS = 0.4f, AssessS = 1.5f,
        });
        GroundBinding.TakeTurret(build, turret, "turret_rail");
        GroundBinding.TakePivot(gun.transform, build.Node("gun_rail"));
        SetMuzzle(build, gun, "muzzle_rail");
    }

    // The mast and its radar stand before it, raised or not.
    private static void AddLaser(GroundBuild build, UnitPart car, in GroundPartArmor armor, List<TargetDetector> eyes)
    {
        GameObject clone = GroundGrafts.Clone(build, GroundDonor.Laser, car.transform, "at86_turret_laser");
        Transform hinge = build.Node("gun_laser");
        if (!GroundGrafts.Find(clone, out Turret turret, out Laser laser) || hinge == null) return;
        UnitPart part = GroundGrafts.AddPart(turret.gameObject, build.Vehicle, armor, 900f);
        FiringCone mast = GroundGrafts.Exclude(car.transform, "at86_laser_excl", car.transform.InverseTransformPoint(hinge.position), 0f, 15f, 26f);
        GroundGrafts.SetLaser(build.Vehicle, turret, laser, new GroundMount
        {
            Detectors = eyes, Parts = new[] { part, car }, Cones = new[] { mast },
            TraverseRate = 150f, ElevationRate = 93f, MinElevation = -5f, MaxElevation = 88f,
            LockS = 0.10f, AssessS = 0.5f,
        });
        GroundBinding.TakeTurret(build, turret, "turret_laser");
        GroundBinding.TakePivot(laser.transform, hinge);
        GroundGrafts.BindLaser(laser, build.Node("muzzle_laser"));
    }

    private static void AddCells(GroundBuild build, UnitPart car)
    {
        List<Transform> cells = build.Numbered("vls_cell_");
        int sam = Mathf.Min(16, cells.Count);
        GroundSilo silo = GroundSilo.Attach(build, build.Node("door_vls_L"), build.Node("door_vls_R"));
        AddCells(build, GroundDonor.SamCells, "at86_vls_sam", car, cells.GetRange(0, sam), 2.0f, 40f, silo);
        AddCells(build, GroundDonor.StrikeCells, "at86_vls_ssm", car, cells.GetRange(sam, cells.Count - sam), 1.5f, 30f, silo);
    }

    private static void AddCells(GroundBuild build, GroundDonor donor, string name, UnitPart car, List<Transform> cells,
        float intervalS, float reloadS, GroundSilo silo)
    {
        GameObject clone = cells.Count > 0 ? GroundGrafts.Clone(build, donor, car.transform, name) : null;
        if (!GroundGrafts.Find(clone, out Turret turret, out MissileLauncher launcher)) return;
        clone.transform.localPosition = new Vector3(0f, SiloEyeM, 0f);
        GroundGrafts.SetCells(build.Vehicle, clone, turret, launcher, cells.Count, intervalS, reloadS, GroundSilo.LockS, new[] { car });
        launcher.transform.position = clone.transform.position;
        GroundGrafts.StandCells(launcher, cells);
        if (silo != null) silo.Watch(turret, launcher);
    }

    // Its box rises with it. It must not be torn off: what raises it would then put it somewhere else in the world.
    private static UnitPart AddMast(GroundBuild build, in GroundPartArmor armor)
    {
        Transform node = build.Node("deploy_mast");
        if (node == null) return null;
        UnitPart part = GroundGrafts.AddPart(node.gameObject, build.Vehicle, armor, 1200f);
        part.structuralThreshold = NeverTorn;
        return part;
    }

    private static void AddCiws(GroundBuild build, UnitPart car, in GroundPartArmor armor, List<TargetDetector> eyes)
    {
        GameObject clone = GroundGrafts.Clone(build, GroundDonor.Ciws, car.transform, "at86_turret_ciws");
        if (!GroundGrafts.Find(clone, out Turret turret, out Gun gun)) return;
        UnitPart part = GroundGrafts.AddPart(turret.gameObject, build.Vehicle, armor, 3500f);
        // Its own sight, over its missiles: the lookout on the locomotive is 36 m ahead of it, on the far side of the mast.
        var roof = new Vector3(0f, 1.55f, 0.2f);
        TargetDetector sight = GroundGrafts.KeepSight(build, turret, roof, part, SightRangeM);
        if (sight == null) sight = GroundGrafts.AddLookout(build, turret.transform, roof, part, SightRangeM);
        var own = new List<TargetDetector>(eyes.Count + 1);
        if (sight != null) own.Add(sight);
        own.AddRange(eyes);
        GroundGrafts.SetGun(build.Vehicle, turret, gun, new GroundMount
        {
            Detectors = own, Parts = new[] { part, car },
            TraverseRate = 120f, ElevationRate = 77f, MinElevation = -10f, MaxElevation = 82f,
            LockS = 0.15f, AssessS = 0.5f,
        });
        gun.recoilImpulse = 0f; // it stands 70 m behind the body that would take the kick
        GroundBinding.TakeTurret(build, turret, "turret_ciws");
        GroundBinding.TakePivot(gun.transform, build.Node("gun_ciws"));
        GroundBinding.SetMuzzles(gun, build.Numbered("muzzle_ciws_"));
        GroundBinding.AlternateMuzzles(gun, turret);
        GameObject rack = GroundGrafts.Clone(build, GroundDonor.IfvLauncher, turret.transform, "at86_launcher_rear");
        AddMissiles(build, turret, gun, rack != null ? rack.GetComponentInChildren<MissileLauncher>(true) : null, 8,
            "launcher_rear", "cell_rear_", OverHouseDeg);
    }

    private static void AddMissiles(GroundBuild build, Turret turret, Gun gun, MissileLauncher launcher, int rounds, string node,
        string cells, float lowestDeg)
    {
        if (launcher == null) return;
        GroundGrafts.AddMissiles(build, turret, launcher, MissileKey, rounds);
        GroundBinding.TakeLauncher(build, launcher, node, cells);
        GroundMissileBox.Attach(build, turret, gun, launcher, BoxHighestDeg, lowestDeg);
    }

    private static void SetMuzzle(GroundBuild build, Gun gun, string node)
    {
        Transform muzzle = build.Node(node);
        if (muzzle != null) GroundBinding.SetMuzzles(gun, new[] { muzzle });
    }
}

// Two doors over launch cells, which open while there is something to shoot at or a player has chosen the cells, and close some
// time after.
internal sealed class GroundSilo : MonoBehaviour
{
    internal const float LockS = 2f; // the AI's cells hold their fire that long: the doors are far enough open by then
    private const float OpenDeg = 110f, OpeningS = 2.5f, LingerS = 15f, ClearAt = 0.7f;

    [SerializeField] private GroundVehicle vehicle;
    [SerializeField] private Transform left, right;
    [SerializeField] private List<Turret> turrets = new List<Turret>();
    [SerializeField] private List<MissileLauncher> launchers = new List<MissileLauncher>(); // of these turrets, one each
    private int[] loaded;
    private bool[] held;
    private float open, shutAt;

    internal static GroundSilo Attach(GroundBuild build, Transform left, Transform right)
    {
        if (left == null || right == null) return null;
        GroundSilo silo = build.Prefab.AddComponent<GroundSilo>();
        silo.vehicle = build.Vehicle;
        silo.left = left;
        silo.right = right;
        return silo;
    }

    internal void Watch(Turret turret, MissileLauncher launcher)
    {
        turrets.Add(turret);
        launchers.Add(launcher);
    }

    private void Update()
    {
        if (vehicle.disabled) return;
        if (Wanted(out bool fired)) shutAt = Time.time + LingerS;
        float wanted = Time.time < shutAt ? 1f : 0f;
        if (open == wanted) return;
        open = fired && open < ClearAt ? 1f : Mathf.MoveTowards(open, wanted, Time.deltaTime / OpeningS);
        float turn = Mathf.SmoothStep(0f, OpenDeg, open);
        left.localRotation = Quaternion.Euler(0f, 0f, turn);
        right.localRotation = Quaternion.Euler(0f, 0f, -turn);
    }

    // Whether the doors have to be open. The machines of the other players do not know the choice and may not know the target:
    // there they are open at the latest when a missile leaves. A player's cells are held until the doors are out of their way.
    private bool Wanted(out bool fired)
    {
        loaded ??= new int[launchers.Count];
        held ??= new bool[launchers.Count];
        bool busy = fired = false;
        for (int i = 0; i < launchers.Count; i++)
        {
            int ammo = launchers[i].ammo;
            bool chosen = UnitControlState.IsWeaponChosen(launchers[i]);
            fired |= ammo < loaded[i];
            busy |= fired || chosen || turrets[i].GetTarget() != null;
            bool hold = chosen && open < ClearAt;
            if (hold != held[i]) turrets[i].stowed = held[i] = hold;
            loaded[i] = ammo;
        }
        return busy;
    }
}
