using System;
using System.Collections.Generic;
using System.Reflection;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

// Building blocks for the GroundTemplate hooks. All of it runs once on the inactive template prefab, never per frame.
// Private game fields go through GameRefs.GroundRefs (checked at startup); a missing field leaves the donor's value.
internal static class GroundBinding
{
    private static PhysicsMaterial lowFrictionHullMaterial;

    internal static void Release()
    {
        if (lowFrictionHullMaterial != null)
        {
            Object.Destroy(lowFrictionHullMaterial);
            lowFrictionHullMaterial = null;
        }
    }

    private static PhysicsMaterial LowFrictionHullMaterial()
    {
        if (lowFrictionHullMaterial == null)
        {
            lowFrictionHullMaterial = new PhysicsMaterial("BS_GroundHullLowFriction")
            {
                dynamicFriction = 0.02f,
                staticFriction = 0.02f,
                bounciness = 0f,
                frictionCombine = PhysicsMaterialCombine.Minimum,
                bounceCombine = PhysicsMaterialCombine.Minimum,
                hideFlags = HideFlags.HideAndDontSave,
            };
        }
        return lowFrictionHullMaterial;
    }

    // ---- stats ----

    // Km/h like the game's fields; 0 keeps the donor's value.
    internal static void SetDrive(GroundVehicle vehicle, float roadKph, float offroadKph, float acceleration)
    {
        if (vehicle == null) return;
        if (roadKph > 0f && GameRefs.GroundRefs.VehicleTopSpeedOnroadRef != null)
            GameRefs.GroundRefs.VehicleTopSpeedOnroadRef(vehicle) = roadKph;
        if (offroadKph > 0f && GameRefs.GroundRefs.VehicleTopSpeedOffroadRef != null)
            GameRefs.GroundRefs.VehicleTopSpeedOffroadRef(vehicle) = offroadKph;
        if (acceleration > 0f && GameRefs.GroundRefs.VehicleAccelerationRef != null)
            GameRefs.GroundRefs.VehicleAccelerationRef(vehicle) = acceleration;
    }

    internal static void SetSuspension(GroundVehicle vehicle, GroundSuspension suspension)
    {
        if (vehicle == null) return;
        if (GameRefs.GroundRefs.VehicleSuspensionTravelRef != null)
            GameRefs.GroundRefs.VehicleSuspensionTravelRef(vehicle) = suspension.Travel;
        if (GameRefs.GroundRefs.VehicleSpringRateRef != null)
            GameRefs.GroundRefs.VehicleSpringRateRef(vehicle) = suspension.SpringRate;
        if (GameRefs.GroundRefs.VehicleDampingRateRef != null)
            GameRefs.GroundRefs.VehicleDampingRateRef(vehicle) = suspension.DampingRate;
    }

    // The body mass (GroundVehicle copies definition.mass) and the parts scaled to add up to it, as CacheMass sums them.
    internal static void SetMass(GameObject prefab, float massKg)
    {
        Rigidbody body = prefab.GetComponent<Rigidbody>();
        if (body != null) body.mass = massKg;
        UnitPart[] parts = prefab.GetComponentsInChildren<UnitPart>(true);
        float total = 0f;
        foreach (UnitPart part in parts) total += part.mass;
        if (total <= 0f) return;
        foreach (UnitPart part in parts) part.mass *= massKg / total;
    }

    internal static void SetTraverse(Turret turret, float degreesPerSecond)
    {
        if (turret != null && GameRefs.GroundRefs.TurretTraverseRateRef != null)
            GameRefs.GroundRefs.TurretTraverseRateRef(turret) = degreesPerSecond;
    }

    // A hard stop: the turret turns at most this far either side of the nose (360 or more turns all round).
    internal static void SetTraverseRange(Turret turret, float degrees)
    {
        if (turret != null && GameRefs.GroundRefs.TurretTraverseRangeRef != null)
            GameRefs.GroundRefs.TurretTraverseRangeRef(turret) = degrees;
    }

    internal static void SetElevation(Turret turret, float minDegrees, float maxDegrees)
    {
        if (turret == null) return;
        if (GameRefs.GroundRefs.TurretMinElevationRef != null)
            GameRefs.GroundRefs.TurretMinElevationRef(turret) = minDegrees;
        if (GameRefs.GroundRefs.TurretMaxElevationRef != null)
            GameRefs.GroundRefs.TurretMaxElevationRef(turret) = maxDegrees;
    }

    // Gun.Awake derives the fire interval from this.
    internal static void SetFireRate(Gun gun, float roundsPerMinute)
    {
        if (gun != null && GameRefs.GroundRefs.GunFireRateRef != null)
            GameRefs.GroundRefs.GunFireRateRef(gun) = roundsPerMinute;
    }

    internal static void SetLauncher(MissileLauncher launcher, int ammo, float fireIntervalS, float reloadS)
    {
        if (launcher == null) return;
        launcher.ammo = ammo;
        if (GameRefs.GroundRefs.LauncherFireIntervalRef != null)
            GameRefs.GroundRefs.LauncherFireIntervalRef(launcher) = fireIntervalS;
        if (GameRefs.GroundRefs.LauncherReloadTimeRef != null)
            GameRefs.GroundRefs.LauncherReloadTimeRef(launcher) = reloadS;
    }

    internal static void SetVisualRange(TargetDetector detector, float metres)
    {
        if (detector != null && GameRefs.GroundRefs.DetectorVisualRangeRef != null)
            GameRefs.GroundRefs.DetectorVisualRangeRef(detector) = metres;
    }

    // ---- donor visuals and colliders ----

    // Hides the donor's meshes: all of them, or only those under the named prefab paths. Particle effects stay.
    internal static void HideDonor(GroundBuild build, params string[] paths)
    {
        foreach (Transform scope in Scopes(build, paths))
            foreach (Renderer r in scope.GetComponentsInChildren<Renderer>(true))
                if ((r is MeshRenderer || r is SkinnedMeshRenderer) && !build.ArtRenderers.Contains(r)) r.enabled = false;
    }

    // Drops the donor's LODGroups. Renderers only lower LODs used are hidden, so LOD0 looks as before.
    internal static void RemoveLods(GameObject prefab)
    {
        foreach (LODGroup group in prefab.GetComponentsInChildren<LODGroup>(true))
        {
            LOD[] lods = group.GetLODs();
            var lod0 = new HashSet<Renderer>();
            if (lods.Length > 0)
                foreach (Renderer r in lods[0].renderers) if (r != null) lod0.Add(r);
            for (int i = 1; i < lods.Length; i++)
                foreach (Renderer r in lods[i].renderers) if (r != null && !lod0.Contains(r)) r.enabled = false;
            Object.DestroyImmediate(group);
        }
    }

    // Drops the donor's solid colliders (all, or only under the named paths) and turns every col_* node of our art into
    // a BoxCollider on the GameObject of the UnitPart above it, so hits land on that part. Call once, after the pivots
    // moved: the parenting decides which part a node belongs to. A model without col_* nodes keeps the donor's.
    internal static void ReplaceColliders(GroundBuild build, params string[] paths)
    {
        List<Transform> proxies = build.Prefixed("col_");
        if (proxies.Count == 0) return;
        PhysicsMaterial donorMat = null;
        foreach (Transform scope in Scopes(build, paths))
            foreach (Collider c in scope.GetComponentsInChildren<Collider>(true))
            {
                if (c.isTrigger) continue;
                if (donorMat == null && c.sharedMaterial != null) donorMat = c.sharedMaterial;
                Object.DestroyImmediate(c);
            }
        PhysicsMaterial mat = donorMat != null ? donorMat : LowFrictionHullMaterial();
        foreach (Transform node in proxies)
        {
            MeshFilter filter = node.GetComponent<MeshFilter>();
            UnitPart part = node.GetComponentInParent<UnitPart>(true);
            if (filter == null || filter.sharedMesh == null || part == null) continue;
            BoxCollider box = part.gameObject.AddComponent<BoxCollider>();
            box.sharedMaterial = mat;
            FitCollider(box, node);
        }
    }

    // Boxes a collider around our node's mesh, in the collider's own space (a donor part that moved onto our art).
    internal static void FitCollider(BoxCollider collider, Transform node)
    {
        MeshFilter filter = node != null ? node.GetComponent<MeshFilter>() : null;
        if (collider == null || filter == null || filter.sharedMesh == null) return;
        Bounds box = InSpace(collider.transform, node, filter.sharedMesh.bounds);
        collider.center = box.center;
        collider.size = box.size;
    }

    // ---- pivots ----

    // Moves a donor pivot that the game drives (Turret, Gun, MissileLauncher) onto our node, square to the hull, and
    // parents our node under it, so traverse and elevation move our geometry. Bind parents before children: the
    // pivot's own children (muzzles, scanner) move with it until they are bound in turn.
    internal static void TakePivot(Transform donor, Transform node)
    {
        if (donor == null || node == null) return;
        donor.SetPositionAndRotation(node.position, node.rotation);
        node.SetParent(donor, true);
    }

    // The standard weapon mounts (DESIGN.md node names), parents first: TakeTurret, then TakeGun and TakeLauncher, then
    // MoveScanner. A second mount passes its own names (turret_aft, gun_aft, muzzle_aft_). Null components and missing
    // nodes leave the donor's part where it was.

    // Our turret node becomes the donor Turret's traverse pivot (the Turret writes its local yaw every aim step).
    internal static void TakeTurret(GroundBuild build, Turret turret, string node = "turret")
    {
        if (turret != null) TakePivot(turret.transform, build.Node(node));
    }

    // Our gun node becomes the elevation pivot and the gun fires from our muzzle nodes. The Turret elevates its first
    // weapon's transform (elevationTransform is unset or the gun itself on the AFV8, MBT, SPAAG and CRAM turrets).
    internal static void TakeGun(GroundBuild build, Gun gun, string node = "gun", string muzzlePrefix = "muzzle_")
    {
        if (gun == null) return;
        TakePivot(gun.transform, build.Node(node));
        SetMuzzles(gun, build.Numbered(muzzlePrefix));
    }

    // Our launcher node carries the donor MissileLauncher square to its parent (a donor tilt, like the AFV8's 6 deg, is
    // dropped) and the missiles leave from our cell nodes. MissileLauncher.Fire moves its launch particles to the cell.
    internal static void TakeLauncher(GroundBuild build, MissileLauncher launcher, string node = "launcher", string cellPrefix = "cell_")
    {
        if (launcher == null) return;
        TakePivot(launcher.transform, build.Node(node));
        SetCells(launcher, build.Numbered(cellPrefix));
    }

    // Re-parents a donor transform (a scanner, a Radar, a part that should ride on our moving geometry) onto our node.
    internal static void AttachTo(Transform donor, Transform node)
    {
        if (donor == null || node == null) return;
        donor.SetParent(node, false);
        donor.localPosition = Vector3.zero;
        donor.localRotation = Quaternion.identity;
    }

    // The gun fires from our muzzle nodes (+Z out of the barrel). A Gun fires every muzzle on each shot, so pass only
    // barrels that fire together. A muzzle node is the barrel tip and the effect point (DESIGN.md): the donor's flash
    // and smoke move onto the first node, keeping their turn from the old muzzle (the AFV8 had its flash 0.78 m past
    // the barrel end); further nodes get copies.
    internal static void SetMuzzles(Gun gun, IList<Transform> muzzles)
    {
        var muzzleRef = GameRefs.GroundRefs.GunMuzzlesRef;
        var effectRef = GameRefs.GroundRefs.GunMuzzleParticlesRef;
        if (gun == null || muzzles == null || muzzles.Count == 0 || muzzleRef == null || effectRef == null) return;
        var nodes = new Transform[muzzles.Count];
        for (int i = 0; i < nodes.Length; i++) nodes[i] = muzzles[i];

        Transform[] old = muzzleRef(gun);
        Transform anchor = old != null && old.Length > 0 && old[0] != null ? old[0] : gun.transform;
        ParticleSystem[] donorEffects = effectRef(gun) ?? Array.Empty<ParticleSystem>();
        // Measure every effect before moving any: the old muzzle is often one of them.
        var turns = new Quaternion[donorEffects.Length];
        for (int e = 0; e < donorEffects.Length; e++)
            if (donorEffects[e] != null) turns[e] = Quaternion.Inverse(anchor.rotation) * donorEffects[e].transform.rotation;
        var effects = new List<ParticleSystem>();
        for (int e = 0; e < donorEffects.Length; e++)
        {
            if (donorEffects[e] == null) continue;
            for (int i = 0; i < nodes.Length; i++)
            {
                ParticleSystem placed = i == 0 ? donorEffects[e] : Object.Instantiate(donorEffects[e], nodes[i], false);
                placed.transform.SetParent(nodes[i], false);
                placed.transform.SetLocalPositionAndRotation(Vector3.zero, turns[e]);
                effects.Add(placed);
            }
        }
        muzzleRef(gun) = nodes;
        effectRef(gun) = effects.ToArray();
    }

    // Barrels that fire in turn instead of together (call after TakeGun/SetMuzzles): the Gun keeps one muzzle and its
    // effects, and GroundGunAlternator swaps in the next barrel after every round and turns it onto the aim line at the
    // turret's target range, so barrels far off the elevation axis (the MW-9's shoulder pods) still hit what the turret aims at.
    internal static void AlternateMuzzles(Gun gun, Turret turret)
    {
        var muzzleRef = GameRefs.GroundRefs.GunMuzzlesRef;
        var effectRef = GameRefs.GroundRefs.GunMuzzleParticlesRef;
        if (gun == null || muzzleRef == null || effectRef == null) return;
        Transform[] muzzles = muzzleRef(gun);
        if (muzzles == null || muzzles.Length < 2) return;
        ParticleSystem[] effects = effectRef(gun) ?? Array.Empty<ParticleSystem>();
        int perMuzzle = effects.Length / muzzles.Length;
        var grouped = new ParticleSystem[perMuzzle * muzzles.Length];
        for (int i = 0; i < muzzles.Length; i++)
        {
            int k = 0;
            foreach (ParticleSystem effect in effects)
                if (effect != null && effect.transform.parent == muzzles[i] && k < perMuzzle) grouped[i * perMuzzle + k++] = effect;
            if (k < perMuzzle) return; // SetMuzzles did not put the effects on the muzzles: leave the Gun as it is
        }
        var first = new ParticleSystem[perMuzzle];
        Array.Copy(grouped, first, perMuzzle);
        muzzleRef(gun) = new[] { muzzles[0] };
        effectRef(gun) = first;
        gun.gameObject.AddComponent<GroundGunAlternator>().Configure(gun, turret, muzzles, grouped, perMuzzle);
    }

    // The launcher fires from our cell nodes in turn (+Z = launch direction). It deactivates its cells on enable, so
    // cells must be empty leaf nodes; rotate them here when the model cannot (vertical cells).
    internal static void SetCells(MissileLauncher launcher, IList<Transform> cells)
    {
        if (launcher == null || cells == null || cells.Count == 0) return;
        var array = new Transform[cells.Count];
        for (int i = 0; i < array.Length; i++) array[i] = cells[i];
        if (GameRefs.GroundRefs.LauncherLaunchTransformsRef != null)
            GameRefs.GroundRefs.LauncherLaunchTransformsRef(launcher) = array;
    }

    // The detector looks from our sensor node.
    internal static void MoveScanner(TargetDetector detector, Transform node)
    {
        if (detector == null || node == null) return;
        Transform scanner = GameRefs.GroundRefs.DetectorScannerRef != null ? GameRefs.GroundRefs.DetectorScannerRef(detector) : null;
        if (scanner != null) AttachTo(scanner, node);
    }

    // ---- running gear ----

    // Our wheel_L1.. and wheel_R1.. nodes replace the donor's wheels, whatever its count. Wheels are visual only: the
    // GroundVehicle rides on one ray from its root (ride height = hub height + tyre radius puts the tyres on the ground).
    internal static void SetWheels(GroundBuild build)
    {
        List<Transform> wheels = build.Numbered("wheel_L", 1);
        wheels.AddRange(build.Numbered("wheel_R", 1));
        SetWheels(build.Vehicle, wheels);
    }

    // GroundVehicle.AnimateWheels spins these about local X; the radius is read off the first wheel's mesh.
    internal static void SetWheels(GroundVehicle vehicle, IList<Transform> wheels)
    {
        if (vehicle == null || wheels == null || wheels.Count == 0) return;
        var objects = new GameObject[wheels.Count];
        for (int i = 0; i < objects.Length; i++) objects[i] = wheels[i].gameObject;
        if (GameRefs.GroundRefs.VehicleWheelsRef != null)
            GameRefs.GroundRefs.VehicleWheelsRef(vehicle) = objects;
        MeshFilter filter = wheels[0].GetComponent<MeshFilter>();
        if (filter != null && filter.sharedMesh != null && filter.sharedMesh.bounds.extents.y > 0.05f &&
            GameRefs.GroundRefs.VehicleWheelRadiusRef != null)
            GameRefs.GroundRefs.VehicleWheelRadiusRef(vehicle) = filter.sharedMesh.bounds.extents.y;
    }

    // Clears the donor's hidden wheels (e.g. MW-9 walker, QP-4 spider) so AnimateWheels stops spinning unused transforms.
    internal static void ClearWheels(GroundVehicle vehicle)
    {
        if (vehicle == null || GameRefs.GroundRefs.VehicleWheelsRef == null) return;
        GameRefs.GroundRefs.VehicleWheelsRef(vehicle) = Array.Empty<GameObject>();
    }

    // Wires BSMP track_* nodes to GroundVehicle.tracks (scrolling submesh 0 belt material) and syncs any extra belts.
    internal static void SetTracks(GroundBuild build, params string[] names)
    {
        if (build == null || build.Vehicle == null) return;
        var renderers = new List<Renderer>();
        if (names != null && names.Length > 0)
        {
            for (int i = 0; i < names.Length; i++)
            {
                Transform node = build.Node(names[i]);
                Renderer r = node != null ? node.GetComponent<Renderer>() : null;
                if (r != null) renderers.Add(r);
            }
        }
        else
        {
            List<Transform> nodes = build.Prefixed("track_");
            nodes.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            for (int i = 0; i < nodes.Count; i++)
            {
                Renderer r = nodes[i] != null ? nodes[i].GetComponent<Renderer>() : null;
                if (r != null) renderers.Add(r);
            }
        }
        if (renderers.Count == 0) return;
        if (GameRefs.GroundRefs.VehicleTracksRef != null)
            GameRefs.GroundRefs.VehicleTracksRef(build.Vehicle) = renderers[0];
        if (renderers.Count > 1)
        {
            var followers = new Renderer[renderers.Count - 1];
            for (int i = 1; i < renderers.Count; i++) followers[i - 1] = renderers[i];
            build.Prefab.AddComponent<GroundTrackSync>().Configure(renderers[0], followers);
        }
    }

    // ---- deployables and spinning sensors ----

    // GroundVehicle.DeployablePart is private: parts travel as objects. Poses are the transform's local euler angles and
    // local position, as DeployablePart.TryAnimate writes them; the radar only works deployed, the turret is stowed.
    internal static object NewDeployable(Transform transform, float ratePerSecond, Vector3 angleStowed, Vector3 angleDeployed,
        Vector3 positionStowed, Vector3 positionDeployed, bool disableWhenStowed = false, Radar radar = null,
        Turret turret = null, Collider collider = null)
    {
        object part = GameRefs.GroundRefs.NewDeployablePart();
        if (part == null || transform == null) return null;
        GameRefs.GroundRefs.DeployTransform?.SetValue(part, transform);
        GameRefs.GroundRefs.DeployRate?.SetValue(part, ratePerSecond);
        GameRefs.GroundRefs.DeployAngleStowed?.SetValue(part, angleStowed);
        GameRefs.GroundRefs.DeployAngleDeployed?.SetValue(part, angleDeployed);
        GameRefs.GroundRefs.DeployPositionStowed?.SetValue(part, positionStowed);
        GameRefs.GroundRefs.DeployPositionDeployed?.SetValue(part, positionDeployed);
        GameRefs.GroundRefs.DeployDisableWhenStowed?.SetValue(part, disableWhenStowed);
        GameRefs.GroundRefs.DeployRadar?.SetValue(part, radar);
        GameRefs.GroundRefs.DeployTurret?.SetValue(part, turret);
        GameRefs.GroundRefs.DeployCollider?.SetValue(part, collider);
        return part;
    }

    // A visual-only deployable on our node: stowed is its pose in the art, deployed is `offset` (local metres) and `turn`
    // (local euler degrees) from there, `seconds` either way. GroundVehicle deploys it once the vehicle has stood still
    // for 5 s and stows it when it moves, on the host and on every client (the networkStationary hook).
    internal static void AddDeployable(GroundVehicle vehicle, Transform node, Vector3 offset, Vector3 turn, float seconds)
    {
        if (node == null || !(seconds > 0f)) return;
        Vector3 angles = node.localEulerAngles, position = node.localPosition;
        AddDeployable(vehicle, NewDeployable(node, 1f / seconds, angles, angles + turn, position, position + offset));
    }

    internal static void ClearDeployables(GroundVehicle vehicle)
    {
        FieldInfo field = GameRefs.GroundRefs.VehicleDeployableParts;
        if (vehicle == null || field == null) return;
        field.SetValue(vehicle, GameRefs.GroundRefs.ToArray(field, new List<object>()));
    }

    internal static void AddDeployable(GroundVehicle vehicle, object part)
    {
        FieldInfo field = GameRefs.GroundRefs.VehicleDeployableParts;
        if (vehicle == null || part == null || field == null) return;
        var parts = new List<object>();
        if (field.GetValue(vehicle) is Array current)
            foreach (object existing in current) parts.Add(existing);
        parts.Add(part);
        field.SetValue(vehicle, GameRefs.GroundRefs.ToArray(field, parts));
    }

    // Points the donor deployable that moves `from` at our node with new poses; its rate, radar, turret and collider
    // stay. False when the donor has no such part.
    internal static bool RetargetDeployable(GroundVehicle vehicle, Transform from, Transform to, Vector3 angleStowed,
        Vector3 angleDeployed, Vector3 positionStowed, Vector3 positionDeployed)
    {
        if (vehicle == null || from == null || to == null) return false;
        if (!(GameRefs.GroundRefs.VehicleDeployableParts?.GetValue(vehicle) is Array parts)) return false;
        foreach (object part in parts)
        {
            if (part == null || GameRefs.GroundRefs.DeployTransform == null) continue;
            var moved = GameRefs.GroundRefs.DeployTransform.GetValue(part) as Transform;
            if (moved != from) continue;
            GameRefs.GroundRefs.DeployTransform.SetValue(part, to);
            GameRefs.GroundRefs.DeployAngleStowed?.SetValue(part, angleStowed);
            GameRefs.GroundRefs.DeployAngleDeployed?.SetValue(part, angleDeployed);
            GameRefs.GroundRefs.DeployPositionStowed?.SetValue(part, positionStowed);
            GameRefs.GroundRefs.DeployPositionDeployed?.SetValue(part, positionDeployed);
            return true;
        }
        return false;
    }

    // Every rotator of the detector (a radar's spinning antenna) now spins our node, about the same axis and rate.
    internal static void RetargetRotators(TargetDetector detector, Transform spin)
    {
        if (detector == null || spin == null || GameRefs.GroundRefs.RotatorTransform == null) return;
        if (!(GameRefs.GroundRefs.DetectorRotators?.GetValue(detector) is Array rotators)) return;
        foreach (object rotator in rotators)
            if (rotator != null) GameRefs.GroundRefs.RotatorTransform.SetValue(rotator, spin);
    }

    // ---- wreck ----

    // 5 s after it dies a GroundVehicle hides its renderers and leaves a copy of its `wreckage` prefab, the donor's burnt
    // hull. The template gets its own wreck instead: the donor's (Wreckage, scorch decal, collider) with its meshes hidden
    // and our model on it, charred, in the bound pose, the collider fitted to it. GroundTemplate calls this after BindArt.
    // keepDonorBody (the command posts, whose stock chassis stays): the donor's burnt chassis and its colliders stay, and
    // our charred parts get boxes from their col_* proxies.
    internal static void SetWreck(GroundBuild build, bool keepDonorBody = false)
    {
        var wreckRef = GameRefs.GroundRefs.VehicleWreckageRef;
        if (wreckRef == null) return;
        GameObject donor = wreckRef(build.Vehicle);
        if (donor == null) return;
        Transform root = build.Prefab.transform;
        GameObject wreck = Object.Instantiate(donor, root.parent, false); // under the inactive holder, like the prefab
        wreck.name = build.Spec.JsonKey + "_destroyed";
        wreck.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        wreck.transform.localScale = Vector3.one; // the game sets position and rotation, never scale
        if (!keepDonorBody) foreach (Renderer r in wreck.GetComponentsInChildren<Renderer>(true)) r.enabled = false;

        var extent = new Bounds();
        bool any = false;
        foreach (Renderer r in build.ArtRenderers)
        {
            MeshFilter filter = r.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) continue;
            var piece = new GameObject(r.name) { layer = wreck.layer };
            piece.transform.SetParent(wreck.transform, false);
            piece.transform.SetLocalPositionAndRotation(root.InverseTransformPoint(r.transform.position),
                Quaternion.Inverse(root.rotation) * r.transform.rotation);
            piece.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            Material[] charred = r.sharedMaterials;
            for (int i = 0; i < charred.Length; i++) charred[i] = GroundArt.Charred(charred[i]);
            piece.AddComponent<MeshRenderer>().sharedMaterials = charred;
            Bounds box = InSpace(wreck.transform, piece.transform, filter.sharedMesh.bounds);
            if (any) extent.Encapsulate(box);
            else extent = box;
            any = true;
        }
        if (keepDonorBody)
            foreach (Transform node in build.Prefixed("col_")) FitCollider(wreck.AddComponent<BoxCollider>(), node); // wreck = prefab frame
        else if (any && wreck.TryGetComponent(out BoxCollider collider))
        {
            collider.center = extent.center;
            collider.size = extent.size;
        }
        wreckRef(build.Vehicle) = wreck;
    }

    // ---- helpers ----

    private static List<Transform> Scopes(GroundBuild build, string[] paths)
    {
        var scopes = new List<Transform>();
        Transform root = build.Prefab.transform;
        if (paths == null || paths.Length == 0) scopes.Add(root);
        else
            foreach (string path in paths)
            {
                Transform found = root.Find(path);
                if (found != null) scopes.Add(found);
            }
        return scopes;
    }

    // Axis-aligned bounds, in `space`, of a box given in `node`'s local space.
    private static Bounds InSpace(Transform space, Transform node, Bounds local)
    {
        var result = new Bounds(space.InverseTransformPoint(node.TransformPoint(local.min)), Vector3.zero);
        for (int i = 1; i < 8; i++)
        {
            var corner = new Vector3((i & 1) == 0 ? local.min.x : local.max.x, (i & 2) == 0 ? local.min.y : local.max.y,
                (i & 4) == 0 ? local.min.z : local.max.z);
            result.Encapsulate(space.InverseTransformPoint(node.TransformPoint(corner)));
        }
        return result;
    }
}

// GroundVehicle scrolls the material instance of its one track renderer; the other belts share that instance.
internal sealed class GroundTrackSync : MonoBehaviour
{
    [SerializeField] private Renderer lead;
    [SerializeField] private Renderer[] followers;

    internal void Configure(Renderer leadBelt, Renderer[] followerBelts)
    {
        lead = leadBelt;
        followers = followerBelts;
    }

    private void LateUpdate()
    {
        if (lead == null || followers == null) return;
        Material scrolling = lead.sharedMaterial;
        for (int i = 0; i < followers.Length; i++)
            if (followers[i] != null && followers[i].sharedMaterial != scrolling) followers[i].sharedMaterial = scrolling;
    }
}

// A Gun fires all its muzzles on every round (Gun.SpawnBullet); GroundBinding.AlternateMuzzles leaves it one, and this
// refills the Gun's own one-muzzle and effect arrays with the next barrel's after each round (Gun.FixedUpdate spends one
// ammo per round), on the host and on every client. Each physics step it also turns the barrel due next onto the aim
// line at the turret target's range: the Turret aims the gun pivot, and a barrel 2 m off it would otherwise miss by 2 m.
internal sealed class GroundGunAlternator : MonoBehaviour
{
    private const float DefaultRange = 500f; // m, no target (or a client that does not know it)

    [SerializeField] private Gun gun;
    [SerializeField] private Turret turret;
    [SerializeField] private Transform[] muzzles;
    [SerializeField] private ParticleSystem[] effects; // perMuzzle effects for each muzzle, in muzzle order
    [SerializeField] private int perMuzzle;

    private Transform[] muzzleSlot;
    private ParticleSystem[] effectSlot;
    private int next, lastAmmo;
    private float range = DefaultRange;

    internal void Configure(Gun owner, Turret aimer, Transform[] barrels, ParticleSystem[] barrelEffects, int effectsPerBarrel)
    {
        gun = owner;
        turret = aimer;
        muzzles = barrels;
        effects = barrelEffects;
        perMuzzle = effectsPerBarrel;
    }

    private void Awake()
    {
        if (gun == null) return;
        muzzleSlot = GameRefs.GroundRefs.GunMuzzlesRef != null ? GameRefs.GroundRefs.GunMuzzlesRef(gun) : null;
        effectSlot = GameRefs.GroundRefs.GunMuzzleParticlesRef != null ? GameRefs.GroundRefs.GunMuzzleParticlesRef(gun) : null;
        if (muzzleSlot == null || muzzleSlot.Length != 1 || effectSlot == null || effectSlot.Length != perMuzzle ||
            muzzles == null || muzzles.Length < 2 || effects == null || effects.Length != perMuzzle * muzzles.Length)
            muzzleSlot = null; // not the arrays AlternateMuzzles set up: leave the Gun alone
        lastAmmo = gun.ammo;
    }

    private void FixedUpdate()
    {
        if (muzzleSlot == null || gun == null) return;
        int ammo = gun.ammo;
        if (ammo < lastAmmo)
        {
            next = (next + 1) % muzzles.Length;
            muzzleSlot[0] = muzzles[next];
            for (int k = 0; k < perMuzzle; k++) effectSlot[k] = effects[next * perMuzzle + k];
        }
        lastAmmo = ammo;

        Unit target = turret != null ? turret.GetTarget() : null;
        Transform pivot = gun.transform;
        if (target != null)
        {
            range = Mathf.Clamp(Vector3.Distance(target.transform.position, pivot.position), 30f, 45000f);
        }
        else if (turret != null && GameRefs.GroundRefs.TurretTargetRangeRef != null)
        {
            float turretRange = GameRefs.GroundRefs.TurretTargetRangeRef(turret);
            if (turretRange > 20f)
            {
                // Player-controlled AimTurret(Vector3) sets Turret.targetRange to the aimed distance.
                range = Mathf.Clamp(turretRange, 30f, 45000f);
            }
        }
        Transform barrel = muzzles[next];
        if (barrel == null) return;
        Vector3 aimDir = pivot.position + pivot.forward * range - barrel.position;
        if (aimDir.sqrMagnitude > 1e-4f)
            barrel.rotation = Quaternion.LookRotation(aimDir, pivot.up);
    }
}
