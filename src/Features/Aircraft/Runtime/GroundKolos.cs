using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

// Kolos-class land cruiser on the MBT (Type-12) chassis. The tank's own turret and guns go; weapons of the stock ships take
// their place, in the order in which unit control lists them:
//   [1] 2x twin 155 mm railgun turret (destroyer), fore and aft, the barrels in turn
//   [2] 16 launch cells with NL-98 against aircraft (frigate)
//   [3] 8 launch cells with AGM-48 against the ground (corvette)
//   [4] 4x 30 mm CIWS (destroyer) on the corners of the superstructure, each kept off the bridge and the mast
//   [5] 80 kW laser on the bridge (small carrier)
// It sees by the frigate's 60 km radar and the destroyer's lookout.
// Art contract: nomodkit mods/boscalisummer/vehicles/kolos/art/SPEC.md & DESIGN.md Section 5.
internal sealed class GroundKolos : GroundTemplate
{
    private const float RailgunPartKg = 6000f, LookoutRangeM = 9000f, RadarDegPerS = 90f;
    private static readonly Quaternion Astern = Quaternion.Euler(0f, 180f, 0f);

    // Where a CIWS stands without our art, the cone to the bridge and mast that it keeps out of, and which way it rests.
    private readonly struct Corner
    {
        public readonly string Node;
        public readonly Vector3 At;
        public readonly float KeepOutYaw, KeepOutHalf;
        public readonly bool RestsAstern;

        public Corner(string node, Vector3 at, float keepOutYaw, float keepOutHalf, bool restsAstern)
        {
            Node = node;
            At = at;
            KeepOutYaw = keepOutYaw;
            KeepOutHalf = keepOutHalf;
            RestsAstern = restsAstern;
        }
    }

    private static readonly Corner[] Corners =
    {
        new Corner("ciws_FL", new Vector3(-3.6f, 6.8f, 5.50f), 135f, 36f, false),
        new Corner("ciws_FR", new Vector3(3.6f, 6.8f, 5.50f), -135f, 36f, false),
        new Corner("ciws_AL", new Vector3(-3.6f, 6.8f, -1.75f), 38f, 24f, true),
        new Corner("ciws_AR", new Vector3(3.6f, 6.8f, -1.75f), -38f, 24f, true),
    };

    // What Configure mounted, for BindArt to put on our model. Null where the stock part was not found.
    private sealed class Mounts
    {
        public Radar Radar;
        public TargetDetector Lookout;
        public readonly List<TargetDetector> Eyes = new List<TargetDetector>(2);
        public Transform AftRing;
        public Turret Fore, Aft, Sam, Strike, Beam;
        public Gun ForeGun, AftGun;
        public MissileLauncher SamCells, StrikeCells;
        public Laser Laser;
        public readonly Transform[] CiwsRings = new Transform[Corners.Length], KeepOuts = new Transform[Corners.Length];
        public readonly Turret[] Ciws = new Turret[Corners.Length];
        public readonly Gun[] CiwsGuns = new Gun[Corners.Length];
    }

    private Mounts mounts;

    internal GroundKolos() : base(GroundSpecs.Kolos) { }

    protected override void Configure(GroundBuild build)
    {
        mounts = new Mounts();
        build.Definition.CanSlingLoad = false;
        Transform root = build.Prefab.transform;
        UnitPart part = build.Prefab.GetComponent<UnitPart>();
        UnitPart[] hull = part != null ? new[] { part } : Array.Empty<UnitPart>();
        GroundPartArmor armor = GroundGrafts.StripTank(build);

        mounts.Radar = GroundGrafts.AddRadar(build, root, new Vector3(0f, 11.25f, -0.20f), part);
        mounts.Lookout = GroundGrafts.AddLookout(build, root, new Vector3(-1.50f, 8.95f, 4.00f), part, LookoutRangeM);
        if (mounts.Radar != null) mounts.Eyes.Add(mounts.Radar);
        if (mounts.Lookout != null) mounts.Eyes.Add(mounts.Lookout);

        AddRailgun(build, armor, root, "kolos_railgun_F", new Vector3(0f, 4.00f, 11.00f), out mounts.Fore, out mounts.ForeGun);
        mounts.AftRing = AsternRing(root, "kolos_railgun_A_mount", new Vector3(0f, 4.00f, -13.60f));
        AddRailgun(build, armor, mounts.AftRing, "kolos_railgun_A", Vector3.zero, out mounts.Aft, out mounts.AftGun);

        AddCells(build, GroundDonor.SamCells, "kolos_vls_sam", new Vector3(0f, 5.56f, -4.80f), 16, 2.0f, 40f, hull,
            out mounts.Sam, out mounts.SamCells);
        AddCells(build, GroundDonor.StrikeCells, "kolos_vls_ssm", new Vector3(0f, 5.56f, -6.20f), 8, 1.5f, 30f, hull,
            out mounts.Strike, out mounts.StrikeCells);
        for (int i = 0; i < Corners.Length; i++) AddCiws(build, i, hull);
        AddLaser(build, hull);
    }

    protected override void BindArt(GroundBuild build)
    {
        GroundBinding.HideDonor(build);
        GroundBinding.RemoveLods(build.Prefab);
        GroundBinding.SetTracks(build);
        GroundBinding.MoveScanner(mounts.Lookout, build.Node("sensor"));
        GroundGrafts.BindRadar(mounts.Radar, build.Node("radar_spin"), RadarDegPerS);
        GroundBinding.TakeTurret(build, mounts.Fore);
        GroundBinding.TakeGun(build, mounts.ForeGun);
        GroundBinding.AlternateMuzzles(mounts.ForeGun, mounts.Fore);
        BindAftRailgun(build);
        BindCells(build);
        for (int i = 0; i < Corners.Length; i++) BindCiws(build, i);
        if (mounts.Laser != null)
        {
            string name = build.Node("laser") != null ? "laser" : "mg"; // an older model has its machine gun there
            GroundBinding.TakeTurret(build, mounts.Beam, name);
            GroundBinding.TakePivot(mounts.Laser.transform, build.Node(name + "_gun"));
            GroundGrafts.BindLaser(mounts.Laser, build.Node(name + "_muzzle"));
        }
        GroundBinding.ReplaceColliders(build); // last: a turret's box goes to that turret's part
    }

    protected override void AddBehaviour(GroundBuild build)
    {
        GroundGrafts.RefreshGlobalParticles(build.Prefab);
        mounts = null;
    }

    protected override void OnReset() => mounts = null;

    // A turret on this one rests looking astern: Turret and unit control count its traverse from its parent's nose.
    private static Transform AsternRing(Transform root, string name, Vector3 at)
    {
        var ring = new GameObject(name) { layer = root.gameObject.layer };
        ring.transform.SetParent(root, false);
        ring.transform.SetLocalPositionAndRotation(at, Astern);
        return ring.transform;
    }

    // ---- main battery ----

    private static void AddRailgun(GroundBuild build, in GroundPartArmor armor, Transform parent, string name, Vector3 at,
        out Turret turret, out Gun gun)
    {
        GameObject clone = GroundGrafts.Clone(build, GroundDonor.Railgun, parent, name);
        if (!GroundGrafts.Find(clone, out turret, out gun)) return;
        clone.transform.SetLocalPositionAndRotation(at, Quaternion.identity);
        GroundGrafts.SetRailgun(build, turret, gun, GroundRailguns.Kolos, new GroundMount
        {
            Parts = new[] { GroundGrafts.AddPart(turret.gameObject, build.Vehicle, armor, RailgunPartKg) },
            TraverseRate = 30f, TraverseRange = 120f,
            ElevationRate = 25f, MinElevation = -3f, MaxElevation = 60f,
            LockS = 0.4f, AssessS = 1.5f,
        });
    }

    // Our aft turret is modelled looking astern, with every node of it unturned.
    private void BindAftRailgun(GroundBuild build)
    {
        Transform turretNode = build.Node("turret_aft"), gunNode = build.Node("gun_aft");
        if (mounts.Aft == null || turretNode == null) return;
        Transform turret = mounts.Aft.transform, gun = mounts.AftGun.transform;
        mounts.AftRing.position = turretNode.position;
        turret.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        turretNode.SetParent(turret, true);
        if (gunNode != null)
        {
            gun.SetPositionAndRotation(gunNode.position, turret.rotation);
            gunNode.SetParent(gun, true);
        }
        List<Transform> muzzles = build.Numbered("muzzle_aft_");
        foreach (Transform muzzle in muzzles) muzzle.rotation = gun.rotation;
        GroundBinding.SetMuzzles(mounts.AftGun, muzzles);
        GroundBinding.AlternateMuzzles(mounts.AftGun, mounts.Aft);
    }

    // ---- launch cells ----

    private static void AddCells(GroundBuild build, GroundDonor donor, string name, Vector3 at, int rounds, float intervalS,
        float reloadS, UnitPart[] parts, out Turret turret, out MissileLauncher launcher)
    {
        GameObject clone = GroundGrafts.Clone(build, donor, build.Prefab.transform, name);
        if (!GroundGrafts.Find(clone, out turret, out launcher)) return;
        clone.transform.SetLocalPositionAndRotation(at, Quaternion.identity);
        GroundGrafts.SetCells(build.Vehicle, clone, turret, launcher, rounds, intervalS, reloadS, 0.3f, parts);
    }

    private void BindCells(GroundBuild build)
    {
        Transform block = build.Node("vls");
        List<Transform> sam = build.Numbered("vls_cell_"), strike = build.Numbered("vls_ssm_cell_");
        if (mounts.Sam != null && block != null) mounts.Sam.transform.position = block.position;
        GroundGrafts.StandCells(mounts.SamCells, sam);
        if (mounts.Strike == null) return;
        if (block != null) mounts.Strike.transform.position = block.position;
        // An older model has 16 cells in all: the strike missiles leave from places of their own at the aft ones. A launcher
        // switches its cells off when it wakes up, so two never share one.
        if (strike.Count == 0)
            for (int i = sam.Count >= 16 ? 8 : 0; i < sam.Count; i++)
            {
                var cell = new GameObject("vls_ssm_fallback_" + strike.Count) { layer = build.Prefab.layer };
                cell.transform.SetParent(mounts.Strike.transform, false);
                cell.transform.position = sam[i].position;
                strike.Add(cell.transform);
            }
        GroundGrafts.StandCells(mounts.StrikeCells, strike);
    }

    // ---- point defence ----

    private void AddCiws(GroundBuild build, int index, UnitPart[] parts)
    {
        Corner corner = Corners[index];
        Transform root = build.Prefab.transform, ring = null;
        if (corner.RestsAstern) ring = AsternRing(root, "kolos_" + corner.Node + "_mount", corner.At);
        GameObject clone = GroundGrafts.Clone(build, GroundDonor.Ciws, ring != null ? ring : root, "kolos_" + corner.Node);
        if (!GroundGrafts.Find(clone, out Turret turret, out Gun gun)) return;
        clone.transform.SetLocalPositionAndRotation(ring != null ? Vector3.zero : corner.At, Quaternion.identity);
        FiringCone keepOut = GroundGrafts.Exclude(root, "kolos_" + corner.Node + "_excl", corner.At, corner.KeepOutYaw, 0f, corner.KeepOutHalf);
        GroundGrafts.SetGun(build.Vehicle, turret, gun, new GroundMount
        {
            Detectors = mounts.Eyes, Parts = parts, Cones = new[] { keepOut },
            TraverseRate = 120f, ElevationRate = 100f, MinElevation = -8f, MaxElevation = 85f,
            LockS = 0.15f, AssessS = 0.5f,
        });
        mounts.CiwsRings[index] = ring;
        mounts.Ciws[index] = turret;
        mounts.CiwsGuns[index] = gun;
        mounts.KeepOuts[index] = keepOut.transform;
    }

    private void BindCiws(GroundBuild build, int index)
    {
        string name = Corners[index].Node;
        Turret turret = mounts.Ciws[index];
        Transform node = build.Node(name), muzzle = build.Node(name + "_muzzle"), ring = mounts.CiwsRings[index];
        if (turret == null || node == null) return;
        if (ring != null) ring.position = node.position;
        GroundBinding.TakePivot(turret.transform, node);
        if (ring != null) turret.transform.localRotation = Quaternion.identity; // our model of it, built looking ahead, turns with it
        GroundBinding.TakePivot(mounts.CiwsGuns[index].transform, build.Node(name + "_gun"));
        if (muzzle != null) GroundBinding.SetMuzzles(mounts.CiwsGuns[index], new[] { muzzle });
        mounts.KeepOuts[index].position = node.position;
    }

    private void AddLaser(GroundBuild build, UnitPart[] parts)
    {
        GameObject clone = GroundGrafts.Clone(build, GroundDonor.Laser, build.Prefab.transform, "kolos_laser");
        if (!GroundGrafts.Find(clone, out mounts.Beam, out mounts.Laser)) return;
        clone.transform.SetLocalPositionAndRotation(new Vector3(1.50f, 8.40f, 4.00f), Quaternion.identity);
        GroundGrafts.SetLaser(build.Vehicle, mounts.Beam, mounts.Laser, new GroundMount
        {
            Detectors = mounts.Eyes, Parts = parts,
            TraverseRate = 150f, ElevationRate = 120f, MinElevation = -5f, MaxElevation = 88f,
            LockS = 0.10f, AssessS = 0.5f,
        });
    }
}
