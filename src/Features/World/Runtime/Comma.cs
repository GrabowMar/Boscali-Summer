using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mirage;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.World.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.World.Runtime;

// The Comma, a drone boat with two Orca torpedoes and a 12.7 mm gun, which the Caret class carries on her stern slips. The stock Surf patrol
// boat is cloned for everything that works (hull parts, gun, missile station, lookout, engine, sounds), the stock destroyer lends its live
// paint, and the bundle (nomodkit BundleKit/CommaAuthor.cs) brings the shape and the moving parts. CommaRig moves them and steers her.
internal static class Comma
{
    private const string DonorKey = "PatrolBoat1", PaintKey = "Destroyer1", GunKey = "Gunpod12.7mm", OrcaKey = "VG_Orca";
    private const int Hash = 0x4253434D; // "BSCM"

    // Too small to be drawn from afar.
    private static readonly string[] Unseen = { "nozzle_", "bucket_", "tab_", "hook", "gunlift", "orca_", "cap_", "barrel", "radar" };

    private static bool tried;
    private static GameObject template;
    private static Material plating;

    internal static void EnsureDefinitions(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || Encyclopedia.Lookup == null || encyclopedia.IndexLookup == null) return;
        if (!AssetStore.Has("BoscaliSummer.Ship.comma.bundle")) return;
        if (!tried)
        {
            tried = true;
            template = Build(encyclopedia);
            RegisterPrefab();
        }
        if (template != null) SeaFacility.List(encyclopedia, (ShipDefinition)template.GetComponent<Ship>().definition);
    }

    internal static void RegisterPrefab()
    {
        if (template == null) return;
        Load();
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        if (manager != null && manager.ClientObjectManager != null)
            manager.ClientObjectManager.RegisterPrefab(template.GetComponent<NetworkIdentity>());
    }

    private static GameObject Build(Encyclopedia encyclopedia)
    {
        ShipDefinition donor = encyclopedia.ships.Find(d => d != null && d.jsonKey == DonorKey), painter = encyclopedia.ships.Find(d => d != null && d.jsonKey == PaintKey);
        WeaponMount pod = encyclopedia.weaponMounts.Find(m => m != null && m.jsonKey == GunKey);
        AssetBundle bundle = AssetStore.Bundle("BoscaliSummer.Ship.comma.bundle");
        GameObject model = bundle != null ? bundle.LoadAsset<GameObject>("comma") : null;
        if (donor == null || painter == null || pod == null || model == null)
            throw new InvalidDataException(donor == null ? "no " + DonorKey + " to rebuild" : painter == null ? "no " + PaintKey + " to take the paint from" : pod == null ? "no " + GunKey + " for her gun" : "her bundle is missing");

        var holder = new GameObject("CommaTemplate");
        holder.SetActive(false);
        Object.DontDestroyOnLoad(holder);
        GameObject go = Object.Instantiate(donor.unitPrefab, holder.transform);
        go.name = CommaLayout.Key;
        Transform root = go.transform, art = Object.Instantiate(model, root).transform;
        root.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        art.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        Paint(art, painter.unitPrefab);

        Ship ship = go.GetComponent<Ship>();
        Dictionary<string, ShipPart> hull = Strip(go, art);
        Shape(ship, art, hull);
        Arm(root, hull, pod);
        Hang(go, art, hull);
        Water(ship, root);
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name.StartsWith("comma_", StringComparison.Ordinal)) t.gameObject.layer = go.layer;

        ShipPropulsion jets = hull["stern"].GetComponent<ShipPropulsion>();
        jets.criticalParts = new[] { hull["stern"] };
        jets.thrust = CommaLayout.Push * CommaLayout.Mass;
        jets.steeringThrust = CommaLayout.Turn * CommaLayout.Mass;
        go.GetComponent<ShipAI>().standoffDistance = 0.9f * CommaLayout.FiringRange;
        go.AddComponent<CommaRig>();

        ShipDefinition definition = Object.Instantiate(donor);
        definition.name = definition.jsonKey = CommaLayout.Key;
        definition.unitName = "Comma Drone Boat";
        definition.description = "An uncrewed boat of seven and a half tonnes. Three of them ride on the stern slips of a Caret class carrier. She sends them all at once down her ramps, or one by one with her stern hoist. Each takes two Orca torpedoes " +
            "to within four kilometres of an enemy ship at forty knots, swings its tubes out, fires and turns for home, where a hoist lifts it aboard to be loaded again. " +
            "A 12.7 mm gun that rises out of the foredeck keeps small craft and low aircraft away.";
        definition.code = "USV";
        definition.shipInfo = new ShipInfo { mass = CommaLayout.Mass, topSpeed = 74f };
        definition.mass = CommaLayout.Mass;
        definition.length = 9.6f;
        definition.width = 2.5f;
        definition.height = 3.4f;
        definition.manpower = 0;
        definition.captureCapacity = 0;
        definition.captureStrength = 0f;
        definition.armorTier = 0.5f;
        definition.damageTolerance = 1f;
        definition.radarSize = 0.1f;
        definition.visibleRange = 2500f;
        definition.spawnOffset = Vector3.up * CommaLayout.Freeboard;
        definition.value = 9f;
        definition.unitPrefab = go;
        ship.definition = definition;
        go.GetComponent<NetworkIdentity>().PrefabHash = Hash;
        Debug.Log("[Comma] built from " + donor.jsonKey + ": " + hull.Count + " hull parts, " + go.GetComponentsInChildren<MeshRenderer>(true).Length + " renderers");
        return go;
    }

    // What the ship shows of her drones and of the hoist for them: the shape alone, in the same paint, drawn only from near by.
    internal static Transform Picture(string prefab, Transform on, int layer)
    {
        AssetBundle bundle = AssetStore.Bundle("BoscaliSummer.Ship.comma.bundle");
        GameObject go = Object.Instantiate(bundle.LoadAsset<GameObject>(prefab), on);
        go.name = prefab + "_picture";
        Transform parts = go.transform.Find("parts");
        if (parts != null) Object.DestroyImmediate(parts.gameObject);
        foreach (MeshRenderer r in go.GetComponentsInChildren<MeshRenderer>(true))
        {
            r.sharedMaterial = plating;
            r.gameObject.layer = layer;
        }
        MeshRenderer[] all = go.GetComponentsInChildren<MeshRenderer>(true), far = all.Where(r => r.name.EndsWith("_far", StringComparison.Ordinal)).ToArray();
        LODGroup group = go.AddComponent<LODGroup>();
        group.SetLODs(far.Length > 0 ? new[] { new LOD(0.07f, all.Except(far).ToArray()), new LOD(0.01f, far) } : new[] { new LOD(0.03f, all) });
        group.RecalculateBounds();
        return go.transform;
    }

    // Her one material only carries a name and her shadow map: the destroyer's live plating goes on instead.
    private static void Paint(Transform art, GameObject painter)
    {
        MeshRenderer[] renderers = art.GetComponentsInChildren<MeshRenderer>(true);
        Texture shadow = renderers[0].sharedMaterial.GetTexture(ShaderIds.BaseMap);
        Material plating = painter.GetComponentsInChildren<MeshRenderer>(true).SelectMany(r => r.sharedMaterials).FirstOrDefault(m => m != null && m.name == "destroyer1_plating");
        if (shadow == null || plating == null) throw new InvalidDataException(shadow == null ? "her shadow map is missing" : "the destroyer has no plating");
        var paint = new Material(plating) { name = "comma_plating" };
        paint.SetTexture(ShaderIds.AO, shadow);
        foreach (MeshRenderer r in renderers) r.sharedMaterial = paint;
        Comma.plating = paint;
    }

    // Moves what the patrol boat lends her to its new place and removes the rest of it.
    private static Dictionary<string, ShipPart> Strip(GameObject go, Transform art)
    {
        Transform root = go.transform;
        var keep = new HashSet<Transform> { art };
        void Keep(string name, float x, float y, float z)
        {
            Transform t = ClauseNine.Named(root, name);
            t.SetParent(root, true);
            t.position = new Vector3(x, y, z);
            keep.Add(t);
        }
        const float sea = -CommaLayout.Freeboard;
        Keep("keel", 0f, sea - CommaLayout.Draught, 1f);
        Keep("collisionSound", 0f, 0f, 1.5f);
        Keep("wakefoam", 0f, sea, 0f);
        ClauseNine.Named(root, "bowFoam").position = new Vector3(0f, sea, 3.4f);
        Keep("bowSound", 0f, sea, 3.6f);
        Keep("bowSpray", 0f, sea, 2.6f);
        Keep("thrusterMistR", 0f, sea, -4.8f);
        Keep("thrusterSprayR", 0f, sea, -4.8f);
        Keep("thrustSound", 0f, sea, -4.8f);
        Keep("wakeSound", 0f, sea, -4.4f);
        Keep("engineSound", 0f, 0f, -2.4f);
        Keep("thrust", 0f, CommaLayout.CentreOfMassY, -4.5f); // as high as her weight, or she would rear up; it must be under water
        Keep("missileStation", 0f, 0f, -1.6f);
        Vector3 gun = ClauseNine.Named(art, "comma_gun").position;
        Keep("turret_F", gun.x, gun.y, gun.z);
        Keep("obstructionCone_F", gun.x, gun.y + 0.6f, gun.z);
        Keep("scanner", 0f, 2.1f, -0.35f);

        var hull = new Dictionary<string, ShipPart>();
        foreach (var plan in CommaLayout.Parts)
        {
            Transform t = plan.Donor.Length == 0 ? root : ClauseNine.Named(root, plan.Donor);
            if (t != root)
            {
                Vector3 at = ClauseNine.Named(art, "parts/" + plan.Name).position;
                Keep(plan.Donor, at.x, at.y, at.z);
                t.rotation = Quaternion.identity;
            }
            hull[plan.Name] = t.GetComponent<ShipPart>();
        }
        foreach (Transform t in root.Cast<Transform>().Where(t => !keep.Contains(t)).ToArray()) Object.DestroyImmediate(t.gameObject);
        foreach (ShipPart part in hull.Values)
            if (part.transform != root)
                foreach (Transform t in part.transform.Cast<Transform>().ToArray()) Object.DestroyImmediate(t.gameObject);
        foreach (MeshRenderer r in go.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (r.transform.IsChildOf(art)) continue;
            Object.DestroyImmediate(r.GetComponent<MeshFilter>());
            Object.DestroyImmediate(r);
        }
        Transform eye = ClauseNine.Named(root, "scanner");
        eye.SetParent(hull["cover"].transform, true);
        TargetDetector lookout = hull["cover"].GetComponent<TargetDetector>();
        lookout.scanner = eye;
        lookout.rotators = Array.Empty<TargetDetector.Rotator>();
        lookout.visualRange = 5000f;
        return hull;
    }

    // Collision shapes, weight, buoyancy and armour of each hull part.
    private static void Shape(Ship ship, Transform art, Dictionary<string, ShipPart> hull)
    {
        PhysicsMaterial metal = ship.GetComponentsInChildren<Collider>(true).Select(c => c.sharedMaterial).First(m => m != null);
        ship.criticalParts.Clear();
        ship.criticalParts.Add(hull["mid"]);
        ship.criticalParts.Add(hull["stern"]);
        ship.criticalRatio = 0.5f; // one of them is enough
        ship.disabledDespawnDelay = 60f;
        foreach (var plan in CommaLayout.Parts)
        {
            ShipPart part = hull[plan.Name];
            foreach (Collider old in part.GetComponents<Collider>()) Object.DestroyImmediate(old);
            MeshCollider[] shapes = ClauseNine.Named(art, "parts/" + plan.Name).GetComponents<MeshCollider>();
            foreach (MeshCollider shape in shapes)
            {
                shape.sharedMaterial = metal;
                ClauseNine.Copy(shape, part.gameObject);
            }
            Bounds bounds = shapes[0].sharedMesh.bounds;
            float reach = bounds.extents.y;
            part.mass = plan.Weight * CommaLayout.Mass;
            // The game lifts a part with 1.2 to 1000 kg per unit of displacement, by how far it is under water.
            part.displacement = Mathf.Max(plan.Lift, 0.02f) * CommaLayout.Mass / Mathf.Lerp(1.2f, 1000f, CommaLayout.Under);
            part.leakRateMin = part.displacement * 0.003f;
            part.leakRateMax = part.displacement * 0.03f;
            part.sinkThreshold = 0.95f;
            part.directionalDrag = new Vector3(1f, 2f, CommaLayout.Drag);
            part.connectedCompartments = plan.Beside.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(name => hull[name]).ToArray();
            part.damageEffects.RemoveAll(e => e.threshold < 0f); // the wreckage of a boat three times as long
            part.armorProperties.pierceArmor = 5f;
            part.armorProperties.pierceTolerance = 20f;
            part.armorProperties.blastArmor = 0f;
            part.armorProperties.blastTolerance = 2f;
            part.forceTransform = new GameObject("forceTransform").transform;
            part.forceTransform.SetParent(part.transform, false);
            Vector3 at = part.transform.position + bounds.center;
            part.forceTransform.position = new Vector3(0f, plan.Lift > 0f ? reach * (0.5f - CommaLayout.Under) - CommaLayout.Freeboard : at.y, at.z);
        }
        ship.damageControlAvailable = hull["mid"].displacement * 0.2f;
    }

    // Everything seen hangs on the hull part or joint it goes with, so that a part that breaks off takes its own along.
    private static void Hang(GameObject go, Transform art, Dictionary<string, ShipPart> hull)
    {
        var near = new List<Renderer>();
        var far = new List<Renderer>();
        Transform Art(string name) => ClauseNine.Named(go.transform, "comma_" + name);
        void Put(string name, Transform on)
        {
            Transform t = Art(name);
            t.SetParent(on, true);
            Renderer r = t.GetComponent<Renderer>();
            near.Add(r);
            if (!Unseen.Any(small => name.StartsWith(small, StringComparison.Ordinal))) far.Add(r);
        }
        foreach (var plan in CommaLayout.Parts)
        {
            ShipPart part = hull[plan.Name];
            Renderer whole = Art(plan.Name).GetComponent<Renderer>(), rough = Art(plan.Name + "_far").GetComponent<Renderer>();
            whole.transform.SetParent(part.transform, true);
            rough.transform.SetParent(part.transform, true);
            near.Add(whole);
            far.Add(rough);
            part.damageMaterial = new DamageMaterial { indices = new byte[] { 0 }, renderers = new List<Renderer> { whole, rough } };
        }
        foreach (var joint in CommaLayout.Joints) Put(joint.Name, hull.TryGetValue(joint.On, out ShipPart part) ? part.transform : Art(joint.On));
        Put("orca_p", Art("tube_p"));
        Put("orca_s", Art("tube_s"));
        Put("gun", ClauseNine.Named(go.transform, "turret_F"));
        Put("barrel", ClauseNine.Named(ClauseNine.Named(go.transform, "turret_F"), "barrel"));
        Object.DestroyImmediate(art.gameObject);
        LODGroup group = go.AddComponent<LODGroup>();
        group.SetLODs(new[] { new LOD(0.07f, near.ToArray()), new LOD(0.004f, far.ToArray()) });
        group.RecalculateBounds();
    }

    private static void Arm(Transform root, Dictionary<string, ShipPart> hull, WeaponMount pod)
    {
        // The patrol boat's turret with the heavy machine gun that aircraft carry in a pod. Down, its house closes the well in the foredeck.
        Transform mount = ClauseNine.Named(root, "turret_F"), elevating = ClauseNine.Named(mount, "barrel"), art = ClauseNine.Named(root, "comma_barrel");
        float muzzle = art.GetComponent<MeshFilter>().sharedMesh.bounds.max.z;
        elevating.position = art.position;
        foreach (Transform t in elevating.GetComponentsInChildren<Transform>(true)) if (t != elevating) t.position = art.position + Vector3.forward * (t.name == "recoil" ? 0f : muzzle);
        ShipPart house = mount.GetComponent<ShipPart>();
        house.mass = 60f;
        house.displacement = 0.05f;
        house.armorProperties = hull["mid"].armorProperties;
        BoxCollider box = mount.GetComponent<BoxCollider>();
        Bounds shape = ClauseNine.Named(root, "comma_gun").GetComponent<MeshFilter>().sharedMesh.bounds;
        box.center = shape.center;
        box.size = shape.size;
        mount.SetParent(hull["bow"].transform, true);
        ClauseNine.Named(root, "obstructionCone_F").SetParent(hull["bow"].transform, true);

        Gun gun = mount.GetComponentInChildren<Gun>(true), podGun = pod.prefab.GetComponentInChildren<Gun>(true);
        gun.info = Object.Instantiate(pod.info);
        gun.info.name = "WI_" + CommaLayout.Key + "_gun";
        gun.info.weaponName = "12.7mm Remote Gun";
        gun.info.targetRequirements.maxRange = CommaLayout.GunRange;
        gun.magazineCapacity = gun.ammo = CommaLayout.Rounds;
        gun.magazines = 0;
        gun.fireRate = 600f;
        gun.bulletSpread = 4f;
        gun.tracerRatio = 4;
        gun.tracerSize = 1.5f;
        gun.proximityTimer = false;
        gun.pitch = 1.3f;
        gun.volume = 0.7f;
        gun.recoilTransform = null;
        if (podGun != null)
        {
            gun.impactEffectGround = podGun.impactEffectGround;
            gun.impactEffectConcrete = podGun.impactEffectConcrete;
            gun.impactEffectArmor = podGun.impactEffectArmor;
            gun.impactEffectWater = podGun.impactEffectWater;
            gun.selfDestructEffect = podGun.selfDestructEffect;
        }
        Turret turret = mount.GetComponent<Turret>();
        turret.minElevation = -10f;
        turret.maxElevation = 45f;
        turret.traverseRate = 90f;
        turret.criticalParts = new UnitPart[] { house, hull["cover"] }; // it sees by the mast

        // The missile station fires the two torpedoes, one from each tube.
        Transform station = ClauseNine.Named(root, "missileStation");
        station.name = "orcaStation";
        station.SetParent(hull["stern"].transform, true);
        MissileLauncher old = station.GetComponentInChildren<MissileLauncher>(true);
        FathomLauncher launcher = old.gameObject.AddComponent<FathomLauncher>();
        JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(old), launcher);
        Object.DestroyImmediate(old);
        launcher.aimedByTurret = true;
        launcher.launchTransforms = new[] { "p", "s" }.Select(side =>
        {
            Transform tube = ClauseNine.Named(root, "comma_tube_" + side), mouth = new GameObject("mouth").transform;
            mouth.SetParent(tube, false);
            mouth.position = new Vector3(side == "p" ? -0.8f : 0.8f, 1.36f - CommaLayout.Draught - CommaLayout.Freeboard, 0.4f);
            return mouth;
        }).ToArray();
        launcher.ammo = CommaLayout.Tubes;
        launcher.fireInterval = 1.5f;
        launcher.ejectionVelocity = Vector3.forward * CommaLayout.TubeSpeed;
        Turret aim = station.GetComponent<Turret>();
        aim.targetAcquisitionMode = Turret.TargetAcquisitionMode.datalink;
        aim.targetDetectors = new List<TargetDetector>();
        aim.targetAssessmentInterval = 2f;
        aim.newTargetSearchAfterFire = true;
        aim.weaponStations = new[] { aim.weaponStations[0] };
        aim.weaponStations[0].Weapons = new List<Weapon> { launcher };
        aim.criticalParts = new UnitPart[] { hull["stern"] };
    }

    // The patrol boat is 30 m long: its foam and spray are made to her size.
    private static void Water(Ship ship, Transform root)
    {
        ship.wakeParticles = ship.wakeParticles.Where(w => w.system != null).ToArray();
        foreach (Ship.WakeParticles wake in ship.wakeParticles)
        {
            float scale = wake.system.name == "bowSpray" ? 0.4f : 0.2f;
            wake.minSize *= scale;
            wake.maxSize *= scale;
            wake.minLife *= 0.5f;
            wake.maxLife *= 0.5f;
        }
        foreach (string name in new[] { "thrusterMistR", "thrusterSprayR" })
        {
            ParticleSystem.MainModule main = ClauseNine.Named(root, name).GetComponent<ParticleSystem>().main;
            main.startSizeMultiplier *= 0.35f;
        }
        ship.waterSounds = ship.waterSounds.Where(s => s != null).ToArray();
        root.GetComponent<SetGlobalParticles>().systems.RemoveAll(s => s == null);
    }

    // The torpedo is the mod's own and may be made after her, so this runs again before every game.
    private static void Load()
    {
        Turret turret = ClauseNine.Named(template.transform, "orcaStation").GetComponent<Turret>();
        var launcher = (FathomLauncher)turret.weaponStations[0].Weapons[0];
        if (Encyclopedia.Lookup == null || (launcher.missile != null && launcher.missile.jsonKey == OrcaKey)) return;
        if (!Encyclopedia.Lookup.TryGetValue(OrcaKey, out UnitDefinition found) || !(found is MissileDefinition missile) || missile.unitPrefab == null) return;
        WeaponInfo info = Object.Instantiate(missile.unitPrefab.GetComponent<Missile>().GetWeaponInfo());
        info.name = "WI_" + CommaLayout.Key + "_orcaStation";
        info.effectiveness = new RoleIdentity { antiSurface = 1f };
        info.targetRequirements = new TargetRequirements { minRange = 800f, maxRange = CommaLayout.TorpedoRange, maxAltitude = 40f, maxSpeed = 60f };
        launcher.missile = missile;
        launcher.info = turret.weaponStations[0].WeaponInfo = info;
    }
}
