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

// The Fathom class, a submarine that fires the game's Piledriver missiles from under water. The stock Shard corvette is cloned for
// everything that works (hull parts, engine, sounds, wake), the Piledriver truck lends its fire control; the bundle (nomodkit
// BundleKit/FathomAuthor.cs) brings the look, the collision shapes of each room and the points.
internal static class Fathom
{
    private const string DonorKey = "Corvette1", DonorShader = "Shader Graphs/ShipHullShader", MissileKey = "ballisticMissile1";
    private const int Hash = 0x42534654; // "BSFT"

    private static bool tried;
    private static GameObject template;

    internal static void EnsureDefinitions(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || Encyclopedia.Lookup == null || encyclopedia.IndexLookup == null) return;
        if (!AssetStore.Has("BoscaliSummer.Ship.fathom.bundle")) return;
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
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        if (template != null && manager != null && manager.ClientObjectManager != null)
            manager.ClientObjectManager.RegisterPrefab(template.GetComponent<NetworkIdentity>());
    }

    private static GameObject Build(Encyclopedia encyclopedia)
    {
        ShipDefinition donor = encyclopedia.ships.Find(d => d != null && d.jsonKey == DonorKey);
        FireControl aimer = encyclopedia.vehicles.Where(v => v != null && v.unitPrefab != null).Select(v => v.unitPrefab.GetComponent<FireControl>())
            .FirstOrDefault(f => f != null && Launcher(f) != null && Launcher(f).missile != null && Launcher(f).missile.jsonKey == MissileKey);
        AssetBundle bundle = AssetStore.Bundle("BoscaliSummer.Ship.fathom.bundle");
        GameObject model = bundle != null ? bundle.LoadAsset<GameObject>("fathom") : null;
        if (donor == null || aimer == null || model == null)
            throw new InvalidDataException(donor == null ? "no " + DonorKey + " to rebuild" : aimer == null ? "no truck carries " + MissileKey : "her bundle is missing");

        var holder = new GameObject("FathomTemplate");
        holder.SetActive(false);
        Object.DontDestroyOnLoad(holder);
        GameObject go = Object.Instantiate(donor.unitPrefab, holder.transform);
        go.name = FathomLayout.Key;
        Transform root = go.transform, art = Object.Instantiate(model, root).transform;
        root.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        art.name = "fathom";
        art.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        foreach (Transform t in art.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = go.layer;
        Paint(art, go.GetComponentsInChildren<MeshRenderer>(true).SelectMany(r => r.sharedMaterials).First(m => m != null && m.shader.name == DonorShader));

        Ship ship = go.GetComponent<Ship>();
        Dictionary<string, ShipPart> rooms = Strip(go, art);
        Shape(ship, art, rooms);

        ShipPropulsion screw = rooms["stern"].GetComponent<ShipPropulsion>();
        screw.criticalParts = new[] { rooms["stern"], rooms["aft"] };
        screw.thrust = 1.14e6f;         // 20 knots under water; FathomRig throttles her on the surface
        screw.steeringThrust = 1e6f;
        screw.particles = Array.Empty<ParticleSystem>();
        screw.rotators = Array.Empty<ShipPropulsion.Rotator>();

        Transform mast = ClauseNine.Named(root, "Radar");
        Radar radar = mast.GetComponent<Radar>();
        TargetDetector lookout = ClauseNine.Named(root, "bridge").GetComponent<TargetDetector>();
        radar.scanner = mast;
        lookout.scanner = lookout.transform;
        radar.rotators = lookout.rotators = Array.Empty<TargetDetector.Rotator>();
        mast.GetComponent<BoxCollider>().center = Vector3.zero;
        mast.GetComponent<BoxCollider>().size = new Vector3(0.5f, 1f, 0.5f);

        FathomLauncher tubes = Arm(ship, art, rooms, aimer);
        go.GetComponent<ShipAI>().standoffDistance = tubes.info.targetRequirements.maxRange * 0.7f;
        go.AddComponent<FathomRig>();

        ShipDefinition definition = Object.Instantiate(donor);
        definition.name = definition.jsonKey = FathomLayout.Key;
        definition.unitName = "Fathom Class Submarine";
        definition.description = "A conventional missile submarine with fuel cells and ten vertical tubes behind the sail, each loaded with a Piledriver " +
            "ballistic missile. She runs at 20 knots with her keel at 30 m and fires from there: gas throws the missile out of the water and its motor " +
            "lights in the air. Under water nothing sees her, but every launch gives her away. In water too shallow to hide in, or with a room flooded, she comes up.";
        definition.code = "SSB";
        definition.shipType = ShipType.FFL;
        definition.shipInfo = new ShipInfo { mass = FathomLayout.Mass, topSpeed = 37f };
        definition.typeIdentity.strategic = 0.6f;
        definition.roleIdentity = default;
        definition.roleIdentity.antiSurface = 0.9f;
        definition.mass = FathomLayout.Mass;
        definition.length = 89.4f;
        definition.width = 9.7f;
        definition.height = 15.3f;
        definition.visibleRange = 9000f;
        definition.spawnOffset = Vector3.up * FathomLayout.Freeboard;
        definition.value = 420f;
        definition.unitPrefab = go;
        ship.definition = definition;
        go.GetComponent<NetworkIdentity>().PrefabHash = Hash;
        Debug.Log("[Fathom] built from " + donor.jsonKey + " and " + aimer.name + ": " + rooms.Count + " rooms, " + go.GetComponentsInChildren<Collider>(true).Length +
                  " shapes, " + tubes.ammo + " " + tubes.missile.unitName + ", range " + tubes.info.targetRequirements.maxRange);
        return go;
    }

    private static MissileLauncher Launcher(FireControl aimer) =>
        aimer.turrets.Count > 0 && aimer.turrets[0] != null && aimer.turrets[0].weaponStations.Length > 0 ? aimer.turrets[0].weaponStations[0].Weapons[0] as MissileLauncher : null;

    private static readonly (string OursName, int OursId, string TheirsName, int TheirsId)[] HullMapIds =
    {
        ("_BaseMap", ShaderIds.BaseMap, "_BaseColor", ShaderIds.BaseColor),
        ("_BumpMap", ShaderIds.BumpMap, "_Normal", ShaderIds.Normal),
        ("_MetallicGlossMap", ShaderIds.MetallicGlossMap, "_Metallic", ShaderIds.Metallic),
        ("_OcclusionMap", ShaderIds.OcclusionMap, "_AO", ShaderIds.AO),
        ("_DetailAlbedoMap", Shader.PropertyToID("_DetailAlbedoMap"), "_BaseColor_Damage", Shader.PropertyToID("_BaseColor_Damage")),
        ("_DetailNormalMap", Shader.PropertyToID("_DetailNormalMap"), "_Normal_Damage", Shader.PropertyToID("_Normal_Damage")),
    };

    // Puts her maps into copies of the corvette's own hull material, so she burns and buckles like the game's ships.
    private static void Paint(Transform art, Material hull)
    {
        var painted = new Dictionary<Material, Material>();
        foreach (MeshRenderer r in art.GetComponentsInChildren<MeshRenderer>(true))
            r.sharedMaterials = r.sharedMaterials.Select(from =>
            {
                if (painted.TryGetValue(from, out Material to)) return to;
                to = new Material(hull) { name = from.name };
                foreach (var (ours, oursId, theirs, theirsId) in HullMapIds)
                {
                    Texture tex = from.GetTexture(oursId);
                    if (tex == null || !to.HasProperty(theirsId)) throw new InvalidDataException(from.name + " has no " + ours + " or the ship shader no " + theirs);
                    to.SetTexture(theirsId, tex);
                }
                to.SetFloat(ShaderIds.HitPoints, 100f);
                return painted[from] = to;
            }).ToArray();
    }

    // Moves what the corvette lends her to its new place, directly under the root, and removes the rest of the corvette.
    private static Dictionary<string, ShipPart> Strip(GameObject go, Transform art)
    {
        Transform root = go.transform;
        var keep = new HashSet<Transform> { art };
        void Keep(string name, Vector3 at)
        {
            Transform t = ClauseNine.Named(root, name);
            t.SetParent(root, false);
            t.position = at;
            keep.Add(t);
        }
        Vector3 Mark(string name) => ClauseNine.Named(art, "marks/" + name).position;

        Keep("keel", Mark("keel"));
        Keep("Radar", Mark("mast"));
        Keep("bridge", Mark("mast"));
        Keep("engineSound", Mark("stern"));
        Keep("thrustSound", Mark("stern"));
        Keep("wakeSound", Mark("stern"));
        Keep("deckSound", Mark("service"));
        Keep("collisionSound", Mark("service"));
        Keep("bowSound", Mark("bow"));
        Keep("bowSpray", new Vector3(0f, -FathomLayout.Freeboard, Mark("bow").z - 2f));
        Keep("wakefoam", new Vector3(0f, -FathomLayout.Freeboard, 0f));
        Keep("thrustTransform", new Vector3(0f, FathomLayout.CentreOfMassY, Mark("hub").z)); // pushing at the hub itself would tip her
        ClauseNine.Named(root, "bowFoam").position = new Vector3(0f, -FathomLayout.Freeboard, Mark("bow").z - 4f);

        var rooms = new Dictionary<string, ShipPart>();
        foreach (var part in FathomLayout.Parts)
        {
            if (part.Donor.Length > 0) Keep(part.Donor, ClauseNine.Named(art, "parts/" + part.Name).position);
            Transform t = part.Donor.Length == 0 ? root : ClauseNine.Named(root, part.Donor);
            t.localRotation = Quaternion.identity;
            rooms[part.Name] = t.GetComponent<ShipPart>();
        }
        foreach (Transform t in root.Cast<Transform>().Where(t => !keep.Contains(t)).ToArray()) Object.DestroyImmediate(t.gameObject);
        foreach (ShipPart part in rooms.Values)
        {
            if (part.transform != root)
                foreach (Transform t in part.transform.Cast<Transform>().ToArray()) Object.DestroyImmediate(t.gameObject);
            Object.DestroyImmediate(part.GetComponent<MeshRenderer>());
            Object.DestroyImmediate(part.GetComponent<MeshFilter>());
        }
        Object.DestroyImmediate(go.GetComponent<LODGroup>()); // the model brings its own
        Object.DestroyImmediate(go.GetComponent<Rearmer>());
        Object.DestroyImmediate(go.GetComponentInChildren<Refueler>(true));
        go.GetComponent<SetGlobalParticles>().systems.RemoveAll(s => s == null);
        Ship ship = go.GetComponent<Ship>();
        ship.wakeParticles = ship.wakeParticles.Where(w => w.system != null).ToArray();
        ship.waterSounds = ship.waterSounds.Where(s => s != null).ToArray();
        ship.hullSounds = ship.hullSounds.Where(s => s != null).ToArray();
        return rooms;
    }

    // Collision shapes, weight and buoyancy of each room.
    private static void Shape(Ship ship, Transform art, Dictionary<string, ShipPart> rooms)
    {
        PhysicsMaterial metal = ship.GetComponentsInChildren<Collider>(true).Select(c => c.sharedMaterial).First(m => m != null);
        ship.criticalParts.Clear();
        ship.damageControlAvailable = 0f;
        foreach (var plan in FathomLayout.Parts)
        {
            ShipPart part = rooms[plan.Name];
            foreach (Collider old in part.GetComponents<Collider>()) Object.DestroyImmediate(old);
            MeshCollider[] shapes = ClauseNine.Named(art, "parts/" + plan.Name).GetComponents<MeshCollider>();
            foreach (MeshCollider shape in shapes)
            {
                shape.sharedMaterial = metal;
                ClauseNine.Copy(shape, part.gameObject);
            }

            part.parentUnit = ship;
            part.mass = plan.Share * FathomLayout.Mass;
            // The game lifts a part with 1.2 to 1000 kg per unit of displacement, by how far it is under water.
            part.displacement = part.mass / Mathf.Lerp(1.2f, 1000f, FathomLayout.Under);
            part.leakThreshold = 80f;
            part.leakRateMin = part.displacement * 0.003f;
            part.leakRateMax = part.displacement * 0.03f;
            part.sinkThreshold = 0.95f;
            part.directionalDrag = new Vector3(1f, 1f, 0.003f);
            part.connectedCompartments = plan.Beside.Split(' ').Select(name => rooms[name]).ToArray();
            part.disintegrateObjects = Array.Empty<GameObject>();
            part.damageMaterial = new DamageMaterial
            {
                indices = Array.Empty<byte>(),
                renderers = new List<Renderer> { ClauseNine.Named(art, "hull_" + plan.Name).GetComponent<Renderer>(), ClauseNine.Named(art, "gear_" + plan.Name).GetComponent<Renderer>() },
            };
            part.structuralThreshold = -1e9f; // shortcut: she floods and burns but does not break up; give each room a cut face for that

            part.forceTransform = new GameObject("forceTransform").transform;
            part.forceTransform.SetParent(part.transform, false);
            part.forceTransform.position = new Vector3(0f, shapes[0].sharedMesh.bounds.extents.y * (0.5f - FathomLayout.Under) - FathomLayout.Freeboard, plan.Z);
            ship.criticalParts.Add(part);
            ship.damageControlAvailable += part.displacement * 0.217f; // like a stock ship she can lose one room, not two
        }
        Object.DestroyImmediate(ClauseNine.Named(art, "parts").gameObject);
    }

    // Ten tubes under the truck's fire control: it waits for the same escalation and picks the same targets as the truck.
    private static FathomLauncher Arm(Ship ship, Transform art, Dictionary<string, ShipPart> rooms, FireControl aimer)
    {
        var go = new GameObject("tubes") { layer = ship.gameObject.layer };
        go.transform.SetParent(ship.transform, false);
        go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f); // forward is up

        MissileLauncher truck = Launcher(aimer);
        FathomLauncher tubes = go.AddComponent<FathomLauncher>();
        JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(truck), tubes);
        tubes.attachedUnit = ship;
        tubes.launchTransforms = art.Find("marks").Cast<Transform>().Where(t => t.name.StartsWith("cell_", StringComparison.Ordinal))
            .OrderBy(t => t.name, StringComparer.Ordinal).ToArray();
        foreach (Transform cell in tubes.launchTransforms) cell.localRotation = go.transform.localRotation;
        tubes.ammo = tubes.launchTransforms.Length;
        tubes.ejectionVelocity = Vector3.forward * FathomLayout.Eject;
        tubes.launchParticles = null;
        tubes.launchSound = go.AddComponent<AudioSource>();
        tubes.launchSound.playOnAwake = false;
        tubes.launchSound.spatialBlend = 1f;
        tubes.launchSound.maxDistance = 4000f;
        if (truck.launchSound != null)
        {
            tubes.launchSound.clip = truck.launchSound.clip;
            tubes.launchSound.outputAudioMixerGroup = truck.launchSound.outputAudioMixerGroup;
        }

        FireControl control = ship.gameObject.AddComponent<FireControl>();
        JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(aimer), control);
        Turret turret = go.AddComponent<Turret>();
        JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(aimer.turrets[0]), turret);
        control.attachedUnit = turret.attachedUnit = ship;
        control.turrets = new List<Turret> { turret };
        control.deployables = Array.Empty<FireControl.Deployable>(); // FathomRig opens the hatches
        turret.fireControl = control;
        turret.weaponStations[0].Weapons = new List<Weapon> { tubes };
        turret.elevationTransform = go.transform;
        turret.criticalParts = new UnitPart[] { rooms["missiles"], rooms["mid"] };
        turret.stowed = true; // else it would fire by itself, without waiting for a hatch
        return tubes;
    }
}
